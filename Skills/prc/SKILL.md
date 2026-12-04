---
name: prc
description: Robot programming and simulation in Grasshopper with PRC (Parametric Robot Control; the "PRC Preview" tab in Grasshopper 1, "PRC" in Grasshopper 2) for KUKA, ABB, Universal Robots, FANUC, NEURA and igus robots. It covers PTP, LIN, circular and spline motions, tools, external axes, collision checks, simulation results and the generated KRL, RAPID, URScript or LS programs. Use it when a definition contains PRC components or the user asks for robot motion in Grasshopper, unless they name KUKA|prc or Robots.
---

# PRC in Grasshopper

PRC builds robot programs from Grasshopper components and simulates them on the PRC Server, a
separate process. A Core component sends the commands to the server and shows the result:
the robot in the viewport, the simulation's validity and the generated program. Place, wire
and solve components with the Grasshopper tools at hand; this skill adds what PRC needs. The
steps are written for any tool; [Tool notes](#tool-notes) maps them to Raven and the Rhino
MCP server.

Port names are given with the nickname in brackets, as in Grasshopper 1; Grasshopper 2 uses
the same names.

## Before building

- The PRC Server must be running. The Core's `Server IP:Port` defaults to
  `https://127.0.0.1:5001`; change it only to an address the user gives. A Core that cannot
  reach the server reports "No response from server. Ensure the PRC Server is running." Ask
  the user to start the server; do not retry in a loop.
- Components whose description ends in "Requires license" need a full PRC license. Without
  one they report "This component requires a full PRC license." Report it and continue
  without that component. Core KUKA KSS and Core IGUS work without a full license;
  Simulation Analysis does not.
- Some Cores move a real robot (the table under Cores). Never set `Run`, `Move Enable` or
  `Send` to TRUE, and never wire a toggle or button into them, unless the user asked in
  this turn for the robot to move. Leave them FALSE or unconnected.
- Ignore hidden components: they are legacy components, kept so that older definitions still
  open, and marked obsolete. Ignore the "X_Internal" section too: its tools build PRC's own
  robot presets. Where a name matches more than one PRC component, place the one whose
  section and inputs match this skill's tables.

## The chain

```
Robot preset or Custom Robot ─(external axis, Modify Robot, Robot Cell)──────▶ Core.Robot
PTP, LIN, Circular, SPL, AXIS Motion ─▶ path ─(Hold, Set Variable, If Else…)─▶ Core.PRC Commands
Frame via Plane ─▶ Custom Tool ──────────────────────────────────────────────▶ Core.Tool Library
Meshes ─▶ Collision Geometry Builder ─────────────────────────────────────────▶ Core.Collision Geometry
Core.Simulation Result (SIM) ─▶ Simulation Analysis (axis values, flags, code)
```

- Collect motions in a path. A motion wired straight into `PRC Commands` is refused with
  "Do not connect motions (PTP, LIN, AXIS) directly into the PRC Commands input …".
- `PRC Commands` takes paths, actions and flow commands in program order: merge them into
  one list.
- Give every program a Custom Tool, also for a TCP at the flange (Frame via Plane on an XY
  Plane at the origin). Set every path's `Tool ID` to the tool's Frame ID or Tool Name. An
  empty Tool ID keeps the tool of the path before it.
- Start the program with a PTP or AXIS motion to a known pose: the move from wherever the
  real robot stands to the program's first motion is not simulated.
- The robot must match the Core's vendor; otherwise the Core reports "The robot is not a
  <vendor> robot."

## Cores

| Core | Robots | Output | Moves the robot |
|---|---|---|---|
| Core KUKA KSS | KUKA | KRL (`.src`) | no |
| Core KUKA mxAutomation | KUKA | streams through mxAutomation | yes: `Run`, `Move Enable` |
| Core KUKA Sunrise | KUKA LBR iiwa | Sunrise XML | yes: `Run` |
| Core ABB RAPID | ABB | RAPID (`.mod`/`.modx`) | no |
| Core ABB RWS | ABB | runs RAPID through Robot Web Services | yes: `Run` |
| Core UR | Universal Robots | URScript (`.script`, or for Polyscope 5 a `.urp` that holds it) | no |
| Core UR Realtime | Universal Robots | streams URScript | yes: `Run` |
| Core FANUC LS | FANUC | LS (`.LS`) | no |
| Core NEURA | NEURA | Python SDK code | no |
| Core NEURA Realtime | NEURA | NeuraPy socket | yes: `Run` |
| Core IGUS | igus ReBel | XML | no |

Use a Core without `Run` unless the user asks to drive a robot.

Program Cores (all but the three realtime ones):

| Input | Takes |
|---|---|
| Simulation Slider [SIM] | 0 (start) to 1 (end), default 1: poses the robot along the simulated program without simulating again |
| Server IP:Port [IP:PORT] | PRC Server address |
| PRC Commands [CMDS] | paths, actions and flow commands, in order (one branch) |
| Robot [ROBOT] | a robot preset, Custom Robot, Modify Robot or Robot Cell, or a robot on an external axis |
| Tool Library [TOOLS] | Custom Tool and Custom External Tool outputs (a list) |
| Collision Geometry [COLLISION] | one Collision Geometry Builder output with every obstacle |
| Run [RUN] | ABB RWS and KUKA Sunrise only: TRUE runs the program on the robot |
| OV Speed [OV] | ABB RWS only |

Outputs: Simulation Validity [VALID] (TRUE if no sample is out of reach or colliding and the
program was generated), Simulation Result [SIM] (for Simulation Analysis), Visualization
Reference [VIZ] (for Robot Visualizer). `SIM` is both an input nickname (the slider) and an
output nickname (the result): where a tool resolves ports by nickname, use the full name or
the port's index.

Realtime Cores (KUKA mxAutomation, UR Realtime, NEURA Realtime): Server IP:Port [IP:PORT],
PRC Commands [CMDS], PRC Robot [ROBOT], PRC Tool Library [TOOLS], Collision Geometry
[COLLISION], Run [RUN], then mxAutomation's Move Enable [MOVE] and Reset [RESET], NEURA
Realtime's Reset [RESET], and OV Speed [OV] (default 10). Outputs: Feedback (the last
simulation's summary as text) and Visualization Reference [VIZ].

A program Core writes the program to a file only when the robot's settings on the PRC Server
have "Save on Client" on, into their "Save Folder"; otherwise the program is in Simulation
Analysis's `CODE`. A missing folder gives the warning "File not saved - folder not found: …".
Leave these settings to the user. Core Settings Override builds JSON for a Core's Settings
Override input, which the user enables from the Core's right-click menu.

## Motions

| Component | Inputs | Output |
|---|---|---|
| PTP Motion | Plane [PLN], Speed [VEL], Posture [POSTURE] | PTP |
| LIN Motion | Plane [PLN], Speed [VEL] | LIN |
| Circular Motion | Arc Start [START], Arc Middle [MIDDLE], Arc End [END], Speed [VEL] | CIRC |
| SPL Motion | Plane [PLN], Speed [VEL] | SPL |
| AXIS Motion | A01, A02, … (degrees, defaults 0, -90, 90, 0, …), Speed | AXIS |
| Motion: Set External Axis | Motion [MOTION], E01 … E04 | Motion [MOTION] |
| Motion: Set Redundancy | Cartesian Motion, Redundancy [RED] (the seventh axis of a 7-axis arm) | Motion [MOTION] |

- Lengths are mm, angles degrees. A motion's `Plane` is the TCP target plane: its Z axis is
  the direction the tool points (Z (0, 0, -1) points it down), its X axis turns the tool
  about Z. A robot preset stands with its base at the origin; Modify Robot's Root CS places
  it elsewhere.
- Speed (unset, 0 or negative keeps the previous speed; the first motion takes the driver
  default):

  | Motion | KUKA, FANUC, NEURA, igus | UR | ABB |
  |---|---|---|---|
  | PTP, AXIS | % of axis maximum (1–100) | rad/s | mm/s |
  | LIN, Circular, SPL | m/s | m/s | mm/s |

- PTP `Posture`: three KUKA status bits such as `010` (default); empty is the default
  branch. Other vendors map the bits to their own configuration.
- AXIS Motion: the Core fits the values to the robot: missing axes are 0, extra values are
  dropped.
- External axis values (Motion: Set External Axis): mm if linear, degrees if rotary.
- Arc Middle is any point on the arc between start and end. A Circular motion gets a
  straight lead-in when the robot is not already at its start.

## Paths

| Path | Inputs | Takes | Interpolation |
|---|---|---|---|
| Cartesian Path | Cartesian Motions [CP MOTIONS], Interpolation [INT], Tool ID [TOOL ID] | LIN, Circular | text, default `C_DIS` |
| PTP Path | PTP Motions [PTP MOTIONS], Interpolation [INT], Tool ID [TOOL ID] | PTP, AXIS | text, default `C_PTP` |
| Spline Path | Cartesian Motions [CP MOTIONS], Interpolation [INT], Tool ID [TOOL ID] | SPL, LIN, Circular (one spline block) | the block's end: `C_SPL` or empty/`FINE` |
| Smart Path | Tool ID [TOOL ID], Interpolation [INT], Motion 1 [M1] (Grasshopper 2: Data 1 [D1]) | any mix of motions, paths and commands, in order | Boolean, default TRUE (blends) |

Each path outputs PRC Command [CMD]; Smart Path outputs PRC Commands [CMD], its regrouped
list.

- Blending: `FINE` or empty stops at each target; `C_DIS`, `C_PTP` or `C_VEL` blends. The
  simulation passes exactly through every target, while the robot rounds a blended corner
  (by the approximation distance or blend radius in its settings on the PRC Server). Use
  `FINE` where the robot must stop or a corner must be sharp (a gripper action, a
  measurement).
- A path ends at its last target: to close a loop, add the first target again at the end.
- Smart Path groups consecutive Cartesian motions into Cartesian paths and consecutive
  PTP/AXIS motions into PTP paths; a run with an SPL in it becomes a spline block. It is the
  simplest choice for a mixed list. Motion 1 takes a list in program order; zoom in to add
  inputs. Its name begins with a space (" Smart Path"), which a lookup by exact name needs.
- Spline blocks run on Core KUKA KSS and Core KUKA Sunrise. Other Cores simulate them but
  write no program.

## Actions and flow

| Component | Inputs | Output |
|---|---|---|
| Hold | Time (sec) [TIME] | CMD |
| Set Variable | Variable Name [NAME] (e.g. KUKA `$OUT[1]`), Variable Value [VALUE] | VAR CMD, Condition [CONDITION] |
| Set Digital Output (KUKA KSS) | Output ID [ID], Value [VALUE] | VAR CMD |
| Set Analog Output (KUKA KSS) | Output ID [ID], Value [VALUE] | VAR CMD |
| Insert Code | Code [CODE] (text written into the program as given) | CMD |
| If Else | Commands on TRUE [CMDS TRUE], Commands on FALSE [CMDS FALSE], Condition [CONDITION] | CMD |
| While Loop | Commands to Loop [LOOP], Condition [CONDITION] | CMD |
| End | (none) | CMD |

A Condition comes from Set Variable: it tests that variable for that value.

## Tools and frames

| Component | Inputs | Output |
|---|---|---|
| Frame via Plane | Plane [PLN] (for a tool: the TCP relative to the flange, with the flange frame at world XY), Frame ID [FRAME ID] | Frame [FRAME] |
| [KUKA] Frame via XYZABC, [ABB] Frame via Quaternion, [FANUC] Frame via XYZWPR, [NEURA] Frame via XYZRPY, [UR] Frame via XYZ RxRyRz | the vendor's values | Frame [FRAME] |
| Custom Tool | Tool Frame [TOOL FRAME], Mesh [MESH], Collision Geometry [COLLISION], Tool Name [NAME] | Custom Tool [TOOL] |
| Custom External Tool | the same; the Tool Frame is a stationary TCP in the cell, and Mesh is what the flange carries | Custom Tool [TOOL] |

Frame ID is the controller's tool number (KUKA: the TOOL_DATA index). A tool's ID is its
Frame ID unless a Tool Name is given; IDs in one Tool Library must be unique. Tool meshes
are modelled with the flange frame at world XY. Empty Collision Geometry builds the tool's
hulls from its Mesh.

## Robots and external axes

- Robot presets are components named by model ("KUKA Agilus KR6 R700-2", "ABB
  IRB120-3/0.6", "Universal Robots UR10e"), in the "04 | KUKA Robots" and "04 | Other
  Robots" sections. Search the component library for the model.
- Custom Robot: Link Meshes, Link Colours, Collision Geometry, Axis Planes, Minimum and
  Maximum Axis Limits, Axis Speeds, Flange Plane, Root Plane, Kinematics, Name.
- Modify Robot: Robot, Minimum Axis Limits [MIN LIM], Maximum Axis Limits [MAX LIM], Axis
  Speed [VEL], Root CS [ROOT CS] (where the robot stands), Name → Modified Robot.
- Robot Cell: Robot, Cell Geometry [CELL] (from the Collision Geometry Builder) → Modified
  Robot.
- External axes take a Robot and a Frame and output the robot on the axis: KUKA KL4000
  (Frame: the robot's position on the rail), KUKA KL4000 Modular, KUKA DKP400, KUKA DKP500-2
  HW, KUKA KP1V500, KUKA KP2 HV500 (positioners: Frame is the positioner's position, plus
  Workpiece Mesh and Workpiece Collision), NEURA MAV-500, Custom Linear Axis, Custom Rotary
  Positioner, Custom 2-Axis Positioner. For a rail with a positioner, wire one's output into
  the other's Robot input. Set the axis values per motion with Motion: Set External Axis.

## Collision

Collision Geometry Builder: Meshes [MESHES] (open or leaky meshes are fine), Quality
[QUALITY] (0 to 1, default 0: a quick build of at most 64 hulls; 1: at most 256 hulls, more
accurate, up to a minute on detailed CAD parts), Tolerance [TOLERANCE] (mm the hulls may
reach beyond the meshes; empty follows the meshes' size and the Quality) → Collision
Geometry [COLLISION] and Processed Meshes Preview [MESH PREVIEW]. Its output feeds a Core, a
Custom Tool, Robot Cell or an external axis. Building hulls takes time: build obstacles once
and keep their meshes unchanged.

## Other components

Robot Visualizer takes Visualization Reference [VIZ] and outputs the current robot state as
Rhino geometry: meshes [MESH], their colours [MAT] and Additional Data [DATA]. Orient Plane
turns a plane about its Z so its X faces away from a point. Toolpath: Offset Normal,
Toolpath: Reduce and Toolpath: Safe Plane edit toolpaths; Import: KRL, Import: Generic NC and
Import: 3D Print turn existing programs into PRC commands. Read their descriptions in the
component library before using them.

## Verifying a simulation

A Grasshopper 1 Core simulates on the server after the Grasshopper solve has ended, so its
outputs can still be empty when the solve returns; they fill in a moment later, and long
programs take longer. Until then, the solve may report errors or warnings downstream (such as
Simulation Analysis's "Input parameter SIM failed to collect data"): judge from the reads
that follow, not from what the solve returned. A Grasshopper 2 Core finishes inside the
solve: its outputs and messages are there when the solve returns.

1. Solve once after the edit.
2. Read the Core's Simulation Validity [VALID] output with a call that reads the canvas
   without solving it. While it is empty, wait about 2 s and read it again, for up to about
   30 s. Do not recompute or expire the Core in between (no recompute, no full solve, no
   edit upstream), also not through a call that solves and returns outputs in one go: that
   starts its simulation over and empties its outputs.
3. VALID TRUE means no sample is out of reach or colliding and the program was generated.
   To see where it fails, wire a Simulation Analysis to the Core's Simulation Result output
   (it needs a full license; without one, rely on VALID and the messages) and find the
   samples where Out of Reach [OOR] or Colliding [COLLISION] is TRUE.
4. Read the Core's runtime messages (errors, warnings, remarks) and quote them to the user
   verbatim. "Simulation Error! Please check the Analysis page and the Log." refers to the
   PRC Server's Analysis page for the robot.
5. Judge validity only from VALID, the Analysis flags and the messages, never from a
   viewport capture.

Simulation Analysis gives, per sample:

| Output | Gives |
|---|---|
| Axis Values [AXIS] | robot axes in degrees, then six external axis values (0 without external axes; mm if linear, degrees if rotary) |
| Cartesian Position [PLN] | the TCP plane |
| Time [TIME] | seconds since program start |
| Colliding [COLLISION] | TRUE where the robot, tool or an external axis collides (invalidates) |
| Out of Reach [OOR] | TRUE where the target is unreachable within the axis limits (invalidates) |
| Singularity [SINGULARITY] | TRUE near a singularity (warning only) |
| Interpolation Factor [FACTOR] | position within its motion, 0 to 1 |
| ID [ID] | the motion the sample belongs to |
| Code [CODE] | the generated program |
| Robot ID [ROBOT ID] | the server's id for the robot |

The realtime Cores have no VALID output. Read their Feedback output instead ("Finished
processing N items. Simulation is True").

## Grasshopper 2

The components are in the "PRC" tab, with the same port names and descriptions as in
Grasshopper 1. Some component ids differ between the two: take them from the Grasshopper 2
library, never from a Grasshopper 1 definition.

## Tool notes

How the verification steps map to two common tools. With any other tool, use what reads a
parameter's data and a component's messages without starting a new solution.

Raven (`ravengh`):
- Grasshopper 1: solve with `ravengh solve`. Read outputs with `ravengh tree <id>.<port>`,
  e.g. `ravengh tree <coreId>.VALID`: no items means not ready yet, and the value is the
  JSON's `branches[0].First.Preview` (other fields hold `true` too, so do not search the
  whole text for it). An output wins over an input of the same nickname, so `.SIM` reads the
  result and the slider is `in0`. Find flagged samples with
  `ravengh tree <analysisId>.OOR --arg find=True`; the hits are in `matches`. Read messages
  with `ravengh export` and the Core node's `Runtime` (Errors, Warnings, Messages) in the
  exported canvas.
- Grasshopper 2: `ravengh solve --host gh2` reports the messages and output samples; Raven
  has no `tree` for Grasshopper 2. Take a component's `TypeId` from the GH2 component index.
- Raven builds its component index once. After a PRC update, `ravengh index --arg
  refresh=true` rebuilds it; an older index still lists the legacy components, without
  saying they are hidden.

Rhino MCP server:
- Grasshopper 1: solve once with `g1_solve_graph`, then read outputs and messages with
  `g1_get_canvas_graph` (it reads the canvas without solving; `include_data` gives each
  output's data summary). Read it again after the wait.
- `include_data` shows `sample_size` items per output (default 3). To check the flags of
  every sample, set `sample_size` to at least the number of samples, which the Core's SIM
  output gives ("Simulation Result: N simulated positions.").
- Grasshopper 2: `g2_solve_canvas` returns each component's messages, and
  `g2_get_canvas_graph` the outputs.
- `g1_search_components` and `g1_describe_component` leave obsolete and hidden components out.
  `g1_describe_component` takes an exact name and refuses one that two components share;
  `g1_search_components` lists each match with its section and Guid, and
  `g1_place_component` takes the Guid.
