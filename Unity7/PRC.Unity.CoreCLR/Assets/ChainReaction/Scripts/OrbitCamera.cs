using UnityEngine;
using UnityEngine.InputSystem;

namespace ChainReaction
{
    /// <summary>
    /// Orbits a pivot: right mouse button turns, middle button pans, the wheel zooms.
    /// Other scripts steer it by setting <see cref="pivot"/>, yaw, pitch and distance.
    /// </summary>
    public class OrbitCamera : MonoBehaviour
    {
        public Vector3 pivot = new Vector3(0.2f, 0.25f, 0f);
        public float distance = 2.6f;
        public float yaw = -55f;
        public float pitch = 28f;

        public float minDistance = 0.5f, maxDistance = 5f;
        public float minPitch = 3f, maxPitch = 88f;

        [Tooltip("Keep the horizon out of the picture: the lowest pitch is then half the camera's field of view plus this margin, in degrees. Negative turns the limit off.")]
        public float horizonMargin = 5f;

        [Tooltip("How far the pivot can be panned from where it started, in metres.")]
        public float panRadius = 1.2f;
        public float orbitSpeed = 0.25f, zoomSpeed = 0.12f, smoothing = 10f;

        /// <summary>Set by the UI while the pointer is over it, so no turn, pan or zoom starts there.</summary>
        public bool InputBlocked { get; set; }

        Vector3 shownPivot, homePivot;
        float shownDistance, shownYaw, shownPitch;
        Camera view;
        bool turning, panning;

        /// <summary>The lowest pitch allowed: the top edge of the picture stays below the horizon.</summary>
        public float LowestPitch
        {
            get
            {
                if (horizonMargin < 0f || view == null) return minPitch;
                return Mathf.Max(minPitch, view.fieldOfView * 0.5f + horizonMargin);
            }
        }

        void OnEnable()
        {
            view = GetComponent<Camera>();
            homePivot = pivot;
            pitch = Mathf.Max(pitch, LowestPitch);
            shownPivot = pivot;
            shownDistance = distance;
            shownYaw = yaw;
            shownPitch = pitch;
            Place();
        }

        void LateUpdate()
        {
            Mouse mouse = Mouse.current;
            if (mouse != null)
            {
                // A turn or a pan starts only outside the UI; once started, it follows the mouse anywhere.
                if (mouse.rightButton.wasPressedThisFrame) turning = !InputBlocked;
                if (mouse.middleButton.wasPressedThisFrame) panning = !InputBlocked;
                turning &= mouse.rightButton.isPressed;
                panning &= mouse.middleButton.isPressed;

                Vector2 delta = mouse.delta.ReadValue();
                if (turning)
                {
                    yaw += delta.x * orbitSpeed;
                    pitch = Mathf.Clamp(pitch - delta.y * orbitSpeed, LowestPitch, maxPitch);
                }
                else if (panning)
                {
                    float scale = distance * 0.0012f;
                    Vector3 right = transform.right;
                    Vector3 forward = Vector3.Cross(right, Vector3.up);
                    pivot -= (right * delta.x + forward * delta.y) * scale;
                    pivot = homePivot + Vector3.ClampMagnitude(pivot - homePivot, panRadius);
                }
                float scroll = mouse.scroll.ReadValue().y;
                if (!InputBlocked && Mathf.Abs(scroll) > 0.01f)
                    distance = Mathf.Clamp(distance * (1f - Mathf.Sign(scroll) * zoomSpeed), minDistance, maxDistance);
            }

            float k = 1f - Mathf.Exp(-smoothing * Time.unscaledDeltaTime);
            shownPivot = Vector3.Lerp(shownPivot, pivot, k);
            shownDistance = Mathf.Lerp(shownDistance, distance, k);
            shownYaw = Mathf.Lerp(shownYaw, yaw, k);
            shownPitch = Mathf.Lerp(shownPitch, pitch, k);
            Place();
        }

        void Place()
        {
            Quaternion rotation = Quaternion.Euler(shownPitch, shownYaw, 0f);
            transform.SetPositionAndRotation(shownPivot - rotation * Vector3.forward * shownDistance, rotation);
        }
    }
}
