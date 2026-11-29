using System;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ChainReaction.Editor
{
    /// <summary>
    /// Runs the demo unattended and writes screenshots of each stage: design, build, the
    /// standing run, the topple. Used to check the demo from the command line and to make the
    /// pictures in the README. Needs a running PRC Server.
    ///
    /// Unity.exe -projectPath . -executeMethod ChainReaction.Editor.ChainReactionCapture.Run
    ///           [-captureDir folder] [-captureSpeed 30] [-captureRobot 1] [-captureChecks] [-captureCross] [-captureProgram] [-rebuildScene]
    ///
    /// In batch mode the pictures come from the camera alone; the HUD is only in pictures
    /// taken with the editor window open (without -batchmode). -captureChecks adds checks before
    /// the build: the demo starts without a server and has to find it later, a handle is moved
    /// as a drag would move it, the run is put through the dispenser, the program is saved.
    /// -captureCross moves the handles into a loop before the build, so that the curve crosses
    /// itself and dominoes are carried into dominoes that already stand.
    /// </summary>
    [global::Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class ChainReactionCapture
    {
        const string ActiveKey = "ChainReaction.Capture.Active";
        const string FolderKey = "ChainReaction.Capture.Folder";
        const string SpeedKey = "ChainReaction.Capture.Speed";
        const string RobotKey = "ChainReaction.Capture.Robot";
        const string CrossKey = "ChainReaction.Capture.Cross";
        const string DragKey = "ChainReaction.Capture.Drag";
        const string AddressKey = "ChainReaction.Capture.Address";

        static ChainReactionDirector director;
        static double stageStart;
        static int stage;
        static double playStart = -1;

        public static void Run()
        {
            SessionState.SetString(FolderKey, Path.GetFullPath(Argument("-captureDir") ?? "Captures"));
            SessionState.SetFloat(SpeedKey, float.Parse(Argument("-captureSpeed") ?? "30", CultureInfo.InvariantCulture));
            SessionState.SetInt(RobotKey, int.Parse(Argument("-captureRobot") ?? "0", CultureInfo.InvariantCulture));
            SessionState.SetBool(CrossKey, Array.IndexOf(Environment.GetCommandLineArgs(), "-captureCross") >= 0);
            SessionState.SetBool(DragKey, Array.IndexOf(Environment.GetCommandLineArgs(), "-captureChecks") >= 0);
            SessionState.SetBool(ActiveKey, true);
            if (!File.Exists(ChainReactionSceneBuilder.ScenePath) || Array.IndexOf(Environment.GetCommandLineArgs(), "-rebuildScene") >= 0) ChainReactionSceneBuilder.Create();
            EditorSceneManager.OpenScene(ChainReactionSceneBuilder.ScenePath);
            if (SessionState.GetBool(DragKey, false))
            {
                // The first check: no server answers at first. The scene is not saved.
                var robot = UnityEngine.Object.FindAnyObjectByType<PRC.Unity.PrcRobot>();
                SessionState.SetString(AddressKey, robot.serverAddress);
                robot.serverAddress = "https://127.0.0.1:5999";
            }
            EditorApplication.update += Tick;
            EditorApplication.EnterPlaymode();
        }

        [InitializeOnLoadMethod]
        static void Resume()
        {
            // Entering play mode reloads the scripts; pick the run up again.
            if (SessionState.GetBool(ActiveKey, false)) EditorApplication.update += Tick;
        }

        static void Tick()
        {
            if (!EditorApplication.isPlaying) return;
            double now = EditorApplication.timeSinceStartup;
            if (playStart < 0)
            {
                playStart = stageStart = now;
                director = UnityEngine.Object.FindAnyObjectByType<ChainReactionDirector>();
                Application.runInBackground = true;
                if (Array.IndexOf(Environment.GetCommandLineArgs(), "-captureProgram") >= 0)
                    UnityEngine.Object.FindAnyObjectByType<ChainReactionHud>().SetProgramExpanded(true);
                if (SessionState.GetBool(DragKey, false)) stage = 30;
            }
            if (director == null) { Finish(3, "no director in the scene"); return; }
            if (now - playStart > 240) { Finish(2, "timed out in stage " + stage + ", state " + director.State + ": " + director.Message); return; }
            double elapsed = now - stageStart;

            switch (stage)
            {
                case 30: // nothing listens at the address: the demo has to wait, then find the server
                    if (elapsed < 14) break;
                    Log("no server: demo state " + director.State + ", robot " + director.robot.Status + ", unreachable " + director.robot.ServerUnreachable + ", message '" + director.Message + "'");
                    director.robot.serverAddress = SessionState.GetString(AddressKey, "https://127.0.0.1:5001");
                    stageStart = now;
                    stage = 31;
                    break;
                case 31:
                    if (director.State != DemoState.Design) break;
                    Log("server found " + F(elapsed) + " s after its address was put right");
                    stageStart = now;
                    stage = 0;
                    break;
                case 0: // wait for the robot, then switch if asked to
                    if (director.State != DemoState.Design) break;
                    int robot = SessionState.GetInt(RobotKey, 0);
                    if (robot != director.robotIndex) director.SelectRobot(robot);
                    Next(now);
                    break;
                case 1: // design: move a handle as a drag would and watch the verdicts follow
                    if (director.State != DemoState.Design || !director.CanBuild || elapsed < 1.5) break;
                    if (SessionState.GetBool(CrossKey, false) && !crossed)
                    {
                        // A curve with a loop beside the robot: it crosses itself at about a right angle.
                        crossed = true;
                        var handles = director.path.handles;
                        Vector3 centre = director.robot.transform.position;
                        for (int i = 0; i < handles.Count && i < Loop.Length; i++)
                            handles[i].position = new Vector3(centre.x + Loop[i].x, handles[i].position.y, centre.z + Loop[i].y);
                        Log("cross: the handles now form a loop");
                        stageStart = now;
                        break;
                    }
                    if (!SessionState.GetBool(DragKey, false)) { Next(now); stage = 3; break; }
                    reachableBefore = director.PlaceableCount;
                    Transform handle = director.path.handles[director.path.handles.Count / 2];
                    handleHome = handle.position;
                    handle.position = handleHome + (handleHome - director.robot.transform.position).normalized * 0.55f;
                    Next(now);
                    break;
                case 2:
                    if (elapsed < 1.0 || !director.CanBuild) break;
                    if (taken.Contains("0-overreach"))
                    {
                        if (now - shotTime < 0.4) break;
                        // Next: straight through the dispenser, which PRC knows as an obstacle.
                        Vector3 onDispenser = director.pickPoint.position;
                        onDispenser.y = handleHome.y;
                        director.path.handles[director.path.handles.Count / 2].position = onDispenser;
                        stageStart = now;
                        stage = 20;
                        break;
                    }
                    Log("drag: pulled the middle handle 0.55 m outwards, reachable " + reachableBefore + " -> " + director.PlaceableCount + " of " + director.DominoCount
                        + ", reach check " + F(director.ReachMilliseconds) + " ms, program " + F(director.ProgramMilliseconds) + " ms");
                    ShotOnce("0-overreach");
                    break;
                case 20:
                    if (elapsed < 1.0 || director.PlaceableCount == reachableBefore && elapsed < 3.0) break;
                    if (taken.Contains("0-collision"))
                    {
                        if (now - shotTime < 0.4) break;
                        director.path.handles[director.path.handles.Count / 2].position = handleHome;
                        stageStart = now;
                        stage = 3;
                        break;
                    }
                    Log("obstacle: run moved onto the dispenser, verdicts " + Verdicts());
                    ShotOnce("0-collision");
                    break;
                case 3: // design: wait for the program
                    if (director.State != DemoState.Design || !director.CanBuild || elapsed < 1.5) break;
                    if (statesCompared < 2)
                    {
                        if (statesCompared == 0) CompareStates();
                        break;
                    }
                    string saved = SessionState.GetBool(DragKey, false) ? director.SaveProgram() : null;
                    if (saved != null) Log("saved " + Directory.GetFiles(saved).Length + " file(s) to " + saved + ": " + string.Join(", ", Array.ConvertAll(Directory.GetFiles(saved), Path.GetFileName)));
                    Log("robot: base bottom " + director.robot.BaseBottom.ToString("F3", CultureInfo.InvariantCulture) + " m, robot object at height "
                        + director.robot.transform.position.y.ToString("F3", CultureInfo.InvariantCulture) + " m, lowest link point at "
                        + LowestLinkPoint().ToString("F3", CultureInfo.InvariantCulture) + " m, set up in " + director.robot.SetupRounds + " call(s), "
                        + F(director.robot.SetupMilliseconds) + " ms");
                    Log("design: " + director.DominoCount + " dominoes, " + director.PlaceableCount + " reachable, cycle " + F(director.Program.Result.Time)
                        + " s, reach check " + F(director.ReachMilliseconds) + " ms, program " + F(director.ProgramMilliseconds) + " ms, "
                        + director.Program.Trajectory.SampleCount + " samples, " + director.Program.Result.Code.Length + " characters of code, push reachable "
                        + director.PushReachable + ", verdicts " + Verdicts());
                    Shot("1-design");
                    director.SetBuildSpeed(SessionState.GetFloat(SpeedKey, 30f));
                    director.logEvents = true;
                    director.Build();
                    Next(now);
                    break;
                case 4: // building
                    if (elapsed > 2.0) ShotOnce("2-building");
                    if (now - lastTrace > 1.0)
                    {
                        lastTrace = now;
                        Log("building t+" + F(elapsed) + ": playback " + F(director.playback.Time) + " s, frame " + Time.frameCount + ", dt " + Time.deltaTime.ToString("F3", CultureInfo.InvariantCulture) + ", placed " + director.PlacedCount);
                    }
                    if (!disturbed)
                    {
                        foreach (Domino domino in director.Dominoes)
                        {
                            if (domino == null || domino.Body.isKinematic || domino.Tilt < 3f) continue;
                            disturbed = true;
                            Log("building: domino " + domino.index + " is the first to be pushed, with " + director.PlacedCount + " placed; the gripper "
                                + (director.gripper.Held != null ? "holds domino " + director.gripper.Held.index + ", its TCP " + (director.gripper.tcp.position.y * 1000f).ToString("F0", CultureInfo.InvariantCulture) + " mm above the floor" : "is empty"));
                            break;
                        }
                    }
                    if (CountFallen() > fallenInBuild)
                    {
                        fallenInBuild = CountFallen();
                        Log("building: " + fallenInBuild + " down with " + director.PlacedCount + " placed, the gripper " + (director.gripper.Held != null ? "holds domino " + director.gripper.Held.index : "is empty"));
                        if (fallenInBuild >= 2) ShotOnce("2-knocked");
                    }
                    if (director.State != DemoState.Standing) break;
                    Log("poses: " + director.playback.StateCount + " robot states from the server, "
                        + director.playback.StateMilliseconds.ToString("F2", CultureInfo.InvariantCulture) + " ms each");
                    Log("standing: placed " + director.PlacedCount + ", fallen during the build " + CountFallen() + ", tilts " + Tilts(8));
                    Next(now);
                    break;
                case 5: // let the dominoes settle, then topple
                    if (elapsed < 1.5) break;
                    Shot("3-standing");
                    director.Topple();
                    Next(now);
                    break;
                case 6: // the push
                    if (!director.PushUnderWay && director.State == DemoState.Toppling) break;
                    Next(now);
                    break;
                case 7:
                    if (elapsed > 0.6) ShotOnce("4-topple");
                    if (elapsed > 2.5) ShotOnce("5-wave");
                    if (now - lastTrace > 0.4 && elapsed < 6)
                    {
                        lastTrace = now;
                        Log("t+" + F(elapsed) + " tilt of the first dominoes: " + Tilts(8) + " | playback " + F(director.playback.Time) + "/" + F(director.playback.Duration) + " timeScale " + F(Time.timeScale));
                    }
                    if (elapsed < 14 && (director.State != DemoState.Done || director.FallenCount < director.PlacedCount)) break;
                    Log("done: fallen " + director.FallenCount + " of " + director.PlacedCount + ", state " + director.State);
                    Shot("6-done");
                    director.ResetScene();
                    Next(now);
                    break;
                case 8: // reset: the dominoes go, the robot is back at home and a new program is there
                    if (director.State != DemoState.Design || !director.CanBuild)
                    {
                        if (elapsed > 20) Finish(4, "the reset did not come back to a program, state " + director.State);
                        break;
                    }
                    float off = 0f;
                    float[] home = director.Robot.homeAxes, shown = director.robotView.AxisValues;
                    for (int i = 0; i < home.Length && i < shown.Length; i++) off = Mathf.Max(off, Mathf.Abs(Mathf.DeltaAngle(home[i], shown[i])));
                    Log("reset: design again after " + F(elapsed) + " s with " + director.Dominoes.Count + " dominoes in the scene, robot within "
                        + off.ToString("F3", CultureInfo.InvariantCulture) + " deg of home, " + director.PlaceableCount + " of " + director.DominoCount + " reachable");
                    Finish(0, "complete");
                    break;
            }
        }

        static int statesCompared; // 0 not started, 1 running, 2 done

        /// <summary>
        /// The server's robot states against the samples of the result it sent: the same time
        /// has to give the same joint values, or playback from the server would not be the
        /// motion the cues were timed on.
        /// </summary>
        static async void CompareStates()
        {
            statesCompared = 1;
            try
            {
                PRC.Unity.PrcTrajectory trajectory = director.Program.Trajectory;
                float worst = 0f, worstTime = 0f;
                int compared = 0, missing = 0;
                var watch = System.Diagnostics.Stopwatch.StartNew();
                for (int n = 0; n < 60; n++)
                {
                    PRC.Core.Classes.SimulationResultUnit unit = trajectory[(int)((trajectory.SampleCount - 1) * (n / 59.0))];
                    PRC.Core.Primitives.RobotState state = await director.robot.GetStateAsync(unit.Time / trajectory.Duration);
                    if (state == null) { missing++; continue; }
                    compared++;
                    float[] values = state.AxisPosition.AxisValues;
                    for (int a = 0; a < values.Length && a < unit.AxisValues.Length; a++)
                    {
                        float difference = Mathf.Abs(Mathf.DeltaAngle(values[a], unit.AxisValues[a]));
                        if (difference > worst) { worst = difference; worstTime = unit.Time; }
                    }
                }
                Log("server states: " + compared + " compared with the result's samples, " + missing + " without an answer, largest joint difference "
                    + worst.ToString("F4", CultureInfo.InvariantCulture) + " deg at " + F(worstTime) + " s of " + F(trajectory.Duration) + " s, "
                    + (watch.Elapsed.TotalMilliseconds / 60).ToString("F2", CultureInfo.InvariantCulture) + " ms per state");
            }
            catch (Exception e)
            {
                Log("server states: failed, " + e.Message);
            }
            statesCompared = 2;
        }

        static double lastTrace;
        static bool crossed, disturbed;

        // Handle positions of -captureCross, metres from the robot (x forward, y to its side).
        static readonly Vector2[] Loop =
        {
            new Vector2(0.55f, 0.30f), new Vector2(0.30f, 0.65f), new Vector2(-0.10f, 0.75f), new Vector2(-0.30f, 0.50f),
            new Vector2(-0.05f, 0.45f), new Vector2(0.12f, 0.90f), new Vector2(0.40f, 0.85f)
        };
        static int fallenInBuild;
        static int reachableBefore;
        static Vector3 handleHome;
        static readonly System.Collections.Generic.HashSet<string> taken = new System.Collections.Generic.HashSet<string>();

        static double shotTime;

        static void ShotOnce(string name)
        {
            if (!taken.Add(name)) return;
            shotTime = EditorApplication.timeSinceStartup;
            Shot(name);
        }

        static string Verdicts()
        {
            return "ok " + director.CountVerdict(PRC.Unity.PrcVerdict.Ok) + ", singular " + director.CountVerdict(PRC.Unity.PrcVerdict.Singularity)
                + ", collision " + director.CountVerdict(PRC.Unity.PrcVerdict.Collision) + ", out of reach " + director.CountVerdict(PRC.Unity.PrcVerdict.OutOfReach)
                + ", not planned " + director.CountVerdict(PRC.Unity.PrcVerdict.NotPlanned);
        }

        static string Tilts(int count)
        {
            var text = new System.Text.StringBuilder();
            for (int i = 0; i < count && i < director.Dominoes.Count; i++)
            {
                Domino domino = director.Dominoes[i];
                if (domino == null) continue;
                text.Append(F(domino.Tilt)).Append(domino.Body.isKinematic ? "k" : "").Append(domino.Body.IsSleeping() ? "s " : " ");
            }
            return text.ToString();
        }

        static void Next(double now)
        {
            stage++;
            stageStart = now;
        }

        static int CountFallen()
        {
            int fallen = 0;
            foreach (Domino domino in director.Dominoes)
                if (domino != null && domino.Tilt > 45f) fallen++;
            return fallen;
        }

        /// <summary>World height of the lowest point of the robot's links: zero for a robot that stands on the floor.</summary>
        static float LowestLinkPoint()
        {
            float lowest = float.MaxValue;
            foreach (Transform link in director.robotView.Links)
                foreach (MeshRenderer renderer in link.GetComponentsInChildren<MeshRenderer>())
                    lowest = Mathf.Min(lowest, renderer.bounds.min.y);
            return lowest;
        }

        /// <summary>Renders the main camera into a PNG. Independent of any editor window.</summary>
        static void Shot(string name)
        {
            try
            {
                string folder = SessionState.GetString(FolderKey, "Captures");
                Directory.CreateDirectory(folder);
                string path = Path.Combine(folder, name + ".png");
                if (!Application.isBatchMode)
                {
                    ScreenCapture.CaptureScreenshot(path);
                    Log("screenshot (game view) " + path);
                    return;
                }
                Camera camera = Camera.main;
                var target = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32);
                RenderTexture previous = camera.targetTexture;
                camera.targetTexture = target;
                camera.Render();
                camera.targetTexture = previous;
                RenderTexture.active = target;
                var image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                image.Apply();
                RenderTexture.active = null;
                File.WriteAllBytes(path, image.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(image);
                target.Release();
                Log("screenshot " + path);
            }
            catch (Exception e)
            {
                Log("screenshot failed: " + e.Message);
            }
        }

        static void Finish(int code, string reason)
        {
            Log("finished: " + reason);
            SessionState.SetBool(ActiveKey, false);
            EditorApplication.update -= Tick;
            EditorApplication.Exit(code);
        }

        static void Log(string text)
        {
            Debug.Log("[Capture] " + text);
        }

        static string F(double value)
        {
            return value.ToString("F1", CultureInfo.InvariantCulture);
        }

        static string Argument(string name)
        {
            string[] arguments = Environment.GetCommandLineArgs();
            for (int i = 0; i < arguments.Length - 1; i++)
                if (arguments[i] == name) return arguments[i + 1];
            return null;
        }
    }
}
