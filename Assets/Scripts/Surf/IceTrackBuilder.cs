using System.Collections.Generic;
using UnityEngine;

namespace Surfmancer
{
    /// <summary>
    /// Draws ice tracks in real time. Hold the left mouse button: a track starts under your feet and keeps
    /// growing ahead of you, steering toward where the camera aims (mouse = direction, hold time = length).
    /// Turns bank automatically like a roller coaster. Each track costs one charge.
    /// </summary>
    [DefaultExecutionOrder(-10)]
    public class IceTrackBuilder : MonoBehaviour
    {
        [Header("References")]
        public SurferController surfer;
        public Transform aim;
        public Material trackMaterial;
        public LineRenderer beam;
        public Transform beamOrigin;

        [Header("Charges")]
        public int baseMaxCharges = 3;
        public int maxCharges = 3;
        public int charges = 3;

        [Header("Track")]
        public float maxTrackLength = 150f;
        public float step = 1f;
        [Tooltip("Steering limit, degrees per meter of track (sets the minimum turn radius).")]
        public float maxTurnDegPerMeter = 5.5f;
        public float minPitch = -65f;
        public float maxPitch = 55f;
        [Tooltip("How far ahead of the rider the head of the track is kept (seconds of travel).")]
        public float leadTime = 0.3f;
        public float leadMin = 5f;
        public float leadMax = 18f;
        public float maxBank = 65f;
        public float bankSmoothing = 0.25f;
        public float startSpeedMin = 14f;
        public int maxTracks = 8;
        public LayerMask obstacleMask = ~(1 << 2 | 1 << 4); // ignore player and water

        public bool IsBuilding => building != null;
        public float BuildRemaining01 => building != null ? 1f - building.Length / maxTrackLength : 1f;
        public IceTrack BuildingTrack => building;

        IceTrack building;
        Vector3 headDir;
        float bank;
        readonly List<IceTrack> tracks = new List<IceTrack>();

        void Reset()
        {
            surfer = GetComponent<SurferController>();
        }

        void Awake()
        {
            if (surfer == null) surfer = GetComponent<SurferController>();
            if (aim == null && Camera.main != null) aim = Camera.main.transform;
            charges = maxCharges;
        }

        void Update()
        {
            if (!SurfGame.InputEnabled)
            {
                if (building != null) StopBuilding();
                return;
            }

            bool down = Input.GetMouseButtonDown(0) || (ForceHold && !forceHoldPrev);
            bool held = Input.GetMouseButton(0) || ForceHold;
            forceHoldPrev = ForceHold;

            if (down) TryStartTrack();
            if (building != null && !held) StopBuilding();
        }

        /// <summary>Hold the draw button from code (tests, tutorials, AI).</summary>
        public bool ForceHold { get; set; }
        bool forceHoldPrev;

        void FixedUpdate()
        {
            if (building == null) return;

            // jumped off / fell off: stop pouring ice
            if (surfer.CurrentTrack != building)
            {
                StopBuilding();
                return;
            }

            float lead = Mathf.Clamp(surfer.RideSpeed * leadTime, leadMin, leadMax);
            float target = surfer.RideDistance + lead;
            int guard = 0;
            while (building != null && building.Length < target && guard++ < 64)
            {
                if (building.Length >= maxTrackLength)
                {
                    SurfGame.Notify("TRACK MAXED", new Color(0.7f, 0.9f, 1f));
                    StopBuilding();
                    break;
                }
                AddStep();
            }
        }

        void LateUpdate()
        {
            if (beam == null) return;
            bool on = building != null;
            beam.enabled = on;
            if (!on) return;

            var head = building.LastFrame;
            Vector3 from = beamOrigin != null ? beamOrigin.position : transform.position;
            Vector3 to = head.pos + head.up * 0.2f;
            int n = beam.positionCount;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)(n - 1);
                Vector3 p = Vector3.Lerp(from, to, t);
                // jittery frost beam
                p += Random.insideUnitSphere * (Mathf.Sin(t * Mathf.PI) * 0.12f);
                beam.SetPosition(i, p);
            }
            SurfFX.Instance?.HeadFrost(to, head.fwd);
        }

        // ---------------------------------------------------------------- charges

        public void RefillCharges()
        {
            charges = maxCharges;
        }

        public void AddCharges(int amount)
        {
            charges = Mathf.Clamp(charges + amount, 0, maxCharges);
        }

        public void SetMaxCharges(int newMax, bool refill)
        {
            maxCharges = Mathf.Max(1, newMax);
            charges = refill ? maxCharges : Mathf.Min(charges, maxCharges);
        }

        // ---------------------------------------------------------------- building

        void TryStartTrack()
        {
            if (charges <= 0)
            {
                SurfGame.Notify("NO CHARGES — FIND A WATER POOL", new Color(1f, 0.45f, 0.4f));
                return;
            }

            Vector3 start;
            Vector3 dir;
            Vector3 up;
            float speed = surfer.Speed;

            if (surfer.State == SurferController.MoveState.Ride && surfer.CurrentTrack != null)
            {
                // branch a new track from where we are riding
                start = surfer.FeetPosition;
                dir = surfer.RideForward;
                up = surfer.RideUp;
            }
            else
            {
                start = surfer.FeetPosition + Vector3.up * 0.05f;
                Vector3 v = surfer.Velocity;
                dir = v.magnitude > 4f ? v.normalized : AimDirection();
                up = Vector3.up;
            }

            dir = ClampPitch(dir);
            up = Vector3.ProjectOnPlane(up, dir);
            if (up.sqrMagnitude < 1e-4f) up = Vector3.ProjectOnPlane(Vector3.up, dir);
            up.Normalize();

            charges--;
            if (building != null) building.Finish();

            building = IceTrack.Create(trackMaterial);
            tracks.Add(building);
            CullOldTracks();

            headDir = dir;
            bank = 0f;
            building.AddFrame(start, dir, up);

            surfer.AttachToTrack(building, 0f, Mathf.Max(speed, startSpeedMin));
            SurfFX.Instance?.Burst(start, 40);
        }

        void StopBuilding()
        {
            if (building == null) return;
            building.Finish();
            building = null;
        }

        void CullOldTracks()
        {
            tracks.RemoveAll(t => t == null);
            while (tracks.Count > maxTracks)
            {
                if (tracks[0] != null) tracks[0].MeltNow();
                tracks.RemoveAt(0);
            }
        }

        /// <summary>Removes every track (used on respawn).</summary>
        public void ClearTracks()
        {
            StopBuilding();
            foreach (var t in tracks)
                if (t != null) Destroy(t.gameObject);
            tracks.Clear();
        }

        Vector3 AimDirection()
        {
            return aim != null ? aim.forward : transform.forward;
        }

        Vector3 ClampPitch(Vector3 dir)
        {
            Vector3 flat = new Vector3(dir.x, 0f, dir.z);
            if (flat.sqrMagnitude < 1e-4f) flat = aim != null ? new Vector3(aim.forward.x, 0, aim.forward.z) : Vector3.forward;
            if (flat.sqrMagnitude < 1e-4f) flat = Vector3.forward;
            flat.Normalize();
            float pitch = Mathf.Asin(Mathf.Clamp(dir.normalized.y, -1f, 1f)) * Mathf.Rad2Deg;
            pitch = Mathf.Clamp(pitch, minPitch, maxPitch) * Mathf.Deg2Rad;
            return (flat * Mathf.Cos(pitch) + Vector3.up * Mathf.Sin(pitch)).normalized;
        }

        void AddStep()
        {
            var last = building.LastFrame;
            Vector3 aimDir = ClampPitch(AimDirection());
            Vector3 newDir = Vector3.RotateTowards(headDir, aimDir, maxTurnDegPerMeter * Mathf.Deg2Rad * step, 0f).normalized;

            // obstacles: slide along surfaces (hug the ground / walls), stop if it's a head-on hit
            Vector3 castFrom = last.pos + last.up * 0.6f;
            if (Physics.SphereCast(castFrom, 0.45f, newDir, out RaycastHit hit, step + 0.5f, obstacleMask, QueryTriggerInteraction.Ignore))
            {
                Vector3 slide = Vector3.ProjectOnPlane(newDir, hit.normal);
                if (slide.sqrMagnitude < 0.04f || Vector3.Angle(slide, newDir) > 70f)
                {
                    SurfFX.Instance?.Burst(hit.point, 25);
                    StopBuilding();
                    return;
                }
                newDir = (slide.normalized + hit.normal * 0.12f).normalized;
            }

            Vector3 next = last.pos + newDir * step;

            // roller-coaster banking from the horizontal curvature and the current speed
            Vector3 fa = new Vector3(headDir.x, 0, headDir.z);
            Vector3 fb = new Vector3(newDir.x, 0, newDir.z);
            float yawDelta = (fa.sqrMagnitude > 1e-4f && fb.sqrMagnitude > 1e-4f) ? Vector3.SignedAngle(fa, fb, Vector3.up) : 0f;
            float curvature = yawDelta * Mathf.Deg2Rad / step;
            float v = Mathf.Max(surfer.RideSpeed, startSpeedMin);
            float targetBank = Mathf.Clamp(Mathf.Atan(v * v * curvature / surfer.gravity) * Mathf.Rad2Deg, -maxBank, maxBank);
            bank = Mathf.Lerp(bank, targetBank, bankSmoothing);

            Vector3 baseUp = Vector3.ProjectOnPlane(Vector3.up, newDir);
            if (baseUp.sqrMagnitude < 1e-3f) baseUp = Vector3.ProjectOnPlane(last.up, newDir);
            baseUp.Normalize();
            Vector3 up = Quaternion.AngleAxis(-bank, newDir) * baseUp;

            headDir = newDir;
            building.AddFrame(next, newDir, up);
        }
    }
}
