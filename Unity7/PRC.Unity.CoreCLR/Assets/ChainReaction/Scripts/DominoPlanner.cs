using System;
using System.Collections.Generic;
using PRC.Unity;
using UnityEngine;
using N = System.Numerics;
using PrcTask = PRC.Core.Commands.Task;

namespace ChainReaction
{
    /// <summary>A reach check: one target pair per domino, and the ids to read the answer by.</summary>
    public class ReachRequest
    {
        public PrcTask Task;
        public string PickId;
        public string[] PlaceIds;
        public string[] ApproachIds;
    }

    /// <summary>The build program, and the ids of the motions the scene reacts to.</summary>
    public class BuildRequest
    {
        public struct Step
        {
            /// <summary>Position of the domino in the run.</summary>
            public int Index;

            /// <summary>The move down onto the domino at the dispenser: the gripper closes at its end.</summary>
            public string PickId;

            /// <summary>The move down to the floor: the gripper opens at its end.</summary>
            public string PlaceId;
        }

        public PrcTask Task;
        public List<Step> Steps = new List<Step>();

        /// <summary>The move back home after the last domino. The demo waits at its end.</summary>
        public string WaitId;

        /// <summary>The push against the first domino; null in a program without it.</summary>
        public string PushId;

        /// <summary>Every move of the push: the approach, the way down, the push, the way up.</summary>
        public List<string> PushIds = new List<string>();
    }

    /// <summary>
    /// Turns a row of domino poses into PRC tasks. This is the task-specific half of the demo:
    /// where the robot goes, in what order, how fast, and which output it switches.
    ///
    /// Two tasks, for two purposes:
    /// a reach check, small enough to send on every change of the curve, and the build
    /// program, the complete pick-and-place sequence with the push at its end.
    /// </summary>
    [Serializable]
    public class DominoPlanner
    {
        [Header("Heights above the standing domino's top")]
        [Tooltip("How far above its target the gripper arrives and leaves.")]
        public float approachHeight = 0.12f;

        [Tooltip("Gap between a domino and the floor when the gripper opens.")]
        public float placeGap = 0.001f;

        [Header("Speeds")]
        [Range(1f, 100f)] public float jointSpeedPercent = 80f;
        [Tooltip("Vertical moves at the dispenser and at the floor, m/s.")]
        public float linearSpeed = 0.5f;
        [Tooltip("The push against the first domino, m/s.")]
        public float pushSpeed = 0.12f;

        /// <summary>Arm configuration for every Cartesian target; set per robot by the director.</summary>
        [HideInInspector] public string posture = "";

        [Header("Gripper")]
        public float gripSeconds = 0.15f;
        public float releaseSeconds = 0.1f;

        [Header("Push")]
        [Tooltip("Height of the TCP while pushing.")]
        public float pushHeight = 0.06f;
        public float pushRunUp = 0.07f;
        public float pushFollowThrough = 0.025f;

        /// <summary>
        /// The TCP frame for a domino standing with its foot at <paramref name="foot"/>, lifted
        /// by <paramref name="lift"/>: tool pointing down, its X across the domino's width.
        /// </summary>
        N.Matrix4x4 FrameAt(PrcTaskBuilder builder, PrcRobot robot, Vector3 foot, Vector3 tangent, float tcpHeight, float lift)
        {
            Vector3 across = Vector3.Cross(Vector3.up, tangent);
            // A domino is symmetric, so either side works. Facing away from the robot keeps
            // the wrist from turning half a revolution between neighbours.
            Vector3 outward = foot - robot.transform.position;
            if (Vector3.Dot(across, outward) < 0f) across = -across;
            return builder.Frame(foot + Vector3.up * (tcpHeight + lift), Vector3.down, across);
        }

        /// <summary>Height of the TCP above a domino's foot point while the gripper holds it.</summary>
        static float TcpHeight(DominoShape shape, DominoGripper gripper)
        {
            return shape.height * 0.5f + gripper.HoldOffset(shape.height);
        }

        public ReachRequest BuildReachTask(PrcRobot robot, IReadOnlyList<DominoPose> poses, DominoShape shape, DominoGripper gripper, Transform pickPoint)
        {
            var builder = new PrcTaskBuilder(robot) { Posture = posture };
            float tcpHeight = TcpHeight(shape, gripper);
            var request = new ReachRequest { PlaceIds = new string[poses.Count], ApproachIds = new string[poses.Count] };
            request.PickId = builder.Ptp(FrameAt(builder, robot, pickPoint.position, pickPoint.forward, tcpHeight, 0f), 100f);
            for (int i = 0; i < poses.Count; i++)
            {
                request.ApproachIds[i] = builder.Ptp(FrameAt(builder, robot, poses[i].position, poses[i].tangent, tcpHeight, approachHeight), 100f);
                request.PlaceIds[i] = builder.Ptp(FrameAt(builder, robot, poses[i].position, poses[i].tangent, tcpHeight, placeGap), 100f);
            }
            request.Task = builder.Build("Chain Reaction reach check", false);
            return request;
        }

        public BuildRequest BuildProgram(PrcRobot robot, IReadOnlyList<DominoPose> poses, IReadOnlyList<int> placeable, DominoShape shape,
            DominoGripper gripper, Transform pickPoint, float[] homeAxes, string gripperOutput, bool includePush)
        {
            var builder = new PrcTaskBuilder(robot) { Posture = posture };
            var request = new BuildRequest();
            float tcpHeight = TcpHeight(shape, gripper);

            N.Matrix4x4 pick = FrameAt(builder, robot, pickPoint.position, pickPoint.forward, tcpHeight, 0f);
            N.Matrix4x4 abovePick = FrameAt(builder, robot, pickPoint.position, pickPoint.forward, tcpHeight, approachHeight);

            builder.Axis(homeAxes, jointSpeedPercent);
            foreach (int index in placeable)
            {
                DominoPose pose = poses[index];
                N.Matrix4x4 place = FrameAt(builder, robot, pose.position, pose.tangent, tcpHeight, placeGap);
                N.Matrix4x4 abovePlace = FrameAt(builder, robot, pose.position, pose.tangent, tcpHeight, approachHeight);

                var step = new BuildRequest.Step { Index = index };
                builder.Ptp(abovePick, jointSpeedPercent);
                step.PickId = builder.Lin(pick, linearSpeed);
                builder.SetOutput(gripperOutput, true);
                builder.Hold(gripSeconds);
                builder.Lin(abovePick, linearSpeed);

                builder.Ptp(abovePlace, jointSpeedPercent);
                step.PlaceId = builder.Lin(place, linearSpeed);
                builder.SetOutput(gripperOutput, false);
                builder.Hold(releaseSeconds);
                builder.Lin(abovePlace, linearSpeed);
                request.Steps.Add(step);
            }
            request.WaitId = builder.Axis(homeAxes, jointSpeedPercent);

            if (includePush && placeable.Count > 0)
            {
                // Tip the first domino into the second: come down behind it and push its top.
                DominoPose first = poses[placeable[0]];
                Vector3 start = first.position - first.tangent * pushRunUp;
                Vector3 end = first.position + first.tangent * pushFollowThrough;
                request.PushIds.Add(builder.Ptp(FrameAt(builder, robot, start, first.tangent, pushHeight, approachHeight), jointSpeedPercent));
                request.PushIds.Add(builder.Lin(FrameAt(builder, robot, start, first.tangent, pushHeight, 0f), linearSpeed));
                request.PushId = builder.Lin(FrameAt(builder, robot, end, first.tangent, pushHeight, 0f), pushSpeed);
                request.PushIds.Add(request.PushId);
                request.PushIds.Add(builder.Lin(FrameAt(builder, robot, end, first.tangent, pushHeight, approachHeight), linearSpeed));
                builder.Axis(homeAxes, jointSpeedPercent);
            }

            request.Task = builder.Build("ChainReaction", true);
            return request;
        }
    }
}
