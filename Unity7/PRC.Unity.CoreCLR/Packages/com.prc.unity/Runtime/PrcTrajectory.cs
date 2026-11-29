using System;
using System.Collections.Generic;
using PRC.Core.Classes;

namespace PRC.Unity
{
    /// <summary>PRC's finding for a motion or a sample, worst last.</summary>
    public enum PrcVerdict
    {
        /// <summary>No sample of the motion is in the result.</summary>
        NotPlanned,
        Ok,
        Singularity,
        Collision,
        OutOfReach
    }

    /// <summary>
    /// The simulated motion of a task: PRC's samples (joint values over time, with their
    /// flags) indexed for playback and for looking a motion up by the id of its command.
    /// </summary>
    public class PrcTrajectory
    {
        public struct Span
        {
            public int First;
            public int Last;
            public float Start;
            public float End;
            public PrcVerdict Verdict;
        }

        readonly List<SimulationResultUnit> units;
        readonly Dictionary<string, Span> spans = new Dictionary<string, Span>();

        public PrcTrajectory(SimulationResult result)
        {
            units = result.SimulationResultData ?? new List<SimulationResultUnit>();
            for (int i = 0; i < units.Count; i++)
            {
                SimulationResultUnit unit = units[i];
                if (string.IsNullOrEmpty(unit.ID)) continue;
                PrcVerdict verdict = VerdictOf(unit);
                if (spans.TryGetValue(unit.ID, out Span span))
                {
                    span.Last = i;
                    span.End = unit.Time;
                    if (verdict > span.Verdict) span.Verdict = verdict;
                    spans[unit.ID] = span;
                }
                else
                {
                    spans[unit.ID] = new Span { First = i, Last = i, Start = unit.Time, End = unit.Time, Verdict = verdict };
                }
            }
            Duration = units.Count > 0 ? units[units.Count - 1].Time : 0f;
            AxisCount = units.Count > 0 ? units[0].AxisValues.Length : 0;
        }

        /// <summary>Seconds, as PRC estimates the real robot's run.</summary>
        public float Duration { get; }

        public int AxisCount { get; }
        public int SampleCount => units.Count;
        public SimulationResultUnit this[int index] => units[index];

        public static PrcVerdict VerdictOf(SimulationResultUnit unit)
        {
            if (Any(unit.IsOutOfReach) || Any(unit.ExternalAxisOutOfReach)) return PrcVerdict.OutOfReach;
            if (Any(unit.IsColliding)) return PrcVerdict.Collision;
            if (Any(unit.IsSingularity)) return PrcVerdict.Singularity;
            return PrcVerdict.Ok;
        }

        /// <summary>The samples of one motion, by the id in its command's MetaData.</summary>
        public bool TryGetSpan(string motionId, out Span span)
        {
            return spans.TryGetValue(motionId ?? "", out span);
        }

        /// <summary>The worst finding over a motion's samples (the move to its target included).</summary>
        public PrcVerdict GetVerdict(string motionId)
        {
            return TryGetSpan(motionId, out Span span) ? span.Verdict : PrcVerdict.NotPlanned;
        }

        /// <summary>The finding at the motion's programmed target only: its last sample.</summary>
        public PrcVerdict GetTargetVerdict(string motionId)
        {
            return TryGetSpan(motionId, out Span span) ? VerdictOf(units[span.Last]) : PrcVerdict.NotPlanned;
        }

        /// <summary>
        /// Joint values at <paramref name="time"/>, interpolated between the two samples around
        /// it. Returns the index of the sample at or before the time, -1 without samples.
        /// </summary>
        public int Sample(float time, float[] axisValues)
        {
            if (units.Count == 0) return -1;
            int index = IndexAt(time);
            float[] a = units[index].AxisValues;
            int count = Math.Min(axisValues.Length, a.Length);
            if (index >= units.Count - 1)
            {
                Array.Copy(a, axisValues, count);
                return index;
            }
            SimulationResultUnit next = units[index + 1];
            float span = next.Time - units[index].Time;
            float t = span > 1e-6f ? Math.Clamp((time - units[index].Time) / span, 0f, 1f) : 0f;
            float[] b = next.AxisValues;
            for (int i = 0; i < count; i++) axisValues[i] = a[i] + (b[i] - a[i]) * t;
            return index;
        }

        /// <summary>Index of the last sample at or before <paramref name="time"/>.</summary>
        public int IndexAt(float time)
        {
            int low = 0, high = units.Count - 1;
            while (low < high)
            {
                int mid = (low + high + 1) / 2;
                if (units[mid].Time <= time) low = mid;
                else high = mid - 1;
            }
            return low;
        }

        static bool Any(bool[] flags)
        {
            if (flags == null) return false;
            for (int i = 0; i < flags.Length; i++)
                if (flags[i]) return true;
            return false;
        }
    }
}
