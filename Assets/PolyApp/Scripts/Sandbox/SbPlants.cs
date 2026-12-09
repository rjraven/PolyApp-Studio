// [sandbox] Things that grow, placed by rules instead of by hand:
//   trees   - fir (layered drooping branch whorls), oak (branching limbs + leaf sprays), dead, bush. A few mesh variants per
//             kind are grown from the seed and re-used with their own turn and size.
//   scatter - "put N of these here": keeps off roads, houses, places where the cast stands, steep ground and each other.
//   grass   - blade cards over the land where grass would really grow: none on roads, paving, rock or under a house, thin and
//             short where people walk (road edges, places), tall weeds along walls and fences, sparse under trees, flowers
//             and seeding grass in patches. Moved by the wind shader.
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    /// <summary>Points with a radius in buckets, for "is anything near here" questions.</summary>
    public class SbGrid
    {
        readonly Dictionary<long, List<(Vector2 p, float r)>> cells = new Dictionary<long, List<(Vector2, float)>>(); const float C = 8f;
        static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;
        public void Add(Vector2 p, float r) { long k = Key(Mathf.FloorToInt(p.x / C), Mathf.FloorToInt(p.y / C)); if (!cells.TryGetValue(k, out var l)) cells[k] = l = new List<(Vector2, float)>(); l.Add((p, r)); }
        /// <summary>Smallest (distance - radius) to anything within `reach` (large number if nothing).</summary>
        public float Gap(Vector2 p, float reach)
        {
            float best = 1e9f; int n = Mathf.CeilToInt(reach / C); int cx = Mathf.FloorToInt(p.x / C), cz = Mathf.FloorToInt(p.y / C);
            for (int j = -n; j <= n; j++) for (int i = -n; i <= n; i++)
                    if (cells.TryGetValue(Key(cx + i, cz + j), out var l)) foreach (var e in l) best = Mathf.Min(best, (e.p - p).magnitude - e.r);
            return best;
        }
    }

    public static class SbPlants
    {
        public static readonly string[] TreeTypes = { "fir", "oak", "dead", "bush" };
        static string TreeKind(string t)
        {
            switch ((t ?? "fir").ToLowerInvariant())
            {
                case "fir": case "spruce": case "pine": case "conifer": return "fir";
                case "oak": case "broadleaf": case "beech": case "maple": case "tree": case "elm": return "oak";
                case "dead": case "bare": case "snag": return "dead";
                case "bush": case "shrub": case "hedge": return "bush";
            }
            return null;
        }
        static float NominalH(string k) => k == "fir" ? 18f : k == "oak" ? 11f : k == "dead" ? 9f : 1.3f;

        class Variant { public Mesh trunk, leaves, snow; public float crownR; }
        class Inst { public string kind; public Vector2 p; public float h, yaw; public int variant; public bool snow; }

        static Color32 Tint(float k, float r, float g, float b, float wind) => new Color32((byte)Mathf.Clamp(k * r * 255, 0, 255), (byte)Mathf.Clamp(k * g * 255, 0, 255), (byte)Mathf.Clamp(k * b * 255, 0, 255), (byte)Mathf.Clamp(wind * 255, 0, 255));
        static float R(System.Random r, float a, float b) => a + (float)r.NextDouble() * (b - a);

        // ---------------------------------------------------------------- fir
        /// <summary>One fir branch: a strip of the needle card along a curve that leaves the trunk at `pitch` (radians, + = up)
        /// and bends by `curl` over its length; the card's edges hang; lower branches get hanging twigs underneath.</summary>
        static void FirBranch(SbMesh f, Vector3 o, Vector3 dir, float len, float pitch, float curl, float k, bool fin, System.Random r, SbMesh sn = null)
        {
            if (sn != null)
            {
                // [snow] a soft pad of snow lying on the bough (its own mesh, snow material): seen from the side and from above
                // the tree is white, from underneath the dark needles show
                Vector3 sd = Vector3.Cross(Vector3.up, dir).normalized; float w0 = len * .3f, lift = .03f + len * .012f; int sb = sn.v.Count; Vector3 cc = o; float an = pitch;
                for (int i = 0; i <= 4; i++)
                {
                    float s = i / 4f, w = w0 * (i == 4 ? .3f : Mathf.Lerp(.8f, .62f, s)), drop = len * .13f * (.3f + s) * (w / w0);
                    Vector3 c0 = cc + Vector3.up * lift;
                    sn.Add(c0 - sd * w - Vector3.up * drop, (Vector3.up - sd * .6f).normalized, new Vector2(-w, s * len));
                    sn.Add(c0 + Vector3.up * (w0 * .12f), Vector3.up, new Vector2(0, s * len));
                    sn.Add(c0 + sd * w - Vector3.up * drop, (Vector3.up + sd * .6f).normalized, new Vector2(w, s * len));
                    cc += (dir * Mathf.Cos(an) + Vector3.up * Mathf.Sin(an)) * (len / 4f); an += curl / 4f;
                }
                for (int i = 0; i < 4; i++)
                {
                    int q = sb + i * 3;
                    sn.tri.Add(q); sn.tri.Add(q + 3); sn.tri.Add(q + 1); sn.tri.Add(q + 1); sn.tri.Add(q + 3); sn.tri.Add(q + 4);
                    sn.tri.Add(q + 1); sn.tri.Add(q + 4); sn.tri.Add(q + 2); sn.tri.Add(q + 2); sn.tri.Add(q + 4); sn.tri.Add(q + 5);
                }
            }
            const int seg = 4; Vector3 side = Vector3.Cross(Vector3.up, dir).normalized; float hw = len * .3f;
            int b = f.v.Count; float cr = R(r, .9f, 1.08f), cb = R(r, .88f, 1.08f);
            var pos = new Vector3[seg + 1]; Vector3 c = o; float ang = pitch;
            for (int i = 0; i <= seg; i++)
            {
                pos[i] = c; float s = i / (float)seg;
                c += (dir * Mathf.Cos(ang) + Vector3.up * Mathf.Sin(ang)) * (len / seg); ang += curl / seg;
                Vector3 nrm = (Vector3.up * .95f + dir * .4f).normalized; float drop = len * .13f * (.3f + s);
                var col = Tint(k * Mathf.Lerp(.42f, 1.05f, Mathf.Sqrt(s)), cr, 1, cb, s * .45f);
                f.v.Add(pos[i] - side * hw - Vector3.up * drop); f.v.Add(pos[i]); f.v.Add(pos[i] + side * hw - Vector3.up * drop);
                f.n.Add((nrm - side * .4f).normalized); f.n.Add(nrm); f.n.Add((nrm + side * .4f).normalized);
                f.uv.Add(new Vector2(0, s)); f.uv.Add(new Vector2(.5f, s)); f.uv.Add(new Vector2(1, s));
                f.col.Add(col); f.col.Add(col); f.col.Add(col);
            }
            for (int i = 0; i < seg; i++)
            {
                int q = b + i * 3;
                f.tri.Add(q); f.tri.Add(q + 3); f.tri.Add(q + 1); f.tri.Add(q + 1); f.tri.Add(q + 3); f.tri.Add(q + 4);
                f.tri.Add(q + 1); f.tri.Add(q + 4); f.tri.Add(q + 2); f.tri.Add(q + 2); f.tri.Add(q + 4); f.tri.Add(q + 5);
            }
            if (!fin) return;
            b = f.v.Count;
            for (int i = 0; i <= seg; i++)
            {
                float s = i / (float)seg; var col = Tint(k * Mathf.Lerp(.36f, .8f, s), cr, 1, cb, s * .55f);
                Vector3 nrm = (Vector3.up * .5f + dir * .6f + side * .2f).normalized;
                f.v.Add(pos[i]); f.v.Add(pos[i] - Vector3.up * (hw * 1.05f));
                f.n.Add(nrm); f.n.Add(nrm);
                f.uv.Add(new Vector2(.5f, s)); f.uv.Add(new Vector2(1f, s)); f.col.Add(col); f.col.Add(col);
            }
            for (int i = 0; i < seg; i++) { int q = b + i * 2; f.tri.Add(q); f.tri.Add(q + 2); f.tri.Add(q + 1); f.tri.Add(q + 1); f.tri.Add(q + 2); f.tri.Add(q + 3); }
        }

        static Variant Fir(int seed, bool snow = false)
        {
            var r = new System.Random(seed); float H = NominalH("fir"); var tr = new SbMesh(); var f = new SbMesh(); var sn = snow ? new SbMesh() : null;
            // trunk: tapering, a slight lean and bend, root flare into the ground
            var pts = new List<Vector3>(); var rr = new List<float>(); float bx = R(r, -.25f, .25f), bz = R(r, -.25f, .25f), r0 = .15f + H * .012f;
            for (int i = 0; i <= 9; i++)
            {
                float t = i / 9f, y = Mathf.Lerp(-.6f, H, t);
                pts.Add(new Vector3(bx * Mathf.Sin(t * 2.2f), y, bz * Mathf.Sin(t * 1.7f + 1)));
                rr.Add(i == 0 ? r0 * 1.6f : i == 1 ? r0 * 1.12f : Mathf.Lerp(r0, .02f, Mathf.Pow(t, 1.15f)));
            }
            tr.Tube(pts, rr, 9, false, Mathf.Max(1, Mathf.Round(2 * Mathf.PI * r0)), false);
            Vector3 At(float y) { float t = Mathf.InverseLerp(-.6f, H, y); return new Vector3(bx * Mathf.Sin(t * 2.2f), y, bz * Mathf.Sin(t * 1.7f + 1)); }
            float yb = H * R(r, .13f, .2f), maxLen = H * R(r, .17f, .21f), tone = R(r, .8f, 1.02f);
            // a few dead stubs under the crown
            for (int i = 0; i < 6; i++) { float y = yb * R(r, .4f, .95f), a = R(r, 0, 6.283f); Vector3 d = new Vector3(Mathf.Cos(a), -.1f, Mathf.Sin(a)); tr.Tube(new[] { At(y), At(y) + d * R(r, .5f, 1.4f) }, new[] { .035f, .012f }, 5, false, 1, false); }
            // whorls from the lowest branches to the very tip: long drooping boughs below, short raised ones at the top
            for (float y = yb; y < H * .99f;)
            {
                float t = Mathf.InverseLerp(yb, H, y);
                float len = (maxLen * Mathf.Pow(1 - t, .75f) + .22f) * R(r, .9f, 1.08f);
                int nb = t < .55f ? r.Next(6, 9) : t < .88f ? r.Next(5, 7) : 4; float a0 = R(r, 0, 6.283f);
                for (int b = 0; b < nb; b++)
                {
                    float a = a0 + b * 6.283f / nb + R(r, -.3f, .3f); Vector3 dir = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                    float pitch = Mathf.Lerp(-.5f, .75f, Mathf.Pow(t, 1.25f)) + R(r, -.12f, .12f), curl = Mathf.Lerp(.55f, .1f, t);
                    FirBranch(f, At(y + R(r, -.12f, .12f)), dir, len * R(r, .78f, 1.12f), pitch, curl, tone * R(r, .82f, 1.08f), t < .6f, r, sn);
                }
                y += Mathf.Lerp(H * .04f, H * .02f, t) * R(r, .85f, 1.2f);
            }
            return new Variant { trunk = tr.ToMesh("SbFirTrunk"), leaves = f.ToMesh("SbFirLeaves", false, false), snow = sn != null && sn.Count > 0 ? sn.ToMesh("SbFirSnow", true, false) : null, crownR = maxLen };
        }

        // ---------------------------------------------------------------- broadleaf / dead / bush
        static void Cluster(SbMesh f, Vector3 c, float size, Vector3 crownC, float crownR, System.Random r, float tone)
        {
            float outer = Mathf.Clamp01((c - crownC).magnitude / Mathf.Max(.1f, crownR));
            float k = tone * Mathf.Lerp(.38f, 1.05f, outer * outer) * Mathf.Lerp(.82f, 1.05f, Mathf.Clamp01((c.y - crownC.y) / Mathf.Max(.1f, crownR) * .5f + .5f));
            float cr = R(r, .86f, 1.12f), cb = R(r, .8f, 1.05f);
            for (int q = 0; q < 3; q++)
            {
                var rot = Quaternion.Euler(R(r, -35, 35) + (q == 2 ? 70 : 0), R(r, 0, 180) + q * 60, R(r, -25, 25));
                Vector3 X = rot * Vector3.right * (size * .5f), Y = rot * Vector3.up * (size * .5f); int b = f.v.Count;
                Vector3[] p = { c - X - Y, c + X - Y, c + X + Y, c - X + Y };
                for (int i = 0; i < 4; i++)
                {
                    f.v.Add(p[i]); f.n.Add(((p[i] - crownC).normalized + Vector3.up * .35f).normalized);
                    f.col.Add(Tint(k, cr, 1, cb, Mathf.Lerp(.35f, 1f, outer)));
                }
                f.uv.Add(new Vector2(0, 0)); f.uv.Add(new Vector2(1, 0)); f.uv.Add(new Vector2(1, 1)); f.uv.Add(new Vector2(0, 1));
                f.tri.Add(b); f.tri.Add(b + 1); f.tri.Add(b + 2); f.tri.Add(b); f.tri.Add(b + 2); f.tri.Add(b + 3);
            }
        }

        static void Limb(SbMesh tr, SbMesh f, Vector3 p, Vector3 dir, float len, float rad, int depth, bool leaves, Vector3 crownC, float crownR, System.Random r, float tone)
        {
            // a bent limb: four points, curving up and aside
            var pts = new List<Vector3> { p }; var rr = new List<float> { rad }; Vector3 d = dir.normalized; Vector3 q = p;
            Vector3 bend = new Vector3(R(r, -1, 1), R(r, .1f, .9f), R(r, -1, 1)).normalized;
            for (int i = 1; i <= 3; i++) { d = (d + bend * .22f).normalized; q += d * (len / 3f); pts.Add(q); rr.Add(rad * Mathf.Lerp(1, .62f, i / 3f)); }
            tr.Tube(pts, rr, depth >= 2 ? 8 : 6, depth == 0 || rad < .05f, Mathf.Max(1, Mathf.Round(2 * Mathf.PI * rad)), false);
            if (depth <= 0 || rad < .045f)
            {
                if (leaves) { Cluster(f, q, crownR * R(r, .3f, .44f), crownC, crownR, r, tone); Cluster(f, pts[2] + new Vector3(R(r, -.4f, .4f), R(r, 0, .5f), R(r, -.4f, .4f)), crownR * R(r, .26f, .38f), crownC, crownR, r, tone); }
                return;
            }
            int n = r.Next(2, 4);
            for (int i = 0; i < n; i++)
            {
                float a = R(r, 0, 6.283f), spread = R(r, .35f, .85f);
                Vector3 perp = Vector3.Cross(d, new Vector3(Mathf.Cos(a), .2f, Mathf.Sin(a))).normalized;
                Vector3 nd = (d + perp * spread + Vector3.up * .25f).normalized;
                Limb(tr, f, q, nd, len * R(r, .62f, .8f), rad * R(r, .55f, .68f), depth - 1, leaves, crownC, crownR, r, tone);
            }
            if (depth >= 2 && r.NextDouble() < .7) { float a = R(r, 0, 6.283f); Limb(tr, f, pts[2], (d * .4f + new Vector3(Mathf.Cos(a), .5f, Mathf.Sin(a))).normalized, len * .6f, rad * .45f, depth - 2, leaves, crownC, crownR, r, tone); }
        }

        static Variant Broad(int seed, bool leaves)
        {
            var r = new System.Random(seed); float H = NominalH(leaves ? "oak" : "dead"); var tr = new SbMesh(); var f = new SbMesh();
            float hT = H * R(r, .26f, .36f), r0 = .2f + H * .018f, crownR = H * R(r, .34f, .42f), tone = R(r, .85f, 1.08f);
            Vector3 crownC = new Vector3(0, hT + (H - hT) * .55f, 0);
            var pts = new List<Vector3>(); var rr = new List<float>(); float lx = R(r, -.35f, .35f), lz = R(r, -.35f, .35f);
            for (int i = 0; i <= 5; i++) { float t = i / 5f; pts.Add(new Vector3(lx * t * t, Mathf.Lerp(-.6f, hT, t), lz * t * t)); rr.Add(i == 0 ? r0 * 1.7f : i == 1 ? r0 * 1.15f : Mathf.Lerp(r0, r0 * .78f, t)); }
            tr.Tube(pts, rr, 10, false, Mathf.Max(1, Mathf.Round(2 * Mathf.PI * r0)), false);
            Vector3 top = pts[pts.Count - 1]; int nl = r.Next(3, 5); float a0 = R(r, 0, 6.283f);
            for (int i = 0; i < nl; i++)
            {
                float a = a0 + i * 6.283f / nl + R(r, -.4f, .4f);
                Vector3 d = new Vector3(Mathf.Cos(a) * R(r, .5f, .9f), 1f, Mathf.Sin(a) * R(r, .5f, .9f)).normalized;
                Limb(tr, f, top - Vector3.up * .2f, d, (H - hT) * R(r, .42f, .55f), r0 * R(r, .5f, .62f), leaves ? 2 : 3, leaves, crownC, crownR, r, tone);
            }
            Limb(tr, f, top - Vector3.up * .2f, new Vector3(R(r, -.2f, .2f), 1, R(r, -.2f, .2f)), (H - hT) * .5f, r0 * .6f, leaves ? 2 : 3, leaves, crownC, crownR, r, tone);
            if (leaves)
            {
                // fill the canopy: sprays over a lumpy dome
                // lumps of the crown (each its own little dome), so the outline is broken, not a ball
                int nl2 = r.Next(6, 9); var lumps = new Vector3[nl2]; var lr = new float[nl2];
                for (int i = 0; i < nl2; i++)
                {
                    float a = R(r, 0, 6.283f), e = Mathf.Asin(R(r, -.1f, 1f)), rad = crownR * R(r, .45f, .8f);
                    lumps[i] = crownC + new Vector3(Mathf.Cos(a) * Mathf.Cos(e) * rad, Mathf.Sin(e) * rad * .8f, Mathf.Sin(a) * Mathf.Cos(e) * rad); lr[i] = crownR * R(r, .32f, .5f);
                }
                int n = 120;
                for (int i = 0; i < n; i++)
                {
                    int li = i % nl2; float a = R(r, 0, 6.283f), e = Mathf.Asin(R(r, -.45f, 1f)), rad = lr[li] * R(r, .6f, 1f);
                    Vector3 p = lumps[li] + new Vector3(Mathf.Cos(a) * Mathf.Cos(e) * rad, Mathf.Sin(e) * rad * .85f, Mathf.Sin(a) * Mathf.Cos(e) * rad);
                    Cluster(f, p, crownR * R(r, .26f, .42f), crownC, crownR, r, tone);
                }
            }
            return new Variant { trunk = tr.ToMesh(leaves ? "SbOakTrunk" : "SbDeadTree"), leaves = leaves ? f.ToMesh("SbOakLeaves", false, false) : null, crownR = leaves ? crownR : 1.2f };
        }

        static Variant Bush(int seed)
        {
            var r = new System.Random(seed); var f = new SbMesh(); float tone = R(r, .8f, 1f); Vector3 cc = new Vector3(0, .45f, 0);
            int n = r.Next(6, 10);
            for (int i = 0; i < n; i++) Cluster(f, new Vector3(R(r, -.55f, .55f), R(r, .25f, 1.0f), R(r, -.55f, .55f)), R(r, .7f, 1.05f), cc, 1f, r, tone);
            return new Variant { trunk = null, leaves = f.ToMesh("SbBush", false, false), crownR = .9f };
        }

        // ---------------------------------------------------------------- placing
        static bool RoadNear(SbTerrain ter, float x, float z, float keep)
        {
            if (ter.Path(x, z) > .5f || ter.Paved(x, z) > .5f) return true;
            if (keep <= 0) return false;
            for (int i = 0; i < 8; i++) { float a = i * .7854f, px = x + Mathf.Cos(a) * keep, pz = z + Mathf.Sin(a) * keep; if (ter.Path(px, pz) > .5f || ter.Paved(px, pz) > .5f) return true; }
            return false;
        }

        /// <summary>Trees: explicit ones ({"type", "at", "height"}) and scatters ({"type": [...], "count": N, rules}). Returns what was placed.</summary>
        public static void Trees(SbCtx cx, List<object> list, SbGrid placeGrid)
        {
            if (list == null) return;
            var insts = new List<Inst>(); var treeGrid = new SbGrid(); var ter = cx.ter; int si = 0;
            foreach (var o in list)
            {
                if (!(o is Dictionary<string, object> d)) continue; si++;
                var kinds = new List<string>();
                if (d.Get("type") is List<object> tl) { foreach (var t in tl) { var kk = TreeKind(t as string); if (kk != null) kinds.Add(kk); else cx.Warn("unknown tree type \"" + t + "\" (trees: fir oak dead bush)"); } }
                else { var kk = TreeKind(d.S("type", "fir")); if (kk != null) kinds.Add(kk); else cx.Warn("unknown tree type \"" + d.S("type", "") + "\" (trees: fir oak dead bush)"); }
                if (kinds.Count == 0) continue;
                bool snowy = d.Has("snow") && (d.Get("snow") is bool sb0 ? sb0 : d.F("snow", 1f) > 0);   // snow lying on the boughs (firs)
                var hr = JsonExt.Floats(d.Get("height")); var rnd = new System.Random(cx.seed * 101 + si * 977 + d.I("seed", 0));
                float Hgt(string k) { float n = NominalH(k); if (hr != null && hr.Length >= 2) return R(rnd, hr[0], hr[1]); if (d.Get("height") is double hd) return (float)hd; return n * R(rnd, .82f, 1.25f); }
                if (d.Has("at") && !d.Has("count") && !d.Has("density"))
                {
                    var p = SbBuild.V2(d.Get("at"), Vector2.zero); string k = kinds[0];
                    insts.Add(new Inst { kind = k, p = p, h = Hgt(k), yaw = R(rnd, 0, 360), variant = rnd.Next(0, 4), snow = snowy }); treeGrid.Add(p, 0);
                    continue;
                }
                // a scatter
                float beyond = d.F("beyond", 30); float x0 = ter.x0 - beyond, z0 = ter.z0 - beyond, x1 = ter.x0 + ter.sizeX + beyond, z1 = ter.z0 + ter.sizeZ + beyond;
                var rc = JsonExt.Floats(d.Get("rect")); var ci = JsonExt.Floats(d.Get("circle")); var rg = JsonExt.Floats(d.Get("ring"));
                if (rc != null && rc.Length >= 4) { x0 = Mathf.Min(rc[0], rc[2]); z0 = Mathf.Min(rc[1], rc[3]); x1 = Mathf.Max(rc[0], rc[2]); z1 = Mathf.Max(rc[1], rc[3]); }
                else if (ci != null && ci.Length >= 3) { x0 = ci[0] - ci[2]; x1 = ci[0] + ci[2]; z0 = ci[1] - ci[2]; z1 = ci[1] + ci[2]; }
                else if (rg != null && rg.Length >= 4) { x0 = rg[0] - rg[3]; x1 = rg[0] + rg[3]; z0 = rg[1] - rg[3]; z1 = rg[1] + rg[3]; }
                float area = (x1 - x0) * (z1 - z0);
                int count = d.Has("count") ? d.I("count", 50) : Mathf.RoundToInt(d.F("density", 1f) * area / 100f);
                bool bush = kinds[0] == "bush";
                float minDist = d.F("min_dist", bush ? 1.6f : 5f), keepRoad = d.F("keep_road", bush ? .8f : 3f), keepHouse = d.F("keep_house", bush ? .7f : 5f), keepPlace = d.F("keep_place", bush ? 2.5f : 11f);
                float maxSlope = d.F("max_slope", .4f), clump = Mathf.Clamp01(d.F("clump", .35f)), clumpSize = Mathf.Max(5, d.F("clump_size", 38));
                int placed = 0, tries = count * 30;
                for (int t = 0; t < tries && placed < count; t++)
                {
                    float x = R(rnd, x0, x1), z = R(rnd, z0, z1); var p = new Vector2(x, z);
                    if (ci != null && ci.Length >= 3 && (p - new Vector2(ci[0], ci[1])).magnitude > ci[2]) continue;
                    if (rg != null && rg.Length >= 4) { float dd = (p - new Vector2(rg[0], rg[1])).magnitude; if (dd < rg[2] || dd > rg[3]) continue; }
                    if (clump > 0 && SbNoise.Fbm(x / clumpSize, z / clumpSize, 0, 0, cx.seed + si * 7, 3) < .5f + (clump - .5f) * .3f - .08f) continue;
                    if (ter.Inside(x, z))
                    {
                        if (RoadNear(ter, x, z, keepRoad)) continue;
                        if (ter.PadSd(x, z) < keepHouse) continue;
                        if (ter.Slope(x, z) > maxSlope) continue;
                    }
                    else if (ter.Slope(x, z) > maxSlope + .15f) continue;
                    if (placeGrid.Gap(p, keepPlace + 2) < keepPlace) continue;
                    if (treeGrid.Gap(p, minDist + 2) < minDist) continue;
                    foreach (var a in ter.areas) if (a.paved && (p - a.at).magnitude < (a.circle ? a.r : Mathf.Max(a.hx, a.hz)) + keepRoad) goto next;
                    string k = kinds[rnd.Next(kinds.Count)];
                    insts.Add(new Inst { kind = k, p = p, h = Hgt(k), yaw = R(rnd, 0, 360), variant = rnd.Next(0, 4), snow = snowy }); treeGrid.Add(p, 0); placed++;
                    next:;
                }
                if (placed < count) cx.Warn("tree scatter " + si + ": only " + placed + " of " + count + " fit the rules (area too small, or min_dist / keep_* too large)");
            }
            // meshes: 4 variants per kind, grown once
            var variants = new Dictionary<string, Variant>();
            Variant Var(string kind, int v, bool snow)
            {
                snow &= kind == "fir";
                string key = kind + v + (snow ? "s" : ""); if (variants.TryGetValue(key, out var q)) return q;
                int sd = cx.seed * 53 + v * 17 + kind.GetHashCode() % 1000;
                q = kind == "fir" ? Fir(sd, snow) : kind == "oak" ? Broad(sd, true) : kind == "dead" ? Broad(sd, false) : Bush(sd);
                if (q.trunk != null) cx.meshes.Add(q.trunk); if (q.leaves != null) cx.meshes.Add(q.leaves); if (q.snow != null) cx.meshes.Add(q.snow);
                variants[key] = q; return q;
            }
            Material bark = SbMats.Lit("bark", Color.white), firLeaf = SbMats.Foliage("fir_cards", new Color(.92f, 1f, .96f), .05f, .22f, 0, .3f), oakLeaf = SbMats.Foliage("leaf_cards", Color.white, .1f, .4f, 0, .4f),
                bushLeaf = SbMats.Foliage("leaf_cards", new Color(.85f, .95f, .82f), .07f, .35f, 0, .4f), deadBark = SbMats.Lit("bark", new Color(.82f, .8f, .76f));
            Material firLeafSnow = null, firSnow = null;   // [snow] snow-laden firs barely move and carry pads of snow
            var holder = cx.Node("Trees", null, Vector3.zero, 0, false);
            var counts = new Dictionary<string, int>();
            foreach (var it in insts)
            {
                var v = Var(it.kind, it.variant, it.snow); float s = it.h / NominalH(it.kind);
                float y = ter.Height(it.p.x, it.p.y) - (it.kind == "bush" ? .05f : .15f);
                var t = cx.Node("Tree_" + it.kind, holder, new Vector3(it.p.x, y, it.p.y), it.yaw, false); t.localScale = Vector3.one * s;
                if (v.trunk != null) { cx.Emit("TREE_" + it.kind, v.trunk, it.kind == "dead" ? deadBark : bark, t, true); cx.tris += v.trunk.triangles.Length / 3; }
                if (v.snow != null)
                {
                    if (firSnow == null) { firSnow = SbMats.Lit("snow", Color.white, 1.6f, .7f); firLeafSnow = SbMats.Foliage("fir_cards", new Color(.74f, .88f, .86f), .012f, .22f, 0, .3f); }
                    cx.Emit("PROP_fern_firsnow", v.snow, firSnow, t, false);
                    if (v.leaves != null) cx.Emit("PROP_fern_fir", v.leaves, firLeafSnow, t, false);
                }
                else if (v.leaves != null) { cx.Emit("PROP_fern_" + it.kind, v.leaves, it.kind == "fir" ? firLeaf : it.kind == "bush" ? bushLeaf : oakLeaf, t, false); }
                float cr = v.crownR * s;
                cx.trees.Add((it.p, cr, it.kind));
                if (it.kind != "bush") { cx.Blocker(new Vector3(it.p.x - .35f, 0, it.p.y), new Vector3(it.p.x + .35f, 0, it.p.y), .7f); ter.Darken(it.p.x, it.p.y, cr * 1.15f, it.snow ? .22f : it.kind == "dead" ? .9f : .6f); }
                counts[it.kind] = counts.TryGetValue(it.kind, out var c0) ? c0 + 1 : 1;
            }
            foreach (var kv in counts) cx.built.Add(new Dictionary<string, object> { { "type", "trees" }, { "kind", kv.Key }, { "count", (double)kv.Value } });
        }

        // ---------------------------------------------------------------- grass
        public static void Grass(SbCtx cx, Dictionary<string, object> g, SbGrid placeGrid)
        {
            if (g != null && g.Get("on") is bool on && !on) return;
            var ter = cx.ter; var rnd = new System.Random(cx.seed * 71 + 9);
            float density = (g != null ? g.F("density", 3f) : 3f) * (cx.quality >= 2 ? 1.5f : 1f);
            var hr = g != null ? JsonExt.Floats(g.Get("height")) : null; float h0 = hr != null && hr.Length >= 2 ? hr[0] : .16f, h1 = hr != null && hr.Length >= 2 ? hr[1] : .4f;
            float flowers = g != null ? g.F("flowers", .5f) : .5f, clearPlace = g != null ? g.F("clear_places", 1.6f) : 1.6f, coreR = g != null ? g.F("core", 0) : 0;
            // the lived-in core gets the full density; far land gets a third
            Vector2 core = Vector2.zero; int cn = 0; foreach (var p in cx.places) { core += new Vector2(p.p.x, p.p.z); cn++; }
            if (cn > 0) core /= cn; if (coreR <= 0) { foreach (var p in cx.places) coreR = Mathf.Max(coreR, (new Vector2(p.p.x, p.p.z) - core).magnitude); coreR += 28; }
            var solid = new SbGrid(); foreach (var s in cx.solids) solid.Add(s.p, s.r);
            var treeG = new SbGrid(); foreach (var t in cx.trees) treeG.Add(t.p, t.type == "bush" ? .5f : t.r * .85f);
            var trunkG = new SbGrid(); foreach (var t in cx.trees) if (t.type != "bush") trunkG.Add(t.p, .45f);
            const float chunk = 24f; var chunks = new Dictionary<long, SbMesh>(); int tufts = 0;
            int nxc = Mathf.FloorToInt(ter.sizeX), nzc = Mathf.FloorToInt(ter.sizeZ);
            for (int j = 0; j < nzc; j++)
                for (int i = 0; i < nxc; i++)
                {
                    float cx0 = ter.x0 + i, cz0 = ter.z0 + j;
                    float far = Mathf.Clamp01(((new Vector2(cx0, cz0) - core).magnitude - coreR) / 30f);
                    float dn = density * Mathf.Lerp(1f, .3f, far);
                    int n = (int)dn + (rnd.NextDouble() < dn - (int)dn ? 1 : 0);
                    for (int q = 0; q < n; q++)
                    {
                        float x = cx0 + (float)rnd.NextDouble(), z = cz0 + (float)rnd.NextDouble(); var p2 = new Vector2(x, z);
                        float path = ter.Path(x, z), paved = ter.Paved(x, z);
                        if (paved > .4f || path > .52f || ter.Rock(x, z) > .5f) continue;
                        float sd = ter.PadSd(x, z); if (sd < .3f) continue;
                        if (solid.Gap(p2, 4) < .05f || trunkG.Gap(p2, 2) < 0) continue;
                        float k = 1, hk = 1; int cell = 0;
                        float bald = SbNoise.Fbm(x / 13f, z / 13f, 0, 0, cx.seed + 3, 3); k *= SbNoise.SS(.24f, .42f, bald);
                        float edge = Mathf.Max(path, paved * 1.2f);
                        if (edge > .25f) { k *= .55f; hk *= .6f; cell = 3; }                       // trodden road edge: thin, short, dry
                        bool shade = treeG.Gap(p2, 12) < 0;
                        if (shade) { k *= .4f; hk *= .8f; }
                        if (sd < 1.5f) { hk *= 1.5f; k *= 1.25f; cell = rnd.NextDouble() < .5 ? 2 : 1; }   // weeds grow up the walls
                        else if (solid.Gap(p2, 4) < .5f) { hk *= 1.35f; cell = 1; }                  // and round wells, carts, posts
                        float pg = placeGrid.Gap(p2, clearPlace + 1);
                        if (pg < clearPlace) { hk *= Mathf.Lerp(.4f, 1f, Mathf.Clamp01(pg / clearPlace)); k *= .7f; }
                        if (rnd.NextDouble() > k) continue;
                        if (cell == 0)
                        {
                            float fl = SbNoise.Fbm(x / 8f, z / 8f, 0, 0, cx.seed + 11, 3), tall = SbNoise.Fbm(x / 21f, z / 21f, 0, 0, cx.seed + 17, 3), dry = SbNoise.Fbm(x / 30f, z / 30f, 0, 0, cx.seed + 23, 2);
                            if (fl > .66f - flowers * .1f && rnd.NextDouble() < flowers) cell = 2;
                            else if (tall > .57f && rnd.NextDouble() < .55f) { cell = 1; hk *= 1.45f; }
                            else if (dry > .6f && rnd.NextDouble() < .5f) cell = 3;
                        }
                        float y = ter.Height(x, z); var nrm = ter.Normal(x, z);
                        long key = ((long)Mathf.FloorToInt((x - ter.x0) / chunk) << 32) ^ (uint)Mathf.FloorToInt((z - ter.z0) / chunk);
                        if (!chunks.TryGetValue(key, out var mb)) chunks[key] = mb = new SbMesh();
                        float h = R(rnd, h0, h1) * hk, w = Mathf.Max(.3f, h * R(rnd, 1.25f, 1.9f)) * (cell == 1 ? .8f : 1f), yaw = R(rnd, 0, Mathf.PI);
                        float kk = R(rnd, .8f, 1.12f) * (shade ? .8f : 1f); var cTop = Tint(kk, R(rnd, .92f, 1.1f), 1, R(rnd, .85f, 1.05f), 1); var cBot = Tint(kk * .62f, 1, 1, 1, 0);
                        float u0 = (cell % 2) * .5f + .006f, u1 = u0 + .488f, v0 = (cell / 2) * .5f + .004f, v1 = v0 + .486f;
                        Vector3 baseP = new Vector3(x, y - .04f, z), up = (Vector3.up * .8f + nrm * .2f).normalized; Vector3 leanV = new Vector3(R(rnd, -.12f, .12f), 0, R(rnd, -.12f, .12f)) * h;
                        int nq = h > .45f ? 3 : 2;
                        for (int qd = 0; qd < nq; qd++)
                        {
                            float a = yaw + qd * Mathf.PI / nq; Vector3 dir = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * (w * .5f);
                            dir.y = -(nrm.x * dir.x + nrm.z * dir.z);   // follow the slope
                            int b = mb.v.Count;
                            mb.v.Add(baseP - dir); mb.v.Add(baseP + dir); mb.v.Add(baseP + dir + up * h + leanV); mb.v.Add(baseP - dir + up * h + leanV);
                            mb.n.Add(up); mb.n.Add(up); mb.n.Add(up); mb.n.Add(up);
                            mb.uv.Add(new Vector2(u0, v0)); mb.uv.Add(new Vector2(u1, v0)); mb.uv.Add(new Vector2(u1, v1)); mb.uv.Add(new Vector2(u0, v1));
                            mb.col.Add(cBot); mb.col.Add(cBot); mb.col.Add(cTop); mb.col.Add(cTop);
                            mb.tri.Add(b); mb.tri.Add(b + 1); mb.tri.Add(b + 2); mb.tri.Add(b); mb.tri.Add(b + 2); mb.tri.Add(b + 3);
                        }
                        tufts++;
                    }
                }
            var mat = SbMats.Foliage("grass_cards", SbMats.Hex(g != null ? g.S("tint", null) : null, Color.white), g != null ? g.F("wind", .05f) : .05f, .3f, 1f, .32f);
            var holder = cx.Node("Grass", null, Vector3.zero, 0, false); int ci = 0;
            foreach (var kv in chunks) { cx.tris += kv.Value.tri.Count / 3; cx.Emit("PROP_grass_" + ci++, kv.Value, mat, holder, false, false, false); }
            cx.grassTufts = tufts;
        }

        /// <summary>Loose stones over the land: more on slopes, none on roads or under houses.</summary>
        public static void Rocks(SbCtx cx, Dictionary<string, object> d)
        {
            if (d == null) return;
            int count = d.I("count", 40); var rr = JsonExt.Floats(d.Get("r")); float r0 = rr != null && rr.Length >= 2 ? rr[0] : .12f, r1 = rr != null && rr.Length >= 2 ? rr[1] : .7f;
            var rnd = new System.Random(cx.seed * 19 + 4); var ter = cx.ter; var mb = new SbMesh(); int placed = 0;
            for (int t = 0; t < count * 20 && placed < count; t++)
            {
                float x = R(rnd, ter.x0 + 4, ter.x0 + ter.sizeX - 4), z = R(rnd, ter.z0 + 4, ter.z0 + ter.sizeZ - 4);
                if (ter.Path(x, z) > .3f || ter.Paved(x, z) > .2f || ter.PadSd(x, z) < 1.2f) continue;
                if (rnd.NextDouble() > .25 + ter.Slope(x, z) * 4) continue;
                float r = Mathf.Lerp(r0, r1, Mathf.Pow((float)rnd.NextDouble(), 2.2f));
                SbProps.Rock(mb, new Vector3(x, ter.Height(x, z) + r * .12f, z), r, cx.seed + t);
                cx.solids.Add((new Vector2(x, z), r * .9f)); placed++;
            }
            cx.Emit("Rocks_scatter", mb, SbMats.Lit("rock", SbMats.Hex(d.S("tint", null), Color.white)), null, true);
            cx.built.Add(new Dictionary<string, object> { { "type", "rocks" }, { "count", (double)placed } });
        }
    }
}
