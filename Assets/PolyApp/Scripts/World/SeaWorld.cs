// [scenes] SeaWorld ("preset": "sea" | "beach" | "ocean"): a sand beach sloping into the sea (-Z, behind the cast), Gerstner
// swells rolling in (PolyApp/Water: sky reflections, sun / moon glitter path, clear shallows, shore foam), a procedural sky
// (day / sunset / night with a big Moon over the sea and stars), a few rocks, far headlands. The tide moves the water level:
// script {"do": "tide", "level": -1..1, "dur": s} (SceneStage) -> SetTide. World options: "tide": -1..1 (start level),
// "moon": true|false, "moon_size": deg, "waves": 0..2.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace PolyApp
{
    public class SeaWorld : PolyWorld
    {
        /// <summary>Sand height (m) at z: flat where the cast stands (z -1..6), sloping into the sea. Same formula as PolyWater.shader SandH.</summary>
        public static float SandH(float z)
        {
            if (z < -1f) { float u = z + 1f; return 0.07f * u - 0.0015f * u * u; }
            if (z > 6f) return 0.035f * (z - 6f);
            return 0f;
        }
        public static float LevelFor(float tide) => -0.42f + 0.37f * Mathf.Clamp(tide, -1.5f, 1.5f);

        string time = "day";
        float tide0, waves = 1f, moonSize = 3.2f;
        bool moonOn = true;
        Transform water;
        Material waterMat;
        Light key;
        SkyLook sky;
        readonly List<Object> owned = new List<Object>();
        readonly Dictionary<string, (Vector3 p, float yaw)> spots = new Dictionary<string, (Vector3, float)>();

        public override bool IsRoom => false;
        public float Tide { get; private set; }

        public override void Build(string t, int quality)
        {
            time = (t ?? "day").ToLowerInvariant();
            if (time == "dusk" || time == "evening" || time == "golden") time = "sunset";
            if (time == "midnight") time = "night";
            var o = Options;
            if (o != null) { tide0 = o.F("tide", 0); moonOn = o.B("moon", time == "night"); moonSize = o.F("moon_size", 3.2f); waves = o.F("waves", 1f); }
            else moonOn = time == "night";

            spots["center"] = (new Vector3(0, 0, 0.6f), 0);
            spots["front"] = (new Vector3(0, 0, 1.6f), 0);
            spots["beach"] = (new Vector3(0, 0, 1.0f), 0);
            spots["left"] = (new Vector3(-1.4f, 0, 0.6f), 20);
            spots["right"] = (new Vector3(1.4f, 0, 0.6f), -20);
            spots["rocks"] = (new Vector3(-3.6f, 0, 0.4f), 60);
            spots["dunes"] = (new Vector3(0, 0, 4.5f), 0);
            spots["shore"] = (new Vector3(0, 0, -0.8f), 180);
            spots["water"] = spots["shore"]; spots["sea"] = spots["shore"];

            BuildSand(quality);
            BuildWater(quality);
            BuildRocks();
            BuildLights();
            SetTide(tide0);
            BuildClouds();
        }

        // [clouds] world option "clouds": 0..1 = drifting cumulus over the sky (default 0 = none, old scripts unchanged)
        Material cloudMat;
        void BuildClouds()
        {
            float cover = Options != null ? Options.F("clouds", 0f) : 0f;
            if (cover <= 0f || time == "night") return;
            var sh = Shader.Find("PolyApp/Clouds"); if (sh == null) { Debug.LogWarning("[PolyApp] [clouds] shader missing"); return; }
            cloudMat = new Material(sh) { name = "Clouds" }; owned.Add(cloudMat);
            cloudMat.SetFloat("_Cover", Mathf.Clamp01(cover));
            cloudMat.SetFloat("_Speed", Options.F("cloud_speed", 0.012f));
            cloudMat.SetVector("_SunDir", sky.sunDir);
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere); go.name = "CloudDome";
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(transform, false); go.transform.localScale = Vector3.one * 900f;
            var r = go.GetComponent<MeshRenderer>(); r.sharedMaterial = cloudMat;
            r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false;
        }

        public override void Tick(float t) { if (cloudMat != null) cloudMat.SetFloat("_CloudT", t); }

        void BuildSand(int q)
        {
            int nx = q >= 1 ? 120 : 70, nz = q >= 1 ? 140 : 80;
            float x0 = -70, x1 = 70, z0 = -70, z1 = 40;
            var v = new Vector3[(nx + 1) * (nz + 1)]; var uv = new Vector2[v.Length];
            for (int j = 0; j <= nz; j++)
                for (int i = 0; i <= nx; i++)
                {
                    float s = i / (float)nx * 2 - 1;
                    float x = Mathf.Sign(s) * Mathf.Pow(Mathf.Abs(s), 1.6f) * x1;
                    float u = j / (float)nz;
                    float z = u < 0.5f ? Mathf.Lerp(z0, 0, Mathf.Pow(u * 2, 0.6f)) : Mathf.Lerp(0, z1, Mathf.Pow((u - 0.5f) * 2, 1.6f));
                    float y = SandH(z);
                    // gentle dunes behind the beach, tiny ripples elsewhere (never where the cast stands)
                    float dune = z > 7 ? (Mathf.PerlinNoise(x * 0.05f + 3, z * 0.07f) - 0.4f) * 1.6f * Mathf.Clamp01((z - 7) / 6) : 0;
                    float rip = z < -1.2f ? (Mathf.PerlinNoise(x * 0.9f, z * 0.6f) - 0.5f) * 0.03f : 0;
                    v[j * (nx + 1) + i] = new Vector3(x, y + dune + rip, z);
                    uv[j * (nx + 1) + i] = new Vector2(x, z) * 0.35f;
                }
            var t = new int[nx * nz * 6]; int k = 0;
            for (int j = 0; j < nz; j++)
                for (int i = 0; i < nx; i++)
                {
                    int a = j * (nx + 1) + i, b = a + 1, c = a + nx + 1, d = c + 1;
                    t[k++] = a; t[k++] = c; t[k++] = b; t[k++] = b; t[k++] = c; t[k++] = d;
                }
            var m = new Mesh { name = "Sand", indexFormat = IndexFormat.UInt32 };
            m.vertices = v; m.uv = uv; m.triangles = t; m.RecalculateNormals(); m.RecalculateTangents(); m.RecalculateBounds();
            owned.Add(m);
            var sandTex = WorldKit.Grain(new Color(0.70f, 0.60f, 0.45f), new Color(0.84f, 0.75f, 0.60f), 11, "sand");
            var mat = WorldKit.Lit(Color.white, 0.18f, 0, sandTex); owned.Add(mat);
            var go = WorldKit.Obj(transform, "Sand", m, mat);
            go.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
        }

        void BuildWater(int q)
        {
            var mesh = WorldKit.WaterGrid(340f, 8f, q >= 1 ? 200 : 120, q >= 1 ? 240 : 140);
            waterMat = new Material(WorldKit.Find("PolyApp/Water")) { name = "Sea" }; owned.Add(waterMat);
            waterMat.SetFloat("_Waves", waves);
            if (time == "night") { waterMat.SetColor("_Shallow", new Color(0.03f, 0.14f, 0.16f)); waterMat.SetColor("_Deep", new Color(0.002f, 0.014f, 0.025f)); }
            var go = WorldKit.Obj(transform, "Sea", mesh, waterMat, false);
            water = go.transform;
        }

        void BuildRocks()
        {
            var mat = WorldKit.Lit(WorldKit.C(78, 72, 66), 0.25f, 0, WorldKit.Grain(new Color(.24f, .22f, .2f), new Color(.42f, .39f, .35f), 5, "rock")); owned.Add(mat);
            var place = new[] { (new Vector3(-4.6f, -0.1f, -0.4f), 0.9f, 1), (new Vector3(-5.6f, -0.25f, -1.6f), 1.3f, 2), (new Vector3(-3.7f, -0.05f, 0.5f), 0.45f, 3),
                (new Vector3(6.5f, -0.6f, -5.5f), 1.6f, 4), (new Vector3(7.6f, -0.5f, -3.4f), 0.8f, 5), (new Vector3(-9f, -1.2f, -9f), 2.2f, 6) };
            foreach (var (p, s, seed) in place)
            {
                var go = WorldKit.Obj(transform, "Rock" + seed, WorldKit.Rock(seed, 0.4f, 20), mat);
                go.transform.localPosition = p; go.transform.localScale = Vector3.one * s; go.transform.localRotation = Quaternion.Euler(0, seed * 47, seed * 5);
            }
            // far headlands on both sides of the bay (hazy silhouettes)
            var far = WorldKit.Lit(time == "night" ? WorldKit.C(18, 22, 30) : time == "sunset" ? WorldKit.C(70, 58, 62) : WorldKit.C(92, 104, 112), 0.05f); owned.Add(far);
            var hills = new[] { (new Vector3(-170, -6, -230), new Vector3(140, 26, 60), 21), (new Vector3(190, -8, -260), new Vector3(170, 34, 70), 22) };
            foreach (var (p, s, seed) in hills)
            {
                var go = WorldKit.Obj(transform, "Headland" + seed, WorldKit.Rock(seed, 0.25f, 24), far, false);
                go.transform.localPosition = p; go.transform.localScale = s;
            }
        }

        void BuildLights()
        {
            var go = new GameObject("Key"); go.transform.SetParent(transform, false);
            key = go.AddComponent<Light>(); key.type = LightType.Directional;
            key.shadows = LightShadows.Soft; key.shadowStrength = 0.85f; key.shadowBias = 0.04f; key.shadowNormalBias = 0.6f;
            var ad = key.GetUniversalAdditionalLightData(); if (ad != null) ad.usePipelineSettings = false;

            Vector3 Dir(float azFromMinusZ, float el)  // direction TO the light: az 0 = straight out over the sea (-Z), + = to the right (+X)
            {
                float a = azFromMinusZ * Mathf.Deg2Rad, e = el * Mathf.Deg2Rad;
                return new Vector3(Mathf.Sin(a) * Mathf.Cos(e), Mathf.Sin(e), -Mathf.Cos(a) * Mathf.Cos(e)).normalized;
            }
            sky = new SkyLook { haze = 1, milky = 0.6f };
            if (time == "night")
            {
                var md = Dir(-8, 13);
                sky.zenith = WorldKit.C(10, 16, 36); sky.horizon = WorldKit.C(36, 50, 82); sky.ground = WorldKit.C(4, 6, 10);
                sky.sunDir = md; sky.sunColor = Color.black; sky.stars = 1.1f;
                sky.lightCol = new Color(0.55f, 0.65f, 0.9f) * 0.7f;
                key.transform.rotation = Quaternion.LookRotation(-md); key.color = new Color(0.62f, 0.72f, 1f); key.intensity = 1.3f;
            }
            else if (time == "sunset")
            {
                var sd = Dir(18, 5);
                sky.zenith = WorldKit.C(58, 86, 150); sky.horizon = WorldKit.C(255, 168, 112); sky.ground = WorldKit.C(60, 50, 50);
                sky.sunDir = sd; sky.sunColor = new Color(1.6f, 0.75f, 0.35f); sky.stars = 0;
                sky.lightCol = new Color(1.3f, 0.75f, 0.45f);
                key.transform.rotation = Quaternion.LookRotation(-sd); key.color = new Color(1f, 0.7f, 0.45f); key.intensity = 1.6f;
            }
            else
            {
                var sd = Dir(28, 34);
                sky.zenith = WorldKit.C(70, 130, 215); sky.horizon = WorldKit.C(200, 222, 240); sky.ground = WorldKit.C(90, 100, 110);
                sky.sunDir = sd; sky.sunColor = new Color(1.4f, 1.3f, 1.15f); sky.stars = 0;
                sky.lightCol = new Color(1.2f, 1.15f, 1.05f);
                key.transform.rotation = Quaternion.LookRotation(-sd); key.color = new Color(1f, 0.96f, 0.9f); key.intensity = 2.2f;
            }
            if (moonOn)
            {
                var md = time == "night" ? Dir(-8, 13) : Dir(-35, 28);
                sky.moonDir = md; sky.moonRadius = moonSize * 0.5f * Mathf.Deg2Rad;
                sky.moonLightFrom = (md + Vector3.Cross(md, Vector3.up) * 0.25f).normalized;   // a slightly gibbous Moon
                sky.moonBright = time == "night" ? 1.25f : 0.35f;
            }
            // fill from the sky in front of the cast (the beach side), so faces never go black when the key is behind them
            var fgo = new GameObject("Fill"); fgo.transform.SetParent(transform, false);
            fgo.transform.rotation = Quaternion.LookRotation(new Vector3(0.2f, -0.35f, -1f));
            var fill = fgo.AddComponent<Light>(); fill.type = LightType.Directional; fill.shadows = LightShadows.None;
            fill.color = time == "night" ? new Color(0.35f, 0.45f, 0.75f) : time == "sunset" ? new Color(0.65f, 0.6f, 0.75f) : new Color(0.75f, 0.85f, 1f);
            fill.intensity = time == "night" ? 0.85f : 0.55f;
        }

        public override void Activate()
        {
            RenderSettings.skybox = WorldKit.SkyMaterial;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            float k = time == "night" ? 0.9f : 1f;
            bool night = time == "night";
            // night: the character shader only takes the key light + ambient (Forward+ skips extra directional fills), so the
            // moonlit ambient carries the faces
            RenderSettings.ambientSkyColor = night ? new Color(0.30f, 0.36f, 0.55f) : sky.zenith * 0.9f * k + new Color(0.01f, 0.01f, 0.015f);
            RenderSettings.ambientEquatorColor = night ? new Color(0.22f, 0.26f, 0.40f) : sky.horizon * 0.55f * k;
            RenderSettings.ambientGroundColor = WorldKit.C(150, 130, 100) * (time == "night" ? 0.05f : 0.35f);
            RenderSettings.ambientIntensity = 1f;
            RenderSettings.reflectionIntensity = 0.8f;
            RenderSettings.fog = false;
            WorldKit.SetSkyGlobals(sky);
            DynamicGI.UpdateEnvironment();
        }

        /// <summary>Water level from a tide value (-1 low .. 1 high).</summary>
        public void SetTide(float tide)
        {
            Tide = tide;
            if (water != null) water.localPosition = new Vector3(0, LevelFor(tide), 0);
        }

        public override bool TryGetLandmark(string name, out Vector3 position, out float yawDeg)
        {
            var n = (name ?? "").Trim().ToLowerInvariant().Replace(' ', '_');
            if (n == "middle") n = "center"; if (n == "ocean" || n == "waterline" || n == "shoreline") n = "shore"; if (n == "sand") n = "beach";
            if (spots.TryGetValue(n, out var s)) { position = s.p; yawDeg = s.yaw; return true; }
            position = new Vector3(0, 0, 0.6f); yawDeg = 0; return false;
        }
        public override bool TryGetSeat(string name, out Vector3 hipPosition, out float yawDeg)
        {
            var n = (name ?? "").ToLowerInvariant();
            if (n == "rock" || n == "rocks") { hipPosition = new Vector3(-4.3f, 0.62f, 0.15f); yawDeg = 40; return true; }
            hipPosition = new Vector3(0, 0.5f, 0); yawDeg = 0; return false;
        }
        public override IEnumerable<string> Names => new[] { "center", "front", "beach", "left", "right", "rocks", "dunes", "shore", "rock" };
        public override Rect WalkArea => new Rect(-8f, -1.2f, 16f, 8f);
        public override void DefaultWide(out Vector3 cameraPos, out Vector3 lookAt) { cameraPos = new Vector3(0.8f, 1.6f, 6.2f); lookAt = new Vector3(0, 1.0f, -2f); }

        void OnDestroy() { foreach (var o in owned) if (o != null) Destroy(o); }
    }
}
