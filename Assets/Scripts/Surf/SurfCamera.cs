using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Surfmancer
{
    /// <summary>
    /// Third-person orbit camera. The camera's forward is the aim direction used to draw tracks.
    /// Speed drives FOV, pull-back, shake and a few post-processing overrides.
    /// The mouse wheel zooms in and out; zooming all the way in switches to first person.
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

        [Header("Zoom (mouse wheel)")]
        public float maxDistance = 14f;
        [Tooltip("Closest third-person distance. Scrolling in past this switches to first person.")]
        public float minThirdPersonDistance = 1.5f;
        public float zoomStep = 1f;
        public float zoomSmoothing = 12f;
        [Tooltip("Eye height above the surfer's center, used in first person.")]
        public float eyeHeight = 0.7f;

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
        float targetDistance;
        float currentDistance;
        Renderer[] bodyRenderers;
        ShadowCastingMode[] bodyShadowModes;
        bool bodyHidden;

        public bool IsFirstPerson => targetDistance <= 0f;

        void Start()
        {
            cam = GetComponent<Camera>();
            if (target != null) yaw = target.transform.eulerAngles.y;
            targetDistance = currentDistance = Mathf.Clamp(distance, minThirdPersonDistance, maxDistance);
            CacheBodyRenderers();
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
                HandleZoom(Input.mouseScrollDelta.y);
            }

            currentDistance = Mathf.Lerp(currentDistance, targetDistance, 1f - Mathf.Exp(-zoomSmoothing * Time.deltaTime));
            if (Mathf.Abs(currentDistance - targetDistance) < 0.01f) currentDistance = targetDistance;
            // 0 = third person, 1 = first person; blends pivot height and speed pull-back as the camera closes in
            float fp = 1f - Mathf.Clamp01(currentDistance / minThirdPersonDistance);
            SetBodyHidden(currentDistance < 0.6f);

            smoothedSpeed = Mathf.Lerp(smoothedSpeed, target.Speed, 1f - Mathf.Exp(-4f * Time.deltaTime));
            float k = Mathf.Clamp01(smoothedSpeed / speedForMaxFx);

            Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
            Vector3 pivot = target.transform.position + Vector3.up * Mathf.Lerp(height, eyeHeight, fp);
            float dist = currentDistance + extraDistance * k * (1f - fp);

            Vector3 desired = pivot - rot * Vector3.forward * dist;
            if (dist > 0.01f && Physics.SphereCast(pivot, collisionRadius, (desired - pivot).normalized, out RaycastHit hit, dist, collisionMask, QueryTriggerInteraction.Ignore))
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

        void HandleZoom(float scroll)
        {
            if (Mathf.Abs(scroll) < 0.01f) return;
            if (scroll > 0f) // wheel up: zoom in
            {
                if (targetDistance <= minThirdPersonDistance + 0.01f) targetDistance = 0f; // snap into first person
                else targetDistance = Mathf.Max(minThirdPersonDistance, targetDistance - zoomStep * scroll);
            }
            else // wheel down: zoom out
            {
                if (targetDistance <= 0f) targetDistance = minThirdPersonDistance; // leave first person
                else targetDistance = Mathf.Min(maxDistance, targetDistance - zoomStep * scroll);
            }
        }

        void CacheBodyRenderers()
        {
            if (target == null || target.visual == null) return;
            var all = target.visual.GetComponentsInChildren<Renderer>(true);
            var list = new System.Collections.Generic.List<Renderer>();
            foreach (var r in all)
                if (r is MeshRenderer || r is SkinnedMeshRenderer) list.Add(r); // leave particles/trails visible
            bodyRenderers = list.ToArray();
            bodyShadowModes = new ShadowCastingMode[bodyRenderers.Length];
            for (int i = 0; i < bodyRenderers.Length; i++) bodyShadowModes[i] = bodyRenderers[i].shadowCastingMode;
        }

        // In first person the body only casts shadows, so it doesn't block the view.
        void SetBodyHidden(bool hidden)
        {
            if (hidden == bodyHidden || bodyRenderers == null) return;
            bodyHidden = hidden;
            for (int i = 0; i < bodyRenderers.Length; i++)
            {
                if (bodyRenderers[i] == null) continue;
                bodyRenderers[i].shadowCastingMode = hidden ? ShadowCastingMode.ShadowsOnly : bodyShadowModes[i];
            }
        }
    }
}
