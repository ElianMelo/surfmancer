using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Surfmancer
{
    /// <summary>
    /// Third-person orbit camera. The camera's forward is the aim direction used to draw tracks.
    /// Speed drives FOV, pull-back, shake and a few post-processing overrides.
    /// </summary>
    public class SurfCamera : MonoBehaviour
    {
        public SurferController target;
        public Volume volume;

        [Header("Orbit")]
        public float distance = 6f;
        public float height = 1.5f;
        public float sensitivity = 2.2f;
        public float minPitch = -70f;
        public float maxPitch = 80f;
        public float collisionRadius = 0.3f;
        public LayerMask collisionMask = ~(1 << 2 | 1 << 4);

        [Header("Speed feel")]
        public float baseFov = 70f;
        public float maxFov = 100f;
        public float speedForMaxFx = 60f;
        public float extraDistance = 2.5f;
        public float shake = 0.06f;

        Camera cam;
        float yaw;
        float pitch = 10f;
        float smoothedSpeed;
        ChromaticAberration chroma;
        LensDistortion lens;
        Vignette vignette;
        MotionBlur motionBlur;

        void Start()
        {
            cam = GetComponent<Camera>();
            if (target != null) yaw = target.transform.eulerAngles.y;
            if (volume != null && volume.profile != null)
            {
                var profile = volume.profile; // instantiates a runtime copy
                profile.TryGet(out chroma);
                profile.TryGet(out lens);
                profile.TryGet(out vignette);
                profile.TryGet(out motionBlur);
            }
        }

        public void SetYaw(float newYaw)
        {
            yaw = newYaw;
            pitch = 10f;
        }

        public void SetAim(float newYaw, float newPitch)
        {
            yaw = newYaw;
            pitch = Mathf.Clamp(newPitch, minPitch, maxPitch);
        }

        void LateUpdate()
        {
            if (target == null) return;

            if (SurfGame.InputEnabled)
            {
                yaw += Input.GetAxis("Mouse X") * sensitivity;
                pitch -= Input.GetAxis("Mouse Y") * sensitivity;
                pitch = Mathf.Clamp(pitch, minPitch, maxPitch);
            }

            smoothedSpeed = Mathf.Lerp(smoothedSpeed, target.Speed, 1f - Mathf.Exp(-4f * Time.deltaTime));
            float k = Mathf.Clamp01(smoothedSpeed / speedForMaxFx);

            Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
            Vector3 pivot = target.transform.position + Vector3.up * height;
            float dist = distance + extraDistance * k;

            Vector3 desired = pivot - rot * Vector3.forward * dist;
            if (Physics.SphereCast(pivot, collisionRadius, (desired - pivot).normalized, out RaycastHit hit, dist, collisionMask, QueryTriggerInteraction.Ignore))
                desired = pivot + (desired - pivot).normalized * Mathf.Max(0.5f, hit.distance);

            float s = shake * k * k;
            Vector3 jitter = new Vector3(Mathf.PerlinNoise(Time.time * 25f, 0f) - 0.5f, Mathf.PerlinNoise(0f, Time.time * 25f) - 0.5f, 0f) * s;

            transform.SetPositionAndRotation(desired + rot * jitter, rot);
            if (cam != null) cam.fieldOfView = Mathf.Lerp(baseFov, maxFov, k);

            if (chroma != null) chroma.intensity.Override(Mathf.Lerp(0.03f, 0.35f, k * k));
            if (lens != null) lens.intensity.Override(Mathf.Lerp(0f, -0.25f, k * k));
            if (vignette != null) vignette.intensity.Override(Mathf.Lerp(0.22f, 0.4f, k));
            if (motionBlur != null) motionBlur.intensity.Override(Mathf.Lerp(0f, 0.35f, k));
        }
    }
}
