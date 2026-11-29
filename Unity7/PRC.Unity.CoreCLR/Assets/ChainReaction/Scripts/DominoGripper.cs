using UnityEngine;

namespace ChainReaction
{
    /// <summary>
    /// The gripper's behaviour in the scene: takes a domino at the TCP and lets it go. It is
    /// driven by cues at the times the robot program switches the gripper's output; the
    /// geometry and the TCP sent to PRC come from the PrcTool on the same object.
    ///
    /// A held domino is not simulated itself. A box collider of its size on the gripper stands
    /// in for it: the gripper hangs on the robot's last link, a kinematic rigidbody, so what
    /// the domino is carried into is pushed as the robot's own parts push.
    /// </summary>
    public class DominoGripper : MonoBehaviour
    {
        [Tooltip("The tool centre point. A held domino hangs from it along its up axis, the tool's Z.")]
        public Transform tcp;

        [Tooltip("Gap between the TCP and the top of a held domino.")]
        public float clearance = 0.002f;

        [Tooltip("Parts that move apart when the gripper opens, and how far each moves along its own X.")]
        public Transform[] fingers = new Transform[0];
        public float openTravel = 0.006f;

        public Domino Held { get; private set; }

        Vector3[] closedPositions;
        float opening = 1f, openingTarget = 1f;
        BoxCollider heldCollider;

        void Awake()
        {
            closedPositions = new Vector3[fingers.Length];
            for (int i = 0; i < fingers.Length; i++) closedPositions[i] = fingers[i].localPosition;

            var holder = new GameObject("Held Domino Collider");
            holder.layer = gameObject.layer;
            holder.transform.SetParent(tcp, false);
            heldCollider = holder.AddComponent<BoxCollider>();
            heldCollider.enabled = false;
        }

        /// <summary>Distance from the TCP to the centre of a domino it holds.</summary>
        public float HoldOffset(float dominoHeight)
        {
            return dominoHeight * 0.5f + clearance;
        }

        public void Grab(Domino domino)
        {
            if (domino == null) return;
            Held = domino;
            domino.Body.isKinematic = true;
            domino.Collider.enabled = false;
            Transform t = domino.transform;
            t.SetParent(tcp, false);
            // The tool's Z (tcp.up) points away from the flange, into the domino.
            t.localPosition = Vector3.up * HoldOffset(domino.Height);
            t.localRotation = Quaternion.Euler(180f, 0f, 0f);
            openingTarget = 0f;

            heldCollider.transform.localPosition = t.localPosition;
            heldCollider.size = domino.Collider.size;
            heldCollider.sharedMaterial = domino.Collider.sharedMaterial;
            heldCollider.enabled = true;
        }

        /// <summary>Releases the held domino at its planned standing pose and frees it.</summary>
        public Domino Release(Transform newParent)
        {
            Domino domino = Held;
            Held = null;
            openingTarget = 1f;
            heldCollider.enabled = false;
            if (domino == null) return null;
            domino.transform.SetParent(newParent, true);
            domino.Free(domino.StandingPose);
            return domino;
        }

        void Update()
        {
            if (Mathf.Approximately(opening, openingTarget)) return;
            opening = Mathf.MoveTowards(opening, openingTarget, Time.deltaTime * 12f);
            for (int i = 0; i < fingers.Length; i++)
            {
                float side = Mathf.Sign(closedPositions[i].x);
                fingers[i].localPosition = closedPositions[i] + Vector3.right * (side * openTravel * opening);
            }
        }
    }
}
