// [cut-in 2026-11-12] Full-frame 2D picture ("panel") over the 3D shot, with movie-style 2D effects: the moment the film
// cuts to a drawn still (a hug, a confession, a shock) and back. Lives under the OverlayUI canvas (drawn after the shot's
// post-processing, BELOW captions / titles / fade). Everything is a pure function of the State Director passes each frame
// (no Update, no random), so paused preview, scrubbing and export show the same picture.
// Effects ("fx"): speed_lines (white) · focus_lines (black manga) · sparkles · hearts · petals · dust · rays · glow ·
// vignette · screentone. Procedural textures are made once (no asset files).
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace PolyApp
{
    public class CutInLayer : MonoBehaviour
    {
        public class State
        {
            public Texture2D tex;
            public float alpha = 1;          // whole layer
            public float zoom = 1, x, y;     // Ken Burns window: zoom >= 1, x / y = -0.5..0.5 of the free room
            public float scale = 1;          // breathing / zoom-in transition (scales the picture rect)
            public Vector2 offset;           // shake + slide, fraction of the canvas (x of width, y of height)
            public float wipe = 1;           // 0..1 revealed from the left
            public float flash;              // white over everything 0..1
            public float letterbox;          // 0..1 bars in
            public bool comic;               // paper border + black outline
            public Color tint = Color.white;
            public float lt;                 // seconds since the panel started (effects)
            public float fxAlpha = 1;        // effects fade with the panel
            public List<string> fx = new List<string>();
            public Color fxColor = new Color(1f, .55f, .75f);
            public int seed;
        }

        RectTransform root, frameRt, panelRt;
        RawImage bg, border, panel, rays, lines, tone, glow, vignette, flash, barTop, barBot;
        readonly List<RawImage> parts = new List<RawImage>();
        Material mat; int layer;

        public static CutInLayer Create(Transform canvas, Material mat, int layer)
        {
            var go = new GameObject("CutIn", typeof(RectTransform));
            go.transform.SetParent(canvas, false);
            go.transform.SetAsFirstSibling();   // under captions, titles, credits and the fade
            var c = go.AddComponent<CutInLayer>();
            c.mat = mat; c.layer = layer; c.Build();
            return c;
        }

        RawImage Img(string name, Transform parent, Color col, Texture tex = null)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
            go.layer = layer;
            go.transform.SetParent(parent, false);
            var r = go.GetComponent<RawImage>();
            r.color = col; r.texture = tex; r.raycastTarget = false;
            if (mat != null) r.material = mat;
            Stretch(r.rectTransform);
            return r;
        }

        static void Stretch(RectTransform rt) { rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero; rt.pivot = new Vector2(.5f, .5f); }

        void Build()
        {
            gameObject.layer = layer;
            root = (RectTransform)transform; Stretch(root);
            bg = Img("Back", root, Color.black);
            var fr = new GameObject("Frame", typeof(RectTransform)); fr.layer = layer; fr.transform.SetParent(root, false);
            frameRt = (RectTransform)fr.transform; Stretch(frameRt);
            border = Img("Border", frameRt, Color.black);
            panel = Img("Picture", frameRt, Color.white);
            panelRt = panel.rectTransform;
            rays = Img("Rays", root, new Color(1f, .93f, .75f, 0), RaysTex);
            glow = Img("Glow", root, new Color(1f, .95f, .85f, 0), GlowTex);
            tone = Img("Screentone", root, new Color(0, 0, 0, 0), DotTex);
            lines = Img("Lines", root, new Color(1, 1, 1, 0), LinesTex(0));
            for (int i = 0; i < 40; i++) { var p = Img("Fx" + i, root, new Color(1, 1, 1, 0), StarTex); p.rectTransform.anchorMin = p.rectTransform.anchorMax = new Vector2(.5f, .5f); parts.Add(p); }
            vignette = Img("Vignette", root, new Color(0, 0, 0, 0), VignetteTex);
            barTop = Img("BarTop", root, Color.black); barBot = Img("BarBottom", root, Color.black);
            flash = Img("Flash", root, new Color(1, 1, 1, 0));
            gameObject.SetActive(false);
        }

        public void Hide() { if (gameObject.activeSelf) gameObject.SetActive(false); }

        static bool Has(State s, string k) => s.fx != null && s.fx.Contains(k);
        static float Hash(int i, int k) { uint h = (uint)(i * 374761393 + k * 668265263); h = (h ^ (h >> 13)) * 1274126177u; h ^= h >> 16; return (h & 0xFFFFFF) / 16777216f; }

        public void Draw(State s)
        {
            if (s == null || s.tex == null || s.alpha <= 0.001f) { Hide(); return; }
            if (!gameObject.activeSelf) gameObject.SetActive(true);
            transform.SetAsFirstSibling();
            var cr = ((RectTransform)transform.parent).rect; float rw = Mathf.Max(1, cr.width), rh = Mathf.Max(1, cr.height);
            float a = Mathf.Clamp01(s.alpha);

            // background + optional comic frame
            bg.color = s.comic ? new Color(.97f, .95f, .9f, a) : new Color(0, 0, 0, a);
            float inset = s.comic ? 0.045f : 0f;
            frameRt.anchorMin = Vector2.zero; frameRt.anchorMax = Vector2.one;
            frameRt.offsetMin = new Vector2(rw * inset, rh * inset); frameRt.offsetMax = new Vector2(-rw * inset, -rh * inset);
            frameRt.anchoredPosition = new Vector2(s.offset.x * rw, s.offset.y * rh);
            frameRt.localScale = new Vector3(s.scale, s.scale, 1);
            border.enabled = s.comic;
            if (s.comic) { var b = border.rectTransform; b.offsetMin = new Vector2(-6, -6); b.offsetMax = new Vector2(6, 6); border.color = new Color(0, 0, 0, a); }

            // picture: cover the frame, then the Ken Burns window, then the wipe
            float fw = rw * (1 - 2 * inset), fh = rh * (1 - 2 * inset);
            float ta = s.tex.width / (float)Mathf.Max(1, s.tex.height), fa = fw / fh;
            float uw = ta > fa ? fa / ta : 1f, uh = ta > fa ? 1f : ta / fa;
            float z = Mathf.Max(1f, s.zoom); uw /= z; uh /= z;
            float cx = 0.5f + Mathf.Clamp(s.x, -0.5f, 0.5f) * (1 - uw), cy = 0.5f + Mathf.Clamp(s.y, -0.5f, 0.5f) * (1 - uh);
            float wp = Mathf.Clamp01(s.wipe);
            panelRt.anchorMin = Vector2.zero; panelRt.anchorMax = new Vector2(wp, 1); panelRt.offsetMin = panelRt.offsetMax = Vector2.zero;
            panel.texture = s.tex;
            panel.uvRect = new Rect(cx - uw / 2, cy - uh / 2, uw * wp, uh);
            panel.color = new Color(s.tint.r, s.tint.g, s.tint.b, a);

            float fa2 = a * Mathf.Clamp01(s.fxAlpha), lt = s.lt;

            // rays: a slow sunburst behind the light (square, larger than the frame)
            bool hasRays = Has(s, "rays");
            rays.enabled = hasRays;
            if (hasRays)
            {
                var r = rays.rectTransform; r.anchorMin = r.anchorMax = new Vector2(.5f, .62f);
                float d = Mathf.Max(rw, rh) * 1.7f; r.sizeDelta = new Vector2(d, d); r.localRotation = Quaternion.Euler(0, 0, lt * 5f);
                rays.color = new Color(1f, .93f, .78f, 0.22f * fa2);
            }
            glow.enabled = Has(s, "glow");
            if (glow.enabled) glow.color = new Color(1f, .95f, .86f, (0.26f + 0.04f * Mathf.Sin(lt * 1.4f)) * fa2);

            // speed / focus lines: two drawings swapped 12 times a second, like hand-drawn anime
            bool sp = Has(s, "speed_lines"), fo = Has(s, "focus_lines");
            lines.enabled = sp || fo;
            if (lines.enabled)
            {
                lines.texture = LinesTex(Mathf.FloorToInt(lt * 12f) & 1);
                var r = lines.rectTransform; r.anchorMin = r.anchorMax = new Vector2(.5f, .5f);
                float d = Mathf.Sqrt(rw * rw + rh * rh) * 1.05f; r.sizeDelta = new Vector2(d, d);
                lines.color = fo ? new Color(0, 0, 0, 0.85f * fa2) : new Color(1, 1, 1, 0.8f * fa2);
            }
            tone.enabled = Has(s, "screentone");
            if (tone.enabled) { tone.color = new Color(0, 0, 0, 0.16f * fa2); tone.uvRect = new Rect(0, 0, rw / 9f, rh / 9f); }

            // particles
            string kind = Has(s, "hearts") ? "hearts" : Has(s, "petals") ? "petals" : Has(s, "sparkles") ? "sparkles" : Has(s, "dust") ? "dust" : null;
            bool sparkleToo = kind != "sparkles" && Has(s, "sparkles");
            int n = kind == null ? 0 : kind == "dust" ? 30 : kind == "sparkles" ? 22 : 18;
            int m = sparkleToo ? 12 : 0;
            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                string k = i < n ? kind : (i < n + m ? "sparkles" : null);
                if (k == null) { p.enabled = false; continue; }
                p.enabled = true;
                int id = i + s.seed * 97;
                float h0 = Hash(id, 1), h1 = Hash(id, 2), h2 = Hash(id, 3), h3 = Hash(id, 4);
                float px, py, size, al, rot = 0; Color col;
                switch (k)
                {
                    case "hearts":
                        py = Mathf.Repeat(h1 + lt * (0.05f + 0.05f * h2), 1.15f) - 0.07f; px = h0 + 0.025f * Mathf.Sin(lt * 1.3f + h3 * 6.28f);
                        size = (0.035f + 0.035f * h2) * rh; al = Mathf.Clamp01(Mathf.Min(py * 5f, (1.05f - py) * 4f)) * 0.85f; rot = 12f * Mathf.Sin(lt * 1.7f + h3 * 6f);
                        col = s.fxColor; p.texture = HeartTex; break;
                    case "petals":
                        py = 1.07f - Mathf.Repeat(h1 + lt * (0.05f + 0.04f * h2), 1.15f); px = Mathf.Repeat(h0 + lt * 0.02f + 0.04f * Mathf.Sin(lt * 0.9f + h3 * 6.28f), 1f);
                        size = (0.022f + 0.02f * h2) * rh; al = Mathf.Clamp01(Mathf.Min((1.05f - py) * 5f, py * 5f)) * 0.9f; rot = lt * (60f + 80f * h3) + h0 * 360f;
                        col = s.fxColor; p.texture = PetalTex; break;
                    case "dust":
                        py = Mathf.Repeat(h1 + lt * 0.012f * (0.5f + h2), 1f); px = h0 + 0.015f * Mathf.Sin(lt * 0.6f + h3 * 6.28f);
                        size = (0.004f + 0.008f * h2) * rh; al = (0.25f + 0.45f * Mathf.Abs(Mathf.Sin(lt * 0.8f + h3 * 6.28f)));
                        col = new Color(1f, .96f, .85f); p.texture = SoftDotTex; break;
                    default: // sparkles: fixed spots that twinkle
                        px = 0.05f + 0.9f * h0; py = 0.08f + 0.84f * h1;
                        float tw = Mathf.Max(0, Mathf.Sin(lt * (2f + 2f * h2) + h3 * 6.28f)); tw = tw * tw * tw;
                        size = (0.03f + 0.05f * h2) * rh * (0.6f + 0.4f * tw); al = tw; rot = lt * 40f * (h3 - 0.5f);
                        col = new Color(1f, .97f, .85f); p.texture = StarTex; break;
                }
                var pr = p.rectTransform; pr.anchorMin = pr.anchorMax = new Vector2(px, py); pr.sizeDelta = new Vector2(size, size);
                pr.anchoredPosition = Vector2.zero; pr.localRotation = Quaternion.Euler(0, 0, rot);
                p.color = new Color(col.r, col.g, col.b, al * fa2);
            }

            vignette.enabled = Has(s, "vignette");
            if (vignette.enabled) vignette.color = new Color(0, 0, 0, 0.75f * a);

            float lb = Mathf.Clamp01(s.letterbox) * 0.11f;
            barTop.enabled = barBot.enabled = lb > 0.0005f;
            if (lb > 0)
            {
                var t = barTop.rectTransform; t.anchorMin = new Vector2(0, 1 - lb); t.anchorMax = Vector2.one; t.offsetMin = t.offsetMax = Vector2.zero;
                var b = barBot.rectTransform; b.anchorMin = Vector2.zero; b.anchorMax = new Vector2(1, lb); b.offsetMin = b.offsetMax = Vector2.zero;
                barTop.color = barBot.color = new Color(0, 0, 0, a);
            }
            flash.enabled = s.flash > 0.001f;
            if (flash.enabled) flash.color = new Color(1, 1, 1, Mathf.Clamp01(s.flash));
        }

        // ------------------------------------------------------------------ procedural textures (made once)
        static Texture2D Make(int w, int h, System.Func<float, float, Color> f, bool repeat = false)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            var px = new Color[w * h];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) px[y * w + x] = f((x + .5f) / w * 2 - 1, (y + .5f) / h * 2 - 1);
            t.SetPixels(px); t.Apply(false, true);
            return t;
        }
        static Texture2D starTex, heartTex, petalTex, softTex, dotTex, vigTex, glowTex, raysTex; static Texture2D[] linesTex = new Texture2D[2];

        static Texture2D StarTex => starTex ? starTex : starTex = Make(64, 64, (x, y) =>
        {
            float ax = Mathf.Abs(x), ay = Mathf.Abs(y);
            float cross = Mathf.Max(Mathf.Clamp01(1 - ax / (0.09f + 0.9f * (1 - ay) * 0.06f) ) * (1 - ay), Mathf.Clamp01(1 - ay / (0.09f + 0.9f * (1 - ax) * 0.06f)) * (1 - ax));
            float core = Mathf.Clamp01(1 - Mathf.Sqrt(x * x + y * y) / 0.35f);
            return new Color(1, 1, 1, Mathf.Clamp01(cross * 1.4f + core * core));
        });
        static Texture2D HeartTex => heartTex ? heartTex : heartTex = Make(64, 64, (x, y) =>
        {
            float X = x * 1.25f, Y = y * 1.25f + 0.25f;
            float v = Mathf.Pow(X * X + Y * Y - 1, 3) - X * X * Y * Y * Y;   // the heart curve
            return new Color(1, 1, 1, Mathf.Clamp01(-v * 30f));
        });
        static Texture2D PetalTex => petalTex ? petalTex : petalTex = Make(48, 48, (x, y) =>
        {
            float d = (x * x) / 0.35f + (y * y) / 0.9f;
            float notch = Mathf.Clamp01(1 - (Mathf.Abs(x) * 6f + (1 - y) * 3f)) * (y > 0.6f ? 1 : 0);
            return new Color(1, 1, 1, Mathf.Clamp01((1 - d) * 4f) * (1 - notch) * (0.85f + 0.15f * y));
        });
        static Texture2D SoftDotTex => softTex ? softTex : softTex = Make(32, 32, (x, y) => { float r = Mathf.Sqrt(x * x + y * y); float a = Mathf.Clamp01(1 - r); return new Color(1, 1, 1, a * a); });
        static Texture2D DotTex => dotTex ? dotTex : dotTex = Make(16, 16, (x, y) => new Color(0, 0, 0, Mathf.Clamp01((0.55f - Mathf.Sqrt(x * x + y * y)) * 6f)), true);
        static Texture2D VignetteTex => vigTex ? vigTex : vigTex = Make(128, 128, (x, y) => { float r = Mathf.Sqrt(x * x * 0.8f + y * y * 1.1f); return new Color(0, 0, 0, Mathf.Clamp01((r - 0.55f) / 0.75f)); });
        static Texture2D GlowTex => glowTex ? glowTex : glowTex = Make(128, 128, (x, y) => { float r = Mathf.Sqrt(x * x + (y - 0.15f) * (y - 0.15f)); float a = Mathf.Clamp01(1 - r / 1.1f); return new Color(1, 1, 1, a * a); });
        static Texture2D RaysTex => raysTex ? raysTex : raysTex = Make(256, 256, (x, y) =>
        {
            float r = Mathf.Sqrt(x * x + y * y), ang = Mathf.Atan2(y, x);
            float beam = Mathf.Pow(Mathf.Abs(Mathf.Sin(ang * 9f)), 6f);
            return new Color(1, 1, 1, beam * Mathf.Clamp01(1 - r) * Mathf.Clamp01(r * 3f));
        });
        static Texture2D LinesTex(int v)
        {
            if (linesTex[v]) return linesTex[v];
            const int N = 150; var w = new float[N]; var len = new float[N];
            for (int i = 0; i < N; i++) { w[i] = 0.004f + 0.012f * Hash(i, 11 + v * 7); len[i] = 0.42f + 0.33f * Hash(i, 23 + v * 5); }
            return linesTex[v] = Make(512, 512, (x, y) =>
            {
                float r = Mathf.Sqrt(x * x + y * y), ang = (Mathf.Atan2(y, x) / (2 * Mathf.PI) + 1f) % 1f;
                int i = Mathf.FloorToInt(ang * N) % N; float c = (ang * N) % 1f - 0.5f;
                float wd = w[i] * N * (r * 1.4f);                                  // wedge: thin at the centre, thick at the edge
                float on = Mathf.Clamp01((wd * 0.5f - Mathf.Abs(c)) * 8f) * (Hash(i, 31 + v) > 0.35f ? 1 : 0);
                float fade = Mathf.Clamp01((r - len[i]) * 5f);                       // empty middle, lines start at different radii
                return new Color(1, 1, 1, on * fade);
            });
        }
    }
}
