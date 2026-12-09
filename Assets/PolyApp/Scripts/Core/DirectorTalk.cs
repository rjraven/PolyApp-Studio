// [talk head] Block characters have no mouth, so while they speak the HEAD talks (Minecraft-animation style: small nods on
// the stressed words, tilts, glances, a nervous jitter...). 10 styles; each line gets one, picked from its mood / text and
// never the same as that speaker's previous line (so it is never flat and never repetitive). Pure in t (preview = export).
//   line "head": "nod" | "tilt" | "lean" | "shake" | "bob" | "emphatic" | "glance" | "proud" | "nervous" | "drift" | "none"
//   cast "talkHead": true / false (default: on for block characters, off for the others)
//   script "talk_head": false = off for everyone
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public partial class Director
    {
        public static readonly string[] TalkStyles = { "nod", "tilt", "lean", "shake", "bob", "emphatic", "glance", "proud", "nervous", "drift" };
        const int TNod = 0, TTilt = 1, TLean = 2, TShake = 3, TBob = 4, TEmph = 5, TGlance = 6, TProud = 7, TNervous = 8, TDrift = 9;

        readonly Dictionary<Line, int> talkStyle = new Dictionary<Line, int>();
        /// <summary>[bubbles] floating dialogue beside the speaker (UI/DialogueBubbles.cs).</summary>
        public readonly DialogueBubbles Bubbles = new DialogueBubbles();

        /// <summary>Is this cast member a block character (no mouth)?</summary>
        public bool IsBlockCast(string id) { foreach (var t in tracks) if (t.def.id == id) return t.ch != null && t.ch.IsBlock; return false; }
        public bool AnyBlockCast { get { foreach (var t in tracks) if (t.ch != null && t.ch.IsBlock) return true; return false; } }

        /// <summary>The emotion of a line: its "mood", else the cast mood in force at its start, else read from the text.</summary>
        public string LineMood(Line l)
        {
            if (!string.IsNullOrEmpty(l.mood)) return l.mood.ToLowerInvariant();
            foreach (var tr in tracks)
            {
                if (tr.def.id != l.who) continue;
                foreach (var mt in tr.moodTags) if (mt.l == l) return (mt.mood ?? "neutral").ToLowerInvariant();
                string m = null; foreach (var k in tr.moods) { if (k.t > l.start + .05f) break; m = k.v; }
                if (!string.IsNullOrEmpty(m) && m != "neutral") return m.ToLowerInvariant();
            }
            string x = l.text ?? "";
            if (x.Length > 3 && x == x.ToUpperInvariant() && x.ToLowerInvariant() != x) return "shout";
            if (x.Contains("!!")) return "shout";
            return "neutral";
        }

        float TalkAmp(Track tr)
        {
            if (M?.raw != null && M.raw.Get("talk_head") is bool sb && !sb) return 0f;
            if (tr.def.raw != null && tr.def.raw.Get("talkHead") is bool cb) return cb ? (tr.ch != null && tr.ch.IsBlock ? 1f : .6f) : 0f;
            return tr.ch != null && tr.ch.IsBlock ? 1f : 0f;
        }

        static uint THash(string s, int salt)
        {
            uint h = 2166136261u ^ (uint)(salt * 16777619);
            if (s != null) foreach (char ch in s) { h ^= ch; h *= 16777619u; }
            h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15; return h;
        }

        int StyleOf(Track tr, int li)
        {
            var l = tr.lines[li];
            if (talkStyle.TryGetValue(l, out int s)) return s;
            int prev = li > 0 ? StyleOf(tr, li - 1) : -1;
            int pick = -1;
            if (!string.IsNullOrEmpty(l.head))
            {
                string h = l.head.ToLowerInvariant();
                if (h == "none" || h == "off") pick = -2;
                else for (int i = 0; i < TalkStyles.Length; i++) if (TalkStyles[i] == h || (h == "lean_in" && i == TLean)) pick = i;
            }
            if (pick == -1)
            {
                string mood = LineMood(l), x = (l.text ?? "").Trim().ToLowerInvariant();
                int[] pool;
                if (x.StartsWith("no") && (x.Length == 2 || !char.IsLetter(x[2])) || x.StartsWith("nah") || x.StartsWith("never") || x.Contains("no way")) pool = new[] { TShake, TEmph };
                else switch (mood)
                    {
                        case "angry": case "shout": case "excited": case "mad": case "furious": pool = new[] { TEmph, TNod, TShake }; break;
                        case "scared": case "afraid": case "worried": case "nervous": case "panic": case "fear": pool = new[] { TNervous, TGlance }; break;
                        case "happy": case "joy": case "laugh": case "love": case "grin": case "smile": case "teasing": pool = new[] { TBob, TTilt, TNod }; break;
                        case "shy": case "embarrassed": case "awkward": case "whisper": pool = new[] { TGlance, TTilt }; break;
                        case "thinking": case "confused": pool = new[] { TTilt, TGlance, TDrift }; break;
                        case "sad": case "cry": case "sleepy": pool = new[] { TLean, TDrift }; break;
                        case "smug": case "proud": pool = new[] { TProud, TTilt }; break;
                        case "surprised": pool = new[] { TProud, TEmph }; break;
                        default:
                            pool = x.EndsWith("?") ? new[] { TTilt, TNod, TDrift } : new[] { TNod, TDrift, TTilt, TEmph, TLean, TBob }; break;
                    }
                int k = (int)(THash(l.text, li) % (uint)pool.Length);
                for (int i = 0; i < pool.Length; i++) { int c = pool[(k + i) % pool.Length]; if (c != prev) { pick = c; break; } }
                if (pick < 0) pick = (prev + 1 + (int)(THash(l.text, li + 7) % 9u)) % TalkStyles.Length;   // a one-style pool repeated: something else
            }
            talkStyle[l] = pick;
            return pick;
        }

        /// <summary>Style name of a line ("none" if it has none) for the status / review.</summary>
        public string TalkStyleOf(Line l)
        {
            foreach (var tr in tracks) { int i = tr.lines.IndexOf(l); if (i >= 0 && TalkAmp(tr) > 0) { int s = StyleOf(tr, i); return s >= 0 ? TalkStyles[s] : "none"; } }
            return "none";
        }

        // a beat on each word: rises in .12 s, decays
        static float Beat(float u, float rise = .12f) => u <= 0 ? 0 : (u / rise) * Mathf.Exp(1 - u / rise);

        void TalkHead(Track tr, float t, CharState st)
        {
            float amp = TalkAmp(tr);
            if (amp <= 0 || tr.lines.Count == 0) return;
            for (int li = 0; li < tr.lines.Count; li++)
            {
                var l = tr.lines[li];
                if (l.still) continue;   // [thought] the head stays put
                if (t < l.start - .3f || t > l.end + .6f) continue;
                int s = StyleOf(tr, li);
                if (s < 0) continue;
                float env = Mathf.Min(Smooth((t - l.start + .3f) / .45f), Smooth((l.end + .6f - t) / .6f)) * amp;
                if (env <= 0) continue;
                float ph = (THash(l.text, 3) % 1000u) / 1000f * 6.283f;
                float sideSign = (THash(l.text, 5) & 1) == 0 ? 1f : -1f;
                // word beats (all / alternating sign / the longest word = the stressed one)
                float bp = 0, ba = 0, stress = 0; int wi = 0; float longest = 0; int iLong = -1;
                for (int i = 0; i < l.words.Count; i++) { float d = l.words[i].end - l.words[i].start; if (d > longest) { longest = d; iLong = i; } }
                foreach (var w in l.words)
                {
                    float u = t - w.start + .05f;
                    if (u > 0 && u < 1.2f) { float b = Beat(u); bp += b; ba += (wi % 2 == 0 ? 1 : -1) * b; if (wi == iLong) stress += Beat(u, .16f); }
                    wi++;
                }
                bp = Mathf.Min(bp, 1.4f);
                float s1 = Mathf.Sin(t * 2.2f + ph), s2 = Mathf.Sin(t * 1.38f + ph * 1.7f), s3 = Mathf.Sin(t * 1.07f + ph * .6f);
                float u0 = Mathf.Clamp01((t - l.start) / Mathf.Max(.3f, l.end - l.start));
                float pitch = 0, yaw = 0, roll = 0;   // degrees, + pitch = down
                switch (s)
                {
                    case TNod: pitch = 4.5f * bp + 2.5f * stress + 1.2f * s1; yaw = 2f * s2; roll = 1.5f * s3; break;
                    case TTilt: roll = sideSign * (8f * Smooth(u0 / .25f)) + 1.5f * s1; pitch = 2f * bp - 1f; yaw = sideSign * 4f + 2f * s2; break;
                    case TLean: pitch = 7f + 2.5f * bp + 1f * s1; yaw = 2.5f * s2; roll = 2f * s3; break;
                    case TShake:
                        {
                            float k = Mathf.Clamp01((t - l.start) / 1.3f);
                            yaw = 9f * Mathf.Sin((t - l.start) * 14f) * (1 - k) * Smooth((t - l.start + .1f) / .2f) + 2.5f * ba;
                            pitch = 1.5f * bp + 2f; roll = 1.5f * s3; break;
                        }
                    case TBob: pitch = 3.5f * bp + 1f * s1; roll = 6f * ba + 2f * s2; yaw = 2.5f * s3; break;
                    case TEmph: pitch = 7f * bp + 5f * stress - 2f; yaw = 3.5f * ba; roll = 2.5f * ba; break;
                    case TGlance:
                        {
                            float away = Smooth((u0 - .15f) / .2f) * (1 - Smooth((u0 - .7f) / .25f));
                            yaw = sideSign * 16f * away + 1.5f * s1; pitch = 6f * away + 2f + 1.5f * bp; roll = sideSign * 4f * away; break;
                        }
                    case TProud: pitch = -7f + 2f * bp; yaw = 5f * s2; roll = -sideSign * 4f + 1.5f * s1; break;
                    case TNervous:
                        pitch = 5f + 1.5f * Mathf.Sin(t * 23f + ph); yaw = 3f * Mathf.Sin(t * 17f + ph) + 4f * Mathf.Sin(t * 3.1f + ph);
                        roll = 2.5f * Mathf.Sin(t * 13f + ph * 2f); break;
                    case TDrift: yaw = 5f * s1; pitch = 3f * s2 + 1.5f * bp; roll = 3.5f * Mathf.Sin(t * .8f + ph); break;
                }
                st.nod += pitch * env * Mathf.Deg2Rad;
                st.shake += yaw * env * Mathf.Deg2Rad;
                st.roll += roll * env * Mathf.Deg2Rad;
            }
        }
    }
}
