// [perform] Acting keys for PERFORMER characters (profile "perform": true = the Pinky Series VRoid dolls). A script key
//   {"t": 4.2, "do": "body", "who": "hime", "stance": "shy", "weight": "l", "tilt": 8, "lean": 4,
//    "hands": {"l": "hold_elbow", "r": "chin"}, "dur": 0.35, "snap": 0.7, "lead": "hand"}
// is a GOLDEN POSE (comic panel). Between two keys the engine makes the in-betweens the way a hand animator does
// (6-step pose-to-pose workflow): breakdown 1 leans on pose A and what LEADS goes first, breakdown 2 leans on pose B and
// what DRAGS arrives last and overshoots, the fastest point sits between them (biased ease = "snap"), progressive spacing
// out of A and into B, a small anticipation before a big move, arcs for the hands (Character/Performer.cs), and a moving
// hold (the pose keeps drifting a little toward a later pose so it never looks dead). Measured target (Uma Musume fan
// animation, 30 fps): a move peaks in ~4 frames and settles in ~5, holds ~0.6-0.7 s, never frozen, on ONES.
// "t" = when the move starts; it arrives about "dur" later (the lead part first). Signs, in HER frame: "tilt" head roll
// + = toward her LEFT shoulder (same as the talk-head roll), "side" spine bend + = toward her left, "twist" chest + = toward
// her right, "lean" + = forward, "nod" + = chin down, "shrug" 0..1 (or {"l": .5}). Pure in t.
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public partial class Director
    {
        // channels (degrees unless noted): 0 hips shift (m, + = her right), 1 hip roll (+ = right hip up), 2 spine lean, 3 chest lean,
        // 4 spine side, 5 chest side, 6 chest twist, 7 left collarbone up, 8 right collarbone up, 9 head tilt, 10 head nod
        // 11 lunge (m, + = toward the one she faces: the body comes at the lens and goes back - the reference's "body suddenly
        // grows / shrinks" inside a locked shot). Not a channel: perf[12] = squash / stretch of the torso, worked out from the speed.
        const int PerfCh = 12;
        // body part of each channel (timing): 0 hips, 1 spine, 2 chest, 3 collarbones, 4 head; hands are parts 5 (left), 6 (right)
        static readonly int[] PerfPart = { 0, 0, 1, 2, 1, 2, 2, 3, 3, 4, 4, 0 };

        class BodyKey
        {
            public float t, dur, snap, antic, ta, over; public string lead;
            public readonly float[] v = new float[PerfCh];         // target values
            public readonly bool[] has = new bool[PerfCh];         // channels this key sets (others keep the previous value)
            public readonly float[] start = new float[PerfCh];     // values when this key's move begins (filled by FinishBody)
            public readonly float[] drift = new float[PerfCh];     // moving-hold drift (reached ~2.5 s after arriving)
            public string handL, handR;                            // home / gesture names (null = this key leaves that hand alone)
            public string fromL, fromR;                            // where each hand comes from (filled by FinishBody)
            public Vector3 driftL, driftR;                         // hand hold drift (m, her frame)
            public readonly float[] delay = new float[7];          // per part (s)
            public int drag = -1;                                  // part that arrives last (overshoots most)
            public bool rel;                                       // idle-life key: v[] are changes on top of where she is
            public bool snapSet, durSet;                           // written in the script (else the engine varies them, seeded)
        }

        // stance presets (written values win over the preset)
        static readonly Dictionary<string, Dictionary<string, float>> BodyPresets = new Dictionary<string, Dictionary<string, float>>
        {
            { "neutral", new Dictionary<string, float> { { "lean", 0 }, { "side", 0 }, { "twist", 0 }, { "tilt", 0 }, { "nod", 0 }, { "shrug", 0 }, { "contra", 0 } } },
            { "relaxed", new Dictionary<string, float> { { "contra", .8f }, { "tilt", 3 }, { "lean", 1 } } },
            { "cute", new Dictionary<string, float> { { "contra", 1.1f }, { "tilt", 10 }, { "lean", 3 }, { "side", 3 } } },
            { "shy", new Dictionary<string, float> { { "lean", 5 }, { "nod", 9 }, { "shrug", .45f }, { "twist", -8 }, { "tilt", 6 } } },
            { "proud", new Dictionary<string, float> { { "lean", -5 }, { "nod", -7 }, { "contra", .9f }, { "shrug", -.2f } } },
            { "smug", new Dictionary<string, float> { { "lean", -4 }, { "nod", -5 }, { "tilt", -8 }, { "contra", 1.2f }, { "twist", 6 } } },
            { "angry", new Dictionary<string, float> { { "lean", 9 }, { "nod", 7 }, { "shrug", .35f } } },
            { "sad", new Dictionary<string, float> { { "lean", 6 }, { "nod", 13 }, { "shrug", -.35f }, { "tilt", 4 } } },
            { "tired", new Dictionary<string, float> { { "lean", 4 }, { "nod", 8 }, { "shrug", -.4f }, { "contra", 1.3f }, { "side", 3 } } },
            { "thinking", new Dictionary<string, float> { { "tilt", 9 }, { "nod", -4 }, { "contra", .9f }, { "twist", 5 } } },
            { "listening", new Dictionary<string, float> { { "tilt", 6 }, { "lean", 3 }, { "contra", .7f } } },
            { "surprised", new Dictionary<string, float> { { "lean", -7 }, { "nod", -6 }, { "shrug", .55f } } },
            { "lean_in", new Dictionary<string, float> { { "lean", 14 }, { "nod", -5 } } },
            { "back_off", new Dictionary<string, float> { { "lean", -9 }, { "nod", -3 }, { "shrug", .3f } } },
        };

        static float BodyNum(Dictionary<string, object> d, Dictionary<string, float> pre, string k, out bool given)
        {
            given = true;
            if (d != null && d.Has(k) && (d.Get(k) is double || d.Get(k) is float || d.Get(k) is long || d.Get(k) is int)) return d.F(k, 0f);
            if (pre != null && pre.TryGetValue(k, out var v)) return v;
            given = false; return 0f;
        }

        /// <summary>[perform] reads one {"do":"body"} key into the track (only performer characters act on it).</summary>
        void ParseBody(Track tr, Ev e, float T)
        {
            if (tr.ch == null) return;
            if (!tr.ch.Perform) { Warnings.Add($"{T:0.0}s: \"body\" keys only play on performer characters (profile \"perform\": true) - {tr.def.id} ignores it"); return; }
            var d = e.d; var k = new BodyKey { t = T };
            Dictionary<string, float> pre = null;
            string st = e.S("stance", null);
            if (st != null && !BodyPresets.TryGetValue(st, out pre)) Warnings.Add($"{T:0.0}s: body stance \"{st}\" unknown (use {string.Join(", ", BodyPresets.Keys)})");

            // stance: weight on one leg (contrapposto) - the weight hip rises and slides over the foot, the chest tips the other way
            string wgt = e.S("weight", null);
            float contra = BodyNum(d, pre, "contra", out bool gC);
            if (wgt == null && gC && contra > 0f) wgt = (tr.def.id.Length & 1) == 0 ? "l" : "r";   // a preset with contrapposto: her own side
            float male = tr.ch.Male ? .45f : 1f;   // owner rule: male dolls stand calm and upright - a much smaller hip / S-curve
            if (wgt != null)
            {
                if (!gC) contra = 1f;
                contra *= male;
                float sg = wgt.StartsWith("r") ? 1f : wgt.StartsWith("l") ? -1f : 0f;
                // weight on her right (sg +1): the right hip rises (+ roll) and slides over the right foot; the spine leans back
                // over it and the chest tips the other way (right shoulder lower) = the S-curve; the head comes back near level
                Set(k, 0, sg * .022f * contra); Set(k, 1, sg * 4.2f * contra);
                Set(k, 4, -sg * 2.6f * contra); Set(k, 5, -sg * 4.6f * contra);   // (+ side = toward her left)
            }
            float lean = BodyNum(d, pre, "lean", out bool gL), side = BodyNum(d, pre, "side", out bool gS), twist = BodyNum(d, pre, "twist", out bool gT);
            float tilt = BodyNum(d, pre, "tilt", out bool gTi), nod = BodyNum(d, pre, "nod", out bool gN);
            side *= tr.ch.Male ? .6f : 1f;
            lean = Mathf.Clamp(lean, -14f, 25f); side = Mathf.Clamp(side, -15f, 15f); twist = Mathf.Clamp(twist, -30f, 30f);   // lean back > 15 deg = pose-check flag
            tilt = Mathf.Clamp(tilt, -25f, 25f); nod = Mathf.Clamp(nod, -20f, 25f);
            if (gL) { Set(k, 2, .4f * lean); Set(k, 3, .6f * lean); }
            if (gS) { Add(k, 4, .45f * side); Add(k, 5, .55f * side); }
            if (gT) Set(k, 6, twist);
            // the head: its own tilt / nod, minus what the body under it already turned (the face stays on what she looks at)
            if (gTi || gS || wgt != null) Set(k, 9, tilt - .3f * side + (wgt != null ? -.35f * k.v[5] : 0f));
            if (gN || gL) Set(k, 10, nod - .5f * lean);
            // shoulders
            object sh = d.Get("shrug");
            if (sh is Dictionary<string, object> sho) { if (sho.Has("l")) Set(k, 7, 12f * Mathf.Clamp(sho.F("l", 0f), -1f, 1f)); if (sho.Has("r")) Set(k, 8, 12f * Mathf.Clamp(sho.F("r", 0f), -1f, 1f)); }
            else { float s = BodyNum(d, pre, "shrug", out bool gSh); if (gSh) { Set(k, 7, 12f * Mathf.Clamp(s, -1f, 1f)); Set(k, 8, 12f * Mathf.Clamp(s, -1f, 1f) * .93f); } }
            // lunge: the whole body comes toward (+) / backs off from (-) the one she faces, fast, with the overshoot of the hips
            float lunge = BodyNum(d, pre, "lunge", out bool gLu);
            if (gLu) Set(k, 11, Mathf.Clamp(lunge, -.4f, .6f));
            // a STANCE is a new pose: every channel it does not write goes to the preset's value or 0 (a key without a stance builds
            // on the one before). Judge: the twist -10 of a shy key leaked into the angry lunge 5 s later and turned her face away.
            if (st != null) for (int c = 0; c < PerfCh; c++) if (!k.has[c]) Set(k, c, 0f);

            // hands: a home on her own body or a gesture ("side" = back to the rest at her sides)
            object hs = d.Get("hands") ?? d.Get("hand");
            if (hs is string h1) { k.handL = h1; k.handR = h1; }   // one name = both hands (a pair home like "clasp" / "fold", or the same home on each side)
            else if (hs is Dictionary<string, object> ho) { k.handL = ho.S("l", null); k.handR = ho.S("r", null); }
            foreach (var hn in new[] { k.handL, k.handR })
                if (hn != null && !PerformHomes.Known(hn)) Warnings.Add($"{T:0.0}s: body hand \"{hn}\" unknown (use {PerformHomes.List})");
            if (k.handL != null && !PerformHomes.Known(k.handL)) k.handL = null;
            if (k.handR != null && !PerformHomes.Known(k.handR)) k.handR = null;

            // timing
            bool handsMove = k.handL != null || k.handR != null;
            k.dur = Mathf.Clamp(e.F("dur", handsMove ? .32f : .42f), .08f, 3f);
            k.snap = Mathf.Clamp01(e.F("snap", .7f));
            k.durSet = d.Has("dur"); k.snapSet = d.Has("snap");
            k.over = Mathf.Clamp(e.F("over", .1f), 0f, .35f) * FluidExag();
            k.lead = e.S("lead", handsMove ? "hand" : "hips");
            k.antic = d.Has("antic") ? Mathf.Clamp(e.F("antic", 0f), 0f, .4f) : -1f;   // -1 = automatic (big moves only)
            k.ta = Mathf.Min(.12f, k.dur * .45f);
            tr.body.Add(k);
        }
        /// <summary>[perform] every visible cast member is a performer (the coach then accepts no "alive" clips).</summary>
        public bool AllPerformCast { get { int n = 0; foreach (var t in tracks) { if (t.def.hidden || t.ch == null) continue; if (!t.ch.Perform) return false; n++; } return n > 0; } }

        /// <summary>[perform] the cast has a performer character (the anime_cut camera is then the default).</summary>
        public bool AnyPerformCast { get { foreach (var t in tracks) if (t.ch != null && t.ch.Perform) return true; return false; } }

        /// <summary>[perform] does `id` hold a GESTURE (a hand in the air: palm_up, point, raise ...) at any time in [t0, t1]?
        /// (the anime_cut camera then goes waist-up so the hands read)</summary>
        public bool PerformGestureIn(string id, float t0, float t1)
        {
            if (id == null || !byId.TryGetValue(id, out var tr) || tr.body.Count == 0) return false;
            string hl = "side", hr = "side";
            for (int i = 0; i < tr.body.Count; i++)
            {
                var k = tr.body[i];
                if (k.handL != null) hl = k.handL; if (k.handR != null) hr = k.handR;
                float a = k.t, b = i + 1 < tr.body.Count ? tr.body[i + 1].t : k.t + 4f;
                if (b < t0 || a > t1) continue;
                bool gl = hl != "side" && !PerformHomes.Contact(hl), gr = hr != "side" && !PerformHomes.Contact(hr);
                if (gl || gr) return true;
            }
            return false;
        }

        /// <summary>[perform] how far below her eyes (m) the lowest hand she HOLDS on a home in [t0, t1] sits (0 = hands at her
        /// sides / behind her): the anime_cut camera keeps the frame bottom under it, so folded arms or a hand on her chest stay
        /// in the picture (judge: chest-up shots cropped her fold / hold_elbow).</summary>
        public float PerformHandDropIn(string id, float t0, float t1)
        {
            if (id == null || !byId.TryGetValue(id, out var tr) || tr.body.Count == 0) return 0f;
            string hl = "side", hr = "side"; float best = 0f;
            for (int i = 0; i < tr.body.Count; i++)
            {
                var k = tr.body[i];
                if (k.handL != null) hl = k.handL; if (k.handR != null) hr = k.handR;
                float a = k.t + k.dur, b = i + 1 < tr.body.Count ? tr.body[i + 1].t : k.t + 4f;
                if (b < t0 || a > t1) continue;
                best = Mathf.Max(best, Mathf.Max(PerformHomes.Drop(hl), PerformHomes.Drop(hr)));
            }
            return best * (tr.ch.Height / 1.7f);
        }

        /// <summary>[perform] does `id` have a written body key (not idle life) starting in [t0, t1]? (the camera's reaction cut:
        /// a listener who acts on the line)</summary>
        public bool PerformKeyIn(string id, float t0, float t1)
        {
            if (id == null || !byId.TryGetValue(id, out var tr)) return false;
            foreach (var k in tr.body) if (!k.rel && k.t >= t0 && k.t <= t1) return true;
            return false;
        }

        /// <summary>[eyeline] the world point `id` looks at at t when it is a POINT (false for a look at a person, "camera" or no
        /// look): the camera planner keeps the lens off her line of sight (judge round 13: her look-away stared into the lens).</summary>
        public bool LookPointTargetAt(string id, float t, out Vector3 p)
        {
            p = default;
            if (id == null || !byId.TryGetValue(id, out var tr) || tr.looks == null) return false;
            object look = null; bool has = false;
            foreach (var k in tr.looks) if (k.t <= t) { look = k.v; has = true; }
            if (!has || look == null) return false;
            if (look is string) return false;   // a person, or "camera" (a look INTO the lens is written on purpose)
            if (!ResolveTarget(look, t, tr, out var lp, out _)) return false;
            if (lp.y < 0.01f) lp.y = 1.2f;
            p = lp; return true;
        }

        /// <summary>[perform] does `id` act with a hand BELOW a chest-up frame (hip, clasp, behind_back, palm_up, present, point,
        /// hold_arm, hold_elbow, fold) in a written key starting in [t0, t1]? The camera frames such a reaction waist-up (chest-up cut
        /// off Pinky's hip hand). A hand to her chest / face, a shrug or a face change stays chest-up: her shock with a hand to her
        /// chest went waist-up and her face was 11 % of the frame (judge round 14, 19.09 s).</summary>
        public bool PerformBodyActsIn(string id, float t0, float t1)
        {
            if (id == null || !byId.TryGetValue(id, out var tr)) return false;
            bool Low(string h) => h == "hip" || h == "clasp" || h == "behind_back" || h == "palm_up" || h == "present" || h == "point" || h == "hold_arm" || h == "hold_elbow" || h == "fold";
            foreach (var k in tr.body)
            {
                if (k.rel || k.t < t0 || k.t > t1) continue;
                if ((k.handL != null && Low(k.handL)) || (k.handR != null && Low(k.handR))) return true;
            }
            return false;
        }

        /// <summary>[perform] rough WORLD wrist spots of `id`'s two hands at t (left, right), from the body keys - not the posed
        /// body - so the camera planner can test them (the listener's raised hands over the speaker's face: judge round 3).
        /// False when `id` is not a performer.</summary>
        public bool PerformHandSpots(string id, float t, Vector3[] outW)
        {
            if (id == null || outW == null || outW.Length < 2 || !byId.TryGetValue(id, out var tr) || tr.ch == null || !tr.ch.Perform) return false;
            if (!BodyAt(id, t, out _, out _, out var eye, out var yaw, out var H)) return false;
            float hs = H / 1.7f, yr = yaw * Mathf.Deg2Rad;
            Vector3 F = new Vector3(Mathf.Sin(yr), 0f, Mathf.Cos(yr)), R = new Vector3(Mathf.Cos(yr), 0f, -Mathf.Sin(yr));
            for (int sd = 0; sd < 2; sd++)
            {
                string a = "side", b = "side"; float u = 1f;
                for (int j = 0; j < tr.body.Count; j++)
                {
                    var k = tr.body[j]; string hn = sd == 0 ? k.handL : k.handR; if (hn == null) continue;
                    if (k.t + k.delay[5 + sd] - k.ta > t) break;
                    a = (sd == 0 ? k.fromL : k.fromR) ?? "side"; b = hn; u = Mathf.Clamp01(HandHold(k, sd, t, out _));
                }
                float sx = sd == 1 ? 1f : -1f;
                Vector3 S = eye - Vector3.up * (.17f * hs) + R * (sx * .17f * hs) - F * (.03f * hs);   // her shoulder (eyes ~17 cm above it)
                Vector3 l = Vector3.Lerp(PerformHomes.SpotOf(a), PerformHomes.SpotOf(b), u);
                outW[sd] = S + (R * (sx * l.x) + Vector3.up * l.y + F * l.z) * hs;
            }
            return true;
        }

        /// <summary>[perform] the biggest forward lunge (m) `id` makes in a key that starts in [t0, t1] (0 = none; the anime_cut
        /// camera then frames her from the front so the body comes AT the lens).</summary>
        public float PerformLungeIn(string id, float t0, float t1)
        {
            if (id == null || !byId.TryGetValue(id, out var tr)) return 0f;
            float best = 0f;
            foreach (var k in tr.body) if (!k.rel && k.has[11] && k.t >= t0 && k.t <= t1) best = Mathf.Max(best, k.v[11]);
            return best;
        }

        /// <summary>[perform] the lunge `id` is in at t (m), eased like the body (each lunge key reached over ~.5 s): the camera's
        /// analytic body (BodyAt) puts her face where the lunge takes it (judge round 6: her next face shot, still leaning in, missed
        /// her face).</summary>
        public float PerformLungeEased(string id, float t)
        {
            if (id == null || !byId.TryGetValue(id, out var tr)) return 0f;
            float v = 0f;
            foreach (var k in tr.body)   // keys are in time order
            {
                if (k.rel || !k.has[11]) continue;
                if (k.t > t) break;
                v += (k.v[11] - v) * Mathf.SmoothStep(0f, 1f, (t - k.t) / .5f);
            }
            return v;
        }

        static void Set(BodyKey k, int c, float v) { k.v[c] = v; k.has[c] = true; }
        static void Add(BodyKey k, int c, float v) { k.v[c] += v; k.has[c] = true; }

        // part delays (s, for a 0.35 s move) by what leads: 0 hips, 1 spine, 2 chest, 3 collarbones, 4 head, 5 left hand, 6 right hand
        static float[] LeadDelays(string lead, int handSide)
        {
            switch (lead)
            {
                case "chest": return new[] { .04f, .02f, 0f, .03f, .06f, .08f, .08f };
                case "head": case "eyes": return new[] { .09f, .07f, .05f, .06f, 0f, .08f, .08f };
                case "hand": case "hands": case "arm":
                    {
                        var r = new[] { .09f, .07f, .05f, .03f, .06f, .04f, .04f };
                        if (handSide == 0) r[5] = 0f; else if (handSide == 1) r[6] = 0f; else { r[5] = 0f; r[6] = .04f; }
                        return r;
                    }
                default: return new[] { 0f, .03f, .06f, .08f, .10f, .12f, .125f };   // hips lead
            }
        }

        /// <summary>[perform] after the event loop: sort the keys, chain each key's start from the one before (the move begins
        /// where the last one is at that moment, drift included), part delays, overshooting part, hold drift, hand shapes.</summary>
        void FinishBody(Track tr)
        {
            tr.accents.Clear();
            if (tr.ch == null || !tr.ch.Perform) return;
            tr.body.Sort((a, b) => a.t.CompareTo(b.t));
            uint h = 2166136261u; foreach (char c in tr.def.id ?? "") { h ^= c; h = unchecked(h * 16777619u); }
            float male = tr.ch.Male ? .5f : 1f;
            // a performer never starts as a symmetric mannequin: when her first key comes late, she already stands relaxed with her
            // weight on her own leg at t = 0 (judge: 0-2.4 s of the opening wide read as a neutral rest)
            if (tr.body.Count == 0 || tr.body[0].t > .5f)
            {
                var k0 = new BodyKey { t = -1f, dur = .1f, snap = .5f, over = 0f, antic = 0f, ta = .04f, lead = "hips", snapSet = true, durSet = true };
                float c0 = (tr.ch.Male ? .45f : 1f) * .8f, sg0 = (tr.def.id.Length & 1) == 0 ? -1f : 1f;
                Set(k0, 0, sg0 * .022f * c0); Set(k0, 1, sg0 * 4.2f * c0); Set(k0, 4, -sg0 * 2.6f * c0); Set(k0, 5, -sg0 * 4.6f * c0);
                Set(k0, 9, 3f - .35f * k0.v[5]); Set(k0, 2, .4f); Set(k0, 3, .6f);
                tr.body.Insert(0, k0);
            }
            // [perform] life between keys (reference: the body is never still, an accent about every second): from ~.85 s after a
            // key has arrived, small posture changes every .85-1.4 s - head tilt, a weight shift with its counter in the chest, a
            // little nod, a shoulder settle - alternating so they never add up. Seeded (the same every run); never the hands.
            // (judge: with a 1.9 s gap and 1.15-1.85 s steps the holds read frozen)
            {
                var gen = new List<BodyKey>();
                float last = .4f, endT = M != null ? M.duration : 0f; int gi = 0; uint g = h ^ 0x51ed27u;
                var marks = new List<float>(); foreach (var k in tr.body) marks.Add(k.t); marks.Add(endT + 10f);
                var ends = new List<float>(); foreach (var k in tr.body) ends.Add(k.t + Mathf.Clamp(k.dur, .2f, 1f) + .3f); ends.Add(endT + 10f);
                for (int i = 0; i < marks.Count; i++)
                {
                    float gapEnd = Mathf.Min(marks[i], endT);
                    for (float tt = last + .55f; tt < gapEnd - .45f; )
                    {
                        g = unchecked(g * 16777619u ^ (uint)(gi * 7919 + 13)); float r1 = ((g >> 8) % 1001u) / 1000f; g = unchecked(g * 16777619u ^ 0x2545u); float r2 = ((g >> 8) % 1001u) / 1000f;
                        float sg = (gi & 1) == 0 ? 1f : -1f;
                        var k = new BodyKey { t = tt, dur = .6f, snap = .35f, over = .03f, antic = 0f, ta = .1f, lead = (gi & 1) == 0 ? "head" : "hips", rel = true };
                        Set(k, 9, sg * (2.5f + 3f * r1) * (tr.ch.Male ? .6f : 1f));                          // head tilt
                        Set(k, 10, -sg * (1f + 1.5f * r2));                                                  // a little nod (alternating: never adds up)
                        if (gi % 3 == 1) { Set(k, 0, sg * .012f * male); Set(k, 1, sg * 2.2f * male); Set(k, 5, -sg * 2.4f * male); }   // weight shift + chest counter
                        else if (gi % 3 == 2) { Set(k, 7, sg * 2.5f); Set(k, 8, -sg * 2f); }                // one shoulder settles, the other lifts
                        gen.Add(k); gi++;
                        tt += .85f + .55f * r2;
                    }
                    if (i < ends.Count) last = Mathf.Max(last, ends[i]);
                }
                if (gen.Count > 0) { tr.body.AddRange(gen); tr.body.Sort((a, b) => a.t.CompareTo(b.t)); }
            }
            // [perform] accents (x = time, y = nod deg, z = tilt deg, w = hand beat 0..1): the reference talks with the whole body -
            // a quick head dip on every *emphasis* word, a smaller beat on the stressed words between (one every ~.5 s at most,
            // a held gesture hand beats with it), and the LISTENER nods on the other one's stressed words and line ends.
            var mine = new List<Vector2>();   // my own lines (start, end): the listener nods stay out of them
            foreach (var l in tr.lines) if (l != null && l.who == tr.def.id && l.words.Count > 0) mine.Add(new Vector2(l.words[0].start, l.words[l.words.Count - 1].end));
            foreach (var l in M != null ? M.lines : tr.lines)   // every line: her own (beats) and the others' (listening nods)
            {
                if (l == null || string.IsNullOrEmpty(l.text) || l.words.Count == 0) continue;
                var toks = new List<string>();
                foreach (var w in l.text.Split(' ')) { var x = w.Trim(); if (x.Length == 0 || (x.StartsWith("[") && x.EndsWith("]"))) continue; toks.Add(x); }
                if (toks.Count != l.words.Count) continue;
                bool own = l.who == tr.def.id;
                if (!own)
                {
                    // listening: small nods ~.15 s after the other one's stressed words, and one as the line ends
                    if (tr.def.hidden || l.who == null || !byId.ContainsKey(l.who)) continue;   // not for narration
                    bool Busy(float q) { foreach (var mm in mine) if (q > mm.x - .3f && q < mm.y + .2f) return true; return false; }
                    float lastN = -9f;
                    for (int j = 0; j < toks.Count; j++)
                        if (toks[j].Contains("*")) { float x = l.words[j].start + .15f; if (!Busy(x) && x - lastN > .9f) { tr.accents.Add(new Vector4(x, 3.2f, 0f, 0f)); lastN = x; } }
                    float xe = l.words[toks.Count - 1].end + .08f;
                    if (!Busy(xe) && xe - lastN > .7f) tr.accents.Add(new Vector4(xe, 4f, 0f, 0f));
                    continue;
                }
                float lastB = -9f; int nb = 0;
                for (int j = 0; j < toks.Count; j++)
                {
                    float x = l.words[j].start - .08f;
                    if (toks[j].Contains("*")) { tr.accents.Add(new Vector4(x, tr.ch.Male ? 5f : 7f, (nb & 1) == 0 ? 2.2f : -2.2f, 1f)); lastB = x; nb++; continue; }
                    // a beat on a content word (4+ letters), not right after another beat and not on the very first word
                    string bare = toks[j].Trim('.', ',', '!', '?', '-', '"', '\'', ':', ';', '(', ')');
                    if (j == 0 || bare.Length < 4 || x - lastB < .5f) continue;
                    if (j + 1 < toks.Count && toks[j + 1].Contains("*") && l.words[j + 1].start - .08f - x < .45f) continue;   // leave room for the stress
                    tr.accents.Add(new Vector4(x, tr.ch.Male ? 2.8f : 3.6f, (nb & 1) == 0 ? 1f : -1f, .6f)); lastB = x; nb++;
                }
            }
            tr.accents.Sort((a, b) => a.x.CompareTo(b.x));
            if (tr.body.Count == 0) return;
            string curL = "side", curR = "side"; int lastHL = -1, lastHR = -1;
            for (int i = 0; i < tr.body.Count; i++)
            {
                var k = tr.body[i];
                // a key that names the home a hand is already going to is not a move for that hand: it leaves the hand alone (Test 3:
                // "hands": "side" while one hand was still on its way to the side restarted it from nothing = a 9.5 cm pop)
                if (k.handL != null && k.handL == curL) k.handL = null;
                if (k.handR != null && k.handR == curR) k.handR = null;
                // a hand holding the other arm lets go when that arm goes up to her head (hair, forehead, raise ...): holding a raised
                // elbow put the holding forearm across her bust (x-ray, Test 3 28.6 s: 3.1 cm into her top). It rests at her side.
                for (int sd = 0; sd < 2; sd++)
                {
                    string hcur = sd == 0 ? curL : curR, hoth = sd == 0 ? k.handR : k.handL;
                    if ((sd == 0 ? k.handL : k.handR) != null) continue;   // this key moves that hand itself
                    if ((hcur == "hold_elbow" || hcur == "hold_arm") && hoth != null && PerformHomes.High(hoth))
                    { if (sd == 0) k.handL = "side"; else k.handR = "side"; }
                }
                // a hand travelling far (side -> face, hip -> point ...) needs a few more frames: at .25 s the hands peaked at
                // 450-720 cm/s = 15-24 cm per frame at 30 fps, which reads as a pop, not a snappy move (checker)
                // a script that leaves snap / dur out would play every move on the same ease (judge: 23 of 25 keys at snap .7):
                // the engine varies them per key, seeded (snap +-.2, dur +-15 %), so the rhythm never repeats
                if (!k.rel && (!k.snapSet || !k.durSet))
                {
                    h = unchecked(h * 16777619u ^ (uint)(i * 2654435761u + 77u)); float rs = ((h >> 8) % 1001u) / 1000f;
                    h = unchecked(h * 16777619u ^ 0x3c6ef3u); float rd = ((h >> 8) % 1001u) / 1000f;
                    if (!k.snapSet) k.snap = Mathf.Clamp01(k.snap + (rs - .5f) * .4f);
                    if (!k.durSet) { k.dur = Mathf.Max(.08f, k.dur * (1f + (rd - .5f) * .3f)); k.ta = Mathf.Min(.12f, k.dur * .45f); }
                }
                if (!k.rel)
                {
                    bool mvL = k.handL != null && k.handL != curL, mvR = k.handR != null && k.handR != curR;
                    bool far = (mvL && PerformHomes.Far(curL, k.handL)) || (mvR && PerformHomes.Far(curR, k.handR));
                    // (a SNAPPY key - snap >= .85, a shock / a take - may move in .3 / .25 s: the shock hand peaked at 3.7 cm per frame and
                    // arrived .45 s after the key; the speed stretch below still applies)
                    float snapK = k.snap >= .85f ? 1f : 0f;
                    float minDur = far ? Mathf.Lerp(.45f, .3f, snapK) : mvL || mvR ? Mathf.Lerp(.36f, .25f, snapK) : 0f;   // owner: "hands snapping so violently
                    if (k.dur < minDur) { k.dur = minDur; k.ta = Mathf.Min(.12f, k.dur * .45f); }
                    // the move gets the frames for an ESTIMATED peak of ~2.4 m/s (8 cm per frame at 30 fps): the home-table travel (x1.3
                    // for the arc) x the ease's peak factor (2.0 even .. 2.36 at the .72 snap cap) x 1.12 for the anticipation, over dur
                    // (a .9-snap chest touch had peaked at 545 cm/s). An estimate, not a cap: detours the table does not know (the swing
                    // round her side, the shoulder bow, solid-body pushes, the body moving) can run faster - measure with /handtrace.
                    float dHand = Mathf.Max(mvL ? PerformHomes.Dist(curL, k.handL) : 0f, mvR ? PerformHomes.Dist(curR, k.handR) : 0f) * (tr.ch.Height / 1.7f);
                    float pf = 2f + .5f * Mathf.Min(k.snap, HandSnapMax), need = dHand * 1.3f * pf * 1.12f / 2.4f;   // estimated peak ~2.4 m/s
                    if (k.dur < need) { k.dur = need; k.ta = Mathf.Min(.12f, k.dur * .45f); }
                }
                int hs = k.handL != null && k.handR == null ? 0 : k.handR != null && k.handL == null ? 1 : 2;
                var del = LeadDelays(k.lead, hs);
                float sc = k.dur / .35f;
                for (int p = 0; p < 7; p++) k.delay[p] = del[p] * Mathf.Clamp(sc, .6f, 2f);
                // the part that arrives last drags (it overshoots most)
                float mx = -1f; for (int p = 0; p < 7; p++) if (PartMoves(k, p) && k.delay[p] > mx) { mx = k.delay[p]; k.drag = p; }
                // a hand finishes (85 % of) its last move before its next one starts: a new key while the hand was still on its way
                // made it jump to where the old move would have ended (Test 3: hands_up -> chest, 21.7 cm in one frame). The body
                // keeps the key's time; only that hand starts a little later (an animator lets the gesture land first).
                for (int sd = 0; sd < 2; sd++)
                {
                    int pj = sd == 0 ? lastHL : lastHR; string hn = sd == 0 ? k.handL : k.handR;
                    if (pj < 0 || hn == null) continue;
                    var pk = tr.body[pj]; float ready = pk.t + pk.delay[5 + sd] + .85f * pk.dur;
                    if (k.t + k.delay[5 + sd] - k.ta < ready) k.delay[5 + sd] = ready + k.ta - k.t;
                }
                // start values: where the previous key is when this one begins (its anticipation included)
                float t0 = k.t - k.ta;
                // a walk between the previous key and this one ends a lunge (see EvalBody): this key starts it from 0
                bool walkedL = i > 0 && !float.IsNaN(WalkStartIn(tr, tr.body[i - 1].t, t0));
                for (int c = 0; c < PerfCh; c++)
                {
                    k.start[c] = i == 0 ? 0f : BodyChannel(tr.body[i - 1], c, t0);
                    if (c == 11 && walkedL) { k.start[c] = 0f; if (!k.has[c]) { k.v[c] = 0f; continue; } }
                    // channels it does not set keep going where the previous key sends them (its target + its drift so far): taken
                    // from where they were at this key's start, a key landing in the middle of an earlier move FROZE them there
                    // (judge round 11: a nod key .5 s into "lunge": 0 held her lunge at .29 for 3 s - hips 13 cm ahead, 10 cm low)
                    if (!k.has[c]) k.v[c] = i == 0 ? k.start[c] : tr.body[i - 1].v[c] + PrevDriftAt(tr.body[i - 1], c, t0);
                    else if (k.rel) k.v[c] = (i == 0 ? 0f : tr.body[i - 1].v[c]) + k.v[c];                      // idle life: around the last pose
                }
                k.fromL = curL; k.fromR = curR;
                if (k.handL != null) { curL = k.handL; lastHL = i; } if (k.handR != null) { curR = k.handR; lastHR = i; }
                // automatic anticipation: only a big move gathers first
                if (k.antic < 0f)
                {
                    float big = 0f; for (int c = 1; c < PerfCh; c++) big = Mathf.Max(big, Mathf.Abs(k.v[c] - k.start[c]));
                    bool bigHand = (k.handL != null && k.handL != k.fromL && PerformHomes.Far(k.fromL, k.handL)) || (k.handR != null && k.handR != k.fromR && PerformHomes.Far(k.fromR, k.handR));
                    k.antic = (big > 9f || bigHand ? .12f : big > 4f ? .06f : 0f) * FluidExag();
                }
                // moving hold: drift toward a slightly different pose (seeded per key, the same every run)
                for (int c = 1; c < PerfCh; c++)
                {
                    h = unchecked(h * 16777619u ^ (uint)(i * 131 + c * 7919)); float r = ((h >> 8) % 2001u) / 1000f - 1f;
                    float amp = c == 9 ? 2.6f : c == 10 ? 2f : c >= 7 && c <= 8 ? 1.8f : c == 11 ? .015f : 1.4f;
                    // a settle that keeps going a little the way the move went (follow-through), more after a big move (judge: the
                    // climax fist held at 0.7 % of the strike speed; the reference keeps 10-16 %)
                    float trav = k.v[c] - k.start[c], cont = Mathf.Clamp(.12f * trav, c == 11 ? -.03f : -3f, c == 11 ? .03f : 3f);
                    k.drift[c] = r * amp + (k.rel ? 0f : cont);
                }
                h = unchecked(h * 16777619u ^ 0x9e37u);
                k.driftL = new Vector3(((h >> 3) % 21u) - 10f, ((h >> 9) % 21u) - 10f, ((h >> 15) % 21u) - 10f) * .003f;
                h = unchecked(h * 16777619u ^ 0x7f4au);
                k.driftR = new Vector3(((h >> 3) % 21u) - 10f, ((h >> 9) % 21u) - 10f, ((h >> 15) % 21u) - 10f) * .003f;
                // hand shapes switch when the hand is ~40 % there (the shape the home asks for; null = leave it)
                string shL = k.handL != null ? PerformHomes.Shape(k.handL) : null, shR = k.handR != null ? PerformHomes.Shape(k.handR) : null;
                if (shL != null) tr.hands.Add(new Key<string[]>(k.t + k.delay[5] + k.dur * .4f, new[] { shL, null }));
                if (shR != null) tr.hands.Add(new Key<string[]>(k.t + k.delay[6] + k.dur * .4f, new[] { null, shR }));
            }
            tr.hands.Sort((a, b) => a.t.CompareTo(b.t));
        }

        static bool PartMoves(BodyKey k, int p)
        {
            if (p == 5) return k.handL != null && k.handL != k.fromL;
            if (p == 6) return k.handR != null && k.handR != k.fromR;
            for (int c = 0; c < PerfCh; c++) if (PerfPart[c] == p && k.has[c]) return true;
            return false;
        }

        /// <summary>Biased ease (0..1 -> 0..1): the fastest point at m (earlier = snappier), power curves out of A and into B
        /// joined with the same speed at m (C1). snap 0 = an even ease, 1 = very snappy with a long settle.</summary>
        static float BodyCurve(float u, float snap)
        {
            u = Mathf.Clamp01(u);
            float m = .5f - .22f * snap, ein = 2f - .6f * snap, eout = 2f + 1.6f * snap;
            float mp = (eout / (1f - m)) / (ein / m + eout / (1f - m));
            return u < m ? mp * Mathf.Pow(u / m, ein) : 1f - (1f - mp) * Mathf.Pow((1f - u) / (1f - m), eout);
        }

        /// <summary>Progress of part p of key k at time t: below 0 = anticipation (the small move the other way), above 1 =
        /// overshoot (the dragging part most), 1 = arrived.</summary>
        const float HandSnapMax = .72f;   // the hands never take the snappiest eases (owner: hands snapped violently)
        static float BodyW(BodyKey k, int p, float t)
        {
            float s = k.t + k.delay[p];
            float a = Mathf.Max(0f, k.antic) * (p == k.drag ? .6f : 1f);   // the dragging part gathers least (it trails)
            if (t < s - k.ta) return 0f;
            if (t < s) return -a * Mathf.SmoothStep(0f, 1f, (t - (s - k.ta)) / Mathf.Max(1e-3f, k.ta));
            float u = (t - s) / k.dur;
            if (u >= 1f) return 1f;
            float o = k.over * (p == k.drag ? 1f : .4f);
            return -a + (1f + a) * BodyCurve(u, p >= 5 ? Mathf.Min(k.snap, HandSnapMax) : k.snap) + o * Mathf.Sin(Mathf.PI * Mathf.Clamp01((u - .45f) / .55f));
        }

        static float BodyArrive(BodyKey k, int p) => k.t + k.delay[p] + k.dur;

        static float PrevDriftAt(BodyKey k, int c, float t)
        {
            float ta = BodyArrive(k, PerfPart[c]);
            return t <= ta ? 0f : k.drift[c] * HoldEase(t - ta);
        }

        /// <summary>Moving hold: 0 at the arrival, 1 after ~1.6 s, fastest early on but starting from a low speed (a smoothstep
        /// over 2.5 s had the held pose nearly still for its first second = the "frozen" holds the judge measured).</summary>
        static float HoldEase(float q)
        {
            float x = Mathf.Clamp01(q / 1.6f);
            float e = 1f - (1f - x) * (1f - x) * (1f - x);                 // ease-out
            return e * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(q / .25f));   // ...joined to the arrival without a kick
        }

        /// <summary>Channel c of key k at time t (its move + the hold drift after it arrived).</summary>
        static float BodyChannel(BodyKey k, int c, float t)
        {
            float w = BodyW(k, PerfPart[c], t);
            return k.start[c] + (k.v[c] - k.start[c]) * w + PrevDriftAt(k, c, t);
        }

        /// <summary>[perform] squash & stretch of key k at t: how far the move travels (lunge / lean / hip roll) decides how much;
        /// the torso stretches on the fastest part of the move and squashes as it lands, then settles in .3 s.</summary>
        static float BodySquash(BodyKey k, float t, bool active)
        {
            float big = Mathf.Abs(k.v[11] - k.start[11]) * 40f + Mathf.Abs(k.v[2] + k.v[3] - k.start[2] - k.start[3]) * .35f + Mathf.Abs(k.v[1] - k.start[1]) * .4f;
            big = Mathf.Clamp01((big - 2f) / 8f);
            if (big < 1e-3f) return 0f;
            float arr = BodyArrive(k, 2), q = t - arr, s = 0f;
            if (active)
            {
                float dt = 1f / 30f, w1 = BodyW(k, 2, t), w0 = BodyW(k, 2, t - dt);
                float spd = (w1 - w0) / dt * k.dur;                          // 1 = the average speed of the move
                s = .035f * Mathf.Clamp01((spd - 1.1f) / 1.4f);              // stretch on the fast part
            }
            if (q > 0f && q < .3f) s -= .028f * Mathf.Sin(Mathf.PI * q / .3f);   // squash as it lands, then settle
            return s * big;
        }

        /// <summary>[perform] a hand key at t: its progress (above 1 after arriving = the settle past a gesture home) and its hold
        /// drift (her frame, m). A gesture in the air keeps going a little past where it arrived and comes back (settle: 4 % of
        /// the travel out over ~.3 s, back to the home over the next ~.7 s); a hand on her body only drifts.</summary>
        static float HandHold(BodyKey hk, int sd, float t, out Vector3 drift)
        {
            float u = BodyW(hk, 5 + sd, t), arr = BodyArrive(hk, 5 + sd);
            drift = t <= arr ? Vector3.zero : (sd == 0 ? hk.driftL : hk.driftR) * HoldEase(t - arr);
            // re-grip: a held hand settles into a new spot every ~1.6-2.4 s (1-1.5 cm, eased over .35 s), so a long hold never
            // freezes (judge: the folded hands moved under 1 cm in 6.5 s). Seeded per key and step: the same every run.
            if (t > arr + .6f)
            {
                uint hh = unchecked((uint)Mathf.Max(0f, hk.t * 1000f) * 2654435761u ^ (uint)(sd * 7919 + 17));
                float per = 1.6f + .8f * ((hh >> 9) % 1001u) / 1000f, q = t - arr - .6f;
                int n = Mathf.FloorToInt(q / per); float f = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((q - n * per) / .35f));
                Vector3 O(int i)
                {
                    if (i < 0) return Vector3.zero;
                    uint g = unchecked(hh ^ (uint)(i * 40503 + 7)); g = unchecked(g * 16777619u);
                    return new Vector3(((g >> 3) % 21u) - 10f, ((g >> 11) % 21u) - 10f, ((g >> 19) % 21u) - 10f) * .0015f;
                }
                drift += Vector3.Lerp(O(n - 1), O(n), f) * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(q / .35f));
            }
            string to = sd == 0 ? hk.handL : hk.handR;
            if (t > arr && u >= 1f && to != null && to != "side" && !PerformHomes.Contact(to))
            {
                float q = t - arr;
                u = 1f + .04f * (Mathf.SmoothStep(0f, 1f, q / .3f) - Mathf.SmoothStep(0f, 1f, (q - .3f) / .7f));
            }
            return u;
        }

        /// <summary>[perform] this frame's acting values into the state (PolyCharacter.Performer applies them).</summary>
        /// <summary>the start time of the latest walk / run that begins in (t0, t1], NaN if none</summary>
        static float WalkStartIn(Track tr, float t0, float t1)
        {
            float r = float.NaN;
            foreach (var s in tr.spans) if (s.kind == SpanKind.Walk && !s.glide && s.t0 > t0 && s.t0 <= t1) r = s.t0;
            return r;
        }

        void EvalBody(Track tr, float t, CharState st)
        {
            st.perfOn = tr.ch != null && tr.ch.Perform;
            if (!st.perfOn) return;
            // emphasis accents: a quick dip on the stressed word (in .12 s, out over .35 s), on top of whatever the keys do
            float handBeat = 0f;
            foreach (var a in tr.accents)
            {
                float u = t - a.x; if (u < 0f || u > .45f) continue;
                float b = u < .1f ? Mathf.SmoothStep(0f, 1f, u / .1f) : 1f - Mathf.SmoothStep(0f, 1f, (u - .1f) / .35f);
                // the whole upper body takes the beat (a head-only nod reads as a bobble-head): the chest dips with it, the
                // shoulders give a little lift on the stressed words
                st.perf[10] += .7f * a.y * b; st.perf[9] += a.z * b; st.perf[3] += .45f * a.y * b; st.perf[2] += .15f * a.y * b;   // the face dips ~1.3 x y in all
                if (a.w >= 1f) { st.perf[7] += .3f * a.y * b; st.perf[8] += .28f * a.y * b; }
                handBeat += a.w * b * Mathf.Clamp01(a.y / 6f);
            }
            if (tr.body.Count == 0) { st.perfFrom[0] = st.perfFrom[1] = st.perfTo[0] = st.perfTo[1] = "side"; return; }
            int i = -1; for (int j = 0; j < tr.body.Count; j++) if (tr.body[j].t - tr.body[j].ta <= t) i = j; else break;
            if (i < 0) { st.perfFrom[0] = st.perfFrom[1] = st.perfTo[0] = st.perfTo[1] = "side"; return; }
            var k = tr.body[i];
            for (int c = 0; c < PerfCh; c++)
            {
                float v = BodyChannel(k, c, t);
                // [walk ends a lunge] a lunge is toward / away from someone where she stood: a walk after the key that set it ends it
                // (Pinky backed off -0.12, walked 1 m, and on arrival the held lunge pulled his hips 9.5 cm and his head 22 cm back
                // in .3 s - the walk-stop "bounce")
                if (c == 11 && Mathf.Abs(v) > 1e-5f) { float tw = WalkStartIn(tr, k.t, t); if (!float.IsNaN(tw)) v *= 1f - Mathf.SmoothStep(0f, 1f, (t - tw) / .5f); }
                st.perf[c] += v;
            }
            // [hold sway] a slow, never-repeating sway of the head and chest under everything (two incommensurate sines per channel,
            // phase seeded per character): judge round 4 measured holds at 1-3 % of the move speed (the reference keeps 10-16 %)
            {
                int hsh = 0; string tid = tr.def != null ? tr.def.id : null; if (tid != null) foreach (char ch in tid) hsh = hsh * 31 + ch;
                float ph = (hsh & 1023) * .0137f, ms = tr.ch.Male ? .6f : 1f;
                float W(float f1, float f2) => .65f * Mathf.Sin(2f * Mathf.PI * f1 * t + ph * 3.1f) + .35f * Mathf.Sin(2f * Mathf.PI * f2 * t + ph * 7.7f);
                st.perf[9] += 2.4f * ms * W(.21f, .53f); st.perf[10] += 1.6f * ms * W(.29f, .61f);
                st.perf[3] += 1.1f * ms * W(.17f, .43f); st.perf[6] += 1.6f * ms * W(.25f, .47f);
            }
            // [masked] a masked face cannot act: his head and shoulders carry it - head tilt / nod x 1.6, shoulders x 1.4 (judge round
            // 13: Pinky's head peaked at 10-26 deg/s over 8-28 s, his reaction shot read as a 5 deg tilt). The body stays calm.
            if (tr.ch.Masked) { st.perf[9] *= 1.6f; st.perf[10] *= 1.6f; st.perf[7] *= 1.4f; st.perf[8] *= 1.4f; }
            // squash & stretch (cartoon timing, scaled by "exaggerate"): a big move stretches the torso a few % at its fastest point
            // and squashes it a little as it lands, then it settles - only on moves that travel (lean / lunge / big stance changes)
            {
                float sq = BodySquash(k, t, true);
                if (i > 0) sq += BodySquash(tr.body[i - 1], t, false);   // the landing squash of the key before finishes (no pop)
                st.perf[12] = Mathf.Clamp(sq * FluidExag(), -.04f, .05f);
            }
            // hands: from the home before -> the home of the latest key that moved that hand
            for (int sd = 0; sd < 2; sd++)
            {
                // the latest key whose move for THIS hand has begun (a hand may start later than its key: see FinishBody)
                int li = -1;
                for (int j = 0; j < tr.body.Count; j++)
                {
                    var bj = tr.body[j]; if ((sd == 0 ? bj.handL : bj.handR) == null) continue;
                    if (bj.t + bj.delay[5 + sd] - bj.ta <= t) li = j; else break;
                }
                st.perfCarry[sd] = Vector3.zero; st.perfCarryU[sd] = 0f; st.perfFrom2[sd] = "side";
                if (li < 0) { st.perfFrom[sd] = st.perfTo[sd] = "side"; st.perfU[sd] = 1f; st.perfDrift[sd] = Vector3.zero; continue; }
                var hk = tr.body[li];
                st.perfFrom[sd] = sd == 0 ? hk.fromL : hk.fromR; st.perfTo[sd] = sd == 0 ? hk.handL : hk.handR;
                st.perfU[sd] = HandHold(hk, sd, t, out st.perfDrift[sd]);
                // the hold offset of the hand's previous key when this move began fades out over the move (no jump)
                int pi = -1; for (int j = li - 1; j >= 0; j--) if ((sd == 0 ? tr.body[j].handL : tr.body[j].handR) != null) { pi = j; break; }
                if (pi >= 0)
                {
                    var pk = tr.body[pi];
                    float tb = Mathf.Min(t, hk.t + hk.delay[5 + sd] - hk.ta);   // the old key as it was when the new move began
                    float uo = HandHold(pk, sd, tb, out var dOld);
                    float fade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(st.perfU[sd]));
                    // past its home (the settle of a gesture) or not quite there yet (the hand starts at 85 % of the old move): the
                    // difference to the old home fades out over the new move. From the rest at her side only the "not there yet"
                    // part (the normal arms own the side rest and its drift)
                    bool fromSide = st.perfFrom[sd] == "side";
                    st.perfCarry[sd] = fromSide ? Vector3.zero : dOld * fade;
                    st.perfCarryU[sd] = (fromSide ? Mathf.Min(0f, uo - 1f) : uo - 1f) * fade;
                    st.perfFrom2[sd] = sd == 0 ? pk.fromL : pk.fromR;
                }
                st.perfArc[sd] = hk.snap;
                // a gesture held in the air beats with her stressed words (a jab: 3.5 cm down, 2 cm forward - a held fist re-tightens
                // with the stressed word). It fades in as the hand arrives at a gesture and out as the hand leaves one, so a new move
                // never starts with the jab cut off (a 3.1 cm pop at the start of a fold)
                if (handBeat > 1e-3f)
                {
                    bool toG = st.perfTo[sd] != "side" && !PerformHomes.Contact(st.perfTo[sd]), fromG = st.perfFrom[sd] != "side" && !PerformHomes.Contact(st.perfFrom[sd]);
                    float uu = Mathf.Clamp01(st.perfU[sd]);
                    float wTo = toG ? Mathf.SmoothStep(0f, 1f, (st.perfU[sd] - .7f) / .3f) : 0f, wFrom = fromG ? 1f - Mathf.SmoothStep(0f, 1f, uu / .5f) : 0f;
                    Vector3 jab = new Vector3(0f, -.035f, .02f) * Mathf.Min(handBeat, 1.2f) * (tr.ch.Male ? .8f : 1f);
                    st.perfDrift[sd] += jab * wTo; st.perfCarry[sd] += jab * wFrom;   // arriving / leaving (the carry fades with the move)
                }
            }
        }
    }
}
