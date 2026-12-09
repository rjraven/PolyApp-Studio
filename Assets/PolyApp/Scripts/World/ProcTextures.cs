// ProcTextures: deterministic procedural textures for the dorm (generated once, cached, mipmapped, aniso 4).
// Core helpers + floor / wall / wood / fabric live here; rug, books, posters, screen, keyboard and sky are in ProcTexturesArt.cs.
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public static partial class ProcTextures
    {
        /// <summary>0 = 256 px textures, 1/2 = 512 px. Set before the first request.</summary>
        public static int Quality = 1;
        public static int Size { get { return Quality <= 0 ? 256 : 512; } }

        static readonly Dictionary<string, Texture2D> cache = new Dictionary<string, Texture2D>();

        static bool TryGet(string key, out Texture2D t)
        {
            if (cache.TryGetValue(key, out t) && t != null) return true;
            t = null;
            return false;
        }

        // ------------------------------------------------------------ noise helpers (deterministic, tileable)
        static uint HashU(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return h;
            }
        }

        public static float Rnd(int x, int y, int seed)
        {
            return (HashU(x, y, seed) & 0xFFFFFFu) / 16777216f;
        }

        static int Mod(int a, int m)
        {
            int r = a % m;
            return r < 0 ? r + m : r;
        }

        /// <summary>Value noise on a lattice that wraps with periods px, py (so textures tile).</summary>
        static float VN(float x, float y, int px, int py, int seed)
        {
            int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
            float fx = x - x0, fy = y - y0;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);
            int xa = Mod(x0, px), xb = Mod(x0 + 1, px), ya = Mod(y0, py), yb = Mod(y0 + 1, py);
            float a = Rnd(xa, ya, seed), b = Rnd(xb, ya, seed), c = Rnd(xa, yb, seed), d = Rnd(xb, yb, seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        /// <summary>Tileable fractal noise, u,v in 0..1 over the tile, base lattice px x py, returns 0..1.</summary>
        static float FBM(float u, float v, int px, int py, int oct, int seed)
        {
            float sum = 0f, amp = 0.5f, tot = 0f;
            int fx = px, fy = py;
            for (int o = 0; o < oct; o++)
            {
                sum += amp * VN(u * fx, v * fy, fx, fy, seed + o * 31);
                tot += amp;
                amp *= 0.5f;
                fx *= 2; fy *= 2;
            }
            return sum / tot;
        }

        static Color32 C(float r, float g, float b)
        {
            return new Color32((byte)Mathf.Clamp(Mathf.RoundToInt(r * 255f), 0, 255),
                               (byte)Mathf.Clamp(Mathf.RoundToInt(g * 255f), 0, 255),
                               (byte)Mathf.Clamp(Mathf.RoundToInt(b * 255f), 0, 255), 255);
        }

        static Texture2D MakeTex(string name, int w, int h, Color32[] px, bool linear, TextureWrapMode wrap)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, true, linear);
            t.name = name;
            t.wrapMode = wrap;
            t.filterMode = FilterMode.Trilinear;
            t.anisoLevel = 4;
            t.SetPixels32(px);
            t.Apply(true, true);
            return t;
        }

        /// <summary>Sobel filter height (0..1) to a tangent-space normal map (RGBA32, linear, alpha 255). Wraps at the borders.</summary>
        static Texture2D NormalFromHeight(string name, float[] hgt, int w, int h, float strength, bool wrapEdges = true)
        {
            var o = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int xl = wrapEdges ? Mod(x - 1, w) : Mathf.Max(0, x - 1);
                    int xr = wrapEdges ? Mod(x + 1, w) : Mathf.Min(w - 1, x + 1);
                    int yd = wrapEdges ? Mod(y - 1, h) : Mathf.Max(0, y - 1);
                    int yu = wrapEdges ? Mod(y + 1, h) : Mathf.Min(h - 1, y + 1);
                    float tl = hgt[yu * w + xl], t = hgt[yu * w + x], tr = hgt[yu * w + xr];
                    float l = hgt[y * w + xl], r = hgt[y * w + xr];
                    float bl = hgt[yd * w + xl], b = hgt[yd * w + x], br = hgt[yd * w + xr];
                    float dx = ((tr + 2f * r + br) - (tl + 2f * l + bl)) * 0.125f;
                    float dy = ((tl + 2f * t + tr) - (bl + 2f * b + br)) * 0.125f;
                    Vector3 n = new Vector3(-dx * strength, -dy * strength, 1f).normalized;
                    o[y * w + x] = new Color32((byte)Mathf.RoundToInt((n.x * 0.5f + 0.5f) * 255f),
                                               (byte)Mathf.RoundToInt((n.y * 0.5f + 0.5f) * 255f),
                                               (byte)Mathf.RoundToInt((n.z * 0.5f + 0.5f) * 255f), 255);
                }
            }
            return MakeTex(name, w, h, o, true, wrapEdges ? TextureWrapMode.Repeat : TextureWrapMode.Clamp);
        }

        // ------------------------------------------------------------ wood floor planks (tile = 1.6 m)
        public const float FloorTileMetres = 1.6f;

        public static void Floor(out Texture2D albedo, out Texture2D normal)
        {
            int S = Size;
            string key = "floor" + S;
            if (TryGet(key + "a", out albedo) && TryGet(key + "n", out normal)) return;

            var col = new Color32[S * S];
            var hgt = new float[S * S];
            int rows = 8, rowPx = S / rows, boardLen = S / 2;
            int grainY = S / 3;
            for (int y = 0; y < S; y++)
            {
                int row = y / rowPx;
                int py = y - row * rowPx;
                int off = Mathf.FloorToInt(Rnd(row, 7, 11) * boardLen);
                float gy = y / (float)S;
                for (int x = 0; x < S; x++)
                {
                    int xs = (x + off) % S;
                    int bi = xs / boardLen;
                    int bx = xs - bi * boardLen;
                    int id = row * 2 + bi;
                    float tint = Rnd(id, 3, 21);
                    float gx = x / (float)S;
                    float grain = VN(gx * 4f + id * 3, gy * grainY, 4, grainY, 5);
                    float fine = VN(gx * 8f + id * 5, gy * (S / 2), 8, S / 2, 9);
                    float blotch = FBM(gx, gy, 3, 3, 2, 31);
                    float lum = (0.86f + 0.28f * tint) * (0.85f + 0.30f * (0.6f * grain + 0.4f * fine)) * (0.92f + 0.16f * blotch);
                    float dist = Mathf.Min(bx, py);
                    float ao = Mathf.Lerp(0.30f, 1f, Mathf.Clamp01((dist - 1f) / 3f));
                    float rr = 0.60f * (1f + 0.08f * (tint - 0.5f));
                    float gg = 0.43f;
                    float bb = 0.27f * (1f - 0.12f * (tint - 0.5f));
                    col[y * S + x] = C(rr * lum * ao, gg * lum * ao, bb * lum * ao);
                    float groove = 1f - Mathf.Clamp01(dist / 2f);
                    hgt[y * S + x] = 0.55f + 0.15f * grain + 0.05f * fine - 0.7f * groove;
                }
            }
            albedo = MakeTex(key + "a", S, S, col, false, TextureWrapMode.Repeat);
            normal = NormalFromHeight(key + "n", hgt, S, S, 2.5f);
            cache[key + "a"] = albedo; cache[key + "n"] = normal;
        }

        // ------------------------------------------------------------ painted wall (tile = 1 m)
        public const float WallTileMetres = 1.0f;

        public static void Wall(out Texture2D albedo, out Texture2D normal)
        {
            int S = Size;
            string key = "wall" + S;
            if (TryGet(key + "a", out albedo) && TryGet(key + "n", out normal)) return;
            var col = new Color32[S * S];
            var hgt = new float[S * S];
            for (int y = 0; y < S; y++)
            {
                float v = y / (float)S;
                for (int x = 0; x < S; x++)
                {
                    float u = x / (float)S;
                    float broad = FBM(u, v, 4, 4, 3, 101);
                    float peel = FBM(u, v, 48, 48, 2, 202);
                    float lum = 0.94f + 0.05f * (broad - 0.5f) + 0.025f * (peel - 0.5f);
                    col[y * S + x] = C(lum, lum * 0.995f, lum * 0.985f);
                    hgt[y * S + x] = 0.6f * peel + 0.4f * broad;
                }
            }
            albedo = MakeTex(key + "a", S, S, col, false, TextureWrapMode.Repeat);
            normal = NormalFromHeight(key + "n", hgt, S, S, 1.6f);
            cache[key + "a"] = albedo; cache[key + "n"] = normal;
        }

        // ------------------------------------------------------------ furniture wood (tile = 0.8 m, grain runs along U)
        public const float WoodTileMetres = 0.8f;

        public static void Wood(out Texture2D albedo, out Texture2D normal)
        {
            int S = Size;
            string key = "wood" + S;
            if (TryGet(key + "a", out albedo) && TryGet(key + "n", out normal)) return;
            var col = new Color32[S * S];
            var hgt = new float[S * S];
            for (int y = 0; y < S; y++)
            {
                float v = y / (float)S;
                for (int x = 0; x < S; x++)
                {
                    float u = x / (float)S;
                    float warp = FBM(u, v, 2, 3, 3, 303);
                    float ring = Mathf.Sin((v * 14f + warp * 5f) * Mathf.PI * 2f) * 0.5f + 0.5f;
                    float fibre = VN(u * 6f, v * (S / 2), 6, S / 2, 404);
                    float lum = 0.80f + 0.12f * ring + 0.10f * (fibre - 0.5f) + 0.06f * (warp - 0.5f);
                    col[y * S + x] = C(lum, lum * 0.97f, lum * 0.93f);
                    hgt[y * S + x] = 0.5f + 0.25f * fibre + 0.15f * ring;
                }
            }
            albedo = MakeTex(key + "a", S, S, col, false, TextureWrapMode.Repeat);
            normal = NormalFromHeight(key + "n", hgt, S, S, 1.4f);
            cache[key + "a"] = albedo; cache[key + "n"] = normal;
        }

        // ------------------------------------------------------------ fabric weave (tile = 0.25 m, 64 threads)
        public const float FabricTileMetres = 0.25f;

        public static void Fabric(out Texture2D albedo, out Texture2D normal)
        {
            int S = Size;
            string key = "fabric" + S;
            if (TryGet(key + "a", out albedo) && TryGet(key + "n", out normal)) return;
            var col = new Color32[S * S];
            var hgt = new float[S * S];
            int threads = 64;
            float cell = S / (float)threads;
            for (int y = 0; y < S; y++)
            {
                int ci = Mathf.FloorToInt(y / cell);
                float fy = y / cell - ci;
                float v = y / (float)S;
                for (int x = 0; x < S; x++)
                {
                    int cj = Mathf.FloorToInt(x / cell);
                    float fx = x / cell - cj;
                    float u = x / (float)S;
                    bool warpOver = ((ci + cj) & 1) == 0;
                    float prof = warpOver ? Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Clamp01(fx)), 0.7f) : Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Clamp01(fy)), 0.7f);
                    float nz = VN(u * 128f, v * 128f, 128, 128, 77);
                    float thread = Rnd(warpOver ? cj : ci, warpOver ? 1 : 2, 55); // per-thread brightness
                    float lum = 0.86f + 0.10f * (prof - 0.5f) + 0.06f * (nz - 0.5f) + 0.05f * (thread - 0.5f);
                    col[y * S + x] = C(lum, lum, lum);
                    hgt[y * S + x] = 0.5f * prof + 0.12f * nz + (warpOver ? 0.1f : 0f);
                }
            }
            albedo = MakeTex(key + "a", S, S, col, false, TextureWrapMode.Repeat);
            normal = NormalFromHeight(key + "n", hgt, S, S, 2.2f);
            cache[key + "a"] = albedo; cache[key + "n"] = normal;
        }
    }
}
