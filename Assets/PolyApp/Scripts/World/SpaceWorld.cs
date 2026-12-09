// [scenes] SpaceWorld ("preset": "space"): black sky with a real-looking starfield + Milky Way (PolyApp/Sky), a hard white sun
// from the front-right, earthshine from below, a cool rim from behind, and an optional floating platform for the cast.
// The Earth and the Moon are props ("earth", "moon") the stage adds for this world, so every prop verb works on them.
// World options: "platform": true|false, "earth": false, "moon": false, "bulge": 0..1, "stars": 0..2, "sun": [x,y,z] (direction).
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace PolyApp
{
    public class SpaceWorld : PolyWorld
    {
        public static readonly Vector3 EarthPos = new Vector3(20f, -14f, -105f);
        public const float EarthSize = 64f;                 // diameter (m)
        public static readonly Vector3 MoonPos = new Vector3(-30f, 15f, -150f);
        public const float MoonSize = 17f;

        bool platform = true;
        Vector3 sunDir = new Vector3(0.72f, 0.38f, 0.58f).normalized;
        float stars = 1f;
        Light sun, earthshine, rim;
        readonly List<Object> owned = new List<Object>();
        readonly Dictionary<string, (Vector3 p, float yaw)> spots = new Dictionary<string, (Vector3, float)>();

        public override bool IsRoom => false;

        public override void Build(string time, int quality)
        {
            var o = Options;
            if (o != null)
            {
                platform = o.B("platform", true);
                stars = o.F("stars", 1f);
                var sd = JsonExt.Vec(o.Get("sun")); if (sd.HasValue && sd.Value.sqrMagnitude > 1e-4f) sunDir = sd.Value.normalized;
            }
            spots["center"] = (new Vector3(0, 0, 0), 0);
            spots["front"] = (new Vector3(0, 0, 0.9f), 0);
            spots["left"] = (new Vector3(-1.1f, 0, 0), 30);
            spots["right"] = (new Vector3(1.1f, 0, 0), -30);
            spots["back"] = (new Vector3(0, 0, -1.1f), 0);
            spots["edge"] = (new Vector3(0, 0, -1.6f), 180);
            spots["window"] = spots["edge"];

            if (platform) BuildPlatform(quality);
            BuildLights();
        }

        void BuildPlatform(int q)
        {
            // a floating observation disc: dark brushed metal top, bevelled rim, a thin cyan light strip and a few panel seams
            var root = new GameObject("Platform").transform; root.SetParent(transform, false);
            var metal = WorldKit.Lit(WorldKit.C(150, 156, 168), 0.55f, 0.35f, WorldKit.Grain(new Color(.30f, .31f, .34f), new Color(.42f, .43f, .47f), 3, "metal"));
            metal.SetTextureScale("_BaseMap", new Vector2(3, 3));
            var under = WorldKit.Lit(WorldKit.C(38, 40, 46), 0.45f, 0.8f);
            var strip = WorldKit.Lit(Color.black, 0.2f, 0, null, new Color(0.25f, 1.6f, 2.4f));
            var top = MeshKit.Cylinder(2.25f, 0.14f, q >= 1 ? 72 : 40, 0.03f, 2); owned.Add(top);
            var g = WorldKit.Obj(root, "Deck", top, metal); g.transform.localPosition = new Vector3(0, -0.14f, 0);
            var cone = MeshKit.Lathe(new[] { new Vector2(2.2f, 0f), new Vector2(1.4f, -0.55f), new Vector2(0.35f, -0.95f), new Vector2(0.001f, -1.0f) }, q >= 1 ? 64 : 32); owned.Add(cone);
            WorldKit.Obj(root, "Hull", cone, under).transform.localPosition = new Vector3(0, -0.14f, 0);
            var ring = MeshKit.Cylinder(2.27f, 0.025f, q >= 1 ? 96 : 48); owned.Add(ring);
            WorldKit.Obj(root, "LightStrip", ring, strip, false).transform.localPosition = new Vector3(0, -0.09f, 0);
            var seam = WorldKit.Lit(WorldKit.C(28, 30, 34), 0.5f, 0.6f);
            var seamMesh = MeshKit.Box(new Vector3(4.2f, 0.004f, 0.012f)); owned.Add(seamMesh);
            for (int i = 0; i < 3; i++)
            {
                var s = WorldKit.Obj(root, "Seam" + i, seamMesh, seam, false);
                s.transform.localPosition = new Vector3(0, 0.001f, 0); s.transform.localRotation = Quaternion.Euler(0, i * 60, 0);
            }
            var hub = MeshKit.Cylinder(0.45f, 0.006f, 48); owned.Add(hub);
            WorldKit.Obj(root, "Hub", hub, WorldKit.Lit(Color.black, 0.3f, 0, null, new Color(0.02f, 0.12f, 0.18f)), false).transform.localPosition = new Vector3(0, 0.0005f, 0);
        }

        Light MakeLight(string n, Vector3 travel, Color c, float k, bool shadows)
        {
            var go = new GameObject(n); go.transform.SetParent(transform, false);
            go.transform.rotation = Quaternion.LookRotation(travel.normalized);
            var l = go.AddComponent<Light>(); l.type = LightType.Directional; l.color = c; l.intensity = k;
            l.shadows = shadows ? LightShadows.Soft : LightShadows.None;
            if (shadows) { l.shadowStrength = 0.92f; l.shadowBias = 0.04f; l.shadowNormalBias = 0.6f; var ad = l.GetUniversalAdditionalLightData(); if (ad != null) ad.usePipelineSettings = false; }
            return l;
        }

        void BuildLights()
        {
            sun = MakeLight("Sun", -sunDir, new Color(1f, 0.97f, 0.92f), 1.2f, true);
            var toEarth = (EarthPos - Vector3.up * 1.2f).normalized;
            earthshine = MakeLight("Earthshine", -toEarth, new Color(0.45f, 0.62f, 1f), 0.32f, false);
            rim = MakeLight("Rim", new Vector3(-0.25f, -0.15f, 1f), new Color(0.55f, 0.7f, 1f), 0.4f, false);
        }

        public override void Activate()
        {
            RenderSettings.skybox = WorldKit.SkyMaterial;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.020f, 0.024f, 0.034f);
            RenderSettings.ambientEquatorColor = new Color(0.025f, 0.03f, 0.045f);
            RenderSettings.ambientGroundColor = new Color(0.05f, 0.075f, 0.13f);
            RenderSettings.ambientIntensity = 1f;
            RenderSettings.reflectionIntensity = 0.6f;
            RenderSettings.fog = false;
            WorldKit.SetSkyGlobals(new SkyLook
            {
                space = true, sunDir = sunDir, sunCos = 0.99997f, sunColor = new Color(1.0f, 0.96f, 0.9f) * 1.0f,
                stars = stars, milky = 1f, lightCol = new Color(1.0f, 0.97f, 0.93f) * 1.25f,
            });
            DynamicGI.UpdateEnvironment();
        }

        public override bool TryGetLandmark(string name, out Vector3 position, out float yawDeg)
        {
            var n = (name ?? "").Trim().ToLowerInvariant().Replace(' ', '_');
            if (n == "middle" || n == "platform") n = "center";
            if (spots.TryGetValue(n, out var s)) { position = s.p; yawDeg = s.yaw; return true; }
            position = Vector3.zero; yawDeg = 0; return false;
        }

        public override bool TryGetSeat(string name, out Vector3 hipPosition, out float yawDeg) { hipPosition = new Vector3(0, 0.5f, 0); yawDeg = 0; return false; }
        public override IEnumerable<string> Names => new[] { "center", "front", "left", "right", "back", "edge", "earth", "moon" };
        public override Rect WalkArea => platform ? new Rect(-1.75f, -1.75f, 3.5f, 3.5f) : new Rect(-30, -30, 60, 60);

        public override void DefaultWide(out Vector3 cameraPos, out Vector3 lookAt)
        {
            cameraPos = new Vector3(0.6f, 1.55f, 4.6f);
            lookAt = new Vector3(0, 1.1f, 0);
        }

        void OnDestroy() { foreach (var o in owned) if (o != null) Destroy(o); }
    }
}
