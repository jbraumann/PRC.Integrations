using UnityEngine;
using UnityEngine.InputSystem;

namespace ChainReaction
{
    /// <summary>
    /// The left mouse button: drags a handle of the curve across the floor while the run is
    /// being designed, and otherwise grabs whatever physics object is under the pointer.
    /// </summary>
    public class PointerInteraction : MonoBehaviour
    {
        public Camera viewCamera;
        public ChainReactionDirector director;
        public DominoPath path;

        [Tooltip("How close to a handle the pointer must be, as a fraction of the camera's distance to it.")]
        public float handlePickRadius = 0.03f;
        public float handleHoverScale = 1.5f;

        [Tooltip("Keep handles inside this distance from the robot.")]
        public float maxHandleRadius = 1.6f;

        public float grabStiffness = 25f;
        public float maxGrabSpeed = 6f;

        /// <summary>Set by the UI while the pointer is over it.</summary>
        public bool InputBlocked { get; set; }

        Transform hovered, dragged;
        Vector3 dragOffset;
        Rigidbody grabbed;
        Vector3 grabLocalPoint;
        float grabDepth;
        Vector3[] handleScales;

        void Start()
        {
            handleScales = new Vector3[path.handles.Count];
            for (int i = 0; i < handleScales.Length; i++) handleScales[i] = path.handles[i].localScale;
        }

        void Update()
        {
            Mouse mouse = Mouse.current;
            if (mouse == null || viewCamera == null) return;
            Ray ray = viewCamera.ScreenPointToRay(mouse.position.ReadValue());
            bool designing = director.State == DemoState.Design;

            if (dragged != null)
            {
                if (!mouse.leftButton.isPressed || !designing) dragged = null;
                else if (TryHitFloor(ray, out Vector3 point))
                {
                    Vector3 target = point + dragOffset;
                    Vector3 centre = director.robot.transform.position;
                    Vector3 flat = Vector3.ProjectOnPlane(target - centre, Vector3.up);
                    if (flat.magnitude > maxHandleRadius) flat = flat.normalized * maxHandleRadius;
                    dragged.position = new Vector3(centre.x + flat.x, dragged.position.y, centre.z + flat.z);
                }
            }
            else if (grabbed != null)
            {
                if (!mouse.leftButton.isPressed) grabbed = null;
            }
            else
            {
                SetHovered(designing && !InputBlocked ? FindHandle(ray) : null);
                if (mouse.leftButton.wasPressedThisFrame && !InputBlocked)
                {
                    if (hovered != null && TryHitFloor(ray, out Vector3 point))
                    {
                        dragged = hovered;
                        dragOffset = Vector3.ProjectOnPlane(dragged.position - point, Vector3.up);
                    }
                    else if (Physics.Raycast(ray, out RaycastHit hit, 50f) && hit.rigidbody != null && !hit.rigidbody.isKinematic)
                    {
                        grabbed = hit.rigidbody;
                        grabLocalPoint = grabbed.transform.InverseTransformPoint(hit.point);
                        grabDepth = Vector3.Dot(hit.point - viewCamera.transform.position, viewCamera.transform.forward);
                    }
                }
            }
        }

        void FixedUpdate()
        {
            if (grabbed == null || Mouse.current == null) return;
            // Pull the grabbed point towards the pointer, at the depth it was grabbed at.
            Vector2 screen = Mouse.current.position.ReadValue();
            Vector3 target = viewCamera.ScreenToWorldPoint(new Vector3(screen.x, screen.y, grabDepth));
            Vector3 point = grabbed.transform.TransformPoint(grabLocalPoint);
            Vector3 velocity = Vector3.ClampMagnitude((target - point) * grabStiffness, maxGrabSpeed);
            grabbed.WakeUp();
            grabbed.linearVelocity = velocity;
            grabbed.angularVelocity *= 0.9f;
        }

        Transform FindHandle(Ray ray)
        {
            Transform best = null;
            float bestDistance = float.MaxValue;
            foreach (Transform handle in path.handles)
            {
                if (handle == null) continue;
                Vector3 toHandle = handle.position - ray.origin;
                float along = Vector3.Dot(toHandle, ray.direction);
                if (along <= 0f) continue;
                float distance = Vector3.Cross(ray.direction, toHandle).magnitude;
                if (distance < along * handlePickRadius && distance < bestDistance)
                {
                    best = handle;
                    bestDistance = distance;
                }
            }
            return best;
        }

        void SetHovered(Transform handle)
        {
            if (handle == hovered) return;
            hovered = handle;
            for (int i = 0; i < path.handles.Count && i < handleScales.Length; i++)
                path.handles[i].localScale = handleScales[i] * (path.handles[i] == hovered ? handleHoverScale : 1f);
        }

        bool TryHitFloor(Ray ray, out Vector3 point)
        {
            var floor = new Plane(Vector3.up, new Vector3(0f, path.transform.position.y, 0f));
            if (floor.Raycast(ray, out float enter))
            {
                point = ray.GetPoint(enter);
                return true;
            }
            point = default;
            return false;
        }
    }
}
