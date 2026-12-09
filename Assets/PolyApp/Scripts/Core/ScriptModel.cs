// The scene script, parsed into plain C# objects, plus voice-driven timing.
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace PolyApp
{
    public class CastDef
    {
        public string id, type, name, voice, gait = "", runGait = "", mood = "neutral";
        public Vector3 at;
        public float facing;
        public bool narrator;
        public bool hidden;
        public string color;         // [tint] "#RRGGBB" / colour name: multiplies the main body materials (alternative-colour bots)
        public float tint = 1f;      // [tint] 0..1 strength of "color"
        public string seed;          // [rig debug] cast "seed": id used for the gesture / living-motion randomness (default: id)
        public Dictionary<string, object> raw; // [extras] the cast entry as written (outfit, hat, ... for type "extra")
    }

    /// <summary>One timeline event. scriptT = time written in the script, T = time after voice timing is resolved.</summary>
    public class Ev
    {
        public float scriptT, T;
        public string kind, who;
        public Dictionary<string, object> d;
        public int order;
        public float F(string k, float def = 0) => d.F(k, def);
        public string S(string k, string def = null) => d.S(k, def);
    }

    /// <summary>A spoken line (narration or say).</summary>
    public class Line
    {
        public float scriptT;
        public string text, spoken, who;
        public bool face;
        public bool isSay;                   // a "say" of a cast member (timeline), not narration
        public bool dubbed;                  // [dub] line key "dub": the voice speaks THAT text (another language); "text" stays the caption (subtitle)
        public float scriptDur;              // optional "dur" from the script
        public object caption;               // [captions] the line's "caption" value as written (false | "pop" | {style, pos, anim, big})
        public string mood;                  // [captions] optional "mood" of the line (caption treatment); null = cast mood at the line
        public string head;                  // [talk head] optional head-motion style while speaking (see Director.TalkHead)
        public bool still;                   // [thought] "still": true = the speaker stays perfectly stable (no head talk, no talking idle layer): an inner thought
        public object bubble;                // [bubbles] optional floating-dialogue setting of the line (false | emotion name)
        public int take;                     // [voice parts] optional "take": 1..N = which voice part records this line (0 = automatic)
        public VoiceLine voice;              // null until generated / found in the cache
        public float start, end;             // resolved absolute times
        public readonly List<CaptionWord> words = new List<CaptionWord>(); // absolute times, filled by ResolveTiming
        public float Length => voice != null ? voice.Duration : EstimateLength();
        public float EstimateLength()
        {
            var w = Voice.EstimateWords(dubbed ? (text ?? "").Replace("*", "") : spoken);   // [dub] a dub in a language without spaces would count as one word
            float est = w.Count > 0 ? w[w.Count - 1].end + 0.15f : 0.5f;
            return scriptDur > 0 ? Mathf.Max(scriptDur, 0.3f) : est;
        }
    }

    public class ScriptModel
    {
        public Dictionary<string, object> raw;
        public string title = "Untitled";
        public bool portrait = true;
        public float scriptDuration;
        public float duration;                 // resolved
        public string worldPreset = "dorm", worldTime = "day";
        public string filter = "cinematic";
        public float filterStrength = 1;
        public Dictionary<string, object> filterParams;   // slider values given in the script's "filter" object
        public string captionStyle = "phrase";
        public string captionTheme = "clean";  // [captions] clean | bold | soft
        public float captionVariety = 0.35f;   // [captions] 0 = always the base caption, 1 = lots of treatments
        public string watermark;
        public float handheld = 0.25f;
        /// <summary>The script's "music" value as written (string / object / list / null); MusicSystem resolves and renders it.</summary>
        public object musicRaw;
        /// <summary>[music bind fix] true while scripts are parsed only to read them (no music binding).</summary>
        public static bool ParseOnly;
        /// <summary>Legacy single-file music fields: always empty now (MusicSystem plays files and built-in tracks).</summary>
        public string musicFile; public float musicVol = 0.35f; public float musicStart;
        public readonly List<CastDef> cast = new List<CastDef>();
        public readonly List<Ev> events = new List<Ev>();
        public readonly List<Line> lines = new List<Line>();

        // ---------- parsing ----------
        public static ScriptModel Parse(string json, out string error)
        {
            error = null;
            Dictionary<string, object> d;
            try { d = Json.Parse(json) as Dictionary<string, object>; }
            catch (Exception e) { error = "JSON error: " + e.Message; return null; }
            if (d == null) { error = "The script must be a JSON object { ... }"; return null; }

            var m = new ScriptModel { raw = d };
            m.title = d.S("title", "Untitled");
            var fmt = d.S("format", "9:16");
            m.portrait = !(fmt == "16:9" || fmt == "landscape");
            m.scriptDuration = d.F("duration", 0);

            var w = d.O("world");
            if (w != null) { m.worldPreset = w.S("preset", "dorm"); m.worldTime = w.S("time", "day"); }
            else if (d.Get("world") is string ws) m.worldPreset = ws;
            if (d.Has("time") && d.Get("time") is string ts) m.worldTime = ts;

            var f = d.Get("filter");
            if (f is string fs) m.filter = fs;
            else if (f is Dictionary<string, object> fo) { m.filter = fo.S("style", "cinematic"); m.filterStrength = fo.F("strength", 1); m.filterParams = fo; }
            else m.filter = m.portrait ? "cinematic" : "cinematic";

            var cap = d.Get("captions");
            if (cap is Dictionary<string, object> co)
            {
                // [captions] "style" is the chunking (phrase | word | line | off) or a theme name (clean | bold | soft)
                string st = co.S("style", "phrase"), stl = (st ?? "").ToLowerInvariant();
                if (stl == "phrase" || stl == "word" || stl == "line" || stl == "off") m.captionStyle = stl; else m.captionTheme = st;
                m.captionStyle = co.S("mode", m.captionStyle);
                m.captionTheme = co.S("theme", m.captionTheme);
                m.captionVariety = Mathf.Clamp01(co.F("variety", 0.35f));
            }
            else if (cap is string cs) { var csl = cs.ToLowerInvariant(); if (csl == "phrase" || csl == "word" || csl == "line" || csl == "off") m.captionStyle = csl; else m.captionTheme = cs; } // [captions]
            else if (cap is bool cb && !cb) m.captionStyle = "off";

            var wm = d.Get("watermark");
            if (wm is bool wb && !wb) m.watermark = "";
            else if (wm is string wstr) m.watermark = wstr;
            else if (wm is Dictionary<string, object> wo) m.watermark = wo.S("text", null);
            if (m.watermark == null) m.watermark = ""; // no watermark unless the script asks: "watermark": "@NoaExplains"

            var cam = d.O("camera");
            if (cam != null) m.handheld = cam.F("handheld", 0.25f);
            if (!ParseOnly) GlbWorld.KeepCameraInside = cam != null && cam.B("inside", false);   // keep the camera inside the room walls

            // music (Polybox syntax): "chamber" | {"track": .., "vol": ..} | {"file": "song.mp3", "vol": ..} | "none" | [{t, track|file}, ...]
            m.musicRaw = d.Get("music");

            // cast
            var castL = d.L("cast");
            if (castL != null)
                foreach (var o in castL)
                {
                    if (!(o is Dictionary<string, object> c)) continue;
                    var cd = new CastDef
                    {
                        id = c.S("id", "noa"),
                        type = c.S("type", "noa").ToLowerInvariant(),
                        voice = c.S("voice", null),
                        gait = c.S("gait", ""),
                        runGait = c.S("run_gait", ""),
                        facing = c.F("facing", 0),
                        mood = c.S("mood", "neutral"),
                        hidden = c.B("hidden", false),
                        color = c.S("color", null),      // [tint]
                        tint = c.F("tint", 1f),          // [tint]
                        seed = c.S("seed", null),        // [rig debug]
                        raw = c,                         // [extras]
                    };
                    cd.name = c.S("name", cd.id);
                    cd.at = JsonExt.Vec(c.Get("at")) ?? Vector3.zero;
                    cd.narrator = c.Has("narrator") ? c.B("narrator") : cd.type == "noa";
                    m.cast.Add(cd);
                }
            if (m.cast.Count == 0) m.cast.Add(new CastDef { id = "noa", type = "noa", name = "Noa", narrator = true, at = new Vector3(0, 0, 0.6f) });
            // keep only characters we can show (Noa for now); others are mapped to noa so scripts still play
            string narratorId = null;
            foreach (var c in m.cast) if (c.narrator) { narratorId = c.id; break; }
            if (narratorId == null) narratorId = m.cast[0].id;

            // timeline
            int order = 0;
            var tl = d.L("timeline");
            if (tl != null)
                foreach (var o in tl)
                {
                    if (!(o is Dictionary<string, object> e)) continue;
                    var ev = new Ev { scriptT = e.F("t", 0), kind = (e.S("do", "") ?? "").ToLowerInvariant(), who = e.S("who", null), d = e, order = order++ };
                    if (ev.kind == "say") // speech of a cast member -> a line
                    {
                        var sl = MakeLine(e, ev.who ?? narratorId); sl.isSay = true;
                        m.lines.Add(sl);
                        continue;
                    }
                    m.events.Add(ev);
                }

            var nar = d.L("narration");
            if (nar != null)
                foreach (var o in nar)
                    if (o is Dictionary<string, object> n) m.lines.Add(MakeLine(n, n.S("who", narratorId)));

            m.events.Sort((a, b) => a.scriptT != b.scriptT ? a.scriptT.CompareTo(b.scriptT) : a.order.CompareTo(b.order));
            m.lines.Sort((a, b) => a.scriptT.CompareTo(b.scriptT));
            m.ResolveTiming();
            return m;
        }

        static Line MakeLine(Dictionary<string, object> n, string who)
        {
            var text = n.S("text", "") ?? "";
            // [thought 2026-11-11] a character line written whole inside *...* ("[quiet] *It's for him.*") is an inner THOUGHT:
            // not narration and not said aloud. It shows once, as soft grey words by the head (never also as a caption), and the
            // body stays still. Explicit "caption" / "bubble" / "still" on the line still win.
            string bare = System.Text.RegularExpressions.Regex.Replace(text, @"\[[^\]]*\]", " ").Trim();
            bool thought = who != null && who != "narrator" && bare.Length > 2 && bare[0] == '*' && bare[bare.Length - 1] == '*' && bare.IndexOf('*', 1) == bare.Length - 1;
            if (thought) return new Line
            {
                scriptT = n.F("t", 0), text = text, spoken = StripForSpeech(n.S("dub", null) ?? text), dubbed = n.Has("dub"), who = who, face = n.B("face", false), scriptDur = n.F("dur", 0),
                caption = n.Has("caption") ? n.Get("caption") : (object)false, mood = n.S("mood", null), take = n.I("take", 0),
                still = n.B("still", true), head = n.S("head", null), bubble = n.Has("bubble") ? n.Get("bubble") : "thinking",
            };
            return new Line
            {
                scriptT = n.F("t", 0),
                text = text,
                spoken = StripForSpeech(n.S("dub", null) ?? text), dubbed = n.Has("dub"),
                who = who,
                face = n.B("face", false),
                scriptDur = n.F("dur", 0),
                caption = n.Get("caption"),   // [captions]
                mood = n.S("mood", null),     // [captions]
                take = n.I("take", 0),        // [voice parts]
                still = n.B("still", false),  // [thought]
                head = n.S("head", null),     // [talk head] nod | tilt | lean | shake | bob | emphatic | glance | proud | nervous | drift | none
                bubble = n.Get("bubble"),     // [bubbles] false = no floating dialogue for this line; "shout" | "scared" | ... = its emotion
            };
        }

        // ---------- [voice parts] ----------
        /// <summary>Top-level "voice_parts": N (default 1) = the voiceover is recorded as N separate Text-to-Dialogue takes,
        /// so one bad part can be redone alone. Returns index groups into <paramref name="spoken"/> (consecutive, in order).
        /// Lines with "take": 1..N decide the split themselves (a line without one stays in the previous line's part).
        /// Otherwise each cut goes near a 1/N point of the script, preferring the line just after a scene change (a scene
        /// change up to 12 % of the script away wins over a plain line at the exact point). Uses SCRIPT times only, so the
        /// parts (and their cache keys) never move when voice timing changes.</summary>
        public List<List<int>> VoiceParts(List<Line> spoken, int overrideParts = 0)
        {
            var res = new List<List<int>>(); int n = spoken.Count;
            if (n == 0) return res;
            var cuts = new List<int>(); // first line of parts 2..N
            bool explicitTakes = false; foreach (var l in spoken) if (l.take > 0) { explicitTakes = true; break; }
            if (explicitTakes && overrideParts <= 0)
            {
                int cur = spoken[0].take > 0 ? spoken[0].take : 1;
                for (int i = 1; i < n; i++) { int tk = spoken[i].take > 0 ? spoken[i].take : cur; if (tk != cur) cuts.Add(i); cur = tk; }
            }
            else
            {
                int parts = Mathf.Clamp(overrideParts > 0 ? overrideParts : raw != null ? raw.I("voice_parts", 1) : 1, 1, n);
                float a = spoken[0].scriptT, span = Mathf.Max(0.001f, spoken[n - 1].scriptT - a);
                var sceneCut = new bool[n];
                foreach (var e in events)
                    if (e.kind == "scene")
                        for (int i = 1; i < n; i++)
                            if (e.scriptT > spoken[i - 1].scriptT && e.scriptT <= spoken[i].scriptT) { sceneCut[i] = true; break; }
                int prev = 0;
                for (int k = 1; k < parts; k++)
                {
                    float target = a + span * k / parts;
                    int best = -1; float bs = float.MaxValue;
                    for (int i = prev + 1; i <= n - (parts - k); i++)
                    {
                        float s = Mathf.Abs(spoken[i].scriptT - target) + (sceneCut[i] ? 0 : 0.12f * span);
                        if (s < bs) { bs = s; best = i; }
                    }
                    if (best < 0) break;
                    cuts.Add(best); prev = best;
                }
            }
            int from = 0;
            foreach (int c in cuts) { var g = new List<int>(); for (int i = from; i < c; i++) g.Add(i); if (g.Count > 0) res.Add(g); from = c; }
            { var g = new List<int>(); for (int i = from; i < n; i++) g.Add(i); if (g.Count > 0) res.Add(g); }
            return res;
        }

        /// <summary>Remove *emphasis* asterisks for the voice (captions keep them for highlighting).</summary>
        public static string StripForSpeech(string s) => (s ?? "").Replace("*", "");

        // ---------- timing ----------
        /// <summary>Lines never overlap: each starts at its script time pushed later by the delay built up so far, and at
        /// least 0.1 s after the previous line ends. Events between lines are shifted by the same running delay, so actions
        /// stay in step with the words around them.</summary>
        public void ResolveTiming()
        {
            // Like Polybox planTiming: "fit" pushes later lines so nothing overlaps; "cut dead air" (tight, default on) also
            // pulls lines together to a short gap unless the script deliberately left a beat (> .9 s of silence).
            float gap = Silence.LineGap;
            bool tight = Silence.CutDeadAir;
            var anchors = new List<KeyValuePair<float, float>>(); // (script time, new time)
            Line prev = null; float prevNew = 0;
            foreach (var l in lines)
            {
                float ns = l.scriptT;
                if (prev != null)
                {
                    float offset = prevNew - prev.scriptT, natural = l.scriptT + offset, minStart = prevNew + prev.Length + gap;
                    if (tight && prev.voice != null)
                    {
                        float silence = l.scriptT - (prev.scriptT + prev.EstimateLength());
                        ns = silence > 0.9f ? Mathf.Max(minStart, prevNew + prev.Length + silence) : minStart;
                    }
                    else ns = Mathf.Max(natural, minStart);
                    ns = Mathf.Max(ns, prevNew + 0.05f);
                }
                anchors.Add(new KeyValuePair<float, float>(l.scriptT, ns));
                l.start = ns; l.end = ns + l.Length;
                prev = l; prevNew = ns;

                // words with absolute times (captions keep the *emphasis* marks of the original text)
                l.words.Clear();
                List<WordTiming> wt = l.voice != null && l.voice.words != null && l.voice.words.Count > 0 ? l.voice.words : Voice.EstimateWords(l.spoken);
                // [audio tags] ([excited], [nervous laugh]) are not spoken words: without stripping them the word count never
                // matched the voice, so every *emphasis* mark was lost and the captions stayed flat
                var orig = System.Text.RegularExpressions.Regex.Replace(l.text ?? "", @"\[[^\]]*\]", " ").Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                float scale = 1;
                if (l.voice == null && wt.Count > 0 && l.scriptDur > 0) scale = l.scriptDur / Mathf.Max(0.1f, wt[wt.Count - 1].end);
                if (l.dubbed)
                {
                    // [dub] the voice speaks another language than the caption: the caption (subtitle) words share the
                    // line's length by their letters instead of following the voice's own word times
                    float len = Mathf.Max(0.2f, l.Length - 0.1f), tot = 0, acc = 0;
                    foreach (var o in orig) tot += o.Length + 1;
                    foreach (var o in orig)
                    {
                        float a = acc / Mathf.Max(1f, tot); acc += o.Length + 1;
                        l.words.Add(new CaptionWord { word = o, start = ns + a * len, end = ns + acc / Mathf.Max(1f, tot) * len });
                    }
                }
                else for (int i = 0; i < wt.Count; i++)
                {
                    var word = i < orig.Length && orig.Length == wt.Count ? orig[i] : wt[i].word;
                    l.words.Add(new CaptionWord { word = word, start = ns + wt[i].start * scale, end = ns + wt[i].end * scale });
                }
            }

            float Warp(float t)
            {
                if (anchors.Count == 0) return t;
                if (t <= anchors[0].Key) return t + (anchors[0].Value - anchors[0].Key);
                for (int i = 1; i < anchors.Count; i++)
                {
                    float a0 = anchors[i - 1].Key, b0 = anchors[i - 1].Value, a1 = anchors[i].Key, b1 = anchors[i].Value;
                    if (t < a1) return a1 - a0 < 1e-6f ? b1 : b0 + (t - a0) / (a1 - a0) * (b1 - b0);
                }
                var last = anchors[anchors.Count - 1];
                return last.Value + (t - last.Key);
            }

            warpAnchors = anchors; // [pose edit] kept for ToTime / ToScriptTime
            foreach (var e in events) e.T = Warp(e.scriptT);
            events.Sort((x, y) => x.T != y.T ? x.T.CompareTo(y.T) : x.order.CompareTo(y.order));

            float lastLine = lines.Count > 0 ? lines[lines.Count - 1].end + 0.6f : 0;
            float lastEv = 0;
            foreach (var e in events) lastEv = Mathf.Max(lastEv, e.T + e.F("dur", 0));
            duration = Mathf.Max(scriptDuration > 0 ? Warp(scriptDuration) : 0, lastLine, lastEv + 0.5f, 3f);

            // background music follows the resolved timing (ducks under every line); renders off the main thread.
            // [music bind fix 2026-11-07] scripts parsed only to be read (voice-cache scan) must NOT take over the music
            // of the open script: the scan bound ~50 other scripts and the last one won (open script went silent).
            if (ParseOnly) return;
            try { MusicSystem.Bind(this); } catch (Exception e) { Debug.LogWarning("[Music] " + e.Message); }
        }

        // [pose edit] script time <-> resolved (voice-timed) time, same piecewise mapping ResolveTiming uses for events
        List<KeyValuePair<float, float>> warpAnchors;
        /// <summary>Script time -> resolved time (like an event's T).</summary>
        public float ToTime(float scriptT) => MapTime(scriptT, false);
        /// <summary>Resolved time -> script time (what an editor writes as "t" so the event lands at that moment).</summary>
        public float ToScriptTime(float T) => MapTime(T, true);
        float MapTime(float t, bool inverse)
        {
            var a = warpAnchors;
            if (a == null || a.Count == 0) return t;
            float K(int i) => inverse ? a[i].Value : a[i].Key;
            float V(int i) => inverse ? a[i].Key : a[i].Value;
            if (t <= K(0)) return t + (V(0) - K(0));
            for (int i = 1; i < a.Count; i++)
            {
                float a0 = K(i - 1), b0 = V(i - 1), a1 = K(i), b1 = V(i);
                if (t < a1) return a1 - a0 < 1e-6f ? b1 : b0 + (t - a0) / (a1 - a0) * (b1 - b0);
            }
            return V(a.Count - 1) + (t - K(a.Count - 1));
        }

        /// <summary>All caption words of all lines (absolute times, sorted).</summary>
        public List<CaptionWord> AllWords()
        {
            var r = new List<CaptionWord>();
            foreach (var l in lines) r.AddRange(l.words);
            return r;
        }

        public CastDef Cast(string id)
        {
            foreach (var c in cast) if (c.id == id) return c;
            return null;
        }
    }
}
