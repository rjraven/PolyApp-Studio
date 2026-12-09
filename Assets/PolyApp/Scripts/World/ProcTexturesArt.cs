// ProcTexturesArt: rug, book-spine atlas, posters, laptop screen, keyboard and the sky behind the window.
using UnityEngine;

namespace PolyApp
{
    public static partial class ProcTextures
    {
        static Color32 To32(Color c)
        {
            return C(c.r, c.g, c.b);
        }

        static Color Mix(Color a, Color b, float t)
        {
            t = Mathf.Clamp01(t);
            return new Color(a.r + (b.r - a.r) * t, a.g + (b.g - a.g) * t, a.b + (b.b - a.b) * t, 1f);
        }

        // ------------------------------------------------------------ rug (2.0 x 1.4 m, mapped over the whole rug, Clamp)
        public static void Rug(out Texture2D albedo, out Texture2D normal)
        {
            int W = Size, H = Size * 7 / 10;
            string key = "rug" + W;
            if (TryGet(key + "a", out albedo) && TryGet(key + "n", out normal)) return;

            Color cream = new Color(0.84f, 0.78f, 0.66f), teal = new Color(0.16f, 0.40f, 0.44f);
            Color rust = new Color(0.66f, 0.30f, 0.20f), mustard = new Color(0.82f, 0.62f, 0.22f);
            var col = new Color32[W * H];
            var hgt = new float[W * H];
            for (int y = 0; y < H; y++)
            {
                float pz = (y / (float)H - 0.5f) * 1.4f;
                for (int x = 0; x < W; x++)
                {
                    float px = (x / (float)W - 0.5f) * 2.0f;
                    float dx = 1.0f - Mathf.Abs(px), dz = 0.7f - Mathf.Abs(pz);
                    float dEdge = Mathf.Min(dx, dz);
                    float along = dx < dz ? pz : px;
                    Color c;
                    float raise = 0f;
                    if (dEdge < 0.045f) { c = rust; raise = 0.15f; }
                    else if (dEdge < 0.06f) c = cream;
                    else if (dEdge < 0.125f)
                    {
                        float cyc = along / 0.07f; cyc -= Mathf.Floor(cyc);
                        c = (Mathf.Abs(cyc - 0.5f) < 0.18f) ? mustard : teal;
                        raise = 0.08f;
                    }
                    else if (dEdge < 0.14f) c = cream;
                    else
                    {
                        float fx = px / 0.28f; fx -= Mathf.Floor(fx);
                        float fz = pz / 0.28f; fz -= Mathf.Floor(fz);
                        float d = Mathf.Abs(fx - 0.5f) + Mathf.Abs(fz - 0.5f);
                        if (d < 0.09f) c = rust;
                        else if (d < 0.30f) { c = teal; raise = 0.06f; }
                        else if (d < 0.38f) c = mustard;
                        else c = cream;
                    }
                    float yarn = VN(x * 0.5f, y * 0.5f, 4096, 4096, 61);
                    float rows = 0.5f + 0.5f * Mathf.Sin(y * 1.9f);
                    float lum = 0.86f + 0.22f * (yarn - 0.5f) + 0.05f * (rows - 0.5f);
                    col[y * W + x] = To32(new Color(c.r * lum, c.g * lum, c.b * lum));
                    hgt[y * W + x] = 0.45f * yarn + 0.2f * rows + raise;
                }
            }
            albedo = MakeTex(key + "a", W, H, col, false, TextureWrapMode.Clamp);
            normal = NormalFromHeight(key + "n", hgt, W, H, 1.8f, false);
            cache[key + "a"] = albedo; cache[key + "n"] = normal;
        }

        // ------------------------------------------------------------ book spine atlas: 16 strips side by side
        public const int BookStrips = 16;

        static readonly Color[] bookPal =
        {
            new Color(0.55f,0.12f,0.15f), new Color(0.12f,0.20f,0.40f), new Color(0.15f,0.35f,0.22f), new Color(0.80f,0.60f,0.15f),
            new Color(0.85f,0.80f,0.68f), new Color(0.15f,0.50f,0.52f), new Color(0.10f,0.10f,0.12f), new Color(0.85f,0.40f,0.15f),
            new Color(0.55f,0.65f,0.50f), new Color(0.38f,0.22f,0.50f), new Color(0.40f,0.50f,0.62f), new Color(0.80f,0.45f,0.50f),
            new Color(0.40f,0.26f,0.16f), new Color(0.88f,0.88f,0.86f), new Color(0.75f,0.15f,0.12f), new Color(0.45f,0.45f,0.20f)
        };

        public static Texture2D BookAtlas()
        {
            int W = Size, H = Size / 2;
            string key = "books" + W;
            Texture2D t;
            if (TryGet(key, out t)) return t;
            int strip = W / BookStrips;
            var col = new Color32[W * H];
            for (int y = 0; y < H; y++)
            {
                float fy = y / (float)H;
                for (int x = 0; x < W; x++)
                {
                    int i = Mathf.Min(BookStrips - 1, x / strip);
                    float lx = (x - i * strip) / (float)strip;
                    Color b = bookPal[i];
                    float v = Rnd(i, 0, 9);
                    float noise = VN(x * 0.7f, y * 0.7f, 4096, 4096, 17);
                    Color c = new Color(b.r, b.g, b.b);
                    float lum = 0.93f + 0.12f * (noise - 0.5f);
                    if (fy < 0.05f || fy > 0.95f) lum *= 0.72f;
                    if (lx < 0.07f || lx > 0.93f) lum *= 0.85f;
                    if (v < 0.6f)
                    {
                        // label with vertical "title" bars
                        if (lx > 0.16f && lx < 0.84f && fy > 0.52f && fy < 0.88f)
                        {
                            c = Mix(b, new Color(0.9f, 0.86f, 0.74f), 0.82f);
                            float len = 0.12f + 0.2f * Rnd(i, 1, 13);
                            bool bar1 = lx > 0.28f && lx < 0.42f && fy > 0.58f && fy < 0.58f + len;
                            bool bar2 = lx > 0.56f && lx < 0.68f && fy > 0.58f && fy < 0.58f + len * 0.6f;
                            if (bar1 || bar2) c = new Color(0.12f, 0.11f, 0.12f);
                        }
                        else if (fy > 0.08f && fy < 0.16f && lx > 0.25f && lx < 0.75f) c = Mix(b, Color.white, 0.55f);
                    }
                    else
                    {
                        if ((fy > 0.40f && fy < 0.425f) || (fy > 0.46f && fy < 0.475f)) c = new Color(0.85f, 0.70f, 0.30f);
                        else if (fy > 0.70f && fy < 0.76f) c = Mix(b, Color.white, 0.35f);
                    }
                    col[y * W + x] = To32(new Color(c.r * lum, c.g * lum, c.b * lum));
                }
            }
            t = MakeTex(key, W, H, col, false, TextureWrapMode.Clamp);
            cache[key] = t;
            return t;
        }

        /// <summary>UV rect (inset to avoid bleeding) for book strip i.</summary>
        public static Rect BookCell(int i)
        {
            int W = Size, H = Size / 2, strip = W / BookStrips;
            i = Mathf.Abs(i) % BookStrips;
            return new Rect((i * strip + 2f) / W, 3f / H, (strip - 4f) / W, (H - 6f) / H);
        }

        // ------------------------------------------------------------ posters (A-ratio), Clamp
        public static Texture2D Poster(int variant)
        {
            variant = Mathf.Abs(variant) % 2;
            int W = Quality <= 0 ? 192 : 256, H = Mathf.RoundToInt(W * 1.414f);
            string key = "poster" + variant + "_" + W;
            Texture2D t;
            if (TryGet(key, out t)) return t;
            var col = new Color32[W * H];
            int margin = W / 18;
            for (int y = 0; y < H; y++)
            {
                float fy = y / (float)H;
                for (int x = 0; x < W; x++)
                {
                    float fx = x / (float)W;
                    Color c;
                    bool inside = x > margin && x < W - margin && y > margin * 2 && y < H - margin;
                    if (!inside) c = new Color(0.94f, 0.93f, 0.9f);
                    else if (variant == 0) c = PosterSunset(fx, fy, W, H);
                    else c = PosterGeo(fx, fy);
                    // printed-paper noise
                    float n = VN(x * 0.8f, y * 0.8f, 4096, 4096, 3);
                    float l = 0.97f + 0.05f * (n - 0.5f);
                    col[y * W + x] = To32(new Color(c.r * l, c.g * l, c.b * l));
                }
            }
            t = MakeTex(key, W, H, col, false, TextureWrapMode.Clamp);
            cache[key] = t;
            return t;
        }

        static Color PosterSunset(float fx, float fy, int W, int H)
        {
            Color top = new Color(0.16f, 0.09f, 0.36f), mid = new Color(0.78f, 0.24f, 0.48f), low = new Color(1f, 0.62f, 0.26f);
            float g = Mathf.Clamp01((fy - 0.25f) / 0.7f);
            Color sky = g > 0.5f ? Mix(mid, top, (g - 0.5f) * 2f) : Mix(low, mid, g * 2f);
            // sun with retro slits
            float aspect = (float)W / H;
            float dx = (fx - 0.5f) * aspect, dy = fy - 0.52f;
            float d = Mathf.Sqrt(dx * dx + dy * dy);
            if (d < 0.2f)
            {
                bool slit = dy < 0.02f && (Mathf.Repeat(dy * 40f, 1f) < Mathf.Clamp01(0.15f - dy * 1.4f));
                if (!slit) sky = Mix(new Color(1f, 0.92f, 0.5f), new Color(1f, 0.55f, 0.3f), (0.2f - d) < 0.1f ? (0.1f - (0.2f - d)) * 5f * 0.5f : 0f);
            }
            float ridge = 0.30f + 0.07f * Mathf.Sin(fx * 9f) + 0.04f * Mathf.Sin(fx * 23f + 1f);
            if (fy < ridge) sky = Mix(new Color(0.20f, 0.08f, 0.28f), new Color(0.08f, 0.04f, 0.16f), (ridge - fy) * 4f);
            // title lines
            if (fy < 0.12f && fy > 0.07f && fx > 0.22f && fx < 0.78f && Mathf.Repeat(fx * 30f, 1f) < 0.7f) sky = new Color(0.95f, 0.9f, 0.8f);
            return sky;
        }

        static Color PosterGeo(float fx, float fy)
        {
            Color bg = new Color(0.93f, 0.89f, 0.80f);
            Color[] pal = { new Color(0.16f, 0.45f, 0.48f), new Color(0.74f, 0.33f, 0.20f), new Color(0.85f, 0.65f, 0.22f), new Color(0.14f, 0.20f, 0.38f) };
            float gx = fx * 3f, gy = (fy - 0.12f) / 0.88f * 4f;
            if (gy < 0f) return new Color(0.12f, 0.12f, 0.14f);
            int ci = Mathf.Clamp(Mathf.FloorToInt(gx), 0, 2), cj = Mathf.Clamp(Mathf.FloorToInt(gy), 0, 3);
            float lx = gx - ci - 0.5f, ly = gy - cj - 0.5f;
            int type = Mathf.FloorToInt(Rnd(ci, cj, 5) * 4f);
            Color pc = pal[Mathf.FloorToInt(Rnd(ci, cj, 8) * 4f) % 4];
            float r = Mathf.Sqrt(lx * lx + ly * ly);
            switch (type)
            {
                case 0: return r < 0.38f ? pc : bg;
                case 1: return (ly > 0f && r < 0.4f) ? pc : bg;
                case 2: return (Mathf.Abs(lx) < 0.32f && Mathf.Abs(ly) < 0.32f) ? pc : bg;
                default: return (r < 0.4f && r > 0.22f) ? pc : bg;
            }
        }

        // ------------------------------------------------------------ laptop screen + keyboard
        public static Texture2D ScreenTex()
        {
            int W = 256, H = 160;
            string key = "screen";
            Texture2D t;
            if (TryGet(key, out t)) return t;
            var col = new Color32[W * H];
            for (int y = 0; y < H; y++)
            {
                float fy = y / (float)H;
                for (int x = 0; x < W; x++)
                {
                    Color c = Mix(new Color(0.08f, 0.10f, 0.20f), new Color(0.20f, 0.12f, 0.30f), fy);
                    if (x < 36) c = new Color(0.06f, 0.07f, 0.13f);
                    else if (y > H - 10) c = new Color(0.16f, 0.18f, 0.28f);
                    else if (y < 8) c = new Color(0.10f, 0.12f, 0.20f);
                    else
                    {
                        int line = y / 7;
                        float v = y % 7;
                        if (v < 3.6f && x > 44)
                        {
                            int indent = Mathf.FloorToInt(Rnd(line, 1, 3) * 4f) * 10;
                            float len = 20f + Rnd(line, 2, 3) * 120f;
                            float xx = x - 48 - indent;
                            if (xx > 0 && xx < len)
                            {
                                float k = Rnd(line, Mathf.FloorToInt(xx / 22f), 4);
                                c = k < 0.3f ? new Color(0.45f, 0.65f, 0.95f) : (k < 0.6f ? new Color(0.95f, 0.65f, 0.40f) : (k < 0.8f ? new Color(0.55f, 0.85f, 0.6f) : new Color(0.75f, 0.78f, 0.85f)));
                            }
                        }
                    }
                    col[y * W + x] = To32(c);
                }
            }
            t = MakeTex(key, W, H, col, false, TextureWrapMode.Clamp);
            cache[key] = t;
            return t;
        }

        public static Texture2D KeyboardTex()
        {
            int W = 128, H = 64;
            string key = "keyboard";
            Texture2D t;
            if (TryGet(key, out t)) return t;
            var col = new Color32[W * H];
            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    Color c = new Color(0.07f, 0.07f, 0.08f);
                    if (y >= 24 && y < 62 && x >= 3 && x < W - 3)
                    {
                        float kx = (x - 3) / ((W - 6) / 14f), ky = (y - 24) / (38f / 5f);
                        float fx = kx - Mathf.Floor(kx), fy = ky - Mathf.Floor(ky);
                        if (fx > 0.1f && fx < 0.9f && fy > 0.1f && fy < 0.88f) c = new Color(0.17f, 0.17f, 0.19f);
                    }
                    else if (y >= 3 && y < 20 && x > 40 && x < 88) c = new Color(0.10f, 0.10f, 0.11f);
                    col[y * W + x] = To32(c);
                }
            }
            t = MakeTex(key, W, H, col, false, TextureWrapMode.Clamp);
            cache[key] = t;
            return t;
        }

        // ------------------------------------------------------------ sky behind the window (quad 12 m x 4.8 m)
        /// <summary>time = day | sunset | night. disc = (u,v) of the sun/moon on the texture (ignored for day).</summary>
        public static Texture2D Sky(string time, Vector2 disc)
        {
            int W = Quality <= 0 ? 256 : 512, H = W / 2;
            string key = "sky_" + time + "_" + W;
            Texture2D t;
            if (TryGet(key, out t)) return t;
            bool night = time == "night", sunset = time == "sunset";
            var col = new Color32[W * H];
            for (int y = 0; y < H; y++)
            {
                float v = y / (float)H;
                for (int x = 0; x < W; x++)
                {
                    float u = x / (float)W;
                    Color c;
                    if (night)
                    {
                        c = Mix(new Color(0.05f, 0.07f, 0.16f), new Color(0.008f, 0.012f, 0.05f), (v - 0.2f) / 0.6f);
                        if (v > 0.3f && Rnd(x, y, 99) > 0.9975f) { float b = 0.4f + 0.6f * Rnd(x, y, 98); c += new Color(b, b, b * 1.05f); }
                    }
                    else if (sunset)
                    {
                        c = v < 0.38f ? Mix(new Color(1f, 0.70f, 0.30f), new Color(0.95f, 0.50f, 0.30f), (v - 0.2f) / 0.18f)
                                      : Mix(new Color(0.95f, 0.50f, 0.30f), new Color(0.14f, 0.15f, 0.40f), (v - 0.38f) / 0.5f);
                    }
                    else
                    {
                        c = Mix(new Color(0.80f, 0.91f, 1.0f), new Color(0.28f, 0.54f, 0.95f), (v - 0.2f) / 0.55f);
                    }
                    if (!night)
                    {
                        float cl = FBM(u, v, 6, 3, 4, 555);
                        float m = Mathf.SmoothStep(0.52f, 0.78f, cl) * Mathf.Clamp01((v - 0.28f) * 6f);
                        Color cc = sunset ? new Color(1f, 0.62f, 0.45f) : new Color(1f, 1f, 1f);
                        c = Mix(c, cc, m * (sunset ? 0.55f : 0.85f));
                    }
                    if (night || sunset)
                    {
                        float dxm = (u - disc.x) * 8f, dym = (v - disc.y) * 4f;
                        float d = Mathf.Sqrt(dxm * dxm + dym * dym);
                        float rad = night ? 0.24f : 0.30f;
                        if (d < rad)
                        {
                            if (night)
                            {
                                float cr = 0.9f - 0.18f * FBM(u, v, 24, 12, 3, 700);
                                c = new Color(cr, cr * 1.02f, cr * 1.1f);
                            }
                            else c = new Color(1f, 0.93f, 0.65f);
                        }
                        else
                        {
                            float glow = Mathf.Exp(-(d - rad) * (night ? 2.2f : 1.4f));
                            Color gc = night ? new Color(0.25f, 0.32f, 0.55f) : new Color(1f, 0.55f, 0.2f);
                            c += gc * glow * (night ? 0.35f : 0.6f);
                        }
                    }
                    // skyline of campus buildings
                    int bi = Mathf.FloorToInt(u * 26f);
                    float bh = 0.17f + 0.14f * Rnd(bi, 1, 5);
                    if (v < bh)
                    {
                        Color bc = night ? new Color(0.018f, 0.022f, 0.05f) : (sunset ? new Color(0.20f, 0.12f, 0.17f) : new Color(0.50f, 0.57f, 0.66f));
                        if (v < bh - 0.012f)
                        {
                            float wx = (u * 26f * 6f), wy = v * 60f;
                            bool win = Mathf.Repeat(wx, 1f) > 0.3f && Mathf.Repeat(wx, 1f) < 0.7f && Mathf.Repeat(wy, 1f) > 0.3f && Mathf.Repeat(wy, 1f) < 0.7f;
                            if (win && Rnd(Mathf.FloorToInt(wx), Mathf.FloorToInt(wy) + bi * 50, 6) > (night ? 0.55f : 0.8f))
                                bc = night ? new Color(1f, 0.80f, 0.42f) : (sunset ? new Color(1f, 0.75f, 0.4f) : bc * 1.12f);
                        }
                        c = bc;
                    }
                    if (v < 0.05f) c = night ? new Color(0.01f, 0.012f, 0.025f) : (sunset ? new Color(0.12f, 0.07f, 0.10f) : new Color(0.32f, 0.40f, 0.30f));
                    col[y * W + x] = To32(c);
                }
            }
            t = MakeTex(key, W, H, col, false, TextureWrapMode.Clamp);
            cache[key] = t;
            return t;
        }
    }
}
