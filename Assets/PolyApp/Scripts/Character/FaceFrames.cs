// Pre-painted face frames (faceframes.json): a working face texture built from `base`, into which the chosen mood frame
// (cropped to `rect`) and an optional talk mouth (cropped to `mouthRect`, alpha blended) are pasted.
// Frame choice is a pure function of (mood, talk, t, seed). Frame PNGs are decoded lazily, once.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public class FaceFrames
    {
        class Frame
        {
            public string name, data; // data = data-URL until decoded
            public Color32[] px;      // Unity row order (row 0 = bottom)
            public int w, h;
            public Func<Color32[]> gen; public bool isMouth;   // [pixel face] drawn on demand from PixelFace (no PNG)
        }

        // [pixel face] faceframes.json "pixelface" block: frames are drawn at run time (PixelFace.cs), so the Face tuner can
        // change size / place / tilt / colours live. Kits without the block load their PNG frames exactly as before.
        public PixelFace Pixel { get; private set; }
        public string SourcePath;     // faceframes.json this face came from (set by PolyCharacter; the tuner saves into it)
        RectInt pixRect, pixMouth;    // image coords (y down)
        // [face tuner] while the tuner is open it drives this face itself (mood / talk / blink preview on the real clock)
        public bool Tuning; public string TuneMood = "neutral"; public bool TuneTalk, TuneBlink = true, TuneGlance = true;

        class Mood
        {
            public Frame normal, blink;
            public Frame[] cycle;     // animated (cry tears, joy giggle) at 8 fps
            public bool glances;      // neutral: small idle glances
            public Frame[] boil;      // [eye boil] "<mood>_boil_1..9": hand-drawn wobble variants cycled with the open frame
        }

        public string MaterialName { get; private set; }
        public Texture2D Texture { get; private set; }

        int size;
        float boilFps = 8f;    // [eye boil] faceframes.json "boilFps"
        RectInt rect;          // Unity pixel coords (y from bottom)
        RectInt mouth;         // relative to rect, Unity row order
        readonly Dictionary<string, Frame> frames = new Dictionary<string, Frame>(StringComparer.Ordinal);
        readonly Dictionary<string, Mood> moods = new Dictionary<string, Mood>(StringComparer.OrdinalIgnoreCase);
        readonly Frame[] mouths = new Frame[4];
        int mouthCount;
        readonly Frame[,] glance = new Frame[7, 5]; // x -3..3, y -2..2 (+y = up)
        Mood neutral;
        Color32[] work;
        Texture2D decodeTmp;
        Frame curFrame;
        int curMouth = -2;
        // [blush overlay] faceframes.json "overlays": {"blush": RGBA frame, transparent except the cheeks}. Laid over WHATEVER
        // frame shows (angry, sad, crying ... + blush), Blush = 0..1 strength (set every frame by PolyCharacter).
        readonly Dictionary<string, Frame> overlays = new Dictionary<string, Frame>(StringComparer.Ordinal);
        public float Blush;
        int curBlush = -1;
        public bool HasOverlay(string n) => overlays.ContainsKey(n);

        public static FaceFrames Load(string json)
        {
            var d = Json.Parse(json) as Dictionary<string, object>;
            if (d == null) throw new Exception("faceframes.json: bad JSON");
            var f = new FaceFrames();
            f.MaterialName = d.S("material", "Face");
            f.size = d.I("size", 1024);
            f.boilFps = Mathf.Clamp(d.F("boilFps", 8f), 1f, 24f);   // [eye boil]
            if (d.O("pixelface") is Dictionary<string, object> pfb)   // [pixel face]
            {
                f.decodeTmp = new Texture2D(2, 2, TextureFormat.RGBA32, false, false) { name = "FaceDecode" };
                f.InitPixel(pfb);
                return f;
            }
            var r = JsonExt.Floats(d.Get("rect"));
            var mr = JsonExt.Floats(d.Get("mouthRect"));
            if (r == null || r.Length < 4) throw new Exception("faceframes.json: no rect");
            int rx = (int)r[0], ry = (int)r[1], rw = (int)r[2], rh = (int)r[3];
            f.rect = new RectInt(rx, f.size - ry - rh, rw, rh);
            if (mr != null && mr.Length >= 4)
            {
                int mx = (int)mr[0], my = (int)mr[1], mw = (int)mr[2], mh = (int)mr[3];
                f.mouth = new RectInt(mx - rx, rh - (my - ry) - mh, mw, mh);
            }
            f.work = new Color32[rw * rh];

            f.decodeTmp = new Texture2D(2, 2, TextureFormat.RGBA32, false, false) { name = "FaceDecode" };

            // working texture from base
            var baseUrl = d.S("base");
            var tex = new Texture2D(f.size, f.size, TextureFormat.RGBA32, false, false) { name = "Face_" + f.MaterialName }; // no mips (seam bleed + faster updates)
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 2;
            if (baseUrl != null && f.DecodeUrl(baseUrl, out var bpx, out int bw, out int bh) && bw == f.size && bh == f.size)
                tex.SetPixels32(bpx);
            else
            {
                var fill = new Color32[f.size * f.size];
                for (int i = 0; i < fill.Length; i++) fill[i] = new Color32(255, 220, 200, 255);
                tex.SetPixels32(fill);
            }
            tex.Apply(true, false);
            f.Texture = tex;

            var fr = d.O("frames");
            if (fr != null)
                foreach (var kv in fr)
                    if (kv.Value is string s) f.frames[kv.Key] = new Frame { name = kv.Key, data = s };
            var ovl = d.O("overlays");
            if (ovl != null)
                foreach (var kv in ovl)
                    if (kv.Value is string s) f.overlays[kv.Key] = new Frame { name = kv.Key, data = s };
            var mo = d.O("mouths");
            if (mo != null)
                for (int i = 0; i < 4; i++)
                    if (mo.Get(i.ToString()) is string s) { f.mouths[i] = new Frame { name = "mouth" + i, data = s }; f.mouthCount = i + 1; }

            f.BuildMoods();
            return f;
        }

        // ---------------- [pixel face] ----------------
        void InitPixel(Dictionary<string, object> b)
        {
            Pixel = new PixelFace(b, size, url => url != null && DecodeUrl(url, out var px, out int w, out int h) ? (px, w, h) : ((Color32[])null, 0, 0));
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, false) { name = "Face_" + MaterialName };
            tex.wrapMode = TextureWrapMode.Clamp; tex.filterMode = FilterMode.Trilinear; tex.anisoLevel = 2;
            tex.SetPixels32(Pixel.basePx); tex.Apply(true, false);
            Texture = tex;
            foreach (var m in Pixel.MoodNames)
            {
                string mm = m;
                AddGen(mm, () => Pixel.RenderFrame(mm, "open", null, pixRect));
                AddGen(mm + "_blink", () => Pixel.RenderFrame(mm, "blink", null, pixRect));
                AddGen(mm + "_closed", () => Pixel.RenderFrame(mm, "closed", null, pixRect));
                foreach (var bs in Pixel.BoilStates(mm)) { string bst = bs; AddGen(mm + "_boil_" + bst.Substring(4), () => Pixel.RenderFrame(mm, bst, null, pixRect)); }   // [image eyes boil]
            }
            AddGen("closed", () => Pixel.RenderFrame("neutral", "closed", null, pixRect));
            foreach (var k in Pixel.GlanceKeys)
            {
                var p = k.Split('_'); if (p.Length != 2 || !int.TryParse(p[0], out int gx) || !int.TryParse(p[1], out int gy)) continue;
                var g = new Vector2Int(gx, gy);
                AddGen("neutral_g" + gx + "_" + gy, () => Pixel.RenderFrame("neutral", "open", g, pixRect));
            }
            for (int i = 0; i < 4; i++) { int ti = i; mouths[i] = new Frame { name = "mouth" + i, gen = () => Pixel.RenderMouth(ti, pixMouth), isMouth = true }; }
            mouthCount = 4;
            PixelLayout();
            BuildMoods();
        }
        void AddGen(string n, Func<Color32[]> g) => frames[n] = new Frame { name = n, gen = g };

        void PixelLayout()
        {
            Pixel.Rects(out pixRect, out pixMouth);
            rect = new RectInt(pixRect.x, size - pixRect.y - pixRect.height, pixRect.width, pixRect.height);
            mouth = new RectInt(pixMouth.x - pixRect.x, pixRect.height - (pixMouth.y - pixRect.y) - pixMouth.height, pixMouth.width, pixMouth.height);
            work = new Color32[pixRect.width * pixRect.height];
        }

        /// <summary>[pixel face] Call after changing Pixel's settings: re-lays out the face and redraws it on the next update.</summary>
        public void PixelChanged()
        {
            if (Pixel == null || Texture == null) return;
            Texture.SetPixels32(Pixel.basePx);           // the old rect may have been bigger: start from clean skin
            PixelLayout();
            foreach (var fr in frames.Values) if (fr.gen != null) { fr.px = null; }
            for (int i = 0; i < 4; i++) if (mouths[i] != null && mouths[i].gen != null) mouths[i].px = null;
            Invalidate();
        }

        /// <summary>[face tuner] One preview frame on the tuner's own clock (mood, blink, glances, talking from the tuner's switches).</summary>
        public void TuneTick(float t)
        {
            var m = M(TuneMood);
            float b = TuneBlink ? BlinkAmount(t, 0) : 0f;
            Frame fr = null;
            if (b > 0.2f) fr = BlinkFrame(m, b);
            if (fr == null) fr = TuneGlance ? Open(m, t, 0, false) : m.normal;
            float talk = TuneTalk ? Mathf.Max(0f, .55f + .45f * Mathf.Sin(t * 7.3f) * Mathf.Sin(t * 2.1f + 1f)) : 0f;
            Apply(fr, talk, t, 0);
        }

        Frame F(string n) => n != null && frames.TryGetValue(n, out var fr) ? fr : null;

        void BuildMoods()
        {
            foreach (var kv in frames)
            {
                string n = kv.Key;
                if (n.EndsWith("_blink", StringComparison.Ordinal) || n.Contains("_g") || n.Contains("_tears_") || n.Contains("_giggle_") || n.Contains("_boil_") || n.EndsWith("_closed", StringComparison.Ordinal)) continue;
                moods[n] = new Mood { normal = kv.Value, blink = F(n + "_blink") ?? kv.Value, boil = Cycle(n + "_boil_") };
            }
            if (!moods.TryGetValue("neutral", out neutral))
            {
                Frame any = null;
                foreach (var kv in frames) { any = kv.Value; break; }
                neutral = new Mood { normal = any, blink = any };
                moods["neutral"] = neutral;
            }
            neutral.glances = true;
            for (int x = -3; x <= 3; x++)
                for (int y = -2; y <= 2; y++)
                    glance[x + 3, y + 2] = F("neutral_g" + x + "_" + y);

            if (moods.TryGetValue("cry", out var cry)) cry.cycle = Cycle("cry_tears_");
            if (moods.TryGetValue("joy", out var joy)) joy.cycle = Cycle("joy_giggle_");

            // thinking = neutral glance up
            var up = glance[4, 4] ?? glance[3, 4] ?? neutral.normal;
            moods["thinking"] = new Mood { normal = up, blink = neutral.blink };

            Alias("laugh", "joy"); Alias("mad", "angry"); Alias("scared", "surprised"); Alias("blush", "shy");
            Alias("nervous", "awkward"); Alias("cool", "smug"); Alias("calm", "sleepy"); Alias("cat", "teasing");
            Alias("sparkle", "excited");
            // names Noa's face has that other kits may lack (only added when missing; Noa is unchanged)
            Alias("smile", "happy"); Alias("grin", "happy"); Alias("dizzy", "confused"); Alias("pout", "annoyed"); Alias("pout", "sad");
            // [rbx moods] names of the extra Roblox default-face moods (rbx_face_extra.py); only added when the kit has them
            Alias("horrified", "shocked"); Alias("terrified", "shocked"); Alias("pupils", "shocked"); Alias("panic", "shocked");
            Alias("gritted", "grit"); Alias("teeth", "grit"); Alias("clench", "grit"); Alias("strain", "grit"); Alias("furious", "grit");
            Alias("displeased", "frown"); Alias("disapproving", "frown"); Alias("sulk", "frown"); Alias("grumpy", "frown");
            Alias("verysad", "very_sad"); Alias("devastated", "very_sad"); Alias("heartbroken", "very_sad"); Alias("grief", "very_sad");
            Alias("crying", "cry"); Alias("sob", "cry"); Alias("sobbing", "cry"); Alias("tears", "cry"); Alias("weeping", "cry");
            Alias("embarrassed", "shy"); Alias("annoyed", "angry"); Alias("bored", "sleepy"); Alias("shocked", "surprised");
        }

        Frame[] Cycle(string prefix)
        {
            var l = new List<Frame>();
            for (int i = 1; i <= 9; i++) { var fr = F(prefix + i); if (fr != null) l.Add(fr); }
            return l.Count > 0 ? l.ToArray() : null;
        }

        /// <summary>[face debug] the mood names this face resolves (own frames + aliases).</summary>
        public string[] MoodNames { get { var l = new List<string>(moods.Keys); l.Sort(); return l.ToArray(); } }
        public string ResolveName(string mood)
        {
            if (string.IsNullOrEmpty(mood)) return "neutral";
            if (!moods.TryGetValue(mood, out var m)) return "neutral (unknown " + mood + ")";
            return m.normal != null ? m.normal.name : mood;
        }

        void Alias(string a, string target)
        {
            if (moods.ContainsKey(a)) return;
            if (moods.TryGetValue(target, out var m)) moods[a] = m;
        }

        bool DecodeUrl(string url, out Color32[] px, out int w, out int h)
        {
            px = null; w = h = 0;
            try
            {
                int c = url.IndexOf(',');
                var bytes = Convert.FromBase64String(c >= 0 ? url.Substring(c + 1) : url);
                if (!decodeTmp.LoadImage(bytes, false)) return false;
                w = decodeTmp.width; h = decodeTmp.height;
                px = decodeTmp.GetPixels32();
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("FaceFrames: decode failed: " + e.Message);
                return false;
            }
        }

        bool Ensure(Frame fr)
        {
            if (fr == null) return false;
            if (fr.px != null) return true;
            if (fr.gen != null)   // [pixel face] drawn now, kept until the settings change
            {
                fr.px = fr.gen(); fr.w = fr.isMouth ? pixMouth.width : pixRect.width; fr.h = fr.isMouth ? pixMouth.height : pixRect.height;
                return fr.px != null;
            }
            if (fr.data == null) return false;
            if (DecodeUrl(fr.data, out var px, out int w, out int h)) { fr.px = px; fr.w = w; fr.h = h; }
            fr.data = null; // decode once, even on failure
            return fr.px != null;
        }

        /// <summary>Decodes every frame now (optional; e.g. before an export).</summary>
        public void PrewarmAll()
        {
            foreach (var kv in frames) Ensure(kv.Value);
            for (int i = 0; i < mouthCount; i++) Ensure(mouths[i]);
        }

        // ---------------- per frame ----------------
        static float Hash(int a, uint seed)
        {
            uint h = unchecked((uint)a * 0x9E3779B1u) ^ seed;
            h ^= h >> 16; h = unchecked(h * 0x7feb352du);
            h ^= h >> 15; h = unchecked(h * 0x846ca68bu);
            h ^= h >> 16;
            return (h & 0xFFFFFF) / 16777216f;
        }

        // [blink 2026-11-08] SAME blink as the HTML previewer (polyapp-preview.template.html blinkAt / eyeFrame):
        // a blink every 2.4-5.4 s (hash01 schedule), .22 s long, curve 0->1 in 40 %, held 20 %, 1->0 in 40 %;
        // amount > .2 = the mood's _blink frame (half closed), > .6 = the "closed" frame (fully shut). Seed shifts the
        // schedule per character so a crowd does not blink in sync (seed 0 = exactly the previewer's timing).
        static double Hash01(int i) { double x = System.Math.Sin(i * 127.1 + 311.7) * 43758.5453; return x - System.Math.Floor(x); }
        public static float BlinkAmount(float t, uint seed)
        {
            double tb = 0.9 + (seed == 0 ? 0.0 : Hash((int)(seed & 0xFFFF), seed ^ 0xB11Cu) * 2.4); int i = 0;
            while (tb < t - 0.25 && i < 100000) tb += 2.4 + 3.0 * Hash01(i++);
            double p = (t - tb) / 0.22;
            if (p < 0 || p >= 1) return 0f;
            return (float)(p < 0.4 ? p / 0.4 : p < 0.6 ? 1.0 : 1.0 - (p - 0.6) / 0.4);
        }
        public static bool IsBlinking(float t, uint seed) => BlinkAmount(t, seed) > 0.2f;

        Mood M(string mood) => !string.IsNullOrEmpty(mood) && moods.TryGetValue(mood, out var m) ? m : neutral;

        /// <summary>Blink frame for an amount (previewer rules): moods without their own blink frame (happy arcs ...) do not
        /// blink, except neutral; > .6 = "closed" when the pack has it; else the mood's own _blink, else neutral's.</summary>
        static readonly HashSet<string> OpenPoses = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "normal", "neutral", "wide", "suspicious", "sleepy", "angry", "sad" };
        static readonly HashSet<string> ShutPoses = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "suspicious", "sleepy", "angry", "sad" };
        Frame BlinkFrame(Mood m, float b)
        {
            bool own = m.blink != null && m.blink != m.normal;
            string pose = m.normal != null ? m.normal.name : null;
            // [mood shut] a kit with "<mood>_closed" frames (eyes fully shut, that mood's brows + mouth) shuts every mood at the
            // middle of the blink; kits without them keep the rules below (moods outside OpenPoses only half-close)
            if (b > 0.6f && pose != null && F(pose + "_closed") is Frame mc) return mc;
            if (pose == null || !OpenPoses.Contains(pose)) return own ? m.blink : null; // not an eye-pack open pose (Noa etc.): old rule
            var closed = F("closed");
            if (b > 0.6f && closed != null) return closed;            // fully shut at the middle of the blink
            if (own) return m.blink;                                   // <pose>_blink = half closed
            if (ShutPoses.Contains(pose) && closed != null) return closed;
            return F("blink") ?? m.normal;                             // generic blink frame of the pack
        }

        Frame Choose(string mood, float t, uint seed)
        {
            var m = M(mood);
            float b = BlinkAmount(t, seed);
            if (b > 0.2f) { var bf = BlinkFrame(m, b); if (bf != null) return bf; }
            return Open(m, t, seed, false);
        }

        // ---------------- [eye transition] old eyes -> blink -> new eyes ----------------
        /// <summary>How long the transition blink lasts (s): the first half closes from the old eyes, the second half opens into the new ones.</summary>
        public const float TransDur = 0.16f;
        /// <summary>On = every change of the eye frame (mood, look, idle glance) and every body-animation change goes through a blink.</summary>
        public bool Transitions;

        // [dead eyes] a "*_blank" mood (no pupils, e.g. mood "normal_blank") never blinks: the transition blink keeps the same frame
        static bool IsBlankMood(Mood m) => m != null && m.normal != null && m.normal.name != null && m.normal.name.EndsWith("_blank", StringComparison.Ordinal);
        Frame BlinkOf(Mood m) => IsBlankMood(m) ? m.normal : m.blink != null && m.blink != m.normal ? m.blink : (neutral.blink ?? m.normal);

        /// <summary>Pure in t: compares the open eye frame now with the one TransDur ago (moods at those times come from the Director).</summary>
        Frame ChooseTrans(string mood, string moodHalf, string moodPrev, float animSince, float t, uint seed)
        {
            var m = M(mood);
            float b = BlinkAmount(t, seed);
            if (b > 0.2f) { var bf = BlinkFrame(m, b); if (bf != null) return bf; }
            if (animSince >= 0f && animSince < TransDur) return BlinkOf(m);          // the body animation just changed
            var now = Open(m, t, seed, true);
            var mp = M(moodPrev);
            if (Open(mp, t - TransDur, seed, true) != now)
            {
                // changed within the last TransDur: first half = the old eyes closing, second half = the new eyes opening
                bool firstHalf = Open(M(moodHalf), t - TransDur * 0.5f, seed, true) != now;
                return firstHalf ? BlinkOf(mp) : BlinkOf(m);
            }
            return Open(m, t, seed, false);
        }

        /// <summary>The open (not blinking) frame. key = true: animated cycles count as one frame (for change detection).</summary>
        Frame Open(Mood m, float t, uint seed, bool key)
        {
            if (m.cycle != null)
            {
                if (key) return m.normal;
                int i = Mathf.FloorToInt(t * 8f) % m.cycle.Length;
                if (i < 0) i += m.cycle.Length;
                return m.cycle[i];
            }
            if (m.glances)
            {
                const float block = 2.6f;
                int g = Mathf.FloorToInt(t / block);
                if (Hash(g, seed ^ 0x61A9u) < 0.45f)
                {
                    float start = g * block + 0.3f + Hash(g, seed ^ 0x1234u) * 0.6f;
                    float dur = 0.7f + 0.6f * Hash(g, seed ^ 0x777u);
                    if (t >= start && t < start + dur)
                    {
                        int gx = Mathf.RoundToInt((Hash(g, seed ^ 0x3131u) * 2f - 1f) * 2f);
                        int gy = Mathf.FloorToInt(Hash(g, seed ^ 0x9999u) * 3f) - 1;
                        if (gx == 0 && gy == 0) gx = 1;
                        var fr = glance[Mathf.Clamp(gx, -3, 3) + 3, Mathf.Clamp(gy, -2, 2) + 2];
                        if (fr != null) return fr;
                    }
                }
            }
            // [eye boil] the open frame and its "_boil_N" variants in turn (opt-in by data: kits without them are unchanged)
            if (!key && m.boil != null)
            {
                int nb = m.boil.Length + 1, bi = Mathf.FloorToInt(t * boilFps) % nb;
                if (bi < 0) bi += nb;
                if (bi > 0) return m.boil[bi - 1];
            }
            return m.normal;
        }

        int ChooseMouth(float talk, float t, uint seed)
        {
            if (talk <= 0.001f || mouthCount == 0) return -1;
            float level = talk + (Hash(Mathf.FloorToInt(t * 12f), seed ^ 0x5555u) - 0.5f) * 0.2f;
            int i = level < 0.12f ? 0 : level < 0.35f ? 1 : level < 0.6f ? 2 : 3;
            return Mathf.Min(i, mouthCount - 1);
        }

        public void Update(string mood, float talk, float t, uint seed) { if (Tuning) return; Apply(Choose(mood, t, seed), talk, t, seed); }

        /// <summary>[eye transition] Update with the moods a moment ago; blinks between eye changes when Transitions is on.</summary>
        public void Update(string mood, string moodHalf, string moodPrev, float animSince, float talk, float t, uint seed)
        {
            if (Tuning) return;   // [face tuner] the tuner drives the face while it is open
            Apply(Transitions ? ChooseTrans(mood, moodHalf ?? mood, moodPrev ?? mood, animSince, t, seed) : Choose(mood, t, seed), talk, t, seed);
        }

        void Apply(Frame fr, float talk, float t, uint seed)
        {
            if (Texture == null) return;
            int mi = ChooseMouth(talk, t, seed);
            int bl = overlays.Count > 0 ? Mathf.RoundToInt(Mathf.Clamp01(Blush) * 20f) : 0;
            if (fr == curFrame && mi == curMouth && bl == curBlush) return;
            curFrame = fr; curMouth = mi; curBlush = bl;
            if (!Ensure(fr)) return;

            int w = rect.width, h = rect.height;
            if (fr.w == w && fr.h == h) Array.Copy(fr.px, work, work.Length);
            else
            {
                // size mismatch: align top-left, copy the overlap
                int cw = Mathf.Min(w, fr.w), ch = Mathf.Min(h, fr.h);
                for (int r = 0; r < ch; r++) Array.Copy(fr.px, (fr.h - 1 - r) * fr.w, work, (h - 1 - r) * w, cw);
            }

            if (mi >= 0 && Ensure(mouths[mi]))
            {
                var mp = mouths[mi];
                int mw = Mathf.Min(mp.w, mouth.width), mh = Mathf.Min(mp.h, mouth.height);
                for (int y = 0; y < mh; y++)
                {
                    int dy = mouth.y + y;
                    if (dy < 0 || dy >= h) continue;
                    int srow = (mp.h - mh + y) * mp.w; // bottom-aligned within the mouth crop rows
                    for (int x = 0; x < mw; x++)
                    {
                        int dx = mouth.x + x;
                        if (dx < 0 || dx >= w) continue;
                        var s = mp.px[srow + x];
                        if (s.a == 0) continue;
                        int di = dy * w + dx;
                        if (s.a == 255) { work[di] = s; continue; }
                        var dst = work[di];
                        int a = s.a, ia = 255 - a;
                        work[di] = new Color32(
                            (byte)((s.r * a + dst.r * ia + 127) / 255),
                            (byte)((s.g * a + dst.g * ia + 127) / 255),
                            (byte)((s.b * a + dst.b * ia + 127) / 255),
                            (byte)Mathf.Max(dst.a, s.a));
                    }
                }
            }

            // [blush overlay] over the frame + mouth, scaled by the blush strength
            if (bl > 0 && overlays.TryGetValue("blush", out var bo) && Ensure(bo) && bo.w == w && bo.h == h)
            {
                int k = bl * 255 / 20;
                for (int i = 0; i < work.Length; i++)
                {
                    var s = bo.px[i]; if (s.a == 0) continue;
                    int a = s.a * k / 255, ia = 255 - a; var dst = work[i];
                    work[i] = new Color32((byte)((s.r * a + dst.r * ia + 127) / 255), (byte)((s.g * a + dst.g * ia + 127) / 255), (byte)((s.b * a + dst.b * ia + 127) / 255), dst.a);
                }
            }
            Texture.SetPixels32(rect.x, rect.y, w, h, work, 0);
            // Mip chain must follow the edit, otherwise blinks/mouths vanish at distance.
            Texture.Apply(true, false);
        }

        /// <summary>Forces the next Update to re-upload.</summary>
        public void Invalidate() { curFrame = null; curMouth = -2; curBlush = -1; }

        public void Dispose()
        {
            if (Texture) UnityEngine.Object.Destroy(Texture);
            if (decodeTmp) UnityEngine.Object.Destroy(decodeTmp);
            Texture = null; decodeTmp = null;
        }
    }
}
