# PRC × Unity (CoreCLR): Chain Reaction

A proof of concept for using [Parametric Robot Control](https://github.com/jbraumann/PRC.Integrations)
from Unity 7, whose CoreCLR scripting runtime loads the PRC libraries as NuGet ships them.

A robot builds a domino run along a curve you draw, then pushes the first domino, and Unity's
physics does the rest. PRC answers "can the robot do it?" (reach, singularities, collisions,
cycle time, the robot program); Unity answers "what happens when it does?".

![The run is built, the robot is about to push](Docs/standing.png)

| | |
|---|---|
| ![Out of reach](Docs/overreach.png) Pull the curve out of the workspace and PRC marks what the robot cannot reach | ![Wave](Docs/wave.png) The robot's push starts the wave |
| ![Collision](Docs/collision.png) A run through the dispenser: PRC's collision check objects | ![FANUC](Docs/fanuc.png) The same curve with a smaller robot |
| ![Knocked over](Docs/knocked.png) A curve that crosses itself: the domino in the gripper hits the ones that stand | |

## Run it

1. Start a PRC Server (it listens on `https://127.0.0.1:5001`).
2. Open the project in Unity 7000.0.0a22 and open `Assets/ChainReaction/Scenes/ChainReaction.unity`.
3. Press Play. Without a server the demo waits and tries again every three seconds.

| Do | What happens |
|---|---|
| Drag a handle | The curve follows; PRC checks every domino again and tints it: reachable, singular, collision, out of reach. The colour key is shown while planning only |
| Robot buttons | Another robot: a new setup, a new reach map, the program in that robot's language |
| Build | The robot places the dominoes it can. The gripper closes and opens where the program switches its output. The domino in the gripper is solid: lowered into dominoes that already stand, it knocks them over |
| Topple | The robot's next move pushes the first domino |
| Left mouse button on a domino | Grab it and interfere |
| Right mouse button, wheel, middle button | Orbit, zoom, pan. The camera stops before the horizon comes into view |
| Show, at the top right | Unfolds the generated program; it scrolls along while the robot runs |
| Save, in the unfolded program panel | Writes the generated program files below `Application.persistentDataPath` |

PRC > Chain Reaction > Create Demo Scene builds the scene and its assets again from
`ChainReactionSceneBuilder.cs`, which is also the place to read how everything is wired.

## How the code is split

```
Packages/com.prc.unity/        the reusable integration: nothing in it knows about dominoes
  Plugins/                     PRC.Core, PRC.GRPC and their gRPC dependencies, unmodified (1.7 MB)
  Runtime/                     PrcRobot, PrcRobotView, PrcPhysicsBody, PrcTool, PrcCollisionObject,
                               PrcTaskBuilder, PrcTrajectory, PrcPlayback, PrcConvert, ...
  Editor/                      inspector for PrcRobot, PRC > Check Server Connection, a fix
                               applied to Windows builds
Assets/ChainReaction/          this demo only
  Scripts/                     DominoPath, DominoPlanner, DominoGripper, ReachGhosts,
                               ChainReactionDirector, ChainReactionHud, camera and pointer
  Editor/                      scene builder, unattended capture run
Tools/                         restores the PRC libraries from NuGet, for another PRC version
```

The demo depends on the package, never the other way round. The package's own
[README](Packages/com.prc.unity/README.md) describes its components and a minimal use.

### Where PRC is used

| Step | Call | In |
|---|---|---|
| Setup with the preset's class name, the tool, its TCP and the dispenser as an obstacle | `SetupRobot`, then `SubscribeRobotFeedback`, which keeps the robot on the server | `PrcRobot.SetupAsync` |
| The robot's link meshes, collision hulls and flange | `GetRobotData`: the preset as the server resolved it | `PrcRobot.Model`, `PrcRobotView`, `PrcPhysicsBody` |
| Reach check on every change of the curve | `AddRobotTask`, simulate only | `DominoPlanner.BuildReachTask` |
| The build program with code | `AddRobotTask`, with code generation | `DominoPlanner.BuildProgram` |
| Robot pose during playback, at the start and after a reset | `GetSimulatedRobotState`: the server's state at a time of the program, one request per frame | `PrcRobot.GetStateAsync`, `PrcPlayback` |
| Gripper and push timing | The ids PRC stamps on its samples | `PrcTrajectory`, `PrcPlayback` cues |

The calls are the gRPC services PRC.GRPC generates from PRC's `prc.proto`; PRC.GRPC's
converters turn the tasks, built with PRC.Core's commands, into messages and the results back.

Everything robot-related is the server's. It has the presets and their meshes, solves the
targets, and during playback it also says where every link is: `PrcPlayback` sends the
clock's time, the server interpolates the motion (through its inverse kinematics on a straight
move) and returns the link poses, which Unity only draws. A state takes about 0.6 ms on one
machine. By the server's code its own viewport follows every state it is asked for, so it
should show the same motion; I have not looked at it. No kinematics run in Unity, and
PRC.Library (about 100 MB, the presets with their meshes) is not part of the project.

What differs between manufacturers is in one place, `RobotOption` (set in the scene builder):
the preset and driver, the home position, the name of the gripper's signal, driver settings
(the LBR iisy's program is written for iiQKA.OS 2), and for the UR an arm configuration,
because its default folds the elbow below the base.

## The PRC libraries

The package's `Plugins` folder holds PRC.Core and PRC.GRPC with Google.Protobuf and the
Grpc.Net assemblies, 1.7 MB, as NuGet ships them. `Tools/Restore-PrcLibraries.ps1` restores
them again from nuget.org (PRC.GRPC, which brings the others) for another PRC version, set in
`Tools/PrcRestore/PrcRestore.csproj`. Close Unity before running it.

The packages target net8.0. They run unchanged on Unity's .NET 10 runtime once the project's
API compatibility level is **.NET** (it is in this project; the template default,
.NET Standard 2.1, cannot reference them).

## What had to be worked around

**The Unity editor ships its own gRPC.** Unity 7000.0.0a22 loads Grpc.Net.Client 2.61 (a
.NET Standard build), Grpc.Net.Common, Grpc.Core.Api and Google.Protobuf 3.24 for Burst and
its build service. A plugin with the same name is silently not loaded, so in the editor the
scripts use these copies. The generated services the package calls work with them; a build
uses the package's own. PRC.GRPC's `Client` class does not: `Client.Connect` reads
`GrpcChannel.State`, which the editor's copy lacks (`MissingMethodException:
GrpcChannel.get_State()`). Its `SetupRobot` also needs the robot's definition from PRC.Library
in-process. Both are reasons the package uses the services directly.

**A Windows build ships a mismatched DLL.** Unity 7000.0.0a22 puts a
`System.Diagnostics.DiagnosticSource.dll` from another .NET into the build than the rest of
its runtime, and the build cannot reach the server (`System.Net.Http` fails to start).
`PrcWindowsBuildFix` in the package's Editor folder copies the runtime's own copy into each
Windows build ([package README](Packages/com.prc.unity/README.md)).

**Physics.** Three things mattered for a robot that places and pushes small parts:

- The robot's rigidbodies use discrete collision detection. The speculative mode pushed
  dominoes the gripper only passed close to during a fast build.
- A domino is handed to the physics simulation through its rigidbody's position, not only its
  transform, or a grab and release within one frame leaves it where it was picked.
- `PrcPlayback` poses the robot at a cue's exact time before the cue fires, so a fast
  playback cannot run past the point where the demo waits.
- A domino in the gripper is not simulated. A box collider of its size on the gripper stands
  in for it (`DominoGripper`), so it belongs to the robot's last link and pushes what it is
  carried into, as the robot's own parts do.

**HUD text.** Now and then the whole HUD comes up with garbled text, or with none, and stays
that way until the editor is restarted; pressing Play again does not change it. I saw it in 3
of about 20 editor starts with the game view open (garbled twice, no text once), and it was
seen once more in normal use. The font's glyph table is the same in a good and a bad start, so
what differs is what the font's atlas texture holds. The cause is not found; it looks like a
fault of this Unity alpha's text system and not of the HUD, which had it with Unity's default
font too. The HUD has its own font asset and fills its atlas once at start
(`ChainReactionHud`), which did not remove it. The remedy so far is to restart the editor.
Two of the three faults came in 9 starts in which a test script kept the editor's own windows
drawing new text while the game ran. Four of those 9 used variants of the font setup (Unity's
standard text generator, no filling of the atlas, a font created at run time, Unity's default
font), one start each, all clean: too few to say that any of them helps.

**Robot origins.** FANUC's origin is at the height of axis 2, and the preset places the base
330 mm below it. `PrcRobot.BaseBottom` says how far the base reaches below the origin, and the
demo lifts the robot onto the floor in `PrcRobot.Preparing`. Two things meet here. PRC gets the
obstacles in the robot's coordinates, so the lift has to come before they are sent: lifted
afterwards, the robot looked right in Unity while PRC had the dispenser 330 mm too high and
refused 14 dominoes for a collision that was not there. And where the base stands is asked of
the server (the base link of a robot state), which needs a robot that is set up. So a preset
that is new to the session is set up with the scene as it is, the server is asked, and if the
lift then moves the robot it is set up a second time: two calls and 131 ms for the FANUC, one
call for the others. After that the value is known and one call is enough.

## Checking it without clicking

```powershell
& "C:\Program Files\Unity\Hub\Editor\7000.0.0a22\Editor\Unity.exe" -batchmode -projectPath . -executeMethod ChainReaction.Editor.ChainReactionCapture.Run -captureChecks -captureDir Captures -logFile capture.log
```

runs the whole demo against the PRC Server (design, build, topple), writes screenshots and
logs lines starting with `[Capture]`, among them how many dominoes fell. Without `-batchmode`
the screenshots include the HUD. `-captureRobot 1` to `3` picks another robot;
`-captureChecks` also starts without a server, moves a handle out of reach and onto the
dispenser, and saves the program; `-captureCross` builds a curve that crosses itself.

## What was checked, and what was not

Checked with that run on 2026-11-27, Unity 7000.0.0a22, PRC libraries 1.799.0 against a PRC
Server 1.799, on one machine (one run per row). On 2026-11-29, after PRC.Library left the
project and the robot's geometry came from the server, the runs for the four robots, the
checks and the crossing curve were repeated: the same counts for the robots and the checks,
the answer times and states below are from then.

| | Result |
|---|---|
| KUKA LBR iisy 6-11 R1300, 67 dominoes | All placed, none knocked over at 20× build speed, all 67 fall after the push |
| UR10e, ABB IRB 140 | The same: 67 placed, 67 fall. Programs in URScript and RAPID |
| FANUC LR Mate 200iD | The base stands on the floor. 38 of 67 in reach, 29 out of reach, no collision. The 38 are placed; a gap stops the wave after 6 |
| A curve that crosses itself (iisy, 48 dominoes placed) | At 2× build speed the first domino is pushed while the gripper lowers another one into the crossing; 10 are down when the build ends. 28 at 8× |
| Handle pulled 0.55 m outwards (iisy) | Reachable dominoes drop from 67 of 67 to 31 of 80 |
| Run moved onto the dispenser (iisy) | 4 dominoes get a collision verdict; none in the normal run |
| PRC's answer time for 67 dominoes | Reach check 12 to 26 ms, the full program 53 to 126 ms, after the first call |
| Robot states from the server | 60 states per program compared with the result's samples at the same times: joint values within 0.001°, on all four robots. 4,500 to 15,700 states in a build, 0.6 ms each |
| Setup | The preset set up, its meshes and hulls taken from the server and placed, in 0.14 to 0.38 s |
| Reset after the topple | Dominoes gone, robot at home (from the server), a new program after 0.4 s |
| Save | Writes the driver's file, `kukaprc_project.src` for the KUKA |
| Started with nothing listening at the server's address | The demo waits and retries, and connects 7 s after the address is corrected |

The numbers come from batch-mode runs; a run with the editor window open gave the same
counts for the iisy.

Several play sessions in one editor start give the same HUD each time (three and six in a
row, with a test script that is not part of the project).

A Windows (x64) build, made on 2026-11-29 from the command line (`-buildWindows64Player`) and
started in batch mode without graphics, against a PRC Server 1.799: it connects, sets up the
robot with its feedback stream, takes its meshes from the server, runs the reach check and
the program (12,280 samples in 21 ms) and asks for robot states; nothing in `Player.log` but
Unity's start-up lines. The build is 127 MB, 50 MB zipped, and opens in a 1600 × 900 window
that can be resized.

Not checked: the mouse interactions (dragging handles, grabbing dominoes, the camera), which
an unattended run cannot do; the buttons of the HUD by clicking; the inspector of `PrcRobot`;
a full build and topple in a second play session; the Windows build on screen; a server with
a Community licence.

## Limits

- Developed in the editor; the Windows build was only run without graphics (above).
- The editor and a build, run at the same time, share the client id "Unity Chain Reaction" and
  replace each other's robot on the server.
- The robots other than the KUKA use drivers that need a full PRC licence.
- PRC checks collisions at the programmed points, against the dispenser only. The placed
  dominoes are not obstacles for PRC (that would need a new setup per domino); what the robot
  and the domino it carries do to them is Unity's physics. A curve that crosses itself is
  therefore planned without complaint and goes wrong in the build.
- At build speeds above real time the robot's contact with the scene is coarser, as a
  kinematic body covers more distance per physics step.
- The robot shown is one answer behind the clock, and playback needs the server for every
  frame. Not tried with a server on another machine.
- The robot is only built in play mode; in edit mode the scene shows an empty mounting plate.
