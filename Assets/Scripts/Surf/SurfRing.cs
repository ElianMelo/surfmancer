using UnityEngine;

namespace Surfmancer
{
    /// <summary>
    /// Checkpoint ring. Fly through it to collect: +1 charge, a speed boost, and it becomes the respawn point.
    /// The final ring ends the run once every other ring is collected (or always, if requireAll is off).
    /// Builds its own torus mesh; the ring faces along transform.forward.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer), typeof(BoxCollider))]
    public class SurfRing : MonoBehaviour
    {
        public float radius = 5f;
        public float thickness = 0.45f;
        public bool isFinish;
        public float speedBoost = 4f;
        public Color idleColor = new Color(0.4f, 0.95f, 1f);
        public Color collectedColor = new Color(0.25f, 0.3f, 0.4f);
        public Color finishColor = new Color(1f, 0.8f, 0.3f);

        public bool Collected { get; private set; }

        MeshRenderer meshRenderer;
        MaterialPropertyBlock mpb;
        float pulse;

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");

        void Awake()
        {
            var mf = GetComponent<MeshFilter>();
            mf.sharedMesh = BuildTorus(radius, thickness, 48, 12);
            var box = GetComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = new Vector3(radius * 2f, radius * 2f, 2.5f);
            meshRenderer = GetComponent<MeshRenderer>();
            mpb = new MaterialPropertyBlock();
            ApplyColor(isFinish ? finishColor : idleColor, 2.2f);
        }

        void Update()
        {
            pulse = Mathf.MoveTowards(pulse, 0f, Time.deltaTime * 2f);
            if (!Collected)
            {
                float glow = 1.6f + Mathf.Sin(Time.time * 3f + transform.position.x) * 0.5f;
                ApplyColor(isFinish ? finishColor : idleColor, glow);
            }
        }

        void ApplyColor(Color c, float emission)
        {
            meshRenderer.GetPropertyBlock(mpb);
            mpb.SetColor(BaseColorId, c);
            mpb.SetColor(EmissionId, c * emission);
            meshRenderer.SetPropertyBlock(mpb);
        }

        void OnTriggerEnter(Collider other)
        {
            if (Collected) return;
            var surfer = other.GetComponentInParent<SurferController>();
            if (surfer == null || SurfGame.Instance == null) return;
            if (isFinish && !SurfGame.Instance.CanFinish)
            {
                SurfGame.Notify($"COLLECT ALL RINGS FIRST ({SurfGame.Instance.RingsCollected}/{SurfGame.Instance.RingsTotal})", new Color(1f, 0.7f, 0.3f));
                return;
            }

            Collected = true;
            ApplyColor(collectedColor, 0.2f);

            var builder = surfer.GetComponent<IceTrackBuilder>();
            if (builder != null) builder.AddCharges(1);

            SurfFX.Instance?.Burst(transform.position, 60);
            SurfGame.Instance.OnRingCollected(this, surfer, speedBoost);
        }

        public void ResetRing()
        {
            Collected = false;
            ApplyColor(isFinish ? finishColor : idleColor, 2.2f);
        }

        public static Mesh BuildTorus(float R, float r, int segments, int sides)
        {
            var mesh = new Mesh { name = "Torus" };
            var verts = new Vector3[(segments + 1) * (sides + 1)];
            var normals = new Vector3[verts.Length];
            var uvs = new Vector2[verts.Length];
            var tris = new int[segments * sides * 6];
            int vi = 0;
            for (int i = 0; i <= segments; i++)
            {
                float u = i / (float)segments * Mathf.PI * 2f;
                Vector3 center = new Vector3(Mathf.Cos(u), Mathf.Sin(u), 0f) * R;
                for (int j = 0; j <= sides; j++)
                {
                    float v = j / (float)sides * Mathf.PI * 2f;
                    Vector3 n = new Vector3(Mathf.Cos(u) * Mathf.Cos(v), Mathf.Sin(u) * Mathf.Cos(v), Mathf.Sin(v));
                    verts[vi] = center + n * r;
                    normals[vi] = n;
                    uvs[vi] = new Vector2(i / (float)segments, j / (float)sides);
                    vi++;
                }
            }
            int ti = 0;
            for (int i = 0; i < segments; i++)
            {
                for (int j = 0; j < sides; j++)
                {
                    int a = i * (sides + 1) + j;
                    int b = a + sides + 1;
                    tris[ti++] = a; tris[ti++] = a + 1; tris[ti++] = b;
                    tris[ti++] = a + 1; tris[ti++] = b + 1; tris[ti++] = b;
                }
            }
            mesh.vertices = verts;
            mesh.normals = normals;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
