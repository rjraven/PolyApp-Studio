// [history] Base for the egypt / expo / lab / tavern worlds: places, build helpers (boxes, planes, lights), lighting / ambient
// per world, deterministic animated bits (Tick(t)). Open sets (IsRoom = false): the interiors are closed boxes big enough
// that the camera always stays inside, walls / ceiling cast no shadows (one directional key + a few point lights).
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace PolyApp
{
    public abstract class HistWorld : PolyWorld
    {
        protected string time = "day";
        protected int quality;
        protected readonly List<Object> owned = new List<Object>();
        protected readonly Dictionary<string, (Vector3 p, float yaw)> spots = new Dictionary<string, (Vector3, float)>();
        protected readonly List<System.Action<float>> tickers = new List<System.Action<float>>();
        protected Light key;
        protected Color ambSky, ambEq, ambGround;
        protected bool useSky, fog; protected Color fogColor; protected float fogStart = 40, fogEnd = 700;
        protected SkyLook sky;
        protected Vector3 wideCam = new Vector3(0.6f, 1.6f, 5.2f), wideLook = new Vector3(0, 1.1f, -1.5f);
        protected Rect walk = new Rect(-4, -3, 8, 6);
        /// <summary>Places with a top surface (the egypt stone table): a prop put "at" that name stands ON it (top centre).</summary>
        public readonly Dictionary<string, Vector3> surfaces = new Dictionary<string, Vector3>();
        public bool TrySurface(string name, out Vector3 top) { top = default; return name != null && surfaces.TryGetValue(name.Trim().ToLowerInvariant(), out top); }
        protected bool roomLike; protected Rect roomRect;
        public override bool IsRoom => roomLike;

        protected Transform R => transform;

        public override void Build(string t, int q)
        {
            time = (t ?? "day").ToLowerInvariant();
            if (time == "dusk" || time == "evening" || time == "golden") time = "sunset";
            if (time == "midnight") time = "night";
            if (time != "sunset" && time != "night") time = "day";
            quality = q;
            Spot("center", 0, 0.3f); Spot("middle", 0, 0.3f); Spot("left", -1.6f, 0.3f, 15); Spot("right", 1.6f, 0.3f, -15);
            Spot("back", 0, -1.6f); Spot("front", 0, 1.2f);
            BuildSet();
        }
        protected abstract void BuildSet();

        protected void Spot(string n, float x, float z, float yaw = 0) => spots[n] = (new Vector3(x, 0, z), yaw);
        protected Material Own(Material m) { owned.Add(m); return m; }
        protected Material Mat(Color c, float smooth = 0.3f, float metal = 0, Texture tex = null, Vector2? tile = null)
        {
            var m = Own(WorldKit.Lit(c, smooth, metal, tex));
            if (tile.HasValue) m.SetTextureScale("_BaseMap", tile.Value);
            return m;
        }
        protected Material Glow(Color c, float k) => Own(WorldKit.Lit(Color.black, 0.2f, 0, null, c * k));
        protected Material FlatMat(Texture tex, Color c) { var m = Own(new Material(WorldKit.Find("PolyApp/Flat"))); if (tex != null) m.SetTexture("_MainTex", tex); m.SetColor("_Color", c); return m; }

        static readonly Dictionary<string, Mesh> boxes = new Dictionary<string, Mesh>();
        public static Mesh BoxMesh(Vector3 s, float bevel = 0)
        {
            string k = s.x.ToString("0.###") + "|" + s.y.ToString("0.###") + "|" + s.z.ToString("0.###") + "|" + bevel.ToString("0.###");
            if (boxes.TryGetValue(k, out var m) && m != null) return m;
            m = MeshKit.Box(s, bevel, 2, 1f); boxes[k] = m; return m;
        }
        protected GameObject Box(string n, Vector3 size, Vector3 center, Material m, float yaw = 0, bool cast = true, float bevel = 0, Transform parent = null)
        {
            var g = WorldKit.Obj(parent ?? R, n, BoxMesh(size, bevel), m, cast);
            g.transform.localPosition = center; g.transform.localRotation = Quaternion.Euler(0, yaw, 0);
            if (!cast) g.GetComponent<MeshRenderer>().receiveShadows = true;
            return g;
        }
        protected GameObject Mesh(string n, Mesh mesh, Vector3 pos, Quaternion rot, Vector3 scale, Material m, bool cast = true, Transform parent = null)
        {
            var g = WorldKit.Obj(parent ?? R, n, mesh, m, cast);
            g.transform.localPosition = pos; g.transform.localRotation = rot; g.transform.localScale = scale;
            if (!cast) g.GetComponent<MeshRenderer>().receiveShadows = true;
            return g;
        }
        /// <summary>Upright cylinder with its base at pos.</summary>
        protected GameObject Cyl(string n, float r, float h, Vector3 basePos, Material m, bool cast = true, int seg = 20, Transform parent = null)
            => Mesh(n, HistKit.Cyl(seg), basePos, Quaternion.identity, new Vector3(r, h, r), m, cast, parent);

        /// <summary>A closed room: floor, ceiling and four walls facing inward (no shadow casting), with tiled textures.</summary>
        protected void Room(float x0, float x1, float z0, float z1, float h, Material floor, Vector2 floorTile, Material wall, float wallTile, Material ceil)
        {
            float w = x1 - x0, d = z1 - z0; var c = new Vector3((x0 + x1) * 0.5f, 0, (z0 + z1) * 0.5f);
            var fm = MeshKit.Plane(w, d, 1f); owned.Add(fm);
            var f = WorldKit.Obj(R, "Floor", fm, floor, false); f.transform.localPosition = c; f.GetComponent<MeshRenderer>().receiveShadows = true;
            floor.SetTextureScale("_BaseMap", floorTile);
            var cm = MeshKit.Plane(w, d, 1f); owned.Add(cm);
            var cg = WorldKit.Obj(R, "Ceiling", cm, ceil, false); cg.transform.localPosition = c + Vector3.up * h; cg.transform.localRotation = Quaternion.Euler(180, 0, 0);
            void W(string n, float len, Vector3 p, float yaw)
            {
                var q = MeshKit.Quad(len, h, len / wallTile, h / wallTile); owned.Add(q);
                var g = WorldKit.Obj(R, n, q, wall, false); g.GetComponent<MeshRenderer>().receiveShadows = true;
                g.transform.localPosition = p; g.transform.localRotation = Quaternion.Euler(0, yaw, 0);
            }
            W("WallBack", w, new Vector3(c.x, h / 2, z0), 0);
            W("WallFront", w, new Vector3(c.x, h / 2, z1), 180);
            W("WallLeft", d, new Vector3(x0, h / 2, c.z), 90);
            W("WallRight", d, new Vector3(x1, h / 2, c.z), -90);
        }
        /// <summary>A flat panel facing +Z (rotated by yaw) with a texture (signs, posters, banners).</summary>
        protected GameObject Panel(string n, float w, float h, Vector3 center, float yaw, Material m, bool cast = false)
        {
            var q = MeshKit.Quad(w, h); owned.Add(q);
            var g = WorldKit.Obj(R, n, q, m, cast); g.transform.localPosition = center; g.transform.localRotation = Quaternion.Euler(0, yaw, 0);
            g.GetComponent<MeshRenderer>().receiveShadows = true;
            return g;
        }
        protected TextMesh Words(string text, Vector3 pos, float yaw, float height, Color c)
        {
            var go = new GameObject("Sign"); go.transform.SetParent(R, false); go.transform.localPosition = pos; go.transform.localRotation = Quaternion.Euler(0, yaw, 0);
            return HistKit.Text3D(go.transform, text, Vector3.zero, height, c);
        }

        protected Light DirLight(string n, Vector3 toLight, Color c, float k, bool shadows)
        {
            var go = new GameObject(n); go.transform.SetParent(R, false);
            go.transform.rotation = Quaternion.LookRotation(-toLight.normalized);
            var l = go.AddComponent<Light>(); l.type = LightType.Directional; l.color = c; l.intensity = k;
            l.shadows = shadows ? LightShadows.Soft : LightShadows.None;
            if (shadows) { l.shadowStrength = 0.8f; l.shadowBias = 0.04f; l.shadowNormalBias = 0.6f; var ad = l.GetUniversalAdditionalLightData(); if (ad != null) ad.usePipelineSettings = false; }
            return l;
        }
        protected Light PointLight(string n, Vector3 p, Color c, float k, float range)
        {
            var go = new GameObject(n); go.transform.SetParent(R, false); go.transform.localPosition = p;
            var l = go.AddComponent<Light>(); l.type = LightType.Point; l.color = c; l.intensity = k; l.range = range; l.shadows = LightShadows.None;
            return l;
        }
        protected Light SpotLight(string n, Vector3 p, Vector3 target, Color c, float k, float range, float angle)
        {
            var go = new GameObject(n); go.transform.SetParent(R, false); go.transform.localPosition = p;
            go.transform.localRotation = Quaternion.LookRotation((target - p).normalized);
            var l = go.AddComponent<Light>(); l.type = LightType.Spot; l.color = c; l.intensity = k; l.range = range; l.spotAngle = angle; l.innerSpotAngle = angle * 0.55f; l.shadows = LightShadows.None;
            return l;
        }

        public override void Activate()
        {
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = ambSky; RenderSettings.ambientEquatorColor = ambEq; RenderSettings.ambientGroundColor = ambGround;
            RenderSettings.ambientIntensity = 1f;
            RenderSettings.reflectionIntensity = 0.5f;
            RenderSettings.fog = fog;
            if (fog) { RenderSettings.fogMode = FogMode.Linear; RenderSettings.fogColor = fogColor; RenderSettings.fogStartDistance = fogStart; RenderSettings.fogEndDistance = fogEnd; }
            if (useSky) { RenderSettings.skybox = WorldKit.SkyMaterial; WorldKit.SetSkyGlobals(sky); }
            else WorldKit.LightGlobalsFrom(this);
            DynamicGI.UpdateEnvironment();
        }

        public override void Tick(float t) { foreach (var a in tickers) a(t); }

        public override bool TryGetLandmark(string name, out Vector3 position, out float yawDeg)
        {
            var n = (name ?? "").Trim().ToLowerInvariant().Replace(' ', '_');
            if (spots.TryGetValue(n, out var s)) { position = s.p; yawDeg = s.yaw; return true; }
            position = new Vector3(0, 0, 0.3f); yawDeg = 0; return false;
        }
        // [extras] seats (hips position + facing), e.g. the tavern bar stools
        protected readonly Dictionary<string, (Vector3 p, float yaw)> seats = new Dictionary<string, (Vector3, float)>();
        protected void Seat(string n, Vector3 hips, float yaw) => seats[n] = (hips, yaw);
        public override bool TryGetSeat(string name, out Vector3 hipPosition, out float yawDeg)
        {
            var n = (name ?? "").Trim().ToLowerInvariant().Replace(' ', '_');
            if (seats.TryGetValue(n, out var s)) { hipPosition = s.p; yawDeg = s.yaw; return true; }
            hipPosition = new Vector3(0, 0.5f, 0); yawDeg = 0; return false;
        }
        public override IEnumerable<string> Names { get { foreach (var k in spots.Keys) if (k != "middle") yield return k; foreach (var k in seats.Keys) if (!spots.ContainsKey(k)) yield return k; } }
        public override Rect WalkArea => walk;
        public override void DefaultWide(out Vector3 cameraPos, out Vector3 lookAt) { cameraPos = wideCam; lookAt = wideLook; }

        protected virtual void OnDestroy() { foreach (var o in owned) if (o != null) Destroy(o); }
    }
}
