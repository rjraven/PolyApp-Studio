// [sandbox] The building kit. Two levels:
//   House()  - a whole timber-framed / stone / plank house from a few numbers (size, floors, roof, door, windows).
//   Parts()  - piece by piece ("type": "build", "parts": [...]): wall (with door / window openings), box, beam (straight or
//              bent), pole / log / rope (round, can sag), roof, floor, stairs, cloth (sagging sheet), cylinder.
// Everything is real geometry with thickness (walls 24 cm, beams stand 3.5 cm proud of the plaster, roofs overhang and sag a
// little), textured in metres. Coordinates inside a building are LOCAL: x = right, y = up from its ground, z = front.
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public static class SbBuild
    {
        public class Opening { public float x, w, y, h; public string kind = "window"; public bool shutters; public string style; }   // style: door look ("flush" = modern office door; default plank)

        public static Vector3 V3(object o, Vector3 def) { var f = JsonExt.Floats(o); if (f == null) return def; return f.Length >= 3 ? new Vector3(f[0], f[1], f[2]) : f.Length == 2 ? new Vector3(f[0], 0, f[1]) : def; }
        public static Vector2 V2(object o, Vector2 def) { var f = JsonExt.Floats(o); return f != null && f.Length >= 2 ? new Vector2(f[0], f[f.Length >= 3 ? 2 : 1]) : def; }

        /// <summary>One group of meshes per material while a thing is being built; Flush() turns them into objects.</summary>
        public class Kit
        {
            public readonly SbCtx cx; public readonly Transform root; public readonly string id;
            readonly Dictionary<Material, SbMesh> by = new Dictionary<Material, SbMesh>(); readonly Dictionary<Material, string> tag = new Dictionary<Material, string>();
            readonly HashSet<Material> soft = new HashSet<Material>();
            public Kit(SbCtx c, Transform r, string i) { cx = c; root = r; id = i; }
            public SbMesh M(Material m, string label = null, bool isSoft = false)
            {
                if (!by.TryGetValue(m, out var mb)) { by[m] = mb = new SbMesh(); tag[m] = label ?? m.name.Replace("Sb_", ""); if (isSoft) soft.Add(m); }
                return mb;
            }
            public SbMesh M(object spec, string fallback) => M(SbMats.Get(spec, fallback));
            public void Flush(string prefix = "")
            {
                foreach (var kv in by) cx.Emit(prefix + tag[kv.Key] + "_" + id, kv.Value, kv.Key, root, !soft.Contains(kv.Key));
                by.Clear();
            }
        }

        // ---------------------------------------------------------------- wall with openings
        /// <summary>A wall from a to b (its centre line at the base), height h, thickness t, outN = the outside. Openings are
        /// cut right through; x = centre along the wall from a, y = sill height.</summary>
        public static void Wall(SbMesh mb, Vector3 a, Vector3 b, float h, float t, Vector3 outN, List<Opening> ops, float uvShift = 0, bool capTop = true)
        {
            Vector3 U = b - a; float L = U.magnitude; if (L < .01f) return; U /= L; Vector3 Y = Vector3.up; float ht = t * .5f;
            var xs = new List<float> { 0, L }; var ys = new List<float> { 0, h };
            if (h > 1.2f) { ys.Add(.45f); ys.Add(h - .35f); }
            if (ops != null) foreach (var o in ops) { xs.Add(Mathf.Clamp(o.x - o.w * .5f, 0, L)); xs.Add(Mathf.Clamp(o.x + o.w * .5f, 0, L)); ys.Add(Mathf.Clamp(o.y, 0, h)); ys.Add(Mathf.Clamp(o.y + o.h, 0, h)); }
            for (float s = 2.5f; s < L - 1; s += 2.5f) xs.Add(s);
            Uniq(xs); Uniq(ys);
            bool Open(float x, float y) { if (ops != null) foreach (var o in ops) if (x > o.x - o.w * .5f && x < o.x + o.w * .5f && y > o.y && y < o.y + o.h) return true; return false; }
            Vector3 P(float x, float y, float s) => a + U * x + Y * y + outN * s;
            for (int i = 0; i < xs.Count - 1; i++)
                for (int j = 0; j < ys.Count - 1; j++)
                {
                    float x0 = xs[i], x1 = xs[i + 1], y0 = ys[j], y1 = ys[j + 1];
                    if (Open((x0 + x1) * .5f, (y0 + y1) * .5f)) continue;
                    mb.Quad(P(x0, y0, ht), P(x0, y1, ht), P(x1, y1, ht), P(x1, y0, ht), new Vector2(x0 + uvShift, y0), new Vector2(x0 + uvShift, y1), new Vector2(x1 + uvShift, y1), new Vector2(x1 + uvShift, y0), outN);
                    float q = uvShift + 7.3f;
                    mb.Quad(P(x0, y0, -ht), P(x0, y1, -ht), P(x1, y1, -ht), P(x1, y0, -ht), new Vector2(x0 + q, y0), new Vector2(x0 + q, y1), new Vector2(x1 + q, y1), new Vector2(x1 + q, y0), -outN);
                }
            if (ops != null)
                foreach (var o in ops)
                {
                    float x0 = Mathf.Clamp(o.x - o.w * .5f, 0, L), x1 = Mathf.Clamp(o.x + o.w * .5f, 0, L), y0 = Mathf.Clamp(o.y, 0, h), y1 = Mathf.Clamp(o.y + o.h, 0, h);
                    mb.Quad(P(x0, y0, -ht), P(x0, y1, -ht), P(x0, y1, ht), P(x0, y0, ht), new Vector2(0, y0), new Vector2(0, y1), new Vector2(t, y1), new Vector2(t, y0), U);
                    mb.Quad(P(x1, y0, -ht), P(x1, y1, -ht), P(x1, y1, ht), P(x1, y0, ht), new Vector2(0, y0), new Vector2(0, y1), new Vector2(t, y1), new Vector2(t, y0), -U);
                    if (y1 < h - .001f) mb.Quad(P(x0, y1, -ht), P(x1, y1, -ht), P(x1, y1, ht), P(x0, y1, ht), new Vector2(x0, 0), new Vector2(x1, 0), new Vector2(x1, t), new Vector2(x0, t), -Y);
                    if (y0 > .001f) mb.Quad(P(x0, y0, -ht), P(x1, y0, -ht), P(x1, y0, ht), P(x0, y0, ht), new Vector2(x0, 0), new Vector2(x1, 0), new Vector2(x1, t), new Vector2(x0, t), Y);
                }
            if (capTop) mb.Quad(P(0, h, -ht), P(L, h, -ht), P(L, h, ht), P(0, h, ht), new Vector2(0, 0), new Vector2(L, 0), new Vector2(L, t), new Vector2(0, t), Y);
            mb.Quad(P(0, 0, -ht), P(0, h, -ht), P(0, h, ht), P(0, 0, ht), new Vector2(0, 0), new Vector2(0, h), new Vector2(t, h), new Vector2(t, 0), -U);
            mb.Quad(P(L, 0, -ht), P(L, h, -ht), P(L, h, ht), P(L, 0, ht), new Vector2(0, 0), new Vector2(0, h), new Vector2(t, h), new Vector2(t, 0), U);
        }
        static void Uniq(List<float> l)
        {
            l.Sort(); for (int i = l.Count - 1; i > 0; i--) if (l[i] - l[i - 1] < .004f) l.RemoveAt(i);
        }

        /// <summary>Triangle of wall above a gable end: base a-b at the eaves, peak `rise` above the middle. curve = the
        /// roof's hollow (the wall's top edge follows it).</summary>
        public static void Gable(SbMesh mb, Vector3 a, Vector3 b, float rise, float t, Vector3 outN, float uvShift = 0, float curve = 0)
        {
            Vector3 U = b - a; float L = U.magnitude; U /= L; float ht = t * .5f; int n = curve > 0 ? 12 : 2;
            float Top(float x) { float k = 1 - Mathf.Abs(2 * x / L - 1); return Mathf.Max(0, rise * k - curve * Mathf.Sin(k * Mathf.PI)); }
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 o = outN * (ht * s);
                for (int i = 0; i < n; i++)
                {
                    float x0 = L * i / n, x1 = L * (i + 1) / n, y0 = Top(x0), y1 = Top(x1);
                    mb.Quad(a + o + U * x0, a + o + U * x0 + Vector3.up * y0, a + o + U * x1 + Vector3.up * y1, a + o + U * x1,
                        new Vector2(uvShift + x0, 0), new Vector2(uvShift + x0, y0), new Vector2(uvShift + x1, y1), new Vector2(uvShift + x1, 0), outN * s);
                }
            }
        }

        /// <summary>A beam lying on a wall face: from (x0, y0) to (x1, y1) in wall coordinates (x along from a, y up),
        /// `wide` across, standing `proud` beyond the wall surface.</summary>
        public static void FaceBeam(SbMesh mb, Vector3 a, Vector3 U, Vector3 outN, float wallT, float x0, float y0, float x1, float y1, float wide, float proud = .035f, float depth = .12f)
        {
            float s = wallT * .5f + proud - depth * .5f;
            Vector3 p0 = a + U * x0 + Vector3.up * y0 + outN * s, p1 = a + U * x1 + Vector3.up * y1 + outN * s;
            if ((p1 - p0).sqrMagnitude < 1e-4f) return;
            mb.uvOff = new Vector2(SbNoise.H((int)(x0 * 37), (int)(y0 * 53), (int)(x1 * 11)) * 3f, SbNoise.H((int)(y1 * 29), (int)(x0 * 7), 3));
            mb.Sweep(new[] { p0, p1 }, wide, depth, outN);
            mb.uvOff = Vector2.zero;
        }

        /// <summary>Timber frame on the outside of a wall: sill, top plate, posts, a middle rail, corner braces; posts and
        /// rails stop at the openings, which get their own jambs, lintel and sill.</summary>
        public static void Frame(SbMesh mb, Vector3 a, Vector3 b, float h, float t, Vector3 outN, List<Opening> ops, float bay = 1.9f, bool braces = true, bool rail = true, bool ends = true)
        {
            Vector3 U = b - a; float L = U.magnitude; U /= L; const float s = .17f;
            bool InOp(float x, float y, float pad = .02f) { if (ops != null) foreach (var o in ops) if (x > o.x - o.w * .5f - pad && x < o.x + o.w * .5f + pad && y > o.y - pad && y < o.y + o.h + pad) return true; return false; }
            // horizontal members, cut where an opening crosses them
            void Horizontal(float y, float wide)
            {
                var cuts = new List<(float, float)>();
                if (ops != null) foreach (var o in ops) if (y > o.y - .02f && y < o.y + o.h + .02f) cuts.Add((o.x - o.w * .5f, o.x + o.w * .5f));
                cuts.Sort((p, q) => p.Item1.CompareTo(q.Item1));
                float x = 0; foreach (var c in cuts) { if (c.Item1 - x > .08f) FaceBeam(mb, a, U, outN, t, x, y, c.Item1, y, wide); x = Mathf.Max(x, c.Item2); }
                if (L - x > .08f) FaceBeam(mb, a, U, outN, t, x, y, L, y, wide);
            }
            void Vertical(float x, float wide, float yA, float yB)
            {
                // split the post where openings cross it
                var cuts = new List<(float, float)>();
                if (ops != null) foreach (var o in ops) if (x > o.x - o.w * .5f - .02f && x < o.x + o.w * .5f + .02f) cuts.Add((o.y, o.y + o.h));
                cuts.Sort((p, q) => p.Item1.CompareTo(q.Item1));
                float y = yA; foreach (var c in cuts) { if (c.Item1 - y > .08f) FaceBeam(mb, a, U, outN, t, x, y, x, c.Item1, wide); y = Mathf.Max(y, c.Item2); }
                if (yB - y > .08f) FaceBeam(mb, a, U, outN, t, x, y, x, yB, wide);
            }
            Horizontal(s * .5f, s); Horizontal(h - s * .5f, s);
            if (ends) { Vertical(s * .5f, s + .03f, s, h - s); Vertical(L - s * .5f, s + .03f, s, h - s); }
            int nb = Mathf.Max(1, Mathf.RoundToInt(L / bay));
            for (int i = 1; i < nb; i++) Vertical(L * i / nb, s - .03f, s, h - s);
            float railY = h * .52f;
            if (rail && h > 1.8f) Horizontal(railY, s - .05f);
            if (ops != null)
                foreach (var o in ops)
                {
                    float x0 = o.x - o.w * .5f, x1 = o.x + o.w * .5f; const float j = .13f;
                    FaceBeam(mb, a, U, outN, t, x0 - j * .5f, Mathf.Max(s, o.kind == "door" ? s : o.y - j), x0 - j * .5f, Mathf.Min(h - s, o.y + o.h + j), j, .045f);
                    FaceBeam(mb, a, U, outN, t, x1 + j * .5f, Mathf.Max(s, o.kind == "door" ? s : o.y - j), x1 + j * .5f, Mathf.Min(h - s, o.y + o.h + j), j, .045f);
                    if (o.y + o.h + j < h - s + .05f) FaceBeam(mb, a, U, outN, t, x0 - j, o.y + o.h + j * .5f, x1 + j, o.y + o.h + j * .5f, j, .045f);
                    if (o.kind != "door" && o.y > s + j) FaceBeam(mb, a, U, outN, t, x0 - j, o.y - j * .5f, x1 + j, o.y - j * .5f, j, .045f);
                }
            if (braces && L > 3.2f && h > 2f)
            {
                float bx = Mathf.Min(1.15f, L / nb - .2f), by = h * .8f;
                if (!InOp(bx * .5f, by * .5f, .25f) && !InOp(bx * .8f, h * .25f, .2f) && !InOp(bx * .25f, h * .6f, .2f)) FaceBeam(mb, a, U, outN, t, bx, s, s, by, .13f, .03f);
                if (!InOp(L - bx * .5f, by * .5f, .25f) && !InOp(L - bx * .8f, h * .25f, .2f) && !InOp(L - bx * .25f, h * .6f, .2f)) FaceBeam(mb, a, U, outN, t, L - bx, s, L - s, by, .13f, .03f);
            }
        }

        /// <summary>One slope of a roof: from the eave line (e0-e1) up to the ridge line (r0-r1), thickness along its
        /// normal, a little sag and lumpiness (old roofs). UV: U along the ridge, V up the slope (metres).</summary>
        public static void RoofSlab(SbMesh mb, Vector3 e0, Vector3 e1, Vector3 r0, Vector3 r1, float thick, float sag, float lump, int seed, float curve = 0)
        {
            int nu = Mathf.Max(2, Mathf.CeilToInt((e1 - e0).magnitude / 1.1f)), nv = Mathf.Max(2, Mathf.CeilToInt((r0 - e0).magnitude / 1.0f));
            Vector3 N = Vector3.Cross(e1 - e0, r0 - e0).normalized; if (N.y < 0) N = -N;
            float lu = (e1 - e0).magnitude, lv = (r0 - e0).magnitude;
            Vector3 P(int i, int j, bool top)
            {
                float s = i / (float)nu, t = j / (float)nv;
                var p = Vector3.Lerp(Vector3.Lerp(e0, e1, s), Vector3.Lerp(r0, r1, s), t);
                p.y -= curve * Mathf.Sin(t * Mathf.PI);   // hollow slope: flatter at the eaves, steeper at the ridge (Chinese roofs)
                if (top)
                {
                    p += N * thick;
                    float edge = Mathf.Sin(s * Mathf.PI);
                    p.y -= sag * edge * (.35f + .65f * Mathf.Sin(t * Mathf.PI * .5f + .3f));
                    if (i > 0 && i < nu) p += N * ((SbNoise.H(i, j, seed) - .5f) * 2f * lump);
                }
                return p;
            }
            for (int j = 0; j < nv; j++)
                for (int i = 0; i < nu; i++)
                {
                    Vector3 a = P(i, j, true), b = P(i, j + 1, true), c = P(i + 1, j + 1, true), d = P(i + 1, j, true);
                    float u0 = lu * i / nu, u1 = lu * (i + 1) / nu, v0 = lv * j / nv, v1 = lv * (j + 1) / nv;
                    mb.Quad(a, b, c, d, new Vector2(u0, v0), new Vector2(u0, v1), new Vector2(u1, v1), new Vector2(u1, v0), N);
                }
            // smooth the top (shared normals look softer on thatch): average normals of coincident top vertices is skipped - the
            // normal map carries the detail. Underside + edges:
            for (int j = 0; j < nv; j++)
            {
                Vector3 a = P(0, j, false), b = P(0, j + 1, false), c = P(nu, j + 1, false), d = P(nu, j, false);
                mb.Quad(a, b, c, d, new Vector2(0, lv * j / nv), new Vector2(0, lv * (j + 1) / nv), new Vector2(lu, lv * (j + 1) / nv), new Vector2(lu, lv * j / nv), -N);
            }
            Vector3 down = (e0 - r0).normalized, along = (e1 - e0).normalized;
            for (int i = 0; i < nu; i++)
            {
                Vector3 a = P(i, 0, false), b = P(i + 1, 0, false), c = P(i + 1, 0, true), d = P(i, 0, true);
                mb.Quad(a, b, c, d, new Vector2(lu * i / nu, 0), new Vector2(lu * (i + 1) / nu, 0), new Vector2(lu * (i + 1) / nu, thick), new Vector2(lu * i / nu, thick), down);
            }
            for (int j = 0; j < nv; j++)
            {
                Vector3 a = P(0, j, false), b = P(0, j + 1, false), c = P(0, j + 1, true), d = P(0, j, true);
                mb.Quad(a, b, c, d, new Vector2(lv * j / nv, 0), new Vector2(lv * (j + 1) / nv, 0), new Vector2(lv * (j + 1) / nv, thick), new Vector2(lv * j / nv, thick), -along);
                a = P(nu, j, false); b = P(nu, j + 1, false); c = P(nu, j + 1, true); d = P(nu, j, true);
                mb.Quad(a, b, c, d, new Vector2(lv * j / nv, 0), new Vector2(lv * (j + 1) / nv, 0), new Vector2(lv * (j + 1) / nv, thick), new Vector2(lv * j / nv, thick), along);
            }
            {
                // top edge (visible on lean-to roofs)
                Vector3 a = P(0, nv, false), b = P(nu, nv, false), c = P(nu, nv, true), d = P(0, nv, true);
                mb.Quad(a, b, c, d, new Vector2(0, 0), new Vector2(lu, 0), new Vector2(lu, thick), new Vector2(0, thick), -down);
            }
        }

        /// <summary>A gable roof over a box x0..x1, z0..z1 whose eaves (wall tops) are at y. The ridge runs along x.</summary>
        public static float GableRoof(Kit k, object roofMat, float x0, float x1, float z0, float z1, float y, float pitchDeg, float over, float gOver, bool thatch, int seed, Material timber, float curve = 0)
        {
            float tp = Mathf.Tan(pitchDeg * Mathf.Deg2Rad), zc = (z0 + z1) * .5f, half = (z1 - z0) * .5f;
            var roofM = SbMats.Get(roofMat, thatch ? "thatch" : "shingles"); bool tile = roofM.name == "Sb_roof_tile";
            float rise = half * tp, thick = thatch ? .3f : tile ? .13f : .09f;
            var mb = k.M(roofM, "Roof");
            float xa = x0 - gOver, xb = x1 + gOver, ye = y - over * tp, yr = y + rise;
            mb.uvOff = new Vector2(SbNoise.H(seed, 1, 5) * 2f, 0);
            RoofSlab(mb, new Vector3(xa, ye, z1 + over), new Vector3(xb, ye, z1 + over), new Vector3(xa, yr, zc), new Vector3(xb, yr, zc), thick, thatch ? .09f : .04f, thatch ? .025f : .008f, seed, curve);
            mb.uvOff = new Vector2(SbNoise.H(seed, 2, 5) * 2f + 3.1f, .7f);
            RoofSlab(mb, new Vector3(xb, ye, z0 - over), new Vector3(xa, ye, z0 - over), new Vector3(xb, yr, zc), new Vector3(xa, yr, zc), thick, thatch ? .09f : .04f, thatch ? .025f : .008f, seed + 9, curve);
            mb.uvOff = Vector2.zero;
            float cs = Mathf.Cos(pitchDeg * Mathf.Deg2Rad), top = yr + thick / Mathf.Max(.2f, cs);
            if (thatch)
            {
                // a thick roll of straw laid over the ridge, sagging with it
                var pts = new List<Vector3>(); var rr = new List<float>(); int n = 8;
                for (int i = 0; i <= n; i++) { float s = i / (float)n; pts.Add(new Vector3(Mathf.Lerp(xa - .05f, xb + .05f, s), top - .1f - .09f * Mathf.Sin(s * Mathf.PI) * .9f, zc)); rr.Add(.2f + .02f * Mathf.Sin(i * 2.3f)); }
                mb.Tube(pts, rr, 10, true, 1, false);
            }
            else if (tile)
            {
                // a raised ridge of tiles with upturned ends
                var pts = new List<Vector3>(); var rr = new List<float>(); int n = 10;
                for (int i = 0; i <= n; i++) { float s = i / (float)n, e = Mathf.Abs(s - .5f) * 2; pts.Add(new Vector3(Mathf.Lerp(xa - .08f, xb + .08f, s), top + .02f + .22f * e * e * e, zc)); rr.Add(.14f); }
                mb.Tube(pts, rr, 8, true, 1, false);
            }
            else
            {
                var tm = k.M(timber, "Frame");
                tm.Sweep(new[] { new Vector3(xa - .04f, top - .02f, zc), new Vector3(xb + .04f, top - .02f, zc) }, .2f, .1f, Vector3.up);
            }
            // barge boards along the gable edges + the rafter ends under the eaves
            var tb = k.M(timber, "Frame");
            for (int e = 0; e < 2 && curve <= 0; e++)
            {
                float x = e == 0 ? xa + .03f : xb - .03f;
                for (int s = -1; s <= 1; s += 2)
                    tb.Sweep(new[] { new Vector3(x, ye - .07f, zc + s * (half + over)), new Vector3(x, yr - .07f, zc) }, .05f, .2f, Vector3.Cross(Vector3.right, new Vector3(0, yr - ye, -s * (half + over))).normalized * s);
            }
            int nr = Mathf.Max(2, Mathf.RoundToInt((x1 - x0) / .85f));
            for (int i = 0; i <= nr; i++)
            {
                float x = Mathf.Lerp(x0 + .1f, x1 - .1f, i / (float)nr);
                for (int s = -1; s <= 1; s += 2)
                {
                    Vector3 p0 = new Vector3(x, ye - .06f + .02f, zc + s * (half + over - .06f)), p1 = new Vector3(x, y - .06f + .25f * tp, zc + s * (half - .25f));
                    tb.Sweep(new[] { p0, p1 }, .09f, .11f, Vector3.right);
                }
            }
            return top;
        }

        // ---------------------------------------------------------------- doors and windows
        /// <summary>A plank door in an opening of a wall. Makes the moving leaf (script: {"do": "door", "name": id, "open": true}).</summary>
        public static void Door(Kit k, string id, Vector3 a, Vector3 U, Vector3 outN, float wallT, Opening o, Material planks, Material iron, Transform parent)
        {
            var cx = k.cx; string key = cx.Unique("door_" + id.ToLowerInvariant());
            // hinge on the left jamb (seen from outside), at the outer third of the wall
            Vector3 hinge = a + U * (o.x - o.w * .5f + .02f) + Vector3.up * (o.y + .01f) + outN * (wallT * .5f - .08f);
            var node = cx.Node("ANIM_" + key, parent, hinge);
            node.localRotation = Quaternion.LookRotation(parent.InverseTransformDirection(parent.TransformDirection(outN)), Vector3.up);
            cx.extras["ANIM_" + key] = new Dictionary<string, object> { { "hinge", 1.0 }, { "swing_deg", 105.0 } };
            // leaf in the node's space: x = -U ... build with explicit axes instead
            var mb = new SbMesh(); var mi = new SbMesh();
            Vector3 lx = node.InverseTransformDirection(parent.TransformDirection(U)), ly = Vector3.up, lz = node.InverseTransformDirection(parent.TransformDirection(outN));
            float w = o.w - .04f, h = o.h - .02f; var rot = Quaternion.LookRotation(lz, ly);
            if (o.style == "flush")
            {
                // [office door] one flush painted slab, brushed-steel lever handles on both faces (latch side), kick plates
                mb.Box(lx * (w * .5f) + ly * (h * .5f), new Vector3(w, h, .045f), rot, false);
                for (int f = -1; f <= 1; f += 2)
                {
                    float z = .0225f * f; Vector3 lat = lx * (w - .075f) + ly * 1.02f;
                    mi.Box(lat + lz * (z + .005f * f), new Vector3(.05f, .14f, .01f), rot, false);                      // back plate
                    mi.Box(lat + lz * (z + .025f * f), new Vector3(.018f, .018f, .035f), rot, false);                    // neck
                    mi.Box(lat - lx * .055f + lz * (z + .042f * f), new Vector3(.13f, .019f, .019f), rot, false);        // lever, toward the hinge
                    mi.Box(lat + ly * -.075f + lz * (z + .006f * f), new Vector3(.024f, .024f, .008f), rot, false);    // key rose
                    mi.Box(lx * (w * .5f) + ly * .11f + lz * (z + .002f * f), new Vector3(w - .06f, .2f, .003f), rot, false);   // kick plate
                }
                cx.Emit("Door_" + key + "_leaf", mb, planks, node, true);
                cx.Emit("Door_" + key + "_iron", mi, iron, node, true);
                return;
            }
            // vertical boards (grain up): 5-6 boards side by side, slightly different thickness
            int nb = Mathf.Max(3, Mathf.RoundToInt(w / .19f));
            for (int i = 0; i < nb; i++)
            {
                float bw = w / nb; Vector3 c = lx * (bw * (i + .5f)) + ly * (h * .5f) + lz * ((SbNoise.H(i, 3, cx.seed) - .5f) * .006f);
                mb.uvOff = new Vector2(SbNoise.H(i, 7, cx.seed) * 4f, i * .41f);
                mb.Box(c, new Vector3(bw - .006f, h, .05f), rot, false);
            }
            mb.uvOff = Vector2.zero;
            // ledges + iron straps and a ring handle on the outside
            for (int i = 0; i < 2; i++)
            {
                float y = h * (i == 0 ? .2f : .8f);
                mb.Box(lx * (w * .5f) + ly * y - lz * .04f, new Vector3(w - .06f, .14f, .035f), rot, false);
                mi.Box(lx * (w * .36f) + ly * y + lz * .031f, new Vector3(w * .7f, .05f, .012f), rot, false);
            }
            var ring = new List<Vector3>(); var rr = new List<float>();
            for (int i = 0; i <= 12; i++) { float an = i / 12f * Mathf.PI * 2; ring.Add(lx * (w - .14f) + ly * (h * .5f) + lz * .05f + (lx * Mathf.Cos(an) + ly * Mathf.Sin(an)) * .055f); rr.Add(.009f); }
            mi.Tube(ring, rr, 6, false, 1, true);
            cx.Emit("Door_" + key + "_leaf", mb, planks, node, true);
            cx.Emit("Door_" + key + "_iron", mi, iron, node, true);
        }

        /// <summary>A window in an opening: timber frame, mullions, glass (glows at night), a sill, optional plank shutters.</summary>
        public static void Window(Kit k, Vector3 a, Vector3 U, Vector3 outN, float wallT, Opening o, Material timber, Material planks, bool lit, int seed)
        {
            var mb = k.M(timber, "Frame"); const float f = .07f;
            Vector3 C(float x, float y, float s) => a + U * (o.x + x) + Vector3.up * (o.y + y) + outN * s;
            float w = o.w, h = o.h, s0 = wallT * .5f - .07f;
            mb.Sweep(new[] { C(-w * .5f + f * .5f, 0, s0), C(-w * .5f + f * .5f, h, s0) }, f, .09f, outN);
            mb.Sweep(new[] { C(w * .5f - f * .5f, 0, s0), C(w * .5f - f * .5f, h, s0) }, f, .09f, outN);
            mb.Sweep(new[] { C(-w * .5f, f * .5f, s0), C(w * .5f, f * .5f, s0) }, f, .09f, outN);
            mb.Sweep(new[] { C(-w * .5f, h - f * .5f, s0), C(w * .5f, h - f * .5f, s0) }, f, .09f, outN);
            mb.Sweep(new[] { C(0, f, s0), C(0, h - f, s0) }, .035f, .05f, outN);
            mb.Sweep(new[] { C(-w * .5f + f, h * .55f, s0), C(w * .5f - f, h * .55f, s0) }, .035f, .05f, outN);
            // sill board
            mb.Sweep(new[] { C(-w * .5f - .08f, -.03f, wallT * .5f + .03f), C(w * .5f + .08f, -.03f, wallT * .5f + .03f) }, .16f, .06f, Vector3.up);
            var g = k.M(SbMats.Window(lit), lit ? "Glass_lit" : "Glass_dark");
            Vector3 g0 = C(-w * .5f + f, f, s0 - .01f), g1 = C(-w * .5f + f, h - f, s0 - .01f), g2 = C(w * .5f - f, h - f, s0 - .01f), g3 = C(w * .5f - f, f, s0 - .01f);
            g.Quad(g0, g1, g2, g3, new Vector2(0, 0), new Vector2(0, h), new Vector2(w, h), new Vector2(w, 0), outN);
            g.Quad(g0, g1, g2, g3, new Vector2(0, 0), new Vector2(0, h), new Vector2(w, h), new Vector2(w, 0), -outN);
            if (o.shutters)
            {
                var pb = k.M(planks, "Window_shutters"); float sw = w * .5f;
                for (int sd = -1; sd <= 1; sd += 2)
                {
                    // open flat against the wall beside the window, a few degrees off it
                    Vector3 c = C(sd * (w * .5f + sw * .5f + .03f), h * .5f, wallT * .5f + .035f + .015f);
                    var rot = Quaternion.LookRotation(outN, Vector3.up) * Quaternion.Euler(0, sd * (4 + SbNoise.H(seed, sd + 2, 3) * 7), 0);
                    pb.uvOff = new Vector2(SbNoise.H(seed, sd + 5, 1) * 3, 0);
                    pb.Box(c, new Vector3(sw - .02f, h + .04f, .035f), rot, false);
                    pb.uvOff = Vector2.zero;
                }
            }
        }

        // ---------------------------------------------------------------- the house
        static readonly string[] sideNames = { "front", "right", "back", "left" };
        static int Side(string s) { s = (s ?? "front").ToLowerInvariant(); for (int i = 0; i < 4; i++) if (sideNames[i] == s) return i; return s == "south" ? 0 : s == "east" ? 1 : s == "north" ? 2 : s == "west" ? 3 : 0; }

        /// <summary>The levelled ground a house needs (applied to the land before anything is built on it).</summary>
        public static SbTerrain.Pad HousePad(SbCtx cx, Dictionary<string, object> d)
        {
            Vector2 at = V2(d.Get("at"), Vector2.zero); Vector2 sz = V2(d.Get("size"), new Vector2(8, 6));
            float jetty = d.I("floors", 1) > 1 ? d.F("jetty", .3f) : 0;
            float y = d.Has("y") ? d.F("y", 0) : cx.GroundY(at.x, at.y);
            return new SbTerrain.Pad { at = at, hx = Mathf.Max(2.5f, sz.x) * .5f + .3f, hz = Mathf.Max(2.5f, sz.y) * .5f + .3f + jetty, yaw = d.F("yaw", 0), y = y, id = d.S("id", "house") };
        }

        /// <summary>Where a house's door is in the world (on the outer wall face) and which way is out.</summary>
        public static bool DoorWorld(Dictionary<string, object> d, out Vector2 pos, out Vector2 outDir)
        {
            pos = default; outDir = default;
            string type = d.S("type", "house").ToLowerInvariant(); if (type == "build" || type == "parts" || type == "custom") return false;
            if (d.Get("door") is bool b0 && !b0) return false;
            Vector2 at = V2(d.Get("at"), Vector2.zero); Vector2 sz = V2(d.Get("size"), new Vector2(8, 6)); float w = Mathf.Max(2.5f, sz.x), dp = Mathf.Max(2.5f, sz.y), t = .24f;
            var dr = d.O("door"); int s = Side(dr != null ? dr.S("side", "front") : (d.Get("door") as string ?? "front"));
            float doorPos = dr != null ? dr.F("pos", .5f) : .5f, doorW = dr != null ? dr.F("w", 1.05f) : 1.05f, hw = w * .5f, hz = dp * .5f;
            Vector2 a, U, N; float L;
            if (s == 0) { a = new Vector2(-hw, hz); U = new Vector2(1, 0); N = new Vector2(0, 1); L = w; }
            else if (s == 2) { a = new Vector2(hw, -hz); U = new Vector2(-1, 0); N = new Vector2(0, -1); L = w; }
            else if (s == 1) { a = new Vector2(hw, hz - t); U = new Vector2(0, -1); N = new Vector2(1, 0); L = dp - 2 * t; }
            else { a = new Vector2(-hw, -hz + t); U = new Vector2(0, 1); N = new Vector2(-1, 0); L = dp - 2 * t; }
            float x = Mathf.Clamp(L * doorPos, doorW * .5f + .35f, L - doorW * .5f - .35f);
            Vector2 lp = a + U * x; float yaw = d.F("yaw", 0) * Mathf.Deg2Rad, c = Mathf.Cos(yaw), sn = Mathf.Sin(yaw);
            pos = at + new Vector2(lp.x * c + lp.y * sn, -lp.x * sn + lp.y * c);
            outDir = new Vector2(N.x * c + N.y * sn, -N.x * sn + N.y * c);
            return true;
        }

        public static void House(SbCtx cx, Dictionary<string, object> d, int index)
        {
            string id = cx.Unique(d.S("id", d.S("name", "house" + index)).ToLowerInvariant().Replace(' ', '_'));
            Vector2 at = V2(d.Get("at"), Vector2.zero); float yaw = d.F("yaw", 0);
            Vector2 sz = V2(d.Get("size"), new Vector2(8, 6)); float w = Mathf.Max(2.5f, sz.x), dp = Mathf.Max(2.5f, sz.y);
            int floors = Mathf.Clamp(d.I("floors", 1), 1, 3);
            float wallH = d.F("wall_h", 2.55f), plinth = d.F("plinth", .5f), t = .24f, jetty = floors > 1 ? d.F("jetty", .3f) : 0;
            string style = d.S("style", "timber").ToLowerInvariant();
            var ro = d.O("roof"); string roofKind = ro != null ? ro.S("mat", "thatch") : (d.Get("roof") as string ?? "thatch");
            object roofMat = ro != null && ro.Has("tint") ? (object)ro : roofKind;
            string roofK = SbMats.Kind(roofKind.Split('#')[0]); bool thatch = roofK == "thatch", tiled = roofK == "roof_tile";
            float roofCurve = ro != null ? ro.F("curve", tiled ? .28f : 0) : (tiled ? .28f : 0); bool autoPlaces = d.B("places", true);
            float pitch = ro != null ? ro.F("pitch", thatch ? 50 : tiled ? 34 : 44) : (thatch ? 50 : tiled ? 34 : 44), over = ro != null ? ro.F("overhang", thatch ? .6f : tiled ? .9f : .45f) : (thatch ? .6f : tiled ? .9f : .45f);
            int seed = cx.seed * 31 + index * 97 + 5;
            float y0 = d.Has("y") ? d.F("y", 0) : cx.GroundY(at.x, at.y);
            var root = cx.Node("House_" + id, null, new Vector3(at.x, y0, at.y), yaw, false);
            var k = new Kit(cx, root, id);
            Material wallM = SbMats.Get(d.Get("walls"), style == "plank" ? "planks" : style == "stone" ? "stone" : style == "brick" ? "brick" : "plaster");
            Material upperM = SbMats.Get(d.Get("upper"), style == "plank" ? "planks" : "plaster");
            Material timber = SbMats.Get(d.Get("frame"), "timber"), stone = SbMats.Get(d.Get("base"), "stone"), planks = SbMats.Get(d.Get("woodwork"), "planks"), iron = SbMats.Get("iron"), floorM = SbMats.Get(d.Get("floor"), "planks");
            bool framed = style == "timber" || d.B("framed", false);

            // foundation: a stone plinth going well into the ground (slopes never show a gap)
            var st = k.M(stone, "Floor_base");
            st.uvOff = new Vector2(SbNoise.H(seed, 0, 1) * 3, 0);
            st.Box(new Vector3(0, (plinth - 1.4f) * .5f, 0), new Vector3(w + .12f, plinth + 1.4f, dp + .12f), 0, true);
            st.ShadeByHeight(0, .5f, new Color32(150, 160, 140, 190));
            st.uvOff = Vector2.zero;

            // door + windows wanted
            var dr = d.O("door"); int doorSide = Side(dr != null ? dr.S("side", "front") : (d.Get("door") as string ?? "front"));
            float doorPos = dr != null ? dr.F("pos", .5f) : .5f, doorW = dr != null ? dr.F("w", 1.05f) : 1.05f, doorH = dr != null ? dr.F("h", 2.0f) : 2.0f;
            bool hasDoor = !(d.Get("door") is bool db0 && !db0);
            var wn = d.O("windows"); int wAuto = d.Get("windows") is double wd ? (int)wd : -1; bool noWin = d.Get("windows") is bool wb && !wb;
            bool shutters = d.B("shutters", true);

            float topY = plinth; var allOps = new List<(int side, int floor, Opening o, Vector3 a, Vector3 U, Vector3 N)>();
            for (int f = 0; f < floors; f++)
            {
                float jz = f > 0 ? jetty : 0, hw = w * .5f, hz = dp * .5f + jz, yb = plinth + f * wallH;
                var mat = f == 0 ? wallM : upperM; var wm = k.M(mat, f == 0 ? "Wall_ground" : "Wall_upper");
                int wallStart = wm.Count;
                for (int s = 0; s < 4; s++)
                {
                    Vector3 a, b, N;
                    if (s == 0) { a = new Vector3(-hw, yb, hz - t * .5f); b = new Vector3(hw, yb, hz - t * .5f); N = Vector3.forward; }
                    else if (s == 2) { a = new Vector3(hw, yb, -hz + t * .5f); b = new Vector3(-hw, yb, -hz + t * .5f); N = Vector3.back; }
                    else if (s == 1) { a = new Vector3(hw - t * .5f, yb, hz - t); b = new Vector3(hw - t * .5f, yb, -hz + t); N = Vector3.right; }
                    else { a = new Vector3(-hw + t * .5f, yb, -hz + t); b = new Vector3(-hw + t * .5f, yb, hz - t); N = Vector3.left; }
                    float L = (b - a).magnitude; Vector3 U = (b - a) / L;
                    var ops = new List<Opening>();
                    if (f == 0 && hasDoor && s == doorSide) ops.Add(new Opening { x = Mathf.Clamp(L * doorPos, doorW * .5f + .35f, L - doorW * .5f - .35f), w = doorW, y = 0, h = Mathf.Min(doorH, wallH - .3f), kind = "door" });
                    if (!noWin)
                    {
                        int nw = wn != null ? wn.I(sideNames[s], -1) : wAuto;
                        if (nw < 0) nw = s % 2 == 0 ? Mathf.Max(1, Mathf.RoundToInt(L / 3.4f)) : (L > 4.5f ? 1 : 0);
                        float ww = .85f, wh = 1.05f, sill = 1.0f;
                        for (int i = 0; i < nw; i++)
                        {
                            float x = L * (i + .5f) / nw; bool clash = false;
                            foreach (var o in ops) if (Mathf.Abs(o.x - x) < (o.w + ww) * .5f + .45f) clash = true;
                            if (clash)
                            {
                                // move it to the freer side of the door
                                foreach (var o in ops) { float alt = o.x + (x >= o.x ? 1 : -1) * ((o.w + ww) * .5f + .7f); if (alt > ww * .5f + .4f && alt < L - ww * .5f - .4f) { x = alt; clash = false; } }
                            }
                            if (clash || x < ww * .5f + .35f || x > L - ww * .5f - .35f) continue;
                            ops.Add(new Opening { x = x, w = ww, y = sill, h = wh, kind = "window", shutters = shutters });
                        }
                    }
                    Wall(wm, a, b, wallH, t, N, ops, s * 5.3f + f * 2.1f + SbNoise.H(seed, s, f) * 4, true);
                    if (framed || (f > 0 && style == "stone")) Frame(k.M(timber, "Frame"), a, b, wallH, t, N, ops, 1.9f, true, true, true);
                    else
                    {
                        // corner posts and a top plate even on plain walls; stone lintels over the openings of stone walls
                        var tm = k.M(timber, "Frame");
                        if (style != "stone" || f > 0) { FaceBeam(tm, a, U, N, t, .09f, 0, .09f, wallH, .2f); FaceBeam(tm, a, U, N, t, L - .09f, 0, L - .09f, wallH, .2f); }
                        FaceBeam(tm, a, U, N, t, 0, wallH - .09f, L, wallH - .09f, .18f);
                        foreach (var o in ops) FaceBeam(tm, a, U, N, t, o.x - o.w * .5f - .18f, o.y + o.h + .09f, o.x + o.w * .5f + .18f, o.y + o.h + .09f, .18f, .04f);
                    }
                    foreach (var o in ops) allOps.Add((s, f, o, a, U, N));
                }
                // dirt and damp at the foot of the ground floor walls, shade under the eaves / jetty
                if (f == 0) wm.ShadeByHeight(plinth, plinth + .5f, new Color32(168, 158, 132, 215), wallStart);
                // floor of this storey
                var fm = k.M(floorM, "Floor");
                fm.Box(new Vector3(0, yb - .06f, 0), new Vector3(w - .02f, .12f, dp + jz * 2 - .02f), 0, false);
                if (f > 0 && jetty > 0)
                {
                    // the jetty: a beam along the overhang and the joist ends under it
                    var tm = k.M(timber, "Frame");
                    for (int s = -1; s <= 1; s += 2)
                    {
                        tm.Sweep(new[] { new Vector3(-hw - .02f, yb - .09f, s * (hz - .1f)), new Vector3(hw + .02f, yb - .09f, s * (hz - .1f)) }, .2f, .18f, Vector3.up);
                        int nj = Mathf.RoundToInt(w / .62f);
                        for (int i = 0; i <= nj; i++) { float x = Mathf.Lerp(-hw + .12f, hw - .12f, i / (float)nj); tm.Sweep(new[] { new Vector3(x, yb - .24f, s * (dp * .5f - .3f)), new Vector3(x, yb - .24f, s * (hz - .02f)) }, .13f, .14f, Vector3.up); }
                    }
                }
                topY = yb + wallH;
            }
            float hzTop = dp * .5f + (floors > 1 ? jetty : 0);
            // gable ends
            float rise = hzTop * Mathf.Tan(pitch * Mathf.Deg2Rad);
            var gm = k.M(floors > 1 ? upperM : (style == "stone" ? upperM : wallM), floors > 1 ? "Wall_upper" : (style == "stone" ? "Wall_upper" : "Wall_ground"));
            var tmb = k.M(timber, "Frame");
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 a = new Vector3(s * (w * .5f - t * .5f), topY, s * hzTop), b = new Vector3(s * (w * .5f - t * .5f), topY, -s * hzTop), N = new Vector3(s, 0, 0);
                Gable(gm, a, b, rise, t, N, s * 3.7f, roofCurve);
                Vector3 U = (b - a).normalized; float L = hzTop * 2;
                if (roofCurve > 0) { FaceBeam(tmb, a, U, N, t, 0, .085f, L, .085f, .17f); continue; }
                // rafters along the slopes, a king post, a collar beam
                FaceBeam(tmb, a, U, N, t, .1f, .06f, L * .5f, rise - .08f, .16f);
                FaceBeam(tmb, a, U, N, t, L - .1f, .06f, L * .5f, rise - .08f, .16f);
                FaceBeam(tmb, a, U, N, t, L * .5f, 0, L * .5f, rise - .2f, .15f);
                if (rise > 2.2f) FaceBeam(tmb, a, U, N, t, L * .5f - (rise * .45f) / Mathf.Tan(pitch * Mathf.Deg2Rad), rise * .55f, L * .5f + (rise * .45f) / Mathf.Tan(pitch * Mathf.Deg2Rad), rise * .55f, .13f);
                FaceBeam(tmb, a, U, N, t, 0, .085f, L, .085f, .17f);
            }
            float ridgeTop = GableRoof(k, roofMat, -w * .5f, w * .5f, -hzTop, hzTop, topY, pitch, over, d.F("gable_overhang", .4f), thatch, seed, timber, roofCurve);

            // doors, windows
            int nLit = 0;
            foreach (var e in allOps)
            {
                if (e.o.kind == "door")
                {
                    Door(k, id, e.a, e.U, e.N, t, e.o, planks, iron, root);
                    // a worn stone step, the place in front of the door, the lantern beside it
                    Vector3 dl = e.a + e.U * e.o.x; var sm = k.M(stone, "Floor_base");
                    sm.Box(dl + e.N * (t * .5f + .32f) + Vector3.up * (-.09f), new Vector3(e.o.w + .5f, .18f, .6f), Quaternion.LookRotation(e.N, Vector3.up), true);
                    if (plinth > .32f) sm.Box(dl + e.N * (t * .5f + .8f) + Vector3.up * (-.27f), new Vector3(e.o.w + .9f, .18f, .5f), Quaternion.LookRotation(e.N, Vector3.up), true);
                    Vector3 wOut = root.TransformPoint(dl + e.N * 1.7f); wOut.y = cx.GroundY(wOut.x, wOut.z);
                    float faceOut = Mathf.Atan2(root.TransformDirection(e.N).x, root.TransformDirection(e.N).z) * Mathf.Rad2Deg;
                    Vector3 wFar = root.TransformPoint(dl + e.N * 4.2f); wFar.y = cx.GroundY(wFar.x, wFar.z);
                    Vector3 wIn = root.TransformPoint(dl - e.N * 1.6f + Vector3.up * 0); wIn.y = y0 + plinth;
                    if (autoPlaces) { cx.Mark(id + "_door", wOut, faceOut); cx.Mark(id, wFar, faceOut); cx.Mark(id + "_inside", wIn, faceOut + 180); }
                    if (d.B("lantern", true))
                    {
                        Vector3 lp = dl + e.U * (e.o.w * .5f + .45f) + Vector3.up * 2.0f + e.N * (t * .5f + .3f);
                        Lantern(k, id, lp, e.N, iron, root);
                    }
                }
                else
                {
                    bool lit = cx.night && SbNoise.H(seed, nLit++, 77) < d.F("lit", .65f);
                    Window(k, e.a, e.U, e.N, t, e.o, timber, planks, lit, seed + nLit * 3);
                }
            }

            // chimney: a stone stack through the roof near one gable
            if (d.B("chimney", true))
            {
                float cxp = (d.S("chimney_side", "right") == "left" ? -1 : 1) * (w * .5f - 1.25f);
                var sm = k.M(stone, "Floor_base"); float ch = ridgeTop + .9f - topY + .6f;
                sm.uvOff = new Vector2(1.7f, .3f);
                sm.Box(new Vector3(cxp, topY - .6f + ch * .5f, .15f), new Vector3(.95f, ch, .8f), 0, true);
                sm.Box(new Vector3(cxp, topY - .6f + ch + .06f, .15f), new Vector3(1.12f, .12f, .97f), 0, true);
                sm.uvOff = Vector2.zero;
            }
            k.Flush();

            // what feet stand on: the floor inside, and a ramp over the door steps (invisible WALK_ surfaces)
            var wf = new SbMesh(); float fw = w * .5f - t, fz = dp * .5f - t;
            wf.Quad(new Vector3(-fw, plinth, -fz), new Vector3(-fw, plinth, fz), new Vector3(fw, plinth, fz), new Vector3(fw, plinth, -fz), Vector2.zero, Vector2.up, Vector2.one, Vector2.right, Vector3.up);
            foreach (var e in allOps)
            {
                if (e.o.kind != "door" || e.floor != 0) continue;
                Vector3 dl = e.a + e.U * e.o.x, sd = e.U * (e.o.w * .5f + .25f); dl.y = 0;
                Vector3 i0 = dl - e.N * (t * .5f + .05f) + Vector3.up * plinth, o0 = dl + e.N * (t * .5f + 1.35f) - Vector3.up * .03f;
                wf.Quad(i0 - sd, i0 + sd, o0 + sd, o0 - sd, Vector2.zero, Vector2.up, Vector2.one, Vector2.right, Vector3.up);
            }
            cx.Emit("WALK_floor_" + id, wf, stone, root, true, false);

            // walk blockers along the walls (the door stays open ground)
            float hwB = w * .5f, hzB = dp * .5f;
            for (int s = 0; s < 4; s++)
            {
                Vector3 a = s == 0 ? new Vector3(-hwB, 0, hzB) : s == 1 ? new Vector3(hwB, 0, hzB) : s == 2 ? new Vector3(hwB, 0, -hzB) : new Vector3(-hwB, 0, -hzB);
                Vector3 b = s == 0 ? new Vector3(hwB, 0, hzB) : s == 1 ? new Vector3(hwB, 0, -hzB) : s == 2 ? new Vector3(-hwB, 0, -hzB) : new Vector3(-hwB, 0, hzB);
                Opening door = null; foreach (var e in allOps) if (e.side == s && e.floor == 0 && e.o.kind == "door") door = e.o;
                float L = (b - a).magnitude; Vector3 U = (b - a) / L;
                if (door == null) cx.Blocker(root.TransformPoint(a), root.TransformPoint(b), .5f);
                else
                {
                    float inset = (s % 2 == 0) ? 0 : t;   // side walls start a wall-thickness in
                    float dx = door.x + inset;
                    cx.Blocker(root.TransformPoint(a), root.TransformPoint(a + U * (dx - door.w * .5f - .1f)), .5f);
                    cx.Blocker(root.TransformPoint(a + U * (dx + door.w * .5f + .1f)), root.TransformPoint(b), .5f);
                }
            }
            cx.built.Add(new Dictionary<string, object> { { "type", "house" }, { "id", id }, { "at", new List<object> { (double)at.x, (double)at.y } }, { "y", (double)y0 }, { "yaw", (double)yaw },
                { "size", new List<object> { (double)w, (double)dp } }, { "floors", (double)floors }, { "ridge_top", (double)(y0 + ridgeTop) }, { "places", autoPlaces ? id + ", " + id + "_door, " + id + "_inside" : "-" }, { "door", "door_" + id } });
        }

        /// <summary>An iron lantern on a bracket (lamp at night).</summary>
        public static void Lantern(Kit k, string id, Vector3 p, Vector3 outN, Material iron, Transform parent)
        {
            var mi = k.M(iron, "Latch_iron");
            mi.Sweep(new[] { p - outN * .3f, p + outN * .12f }, .03f, .03f, Vector3.up);
            Vector3 c = p + outN * .1f - Vector3.up * .22f;
            var rot = Quaternion.LookRotation(outN, Vector3.up);
            mi.Box(c + Vector3.up * .15f, new Vector3(.2f, .03f, .2f), rot); mi.Box(c - Vector3.up * .15f, new Vector3(.18f, .03f, .18f), rot);
            for (int i = 0; i < 4; i++) { Vector3 o = rot * new Vector3(i % 2 == 0 ? .08f : -.08f, 0, i < 2 ? .08f : -.08f); mi.Sweep(new[] { c + o - Vector3.up * .15f, c + o + Vector3.up * .15f }, .015f, .015f, outN); }
            mi.Sweep(new[] { c + Vector3.up * .16f, c + Vector3.up * .23f }, .02f, .02f, outN);
            var g = k.M(SbMats.Window(k.cx.night, 1.6f), k.cx.night ? "Glass_lamp" : "Glass_dark");
            g.Box(c, new Vector3(.14f, .27f, .14f), rot);
            k.cx.Lamp(id, parent, c, new Color(1f, .6f, .28f), 9000, 13, .3f);
        }

        // ---------------------------------------------------------------- a closed room (interior set)
        /// <summary>"type": "room" - a closed interior: floor, four thick walls, beamed ceiling, a roof outside. The camera is kept
        /// inside it while the subject is inside (the walls are named ROOM_<id>). size = the INSIDE [w, d]; openings by side.
        /// Then "parts" furnish it (local x right, y up from the floor, z front).</summary>
        static void RoomShell(SbCtx cx, Kit k, Transform root, string id, Dictionary<string, object> d, SbMesh walk, int seed)
        {
            Vector2 sz = V2(d.Get("size"), new Vector2(10, 8)); float w = sz.x, dp = sz.y, h = d.F("h", 4.5f), t = d.F("t", .35f), hw = w * .5f, hz = dp * .5f;
            Material wall = SbMats.Get(d.Get("walls"), "plaster"), floor = SbMats.Get(d.Get("floor"), "planks"), ceil = SbMats.Get(d.Get("ceiling"), "planks"), beam = SbMats.Get(d.Get("beams"), "timber");
            const float fy = .03f;
            k.M(floor, "Floor").Box(new Vector3(0, fy - .15f, 0), new Vector3(w + t * 2, .3f, dp + t * 2), 0, false);
            walk.Quad(new Vector3(-hw, fy, -hz), new Vector3(-hw, fy, hz), new Vector3(hw, fy, hz), new Vector3(hw, fy, -hz), Vector2.zero, Vector2.up, Vector2.one, Vector2.right, Vector3.up);
            var wm = k.M(wall, "ROOM"); var ol = d.L("openings");
            for (int s = 0; s < 4; s++)
            {
                Vector3 a, b, N;
                if (s == 0) { a = new Vector3(-hw - t, 0, hz + t * .5f); b = new Vector3(hw + t, 0, hz + t * .5f); N = Vector3.forward; }
                else if (s == 2) { a = new Vector3(hw + t, 0, -hz - t * .5f); b = new Vector3(-hw - t, 0, -hz - t * .5f); N = Vector3.back; }
                else if (s == 1) { a = new Vector3(hw + t * .5f, 0, hz); b = new Vector3(hw + t * .5f, 0, -hz); N = Vector3.right; }
                else { a = new Vector3(-hw - t * .5f, 0, -hz); b = new Vector3(-hw - t * .5f, 0, hz); N = Vector3.left; }
                Vector3 U = (b - a).normalized; float L = (b - a).magnitude; var ops = new List<Opening>();
                if (ol != null)
                    foreach (var oo in ol)
                    {
                        if (!(oo is Dictionary<string, object> od) || Side(od.S("side", "front")) != s) continue;
                        // "x" = the room's own x (front / back walls) or z (left / right walls) of the opening's middle
                        float c = od.F("x", od.F("z", 0)); float along = s == 0 ? c + hw + t : s == 2 ? hw + t - c : s == 1 ? hz - c : c + hz;
                        string kind = od.S("type", "door");
                        ops.Add(new Opening { x = along, w = od.F("w", kind == "door" ? 1.3f : 1.1f), y = od.F("y", kind == "door" || kind == "gap" ? 0 : 1.1f), h = od.F("h", kind == "door" || kind == "gap" ? 2.2f : 1.2f), kind = kind, style = od.S("style", d.S("door_style", null)) });
                    }
                Wall(wm, a, b, h + .2f, t, N, ops, s * 4.1f + SbNoise.H(seed, s, 1) * 3f);
                float x0 = 0;
                foreach (var o in ops)
                {
                    if (o.kind == "door") Door(k, id + (ops.Count > 1 ? "_" + s : ""), a, U, N, t, o, SbMats.Get(d.Get("door_mat"), "planks"), SbMats.Get(o.style == "flush" ? d.Get("handle_mat") ?? "iron#b4b8bd" : "iron"), root);
                    else if (o.kind == "window") Window(k, a, U, N, t, o, beam, SbMats.Get("planks"), false, seed + s);
                    if (o.kind != "window")
                    {
                        if (o.x - o.w * .5f - x0 > .2f) cx.Blocker(root.TransformPoint(a + U * x0), root.TransformPoint(a + U * (o.x - o.w * .5f - .1f)), .5f);
                        x0 = o.x + o.w * .5f + .1f;
                    }
                }
                if (L - x0 > .2f) cx.Blocker(root.TransformPoint(a + U * x0), root.TransformPoint(b), .5f);
                // a darker band along the foot of the wall (dado), if asked: "dado": "brick", "dado_h": 1.0
                if (d.Has("dado"))
                {
                    var dm = k.M(SbMats.Get(d.Get("dado"), "planks"), "Wall_dado"); float dh = d.F("dado_h", 1f); float q0 = s % 2 == 0 ? t : 0, q1 = L - (s % 2 == 0 ? t : 0); float cur = q0;
                    var list = new List<Opening>(ops); list.Sort((p1, p2) => p1.x.CompareTo(p2.x));
                    foreach (var o in list) { if (o.y > .05f) continue; float e = o.x - o.w * .5f; if (e - cur > .05f) dm.Box(a + U * ((cur + e) * .5f) - N * (t * .5f + .02f) + Vector3.up * (dh * .5f), new Vector3(e - cur, dh, .05f), Quaternion.LookRotation(N, Vector3.up), true); cur = o.x + o.w * .5f; }
                    if (q1 - cur > .05f) dm.Box(a + U * ((cur + q1) * .5f) - N * (t * .5f + .02f) + Vector3.up * (dh * .5f), new Vector3(q1 - cur, dh, .05f), Quaternion.LookRotation(N, Vector3.up), true);
                }
            }
            // ceiling boards on beams across the short span, then a roof so it reads as a building from outside
            k.M(ceil, "Ceil").Box(new Vector3(0, h + .1f, 0), new Vector3(w + t * 2, .2f, dp + t * 2), 0, false);
            var bm = k.M(beam, "Frame"); int nb = Mathf.Max(1, Mathf.RoundToInt(w / d.F("beam_gap", 2.4f)));
            for (int i = 0; i <= nb; i++) { float x = Mathf.Lerp(-hw + .15f, hw - .15f, i / (float)nb); bm.uvOff = new Vector2(i * .7f, 0); bm.Sweep(new[] { new Vector3(x, h - .14f, -hz), new Vector3(x, h - .14f, hz) }, .24f, .28f, Vector3.up); }
            bm.Sweep(new[] { new Vector3(-hw, h - .4f, 0), new Vector3(hw, h - .4f, 0) }, .26f, .3f, Vector3.up); bm.uvOff = Vector2.zero;
            if (d.B("roof", true)) GableRoof(k, d.Get("roof_mat") ?? "roof_tile", -hw - t, hw + t, -hz - t, hz + t, h + .2f, d.F("pitch", 30), .7f, .5f, false, seed, beam, .2f);
            if (d.B("place_centre", true)) cx.Mark(id, root.TransformPoint(new Vector3(0, fy, 0)), d.F("yaw", 0));
        }

        // ---------------------------------------------------------------- piece by piece
        /// <summary>"type": "build" - a structure made of parts in its own local space (x right, y up, z front).</summary>
        public static void Parts(SbCtx cx, Dictionary<string, object> d, int index)
        {
            string id = cx.Unique(d.S("id", d.S("name", "build" + index)).ToLowerInvariant().Replace(' ', '_'));
            Vector2 at = V2(d.Get("at"), Vector2.zero); float yaw = d.F("yaw", 0);
            float y0 = d.Has("y") ? d.F("y", 0) : cx.GroundY(at.x, at.y);
            // the root is named PROP_<id>: a script can move it ({"do":"prop","name":"<id>"}) or put a copy in a hand ("item":"prop:<id>")
            var root = cx.Node("PROP_" + id, null, new Vector3(at.x, y0, at.y), yaw, true);
            var k = new Kit(cx, root, id); int n = 0; var pl = d.L("parts"); int seed = cx.seed * 17 + index * 131;
            var walk = new SbMesh(); bool isRoom = d.S("type", "build").ToLowerInvariant() == "room";
            if (isRoom) RoomShell(cx, k, root, id, d, walk, seed);
            if (pl == null) { if (!isRoom) { cx.Warn("build '" + id + "' has no \"parts\""); return; } pl = new List<object>(); }
            void WalkTop(Vector3 c, Vector3 size, Quaternion r)
            {
                Vector3 X = r * Vector3.right * (size.x * .5f), Z = r * Vector3.forward * (size.z * .5f), o = c + r * Vector3.up * (size.y * .5f);
                walk.Quad(o - X - Z, o - X + Z, o + X + Z, o + X - Z, Vector2.zero, Vector2.up, Vector2.one, Vector2.right, Vector3.up);
            }
            foreach (var po in pl)
            {
                if (!(po is Dictionary<string, object> p)) continue; n++;
                string part = p.S("part", p.S("type", "box")).ToLowerInvariant();
                switch (part)
                {
                    case "wall":
                        {
                            Vector3 a = V3(p.Get("from"), Vector3.zero), b = V3(p.Get("to"), Vector3.right * 3); float yb = p.F("y", 0), h = p.F("h", 2.5f), t = p.F("t", .24f);
                            a.y = yb; b.y = yb; Vector3 U = (b - a).normalized, N = Vector3.Cross(Vector3.up, U).normalized;   // outside = left of the direction a -> b ... flipped by "flip"
                            if (p.B("flip", false)) N = -N;
                            var ops = new List<Opening>(); var ol = p.L("openings");
                            if (ol != null) foreach (var oo in ol) if (oo is Dictionary<string, object> od) ops.Add(new Opening { x = od.F("at", 1), w = od.F("w", 1), y = od.F("y", od.S("type", "window") == "door" ? 0 : 1), h = od.F("h", od.S("type", "window") == "door" ? 2 : 1), kind = od.S("type", "window"), shutters = od.B("shutters", false) });
                            Wall(k.M(p.Get("mat"), "plaster"), a, b, h, t, N, ops, n * 1.7f);
                            if (p.B("frame", false)) Frame(k.M(p.Get("frame_mat"), "timber"), a, b, h, t, N, ops);
                            foreach (var o in ops)
                            {
                                if (o.kind == "door") Door(k, id + (ops.Count > 1 || n > 1 ? "_" + n : ""), a, U, N, t, o, SbMats.Get("planks"), SbMats.Get("iron"), root);
                                else if (o.kind == "window") Window(k, a, U, N, t, o, SbMats.Get("timber"), SbMats.Get("planks"), cx.night && SbNoise.H(seed, n, 3) < .6f, seed + n);
                            }
                            if (p.B("solid", true)) cx.Blocker(root.TransformPoint(a), root.TransformPoint(b), Mathf.Max(.4f, t));
                            break;
                        }
                    case "box": case "block": case "slab":
                        {
                            Vector3 c = V3(p.Get("at"), Vector3.zero), s = V3(p.Get("size"), Vector3.one), r = V3(p.Get("rot"), Vector3.zero);
                            if (p.Get("at") is List<object> al && al.Count == 2) c = new Vector3(c.x, s.y * .5f, c.z);
                            var mb = k.M(p.Get("mat"), "stone"); string mk = SbMats.Kind((p.Get("mat") as string ?? "stone").Split('#')[0]);
                            mb.uvOff = new Vector2(n * .37f, n * .21f);
                            mb.Box(c, s, Quaternion.Euler(r), mk == "stone" || mk == "plaster" || mk == "cobble" || mk == "rock" || mk == "brick"); mb.uvOff = Vector2.zero;
                            if (p.B("walk", false)) WalkTop(c, s, Quaternion.Euler(r));
                            if (p.B("solid", false)) cx.Blocker(root.TransformPoint(c - Quaternion.Euler(r) * Vector3.right * (s.x * .5f)), root.TransformPoint(c + Quaternion.Euler(r) * Vector3.right * (s.x * .5f)), s.z);
                            break;
                        }
                    case "beam": case "plank": case "post":
                        {
                            Vector3 a = V3(p.Get("from"), Vector3.zero), b = V3(p.Get("to"), Vector3.up * 2.5f); float w = p.F("w", .18f), h = p.F("h", p.F("w", .18f));
                            var pts = new List<Vector3> { a }; float sag = p.F("sag", 0);
                            if (p.Has("bend") || sag != 0)
                            {
                                // bent: through a control point, or sagging under its own weight
                                Vector3 ctl = p.Has("bend") ? V3(p.Get("bend"), (a + b) * .5f) : (a + b) * .5f - Vector3.up * sag * 2;
                                pts.Clear(); for (int i = 0; i <= 10; i++) { float s = i / 10f; pts.Add((1 - s) * (1 - s) * a + 2 * s * (1 - s) * ctl + s * s * b); }
                            }
                            else pts.Add(b);
                            var mb = k.M(p.Get("mat"), "timber"); mb.uvOff = new Vector2(n * .53f, n * .29f);
                            mb.Sweep(pts, w, h, Mathf.Abs((b - a).normalized.y) > .9f ? Vector3.forward : Vector3.up); mb.uvOff = Vector2.zero;
                            break;
                        }
                    case "pole": case "log": case "rope": case "pipe": case "tube":
                        {
                            var pts = new List<Vector3>(); var pj = p.L("points");
                            if (pj != null) foreach (var q in pj) pts.Add(V3(q, Vector3.zero));
                            else { pts.Add(V3(p.Get("from"), Vector3.zero)); pts.Add(V3(p.Get("to"), Vector3.up * 2)); }
                            float r = p.F("r", part == "rope" ? .02f : .08f), sag = p.F("sag", 0);
                            if (sag != 0 && pts.Count == 2)
                            {
                                Vector3 a = pts[0], b = pts[1]; pts.Clear();
                                for (int i = 0; i <= 12; i++) { float s = i / 12f; var q = Vector3.Lerp(a, b, s); q.y -= sag * 4 * s * (1 - s); pts.Add(q); }
                            }
                            var mb = k.M(SbMats.Get(p.Get("mat"), part == "rope" ? "rope" : part == "log" ? "bark" : "timber"), null, part == "rope");
                            var rr = new List<float>(); for (int i = 0; i < pts.Count; i++) rr.Add(r * Mathf.Lerp(1, p.F("taper", 1), i / (float)Mathf.Max(1, pts.Count - 1)));
                            mb.Tube(pts, rr, part == "rope" ? 6 : 12, true, Mathf.Max(1, Mathf.Round(2 * Mathf.PI * r)), part != "log");
                            break;
                        }
                    case "roof":
                        {
                            var rc = JsonExt.Floats(p.Get("rect")); if (rc == null || rc.Length < 4) { cx.Warn("roof part needs \"rect\": [x0, z0, x1, z1]"); break; }
                            string mk = p.Get("mat") as string ?? "thatch"; bool th = SbMats.Kind(mk.Split('#')[0]) == "thatch";
                            string kind = p.S("kind", "gable"); float y = p.F("y", 2.5f), pitch = p.F("pitch", th ? 50 : 42), ov = p.F("overhang", .45f);
                            if (kind == "shed" || kind == "lean")
                            {
                                var mb = k.M(p.Get("mat"), th ? "thatch" : "shingles"); float rise = (rc[3] - rc[1]) * Mathf.Tan(pitch * Mathf.Deg2Rad);
                                RoofSlab(mb, new Vector3(rc[0] - ov, y - ov * Mathf.Tan(pitch * Mathf.Deg2Rad), rc[3] + ov), new Vector3(rc[2] + ov, y - ov * Mathf.Tan(pitch * Mathf.Deg2Rad), rc[3] + ov), new Vector3(rc[0] - ov, y + rise, rc[1]), new Vector3(rc[2] + ov, y + rise, rc[1]), th ? .28f : .09f, .04f, .01f, seed + n);
                            }
                            else GableRoof(k, p.Get("mat") ?? "thatch", rc[0], rc[2], rc[1], rc[3], y, pitch, ov, p.F("gable_overhang", .35f), th, seed + n, SbMats.Get("timber"));
                            break;
                        }
                    case "floor": case "deck":
                        {
                            var rc = JsonExt.Floats(p.Get("rect")); if (rc == null || rc.Length < 4) { cx.Warn("floor part needs \"rect\": [x0, z0, x1, z1]"); break; }
                            float y = p.F("y", 0), t = p.F("t", .12f);
                            // "show": false = an invisible floor (swimmers tread on it under the sea; seen from under water it looked
                            // like a stone floor Pinky stood on)
                            if (p.B("show", true)) k.M(p.Get("mat"), "planks").Box(new Vector3((rc[0] + rc[2]) * .5f, y - t * .5f, (rc[1] + rc[3]) * .5f), new Vector3(rc[2] - rc[0], t, rc[3] - rc[1]), 0, false);
                            if (p.B("walk", true)) WalkTop(new Vector3((rc[0] + rc[2]) * .5f, y - t * .5f, (rc[1] + rc[3]) * .5f), new Vector3(rc[2] - rc[0], t, rc[3] - rc[1]), Quaternion.identity);
                            break;
                        }
                    case "stairs": case "steps":
                        {
                            Vector3 a = V3(p.Get("from"), Vector3.zero), b = V3(p.Get("to"), new Vector3(0, 1, 2)); float w = p.F("w", 1.1f); int ns = Mathf.Max(1, p.I("steps", Mathf.Max(1, Mathf.RoundToInt(Mathf.Abs(b.y - a.y) / .19f))));
                            var mb = k.M(p.Get("mat"), "stone"); Vector3 run = new Vector3(b.x - a.x, 0, b.z - a.z); float rl = run.magnitude; if (rl < .01f) break; run /= rl;
                            float rh = (b.y - a.y) / ns, td = rl / ns; var rot = Quaternion.LookRotation(run, Vector3.up);
                            for (int i = 0; i < ns; i++)
                            {
                                float top = a.y + rh * (i + 1); Vector3 c = a + run * (td * (i + .5f)); c.y = (top + Mathf.Min(a.y, b.y) - .3f) * .5f;
                                mb.uvOff = new Vector2(i * .31f, i * .17f);
                                mb.Box(c, new Vector3(w, top - (Mathf.Min(a.y, b.y) - .3f), td + .01f), rot, true);
                            }
                            mb.uvOff = Vector2.zero;
                            if (p.B("walk", true))
                            {
                                // one ramp over the steps (feet glide up it)
                                Vector3 sd = rot * Vector3.right * (w * .5f), a2 = a, b2 = b;
                                walk.Quad(a2 - sd, a2 + sd, b2 + sd, b2 - sd, Vector2.zero, Vector2.up, Vector2.one, Vector2.right, Vector3.up);
                            }
                            break;
                        }
                    case "lantern": case "paper_lantern":
                        {
                            // a round paper lantern on a cord; lit = true (always), false, or "night" (default)
                            Vector3 c = V3(p.Get("at"), Vector3.up * 2.5f); float r = p.F("r", .26f); bool lit = p.Get("lit") is bool lb ? lb : cx.night;
                            var col = SbMats.Hex(p.S("color", "#e9b56a"), Color.white);
                            var pm = SbMats.Lit("paper", col, 0, 1, 1, 0, lit ? new Color(1f, .62f, .26f) * p.F("glow", 2.2f) : Color.black);
                            var mb = k.M(pm, lit ? "Glass_lantern" : "Glass_lantern_off", true);
                            var pts = new List<Vector3>(); var rr = new List<float>();
                            for (int i = 0; i <= 8; i++) { float t = i / 8f; pts.Add(c + Vector3.up * (r * 1.15f * (t * 2 - 1))); rr.Add(r * Mathf.Sqrt(Mathf.Max(.08f, 1 - (t * 2 - 1) * (t * 2 - 1) * .92f))); }
                            mb.Tube(pts, rr, 14, true, 1, false);
                            var dk = k.M(SbMats.Get("lacquer#201a16"), "Latch_lantern");
                            dk.Cylinder(c + Vector3.up * (r * 1.12f), r * .42f, .05f, 10); dk.Cylinder(c - Vector3.up * (r * 1.17f), r * .42f, .05f, 10);
                            float cord = p.F("cord", .5f);
                            if (cord > 0) k.M(SbMats.Get("rope"), null, true).Tube(new[] { c + Vector3.up * (r * 1.15f), c + Vector3.up * (r * 1.15f + cord) }, new[] { .01f }, 5, false, 1, true);
                            if (lit) cx.Lamp(id, root, c, new Color(1f, .66f, .32f), p.F("watts", 7000), p.F("range", 10), p.F("flicker", .15f), true);
                            break;
                        }
                    case "torch":
                        {
                            Vector3 c = V3(p.Get("at"), Vector3.up * 2.2f); bool lit = p.Get("lit") is bool lb ? lb : cx.night;
                            var im = k.M(SbMats.Get("iron"), "Latch_iron");
                            im.Cylinder(c - Vector3.up * .45f, .03f, .45f, 6); im.Cylinder(c - Vector3.up * .03f, .07f, .1f, 8, .09f);
                            if (lit)
                            {
                                var em = k.M(SbMats.Lit("rock", new Color(1f, .5f, .15f), 0, 1, 1, 0, new Color(1f, .42f, .1f) * 4f), "Glass_flame", true);
                                SbProps.Rock(em, c + Vector3.up * .16f, .1f, seed + n);
                                cx.Lamp(id, root, c + Vector3.up * .25f, new Color(1f, .55f, .22f), p.F("watts", 10000), p.F("range", 13), .5f, true);
                            }
                            break;
                        }
                    case "candle":
                        {
                            Vector3 c = V3(p.Get("at"), Vector3.up); bool lit = p.Get("lit") is bool lb ? lb : true;
                            k.M(SbMats.Get("paper#e8dcc0"), "Latch_wax").Cylinder(c, .018f, p.F("h", .16f), 6);
                            if (lit)
                            {
                                var em = k.M(SbMats.Lit("rock", new Color(1f, .7f, .3f), 0, 1, 1, 0, new Color(1f, .6f, .2f) * 5f), "Glass_flame", true);
                                SbProps.Rock(em, c + Vector3.up * (p.F("h", .16f) + .03f), .022f, seed + n);
                                if (p.B("light", true)) cx.Lamp(id, root, c + Vector3.up * .3f, new Color(1f, .7f, .4f), p.F("watts", 3500), p.F("range", 6), .4f, true);
                            }
                            break;
                        }
                    case "railing": case "rail":
                        {
                            Vector3 a = V3(p.Get("from"), Vector3.zero), b = V3(p.Get("to"), Vector3.right * 2); float h = p.F("h", .95f);
                            var mb = k.M(p.Get("mat"), "timber"); float L = (b - a).magnitude; int np = Mathf.Max(1, Mathf.RoundToInt(L / 1.2f));
                            for (int i = 0; i <= np; i++) { Vector3 q = Vector3.Lerp(a, b, i / (float)np); mb.uvOff = new Vector2(i * .4f, 0); mb.Sweep(new[] { q, q + Vector3.up * h }, .08f, .08f, Vector3.forward); }
                            mb.Sweep(new[] { a + Vector3.up * h, b + Vector3.up * h }, .1f, .07f, Vector3.up);
                            mb.Sweep(new[] { a + Vector3.up * (h * .5f), b + Vector3.up * (h * .5f) }, .06f, .05f, Vector3.up); mb.uvOff = Vector2.zero;
                            if (p.B("solid", true)) cx.Blocker(root.TransformPoint(a), root.TransformPoint(b), .25f);
                            break;
                        }
                    case "cloth": case "awning": case "banner":
                        {
                            var cl = p.L("corners"); if (cl == null || cl.Count < 4) { cx.Warn("cloth part needs 4 \"corners\""); break; }
                            object ms = p.Get("mat") ?? "cloth"; string kind = "cloth", tint = p.S("tint", null);
                            if (ms is string s2) { int hh = s2.IndexOf('#'); if (hh >= 0) { tint = s2.Substring(hh); s2 = s2.Substring(0, hh); } if (s2.Length > 0) kind = s2; }
                            var m = SbMats.Lit(kind, SbMats.Hex(tint, Color.white), 0, 1, 1, 0, default, true);
                            k.M(m, "cloth", true).Sheet(V3(cl[0], Vector3.zero), V3(cl[1], Vector3.zero), V3(cl[2], Vector3.zero), V3(cl[3], Vector3.zero), p.F("sag", .25f), 10);
                            break;
                        }
                    case "cylinder": case "column": case "barrel_shape":
                        {
                            Vector3 c = V3(p.Get("at"), Vector3.zero); if (p.Get("at") is List<object> al && al.Count == 2) c.y = 0;
                            string mk = SbMats.Kind((p.Get("mat") as string ?? "stone").Split('#')[0]);
                            k.M(p.Get("mat"), "stone").Cylinder(c, p.F("r", .4f), p.F("h", 1f), p.I("sides", 18), p.F("r_top", -1), mk == "timber" || mk == "wood" || mk == "lacquer" || mk == "planks");
                            if (p.B("solid", false)) cx.BlockCircle(root.TransformPoint(c), p.F("r", .4f));
                            break;
                        }
                    case "blocker": case "obstacle":
                        {
                            // [blocker] an invisible obstacle for walking (the walls and furniture of an imported model, which the walk grid
                            // does not know): from / to + t = a wall segment or a furniture footprint (t = its depth), at + r = a round one.
                            // People are routed round it; a doorway is a gap between two blockers.
                            if (p.Has("r")) cx.BlockCircle(root.TransformPoint(V3(p.Get("at"), Vector3.zero)), p.F("r", .4f));
                            else cx.Blocker(root.TransformPoint(V3(p.Get("from"), Vector3.zero)), root.TransformPoint(V3(p.Get("to"), Vector3.right)), Mathf.Max(.08f, p.F("t", .3f)));
                            break;
                        }
                    case "place":
                        {
                            Vector3 c = root.TransformPoint(V3(p.Get("at"), Vector3.zero)); cx.Mark(p.S("name", id), c, p.F("yaw", 0) + yaw); break;
                        }
                    case "seat":
                        {
                            Vector3 c = root.TransformPoint(V3(p.Get("at"), Vector3.zero)); cx.Seat(p.S("name", id + "_seat"), c, p.F("yaw", 0) + yaw, p.F("seat_y", .52f)); break;
                        }
                    case "lamp":
                        {
                            cx.Lamp(id, root, V3(p.Get("at"), Vector3.up * 2), SbMats.Hex(p.S("color", "#ffa040"), Color.white), p.F("watts", 8000), p.F("range", 12), p.F("flicker", .25f), p.B("always", false)); break;
                        }
                    default: cx.Warn("unknown part \"" + part + "\" in build '" + id + "' (parts: wall box beam pole log rope roof floor stairs railing cloth cylinder lantern torch candle place seat lamp)"); break;
                }
            }
            k.Flush();
            if (walk.Count > 0) cx.Emit("WALK_" + id, walk, SbMats.Get("stone"), root, true, false);
            if (d.Has("place")) cx.Mark(id, new Vector3(at.x, y0, at.y) + Quaternion.Euler(0, yaw, 0) * (V3(d.Get("place"), new Vector3(0, 0, 3))), yaw);
            cx.built.Add(new Dictionary<string, object> { { "type", isRoom ? "room" : "build" }, { "id", id }, { "at", new List<object> { (double)at.x, (double)at.y } }, { "y", (double)y0 }, { "parts", (double)n } });
        }
    }
}
