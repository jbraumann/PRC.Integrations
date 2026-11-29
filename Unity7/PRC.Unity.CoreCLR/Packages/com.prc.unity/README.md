# PRC for Unity

Parametric Robot Control inside Unity, using the unmodified `PRC.Core` and `PRC.GRPC`
assemblies from NuGet. It needs Unity's CoreCLR scripting runtime (Unity 7) and the **.NET**
API compatibility level (Project Settings > Player > Other Settings).

The package knows nothing about any particular task. It gives a scene a robot, a way to send
tasks to a PRC Server, and a way to play the answer back. Everything robot-related is the
server's: the presets, their meshes and collision hulls, the kinematics, the simulation and
every pose. The package talks to it through the gRPC services PRC.GRPC generates from PRC's
`prc.proto`, whose messages are documented there; PRC.GRPC's converters turn PRC.Core's tasks
into those messages and the results back. PRC.Library (about 100 MB, the presets with their
meshes) is not needed in Unity.

## What is in it

| Component | Purpose |
|---|---|
| `PrcRobot` | A robot on a PRC Server. Sets a preset (by its class name, e.g. `KUKA.KUKA_KR610R11002`) up with a driver and the scene's tools and obstacles, takes the robot's meshes from the server (`Model`), sends tasks (`PlanAsync`). Its transform is the origin of the robot cell |
| `PrcRobotView` | Builds the robot's links from the server's meshes and poses them from the server's robot states, one state per pose |
| `PrcPhysicsBody` | Makes the links kinematic rigidbodies with colliders from PRC's collision hulls, so the robot pushes things |
| `PrcTool` | A tool authored as GameObjects: sends its TCP and meshes to PRC and rides on the flange |
| `PrcCollisionObject` | Marks a scene object as an obstacle for PRC's collision check. Sent with the setup, in the robot's coordinates: move the robot before the setup or in `PrcRobot.Preparing`, not after. `PrcRobot.BaseBottom`, from the server, says how far the base reaches below the robot's origin |
| `PrcPlayback` | A clock over the simulated motion, with cues at times on it. It asks the server for the robot's state at the clock's time, one request at a time |

| Class | Purpose |
|---|---|
| `PrcTaskBuilder` | Builds a task from Unity poses: `Axis`, `Ptp`, `Lin`, `SetOutput`, `Hold`. Returns the id of each motion |
| `PrcTrajectory` | PRC's samples, indexed by time and by motion id, with the verdict per motion: ok, singularity, collision, out of reach |
| `PrcConvert` | Frames, points, meshes and colours between PRC (mm, right-handed, Z up) and Unity (m, left-handed, Y up) |
| `PrcSpeed`, `PrcVendor` | One speed unit in, the vendor's unit out; the vendor from the preset's class name |
| `PrcConnection` | Opens the gRPC channel; a server on this computer is accepted without an installed certificate |

## A minimal use

```csharp
// On an object with PrcRobot and PrcRobotView, after PrcRobot.SetupCompleted:
var builder = new PrcTaskBuilder(robot);
builder.Axis(new float[] { 0, -90, 90, 0, 60, 0 }, 50);
string id = builder.Lin(builder.Frame(target.position, Vector3.down, Vector3.right), 0.25f);
PrcPlan plan = await robot.PlanAsync(builder.Build("Example", generateCode: true));

Debug.Log(plan.Trajectory.GetVerdict(id));   // Ok, Singularity, Collision or OutOfReach
Debug.Log(plan.Result.Time);                 // seconds on the real robot
Debug.Log(plan.Result.Code);                 // the robot program

playback.Load(plan);
playback.Play();
```

The server answers robot states for the task it planned last (`PrcRobot.ServerPlan`). A plan
that is to be played with the server's poses therefore has to be that one: plan, then play,
and plan nothing else on that robot in between. `PrcRobot.GetStateAsync(0..1)` returns a
state of that plan, `GetStateAtAsync(jointValues)` the pose at joint values (a task of one
move, which replaces the plan).

## Coordinates

PRC's world is the local space of the `PrcRobot`'s transform. PRC (x, y, z) in millimetres is
Unity (x, z, y) in metres. A PRC frame with axes X, Y, Z is a Unity rotation with right = X,
forward = Y, up = Z, so a tool's approach direction (its Z) is its Unity `up`.

## Libraries

`Plugins/` holds PRC.Core, PRC.GRPC, Google.Protobuf and the Grpc.Net assemblies as NuGet
delivers them, 1.7 MB. `Tools/Restore-PrcLibraries.ps1` in the project restores them again
from nuget.org, for another PRC version (set in `Tools/PrcRestore/PrcRestore.csproj`); close
Unity first.

The Unity 7 editor loads its own, older Grpc.Net.Client, Grpc.Net.Common, Grpc.Core.Api and
Google.Protobuf, and scripts get those instead of the package's copies. The calls the package
makes work with either; a build uses the package's. (PRC.GRPC's `Client` class does not work
with the editor's copies: its `Connect` reads `GrpcChannel.State`, which they lack.)

A Windows build of Unity 7000.0.0a22 ships a `System.Diagnostics.DiagnosticSource.dll` from
another .NET than the rest of its runtime, and `System.Net.Http` cannot start with it: the
build never reaches the server ("The type initializer for 'System.Net.Http.DiagnosticsHelper'
threw an exception" in `Player.log`). `PrcWindowsBuildFix` (Editor) runs after each Windows
build and copies the runtime's own copy into it, from the Windows build support of the Unity
that builds it. A build that already has it is left alone.

## Requirements and limits

- A running PRC Server (default `https://127.0.0.1:5001`). The robot exists on the server
  only while this client's feedback stream is open.
- Every pose is a round trip to the server; playback needs the server for every frame.
- Drivers other than `KUKA.KSS_KRL_Driver` and `IGUS.IGUS_Driver`, and external axes, need a
  full PRC licence on the server.
- Tools and obstacles are part of the setup: after changing one, call `PrcRobot.SetupAsync`.
- External axes are not shown by `PrcRobotView`.
- Tested in the Unity 7000.0.0a22 editor on Windows, and in a Windows (x64) build run in
  batch mode, without graphics.
