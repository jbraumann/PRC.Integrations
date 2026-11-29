using UnityEngine;

namespace ChainReaction
{
    /// <summary>
    /// The show around the push: slows time when the robot touches the first domino and lets
    /// the camera's pivot follow the falling wave.
    /// </summary>
    public class ToppleCinematics : MonoBehaviour
    {
        public ChainReactionDirector director;
        public OrbitCamera orbit;

        [Range(0.1f, 1f)] public float slowMotion = 0.55f;
        public bool followWave = true;
        public float followSmoothing = 2.5f;
        [Tooltip("How far the pivot moves from its resting place towards the wave: 0 stays, 1 centres the wave.")]
        [Range(0f, 1f)] public float followAmount = 0.35f;
        [Tooltip("Camera distance during the wave, as a fraction of the distance before it.")]
        [Range(0.3f, 1.2f)] public float followZoom = 0.88f;

        Vector3 restPivot;
        float restDistance;
        float baseFixedTimestep;
        bool active;
        int lastFallen;
        float lastFallTime;

        void Update()
        {
            if (!active && director.PushUnderWay) Begin();
            if (active && (director.State == DemoState.Design || director.State == DemoState.Connecting)) End();
            if (!active) return;

            if (director.FallenCount != lastFallen)
            {
                lastFallen = director.FallenCount;
                lastFallTime = Time.unscaledTime;
            }

            // Back to full speed once the wave has run its course or come to a halt.
            bool waveOver = director.FallenCount >= director.PlacedCount || Time.unscaledTime - lastFallTime > 2f;
            if (director.State == DemoState.Done && waveOver)
            {
                SetTimeScale(1f);
                orbit.pivot = restPivot;
                orbit.distance = restDistance;
                return;
            }

            if (followWave && director.TryGetWaveFront(out Vector3 front))
            {
                float k = 1f - Mathf.Exp(-followSmoothing * Time.unscaledDeltaTime);
                orbit.pivot = Vector3.Lerp(orbit.pivot, Vector3.Lerp(restPivot, front, followAmount), k);
                orbit.distance = Mathf.Lerp(orbit.distance, restDistance * followZoom, k);
            }
        }

        void Begin()
        {
            active = true;
            lastFallen = 0;
            lastFallTime = Time.unscaledTime;
            restPivot = orbit.pivot;
            restDistance = orbit.distance;
            baseFixedTimestep = Time.fixedDeltaTime / Mathf.Max(Time.timeScale, 0.01f);
            SetTimeScale(slowMotion);
        }

        void End()
        {
            active = false;
            SetTimeScale(1f);
            orbit.pivot = restPivot;
            orbit.distance = restDistance;
        }

        void SetTimeScale(float scale)
        {
            if (Mathf.Approximately(Time.timeScale, scale)) return;
            Time.timeScale = scale;
            // Keep the number of physics steps per simulated second.
            Time.fixedDeltaTime = baseFixedTimestep * scale;
        }

        void OnDisable()
        {
            if (active) End();
        }
    }
}
