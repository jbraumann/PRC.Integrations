using System.Collections.Generic;
using UnityEngine;
using P = PRC.GRPC;

namespace PrcBasic
{
    /// <summary>
    /// The task this sample sends, and the path the server simulated for it.
    ///
    /// The task: from a home position, a PTP motion to the first point, then LIN motions
    /// through the others, with the pen pointing down. The path: the TCP positions of the
    /// server's samples, one line per motion, coloured by its kind and by the server's alarms.
    /// </summary>
    public class Toolpath : MonoBehaviour
    {
        [Header("Task")]
        [Tooltip("Joint values in degrees where the robot starts. The PTP motion to the first point starts here.")]
        public float[] homeAxes = { 0f, -90f, 90f, 0f, 60f, 0f };

        [Tooltip("Speed of the PTP motions, in percent of the robot's maximum (KUKA's unit).")]
        [Range(1f, 100f)] public float ptpSpeed = 40f;

        [Tooltip("Speed of the LIN motions, in m/s (KUKA's unit).")]
        public float linSpeed = 0.2f;

        [Header("Look")]
        public Material lineMaterial;
        public float lineWidth = 0.006f;
        public Color ptpColor = new Color(0.55f, 0.3f, 1f);
        public Color linColor = new Color(0.25f, 0.88f, 1f);
        public Color alarmColor = new Color(1f, 0.25f, 0.2f);

        [Tooltip("Brightness of the lines; above 1 they glow.")]
        public float glow = 1.6f;

        readonly List<LineRenderer> lines = new List<LineRenderer>();

        /// <summary>The task for the points, in the order they are given.</summary>
        public P.Task BuildTask(IReadOnlyList<Vector3> points)
        {
            var ptp = new P.MotionGroup { MotionGroupType = P.MotionGroupType.Ptp, ToolId = PrcServer.ToolId, RobotBase = PrcUnits.WorldBase() };
            ptp.Commands.Add(new P.MotionCommand
            {
                AxisMotion = new P.AxisMotion { Data = Id("Home"), Target = new P.JointTarget { AxisValues = { homeAxes }, Speed = { ptpSpeed } } }
            });
            ptp.Commands.Add(new P.MotionCommand
            {
                PtpMotion = new P.PTPMotion { Data = Id("P1"), Target = Target(points[0], ptpSpeed) }
            });

            var lin = new P.MotionGroup { MotionGroupType = P.MotionGroupType.Cp, ToolId = PrcServer.ToolId, RobotBase = PrcUnits.WorldBase() };
            for (int i = 1; i < points.Count; i++)
            {
                lin.Commands.Add(new P.MotionCommand
                {
                    LinMotion = new P.LINMotion { Data = Id("P" + (i + 1)), Target = Target(points[i], linSpeed) }
                });
            }

            var task = new P.Task { Name = "PRC Basic", Type = P.TaskType.SimulateTask };
            task.Payload.Add(new P.TaskPayload { MotionGroupTask = ptp });
            if (lin.Commands.Count > 0) task.Payload.Add(new P.TaskPayload { MotionGroupTask = lin });
            return task;
        }

        /// <summary>A target at a point with the pen pointing down: Z = X × Y = (1, 0, 0) × (0, -1, 0).</summary>
        static P.CartesianTarget Target(Vector3 point, float speed)
        {
            return new P.CartesianTarget
            {
                Position = PrcUnits.Frame(PrcUnits.ToPrc(point), PrcUnits.XAxis, new P.Vector3 { Y = -1 }),
                Speed = { speed }
            };
        }

        /// <summary>The server copies a motion's id onto every sample of that motion.</summary>
        static P.MetaData Id(string id) => new P.MetaData { Id = id };

        /// <summary>Draws the simulated path: one line per motion, through the TCP positions of its samples.</summary>
        public void Show(P.SimulationResult result)
        {
            int count = 0;
            var points = new List<Vector3>();
            string motion = null;
            bool linear = false, alarm = false;
            foreach (P.SimulationResultUnit sample in result.SimulationResults)
            {
                if (sample.Id != motion)
                {
                    Draw(ref count, points, linear, alarm);
                    // A motion starts where the one before it ended.
                    Vector3? start = points.Count > 0 ? points[points.Count - 1] : (Vector3?)null;
                    points.Clear();
                    if (start.HasValue) points.Add(start.Value);
                    motion = sample.Id;
                    linear = sample.MotionType == "LIN";
                    alarm = false;
                }
                points.Add(PrcUnits.Position(sample.Position));
                alarm |= sample.Alarm;
            }
            Draw(ref count, points, linear, alarm);
            for (int i = count; i < lines.Count; i++) lines[i].positionCount = 0;
        }

        void Draw(ref int count, List<Vector3> points, bool linear, bool alarm)
        {
            if (points.Count < 2) return;
            if (count == lines.Count) lines.Add(NewLine());
            LineRenderer line = lines[count++];
            line.positionCount = points.Count;
            line.SetPositions(points.ToArray());
            Color color = alarm ? alarmColor : linear ? linColor : ptpColor;
            if (block == null) block = new MaterialPropertyBlock();
            block.SetColor("_BaseColor", color * glow);
            line.SetPropertyBlock(block);
        }

        MaterialPropertyBlock block;

        LineRenderer NewLine()
        {
            var line = new GameObject("Motion").AddComponent<LineRenderer>();
            line.transform.SetParent(transform, false);
            line.sharedMaterial = lineMaterial;
            line.widthMultiplier = lineWidth;
            line.numCornerVertices = 2;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            return line;
        }
    }
}
