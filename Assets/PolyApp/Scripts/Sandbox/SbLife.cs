// [sandbox life] Things that MOVE in a sandbox world, from the blueprint key "life": a storm / overcast sky dome, rain in a
// straight-edged box, lightning (light + bolt + sky flash), birds, glowing motes, and props that sway or bob.
// Everything is a function of the SCRIPT TIME t (no particle systems, no Time.time): seeking, preview and export show
// exactly the same frame. Built by SandboxWorld.BuildModel under the model root; SandboxWorld.Tick calls Tick(t).
// life: { sky {low, high "#rrggbb", radius, speed}, rain {amount 0..3, rect [x0,z0,x1,z1], height, floor, wind [x,z], speed, color, alpha},
//         lightning {every s | times [s,...], power, sky, bolts true}, birds {count, at [x,z], r, height [lo,hi], speed, size, color},
//         motes {count, rect | at + r, y [lo,hi], color, size, rise, glow}, sway [{id, deg, period, axis x|y|z, bob}] }
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PolyApp
{
    public class SbLife : MonoBehaviour
    {
        Transform[] rainLayers; float[] rainSpeed; float rainH, rainBottom;
        Transform[] snowLayers; float[] snowSpeed; float snowH, snowBottom; Vector2 snowWind;
        // [footprints] prints pressed into the snow where a foot comes down; falling snow fills them in again
        class Print { public Transform t; public MeshRenderer r; public float born = -999f; public bool on; }
        class Walker { public PolyCharacter ch; public Transform[] foot = new Transform[2], toe = new Transform[2]; public Vector3[] last = new Vector3[2], lastPrint = new Vector3[2]; public bool[] down = new bool[2], has = new bool[2]; public float minH = 1f; public bool init; }
        Print[] prints; int printNext; float printLast = 16f, printSize = 1f, printLift = .02f, printT = float.NaN, walkersAt = -99f; float[][] printSkip;
        readonly List<Walker> walkers = new List<Walker>(); SbTerrain printTer; MaterialPropertyBlock printMpb;
        /// <summary>How many footprints were pressed since the world was built (for checks).</summary>
        public int PrintsStamped { get; private set; }
        /// <summary>How many footprints are on the snow right now.</summary>
        public int PrintsNow { get { int n = 0; if (prints != null) foreach (var p in prints) if (p.on) n++; return n; } }
        Material skyMat; float skySpeed;
        Light flash; float flEvery, flPower = 3f, flSky = 5f; float[] flTimes; int flSeed; GameObject[] bolts;
        class Bird { public Transform t, wl, wr; public Vector3 c; public float r, h, sp, ph, ecc, dir; }
        readonly List<Bird> birds = new List<Bird>();
        class Mote { public Transform t; public Vector3 p; public float ph, amp, rise, span, s; }
        readonly List<Mote> motes = new List<Mote>();
        class Mover { public Transform t; public Vector3 lastP, expP, axis = Vector3.forward; public Quaternion lastQ = Quaternion.identity, expQ; public float deg, period = 4, bob, ph; public bool has; }
        readonly List<Mover> movers = new List<Mover>();

        /// <summary>0..1: how bright the lightning is right now (SandboxWorld lights the sky and the air with it).</summary>
        public float FlashNow { get; private set; }
        public float FlashSky => flSky;
        /// <summary>Props this life layer moves every frame (sway / bob): never camera blockers.</summary>
        public IEnumerable<Transform> Moving { get { foreach (var m in movers) yield return m.t; } }
        public bool HasMoving => movers.Count > 0;

        // ---------------------------------------------------------------- helpers
        static Material Unlit(Color c, bool transparent, bool additive, bool twoSided, Texture tex = null)
        {
            var sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) return SbMats.Lit("cloth", c, 0, 1, 1, 0, c, twoSided);
            var m = new Material(sh) { name = "SbLife" };
            m.SetColor("_BaseColor", c);
            if (tex != null) m.SetTexture("_BaseMap", tex);
            if (twoSided) m.SetFloat("_Cull", 0);
            if (transparent)
            {
                m.SetFloat("_Surface", 1); m.SetFloat("_Blend", additive ? 2 : 0);
                m.SetOverrideTag("RenderType", "Transparent");
                m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); m.SetFloat("_DstBlend", additive ? (float)BlendMode.One : (float)BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One); m.SetFloat("_DstBlendAlpha", additive ? (float)BlendMode.One : (float)BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_ZWrite", 0);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.SetShaderPassEnabled("DepthOnly", false); m.SetShaderPassEnabled("ShadowCaster", false);
                m.renderQueue = 3100;
            }
            return m;
        }
        static void Quad(List<Vector3> v, List<int> t, Vector3 p, Vector3 q, Vector3 s)
        {
            int i = v.Count; v.Add(p - s); v.Add(p + s); v.Add(q + s); v.Add(q - s);
            t.Add(i); t.Add(i + 1); t.Add(i + 2); t.Add(i); t.Add(i + 2); t.Add(i + 3);
        }
        static Mesh MakeMesh(SbCtx cx, string name, List<Vector3> v, List<int> t, List<Vector2> uv = null, bool normals = false)
        {
            var m = new Mesh { name = name, indexFormat = v.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            m.SetVertices(v); if (uv != null) m.SetUVs(0, uv); m.SetTriangles(t, 0);
            if (normals) m.RecalculateNormals();
            m.RecalculateBounds(); cx.meshes.Add(m);
            return m;
        }
        static Transform Obj(string name, Mesh mesh, Material mat, Transform parent)
        {
            var go = new GameObject(name); go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = mat; r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off; r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return go.transform;
        }
        static Transform FindDeep(Transform t, string n) { if (t.name == n) return t; for (int i = 0; i < t.childCount; i++) { var f = FindDeep(t.GetChild(i), n); if (f != null) return f; } return null; }
        static float Rf(System.Random r) => (float)r.NextDouble();
        static float Rf(System.Random r, float a, float b) => a + (float)r.NextDouble() * (b - a);

        // ---------------------------------------------------------------- build
        public static void Build(SbCtx cx, Dictionary<string, object> d, float level)
        {
            if (d == null) return;
            var known = new HashSet<string> { "sky", "rain", "snow", "footprints", "fire", "lightning", "birds", "motes", "sway" };
            foreach (var kk in d.Keys) if (!known.Contains(kk)) cx.Warn("unknown life key \"" + kk + "\" (keys: " + string.Join(" ", known) + ")");
            var life = cx.root.AddComponent<SbLife>();
            var grp = new GameObject("LIFE").transform; grp.SetParent(cx.root.transform, false);
            var info = new Dictionary<string, object> { { "type", "life" } };
            try { if (d.O("sky") != null) { life.Sky(cx, grp, d.O("sky")); info["sky"] = true; } } catch (System.Exception e) { cx.Warn("life.sky failed: " + e.Message); Debug.LogException(e); }
            try { if (d.O("rain") != null) info["rain_streaks"] = (double)life.Rain(cx, grp, d.O("rain"), level); } catch (System.Exception e) { cx.Warn("life.rain failed: " + e.Message); Debug.LogException(e); }
            try { if (d.O("snow") != null) info["snow_flakes"] = (double)life.Snow(cx, grp, d.O("snow"), level); } catch (System.Exception e) { cx.Warn("life.snow failed: " + e.Message); Debug.LogException(e); }
            try { if (d.O("footprints") != null) { life.Footprints(cx, grp, d.O("footprints")); info["footprints"] = life.prints != null; } } catch (System.Exception e) { cx.Warn("life.footprints failed: " + e.Message); Debug.LogException(e); }
            try
            {
                int n = 0;
                if (d.O("fire") != null) n += life.Fire(cx, grp, d.O("fire"));
                var fl = d.L("fire"); if (fl != null) foreach (var o in fl) if (o is Dictionary<string, object> fd) n += life.Fire(cx, grp, fd);
                if (n > 0) info["fires"] = (double)n;
            }
            catch (System.Exception e) { cx.Warn("life.fire failed: " + e.Message); Debug.LogException(e); }
            try { if (d.O("lightning") != null) { life.Lightning(cx, grp, d.O("lightning"), level); info["lightning"] = true; } } catch (System.Exception e) { cx.Warn("life.lightning failed: " + e.Message); Debug.LogException(e); }
            try { if (d.O("birds") != null) info["birds"] = (double)life.Birds(cx, grp, d.O("birds"), level); } catch (System.Exception e) { cx.Warn("life.birds failed: " + e.Message); Debug.LogException(e); }
            try
            {
                int n = 0;
                if (d.O("motes") != null) n += life.Motes(cx, grp, d.O("motes"), level);
                var ml = d.L("motes"); if (ml != null) foreach (var o in ml) if (o is Dictionary<string, object> md) n += life.Motes(cx, grp, md, level);
                if (n > 0) info["motes"] = (double)n;
            }
            catch (System.Exception e) { cx.Warn("life.motes failed: " + e.Message); Debug.LogException(e); }
            try
            {
                var sl = d.L("sway"); int n = 0;
                if (sl != null)
                    foreach (var o in sl)
                    {
                        if (!(o is Dictionary<string, object> sd)) continue;
                        string id = sd.S("id", "");
                        var tr = FindDeep(cx.root.transform, "PROP_" + id.ToLowerInvariant());
                        if (tr == null) { cx.Warn("life.sway: nothing called \"" + id + "\""); continue; }
                        string ax = sd.S("axis", "z");
                        life.movers.Add(new Mover { t = tr, deg = sd.F("deg", 2f), period = Mathf.Max(.5f, sd.F("period", 4f)), bob = sd.F("bob", 0f), ph = n * 1.7f,
                            axis = ax == "x" ? Vector3.right : ax == "y" ? Vector3.up : Vector3.forward });
                        n++;
                    }
                if (n > 0) info["sway"] = (double)n;
            }
            catch (System.Exception e) { cx.Warn("life.sway failed: " + e.Message); Debug.LogException(e); }
            cx.built.Add(info);
        }

        // sky: a dome of slow dark cloud that hides the stars (storm) or greys the day (overcast)
        void Sky(SbCtx cx, Transform grp, Dictionary<string, object> d)
        {
            Color lo = SbMats.Hex(d.S("low", null), cx.night ? new Color(.012f, .016f, .022f) : new Color(.2f, .23f, .27f));
            Color hi = SbMats.Hex(d.S("high", null), cx.night ? new Color(.07f, .09f, .12f) : new Color(.45f, .49f, .54f));
            float R = Mathf.Clamp(d.F("radius", 300f), 80f, 2500f); skySpeed = d.F("speed", .004f);
            int W = 512, H = 256; var px = new Color[W * H]; var nz = new float[W * H]; float mn = float.MaxValue, mx = float.MinValue;
            for (int j = 0; j < H; j++)
                for (int i = 0; i < W; i++)
                {
                    float f = SbNoise.Fbm(i / (float)W * 8f, j / (float)H * 4f, 8, 4, cx.seed + 91, 5);
                    nz[j * W + i] = f; mn = Mathf.Min(mn, f); mx = Mathf.Max(mx, f);
                }
            for (int i = 0; i < px.Length; i++) { float f = Mathf.Pow(Mathf.Clamp01((nz[i] - mn) / Mathf.Max(1e-5f, mx - mn)), 1.6f); px[i] = Color.Lerp(lo, hi, f); px[i].a = 1; }
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, name = "SbLifeSky" };
            tex.SetPixels(px); tex.Apply(true, true);
            int lat = 24, lon = 48; var v = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
            for (int j = 0; j <= lat; j++)
                for (int i = 0; i <= lon; i++)
                {
                    float ph = (j / (float)lat - .5f) * Mathf.PI, th = i / (float)lon * Mathf.PI * 2;
                    v.Add(new Vector3(Mathf.Cos(ph) * Mathf.Cos(th), Mathf.Sin(ph), Mathf.Cos(ph) * Mathf.Sin(th)) * R);
                    uv.Add(new Vector2(i / (float)lon * 2f, j / (float)lat));
                }
            for (int j = 0; j < lat; j++)
                for (int i = 0; i < lon; i++)
                {
                    int a = j * (lon + 1) + i, b = a + 1, c = a + lon + 1, e = c + 1;
                    t.Add(a); t.Add(b); t.Add(c); t.Add(b); t.Add(e); t.Add(c);
                }
            skyMat = Unlit(Color.white, false, false, true, tex);
            Obj("LIFE_sky", MakeMesh(cx, "SbLifeSky", v, t, uv), skyMat, grp);
        }

        // rain: three sheets of streaks falling at different speeds inside a box with straight edges
        int Rain(SbCtx cx, Transform grp, Dictionary<string, object> d, float level)
        {
            float amount = Mathf.Clamp(d.F("amount", 1f), 0, 3); if (amount <= 0) return 0;
            var ter = cx.ter; var rc = JsonExt.Floats(d.Get("rect"));
            float x0 = ter.x0, z0 = ter.z0, x1 = ter.x0 + ter.sizeX, z1 = ter.z0 + ter.sizeZ;
            if (rc != null && rc.Length >= 4) { x0 = Mathf.Min(rc[0], rc[2]); x1 = Mathf.Max(rc[0], rc[2]); z0 = Mathf.Min(rc[1], rc[3]); z1 = Mathf.Max(rc[1], rc[3]); }
            rainH = Mathf.Clamp(d.F("height", 22f), 6, 60); rainBottom = d.F("floor", level - .5f);
            Vector2 wind = SbBuild.V2(d.Get("wind"), new Vector2(2.5f, 0)); float speed = Mathf.Max(4, d.F("speed", 15f));
            Vector3 dir = new Vector3(wind.x, -speed, wind.y).normalized;
            Color col = SbMats.Hex(d.S("color", null), new Color(.72f, .8f, .9f)); col.a = d.F("alpha", cx.night ? .2f : .32f);
            var mat = Unlit(col, true, false, true);
            int n = Mathf.Clamp(Mathf.RoundToInt((x1 - x0) * (z1 - z0) * amount * 1.1f), 300, 9000);
            var rnd = new System.Random(cx.seed * 31 + 7);
            Vector3 s1 = Vector3.Cross(dir, Vector3.forward).normalized, s2 = Vector3.Cross(dir, Vector3.right).normalized;
            rainLayers = new Transform[3]; rainSpeed = new float[3];
            for (int L = 0; L < 3; L++)
            {
                var v = new List<Vector3>(n * 16); var t = new List<int>(n * 24);
                for (int i = 0; i < n; i++)
                {
                    float x = Rf(rnd, x0, x1), z = Rf(rnd, z0, z1), y = Rf(rnd) * rainH, len = .35f + Rf(rnd) * .5f, w = .003f + Rf(rnd) * .004f;
                    for (int c = 0; c < 2; c++)
                    {
                        Vector3 p = new Vector3(x, y + c * rainH, z), q = p - dir * len;
                        Quad(v, t, p, q, s1 * w); Quad(v, t, p, q, s2 * w);
                    }
                }
                var m = MakeMesh(cx, "SbLifeRain" + L, v, t);
                m.bounds = new Bounds(new Vector3((x0 + x1) * .5f, rainH, (z0 + z1) * .5f), new Vector3(x1 - x0 + 8, rainH * 5, z1 - z0 + 8));
                rainLayers[L] = Obj("LIFE_rain" + L, m, mat, grp); rainSpeed[L] = speed * (.8f + .2f * L);
            }
            return n * 3;
        }

        // snow: three sheets of soft flakes drifting down with the wind. Each flake falls along one straight line; a flake whose
        // line would pass through a roof (exclude: [[x0, z0, x1, z1, top y], ...]) is left out, so it never snows indoors.
        static Texture2D flakeTex;
        static Texture2D FlakeTex()
        {
            if (flakeTex != null) return flakeTex;
            const int N = 32; var px = new Color32[N * N];
            for (int j = 0; j < N; j++)
                for (int i = 0; i < N; i++)
                {
                    float dx = (i + .5f) / N * 2 - 1, dy = (j + .5f) / N * 2 - 1, a = Mathf.Clamp01(1 - Mathf.Sqrt(dx * dx + dy * dy)); a = a * a * (3 - 2 * a);
                    px[j * N + i] = new Color32(255, 255, 255, (byte)(a * 255));
                }
            flakeTex = new Texture2D(N, N, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "SbFlake" };
            flakeTex.SetPixels32(px); flakeTex.Apply(true, true);
            return flakeTex;
        }
        static void Flake(List<Vector3> v, List<Vector2> uv, List<int> t, Vector3 p, Vector3 a, Vector3 b)
        {
            int i = v.Count; v.Add(p - a - b); v.Add(p + a - b); v.Add(p + a + b); v.Add(p - a + b);
            uv.Add(new Vector2(0, 0)); uv.Add(new Vector2(1, 0)); uv.Add(new Vector2(1, 1)); uv.Add(new Vector2(0, 1));
            t.Add(i); t.Add(i + 1); t.Add(i + 2); t.Add(i); t.Add(i + 2); t.Add(i + 3);
        }
        int Snow(SbCtx cx, Transform grp, Dictionary<string, object> d, float level)
        {
            float amount = Mathf.Clamp(d.F("amount", 1f), 0, 3); if (amount <= 0) return 0;
            var ter = cx.ter; var rc = JsonExt.Floats(d.Get("rect"));
            float x0 = ter.x0, z0 = ter.z0, x1 = ter.x0 + ter.sizeX, z1 = ter.z0 + ter.sizeZ;
            if (rc != null && rc.Length >= 4) { x0 = Mathf.Min(rc[0], rc[2]); x1 = Mathf.Max(rc[0], rc[2]); z0 = Mathf.Min(rc[1], rc[3]); z1 = Mathf.Max(rc[1], rc[3]); }
            snowH = Mathf.Clamp(d.F("height", 16f), 6, 60); snowBottom = d.F("floor", level - .5f);
            snowWind = SbBuild.V2(d.Get("wind"), new Vector2(.5f, .2f));
            float speed = Mathf.Clamp(d.F("speed", 1.3f), .3f, 6f), size = Mathf.Clamp(d.F("size", 1f), .3f, 4f);
            Color col = SbMats.Hex(d.S("color", null), cx.night ? new Color(.6f, .66f, .8f) : new Color(.96f, .97f, 1f)); col.a = d.F("alpha", .9f);
            var mat = Unlit(col, true, false, true, FlakeTex());
            var ex = new List<float[]>(); var el = d.L("exclude");
            if (el != null) foreach (var o in el) { var f = JsonExt.Floats(o); if (f != null && f.Length >= 4) ex.Add(f); }
            int n = Mathf.Clamp(Mathf.RoundToInt((x1 - x0) * (z1 - z0) * amount * 1.6f), 500, 15000), made = 0;
            var rnd = new System.Random(cx.seed * 37 + 11);
            snowLayers = new Transform[3]; snowSpeed = new float[3];
            for (int L = 0; L < 3; L++)
            {
                float vs = speed * (.75f + .25f * L), T = snowH / vs;
                var v = new List<Vector3>(n * 16); var uv = new List<Vector2>(n * 16); var t = new List<int>(n * 24);
                for (int i = 0; i < n; i++)
                {
                    float x = Rf(rnd, x0, x1), z = Rf(rnd, z0, z1), y = Rf(rnd) * snowH, s = (.011f + Rf(rnd) * Rf(rnd) * .026f) * size;
                    bool hit = false;
                    foreach (var b in ex)
                    {
                        float top = b.Length >= 5 ? b[4] : snowBottom + 7f, bx0 = Mathf.Min(b[0], b[2]) - .3f, bx1 = Mathf.Max(b[0], b[2]) + .3f, bz0 = Mathf.Min(b[1], b[3]) - .3f, bz1 = Mathf.Max(b[1], b[3]) + .3f;
                        for (int k = 0; k <= 8 && !hit; k++)
                        {
                            float Y = Mathf.Lerp(snowBottom, top, k / 8f), tt = (snowBottom + y - Y) / vs, px = x + snowWind.x * tt, pz = z + snowWind.y * tt;
                            hit = px > bx0 && px < bx1 && pz > bz0 && pz < bz1;
                        }
                        if (hit) break;
                    }
                    if (hit) continue;
                    made++;
                    for (int c = 0; c < 2; c++)
                    {
                        // the copy one box height up starts one fall time upwind: the wrap at the floor is seamless
                        var p = new Vector3(x - c * snowWind.x * T, y + c * snowH, z - c * snowWind.y * T);
                        Flake(v, uv, t, p, Vector3.right * s, Vector3.up * s); Flake(v, uv, t, p, Vector3.forward * s, Vector3.up * s);
                    }
                }
                var m = MakeMesh(cx, "SbLifeSnow" + L, v, t, uv);
                m.bounds = new Bounds(new Vector3((x0 + x1) * .5f, snowH, (z0 + z1) * .5f), new Vector3(x1 - x0 + 40, snowH * 5, z1 - z0 + 40));
                snowLayers[L] = Obj("LIFE_snow" + L, m, mat, grp); snowSpeed[L] = vs;
            }
            return made;
        }

        // fire: crossed sheets of procedural flame (PolyApp/Fire) standing at `at` [x, y, z] (world; y = the logs), w wide, h high.
        // The flame is a function of the script time (_PolySbTime, set in Tick).
        int Fire(SbCtx cx, Transform grp, Dictionary<string, object> d)
        {
            var sh = Shader.Find("PolyApp/Fire"); if (sh == null) { cx.Warn("life.fire: shader PolyApp/Fire not found"); return 0; }
            var at = JsonExt.Floats(d.Get("at")); if (at == null || at.Length < 3) { cx.Warn("life.fire needs \"at\": [x, y, z]"); return 0; }
            float w = d.F("w", .9f), h = d.F("h", .75f); int sheets = Mathf.Clamp(d.I("sheets", 4), 2, 8);
            var mat = new Material(sh) { name = "SbLifeFire" }; mat.SetFloat("_Power", d.F("power", 3.5f)); mat.SetFloat("_Speed", d.F("speed", 1.3f)); mat.renderQueue = 3110;
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var col = new List<Color>(); var t = new List<int>();
            for (int s = 0; s < sheets; s++)
            {
                float a = s * Mathf.PI / sheets + .3f, hh = h * (.8f + .2f * Mathf.Abs(Mathf.Sin(s * 1.9f + 1f)));
                Vector3 dir = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * (w * .5f), off = new Vector3(Mathf.Sin(s * 2.4f), 0, Mathf.Cos(s * 1.7f)) * (w * .08f);
                int i = v.Count; var c = new Color((s + .5f) / sheets, 0, 0, 1);
                v.Add(off - dir); v.Add(off + dir); v.Add(off + dir + Vector3.up * hh); v.Add(off - dir + Vector3.up * hh);
                uv.Add(new Vector2(0, 0)); uv.Add(new Vector2(1, 0)); uv.Add(new Vector2(1, 1)); uv.Add(new Vector2(0, 1));
                col.Add(c); col.Add(c); col.Add(c); col.Add(c);
                t.Add(i); t.Add(i + 1); t.Add(i + 2); t.Add(i); t.Add(i + 2); t.Add(i + 3);
            }
            var m = new Mesh { name = "SbLifeFire" }; m.SetVertices(v); m.SetUVs(0, uv); m.SetColors(col); m.SetTriangles(t, 0); m.RecalculateBounds(); cx.meshes.Add(m);
            Obj("LIFE_fire", m, mat, grp).position = new Vector3(at[0], at[1], at[2]);
            return 1;
        }

        // footprints: a pool of print decals (PolyApp/SnowPrint). PrintTick watches every visible character's feet.
        static Texture2D printTex;
        static Texture2D PrintTex()
        {
            if (printTex != null) return printTex;
            const int W = 64, H = 128; var px = new Color32[W * H];
            for (int j = 0; j < H; j++)
                for (int i = 0; i < W; i++)
                {
                    float u = (i + .5f) / W * 2 - 1, v = (j + .5f) / H * 2 - 1;   // v + = toe
                    float d1 = Mathf.Sqrt(u * u / (.74f * .74f) + (v - .34f) * (v - .34f) / (.56f * .56f));   // ball of the foot
                    float d2 = Mathf.Sqrt(u * u / (.56f * .56f) + (v + .52f) * (v + .52f) / (.38f * .38f));   // heel
                    float d3 = Mathf.Max(Mathf.Abs(u) / .5f, Mathf.Abs(v + .1f) / .5f);                          // the arch between them
                    float dd = Mathf.Min(d1, Mathf.Min(d2, d3));
                    float a = 1 - SbNoise.SS(.8f, 1.02f, dd);
                    float wall = SbNoise.SS(.45f, .95f, dd);   // the wall of the hole is darker than its trodden floor
                    float shade = Mathf.Lerp(.95f, .5f, wall) * (.93f + .07f * Mathf.Sin(v * 9f));
                    byte s8 = (byte)Mathf.Clamp(shade * 255, 0, 255);
                    px[j * W + i] = new Color32(s8, s8, s8, (byte)(a * 255));
                }
            printTex = new Texture2D(W, H, TextureFormat.RGBA32, true, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "SbPrint" };
            printTex.SetPixels32(px); printTex.Apply(true, true);
            return printTex;
        }
        void Footprints(SbCtx cx, Transform grp, Dictionary<string, object> d)
        {
            if (!d.B("on", true)) return;
            var sh = Shader.Find("PolyApp/SnowPrint"); if (sh == null) { cx.Warn("life.footprints: shader PolyApp/SnowPrint not found"); return; }
            printTer = cx.ter; printLast = Mathf.Clamp(d.F("last", 16f), 2f, 600f); printSize = Mathf.Clamp(d.F("size", 1f), .4f, 3f); printLift = d.F("lift", .02f);
            int max = Mathf.Clamp(d.I("max", 160), 16, 600);
            var skip = new List<float[]>(); var sl = d.L("skip");
            if (sl != null) foreach (var o in sl) { var f = JsonExt.Floats(o); if (f != null && f.Length >= 4) skip.Add(f); }
            printSkip = skip.ToArray();
            var mat = new Material(sh) { name = "SbLifePrint" }; mat.SetTexture("_MainTex", PrintTex()); mat.SetColor("_Color", SbMats.Hex(d.S("color", null), new Color(.3f, .37f, .52f)));   // snow is far brighter than white on screen: a pale tint barely shows
            var v = new List<Vector3> { new Vector3(-.5f, 0, -.5f), new Vector3(.5f, 0, -.5f), new Vector3(.5f, 0, .5f), new Vector3(-.5f, 0, .5f) };
            var uv = new List<Vector2> { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
            var mesh = MakeMesh(cx, "SbLifePrint", v, new List<int> { 0, 2, 1, 0, 3, 2 }, uv);
            printMpb = new MaterialPropertyBlock(); var pool = new Print[max];
            for (int i = 0; i < max; i++) { var tr = Obj("LIFE_print", mesh, mat, grp); var r = tr.GetComponent<MeshRenderer>(); r.enabled = false; pool[i] = new Print { t = tr, r = r }; }
            prints = pool;
        }
        void Stamp(Walker w, int f, Vector3 p, float t)
        {
            Vector3 fwd = w.ch.transform.forward; float len = .26f; var toe = w.toe[f];
            if (toe != null) { Vector3 dd = toe.position - p; dd.y = 0; if (dd.sqrMagnitude > 1e-4f) { len = Mathf.Clamp(dd.magnitude * 2.1f, .2f, .34f); fwd = dd.normalized; } }
            fwd.y = 0; if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.forward; fwd.Normalize();
            Vector3 c = p + fwd * (len * .28f);
            foreach (var s in printSkip) if (c.x > Mathf.Min(s[0], s[2]) && c.x < Mathf.Max(s[0], s[2]) && c.z > Mathf.Min(s[1], s[3]) && c.z < Mathf.Max(s[1], s[3])) return;
            if (w.has[f] && new Vector2(c.x - w.lastPrint[f].x, c.z - w.lastPrint[f].z).sqrMagnitude < .2f * .2f) return;
            const float e = .15f; float g = printTer.Height(c.x, c.z);
            Vector3 n = new Vector3(printTer.Height(c.x - e, c.z) - printTer.Height(c.x + e, c.z), 2 * e, printTer.Height(c.x, c.z - e) - printTer.Height(c.x, c.z + e)).normalized;
            Vector3 fw = Vector3.ProjectOnPlane(fwd, n); if (fw.sqrMagnitude < 1e-6f) fw = fwd; fw.Normalize();
            var pr = prints[printNext]; printNext = (printNext + 1) % prints.Length;
            pr.t.SetPositionAndRotation(new Vector3(c.x, g + printLift, c.z), Quaternion.LookRotation(fw, n));
            pr.t.localScale = new Vector3(len * .44f * printSize, 1, len * printSize);
            pr.born = t; pr.on = true; pr.r.enabled = true;
            w.has[f] = true; w.lastPrint[f] = c; PrintsStamped++;
            if (PrintsStamped == 1 || PrintsStamped % 20 == 0) Debug.Log($"[PolyApp] [sandbox] footprints: {PrintsStamped} pressed, {PrintsNow} on the snow (t {t:0.0})");
        }
        void PrintTick(float t)
        {
            if (prints == null) return;
            float dt = float.IsNaN(printT) ? 0 : t - printT; printT = t;
            bool step = dt > 0 && dt < .25f;
            if (!step && dt != 0) foreach (var w in walkers) w.init = false;   // a seek: nobody has "just stepped"
            if (Time.realtimeSinceStartup - walkersAt > 1f || Time.realtimeSinceStartup < walkersAt)
            {
                walkersAt = Time.realtimeSinceStartup;
                var old = new List<Walker>(walkers); walkers.Clear();
                foreach (var c in UnityEngine.Object.FindObjectsByType<PolyCharacter>())
                {
                    if (c == null) continue;
                    var w = old.Find(o => o.ch == c);
                    if (w == null || w.foot[0] == null || w.foot[1] == null)
                    {
                        w = new Walker { ch = c };
                        w.foot[0] = c.Bone("LeftFoot"); w.foot[1] = c.Bone("RightFoot"); w.toe[0] = c.Bone("LeftToes"); w.toe[1] = c.Bone("RightToes");
                    }
                    if (w.foot[0] != null && w.foot[1] != null) walkers.Add(w);
                }
            }
            if (step)
                foreach (var w in walkers)
                {
                    if (w.ch == null || w.foot[0] == null || w.foot[1] == null || !w.ch.Visible || !w.ch.gameObject.activeInHierarchy) { w.init = false; continue; }
                    w.minH += dt * .01f;
                    for (int f = 0; f < 2; f++)
                    {
                        Vector3 p = w.foot[f].position; float hh = p.y - printTer.Height(p.x, p.z);
                        if (!w.init) { w.last[f] = p; w.down[f] = true; continue; }
                        float sp = new Vector2(p.x - w.last[f].x, p.z - w.last[f].z).magnitude / dt; w.last[f] = p;
                        if (hh > .3f || hh < -.25f) { w.down[f] = true; continue; }   // on a floor above the snow (porch, cabin)
                        w.minH = Mathf.Min(w.minH, hh);
                        bool planted = sp < .45f && hh < w.minH + .05f, lifted = sp > .9f || hh > w.minH + .08f;
                        if (!w.down[f] && planted) { w.down[f] = true; Stamp(w, f, p, t); }
                        else if (w.down[f] && lifted) w.down[f] = false;
                    }
                    w.init = true;
                }
            float hold = printLast * .35f;
            foreach (var p in prints)
            {
                if (!p.on) continue;
                float age = t - p.born;
                if (age < 0 || age > printLast || p.r == null) { p.on = false; if (p.r != null) p.r.enabled = false; continue; }
                float k = age < hold ? 1f : 1f - (age - hold) / (printLast - hold); k = k * k * (3 - 2 * k);
                printMpb.SetFloat("_Fade", k * Mathf.Clamp01(.3f + age / .12f));
                p.r.SetPropertyBlock(printMpb);
            }
        }

        // lightning: a cold light from a new side each time, a bolt on the horizon, the cloud dome lit from inside
        void Lightning(SbCtx cx, Transform grp, Dictionary<string, object> d, float level)
        {
            flEvery = d.F("every", 0f); flPower = d.F("power", 3f); flSky = d.F("sky", 5f); flSeed = cx.seed + 5; flTimes = JsonExt.Floats(d.Get("times"));
            if (flTimes == null && flEvery <= 0) flEvery = 7f;
            var go = new GameObject("LIFE_flash"); go.transform.SetParent(grp, false);
            flash = go.AddComponent<Light>(); flash.type = LightType.Directional; flash.color = new Color(.74f, .82f, 1f); flash.intensity = 0; flash.shadows = LightShadows.None; flash.enabled = false;
            if (!d.B("bolts", true)) return;
            var mat = Unlit(new Color(2.4f, 2.6f, 3.4f, 1f), true, true, true);
            var rnd = new System.Random(cx.seed * 13 + 3); bolts = new GameObject[6];
            for (int b = 0; b < bolts.Length; b++)
            {
                var v = new List<Vector3>(); var t = new List<int>();
                Vector3 p = new Vector3(0, 150 + Rf(rnd) * 40, 0); float w = .55f;
                while (p.y > level)
                {
                    Vector3 q = p + new Vector3(Rf(rnd, -7, 7), -Rf(rnd, 6, 15), Rf(rnd, -3, 3));
                    Quad(v, t, p, q, Vector3.right * w); Quad(v, t, p, q, Vector3.forward * w);
                    if (Rf(rnd) < .32f)
                    {
                        Vector3 bp = q; float sx = Rf(rnd) < .5f ? -1 : 1;
                        for (int k = 0; k < 3; k++) { Vector3 bq = bp + new Vector3(sx * Rf(rnd, 4, 10), -Rf(rnd, 4, 9), Rf(rnd, -3, 3)); Quad(v, t, bp, bq, Vector3.right * w * .4f); Quad(v, t, bp, bq, Vector3.forward * w * .4f); bp = bq; }
                    }
                    p = q;
                }
                float az = (b + Rf(rnd) * .7f) / bolts.Length * Mathf.PI * 2, dist = Rf(rnd, 130, 260);
                var tr = Obj("LIFE_bolt" + b, MakeMesh(cx, "SbLifeBolt" + b, v, t), mat, grp);
                tr.localPosition = new Vector3(Mathf.Sin(az) * dist, 0, Mathf.Cos(az) * dist); tr.localRotation = Quaternion.Euler(0, az * Mathf.Rad2Deg, 0);
                tr.gameObject.SetActive(false); bolts[b] = tr.gameObject;
            }
        }
        static float Env(float dt) => dt < 0 ? 0 : dt < .05f ? 1f : dt < .11f ? .15f : dt < .17f ? .9f : .9f * Mathf.Exp(-(dt - .17f) * 9f);

        // birds: gulls circling on their own slow ovals, flapping and gliding
        int Birds(SbCtx cx, Transform grp, Dictionary<string, object> d, float level)
        {
            int n = Mathf.Clamp(d.I("count", 6), 0, 60); if (n == 0) return 0;
            Vector2 at = SbBuild.V2(d.Get("at"), Vector2.zero); float r = d.F("r", 30f), size = d.F("size", 1f), speed = d.F("speed", 7f);
            var hh = JsonExt.Floats(d.Get("height")); float h0 = hh != null && hh.Length >= 2 ? hh[0] : 9f, h1 = hh != null && hh.Length >= 2 ? hh[1] : 22f;
            Color col = SbMats.Hex(d.S("color", null), new Color(.9f, .9f, .88f));
            var mat = SbMats.Lit("cloth", col, 0, 1, 1, 0, default, true);
            var bv = new List<Vector3> { new Vector3(0, 0, .28f), new Vector3(0, 0, -.3f), new Vector3(.06f, 0, .03f), new Vector3(0, .05f, .03f), new Vector3(-.06f, 0, .03f), new Vector3(0, -.05f, .03f) };
            var bt = new List<int>(); for (int i = 0; i < 4; i++) { int a = 2 + i, b = 2 + (i + 1) % 4; bt.Add(0); bt.Add(a); bt.Add(b); bt.Add(1); bt.Add(b); bt.Add(a); }
            var body = MakeMesh(cx, "SbLifeBird", bv, bt, null, true);
            var wv = new List<Vector3> { new Vector3(0, 0, .1f), new Vector3(.5f, 0, .02f), new Vector3(.56f, 0, -.12f), new Vector3(0, 0, -.1f) };
            var wing = MakeMesh(cx, "SbLifeWing", wv, new List<int> { 0, 1, 2, 0, 2, 3 }, null, true);
            var rnd = new System.Random(cx.seed * 7 + 11); float ground = Mathf.Max(level, cx.ter.Height(at.x, at.y));
            for (int i = 0; i < n; i++)
            {
                var t = Obj("LIFE_bird" + i, body, mat, grp); t.localScale = Vector3.one * size * Rf(rnd, .85f, 1.2f);
                var wl = Obj("wl", wing, mat, t); var wr = Obj("wr", wing, mat, t); wr.localScale = new Vector3(-1, 1, 1);
                birds.Add(new Bird { t = t, wl = wl, wr = wr, c = new Vector3(at.x + Rf(rnd, -r, r) * .5f, ground, at.y + Rf(rnd, -r, r) * .5f), r = r * Rf(rnd, .35f, 1f),
                    h = Rf(rnd, h0, h1), sp = speed * Rf(rnd, .8f, 1.25f), ph = Rf(rnd) * 40f, ecc = Rf(rnd, .55f, 1f), dir = Rf(rnd) < .5f ? -1 : 1 });
            }
            return n;
        }

        // motes: small glowing points that rise and drift (reef glow, embers, dust in a sunbeam, fireflies)
        int Motes(SbCtx cx, Transform grp, Dictionary<string, object> d, float level)
        {
            int n = Mathf.Clamp(d.I("count", 40), 0, 400); if (n == 0) return 0;
            var rc = JsonExt.Floats(d.Get("rect")); Vector2 at = SbBuild.V2(d.Get("at"), Vector2.zero); float r = d.F("r", 6f);
            var yy = JsonExt.Floats(d.Get("y")); float y0 = yy != null && yy.Length >= 2 ? yy[0] : level - 1f, y1 = yy != null && yy.Length >= 2 ? yy[1] : level + 1.5f;
            Color col = SbMats.Hex(d.S("color", null), new Color(.55f, .85f, 1f)) * d.F("glow", 3f); col.a = 1;
            float size = d.F("size", .035f), rise = d.F("rise", .12f);
            var mat = Unlit(col, true, true, true);
            var v = new List<Vector3> { Vector3.up, Vector3.down, Vector3.right, Vector3.forward, Vector3.left, Vector3.back };
            var t = new List<int>(); for (int i = 0; i < 4; i++) { int a = 2 + i, b = 2 + (i + 1) % 4; t.Add(0); t.Add(a); t.Add(b); t.Add(1); t.Add(b); t.Add(a); }
            var mesh = MakeMesh(cx, "SbLifeMote", v, t);
            var rnd = new System.Random(cx.seed * 17 + motes.Count + 3);
            for (int i = 0; i < n; i++)
            {
                Vector3 p;
                if (rc != null && rc.Length >= 4) p = new Vector3(Rf(rnd, rc[0], rc[2]), y0, Rf(rnd, rc[1], rc[3]));
                else { float a = Rf(rnd) * Mathf.PI * 2, q = Mathf.Sqrt(Rf(rnd)) * r; p = new Vector3(at.x + Mathf.Cos(a) * q, y0, at.y + Mathf.Sin(a) * q); }
                var tr = Obj("LIFE_mote", mesh, mat, grp);
                motes.Add(new Mote { t = tr, p = p, ph = Rf(rnd) * 100f, amp = Rf(rnd, .1f, .45f), rise = rise * Rf(rnd, .6f, 1.5f), span = Mathf.Max(.2f, y1 - y0), s = size * Rf(rnd, .6f, 1.5f) });
            }
            return n;
        }

        // ---------------------------------------------------------------- every frame, from the script time
        public void Tick(float t)
        {
            Shader.SetGlobalFloat("_PolySbTime", t);   // fires burn by the script time
            if (rainLayers != null)
                for (int L = 0; L < rainLayers.Length; L++)
                    if (rainLayers[L] != null) rainLayers[L].localPosition = new Vector3(0, rainBottom - Mathf.Repeat(t * rainSpeed[L] + L * 3.7f, rainH), 0);
            if (snowLayers != null)
                for (int L = 0; L < snowLayers.Length; L++)
                    if (snowLayers[L] != null)
                    {
                        float fall = Mathf.Repeat(t * snowSpeed[L] + L * 3.7f, snowH), s = fall / snowSpeed[L];
                        snowLayers[L].localPosition = new Vector3(snowWind.x * s + Mathf.Sin(t * .6f + L * 2.1f) * .16f, snowBottom - fall, snowWind.y * s + Mathf.Cos(t * .47f + L * 1.3f) * .16f);
                    }
            PrintTick(t);

            float e = 0, edt = 0; int idx = -1; FlashNow = 0;
            if (flash != null)
            {
                if (flTimes != null) { for (int i = 0; i < flTimes.Length; i++) { float dt = t - flTimes[i]; if (dt >= 0 && dt < 1.2f) { float v = Env(dt); if (v > e) { e = v; idx = i; edt = dt; } } } }
                else if (flEvery > 0)
                {
                    int k = Mathf.FloorToInt(t / flEvery);
                    for (int j = k - 1; j <= k; j++)
                    {
                        if (j < 0) continue;
                        float dt = t - (j + .15f + .7f * SbNoise.H(j, 17, flSeed)) * flEvery;
                        if (dt >= 0 && dt < 1.2f) { float v = Env(dt); if (v > e) { e = v; idx = j; edt = dt; } }
                    }
                }
                flash.enabled = e > .01f; flash.intensity = flPower * e; FlashNow = e;
                if (idx >= 0) flash.transform.rotation = Quaternion.Euler(50, SbNoise.H(idx, 3, flSeed) * 360f, 0);
                if (bolts != null) { int on = idx >= 0 && edt < .2f && e > .12f ? idx % bolts.Length : -1; for (int b = 0; b < bolts.Length; b++) if (bolts[b] != null && bolts[b].activeSelf != (b == on)) bolts[b].SetActive(b == on); }
            }
            if (skyMat != null)
            {
                skyMat.SetTextureOffset("_BaseMap", new Vector2(t * skySpeed, 0));
                skyMat.SetColor("_BaseColor", new Color(1 + e * flSky * .8f, 1 + e * flSky * .9f, 1 + e * flSky));
            }

            foreach (var b in birds)
            {
                if (b.t == null) continue;
                float a = b.dir * (t * b.sp / Mathf.Max(3f, b.r)) + b.ph, a2 = a + b.dir * .02f;
                Vector3 p = b.c + new Vector3(Mathf.Cos(a) * b.r * b.ecc, b.h + Mathf.Sin(a * 2f + b.ph) * 1.3f, Mathf.Sin(a) * b.r);
                Vector3 p2 = b.c + new Vector3(Mathf.Cos(a2) * b.r * b.ecc, b.h + Mathf.Sin(a2 * 2f + b.ph) * 1.3f, Mathf.Sin(a2) * b.r);
                b.t.position = p; b.t.rotation = Quaternion.LookRotation((p2 - p).normalized, Vector3.up) * Quaternion.Euler(0, 0, -b.dir * 14f);
                float glide = Mathf.Clamp01(Mathf.Sin(t * .45f + b.ph) * 1.5f + .6f), w = Mathf.Sin(t * 16f + b.ph) * 34f * glide + 8f;
                b.wl.localRotation = Quaternion.Euler(0, 0, w); b.wr.localRotation = Quaternion.Euler(0, 0, -w);
            }
            foreach (var m in motes)
            {
                if (m.t == null) continue;
                float f = Mathf.Repeat(t * m.rise / m.span + m.ph, 1f), fade = Mathf.Clamp01(Mathf.Min(f, 1 - f) * 6f), tw = .75f + .25f * Mathf.Sin(t * 3f + m.ph * 7f);
                m.t.position = m.p + new Vector3(Mathf.Sin(t * .6f + m.ph) * m.amp, f * m.span, Mathf.Cos(t * .47f + m.ph * 1.3f) * m.amp);
                m.t.localScale = Vector3.one * (m.s * fade * tw);
            }
            foreach (var m in movers)
            {
                if (m.t == null) continue;
                float w = 2 * Mathf.PI / m.period, a = Mathf.Sin(t * w + m.ph), b = Mathf.Sin(t * w / 1.37f + m.ph * 2f);
                var q = Quaternion.AngleAxis(m.deg * (a * .8f + b * .2f), m.axis); var p = Vector3.up * (m.bob * b);
                // someone else (a prop move, the rocking sea) set it again since our last write -> it is back at its own pose
                bool ours = m.has && (m.t.position - m.expP).sqrMagnitude < 1e-8f && Quaternion.Angle(m.t.rotation, m.expQ) < .01f;
                Vector3 bp = ours ? m.t.position - m.lastP : m.t.position; Quaternion bq = ours ? m.t.rotation * Quaternion.Inverse(m.lastQ) : m.t.rotation;
                m.t.SetPositionAndRotation(bp + p, bq * q);
                m.lastP = p; m.lastQ = q; m.expP = m.t.position; m.expQ = m.t.rotation; m.has = true;
            }
        }
    }
}
