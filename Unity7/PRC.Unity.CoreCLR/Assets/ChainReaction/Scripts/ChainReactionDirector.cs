using System;
using System.Collections.Generic;
using System.IO;
using PRC.Core.Classes;
using PRC.Unity;
using UnityEngine;

namespace ChainReaction
{
    public enum DemoState
    {
        /// <summary>Waiting for the PRC Server.</summary>
        Connecting,
        /// <summary>The curve can be edited; PRC checks it on every change.</summary>
        Design,
        /// <summary>The robot places the dominoes.</summary>
        Building,
        /// <summary>All dominoes stand; the robot waits before the push.</summary>
        Standing,
        /// <summary>The robot pushes, physics takes over.</summary>
        Toppling,
        Done
    }

    /// <summary>A robot the demo can switch to, with what differs between manufacturers.</summary>
    [Serializable]
    public class RobotOption
    {
        public string label = "KUKA LBR iisy 6-11";
        public string preset = "KUKA.KUKA_LBR611R1300";
        public string driver = "KUKA.KSS_KRL_Driver";
        public string language = "KRL";

        [Tooltip("Home position in degrees, in the manufacturer's joint convention.")]
        public float[] homeAxes = { 0f, -90f, 90f, 0f, 60f, 0f };

        [Tooltip("The gripper's signal as the controller names it.")]
        public string gripperOutput = "$OUT[1]";

        [Tooltip("Arm configuration for Cartesian targets. Empty is the solver's default, which on a UR folds the elbow below the base.")]
        public string posture = "";

        [Tooltip("Driver settings for this robot, on top of the ones set on the PrcRobot.")]
        public List<PrcSetting> settings = new List<PrcSetting>();
    }

    /// <summary>
    /// Runs the demo: keeps the plan in step with the curve, plays the build, and connects the
    /// program's gripper output and the robot's push to the physics scene.
    /// </summary>
    public class ChainReactionDirector : MonoBehaviour
    {
        [Header("Scene")]
        public PrcRobot robot;
        public PrcRobotView robotView;
        public PrcPlayback playback;
        public DominoPath path;
        public DominoGripper gripper;
        public ReachGhosts ghosts;
        [Tooltip("Where the dispenser presents a domino: its foot point; forward is the domino's thickness direction.")]
        public Transform pickPoint;
        public Transform dominoRoot;

        [Header("Dominoes")]
        public DominoShape shape = new DominoShape();
        public Material dominoMaterial;
        public PhysicsMaterial dominoPhysics;
        public Gradient dominoColors;

        [Header("Program")]
        public DominoPlanner planner = new DominoPlanner();
        public List<RobotOption> robots = new List<RobotOption> { new RobotOption() };
        public int robotIndex;

        [Header("Playback")]
        [Range(1f, 20f)] public float buildSpeed = 8f;
        [Tooltip("Seconds without a change of the curve before the full program is requested.")]
        public float programDelay = 0.25f;

        [Tooltip("Seconds between attempts to reach a PRC Server that does not answer.")]
        public float reconnectInterval = 3f;

        [Header("Physics")]
        public float fixedTimestep = 0.005f;

        [Header("Diagnostics")]
        [Tooltip("Write every gripper event of the build to the console.")]
        public bool logEvents;

        // ---- what the HUD shows
        public DemoState State { get; private set; } = DemoState.Connecting;
        public RobotOption Robot => robots[Mathf.Clamp(robotIndex, 0, robots.Count - 1)];
        public int DominoCount => poses.Count;
        public int PlaceableCount => placeable.Count;
        public int PlacedCount { get; private set; }
        public int FallenCount { get; private set; }
        public bool PickReachable { get; private set; } = true;
        public double ReachMilliseconds { get; private set; }
        public double ProgramMilliseconds { get; private set; }
        public PrcPlan Program { get; private set; }
        public bool ProgramIsCurrent { get; private set; }
        public string Message { get; private set; } = "";
        public bool PushReachable { get; private set; }
        public IReadOnlyList<Domino> Dominoes => dominoes;

        /// <summary>How many of the planned dominoes PRC gave this verdict.</summary>
        public int CountVerdict(PrcVerdict verdict)
        {
            int count = 0;
            foreach (PrcVerdict item in verdicts)
                if (item == verdict) count++;
            return count;
        }

        /// <summary>Raised when a new program arrived (its code may have changed).</summary>
        public event Action ProgramChanged;

        readonly List<DominoPose> poses = new List<DominoPose>();
        readonly List<int> placeable = new List<int>();
        readonly List<Domino> dominoes = new List<Domino>();
        PrcVerdict[] verdicts = new PrcVerdict[0];
        BuildRequest request;
        Domino waiting;          // at the dispenser
        int nextStep;
        bool reachDirty, programDirty;
        bool reachBusy, programBusy;
        float lastChange;
        float previousFixedTimestep;
        float pushContactTime;
        float nextReconnect;
        int sceneVersion;
        List<PrcSetting> sceneSettings;

        void Awake()
        {
            previousFixedTimestep = Time.fixedDeltaTime;
            Time.fixedDeltaTime = fixedTimestep;
            ApplyRobotOption();
        }

        void OnEnable()
        {
            robot.Preparing += OnRobotPreparing;
            robotView.Built += OnRobotBuilt;
            robot.StatusChanged += OnRobotStatus;
            path.Changed += OnPathChanged;
            playback.Finished += OnPlaybackFinished;
        }

        void OnDisable()
        {
            robot.Preparing -= OnRobotPreparing;
            robotView.Built -= OnRobotBuilt;
            robot.StatusChanged -= OnRobotStatus;
            path.Changed -= OnPathChanged;
            playback.Finished -= OnPlaybackFinished;
        }

        void OnDestroy()
        {
            Time.fixedDeltaTime = previousFixedTimestep;
        }

        // ------------------------------------------------------------------ robot

        void ApplyRobotOption()
        {
            robot.robotPreset = Robot.preset;
            robot.driver = Robot.driver;
            robotView.initialAxisValues = Robot.homeAxes;
            planner.posture = Robot.posture;

            // The settings of the scene's PrcRobot apply to every robot; each robot adds its own.
            if (sceneSettings == null) sceneSettings = new List<PrcSetting>(robot.settingOverrides);
            robot.settingOverrides = new List<PrcSetting>(sceneSettings);
            robot.settingOverrides.AddRange(Robot.settings);
        }

        /// <summary>Switches to another robot of the list: a new setup, then a new plan.</summary>
        public async void SelectRobot(int index)
        {
            if (index == robotIndex || index < 0 || index >= robots.Count) return;
            if (State == DemoState.Building || State == DemoState.Toppling) return;
            ClearScene();
            playback.Load(null);
            robotIndex = index;
            ApplyRobotOption();
            State = DemoState.Connecting;
            Program = null;
            ProgramChanged?.Invoke();
            await robot.SetupAsync();
        }

        /// <summary>
        /// A setup is under way and the robot's shape is known: stand its base on the floor.
        /// This has to happen before PRC is sent the dispenser, which it gets in the robot's
        /// coordinates. A robot lifted afterwards would have the dispenser too high in PRC.
        /// </summary>
        void OnRobotPreparing(PrcRobot _)
        {
            Vector3 position = robot.transform.position;
            position.y = path.transform.position.y - robot.BaseBottom;
            robot.transform.position = position;
        }

        /// <summary>The robot is set up, its links exist and stand at home: plan.</summary>
        void OnRobotBuilt(PrcRobotView _)
        {
            State = DemoState.Design;
            Message = "";
            Relayout();
        }

        void OnRobotStatus(PrcRobot _)
        {
            if (robot.Status == PrcRobotStatus.Failed)
            {
                State = DemoState.Connecting;
                // The client's own message for a refused connection is a gRPC status dump.
                Message = robot.ServerUnreachable ? "No answer from " + robot.serverAddress + ". Trying again." : robot.StatusMessage;
                nextReconnect = Time.unscaledTime + reconnectInterval;
            }
        }

        // ------------------------------------------------------------------ planning

        void OnPathChanged()
        {
            if (State == DemoState.Design || State == DemoState.Connecting) Relayout();
        }

        /// <summary>Lays the dominoes out along the curve again and asks PRC about them.</summary>
        public void Relayout()
        {
            path.GetPoses(shape.spacing, poses);
            if (verdicts.Length != poses.Count) verdicts = new PrcVerdict[poses.Count];
            ghosts.Layout(poses, shape);
            for (int i = 0; i < poses.Count; i++)
            {
                verdicts[i] = PrcVerdict.NotPlanned;
                ghosts.SetVerdict(i, PrcVerdict.NotPlanned);
            }
            placeable.Clear();
            reachDirty = true;
            programDirty = true;
            ProgramIsCurrent = false;
            lastChange = Time.unscaledTime;
        }

        void Update()
        {
            if (State == DemoState.Design && robot.IsReady)
            {
                if (reachDirty && !reachBusy) CheckReach();
                else if (programDirty && !reachDirty && !reachBusy && !programBusy && Time.unscaledTime - lastChange >= programDelay) RequestProgram();
            }
            if (State == DemoState.Toppling || State == DemoState.Done) CountFallen();

            // Keep trying while no server answers, so the demo starts when one comes up.
            if (robot.Status == PrcRobotStatus.Failed && robot.ServerUnreachable && Time.unscaledTime >= nextReconnect)
            {
                nextReconnect = float.MaxValue;
                _ = robot.SetupAsync();
            }
        }

        async void CheckReach()
        {
            reachDirty = false;
            reachBusy = true;
            try
            {
                ReachRequest reach = planner.BuildReachTask(robot, poses, shape, gripper, pickPoint);
                int count = poses.Count;
                PrcPlan plan = await robot.PlanAsync(reach.Task, "reach");
                if (this == null || plan.Superseded || !plan.Success || count != poses.Count || State != DemoState.Design) return;

                ReachMilliseconds = plan.Milliseconds;
                PrcTrajectory result = plan.Trajectory;
                PickReachable = result.GetTargetVerdict(reach.PickId) != PrcVerdict.OutOfReach;
                placeable.Clear();
                for (int i = 0; i < count; i++)
                {
                    PrcVerdict place = result.GetTargetVerdict(reach.PlaceIds[i]);
                    PrcVerdict approach = result.GetTargetVerdict(reach.ApproachIds[i]);
                    verdicts[i] = place > approach ? place : approach;
                    ghosts.SetVerdict(i, verdicts[i]);
                    if (verdicts[i] == PrcVerdict.Ok || verdicts[i] == PrcVerdict.Singularity) placeable.Add(i);
                }
                Message = PickReachable ? "" : "Dispenser out of reach.";
            }
            catch (Exception e)
            {
                Debug.LogException(e, this);
            }
            finally
            {
                reachBusy = false;
            }
        }

        async void RequestProgram()
        {
            programDirty = false;
            programBusy = true;
            try
            {
                if (!PickReachable || placeable.Count == 0)
                {
                    Program = null;
                    request = null;
                    ProgramChanged?.Invoke();
                    return;
                }
                BuildRequest build = planner.BuildProgram(robot, poses, placeable, shape, gripper, pickPoint, Robot.homeAxes, Robot.gripperOutput, true);
                PrcPlan plan = await robot.PlanAsync(build.Task, "program");
                if (this == null || plan.Superseded || programDirty || State != DemoState.Design) return;
                if (!plan.Success)
                {
                    Message = plan.Message;
                    return;
                }

                // A robot that cannot get behind the first domino gets a program without the
                // push; Topple then tips the domino over without the robot.
                bool pushReachable = true;
                foreach (string id in build.PushIds)
                {
                    PrcVerdict verdict = plan.Trajectory.GetVerdict(id);
                    if (verdict == PrcVerdict.OutOfReach || verdict == PrcVerdict.Collision || verdict == PrcVerdict.NotPlanned) pushReachable = false;
                }
                if (!pushReachable)
                {
                    build = planner.BuildProgram(robot, poses, placeable, shape, gripper, pickPoint, Robot.homeAxes, Robot.gripperOutput, false);
                    plan = await robot.PlanAsync(build.Task, "program");
                    if (this == null || plan.Superseded || programDirty || State != DemoState.Design) return;
                    if (!plan.Success)
                    {
                        Message = plan.Message;
                        return;
                    }
                }
                request = build;
                Program = plan;
                ProgramMilliseconds = plan.Milliseconds;
                ProgramIsCurrent = true;
                PushReachable = pushReachable && build.PushId != null;
                ProgramChanged?.Invoke();
            }
            catch (Exception e)
            {
                Debug.LogException(e, this);
            }
            finally
            {
                programBusy = false;
            }
        }

        // ------------------------------------------------------------------ building

        public bool CanBuild => State == DemoState.Design && ProgramIsCurrent && Program != null && request != null && request.Steps.Count > 0;

        /// <summary>Starts the robot on the current program.</summary>
        public void Build()
        {
            if (!CanBuild) return;
            if (robot.ServerPlan != Program)
            {
                // The robot's poses come from the server, which answers for the task it
                // planned last. That is not this program any more: ask for it again.
                ProgramIsCurrent = false;
                programDirty = true;
                return;
            }
            ClearDominoes();
            PrcTrajectory trajectory = Program.Trajectory;
            playback.Load(Program);
            nextStep = 0;
            PlacedCount = 0;
            FallenCount = 0;

            foreach (BuildRequest.Step step in request.Steps)
            {
                if (trajectory.TryGetSpan(step.PickId, out PrcTrajectory.Span pick)) playback.AddCue(pick.End, GripNext);
                if (trajectory.TryGetSpan(step.PlaceId, out PrcTrajectory.Span place)) playback.AddCue(place.End, ReleaseHeld);
            }
            if (trajectory.TryGetSpan(request.WaitId, out PrcTrajectory.Span wait)) playback.AddCue(wait.End, WaitForTopple);
            pushContactTime = request.PushId != null && trajectory.TryGetSpan(request.PushId, out PrcTrajectory.Span push) ? push.Start : float.MaxValue;
            if (logEvents)
            {
                trajectory.TryGetSpan(request.Steps[0].PickId, out PrcTrajectory.Span firstPick);
                trajectory.TryGetSpan(request.Steps[0].PlaceId, out PrcTrajectory.Span firstPlace);
                Log("build: " + request.Steps.Count + " steps, duration " + trajectory.Duration + " s, first pick " + firstPick.Start + ".." + firstPick.End
                    + " s, first place " + firstPlace.Start + ".." + firstPlace.End + " s, wait at " + wait.End + " s, push from " + pushContactTime + " s");
            }

            PresentNext();
            State = DemoState.Building;
            playback.speed = buildSpeed;
            playback.Play();
        }

        public void SetBuildSpeed(float speed)
        {
            buildSpeed = speed;
            if (State == DemoState.Building) playback.speed = speed;
        }

        /// <summary>Puts the next domino on the dispenser.</summary>
        void PresentNext()
        {
            if (nextStep >= request.Steps.Count) return;
            int index = request.Steps[nextStep].Index;
            Domino domino = Domino.Create(shape, dominoMaterial, dominoPhysics, dominoRoot);
            domino.index = index;
            domino.name = "Domino " + index;
            float u = poses.Count > 1 ? index / (float)(poses.Count - 1) : 0f;
            if (dominoColors != null)
            {
                var block = new MaterialPropertyBlock();
                block.SetColor("_BaseColor", dominoColors.Evaluate(u));
                domino.Visual.SetPropertyBlock(block);
            }
            DominoPose pose = poses[index];
            domino.StandingPose = new Pose(
                pose.position + Vector3.up * (shape.height * 0.5f + planner.placeGap),
                Quaternion.LookRotation(pose.tangent, Vector3.up));
            domino.Freeze(new Pose(pickPoint.position + Vector3.up * (shape.height * 0.5f), Quaternion.LookRotation(pickPoint.forward, Vector3.up)), false);
            dominoes.Add(domino);
            waiting = domino;
        }

        void GripNext()
        {
            if (logEvents && waiting != null)
                Log("grip domino " + waiting.index + " at " + playback.Time + " s, TCP " + gripper.tcp.position + ", domino " + waiting.transform.position);
            gripper.Grab(waiting);
            waiting = null;
        }

        void ReleaseHeld()
        {
            Vector3 tcpAtRelease = gripper.tcp.position;
            Domino domino = gripper.Release(dominoRoot);
            if (domino != null)
            {
                ghosts.SetVisible(domino.index, false);
                PlacedCount++;
                if (logEvents) Log("release domino " + domino.index + " at " + playback.Time + " s, TCP " + tcpAtRelease + ", domino now " + domino.transform.position);
            }
            else if (logEvents)
            {
                Log("release at " + playback.Time + " s without a domino in the gripper");
            }
            nextStep++;
            PresentNext();
        }

        void WaitForTopple()
        {
            playback.Pause();
            State = DemoState.Standing;
            if (logEvents) Log("standing at " + playback.Time + " s");
        }

        void Log(string text)
        {
            Debug.Log("[Chain Reaction] " + text, this);
        }

        // ------------------------------------------------------------------ toppling

        /// <summary>Lets the robot push the first domino.</summary>
        public void Topple()
        {
            if (State != DemoState.Standing) return;
            State = DemoState.Toppling;
            playback.speed = 1f;
            if (PushReachable)
            {
                playback.Play();
            }
            else if (dominoes.Count > 0)
            {
                // The push is out of reach for this robot: tip the domino by hand instead.
                Domino first = dominoes[0];
                first.Body.AddForceAtPosition(first.transform.forward * 0.02f, first.transform.position + Vector3.up * shape.height * 0.4f, ForceMode.Impulse);
                State = DemoState.Done;
            }
        }

        void OnPlaybackFinished(PrcPlayback _)
        {
            if (State == DemoState.Toppling) State = DemoState.Done;
        }

        void CountFallen()
        {
            int fallen = 0;
            foreach (Domino domino in dominoes)
                if (domino != null && !domino.Body.isKinematic && domino.Tilt > 45f) fallen++;
            FallenCount = fallen;
        }

        /// <summary>The domino furthest along the run that has started to fall, for the camera.</summary>
        public bool TryGetWaveFront(out Vector3 position)
        {
            position = default;
            Domino front = null;
            foreach (Domino domino in dominoes)
            {
                if (domino == null || domino.Body.isKinematic || domino.Tilt < 20f) continue;
                if (front == null || domino.index > front.index) front = domino;
            }
            if (front == null) return false;
            position = front.transform.position;
            return true;
        }

        /// <summary>True from the moment the pusher is about to touch the first domino.</summary>
        public bool PushUnderWay => State == DemoState.Toppling && playback.Time >= pushContactTime;

        // ------------------------------------------------------------------ reset and export

        /// <summary>Back to the drawing board: removes the dominoes and sends the robot home.</summary>
        public async void ResetScene()
        {
            ClearScene();
            playback.Load(null);
            if (!robot.IsReady) return;

            // Nothing is planned until the robot is shown at home: with the server as pose
            // source that is a task of its own, and the next one would replace it.
            int version = sceneVersion;
            State = DemoState.Connecting;
            try
            {
                await robotView.ShowAxisValuesAsync(Robot.homeAxes);
            }
            catch (Exception e)
            {
                Debug.LogException(e, this);
            }
            if (this == null || version != sceneVersion || !robot.IsReady) return;
            robotView.SetAlarms(null);
            State = DemoState.Design;
            Relayout();
        }

        /// <summary>Stops the playback and removes the dominoes.</summary>
        void ClearScene()
        {
            sceneVersion++;
            playback.Pause();
            gripper.Release(dominoRoot);
            ClearDominoes();
            PlacedCount = 0;
            FallenCount = 0;
        }

        void ClearDominoes()
        {
            foreach (Domino domino in dominoes)
                if (domino != null) Destroy(domino.gameObject);
            dominoes.Clear();
            waiting = null;
        }

        /// <summary>Writes the generated program files to a folder and returns it; null without a program.</summary>
        public string SaveProgram()
        {
            if (Program == null || Program.Result == null) return null;
            string folder = Path.Combine(Application.persistentDataPath, "Programs");
            Directory.CreateDirectory(folder);
            SimulationResult result = Program.Result;
            if (result.Files != null && result.Files.Count > 0)
            {
                foreach (ProgramFile file in result.Files) File.WriteAllText(Path.Combine(folder, file.Name), file.Content);
            }
            else
            {
                File.WriteAllText(Path.Combine(folder, "ChainReaction.txt"), result.Code ?? "");
            }
            return folder;
        }
    }
}
