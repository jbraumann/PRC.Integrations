using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using Grpc.Core;
using Grpc.Net.Client;
using P = PRC.GRPC;

namespace PrcBasic
{
    /// <summary>
    /// Everything this sample says to the PRC Server, in the order it says it. The messages
    /// are those of PRC's prc.proto (compiled into PRC.GRPC.dll), where each one is documented.
    ///
    ///   Connect          opens a gRPC channel and pings the server
    ///   ListRobots       the preset robots the server knows             DescribeLibrary
    ///   SetupRobot       a robot, its driver and tool; opens the stream SetupRobot, SubscribeRobotFeedback
    ///   GetRobotMeshes   the robot's links as meshes                    GetRobotData
    ///   Simulate         a task; the server returns every sample        AddRobotTask
    ///   RequestState     the robot at a point of the simulation         GetSimulatedRobotState
    ///
    /// The feedback stream carries what the server pushes: robot states (the ones this sample
    /// asks for, and those of the server's own simulation slider) and settings changed on the
    /// server's Settings page. The stream is read on Unity's main thread, so the handlers of
    /// <see cref="StateReceived"/> and <see cref="SettingsReceived"/> can change the scene.
    ///
    /// Units on the wire are PRC's: millimetres and degrees, Z up (see PrcUnits).
    /// </summary>
    public class PrcServer : IDisposable
    {
        /// <summary>Generates the robot program. Free to use; other drivers need a PRC license.</summary>
        public const string Driver = "KUKA.KSS_KRL_Driver";

        /// <summary>
        /// The robot's name on the server. Setting up again under it replaces the robot, so it
        /// carries the process id: the editor and a build, or two builds, each keep their own.
        /// </summary>
        public static readonly string ClientId = "Unity PRC Basic " + Environment.ProcessId;

        /// <summary>The key of the one tool, as motion groups name it.</summary>
        public const string ToolId = "Pen";

        /// <summary>The robot's id on the server, from SetupRobot.</summary>
        public string RobotId { get; private set; }

        /// <summary>The driver's settings. SetupRobot returns them; every task sends them back.</summary>
        public Dictionary<string, string> Settings { get; private set; } = new Dictionary<string, string>();

        /// <summary>A robot state arrived on the feedback stream.</summary>
        public event Action<P.RobotState> StateReceived;

        /// <summary>The server sent changed settings (its Settings page was applied).</summary>
        public event Action SettingsReceived;

        /// <summary>The feedback stream ended: the server stopped, or dropped the robot.</summary>
        public event Action<string> StreamClosed;

        GrpcChannel channel;
        P.ParametricRobotControlService.ParametricRobotControlServiceClient service;
        P.ParametricRobotControlLibraryService.ParametricRobotControlLibraryServiceClient library;
        CancellationTokenSource streamCancel;

        // ------------------------------------------------------------------ connecting

        public async Task Connect(string address)
        {
            var handler = new HttpClientHandler { ServerCertificateCustomValidationCallback = AcceptCertificate };
            channel = GrpcChannel.ForAddress(address, new GrpcChannelOptions
            {
                HttpHandler = handler,
                MaxReceiveMessageSize = null, // robot meshes and long simulations exceed the 4 MB default
                MaxSendMessageSize = null
            });
            service = new P.ParametricRobotControlService.ParametricRobotControlServiceClient(channel);
            library = new P.ParametricRobotControlLibraryService.ParametricRobotControlLibraryServiceClient(channel);
            await service.SendPingAsync(new P.Ping(), deadline: Seconds(5));
        }

        /// <summary>
        /// The PRC Server signs its connection with its own certificate, which it adds to the
        /// computer's trusted certificates on its first start. A server on this computer is
        /// accepted even if that has not happened; any other server needs a trusted certificate.
        /// </summary>
        static bool AcceptCertificate(HttpRequestMessage request, X509Certificate2 certificate, X509Chain chain, SslPolicyErrors errors)
        {
            return errors == SslPolicyErrors.None || request.RequestUri.IsLoopback;
        }

        // ------------------------------------------------------------------ the robot

        /// <summary>The robots of PRC.Library on the server, sorted by vendor and name.</summary>
        public async Task<IList<P.RobotPreset>> ListRobots()
        {
            P.DescribeLibraryReply reply = await library.DescribeLibraryAsync(new P.DescribeLibraryRequest { DriverClass = Driver }, deadline: Seconds(60));
            if (reply.Status != "OK") throw new PrcException("DescribeLibrary: " + reply.Status);
            return reply.Robots;
        }

        /// <summary>
        /// Sets up a preset robot (e.g. "KUKA.KUKA_KR610R11002") with a pen as its tool, and
        /// opens the feedback stream, which keeps the robot on the server while it is open.
        /// </summary>
        public async Task SetupRobot(string presetClass, float penLength)
        {
            var pen = new P.Tool
            {
                ToolId = ToolId,
                ToolType = P.FrameType.Fixed,
                // The TCP relative to the flange: the pen's tip, straight out of the flange.
                Tcp = PrcUnits.Frame(new P.Vector3 { Z = penLength * 1000f }, PrcUnits.XAxis, PrcUnits.YAxis)
            };
            var robot = new P.Robot
            {
                PresetRobotClass = presetClass,
                RobotDriverClass = Driver,
                InitialBase = PrcUnits.WorldBase(),
                ToolDictionary = { { ToolId, pen } }
            };

            // A new setup replaces the robot, and the server ends the old robot's stream. That
            // end is expected, so the stream is closed here first and not reported as a loss.
            streamCancel?.Cancel();
            P.SetupRobotReply reply = await service.SetupRobotAsync(new P.SetupRobotRequest { ClientId = ClientId, RobotSetup = robot }, deadline: Seconds(60));
            if (string.IsNullOrEmpty(reply.Id)) throw new PrcException("SetupRobot: " + reply.Status);
            RobotId = reply.Id;
            Settings = reply.RobotSettings != null ? new Dictionary<string, string>(reply.RobotSettings.SettingsDictionary) : new Dictionary<string, string>();
            OpenFeedbackStream();
        }

        /// <summary>
        /// The robot's geometry as the server resolved it: one PolyMesh per link, the base
        /// first, then one per axis. RobotState.robot_transformations places them.
        /// </summary>
        public async Task<IList<P.PolyMesh>> GetRobotMeshes()
        {
            P.GetRobotDataReply reply = await service.GetRobotDataAsync(new P.GetRobotDataRequest { Id = RobotId }, deadline: Seconds(60));
            if (reply.Status != "OK") throw new PrcException("GetRobotData: " + reply.Status);
            if (reply.RobotData.CustomRobot == null) throw new PrcException("GetRobotData: the server sent no geometry.");
            return reply.RobotData.CustomRobot.Geometry;
        }

        // ------------------------------------------------------------------ tasks and states

        /// <summary>
        /// Sends a task. The server simulates it with the current settings and returns every
        /// sample: joint values, TCP frame, time and alarms. It keeps the simulation, so
        /// RequestState can ask for any point of it.
        /// </summary>
        public async Task<P.SimulationResult> Simulate(P.Task task)
        {
            var request = new P.AddRobotTaskRequest { Id = RobotId, RobotTask = task, RobotSettings = new P.Settings() };
            request.RobotSettings.SettingsDictionary.Add(Settings);
            P.AddRobotTaskReply reply = await service.AddRobotTaskAsync(request, deadline: Seconds(120));
            if (reply.Status != "Processed.") throw new PrcException("AddRobotTask: " + reply.Status);
            return reply.SimulationResultData;
        }

        /// <summary>
        /// Asks for the robot at a point of the simulation: 0 is its start, 1 its end, linear
        /// in time. The answer arrives on the feedback stream (StateReceived), like the states
        /// of the server's own simulation slider; the server's viewport follows as well.
        /// </summary>
        public async Task RequestState(float normalized)
        {
            var request = new P.GetSimulatedRobotStateRequest { Id = RobotId, NormalizedState = normalized, StreamUpdate = true };
            await service.GetSimulatedRobotStateAsync(request, deadline: Seconds(10));
        }

        // ------------------------------------------------------------------ the feedback stream

        void OpenFeedbackStream()
        {
            streamCancel?.Cancel(); // a new setup replaces the robot and its stream
            streamCancel = new CancellationTokenSource();
            AsyncServerStreamingCall<P.RobotFeedback> call = service.SubscribeRobotFeedback(
                new P.SubscribeRobotFeedbackRequest { Id = RobotId }, cancellationToken: streamCancel.Token);
            ReadFeedback(call, streamCancel.Token);
        }

        /// <summary>
        /// Runs for as long as the stream is open. It is started on Unity's main thread, so
        /// every await returns there and the events below are raised there.
        /// </summary>
        async void ReadFeedback(AsyncServerStreamingCall<P.RobotFeedback> call, CancellationToken cancel)
        {
            string reason = "The server closed the connection.";
            try
            {
                while (await call.ResponseStream.MoveNext(cancel))
                {
                    P.RobotFeedback feedback = call.ResponseStream.Current;
                    switch (feedback.DataPackageCase)
                    {
                        case P.RobotFeedback.DataPackageOneofCase.RobotStateData:
                            StateReceived?.Invoke(feedback.RobotStateData);
                            break;
                        case P.RobotFeedback.DataPackageOneofCase.SettingsData:
                            Settings = new Dictionary<string, string>(feedback.SettingsData.SettingsDictionary);
                            SettingsReceived?.Invoke();
                            break;
                        // HeartbeatData arrives every second; this sample needs nothing from it.
                    }
                }
            }
            catch (Exception e)
            {
                reason = e.Message;
            }
            finally
            {
                call.Dispose();
            }
            if (!cancel.IsCancellationRequested) StreamClosed?.Invoke(reason);
        }

        /// <summary>Closes the stream, which removes the robot from the server, and the channel.</summary>
        public void Dispose()
        {
            streamCancel?.Cancel();
            channel?.Dispose();
        }

        static DateTime Seconds(double seconds) => DateTime.UtcNow.AddSeconds(seconds);
    }

    /// <summary>The server answered, but not with what was asked for.</summary>
    public class PrcException : Exception
    {
        public PrcException(string message) : base(message) { }
    }
}
