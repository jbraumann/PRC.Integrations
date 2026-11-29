using UnityEngine;

namespace ChainReaction
{
    /// <summary>Draws the curve of a DominoPath on the floor with a LineRenderer.</summary>
    [RequireComponent(typeof(LineRenderer))]
    public class DominoPathLine : MonoBehaviour
    {
        public DominoPath path;
        public float heightAboveFloor = 0.003f;

        LineRenderer line;

        void OnEnable()
        {
            line = GetComponent<LineRenderer>();
            path.Changed += Redraw;
            Redraw();
        }

        void OnDisable()
        {
            path.Changed -= Redraw;
        }

        void Redraw()
        {
            line.useWorldSpace = true;
            line.positionCount = path.Points.Count;
            for (int i = 0; i < path.Points.Count; i++) line.SetPosition(i, path.Points[i] + Vector3.up * heightAboveFloor);
        }
    }
}
