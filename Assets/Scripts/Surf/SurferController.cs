using UnityEngine;

namespace Surfmancer
{
    /// <summary>
    /// Momentum-based movement inspired by CS surf:
    ///  - Ground: Quake-style friction/accel with auto bunny-hop (hold Space).
    ///  - Air: Quake air-strafing (A/D + mouse) that preserves speed, light air drag.
    ///  - Steep slopes (surf ramps): treated as air, the frictionless collider slides along them.
    ///  - Ride: locked onto an ice track; gravity along the slope + track boost drive speed.
    ///  - Water: fast = skim over the surface, slow = buoyancy and heavy drag.
    /// </summary>
    [RequireComponent(typeof(Rigidbody), typeof(CapsuleCollider))]
    public class SurferController : MonoBehaviour
    {
        public enum MoveState { Ground, Air, Ride, Water }

        [Header("References")]
        public Transform aim;           // usually the camera
        public Transform visual;        // character model, rotated to lean/bank

        [Header("Gravity")]
        public float gravity = 18f;

        [Header("Ground")]
        public float groundAccel = 12f;
        public float groundMaxSpeed = 9f;
        public float friction = 5f;
        public float stopSpeed = 3f;
        public float jumpSpeed = 7.5f;
        public float maxGroundSlope = 45f;
        public float groundCheckDistance = 0.2f;
        public LayerMask groundMask = ~(1 << 2); // everything but Ignore Raycast (player layer)

        [Header("Air")]
        public float airAccel = 70f;
        public float airWishCap = 1.2f;
        [Tooltip("Fraction of horizontal speed lost per second in the air.")]
        public float airDrag = 0.025f;
        public float maxSpeed = 95f;

        [Header("Ice Track Ride")]
        public float rideHeight = 1.0f;
        [Tooltip("Acceleration the ice gives while riding (m/s²), fades out near the boost cap.")]
        public float trackAccel = 9f;
        public float trackBoostCap = 48f;
        [Tooltip("Multiplier for gravity along the track slope.")]
        public float slopeGain = 1f;
        public float rideDrag = 0.0015f;
        public float minRideSpeed = 5f;
        public float attachRadius = 1.6f;
        public float reattachCooldown = 0.35f;

        [Header("Water")]
        public float skimSpeed = 16f;
        public float skimDrag = 0.12f;
        public float waterDrag = 1.6f;
        public float buoyancy = 28f;
        public float swimSpeed = 5f;

        public MoveState State { get; private set; } = MoveState.Air;
        public Vector3 Velocity => State == MoveState.Ride ? rideVelocity : rb.linearVelocity;
        public float Speed => Velocity.magnitude;
        public float HorizontalSpeed { get { var v = Velocity; v.y = 0; return v.magnitude; } }
        public IceTrack CurrentTrack { get; private set; }
        public float RideDistance { get; private set; }
        public float RideSpeed { get; private set; }
        public Vector3 RideForward { get; private set; } = Vector3.forward;
        public Vector3 RideUp { get; private set; } = Vector3.up;
        public bool InWater => water != null;
        public Vector3 FeetPosition => State == MoveState.Ride ? transform.position - RideUp * rideHeight
                                                               : transform.position - Vector3.up * (capsule.height * 0.5f);

        Rigidbody rb;
        CapsuleCollider capsule;
        Vector3 rideVelocity;
        bool jumpPressed;
        bool jumpHeld;
        Vector2 moveInput;
        bool grounded;
        Vector3 groundNormal = Vector3.up;
        IceTrack lastTrack;
        float reattachTime;
        WaterBody water;

        void Awake()
        {
            rb = GetComponent<Rigidbody>();
            capsule = GetComponent<CapsuleCollider>();
            rb.useGravity = false;
            rb.freezeRotation = true;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            if (aim == null && Camera.main != null) aim = Camera.main.transform;
        }

        void Update()
        {
            bool inputOn = SurfGame.InputEnabled;
            moveInput = inputOn ? new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical")) : Vector2.zero;
            jumpHeld = inputOn && Input.GetKey(KeyCode.Space);
            if (inputOn && Input.GetKeyDown(KeyCode.Space)) jumpPressed = true;

            UpdateVisual();
        }

        void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;

            if (State == MoveState.Ride)
            {
                RideStep(dt);
                jumpPressed = false;
                return;
            }

            CheckGround();
            Vector3 vel = rb.linearVelocity;
            vel.y -= gravity * dt;

            Vector3 wishDir = WishDirection();

            if (water != null && FeetPosition.y < water.SurfaceY + 0.05f)
            {
                State = MoveState.Water;
                WaterStep(ref vel, wishDir, dt);
            }
            else if (grounded)
            {
                State = MoveState.Ground;
                if (jumpHeld || jumpPressed)
                {
                    // bunny hop: no friction on the jump frame keeps momentum
                    vel.y = jumpSpeed;
                    grounded = false;
                    State = MoveState.Air;
                }
                else
                {
                    ApplyFriction(ref vel, dt);
                    Accelerate(ref vel, wishDir, groundMaxSpeed, groundAccel, dt);
                    vel = Vector3.ProjectOnPlane(vel, groundNormal);
                }
            }
            else
            {
                State = MoveState.Air;
                AirAccelerate(ref vel, wishDir, dt);
                float k = Mathf.Clamp01(1f - airDrag * dt);
                vel.x *= k;
                vel.z *= k;
            }

            if (vel.magnitude > maxSpeed) vel = vel.normalized * maxSpeed;
            rb.linearVelocity = vel;
            jumpPressed = false;

            if (State == MoveState.Air) TryAttachToNearbyTrack();
        }

        // ---------------------------------------------------------------- movement helpers

        Vector3 WishDirection()
        {
            if (aim == null) return Vector3.zero;
            Vector3 f = aim.forward; f.y = 0; f.Normalize();
            Vector3 r = aim.right; r.y = 0; r.Normalize();
            Vector3 wish = f * moveInput.y + r * moveInput.x;
            return wish.sqrMagnitude > 1e-4f ? wish.normalized : Vector3.zero;
        }

        void CheckGround()
        {
            float radius = capsule.radius * 0.95f;
            Vector3 origin = transform.position;
            float castDist = capsule.height * 0.5f - radius + groundCheckDistance;
            grounded = false;
            groundNormal = Vector3.up;
            if (rb.linearVelocity.y > jumpSpeed * 0.5f) return; // still rising from a jump

            if (Physics.SphereCast(origin, radius, Vector3.down, out RaycastHit hit, castDist, groundMask, QueryTriggerInteraction.Ignore))
            {
                if (Vector3.Angle(hit.normal, Vector3.up) <= maxGroundSlope)
                {
                    grounded = true;
                    groundNormal = hit.normal;
                }
            }
        }

        void ApplyFriction(ref Vector3 vel, float dt)
        {
            Vector3 h = new Vector3(vel.x, 0, vel.z);
            float speed = h.magnitude;
            if (speed < 0.01f) { vel.x = 0; vel.z = 0; return; }
            float control = Mathf.Max(speed, stopSpeed);
            float newSpeed = Mathf.Max(0, speed - control * friction * dt);
            h *= newSpeed / speed;
            vel.x = h.x; vel.z = h.z;
        }

        static void Accelerate(ref Vector3 vel, Vector3 wishDir, float wishSpeed, float accel, float dt)
        {
            if (wishDir == Vector3.zero) return;
            float current = Vector3.Dot(vel, wishDir);
            float add = wishSpeed - current;
            if (add <= 0) return;
            vel += wishDir * Mathf.Min(accel * wishSpeed * dt, add);
        }

        void AirAccelerate(ref Vector3 vel, Vector3 wishDir, float dt)
        {
            if (wishDir == Vector3.zero) return;
            // Quake/CS air strafe: the wish speed is capped, so turning the mouse while strafing gains speed.
            float current = Vector3.Dot(vel, wishDir);
            float add = airWishCap - current;
            if (add <= 0) return;
            vel += wishDir * Mathf.Min(airAccel * groundMaxSpeed * dt, add);
        }

        void WaterStep(ref Vector3 vel, Vector3 wishDir, float dt)
        {
            float surface = water.SurfaceY;
            float feet = FeetPosition.y;
            Vector3 h = new Vector3(vel.x, 0, vel.z);

            if (h.magnitude > skimSpeed)
            {
                // skim across the surface like a skipping stone
                float k = Mathf.Clamp01(1f - skimDrag * dt);
                vel.x *= k; vel.z *= k;
                if (feet < surface) vel.y = Mathf.Max(vel.y, (surface - feet) / dt * 0.5f);
                if (jumpHeld || jumpPressed) vel.y = jumpSpeed;
                SurfFX.Instance?.Spray(FeetPosition, vel);
            }
            else
            {
                float submerged = Mathf.Clamp(surface - feet, 0f, 1.6f);
                vel.y += buoyancy * submerged * dt;
                float k = Mathf.Clamp01(1f - waterDrag * dt);
                vel *= k;
                Accelerate(ref vel, wishDir, swimSpeed, 4f, dt);
                if ((jumpHeld || jumpPressed) && submerged < 1.2f) vel.y = jumpSpeed * 1.3f; // strong enough to hop over a pool rim
            }
        }

        // ---------------------------------------------------------------- ice track riding

        public void AttachToTrack(IceTrack track, float dist, float speed)
        {
            CurrentTrack = track;
            RideDistance = dist;
            RideSpeed = Mathf.Clamp(speed, minRideSpeed, maxSpeed);
            State = MoveState.Ride;
            rb.isKinematic = true;
            track.Sample(dist, out _, out Vector3 fwd, out Vector3 up);
            RideForward = fwd;
            RideUp = up;
            rideVelocity = fwd * RideSpeed;
        }

        public void Detach(bool jump)
        {
            if (State != MoveState.Ride) return;
            lastTrack = CurrentTrack;
            reattachTime = Time.time + reattachCooldown;
            CurrentTrack = null;
            State = MoveState.Air;
            rb.isKinematic = false;
            Vector3 v = RideForward * RideSpeed;
            if (jump) v += RideUp * jumpSpeed;
            rb.linearVelocity = v;
        }

        void RideStep(float dt)
        {
            var track = CurrentTrack;
            if (track == null || !track.Rideable)
            {
                CurrentTrack = track;
                Detach(false);
                return;
            }

            track.Sample(RideDistance, out _, out Vector3 fwd, out _);

            float a = -gravity * fwd.y * slopeGain;                                   // downhill gains, uphill costs
            a += trackAccel * Mathf.Clamp01((trackBoostCap - RideSpeed) / 10f);       // the ice pushes you
            a -= rideDrag * RideSpeed * RideSpeed;                                    // air resistance
            RideSpeed = Mathf.Clamp(RideSpeed + a * dt, minRideSpeed, maxSpeed);
            RideDistance += RideSpeed * dt;

            if (RideDistance >= track.Length)
            {
                if (track.Finished)
                {
                    RideDistance = track.Length;
                    track.Sample(RideDistance, out _, out fwd, out Vector3 endUp);
                    RideForward = fwd; RideUp = endUp;
                    Detach(false);
                    return;
                }
                RideDistance = track.Length;
            }

            track.Sample(RideDistance, out Vector3 pos, out fwd, out Vector3 up);
            RideForward = fwd;
            RideUp = up;
            rideVelocity = fwd * RideSpeed;
            rb.MovePosition(pos + up * rideHeight);

            if (jumpPressed) Detach(true);
        }

        void TryAttachToNearbyTrack()
        {
            Vector3 vel = rb.linearVelocity;
            Vector3 deck = transform.position - Vector3.up * rideHeight;
            float r2 = attachRadius * attachRadius;

            foreach (var track in IceTrack.Active)
            {
                if (!track.Rideable || track.Length < 3f) continue;
                if (track == lastTrack && Time.time < reattachTime) continue;

                float d2 = track.ClosestPoint(deck, out float dist);
                if (d2 > r2 || dist > track.Length - 1.5f) continue;

                track.Sample(dist, out Vector3 p, out Vector3 fwd, out Vector3 up);
                if (Vector3.Dot(transform.position - p, up) < 0f) continue;  // must land from above
                float along = Vector3.Dot(vel, fwd);
                if (along <= 0f) continue;                                    // tracks are one-way

                float speed = Mathf.Max(along, vel.magnitude * 0.85f);
                AttachToTrack(track, dist, speed);
                SurfFX.Instance?.Burst(p, 12);
                return;
            }
        }

        // ---------------------------------------------------------------- water / respawn

        public void AddSpeed(float amount)
        {
            if (State == MoveState.Ride)
            {
                RideSpeed = Mathf.Min(RideSpeed + amount, maxSpeed);
                return;
            }
            Vector3 v = rb.linearVelocity;
            Vector3 dir = v.sqrMagnitude > 1f ? v.normalized : (aim != null ? aim.forward : transform.forward);
            rb.linearVelocity = Vector3.ClampMagnitude(v + dir * amount, maxSpeed);
        }

        public void EnterWater(WaterBody body) => water = body;

        public void ExitWater(WaterBody body)
        {
            if (water == body) water = null;
        }

        public void Teleport(Vector3 position, Vector3 forward, float speed)
        {
            if (State == MoveState.Ride) Detach(false);
            water = null;
            rb.isKinematic = false;
            rb.position = position;
            transform.position = position;
            rb.linearVelocity = forward.normalized * speed;
            State = MoveState.Air;
        }

        // ---------------------------------------------------------------- visuals

        void UpdateVisual()
        {
            if (visual == null) return;
            Quaternion target;
            if (State == MoveState.Ride)
            {
                target = Quaternion.LookRotation(RideForward, RideUp);
            }
            else
            {
                Vector3 v = Velocity; v.y = 0;
                Vector3 f = v.sqrMagnitude > 1f ? v.normalized : visual.forward;
                f.y = 0;
                if (f.sqrMagnitude < 1e-4f) f = Vector3.forward;
                // lean into air-strafe turns
                float lean = -moveInput.x * Mathf.Clamp01(HorizontalSpeed / 15f) * 20f;
                target = Quaternion.LookRotation(f, Vector3.up) * Quaternion.Euler(0, 0, lean);
            }
            visual.rotation = Quaternion.Slerp(visual.rotation, target, 1f - Mathf.Exp(-12f * Time.deltaTime));
        }
    }
}
