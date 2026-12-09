// [extras] Shared resources for the cartoon "extra" NPCs (cast type "extra"): materials (PolyApp/Toon + outline,
// PolyApp/ToonDecal), procedural meshes (unit sphere, lathes for the bean torso / hats / skirt, torus for glasses),
// the face atlas (eyes, brows, mouths, sweat, hair, mustache, beard ... drawn once with anti-aliased SDFs), torso outfit
// textures (flat colour blocks with dark outlines, cached per outfit + colours) and the outfit presets.
// Everything is built once per session and shared by every extra (fast preview with 8-15 extras).
using System;
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    /// <summary>Resolved look of one extra (outfit preset + seed + cast overrides).</summary>
    public class ExtraLook
    {
        public string outfit = "vest", variant = "";
        public float height = 1.62f, headK = 0.38f;
        public Color skin = Color.white;
        public string style = "vest";
        public Color top, top2 = Color.white, pants, accent;
        public string hat = "none"; public Color hatColor, hatBand; public bool hatStripes;
        public string hair = "side"; public Color hairColor;
        public bool mustache, beard, glasses, sideburns, pocketPens;
        public string neck = "none"; public Color neckColor;
        public Color legsColor = new Color(0.08f, 0.07f, 0.08f), shoeColor = new Color(0.12f, 0.09f, 0.08f), handColor = new Color(0.08f, 0.07f, 0.08f);
        public float legFlare;
        public bool skirt; public Color skirtColor; public float skirtLen = 0.2f;
        public string mood = "neutral";
    }

    public static class ExtraKit
    {
        // ------------------------------------------------------------------ materials
        static Material toon, limbs, decal, stripes;
        public static Material Toon { get { if (!toon) { toon = new Material(WorldKit.Find("PolyApp/Toon")); toon.name = "ExtraToon"; } return toon; } }
        /// <summary>Same toon shading without the outline pass (black hose limbs, hands, shoes: an outline adds nothing).</summary>
        public static Material Limbs { get { if (!limbs) { limbs = new Material(WorldKit.Find("PolyApp/Toon")); limbs.name = "ExtraLimbs"; limbs.SetShaderPassEnabled("SRPDefaultUnlit", false); } return limbs; } }
        public static Material Decal { get { if (!decal) { decal = new Material(WorldKit.Find("PolyApp/ToonDecal")); decal.name = "ExtraFace"; decal.SetTexture("_BaseMap", FaceAtlas); } return decal; } }
        /// <summary>Toon with a white/grey stripe texture (railroad cap, Egyptian headdress); colour via _BaseColor.</summary>
        public static Material Stripes
        {
            get
            {
                if (stripes) return stripes;
                var tx = new Texture2D(2, 8, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Repeat, name = "ExtraStripes" };
                var px = new Color[16];
                for (int y = 0; y < 8; y++) for (int x = 0; x < 2; x++) px[y * 2 + x] = (y / 2) % 2 == 0 ? Color.white : new Color(0.38f, 0.38f, 0.42f);
                tx.SetPixels(px); tx.Apply();
                stripes = new Material(WorldKit.Find("PolyApp/Toon")); stripes.name = "ExtraStripes";
                stripes.SetTexture("_BaseMap", tx); stripes.SetTextureScale("_BaseMap", new Vector2(1, 5));
                return stripes;
            }
        }
        static readonly Dictionary<string, Material> torsoMats = new Dictionary<string, Material>();
        public static Material TorsoMat(ExtraLook L)
        {
            string key = L.style + "|" + Hex(L.top) + Hex(L.top2) + Hex(L.pants) + Hex(L.accent) + (L.pocketPens ? "p" : "");
            if (torsoMats.TryGetValue(key, out var m) && m) return m;
            m = new Material(WorldKit.Find("PolyApp/Toon")) { name = "ExtraTorso_" + L.style };
            m.SetTexture("_BaseMap", TorsoTex(L));
            torsoMats[key] = m;
            return m;
        }
        static string Hex(Color c) => ColorUtility.ToHtmlStringRGB(c);

        // ------------------------------------------------------------------ meshes
        static readonly Dictionary<string, Mesh> meshes = new Dictionary<string, Mesh>();
        static Mesh Cached(string k, Func<Mesh> f) { if (meshes.TryGetValue(k, out var m) && m) return m; m = f(); m.name = "extra_" + k; meshes[k] = m; return m; }

        /// <summary>Unit sphere, smooth normals; u around (front +Z at u = .5), v = latitude 0 (bottom) .. 1 (top).</summary>
        public static Mesh Sphere(int lon = 40, int lat = 28) => Cached("sphere" + lon + "_" + lat, () =>
        {
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var tri = new List<int>();
            for (int j = 0; j <= lat; j++)
            {
                float b = Mathf.PI * j / lat - Mathf.PI / 2f;
                for (int i = 0; i <= lon; i++)
                {
                    float a = 2f * Mathf.PI * i / lon - Mathf.PI;
                    v.Add(new Vector3(Mathf.Sin(a) * Mathf.Cos(b), Mathf.Sin(b), Mathf.Cos(a) * Mathf.Cos(b)));
                    uv.Add(new Vector2((float)i / lon, (float)j / lat));
                }
            }
            for (int j = 0; j < lat; j++) for (int i = 0; i < lon; i++)
                {
                    int a0 = j * (lon + 1) + i, a1 = a0 + 1, b0 = a0 + lon + 1, b1 = b0 + 1;
                    tri.Add(a0); tri.Add(a1); tri.Add(b0); tri.Add(a1); tri.Add(b1); tri.Add(b0);
                }
            var m = new Mesh(); m.SetVertices(v); m.SetNormals(v); m.SetUVs(0, uv); m.SetTriangles(tri, 0); m.RecalculateBounds();
            return m;
        });

        /// <summary>Surface of revolution of a profile (r, y) going from the axis at the bottom out and back to the axis at
        /// the top; smooth normals from the profile tangent (so the outline hull never cracks); front (+Z) at u = .5;
        /// v = y between yMin and yMax (vByY) or the profile arc length.</summary>
        public static Mesh Lathe(Vector2[] p, int segs, bool vByY = true)
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var tri = new List<int>();
            float ymin = float.MaxValue, ymax = float.MinValue; foreach (var q in p) { ymin = Mathf.Min(ymin, q.y); ymax = Mathf.Max(ymax, q.y); }
            var arc = new float[p.Length]; for (int k = 1; k < p.Length; k++) arc[k] = arc[k - 1] + Vector2.Distance(p[k], p[k - 1]);
            for (int k = 0; k < p.Length; k++)
            {
                Vector2 tg = p[Mathf.Min(p.Length - 1, k + 1)] - p[Mathf.Max(0, k - 1)];
                Vector2 nn = new Vector2(tg.y, -tg.x).normalized;
                if (k == 0) nn = Vector2.down; if (k == p.Length - 1 && p[k].x < 1e-4f) nn = Vector2.up;
                float vv = vByY ? (p[k].y - ymin) / Mathf.Max(1e-5f, ymax - ymin) : arc[k] / Mathf.Max(1e-5f, arc[p.Length - 1]);
                for (int i = 0; i <= segs; i++)
                {
                    float a = 2f * Mathf.PI * i / segs - Mathf.PI;
                    float s = Mathf.Sin(a), c = Mathf.Cos(a);
                    v.Add(new Vector3(p[k].x * s, p[k].y, p[k].x * c));
                    n.Add(new Vector3(nn.x * s, nn.y, nn.x * c));
                    uv.Add(new Vector2((float)i / segs, vv));
                }
            }
            for (int k = 0; k < p.Length - 1; k++) for (int i = 0; i < segs; i++)
                {
                    int a0 = k * (segs + 1) + i, a1 = a0 + 1, b0 = a0 + segs + 1, b1 = b0 + 1;
                    tri.Add(a0); tri.Add(a1); tri.Add(b0); tri.Add(a1); tri.Add(b1); tri.Add(b0);
                }
            var m = new Mesh(); m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetTriangles(tri, 0); m.RecalculateBounds();
            return m;
        }

        /// <summary>Bean torso profile: unit height (0..1), max radius .5 (scale x/z by the bean diameter).</summary>
        public static readonly Vector2[] BeanProfile =
        {
            new Vector2(0f, 0f), new Vector2(0.2f, 0.006f), new Vector2(0.36f, 0.035f), new Vector2(0.46f, 0.1f), new Vector2(0.5f, 0.22f),
            new Vector2(0.5f, 0.42f), new Vector2(0.48f, 0.6f), new Vector2(0.44f, 0.75f), new Vector2(0.37f, 0.87f), new Vector2(0.26f, 0.955f),
            new Vector2(0.12f, 0.993f), new Vector2(0f, 1f),
        };
        public static float BeanR(float y)
        {
            var p = BeanProfile;
            for (int k = 1; k < p.Length; k++) if (y <= p[k].y) { float u = Mathf.InverseLerp(p[k - 1].y, p[k].y, y); return Mathf.Lerp(p[k - 1].x, p[k].x, u); }
            return 0f;
        }
        public static Mesh Bean() => Cached("bean", () => Lathe(BeanProfile, 36));

        /// <summary>Skirt / coat hem: from the attach ring (radius 1 at y 0) down to y -1, flaring out.</summary>
        public static Mesh Skirt() => Cached("skirt", () => Lathe(new[] { new Vector2(0, 0.02f), new Vector2(1.0f, 0.02f), new Vector2(1.06f, -0.3f), new Vector2(1.22f, -0.95f), new Vector2(1.22f, -1.0f), new Vector2(1.1f, -1.02f), new Vector2(0f, -1.0f) }, 32));

        /// <summary>Hats: base ring radius 1 at y = 0 (sits on the head sphere), crowns rise in +y.</summary>
        public static Mesh Hat(string kind) => Cached("hat_" + kind, () =>
        {
            switch (kind)
            {
                case "bowler": return Lathe(new[] { new Vector2(0, 0), new Vector2(0.95f, 0), new Vector2(1.22f, 0.0f), new Vector2(1.33f, 0.07f), new Vector2(1.3f, 0.12f), new Vector2(1.04f, 0.07f), new Vector2(1.0f, 0.3f), new Vector2(0.92f, 0.62f), new Vector2(0.68f, 0.85f), new Vector2(0.32f, 0.95f), new Vector2(0, 0.97f) }, 36, false);
                case "top_hat": return Lathe(new[] { new Vector2(0, 0), new Vector2(0.95f, 0), new Vector2(1.36f, 0.0f), new Vector2(1.4f, 0.05f), new Vector2(1.32f, 0.08f), new Vector2(0.98f, 0.1f), new Vector2(0.96f, 0.5f), new Vector2(1.0f, 1.35f), new Vector2(1.04f, 1.45f), new Vector2(0.9f, 1.5f), new Vector2(0, 1.5f) }, 36, false);
                case "fedora": return Lathe(new[] { new Vector2(0, 0), new Vector2(0.95f, 0), new Vector2(1.45f, 0.03f), new Vector2(1.52f, 0.1f), new Vector2(1.42f, 0.12f), new Vector2(1.0f, 0.1f), new Vector2(0.96f, 0.5f), new Vector2(0.86f, 0.78f), new Vector2(0.6f, 0.8f), new Vector2(0.3f, 0.7f), new Vector2(0, 0.72f) }, 36, false);
                case "pillbox": return Lathe(new[] { new Vector2(0, 0), new Vector2(0.88f, 0), new Vector2(0.92f, 0.06f), new Vector2(0.92f, 0.36f), new Vector2(0.85f, 0.42f), new Vector2(0, 0.42f) }, 32, false);
                case "pith_helmet": return Lathe(new[] { new Vector2(0, -0.05f), new Vector2(0.95f, -0.02f), new Vector2(1.45f, -0.3f), new Vector2(1.52f, -0.26f), new Vector2(1.06f, 0.06f), new Vector2(1.02f, 0.4f), new Vector2(0.85f, 0.8f), new Vector2(0.5f, 1.02f), new Vector2(0.12f, 1.1f), new Vector2(0, 1.12f) }, 36, false);
                case "cap_crown": return Lathe(new[] { new Vector2(0, 0), new Vector2(1.0f, 0), new Vector2(1.07f, 0.1f), new Vector2(1.04f, 0.28f), new Vector2(0.86f, 0.44f), new Vector2(0.5f, 0.53f), new Vector2(0, 0.55f) }, 36, false);
                case "nemes_top": return Lathe(new[] { new Vector2(0, 0), new Vector2(1.0f, 0), new Vector2(1.06f, 0.12f), new Vector2(0.98f, 0.36f), new Vector2(0.7f, 0.6f), new Vector2(0.3f, 0.7f), new Vector2(0, 0.72f) }, 36, false);
            }
            return Sphere();
        });

        /// <summary>Torus in the XY plane (faces +Z), ring radius 1, tube radius r.</summary>
        public static Mesh Torus(float r = 0.14f) => Cached("torus" + r, () =>
        {
            int A = 28, B = 8; var v = new List<Vector3>(); var n = new List<Vector3>(); var tri = new List<int>();
            for (int i = 0; i <= A; i++)
            {
                float a = 2f * Mathf.PI * i / A; Vector3 c = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0);
                for (int j = 0; j <= B; j++)
                {
                    float b = 2f * Mathf.PI * j / B; Vector3 d = c * Mathf.Cos(b) + Vector3.forward * Mathf.Sin(b);
                    v.Add(c + d * r); n.Add(d);
                }
            }
            for (int i = 0; i < A; i++) for (int j = 0; j < B; j++)
                {
                    int a0 = i * (B + 1) + j, a1 = a0 + 1, b0 = a0 + B + 1, b1 = b0 + 1;
                    tri.Add(a0); tri.Add(b0); tri.Add(a1); tri.Add(a1); tri.Add(b0); tri.Add(b1);
                }
            var m = new Mesh(); m.SetVertices(v); m.SetNormals(n); m.SetTriangles(tri, 0); m.RecalculateBounds();
            return m;
        });

        // ------------------------------------------------------------------ face atlas
        public const int AtlasCells = 8, CellPx = 256;
        public const int E_DOT = 0, E_HAPPY = 1, E_WIDE = 2, E_HALF = 3, E_CLOSED = 4, E_SQUINT = 5, E_ANGRY = 6, E_TINY = 7,
            BROW = 8, BROW_ARCH = 9, M_LINE = 10, M_SMILE = 11, M_LAUGH = 12, M_SMIRK = 13, M_O = 14, M_TEETH = 15, M_FROWN = 16,
            M_WAVY = 17, M_TALK1 = 18, M_TALK2 = 19, M_FLAT = 20, M_SCREAM = 21, SWEAT = 22, HAIR = 23, MUSTACHE = 24, BEARD = 25,
            TUFT = 26, TEAR = 27, SIDEBURN = 28, VEIN = 29, M_GRIN = 30, M_SHOUT = 31;
        public static Rect CellUV(int cell)
        {
            int cx = cell % AtlasCells, cy = AtlasCells - 1 - cell / AtlasCells; float s = 1f / AtlasCells;
            return new Rect(cx * s, cy * s, s, s);
        }

        static Texture2D atlas;
        public static Texture2D FaceAtlas { get { if (!atlas) atlas = BuildAtlas(); return atlas; } }

        static readonly Color Ink = new Color(0.07f, 0.06f, 0.07f, 1f), Inside = new Color(0.36f, 0.08f, 0.1f, 1f), Tongue = new Color(0.92f, 0.45f, 0.5f, 1f),
            White = Color.white, DropCol = new Color(0.62f, 0.86f, 1f, 1f), DropInk = new Color(0.15f, 0.4f, 0.75f, 1f), Red = new Color(0.86f, 0.12f, 0.14f, 1f);

        class Cell
        {
            public readonly Color[] px; readonly int N; readonly float ps;
            public Cell(int n) { N = n; px = new Color[n * n]; ps = 2f / n; }
            public void Paint(Func<float, float, float> sd, Color c, float x0 = -1, float y0 = -1, float x1 = 1, float y1 = 1)
            {
                int i0 = Mathf.Clamp(Mathf.FloorToInt((x0 + 1) * 0.5f * N) - 3, 0, N - 1), i1 = Mathf.Clamp(Mathf.CeilToInt((x1 + 1) * 0.5f * N) + 3, 0, N - 1);
                int j0 = Mathf.Clamp(Mathf.FloorToInt((y0 + 1) * 0.5f * N) - 3, 0, N - 1), j1 = Mathf.Clamp(Mathf.CeilToInt((y1 + 1) * 0.5f * N) + 3, 0, N - 1);
                // coarse pass: skip 16 px blocks whose centre is farther than the block radius from the shape (SDF bound)
                const int B = 16; float rad = B * ps * 0.75f + ps;
                for (int bj = j0; bj <= j1; bj += B)
                for (int bi = i0; bi <= i1; bi += B)
                {
                    float cxb = (bi + B * 0.5f) / N * 2f - 1f, cyb = (bj + B * 0.5f) / N * 2f - 1f;
                    if (sd(cxb, cyb) > rad) continue;
                for (int j = bj; j <= Mathf.Min(j1, bj + B - 1); j++)
                {
                    float y = (j + 0.5f) / N * 2f - 1f;
                    for (int i = bi; i <= Mathf.Min(i1, bi + B - 1); i++)
                    {
                        float x = (i + 0.5f) / N * 2f - 1f;
                        float a = Mathf.Clamp01(0.5f - sd(x, y) / ps) * c.a;
                        if (a <= 0f) continue;
                        var d = px[j * N + i];
                        float oa = a + d.a * (1f - a);
                        if (oa <= 1e-5f) continue;
                        float k = d.a * (1f - a);
                        px[j * N + i] = new Color((c.r * a + d.r * k) / oa, (c.g * a + d.g * k) / oa, (c.b * a + d.b * k) / oa, oa);
                    }
                }
                }
            }
        }

        // signed distances (negative inside)
        static float Ell(float x, float y, float cx, float cy, float rx, float ry) { float dx = (x - cx) / rx, dy = (y - cy) / ry; return (Mathf.Sqrt(dx * dx + dy * dy) - 1f) * Mathf.Min(rx, ry); }
        static float SegD(float x, float y, Vector2 a, Vector2 b, out float h)
        {
            Vector2 p = new Vector2(x, y), ab = b - a; h = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-8f, ab.sqrMagnitude));
            return Vector2.Distance(p, a + ab * h);
        }
        /// <summary>Stroke along a polyline with a width that goes from w0 (first point) to w1 (last point).</summary>
        static Func<float, float, float> Stroke(List<Vector2> pts, float w0, float w1)
        {
            float total = 0; var cum = new float[pts.Count]; for (int k = 1; k < pts.Count; k++) { total += Vector2.Distance(pts[k], pts[k - 1]); cum[k] = total; }
            return (x, y) =>
            {
                float best = 1e9f;
                for (int k = 1; k < pts.Count; k++)
                {
                    float d = SegD(x, y, pts[k - 1], pts[k], out float h);
                    float u = total > 0 ? Mathf.Lerp(cum[k - 1], cum[k], h) / total : 0f;
                    best = Mathf.Min(best, d - Mathf.Lerp(w0, w1, u) * 0.5f);
                }
                return best;
            };
        }
        static Func<float, float, float> Stroke(List<Vector2> pts, float w) => Stroke(pts, w, w);
        static List<Vector2> Curve(Func<float, Vector2> f, int n = 32) { var l = new List<Vector2>(); for (int i = 0; i <= n; i++) l.Add(f((float)i / n)); return l; }
        static Func<float, float, float> Poly(List<Vector2> pts)
        {
            return (x, y) =>
            {
                float best = 1e9f; bool inside = false; int n = pts.Count;
                for (int i = 0, j = n - 1; i < n; j = i++)
                {
                    var a = pts[i]; var b = pts[j];
                    best = Mathf.Min(best, SegD(x, y, a, b, out _));
                    if ((a.y > y) != (b.y > y) && x < (b.x - a.x) * (y - a.y) / (b.y - a.y) + a.x) inside = !inside;
                }
                return inside ? -best : best;
            };
        }
        static Func<float, float, float> Ring(Func<float, float, float> sd, float w) => (x, y) => Mathf.Abs(sd(x, y)) - w * 0.5f;
        static Func<float, float, float> And(Func<float, float, float> a, Func<float, float, float> b) => (x, y) => Mathf.Max(a(x, y), b(x, y));
        static Func<float, float, float> RBox(float cx, float cy, float hx, float hy, float r) => (x, y) =>
        {
            float qx = Mathf.Abs(x - cx) - hx + r, qy = Mathf.Abs(y - cy) - hy + r;
            return new Vector2(Mathf.Max(qx, 0), Mathf.Max(qy, 0)).magnitude + Mathf.Min(Mathf.Max(qx, qy), 0) - r;
        };
        static void FillOutline(Cell c, Func<float, float, float> sd, Color fill, float w, Color ink)
        {
            c.Paint(sd, fill); c.Paint(Ring(sd, w), ink);
        }
        static List<Vector2> Drop(float cx, float cy, float s)
        {
            // round part at the bottom (from upper right, down through the bottom, to upper left), tip at the top
            var l = new List<Vector2>();
            for (int i = 0; i <= 28; i++) { float a = Mathf.Lerp(30f, -210f, i / 28f) * Mathf.Deg2Rad; l.Add(new Vector2(cx + Mathf.Cos(a) * 0.36f * s, cy - 0.22f * s + Mathf.Sin(a) * 0.36f * s)); }
            l.Add(new Vector2(cx, cy + 0.72f * s));
            return l;
        }

        static Texture2D BuildAtlas()
        {
            var t0 = Time.realtimeSinceStartup;
            int N = CellPx, S = AtlasCells * N;
            var all = new Color[S * S];
            for (int cell = 0; cell < 32; cell++)
            {
                var c = new Cell(N);
                DrawCell(c, cell);
                var r = CellUV(cell); int ox = Mathf.RoundToInt(r.x * S), oy = Mathf.RoundToInt(r.y * S);
                for (int j = 0; j < N; j++) for (int i = 0; i < N; i++)
                    {
                        var p = c.px[j * N + i];
                        // transparent texels keep the ink colour (no dark/white fringes in the mips)
                        all[(oy + j) * S + ox + i] = p.a <= 0f ? new Color(Ink.r, Ink.g, Ink.b, 0f) : p;
                    }
            }
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, true) { name = "ExtraFaceAtlas", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 2 };
            tex.SetPixels(all); tex.Apply(true, true);
            Debug.Log($"[PolyApp] [extras] face atlas {S}px built in {(Time.realtimeSinceStartup - t0) * 1000f:0} ms");
            return tex;
        }

        static void DrawCell(Cell c, int cell)
        {
            switch (cell)
            {
                case E_DOT: c.Paint((x, y) => Ell(x, y, 0, 0, 0.34f, 0.46f), Ink); break;
                case E_HAPPY: c.Paint(Stroke(Curve(u => { float a = Mathf.Lerp(20f, 160f, u) * Mathf.Deg2Rad; return new Vector2(Mathf.Cos(a) * 0.56f, Mathf.Sin(a) * 0.5f - 0.22f); }), 0.2f), Ink); break;
                case E_WIDE: c.Paint((x, y) => Ell(x, y, 0, 0, 0.62f, 0.72f), Ink); c.Paint((x, y) => Ell(x, y, 0, 0, 0.5f, 0.6f), White); c.Paint((x, y) => Ell(x, y, 0, -0.04f, 0.25f, 0.31f), Ink); break;
                case E_TINY: c.Paint((x, y) => Ell(x, y, 0, 0, 0.62f, 0.72f), Ink); c.Paint((x, y) => Ell(x, y, 0, 0, 0.5f, 0.6f), White); c.Paint((x, y) => Ell(x, y, 0, 0.0f, 0.11f, 0.14f), Ink); break;
                case E_HALF:
                    c.Paint((x, y) => Mathf.Max(Ell(x, y, 0, -0.06f, 0.36f, 0.46f), y - 0.02f), Ink);
                    c.Paint(Stroke(new List<Vector2> { new Vector2(-0.56f, 0.06f), new Vector2(0.56f, 0.06f) }, 0.14f), Ink); break;
                case E_CLOSED: c.Paint(Stroke(Curve(u => { float a = Mathf.Lerp(200f, 340f, u) * Mathf.Deg2Rad; return new Vector2(Mathf.Cos(a) * 0.52f, Mathf.Sin(a) * 0.3f + 0.08f); }), 0.16f), Ink); break;
                case E_SQUINT: c.Paint(Stroke(new List<Vector2> { new Vector2(-0.42f, 0.4f), new Vector2(0.34f, 0.0f), new Vector2(-0.42f, -0.4f) }, 0.18f), Ink); break;
                case E_ANGRY: c.Paint((x, y) => Mathf.Max(Ell(x, y, 0, -0.04f, 0.36f, 0.46f), y - (0.22f - 0.55f * x)), Ink); break;
                case BROW:
                    c.Paint(Stroke(Curve(u => { float x = Mathf.Lerp(-0.78f, 0.78f, u); return new Vector2(x, 0.13f * (1f - (x / 0.78f) * (x / 0.78f)) - 0.05f); }, 24), 0.3f, 0.4f), Ink); break;
                case BROW_ARCH:
                    c.Paint(Stroke(Curve(u => { float x = Mathf.Lerp(-0.74f, 0.74f, u); return new Vector2(x, 0.34f * (1f - (x / 0.74f) * (x / 0.74f)) - 0.16f); }, 24), 0.28f, 0.36f), Ink); break;
                case M_LINE: c.Paint(Stroke(Curve(u => { float x = Mathf.Lerp(-0.4f, 0.4f, u); return new Vector2(x, 0.07f * (x / 0.4f) * (x / 0.4f) - 0.04f); }, 16), 0.11f), Ink); break;
                case M_SMILE: c.Paint(Stroke(Curve(u => { float x = Mathf.Lerp(-0.56f, 0.56f, u); return new Vector2(x, 0.34f * (x / 0.56f) * (x / 0.56f) - 0.16f); }, 20), 0.12f), Ink); break;
                case M_FROWN: c.Paint(Stroke(Curve(u => { float x = Mathf.Lerp(-0.5f, 0.5f, u); return new Vector2(x, -0.3f * (x / 0.5f) * (x / 0.5f) + 0.08f); }, 20), 0.12f), Ink); break;
                case M_WAVY: c.Paint(Stroke(Curve(u => { float x = Mathf.Lerp(-0.5f, 0.5f, u); return new Vector2(x, 0.07f * Mathf.Sin(x * 15f)); }, 40), 0.1f), Ink); break;
                case M_SMIRK: c.Paint(Stroke(new List<Vector2> { new Vector2(-0.45f, -0.04f), new Vector2(-0.12f, -0.1f), new Vector2(0.2f, -0.06f), new Vector2(0.4f, 0.04f), new Vector2(0.52f, 0.16f) }, 0.12f), Ink); break;
                case M_FLAT: c.Paint(Stroke(new List<Vector2> { new Vector2(-0.08f, -0.05f), new Vector2(0.36f, -0.03f) }, 0.11f), Ink); break;
                case M_O: c.Paint((x, y) => Ell(x, y, 0, -0.02f, 0.27f, 0.33f), Ink); c.Paint((x, y) => Ell(x, y, 0, -0.02f, 0.18f, 0.24f), Inside); break;
                case M_TALK1: { Func<float, float, float> s = (x, y) => Ell(x, y, 0, -0.04f, 0.25f, 0.15f); FillOutline(c, s, Inside, 0.1f, Ink); break; }
                case M_TALK2:
                    {
                        Func<float, float, float> s = (x, y) => Ell(x, y, 0, -0.06f, 0.33f, 0.3f);
                        c.Paint(s, Inside); c.Paint(And(s, (x, y) => Ell(x, y, 0, -0.32f, 0.26f, 0.16f)), Tongue); c.Paint(Ring(s, 0.1f), Ink); break;
                    }
                case M_LAUGH:
                    {
                        var pts = new List<Vector2> { new Vector2(-0.6f, 0.2f), new Vector2(0.6f, 0.2f) };
                        for (int i = 0; i <= 24; i++) { float x = Mathf.Lerp(0.6f, -0.6f, i / 24f); pts.Add(new Vector2(x, 0.2f - 0.62f * Mathf.Sqrt(Mathf.Max(0, 1 - (x / 0.6f) * (x / 0.6f))))); }
                        var s = Poly(pts); c.Paint(s, Inside); c.Paint(And(s, (x, y) => Ell(x, y, 0.05f, -0.34f, 0.32f, 0.17f)), Tongue); c.Paint(Ring(s, 0.11f), Ink); break;
                    }
                case M_GRIN:
                    {
                        var pts = new List<Vector2> { new Vector2(-0.58f, 0.14f), new Vector2(0.58f, 0.14f) };
                        for (int i = 0; i <= 24; i++) { float x = Mathf.Lerp(0.58f, -0.58f, i / 24f); pts.Add(new Vector2(x, 0.14f - 0.38f * Mathf.Sqrt(Mathf.Max(0, 1 - (x / 0.58f) * (x / 0.58f))))); }
                        var s = Poly(pts); c.Paint(s, White);
                        c.Paint(And(s, Stroke(new List<Vector2> { new Vector2(-0.6f, -0.02f), new Vector2(0.6f, -0.02f) }, 0.04f)), Ink);
                        c.Paint(Ring(s, 0.1f), Ink); break;
                    }
                case M_TEETH:
                    {
                        var s = RBox(0, 0, 0.5f, 0.21f, 0.08f); c.Paint(s, White);
                        c.Paint(And(s, Stroke(new List<Vector2> { new Vector2(-0.6f, 0f), new Vector2(0.6f, 0f) }, 0.045f)), Ink);
                        foreach (float vx in new[] { -0.25f, 0f, 0.25f }) c.Paint(And(s, Stroke(new List<Vector2> { new Vector2(vx, -0.3f), new Vector2(vx, 0.3f) }, 0.045f)), Ink);
                        c.Paint(Ring(s, 0.09f), Ink); break;
                    }
                case M_SHOUT:
                    {
                        Func<float, float, float> s = (x, y) => Ell(x, y, 0, -0.04f, 0.4f, 0.34f);
                        c.Paint(s, Inside); c.Paint(And(s, (x, y) => 0.14f - y), White); c.Paint(And(s, (x, y) => y + 0.26f), White);
                        c.Paint(Ring(s, 0.1f), Ink); break;
                    }
                case M_SCREAM:
                    {
                        Func<float, float, float> s = (x, y) => Ell(x, y, 0, -0.06f, 0.3f, 0.46f);
                        c.Paint(s, Inside); c.Paint(And(s, (x, y) => 0.24f - y), White); c.Paint(And(s, (x, y) => Ell(x, y, 0, -0.42f, 0.24f, 0.14f)), Tongue);
                        c.Paint(Ring(s, 0.1f), Ink); break;
                    }
                case SWEAT: { var s = Poly(Drop(0, 0, 1f)); c.Paint(s, DropCol); c.Paint(Ring(s, 0.08f), DropInk); c.Paint((x, y) => Ell(x, y, -0.12f, -0.2f, 0.07f, 0.11f), White); break; }
                case TEAR: { var s = Poly(Drop(0, 0, 0.6f)); c.Paint(s, DropCol); c.Paint(Ring(s, 0.07f), DropInk); break; }
                case HAIR:
                    {
                        // solid cap shape: smooth rounded outline all round (clean edge, no zigzag)
                        FillOutline(c, RBox(0, 0, 0.9f, 0.9f, 0.62f), White, 0.12f, Ink); break;
                    }
                case SIDEBURN: FillOutline(c, RBox(0, 0, 0.32f, 0.8f, 0.2f), White, 0.09f, Ink); break;
                case MUSTACHE:
                    {
                        var pts = new List<Vector2> { new Vector2(-0.85f, 0.02f), new Vector2(-0.62f, 0.26f), new Vector2(-0.28f, 0.34f), new Vector2(0, 0.24f), new Vector2(0.28f, 0.34f), new Vector2(0.62f, 0.26f), new Vector2(0.85f, 0.02f),
                            new Vector2(0.72f, -0.1f), new Vector2(0.48f, -0.16f), new Vector2(0.22f, -0.1f), new Vector2(0, -0.18f), new Vector2(-0.22f, -0.1f), new Vector2(-0.48f, -0.16f), new Vector2(-0.72f, -0.1f) };
                        FillOutline(c, Poly(pts), White, 0.08f, Ink); break;
                    }
                case BEARD:
                    {
                        // fluffy lower edge outlined; the top (towards the cheeks) fades out, no line across the face
                        var low = new List<Vector2>();
                        for (int i = 0; i <= 40; i++) { float a = Mathf.Lerp(180f, 360f, i / 40f) * Mathf.Deg2Rad; low.Add(new Vector2(Mathf.Cos(a) * 0.9f, 0.3f + Mathf.Sin(a) * 1.08f + 0.06f * Mathf.Abs(Mathf.Sin(i * 0.9f)))); }
                        var pts = new List<Vector2> { new Vector2(-0.9f, 0.62f) }; pts.AddRange(low); pts.Add(new Vector2(0.9f, 0.62f));
                        c.Paint(Poly(pts), White); c.Paint(Stroke(low, 0.07f), Ink); break;
                    }
                case TUFT:
                    {
                        // three curved spikes sweeping to one side
                        var pts = new List<Vector2> { new Vector2(-0.7f, -0.7f), new Vector2(-0.66f, -0.15f), new Vector2(-0.52f, 0.3f), new Vector2(-0.2f, 0.66f), new Vector2(-0.3f, 0.22f), new Vector2(-0.22f, -0.05f),
                            new Vector2(-0.06f, 0.42f), new Vector2(0.28f, 0.82f), new Vector2(0.18f, 0.32f), new Vector2(0.2f, 0.0f), new Vector2(0.4f, 0.3f), new Vector2(0.74f, 0.5f), new Vector2(0.56f, 0.08f), new Vector2(0.7f, -0.7f) };
                        FillOutline(c, Poly(pts), White, 0.08f, Ink); break;
                    }
                case VEIN:
                    for (int q = 0; q < 4; q++)
                    {
                        float sx = (q & 1) == 0 ? -1 : 1, sy = (q & 2) == 0 ? -1 : 1;
                        float a0 = Mathf.Atan2(-sy, -sx) * Mathf.Rad2Deg;
                        var pts = Curve(u => { float a = (a0 + Mathf.Lerp(-55f, 55f, u)) * Mathf.Deg2Rad; return new Vector2(sx * 0.6f + Mathf.Cos(a) * 0.36f, sy * 0.6f + Mathf.Sin(a) * 0.36f); }, 12);
                        c.Paint(Stroke(pts, 0.15f), Red);
                    }
                    break;
            }
        }

        // ------------------------------------------------------------------ torso textures
        static readonly Dictionary<string, Texture2D> torsoTex = new Dictionary<string, Texture2D>();
        const float Aspect = 2.2f;   // metres around the bean / metres up it (u spans the circumference)

        static Texture2D TorsoTex(ExtraLook L)
        {
            string key = L.style + Hex(L.top) + Hex(L.top2) + Hex(L.pants) + Hex(L.accent) + (L.pocketPens ? "p" : "");
            if (torsoTex.TryGetValue(key, out var t) && t) return t;
            const int N = 256;
            var ids = new int[N * N]; var cols = new Color[N * N];
            for (int j = 0; j < N; j++) for (int i = 0; i < N; i++)
                {
                    Color acc = Color.clear; int id = 0;
                    for (int sy = 0; sy < 2; sy++) for (int sx = 0; sx < 2; sx++)
                        {
                            float u = (i + 0.25f + 0.5f * sx) / N, v = (j + 0.25f + 0.5f * sy) / N;
                            int rid = Region(L, (u - 0.5f) * Aspect, v, out Color c);
                            if (sx == 1 && sy == 1) id = rid;
                            acc += c;
                        }
                    ids[j * N + i] = id; cols[j * N + i] = acc * 0.25f;
                }
            var px = new Color[N * N]; var line = new Color(0.1f, 0.08f, 0.09f);
            for (int j = 0; j < N; j++) for (int i = 0; i < N; i++)
                {
                    int id = ids[j * N + i]; bool edge = false;
                    if (id >= 0)
                    {
                        int r = ids[j * N + (i + 1) % N], l = ids[j * N + (i + N - 1) % N], up = j + 1 < N ? ids[(j + 1) * N + i] : id, dn = j > 0 ? ids[(j - 1) * N + i] : id;
                        edge = (r != id && r >= 0 && r > id) || (l != id && l >= 0 && l > id) || (up != id && up >= 0 && up > id) || (dn != id && dn >= 0 && dn > id);
                        edge |= (r != id || l != id || up != id || dn != id) && Mathf.Abs(id) >= 100; // small details always outlined
                    }
                    var c = cols[j * N + i];
                    px[j * N + i] = edge ? Color.Lerp(c, line, 0.85f) : c;
                    px[j * N + i].a = 1f;
                }
            t = new Texture2D(N, N, TextureFormat.RGBA32, true) { name = "ExtraTorso_" + L.style, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 2 };
            t.wrapModeU = TextureWrapMode.Repeat;
            t.SetPixels(px); t.Apply(true, true);
            torsoTex[key] = t;
            return t;
        }

        static float Dark(float k) => k;
        static Color Mul(Color c, float k) => new Color(c.r * k, c.g * k, c.b * k, 1f);

        /// <summary>Outfit colour blocks on the bean: X = metres sideways from the front centre (around the bean), v = 0 bottom .. 1 top.
        /// Returns a region id (outlines are drawn where ids change; ids >= 100 are small details, always outlined).</summary>
        static int Region(ExtraLook L, float X, float v, out Color c)
        {
            float ax = Mathf.Abs(X);
            bool front = ax < 0.55f;
            Color shirt = L.top2, top = L.top, pants = L.pants, acc = L.accent;
            switch (L.style)
            {
                case "labcoat":
                    {
                        float vOpen = 0.62f; float half = v > vOpen ? 0.015f + (v - vOpen) * 0.42f : 0f;
                        if (front && v > vOpen && ax < half) { c = shirt; return 1; }
                        if (front && v > vOpen - 0.02f && ax < half + 0.06f && ax >= half && v > 0.66f) { c = Mul(top, 0.9f); return 2; } // lapels
                        if (front && v <= vOpen && ax < 0.006f) { c = Mul(top, 0.7f); return 3; }           // coat front edge
                        if (front && v > 0.12f && v < 0.3f && ax > 0.13f && ax < 0.3f) { c = Mul(top, 0.97f); return 104; } // pockets
                        if (L.pocketPens && front && X > 0.1f && X < 0.24f && v > 0.5f && v < 0.6f) { c = new Color(0.85f, 0.85f, 0.9f); return 105; }
                        if (L.pocketPens && front && X > 0.12f && X < 0.22f && v >= 0.6f && v < 0.67f) { int k = Mathf.FloorToInt((X - 0.12f) / 0.034f); c = k == 0 ? new Color(0.2f, 0.3f, 0.8f) : k == 1 ? new Color(0.85f, 0.15f, 0.15f) : new Color(0.1f, 0.1f, 0.1f); return 106 + k; }
                        c = top; return 0;
                    }
                case "suit":
                    {
                        if (v < 0.2f) { c = pants; return 5; }
                        float vOpen = 0.5f; float half = v > vOpen ? (v - vOpen) * 0.36f : 0f;
                        if (front && v > vOpen && ax < half) { c = shirt; return 1; }
                        if (front && v > vOpen && ax < half + 0.06f && v > 0.56f) { c = Mul(top, 0.78f); return 2; }
                        if (front && ax < 0.03f && (Mathf.Abs(v - 0.31f) < 0.025f || Mathf.Abs(v - 0.42f) < 0.025f) && ax * ax + (Mathf.Abs(v - 0.31f) < 0.03f ? (v - 0.31f) * (v - 0.31f) : (v - 0.42f) * (v - 0.42f)) < 0.0007f) { c = Mul(top, 0.45f); return 103; }
                        if (front && X > 0.12f && X < 0.22f && v > 0.62f && v < 0.7f && (v - 0.62f) > (X - 0.12f) * 0.5f) { c = Color.white; return 104; } // pocket square
                        c = top; return 0;
                    }
                case "vest":
                    {
                        if (v < 0.2f) { c = pants; return 5; }
                        if (v < 0.23f) { c = Mul(pants, 0.6f); return 6; }
                        float vOpen = 0.48f; float half = v > vOpen ? 0.02f + (v - vOpen) * 0.3f : 0.02f;
                        if (front && ax < half) { c = shirt; return 1; }
                        if (front && Mathf.Abs(X + half + 0.03f) < 0.025f && v < vOpen && ((v - 0.3f) % 0.09f + 0.09f) % 0.09f < 0.045f && v > 0.26f) { c = Mul(acc, 1f); return 103; } // buttons
                        // watch chain
                        float chain = 0.4f - 0.06f * Mathf.Cos((X - 0.02f) * 9f);
                        if (X > -0.2f && X < 0.24f && Mathf.Abs(v - chain) < 0.012f && ax > half) { c = new Color(0.95f, 0.75f, 0.2f); return 107; }
                        c = top; return 0;
                    }
                case "sweater_vest":
                case "cardigan":
                    {
                        if (v < 0.18f) { c = pants; return 5; }
                        bool card = L.style == "cardigan";
                        if (v < 0.25f && !card) { c = Mul(top, 0.8f); return 6; }      // ribbed hem
                        float vOpen = card ? 0.25f : 0.56f; float half = v > vOpen ? (card ? 0.012f + (v - vOpen) * 0.12f : (v - vOpen) * 0.42f) : (card ? 0.012f : 0f);
                        if (front && ax < half && v > (card ? 0.18f : vOpen)) { c = shirt; return 1; }
                        if (card && front && Mathf.Abs(X + half + 0.035f) < 0.02f && ((v - 0.24f) % 0.1f + 0.1f) % 0.1f < 0.04f && v < 0.7f) { c = Mul(top, 0.5f); return 103; }
                        if (!card)
                        {
                            float fx = X * 5f, fy = v * 5f; float dx = Mathf.Abs(fx - Mathf.Round(fx)), dy = Mathf.Abs(fy - Mathf.Round(fy));
                            if (dx + dy < 0.22f && v > 0.27f) { c = Color.Lerp(top, Color.white, 0.35f); return 108; }
                        }
                        c = top; return 0;
                    }
                case "kilt":
                    {
                        if (v < 0.36f)
                        {
                            if (front && v < 0.33f && Mathf.Abs(Mathf.Repeat(X, 0.07f) - 0.035f) < 0.004f) { c = Mul(shirt, 0.82f); return 3; }
                            c = shirt; return 1;
                        }
                        if (v < 0.4f) { c = acc; return 6; }
                        float collar = 0.74f + 0.025f * Mathf.Abs(Mathf.Sin(X * 22f));
                        if (v > collar) { int band = Mathf.FloorToInt((v - collar) / 0.045f); c = band % 2 == 0 ? new Color(0.95f, 0.72f, 0.2f) : new Color(0.15f, 0.35f, 0.75f); return 110 + band; }
                        c = top; return 0;
                    }
                case "leather":
                    {
                        if (v < 0.2f) { c = pants; return 5; }
                        if (v < 0.23f) { c = Mul(pants, 0.5f); return 6; }
                        float half = 0.06f + Mathf.Max(0f, v - 0.4f) * 0.35f;
                        if (front && ax < half)
                        {
                            float dx = Mathf.Repeat(X * 9f, 1f) - 0.5f, dy = Mathf.Repeat(v * 9f + (Mathf.Floor(X * 9f) % 2) * 0.5f, 1f) - 0.5f;
                            if (dx * dx + dy * dy < 0.06f) { c = Color.Lerp(shirt, Color.white, 0.6f); return 109; }
                            c = shirt; return 1;
                        }
                        // wide shirt collar points over the jacket
                        if (front && v > 0.72f && ax < half + 0.16f && (v - 0.72f) > (ax - half) * 0.9f) { c = shirt; return 2; }
                        c = top; return 0;
                    }
                case "apron":
                    {
                        if (v < 0.18f) { c = pants; return 5; }
                        if (front && ax < 0.24f && v < 0.47f) { c = acc; return 2; }
                        if (Mathf.Abs(v - 0.455f) < 0.012f) { c = Mul(acc, 0.9f); return 3; }  // apron strings
                        if (front && ax < 0.012f && v > 0.5f) { c = Mul(shirt, 0.85f); return 4; }
                        c = shirt; return 0;
                    }
                case "khaki":
                    {
                        if (v < 0.21f) { c = pants; return 5; }
                        if (v < 0.24f) { c = new Color(0.32f, 0.2f, 0.1f); return 6; }
                        if (front && ax < 0.008f) { c = Mul(top, 0.8f); return 3; }
                        if (front && ax > 0.07f && ax < 0.2f && v > 0.56f && v < 0.68f) { c = v > 0.65f ? Mul(top, 0.86f) : top; return v > 0.65f ? 104 : 105; }
                        if (front && v > 0.78f && ax < 0.08f + (v - 0.78f) * 0.6f && ax > (v - 0.78f) * 0.2f) { c = Mul(top, 0.9f); return 2; }
                        c = top; return 0;
                    }
                case "dress":
                    {
                        if (front && v > 0.84f && ax < 0.2f && ((X < 0 ? Mathf.Pow((X + 0.1f) / 0.1f, 2) : Mathf.Pow((X - 0.1f) / 0.1f, 2)) + Mathf.Pow((v - 0.9f) / 0.07f, 2)) < 1f) { c = Color.white; return 104; }
                        if (Mathf.Abs(v - 0.36f) < 0.018f) { c = acc; return 6; }
                        if (front && ax < 0.02f && v > 0.45f && v < 0.82f && Mathf.Repeat(v, 0.09f) < 0.035f) { c = Color.white; return 103; }
                        c = top; return 0;
                    }
                case "shirt_stripes":
                    {
                        if (v < 0.24f) { c = pants; return 5; }
                        int s = Mathf.FloorToInt(v / 0.07f);
                        c = s % 2 == 0 ? top : shirt; return s % 2 == 0 ? 0 : 1;
                    }
                case "shirt_tie":
                default:
                    {
                        if (v < 0.2f) { c = pants; return 5; }
                        if (v < 0.23f) { c = Mul(pants, 0.55f); return 6; }
                        if (front && ax < 0.007f && v > 0.25f) { c = Mul(top, 0.8f); return 3; }
                        if (front && X > 0.08f && X < 0.21f && v > 0.52f && v < 0.64f) { c = Mul(top, 0.95f); return 104; }
                        if (L.pocketPens && front && X > 0.09f && X < 0.2f && v >= 0.64f && v < 0.71f) { int k = Mathf.FloorToInt((X - 0.09f) / 0.037f); c = k == 0 ? new Color(0.2f, 0.3f, 0.8f) : k == 1 ? new Color(0.85f, 0.15f, 0.15f) : new Color(0.1f, 0.1f, 0.1f); return 106 + k; }
                        c = top; return 0;
                    }
            }
        }

        // ------------------------------------------------------------------ presets
        public static readonly string[] Outfits = { "vest", "1950s_fair", "1940s_lab", "1950s_scientist", "1960s_mit", "1970s_bar", "egypt", "comedian", "archaeologist", "collector" };
        public static readonly string[] Hats = { "none", "flat_cap", "bowler", "top_hat", "fedora", "pillbox", "pith_helmet", "headdress" };
        public static readonly string[] Moods = { "neutral", "happy", "laugh", "smug", "angry", "surprised", "sad", "worried", "bored", "scared", "thinking" };

        static Color C(int r, int g, int b) => new Color(r / 255f, g / 255f, b / 255f, 1f);
        static readonly Color[] Jackets = { C(46, 62, 110), C(110, 74, 48), C(118, 120, 126), C(98, 108, 60), C(122, 44, 52), C(30, 140, 136), C(214, 166, 40), C(108, 62, 132), C(60, 60, 66) };
        static readonly Color[] Shirts = { C(246, 244, 236), C(210, 226, 244), C(244, 236, 214), C(232, 244, 232) };
        static readonly Color[] Ties = { C(196, 40, 44), C(36, 70, 150), C(40, 120, 70), C(140, 40, 120), C(230, 170, 40), C(30, 30, 34) };
        static readonly Color[] HairCols = { C(110, 68, 36), C(46, 34, 28), C(196, 104, 44), C(140, 96, 60), C(220, 180, 96), C(80, 50, 30) };
        static readonly Color[] Pants = { C(52, 50, 58), C(70, 56, 46), C(40, 46, 70), C(90, 86, 80) };
        static readonly Color[] Dresses = { C(220, 80, 90), C(70, 150, 200), C(240, 190, 70), C(120, 190, 140), C(200, 120, 190) };

        public static uint Hash(string s) { uint h = 2166136261u; foreach (char ch in s ?? "") { h ^= ch; h = unchecked(h * 16777619u); } return h; }

        /// <summary>Cast entry -> look. Options: outfit, variant, seed, color, color2, hat, hat_color, hair, hair_color,
        /// mustache, beard, glasses, tie ("tie" | "bow" | "none"), tie_color, apron, height, skin, legs, mood.</summary>
        public static ExtraLook Resolve(Dictionary<string, object> d, string id)
        {
            var L = new ExtraLook();
            string outfit = (d.S("outfit", "vest") ?? "vest").Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');
            if (outfit == "railroad" || outfit == "worker" || outfit == "default") outfit = "vest";
            if (outfit == "lab" || outfit == "1940s") outfit = "1940s_lab";
            if (outfit == "fair" || outfit == "1950s") outfit = "1950s_fair";
            if (outfit == "scientist") outfit = "1950s_scientist";
            if (outfit == "mit" || outfit == "1960s") outfit = "1960s_mit";
            if (outfit == "bar" || outfit == "1970s" || outfit == "bartender") { if (outfit == "bartender" && !d.Has("variant")) d = new Dictionary<string, object>(d) { ["variant"] = "bartender" }; outfit = "1970s_bar"; }
            if (outfit == "egyptian") outfit = "egypt";
            if (outfit == "collector") outfit = "collector";
            L.outfit = outfit;
            string seedS = d.S("seed", null) ?? id ?? "x";
            var rnd = new System.Random((int)(Hash(outfit + "|" + seedS) & 0x7fffffff));
            T Pick<T>(T[] a) => a[rnd.Next(a.Length)];
            bool Chance(double p) => rnd.NextDouble() < p;
            string variant = (d.S("variant", "") ?? "").ToLowerInvariant();
            L.height = 1.55f + (float)rnd.NextDouble() * 0.15f;
            L.hairColor = Pick(HairCols);
            L.top = Pick(Jackets); L.top2 = Pick(Shirts); L.pants = Pick(Pants); L.accent = C(230, 190, 70);
            L.neckColor = Pick(Ties); L.hatColor = C(40, 38, 42); L.hatBand = C(20, 20, 22);
            L.hair = Chance(0.7) ? "side" : Chance(0.5) ? "tuft" : "none";
            switch (outfit)
            {
                case "egypt":
                    if (variant == "") variant = Chance(0.5) ? "noble" : "worker";
                    L.style = "kilt"; L.top = C(250, 244, 232); L.top2 = C(248, 244, 226); L.accent = variant == "noble" ? C(60, 90, 170) : C(200, 160, 90);
                    L.hat = variant == "noble" ? "headdress" : "none"; L.hair = variant == "noble" ? "none" : (Chance(0.5) ? "none" : "tuft");
                    L.hairColor = C(40, 30, 26); L.shoeColor = C(150, 110, 60); L.hatColor = C(60, 90, 170); L.hatBand = C(240, 190, 60);
                    break;
                case "1940s_lab":
                    L.style = "labcoat"; L.top = C(246, 246, 242); L.neck = "tie"; L.glasses = Chance(0.7); L.mustache = Chance(0.35);
                    L.skirt = true; L.skirtColor = L.top; L.skirtLen = 0.16f; L.hair = Chance(0.6) ? "side" : "tuft";
                    break;
                case "1950s_fair":
                    if (variant == "") { double r = rnd.NextDouble(); variant = r < 0.45 ? "suit" : r < 0.8 ? "dress" : "kid"; }
                    if (variant == "dress")
                    {
                        L.style = "dress"; L.top = Pick(Dresses); L.accent = C(250, 250, 250); L.hat = "pillbox"; L.hatColor = Color.Lerp(L.top, Color.white, 0.4f);
                        L.hair = "bob"; L.skirt = true; L.skirtColor = L.top; L.skirtLen = 0.2f; L.height = 1.52f + (float)rnd.NextDouble() * 0.1f;
                        L.shoeColor = C(150, 40, 50);
                    }
                    else if (variant == "kid")
                    {
                        L.style = "shirt_stripes"; L.top = Pick(Ties); L.top2 = C(248, 246, 240); L.pants = C(60, 70, 110); L.hat = "flat_cap"; L.hatColor = C(110, 90, 70);
                        L.height = 1.08f + (float)rnd.NextDouble() * 0.12f; L.headK = 0.44f; L.hair = "side";
                    }
                    else { L.style = "suit"; L.neck = "tie"; L.hat = Chance(0.7) ? "fedora" : "bowler"; L.hatColor = Color.Lerp(L.top, C(40, 38, 40), 0.55f); L.pants = Mul(L.top, 0.8f); }
                    break;
                case "1950s_scientist":
                    if (variant == "") variant = Chance(0.5) ? "coat" : "shirt";
                    if (variant == "coat") { L.style = "labcoat"; L.top = C(246, 246, 242); L.skirt = true; L.skirtColor = L.top; L.skirtLen = 0.16f; }
                    else { L.style = "shirt_tie"; L.top = Pick(Shirts); }
                    L.pocketPens = true; L.neck = "tie"; L.glasses = Chance(0.55); L.hair = Chance(0.5) ? "side" : "tuft";
                    break;
                case "1960s_mit":
                    L.style = Chance(0.6) ? "sweater_vest" : "cardigan"; L.top = Pick(new[] { C(150, 40, 40), C(70, 110, 70), C(190, 150, 60), C(80, 90, 140), C(120, 80, 60) });
                    L.neck = "tie"; L.glasses = true; L.hair = Chance(0.5) ? "tuft" : "side"; L.pocketPens = false;
                    break;
                case "1970s_bar":
                    if (variant == "") variant = Chance(0.65) ? "patron" : "bartender";
                    if (variant == "bartender") { L.style = "apron"; L.top2 = C(248, 246, 240); L.accent = C(250, 248, 240); L.neck = "bow"; L.neckColor = C(30, 30, 34); L.mustache = true; L.pants = C(40, 36, 40); }
                    else
                    {
                        L.style = "leather"; L.top = Pick(new[] { C(92, 56, 34), C(50, 40, 36), C(120, 70, 40) }); L.top2 = Pick(new[] { C(230, 140, 40), C(200, 80, 60), C(240, 200, 60), C(90, 160, 170) });
                        L.pants = C(56, 84, 150); L.legsColor = C(48, 72, 132); L.legFlare = 1f; L.sideburns = true; L.mustache = Chance(0.6);
                    }
                    L.hair = "side";
                    break;
                case "comedian":
                    L.style = "suit"; L.top = Pick(new[] { C(36, 44, 80), C(30, 30, 34), C(90, 60, 110) }); L.pants = Mul(L.top, 0.85f); L.neck = "bow"; L.neckColor = C(196, 30, 40);
                    L.hair = "side"; L.hairColor = C(214, 120, 60); L.hat = "none";
                    break;
                case "archaeologist":
                    L.style = "khaki"; L.top = C(196, 170, 120); L.pants = C(150, 126, 88); L.hat = "pith_helmet"; L.hatColor = C(222, 206, 166); L.hatBand = C(120, 90, 60);
                    L.mustache = Chance(0.6); L.beard = !L.mustache && Chance(0.5); L.shoeColor = C(100, 66, 40);
                    break;
                case "collector":
                    L.style = "cardigan"; L.top = Pick(new[] { C(120, 90, 60), C(70, 100, 70), C(140, 60, 60) }); L.glasses = true; L.beard = Chance(0.45); L.hairColor = Chance(0.6) ? C(180, 180, 182) : L.hairColor;
                    break;
                default: // "vest": the reference look (teal vest, striped railroad cap or bowler)
                    L.style = "vest"; L.top = Pick(new[] { C(36, 156, 140), C(214, 170, 40), C(120, 60, 120), C(70, 110, 170), C(170, 60, 50) }); L.top2 = C(246, 244, 236); L.accent = C(40, 40, 44);
                    if (Chance(0.6)) { L.hat = "flat_cap"; L.hatStripes = true; L.hatColor = C(70, 100, 170); } else { L.hat = "bowler"; L.hatColor = C(46, 44, 48); }
                    L.pants = C(60, 52, 48); L.mustache = Chance(0.3);
                    break;
            }
            // ---- cast overrides
            Color Col(string k, Color def) { var s = d.S(k, null); return !string.IsNullOrEmpty(s) && ColorUtility.TryParseHtmlString(s.Trim(), out var c) ? c : def; }
            L.variant = variant;
            L.top = Col("color", L.top); L.top2 = Col("color2", L.top2); L.pants = Col("pants", L.pants);
            if (L.skirt && d.Has("color") && L.style == "dress") L.skirtColor = L.top;
            if (d.Has("hat")) { var h = (d.S("hat", "none") ?? "none").ToLowerInvariant().Replace(' ', '_'); if (h == "cap" || h == "newsboy") h = "flat_cap"; if (h == "tophat") h = "top_hat"; if (h == "pith" || h == "helmet") h = "pith_helmet"; if (h == "nemes") h = "headdress"; L.hat = h; if (h == "flat_cap" && !d.Has("hat_color")) L.hatStripes = L.hatStripes && L.outfit == "vest"; }
            L.hatColor = Col("hat_color", L.hatColor);
            if (d.Has("hair")) L.hair = (d.S("hair", "none") ?? "none").ToLowerInvariant();
            L.hairColor = Col("hair_color", L.hairColor);
            if (d.Has("mustache")) L.mustache = d.B("mustache");
            if (d.Has("beard")) L.beard = d.B("beard");
            if (d.Has("glasses")) L.glasses = d.B("glasses");
            if (d.Has("tie")) { var tv = d.Get("tie"); L.neck = tv is bool tb ? (tb ? "tie" : "none") : (d.S("tie", "none") ?? "none").ToLowerInvariant(); if (L.neck == "bowtie" || L.neck == "bow_tie") L.neck = "bow"; }
            L.neckColor = Col("tie_color", L.neckColor);
            if (d.B("apron", false)) { L.style = "apron"; L.accent = Col("apron_color", C(250, 248, 240)); }
            L.height = Mathf.Clamp(d.F("height", L.height), 0.7f, 2.4f);
            L.skin = Col("skin", L.skin);
            L.legsColor = Col("legs", L.legsColor);
            L.mood = d.S("mood", "neutral");
            return L;
        }

        /// <summary>Emotion tag -> extra mood (line "[angry] ..." sets the face while the line plays).</summary>
        public static Dictionary<string, string> DefaultMoodTags() => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            {"excited","happy"},{"happy","happy"},{"warmly","happy"},{"cheerful","happy"},{"laughs","laugh"},{"laughing","laugh"},{"laugh","laugh"},{"giggles","laugh"},
            {"nervous laugh","worried"},{"awkward laugh","worried"},{"evil laugh","smug"},{"sad","sad"},{"sighs","bored"},{"angry","angry"},{"annoyed","angry"},
            {"furious","angry"},{"shouting","angry"},{"dramatic","surprised"},{"surprised","surprised"},{"amazed","surprised"},{"shocked","surprised"},{"gasps","surprised"},
            {"confident","smug"},{"smug","smug"},{"mischievously","smug"},{"proud","smug"},{"panicked","scared"},{"scared","scared"},{"terrified","scared"},
            {"nervous","worried"},{"worried","worried"},{"bored","bored"},{"deadpan","bored"},{"curious","thinking"},{"thoughtful","thinking"},
        };
    }
}
