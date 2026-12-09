// [sandbox] Every texture of the sandbox is made here, in code (nothing downloaded): tileable PBR sets (albedo with
// smoothness in A + a normal texture with height in B and cavity AO in A) and cut-out cards (grass, leaves, fir needles).
// A set is generated once (worker threads), kept in Library/PolySandboxCache and reused. Raise Version after changing a look.
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using static PolyApp.SbNoise;

namespace PolyApp
{
    public struct SbPx
    {
        public float h, r, g, b, s, a;
        public void Col(Vector3 c) { r = c.x; g = c.y; b = c.z; }
    }
    public delegate void SbShader(float u, float v, ref SbPx p);
    public class SbTexSet { public Texture2D albedo, normal; public bool card; public float tile = 2f; }

    public static class SbTex
    {
        public const int Version = 8;
        static readonly Dictionary<string, SbTexSet> cache = new Dictionary<string, SbTexSet>();

        class Def { public System.Func<int, SbShader> make; public int size = 1024; public float bump = 1f, tile = 2f; public System.Action<Canvas, int> paint; }
        static Dictionary<string, Def> defs;
        static void Init()
        {
            if (defs != null) return;
            defs = new Dictionary<string, Def>
            {
                { "plaster", new Def { make = s => (float u, float v, ref SbPx p) => Plaster(u, v, ref p, s), bump = .55f, tile = 2.6f } },
                { "timber", new Def { make = s => (float u, float v, ref SbPx p) => Wood(u, v, ref p, s, 0), bump = .9f, tile = 1.2f } },
                { "wood", new Def { make = s => (float u, float v, ref SbPx p) => Wood(u, v, ref p, s, 1), bump = .7f, tile = 1.2f } },
                { "planks", new Def { make = s => (float u, float v, ref SbPx p) => Planks(u, v, ref p, s), bump = .9f, tile = 1.6f } },
                { "stone", new Def { make = s => (float u, float v, ref SbPx p) => Stone(u, v, ref p, s, 5, 9, 0), bump = 1.15f, tile = 2.2f } },
                { "cobble", new Def { make = s => (float u, float v, ref SbPx p) => Stone(u, v, ref p, s, 9, 9, 1), bump = 1.1f, tile = 2.4f } },
                { "thatch", new Def { make = s => (float u, float v, ref SbPx p) => Thatch(u, v, ref p, s), bump = 1.0f, tile = 2.2f } },
                { "shingles", new Def { make = s => (float u, float v, ref SbPx p) => Shingles(u, v, ref p, s), bump = 1.0f, tile = 2.0f } },
                { "dirt", new Def { make = s => (float u, float v, ref SbPx p) => Dirt(u, v, ref p, s), bump = .8f, tile = 3.2f } },
                { "grass", new Def { make = s => (float u, float v, ref SbPx p) => GrassGround(u, v, ref p, s), bump = .7f, tile = 3.0f } },
                { "sand", new Def { make = s => (float u, float v, ref SbPx p) => Sand(u, v, ref p, s), bump = .55f, tile = 3.0f } },
                { "snow", new Def { make = s => (float u, float v, ref SbPx p) => Snow(u, v, ref p, s), bump = .5f, tile = 5.0f } },
                { "rock", new Def { make = s => (float u, float v, ref SbPx p) => Rock(u, v, ref p, s), bump = 1.2f, tile = 4.0f } },
                { "bark", new Def { make = s => (float u, float v, ref SbPx p) => Bark(u, v, ref p, s), bump = 1.3f, tile = 1.0f } },
                { "iron", new Def { make = s => (float u, float v, ref SbPx p) => Iron(u, v, ref p, s), size = 512, bump = .5f, tile = .6f } },
                { "cloth", new Def { make = s => (float u, float v, ref SbPx p) => Cloth(u, v, ref p, s), size = 512, bump = .5f, tile = .8f } },
                { "rope", new Def { make = s => (float u, float v, ref SbPx p) => Rope(u, v, ref p, s), size = 256, bump = 1f, tile = .12f } },
                { "glass", new Def { make = s => (float u, float v, ref SbPx p) => Glass(u, v, ref p, s), size = 256, bump = .25f, tile = .6f } },
                { "brick", new Def { make = s => (float u, float v, ref SbPx p) => Brick(u, v, ref p, s), bump = 1.0f, tile = 1.0f } },
                { "roof_tile", new Def { make = s => (float u, float v, ref SbPx p) => RoofTile(u, v, ref p, s), bump = 1.3f, tile = 1.1f } },
                { "paving", new Def { make = s => (float u, float v, ref SbPx p) => Paving(u, v, ref p, s), bump = .9f, tile = 2.4f } },
                { "lacquer", new Def { make = s => (float u, float v, ref SbPx p) => Lacquer(u, v, ref p, s), size = 512, bump = .35f, tile = 1.2f } },
                { "paper", new Def { make = s => (float u, float v, ref SbPx p) => Paper(u, v, ref p, s), size = 512, bump = .3f, tile = .8f } },
                { "gold", new Def { make = s => (float u, float v, ref SbPx p) => Gold(u, v, ref p, s), size = 256, bump = .4f, tile = .5f } },
                { "grass_cards", new Def { paint = PaintGrass, size = 1024 } },
                { "leaf_cards", new Def { paint = PaintLeaves, size = 512 } },
                { "fir_cards", new Def { paint = PaintFir, size = 512 } },
            };
        }
        public static IEnumerable<string> Kinds { get { Init(); return defs.Keys; } }
        public static bool Has(string kind) { Init(); return kind != null && defs.ContainsKey(kind); }

        static string CacheDir
        {
            get { var p = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Library", "PolySandboxCache")); Directory.CreateDirectory(p); return p; }
        }

        public static SbTexSet Get(string kind, int seed = 0)
        {
            Init();
            if (!defs.TryGetValue(kind, out var d)) { kind = "plaster"; d = defs[kind]; }
            string key = kind + "_" + seed + "_" + d.size + "_v" + Version;
            if (cache.TryGetValue(key, out var set) && set.albedo != null) return set;
            float t0 = Time.realtimeSinceStartup;
            int N = d.size; byte[] alb = null, nrm = null; bool card = d.paint != null;
            string fa = Path.Combine(CacheDir, key + ".a.bin"), fn = Path.Combine(CacheDir, key + ".n.bin");
            bool fromDisk = false;
            try
            {
                if (File.Exists(fa) && (card || File.Exists(fn)))
                {
                    alb = File.ReadAllBytes(fa); if (!card) nrm = File.ReadAllBytes(fn);
                    fromDisk = alb.Length == N * N * 4 && (card || nrm.Length == N * N * 4);
                }
            }
            catch { fromDisk = false; }
            if (!fromDisk)
            {
                if (card) { var c = new Canvas(N); d.paint(c, seed); alb = c.Bytes(); }
                else Generate(N, d.make(seed * 7919 + 13), d.bump, out alb, out nrm);
                try { File.WriteAllBytes(fa, alb); if (nrm != null) File.WriteAllBytes(fn, nrm); } catch { }
            }
            set = new SbTexSet { card = card, tile = d.tile };
            set.albedo = Tex("Sb_" + kind, N, alb, false, !card, card);
            if (nrm != null) set.normal = Tex("Sb_" + kind + "_n", N, nrm, true, false, false);
            cache[key] = set;
            if (!fromDisk) Debug.Log($"[PolyApp] [sandbox] texture {kind} made in {Time.realtimeSinceStartup - t0:0.00} s");
            return set;
        }

        static Texture2D Tex(string name, int N, byte[] data, bool linear, bool compress, bool clamp)
        {
            var t = new Texture2D(N, N, TextureFormat.RGBA32, true, linear) { name = name };
            t.wrapMode = clamp ? TextureWrapMode.Clamp : TextureWrapMode.Repeat; t.filterMode = FilterMode.Trilinear; t.anisoLevel = 8;
            t.SetPixelData(data, 0);
            t.Apply(true, false);
            if (compress) { try { t.Compress(false); } catch { } }
            t.Apply(false, true);
            return t;
        }

        /// <summary>Write a texture kind's colour picture as a PNG (for looking at it). Returns an error text or null.</summary>
        public static string DumpPng(string kind, string file)
        {
            Init(); if (!defs.TryGetValue(kind, out var d)) return "unknown kind";
            Get(kind, 0);
            string fa = Path.Combine(CacheDir, kind + "_0_" + d.size + "_v" + Version + ".a.bin");
            if (!File.Exists(fa)) return "no cached data for " + kind;
            try
            {
                var raw = File.ReadAllBytes(fa);
                var t = new Texture2D(d.size, d.size, TextureFormat.RGBA32, false, false);
                if (d.paint == null) for (int i = 3; i < raw.Length; i += 4) raw[i] = 255;   // A = smoothness on tiles: show the colour only
                t.SetPixelData(raw, 0); t.Apply(false, false);
                File.WriteAllBytes(file, t.EncodeToPNG()); Object.Destroy(t);
                return null;
            }
            catch (System.Exception e) { return e.Message; }
        }

        static byte B8(float x) => (byte)Mathf.Clamp(Mathf.RoundToInt(x * 255f), 0, 255);

        static void Generate(int N, SbShader f, float bump, out byte[] albOut, out byte[] nrmOut)
        {
            var hgt = new float[N * N]; var alb = new byte[N * N * 4]; var nrm = new byte[N * N * 4];
            Parallel.For(0, N, y =>
            {
                var p = new SbPx();
                for (int x = 0; x < N; x++)
                {
                    p.h = .5f; p.r = p.g = p.b = .5f; p.s = .1f; p.a = 1;
                    f((x + .5f) / N, (y + .5f) / N, ref p);
                    int k = y * N + x; hgt[k] = Mathf.Clamp01(p.h);
                    alb[k * 4] = B8(p.r); alb[k * 4 + 1] = B8(p.g); alb[k * 4 + 2] = B8(p.b); alb[k * 4 + 3] = B8(p.s);
                }
            });
            int m = N - 1; float ks = bump * 8f * (N / 1024f);
            Parallel.For(0, N, y =>
            {
                for (int x = 0; x < N; x++)
                {
                    int k = y * N + x; float h = hgt[k];
                    float hl = hgt[y * N + ((x - 1) & m)], hr = hgt[y * N + ((x + 1) & m)], hd = hgt[((y - 1) & m) * N + x], hu = hgt[((y + 1) & m) * N + x];
                    float nx = (hl - hr) * ks, ny = (hd - hu) * ks; float inv = 1f / Mathf.Sqrt(nx * nx + ny * ny + 1f);
                    // cavity: how far the spot lies under its surroundings (two radii)
                    float a1 = 0, a2 = 0;
                    for (int i = 0; i < 8; i++)
                    {
                        int dx = i == 0 || i == 3 || i == 5 ? -1 : i == 2 || i == 4 || i == 7 ? 1 : 0, dy = i < 3 ? -1 : i > 4 ? 1 : 0;
                        a1 += hgt[((y + dy * 3) & m) * N + ((x + dx * 3) & m)]; a2 += hgt[((y + dy * 9) & m) * N + ((x + dx * 9) & m)];
                    }
                    float cav = Mathf.Clamp01(1f - Mathf.Max(0, a1 / 8 - h) * 2.6f - Mathf.Max(0, a2 / 8 - h) * 1.8f);
                    nrm[k * 4] = B8(nx * inv * .5f + .5f); nrm[k * 4 + 1] = B8(ny * inv * .5f + .5f); nrm[k * 4 + 2] = B8(h); nrm[k * 4 + 3] = B8(cav);
                    float dk = .55f + .45f * cav;
                    alb[k * 4] = (byte)(alb[k * 4] * dk); alb[k * 4 + 1] = (byte)(alb[k * 4 + 1] * dk); alb[k * 4 + 2] = (byte)(alb[k * 4 + 2] * dk);
                }
            });
            albOut = alb; nrmOut = nrm;
        }

        // ---------------------------------------------------------------- colour helpers (sRGB 0..1)
        public static Vector3 C(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return Vector3.one;
            hex = hex.TrimStart('#'); if (hex.Length < 6) return Vector3.one;
            try { return new Vector3(System.Convert.ToInt32(hex.Substring(0, 2), 16) / 255f, System.Convert.ToInt32(hex.Substring(2, 2), 16) / 255f, System.Convert.ToInt32(hex.Substring(4, 2), 16) / 255f); }
            catch { return Vector3.one; }
        }
        static Vector3 Mix(Vector3 a, Vector3 b, float t) { t = Mathf.Clamp01(t); return a + (b - a) * t; }
        static Vector3 Mix3(Vector3 a, Vector3 b, Vector3 c, float t) => t < .5f ? Mix(a, b, t * 2) : Mix(b, c, t * 2 - 1);
        static float Sat(float x) => Mathf.Clamp01(x);

        // ---------------------------------------------------------------- lime plaster over daub (old, hand-trowelled)
        static readonly Vector3 plA = C("e3dccb"), plB = C("cfc5ad"), plC = C("b3a688"), plStain = C("8f8468"), plDaub = C("93795a");
        static void Plaster(float u, float v, ref SbPx p, int s)
        {
            float blot = Fbm(u * 3, v * 3, 3, 3, s, 4), mid = Fbm(u * 12, v * 12, 12, 12, s + 1, 3), fine = Fbm(u * 90, v * 90, 90, 90, s + 2, 2);
            float trowel = Perlin(u * 9 + mid * 2f, v * 30 + blot * 2f, 9, 30, s + 3);
            float h = .55f + (blot - .5f) * .3f + (mid - .5f) * .22f + (fine - .5f) * .1f + trowel * .07f;
            Worley(u * 5 + (mid - .5f) * .7f, v * 5 + (blot - .5f) * .7f, 5, 5, s + 4, .95f, out float f1, out float f2, out _);
            float crackZone = SS(.6f, .76f, Fbm(u * 2, v * 2, 2, 2, s + 5, 3));
            float crack = (1 - SS(0f, .022f, f2 - f1)) * crackZone;
            float chip = SS(.74f, .78f, Fbm(u * 5, v * 5, 5, 5, s + 6, 4) + (fine - .5f) * .08f);
            float streak = Fbm(u * 16, v * 2, 16, 2, s + 7, 3);
            h -= crack * .16f + chip * .2f;
            var c = Mix3(plC, plB, plA, .5f + (blot - .5f) * 1.5f + (mid - .5f) * .6f);
            c = Mix(c, plStain, SS(.56f, .85f, streak) * .4f);
            c = Mix(c, plDaub * (.85f + fine * .3f), chip * .9f);
            c *= 1 - crack * .32f;
            c *= .93f + fine * .14f;
            p.h = h; p.Col(c); p.s = .1f + (1 - chip) * .05f;
        }

        // ---------------------------------------------------------------- wood (grain along U). kind 0 = old dark oak beams, 1 = paler sawn wood
        static readonly Vector3[] wdDark = { C("2b2017"), C("5e4a36") }, wdMid = { C("4a382a"), C("8a7052") }, wdLight = { C("6d5846"), C("b39a78") }, wdGrey = { C("6a655d"), C("9a948a") };
        static void Wood(float u, float v, ref SbPx p, int s, int kind)
        {
            float warp = Fbm(u * 2, v * 4, 2, 4, s, 3);
            float rings = Mathf.Sin((v * 18 + warp * 3.2f) * 6.2831853f);
            float f1 = Perlin(u * 6, v * 150, 6, 150, s + 1), f2 = Perlin(u * 3 + f1 * .1f, v * 56, 3, 56, s + 2), f3 = Perlin(u * 14, v * 320, 14, 320, s + 5);
            float crackN = Value(u * 4, v * 44, 4, 44, s + 3), crackM = Fbm(u * 3, v * 3, 3, 3, s + 4, 2);
            float crack = SS(.8f, .9f, crackN) * SS(.35f, .6f, crackM);
            Worley(u * 2, v * 6, 2, 6, s + 6, 1f, out float k1, out _, out int kid);
            float knot = (kid % 7 == 0) ? 1 - SS(.02f, .16f, k1) : 0;
            float weather = Fbm(u * 5, v * 9, 5, 9, s + 7, 3);
            p.h = .55f + rings * .05f + f1 * .09f + f2 * .08f + f3 * .04f - crack * .45f + knot * .08f;
            float tone = .5f + rings * .14f + f1 * .22f + f2 * .2f + (warp - .5f) * .7f - knot * .5f;
            var c = Mix3(wdDark[kind], wdMid[kind], wdLight[kind], tone);
            c = Mix(c, wdGrey[kind], SS(.5f, .85f, weather) * .45f);
            c *= 1 - crack * .65f;
            p.Col(c); p.s = .16f + f2 * .04f;
        }

        static void Planks(float u, float v, ref SbPx p, int s)
        {
            const int nb = 8;
            float bv = v * nb; int bi = Mathf.FloorToInt(bv); float bf = bv - bi; bi = ((bi % nb) + nb) % nb;
            float off = H(bi, 0, s), tint = H(bi, 2, s);
            Wood(u + off, v + H(bi, 1, s) * .37f, ref p, s + bi * 17, 1);
            float edge = Mathf.Min(bf, 1 - bf) / nb;
            float gap = 1 - SS(.002f, .011f, edge);
            float ju = (u * 2 + off) % 1f; float joint = 1 - SS(.0008f, .004f, Mathf.Min(ju, 1 - ju) * .5f);
            float g = Mathf.Max(gap, joint);
            float wear = Fbm(u * 4, v * 4, 4, 4, s + 90, 3);
            float k = (.78f + tint * .34f) * (1 - g * .82f) * (.9f + wear * .2f);
            p.r *= k; p.g *= k; p.b *= k * (.97f + tint * .05f);
            p.h = p.h * .8f + tint * .12f - g * .5f + SS(0, .05f, edge * nb) * .05f;
            // nail heads near the joints
            float nx = Mathf.Abs(ju - .03f), ny = Mathf.Abs(bf - .5f) - .28f;
            float nail = 1 - SS(.0025f, .005f, Mathf.Sqrt(nx * nx * .25f + ny * ny / (nb * nb)));
            if (nail > 0) { p.r = Mathf.Lerp(p.r, .13f, nail); p.g = Mathf.Lerp(p.g, .12f, nail); p.b = Mathf.Lerp(p.b, .11f, nail); p.h += nail * .08f; p.s = Mathf.Lerp(p.s, .4f, nail); }
        }

        // ---------------------------------------------------------------- stone. kind 0 = rubble wall with lime mortar, 1 = cobbles in dirt
        static readonly Vector3 stG1 = C("77756f"), stG2 = C("a09d94"), stW1 = C("7d6f5c"), stW2 = C("a8977c"), stD1 = C("4c4a48"), stD2 = C("6b6862"),
            stMortar = C("9c9482"), stMortarD = C("7a725f"), stLichen = C("8d9163"), stOchre = C("a8905a"), cbDirt = C("3a3127"), cbDirt2 = C("51463a"), cbMoss = C("46502c"),
            cbG1 = C("5f5d59"), cbG2 = C("86837c"), cbW1 = C("6b6359"), cbW2 = C("8d8474");
        static void Stone(float u, float v, ref SbPx p, int s, int fx, int fy, int kind)
        {
            float wx = Fbm(u * 4, v * 4, 4, 4, s, 3) - .5f, wy = Fbm(u * 4, v * 4, 4, 4, s + 9, 3) - .5f;
            Worley(u * fx + wx * .55f, v * fy + wy * .55f, fx, fy, s + 1, kind == 0 ? .85f : .7f, out float f1, out float f2, out int id, out float cx, out float cy);
            float d = f2 - f1;
            float surf = Fbm(u * 36, v * 36, 36, 36, s + 2, 4), pit = Fbm(u * 110, v * 110, 110, 110, s + 3, 2), big = Fbm(u * 3, v * 3, 3, 3, s + 4, 3);
            float jw = kind == 0 ? .06f : .09f;
            float mask = SS(jw, jw + .12f, d + (surf - .5f) * .06f);
            float hs = (id & 255) / 255f, ht = ((id >> 8) & 255) / 255f, hv = ((id >> 16) & 255) / 255f;
            float dome = kind == 0 ? SS(jw, .55f, d) * .14f : Mathf.Sqrt(SS(jw, .7f, d)) * .32f;
            // each stone's face is slightly tilted (cx, cy = toward its centre)
            float tilt = (cx * (hs - .5f) + cy * (hv - .5f)) * .35f;
            float stoneH = .52f + hs * .2f + dome + tilt + (surf - .5f) * .2f + (pit - .5f) * .07f;
            float mortarH = (kind == 0 ? .3f : .22f) + (surf - .5f) * .16f + (pit - .5f) * .12f;
            p.h = Mathf.Lerp(mortarH, stoneH, mask);
            Vector3 c = kind == 1 ? (ht < .6f ? Mix(cbG1, cbG2, hv) : ht < .85f ? Mix(cbW1, cbW2, hv) : Mix(stD1, stD2, hv))
                : (ht < .42f ? Mix(stG1, stG2, hv) : ht < .78f ? Mix(stW1, stW2, hv) : Mix(stD1, stD2, hv));
            c *= .78f + surf * .44f; c *= .95f + pit * .1f;
            if (kind == 0)
            {
                c = Mix(c, stLichen, SS(.6f, .8f, Fbm(u * 9, v * 9, 9, 9, s + 5, 3)) * .5f * SS(.4f, .7f, big));
                c = Mix(c, stOchre, SS(.72f, .85f, Fbm(u * 14, v * 14, 14, 14, s + 6, 3)) * .45f);
                var mo = Mix(stMortarD, stMortar, surf) * (.9f + pit * .2f);
                p.Col(Mix(mo, c, mask)); p.s = Mathf.Lerp(.05f, .12f + hs * .1f, mask);
            }
            else
            {
                c *= .82f + dome * .55f;   // tops worn lighter
                var dirt = Mix(cbDirt, cbDirt2, surf);
                dirt = Mix(dirt, cbMoss * (.8f + pit * .4f), SS(.55f, .75f, Fbm(u * 6, v * 6, 6, 6, s + 5, 3)) * .7f);
                p.Col(Mix(dirt, c, mask)); p.s = Mathf.Lerp(.06f, .2f + hs * .16f, mask);
            }
        }

        // ---------------------------------------------------------------- thatch: long straw, cut ends in courses (V = up the roof)
        static readonly Vector3 thDark = C("54492f"), thMid = C("8f7f55"), thLight = C("c2b384"), thGrey = C("76726a"), thMoss = C("59682f");
        static void Thatch(float u, float v, ref SbPx p, int s)
        {
            float rag = Fbm(u * 26, v * 2, 26, 2, s, 3);
            float cv = v * 4 + rag * .4f; float cf = cv - Mathf.Floor(cv);
            float s1 = Perlin(u * 190, v * 5, 190, 5, s + 1), s2 = Perlin(u * 80 + s1 * .25f, v * 3, 80, 3, s + 2), s3 = Perlin(u * 400, v * 9, 400, 9, s + 3);
            float strands = s1 * .5f + s2 * .38f + s3 * .3f;
            float clump = Fbm(u * 9, v * 3, 9, 3, s + 4, 3);
            float butt = 1 - cf;
            p.h = .3f + butt * .42f + strands * .15f + (clump - .5f) * .2f;
            float shade = 1 - SS(.82f, 1f, cf) * .5f;
            var c = Mix3(thDark, thMid, thLight, .5f + strands * .5f + (clump - .5f) * .55f);
            c = Mix(c, thGrey * (.8f + strands * .25f + .2f), SS(.42f, .78f, Fbm(u * 3, v * 3, 3, 3, s + 5, 4)) * .6f);
            c = Mix(c, thMoss, SS(.63f, .8f, Fbm(u * 5, v * 4, 5, 4, s + 6, 4)) * .55f);
            c *= shade * (.82f + butt * .26f);
            p.Col(c); p.s = .1f;
        }

        // ---------------------------------------------------------------- split wooden shingles (V = up the roof)
        static readonly Vector3 shA = C("6a6052"), shB = C("9b917d"), shC = C("453d33"), shD = C("7f6a52"), shMoss = C("55612f");
        static void Shingles(float u, float v, ref SbPx p, int s)
        {
            const int rows = 8, cols = 12;
            float rv = v * rows; int ri = Mathf.FloorToInt(rv); float rf = rv - ri; ri = ((ri % rows) + rows) % rows;
            float cu = u * cols + H(ri, 0, s) * 5f; int ci = Mathf.FloorToInt(cu); float cfu = cu - ci; ci = ((ci % cols) + cols) % cols;
            float hs = H(ci, ri, s + 1), ht = H(ci, ri, s + 2), hw = H(ci, ri, s + 3);
            // ragged lower edge: the bottom of each shingle sits a little higher or lower
            float low = hs * .14f; float inside = SS(low, low + .04f, rf);
            float gap = 1 - SS(.012f, .05f, Mathf.Min(cfu, 1 - cfu));
            float grain = Perlin(u * 230, v * 10, 230, 10, s + 4) * .6f + Perlin(u * 90, v * 4, 90, 4, s + 5) * .4f;
            float curl = (cfu - .5f) * (hw - .5f) * .25f;
            p.h = (.25f + (1 - rf) * .55f + ht * .12f + grain * .06f + curl) * inside * (1 - gap * .55f) + (1 - inside) * .12f;
            Vector3 c = ht < .5f ? Mix(shA, shB, hs) : ht < .8f ? Mix(shD, shA, hs) : Mix(shC, shA, hs);
            c *= .85f + grain * .22f;
            c = Mix(c, shMoss, SS(.62f, .82f, Fbm(u * 5, v * 5, 5, 5, s + 6, 4)) * .5f);
            c *= (1 - gap * .7f) * (.45f + .55f * inside) * (1 - SS(.86f, 1f, rf) * .45f);
            p.Col(c); p.s = .12f;
        }

        // ---------------------------------------------------------------- packed earth with pebbles
        static readonly Vector3 dtA = C("4d3c2b"), dtB = C("7a6246"), dtC = C("97805e"), pbA = C("77736b"), pbB = C("a59f92");
        static void Dirt(float u, float v, ref SbPx p, int s)
        {
            float a = Fbm(u * 4, v * 4, 4, 4, s, 5), b = Fbm(u * 16, v * 16, 16, 16, s + 1, 4), c = Fbm(u * 70, v * 70, 70, 70, s + 2, 3);
            Worley(u * 26, v * 26, 26, 26, s + 3, 1f, out float f1, out _, out int id);
            float peb = (id % 10) < 3 ? 1 - SS(.1f, .3f, f1) : 0;
            Worley(u * 64, v * 64, 64, 64, s + 4, 1f, out float g1, out _, out int gid);
            float grit = (gid % 10) < 4 ? 1 - SS(.1f, .32f, g1) : 0;
            float crack = 1 - SS(0, .06f, Mathf.Abs(Perlin(u * 7, v * 7, 7, 7, s + 5)));
            p.h = .45f + (a - .5f) * .42f + (b - .5f) * .26f + (c - .5f) * .13f + peb * .26f + grit * .1f - crack * .07f;
            var col = Mix3(dtA, dtB, dtC, a * .55f + b * .45f + (c - .5f) * .3f);
            col = Mix(col, Mix(pbA, pbB, ((id >> 8) & 255) / 255f), peb * .9f);
            col = Mix(col, Mix(pbA, dtC, ((gid >> 8) & 255) / 255f), grit * .7f);
            p.Col(col); p.s = .07f + peb * .16f;
        }

        // ---------------------------------------------------------------- beach sand: wind ripples, grain, a few shell bits
        static readonly Vector3 sdA = C("a88d66"), sdB = C("c9b48c"), sdC = C("e2d3b1"), sdShell = C("efe9dc");
        static void Sand(float u, float v, ref SbPx p, int s)
        {
            float a = Fbm(u * 4, v * 4, 4, 4, s, 5), b = Fbm(u * 18, v * 18, 18, 18, s + 1, 4), c = Fbm(u * 90, v * 90, 90, 90, s + 2, 3);
            float rip = Mathf.Sin((v * 22 + (a - .5f) * 2.4f) * 6.2832f) * .5f + .5f;
            Worley(u * 48, v * 48, 48, 48, s + 3, 1f, out float f1, out _, out int id);
            float shell = (id % 23) == 0 ? 1 - SS(.05f, .16f, f1) : 0;
            p.h = .45f + (a - .5f) * .25f + rip * .13f + (c - .5f) * .12f + shell * .15f;
            var col = Mix3(sdA, sdB, sdC, a * .5f + b * .35f + rip * .15f);
            col = Mix(col, sdShell, shell * .8f);
            p.Col(col); p.s = .1f + shell * .2f;
        }

        // ---------------------------------------------------------------- fresh snow: soft wind-packed drifts, fine grain, blue hollows, ice sparkles
        static readonly Vector3 snA = C("b9c6da"), snB = C("e4eaf3"), snC = C("fbfdff");
        static void Snow(float u, float v, ref SbPx p, int s)
        {
            float a = Fbm(u * 3, v * 3, 3, 3, s, 5), b = Fbm(u * 11, v * 11, 11, 11, s + 1, 4), c = Fbm(u * 70, v * 70, 70, 70, s + 2, 3);
            float drift = Mathf.Sin((u * 5 + v * 2 + (a - .5f) * 1.6f) * 6.2832f) * .5f + .5f;
            Worley(u * 160, v * 160, 160, 160, s + 3, 1f, out float f1, out _, out int id);
            float spark = (id % 7) == 0 ? 1 - SS(.04f, .14f, f1) : 0;
            p.h = .5f + (a - .5f) * .5f + drift * .1f + (b - .5f) * .22f + (c - .5f) * .05f;
            var col = Mix3(snA, snB, snC, Mathf.Clamp01(a * .45f + b * .3f + drift * .2f + .12f));
            p.Col(col); p.s = .2f + spark * .55f;
        }

        // ---------------------------------------------------------------- the ground under the grass blades
        static readonly Vector3 grA = C("2a3818"), grB = C("3f5126"), grC = C("5e6f36"), grDry = C("777345"), grSoil = C("372d20");
        static void GrassGround(float u, float v, ref SbPx p, int s)
        {
            float a = Fbm(u * 3, v * 3, 3, 3, s, 4), b = Fbm(u * 14, v * 14, 14, 14, s + 1, 4);
            float st1 = Perlin(u * 150 + b * 2f, v * 28, 150, 28, s + 2), st2 = Perlin(u * 30, v * 170 + b * 2f, 30, 170, s + 3);
            float blades = (Fbm(u * 40, v * 40, 40, 40, s + 4, 3) - .5f) * 1.5f + (Fbm(u * 130, v * 130, 130, 130, s + 5, 2) - .5f) * .9f + (st1 + st2) * .08f;
            p.h = .5f + blades * .3f + (b - .5f) * .3f;
            var c = Mix3(grA, grB, grC, .5f + blades * .55f + (b - .5f) * .7f);
            c = Mix(c, grDry, SS(.55f, .82f, a) * .45f);
            c = Mix(c, grSoil, SS(.4f, .75f, -blades) * .55f);
            p.Col(c); p.s = .09f;
        }

        // ---------------------------------------------------------------- bare rock (cliffs, boulders, steep ground)
        static readonly Vector3 rkA = C("4f4d49"), rkB = C("7c7870"), rkC = C("a39d90"), rkMoss = C("5a6535"), rkRust = C("8a6f50");
        static void Rock(float u, float v, ref SbPx p, int s)
        {
            float w = Fbm(u * 3, v * 3, 3, 3, s, 3);
            float r1 = Ridged(u * 4 + w * .6f, v * 6, 4, 6, s + 1, 5), r2 = Fbm(u * 24, v * 24, 24, 24, s + 2, 4), fine = Fbm(u * 100, v * 100, 100, 100, s + 3, 2);
            float strata = Perlin(u * 2 + w, v * 22 + w * 3f, 2, 22, s + 4);
            float crack = 1 - SS(0, .05f, Mathf.Abs(Perlin(u * 6 + w, v * 5, 6, 5, s + 5)));
            p.h = .2f + r1 * .55f + (r2 - .5f) * .2f + (fine - .5f) * .06f + strata * .05f - crack * .25f;
            var c = Mix3(rkA, rkB, rkC, r1 * .7f + r2 * .4f + strata * .12f);
            c = Mix(c, rkRust, SS(.6f, .8f, Fbm(u * 7, v * 7, 7, 7, s + 6, 3)) * .35f);
            c = Mix(c, rkMoss, SS(.58f, .78f, Fbm(u * 5, v * 5, 5, 5, s + 7, 4)) * .5f * (1 - r1));
            c *= (1 - crack * .5f) * (.9f + fine * .2f);
            p.Col(c); p.s = .1f + r1 * .08f;
        }

        // ---------------------------------------------------------------- tree bark (U round the trunk, V up)
        static readonly Vector3 bkA = C("231c17"), bkB = C("4b3f34"), bkC = C("77695a"), bkLichen = C("7d8468");
        static void Bark(float u, float v, ref SbPx p, int s)
        {
            float w = Fbm(u * 4, v * 2, 4, 2, s, 3);
            float r1 = 1 - Mathf.Abs(Perlin(u * 10 + w * 2.2f, v * 2, 10, 2, s + 1));
            float r2 = 1 - Mathf.Abs(Perlin(u * 22 + w * 3f, v * 5, 22, 5, s + 2));
            float plates = r1 * .62f + r2 * .38f; plates *= plates;
            float cross = SS(.7f, .85f, Value(u * 8, v * 26, 8, 26, s + 3));
            float fine = Fbm(u * 70, v * 40, 70, 40, s + 4, 3);
            p.h = .1f + plates * .75f + (fine - .5f) * .16f - cross * .12f;
            var c = Mix3(bkA, bkB, bkC, plates * .9f + (fine - .5f) * .5f);
            c = Mix(c, bkLichen, SS(.62f, .8f, Fbm(u * 6, v * 5, 6, 5, s + 5, 3)) * .4f * plates);
            p.Col(c); p.s = .08f;
        }

        // ---------------------------------------------------------------- old grey brick, thin lime joints (running bond)
        static readonly Vector3 brA = C("4b4f52"), brB = C("6d7173"), brC = C("83847f"), brWarm = C("6f665c"), brMortar = C("8f8d85");
        static void Brick(float u, float v, ref SbPx p, int s)
        {
            const int rows = 14, cols = 4;
            float rv = v * rows; int ri = Mathf.FloorToInt(rv); float rf = rv - ri; ri = ((ri % rows) + rows) % rows;
            float cu = u * cols + (ri % 2) * .5f; int ci = Mathf.FloorToInt(cu); float cf = cu - ci; ci = ((ci % cols) + cols) % cols;
            float surf = Fbm(u * 30, v * 30, 30, 30, s, 4), pit = Fbm(u * 110, v * 110, 110, 110, s + 1, 2), big = Fbm(u * 3, v * 3, 3, 3, s + 2, 3);
            float edge = Mathf.Min(Mathf.Min(cf, 1 - cf) / cols, Mathf.Min(rf, 1 - rf) / rows);
            float mask = SS(.004f, .011f, edge + (surf - .5f) * .006f);
            float tone = H(ci, ri, s + 3), hv = H(ci, ri, s + 4);
            Vector3 c = hv < .12f ? Mix(brWarm, brB, tone) : Mix3(brA, brB, brC, tone * .8f + (surf - .5f) * .5f);
            c *= (.82f + surf * .36f) * (.9f + big * .2f);
            c = Mix(c, brA * .7f, SS(.62f, .8f, Fbm(u * 5, v * 3, 5, 3, s + 5, 4)) * .45f);   // soot and damp
            p.h = Mathf.Lerp(.28f + (pit - .5f) * .12f, .58f + tone * .1f + (surf - .5f) * .2f + (pit - .5f) * .06f, mask);
            p.Col(Mix(brMortar * (.8f + pit * .3f), c, mask)); p.s = Mathf.Lerp(.05f, .12f, mask);
        }

        // ---------------------------------------------------------------- grey clay roof tiles in rows (V = up the roof)
        static readonly Vector3 rtA = C("3d4144"), rtB = C("5b5f61"), rtC = C("767773"), rtMoss = C("4d5633");
        static void RoofTile(float u, float v, ref SbPx p, int s)
        {
            const int cols = 5, rows = 3;
            float cu = u * cols; int ci = Mathf.FloorToInt(cu); float cf = cu - ci; ci = ((ci % cols) + cols) % cols;
            float rv = v * rows + H(ci, 0, s) * .0f; int ri = Mathf.FloorToInt(rv); float rf = rv - ri; ri = ((ri % rows) + rows) % rows;
            // a round cover tile over the joint of two flat pan tiles: ridge in the middle of the column, valley at its sides
            float x = Mathf.Abs(cf - .5f) * 2;                      // 0 on the ridge, 1 in the valley
            float cover = x < .5f ? Mathf.Sqrt(1 - (x * 2) * (x * 2)) : 0;
            float pan = x >= .5f ? (x - .5f) * (x - .5f) * .5f : 0;
            float lap = (1 - rf) * .16f;                              // each tile's lower end sits on the next one
            float surf = Fbm(u * 40, v * 40, 40, 40, s + 1, 3), tone = H(ci, ri, s + 2);
            p.h = .22f + cover * .5f + pan + lap + (surf - .5f) * .1f;
            var c = Mix3(rtA, rtB, rtC, tone * .7f + (surf - .5f) * .6f + cover * .15f);
            c = Mix(c, rtMoss, SS(.55f, .78f, Fbm(u * 6, v * 5, 6, 5, s + 3, 4)) * .5f * (1 - cover));
            c *= 1 - SS(.9f, 1f, rf) * .35f; c *= .78f + cover * .3f;
            p.Col(c); p.s = .14f + cover * .08f;
        }

        // ---------------------------------------------------------------- dressed stone slabs of a city street
        static readonly Vector3 pvA = C("5d5b56"), pvB = C("7f7c74"), pvC = C("9a968b"), pvJoint = C("3b352c");
        static void Paving(float u, float v, ref SbPx p, int s)
        {
            const int rows = 4, cols = 3;
            float rv = v * rows; int ri = Mathf.FloorToInt(rv); float rf = rv - ri; ri = ((ri % rows) + rows) % rows;
            float cu = u * cols + H(ri, 0, s) * 3f; int ci = Mathf.FloorToInt(cu); float cf = cu - ci; ci = ((ci % cols) + cols) % cols;
            float surf = Fbm(u * 26, v * 26, 26, 26, s + 1, 4), pit = Fbm(u * 100, v * 100, 100, 100, s + 2, 2), big = Fbm(u * 2, v * 2, 2, 2, s + 3, 3);
            float edge = Mathf.Min(Mathf.Min(cf, 1 - cf) / cols, Mathf.Min(rf, 1 - rf) / rows);
            float mask = SS(.004f, .02f, edge + (surf - .5f) * .012f);
            float tone = H(ci, ri, s + 4), tilt = (cf - .5f) * (H(ci, ri, s + 5) - .5f) * .12f + (rf - .5f) * (H(ci, ri, s + 6) - .5f) * .12f;
            float crack = (H(ci, ri, s + 7) < .25f) ? 1 - SS(0, .03f, Mathf.Abs(Perlin(u * 6, v * 6, 6, 6, s + 8))) : 0;
            var c = Mix3(pvA, pvB, pvC, tone * .75f + (surf - .5f) * .5f) * (.85f + big * .3f);
            c *= 1 - crack * .4f;
            p.h = Mathf.Lerp(.25f + (pit - .5f) * .1f, .56f + tone * .08f + tilt + (surf - .5f) * .14f + (pit - .5f) * .05f - crack * .15f, mask);
            p.Col(Mix(pvJoint * (.8f + pit * .4f), c, mask)); p.s = Mathf.Lerp(.05f, .2f + tone * .1f, mask);
        }

        // ---------------------------------------------------------------- lacquered wood (pale: the material's tint gives the colour), paper, gilding
        static void Lacquer(float u, float v, ref SbPx p, int s)
        {
            float grain = Perlin(u * 5, v * 120, 5, 120, s) * .5f + Perlin(u * 2, v * 40, 2, 40, s + 1) * .5f;
            float wear = Fbm(u * 5, v * 5, 5, 5, s + 2, 4), fine = Fbm(u * 60, v * 60, 60, 60, s + 3, 2);
            float scuff = SS(.66f, .8f, wear);
            p.h = .5f + grain * .05f + (fine - .5f) * .04f - scuff * .06f;
            float k = .86f + grain * .05f + (wear - .5f) * .14f - scuff * .22f;
            p.Col(new Vector3(k, k, k)); p.s = .62f - scuff * .35f - fine * .08f;
        }
        static void Paper(float u, float v, ref SbPx p, int s)
        {
            float a = Fbm(u * 6, v * 6, 6, 6, s, 4), fib = Perlin(u * 90, v * 12, 90, 12, s + 1) * .5f + Perlin(u * 14, v * 80, 14, 80, s + 2) * .5f, fine = Fbm(u * 70, v * 70, 70, 70, s + 3, 2);
            p.h = .5f + fib * .1f + (fine - .5f) * .1f;
            float k = .88f + (a - .5f) * .14f + fib * .04f;
            p.Col(new Vector3(k, k * .985f, k * .94f)); p.s = .06f;
        }
        static void Gold(float u, float v, ref SbPx p, int s)
        {
            float a = Fbm(u * 5, v * 5, 5, 5, s, 4), b = Fbm(u * 40, v * 40, 40, 40, s + 1, 3);
            p.h = .5f + (a - .5f) * .15f + (b - .5f) * .1f;
            p.Col(Mix(C("a8842f"), C("e6c66a"), a * .7f + b * .3f)); p.s = .62f - b * .15f;
        }

        // ---------------------------------------------------------------- small materials
        static void Iron(float u, float v, ref SbPx p, int s)
        {
            float a = Fbm(u * 6, v * 6, 6, 6, s, 4), b = Fbm(u * 40, v * 40, 40, 40, s + 1, 3);
            Worley(u * 9, v * 9, 9, 9, s + 2, 1f, out float f1, out _, out _);
            p.h = .5f + (a - .5f) * .2f + (b - .5f) * .12f - (1 - SS(0, .35f, f1)) * .08f;
            var c = Mix(C("1f1e1d"), C("3c3a37"), a);
            c = Mix(c, C("5b3a22"), SS(.6f, .82f, Fbm(u * 9, v * 9, 9, 9, s + 3, 4)) * .6f);
            p.Col(c * (.9f + b * .2f)); p.s = .42f - b * .15f;
        }
        static void Cloth(float u, float v, ref SbPx p, int s)
        {
            float wu = Perlin(u * 170, v * 10, 170, 10, s), wv = Perlin(u * 10, v * 170, 10, 170, s + 1);
            float stain = Fbm(u * 4, v * 4, 4, 4, s + 2, 4), fold = Fbm(u * 3, v * 9, 3, 9, s + 3, 3);
            p.h = .5f + wu * .12f + wv * .12f + (fold - .5f) * .25f;
            float k = .8f + (wu + wv) * .06f + (stain - .5f) * .22f + (fold - .5f) * .12f;
            p.Col(new Vector3(k, k * .985f, k * .95f)); p.s = .06f;
        }
        static void Rope(float u, float v, ref SbPx p, int s)
        {
            float tw = Mathf.Sin((u * 6 + v * 3) * 6.2831853f), fib = Perlin(u * 40 + v * 20, v * 30, 0, 0, s);
            p.h = .5f + tw * .35f + fib * .08f;
            p.Col(Mix(C("5c4a30"), C("a38d62"), .5f + tw * .4f + fib * .2f)); p.s = .08f;
        }
        static void Glass(float u, float v, ref SbPx p, int s)
        {
            float a = Fbm(u * 3, v * 3, 3, 3, s, 3), b = Fbm(u * 20, v * 20, 20, 20, s + 1, 2);
            p.h = .5f + (a - .5f) * .3f;
            float k = .8f + (a - .5f) * .25f + (b - .5f) * .1f;
            p.Col(new Vector3(k, k, k)); p.s = .78f - b * .2f;
        }

        // ---------------------------------------------------------------- cut-out cards (painted, not noise)
        public class Canvas
        {
            public readonly int N; public readonly float[] r, g, b, a;
            public Canvas(int n) { N = n; r = new float[n * n]; g = new float[n * n]; b = new float[n * n]; a = new float[n * n]; }
            /// <summary>A soft-edged stroke from (x0, y0) to (x1, y1), half widths w0 -> w1, colours c0 -> c1 (pixels).</summary>
            public void Seg(float x0, float y0, float x1, float y1, float w0, float w1, Vector3 c0, Vector3 c1, int clipX0 = 0, int clipY0 = 0, int clipX1 = -1, int clipY1 = -1)
            {
                if (clipX1 < 0) { clipX1 = N - 1; clipY1 = N - 1; }
                float wm = Mathf.Max(w0, w1) + 1.5f;
                int ax = Mathf.Max(clipX0, Mathf.FloorToInt(Mathf.Min(x0, x1) - wm)), bx = Mathf.Min(clipX1, Mathf.CeilToInt(Mathf.Max(x0, x1) + wm));
                int ay = Mathf.Max(clipY0, Mathf.FloorToInt(Mathf.Min(y0, y1) - wm)), by = Mathf.Min(clipY1, Mathf.CeilToInt(Mathf.Max(y0, y1) + wm));
                float dx = x1 - x0, dy = y1 - y0, L2 = dx * dx + dy * dy;
                for (int y = ay; y <= by; y++)
                    for (int x = ax; x <= bx; x++)
                    {
                        float px = x + .5f, py = y + .5f;
                        float t = L2 > 1e-6f ? Mathf.Clamp01(((px - x0) * dx + (py - y0) * dy) / L2) : 0;
                        float qx = x0 + dx * t - px, qy = y0 + dy * t - py;
                        float cov = Mathf.Clamp01(Mathf.Lerp(w0, w1, t) - Mathf.Sqrt(qx * qx + qy * qy) + .5f);
                        if (cov <= 0) continue;
                        int k = y * N + x; var c = c0 + (c1 - c0) * t;
                        r[k] += (c.x - r[k]) * cov; g[k] += (c.y - g[k]) * cov; b[k] += (c.z - b[k]) * cov; a[k] += (1 - a[k]) * cov;
                    }
            }
            public byte[] Bytes()
            {
                // colour under the transparent pixels = the average paint (no dark halo in the mips)
                double sr = 0, sg = 0, sb = 0, sw = 0;
                for (int i = 0; i < a.Length; i++) { sr += r[i] * a[i]; sg += g[i] * a[i]; sb += b[i] * a[i]; sw += a[i]; }
                float mr = (float)(sr / System.Math.Max(sw, 1e-6)), mg = (float)(sg / System.Math.Max(sw, 1e-6)), mb = (float)(sb / System.Math.Max(sw, 1e-6));
                var o = new byte[N * N * 4];
                for (int i = 0; i < a.Length; i++)
                {
                    float al = a[i];
                    o[i * 4] = B8(Mathf.Lerp(mr, r[i], al)); o[i * 4 + 1] = B8(Mathf.Lerp(mg, g[i], al)); o[i * 4 + 2] = B8(Mathf.Lerp(mb, b[i], al)); o[i * 4 + 3] = B8(al);
                }
                return o;
            }
        }

        static void Blade(Canvas c, System.Random rnd, float x, float y, float hgt, float lean, float curve, float w, Vector3 c0, Vector3 c1, int x0, int y0, int x1, int y1)
        {
            const int n = 9; float px = x, py = y, pw = w; var pc = c0;
            for (int i = 1; i <= n; i++)
            {
                float t = i / (float)n;
                float qx = x + lean * t + curve * t * t, qy = y + hgt * (t - .12f * t * t * Mathf.Abs(curve) / Mathf.Max(hgt, 1) * 2f);
                float qw = w * (1 - Mathf.Pow(t, 1.6f)) + .25f; var qc = c0 + (c1 - c0) * t;
                c.Seg(px, py, qx, qy, pw, qw, pc, qc, x0, y0, x1, y1);
                px = qx; py = qy; pw = qw; pc = qc;
            }
        }
        static float R(System.Random r, float a, float b) => a + (float)r.NextDouble() * (b - a);

        /// <summary>2 x 2 atlas: [0,0] lush grass, [1,0] tall seeding grass, [0,1] weeds with small flowers, [1,1] dry sparse grass.</summary>
        static void PaintGrass(Canvas c, int seed)
        {
            int h = c.N / 2; var rnd = new System.Random(seed * 31 + 5);
            Vector3 gDark = C("25341a"), gMid = C("3f5226"), gTip = C("6f8042"), dry = C("8f8755"), dryD = C("5c5733"), seedC = C("a8976a");
            for (int cell = 0; cell < 4; cell++)
            {
                int ox = (cell % 2) * h, oy = (cell / 2) * h; int x0 = ox + 3, y0 = oy, x1 = ox + h - 4, y1 = oy + h - 4;
                int n = cell == 0 ? 230 : cell == 1 ? 150 : cell == 2 ? 170 : 120;
                // back blades first (dark), front blades last (light)
                for (int i = 0; i < n; i++)
                {
                    float depth = i / (float)n;
                    float bx = ox + h * R(rnd, .1f, .9f), spread = (bx - (ox + h * .5f)) / (h * .4f);
                    float hg = h * (cell == 1 ? R(rnd, .5f, .93f) : cell == 3 ? R(rnd, .25f, .8f) : R(rnd, .3f, .86f)) * (1 - Mathf.Abs(spread) * .3f) * (rnd.NextDouble() < .35 ? .55f : 1f);
                    float lean = h * (spread * R(rnd, .08f, .22f) + R(rnd, -.07f, .07f)), curve = h * R(rnd, -.14f, .14f) + lean * .6f;
                    float w = h * (cell == 2 ? R(rnd, .005f, .012f) : R(rnd, .0035f, .008f));
                    float k = .62f + depth * .5f; Vector3 a, b;
                    bool isDry = cell == 3 ? rnd.NextDouble() < .75 : rnd.NextDouble() < .1;
                    if (isDry) { a = dryD * k; b = dry * k; } else { a = Mix(gDark, gMid, R(rnd, 0, .5f)) * k; b = Mix(gMid, gTip, R(rnd, .2f, 1f)) * k; }
                    Blade(c, rnd, bx, oy - 2, hg, lean, curve, w, a, b, x0, y0, x1, y1);
                    if (cell == 1 && i % 5 == 0)
                    {
                        // seed head at the tip
                        float tx = bx + lean + curve, ty = oy - 2 + hg * .93f;
                        for (int j = 0; j < 7; j++) c.Seg(tx + R(rnd, -3, 3), ty - j * h * .012f, tx + R(rnd, -5, 5), ty - j * h * .012f + h * .02f, 1.8f, .6f, seedC * k, seedC * (k * 1.1f), x0, y0, x1, y1);
                    }
                    if (cell == 2 && i % 9 == 1)
                    {
                        // a small flower: white or yellow petals round a yellow centre
                        float tx = bx + lean + curve, ty = oy - 2 + hg * .95f; bool white = rnd.NextDouble() < .6;
                        var pc = white ? C("eeeadb") : C("e2c13c");
                        for (int j = 0; j < 6; j++) { float an = j * 1.047f + R(rnd, -.2f, .2f); c.Seg(tx, ty, tx + Mathf.Cos(an) * h * .022f, ty + Mathf.Sin(an) * h * .022f, 1.0f, 2.2f, pc * .9f, pc, x0, y0, x1, y1); }
                        c.Seg(tx, ty, tx + .5f, ty, 2.4f, 2.4f, C("d9a520"), C("d9a520"), x0, y0, x1, y1);
                    }
                }
            }
        }

        static void LeafShape(Canvas c, float x, float y, float ang, float len, float wid, Vector3 col, Vector3 rib)
        {
            float dx = Mathf.Cos(ang), dy = Mathf.Sin(ang); const int n = 6; float px = x, py = y, pw = .4f;
            for (int i = 1; i <= n; i++)
            {
                float t = i / (float)n; float qx = x + dx * len * t, qy = y + dy * len * t;
                float qw = wid * Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Min(1, t * .96f + .02f)), .75f) + .3f;
                c.Seg(px, py, qx, qy, pw, qw, col * (.85f + .25f * t), col * (.9f + .25f * t));
                px = qx; py = qy; pw = qw;
            }
            c.Seg(x, y, x + dx * len * .9f, y + dy * len * .9f, .7f, .3f, rib, rib);
        }
        /// <summary>A spray of broad leaves round a few twigs (oak / beech / bushes).</summary>
        static void PaintLeaves(Canvas c, int seed)
        {
            int N = c.N; var rnd = new System.Random(seed * 17 + 3); float cx = N * .5f, cy = N * .5f;
            Vector3 twig = C("32271c"), lDark = C("1c2c13"), lMid = C("304a1d"), lLight = C("4f6c2c"), lYel = C("73803a");
            for (int i = 0; i < 7; i++) { float an = R(rnd, 0, 6.283f), ln = N * R(rnd, .2f, .42f); c.Seg(cx, cy, cx + Mathf.Cos(an) * ln, cy + Mathf.Sin(an) * ln, 2.4f, .8f, twig, twig); }
            int n = 520;
            for (int i = 0; i < n; i++)
            {
                float depth = i / (float)n;
                float rr = N * .45f * Mathf.Pow(R(rnd, 0, 1), .62f) * (.8f + .2f * Mathf.Sin(R(rnd, 0, 6.283f))), an = R(rnd, 0, 6.283f);
                float x = cx + Mathf.Cos(an) * rr, y = cy + Mathf.Sin(an) * rr;
                float la = an + R(rnd, -1.4f, 1.4f), len = N * R(rnd, .04f, .07f);
                // keep the leaf inside the card
                float ex = x + Mathf.Cos(la) * len, ey = y + Mathf.Sin(la) * len;
                if (ex < 6 || ey < 6 || ex > N - 7 || ey > N - 7) continue;
                var col = Mix3(lDark, lMid, lLight, depth * .8f + R(rnd, -.1f, .25f));
                if (rnd.NextDouble() < .08) col = Mix(col, lYel, .6f);
                LeafShape(c, x, y, la, len, len * R(rnd, .22f, .3f), col, col * 1.18f);
            }
        }
        /// <summary>A flat fir branch: a twig up the middle, side twigs, needles both sides (the base is at the bottom centre).</summary>
        static void PaintFir(Canvas c, int seed)
        {
            int N = c.N; var rnd = new System.Random(seed * 13 + 7);
            Vector3 twig = C("3a2c1f"), nDark = C("162b1a"), nMid = C("284a2b"), nTip = C("4a7743");
            void Needles(float x0, float y0, float x1, float y1, float len, float k)
            {
                float dx = x1 - x0, dy = y1 - y0, L = Mathf.Sqrt(dx * dx + dy * dy); if (L < 1) return; dx /= L; dy /= L;
                int n = Mathf.CeilToInt(L / (N * .006f));
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)n, px = x0 + dx * L * t, py = y0 + dy * L * t;
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float an = Mathf.Atan2(dy, dx) + side * R(rnd, .55f, 1.05f), ln = len * R(rnd, .7f, 1.1f) * (1 - t * .35f);
                        var col = Mix(nDark, nMid, R(rnd, 0, 1)) * k;
                        c.Seg(px, py, px + Mathf.Cos(an) * ln, py + Mathf.Sin(an) * ln, 1.3f, .5f, col, Mix(col, nTip * k, .7f));
                    }
                }
            }
            float bx = N * .5f, by0 = N * .02f, by1 = N * .96f;
            // side twigs from the base to the tip, shorter toward the tip
            int nt = 15;
            for (int i = 0; i < nt; i++)
            {
                float t = (i + .5f) / nt, y = Mathf.Lerp(by0 + N * .04f, by1 - N * .05f, t);
                float len = N * Mathf.Lerp(.36f, .07f, Mathf.Pow(t, .8f)) * R(rnd, .85f, 1.05f);
                for (int side = -1; side <= 1; side += 2)
                {
                    float an = Mathf.PI * .5f - side * R(rnd, .85f, 1.05f);
                    float ex = bx + Mathf.Cos(an) * len, ey = Mathf.Min(N - 8, y + Mathf.Sin(an) * len);
                    ex = Mathf.Clamp(ex, 8, N - 9);
                    Needles(bx, y, ex, ey, N * .034f, .8f + t * .25f);
                    c.Seg(bx, y, ex, ey, 1.6f, .6f, twig, twig);
                }
            }
            Needles(bx, by0, bx, by1, N * .04f, 1f);
            c.Seg(bx, by0, bx, by1 - N * .02f, 3.2f, 1f, twig, twig);
        }
    }
}
