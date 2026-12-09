// [history] Shared kit for the egypt / expo / lab / tavern worlds and the history props: a 5x7 bitmap font, a CPU pixel canvas
// (animated screens, neon signs, banners, paper), procedural textures, a few meshes, unlit / 3D-text helpers. Built in code.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PolyApp
{
    /// <summary>Small CPU canvas uploaded to a texture. y = 0 is the BOTTOM row (texture convention).</summary>
    public class PixCanvas
    {
        public readonly int w, h; public readonly Texture2D tex; readonly Color[] px;
        public bool additive = true;
        public PixCanvas(int w, int h, bool point = false)
        {
            this.w = w; this.h = h; px = new Color[w * h];
            tex = new Texture2D(w, h, TextureFormat.RGBA32, false, false) { wrapMode = TextureWrapMode.Clamp, filterMode = point ? FilterMode.Point : FilterMode.Bilinear, name = "PixCanvas" };
        }
        public void Clear(Color c) { for (int i = 0; i < px.Length; i++) px[i] = c; }
        public void Put(int x, int y, Color c, float a)
        {
            if (x < 0 || y < 0 || x >= w || y >= h || a <= 0) return;
            int i = y * w + x;
            if (additive) { var o = px[i]; o.r += c.r * a; o.g += c.g * a; o.b += c.b * a; o.a = Mathf.Max(o.a, a * c.a); px[i] = o; }
            else { var o = px[i]; px[i] = new Color(Mathf.Lerp(o.r, c.r, a), Mathf.Lerp(o.g, c.g, a), Mathf.Lerp(o.b, c.b, a), Mathf.Max(o.a, a * c.a)); }
        }
        public Color Get(int x, int y) => (x < 0 || y < 0 || x >= w || y >= h) ? Color.clear : px[y * w + x];
        public void SetRaw(int x, int y, Color c) { if (x >= 0 && y >= 0 && x < w && y < h) px[y * w + x] = c; }
        public void Rect(float x0, float y0, float x1, float y1, Color c, float a = 1)
        {
            int ax = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(x0, x1))), bx = Mathf.Min(w - 1, Mathf.CeilToInt(Mathf.Max(x0, x1)) - 1);
            int ay = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(y0, y1))), by = Mathf.Min(h - 1, Mathf.CeilToInt(Mathf.Max(y0, y1)) - 1);
            for (int y = ay; y <= by; y++) for (int x = ax; x <= bx; x++) Put(x, y, c, a);
        }
        /// <summary>Soft round dot (radius r px) with a faint glow halo.</summary>
        public void Dot(float cx, float cy, float r, Color c, float a = 1, float glow = 1.8f)
        {
            float R = r * (1 + glow);
            int x0 = Mathf.FloorToInt(cx - R), x1 = Mathf.CeilToInt(cx + R), y0 = Mathf.FloorToInt(cy - R), y1 = Mathf.CeilToInt(cy + R);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float d = Mathf.Sqrt((x + 0.5f - cx) * (x + 0.5f - cx) + (y + 0.5f - cy) * (y + 0.5f - cy));
                    float k = d <= r ? 1 : Mathf.Clamp01(1 - (d - r) / Mathf.Max(0.01f, R - r)) * 0.35f;
                    if (d > r && d <= r + 0.7f) k = Mathf.Max(k, 1 - (d - r) / 0.7f);
                    Put(x, y, c, a * k);
                }
        }
        public void Line(float x0, float y0, float x1, float y1, Color c, float a = 1, float r = 0.6f, float glow = 1f)
        {
            float L = Mathf.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
            int n = Mathf.Max(1, Mathf.CeilToInt(L / Mathf.Max(0.5f, r)));
            float ka = a * Mathf.Min(1f, Mathf.Max(0.5f, r) / 1.2f + 0.35f);
            for (int i = 0; i <= n; i++) { float u = i / (float)n; Dot(Mathf.Lerp(x0, x1, u), Mathf.Lerp(y0, y1, u), r, c, ka, glow); }
        }
        public void Ring(float cx, float cy, float r, Color c, float a = 1, float lw = 0.6f)
        {
            int n = Mathf.Max(12, Mathf.CeilToInt(r * 6.3f / 1.2f));
            for (int i = 0; i < n; i++)
            {
                float a0 = i / (float)n * Mathf.PI * 2, a1 = (i + 1) / (float)n * Mathf.PI * 2;
                Line(cx + Mathf.Cos(a0) * r, cy + Mathf.Sin(a0) * r, cx + Mathf.Cos(a1) * r, cy + Mathf.Sin(a1) * r, c, a, lw, 0.5f);
            }
        }
        public void Disc(float cx, float cy, float r, Color c, float a = 1)
        {
            for (int y = Mathf.FloorToInt(cy - r - 1); y <= cy + r + 1; y++)
                for (int x = Mathf.FloorToInt(cx - r - 1); x <= cx + r + 1; x++)
                {
                    float d = Mathf.Sqrt((x + 0.5f - cx) * (x + 0.5f - cx) + (y + 0.5f - cy) * (y + 0.5f - cy));
                    Put(x, y, c, a * Mathf.Clamp01(r - d + 0.5f));
                }
        }
        /// <summary>Text (5x7 font, upper case) with its bottom-left at (x, y); s = pixel size of one font dot.</summary>
        public void Text(float x, float y, string str, int s, Color c, float a = 1)
        {
            if (string.IsNullOrEmpty(str)) return;
            float cx = x;
            foreach (char ch0 in str)
            {
                var g = HistKit.Glyph(ch0);
                for (int row = 0; row < 7; row++)
                    for (int col = 0; col < 5; col++)
                        if ((g[row] >> (4 - col) & 1) != 0)
                            for (int yy = 0; yy < s; yy++) for (int xx = 0; xx < s; xx++)
                                    Put(Mathf.RoundToInt(cx) + col * s + xx, Mathf.RoundToInt(y) + (6 - row) * s + yy, c, a);
                cx += 6 * s;
            }
        }
        public static float TextWidth(string s, int scale) => string.IsNullOrEmpty(s) ? 0 : (s.Length * 6 - 1) * scale;
        public void TextCentered(float cx, float y, string str, int s, Color c, float a = 1) => Text(cx - TextWidth(str, s) * 0.5f, y, str, s, c, a);
        /// <summary>Everything outside a centred circle becomes 'outside' (round CRTs).</summary>
        public void CircleMask(float r, Color outside)
        {
            float cx = w * 0.5f, cy = h * 0.5f;
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                {
                    float d = Mathf.Sqrt((x + 0.5f - cx) * (x + 0.5f - cx) + (y + 0.5f - cy) * (y + 0.5f - cy));
                    if (d > r) px[y * w + x] = outside;
                    else if (d > r - 2) { float k = (r - d) / 2f; px[y * w + x] = Color.Lerp(outside, px[y * w + x], k); }
                }
        }
        public void Scanlines(float k) { for (int y = 0; y < h; y += 2) for (int x = 0; x < w; x++) { var o = px[y * w + x]; px[y * w + x] = new Color(o.r * (1 - k), o.g * (1 - k), o.b * (1 - k), o.a); } }
        public void Apply()
        {
            var c32 = new Color32[px.Length];
            for (int i = 0; i < px.Length; i++) { var c = px[i]; c32[i] = new Color32((byte)(Mathf.Clamp01(c.r) * 255), (byte)(Mathf.Clamp01(c.g) * 255), (byte)(Mathf.Clamp01(c.b) * 255), (byte)(Mathf.Clamp01(c.a) * 255)); }
            tex.SetPixels32(c32); tex.Apply(false);
        }
    }

    public static class HistKit
    {
        // ---------------------------------------------------------------- 5x7 font
        static Dictionary<char, byte[]> font;
        static readonly byte[] blank = new byte[7];
        public static byte[] Glyph(char c)
        {
            if (font == null) BuildFont();
            c = char.ToUpperInvariant(c);
            return font.TryGetValue(c, out var g) ? g : blank;
        }
        static void BuildFont()
        {
            font = new Dictionary<char, byte[]>();
            void G(char c, params int[] r) { var b = new byte[7]; for (int i = 0; i < 7; i++) b[i] = (byte)r[i]; font[c] = b; }
            G('A', 0x0E, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11); G('B', 0x1E, 0x11, 0x11, 0x1E, 0x11, 0x11, 0x1E); G('C', 0x0E, 0x11, 0x10, 0x10, 0x10, 0x11, 0x0E);
            G('D', 0x1C, 0x12, 0x11, 0x11, 0x11, 0x12, 0x1C); G('E', 0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x1F); G('F', 0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x10);
            G('G', 0x0E, 0x11, 0x10, 0x17, 0x11, 0x11, 0x0F); G('H', 0x11, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11); G('I', 0x0E, 0x04, 0x04, 0x04, 0x04, 0x04, 0x0E);
            G('J', 0x07, 0x02, 0x02, 0x02, 0x02, 0x12, 0x0C); G('K', 0x11, 0x12, 0x14, 0x18, 0x14, 0x12, 0x11); G('L', 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x1F);
            G('M', 0x11, 0x1B, 0x15, 0x15, 0x11, 0x11, 0x11); G('N', 0x11, 0x11, 0x19, 0x15, 0x13, 0x11, 0x11); G('O', 0x0E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E);
            G('P', 0x1E, 0x11, 0x11, 0x1E, 0x10, 0x10, 0x10); G('Q', 0x0E, 0x11, 0x11, 0x11, 0x15, 0x12, 0x0D); G('R', 0x1E, 0x11, 0x11, 0x1E, 0x14, 0x12, 0x11);
            G('S', 0x0F, 0x10, 0x10, 0x0E, 0x01, 0x01, 0x1E); G('T', 0x1F, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04); G('U', 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E);
            G('V', 0x11, 0x11, 0x11, 0x11, 0x11, 0x0A, 0x04); G('W', 0x11, 0x11, 0x11, 0x15, 0x15, 0x15, 0x0A); G('X', 0x11, 0x11, 0x0A, 0x04, 0x0A, 0x11, 0x11);
            G('Y', 0x11, 0x11, 0x0A, 0x04, 0x04, 0x04, 0x04); G('Z', 0x1F, 0x01, 0x02, 0x04, 0x08, 0x10, 0x1F);
            G('0', 0x0E, 0x11, 0x13, 0x15, 0x19, 0x11, 0x0E); G('1', 0x04, 0x0C, 0x04, 0x04, 0x04, 0x04, 0x0E); G('2', 0x0E, 0x11, 0x01, 0x02, 0x04, 0x08, 0x1F);
            G('3', 0x1F, 0x02, 0x04, 0x02, 0x01, 0x11, 0x0E); G('4', 0x02, 0x06, 0x0A, 0x12, 0x1F, 0x02, 0x02); G('5', 0x1F, 0x10, 0x1E, 0x01, 0x01, 0x11, 0x0E);
            G('6', 0x06, 0x08, 0x10, 0x1E, 0x11, 0x11, 0x0E); G('7', 0x1F, 0x01, 0x02, 0x04, 0x08, 0x08, 0x08); G('8', 0x0E, 0x11, 0x11, 0x0E, 0x11, 0x11, 0x0E);
            G('9', 0x0E, 0x11, 0x11, 0x0F, 0x01, 0x02, 0x0C);
            G('.', 0, 0, 0, 0, 0, 0x0C, 0x0C); G(',', 0, 0, 0, 0, 0x0C, 0x04, 0x08); G('!', 0x04, 0x04, 0x04, 0x04, 0x04, 0, 0x04); G('?', 0x0E, 0x11, 0x01, 0x02, 0x04, 0, 0x04);
            G('-', 0, 0, 0, 0x1F, 0, 0, 0); G(':', 0, 0x0C, 0x0C, 0, 0x0C, 0x0C, 0); G('\'', 0x04, 0x04, 0x08, 0, 0, 0, 0); G('/', 0x01, 0x01, 0x02, 0x04, 0x08, 0x10, 0x10);
            G('&', 0x0C, 0x12, 0x14, 0x08, 0x15, 0x12, 0x0D); G('#', 0x0A, 0x0A, 0x1F, 0x0A, 0x1F, 0x0A, 0x0A); G('>', 0x08, 0x04, 0x02, 0x01, 0x02, 0x04, 0x08);
            G('<', 0x02, 0x04, 0x08, 0x10, 0x08, 0x04, 0x02); G('_', 0, 0, 0, 0, 0, 0, 0x1F); G('"', 0x0A, 0x0A, 0, 0, 0, 0, 0); G('(', 0x02, 0x04, 0x08, 0x08, 0x08, 0x04, 0x02);
            G(')', 0x08, 0x04, 0x02, 0x02, 0x02, 0x04, 0x08); G('+', 0, 0x04, 0x04, 0x1F, 0x04, 0x04, 0); G('=', 0, 0, 0x1F, 0, 0x1F, 0, 0); G('*', 0, 0x15, 0x0E, 0x1F, 0x0E, 0x15, 0);
            G('$', 0x04, 0x0F, 0x14, 0x0E, 0x05, 0x1E, 0x04); G('%', 0x18, 0x19, 0x02, 0x04, 0x08, 0x13, 0x03);
        }

        public static float Hash(float x) { float s = Mathf.Sin(x * 127.1f + 311.7f) * 43758.5453f; return s - Mathf.Floor(s); }
        public static float Hash(int a, int b) => Hash(a * 17.13f + b * 3.71f);

        // ---------------------------------------------------------------- materials
        public static Material Unlit(Color c, Texture tex = null)
        {
            var m = new Material(WorldKit.Find("Universal Render Pipeline/Unlit"));
            m.SetColor("_BaseColor", c);
            if (tex != null) m.SetTexture("_BaseMap", tex);
            return m;
        }
        public static Material Lit(Color c, float smooth = 0.3f, float metal = 0, Texture tex = null, Color? emission = null, Texture emissionMap = null, bool twoSided = false)
        {
            var m = WorldKit.Lit(c, smooth, metal, tex, emission);
            if (emissionMap != null) { m.EnableKeyword("_EMISSION"); m.SetTexture("_EmissionMap", emissionMap); if (!emission.HasValue) m.SetColor("_EmissionColor", Color.white); }
            if (twoSided) { m.SetFloat("_Cull", 0); m.doubleSidedGI = true; }
            return m;
        }
        public static Color Srgb(float r, float g, float b) => new Color(r / 255f, g / 255f, b / 255f);

        // ---------------------------------------------------------------- textures (cached)
        static readonly Dictionary<string, Texture2D> cache = new Dictionary<string, Texture2D>();
        static Texture2D Make(string key, int W, int H, System.Func<int, int, Color> f, bool repeat = true)
        {
            if (cache.TryGetValue(key, out var t) && t != null) return t;
            t = new Texture2D(W, H, TextureFormat.RGBA32, true, false) { name = key, wrapMode = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp, anisoLevel = 4 };
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) px[y * W + x] = f(x, y);
            t.SetPixels32(px); t.Apply(true, true);
            cache[key] = t; return t;
        }
        /// <summary>Square tiles (n x n per texture) with grout lines; 'odd' tiles get colour b (checker) when checker = true.</summary>
        public static Texture2D Tiles(string key, Color a, Color b, Color grout, int n, bool checker, float noise = 0.04f)
        {
            return Make("tiles|" + key, 256, 256, (x, y) =>
            {
                int cell = 256 / n; int cx = x / cell, cy = y / cell; int lx = x % cell, ly = y % cell;
                if (lx < 2 || ly < 2) return grout;
                Color c = checker && ((cx + cy) & 1) == 1 ? b : a;
                if (!checker && Hash(cx, cy + 50) > 0.86f) c = b;
                float k = (Mathf.PerlinNoise(x * 0.05f, y * 0.05f) - 0.5f) * noise + (Hash(x * 7 + y * 13) - 0.5f) * noise * 0.5f + (Hash(cx, cy) - 0.5f) * noise;
                return new Color(c.r + k, c.g + k, c.b + k, 1);
            });
        }
        /// <summary>Vertical wood planks (u across planks) with grain.</summary>
        public static Texture2D Wood(string key, Color baseC, Color dark, int planks = 4, bool horizontal = false)
        {
            return Make("wood|" + key, 256, 256, (x, y) =>
            {
                int u = horizontal ? y : x, v = horizontal ? x : y;
                int pw = 256 / planks; int pi = u / pw; int lu = u % pw;
                if (lu < 2) return dark * 0.6f;
                float off = Hash(pi, 9) * 100;
                float grain = Mathf.PerlinNoise(lu * 0.08f + pi * 13, (v + off) * 0.012f) * 0.6f + Mathf.Sin((lu + Mathf.PerlinNoise(v * 0.02f, pi) * 20) * 0.6f) * 0.15f;
                float tone = 0.85f + Hash(pi, 3) * 0.3f;
                var c = Color.Lerp(baseC, dark, Mathf.Clamp01(grain)) * tone; c.a = 1; return c;
            });
        }
        public static Texture2D Noise(string key, Color a, Color b, float scale = 0.04f)
        {
            return Make("noise|" + key, 256, 256, (x, y) =>
            {
                float n = Mathf.PerlinNoise(x * scale + 3, y * scale) * 0.6f + Mathf.PerlinNoise(x * scale * 4, y * scale * 4 + 7) * 0.3f + Hash(x * 3 + y * 1031) * 0.1f;
                // tileable-ish blend across the edges
                var c = Color.Lerp(a, b, Mathf.Clamp01(n)); c.a = 1; return c;
            });
        }

        // ---------------------------------------------------------------- meshes
        static readonly Dictionary<string, Mesh> meshes = new Dictionary<string, Mesh>();
        public static Mesh Cached(string key, System.Func<Mesh> f) { if (meshes.TryGetValue(key, out var m) && m != null) return m; m = f(); m.name = key; meshes[key] = m; return m; }

        /// <summary>Flat-shaded mesh from triangles (each triangle its own vertices).</summary>
        public static Mesh Faceted(List<Vector3> tris, string name)
        {
            var v = tris.ToArray(); var idx = new int[v.Length]; var uv = new Vector2[v.Length];
            for (int i = 0; i < v.Length; i++) { idx[i] = i; uv[i] = new Vector2(v[i].x + v[i].z, v[i].y); }
            var m = new Mesh { name = name }; m.vertices = v; m.uv = uv; m.triangles = idx; m.RecalculateNormals(); m.RecalculateBounds(); m.RecalculateTangents();
            return m;
        }
        /// <summary>Square pyramid, base side 1 on y = 0, apex at y = 1.</summary>
        public static Mesh Pyramid() => Cached("hk_pyramid", () =>
        {
            var a = new Vector3(-0.5f, 0, -0.5f); var b = new Vector3(0.5f, 0, -0.5f); var c = new Vector3(0.5f, 0, 0.5f); var d = new Vector3(-0.5f, 0, 0.5f); var t = Vector3.up;
            return Faceted(new List<Vector3> { a, t, b, b, t, c, c, t, d, d, t, a }, "pyramid");
        });
        /// <summary>Regular tetrahedron standing on a face, edge ~1.</summary>
        public static Mesh Tetra() => Cached("hk_tetra", () =>
        {
            float r = 0.577f, hgt = 0.816f;
            var p0 = new Vector3(r, 0, 0); var p1 = new Vector3(-r * 0.5f, 0, r * 0.866f); var p2 = new Vector3(-r * 0.5f, 0, -r * 0.866f); var p3 = new Vector3(0, hgt, 0);
            return Faceted(new List<Vector3> { p0, p2, p1, p0, p3, p2, p2, p3, p1, p1, p3, p0 }, "tetra");
        });
        /// <summary>Flat disc in XY facing +Z, radius 1 (uv = planar 0..1).</summary>
        public static Mesh Disc(int seg = 48) => Cached("hk_disc" + seg, () =>
        {
            var v = new List<Vector3> { Vector3.zero }; var uv = new List<Vector2> { new Vector2(0.5f, 0.5f) }; var t = new List<int>();
            for (int i = 0; i <= seg; i++) { float a = i / (float)seg * Mathf.PI * 2; v.Add(new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0)); uv.Add(new Vector2(0.5f - Mathf.Cos(a) * 0.5f, 0.5f + Mathf.Sin(a) * 0.5f)); }
            for (int i = 1; i <= seg; i++) { t.Add(0); t.Add(i + 1); t.Add(i); t.Add(0); t.Add(i); t.Add(i + 1); } // both windings (seen from either side)
            var m = new Mesh(); m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(t, 0);
            var n = new Vector3[v.Count]; for (int i = 0; i < n.Length; i++) n[i] = Vector3.forward; m.normals = n; m.RecalculateBounds();
            return m;
        });
        /// <summary>Quad in XY facing +Z with a UV sub-rectangle (unmirrored seen from +Z).</summary>
        public static Mesh QuadUV(float w, float h, Rect uv)
        {
            var m = new Mesh { name = "quaduv" };
            m.vertices = new[] { new Vector3(-w / 2, -h / 2, 0), new Vector3(-w / 2, h / 2, 0), new Vector3(w / 2, -h / 2, 0), new Vector3(w / 2, h / 2, 0) };
            m.uv = new[] { new Vector2(uv.xMax, uv.yMin), new Vector2(uv.xMax, uv.yMax), new Vector2(uv.xMin, uv.yMin), new Vector2(uv.xMin, uv.yMax) };
            m.normals = new[] { Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward };
            m.triangles = new[] { 0, 2, 1, 1, 2, 3 };
            m.RecalculateBounds();
            return m;
        }
        /// <summary>A unit-height upright cylinder (radius 1) cached by segment count.</summary>
        public static Mesh Cyl(int seg = 20) => Cached("hk_cyl" + seg, () => MeshKit.Cylinder(1f, 1f, seg));
        public static Mesh Cube() => Cached("hk_cube", () => MeshKit.Box(Vector3.one));
        public static Mesh Ball(int q = 16) => Cached("hk_ball" + q, () => MeshKit.Sphere(1f, q, Mathf.Max(6, q * 2 / 3)));

        // ---------------------------------------------------------------- 3D text
        static Font legacy;
        public static Font LegacyFont => legacy != null ? legacy : (legacy = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"));
        /// <summary>TextMesh readable from +Z (the side a prop faces). height = cap height in metres (approx).</summary>
        public static TextMesh Text3D(Transform parent, string text, Vector3 localPos, float height, Color c, TextAnchor anchor = TextAnchor.MiddleCenter, TextAlignment align = TextAlignment.Center)
        {
            var go = new GameObject("Text"); go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos; go.transform.localRotation = Quaternion.Euler(0, 180, 0);
            var tm = go.AddComponent<TextMesh>();
            tm.font = LegacyFont; tm.text = text; tm.fontSize = 64; tm.characterSize = height * 0.22f; tm.anchor = anchor; tm.alignment = align; tm.color = c; tm.richText = true;
            go.GetComponent<MeshRenderer>().sharedMaterial = LegacyFont.material;
            return tm;
        }
    }
}
