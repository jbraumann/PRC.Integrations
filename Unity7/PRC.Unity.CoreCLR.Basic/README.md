# PRC Basic: Parametric Robot Control in Unity, as small as it gets

Drag a few points; the PRC Server turns them into a robot program (a PTP motion to the first
point, LIN motions through the others), simulates it, and Unity shows the result. Everything
robot-related happens on the server: the list of robots, their geometry, the kinematics, the
simulation and every pose of the robot. Unity only draws what the server sends.

## Run it

1. Start the PRC Server (it listens on `https://127.0.0.1:5001`).
2. Open this project in Unity 7000.0.0a22 and open `Assets/PRC Basic/PRC Basic.unity`.
3. Press Play. Without a server the sample waits and tries again every three seconds.

| Do | What happens |
|---|---|
| Drag a point (left mouse button) | The server simulates the new toolpath; the path and the cycle time update. Hold Shift to move the point up and down |
| Choose a robot | The server sets it up and sends its meshes; the same points are simulated with it |
| Move the slider | Unity asks the server for the robot at that point of the simulation |
| Play | The same, every frame, in real time |
| Use the PRC Server's own simulation slider | The robot and the slider in Unity follow |
| Apply settings on the PRC Server's Settings page | Unity simulates the toolpath again with them |
| Right mouse button, wheel, middle button | Orbit, zoom, pan |

The toolpath is drawn from the TCP positions the server simulated, one line per motion: violet
for the PTP motion from the home position to the first point, cyan for the LIN motions, red
where the server reports a sample out of reach or colliding.

Each running copy (the editor, a build, a second build) sets up its own robot on the server,
named "Unity PRC Basic" and its process id, so they can run side by side.

### A Windows build

File → Build Profiles, choose **Windows** under Platforms (the profile marked Active; the other
profiles only offer Cloud Build), Build. The build opens in a 1600 × 900 window that can be
resized, and keeps running when another window has the focus, so it still follows the PRC
Server's slider.

## The code

```
Assets/PRC Basic/Scripts/
  PrcServer.cs      everything said to the PRC Server: connect, list robots, set up, get meshes,
                    simulate, ask for a robot state, read the feedback stream
  PrcUnits.cs       PRC's millimetres, Z up and row-vector matrices to Unity's metres and Y up
  BasicApp.cs       the sample from start to end, in four steps; start reading here
  RobotView.cs      the robot's links from the server's meshes, placed by the server's states
  Toolpath.cs       the task built from the points, and the simulated path drawn as lines
  PointHandles.cs   the draggable points (the children of "Points" in the scene)
  Hud.cs            the panel; it shows things and reports clicks, nothing more
  OrbitCamera.cs    the camera
Assets/PRC Basic/UI/
  Hud.uss           the panel's look; RuntimeTheme.tss imports it, so it also reaches the robot
                    list, which Unity opens outside the panel
Assets/PRC Basic/Editor/
  WindowsBuildFix.cs  a workaround for Unity 7000.0.0a22, run after each Windows build (below)
Assets/Plugins/PRC/ PRC.Core, PRC.GRPC and their gRPC dependencies, as NuGet ships them
```

`PrcServer` talks to the server through the messages of PRC's `prc.proto`, which PRC.GRPC
contains as generated C# classes (`PRC.GRPC.SetupRobotRequest` and so on); each message is
documented in that file. It does not use PRC.GRPC's `Client` class and does not need
PRC.Library, so the project carries 1.7 MB of PRC and gRPC assemblies instead of 100 MB.

### What goes over the wire

| When | Call | Answer |
|---|---|---|
| Start | `DescribeLibrary` | Every preset robot; the sample keeps the KUKA robots with six axes |
| A robot is chosen | `SetupRobot` with the preset's class name, the driver `KUKA.KSS_KRL_Driver` and a tool | The robot's id and the driver's settings |
| | `SubscribeRobotFeedback` | A stream that stays open: robot states and settings, whenever the server sends them |
| | `GetRobotData` | The robot's link meshes |
| A point moves | `AddRobotTask`: an axis move home, a PTP to the first point, LINs through the rest | Every sample of the simulation: joint values, TCP frame, time, alarms |
| The slider moves, or Play | `GetSimulatedRobotState` with `stream_update` | The robot state arrives on the stream: a frame per link, the flange and TCP frames, alarms |

Robot states always come through the stream, whoever asked for them. That is why the
server's own slider moves the robot in Unity with no extra code.

### Three details

- **Threads.** The feedback stream is read in an `async` method started on Unity's main thread,
  so every message is handled there and can change the scene directly.
- **gRPC in the Unity editor.** The editor brings its own, older copies of Grpc.Net.Client and
  Google.Protobuf, and scripts get those instead of the ones in `Plugins`. The calls this
  sample makes work with either. (PRC.GRPC's `Client` class does not: it reads
  `GrpcChannel.State`, which the editor's copy lacks. The Chain Reaction project next to this
  one has the workaround.)
- **gRPC in a Windows build.** Unity 7000.0.0a22 puts a `System.Diagnostics.DiagnosticSource.dll`
  from another .NET into the build than the rest of its runtime, and `System.Net.Http` cannot
  start with it: the build never reaches the server ("The type initializer for
  'System.Net.Http.DiagnosticsHelper' threw an exception" in `Player.log`). `WindowsBuildFix`
  copies the runtime's own copy into each Windows build, from the Windows build support of the
  Unity that builds it; a build that already has it is left alone.

## What was checked

On 2026-11-28, Unity 7000.0.0a22 in batch mode, PRC.Core and PRC.GRPC 1.799.0, against the
PRC Server on the same machine, with a test script that is not part of the project:

| | Result |
|---|---|
| Start | 60 KUKA robots with six axes listed; the KR 6 R1100-2 set up and shown 0.5 s after Play |
| Default points | Valid, 7.0 s cycle, 174 samples: the PTP motion from home (65 samples) and four LINs |
| A point moved | Simulated again in 2 to 5 ms (35 to 84 ms for the first task) |
| Slider at 0.5 | The state arrives on the stream 7 ms later and places the robot |
| A state at 0.8 asked for by another client | The robot and the slider follow 9 ms later |
| Play | Runs the 6.5 s cycle in 6.5 s; the slider ends at 1 |
| Another robot (KR 10 R1100-3) | Set up, built from its meshes and simulated in 1 s |
| A point 1.8 m away | "not reachable", the last LIN drawn red, the robot's links red |
| Without a server | Waits and tries again every 3 s |

The panel and the mouse, with a simulated mouse and keyboard fed through the Input System, in
batch mode and once with the editor window open (game view 1946 × 1070):

| | Result |
|---|---|
| Mouse over the panel | Points and camera ignore it; over the scene they take it again |
| Drag P3 | Moves in its level plane; 12 moves reported, each simulated again (2 ms) |
| Shift-drag P4 | Moves only up, 119 mm |
| Left or right drag starting on the panel | No point moves, the camera does not turn |
| Click on the slider at 25 %, then drag it to 65 % | Slider at 0.24 and 0.66; 20 robot states arrived during the drag |
| Play, then Pause | The button reads Pause, then Play; 1.5 s of playing moves the slider 0.18, as in real time |
| Robot list | Opens dark, all 60 names in full; choosing KR10 R1100-3 sets it up and simulates in 0.8 s |
| Right drag, wheel, middle drag in the scene | Turn, zoom from 2.6 to 2.29 m, pan |

A Windows build (x64), made from the command line (`-buildWindows64Player`) and started in
batch mode:

| | Result |
|---|---|
| After the build | `WindowsBuildFix` replaced the shipped `System.Diagnostics.DiagnosticSource.dll` (10.0.826) with the runtime's own (from `CoreCLRShared/x64`); the Editor assembly is not in the build |
| Start | Connects, sets up "Unity PRC Basic" with its process id, simulates, and its robot state arrives on the stream |
| 15 s running | One connection, one stream, which stays open; the server removes the robot when the build is closed |
| Without the fix | No connection: `System.Net.Http` fails to start |

Not checked: a real mouse; settings applied on the server's Settings page; the build's window
(its size and mode) on screen. The title's gap and the dark robot list were checked by their
computed styles; the pictures from the window run show the look before that fix.

## Requirements and limits

- Unity 7000.0.0a22 (CoreCLR) with the API compatibility level **.NET**, which this project has.
- A PRC Server that has `DescribeLibrary` (PRC 1.747 or later).
- KUKA robots with six axes, the KRL driver, one tool. The robot stands at the origin.
- The simulation plays in real time, as fast as the server answers; each frame is one round
  trip to the server.
