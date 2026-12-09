// Hand-edited-looking captions. A clean, consistent base caption (word-timed, highlighted word, ~22% from the bottom) plus
// a library of "treatments" used as spice with intent and rhythm: pop, slide, typewriter, word stack, shake, wave, soft
// glow, squash-stretch, punch-in, stamp, highlight swipe, big keyword — and placements (base, top third, near her head,
// sticker in the empty side of the frame, custom). Choice = pure function of the script (line text, mood, punctuation,
// *emphasis*, CAPS, numbers, names, explicit "caption" overrides) and a seeded hash; drawing = pure function of t, so the
// preview and the export always match. Layout / placement are cached per chunk (they only depend on the chunk + camera).
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace PolyApp
{
    public struct CaptionWord
    {
        public string word;
        public float start, end;
    }

    public enum CapAnim { Base, Pop, Slide, Type, Stack, Shake, Wave, Soft, Squash, Punch, Stamp, Swipe, Big }
    public enum CapPos { Auto, Base, Top, Low, Head, Left, Right, Custom }

    /// <summary>One drawn word. pos = canvas units (reference canvas, origin bottom-left).</summary>
    public struct CapGlyph
    {
        public string text; public int size; public FontStyle style;
        public Color color, outline, glow; public float outlineDist, glowDist;
        public Vector2 pos, scale; public float rot; public bool pivotLeft;
    }

    /// <summary>A coloured bar behind a word (highlight swipe). pos = left-centre when pivotX = 0.</summary>
    public struct CapBar { public Vector2 pos, size; public float rot, pivotX; public Color color; }

    public interface ICaptionCanvas { float Measure(string s, int size, FontStyle style); }

    public class CaptionTheme
    {
        public string name = "clean";
        public int size = 64; public bool upper;
        public FontStyle style = FontStyle.Bold, softStyle = FontStyle.BoldAndItalic;
        public float outline = 3.5f;
        public Color text = Color.white, accent = Hex("#FFD84A"), hot = Hex("#FF4D4D"), cool = Hex("#A8D8FF"),
            barText = Hex("#151515"), outlineColor = new Color(0, 0, 0, .95f), softText = Hex("#FFF6EA");

        public static Color Hex(string h) { ColorUtility.TryParseHtmlString(h, out var c); return c; }

        public static CaptionTheme Get(string n)
        {
            switch ((n ?? "clean").ToLowerInvariant())
            {
                case "bold": case "loud": case "punchy":
                    return new CaptionTheme { name = "bold", size = 70, upper = true, outline = 5f, accent = Hex("#FFE600"), hot = Hex("#FF3B3B") };
                case "soft": case "cute": case "pastel":
                    return new CaptionTheme { name = "soft", size = 60, outline = 2.6f, accent = Hex("#FFB3D9"), text = Hex("#FFF8EE"),
                        cool = Hex("#B9E2FF"), outlineColor = new Color(.12f, .05f, .12f, .88f), softText = Hex("#FFF8EE") };
                default: return new CaptionTheme();
            }
        }
    }

    public class CaptionDirector
    {
        const float Lead = 0.04f;   // entrances start this much before the word so they land on it
        // [captions] highlighter colours for *emphasis* words (user: "different colour + animation so they are highlighted")
        static readonly Color[] EmphPalette =
        {
            // NOT yellow: yellow is the main highlight; important (*emphasis*) words stand out in these (user 2026-11-01)
            CaptionTheme.Hex("#4DE3FF"), CaptionTheme.Hex("#FF5CA8"), CaptionTheme.Hex("#8CFF5A"),
            CaptionTheme.Hex("#FF9F2E"), CaptionTheme.Hex("#B98CFF"),
        };

        class CChunk
        {
            public int line; public string[] text; public bool[] emph; public float[] ws, we;
            public float start, show, hide, exit;
            public int key = -1; public CapAnim anim; public CapPos pos; public Vector2 custom; public string who;
            public float rotSign = 1, stickerRot; public int dir = 1; public bool autoSide; public Color keyColor; public bool highlight;
            public Color[] emphColor; // [captions] each *emphasis* word gets its own highlighter colour
            public string[][] prefix;
            // layout (cached)
            public bool laid; public Vector2 center; public float rot; public Vector2 box;
            public Vector2[] off; public int[] size; public float[] width; public CapPos placed;
        }

        readonly List<CChunk> chunks = new List<CChunk>();
        CaptionTheme theme = new CaptionTheme();
        bool portrait = true; object layoutKey;
        public float Variety { get; private set; } = .35f;
        /// <summary>Debug: one line per chunk (time, anim, place).</summary>
        public readonly List<string> DebugLines = new List<string>();

        // ------------------------------------------------------------------ plan

        public void Build(ScriptModel M, Director d)
        {
            chunks.Clear(); DebugLines.Clear(); layoutKey = null;
            if (M == null) return;
            string mode = NormalizeStyle(M.captionStyle);
            if (mode == "off") return;
            theme = CaptionTheme.Get(M.captionTheme);
            portrait = M.portrait;
            Variety = Mathf.Clamp01(M.captionVariety);
            int maxWords = mode == "word" ? 1 : mode == "line" ? 9 : 5;
            float hold = mode == "word" ? 0.6f : 0.5f;
            // [caption cut clip 2026-11-25] opt-in ("captions": {"cut_clip": true}): a phrase whose last word ends before a
            // written camera cut hides ON that cut instead of hanging its 0.5 s tail over the next shot (judge: captions
            // carried over the cut onto the other character). Scripts without it are unchanged.
            List<float> capCuts = null;
            if (M.raw != null && M.raw.Get("captions") is Dictionary<string, object> cco && cco.Get("cut_clip") is bool ccb && ccb)
            {
                capCuts = new List<float>();
                foreach (var ce in M.events) if (ce.kind == "camera" && !(ce.F("move", 0f) > 0f)) capCuts.Add(ce.T);
            }

            CapAnim prevAnim = CapAnim.Base; bool prevTreated = false, prevBig = false, prevPlaced = false; int since = 9;
            int lastPal = -1; // [captions] last emphasis colour, so two emphasised words in a row never share one
            var sb = new StringBuilder(32);
            for (int li = 0; li < M.lines.Count; li++)
            {
                var l = M.lines[li];
                if (l.words.Count == 0) continue;
                var ctl = l.caption;
                if (ctl is bool cb && !cb) continue;

                int n = l.words.Count;
                var text = new string[n]; var emph = new bool[n];
                bool inEmph = false;
                for (int i = 0; i < n; i++)
                {
                    string src = l.words[i].word ?? ""; sb.Length = 0; bool e = inEmph;
                    foreach (char ch in src)
                    {
                        if (ch == '*') { inEmph = !inEmph; e = true; }
                        else if (ch != '<' && ch != '>') sb.Append(ch);
                    }
                    text[i] = theme.upper ? sb.ToString().ToUpperInvariant() : sb.ToString();
                    emph[i] = e;
                }

                // ---- features
                string raw = l.text ?? "";
                bool excl = raw.IndexOf('!') >= 0, quest = raw.IndexOf('?') >= 0;
                bool ell = raw.Contains("...") || raw.Contains("…");
                int iEmph = -1, iCaps = -1, iNum = -1, iName = -1, iExcl = -1, iLong = -1, longLen = 0;
                for (int i = 0; i < n; i++)
                {
                    string w = l.words[i].word ?? "";
                    string core = Core(w);
                    if (emph[i] && iEmph < 0) iEmph = i;
                    if (iCaps < 0 && IsCaps(core)) iCaps = i;
                    if (iNum < 0 && HasDigit(core)) iNum = i;
                    if (iName < 0 && i > 0 && core.Length > 1 && char.IsUpper(core[0]) && !IsCaps(core) && !core.StartsWith("I'") && !EndsSentence(l.words[i - 1].word)) iName = i;
                    if (iExcl < 0 && w.IndexOf('!') >= 0) iExcl = i;
                    if (core.Length > longLen && core.Length >= 5) { longLen = core.Length; iLong = i; }
                }
                string mood = !string.IsNullOrEmpty(l.mood) ? l.mood : d != null ? d.MoodAt(l.who, l.start + 0.05f) : "neutral";
                string mc = MoodCat(mood);
                if (ell && mc == "neutral") mc = "sad";

                float score = 0;
                if (excl) score += raw.Contains("!!") || raw.Contains("?!") || raw.Contains("!?") ? 2f : 1.5f;
                if (quest) score += 1f;
                if (iEmph >= 0) score += 2f;
                if (iCaps >= 0) score += 2f;
                if (iNum >= 0) score += 1.2f;
                if (iName >= 0) score += .6f;
                if (mc == "angry" || mc == "surprise") score += 2f; else if (mc == "sad") score += 1.5f; else if (mc == "happy") score += 1.2f;
                if (n <= 4 && (excl || iCaps >= 0)) score += .8f;
                if (li == M.lines.Count - 1 && M.lines.Count > 2) score += .6f;

                // ---- explicit control
                CapAnim? fAnim = null; CapPos fPos = CapPos.Auto; Vector2 custom = default; string bigWord = null; bool plain = false;
                if (ctl is string cs) { if (IsPlain(cs)) plain = true; else fAnim = ParseAnim(cs); }
                else if (ctl is Dictionary<string, object> co)
                {
                    string a = co.S("anim", co.S("style", null));
                    if (a != null) { if (IsPlain(a)) plain = true; else fAnim = ParseAnim(a); }
                    var pv = co.Get("pos");
                    if (pv is string ps) fPos = ParsePos(ps);
                    else if (pv is List<object> pl && pl.Count >= 2) { fPos = CapPos.Custom; custom = new Vector2(Mathf.Clamp01(ToF(pl[0])), 1 - Mathf.Clamp01(ToF(pl[1]))); }
                    bigWord = co.S("big", null);
                }
                int iBig = -1;
                if (!string.IsNullOrEmpty(bigWord))
                {
                    string bw = Core(bigWord).ToLowerInvariant();
                    for (int i = 0; i < n; i++) if (Core(l.words[i].word).ToLowerInvariant() == bw) { iBig = i; break; }
                }
                bool forced = !plain && (fAnim.HasValue || fPos != CapPos.Auto || iBig >= 0);

                int key = iBig >= 0 ? iBig : iEmph >= 0 ? iEmph : iCaps >= 0 ? iCaps : iNum >= 0 ? iNum : iExcl >= 0 ? iExcl : iName;
                uint seed = Hash(raw + "|" + mc) ^ (uint)(li * 0x9E3779B1);

                // ---- rhythm: should this line get a treatment?
                bool treat = false;
                if (forced) treat = true;
                else if (!plain && Variety > 0)
                {
                    float chance = Variety * (0.3f + 0.5f * score);
                    if (since >= 3) chance += Variety * 0.6f;
                    if (prevTreated && score < 2.5f) chance = 0;           // never two in a row unless the line really earns it
                    if (score <= 0.01f && since < 2) chance = 0;          // calm lines stay calm
                    treat = H01(seed, 1) < Mathf.Min(chance, .95f);
                }

                CapAnim anim = CapAnim.Base; CapPos pos = CapPos.Base; bool all = true, autoSide = false;
                if (treat)
                {
                    if (fAnim.HasValue) anim = fAnim.Value;
                    else
                    {
                        var w = new float[13];
                        void Add(CapAnim a, float v) => w[(int)a] += v;
                        bool kw = iEmph >= 0 || iCaps >= 0 || iBig >= 0;
                        if (mc == "angry") { Add(CapAnim.Shake, 3); Add(CapAnim.Punch, 2); if (key >= 0) Add(CapAnim.Stamp, 2); }
                        if (mc == "surprise") { Add(CapAnim.Punch, 3); Add(CapAnim.Shake, 2); Add(CapAnim.Stack, 1.5f); }
                        if (mc == "sad") { Add(CapAnim.Soft, 5); Add(CapAnim.Type, 1); }
                        if (mc == "happy") { Add(CapAnim.Wave, 3); Add(CapAnim.Squash, 2); Add(CapAnim.Pop, 2); }
                        if (quest) { Add(CapAnim.Type, 2); Add(CapAnim.Slide, 2); Add(CapAnim.Pop, 1); }
                        if (kw) { Add(CapAnim.Big, 3); Add(CapAnim.Stamp, 2.5f); Add(CapAnim.Swipe, 2.5f); Add(CapAnim.Stack, 1.5f); }
                        if (iNum >= 0) { Add(CapAnim.Big, 3); Add(CapAnim.Stamp, 2); }
                        if (excl) { Add(CapAnim.Pop, 2); Add(CapAnim.Punch, 2); Add(CapAnim.Squash, 1.5f); }
                        if (iName >= 0 && !kw) Add(CapAnim.Swipe, 1.5f);
                        float tot = 0; foreach (var v in w) tot += v;
                        if (tot <= 0) { Add(CapAnim.Pop, 2); Add(CapAnim.Slide, 2); Add(CapAnim.Type, 1); if (key >= 0 || iLong >= 0) Add(CapAnim.Swipe, 1); }
                        if (prevTreated) w[(int)prevAnim] *= .15f;
                        if (prevTreated && prevBig) foreach (var a in BigSet) w[(int)a] = 0;
                        tot = 0; foreach (var v in w) tot += v;
                        if (tot <= 0) anim = CapAnim.Pop;
                        else
                        {
                            float r = H01(seed, 2) * tot;
                            for (int a = 0; a < w.Length; a++) { r -= w[a]; if (r <= 0 && w[a] > 0) { anim = (CapAnim)a; break; } }
                        }
                    }
                    if (key < 0 && (anim == CapAnim.Stamp || anim == CapAnim.Swipe || anim == CapAnim.Big)) key = iLong >= 0 ? iLong : n - 1;

                    if (fPos != CapPos.Auto) pos = fPos;
                    else
                    {
                        float h = H01(seed, 3);
                        switch (anim)
                        {
                            case CapAnim.Big: case CapAnim.Stamp: pos = h < .55f ? CapPos.Left : CapPos.Base; autoSide = true; break;
                            case CapAnim.Stack: pos = h < .5f ? CapPos.Low : h < .75f ? CapPos.Top : CapPos.Left; autoSide = true; break;
                            case CapAnim.Type: case CapAnim.Slide: pos = h < .45f ? CapPos.Head : h < .85f ? CapPos.Base : CapPos.Top; break;
                            case CapAnim.Punch: case CapAnim.Shake: pos = h < .65f ? CapPos.Base : CapPos.Top; break;
                            case CapAnim.Soft: pos = h < .6f ? CapPos.Base : CapPos.Top; break;
                            default: pos = h < .7f ? CapPos.Base : CapPos.Head; break;
                        }
                        if (prevPlaced && pos != CapPos.Base) pos = CapPos.Base; // no two moved captions back to back
                    }
                    // mood treatments and explicit anims colour the whole line; the others hit only the keyword chunk
                    all = fAnim.HasValue || anim == CapAnim.Shake || anim == CapAnim.Wave || anim == CapAnim.Soft;
                }

                Color keyColor = mc == "angry" ? theme.hot : mc == "sad" ? theme.cool : theme.accent;

                // ---- chunks of this line
                int s = 0, keyChunkStart = -1;
                var lineChunks = new List<CChunk>();
                while (s < n)
                {
                    int e = s;
                    while (true)
                    {
                        if (e - s + 1 >= maxWords || e + 1 >= n) break;
                        if (mode != "word" && EndsPhrase(text[e], mode)) break;
                        e++;
                    }
                    var c = new CChunk { line = li, who = l.who, keyColor = keyColor, highlight = mode == "phrase" };
                    int cnt = e - s + 1;
                    c.text = new string[cnt]; c.emph = new bool[cnt]; c.ws = new float[cnt]; c.we = new float[cnt];
                    for (int i = 0; i < cnt; i++) { c.text[i] = text[s + i]; c.emph[i] = emph[s + i]; c.ws[i] = l.words[s + i].start; c.we[i] = l.words[s + i].end; }
                    // emphasis colours: mood first (angry = hot, sad = cool), else a palette that changes from word to word
                    c.emphColor = new Color[cnt];
                    for (int i = 0; i < cnt; i++)
                    {
                        if (!c.emph[i]) continue;
                        if (mc == "angry") { c.emphColor[i] = theme.hot; continue; }
                        if (mc == "sad") { c.emphColor[i] = theme.cool; continue; }
                        int pi = (int)(H01(Hash(c.text[i] + "|" + li), 7) * EmphPalette.Length) % EmphPalette.Length;
                        if (pi == lastPal) pi = (pi + 1) % EmphPalette.Length;
                        lastPal = pi; c.emphColor[i] = EmphPalette[pi];
                    }
                    c.start = c.ws[0];
                    c.hide = c.we[cnt - 1] + hold;
                    if (key >= s && key <= e) { c.key = key - s; keyChunkStart = lineChunks.Count; }
                    lineChunks.Add(c);
                    s = e + 1;
                }
                int target = keyChunkStart >= 0 ? keyChunkStart : lineChunks.Count - 1;
                for (int k = 0; k < lineChunks.Count; k++)
                {
                    var c = lineChunks[k];
                    bool on = treat && (all || k == target);
                    // keyword treatments only make sense on the chunk that holds the keyword
                    if (on && c.key < 0 && (anim == CapAnim.Big || anim == CapAnim.Stamp || anim == CapAnim.Swipe)) on = false;
                    c.anim = on ? anim : CapAnim.Base;
                    c.pos = on ? pos : CapPos.Base;
                    c.custom = custom; c.autoSide = autoSide;
                    uint cs2 = seed ^ (uint)(k * 0x85EBCA6B);
                    c.rotSign = H01(cs2, 4) < .5f ? -1 : 1;
                    c.dir = H01(cs2, 5) < .5f ? -1 : 1;
                    c.stickerRot = (5 + 4 * H01(cs2, 6));
                    if (c.anim == CapAnim.Type)
                    {
                        c.prefix = new string[c.text.Length][];
                        for (int i = 0; i < c.text.Length; i++)
                        {
                            var w = c.text[i]; c.prefix[i] = new string[w.Length + 1];
                            for (int j = 0; j <= w.Length; j++) c.prefix[i][j] = w.Substring(0, j);
                        }
                    }
                    chunks.Add(c);
                }

                if (treat) { since = 0; prevAnim = anim; prevBig = System.Array.IndexOf(BigSet, anim) >= 0; prevPlaced = pos != CapPos.Base; }
                else { since++; prevPlaced = false; }
                prevTreated = treat;
            }

            chunks.Sort((a, b) => a.start.CompareTo(b.start));
            for (int i = 0; i < chunks.Count; i++)
            {
                var c = chunks[i];
                float lead = c.anim == CapAnim.Soft ? Lead + .06f : Lead;
                c.show = c.start - lead;
                if (i + 1 < chunks.Count) c.hide = Mathf.Min(c.hide, chunks[i + 1].start - Lead - 0.02f);
                if (c.hide < c.show + 0.2f) c.hide = c.show + 0.2f;
                if (capCuts != null)
                {
                    float lastW = c.we[c.we.Length - 1];
                    foreach (var ct in capCuts) if (ct > lastW + .02f && ct < c.hide) c.hide = Mathf.Max(ct - .01f, c.show + .2f);
                }
                float gapNext = i + 1 < chunks.Count ? chunks[i + 1].start - c.we[c.we.Length - 1] : 9f;
                float ex = c.anim == CapAnim.Soft ? .3f : c.anim == CapAnim.Base ? .12f : .16f;
                if (gapNext < .25f) ex = Mathf.Min(ex, .07f);  // chunk follows chunk: near cut
                c.exit = Mathf.Min(ex, (c.hide - c.show) * .3f);
                DebugLines.Add($"{c.start:0.00}-{c.hide:0.00} {c.anim} {c.pos} key={(c.key >= 0 ? c.text[c.key] : "-")} \"{string.Join(" ", c.text)}\"");
            }
            // "captions": {"debug": true} lists the plan in the warnings (like "camera": {"debug": true})
            var capCfg = M.raw != null ? M.raw.O("captions") : null;
            if (d != null && capCfg != null && capCfg.B("debug", false))
            {
                d.Warnings.RemoveAll(x => x.StartsWith("caption "));
                foreach (var x in DebugLines) d.Warnings.Add("caption " + x);
            }
        }

        static readonly CapAnim[] BigSet = { CapAnim.Stack, CapAnim.Punch, CapAnim.Stamp, CapAnim.Big, CapAnim.Shake };

        // ------------------------------------------------------------------ layout + placement

        Vector2 Canvas => portrait ? new Vector2(1080, 1920) : new Vector2(1920, 1080);
        public Vector2 CanvasSize => Canvas;

        Rect Safe
        {
            get
            {
                var C = Canvas;
                return portrait ? Rect.MinMaxRect(.06f * C.x, .13f * C.y, .86f * C.x, .90f * C.y)   // platform UI: bottom ~12 %, right rail
                                : Rect.MinMaxRect(.05f * C.x, .08f * C.y, .95f * C.x, .92f * C.y);
            }
        }

        Vector2 Anchor(CapPos p, int side)
        {
            if (portrait)
                switch (p)
                {
                    case CapPos.Top: return new Vector2(.47f, .76f);
                    case CapPos.Low: return new Vector2(.47f, .34f);
                    case CapPos.Left: case CapPos.Right: return new Vector2(side < 0 ? .29f : .64f, .60f);
                    default: return new Vector2(.47f, .22f);
                }
            switch (p)
            {
                case CapPos.Top: return new Vector2(.5f, .84f);
                case CapPos.Low: return new Vector2(.5f, .30f);
                case CapPos.Left: case CapPos.Right: return new Vector2(side < 0 ? .22f : .78f, .60f);
                default: return new Vector2(.5f, .17f);
            }
        }

        float MaxW(CapPos p)
        {
            float W = Canvas.x;
            switch (p)
            {
                case CapPos.Left: case CapPos.Right: case CapPos.Head: return portrait ? .42f * W : .30f * W;
                default: return portrait ? .76f * W : .60f * W;
            }
        }

        void Layout(CChunk c, ICaptionCanvas cv, float maxW)
        {
            int n = c.text.Length, bs = theme.size;
            if (c.off == null) { c.off = new Vector2[n]; c.size = new int[n]; c.width = new float[n]; }
            bool stack = c.anim == CapAnim.Stack;
            bool bigKey = c.anim == CapAnim.Big || c.anim == CapAnim.Stamp;
            for (int i = 0; i < n; i++)
            {
                int sz = bs;
                if (stack) sz = Mathf.RoundToInt(bs * (i == c.key ? 2.5f : 2.0f));
                else if (bigKey && i == c.key) sz = Mathf.RoundToInt(bs * 2.0f);
                var st = StyleOf(c);
                float w = cv != null ? cv.Measure(c.text[i], sz, st) : c.text[i].Length * sz * .55f;
                if (w > maxW && (stack || (bigKey && i == c.key))) { sz = Mathf.Max(bs, Mathf.FloorToInt(sz * maxW / w)); w = cv != null ? cv.Measure(c.text[i], sz, st) : c.text[i].Length * sz * .55f; }
                c.size[i] = sz; c.width[i] = w;
            }
            if (stack)
            {
                float bw = 0, bh = 0;
                for (int i = 0; i < n; i++) { c.off[i] = Vector2.zero; bw = Mathf.Max(bw, c.width[i]); bh = Mathf.Max(bh, c.size[i] * 1.1f); }
                c.box = new Vector2(bw, bh);
                return;
            }
            // rows (a big keyword gets a row of its own)
            var rows = new List<int[]>(); var cur = new List<int>(); float rw = 0;
            for (int i = 0; i < n; i++)
            {
                float sp = c.size[i] * .28f;
                bool alone = bigKey && i == c.key;
                if (alone || (cur.Count > 0 && rw + sp + c.width[i] > maxW)) { if (cur.Count > 0) rows.Add(cur.ToArray()); cur.Clear(); rw = 0; }
                rw += (cur.Count > 0 ? sp : 0) + c.width[i]; cur.Add(i);
                if (alone) { rows.Add(cur.ToArray()); cur.Clear(); rw = 0; }
            }
            if (cur.Count > 0) rows.Add(cur.ToArray());
            float totalH = 0, maxRow = 0;
            var rowH = new float[rows.Count]; var rowW = new float[rows.Count];
            for (int r = 0; r < rows.Count; r++)
            {
                float h = 0, w = 0;
                for (int k = 0; k < rows[r].Length; k++) { int i = rows[r][k]; h = Mathf.Max(h, c.size[i] * 1.12f); w += (k > 0 ? c.size[i] * .28f : 0) + c.width[i]; }
                rowH[r] = h; rowW[r] = w; totalH += h; maxRow = Mathf.Max(maxRow, w);
            }
            float y = totalH / 2;
            for (int r = 0; r < rows.Count; r++)
            {
                float x = -rowW[r] / 2, cy = y - rowH[r] / 2;
                for (int k = 0; k < rows[r].Length; k++)
                {
                    int i = rows[r][k];
                    if (k > 0) x += c.size[i] * .28f;
                    c.off[i] = new Vector2(x + c.width[i] / 2, cy);
                    x += c.width[i];
                }
                y -= rowH[r];
            }
            c.box = new Vector2(maxRow, totalH);
        }

        FontStyle StyleOf(CChunk c) => c.anim == CapAnim.Soft ? theme.softStyle : theme.style;

        readonly Vector4[] faceBuf = new Vector4[8];

        void Resolve(CChunk c, CameraRig rig, ICaptionCanvas cv)
        {
            var C = Canvas; var safe = Safe;
            float[] ts = { c.start, (c.start + c.hide) * .5f, c.hide };
            // faces of everybody visible, at three moments of the chunk (the camera can move / cut inside it)
            var faces = new List<Vector4>();
            Vector4 speaker = default; bool hasSpeaker = false;
            if (rig != null)
                foreach (float tt in ts)
                {
                    int k = rig.CaptionFaces(tt, faceBuf, c.who, out int si);
                    for (int i = 0; i < k; i++)
                    {
                        var f = faceBuf[i]; faces.Add(new Vector4(f.x * C.x, f.y * C.y, f.z * C.y, 0));
                        if (i == si && tt == ts[0]) { speaker = faces[faces.Count - 1]; hasSpeaker = true; }
                    }
                }
            int away = hasSpeaker ? (speaker.x < C.x * .5f ? 1 : -1) : c.dir;
            bool perfSpeaker = rig != null && rig.PerformerCast(c.who);
            // [performer captions] a performer's face close-up has no room for a double-size keyword sticker (it filled the lower
            // third over her chin: "Don't say stuff like THAT!", judge round 10): the sticker pops in at the normal size instead
            if (perfSpeaker && hasSpeaker && speaker.z > .16f * C.y && (c.anim == CapAnim.Big || c.anim == CapAnim.Stamp || c.anim == CapAnim.Stack))
            { c.anim = CapAnim.Pop; if (c.pos == CapPos.Left || c.pos == CapPos.Right || c.pos == CapPos.Low) c.pos = CapPos.Base; }

            var order = new List<CapPos>();
            switch (c.pos)
            {
                case CapPos.Left: case CapPos.Right:
                    {
                        // auto stickers go to the side away from her face; an explicit side is tried first, then the other
                        var first = c.autoSide ? (away < 0 ? CapPos.Left : CapPos.Right) : c.pos;
                        order.Add(first); order.Add(first == CapPos.Left ? CapPos.Right : CapPos.Left); order.Add(CapPos.Base); order.Add(CapPos.Top);
                        break;
                    }
                case CapPos.Head: order.Add(CapPos.Head); order.Add(CapPos.Base); order.Add(CapPos.Top); break;
                case CapPos.Top: order.Add(CapPos.Top); order.Add(CapPos.Base); order.Add(CapPos.Low); break;
                case CapPos.Low: order.Add(CapPos.Low); order.Add(CapPos.Base); order.Add(CapPos.Top); break;
                case CapPos.Custom: order.Add(CapPos.Custom); order.Add(CapPos.Base); order.Add(CapPos.Top); break;
                default: order.Add(CapPos.Base); order.Add(CapPos.Top); order.Add(CapPos.Low); break;
            }

            float bestCost = float.MaxValue; Vector2 bestCenter = default; float bestRot = 0; CapPos bestP = CapPos.Base;
            for (int oi = 0; oi < order.Count; oi++)
            {
                var p = order[oi];
                int side = p == CapPos.Left ? -1 : 1;
                Layout(c, cv, MaxW(p));
                float rot = 0;
                if (p == CapPos.Left || p == CapPos.Right) rot = side < 0 ? c.stickerRot : -c.stickerRot;
                else if (c.anim == CapAnim.Punch) rot = 3f * c.rotSign;
                Vector2 center;
                if (p == CapPos.Head)
                {
                    if (!hasSpeaker) continue;
                    float r = speaker.z;
                    center = new Vector2(speaker.x + away * (r * 1.25f + c.box.x / 2 + 20), speaker.y - r * .85f);
                }
                else if (p == CapPos.Custom) center = Vector2.Scale(c.custom, C);
                else center = Vector2.Scale(Anchor(p, side), C);
                // keep inside the safe area (rotation-expanded box)
                float cs = Mathf.Abs(Mathf.Cos(rot * Mathf.Deg2Rad)), sn = Mathf.Abs(Mathf.Sin(rot * Mathf.Deg2Rad));
                var big = c.anim == CapAnim.Pop || c.anim == CapAnim.Punch || c.anim == CapAnim.Squash ? 1.06f : 1f;
                float hw = (cs * c.box.x + sn * c.box.y) / 2 * big + 8, hh = (sn * c.box.x + cs * c.box.y) / 2 * big + 8;
                // [performer captions] a performer's face close-up (face radius over 16 % of the frame height): the base caption
                // hugs the bottom of the safe area, as in anime / game cut-ins - at the usual height it sat on her chin (judge
                // round 10). Scoped to performer speakers; every other film places captions as before.
                if (p == CapPos.Base && perfSpeaker && hasSpeaker && speaker.z > .16f * C.y) center.y = safe.yMin + hh;
                center.x = Mathf.Clamp(center.x, safe.xMin + hw, Mathf.Max(safe.xMin + hw, safe.xMax - hw));
                center.y = Mathf.Clamp(center.y, safe.yMin + hh, Mathf.Max(safe.yMin + hh, safe.yMax - hh));
                float cost = oi * .01f;
                foreach (var f in faces) cost += Overlap(center, hw + 14, hh + 14, f);
                // performer speakers: a base caption that still touches a face also tries the very bottom of the safe area
                if (p == CapPos.Base && perfSpeaker && cost >= .5f)
                {
                    var lowC = new Vector2(center.x, safe.yMin + hh); float lowCost = oi * .01f + .005f;
                    foreach (var f in faces) lowCost += Overlap(lowC, hw + 14, hh + 14, f);
                    if (lowCost < cost) { center = lowC; cost = lowCost; }
                }
                if (cost < bestCost) { bestCost = cost; bestCenter = center; bestRot = rot; bestP = p; }
                if (cost < .5f) break;
            }
            Layout(c, cv, MaxW(bestP));
            c.center = bestCenter; c.rot = bestRot; c.placed = bestP; c.laid = true;
        }

        static float Overlap(Vector2 c, float hw, float hh, Vector4 f)
        {
            float dx = Mathf.Max(0, Mathf.Abs(f.x - c.x) - hw), dy = Mathf.Max(0, Mathf.Abs(f.y - c.y) - hh);
            float d = Mathf.Sqrt(dx * dx + dy * dy), r = f.z * 1.1f;
            return d >= r ? 0 : (r - d);
        }

        // ------------------------------------------------------------------ draw (pure function of t)

        public void Evaluate(float t, CameraRig rig, ICaptionCanvas cv, List<CapGlyph> glyphs, List<CapBar> bars)
        {
            glyphs.Clear(); bars.Clear();
            if (chunks.Count == 0) return;
            object key = (object)rig ?? this;
            if (!ReferenceEquals(key, layoutKey)) { layoutKey = key; foreach (var ch in chunks) ch.laid = false; }
            int lo = 0, hi = chunks.Count - 1, idx = -1;
            while (lo <= hi) { int mid = (lo + hi) >> 1; if (chunks[mid].show <= t) { idx = mid; lo = mid + 1; } else hi = mid - 1; }
            if (idx < 0) return;
            var c = chunks[idx];
            if (t >= c.hide) return;
            if (!c.laid) Resolve(c, rig, cv);

            int n = c.text.Length;
            float W = Canvas.x;
            float ex = c.exit > 0 ? Mathf.Clamp01((t - (c.hide - c.exit)) / c.exit) : 0;
            float exA = 1 - ex * ex;
            float exScale = 1;
            int cur = -1;
            for (int i = 0; i < n; i++) if (c.ws[i] - Lead <= t) cur = i;

            Vector2 cOff = Vector2.zero; float cScale = 1, cRot = c.rot, cAlpha = 1;
            float ein = Mathf.Clamp01((t - c.show) / .12f);
            switch (c.anim)
            {
                case CapAnim.Slide:
                    {
                        float k = EaseOutCubic(Mathf.Clamp01((t - c.show) / .24f));
                        cOff.x = c.dir * (1 - k) * .10f * W - c.dir * ex * .04f * W;
                        cAlpha = Mathf.Clamp01((t - c.show) / .12f);
                        break;
                    }
                case CapAnim.Punch:
                    {
                        float k = Mathf.Clamp01((t - c.show) / .16f);
                        cScale = Mathf.LerpUnclamped(1.7f, 1f, BackOut(k, .8f));
                        cRot = c.rot - (1 - EaseOutCubic(k)) * c.rotSign * 7f;
                        cAlpha = Mathf.Clamp01((t - c.show) / .06f);
                        exScale = 1 + .06f * ex;
                        break;
                    }
                case CapAnim.Shake:
                    {
                        float u = Mathf.Max(0, t - c.show);
                        float k = Mathf.Clamp01(u / .1f);
                        cScale = Mathf.Lerp(1.25f, 1f, EaseOutCubic(k));
                        float amp = 16f * Mathf.Exp(-u * 5.5f) + 1.2f;
                        cOff = new Vector2(Mathf.Sin(t * 71f + 1.3f) * amp, Mathf.Sin(t * 53f + .4f) * amp * .7f);
                        cRot += Mathf.Sin(t * 47f) * amp * .1f;
                        cAlpha = Mathf.Clamp01(u / .05f);
                        break;
                    }
                case CapAnim.Soft:
                    cAlpha = 1; cOff.y = ex * 12f; break;
                case CapAnim.Pop: case CapAnim.Squash: case CapAnim.Wave: case CapAnim.Type: case CapAnim.Stack:
                    exScale = 1 - .1f * ex; break;
                default: // Base, Stamp, Swipe, Big
                    cAlpha = ein; cScale = .94f + .06f * EaseOutCubic(ein); break;
            }
            cAlpha *= exA; cScale *= exScale;

            var outline = theme.outlineColor;
            for (int i = 0; i < n; i++)
            {
                float wt = t - c.ws[i] + Lead;
                bool spoken = wt >= 0, isKey = i == c.key, hl = c.highlight && i == cur;
                var g = new CapGlyph
                {
                    text = c.text[i], size = c.size[i], style = StyleOf(c), color = theme.text, outline = outline,
                    outlineDist = theme.outline * Mathf.Max(1f, c.size[i] / (float)theme.size * .8f), scale = Vector2.one
                };
                Vector2 off = c.off[i]; float a = 1, wrot = 0; Vector2 sc = Vector2.one;
                Color accent = c.keyColor;
                switch (c.anim)
                {
                    case CapAnim.Base:
                        g.color = c.emph[i] || hl ? theme.accent : theme.text; break;
                    case CapAnim.Pop:
                        {
                            if (!spoken) continue;
                            float k = Mathf.Clamp01(wt / .2f);
                            float s = Mathf.LerpUnclamped(.35f, 1f, BackOut(k, 2.2f)); sc = new Vector2(s, s);
                            a = Mathf.Clamp01(wt / .06f);
                            g.color = c.emph[i] || isKey ? accent : hl ? theme.accent : theme.text;
                            break;
                        }
                    case CapAnim.Slide: case CapAnim.Punch:
                        a = spoken ? 1 : .45f;
                        g.color = spoken && (c.emph[i] || isKey) ? accent : theme.text;
                        break;
                    case CapAnim.Type:
                        {
                            if (!spoken) continue;
                            var w = c.text[i];
                            float dur = Mathf.Clamp((c.we[i] - c.ws[i]) * .7f, .08f, .3f);
                            int nc = Mathf.Clamp(Mathf.CeilToInt(w.Length * Mathf.Clamp01(wt / dur)), 1, w.Length);
                            g.text = c.prefix[i][nc]; g.pivotLeft = true;
                            off.x -= c.width[i] / 2;
                            g.color = c.emph[i] || isKey ? accent : theme.text;
                            break;
                        }
                    case CapAnim.Stack:
                        {
                            if (i != Mathf.Max(cur, 0)) continue;
                            float k = Mathf.Clamp01(Mathf.Max(0, wt) / .14f);
                            float s = Mathf.Lerp(1.4f, 1f, EaseOutCubic(k)); sc = new Vector2(s, s);
                            a = Mathf.Clamp01(Mathf.Max(0, wt) / .05f);
                            wrot = (i % 2 == 0 ? 2f : -2f) * c.rotSign;
                            g.color = isKey || c.emph[i] ? accent : theme.text;
                            break;
                        }
                    case CapAnim.Shake:
                        g.color = isKey || c.emph[i] ? accent : theme.text;
                        if (isKey) off += new Vector2(Mathf.Sin(t * 90f + i) * 2.5f, Mathf.Cos(t * 83f) * 2.5f);
                        a = spoken ? 1 : .6f;
                        break;
                    case CapAnim.Wave:
                        {
                            if (!spoken) continue;
                            float k = Mathf.Clamp01(wt / .16f);
                            float s = Mathf.LerpUnclamped(.6f, 1f, BackOut(k, 1.8f)); sc = new Vector2(s, s);
                            float amp = Mathf.Min(1f, wt / .25f);
                            off.y += Mathf.Sin(t * 5.5f + i * .8f) * 9f * amp;
                            wrot = Mathf.Sin(t * 4.5f + i * 1.1f) * 3f * amp;
                            a = Mathf.Clamp01(wt / .06f);
                            g.color = isKey || c.emph[i] ? accent : hl ? theme.accent : theme.text;
                            break;
                        }
                    case CapAnim.Soft:
                        {
                            float k = Smooth(Mathf.Clamp01((wt + .05f) / .45f));
                            a = k; off.y += (1 - k) * 16f;
                            g.color = isKey || c.emph[i] ? theme.cool : theme.softText;
                            g.outline = new Color(outline.r, outline.g, outline.b, outline.a * .7f);
                            g.glow = new Color(theme.cool.r, theme.cool.g, theme.cool.b, .32f); g.glowDist = 7f;
                            break;
                        }
                    case CapAnim.Squash:
                        {
                            if (!spoken) continue;
                            float k = wt / .24f; float sx, sy;
                            if (k < .35f) { float q = k / .35f; sx = Mathf.Lerp(.55f, 1.25f, q); sy = Mathf.Lerp(1.5f, .78f, q); off.y += (1 - q) * 28f; }
                            else { float e = (k - .35f) / .65f; float d = Mathf.Exp(-e * 4f) * Mathf.Cos(e * 9f); sx = 1 + .25f * d; sy = 1 - .22f * d; }
                            sc = new Vector2(sx, sy);
                            a = Mathf.Clamp01(wt / .05f);
                            g.color = isKey || c.emph[i] ? accent : theme.text;
                            break;
                        }
                    case CapAnim.Stamp:
                        if (!isKey) { g.color = c.emph[i] || hl ? theme.accent : theme.text; break; }
                        {
                            if (!spoken) continue;
                            float k = Mathf.Clamp01(wt / .11f);
                            float s = Mathf.Lerp(2.4f, 1f, k * k); sc = new Vector2(s, s);
                            a = Mathf.Clamp01(wt / .04f);
                            if (k >= 1) { float d = wt - .11f, amp = 6f * Mathf.Exp(-d * 22f); off += new Vector2(Mathf.Sin(d * 120f) * amp, Mathf.Cos(d * 97f) * amp); }
                            wrot = -c.rotSign * 6f;
                            g.color = accent;
                            break;
                        }
                    case CapAnim.Swipe:
                        g.color = c.emph[i] || (hl && !isKey) ? theme.accent : theme.text;
                        if (isKey && spoken)
                        {
                            float p = EaseOutCubic(Mathf.Clamp01(wt / .18f));
                            float pad = c.size[i] * .18f, bw = (c.width[i] + 2 * pad) * p;
                            bars.Add(new CapBar { pos = off - new Vector2(c.width[i] / 2 + pad, 0), size = new Vector2(bw, c.size[i] * 1.08f), pivotX = 0, rot = -1.5f * c.rotSign, color = accent });
                            if (p > .5f) { g.color = theme.barText; g.outline = new Color(0, 0, 0, 0); }
                        }
                        break;
                    case CapAnim.Big:
                        if (!isKey) { g.color = c.emph[i] || hl ? theme.accent : theme.text; break; }
                        {
                            if (!spoken) continue;
                            float k = Mathf.Clamp01(wt / .2f);
                            float s = Mathf.LerpUnclamped(.3f, 1f, BackOut(k, 2f)); sc = new Vector2(s, s);
                            a = Mathf.Clamp01(wt / .05f);
                            g.color = accent;
                            break;
                        }
                }
                // [captions] colours: yellow (theme accent / mood colour) is the main highlight; each *emphasis* word gets its
                // own non-yellow colour from EmphPalette (user 2026-11-01: "most text yellow, important words other colours")
                if (c.emphColor != null)
                {
                    bool coloured = Mathf.Abs(g.color.r - theme.text.r) + Mathf.Abs(g.color.g - theme.text.g) + Mathf.Abs(g.color.b - theme.text.b) > .05f
                                    && !(g.color.r == theme.barText.r && g.color.g == theme.barText.g && g.color.b == theme.barText.b)
                                    && !(c.anim == CapAnim.Soft);
                    if (coloured)
                    {
                        var col = c.emph[i] ? c.emphColor[i] : c.keyColor;
                        g.color = new Color(col.r, col.g, col.b, g.color.a);
                    }
                }
                // chunk transform
                var local = (off + Vector2.zero) * cScale;
                var q2 = Quaternion.Euler(0, 0, cRot);
                Vector2 p2 = q2 * new Vector3(local.x, local.y, 0);
                g.pos = c.center + cOff + p2;
                g.rot = cRot + wrot;
                g.scale = sc * cScale;
                float al = Mathf.Clamp01(a * cAlpha);
                g.color.a *= al;
                if (al <= .002f) continue;
                glyphs.Add(g);
            }
            // bars follow the chunk transform too
            for (int b = 0; b < bars.Count; b++)
            {
                var bar = bars[b];
                var local = bar.pos * cScale; Vector2 p2 = Quaternion.Euler(0, 0, cRot) * new Vector3(local.x, local.y, 0);
                bar.pos = c.center + cOff + p2; bar.size *= cScale; bar.rot += cRot; bar.color.a *= cAlpha;
                bars[b] = bar;
            }
        }

        // ------------------------------------------------------------------ helpers

        static float EaseOutCubic(float x) { x = 1 - x; return 1 - x * x * x; }
        static float BackOut(float x, float s) { x -= 1; return 1 + (s + 1) * x * x * x + s * x * x; }
        static float Smooth(float x) { x = Mathf.Clamp01(x); return x * x * (3 - 2 * x); }

        static uint Hash(string s)
        {
            uint h = 2166136261;
            foreach (char ch in s) { h ^= ch; h *= 16777619; }
            return h;
        }
        static float H01(uint seed, int k)
        {
            uint h = seed ^ (uint)(k * 0x27D4EB2D);
            h ^= h >> 15; h *= 0x2C1B3C6D; h ^= h >> 12; h *= 0x297A2D39; h ^= h >> 15;
            return (h & 0xFFFFFF) / 16777216f;
        }

        static string Core(string w)
        {
            if (string.IsNullOrEmpty(w)) return "";
            var sb = new StringBuilder(w.Length);
            foreach (char c in w) if (char.IsLetterOrDigit(c) || c == '\'' || c == '$' || c == '%') sb.Append(c);
            return sb.ToString();
        }
        static bool IsCaps(string core)
        {
            int letters = 0;
            foreach (char c in core) { if (char.IsLetter(c)) { letters++; if (!char.IsUpper(c)) return false; } }
            return letters >= 2;
        }
        static bool HasDigit(string s) { foreach (char c in s) if (char.IsDigit(c)) return true; return false; }
        static bool EndsSentence(string w)
        {
            if (string.IsNullOrEmpty(w)) return true;
            char c = w[w.Length - 1];
            return c == '.' || c == '!' || c == '?' || c == ':' || c == '"';
        }

        static string MoodCat(string m)
        {
            switch ((m ?? "").ToLowerInvariant())
            {
                case "angry": case "mad": case "annoyed": case "furious": case "rage": case "grumpy": return "angry";
                case "surprised": case "shocked": case "scared": case "shock": case "wow": case "fear": case "afraid": return "surprise";
                case "happy": case "joy": case "laugh": case "excited": case "silly": case "smug": case "love": case "playful": case "proud": case "cheerful": return "happy";
                case "sad": case "cry": case "crying": case "hurt": case "tired": case "emotional": case "sorry": case "lonely": case "soft": case "worried": return "sad";
                default: return "neutral";
            }
        }

        static bool IsPlain(string s)
        {
            switch ((s ?? "").ToLowerInvariant()) { case "base": case "plain": case "none": case "clean": case "normal": case "off": return true; }
            return false;
        }

        public static CapAnim ParseAnim(string s)
        {
            switch ((s ?? "").ToLowerInvariant())
            {
                case "pop": return CapAnim.Pop;
                case "slide": case "slide-in": return CapAnim.Slide;
                case "type": case "typewriter": case "typing": return CapAnim.Type;
                case "stack": case "word": case "wordstack": case "word-stack": return CapAnim.Stack;
                case "shake": case "angry": return CapAnim.Shake;
                case "wave": case "wobble": case "happy": return CapAnim.Wave;
                case "soft": case "fade": case "glow": case "sad": return CapAnim.Soft;
                case "squash": case "bounce": case "squash-stretch": return CapAnim.Squash;
                case "punch": case "punch-in": return CapAnim.Punch;
                case "stamp": return CapAnim.Stamp;
                case "swipe": case "highlight": case "marker": return CapAnim.Swipe;
                case "big": case "keyword": case "huge": return CapAnim.Big;
                default: return CapAnim.Pop;
            }
        }

        static CapPos ParsePos(string s)
        {
            switch ((s ?? "").ToLowerInvariant())
            {
                case "base": case "bottom": return CapPos.Base;
                case "top": return CapPos.Top;
                case "center": case "centre": case "low": case "middle": return CapPos.Low;
                case "head": case "shoulder": return CapPos.Head;
                case "left": return CapPos.Left;
                case "right": return CapPos.Right;
                default: return CapPos.Auto;
            }
        }

        static float ToF(object o)
        {
            switch (o) { case double d: return (float)d; case float f: return f; case int i: return i; case long l: return l; default: return .5f; }
        }

        public static string NormalizeStyle(string style)
        {
            if (string.IsNullOrEmpty(style)) return "phrase";
            switch (style.ToLowerInvariant()) { case "off": return "off"; case "word": return "word"; case "line": return "line"; default: return "phrase"; }
        }

        static bool EndsPhrase(string w, string style)
        {
            int i = w.Length - 1;
            while (i >= 0 && (w[i] == '"' || w[i] == '\'' || w[i] == ')' || w[i] == ']' || w[i] == '”' || w[i] == '’')) i--;
            if (i < 0) return false;
            char c = w[i];
            if (c == '.' || c == '!' || c == '?') return true;
            return style == "phrase" && (c == ',' || c == ';');
        }
    }
}
