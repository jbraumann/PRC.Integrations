using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using PrcRobotState = PRC.Core.Primitives.RobotState;

namespace PRC.Unity
{
    /// <summary>
    /// Plays a plan on a PrcRobotView: a clock over the task's simulated time. The time is the
    /// real robot's time as PRC estimates it; <see cref="speed"/> scales it.
    ///
    /// Where the robot is at a time comes from the server: playback asks for the robot's state
    /// at the clock's time, one request at a time, and the server interpolates the motion
    /// (through its inverse kinematics on a straight move) and returns the pose of every link.
    ///
    /// Cues are callbacks at a time on that clock. They fire when playback passes them going
    /// forward, in order, with the robot shown at the cue's own time, and are how a scene
    /// reacts to what the program does (an output that closes a gripper, for example).
    /// </summary>
    [AddComponentMenu("PRC/PRC Playback")]
    public class PrcPlayback : MonoBehaviour
    {
        public PrcRobotView view;

        [Tooltip("Playback speed: 1 is the real robot's speed.")]
        public float speed = 1f;

        [Tooltip("Tint the links of axes PRC flags at the current time.")]
        public bool showAlarms = true;

        [Tooltip("Longest frame time counted, in seconds: after a hitch the robot continues instead of jumping ahead.")]
        public float maxFrameTime = 0.05f;

        public PrcPlan Plan { get; private set; }
        public PrcTrajectory Trajectory { get; private set; }

        /// <summary>The time of the pose that is shown.</summary>
        public float Time { get; private set; }

        public float Duration => Trajectory != null ? Trajectory.Duration : 0f;
        public bool IsPlaying { get; private set; }
        public bool IsAtEnd => Trajectory != null && Time >= Trajectory.Duration;

        /// <summary>The server's last answer.</summary>
        public PrcRobotState CurrentState { get; private set; }

        /// <summary>How long the server's answers take, in milliseconds, averaged over the last ones.</summary>
        public double StateMilliseconds { get; private set; }

        /// <summary>How many robot states the server was asked for since the plan was loaded.</summary>
        public int StateCount { get; private set; }

        public event Action<PrcPlayback> Finished;

        struct Cue
        {
            public float Time;
            public Action Action;
        }

        readonly List<Cue> cues = new List<Cue>();
        int nextCue;
        float clock;            // where playback wants to be; Time follows it
        int epoch;              // changes with every load and seek: an answer from before is dropped
        bool requesting, jumpPending;
        int failures;

        /// <summary>
        /// Loads a plan, clears the cues and shows its start. Null unloads. From the server a
        /// plan can only be played while it is the task the server holds (PrcRobot.ServerPlan):
        /// the last one planned.
        /// </summary>
        public void Load(PrcPlan plan)
        {
            epoch++;
            Plan = plan;
            Trajectory = plan != null ? plan.Trajectory : null;
            cues.Clear();
            nextCue = 0;
            IsPlaying = false;
            Time = clock = 0f;
            failures = 0;
            StateCount = 0;
            CurrentState = null;
            jumpPending = false;
            if (Trajectory == null || Trajectory.SampleCount == 0) return;
            Jump();
        }

        /// <summary>Adds a callback at a time. Add all cues after Load and before Play.</summary>
        public void AddCue(float time, Action action)
        {
            cues.Add(new Cue { Time = time, Action = action });
            cues.Sort((a, b) => a.Time.CompareTo(b.Time));
        }

        public void Play()
        {
            if (Trajectory == null || Trajectory.SampleCount == 0) return;
            if (IsAtEnd) Seek(0f);
            clock = Time;
            IsPlaying = true;
        }

        public void Pause()
        {
            IsPlaying = false;
        }

        /// <summary>
        /// Jumps to a time without firing the cues in between; cues after it stay due.
        /// </summary>
        public void Seek(float time)
        {
            if (Trajectory == null) return;
            epoch++;
            Time = clock = Mathf.Clamp(time, 0f, Trajectory.Duration);
            nextCue = 0;
            while (nextCue < cues.Count && cues[nextCue].Time <= Time) nextCue++;
            Jump();
        }

        /// <summary>Seeks, and returns when the robot is shown there.</summary>
        public async Task SeekAsync(float time)
        {
            Seek(time);
            while (this != null && (requesting || jumpPending)) await Task.Yield();
        }

        void Update()
        {
            if (Trajectory == null) return;
            if (IsPlaying)
            {
                float step = Mathf.Min(UnityEngine.Time.deltaTime, maxFrameTime) * Mathf.Max(0f, speed);
                clock = Mathf.Min(clock + step, Trajectory.Duration);
            }
            Pump();
        }

        /// <summary>The next time to show: the clock's, but no further than the next cue.</summary>
        float NextTarget()
        {
            float target = nextCue < cues.Count ? Mathf.Min(clock, cues[nextCue].Time) : clock;
            return Mathf.Max(target, Time);
        }

        // ------------------------------------------------------------------ poses from the server

        /// <summary>Shows the robot at the current time as a jump, without sweeping there.</summary>
        void Jump()
        {
            jumpPending = true;
            Pump();
        }

        /// <summary>Asks the server for the next pose, unless an answer is still on its way.</summary>
        void Pump()
        {
            if (requesting || Trajectory == null || view == null) return;
            bool jump = jumpPending;
            if (!jump && !IsPlaying) return;
            float target = jump ? Time : NextTarget();
            bool cueDue = nextCue < cues.Count && cues[nextCue].Time <= Time;
            if (!jump && target <= Time && !cueDue) return; // the clock has not moved on

            if (view.Robot.ServerPlan != Plan)
            {
                // The server answers for the task it planned last. Another one was planned
                // since this plan, so its poses would be those of the wrong motion.
                jumpPending = false;
                if (IsPlaying) Debug.LogWarning("[PRC] Playback stopped: the server holds another task than the one loaded. Plan it again, then load and play.", this);
                IsPlaying = false;
                return;
            }
            jumpPending = false;
            Request(target, jump);
        }

        async void Request(float time, bool teleport)
        {
            requesting = true;
            int asked = epoch;
            PrcRobotState state = null;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                state = await view.Robot.GetStateAsync(Trajectory.Duration > 0f ? time / Trajectory.Duration : 0f);
            }
            catch (Exception e)
            {
                Debug.LogException(e, this);
            }
            if (this == null) return;
            requesting = false;
            if (asked != epoch)
            {
                // Loaded or sought meanwhile: this answer is for a time nobody waits for.
                Pump();
                return;
            }

            if (state == null || !view.SetState(state, teleport))
            {
                if (++failures >= 20 && IsPlaying)
                {
                    IsPlaying = false;
                    Debug.LogWarning("[PRC] Playback stopped: the server gave no robot state 20 times in a row.", this);
                }
                return;
            }
            failures = 0;
            StateCount++;
            double took = watch.Elapsed.TotalMilliseconds;
            StateMilliseconds = StateCount == 1 ? took : StateMilliseconds * 0.9 + took * 0.1;
            CurrentState = state;
            Time = time;
            if (showAlarms) view.SetAlarms(state.AxisAlarm);
            Passed();
        }

        // ------------------------------------------------------------------ cues and the end

        /// <summary>
        /// Fires the cues the shown time has reached and ends playback at the end of the plan.
        /// False if a cue loaded another plan or sought, so that the caller stops.
        /// </summary>
        bool Passed()
        {
            int before = epoch;
            while (nextCue < cues.Count && cues[nextCue].Time <= Time)
            {
                Cue cue = cues[nextCue++];
                cue.Action?.Invoke();
                if (epoch != before || Trajectory == null) return false;
            }
            if (IsPlaying && Time >= Trajectory.Duration)
            {
                IsPlaying = false;
                Finished?.Invoke(this);
                if (epoch != before) return false;
            }
            return true;
        }
    }
}
