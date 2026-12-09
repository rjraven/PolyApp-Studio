// [props] Script props usable in every scene: moon, earth, sun, mars, asteroid, debris_ring, moon_fragments, arrow, label_card
// (+ the tidal bulge on an Earth). Built from the script's top-level "props" list and timeline {"do": "prop"} events; animated by
// move / scale / orbit / show / hide / explode / bulge. Everything is a pure function of t (tracks resolved at build time).
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PolyApp
{
    public partial class PropSet
    {
        // ---------------------------------------------------------------- types
        public class Seg
        {
            public float t0, t1; public bool orbit;
            public Vector3 from, to; public string ease;
            public Vector3 c; public float r, a0, sweep, tilt, yOff; public bool tilted;
            public Vector3 Eval(float t)
            {
                float u = t1 > t0 ? Mathf.Clamp01((t - t0) / (t1 - t0)) : 1;
                if (!orbit)
                {
                    float k = ease == "linear" ? u : ease == "in" ? u * u * u : ease == "out" ? 1 - Mathf.Pow(1 - u, 3) : u * u * (3 - 2 * u);
                    return Vector3.LerpUnclamped(from, to, k);
                }
                float a = a0 + sweep * u;
                if (!tilted) return new Vector3(c.x + Mathf.Cos(a) * r, c.y + yOff, c.z + Mathf.Sin(a) * r);
                return new Vector3(c.x + Mathf.Cos(a) * r, c.y + Mathf.Sin(a) * r * Mathf.Sin(tilt), c.z + Mathf.Sin(a) * r * Mathf.Cos(tilt));
            }
        }
        public struct FKey { public float t, dur, from, to; }
        public struct VKey { public float t; public bool v, pop; }

        public class Explosion
        {
            public float T, dur; public Vector3 P0, C, n; public float R, Rr, thetaM; public Quaternion q; public bool ring;
            public Vector3[] dir; public float[] speed, size, spread, rj, yj; public Vector3[] spin;
            public Prop fragments, dust, fire;
        }

        public class Prop
        {
            public string id, type; public Dictionary<string, object> def;
            public HashSet<int> scenes;            // null = every scene
            public GameObject go; public Transform tf; public Material mat;
            public float size = 1, scale0 = 1; public float created = float.NegativeInfinity;
            public Vector3 at0; public string follow; public Vector3 followOff;
            public readonly List<Seg> track = new List<Seg>();
            public readonly List<FKey> scales = new List<FKey>();
            public readonly List<VKey> vis = new List<VKey>();
            public bool vis0 = true, popIn;
            public Color tint = Color.white;
            public float spinRate, spin0, tiltZ;
            // earth extras
            public Transform glow, bulge; public Material bulgeMat; public readonly List<FKey> bulges = new List<FKey>(); public string bulgeToward = "moon";
            // arrow
            public object arrowTo; public float length = 1.5f;
            // label
            public TextMesh text; public Transform card;
            // explode-driven
            public Explosion boom; public int fragIndex = -1; public Transform[] parts;
            public bool active = true;
            public HistData hist;                  // [history] screens, machines, media, coins, crowd (HistProps.cs)
            public float Radius => hist != null ? hist.radius * size : size * 0.5f;
        }

        readonly Transform root;
        public readonly Dictionary<string, Prop> props = new Dictionary<string, Prop>();
        readonly List<Prop> list = new List<Prop>();
        readonly List<Explosion> booms = new List<Explosion>();
        readonly SceneStage stage;
        public readonly List<string> warnings = new List<string>();

        public PropSet(SceneStage st, Transform parent)
        {
            stage = st;
            root = new GameObject("Props").transform;
            root.SetParent(parent, false);
        }

        public void Destroy()
        {
            if (root != null) Object.Destroy(root.gameObject);
            foreach (var p in list) if (p.mat != null) Object.Destroy(p.mat);
        }

        // ---------------------------------------------------------------- build
        static readonly HashSet<string> Types = new HashSet<string> { "moon", "earth", "sun", "mars", "asteroid", "debris_ring", "moon_fragments", "arrow", "label_card" };
        static string TypeOf(Dictionary<string, object> d)
        {
            var t = (d.S("type", "moon") ?? "moon").Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');
            switch (t)
            {
                case "planet": { var k = (d.S("kind", d.S("planet", "moon")) ?? "moon").ToLowerInvariant(); return Types.Contains(k) ? k : "moon"; }
                case "rock": case "meteor": case "meteorite": return "asteroid";
                case "ring": case "debris": case "rings": return "debris_ring";
                case "fragments": case "moon_pieces": case "pieces": return "moon_fragments";
                case "label": case "card": case "text": case "sign": return "label_card";
                case "globe": return "earth";
                case "star": return "sun";
            }
            var h = HistType(t); if (h != null) return h;
            return Types.Contains(t) ? t : null;
        }

        public Prop Create(Dictionary<string, object> d, float T, int sceneAtT)
        {
            string type = TypeOf(d);
            string id = (d.S("id", null) ?? (type + (list.Count + 1))).Trim().ToLowerInvariant();
            if (type == null) { warnings.Add($"prop '{id}': unknown type '{d.S("type")}' (moon, earth, sun, mars, asteroid, debris_ring, moon_fragments, arrow, label_card, {string.Join(", ", HistTypes)})"); return null; }
            if (props.ContainsKey(id)) { warnings.Add($"prop '{id}' exists already"); return null; }
            var p = new Prop { id = id, type = type, def = d, created = T };
            p.scenes = stage.SceneSet(d.Get("scene"), sceneAtT);
            p.size = d.F("size", DefaultSize(type));
            p.scale0 = d.F("scale", 1f);
            p.vis0 = !d.B("hidden", false);
            p.popIn = !float.IsNegativeInfinity(T) && d.B("pop", true);
            p.tint = ParseColor(d.Get("color") ?? d.Get("tint"), DefaultTint(type));
            p.spinRate = d.F("spin", type == "earth" ? 3f : 0f);
            p.spin0 = d.F("lon", -20f);
            ResolveAt(p, d.Get("at"), T, sceneAtT);
            p.go = new GameObject("Prop_" + id); p.tf = p.go.transform; p.tf.SetParent(root, false);
            BuildVisual(p);
            p.go.SetActive(false); p.active = false; // Apply shows it when it is in the scene on screen
            props[id] = p; list.Add(p);
            return p;
        }

        static float DefaultSize(string type)
        {
            if (IsHist(type)) return 1;
            switch (type) { case "earth": return 10; case "sun": return 12; case "asteroid": return 2; case "debris_ring": return 20; case "moon_fragments": return 4; case "arrow": return 1; case "label_card": return 0.32f; case "mars": return 5; default: return 4; }
        }
        static Color DefaultTint(string type)
        {
            switch (type) { case "sun": return new Color(1f, 0.9f, 0.72f); case "mars": return new Color(1.25f, 0.62f, 0.38f); case "asteroid": return new Color(0.78f, 0.72f, 0.66f); case "arrow": return new Color(1f, 0.82f, 0.25f); case "label_card": return new Color(0.06f, 0.08f, 0.12f, 0.82f); default: return Color.white; }
        }

        void ResolveAt(Prop p, object at, float T, int k)
        {
            var v = JsonExt.Vec(at);
            if (v.HasValue) { p.at0 = v.Value; return; }
            if (at is string s)
            {
                var key = s.Trim().ToLowerInvariant();
                if (props.TryGetValue(key, out var other))
                {
                    if (p.type == "label_card" || p.type == "arrow")
                    {
                        p.follow = key;
                        var off = JsonExt.Vec(p.def.Get("offset"));
                        p.followOff = off ?? new Vector3(0, other.Radius * 1.25f + 0.3f, 0);
                        p.at0 = PosAt(other, Mathf.Max(T, 0)) + p.followOff;
                        return;
                    }
                    p.at0 = PosAt(other, Mathf.Max(T, 0)) + (JsonExt.Vec(p.def.Get("offset")) ?? Vector3.zero);
                    return;
                }
                if (IsHist(p.type) && stage.Surface(key, k, out var top)) { p.at0 = top; return; }   // [history] "at": "table" = on the slab
                if (stage.Landmark(key, k, out var lp)) { p.at0 = IsHist(p.type) ? lp : lp + Vector3.up * Mathf.Max(p.Radius, 0.2f); return; }
                warnings.Add($"prop '{p.id}': place '{s}' not found");
            }
            p.at0 = new Vector3(0, 1.2f, -1.5f);
        }

        Material PlanetMat(string kind, Color tint)
        {
            var m = new Material(WorldKit.Find("PolyApp/Planet"));
            if (kind == "earth")
            {
                m.SetFloat("_Kind", 1);
                m.SetTexture("_MainTex", WorldKit.WorldTex("earth_day.jpg", false));
                m.SetTexture("_AuxTex", WorldKit.WorldTex("earth_aux.png", true));
            }
            else if (kind == "sun") m.SetFloat("_Kind", 2);
            else
            {
                m.SetFloat("_Kind", 0);
                m.SetTexture("_MainTex", WorldKit.WorldTex("moon_albedo.jpg", false));
                m.SetTexture("_NormTex", WorldKit.WorldTex("moon_normal.png", true));
            }
            m.SetColor("_Tint", tint);
            return m;
        }

        GameObject Glow(Transform parent, float scale, Color c, float power, bool lit, float alpha = 1)
        {
            var mat = new Material(WorldKit.Find("PolyApp/Glow"));
            mat.SetColor("_Color", c); mat.SetFloat("_Edge", Mathf.Sqrt(1 - 1 / (scale * scale))); mat.SetFloat("_Power", power); mat.SetFloat("_Lit", lit ? 1 : 0); mat.SetFloat("_Alpha", alpha);
            var g = WorldKit.Obj(parent, "Glow", WorldKit.Sphere(1), mat, false);
            g.transform.localScale = Vector3.one * scale;
            return g;
        }

        void BuildVisual(Prop p)
        {
            if (IsHist(p.type)) { BuildHist(p); return; }
            switch (p.type)
            {
                case "earth":
                    {
                        p.mat = PlanetMat("earth", p.tint);
                        p.mat.SetFloat("_Atmo", p.def.F("atmosphere", 1f));
                        WorldKit.Obj(p.tf, "Earth", WorldKit.Sphere(2), p.mat, false);
                        p.glow = Glow(p.tf, 1.035f, new Color(0.30f, 0.55f, 1.0f) * 1.7f, 2.2f, true).transform;
                        p.tiltZ = 23.4f;
                        break;
                    }
                case "sun":
                    {
                        p.mat = PlanetMat("sun", p.tint); p.mat.SetFloat("_Emission", p.def.F("brightness", 7f));
                        WorldKit.Obj(p.tf, "Sun", WorldKit.Sphere(1), p.mat, false);
                        p.glow = Glow(p.tf, 3.6f, new Color(1f, 0.78f, 0.45f) * 1.6f, 5f, false).transform;
                        break;
                    }
                case "asteroid":
                    {
                        p.mat = PlanetMat("moon", p.tint); p.mat.SetFloat("_Bump", 1.6f);
                        int seed = Mathf.Abs(p.id.GetHashCode()) % 9 + 1;
                        WorldKit.Obj(p.tf, "Rock", WorldKit.Rock(seed, 0.38f, 22), p.mat, true);
                        break;
                    }
                case "debris_ring":
                    {
                        BuildRing(p, p.def.F("form", 1f));
                        break;
                    }
                case "moon_fragments":
                    {
                        p.mat = PlanetMat("moon", p.tint); p.mat.SetFloat("_Bump", 1.4f);
                        int n = Mathf.Clamp(p.def.I("pieces", 18), 3, 80);
                        p.parts = new Transform[n];
                        var rnd = new System.Random(p.id.GetHashCode());
                        for (int i = 0; i < n; i++)
                        {
                            var g = WorldKit.Obj(p.tf, "Piece" + i, WorldKit.Rock(100 + i % 7, 0.45f, 14), p.mat, false);
                            var d = Random3(rnd); float r = (float)rnd.NextDouble();
                            g.transform.localPosition = d * (0.15f + 0.85f * Mathf.Sqrt(r)) * 0.5f;
                            g.transform.localScale = Vector3.one * (0.04f + 0.09f * (float)rnd.NextDouble());
                            g.transform.localRotation = Random.rotationUniform;
                            p.parts[i] = g.transform;
                        }
                        break;
                    }
                case "arrow":
                    {
                        p.mat = WorldKit.Lit(p.tint, 0.4f, 0, null, p.tint * 1.4f);
                        var g = WorldKit.Obj(p.tf, "Arrow", WorldKit.Arrow(), p.mat, false);
                        p.arrowTo = p.def.Get("to");
                        p.length = p.def.F("length", 0);
                        break;
                    }
                case "label_card":
                    {
                        float h = p.size;
                        string txt = p.def.S("text", p.id) ?? "";
                        var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                        var tgo = new GameObject("Text"); tgo.transform.SetParent(p.tf, false);
                        var tm = tgo.AddComponent<TextMesh>();
                        tm.font = font; tm.text = txt; tm.fontSize = 96; tm.characterSize = h * 0.11f; tm.anchor = TextAnchor.MiddleCenter; tm.alignment = TextAlignment.Center;
                        tm.color = ParseColor(p.def.Get("text_color"), Color.white);
                        tgo.GetComponent<MeshRenderer>().sharedMaterial = font.material;
                        p.text = tm;
                        float w = Mathf.Max(h * 1.6f, txt.Length * h * 0.56f + h * 0.7f);
                        p.mat = new Material(WorldKit.Find("PolyApp/Flat")); p.mat.SetColor("_Color", p.tint);
                        var card = WorldKit.Obj(p.tf, "Card", MeshKit.Quad(w, h * 1.45f), p.mat, false);
                        card.transform.localPosition = new Vector3(0, 0, 0.01f);
                        p.card = card.transform;
                        break;
                    }
                default: // moon, mars
                    {
                        p.mat = PlanetMat("moon", p.tint);
                        p.mat.SetFloat("_Bump", p.def.F("bump", 1f));
                        WorldKit.Obj(p.tf, "Body", WorldKit.Sphere(2), p.mat, false);
                        break;
                    }
            }
        }

        void BuildRing(Prop p, float form)
        {
            p.mat = new Material(WorldKit.Find("PolyApp/Ring"));
            p.mat.SetColor("_Color", p.def.Get("color") != null ? p.tint : new Color(0.74f, 0.70f, 0.64f));
            p.mat.SetFloat("_Form", form); p.mat.SetFloat("_Seed", Mathf.Abs(p.id.GetHashCode()) % 97);
            var g = WorldKit.Obj(p.tf, "Dust", WorldKit.Ring(0.74f), p.mat, false);
            // a sprinkling of rocks in the band (one combined mesh)
            int n = p.def.I("rocks", 90);
            if (n > 0)
            {
                var meshes = new List<Mesh>(); var xf = new List<Matrix4x4>();
                var rnd = new System.Random(p.id.GetHashCode() + 3);
                for (int i = 0; i < n; i++)
                {
                    float a = (float)rnd.NextDouble() * Mathf.PI * 2, r = Mathf.Lerp(0.79f, 0.98f, (float)rnd.NextDouble());
                    float s = 0.004f + 0.012f * Mathf.Pow((float)rnd.NextDouble(), 3);
                    meshes.Add(WorldKit.Rock(100 + i % 7, 0.45f, 10));
                    xf.Add(Matrix4x4.TRS(new Vector3(Mathf.Cos(a) * r, ((float)rnd.NextDouble() - 0.5f) * 0.02f, Mathf.Sin(a) * r), Random.rotationUniform, Vector3.one * s));
                }
                var cm = MeshKit.Combine(meshes, xf, "RingRocks");
                var rm = PlanetMat("moon", new Color(0.85f, 0.8f, 0.74f)); rm.SetFloat("_Bump", 1.2f);
                var rg = WorldKit.Obj(p.tf, "Rocks", cm, rm, false);
                p.card = rg.transform; // rocks (rotate with the ring)
            }
        }

        static Vector3 Random3(System.Random r)
        {
            for (int k = 0; k < 20; k++)
            {
                var v = new Vector3((float)r.NextDouble() * 2 - 1, (float)r.NextDouble() * 2 - 1, (float)r.NextDouble() * 2 - 1);
                if (v.sqrMagnitude > 0.01f && v.sqrMagnitude <= 1) return v.normalized;
            }
            return Vector3.up;
        }

        public static Color ParseColor(object o, Color def)
        {
            if (o is string s)
            {
                if (ColorUtility.TryParseHtmlString(s.StartsWith("#") ? s : s.ToLowerInvariant(), out var c)) return c;
                switch (s.ToLowerInvariant())
                {
                    case "orange": return new Color(1f, 0.55f, 0.15f); case "pink": return new Color(1f, 0.55f, 0.75f); case "purple": return new Color(0.6f, 0.35f, 0.95f);
                    case "gold": return new Color(1f, 0.8f, 0.3f); case "teal": return new Color(0.2f, 0.75f, 0.75f); case "brown": return new Color(0.55f, 0.38f, 0.25f);
                    case "ice": return new Color(0.8f, 0.92f, 1.05f); case "rust": case "red_rock": return new Color(1.2f, 0.6f, 0.4f);
                }
            }
            var f = JsonExt.Floats(o);
            if (f != null && f.Length >= 3) { bool b255 = f[0] > 1 || f[1] > 1 || f[2] > 1; float k = b255 ? 1 / 255f : 1; return new Color(f[0] * k, f[1] * k, f[2] * k, f.Length > 3 ? f[3] * (f[3] > 1 ? 1 / 255f : 1) : 1); }
            return def;
        }

        // ---------------------------------------------------------------- timeline verbs
        public Prop Get(string id) => id != null && props.TryGetValue(id.Trim().ToLowerInvariant(), out var p) ? p : null;

        Vector3? Target(object to, float T, int k)
        {
            var v = JsonExt.Vec(to); if (v.HasValue) return v;
            if (to is string s)
            {
                var p = Get(s); if (p != null) return PosAt(p, T);
                if (stage.Landmark(s, k, out var lp)) return lp + Vector3.up * 1.2f;
            }
            return null;
        }

        public void Move(Prop p, Ev e, int k)
        {
            float T = e.T, dur = Mathf.Max(0.01f, e.F("dur", 2f));
            var from = PosAt(p, T);
            var to = Target(e.d.Get("to"), T, k);
            if (!to.HasValue) { var by = JsonExt.Vec(e.d.Get("by")); if (by.HasValue) to = from + by.Value; }
            if (!to.HasValue) { warnings.Add($"{T:0.0}s move '{p.id}': no \"to\""); return; }
            var tv = to.Value; var tl = e.d.L("to"); if (tl != null && tl.Count == 2) tv.y = from.y;  // [x, z] keeps the height
            p.track.Add(new Seg { t0 = T, t1 = T + dur, from = from, to = tv, ease = e.S("ease", null) });
        }

        public void Orbit(Prop p, Ev e, int k)
        {
            float T = e.T, dur = Mathf.Max(0.05f, e.F("dur", 6f));
            var pos = PosAt(p, T);
            var around = e.d.Get("around") ?? e.d.Get("center");
            Vector3 c = Target(around, T, k) ?? Vector3.zero;
            if (around is string && Get((string)around) == null && !(JsonExt.Vec(around).HasValue)) warnings.Add($"{T:0.0}s orbit '{p.id}': center '{around}' not found");
            var flat = new Vector2(pos.x - c.x, pos.z - c.z);
            float r = e.d.Has("radius") ? e.F("radius") : Mathf.Max(flat.magnitude, 0.5f);
            bool tilted = e.d.Has("tilt");
            float a0 = e.d.Has("from") ? e.F("from") * Mathf.Deg2Rad : Mathf.Atan2(flat.y, flat.x);
            var s = new Seg { orbit = true, t0 = T, t1 = T + dur, c = c, r = r, a0 = a0, sweep = e.F("degrees", 360f) * Mathf.Deg2Rad, tilt = e.F("tilt", 0) * Mathf.Deg2Rad, tilted = tilted, yOff = pos.y - c.y };
            s.from = pos;
            p.track.Add(s);
        }

        public void Scale(Prop p, Ev e)
        {
            float from = ScaleAt(p, e.T);
            float to = e.d.Has("to") ? e.F("to", 1) : e.kind == "grow" ? from * 1.5f : e.kind == "shrink" ? from * 0.5f : from;
            p.scales.Add(new FKey { t = e.T, dur = Mathf.Max(0.01f, e.F("dur", 1.5f)), from = from, to = to });
        }

        public void Vis(Prop p, Ev e, bool on) { p.vis.Add(new VKey { t = e.T, v = on, pop = on && e.d.B("pop", true) }); }

        public void Bulge(Ev e)
        {
            var on = Get(e.S("on", null)) ?? FirstOfType("earth", e.T);
            if (on == null || on.type != "earth") { warnings.Add($"{e.T:0.0}s bulge: no earth prop"); return; }
            EnsureBulge(on);
            if (e.d.Has("toward")) on.bulgeToward = e.S("toward").ToLowerInvariant();
            float amount = e.d.Has("amount") ? e.F("amount") : e.d.Has("show") ? (e.d.B("show") ? 0.6f : 0f) : 0.6f;
            on.bulges.Add(new FKey { t = e.T, dur = Mathf.Max(0.01f, e.F("dur", 1.5f)), from = BulgeAt(on, e.T), to = Mathf.Clamp(amount, 0, 2) });
        }

        public void EnsureBulge(Prop earth)
        {
            if (earth.bulge != null) return;
            earth.bulgeMat = new Material(WorldKit.Find("PolyApp/Bulge"));
            var g = WorldKit.Obj(earth.tf, "TideBulge", WorldKit.Sphere(1), earth.bulgeMat, false);
            g.transform.localScale = Vector3.one * 1.012f;
            earth.bulge = g.transform;
        }

        Prop FirstOfType(string type, float t)
        {
            int k = stage.IndexAt(t);
            foreach (var p in list) if (p.type == type && (p.scenes == null || p.scenes.Contains(k))) return p;
            foreach (var p in list) if (p.type == type) return p;
            return null;
        }

        public void Explode(Prop m, Ev e, int k)
        {
            if (m.hist != null) { HistBurst(m, e, false); return; }   // [history] quarters burst (other machines ignore it)
            float T = e.T;
            var x = new Explosion { T = T, dur = Mathf.Max(1f, e.F("dur", 6f)) };
            x.P0 = PosAt(m, T); x.R = m.Radius * ScaleAt(m, T);
            x.ring = e.d.B("ring", true);
            var around = e.d.Get("around");
            Prop center = around is string asn ? Get(asn) : (around == null ? FirstOfType("earth", T) : null);
            if (center == m) center = null;
            Vector3? cv = JsonExt.Vec(around);
            if (center != null) x.C = PosAt(center, T); else if (cv.HasValue) x.C = cv.Value; else x.C = x.P0;
            var u = x.P0 - x.C;
            if (u.sqrMagnitude < 1e-4f) { x.Rr = x.R * 3.5f; u = Vector3.right; } else x.Rr = u.magnitude;
            u.Normalize();
            var n = Vector3.up - Vector3.Dot(Vector3.up, u) * u; if (n.sqrMagnitude < 1e-4f) n = Vector3.forward; n.Normalize();
            x.n = n;
            x.q = Quaternion.LookRotation(Vector3.Cross(u, n).sqrMagnitude > 1e-6f ? Vector3.Cross(u, n) : Vector3.forward, n);
            var loc = Quaternion.Inverse(x.q) * (x.P0 - x.C); x.thetaM = Mathf.Atan2(loc.z, loc.x);
            int N = Mathf.Clamp(e.d.I("pieces", 42), 6, 120);
            var rnd = new System.Random(m.id.GetHashCode() ^ 0x5eed);
            x.dir = new Vector3[N]; x.speed = new float[N]; x.size = new float[N]; x.spread = new float[N]; x.rj = new float[N]; x.yj = new float[N]; x.spin = new Vector3[N];
            for (int i = 0; i < N; i++)
            {
                x.dir[i] = Random3(rnd); x.speed[i] = 0.4f + 0.9f * (float)rnd.NextDouble();
                x.size[i] = 0.08f + 0.22f * Mathf.Pow((float)rnd.NextDouble(), 2.2f);
                x.spread[i] = (float)rnd.NextDouble() * 2 - 1; x.rj[i] = ((float)rnd.NextDouble() - 0.5f) * 0.12f; x.yj[i] = ((float)rnd.NextDouble() - 0.5f);
                x.spin[i] = new Vector3((float)rnd.NextDouble() * 90 - 45, (float)rnd.NextDouble() * 90 - 45, (float)rnd.NextDouble() * 60 - 30);
            }
            // the moon goes, the pieces appear
            m.vis.Add(new VKey { t = T + 0.03f, v = false });
            var fd = new Dictionary<string, object> { { "id", m.id + "_fragments" }, { "type", "moon_fragments" }, { "pieces", (double)N }, { "pop", false } };
            var fr = new Prop { id = m.id + "_fragments", type = "moon_fragments", def = fd, created = T, scenes = m.scenes, tint = m.tint };
            fr.go = new GameObject("Prop_" + fr.id); fr.tf = fr.go.transform; fr.tf.SetParent(root, false);
            fr.mat = PlanetMat("moon", m.tint); fr.mat.SetFloat("_Bump", 1.5f);
            fr.parts = new Transform[N];
            for (int i = 0; i < N; i++) fr.parts[i] = WorldKit.Obj(fr.tf, "Piece" + i, WorldKit.Rock(100 + i % 7, 0.5f, 14), fr.mat, false).transform;
            fr.boom = x; x.fragments = fr; props[fr.id] = fr; list.Add(fr);
            // fireball
            var fb = new Prop { id = m.id + "_flash", type = "fireball", def = new Dictionary<string, object>(), created = T, scenes = m.scenes };
            fb.go = new GameObject("Prop_" + fb.id); fb.tf = fb.go.transform; fb.tf.SetParent(root, false);
            var gl = Glow(fb.tf, 1.02f, new Color(1f, 0.75f, 0.45f) * 6f, 1.2f, false);
            fb.mat = gl.GetComponent<MeshRenderer>().sharedMaterial;
            fb.mat.SetFloat("_Edge", 1f); fb.mat.SetFloat("_Power", 2.5f); // a soft ball of light, brightest in the middle
            fb.boom = x; x.fire = fb; list.Add(fb);
            // ring of dust forming along the old orbit
            if (x.ring)
            {
                var rd = new Dictionary<string, object> { { "id", m.id + "_ring" }, { "type", "debris_ring" }, { "rocks", 0.0 } };
                var ring = new Prop { id = m.id + "_ring", type = "debris_ring", def = rd, created = T + 0.2f, scenes = m.scenes, size = x.Rr * 2.3f };
                ring.go = new GameObject("Prop_" + ring.id); ring.tf = ring.go.transform; ring.tf.SetParent(root, false);
                BuildRing(ring, 0);
                ring.boom = x; x.dust = ring; props[ring.id] = ring; list.Add(ring);
            }
            booms.Add(x);
        }

        // ---------------------------------------------------------------- evaluation
        public Vector3 PosAt(Prop p, float t)
        {
            if (p.follow != null && props.TryGetValue(p.follow, out var f) && f != p) return PosAt(f, t) + p.followOff;
            var pos = p.at0;
            foreach (var s in p.track) { if (t < s.t0) break; pos = s.Eval(Mathf.Min(t, s.t1)); }
            return pos;
        }

        public float ScaleAt(Prop p, float t)
        {
            float s = p.scale0;
            foreach (var k in p.scales) { if (t < k.t) break; float u = Mathf.Clamp01((t - k.t) / k.dur); s = Mathf.Lerp(k.from, k.to, u * u * (3 - 2 * u)); }
            return s;
        }

        float BulgeAt(Prop p, float t)
        {
            float s = 0;
            if (p.bulges.Count == 0 && p.def != null) s = p.def.F("bulge", 0);
            foreach (var k in p.bulges) { if (t < k.t) break; float u = Mathf.Clamp01((t - k.t) / k.dur); s = Mathf.Lerp(k.from, k.to, u * u * (3 - 2 * u)); }
            return s;
        }

        public bool VisibleAt(Prop p, float t, int scene)
        {
            if (t < p.created) return false;
            if (p.scenes != null && !p.scenes.Contains(scene)) return false;
            bool v = p.vis0;
            foreach (var k in p.vis) if (k.t <= t) v = k.v;
            return v;
        }

        /// <summary>Center and radius of a prop at t (camera targets, look targets).</summary>
        public bool TryBody(string id, float t, int scene, out Vector3 c, out float radius)
        {
            c = default; radius = 0;
            var p = Get(id);
            if (p == null) return false;
            c = PosAt(p, t); radius = Mathf.Max(0.05f, p.Radius * ScaleAt(p, t));
            if (p.hist != null) { c = HistCenter(p, t); return true; }
            if (p.type == "debris_ring") radius = p.size * 0.5f * ScaleAt(p, t);
            if (p.boom != null && p.type == "moon_fragments") radius = p.boom.R * 2.5f;
            return true;
        }

        static float Smooth(float x) { x = Mathf.Clamp01(x); return x * x * (3 - 2 * x); }
        static float EaseOutBack(float x) { x = Mathf.Clamp01(x); float c1 = 1.70158f, c3 = c1 + 1; return 1 + c3 * Mathf.Pow(x - 1, 3) + c1 * Mathf.Pow(x - 1, 2); }

        public void Apply(float t, int scene, Camera cam)
        {
            foreach (var p in list)
            {
                bool on = VisibleAt(p, t, scene);
                if (p.type == "fireball") on = p.boom != null && t >= p.boom.T && t < p.boom.T + 1.6f && (p.scenes == null || p.scenes.Contains(scene));
                if (on != p.active) { p.go.SetActive(on); p.active = on; }
                if (!on) continue;
                float s = ScaleAt(p, t);
                // pop in when shown
                float pop = 1;
                float tShow = p.popIn ? p.created : float.NegativeInfinity;
                foreach (var k in p.vis) if (k.t <= t && k.v && k.pop) tShow = k.t;
                if (!float.IsNegativeInfinity(tShow) && t - tShow < 0.5f) pop = EaseOutBack((t - tShow) / 0.5f);
                var pos = PosAt(p, t);
                if (p.hist != null) { ApplyHist(p, t, pos, s, pop, cam); continue; }
                switch (p.type)
                {
                    case "earth":
                        p.tf.position = pos; p.tf.localScale = Vector3.one * p.Radius * s * pop;
                        p.tf.rotation = Quaternion.Euler(0, 0, p.tiltZ) * Quaternion.Euler(0, p.spin0 - t * p.spinRate, 0);
                        p.mat.SetFloat("_CloudShift", -t * 0.0012f);
                        {
                            float b = BulgeAt(p, t);
                            if (p.bulge == null && b > 0.001f) EnsureBulge(p);
                            if (p.bulge != null)
                            {
                                bool bon = b > 0.001f;
                                Vector3 toward = Vector3.forward;
                                var mo = Get(p.bulgeToward) ?? FirstOfType("moon", t);
                                if (mo != null && mo != p && VisibleAt(mo, t, scene)) toward = PosAt(mo, t) - pos;
                                else if (mo == null) bon = false;
                                if (p.bulge.gameObject.activeSelf != bon) p.bulge.gameObject.SetActive(bon);
                                if (bon) { p.bulgeMat.SetVector("_BulgeDir", toward.normalized); p.bulgeMat.SetFloat("_Amount", 0.22f * b); p.bulgeMat.SetFloat("_Alpha", 0.75f * Mathf.Clamp01(b * 4)); }
                            }
                        }
                        break;
                    case "moon": case "mars":
                        {
                            p.tf.position = pos; p.tf.localScale = Vector3.one * p.Radius * s * pop;
                            var e = FirstOfType("earth", t);
                            Vector3 face = e != null && VisibleAt(e, t, scene) ? PosAt(e, t) - pos : (cam != null ? cam.transform.position - pos : Vector3.forward);
                            if (face.sqrMagnitude > 1e-6f) p.tf.rotation = Quaternion.LookRotation(face.normalized, Vector3.up) * Quaternion.Euler(0, p.def.F("lon", 0), 0);
                            break;
                        }
                    case "sun":
                        p.tf.position = pos; p.tf.localScale = Vector3.one * p.Radius * s * pop; break;
                    case "asteroid":
                        p.tf.position = pos; p.tf.localScale = Vector3.one * p.size * 0.5f * s * pop;
                        p.tf.rotation = Quaternion.Euler(t * 11f + p.id.Length * 30, t * 17f, t * 5f);
                        break;
                    case "debris_ring":
                        if (p.boom != null)
                        {
                            var x = p.boom; float tt = t - x.T;
                            p.tf.position = x.C; p.tf.rotation = x.q; p.tf.localScale = Vector3.one * x.Rr * 1.15f;
                            p.mat.SetFloat("_Form", Smooth((tt - 0.3f) / x.dur));
                            p.mat.SetFloat("_Start", Mathf.Repeat(x.thetaM / (2 * Mathf.PI) + tt * 0.004f, 1f));
                            p.mat.SetFloat("_Alpha", 0.85f * Smooth(tt / 1.2f));
                        }
                        else
                        {
                            p.tf.position = pos; p.tf.localScale = Vector3.one * p.size * 0.5f * s * pop;
                            p.tf.rotation = Quaternion.Euler(p.def.F("tilt", 12f), p.def.F("yaw", 0), 0);
                            if (p.card != null) p.card.localRotation = Quaternion.Euler(0, -t * p.def.F("speed", 3f), 0);
                        }
                        break;
                    case "moon_fragments":
                        if (p.boom != null) ApplyFragments(p, t);
                        else
                        {
                            p.tf.position = pos; p.tf.localScale = Vector3.one * p.size * s * pop;
                            p.tf.rotation = Quaternion.Euler(0, t * p.def.F("speed", 6f), 0);
                        }
                        break;
                    case "fireball":
                        {
                            var x = p.boom; float tt = t - x.T;
                            float grow = x.R * (1.05f + 0.9f * Mathf.Sqrt(Mathf.Max(tt, 0)));
                            if (cam != null) grow = Mathf.Min(grow, Vector3.Distance(cam.transform.position, x.P0) * 0.6f); // never swallow the camera
                            p.tf.position = x.P0; p.tf.localScale = Vector3.one * grow;
                            p.mat.SetFloat("_Alpha", Mathf.Exp(-tt * 4f) * Smooth(tt / 0.05f));
                            break;
                        }
                    case "arrow":
                        {
                            p.tf.position = pos;
                            Vector3 to = pos + Vector3.right;
                            var tv = JsonExt.Vec(p.arrowTo);
                            if (tv.HasValue) to = tv.Value;
                            else if (p.arrowTo is string ts) { var tp = Get(ts); if (tp != null) { to = PosAt(tp, t); var d0 = to - pos; to -= d0.normalized * tp.Radius * ScaleAt(tp, t) * 1.05f; } else if (stage.Landmark(ts, scene, out var lp)) to = lp + Vector3.up; }
                            var d = to - pos; float L = p.length > 0 ? p.length : d.magnitude;
                            if (d.sqrMagnitude > 1e-6f) p.tf.rotation = Quaternion.LookRotation(d.normalized, Mathf.Abs(d.normalized.y) > 0.95f ? Vector3.forward : Vector3.up);
                            float w = p.size * s * Mathf.Max(0.3f, Mathf.Sqrt(Mathf.Max(L, 0.01f)) * 0.8f);
                            p.tf.localScale = new Vector3(w, w, L * pop);
                            break;
                        }
                    case "label_card":
                        {
                            p.tf.position = pos; p.tf.localScale = Vector3.one * s * pop;
                            if (cam != null) { var dv = pos - cam.transform.position; if (dv.sqrMagnitude > 1e-6f) p.tf.rotation = Quaternion.LookRotation(dv.normalized, cam.transform.up); }
                            break;
                        }
                }
            }
        }

        void ApplyFragments(Prop p, float t)
        {
            var x = p.boom; float tt = Mathf.Max(0, t - x.T);
            p.tf.position = Vector3.zero; p.tf.rotation = Quaternion.identity; p.tf.localScale = Vector3.one;
            float form = Smooth((tt - 0.3f) / x.dur);
            float toRing = x.ring ? Smooth((tt - 0.7f) / (x.dur * 0.85f)) : 0;
            var e1 = x.q * Vector3.right; var e2 = x.q * Vector3.forward;
            for (int i = 0; i < p.parts.Length; i++)
            {
                var cloud = x.P0 + x.dir[i] * x.R * (0.35f + x.speed[i] * 2.6f * (1 - Mathf.Exp(-tt * 1.7f)) + tt * 0.05f * x.speed[i]);
                Vector3 pos = cloud;
                if (x.ring)
                {
                    float th = x.thetaM + x.spread[i] * Mathf.PI * form + tt * 0.02f;
                    var rp = x.C + (e1 * Mathf.Cos(th) + e2 * Mathf.Sin(th)) * x.Rr * (1 + x.rj[i]) + x.n * x.yj[i] * x.R * 0.35f;
                    pos = Vector3.Lerp(cloud, rp, toRing);
                }
                var tr = p.parts[i];
                tr.position = pos;
                // pieces start packed (bigger, the moon's volume) and settle smaller as they spread
                tr.localScale = Vector3.one * x.R * x.size[i] * Mathf.Lerp(1.3f, 0.75f, Smooth(tt / 2f)) * Smooth(tt / 0.06f + 0.4f);
                tr.rotation = Quaternion.Euler(x.spin[i] * (tt + i));
            }
        }
    }
}
