using System.Collections.Generic;
using UnityEngine;

namespace Surfmancer
{
    /// <summary>
    /// One ice track. Stores a list of frames (position + orientation) along its spine,
    /// generates the ice mesh (snow deck, hull and icicle curtains) and lets riders sample it.
    /// The GameObject stays at the origin with identity rotation: mesh vertices are in world space.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class IceTrack : MonoBehaviour
    {
        public struct Frame
        {
            public Vector3 pos;
            public Vector3 fwd;
            public Vector3 up;
            public float dist;
            public float time;
        }

        public static readonly List<IceTrack> Active = new List<IceTrack>();

        static readonly int SurfTimeId = Shader.PropertyToID("_SurfTime");
        static readonly int MeltId = Shader.PropertyToID("_Melt");

        [Header("Shape")]
        public float halfWidth = 1.1f;
        public float deckThickness = 0.45f;
        public float curtainDepth = 1.7f;
        public float taperLength = 2.5f;

        [Header("Life")]
        public float lifeAfterFinish = 10f;
        public float meltDuration = 2.5f;

        readonly List<Frame> frames = new List<Frame>();
        Mesh mesh;
        MeshRenderer meshRenderer;
        MaterialPropertyBlock mpb;
        bool dirty;
        float finishTime;

        public bool Finished { get; private set; }
        public float Melt { get; private set; }
        public bool Rideable => Melt < 0.5f;
        public float Length => frames.Count > 0 ? frames[frames.Count - 1].dist : 0f;
        public int FrameCount => frames.Count;
        public Frame LastFrame => frames[frames.Count - 1];

        // ---------------------------------------------------------------- lifecycle

        public static IceTrack Create(Material material)
        {
            var go = new GameObject("IceTrack");
            var track = go.AddComponent<IceTrack>();
            go.GetComponent<MeshRenderer>().sharedMaterial = material;
            return track;
        }

        void Awake()
        {
            mesh = new Mesh { name = "IceTrackMesh" };
            mesh.MarkDynamic();
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            GetComponent<MeshFilter>().sharedMesh = mesh;
            meshRenderer = GetComponent<MeshRenderer>();
            meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            mpb = new MaterialPropertyBlock();
            transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        }

        void OnEnable() => Active.Add(this);
        void OnDisable() => Active.Remove(this);

        void OnDestroy()
        {
            if (mesh != null) Destroy(mesh);
        }

        void LateUpdate()
        {
            Shader.SetGlobalFloat(SurfTimeId, Time.time);

            if (Finished && Time.time > finishTime + lifeAfterFinish)
            {
                Melt = Mathf.Clamp01((Time.time - finishTime - lifeAfterFinish) / meltDuration);
                meshRenderer.GetPropertyBlock(mpb);
                mpb.SetFloat(MeltId, Melt);
                meshRenderer.SetPropertyBlock(mpb);
                if (Melt >= 1f)
                {
                    Destroy(gameObject);
                    return;
                }
            }

            if (dirty)
            {
                RebuildMesh();
                dirty = false;
            }
        }

        // ---------------------------------------------------------------- building

        public void AddFrame(Vector3 pos, Vector3 fwd, Vector3 up)
        {
            float dist = 0f;
            if (frames.Count > 0)
            {
                var last = frames[frames.Count - 1];
                dist = last.dist + Vector3.Distance(last.pos, pos);
            }

            frames.Add(new Frame
            {
                pos = pos,
                fwd = fwd.normalized,
                up = up.normalized,
                dist = dist,
                time = Time.time
            });
            dirty = true;
        }

        public void Finish()
        {
            if (Finished) return;
            Finished = true;
            finishTime = Time.time;
            dirty = true;
        }

        /// <summary>Remove the track early (e.g. on respawn).</summary>
        public void MeltNow()
        {
            if (!Finished) Finish();
            finishTime = Time.time - lifeAfterFinish;
        }

        // ---------------------------------------------------------------- queries

        public void Sample(float dist, out Vector3 pos, out Vector3 fwd, out Vector3 up)
        {
            int n = frames.Count;
            if (n == 0)
            {
                pos = transform.position; fwd = Vector3.forward; up = Vector3.up;
                return;
            }
            if (n == 1 || dist <= 0f)
            {
                pos = frames[0].pos; fwd = frames[0].fwd; up = frames[0].up;
                return;
            }
            if (dist >= frames[n - 1].dist)
            {
                var l = frames[n - 1];
                pos = l.pos + l.fwd * (dist - l.dist); fwd = l.fwd; up = l.up;
                return;
            }

            // binary search: last frame with frame.dist <= dist
            int lo = 0, hi = n - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (frames[mid].dist <= dist) lo = mid; else hi = mid;
            }

            var a = frames[lo];
            var b = frames[hi];
            float t = Mathf.InverseLerp(a.dist, b.dist, dist);
            pos = Vector3.Lerp(a.pos, b.pos, t);
            fwd = Vector3.Slerp(a.fwd, b.fwd, t).normalized;
            up = Vector3.Slerp(a.up, b.up, t).normalized;
        }

        /// <summary>Closest point on the spine. Returns squared distance.</summary>
        public float ClosestPoint(Vector3 p, out float dist)
        {
            dist = 0f;
            float best = float.MaxValue;
            for (int i = 0; i < frames.Count - 1; i++)
            {
                Vector3 a = frames[i].pos;
                Vector3 ab = frames[i + 1].pos - a;
                float len2 = ab.sqrMagnitude;
                float t = len2 > 1e-6f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / len2) : 0f;
                Vector3 q = a + ab * t;
                float d2 = (p - q).sqrMagnitude;
                if (d2 < best)
                {
                    best = d2;
                    dist = Mathf.Lerp(frames[i].dist, frames[i + 1].dist, t);
                }
            }
            return best;
        }

        // ---------------------------------------------------------------- mesh

        struct ProfilePoint
        {
            public Vector2 p;   // x = across (m), y = up (m)
            public Vector2 n;   // profile normal
            public float v;     // 0 top -> 1 tip
            public Color region;
            public ProfilePoint(float x, float y, float nx, float ny, float v, Color region)
            {
                p = new Vector2(x, y);
                n = new Vector2(nx, ny).normalized;
                this.v = v;
                this.region = region;
            }
        }

        List<ProfilePoint[]> strips;

        void BuildProfile()
        {
            float w = halfWidth;
            float t = deckThickness;
            float d = curtainDepth;
            var top = new Color(1, 0, 0, 1);
            var side = new Color(0, 0, 0, 1);
            var curtain = new Color(0, 1, 0, 1);

            strips = new List<ProfilePoint[]>
            {
                // snow deck (left -> right), slightly crowned
                new[]
                {
                    new ProfilePoint(-w, 0f, -0.45f, 1f, 0f, top),
                    new ProfilePoint(-0.5f * w, 0.07f, -0.12f, 1f, 0f, top),
                    new ProfilePoint(0f, 0.09f, 0f, 1f, 0f, top),
                    new ProfilePoint(0.5f * w, 0.07f, 0.12f, 1f, 0f, top),
                    new ProfilePoint(w, 0f, 0.45f, 1f, 0f, top),
                },
                // right hull
                new[]
                {
                    new ProfilePoint(w, 0f, 1f, 0.35f, 0f, side),
                    new ProfilePoint(0.82f * w, -t, 0.8f, -0.6f, 0.12f, side),
                    new ProfilePoint(0f, -1.3f * t, 0f, -1f, 0.2f, side),
                },
                // left hull
                new[]
                {
                    new ProfilePoint(-w, 0f, -1f, 0.35f, 0f, side),
                    new ProfilePoint(-0.82f * w, -t, -0.8f, -0.6f, 0.12f, side),
                    new ProfilePoint(0f, -1.3f * t, 0f, -1f, 0.2f, side),
                },
                // icicle curtains hanging from the hull (alpha-clipped into icicles in the shader)
                new[]
                {
                    new ProfilePoint(0.8f * w, -0.85f * t, 1f, -0.1f, 0f, curtain),
                    new ProfilePoint(0.62f * w, -t - d, 1f, -0.1f, 1f, curtain),
                },
                new[]
                {
                    new ProfilePoint(-0.8f * w, -0.85f * t, -1f, -0.1f, 0f, curtain),
                    new ProfilePoint(-0.62f * w, -t - d, -1f, -0.1f, 1f, curtain),
                },
                new[]
                {
                    new ProfilePoint(0.15f * w, -1.2f * t, 1f, 0f, 0f, curtain),
                    new ProfilePoint(0.05f * w, -t - d * 1.2f, 1f, 0f, 1f, curtain),
                },
            };
        }

        readonly List<Vector3> vbuf = new List<Vector3>();
        readonly List<Vector3> nbuf = new List<Vector3>();
        readonly List<Vector2> uv0 = new List<Vector2>();
        readonly List<Vector2> uv1 = new List<Vector2>();
        readonly List<Vector3> uv2 = new List<Vector3>();
        readonly List<Color> cbuf = new List<Color>();
        readonly List<int> ibuf = new List<int>();

        void RebuildMesh()
        {
            if (strips == null) BuildProfile();

            vbuf.Clear(); nbuf.Clear(); uv0.Clear(); uv1.Clear(); uv2.Clear(); cbuf.Clear(); ibuf.Clear();

            int n = frames.Count;
            if (n < 2)
            {
                mesh.Clear();
                return;
            }

            float length = Length;

            foreach (var strip in strips)
            {
                int baseIndex = vbuf.Count;
                int cols = strip.Length;

                for (int f = 0; f < n; f++)
                {
                    var fr = frames[f];
                    Vector3 right = Vector3.Cross(fr.up, fr.fwd).normalized;

                    float taper = Mathf.SmoothStep(0.15f, 1f, fr.dist / taperLength);
                    if (Finished) taper = Mathf.Min(taper, Mathf.SmoothStep(0.15f, 1f, (length - fr.dist) / taperLength));

                    for (int c = 0; c < cols; c++)
                    {
                        var pp = strip[c];
                        vbuf.Add(fr.pos + right * pp.p.x + fr.up * pp.p.y);
                        nbuf.Add((right * pp.n.x + fr.up * pp.n.y).normalized);
                        uv0.Add(new Vector2(fr.dist, pp.v));
                        uv1.Add(new Vector2(halfWidth > 0 ? pp.p.x / halfWidth : 0f, fr.time));
                        uv2.Add(fr.pos);
                        var col = pp.region;
                        col.b = taper;
                        cbuf.Add(col);
                    }
                }

                for (int f = 0; f < n - 1; f++)
                {
                    int r0 = baseIndex + f * cols;
                    int r1 = r0 + cols;
                    for (int c = 0; c < cols - 1; c++)
                    {
                        ibuf.Add(r0 + c); ibuf.Add(r1 + c); ibuf.Add(r0 + c + 1);
                        ibuf.Add(r0 + c + 1); ibuf.Add(r1 + c); ibuf.Add(r1 + c + 1);
                    }
                }
            }

            mesh.Clear();
            mesh.SetVertices(vbuf);
            mesh.SetNormals(nbuf);
            mesh.SetUVs(0, uv0);
            mesh.SetUVs(1, uv1);
            mesh.SetUVs(2, uv2);
            mesh.SetColors(cbuf);
            mesh.SetTriangles(ibuf, 0);
            mesh.RecalculateBounds();
            var b = mesh.bounds;
            b.Expand(4f); // room for the formation overshoot
            mesh.bounds = b;
        }
    }
}
