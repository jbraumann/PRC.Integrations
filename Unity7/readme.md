# PRC × Unity 7 (CoreCLR)

Two sample projects for Unity 7, whose CoreCLR scripting runtime loads the PRC libraries as
NuGet ships them (PRC.Core and PRC.GRPC, net8.0). Everything robot-related happens on the PRC
Server: the presets and their meshes, the kinematics, the simulation and every pose. Unity
draws what the server sends.

Tested with **Unity 7000.0.0a22, an alpha version**, on Windows 11, with the PRC libraries
1.799.0 and a PRC Server 1.799. For earlier Unity versions, see the `Unity` folder.

| | |
|---|---|
| `PRC.Unity.CoreCLR.Basic/` | The basic sample, and the place to start: drag points, the server turns them into a KUKA program (a PTP motion to the first point, LIN motions through the others) and simulates it; Unity shows the robot and the toolpath and plays the simulation |
| `PRC.Unity.CoreCLR/` | Chain Reaction: a robot builds a domino run along a curve you draw and pushes the first domino; Unity's physics does the rest. Contains `com.prc.unity`, a reusable package |
| `PRC.Unity.CoreCLR.Basic_Windows.zip`<br>`PRC.Unity.CoreCLR_Windows.zip` | The two samples built for Windows (x64). Start a PRC Server first: they connect to `https://127.0.0.1:5001` |

Each project's README says how to run it, how its code is split and what was checked.

More in the documentation: [docs.robotsinarchitecture.org](https://docs.robotsinarchitecture.org/), page "Unity 7 | C# (CoreCLR)".
