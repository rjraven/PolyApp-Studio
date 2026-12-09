// [lint] Script inputs that used to be dropped without a word now give a warning (LintScript, run once from Setup):
//   unknown verb, unknown / missing "who", look / turn / camera targets that do not exist, unknown camera move,
//   a line spoken by nobody in the cast.  Nothing is changed in how a script plays: warnings only.
// DirectorNotes() = the read-only "/lint" route (director's checklist as numbers, no rendering):
//   statues (a visible cast member with nothing written for N s), one clip looping for a long time, two people starting
//   the same clip together (lockstep), shots held too long, the same shot twice in a row.
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public partial class Director
    {
        // every "do" some part of the engine reads (Director, CameraRig, SceneStage, hand items, effects, audio)
        static readonly HashSet<string> KnownVerbs = new HashSet<string>
        {
            "walk", "run", "go", "turn", "face", "action", "play", "mood", "look", "hand", "hands", "reach", "pose", "place",
            "stairs", "elevator", "lift", "hide", "show", "appear", "disappear", "say",
            "camera", "cam", "shot", "cam_opts", "shake", "tremble", "shiver", "bounce", "kick", "impact", "focus", "zoom_face", "punch",
            "filter", "fx", "title", "label", "credit", "fade", "scene",
            "sfx", "sound", "video", "clip_video", "screen_video", "image", "screen_image",
            "prop", "move_prop", "spawn", "add", "move", "slide", "fly", "orbit", "circle", "scale", "grow", "shrink", "resize",
            "explode", "destroy", "shatter", "spill", "highlight", "bulge", "tide_bulge", "tide",
            "vault_door", "blast_door", "node", "door", "lights", "monitors", "screens", "plants_grow",
            "contact", "hug", "hold", "hold_item", "handheld", "hold_prop",
            "char_light", "char_fill", "burn", "fireball", "slash", "hit_fx", "shadow", "demon", "hit", "hit_planned", "blush", "feel", "jolt",
            "body",   // [perform] acting keys (Core/DirectorPerform.cs)
            "mouth", "chew",   // [mouth] scripted mouth shapes / chewing (Director.cs)
            "panel", "cutin", "cut_in",   // [cut-in] DirectorPanels.cs
        };

        static readonly HashSet<string> CharVerbs = new HashSet<string>
        {
            "walk", "run", "go", "turn", "face", "action", "play", "mood", "look", "hand", "hands", "reach", "pose", "place",
            "stairs", "elevator", "lift", "hide", "show", "body", "mouth", "chew",
        };

        static readonly HashSet<string> CamAnims = new HashSet<string>
        {
            "pan_left", "pan_right", "tilt_up", "tilt_down", "zoom_in", "zoom_out", "push_in", "pull_out", "slide_left", "slide_right",
            "orbit_left", "orbit_right", "crane_up", "crane_down",
            "push", "pushin", "dolly_in", "dolly", "pull", "pullout", "dolly_out", "zoomin", "zoomout", "orbit", "orbitl", "arc_left",
            "orbitr", "arc_right", "crane", "craneup", "cranedown", "track_left", "truck_left", "track_right", "truck_right",
            "none", "static", "hold", "off",
        };

        bool LintResolves(object target, float t)
        {
            if (!(target is string s)) return true;                 // null, [x, z] points, objects: not checked here
            if (s == "camera" || HasCast(s)) return true;
            bool was = crossRefHit;
            bool ok = ResolveTarget(s, t, null, out _, out _);
            crossRefHit = was;
            return ok;
        }

        static string LintShort(string s) => LintShort(s, 28);
        static string LintShort(string s, int max) => string.IsNullOrEmpty(s) ? "" : s.Length > max ? s.Substring(0, max) + "..." : s;

        // ---------------- [lint keys] which event keys exist ----------------
        // Every string literal in the app's own C# files (Assets/PolyApp/Scripts) counts as a key the engine may read: a key
        // that appears nowhere in the code cannot be read by anything. Read once per session (the app runs in the Editor).
        // Keys starting with "_" (or "note" / "comment") are notes and never warn. No source folder = no key check.
        static HashSet<string> lintKeys;
        static bool lintKeysTried;
        static HashSet<string> LintKeys()
        {
            if (lintKeysTried) return lintKeys;
            lintKeysTried = true;
            try
            {
                string dir = System.IO.Path.Combine(Application.dataPath, "PolyApp", "Scripts");
                if (!System.IO.Directory.Exists(dir)) return null;
                var set = new HashSet<string>(System.StringComparer.Ordinal);
                var rx = new System.Text.RegularExpressions.Regex("\"([A-Za-z_][A-Za-z0-9_]{0,40})\"");
                foreach (var f in System.IO.Directory.GetFiles(dir, "*.cs", System.IO.SearchOption.AllDirectories))
                    foreach (var line in System.IO.File.ReadAllLines(f))
                        foreach (System.Text.RegularExpressions.Match m in rx.Matches(LintCode(line))) set.Add(m.Groups[1].Value);   // code only: comments may quote typos as examples
                lintKeys = set;
            }
            catch (System.Exception ex) { Debug.LogWarning("[lint] key list: " + ex.Message); lintKeys = null; }
            return lintKeys;
        }

        /// <summary>The line without its // comment (a // inside a string, e.g. a URL, is kept).</summary>
        static string LintCode(string line)
        {
            bool inStr = false;
            for (int i = 0; i < line.Length; i++)
            {
                char ch = line[i];
                if (inStr) { if (ch == '\\') i++; else if (ch == '"') inStr = false; }
                else if (ch == '"') inStr = true;
                else if (ch == '/' && i + 1 < line.Length && line[i + 1] == '/') return line.Substring(0, i);
            }
            return line;
        }

        static bool LintKeyKnown(string key)
        {
            if (string.IsNullOrEmpty(key) || key[0] == '_') return true;
            string lk = key.ToLowerInvariant();
            if (lk.StartsWith("note") || lk.StartsWith("comment") || lk.StartsWith("//")) return true;
            var set = LintKeys();
            return set == null || set.Contains(key);
        }

        /// <summary>The closest known key (edit distance 1, or 2 for keys of 5+ letters), else null.</summary>
        static string LintNearKey(string key)
        {
            var set = LintKeys(); if (set == null) return null;
            int lim = key.Length >= 5 ? 2 : 1; string best = null; int bd = lim + 1;
            foreach (var s in set)
            {
                if (s.Length < 2 || Mathf.Abs(s.Length - key.Length) > lim || !char.IsLower(s[0])) continue;
                int d = LintDist(key.ToLowerInvariant(), s.ToLowerInvariant(), lim);
                // ties: the longest shared start wins ("sped" -> "speed", not "seed"), then the alphabet
                if (d < bd || (d == bd && best != null && (LintPre(key, s) > LintPre(key, best) || (LintPre(key, s) == LintPre(key, best) && string.CompareOrdinal(s, best) < 0)))) { bd = d; best = s; }
            }
            return bd <= lim ? best : null;
        }

        static int LintPre(string a, string b) { int i = 0; while (i < a.Length && i < b.Length && char.ToLowerInvariant(a[i]) == char.ToLowerInvariant(b[i])) i++; return i; }

        static int LintDist(string a, string b, int lim)
        {
            var prev = new int[b.Length + 1]; var cur = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) prev[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                cur[0] = i; int rowMin = cur[0];
                for (int j = 1; j <= b.Length; j++)
                {
                    cur[j] = Mathf.Min(Mathf.Min(prev[j] + 1, cur[j - 1] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                    rowMin = Mathf.Min(rowMin, cur[j]);
                }
                if (rowMin > lim) return lim + 1;
                var tmp = prev; prev = cur; cur = tmp;
            }
            return prev[b.Length];
        }

        /// <summary>Warnings for script inputs the engine would otherwise drop silently. Called at the end of Setup.</summary>
        // [hold lock] a hand that HOLDS an item (hold_item) is not sent to a body key's home ON the body: the item goes through
        // her (a cup 3 cm into her chest on `chest`). Hold it at the side, in a gesture in the air, or in its own pose.
        static readonly HashSet<string> BodyContactHomes = new HashSet<string> { "chest", "collarbone", "hip", "chin", "cheek", "mouth", "forehead", "hair", "head_hold", "hold_elbow", "hold_arm", "fold", "clasp", "behind_back" };
        void LintHeldHands()
        {
            try
            {
                var holds = new List<(string who, bool left, float t0, float t1, string item)>();
                foreach (var e in M.events)
                {
                    if ((e.kind != "hold_item" && e.kind != "handheld" && e.kind != "hold_prop") || e.who == null) continue;
                    bool left = (e.S("hand", "r") ?? "r").ToLowerInvariant().StartsWith("l");
                    float t1 = e.d.Has("until") ? M.ToTime(e.F("until")) : e.T + e.F("dur", 4f);
                    holds.Add((e.who, left, e.T, t1, e.S("item", "item")));
                }
                if (holds.Count == 0) return;
                foreach (var e in M.events)
                {
                    if (e.kind != "body" || e.who == null) continue;
                    object hv = e.d.Get("hands") ?? e.d.Get("hand"); string hl = null, hr = null;
                    if (hv is string hs) hl = hr = hs;
                    else if (hv is Dictionary<string, object> hd) { hl = hd.S("l", null); hr = hd.S("r", null); }
                    foreach (var h in holds)
                    {
                        if (h.who != e.who || e.T < h.t0 - .01f || e.T > h.t1) continue;
                        string home = h.left ? hl : hr;
                        if (home != null && BodyContactHomes.Contains(home))
                            Warnings.Add($"{e.T:0.0}s body: {e.who}'s {(h.left ? "left" : "right")} hand holds the {h.item} - \"{home}\" pushes it into the body; use side, palm_up, raise, present or point while it is held (hold lock)");
                    }
                }
            }
            catch (System.Exception ex) { Debug.LogWarning("[PolyApp] [lint] held hands: " + ex.Message); }
        }

        void LintScript()
        {
            if (M == null) return;
            LintHeldHands();
            try
            {
                foreach (var e in M.events)
                {
                    string k = e.kind ?? "";
                    string at = $"{e.T:0.0}s";
                    if (k == "") { Warnings.Add($"{at}: a timeline entry has no \"do\" - ignored"); continue; }
                    if (!KnownVerbs.Contains(k)) { Warnings.Add($"{at}: unknown verb \"{k}\" - ignored (check the spelling)"); continue; }

                    bool propEv = Stage != null && Stage.IsPropEvent(e);
                    if (CharVerbs.Contains(k) && !propEv)
                    {
                        bool itemEv = (k == "hide" || k == "show") && e.d.Has("item");
                        if (e.who != null && !HasCast(e.who) && !itemEv)
                            Warnings.Add($"{at} {k}: nobody in the cast (and no prop) is called \"{e.who}\" - ignored");
                        else if (e.who == null && tracks.Count != 1 && k != "look" && !itemEv)
                            Warnings.Add($"{at} {k}: no \"who\" (the cast has {tracks.Count}) - ignored");
                    }

                    // [lint] a sound name with no sample, a mood a block character has no face for: both were silent
                    if (k == "sfx" || k == "sound")
                    {
                        string sn = e.S("name", e.S("sfx", ""));
                        if (string.IsNullOrEmpty(sn)) Warnings.Add($"{at} {k}: no \"name\" - no sound");
                        else if (!Sfx.Exists(sn)) Warnings.Add($"{at} {k}: no sound called \"{sn}\" - silent");
                    }
                    if ((k == "mood" || k == "say") && e.who != null && (e.d.Has("mood") || (k == "mood" && e.d.Has("name"))))
                    {
                        var mch = CharacterOf(e.who); string mo = e.S("mood", k == "mood" ? e.S("name", null) : null);
                        if (mch != null && mch.IsExtra && mo != null && System.Array.IndexOf(ExtraKit.Moods, ExtraBody.NormMood(mo)) < 0)
                            Warnings.Add($"{at} {k}: \"{mo}\" is not a mood of {e.who} - the face stays neutral (use: {string.Join(", ", ExtraKit.Moods)})");
                        // [lint moods] Noa / Roblox / painted faces: the same lookup the face uses (null = no face to check)
                        else if (mch != null && !mch.IsExtra && mo != null && mch.MoodKnown(mo) == false)
                            Warnings.Add($"{at} {k}: \"{mo}\" is not a mood of {e.who} - the face stays neutral (moods: {LintShort(string.Join(", ", mch.MoodList()), 160)})");
                    }

                    // [lint keys] a key no part of the engine reads (a typo such as "sped" / "colour") was dropped without a word
                    foreach (var key in e.d.Keys)
                    {
                        if (LintKeyKnown(key)) continue;
                        string near = LintNearKey(key);
                        Warnings.Add($"{at} {k}: unknown key \"{key}\" - ignored" + (near != null ? $" (did you mean \"{near}\"?)" : "") + " - mark a note with a leading \"_\"");
                    }

                    Stage?.Focus(e.T);
                    if (k == "look" && e.who != null)
                    {
                        var la = e.d.Get("at");
                        if (la is string && !LintResolves(la, e.T)) Warnings.Add($"{at} look: nothing called \"{la}\" - {e.who} keeps looking where they were");
                    }
                    else if ((k == "turn" || k == "face") && !e.d.Has("facing") && !e.d.Has("deg"))
                    {
                        var ta = e.d.Get("to") ?? e.d.Get("at");
                        if (ta is string && !LintResolves(ta, e.T)) Warnings.Add($"{at} {k}: nothing called \"{ta}\" - no turn");
                    }
                    else if (k == "camera" || k == "cam" || k == "shot")
                    {
                        var tg = e.d.Get("target") ?? e.d.Get("who") ?? e.d.Get("at");
                        if (tg is string ts) { if (!e.d.Has("pos") && !LintResolves(ts, e.T)) Warnings.Add($"{at} {k}: target \"{ts}\" is not in the cast / world - the camera uses \"{FirstCastId}\""); }
                        else if (tg is List<object> tl) foreach (var o in tl) if (o is string os && !HasCast(os)) Warnings.Add($"{at} {k}: \"{os}\" is not in the cast");
                        var fr = e.S("from", null);
                        if (fr != null && !HasCast(fr)) Warnings.Add($"{at} {k}: \"from\": \"{fr}\" is not in the cast");
                        var an = e.d.Get("anim");
                        string an1 = an as string ?? (an as Dictionary<string, object>)?.S("type", null);
                        if (!string.IsNullOrEmpty(an1))
                        {
                            string a2 = an1.Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');
                            if (!CamAnims.Contains(a2)) Warnings.Add($"{at} {k}: unknown camera move \"{an1}\" - the shot does not move");
                        }
                        if (e.d.Get("move") is string ms) Warnings.Add($"{at} {k}: \"move\" is a number (seconds of glide); a move name goes in \"anim\" (got \"{ms}\")");
                    }
                }
                Stage?.Focus(0);
                foreach (var l in M.lines)
                    if (l.who != null && !HasCast(l.who)) Warnings.Add($"{l.start:0.0}s line \"{LintShort(l.text)}\": speaker \"{l.who}\" is not in the cast");
            }
            catch (System.Exception ex) { Warnings.Add("[lint] failed: " + ex.Message); }

            // one of each (the camera is built twice during Setup, so its warnings came double)
            var seen = new HashSet<string>(); int w = 0;
            for (int i = 0; i < Warnings.Count; i++) if (seen.Add(Warnings[i])) Warnings[w++] = Warnings[i];
            Warnings.RemoveRange(w, Warnings.Count - w);
        }

        // ---------------- [alive] OPT-IN automatic idle life ----------------
        // "alive": true (script top; per cast member true / false) | {"from": s, "to": s, "off": [[t0, t1], ...], "every": [6.5, 10], "pool": ["clip", ...]}
        // While a cast member STANDS with no clip of their own and is not speaking, the engine chains idle clips: a different
        // clip every 6.5-10 s, speed 0.9-1.1, each person on their own order and phase, a mood clip for happy / scared / thinking.
        // So nobody is a statue and no loop is seen twice. Walks, sits, lying, held poses, scripted clips and the speaker's
        // own lines are untouched. Default OFF: scripts without "alive" render unchanged.
        // Pool = idles that are clean in pose_check on a block male and a block girl. Not in the pool: mb_idle_stretch (elbows
        // bend backwards), ual_idle (lower leg twist), mx_idle_look_around (a block male's body dips 4 cm under the floor and
        // the neck twists 72 deg; with ground_clamp the feet float 5 cm instead).
        static readonly string[] LifePool = { "mb_idle_shift", "mb_idle_look", "mx_idle_weight_shift", "mx_idle_breathing", "mx_idle_bored", "mb_idle_fold" };
        readonly Dictionary<string, int> lifeCount = new Dictionary<string, int>();

        static uint LifeHash(string s) { uint h = 2166136261; foreach (char c in s ?? "") { h ^= c; h *= 16777619; } return h; }

        static string LifeMoodClip(string mood)
        {
            switch ((mood ?? "").ToLowerInvariant())
            {
                case "happy": case "joy": case "grin": case "smile": case "excited": case "laugh": return "mx_idle_happy";
                // no automatic clip for sad: mx_idle_sad stands still (holds of 2.7-6.1 s measured) - a sad beat is written by hand
                case "scared": case "worried": case "nervous": case "panicked": return "mx_idle_nervous_look";
                case "thinking": case "confused": case "suspicious": return "mx_idle_thinking";
            }
            return null;
        }

        Dictionary<string, object> LifeCounts() { var r = new Dictionary<string, object>(); foreach (var kv in lifeCount) r[kv.Key] = kv.Value; return r; }

        void AutoLife()
        {
            lifeCount.Clear();
            if (M?.raw == null) return;
            var cfg = M.raw.Get("alive");
            var co = cfg as Dictionary<string, object>;
            bool global = co != null || (cfg is bool gb && gb);
            float D = Duration;
            float from = co != null && co.Has("from") ? M.ToTime(co.F("from", 0)) : 0f, to = co != null && co.Has("to") ? M.ToTime(co.F("to", 0)) : D;
            float evA = 6.5f, evB = 10f;
            if (co != null && co.Get("every") is List<object> evl && evl.Count >= 2 && evl[0] is double e0 && evl[1] is double e1) { evA = Mathf.Max(3f, (float)e0); evB = Mathf.Max(evA, (float)e1); }
            var poolRaw = new List<string>();
            if (co != null && co.Get("pool") is List<object> pl) foreach (var o in pl) if (o is string ps) poolRaw.Add(ps);
            if (poolRaw.Count == 0) poolRaw.AddRange(LifePool);
            // "off": [[t0, t1], ...] = no automatic idle inside these windows (a measured grab / handshake / punch needs a still
            // body, an on-purpose WRONG beat stays frozen). The idle before a window ends 0.5 s early so the body is settled.
            var offs = new List<KeyValuePair<float, float>>();
            if (co != null && co.Get("off") is List<object> ol)
                foreach (var o in ol)
                    if (o is List<object> pr && pr.Count >= 2)
                        try { offs.Add(new KeyValuePair<float, float>(M.ToTime(System.Convert.ToSingle(pr[0])) - 0.5f, M.ToTime(System.Convert.ToSingle(pr[1])))); } catch { }

            foreach (var tr in tracks)
            {
                bool on = global;
                if (tr.def.raw != null && tr.def.raw.Get("alive") is bool cb) on = cb;
                if (!on || tr.ch == null || tr.def.hidden) continue;
                if (tr.ch.Perform) continue;   // [perform] performers live by their body keys + idle life (DirectorPerform.cs), not library idle clips
                var pool = new List<string>(); foreach (var pc in poolRaw) if (tr.ch.HasClip(pc)) pool.Add(pc);
                if (pool.Count == 0) continue;

                // busy = any clip of their own + their own spoken lines (the talking motion is the engine's)
                var busy = new List<KeyValuePair<float, float>>();
                foreach (var a in tr.acts) busy.Add(new KeyValuePair<float, float>(a.t0 + Mathf.Min(0.2f, a.fadeIn), a.t1 - Mathf.Min(0.25f, a.fadeOut)));
                foreach (var l in M.lines) if (l.who == tr.def.id) busy.Add(new KeyValuePair<float, float>(l.start - 0.15f, l.end + 0.2f));
                busy.AddRange(offs);
                busy.Sort((x, y) => x.Key.CompareTo(y.Key));

                var rng = new System.Random(unchecked((int)LifeHash(tr.def.seed ?? tr.def.id)));
                int pi = rng.Next(pool.Count); string last = null; int made = 0;
                var add = new List<ActSpan>();
                foreach (var s in tr.spans)
                {
                    if (s.kind != SpanKind.Stand) continue;
                    float a0 = Mathf.Max(s.t0 + 0.1f, from), b0 = Mathf.Min(Mathf.Min(s.t1, D), to);
                    float cur = a0;
                    for (int bi = 0; bi <= busy.Count; bi++)
                    {
                        float fa = cur, fb = bi < busy.Count ? Mathf.Min(busy[bi].Key, b0) : b0;
                        if (bi < busy.Count) cur = Mathf.Max(cur, busy[bi].Value);
                        if (fb - fa >= 1.95f)
                        {
                            float t = fa; bool first = true;
                            while (t < fb - 0.5f)
                            {
                                float len = Mathf.Lerp(evA, evB, (float)rng.NextDouble());
                                if (first) { len *= Mathf.Lerp(0.45f, 1f, (float)rng.NextDouble()); first = false; }   // people change at different moments
                                float end = t + len; if (fb - end < 2.5f) end = fb;
                                string clip = LifeMoodClip(MoodBefore(tr, t + 0.05f));
                                if (clip == null || clip == last || !tr.ch.HasClip(clip))
                                {
                                    pi = (pi + 1 + rng.Next(Mathf.Max(1, pool.Count - 1))) % pool.Count; clip = pool[pi];
                                    if (clip == last && pool.Count > 1) { pi = (pi + 1) % pool.Count; clip = pool[pi]; }
                                }
                                add.Add(new ActSpan { t0 = t, t1 = end < fb ? end + 0.4f : end, clip = clip, speed = 0.9f + 0.2f * (float)rng.NextDouble(), loop = true, holdAt = -1, fadeIn = 0.4f, fadeOut = 0.4f, liftEnd = -1f });
                                last = clip; t = end; made++;
                            }
                        }
                        if (cur >= b0) break;
                    }
                }
                tr.acts.AddRange(add);
                lifeCount[tr.def.id] = made;
            }
        }

        /// <summary>[lint] "/lint": the director's checklist from the script itself (read-only, nothing is rendered).
        /// Hints, not errors: a note about someone who is off screen at that time can be ignored.</summary>
        public Dictionary<string, object> DirectorNotes(float statueS, float loopS, float shotS)
        {
            var statues = new List<object>(); var loops = new List<object>(); var lockstep = new List<object>();
            var longShots = new List<object>(); var repeats = new List<object>();
            float D = Duration;
            if (M == null) return new Dictionary<string, object> { { "error", "no script" } };

            float EndOf(Ev e, float def)
            {
                var u = e.d.Get("until");
                if (u is double ud) return M.ToTime((float)ud);
                if (e.d.Has("dur")) return e.T + Mathf.Max(0f, e.F("dur", 0));
                if (e.d.Has("hold")) return D;                       // a held pose (dead, fallen, kneeling) stays on purpose
                return e.T + def;
            }
            string NameOf(Ev e) => (e.S("name", e.S("anim", "")) ?? "").ToLowerInvariant();

            foreach (var c in M.cast)
            {
                if (c.hidden || !HasCast(c.id)) continue;
                if (lifeCount.TryGetValue(c.id, out int lifeN) && lifeN > 0) continue;   // [alive] the engine keeps this one moving while standing
                var iv = new List<KeyValuePair<float, float>>();
                foreach (var e in M.events)
                {
                    if (e.who != c.id && !(e.who == null && tracks.Count == 1)) continue;
                    switch (e.kind)
                    {
                        case "play": case "action":
                            iv.Add(new KeyValuePair<float, float>(e.T, EndOf(e, 2.5f))); break;
                        case "walk": case "run": case "go": case "stairs": case "elevator": case "lift":
                            iv.Add(new KeyValuePair<float, float>(e.T, EndOf(e, 3f))); break;
                        case "hide":
                            {
                                float ts = D;
                                foreach (var s in M.events) if (s.who == c.id && s.kind == "show" && s.T > e.T) { ts = s.T; break; }
                                iv.Add(new KeyValuePair<float, float>(e.T, ts)); break;
                            }
                        case "turn": case "face": case "mood": case "look": case "hand": case "hands": case "reach": case "pose": case "place": case "show":
                            iv.Add(new KeyValuePair<float, float>(e.T, e.T + 1f)); break;
                        case "body":   // [perform] an acting key pose (its move + the moving hold after it)
                            iv.Add(new KeyValuePair<float, float>(e.T, e.T + 2f)); break;
                    }
                }
                foreach (var l in M.lines) if (l.who == c.id) iv.Add(new KeyValuePair<float, float>(l.start, l.end));
                iv.Sort((x, y) => x.Key.CompareTo(y.Key));
                float cur = 0f;
                foreach (var x in iv)
                {
                    if (x.Key - cur >= statueS) statues.Add($"{c.id}: nothing written {cur:0.0}-{x.Key:0.0} s ({x.Key - cur:0.0} s on the default idle)");
                    cur = Mathf.Max(cur, x.Value);
                }
                if (D - cur >= statueS) statues.Add($"{c.id}: nothing written {cur:0.0}-{D:0.0} s ({D - cur:0.0} s on the default idle)");
            }

            var plays = new List<Ev>();
            foreach (var e in M.events) if ((e.kind == "play" || e.kind == "action") && e.who != null && NameOf(e) != "") plays.Add(e);
            foreach (var e in plays)
            {
                if (e.d.Has("hold")) continue;
                float len = EndOf(e, 0f) - e.T;
                if (len >= loopS) loops.Add($"{e.T:0.0}s {e.who}: {NameOf(e)} runs {len:0.0} s (a loop repeats exactly) - change the clip or its speed every 8-10 s");
            }
            for (int i = 0; i < plays.Count; i++)
                for (int j = i + 1; j < plays.Count; j++)
                {
                    var a = plays[i]; var b = plays[j];
                    if (a.who == b.who || NameOf(a) != NameOf(b)) continue;
                    if (Mathf.Abs(a.T - b.T) >= 0.25f || Mathf.Abs(a.F("speed", 1f) - b.F("speed", 1f)) >= 0.02f) continue;
                    if (lockstep.Count < 40) lockstep.Add($"{a.T:0.0}s {a.who} + {b.who}: both start {NameOf(a)} together (lockstep) - stagger 0.3-1 s or change the speed");
                }

            var sl = Rig != null ? Rig.DebugShots() : new List<object>();
            float pt = -1f; string pd = null; int nShots = 0;
            void Close(float st, string desc)
            {
                if (pt >= 0f)
                {
                    float gap = st - pt;
                    if (gap > shotS && longShots.Count < 60) longShots.Add($"{pt:0.0}-{st:0.0} s ({gap:0.0} s): {pd}");
                    if (desc != null && desc == pd && gap > 0.05f && !desc.StartsWith("free") && !desc.StartsWith("pov") && repeats.Count < 60) repeats.Add($"{st:0.0}s repeats the shot before it: {desc}");
                }
            }
            foreach (var o in sl)
            {
                string str = o as string; if (string.IsNullOrEmpty(str)) continue;
                int sp = str.IndexOf(' ');
                string head = sp < 0 ? str : str.Substring(0, sp), desc = sp < 0 ? "" : str.Substring(sp + 1);
                if (!float.TryParse(head, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float st) &&
                    !float.TryParse(head, out st)) continue;
                Close(st, desc);
                pt = st; pd = desc; nShots++;
            }
            Close(D, null);

            return new Dictionary<string, object>
            {
                { "duration", Mathf.Round(D * 10f) / 10f }, { "shots", nShots }, { "avg_shot_s", nShots > 0 ? Mathf.Round(D / nShots * 10f) / 10f : 0f },
                { "alive_auto_idles", new Dictionary<string, object>(LifeCounts()) }, { "statues", statues }, { "loops", loops }, { "lockstep", lockstep }, { "long_shots", longShots }, { "repeat_shots", repeats },
                { "read_me", "Hints from the script text only (statue >= " + statueS + " s, loop >= " + loopS + " s, shot > " + shotS + " s). Ignore a note about someone who is off screen. Then measure: /motion?who=all&summary=1, /camtrace?summary=1, pose_check." },
            };
        }
    }
}
