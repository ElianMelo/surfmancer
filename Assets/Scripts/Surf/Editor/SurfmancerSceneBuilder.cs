using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace Surfmancer.EditorTools
{
    /// <summary>
    /// Surfmancer > Build MVP Scene: generates Assets/Scenes/SurfMVP.unity with the level, lakes (Stylized Water 3),
    /// the surfer, camera, uGUI HUD and menus, particles and post-processing. Safe to re-run: it rebuilds the scene.
    /// </summary>
    public static class SurfmancerSceneBuilder
    {
        const string GenRoot = "Assets/Surfmancer";
        const string MatDir = GenRoot + "/Materials";
        const string ScenePath = "Assets/Scenes/SurfMVP.unity";
        const string WaterPrefabPath = "Assets/Stylized Water 3/Prefabs/StylizedWater_Desktop.prefab";
        const string NoFrictionPath = "Assets/Materials/NoFriction.physicMaterial";
        const string ParticleMatPath = "Packages/com.unity.render-pipelines.universal/Runtime/Materials/ParticlesUnlit.mat";

        const int WaterLayer = 4;
        const int PlayerLayer = 2; // Ignore Raycast
        const string ModelPath = "Assets/Model/Idle.fbx";
        const string ModelTexturePath = "Assets/Model/texture.png";
        const string AnimDir = GenRoot + "/Animation";

        class Mats
        {
            public Material ice, ground, poolStone, poolRock, tower, ramp, ring, zone, suit, helmet, visor, skate, accent;
            public Material[] buildings;
            public Material fxSoft, fxAdd;
        }

        // Floating water pools: center = water surface position, size = inner water area (x, z).
        struct PoolDef
        {
            public Vector3 center;
            public Vector2 size;
            public PoolDef(float x, float y, float z, float w, float d) { center = new Vector3(x, y, z); size = new Vector2(w, d); }
            public Rect Footprint(float margin) => new Rect(center.x - size.x / 2 - margin, center.z - size.y / 2 - margin, size.x + margin * 2, size.y + margin * 2);
        }

        static readonly PoolDef[] Pools =
        {
            new PoolDef(20f, 18f, 185f, 36f, 36f),
            new PoolDef(-100f, 26f, 440f, 32f, 32f),
            new PoolDef(30f, 40f, 455f, 24f, 24f),
            new PoolDef(90f, 14f, 600f, 40f, 40f),
        };

        const string WaterfallPrefabPath = "Assets/Stylized Water 3/Prefabs/Waterfalls/Waterfall_10x20.prefab";
        const float PoolDepth = 2.5f;
        const float PoolWall = 1.5f;
        const float PoolRim = 0.6f;

        [MenuItem("Surfmancer/Build MVP Scene")]
        public static void Build()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            BuildScene();
        }

        /// <summary>Builds the scene without prompting (discards unsaved changes in open scenes).</summary>
        public static void BuildScene()
        {
            EnsureFolder("Assets", "Surfmancer");
            EnsureFolder(GenRoot, "Materials");

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var mats = CreateMaterials();

            var sun = SetupLighting();
            var volume = SetupPostProcessing();
            var level = BuildLevel(mats, out Transform spawn);

            var surfer = BuildSurfer(mats, spawn, out IceTrackBuilder builder, out Transform beamOrigin);
            var cam = BuildCamera(surfer, volume);
            surfer.aim = cam.transform;
            builder.aim = cam.transform;

            var fx = BuildFX(mats, surfer, cam);
            BuildBeam(mats, builder, beamOrigin);
            var game = BuildUI(surfer, builder, cam.GetComponent<SurfCamera>(), spawn);

            EditorSceneManager.SaveScene(scene, ScenePath);
            AddSceneToBuild(ScenePath);
            Selection.activeGameObject = surfer.gameObject;
            Debug.Log($"[Surfmancer] MVP scene built at {ScenePath}");
        }

        // ------------------------------------------------------------------ assets

        static void EnsureFolder(string parent, string name)
        {
            if (!AssetDatabase.IsValidFolder($"{parent}/{name}")) AssetDatabase.CreateFolder(parent, name);
        }

        static Material SaveMat(Material m, string name)
        {
            string path = $"{MatDir}/{name}.mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null)
            {
                existing.shader = m.shader;
                existing.CopyPropertiesFromMaterial(m);
                existing.shaderKeywords = m.shaderKeywords;
                existing.renderQueue = m.renderQueue;
                EditorUtility.SetDirty(existing);
                Object.DestroyImmediate(m);
                return existing;
            }
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        static Material Lit(string name, Color c, float smooth = 0.3f, float metal = 0f)
        {
            var m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            m.SetColor("_BaseColor", c);
            m.SetFloat("_Smoothness", smooth);
            m.SetFloat("_Metallic", metal);
            return SaveMat(m, name);
        }

        static Material Emissive(string name, Color c, float intensity)
        {
            var m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            m.SetColor("_BaseColor", c);
            m.SetFloat("_Smoothness", 0.8f);
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", c * intensity);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            return SaveMat(m, name);
        }

        static Material TransparentUnlit(string name, Color c)
        {
            var m = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            m.SetColor("_BaseColor", c);
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", 0f);
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            m.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.SetFloat("_Cull", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)RenderQueue.Transparent;
            return SaveMat(m, name);
        }

        static Mats CreateMaterials()
        {
            var mats = new Mats();

            var iceShader = Shader.Find("Surfmancer/IceTrack");
            if (iceShader == null) Debug.LogError("[Surfmancer] Shader 'Surfmancer/IceTrack' not found.");
            mats.ice = SaveMat(new Material(iceShader), "IceTrack");

            mats.ground = Lit("Ground_Snow", new Color(0.82f, 0.86f, 0.93f), 0.2f);
            mats.poolStone = Lit("Pool_Stone", new Color(0.62f, 0.68f, 0.8f), 0.45f);
            mats.poolRock = Lit("Pool_Rock", new Color(0.36f, 0.38f, 0.5f), 0.15f);
            mats.tower = Lit("Tower", new Color(0.36f, 0.38f, 0.52f), 0.35f);
            mats.ramp = Lit("SurfRamp", new Color(0.55f, 0.82f, 0.95f), 0.85f);
            mats.buildings = new[]
            {
                Lit("Building_Slate", new Color(0.3f, 0.34f, 0.46f), 0.4f),
                Lit("Building_Dusk", new Color(0.52f, 0.42f, 0.5f), 0.3f),
                Lit("Building_Night", new Color(0.18f, 0.2f, 0.28f), 0.55f),
                Lit("Building_Sand", new Color(0.62f, 0.55f, 0.5f), 0.25f),
            };
            mats.ring = Emissive("Ring", new Color(0.4f, 0.95f, 1f), 2f);
            mats.zone = TransparentUnlit("ChargeZone", new Color(0.4f, 0.6f, 1f, 0.06f));
            mats.suit = Lit("Surfer_Suit", new Color(0.13f, 0.15f, 0.34f), 0.55f);
            mats.helmet = Lit("Surfer_Helmet", new Color(0.88f, 0.93f, 0.98f), 0.75f);
            mats.visor = Emissive("Surfer_Visor", new Color(0.3f, 0.95f, 1f), 2.2f);
            mats.accent = Emissive("Surfer_Accent", new Color(0.35f, 0.9f, 1f), 1.8f);
            mats.skate = Emissive("Surfer_Skate", new Color(0.6f, 0.95f, 1f), 1.5f);

            var particleBase = AssetDatabase.LoadAssetAtPath<Material>(ParticleMatPath);
            var soft = particleBase != null ? new Material(particleBase) : new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
            mats.fxSoft = SaveMat(soft, "FX_Soft");
            var add = new Material(mats.fxSoft);
            add.SetFloat("_Blend", 2f);
            add.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            add.SetFloat("_DstBlend", (float)BlendMode.One);
            mats.fxAdd = SaveMat(add, "FX_Additive");

            AssetDatabase.SaveAssets();
            return mats;
        }

        // ------------------------------------------------------------------ lighting & post

        static Light SetupLighting()
        {
            var go = new GameObject("Sun");
            var sun = go.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.84f, 0.74f);
            sun.intensity = 1.6f;
            sun.shadows = LightShadows.Soft;
            go.transform.rotation = Quaternion.Euler(28f, -35f, 0f);

            var sky = new Material(Shader.Find("Skybox/Procedural"));
            sky.SetFloat("_SunSize", 0.05f);
            sky.SetFloat("_AtmosphereThickness", 0.95f);
            sky.SetColor("_SkyTint", new Color(0.52f, 0.5f, 0.66f));
            sky.SetColor("_GroundColor", new Color(0.32f, 0.3f, 0.38f));
            sky.SetFloat("_Exposure", 1.1f);
            sky = SaveMat(sky, "Sky_Dusk");

            RenderSettings.skybox = sky;
            RenderSettings.sun = sun;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.55f, 0.6f, 0.82f);
            RenderSettings.ambientEquatorColor = new Color(0.52f, 0.46f, 0.58f);
            RenderSettings.ambientGroundColor = new Color(0.24f, 0.22f, 0.3f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogDensity = 0.0028f;
            RenderSettings.fogColor = new Color(0.64f, 0.6f, 0.78f);
            return sun;
        }

        static Volume SetupPostProcessing()
        {
            string path = $"{GenRoot}/SurfPostFX.asset";
            AssetDatabase.DeleteAsset(path);
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, path);

            var bloom = profile.Add<Bloom>(true);
            bloom.threshold.Override(1.1f);
            bloom.intensity.Override(0.7f);
            bloom.scatter.Override(0.65f);

            var tone = profile.Add<Tonemapping>(true);
            tone.mode.Override(TonemappingMode.ACES);

            var color = profile.Add<ColorAdjustments>(true);
            color.postExposure.Override(0.25f);
            color.saturation.Override(12f);
            color.contrast.Override(8f);

            var vignette = profile.Add<Vignette>(true);
            vignette.intensity.Override(0.22f);
            vignette.color.Override(new Color(0.08f, 0.05f, 0.2f));

            var chroma = profile.Add<ChromaticAberration>(true);
            chroma.intensity.Override(0.05f);

            var lens = profile.Add<LensDistortion>(true);
            lens.intensity.Override(0f);

            var blur = profile.Add<MotionBlur>(true);
            blur.intensity.Override(0f);

            foreach (var c in profile.components) AssetDatabase.AddObjectToAsset(c, profile);
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();

            var go = new GameObject("PostFX");
            var volume = go.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 1;
            volume.sharedProfile = profile;
            return volume;
        }

        // ------------------------------------------------------------------ level

        static GameObject Cube(string name, Transform parent, Vector3 center, Vector3 size, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.position = center;
            go.transform.localScale = size;
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            go.isStatic = true;
            return go;
        }

        static bool UnderPool(Vector2 p, float margin)
        {
            foreach (var pool in Pools)
                if (pool.Footprint(margin).Contains(p)) return true;
            return false;
        }

        /// <summary>
        /// A basin of Stylized Water hovering in the air: stone rim + floor, a tapered rock underside,
        /// waterfalls spilling off two sides and a soft light. The trigger volume refills ice charges.
        /// </summary>
        static void BuildPool(string name, Transform parent, PoolDef def, Mats mats, GameObject waterPrefab, GameObject waterfallPrefab)
        {
            Vector3 c = def.center;
            float w = def.size.x, d = def.size.y;
            float ow = w + PoolWall * 2f, od = d + PoolWall * 2f;

            var root = new GameObject(name).transform;
            root.SetParent(parent);
            root.position = c;

            // charge-refill water volume (transform Y = water surface)
            var waterGo = new GameObject("Water");
            waterGo.layer = WaterLayer;
            waterGo.transform.SetParent(root, false);
            var box = waterGo.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.center = new Vector3(0f, (0.35f - PoolDepth) * 0.5f, 0f);
            box.size = new Vector3(w, PoolDepth + 0.35f, d);
            waterGo.AddComponent<WaterBody>();

            if (waterPrefab != null)
            {
                var water = (GameObject)PrefabUtility.InstantiatePrefab(waterPrefab, waterGo.transform);
                water.transform.localPosition = Vector3.zero;
                water.layer = WaterLayer;
                var rend = water.GetComponentInChildren<Renderer>();
                Vector3 s = rend != null ? rend.bounds.size : Vector3.one;
                water.transform.localScale = new Vector3(w / Mathf.Max(0.01f, s.x), 1f, d / Mathf.Max(0.01f, s.z));
            }

            // basin: floor + four rim walls
            float floorTop = c.y - PoolDepth;
            float wallH = PoolDepth + PoolRim + 2f;
            float wallY = c.y + PoolRim - wallH * 0.5f;
            Cube("Floor", root, new Vector3(c.x, floorTop - 1f, c.z), new Vector3(ow, 2f, od), mats.poolStone);
            Cube("Wall_N", root, new Vector3(c.x, wallY, c.z + d / 2 + PoolWall / 2), new Vector3(ow, wallH, PoolWall), mats.poolStone);
            Cube("Wall_S", root, new Vector3(c.x, wallY, c.z - d / 2 - PoolWall / 2), new Vector3(ow, wallH, PoolWall), mats.poolStone);
            Cube("Wall_E", root, new Vector3(c.x + w / 2 + PoolWall / 2, wallY, c.z), new Vector3(PoolWall, wallH, d), mats.poolStone);
            Cube("Wall_W", root, new Vector3(c.x - w / 2 - PoolWall / 2, wallY, c.z), new Vector3(PoolWall, wallH, d), mats.poolStone);

            // floating-island underside: stacked, shrinking rock tiers
            float y = floorTop - 2f;
            float[] scales = { 0.8f, 0.55f, 0.3f, 0.12f };
            for (int i = 0; i < scales.Length; i++)
            {
                float th = 2.5f + i * 0.5f;
                var tier = Cube($"Rock_{i}", root, new Vector3(c.x, y - th * 0.5f, c.z), new Vector3(ow * scales[i], th, od * scales[i]), mats.poolRock);
                tier.transform.rotation = Quaternion.Euler(0f, i * 11f, 0f);
                y -= th;
            }

            // waterfalls spilling over the east and west rims
            if (waterfallPrefab != null)
            {
                float fallHeight = Mathf.Clamp((c.y + PoolRim) / 20f, 0.4f, 1f);
                foreach (var side in new[] { Vector3.right, Vector3.left })
                {
                    var fall = (GameObject)PrefabUtility.InstantiatePrefab(waterfallPrefab, root);
                    fall.name = "Waterfall";
                    fall.transform.position = c + side * (w / 2 + PoolWall) + Vector3.up * PoolRim + Vector3.forward * (side.x > 0 ? 4f : -4f);
                    fall.transform.rotation = Quaternion.LookRotation(side);
                    fall.transform.localScale = new Vector3(1f, fallHeight, 1f);
                }
            }

            // soft cyan glow so pools read from a distance
            var lightGo = new GameObject("Glow");
            lightGo.transform.SetParent(root, false);
            lightGo.transform.position = c + Vector3.up * 4f;
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(0.45f, 0.85f, 1f);
            light.range = Mathf.Max(w, d) * 1.2f;
            light.intensity = 3f;
            light.shadows = LightShadows.None;
        }

        static GameObject BuildLevel(Mats mats, out Transform spawn)
        {
            var level = new GameObject("Level").transform;
            var groundRoot = new GameObject("Ground").transform;
            groundRoot.SetParent(level);

            // play-area ground
            Cube("Ground", groundRoot, new Vector3(0f, -5f, 320f), new Vector3(400f, 10f, 800f), mats.ground);

            // outskirts so the world doesn't end in a void
            Cube("Outskirts_W", groundRoot, new Vector3(-1200f, -5f, 320f), new Vector3(2000f, 10f, 3000f), mats.ground);
            Cube("Outskirts_E", groundRoot, new Vector3(1200f, -5f, 320f), new Vector3(2000f, 10f, 3000f), mats.ground);
            Cube("Outskirts_S", groundRoot, new Vector3(0f, -5f, -1080f), new Vector3(400f, 10f, 2000f), mats.ground);
            Cube("Outskirts_N", groundRoot, new Vector3(0f, -5f, 1720f), new Vector3(400f, 10f, 2000f), mats.ground);

            // floating water pools (Stylized Water 3) — fly or land in one to refill every charge
            var waterPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(WaterPrefabPath);
            var waterfallPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(WaterfallPrefabPath);
            if (waterPrefab == null) Debug.LogWarning("[Surfmancer] Stylized Water prefab not found: " + WaterPrefabPath);
            var poolRoot = new GameObject("WaterPools").transform;
            poolRoot.SetParent(level);
            for (int i = 0; i < Pools.Length; i++)
                BuildPool($"Pool_{i + 1}", poolRoot, Pools[i], mats, waterPrefab, waterfallPrefab);

            // start tower
            Cube("StartTower", level, new Vector3(0f, 35f, -40f), new Vector3(18f, 70f, 18f), mats.tower);
            var spawnGo = new GameObject("SpawnPoint");
            spawnGo.transform.SetParent(level);
            spawnGo.transform.SetPositionAndRotation(new Vector3(0f, 71.2f, -44f), Quaternion.identity);
            spawn = spawnGo.transform;

            // rings (route)
            var ringPositions = new[]
            {
                new Vector3(0f, 60f, 40f),
                new Vector3(20f, 32f, 150f),
                new Vector3(70f, 44f, 300f),
                new Vector3(-60f, 50f, 380f),
                new Vector3(-100f, 42f, 480f),
                new Vector3(0f, 55f, 520f),
                new Vector3(90f, 28f, 560f),
                new Vector3(100f, 42f, 690f),
            };
            var ringRoot = new GameObject("Rings").transform;
            ringRoot.SetParent(level);
            for (int i = 0; i < ringPositions.Length; i++)
            {
                bool last = i == ringPositions.Length - 1;
                Vector3 p = ringPositions[i];
                Vector3 dir = last ? (p - ringPositions[i - 1]) : (ringPositions[i + 1] - p);
                dir.y = 0f;
                var go = new GameObject(last ? "Ring_Finish" : $"Ring_{i + 1}", typeof(MeshFilter), typeof(MeshRenderer), typeof(BoxCollider));
                go.transform.SetParent(ringRoot);
                go.transform.SetPositionAndRotation(p, Quaternion.LookRotation(dir.normalized));
                go.GetComponent<MeshRenderer>().sharedMaterial = mats.ring;
                var ring = go.AddComponent<SurfRing>();
                ring.radius = last ? 8f : (i == 0 ? 6f : 5f);
                ring.isFinish = last;
                go.GetComponent<MeshFilter>().sharedMesh = SurfRing.BuildTorus(ring.radius, ring.thickness, 48, 12);
            }

            // CS-style surf ramps (steep frictionless wedges)
            var rampRoot = new GameObject("SurfRamps").transform;
            rampRoot.SetParent(level);
            var ramps = new List<Transform>
            {
                Wedge("SurfRamp_A", rampRoot, new Vector3(70f, 22f, 300f), 0f, 90f, 22f, 14f, mats.ramp),
                Wedge("SurfRamp_B", rampRoot, new Vector3(-130f, 22f, 360f), -15f, 80f, 20f, 13f, mats.ramp),
                Wedge("SurfRamp_C", rampRoot, new Vector3(80f, 28f, 470f), 25f, 70f, 20f, 13f, mats.ramp),
            };
            foreach (var ramp in ramps)
            {
                // support pillars
                Vector3 p = ramp.position;
                Cube(ramp.name + "_Pillar", rampRoot, new Vector3(p.x, (p.y - 10f) * 0.5f, p.z), new Vector3(3f, p.y + 10f, 3f), mats.tower);
            }

            // city blocks
            var cityRoot = new GameObject("City").transform;
            cityRoot.SetParent(level);
            var rng = new System.Random(7);
            float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            int placed = 0;
            for (int attempt = 0; attempt < 400 && placed < 46; attempt++)
            {
                var c = new Vector2(R(-190f, 190f), R(-70f, 710f));
                float w = R(10f, 24f), d = R(10f, 24f), h = R(12f, 80f);
                if (UnderPool(c, Mathf.Max(w, d) * 0.6f + 6f)) continue;
                if (Vector2.Distance(c, new Vector2(0f, -40f)) < 30f) continue;
                bool nearRoute = false;
                foreach (var rp in ringPositions)
                    if (Vector2.Distance(c, new Vector2(rp.x, rp.z)) < 22f) nearRoute = true;
                foreach (var ramp in ramps)
                    if (Vector2.Distance(c, new Vector2(ramp.position.x, ramp.position.z)) < 50f) nearRoute = true;
                if (nearRoute) continue;

                Cube($"Building_{placed}", cityRoot, new Vector3(c.x, h * 0.5f, c.y), new Vector3(w, h, d), mats.buildings[rng.Next(mats.buildings.Length)]);
                if (h > 40f)
                    Cube($"Building_{placed}_Top", cityRoot, new Vector3(c.x, h + 2f, c.y), new Vector3(w * 0.6f, 4f, d * 0.6f), mats.buildings[rng.Next(mats.buildings.Length)]);
                placed++;
            }

            // context charge zone around the last pool
            var zone = Cube("ChargeZone_DeepFreeze", level, new Vector3(100f, 35f, 615f), new Vector3(160f, 90f, 210f), mats.zone);
            zone.isStatic = false;
            zone.GetComponent<BoxCollider>().isTrigger = true;
            zone.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            var cz = zone.AddComponent<ChargeZone>();
            cz.zoneName = "DEEP FREEZE";
            cz.maxCharges = 5;

            // kill floor beyond the map edges is handled by SurfGame.killHeight
            return level.gameObject;
        }

        static Transform Wedge(string name, Transform parent, Vector3 pos, float yaw, float length, float width, float height, Material mat)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider));
            go.transform.SetParent(parent);
            go.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            go.isStatic = true;

            float hw = width * 0.5f, hl = length * 0.5f;
            Vector3 aF = new Vector3(0, height, hl), lF = new Vector3(-hw, 0, hl), rF = new Vector3(hw, 0, hl);
            Vector3 aB = new Vector3(0, height, -hl), lB = new Vector3(-hw, 0, -hl), rB = new Vector3(hw, 0, -hl);

            var v = new List<Vector3>();
            var t = new List<int>();
            void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            {
                int i = v.Count;
                v.Add(a); v.Add(b); v.Add(c); v.Add(d);
                t.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
            }
            void Tri(Vector3 a, Vector3 b, Vector3 c)
            {
                int i = v.Count;
                v.Add(a); v.Add(b); v.Add(c);
                t.AddRange(new[] { i, i + 1, i + 2 });
            }

            Quad(lB, aB, aF, lF);  // left slope
            Quad(rF, aF, aB, rB);  // right slope
            Quad(lF, rF, rB, lB);  // bottom
            Tri(lF, aF, rF);       // front cap
            Tri(rB, aB, lB);       // back cap

            var mesh = new Mesh { name = name + "_Mesh" };
            mesh.SetVertices(v);
            mesh.SetTriangles(t, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            string path = $"{GenRoot}/{name}.asset";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(mesh, path);

            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            var col = go.GetComponent<MeshCollider>();
            col.sharedMesh = mesh;
            col.convex = true;
            col.sharedMaterial = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(NoFrictionPath);
            return go.transform;
        }

        // ------------------------------------------------------------------ surfer

        static GameObject Part(string name, PrimitiveType type, Transform parent, Vector3 localPos, Vector3 scale, Material mat, Vector3 euler = default)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(euler);
            go.transform.localScale = scale;
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            go.layer = PlayerLayer;
            return go;
        }

        static Transform Bone(string name, Transform parent, Vector3 localPos)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = localPos;
            t.gameObject.layer = PlayerLayer;
            return t;
        }

        static SlidePose.Joint J(string name, Transform bone, Vector3 stand, Vector3 slide) =>
            new SlidePose.Joint { name = name, bone = bone, stand = stand, slide = slide };

        /// <summary>
        /// Original jointed ice-surfer built from primitives (indigo suit, glowing cyan trims, ice-white helmet),
        /// with a procedural sliding stance: deep crouch, front knee bent, back leg trailing,
        /// lead arm reaching forward and trailing arm thrown back.
        /// </summary>
        static SlidePose BuildFigure(Mats mats, Transform visual, out Transform beamOrigin)
        {
            var hips = Bone("Hips", visual, new Vector3(0f, -0.02f, 0f));
            Part("Pelvis", PrimitiveType.Cube, hips, Vector3.zero, new Vector3(0.32f, 0.16f, 0.2f), mats.suit);
            Part("Belt", PrimitiveType.Cube, hips, new Vector3(0f, 0.07f, 0f), new Vector3(0.34f, 0.04f, 0.22f), mats.accent);

            var spine = Bone("Spine", hips, new Vector3(0f, 0.06f, 0f));
            Part("Torso", PrimitiveType.Capsule, spine, new Vector3(0f, 0.24f, 0f), new Vector3(0.36f, 0.24f, 0.24f), mats.suit);
            Part("ChestStripe", PrimitiveType.Cube, spine, new Vector3(0f, 0.3f, 0.115f), new Vector3(0.05f, 0.3f, 0.02f), mats.accent);
            Part("Pack", PrimitiveType.Cube, spine, new Vector3(0f, 0.3f, -0.14f), new Vector3(0.22f, 0.26f, 0.08f), mats.helmet);

            var head = Bone("Head", spine, new Vector3(0f, 0.5f, 0f));
            Part("Helmet", PrimitiveType.Sphere, head, new Vector3(0f, 0.13f, 0f), Vector3.one * 0.27f, mats.helmet);
            Part("Visor", PrimitiveType.Cube, head, new Vector3(0f, 0.13f, 0.1f), new Vector3(0.22f, 0.07f, 0.1f), mats.visor);
            Part("Fin", PrimitiveType.Cube, head, new Vector3(0f, 0.25f, -0.03f), new Vector3(0.035f, 0.06f, 0.22f), mats.accent);

            Transform Arm(string side, float x, out Transform shoulder, out Transform elbow)
            {
                shoulder = Bone($"Shoulder{side}", spine, new Vector3(x, 0.4f, 0f));
                Part($"Pad{side}", PrimitiveType.Sphere, shoulder, Vector3.zero, Vector3.one * 0.13f, mats.helmet);
                Part($"UpperArm{side}", PrimitiveType.Capsule, shoulder, new Vector3(0f, -0.14f, 0f), new Vector3(0.1f, 0.14f, 0.1f), mats.suit);
                elbow = Bone($"Elbow{side}", shoulder, new Vector3(0f, -0.28f, 0f));
                Part($"Forearm{side}", PrimitiveType.Capsule, elbow, new Vector3(0f, -0.12f, 0f), new Vector3(0.09f, 0.12f, 0.09f), mats.suit);
                Part($"Cuff{side}", PrimitiveType.Cube, elbow, new Vector3(0f, -0.2f, 0f), new Vector3(0.1f, 0.03f, 0.1f), mats.accent);
                var hand = Bone($"Hand{side}", elbow, new Vector3(0f, -0.27f, 0f));
                Part($"Glove{side}", PrimitiveType.Sphere, hand, Vector3.zero, new Vector3(0.1f, 0.12f, 0.06f), mats.helmet);
                return hand;
            }

            Transform Leg(string side, float x, out Transform hip, out Transform knee, out Transform ankle)
            {
                hip = Bone($"Hip{side}", hips, new Vector3(x, -0.06f, 0f));
                Part($"Thigh{side}", PrimitiveType.Capsule, hip, new Vector3(0f, -0.2f, 0f), new Vector3(0.13f, 0.2f, 0.13f), mats.suit);
                knee = Bone($"Knee{side}", hip, new Vector3(0f, -0.41f, 0f));
                Part($"KneePad{side}", PrimitiveType.Sphere, knee, new Vector3(0f, 0f, 0.03f), Vector3.one * 0.1f, mats.accent);
                Part($"Shin{side}", PrimitiveType.Capsule, knee, new Vector3(0f, -0.19f, 0f), new Vector3(0.11f, 0.19f, 0.11f), mats.suit);
                ankle = Bone($"Ankle{side}", knee, new Vector3(0f, -0.39f, 0f));
                Part($"Boot{side}", PrimitiveType.Cube, ankle, new Vector3(0f, -0.04f, 0.05f), new Vector3(0.13f, 0.09f, 0.27f), mats.helmet);
                Part($"Blade{side}", PrimitiveType.Cube, ankle, new Vector3(0f, -0.1f, 0.05f), new Vector3(0.035f, 0.03f, 0.4f), mats.skate);
                return Bone($"Sole{side}", ankle, new Vector3(0f, -0.115f, 0.05f));
            }

            Arm("L", -0.22f, out var shoulderL, out var elbowL);
            var handR = Arm("R", 0.22f, out var shoulderR, out var elbowR);
            var soleL = Leg("L", -0.1f, out var hipL, out var kneeL, out var ankleL);
            var soleR = Leg("R", 0.1f, out var hipR, out var kneeR, out var ankleR);

            beamOrigin = Bone("BeamOrigin", handR, new Vector3(0f, -0.06f, 0f));

            var pose = visual.gameObject.AddComponent<SlidePose>();
            pose.hips = hips;
            pose.leftFoot = soleL;
            pose.rightFoot = soleR;
            pose.soleHeight = -0.9f;
            pose.joints = new[]
            {
                //  joint            bone       stand                         slide
                J("Hips",      hips,      new Vector3(0, 0, 0),        new Vector3(20, 25, 0)),
                J("Spine",     spine,     new Vector3(2, 0, 0),        new Vector3(30, -10, -4)),
                J("Head",      head,      new Vector3(0, 0, 0),        new Vector3(-40, -15, 0)),
                J("HipR",      hipR,      new Vector3(-4, 0, 3),       new Vector3(-70, 0, 8)),
                J("KneeR",     kneeR,     new Vector3(8, 0, 0),        new Vector3(95, 0, 0)),
                J("AnkleR",    ankleR,    new Vector3(-4, 0, 0),       new Vector3(-22, 0, 0)),
                J("HipL",      hipL,      new Vector3(4, 0, -3),       new Vector3(45, 0, -12)),
                J("KneeL",     kneeL,     new Vector3(8, 0, 0),        new Vector3(18, 0, 0)),
                J("AnkleL",    ankleL,    new Vector3(-4, 0, 0),       new Vector3(30, 0, 0)),
                J("ShoulderR", shoulderR, new Vector3(-8, 0, 12),      new Vector3(-78, 0, 14)),
                J("ElbowR",    elbowR,    new Vector3(-12, 0, 0),      new Vector3(-28, 0, 0)),
                J("ShoulderL", shoulderL, new Vector3(-8, 0, -12),     new Vector3(38, 0, -78)),
                J("ElbowL",    elbowL,    new Vector3(-12, 0, 0),      new Vector3(-18, 0, 0)),
            };
            return pose;
        }

        /// <summary>
        /// Instances the rigged character (Assets/Model/Idle.fbx, Humanoid, looping Idle clip) under the visual root,
        /// feet on the capsule base, textured with Assets/Model/texture.png. The Idle clip plays through an Animator
        /// and HumanoidSlidePose layers the sliding stance on top. Returns null if the model is missing.
        /// </summary>
        static HumanoidSlidePose BuildModel(Transform visual, out Transform beamOrigin)
        {
            beamOrigin = null;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (prefab == null) return null;

            var model = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            model.name = "Model";
            model.transform.SetParent(visual, false);
            model.transform.localPosition = new Vector3(0f, -0.9f, 0f); // capsule is 1.8 tall, centred on the root
            model.transform.localRotation = Quaternion.identity;
            foreach (var t in model.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = PlayerLayer;

            var mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(ModelTexturePath));
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_Smoothness", 0.25f);
            mat = SaveMat(mat, "Surfer_Model");
            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            {
                var shared = r.sharedMaterials;
                for (int i = 0; i < shared.Length; i++) shared[i] = mat;
                r.sharedMaterials = shared;
                if (r is SkinnedMeshRenderer smr) smr.updateWhenOffscreen = true; // bounds follow the crouch/lean
            }

            var animator = model.GetComponent<Animator>();
            if (animator == null) animator = model.AddComponent<Animator>();
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.runtimeAnimatorController = BuildIdleController();

            var pose = model.AddComponent<HumanoidSlidePose>();

            var hand = animator.GetBoneTransform(HumanBodyBones.RightHand);
            if (hand != null)
            {
                beamOrigin = new GameObject("BeamOrigin").transform;
                beamOrigin.SetParent(hand, false);
                beamOrigin.localPosition = new Vector3(0f, 0.08f, 0f);
                beamOrigin.gameObject.layer = PlayerLayer;
            }
            else beamOrigin = Bone("BeamOrigin", visual, new Vector3(0.25f, 0.1f, 0.3f));
            return pose;
        }

        static RuntimeAnimatorController BuildIdleController()
        {
            EnsureFolder(GenRoot, "Animation");
            AnimationClip idle = null;
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(ModelPath))
                if (o is AnimationClip c && !c.name.StartsWith("__preview__")) { idle = c; break; }

            string path = $"{AnimDir}/Surfer.controller";
            AssetDatabase.DeleteAsset(path);
            var controller = UnityEditor.Animations.AnimatorController.CreateAnimatorControllerAtPath(path);
            var state = controller.layers[0].stateMachine.AddState("Idle");
            state.motion = idle;
            controller.layers[0].stateMachine.defaultState = state;
            return controller;
        }

        static SurferController BuildSurfer(Mats mats, Transform spawn, out IceTrackBuilder builder, out Transform beamOrigin)
        {
            var go = new GameObject("Surfer");
            go.layer = PlayerLayer;
            go.transform.SetPositionAndRotation(spawn.position, spawn.rotation);

            var rb = go.AddComponent<Rigidbody>();
            rb.mass = 1f;
            rb.useGravity = false;
            rb.freezeRotation = true;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

            var capsule = go.AddComponent<CapsuleCollider>();
            capsule.height = 1.8f;
            capsule.radius = 0.4f;
            capsule.sharedMaterial = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(NoFrictionPath);

            var visual = new GameObject("Visual").transform;
            visual.SetParent(go.transform, false);
            var surfer = go.AddComponent<SurferController>();
            surfer.visual = visual;
            var model = BuildModel(visual, out beamOrigin);
            if (model != null) model.surfer = surfer;
            else BuildFigure(mats, visual, out beamOrigin).surfer = surfer; // fallback: primitive figure
            builder = go.AddComponent<IceTrackBuilder>();
            builder.surfer = surfer;
            builder.trackMaterial = mats.ice;
            return surfer;
        }

        static Camera BuildCamera(SurferController surfer, Volume volume)
        {
            var go = new GameObject("Main Camera");
            go.tag = "MainCamera";
            var cam = go.AddComponent<Camera>();
            cam.fieldOfView = 70f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 2500f;
            go.AddComponent<AudioListener>();
            var data = cam.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
            data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            data.requiresDepthTexture = true;
            data.requiresColorTexture = true;

            var sc = go.AddComponent<SurfCamera>();
            sc.target = surfer;
            sc.volume = volume;
            go.transform.position = surfer.transform.position - surfer.transform.forward * 6f + Vector3.up * 2f;
            go.transform.LookAt(surfer.transform);
            return cam;
        }

        // ------------------------------------------------------------------ particles

        static ParticleSystem MakePS(string name, Transform parent, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.playOnAwake = true;
            main.loop = true;
            main.maxParticles = 2000;
            var em = ps.emission;
            em.rateOverTime = 0f;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            return ps;
        }

        static Gradient Fade(Color a, Color b, float startAlpha)
        {
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(a, 0f), new GradientColorKey(b, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(startAlpha, 0.1f), new GradientAlphaKey(0f, 1f) });
            return g;
        }

        static SurfFX BuildFX(Mats mats, SurferController surfer, Camera cam)
        {
            var root = new GameObject("SurfFX");
            var fx = root.AddComponent<SurfFX>();
            fx.surfer = surfer;

            // snow mist trail behind the rider (video: misty frost cloud following the slide)
            var trail = MakePS("Trail_Mist", root.transform, mats.fxSoft);
            {
                var main = trail.main;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1.4f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(0.5f, 2.5f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.8f, 2.2f);
                main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.92f, 0.97f, 1f, 0.55f), new Color(0.7f, 0.9f, 1f, 0.35f));
                main.gravityModifier = -0.03f;
                var sh = trail.shape; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = 0.6f;
                var col = trail.colorOverLifetime; col.enabled = true; col.color = Fade(Color.white, new Color(0.8f, 0.9f, 1f), 0.6f);
                var size = trail.sizeOverLifetime; size.enabled = true; size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.5f, 1f, 2f));
                var noise = trail.noise; noise.enabled = true; noise.strength = 0.8f; noise.frequency = 0.6f;
            }
            fx.trail = trail;

            // frost puffs at the head of the track while drawing
            var frost = MakePS("Head_Frost", root.transform, mats.fxSoft);
            {
                var main = frost.main;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.4f, 0.9f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(1f, 4f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.5f, 1.4f);
                main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.85f, 0.98f, 1f, 0.8f), new Color(0.5f, 0.9f, 1f, 0.6f));
                var sh = frost.shape; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = 0.8f;
                var col = frost.colorOverLifetime; col.enabled = true; col.color = Fade(Color.white, new Color(0.6f, 0.9f, 1f), 0.8f);
                var size = frost.sizeOverLifetime; size.enabled = true; size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.6f, 1f, 1.6f));
            }
            fx.frost = frost;

            // ice shard burst
            var burst = MakePS("Burst_Shards", root.transform, mats.fxAdd);
            {
                var main = burst.main;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 1.1f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(5f, 14f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.25f);
                main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.7f, 0.97f, 1f, 1f), new Color(0.35f, 0.8f, 1f, 1f));
                main.gravityModifier = 1.4f;
                var sh = burst.shape; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = 0.5f;
                var col = burst.colorOverLifetime; col.enabled = true; col.color = Fade(Color.white, new Color(0.5f, 0.9f, 1f), 1f);
                var r = burst.GetComponent<ParticleSystemRenderer>();
                r.renderMode = ParticleSystemRenderMode.Stretch;
                r.velocityScale = 0.06f;
                r.lengthScale = 1.5f;
            }
            fx.burst = burst;

            // water splash
            var splash = MakePS("Water_Splash", root.transform, mats.fxSoft);
            {
                var main = splash.main;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.7f, 1.4f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(4f, 11f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.4f, 1.2f);
                main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.95f, 1f, 1f, 0.9f), new Color(0.6f, 0.9f, 0.95f, 0.7f));
                main.gravityModifier = 1.3f;
                var sh = splash.shape;
                sh.shapeType = ParticleSystemShapeType.Cone;
                sh.angle = 30f;
                sh.radius = 1f;
                sh.rotation = new Vector3(-90f, 0f, 0f);
                var col = splash.colorOverLifetime; col.enabled = true; col.color = Fade(Color.white, new Color(0.7f, 0.9f, 1f), 0.9f);
                var size = splash.sizeOverLifetime; size.enabled = true; size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.6f, 1f, 1.8f));
            }
            fx.splash = splash;

            // speed lines rushing at the camera
            var lines = MakePS("SpeedLines", cam.transform, mats.fxAdd);
            {
                lines.transform.localPosition = new Vector3(0f, 0f, 26f);
                var main = lines.main;
                main.simulationSpace = ParticleSystemSimulationSpace.Local;
                main.startLifetime = 0.4f;
                main.startSpeed = -60f;
                main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.07f);
                main.startColor = new Color(1f, 1f, 1f, 0.35f);
                var sh = lines.shape;
                sh.shapeType = ParticleSystemShapeType.Cone;
                sh.angle = 0f;
                sh.radius = 9f;
                sh.radiusThickness = 0f;
                var col = lines.colorOverLifetime; col.enabled = true; col.color = Fade(Color.white, Color.white, 0.5f);
                var r = lines.GetComponent<ParticleSystemRenderer>();
                r.renderMode = ParticleSystemRenderMode.Stretch;
                r.velocityScale = 0.08f;
                r.lengthScale = 2f;
            }
            fx.speedLines = lines;

            return fx;
        }

        static void BuildBeam(Mats mats, IceTrackBuilder builder, Transform origin)
        {
            var lr = origin.gameObject.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.positionCount = 12;
            lr.widthMultiplier = 1f;
            lr.widthCurve = new AnimationCurve(new Keyframe(0f, 0.06f), new Keyframe(0.5f, 0.28f), new Keyframe(1f, 0.5f));
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(new Color(0.8f, 0.98f, 1f), 0f), new GradientColorKey(new Color(0.35f, 0.85f, 1f), 1f) },
                new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0.6f, 1f) });
            lr.colorGradient = g;
            lr.sharedMaterial = mats.fxAdd;
            lr.numCapVertices = 4;
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.enabled = false;
            builder.beam = lr;
            builder.beamOrigin = origin;
        }

        // ------------------------------------------------------------------ UI (uGUI)

        static Font uiFont;
        static Sprite uiSprite;
        static Sprite knobSprite;

        static RectTransform Rect(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size, Vector2? pivot = null)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = pivot ?? anchor;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return rt;
        }

        static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }

        static Text Label(string name, Transform parent, string text, int size, Vector2 anchor, Vector2 pos, Vector2 box, TextAnchor align, Color color, FontStyle style = FontStyle.Bold)
        {
            var rt = Rect(name, parent, anchor, pos, box);
            var t = rt.gameObject.AddComponent<Text>();
            t.font = uiFont;
            t.text = text;
            t.fontSize = size;
            t.fontStyle = style;
            t.alignment = align;
            t.color = color;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            var sh = rt.gameObject.AddComponent<Shadow>();
            sh.effectColor = new Color(0f, 0.05f, 0.15f, 0.6f);
            sh.effectDistance = new Vector2(2f, -2f);
            return t;
        }

        static Image Img(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size, Color color, Sprite sprite = null, bool sliced = false)
        {
            var rt = Rect(name, parent, anchor, pos, size);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = color;
            img.sprite = sprite;
            if (sliced) img.type = Image.Type.Sliced;
            img.raycastTarget = false;
            return img;
        }

        static Image Bar(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size, Color fill)
        {
            var bg = Img(name, parent, anchor, pos, size, new Color(1f, 1f, 1f, 0.12f), uiSprite, true);
            var f = Img("Fill", bg.transform, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero, fill, uiSprite);
            Stretch(f.rectTransform);
            f.type = Image.Type.Filled;
            f.fillMethod = Image.FillMethod.Horizontal;
            f.fillOrigin = 0;
            f.fillAmount = 1f;
            return f;
        }

        static Button MakeButton(string name, Transform parent, string label, Vector2 pos)
        {
            var rt = Rect(name, parent, new Vector2(0.5f, 0.5f), pos, new Vector2(320f, 64f));
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = uiSprite;
            img.type = Image.Type.Sliced;
            img.color = Color.white;
            var btn = rt.gameObject.AddComponent<Button>();
            var colors = btn.colors;
            colors.normalColor = new Color(0.32f, 0.78f, 0.98f);
            colors.highlightedColor = new Color(0.6f, 0.95f, 1f);
            colors.pressedColor = new Color(0.2f, 0.55f, 0.8f);
            colors.selectedColor = colors.normalColor;
            btn.colors = colors;
            var t = Label("Label", rt, label, 28, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(320f, 64f), TextAnchor.MiddleCenter, new Color(0.03f, 0.1f, 0.2f));
            Object.DestroyImmediate(t.GetComponent<Shadow>());
            return btn;
        }

        static GameObject Panel(string name, Transform parent)
        {
            var rt = Rect(name, parent, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            Stretch(rt);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = new Color(0.02f, 0.05f, 0.12f, 0.78f);
            return rt.gameObject;
        }

        static SurfGame BuildUI(SurferController surfer, IceTrackBuilder builder, SurfCamera surfCam, Transform spawn)
        {
            uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            uiSprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
            knobSprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");

            var es = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));

            var canvasGo = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            var root = canvasGo.transform;

            // ---- HUD
            var hudRt = Rect("HUD", root, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            Stretch(hudRt);
            var hud = hudRt.gameObject.AddComponent<SurfHUD>();
            hud.surfer = surfer;
            hud.builder = builder;
            var cyan = new Color(0.6f, 0.95f, 1f);
            var white = new Color(0.95f, 0.98f, 1f);

            // speed (bottom-left)
            hud.stateText = Label("State", hudRt, "AIR", 22, new Vector2(0f, 0f), new Vector2(48f, 150f), new Vector2(400f, 30f), TextAnchor.LowerLeft, cyan);
            hud.stateText.rectTransform.pivot = Vector2.zero;
            hud.speedText = Label("Speed", hudRt, "0 m/s", 72, new Vector2(0f, 0f), new Vector2(44f, 62f), new Vector2(500f, 90f), TextAnchor.LowerLeft, white);
            hud.speedText.rectTransform.pivot = Vector2.zero;
            hud.speedFill = Bar("SpeedBar", hudRt, new Vector2(0f, 0f), new Vector2(48f, 44f), new Vector2(340f, 10f), cyan);
            hud.speedFill.transform.parent.GetComponent<RectTransform>().pivot = Vector2.zero;

            // charges + track length (bottom-center)
            Label("ChargesLabel", hudRt, "ICE CHARGES", 18, new Vector2(0.5f, 0f), new Vector2(0f, 128f), new Vector2(300f, 24f), TextAnchor.MiddleCenter, new Color(0.75f, 0.9f, 1f, 0.8f));
            var chargesRoot = Rect("Charges", hudRt, new Vector2(0.5f, 0f), new Vector2(0f, 88f), new Vector2(420f, 44f));
            var layout = chargesRoot.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 22f;
            layout.childAlignment = TextAnchor.MiddleCenter;
            layout.childControlWidth = false;
            layout.childControlHeight = false;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
            hud.chargesRoot = chargesRoot;
            var template = Img("ChargeCrystal", chargesRoot, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(28f, 28f), cyan, uiSprite, true);
            template.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            var outline = template.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0.8f, 1f, 1f, 0.5f);
            outline.effectDistance = new Vector2(2f, 2f);
            hud.chargeTemplate = template;

            hud.trackFill = Bar("TrackBar", hudRt, new Vector2(0.5f, 0f), new Vector2(0f, 52f), new Vector2(300f, 8f), new Color(0.85f, 0.98f, 1f));
            hud.trackGroup = hud.trackFill.transform.parent.gameObject.AddComponent<CanvasGroup>();
            Label("TrackLabel", hud.trackFill.transform.parent, "TRACK", 14, new Vector2(0.5f, 0f), new Vector2(0f, -18f), new Vector2(200f, 20f), TextAnchor.MiddleCenter, new Color(0.75f, 0.9f, 1f, 0.8f));

            // run info (top-right)
            hud.timerText = Label("Timer", hudRt, "00:00.00", 44, new Vector2(1f, 1f), new Vector2(-44f, -36f), new Vector2(400f, 56f), TextAnchor.UpperRight, white);
            hud.ringsText = Label("Rings", hudRt, "RINGS 0/0", 22, new Vector2(1f, 1f), new Vector2(-46f, -96f), new Vector2(400f, 30f), TextAnchor.UpperRight, cyan);

            // message (top-center)
            hud.messageText = Label("Message", hudRt, "", 34, new Vector2(0.5f, 1f), new Vector2(0f, -120f), new Vector2(1200f, 50f), TextAnchor.MiddleCenter, cyan);
            hud.messageGroup = hud.messageText.gameObject.AddComponent<CanvasGroup>();

            // crosshair
            var cross = Img("Crosshair", hudRt, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(10f, 10f), new Color(1f, 1f, 1f, 0.85f), knobSprite);
            var crossOutline = cross.gameObject.AddComponent<Outline>();
            crossOutline.effectColor = new Color(0f, 0.1f, 0.2f, 0.6f);

            // controls hint (bottom-right)
            Label("Controls", hudRt, "HOLD LMB  draw ice   ·   MOUSE  steer   ·   SPACE  jump   ·   A/D  air strafe   ·   R  respawn   ·   ESC  pause",
                15, new Vector2(1f, 0f), new Vector2(-30f, 20f), new Vector2(1000f, 24f), TextAnchor.LowerRight, new Color(0.85f, 0.92f, 1f, 0.6f), FontStyle.Normal)
                .rectTransform.pivot = new Vector2(1f, 0f);

            // ---- start panel
            var start = Panel("StartPanel", root);
            Label("Title", start.transform, "SURFMANCER", 110, new Vector2(0.5f, 0.5f), new Vector2(0f, 250f), new Vector2(1400f, 140f), TextAnchor.MiddleCenter, white);
            Label("Tagline", start.transform, "Draw ice. Keep your speed. Dive into floating pools to recharge.", 30, new Vector2(0.5f, 0.5f), new Vector2(0f, 160f), new Vector2(1400f, 40f), TextAnchor.MiddleCenter, cyan, FontStyle.Normal);
            Label("HowTo", start.transform,
                "Hold LEFT MOUSE to pour an ice track under your feet — aim with the mouse, release to stop.\n" +
                "Each track costs one charge (3 to start). Splash into a floating water pool to refill them all.\n" +
                "Ice and downhill slopes build speed. The air only slowly takes it away.\n" +
                "Air-strafe with A/D + mouse like CS surf. Slide along the steep ramps. Land on any ice to grind it.\n" +
                "Fly through every ring (+1 charge each), then the golden ring to finish.",
                22, new Vector2(0.5f, 0.5f), new Vector2(0f, 10f), new Vector2(1400f, 200f), TextAnchor.MiddleCenter, new Color(0.88f, 0.94f, 1f), FontStyle.Normal);
            var startBtn = MakeButton("StartButton", start.transform, "START  (ENTER)", new Vector2(0f, -170f));

            // ---- pause panel
            var pause = Panel("PausePanel", root);
            Label("Paused", pause.transform, "PAUSED", 80, new Vector2(0.5f, 0.5f), new Vector2(0f, 150f), new Vector2(800f, 100f), TextAnchor.MiddleCenter, white);
            var resumeBtn = MakeButton("ResumeButton", pause.transform, "RESUME", new Vector2(0f, 10f));
            var restartBtn1 = MakeButton("RestartButton", pause.transform, "RESTART", new Vector2(0f, -70f));
            pause.SetActive(false);

            // ---- finish panel
            var finish = Panel("FinishPanel", root);
            var finishText = Label("Results", finish.transform, "RUN COMPLETE", 44, new Vector2(0.5f, 0.5f), new Vector2(0f, 110f), new Vector2(1000f, 300f), TextAnchor.MiddleCenter, white);
            var restartBtn2 = MakeButton("RestartButton", finish.transform, "RUN AGAIN  (ENTER)", new Vector2(0f, -140f));
            finish.SetActive(false);

            // ---- game
            var gameGo = new GameObject("SurfGame");
            var game = gameGo.AddComponent<SurfGame>();
            game.surfer = surfer;
            game.builder = builder;
            game.surfCamera = surfCam;
            game.spawnPoint = spawn;
            game.startPanel = start;
            game.pausePanel = pause;
            game.finishPanel = finish;
            game.finishText = finishText;
            game.startButton = startBtn;
            game.resumeButton = resumeBtn;
            game.restartButtons = new[] { restartBtn1, restartBtn2 };
            return game;
        }

        static void AddSceneToBuild(string path)
        {
            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            scenes.RemoveAll(s => s.path == path);
            scenes.Insert(0, new EditorBuildSettingsScene(path, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }
    }
}
