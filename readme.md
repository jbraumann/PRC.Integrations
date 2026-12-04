# Parametric Robot Control

![Parametric Robot Control](https://raw.githubusercontent.com/jbraumann/PRC.Integrations/refs/heads/main/prc_logo.webp)

Parametric Robot Control uses [gRPC](https://grpc.io/) to establish a communication between the client software (e.g. Grasshopper) and the server, where the robot is simulated, real-time control is established etc.
The communication is based on *.proto files, which can be translated into various programming languages.

#### Please refer to our (beta) [documentation](https://docs.robotsinarchitecture.org/) for more details.

Currently, you can find code samples to integrate Parametric Robot Control into the following platforms/programming languages
- Unity (Game engine, using C#), and in `Unity7` two projects for Unity 7 with its CoreCLR runtime (alpha)
- Blender (3D modeling, using Python) and Blender Geometry Nodes (a node-based add-on with bundled dependencies)
- Autodesk Fusion 360 (CAD/CAM, using Python)
- Javascript (does not require node.js)
- Adobe Illustrator (graphic design, builds upon Javascript)
- vvvv gamma (visual programming, contributed)
- C# (both direct implementation and using our wrapper library)
- Python (also used in Blender and Fusion 360)

The Protos folder holds the current `prc.proto`, the optional `prc_library.proto` (the setup catalog, `DescribeLibrary`; it imports `prc.proto`) and `generate_protos.sh`, which regenerates the client code of every integration from `prc.proto` with the pinned generator versions.

##### The PRC_LLM_Integration_Guide.md file is automatically generated and serves as a starting point for the LLM-guided integration of PRC into custom software. It outlines most functions and how they are used, providing context to the LLM. #####

The Skills folder holds a skill for AI agents that work in Grasshopper (Raven, or agents with the Rhino MCP server): how to build, simulate and check PRC definitions.

These integrations provide a starting point for developers but do not constitute a full plugin, accessible to end-users, as we provide in Grasshopper. For any questions, please use the ["Discussions"](https://github.com/jbraumann/PRC.Integrations/discussions) tab above.

# Caution!

#### Our expertise lies in robot simulation, not necessarily in writing beautiful code. Please consider the code snippets to be proof-of-concept rather than best-practise - especially Python and Javascript code can be quite "hacky"!
We welcome suggestions on how to improve the code, as well as entirely new integrations.

Please use the "Discussions" tab above for feedback. You can also contact the developer at johannes@robotsinarchitecture.org

**Disclaimer:** This software is provided “as is” without any warranties or guarantees. The creators and developers of this software do not accept any liability for any damages or losses arising from its use.

