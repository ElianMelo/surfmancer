using UnityEngine;

namespace Surfmancer
{
    /// <summary>
    /// Shared particle effects (all built-in ParticleSystems, world simulation space):
    /// snow spray at the feet while riding, frost mist at the track head, bursts, water splashes, speed lines.
    /// </summary>
    public class SurfFX : MonoBehaviour
    {
        public static SurfFX Instance { get; private set; }

        public SurferController surfer;
        public ParticleSystem trail;       // continuous snow/mist behind the rider
        public ParticleSystem frost;       // emitted at the head of the track while drawing
        public ParticleSystem burst;       // ice shards burst
        public ParticleSystem splash;      // water splash
        public ParticleSystem speedLines;  // child of the camera
        public float speedLinesFrom = 28f;

        void Awake() => Instance = this;

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void LateUpdate()
        {
            if (surfer == null) return;

            if (trail != null)
            {
                var em = trail.emission;
                bool riding = surfer.State == SurferController.MoveState.Ride;
                trail.transform.position = surfer.FeetPosition;
                em.rateOverTime = riding ? 20f + surfer.Speed * 3f : 0f;
            }

            if (speedLines != null)
            {
                var em = speedLines.emission;
                float k = Mathf.Clamp01((surfer.Speed - speedLinesFrom) / 40f);
                em.rateOverTime = k * 140f;
            }
        }

        static void Emit(ParticleSystem ps, Vector3 pos, int count, Vector3 velocity = default)
        {
            if (ps == null || count <= 0) return;
            var p = new ParticleSystem.EmitParams
            {
                position = pos,
                applyShapeToPosition = true
            };
            if (velocity != default) p.velocity = velocity;
            ps.Emit(p, count);
        }

        public void Burst(Vector3 pos, int count) => Emit(burst, pos, count);

        public void HeadFrost(Vector3 pos, Vector3 dir)
        {
            if (Time.frameCount % 2 == 0) Emit(frost, pos, 2);
        }

        public void Spray(Vector3 pos, Vector3 vel)
        {
            if (Time.frameCount % 2 == 0) Emit(splash, pos, 2);
        }

        public void Splash(Vector3 pos, float speed) => Emit(splash, pos, Mathf.Clamp((int)(speed * 2.5f), 15, 120));
    }
}
