using System;
using System.Globalization;
using Grpc.Net.Client;
using PRC.GRPC.Converters;
using UnityEditor;
using Debug = UnityEngine.Debug;
using P = PRC.GRPC;

namespace PRC.Unity.Editor
{
    /// <summary>
    /// Checks that a PRC Server answers this editor: lists the server's presets, sets up a
    /// robot, takes its meshes, simulates a two-point task and reads a state back. The result
    /// goes to the console. Also runs from the command line:
    /// Unity.exe -batchmode -projectPath . -executeMethod PRC.Unity.Editor.PrcSmokeTest.Run
    /// </summary>
    public static class PrcSmokeTest
    {
        const string Address = "https://127.0.0.1:5001";

        [MenuItem("PRC/Check Server Connection")]
        public static void Run()
        {
            int exitCode = 1;
            try
            {
                Debug.Log("[PRC smoke] runtime: " + System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription);

                // Off the main thread: the continuations must not wait for Unity's
                // synchronization context, which this blocking call holds.
                string result = System.Threading.Tasks.Task.Run(async () =>
                {
                    using GrpcChannel channel = PrcConnection.Open(Address);
                    var service = PrcConnection.Service(channel);
                    var library = new P.ParametricRobotControlLibraryService.ParametricRobotControlLibraryServiceClient(channel);
                    await service.SendPingAsync(new P.Ping(), deadline: PrcConnection.Seconds(5));
                    P.DescribeLibraryReply catalog = await library.DescribeLibraryAsync(new P.DescribeLibraryRequest(), deadline: PrcConnection.Seconds(60));

                    var robot = new P.Robot { PresetRobotClass = "KUKA.KUKA_KR610R11002", RobotDriverClass = "KUKA.KSS_KRL_Driver", InitialBase = new PRC.Core.Classes.Base().ToGRPC() };
                    robot.ToolDictionary.Add("0", new PRC.Core.Classes.Tool().ToGRPC());
                    P.SetupRobotReply setup = await service.SetupRobotAsync(new P.SetupRobotRequest { ClientId = "PRC.Unity.SmokeTest", RobotSetup = robot }, deadline: PrcConnection.Seconds(60));
                    if (string.IsNullOrEmpty(setup.Id)) return "setup failed: " + setup.Status;
                    P.GetRobotDataReply data = await service.GetRobotDataAsync(new P.GetRobotDataRequest { Id = setup.Id }, deadline: PrcConnection.Seconds(60));

                    var task = new PRC.Core.Commands.Task { Name = "Smoke", TaskType = PRC.Core.Primitives.Enums.TaskType.SimulateAndExecuteTask };
                    var group = new PRC.Core.Commands.Motion.Groups.PTPMotionGroup { ToolID = "0", Base = new PRC.Core.Classes.Base() };
                    group.PTPMotions = new PRC.Core.Interfaces.IMotion[]
                    {
                        new PRC.Core.Commands.Motion.Axis(new PRC.Core.Primitives.JointTarget(new float[] { -45, -90, 90, 0, 30, 0 }, 20)),
                        new PRC.Core.Commands.Motion.Axis(new PRC.Core.Primitives.JointTarget(new float[] { 45, -90, 90, 0, 30, 0 }, 20))
                    };
                    task.Commands.Add(group);
                    var request = new P.AddRobotTaskRequest { Id = setup.Id, RobotTask = task.ToGRPC(), RobotSettings = new P.Settings() };
                    request.RobotSettings.SettingsDictionary.Add(setup.RobotSettings.SettingsDictionary);
                    P.AddRobotTaskReply plan = await service.AddRobotTaskAsync(request, deadline: PrcConnection.Seconds(60));
                    P.RobotState state = await service.GetSimulatedRobotStateAsync(new P.GetSimulatedRobotStateRequest { Id = setup.Id, NormalizedState = 0.5f, OmitVariables = true }, deadline: PrcConnection.Seconds(10));

                    return "connected: " + catalog.Robots.Count + " presets on the server, " + data.RobotData.CustomRobot.Geometry.Count + " links of "
                        + data.RobotData.CustomRobot.Name + ", task " + plan.Status + " with " + plan.SimulationResultData.SimulationResults.Count + " samples, "
                        + plan.SimulationResultData.Code.Length + " characters of code, A1 at half time "
                        + (state.AxisPosition != null ? state.AxisPosition.AxisValues[0].ToString("F1", CultureInfo.InvariantCulture) : "?");
                }).GetAwaiter().GetResult();
                Debug.Log("[PRC smoke] " + result);
                exitCode = result.StartsWith("connected") ? 0 : 2;
            }
            catch (Exception e)
            {
                Debug.LogError("[PRC smoke] " + e);
            }
            if (UnityEngine.Application.isBatchMode) EditorApplication.Exit(exitCode);
        }
    }
}
