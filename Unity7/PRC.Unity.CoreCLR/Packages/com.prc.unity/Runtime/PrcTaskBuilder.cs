using System.Collections.Generic;
using PRC.Core.Classes;
using PRC.Core.Commands.Action;
using PRC.Core.Commands.Motion;
using PRC.Core.Commands.Motion.Groups;
using PRC.Core.Interfaces;
using PRC.Core.Primitives;
using PRC.Core.Primitives.Enums;
using UnityEngine;
using N = System.Numerics;
using PrcTask = PRC.Core.Commands.Task;

namespace PRC.Unity
{
    /// <summary>
    /// Builds a PRC task from Unity poses. Targets are given in Unity world space and
    /// converted into the robot cell; speeds are given in one unit and converted to what the
    /// robot's vendor expects.
    ///
    /// Every motion method returns the id of the motion it added. PRC stamps that id on the
    /// samples of the move to that target, so a result can be matched to what was asked
    /// (PrcTrajectory.TryGetSpan, GetVerdict).
    /// </summary>
    public class PrcTaskBuilder
    {
        readonly PrcRobot robot;
        readonly PrcTask task = new PrcTask();
        readonly List<IMotion> open = new List<IMotion>();
        bool openIsLinear;
        bool openBlends;
        string openTool;

        public PrcTaskBuilder(PrcRobot robot)
        {
            this.robot = robot;
            ToolId = robot.FirstToolId;
        }

        /// <summary>The tool the following motions run with.</summary>
        public string ToolId { get; set; }

        /// <summary>Blend through the following targets instead of stopping at each one.</summary>
        public bool Blend { get; set; }

        /// <summary>Robot configuration for Cartesian PTP targets; empty is the solver's default.</summary>
        public string Posture { get; set; } = "";

        public int MotionCount { get; private set; }

        // ------------------------------------------------------------------ motions

        /// <summary>A joint move to joint values in degrees.</summary>
        public string Axis(float[] axisValues, float speedPercent)
        {
            var motion = new Axis(new JointTarget((float[])axisValues.Clone(), PrcSpeed.Joint(robot.Vendor, speedPercent)));
            return Add(motion, motion.Data, false);
        }

        /// <summary>A joint move (PTP) to a Cartesian target, as a PRC frame in the cell.</summary>
        public string Ptp(N.Matrix4x4 frame, float speedPercent)
        {
            var motion = new PTP(new CartesianTarget(new CartesianPosition(frame), PrcSpeed.Joint(robot.Vendor, speedPercent), Posture));
            return Add(motion, motion.Data, false);
        }

        /// <summary>A straight move (LIN) of the TCP to a PRC frame in the cell.</summary>
        public string Lin(N.Matrix4x4 frame, float metresPerSecond)
        {
            var motion = new LIN(new CartesianTarget(new CartesianPosition(frame), PrcSpeed.Linear(robot.Vendor, metresPerSecond)));
            return Add(motion, motion.Data, true);
        }

        /// <summary>
        /// A PRC frame for a TCP at a Unity world position, with the tool's Z axis along
        /// <paramref name="approach"/> and its X axis as close to <paramref name="xHint"/>
        /// as possible (both world directions).
        /// </summary>
        public N.Matrix4x4 Frame(Vector3 worldPosition, Vector3 approach, Vector3 xHint)
        {
            Transform cell = robot.transform;
            return PrcConvert.ToPrcMatrix(
                cell.InverseTransformPoint(worldPosition),
                cell.InverseTransformDirection(approach),
                cell.InverseTransformDirection(xHint));
        }

        // ------------------------------------------------------------------ actions

        /// <summary>
        /// Sets a boolean variable, typically a digital output. The name is written into the
        /// program as it is, so it is the controller's: "$OUT[1]" in KRL, a signal with "DO"
        /// in its name in RAPID.
        /// </summary>
        public PrcTaskBuilder SetOutput(string variable, bool value)
        {
            Flush();
            task.Commands.Add(new SetVariable(new Variable(variable, value)));
            return this;
        }

        /// <summary>Waits. The robot stops before a wait.</summary>
        public string Hold(float seconds)
        {
            Flush();
            var hold = new Hold(seconds);
            task.Commands.Add(hold);
            return hold.Data.ID;
        }

        // ------------------------------------------------------------------ result

        /// <summary>
        /// The task. With <paramref name="generateCode"/> PRC also writes the robot program
        /// (SimulationResult.Code and Files); without it the task is only simulated, which
        /// is quicker.
        /// </summary>
        public PrcTask Build(string name, bool generateCode)
        {
            Flush();
            task.Name = name;
            task.TaskType = generateCode ? TaskType.SimulateAndExecuteTask : TaskType.SimulateTask;
            return task;
        }

        string Add(IMotion motion, MetaData data, bool linear)
        {
            // Consecutive motions of one kind share a group, which lets them blend.
            if (open.Count > 0 && (openIsLinear != linear || openBlends != Blend || openTool != ToolId)) Flush();
            openIsLinear = linear;
            openBlends = Blend;
            openTool = ToolId;
            open.Add(motion);
            MotionCount++;
            return data.ID;
        }

        void Flush()
        {
            if (open.Count == 0) return;
            if (openIsLinear)
            {
                task.Commands.Add(new CPMotionGroup(open.ToArray(), openBlends ? "C_DIS" : "") { ToolID = openTool, Base = new Base() });
            }
            else
            {
                task.Commands.Add(new PTPMotionGroup(open.ToArray(), openBlends ? "C_PTP" : "") { ToolID = openTool, Base = new Base() });
            }
            open.Clear();
        }
    }

    /// <summary>
    /// Speed units. PRC passes a speed on in the unit of the robot's controller, so the same
    /// number means different things on different robots. These helpers take one unit and
    /// return the vendor's.
    /// </summary>
    public static class PrcSpeed
    {
        /// <summary>TCP speed taken as "100 %" for an ABB joint move, which RAPID gives in mm/s.</summary>
        public const float AbbFullJointSpeed = 2500f;

        /// <summary>Joint speed taken as "100 %" on a UR, whose joint moves are given in rad/s.</summary>
        public const float UrFullJointSpeed = 3.14f;

        /// <summary>
        /// A joint-move speed from a percentage of the maximum. KUKA, FANUC, NEURA and igus
        /// take the percentage itself; ABB takes mm/s of the TCP, UR rad/s of the leading
        /// joint, scaled here from the two values above.
        /// </summary>
        public static float Joint(PrcVendor vendor, float percent)
        {
            percent = Mathf.Clamp(percent, 0.1f, 100f);
            switch (vendor)
            {
                case PrcVendor.Abb: return AbbFullJointSpeed * percent / 100f;
                case PrcVendor.UniversalRobots: return UrFullJointSpeed * percent / 100f;
                default: return percent;
            }
        }

        /// <summary>A path speed for LIN and CIRC from metres per second. ABB takes mm/s.</summary>
        public static float Linear(PrcVendor vendor, float metresPerSecond)
        {
            return vendor == PrcVendor.Abb ? metresPerSecond * 1000f : metresPerSecond;
        }
    }
}
