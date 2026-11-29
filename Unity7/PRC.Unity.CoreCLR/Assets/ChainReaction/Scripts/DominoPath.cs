using System;
using System.Collections.Generic;
using UnityEngine;

namespace ChainReaction
{
    /// <summary>Where one domino stands: its foot point on the floor and the direction of the run.</summary>
    public struct DominoPose
    {
        public Vector3 position;
        public Vector3 tangent;
    }

    /// <summary>
    /// The curve the dominoes follow: a Catmull-Rom spline through handle transforms, flattened
    /// onto the floor. Moving a handle changes the curve; listeners get <see cref="Changed"/>.
    /// </summary>
    public class DominoPath : MonoBehaviour
    {
        [Tooltip("The spline's control points, in order. The run starts at the first.")]
        public List<Transform> handles = new List<Transform>();

        [Range(4, 64)] public int samplesPerSpan = 24;

        /// <summary>Raised when a handle moved and the curve was rebuilt.</summary>
        public event Action Changed;

        public float Length { get; private set; }
        public IReadOnlyList<Vector3> Points => points;

        readonly List<Vector3> points = new List<Vector3>();
        readonly List<float> distances = new List<float>();
        readonly List<Vector3> lastHandlePositions = new List<Vector3>();

        void OnEnable()
        {
            Rebuild();
        }

        void Update()
        {
            if (!HandlesMoved()) return;
            Rebuild();
            Changed?.Invoke();
        }

        bool HandlesMoved()
        {
            if (lastHandlePositions.Count != handles.Count) return true;
            for (int i = 0; i < handles.Count; i++)
                if (handles[i] != null && (handles[i].position - lastHandlePositions[i]).sqrMagnitude > 1e-10f) return true;
            return false;
        }

        public void Rebuild()
        {
            lastHandlePositions.Clear();
            var control = new List<Vector3>();
            float floor = transform.position.y;
            foreach (Transform handle in handles)
            {
                if (handle == null) continue;
                lastHandlePositions.Add(handle.position);
                Vector3 p = handle.position;
                p.y = floor;
                control.Add(p);
            }

            points.Clear();
            distances.Clear();
            Length = 0f;
            if (control.Count < 2) return;

            for (int i = 0; i < control.Count - 1; i++)
            {
                Vector3 p0 = control[Mathf.Max(i - 1, 0)];
                Vector3 p1 = control[i];
                Vector3 p2 = control[i + 1];
                Vector3 p3 = control[Mathf.Min(i + 2, control.Count - 1)];
                int steps = i == control.Count - 2 ? samplesPerSpan + 1 : samplesPerSpan;
                for (int s = 0; s < steps; s++) points.Add(CatmullRom(p0, p1, p2, p3, s / (float)samplesPerSpan));
            }

            distances.Add(0f);
            for (int i = 1; i < points.Count; i++)
            {
                Length += Vector3.Distance(points[i - 1], points[i]);
                distances.Add(Length);
            }
        }

        static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float t2 = t * t, t3 = t2 * t;
            return 0.5f * (2f * p1 + (p2 - p0) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (3f * p1 - p0 - 3f * p2 + p3) * t3);
        }

        /// <summary>Poses along the curve, one every <paramref name="spacing"/> metres of arc length.</summary>
        public void GetPoses(float spacing, List<DominoPose> result)
        {
            result.Clear();
            if (points.Count < 2 || spacing <= 0f) return;
            int segment = 0;
            for (float d = 0f; d <= Length + 1e-4f; d += spacing)
            {
                while (segment < points.Count - 2 && distances[segment + 1] < d) segment++;
                float span = distances[segment + 1] - distances[segment];
                float t = span > 1e-6f ? Mathf.Clamp01((d - distances[segment]) / span) : 0f;
                Vector3 tangent = points[segment + 1] - points[segment];
                if (tangent.sqrMagnitude < 1e-10f) continue;
                result.Add(new DominoPose
                {
                    position = Vector3.Lerp(points[segment], points[segment + 1], t),
                    tangent = tangent.normalized
                });
            }
        }

        /// <summary>
        /// Puts the handles where the demo starts: a wavy arc around <paramref name="centre"/>
        /// (the robot), open towards -X. The number of handles stays as it is.
        /// </summary>
        public void ArrangeDefault(Vector3 centre)
        {
            int count = handles.Count;
            for (int i = 0; i < count; i++)
            {
                if (handles[i] == null) continue;
                float u = count > 1 ? i / (float)(count - 1) : 0f; // 0..1 along the run
                float radians = Mathf.Lerp(-120f, 120f, u) * Mathf.Deg2Rad;
                float radius = 0.68f + 0.11f * Mathf.Sin(u * Mathf.PI * 3f);
                handles[i].position = centre + new Vector3(Mathf.Cos(radians) * radius, 0f, Mathf.Sin(radians) * radius);
            }
            Rebuild();
            Changed?.Invoke();
        }
    }
}
