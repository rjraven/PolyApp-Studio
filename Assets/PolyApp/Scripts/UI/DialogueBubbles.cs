// [bubbles] Floating dialogue: small word-by-word text right beside the speaker's face (Minecraft-animation style, for
// characters without a mouth). Emotion shows in the text: shouting = BIG punch-in, scared = blue + shaking, whisper / shy =
// small soft, sad = drops in, happy = bouncy, thinking = grey fade, surprised = pop.
// Visible only while the camera is near the speaker's face (close-up / half-body) and the face is toward the lens. A camera
// shift ends the line's bubble: "I love you | so much" with a cut at "so much" shows only "I love you" (it never comes back
// half-way, so it never confuses). Pure in t (preview = export).
//   script "bubbles": true / false (default: on when the cast has block characters and the script sets no "captions");
//   captions "bubble" also turns it on. When on, the normal captions are replaced.   line "bubble": false | "shout" | "scared" ...
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace PolyApp
{
    public class DialogueBubbles
    {
        public bool On { get; private set; }
        public bool ReplacesCaptions { get; private set; }
        const float Lead = .04f, MinR = .026f, Linger = .06f;   // Linger was .55: the bubble outstayed its line and overlapped the next narrator caption   // MinR: face radius (of the frame height) = head about 9 % of the frame

        enum Emo { Neutral, Shout, Scared, Whisper, Shy, Sad, Happy, Think, Surprised }

        class B
        {
            public Line l; public Emo emo; public string[] text; public float[] ws;
            public int start = -1, cut; public float hideT; public int side; public bool decided;
        }
        readonly List<B> list = new List<B>();
        object visKey; bool portrait = true;
        Director dir;

        public static bool Wanted(ScriptModel M, Director d, out bool replaces)
        {
            replaces = true;
            if (M?.raw == null) return false;
            var b = M.raw.Get("bubbles");
            var cap = M.raw.Get("captions");
            string cm = cap is string cs ? cs.ToLowerInvariant() : cap is Dictionary<string, object> co ? (co.S("mode", co.S("style", "")) ?? "").ToLowerInvariant() : null;
            bool capBubble = cm == "bubble" || cm == "bubbles";
            if (b is bool bb) { replaces = cap == null || capBubble; return bb; }
            if (b is Dictionary<string, object> bo) { replaces = !(bo.Get("captions") is bool kc && kc); return !(bo.Get("on") is bool on && !on); }
            if (capBubble) return true;
            return cap == null && d != null && d.AnyBlockCast;
        }

        public void Build(ScriptModel M, Director d)
        {
            list.Clear(); visKey = null; dir = d;
            On = Wanted(M, d, out bool rep); ReplacesCaptions = rep;
            if (!On) return;
            portrait = M.portrait;
            var sb = new StringBuilder(32);
            foreach (var l in M.lines)
            {
                if (l.words.Count == 0 || string.IsNullOrEmpty(l.who)) continue;
                if (l.bubble is bool lb && !lb) continue;
                int n = l.words.Count;
                var b = new B { l = l, text = new string[n], ws = new float[n] };
                for (int i = 0; i < n; i++)
                {
                    sb.Length = 0; foreach (char ch in l.words[i].word ?? "") if (ch != '*' && ch != '<' && ch != '>') sb.Append(ch);
                    b.text[i] = sb.ToString(); b.ws[i] = l.words[i].start;
                }
                b.emo = EmoOf(l, d);
                list.Add(b);
            }
        }

        static Emo EmoOf(Line l, Director d)
        {
            string m = l.bubble as string;
            if (string.IsNullOrEmpty(m)) m = d != null ? d.LineMood(l) : (l.mood ?? "neutral");
            switch ((m ?? "").ToLowerInvariant())
            {
                case "shout": case "angry": case "mad": case "furious": case "yell": case "excited": return Emo.Shout;
                case "scared": case "afraid": case "worried": case "nervous": case "panic": case "fear": case "terrified": return Emo.Scared;
                case "whisper": case "quiet": return Emo.Whisper;
                case "shy": case "embarrassed": case "awkward": return Emo.Shy;
                case "sad": case "cry": case "hurt": return Emo.Sad;
                case "happy": case "joy": case "laugh": case "love": case "grin": case "smile": case "teasing": return Emo.Happy;
                case "thinking": case "confused": case "sleepy": return Emo.Think;
                case "surprised": case "shocked": return Emo.Surprised;
            }
            string x = l.text ?? "";
            if (x.Contains("...") || x.Contains("…")) return Emo.Think;
            return Emo.Neutral;
        }

        Vector2 Canvas => portrait ? new Vector2(1080, 1920) : new Vector2(1920, 1080);
        /// <summary>Same reference canvas as the captions (CaptionDirector) for this script's format.</summary>
        public Vector2 CanvasSize => Canvas;

        bool Visible(CameraRig rig, string who, float t, out float x, out float y, out float r)
        {
            if (!rig.BubbleFace(t, who, out x, out y, out r, out float facing)) return false;
            return r >= MinR && facing > .3f && x > -.02f && x < 1.02f && y > .06f && y < .98f;
        }

        bool VisibleLive(CameraRig rig, string who, float t, out float x, out float y, out float r)
        {
            if (!rig.BubbleFaceLive(t, who, out x, out y, out r, out float facing)) return false;
            return r >= MinR && facing > .3f && x > -.02f && x < 1.02f && y > .06f && y < .98f;
        }

        void Decide(B b, CameraRig rig)
        {
            b.decided = true; int n = b.text.Length;
            // [thought 2026-11-11] an inner thought (*...* line) is not tied to the face: it always shows, whole, low in the frame
            if (b.l.still && b.emo == Emo.Think) { b.start = 0; b.cut = n; b.hideT = b.l.end + Linger + .3f; b.side = 1; return; }
            for (int i = 0; i < Mathf.Min(2, n); i++) if (Visible(rig, b.l.who, b.ws[i] + .02f, out _, out _, out _)) { b.start = i; break; }
            // [bubbles live 2026-11-13] the planned face says "not in the shot" - but the planned eye is wrong for kneeling /
            // leaning / swimming bodies (EP1 Nerevia kneeling: her whole dialogue vanished). Show the line; the drawn frame
            // (VisibleLive: real camera + real head) decides each frame whether the face is really there.
            if (b.start < 0) { b.start = 0; b.cut = n; b.hideT = b.l.end + Linger + .3f; b.side = 0; return; }
            b.cut = n;
            for (int i = b.start + 1; i < n; i++) if (!Visible(rig, b.l.who, b.ws[i] + .02f, out _, out _, out _)) { b.cut = i; break; }
            b.hideT = b.cut < n ? b.ws[b.cut] - Lead : b.l.end + Linger + .3f;
            Visible(rig, b.l.who, b.ws[b.start] + .02f, out float fx, out _, out _);
            b.side = fx < .5f ? 1 : -1;   // the roomier side of the face
        }

        static float EaseOut(float k) { k = Mathf.Clamp01(k); float u = 1 - k; return 1 - u * u * u; }
        static float BackOut(float k, float s) { k = Mathf.Clamp01(k) - 1; return k * k * ((s + 1) * k + s) + 1; }

        public void Evaluate(float t, CameraRig rig, ICaptionCanvas cv, List<CapGlyph> glyphs)
        {
            if (!On || rig == null || list.Count == 0) return;
            if (!ReferenceEquals(visKey, rig)) { visKey = rig; foreach (var b in list) b.decided = false; }
            var C = Canvas;
            foreach (var b in list)
            {
                var l = b.l;
                if (t < b.ws[0] - Lead || t > l.end + Linger + .3f) continue;
                if (!b.decided) Decide(b, rig);
                if (b.start < 0 || t >= b.hideT) continue;
                float fx, fy, fr;
                if (l.still && b.emo == Emo.Think) { fx = .5f; fy = .2f; fr = .05f; }
                else if (!VisibleLive(rig, l.who, t, out fx, out fy, out fr)) continue;   // [bubbles live] the drawn frame: real camera + real head
                if (b.side == 0) b.side = fx < .5f ? 1 : -1;   // [bubbles live] side from the real face (fallback lines)
                float fade = 1 - Mathf.Clamp01((t - (l.end + Linger)) / .25f);
                if (fade <= 0) continue;
                Draw(b, t, fx * C.x, fy * C.y, fr * C.y, fade, cv, glyphs);
            }
        }

        void Draw(B b, float t, float fx, float fy, float fr, float fade, ICaptionCanvas cv, List<CapGlyph> glyphs)
        {
            var C = Canvas;
            float baseSize = portrait ? 40f : 30f, maxW = portrait ? .38f * C.x : .24f * C.x;
            float mul = 1f; Color col = Color.white, outl = new Color(0, 0, 0, .92f); FontStyle fs = FontStyle.Bold;
            bool thought = b.l.still && b.emo == Emo.Think;   // [thought] centred, low, larger soft italic
            if (thought) { baseSize *= 1.45f; maxW = (portrait ? .8f : .6f) * C.x; }
            switch (b.emo)
            {
                case Emo.Shout: mul = 1.75f; col = CaptionTheme.Hex("#FFF1F0"); outl = CaptionTheme.Hex("#8A0E0E"); break;
                case Emo.Scared: col = CaptionTheme.Hex("#7CC6FF"); outl = CaptionTheme.Hex("#06223D"); break;
                case Emo.Whisper: mul = .78f; col = CaptionTheme.Hex("#D9D9D9"); fs = FontStyle.Italic; outl = new Color(0, 0, 0, .7f); break;
                case Emo.Shy: mul = .82f; col = CaptionTheme.Hex("#FFC2DD"); fs = FontStyle.BoldAndItalic; outl = CaptionTheme.Hex("#3A0F22"); break;
                case Emo.Sad: mul = .92f; col = CaptionTheme.Hex("#A9BCE0"); outl = CaptionTheme.Hex("#0E1626"); break;
                case Emo.Happy: mul = 1.05f; col = CaptionTheme.Hex("#FFE38A"); outl = CaptionTheme.Hex("#3A2600"); break;
                case Emo.Think: mul = .9f; col = CaptionTheme.Hex("#CFCFCF"); fs = FontStyle.Italic; break;
                case Emo.Surprised: mul = 1.3f; col = CaptionTheme.Hex("#FFFFFF"); outl = CaptionTheme.Hex("#2B2B6B"); break;
            }
            // font units -> canvas (position) units: the overlay sizes text with its CanvasScaler
            float k = cv is OverlayUI ov ? Mathf.Clamp(ov.TextToCanvas(C), .2f, 5f) : 1f;
            int size = Mathf.Max(8, Mathf.RoundToInt(baseSize * mul / k));
            float hU = size * k;   // text height in canvas units
            // layout: wrap the line's words (all of them, so the block never jumps), then show only the spoken ones
            int n = b.text.Length;
            var wv = new float[n]; float sp = hU * .3f, lh = hU * 1.15f;
            for (int i = 0; i < n; i++) wv[i] = (cv != null ? cv.Measure(b.text[i], size, fs) : b.text[i].Length * size * .55f) * k;
            var row = new int[n]; var rx = new float[n]; int rows = 1; float x = 0, blockW = 0;
            var rowW = new float[n + 1];
            for (int i = b.start; i < b.cut; i++)
            {
                if (x > 0 && x + wv[i] > maxW) { rows++; x = 0; }
                row[i] = rows - 1; rx[i] = x; x += wv[i] + sp; blockW = Mathf.Max(blockW, x - sp); rowW[rows - 1] = x - sp;
            }
            float blockH = rows * lh;
            // beside the speaker's SHOULDER (Minecraft-animation style): out past the shoulder, from about chin height down
            float gap = fr * 1.7f + hU * .4f;
            float left = b.side > 0 ? fx + gap : fx - gap - blockW;
            float top = fy - fr * .55f;
            bool alignRight = b.side < 0;   // left of her: rows hug her (right-aligned)
            if (thought) { left = (C.x - blockW) * .5f; top = (portrait ? .3f : .17f) * C.y + blockH; alignRight = false; }
            // keep inside the frame (platform-safe margins)
            float mxL = .05f * C.x, mxR = (portrait ? .88f : .95f) * C.x, myB = (portrait ? .16f : .1f) * C.y, myT = .92f * C.y;
            if (left < mxL) left = mxL; if (left + blockW > mxR) left = mxR - blockW;
            if (top > myT) top = myT; if (top - blockH < myB) top = myB + blockH;
            float shakeAll = 0;
            for (int i = b.start; i < b.cut; i++)
            {
                float wt = t - (b.ws[i] - Lead);
                if (wt < 0) continue;
                Vector2 off = Vector2.zero; float s = 1, a = Mathf.Clamp01(wt / .06f), rot = 0;
                switch (b.emo)
                {
                    case Emo.Shout:
                        {
                            s = Mathf.Lerp(1.9f, 1f, EaseOut(wt / .14f));
                            float amp = 7f * Mathf.Exp(-wt * 7f) + 1.2f;
                            off = new Vector2(Mathf.Sin(t * 71f + i * 3f) * amp, Mathf.Sin(t * 53f + i) * amp * .7f);
                            rot = Mathf.Sin(t * 41f + i) * amp * .25f; shakeAll = Mathf.Max(shakeAll, amp);
                            break;
                        }
                    case Emo.Scared:
                        {
                            s = Mathf.LerpUnclamped(.5f, 1f, BackOut(wt / .18f, 1.6f));
                            float amp = 2.6f + 3f * Mathf.Exp(-wt * 4f);
                            off = new Vector2(Mathf.Sin(t * 61f + i * 7.1f) * amp, Mathf.Sin(t * 47f + i * 3.3f) * amp);
                            rot = Mathf.Sin(t * 37f + i * 2f) * 2.2f;
                            break;
                        }
                    case Emo.Whisper: case Emo.Think:
                        a = Mathf.Clamp01(wt / .28f); s = .94f + .06f * EaseOut(wt / .28f); break;
                    case Emo.Shy:
                        a = Mathf.Clamp01(wt / .2f); s = Mathf.LerpUnclamped(.6f, 1f, BackOut(wt / .22f, 1.2f)); off.y = Mathf.Sin(t * 3f + i) * 1.5f; break;
                    case Emo.Sad:
                        a = Mathf.Clamp01(wt / .3f); off.y = (1 - EaseOut(wt / .4f)) * size * .45f - 2f * Mathf.Clamp01(wt); break;
                    case Emo.Happy:
                        s = Mathf.LerpUnclamped(.4f, 1f, BackOut(wt / .2f, 2.4f)); off.y = Mathf.Abs(Mathf.Sin(t * 7f + i * .8f)) * size * .12f; rot = Mathf.Sin(t * 5f + i) * 3f; break;
                    case Emo.Surprised:
                        s = Mathf.LerpUnclamped(.3f, 1f, BackOut(wt / .2f, 3f)); break;
                    default:
                        s = Mathf.LerpUnclamped(.4f, 1f, BackOut(wt / .18f, 2.2f)); break;
                }
                var c = col; c.a *= a * fade; var o = outl; o.a *= a * fade;
                float cx = left + rx[i] + wv[i] * .5f + (alignRight ? blockW - rowW[row[i]] : 0f), cy = top - row[i] * lh - lh * .5f;
                glyphs.Add(new CapGlyph
                {
                    text = b.text[i], size = size, style = fs, color = c, outline = o, outlineDist = Mathf.Max(2.2f, size * .065f),
                    pos = new Vector2(cx, cy) + off, scale = new Vector2(s, s), rot = rot
                });
            }
        }
    }
}
