using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Grpc.Core;
using Grpc.Net.Client;
using PRC.Core.Classes;
using PRC.Core.Geometry;
using PRC.Core.Primitives;
using PRC.GRPC.Converters;
using UnityEngine;
using N = System.Numerics;
using P = PRC.GRPC;
using PrcTask = PRC.Core.Commands.Task;

namespace PRC.Unity
{
    public enum PrcRobotStatus
    {
        Disconnected,
        Connecting,
        SettingUp,
        Ready,
        Failed
    }

    [Serializable]
    public struct PrcSetting
    {
        public string key;
        public string value;
    }

    /// <summary>What came back from PRC for one task.</summary>
    public class PrcPlan
    {
        public PrcTask Task;
        public SimulationResult Result;

        /// <summary>The server processed the task. It says nothing about the path: see Result.IsValid.</summary>
        public bool Success;

        public string Message;

        /// <summary>A newer request of the same channel replaced this one; the result is empty.</summary>
        public bool Superseded;

        /// <summary>Round trip in milliseconds: conversion, the server's simulation, the reply.</summary>
        public double Milliseconds;

        PrcTrajectory trajectory;
        public PrcTrajectory Trajectory => trajectory ?? (trajectory = new PrcTrajectory(Result));
    }

    /// <summary>
    /// The robot as the PRC Server resolved its preset (GetRobotData): one PolyMesh per link,
    /// base first, each with the collision hulls PRC's own collision check uses, and the
    /// flange. The meshes are placed where a robot state's link matrices expect them.
    /// </summary>
    public class PrcRobotModel
    {
        public string Name;
        public PolyMesh[] Geometry;

        /// <summary>The flange relative to the last link, in PRC coordinates.</summary>
        public N.Matrix4x4 FlangeCS;

        public int AxisCount;

        public static PrcRobotModel FromServer(P.CustomRobot robot, string fallbackName)
        {
            return new PrcRobotModel
            {
                Name = string.IsNullOrEmpty(robot.Name) ? fallbackName : robot.Name,
                Geometry = robot.Geometry.Select(Link).ToArray(),
                FlangeCS = robot.FlangeCs != null ? robot.FlangeCs.FromGRPC() : N.Matrix4x4.Identity,
                AxisCount = robot.AxisCenter.Count > 0 ? robot.AxisCenter.Count : 6
            };
        }

        /// <summary>A link with its placement applied to the vertices, as the meshes of a preset are stored.</summary>
        static PolyMesh Link(P.PolyMesh source)
        {
            PolyMesh link = source.FromGRPC();
            if (source.Transform == null || source.Transform.M44 == 0f || link.Transform.IsIdentity) return link;
            N.Matrix4x4 place = link.Transform;
            foreach (PRC.Core.Geometry.Mesh mesh in link.Meshes.Concat(link.CollisionConvexHull))
            {
                for (int i = 0; i < mesh.Vertices.Count; i++) mesh.Vertices[i] = N.Vector3.Transform(mesh.Vertices[i], place);
                for (int i = 0; i < mesh.Normals.Count; i++) mesh.Normals[i] = N.Vector3.Normalize(N.Vector3.TransformNormal(mesh.Normals[i], place));
            }
            link.Transform = N.Matrix4x4.Identity;
            return link;
        }
    }

    /// <summary>
    /// A robot on a PRC Server. Sets a preset up on the server with a driver, the tools and the
    /// collision objects of the scene, takes the robot's geometry from the server, and sends
    /// tasks for simulation and code generation. Everything goes through the gRPC services
    /// PRC.GRPC generates from prc.proto; PRC.Library is not needed in Unity.
    ///
    /// This object's transform is the robot cell's origin: PRC's world coordinates are this
    /// transform's local space. Move the robot by moving this object.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("PRC/PRC Robot")]
    public class PrcRobot : MonoBehaviour
    {
        [Header("Server")]
        public string serverAddress = "https://127.0.0.1:5001";

        [Tooltip("Identifies this robot on the server. A setup with an id that is already in use replaces that robot.")]
        public string clientId = "Unity Robot";

        public bool connectOnStart = true;

        [Header("Robot")]
        [Tooltip("Preset class of PRC.Library on the server, e.g. KUKA.KUKA_KR610R11002. The server's DescribeLibrary lists them.")]
        public string robotPreset = "KUKA.KUKA_KR610R11002";

        [Tooltip("Driver class, e.g. KUKA.KSS_KRL_Driver. It decides the language of the generated program.")]
        public string driver = "KUKA.KSS_KRL_Driver";

        [Tooltip("Tools sent with the setup. Empty: every PrcTool below this object, or a bare flange.")]
        public List<PrcTool> tools = new List<PrcTool>();

        [Tooltip("Obstacles sent with the setup for PRC's collision check.")]
        public List<PrcCollisionObject> collisionObjects = new List<PrcCollisionObject>();

        [Tooltip("Driver settings to change after the setup, by their key in the settings dictionary. A key the driver does not have is skipped.")]
        public List<PrcSetting> settingOverrides = new List<PrcSetting>();

        public PrcRobotStatus Status { get; private set; } = PrcRobotStatus.Disconnected;
        public string StatusMessage { get; private set; } = "";

        /// <summary>The robot as the server resolved its preset: link meshes, collision hulls, flange. Null before setup.</summary>
        public PrcRobotModel Model { get; private set; }

        /// <summary>The driver's settings, sent with every task. Change values here between tasks.</summary>
        public Dictionary<string, string> Settings { get; private set; } = new Dictionary<string, string>();

        /// <summary>The server's licence state, as the setup reported it.</summary>
        public string License { get; private set; } = "";

        public PrcVendor Vendor => PrcVendors.Of(robotPreset);
        public bool IsReady => Status == PrcRobotStatus.Ready;

        /// <summary>
        /// The plan whose simulation the server holds: the task it answered last. Robot states
        /// (GetStateAsync) are positions in this plan. Null while a task is on its way, and
        /// after one that was replaced or failed, when it is not known what the server kept.
        /// </summary>
        public PrcPlan ServerPlan { get; private set; }

        /// <summary>The last setup failed because no server answered, not because the server refused it.</summary>
        public bool ServerUnreachable { get; private set; }

        /// <summary>
        /// Height of the lowest point of the base link above the robot's origin, in metres, of
        /// the preset last set up or being set up. Zero for most presets; negative where the
        /// manufacturer's origin is inside the robot: a FANUC's is at the height of axis 2,
        /// and its preset places the base that far below. Lift this object by the negated
        /// value to stand the base on the floor.
        /// </summary>
        public float BaseBottom { get; private set; }

        /// <summary>
        /// Raised during a setup when <see cref="BaseBottom"/> is known and before the
        /// collision objects are read for good. PRC gets the obstacles in this object's local
        /// space, so this is the moment to move the robot. BaseBottom comes from the server:
        /// for a preset set up for the first time the robot is already set up when this is
        /// raised, and is set up once more if a listener moves something.
        /// </summary>
        public event Action<PrcRobot> Preparing;

        /// <summary>SetupRobot calls of the last setup: 2 if the scene changed in Preparing.</summary>
        public int SetupRounds { get; private set; }

        /// <summary>How long the last setup took from the first SetupRobot call on, in milliseconds.</summary>
        public double SetupMilliseconds { get; private set; }

        /// <summary>Raised on the main thread after every successful setup.</summary>
        public event Action<PrcRobot> SetupCompleted;

        public event Action<PrcRobot> StatusChanged;

        readonly Dictionary<string, CancellationTokenSource> pending = new Dictionary<string, CancellationTokenSource>();
        PrcPlan lastSent;
        int plansInFlight;
        readonly Dictionary<string, float> baseBottoms = new Dictionary<string, float>(); // by preset, from the server
        int setupGeneration;

        GrpcChannel channel;
        P.ParametricRobotControlService.ParametricRobotControlServiceClient service;
        string robotId;                                   // the server's id of the robot, from SetupRobot
        Dictionary<string, Tool> sentTools = new Dictionary<string, Tool>();
        CancellationTokenSource streamCancel;

        async void Start()
        {
            if (connectOnStart) await SetupAsync();
        }

        void OnDestroy()
        {
            Disconnect();
        }

        // ------------------------------------------------------------------ setup

        /// <summary>
        /// Connects if needed and sets the robot up on the server from the current fields.
        /// Call again after changing the preset, the driver, a tool or a collision object.
        /// </summary>
        public async Task<bool> SetupAsync()
        {
            int generation = ++setupGeneration;
            ServerUnreachable = false;
            ServerPlan = null;
            CancelPending();
            try
            {
                if (service == null)
                {
                    SetStatus(PrcRobotStatus.Connecting, "Connecting to " + serverAddress);
                    GrpcChannel opened = PrcConnection.Open(serverAddress);
                    var client = PrcConnection.Service(opened);
                    try
                    {
                        await client.SendPingAsync(new P.Ping(), deadline: PrcConnection.Seconds(5));
                    }
                    catch (Exception e)
                    {
                        opened.Dispose();
                        if (generation != setupGeneration || this == null) return false;
                        ServerUnreachable = true;
                        SetStatus(PrcRobotStatus.Failed, "No answer (" + (e is RpcException rpc ? rpc.StatusCode.ToString() : e.Message) + "). Is the PRC Server running at " + serverAddress + "?");
                        return false;
                    }
                    if (generation != setupGeneration || this == null) { opened.Dispose(); return false; }
                    channel = opened;
                    service = client;
                }

                SetStatus(PrcRobotStatus.SettingUp, "Setting up " + robotPreset);
                Dictionary<string, Tool> setupTools = CollectTools();

                // Where the base stands is the server's to say, and it can only say it for a
                // robot that is set up. For a preset that was set up before it is known, and
                // the listeners can move the robot before the obstacles are read. A new preset
                // is set up with the scene as it is and the server asked; if the listeners
                // then move something, the obstacles are read again and the setup repeated.
                var watch = System.Diagnostics.Stopwatch.StartNew();
                SetupRounds = 0;
                bool known = baseBottoms.TryGetValue(robotPreset, out float bottom);
                if (known)
                {
                    BaseBottom = bottom;
                    Preparing?.Invoke(this);
                }
                PolyMesh[] obstacles = CollectCollisionGeometry();
                if (!await SetupOnServer(setupTools, obstacles, generation)) return false;

                // The robot as the server resolved the preset: its meshes, hulls and flange.
                P.GetRobotDataReply data = await service.GetRobotDataAsync(new P.GetRobotDataRequest { Id = robotId }, deadline: PrcConnection.Seconds(60));
                if (generation != setupGeneration || this == null) return false;
                if (data.Status != "OK" || data.RobotData == null || data.RobotData.CustomRobot == null)
                {
                    SetStatus(PrcRobotStatus.Failed, "GetRobotData: " + data.Status);
                    return false;
                }
                Model = PrcRobotModel.FromServer(data.RobotData.CustomRobot, robotPreset);

                if (!known)
                {
                    RobotState state = await StateAtAsync(new float[Model.AxisCount]);
                    if (generation != setupGeneration || this == null) return false;
                    if (state != null)
                    {
                        BaseBottom = LowestBasePoint(Model.Geometry, state.RobotTransformations[0][0]);
                        baseBottoms[robotPreset] = BaseBottom;
                    }
                    else
                    {
                        BaseBottom = 0f;
                        Debug.LogWarning("[PRC] " + name + ": the server returned no robot state, so where the base stands is not known.", this);
                    }

                    int before = Signature(obstacles);
                    Preparing?.Invoke(this);
                    PolyMesh[] moved = CollectCollisionGeometry();
                    if (Signature(moved) != before && !await SetupOnServer(setupTools, moved, generation)) return false;
                }
                SetupMilliseconds = watch.Elapsed.TotalMilliseconds;

                SetStatus(PrcRobotStatus.Ready, Model.Name + " ready (" + driver + ")");
                SetupCompleted?.Invoke(this);
                return true;
            }
            catch (Exception e)
            {
                if (generation == setupGeneration && this != null) SetStatus(PrcRobotStatus.Failed, e.Message);
                Debug.LogException(e, this);
                return false;
            }
        }

        /// <summary>
        /// One SetupRobot call and the feedback stream that keeps the robot on the server. On
        /// success the settings are the driver's, with the overrides applied.
        /// </summary>
        async Task<bool> SetupOnServer(Dictionary<string, Tool> setupTools, PolyMesh[] obstacles, int generation)
        {
            // The setup replaces the robot and ends its stream; that end is no loss of the server.
            streamCancel?.Cancel();

            var robot = new P.Robot
            {
                PresetRobotClass = robotPreset,
                RobotDriverClass = driver,
                InitialBase = new Base().ToGRPC()
            };
            foreach (KeyValuePair<string, Tool> tool in setupTools) robot.ToolDictionary.Add(tool.Key, tool.Value.ToGRPC());
            robot.CollisionGeometry.AddRange(obstacles.Select(obstacle => obstacle.ToGRPC()));

            P.SetupRobotReply reply = await service.SetupRobotAsync(new P.SetupRobotRequest { ClientId = clientId, RobotSetup = robot }, deadline: PrcConnection.Seconds(60));
            if (generation != setupGeneration || this == null) return false;
            if (string.IsNullOrEmpty(reply.Id))
            {
                SetStatus(PrcRobotStatus.Failed, "Failed to set up: " + reply.Status);
                return false;
            }

            SetupRounds++;
            ServerPlan = null;
            robotId = reply.Id;
            sentTools = setupTools;
            License = reply.LicenseState ?? "";
            Settings = reply.RobotSettings != null
                ? new Dictionary<string, string>(reply.RobotSettings.SettingsDictionary)
                : new Dictionary<string, string>();
            foreach (PrcSetting setting in settingOverrides)
            {
                // Drivers differ in their settings; one that lacks a key is left alone.
                if (string.IsNullOrEmpty(setting.key) || !Settings.ContainsKey(setting.key)) continue;
                Settings[setting.key] = setting.value ?? "";
            }
            OpenFeedbackStream();
            return true;
        }

        /// <summary>Changes when a vertex of the obstacles does: tells whether a second setup is needed.</summary>
        static int Signature(PolyMesh[] obstacles)
        {
            var hash = new HashCode();
            foreach (PolyMesh obstacle in obstacles)
            {
                hash.Add(obstacle.Meshes.Count);
                foreach (PRC.Core.Geometry.Mesh mesh in obstacle.Meshes)
                    foreach (N.Vector3 vertex in mesh.Vertices) hash.Add(vertex);
            }
            return hash.ToHashCode();
        }

        /// <summary>Ends the connection. The server removes the robot when its feedback stream ends.</summary>
        public void Disconnect()
        {
            setupGeneration++;
            CancelPending();
            CloseChannel();
            if (Status != PrcRobotStatus.Failed) SetStatus(PrcRobotStatus.Disconnected, "Disconnected");
        }

        void CloseChannel()
        {
            streamCancel?.Cancel();
            streamCancel = null;
            channel?.Dispose();
            channel = null;
            service = null;
            robotId = null;
        }

        public string FirstToolId
        {
            get
            {
                foreach (string key in sentTools.Keys) return key;
                return "0";
            }
        }

        Dictionary<string, Tool> CollectTools()
        {
            var list = tools.Count > 0 ? tools : new List<PrcTool>(GetComponentsInChildren<PrcTool>());
            var dictionary = new Dictionary<string, Tool>();
            foreach (PrcTool tool in list)
                if (tool != null && tool.isActiveAndEnabled) dictionary[tool.toolId] = tool.ToPrcTool();
            if (dictionary.Count == 0) dictionary["0"] = new Tool();
            return dictionary;
        }

        PolyMesh[] CollectCollisionGeometry()
        {
            var result = new List<PolyMesh>();
            foreach (PrcCollisionObject obstacle in collisionObjects)
                if (obstacle != null && obstacle.isActiveAndEnabled) result.Add(obstacle.ToPrcPolyMesh(transform));
            return result.ToArray();
        }

        /// <summary>
        /// The lowest point of the base link, in metres above the origin and never above zero:
        /// the base's mesh, placed by the matrix the server gave for the base link.
        /// </summary>
        static float LowestBasePoint(PolyMesh[] geometry, N.Matrix4x4 baseLink)
        {
            if (geometry == null || geometry.Length == 0) return 0f;
            float lowest = 0f;
            foreach (PRC.Core.Geometry.Mesh mesh in geometry[0].Meshes)
            {
                bool placed = !mesh.Position.IsIdentity;
                foreach (N.Vector3 vertex in mesh.Vertices)
                {
                    N.Vector3 stored = placed ? N.Vector3.Transform(vertex, mesh.Position) : vertex;
                    lowest = Math.Min(lowest, N.Vector3.Transform(stored, baseLink).Z);
                }
            }
            // Less than half a millimetre is the meshes' rounding, not a base below the origin;
            // a lift by that much would only cost a second setup.
            if (lowest > -0.5f) lowest = 0f;
            return lowest / PrcConvert.MillimetresPerMetre;
        }

        // ------------------------------------------------------------------ tasks

        /// <summary>
        /// Sends a task and returns PRC's result: the simulated samples with their reach,
        /// singularity and collision flags, the estimated time and, for a task built with code
        /// generation, the robot program.
        ///
        /// A request replaces one still in flight on the same <paramref name="channel"/>; the
        /// replaced call returns with Superseded set. Use separate channels for requests that
        /// must not cancel each other.
        /// </summary>
        public async Task<PrcPlan> PlanAsync(PrcTask task, string channel = "default")
        {
            if (!IsReady || service == null)
                return new PrcPlan { Task = task, Result = new SimulationResult(), Message = "The robot is not set up." };
            return await SendAsync(task, channel);
        }

        async Task<PrcPlan> SendAsync(PrcTask task, string requestChannel)
        {
            var plan = new PrcPlan { Task = task, Result = new SimulationResult() };
            if (pending.TryGetValue(requestChannel, out CancellationTokenSource previous)) previous.Cancel();
            var cancellation = new CancellationTokenSource();
            pending[requestChannel] = cancellation;

            // The server works through a robot's requests in the order they arrive, so the
            // task sent last is the one it ends up holding.
            ServerPlan = null;
            lastSent = plan;
            plansInFlight++;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            P.AddRobotTaskReply reply = null;
            string error = null;
            try
            {
                var request = new P.AddRobotTaskRequest { Id = robotId, RobotTask = task.ToGRPC(), RobotSettings = new P.Settings() };
                request.RobotSettings.SettingsDictionary.Add(Settings);
                reply = await service.AddRobotTaskAsync(request, deadline: PrcConnection.Seconds(600), cancellationToken: cancellation.Token);
            }
            catch (RpcException e)
            {
                error = cancellation.IsCancellationRequested ? "Superseded by a newer request." : "AddRobotTask failed (" + e.StatusCode + "): " + e.Status.Detail;
            }
            catch (Exception e)
            {
                error = "AddRobotTask failed: " + e.Message;
            }
            finally
            {
                plansInFlight--;
            }
            plan.Milliseconds = watch.Elapsed.TotalMilliseconds;

            plan.Superseded = cancellation.IsCancellationRequested;
            if (pending.TryGetValue(requestChannel, out CancellationTokenSource current) && current == cancellation) pending.Remove(requestChannel);
            cancellation.Dispose();

            // Only an explicit success counts: any other status is the server's reason.
            bool processed = reply != null && reply.Status == "Processed.";
            plan.Result = reply != null && reply.SimulationResultData != null ? reply.SimulationResultData.FromGRPC() : new SimulationResult();
            plan.Success = !plan.Superseded && processed;
            plan.Message = error ?? (processed ? "Processed." : (string.IsNullOrEmpty(reply.Status) ? "The server reported no status for this task." : reply.Status));
            if (plansInFlight == 0 && lastSent == plan && plan.Success) ServerPlan = plan;
            return plan;
        }

        // ------------------------------------------------------------------ robot states

        /// <summary>
        /// The robot at a position of the plan the server holds: 0 is its start, 1 its end,
        /// linear in time. The server interpolates the motion, through its inverse kinematics
        /// on a straight move, and returns the joint values, the alarms of the axes and the
        /// pose of every link (PrcRobotView.SetState shows it). Null if the server has no
        /// answer.
        /// </summary>
        public async Task<RobotState> GetStateAsync(float normalized)
        {
            if (!IsReady || service == null) return null;
            return await StateAsync(normalized);
        }

        async Task<RobotState> StateAsync(float normalized)
        {
            if (service == null || robotId == null) return null;
            P.RobotState reply;
            try
            {
                var request = new P.GetSimulatedRobotStateRequest { Id = robotId, NormalizedState = Mathf.Clamp01(normalized), OmitVariables = true };
                reply = await service.GetSimulatedRobotStateAsync(request, deadline: PrcConnection.Seconds(10));
            }
            catch (RpcException)
            {
                return null;
            }
            RobotState state = reply.FromGRPC();
            if (state.RobotTransformations == null || state.RobotTransformations.Length == 0
                || state.RobotTransformations[0].Length == 0) return null;
            return state;
        }

        /// <summary>
        /// The robot at joint values, in degrees: the server's forward kinematics. It takes a
        /// task of one joint move and the state at its end, so it replaces the plan the server
        /// holds. Null if the server has no answer.
        /// </summary>
        public async Task<RobotState> GetStateAtAsync(float[] axisValues)
        {
            if (!IsReady || service == null || axisValues == null) return null;
            return await StateAtAsync(axisValues);
        }

        async Task<RobotState> StateAtAsync(float[] axisValues)
        {
            var builder = new PrcTaskBuilder(this);
            builder.Axis(axisValues, 100f);
            PrcPlan plan = await SendAsync(builder.Build("Pose", false), "pose");
            if (!plan.Success || ServerPlan != plan) return null;
            return await StateAsync(1f);
        }

        void CancelPending()
        {
            foreach (CancellationTokenSource source in pending.Values) source.Cancel();
            pending.Clear();
        }

        // ------------------------------------------------------------------ the feedback stream

        /// <summary>
        /// The stream keeps the robot on the server while it is open. This client asks for its
        /// states directly, so it reads the stream only to notice when it ends.
        /// </summary>
        void OpenFeedbackStream()
        {
            streamCancel?.Cancel();
            streamCancel = new CancellationTokenSource();
            AsyncServerStreamingCall<P.RobotFeedback> call = service.SubscribeRobotFeedback(
                new P.SubscribeRobotFeedbackRequest { Id = robotId }, cancellationToken: streamCancel.Token);
            ReadFeedback(call, streamCancel.Token);
        }

        /// <summary>Runs while the stream is open; started on the main thread, so it ends there.</summary>
        async void ReadFeedback(AsyncServerStreamingCall<P.RobotFeedback> call, CancellationToken cancel)
        {
            try
            {
                while (await call.ResponseStream.MoveNext(cancel)) { }
            }
            catch (Exception)
            {
                // A lost connection; told below unless this end was asked for.
            }
            finally
            {
                call.Dispose();
            }
            if (cancel.IsCancellationRequested || this == null) return;
            CancelPending();
            CloseChannel();
            ServerUnreachable = true;
            SetStatus(PrcRobotStatus.Failed, "The server closed the connection. The robot is no longer set up.");
        }

        // ------------------------------------------------------------------ status

        void SetStatus(PrcRobotStatus status, string message)
        {
            Status = status;
            StatusMessage = message ?? "";
            if (status == PrcRobotStatus.Failed) Debug.LogWarning("[PRC] " + name + ": " + StatusMessage, this);
            StatusChanged?.Invoke(this);
        }
    }
}
