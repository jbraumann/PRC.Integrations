using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using Debug = UnityEngine.Debug;
using P = PRC.GRPC;

namespace PrcBasic
{
    /// <summary>
    /// The sample from start to end. Read it top to bottom:
    ///
    ///   1. Connect      find the server and the KUKA robots it knows
    ///   2. UseRobot     set one up and build it from the server's meshes
    ///   3. Simulate     send the points as a task, draw the path the server simulated
    ///   4. ShowAt       ask the server for the robot at a point of that simulation
    ///
    /// Whatever the server sends on its own is taken as it comes: a robot state moves the
    /// robot and the slider (the server's own simulation slider does this too), and changed
    /// settings make the toolpath simulate again.
    /// </summary>
    public class BasicApp : MonoBehaviour
    {
        public string serverAddress = "https://127.0.0.1:5001";

        [Tooltip("The robot selected at start, as a preset class of PRC.Library.")]
        public string startRobot = "KUKA.KUKA_KR610R11002";

        [Tooltip("Distance from the flange to the pen's tip, the TCP, in metres.")]
        public float penLength = 0.15f;

        public RobotView robotView;
        public Toolpath toolpath;
        public PointHandles points;
        public Hud hud;

        PrcServer server;
        List<P.RobotPreset> robots = new List<P.RobotPreset>();
        P.SimulationResult simulation;
        bool robotReady;
        bool simulating, simulateAgain;
        bool asking;
        float? nextPosition;
        bool playing;
        float playhead;

        void Start()
        {
            points.Moved += Simulate;
            hud.RobotChosen += ChooseRobot;
            hud.PositionChosen += position => { Pause(); ShowAt(position); };
            hud.PlayClicked += TogglePlay;
            _ = Connect();
        }

        void OnDestroy()
        {
            server?.Dispose(); // closing the stream removes the robot from the server
        }

        // ------------------------------------------------------------------ 1. connect

        /// <summary>Connects and lists the KUKA robots; tries again every few seconds until a server answers.</summary>
        async Task Connect()
        {
            for (int attempt = 1; this != null; attempt++)
            {
                hud.SetStatus("Connecting to " + serverAddress, Hud.Status.Busy);
                server?.Dispose();
                server = new PrcServer();
                server.StateReceived += OnServerState;
                server.SettingsReceived += OnServerSettings;
                server.StreamClosed += OnStreamClosed;
                try
                {
                    await server.Connect(serverAddress);
                    robots = (await server.ListRobots()).Where(r => r.Vendor == "KUKA" && r.AxisCount == 6).ToList();
                    int start = Math.Max(0, robots.FindIndex(r => r.PresetRobotClass == startRobot));
                    hud.SetRobots(robots.Select(r => r.Name).ToList(), start);
                    await UseRobot(start);
                    return;
                }
                catch (PrcException e)
                {
                    hud.SetStatus(e.Message, Hud.Status.Error); // the server answered, but refused
                    return;
                }
                catch (Exception e)
                {
                    hud.SetStatus("No PRC Server at " + serverAddress + ". Trying again.", Hud.Status.Error);
                    if (attempt == 1) Debug.LogWarning("[PRC Basic] " + e.Message);
                }
                await Task.Delay(3000);
            }
        }

        void OnStreamClosed(string reason)
        {
            robotReady = false;
            Pause();
            Debug.LogWarning("[PRC Basic] Feedback stream closed: " + reason);
            _ = Connect();
        }

        // ------------------------------------------------------------------ 2. the robot

        async void ChooseRobot(int index)
        {
            try
            {
                await UseRobot(index);
            }
            catch (Exception e)
            {
                hud.SetStatus(e.Message, Hud.Status.Error);
            }
        }

        /// <summary>Sets the robot up on the server and builds it from the meshes the server sends.</summary>
        async Task UseRobot(int index)
        {
            P.RobotPreset robot = robots[index];
            robotReady = false;
            Pause();
            hud.SetStatus("Setting up " + robot.Name, Hud.Status.Busy);
            await server.SetupRobot(robot.PresetRobotClass, penLength);
            robotView.Build(await server.GetRobotMeshes());
            robotReady = true;
            hud.SetStatus(robot.Name + " on the PRC Server", Hud.Status.Ok);
            Simulate();
        }

        // ------------------------------------------------------------------ 3. simulate

        /// <summary>
        /// Sends the points as a task and draws what the server simulated. Called whenever a
        /// point moves: while an answer is outstanding, the newest points wait for it.
        /// </summary>
        async void Simulate()
        {
            if (!robotReady) return;
            if (simulating)
            {
                simulateAgain = true;
                return;
            }
            simulating = true;
            try
            {
                do
                {
                    simulateAgain = false;
                    var watch = Stopwatch.StartNew();
                    simulation = await server.Simulate(toolpath.BuildTask(points.Positions()));
                    toolpath.Show(simulation);
                    hud.SetResult(simulation.IsValid, simulation.Time, watch.Elapsed.TotalMilliseconds);
                }
                while (simulateAgain && robotReady);
                ShowAt(hud.Position); // the robot, in the new simulation
            }
            catch (Exception e)
            {
                hud.SetStatus(e.Message, Hud.Status.Error);
            }
            finally
            {
                simulating = false;
            }
        }

        /// <summary>The server's settings changed (its Settings page): simulate again with them.</summary>
        void OnServerSettings()
        {
            Simulate();
        }

        // ------------------------------------------------------------------ 4. the robot in the simulation

        /// <summary>
        /// Asks the server for the robot at a point of the simulation, 0 to 1. The answer comes
        /// on the feedback stream (OnServerState). One question at a time; meanwhile only the
        /// newest is kept.
        /// </summary>
        async void ShowAt(float position)
        {
            if (!robotReady || simulation == null) return;
            nextPosition = position;
            if (asking) return;
            asking = true;
            try
            {
                while (nextPosition.HasValue && robotReady)
                {
                    float next = nextPosition.Value;
                    nextPosition = null;
                    await server.RequestState(next);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[PRC Basic] " + e.Message);
            }
            finally
            {
                asking = false;
            }
        }

        /// <summary>A robot state from the server, asked for here or by the server's own slider.</summary>
        void OnServerState(P.RobotState state)
        {
            robotView.Show(state);
            hud.SetPosition(state.ToolpathIndex);
        }

        // ------------------------------------------------------------------ playback

        void TogglePlay()
        {
            if (playing)
            {
                Pause();
                return;
            }
            playhead = hud.Position >= 0.999f ? 0f : hud.Position;
            playing = true;
            hud.SetPlaying(true);
        }

        void Pause()
        {
            playing = false;
            hud.SetPlaying(false);
        }

        /// <summary>Plays in real time: the simulation's time is the time the real robot would take.</summary>
        void Update()
        {
            if (!playing || simulation == null || simulation.Time <= 0f) return;
            playhead = Mathf.Min(1f, playhead + Time.deltaTime / simulation.Time);
            ShowAt(playhead);
            if (playhead >= 1f) Pause();
        }
    }
}
