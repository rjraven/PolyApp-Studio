// [anticlip] Soft separation of the cast (noa, girlbot, corona, extras) from furniture, machines and each other.
// Pure in t (preview == export): Director.Rebuild samples every character's SCRIPTED root position every 0.1 s, solves the
// pushes on those positions (obstacles = the scene world's furniture boxes + the script props' footprints at that time,
// characters = circles), then smooths the correction over ~0.3 s inside each scene stretch and stores it per character;
// RootAt adds the interpolated correction. Seated characters are not pushed (others are pushed off their seat); walls: the
// result stays inside the world's walk area. Walk targets inside an obstacle are moved to the nearest free spot. Moves larger
// than "warn" (0.3 m) are reported in the warnings and the pose check.
// Script: "anticlip": false | {"gap": 0.05, "warn": 0.3, "blend": 0.3, "dorm": false, "props": true, "world": true, "chars": true}
// Cast: "radius": 0.22 (extras default .22, others .25), "anticlip": false = never moved (others still avoid them).
// Props: "solid": false = not an obstacle. The dorm is off by default (its seats / furniture spots are hand-tuned).
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public class Clearance
    {
        /// <summary>Oriented footprint box on the floor (XZ): centre, unit axis u (v = perpendicular), half sizes.</summary>
        public struct Box { public Vector2 c, u; public float hu, hv, rad; public string name; }
        /// <summary>A box in a prop's own space (before the prop's position / yaw / size).</summary>
        public struct LBox { public Vector2 c, u; public float hu, hv, y0, y1; public string name; }
        public class Move { public float t, dist; public string who, what; public Vector3 from, to; }

        public class Offsets
        {
            public float dt; public Vector2[] v;
            public Vector2 At(float t)
            {
                if (v == null || v.Length == 0) return Vector2.zero;
                float x = t / dt; int i = Mathf.FloorToInt(x);
                if (i < 0) return v[0]; if (i >= v.Length - 1) return v[v.Length - 1];
                return Vector2.Lerp(v[i], v[i + 1], x - i);
            }
        }

        public bool on = true, useWorld = true, useProps = true, useChars = true, dorm;
        public float gap = 0.05f, warn = 0.3f, blend = 0.3f;
        public const float Dt = 0.1f;
        public const float BodyLo = 0.12f, BodyHi = 1.5f;   // a box only blocks when it overlaps this height band

        readonly List<List<Box>> worldBoxes = new List<List<Box>>();
        readonly List<bool> sceneOn = new List<bool>();
        // [anticlip] character-vs-character separation runs in EVERY world (also the dorm and GLB worlds like vault7, where the
        // furniture part stays off); only "anticlip": false or {"chars": false} turns it off. Scripted contact (hug, holding
        // hands, carry) is exempt: Director.BuildClearance reads "contact" / "hug" / "hold" events and any event with "with".
        public bool CharsOn(int k) => on && useChars;
        public static readonly List<Box> None = new List<Box>();

        public void Options(Dictionary<string, object> raw)
        {
            var o = raw?.Get("anticlip");
            on = !(o is bool b && !b);
            if (o is Dictionary<string, object> d)
            {
                on = d.B("on", true); gap = d.F("gap", gap); warn = d.F("warn", warn); blend = Mathf.Max(0, d.F("blend", blend));
                dorm = d.B("dorm", false); useProps = d.B("props", true); useWorld = d.B("world", true); useChars = d.B("chars", true);
            }
        }

        static readonly string[] Skip = { "Floor", "Ceiling", "Ceil", "Wall", "Wain", "Skirt", "Rug", "Poster", "Sky", "Banner", "Sign", "Panel", "Chalkboard",
            "Clock", "Hand", "Tube", "Cord", "Shade", "Bulb", "Flag", "Curtain", "Window", "Glass", "Light", "Dust", "Frame", "Mullion", "Transom", "Sill",
            // seats are not obstacles (sitting down / standing up passes through them; the seated character keeps the seat free)
            "Chair", "Seat", "Stool", "Bed", "Mattress", "Duvet", "Pillow", "Blanket", "Cushion", "Backrest" };
        static bool Starts(string n, string[] a) { foreach (var s in a) if (n.StartsWith(s, System.StringComparison.OrdinalIgnoreCase)) return true; return false; }

        /// <summary>Collect the furniture boxes of every scene's world (once per Rebuild).</summary>
        public void BuildWorld(SceneStage st, PolyWorld single)
        {
            worldBoxes.Clear(); sceneOn.Clear();
            int n = st != null ? st.SceneCount : 1;
            for (int k = 0; k < n; k++)
            {
                var w = st != null ? st.WorldOf(k) : single;
                var list = new List<Box>();
                bool isDorm = w is DormWorld;
                sceneOn.Add(on && (!isDorm || dorm) && !(w is GlbWorld)); // [glb world] stacked floors: walks route round its blockers instead
                if (w != null && useWorld && sceneOn[k])
                    foreach (var mr in w.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        if (Starts(mr.gameObject.name, Skip)) continue;
                        bool isProp = false; for (var tp = mr.transform.parent; tp != null; tp = tp.parent) if (tp.name == "Props") { isProp = true; break; }
                        if (isProp) continue;
                        var mf = mr.GetComponent<MeshFilter>(); if (mf == null || mf.sharedMesh == null) continue;
                        if (mr.isPartOfStaticBatch || mf.sharedMesh.name.StartsWith("Combined Mesh")) continue;
                        if (!Make(mr.transform.localToWorldMatrix, mf.sharedMesh.bounds, mr.gameObject.name, out var lb)) continue;
                        if (lb.y1 < BodyLo || lb.y0 > BodyHi) continue;
                        float mx = Mathf.Max(lb.hu, lb.hv) * 2, mn = Mathf.Min(lb.hu, lb.hv) * 2;
                        if (mx < 0.12f || mx > 6f || mn < 0.03f) continue;
                        list.Add(new Box { c = lb.c, u = lb.u, hu = lb.hu, hv = lb.hv, rad = Mathf.Sqrt(lb.hu * lb.hu + lb.hv * lb.hv), name = lb.name });
                    }
                worldBoxes.Add(list);
            }
        }

        public bool SceneOn(int k) => k >= 0 && k < sceneOn.Count ? sceneOn[k] : on;

        /// <summary>Footprint of mesh bounds under matrix m: an oriented box along the transform's own X axis (projected).</summary>
        public static bool Make(Matrix4x4 m, Bounds b, string name, out LBox o)
        {
            o = default;
            Vector3 ax = m.GetColumn(0); var u = new Vector2(ax.x, ax.z);
            if (u.magnitude < 0.2f * ax.magnitude) { Vector3 az = m.GetColumn(2); u = new Vector2(az.z, -az.x); }
            if (u.sqrMagnitude < 1e-8f) u = Vector2.right;
            u.Normalize(); var v = new Vector2(-u.y, u.x);
            float a0 = 1e9f, a1 = -1e9f, b0 = 1e9f, b1 = -1e9f, y0 = 1e9f, y1 = -1e9f;
            var c = b.center; var e = b.extents;
            for (int i = 0; i < 8; i++)
            {
                var p = m.MultiplyPoint3x4(c + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z));
                var q = new Vector2(p.x, p.z);
                float a = Vector2.Dot(q, u), bb = Vector2.Dot(q, v);
                a0 = Mathf.Min(a0, a); a1 = Mathf.Max(a1, a); b0 = Mathf.Min(b0, bb); b1 = Mathf.Max(b1, bb); y0 = Mathf.Min(y0, p.y); y1 = Mathf.Max(y1, p.y);
            }
            o = new LBox { u = u, c = u * ((a0 + a1) * 0.5f) + v * ((b0 + b1) * 0.5f), hu = (a1 - a0) * 0.5f, hv = (b1 - b0) * 0.5f, y0 = y0, y1 = y1, name = name };
            return !float.IsNaN(o.hu);
        }

        /// <summary>A prop-space box placed at the prop's position / yaw / scale (world).</summary>
        public static bool Place(LBox l, Vector3 pos, float yaw, float s, string name, out Box o)
        {
            o = default;
            float y0 = pos.y + l.y0 * s, y1 = pos.y + l.y1 * s;
            if (y1 < BodyLo || y0 > BodyHi) return false;
            float mx = Mathf.Max(l.hu, l.hv) * 2 * s; if (mx < 0.15f) return false;
            var q = Quaternion.Euler(0, yaw, 0);
            var c3 = q * new Vector3(l.c.x * s, 0, l.c.y * s); var u3 = q * new Vector3(l.u.x, 0, l.u.y);
            o = new Box { c = new Vector2(pos.x + c3.x, pos.z + c3.z), u = new Vector2(u3.x, u3.z).normalized, hu = l.hu * s, hv = l.hv * s, name = name };
            o.rad = Mathf.Sqrt(o.hu * o.hu + o.hv * o.hv);
            return true;
        }

        /// <summary>Push of a circle (p, r) out of box b (zero when clear).</summary>
        public static Vector2 Push(Box b, Vector2 p, float r)
        {
            var q = p - b.c;
            if (q.sqrMagnitude > (b.rad + r) * (b.rad + r)) return Vector2.zero;
            var v = new Vector2(-b.u.y, b.u.x);
            float a = Vector2.Dot(q, b.u), bb = Vector2.Dot(q, v);
            if (Mathf.Abs(a) <= b.hu && Mathf.Abs(bb) <= b.hv)
            {
                // centre inside: leave by the cheapest face; going away from the camera side (-Z) costs 2.5x, so a person
                // in a machine steps out in front of it rather than vanishing behind it (or showing through open racks)
                Vector2 best = Vector2.zero; float bc = 1e9f;
                void Try(Vector2 dir, float dist) { float c = dist * (dir.y < -0.3f ? 2.5f : 1f); if (c < bc) { bc = c; best = dir * dist; } }
                Try(b.u, b.hu - a + r); Try(-b.u, b.hu + a + r); Try(v, b.hv - bb + r); Try(-v, b.hv + bb + r);
                return best;
            }
            float ca = Mathf.Clamp(a, -b.hu, b.hu), cb = Mathf.Clamp(bb, -b.hv, b.hv);
            var d = b.u * (a - ca) + v * (bb - cb); float dist = d.magnitude;
            if (dist >= r || dist < 1e-6f) return Vector2.zero;
            return d / dist * (r - dist);
        }

        // ---------------------------------------------------------------- per-time obstacles
        readonly List<Box> scratch = new List<Box>();
        public List<Box> Obstacles(int k, float t, PropSet props)
        {
            scratch.Clear();
            if (k >= 0 && k < worldBoxes.Count) scratch.AddRange(worldBoxes[k]);
            if (useProps && props != null) props.Footprints(t, k, scratch);
            return scratch;
        }

        /// <summary>Nearest free spot for a circle among obstacles (iterative push, kept inside the walk rect).</summary>
        public static Vector2 Free(List<Box> obs, Vector2 p, float r, Rect walk, out string hit)
        {
            hit = null; float best = 0;
            for (int it = 0; it < 6; it++)
            {
                bool any = false;
                foreach (var b in obs)
                {
                    var d = Push(b, p, r); float m = d.sqrMagnitude;
                    if (m < 1e-8f) continue;
                    p += d; any = true; if (m > best) { best = m; hit = b.name; }
                }
                p.x = Mathf.Clamp(p.x, walk.xMin, walk.xMax); p.y = Mathf.Clamp(p.y, walk.yMin, walk.yMax);
                if (!any) break;
            }
            if (Overlaps(obs, p, r)) p = Escape(obs, p, r, walk);
            return p;
        }

        /// <summary>Still inside something (more than 2 cm)?</summary>
        public static bool Overlaps(List<Box> obs, Vector2 p, float r)
        {
            foreach (var b in obs) if (Push(b, p, r).sqrMagnitude > 0.0004f) return true;
            return false;
        }

        /// <summary>Stuck between two pieces (the pushes cancel): the nearest free point on rings around p (deterministic order).</summary>
        public static Vector2 Escape(List<Box> obs, Vector2 p, float r, Rect walk)
        {
            for (float d = 0.1f; d <= 3.0f; d += 0.1f)
                for (int k = 0; k < 16; k++)
                {
                    float a = (k % 2 == 0 ? k / 2 : -(k + 1) / 2) * (Mathf.PI / 8f) - Mathf.PI / 2f; // toward the camera (+Z) first
                    var q = p + new Vector2(Mathf.Cos(a), -Mathf.Sin(a)) * d;
                    if (q.x < walk.xMin || q.x > walk.xMax || q.y < walk.yMin || q.y > walk.yMax) continue;
                    if (!Overlaps(obs, q, r)) return q;
                }
            return p;
        }

        /// <summary>Triangle filter of the offsets (half width = blend) inside stretches with the same scene and presence.</summary>
        public static Vector2[] Smooth(Vector2[] raw, int[] scene, bool[] present, int K)
        {
            int n = raw.Length; var o = new Vector2[n];
            if (K <= 0) { for (int i = 0; i < n; i++) o[i] = present[i] ? raw[i] : Vector2.zero; return o; }
            for (int i = 0; i < n; i++)
            {
                if (!present[i]) continue;
                Vector2 s = Vector2.zero; float w = 0;
                for (int j = Mathf.Max(0, i - K); j <= Mathf.Min(n - 1, i + K); j++)
                {
                    if (!present[j] || scene[j] != scene[i]) continue;
                    float k = K + 1 - Mathf.Abs(i - j); s += raw[j] * k; w += k;
                }
                o[i] = w > 0 ? s / w : raw[i];
            }
            return o;
        }
    }

    public partial class PropSet
    {
        readonly Dictionary<Prop, List<Clearance.LBox>> feet = new Dictionary<Prop, List<Clearance.LBox>>();

        /// <summary>[anticlip] Footprints of the standing script props (machines, tables, cabinets, easels, crowd) at t.</summary>
        public void Footprints(float t, int scene, List<Clearance.Box> outList)
        {
            foreach (var p in list)
            {
                if (p.hist == null || p.hist.floating || p.hist.holdWho != null || p.go == null) continue;
                if (p.def != null && p.def.Has("solid") && !p.def.B("solid")) continue;
                if (!VisibleAt(p, t, scene)) continue;
                if (!feet.TryGetValue(p, out var lb))
                {
                    // one box per prop: the union (in the prop's own frame) of its parts at body height, so nobody squeezes
                    // into the gaps between racks / legs / panels of a machine
                    lb = new List<Clearance.LBox>();
                    var inv = p.tf.worldToLocalMatrix;
                    float x0 = 1e9f, x1 = -1e9f, z0 = 1e9f, z1 = -1e9f, y0 = 1e9f, y1 = -1e9f;
                    foreach (var mr in p.go.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        var mf = mr.GetComponent<MeshFilter>(); if (mf == null || mf.sharedMesh == null) continue;
                        var m = inv * mr.transform.localToWorldMatrix; var bb = mf.sharedMesh.bounds;
                        float ly0 = 1e9f, ly1 = -1e9f, lx0 = 1e9f, lx1 = -1e9f, lz0 = 1e9f, lz1 = -1e9f;
                        for (int i = 0; i < 8; i++)
                        {
                            var q = m.MultiplyPoint3x4(bb.center + Vector3.Scale(bb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                            lx0 = Mathf.Min(lx0, q.x); lx1 = Mathf.Max(lx1, q.x); ly0 = Mathf.Min(ly0, q.y); ly1 = Mathf.Max(ly1, q.y); lz0 = Mathf.Min(lz0, q.z); lz1 = Mathf.Max(lz1, q.z);
                        }
                        if (ly1 * p.size < Clearance.BodyLo || ly0 * p.size > Clearance.BodyHi) continue;
                        x0 = Mathf.Min(x0, lx0); x1 = Mathf.Max(x1, lx1); z0 = Mathf.Min(z0, lz0); z1 = Mathf.Max(z1, lz1); y0 = Mathf.Min(y0, ly0); y1 = Mathf.Max(y1, ly1);
                    }
                    if (x1 > x0) lb.Add(new Clearance.LBox { c = new Vector2((x0 + x1) * 0.5f, (z0 + z1) * 0.5f), u = Vector2.right, hu = (x1 - x0) * 0.5f, hv = (z1 - z0) * 0.5f, y0 = y0, y1 = y1, name = p.id });
                    feet[p] = lb;
                }
                if (lb.Count == 0) continue;
                var pos = PosAt(p, t); float s = p.size * ScaleAt(p, t); float yaw = p.def != null ? p.def.F("facing", 0) : 0;
                foreach (var l in lb) if (Clearance.Place(l, pos, yaw, s, p.id + " (" + p.type + ")", out var b)) outList.Add(b);
            }
        }
    }
}
