// [face3d] REAL 3D face for Roblox dynamic heads: the head mesh's own FACS poses, baked into the glb as blend shapes by
// tools/roblox-avatar-export/rbx_face3d_build.py (closed, closed_l/_r, look_*, ah, o, e, mm, happy, sad, angry, surprised,
// worried, smug, wink). No texture swapping, no photo plate: the eyelids, brows, jaw and lips move on the head itself.
// Same inputs as FaceFrames (mood, talk, t, seed); blink timing = FaceFrames.BlinkAmount (the previewer's schedule).
using System;
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public class Face3D
    {
        public readonly SkinnedMeshRenderer smr;
        readonly Dictionary<string, int> idx = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        readonly float[] cur;                 // smoothed mood + glance weights (0..1), per blend shape
        readonly float[] tgt;
        float lastT = float.NaN;
        /// <summary>[talk open] profile "talkOpen" (0..1, default 1): how far the vowels open the jaw. The anime girl heads
        /// drop the whole jaw on "ah" / "o": at full weight the chin stretched down into a long face while she talked.</summary>
        public float TalkOpen = 1f;
        public float AhDrop, AhRatio;
        /// <summary>[expressive face 2026-11-18] profile "faceStyle": "expressive" (script / cast "face_style" overrides):
        /// moods built from the extra shapes of rbx_face3d_more.py (brows, cheeks, one-sided smiles, pout, pupils ...),
        /// a living resting face (micro brow moves, saccades, soft smile, lid drift), brow accents while talking, a blink
        /// on every mood change and springy onsets. Off (or a model without the extra shapes) = the old face, unchanged.</summary>
        public bool Expressive;
        public bool HasExpressiveShapes => idx.ContainsKey("brow_in_up");
        /// <summary>[eye gaze 2026-11-25] set every frame by PolyCharacter (opt-in "gaze"): where the irises point, in the mood
        /// gaze units (x: + = her left, y: + = up; 1 = the full look_* shape). 0 = the face as before.</summary>
        public float GazeX, GazeY;
        /// <summary>[mouth 2026-11-25] set every frame from the script's "mouth" / "chew" events: a held mouth shape (open 0..1
        /// in the same units as the talk vowels, so the profile's talk gain applies) and closed-mouth chewing (0..1 jaw).</summary>
        public float MouthOpen, Chew; public int MouthShape;
        static readonly string[] Vowels = { "ah", "e", "o", "mm" };
        void ScriptedMouth(float[] w)
        {
            float mo = Mathf.Clamp01(MouthOpen), ch = Mathf.Clamp01(Chew);
            if (mo < 0.001f && ch < 0.001f) return;
            float take = Mathf.Max(mo > 0.001f ? 1f : 0f, ch);
            foreach (var v in Vowels) if (idx.TryGetValue(v, out int vi)) w[vi] *= 1f - take;            // the talk / mood mouth gives way
            if (mo > 0.001f) Add(w, MouthShape == 1 ? "ah" : MouthShape == 2 ? "e" : MouthShape == 3 ? "mm" : "o", mo);
            // chewing with the lips closed: the jaw drops a little (ah) and the lips press again (mm) - never a wide-open mouth
            if (ch > 0.001f) { Add(w, "ah", .085f * ch); Add(w, "o", .04f * ch); Add(w, "mm", .5f * (1f - ch) * (mo > 0.001f ? 0f : 1f)); }
        }
        static readonly string[] MouthMoods = { "happy", "sad", "angry", "smug", "wink", "worried", "mm" };

        // a mood = shape weights + eye closing (left, right; 0..1, blink closes the rest) + gaze (x: + = character's left, y: + = up)
        class Mood { public (string s, float w)[] sh; public float ecL, ecR, lx, ly; public bool noBlink, glances, keepTalk; }
        static readonly Dictionary<string, Mood> Moods = new Dictionary<string, Mood>(StringComparer.OrdinalIgnoreCase);
        static void Def(string names, float ec, params (string, float)[] sh) => Def(names, ec, ec, 0, 0, false, sh);
        static void Def(string names, float ecL, float ecR, float lx, float ly, bool noBlink, params (string, float)[] sh)
        {
            var m = new Mood { sh = sh, ecL = ecL, ecR = ecR, lx = lx, ly = ly, noBlink = noBlink };
            foreach (var n in names.Split(',')) Moods[n.Trim()] = m;
        }
        static Face3D()
        {
            Def("neutral,normal,default", 0f); Moods["neutral"].glances = true;
            Def("happy,smile", 0f, ("happy", 1f));
            Def("joy,laugh,excited,grin,sparkle", 0f, ("happy", 1f), ("ah", .35f));
            Def("sad,pout", .3f, ("sad", 1f));
            Def("very_sad,verysad,cry,crying,sob,sobbing,tears,weeping,devastated,heartbroken,grief", .45f, .45f, 0f, -.3f, false, ("sad", 1f));
            Def("angry,mad,annoyed", .3f, ("angry", 1f));
            Def("grit,gritted,teeth,clench,strain,furious", .35f, ("angry", 1f), ("mm", .22f));   // user: closed-lip angry, no bared teeth (mm .6 pressed the small anime lips out of sight)
            Def("frown,displeased,disapproving,sulk,grumpy", .15f, ("angry", .5f), ("sad", .3f));
            Def("surprised,shocked,scared,horrified,terrified,panic,pupils", 0f, ("surprised", 1f));
            Def("worried,nervous,awkward,afraid", 0f, ("worried", 1f));
            // a silent gasp (surprised + an open "o") and an angry face with the eyes wide open, teeth a little bared: the plain
            // VRoid "surprised" / "angry" read weak in a close-up (judge round 10). Both hold the eyes open without blinking (a blink
            // landed on the peak of her lunge): use them for short beats (about 1-3 s), then a calmer mood.
            Def("shock,gasp", 0f, 0f, 0f, 0f, true, ("surprised", 1f), ("o", .4f));
            // (judge round 11: with "e" alone it read as a pout; round 13: angry 1 + ah .22 still a pout - VRoid's ALL_Angry purses the
            // mouth, so the open vowel has to outweigh it: angry .75, ah .5)
            // + a part of "surprised" (ALL_Surprised opens the mouth and the eyes: her shock face read well) under the angry brows
            Def("fierce,fired_up", 0f, 0f, 0f, 0f, true, ("angry", .6f), ("surprised", .4f), ("e", .2f), ("ah", .6f));
            Moods["fierce"].keepTalk = true;   // the angry brows / eyes stay at full strength while she shouts (talking halved them: a pout)
            Def("sleepy,bored,calm,tired", .65f);
            Def("smug,cool,teasing,cat", .35f, ("smug", 1f));
            Def("wink", 0f, 1f, 0f, 0f, true, ("wink", 1f));
            Def("thinking", 0f, 0f, .3f, .6f, false);
            Def("shy,blush,embarrassed", .1f, .1f, 0f, -.5f, false, ("happy", .4f));
            Def("confused,dizzy", .1f, ("worried", .6f), ("smug", .3f));
            Def("closed,eyes_closed", 1f, 1f, 0f, 0f, true);
            Def("stare,unblinking,deadpan", 0f, 0f, 0f, 0f, true);   // [stare 2026-11-25] the neutral face that does not blink (a held stare / a line said without blinking)
            Def("blink,neutral_blink", .5f, .5f, 0f, 0f, true);
            Def("look_left", 0f, 0f, .8f, 0f, false); Def("look_right", 0f, 0f, -.8f, 0f, false);
            Def("look_up", 0f, 0f, 0f, .6f, false); Def("look_down", 0f, 0f, 0f, -.6f, false);
            Def("ah,mouth_ah", 0f, ("ah", 1f)); Def("o,mouth_o", 0f, ("o", 1f)); Def("e,mouth_e", 0f, ("e", 1f));
            Def("mm,mouth0", 0f, ("mm", 1f));
        }

        public static Face3D TryCreate(IEnumerable<SkinnedMeshRenderer> list)
        {
            foreach (var s in list)
                if (s && s.sharedMesh && s.sharedMesh.blendShapeCount > 0 && s.sharedMesh.GetBlendShapeIndex("closed") >= 0) return new Face3D(s);
            return null;
        }

        Face3D(SkinnedMeshRenderer s)
        {
            smr = s; var m = s.sharedMesh;
            for (int i = 0; i < m.blendShapeCount; i++) idx[m.GetBlendShapeName(i)] = i;
            cur = new float[m.blendShapeCount]; tgt = new float[m.blendShapeCount];
            // [talk open] how far "ah" moves the face, relative to the head mesh: measured once (logged)
            try
            {
                if (idx.TryGetValue("ah", out int ai))
                {
                    var dv = new Vector3[m.vertexCount]; m.GetBlendShapeFrameVertices(ai, m.GetBlendShapeFrameCount(ai) - 1, dv, null, null);
                    float mx = 0f; foreach (var d in dv) mx = Mathf.Max(mx, d.magnitude);
                    AhDrop = mx; AhRatio = mx / Mathf.Max(1e-4f, m.bounds.size.y);
                    Debug.Log($"[PolyApp] [face3d] {s.name}: ah drop {mx:0.0000} (mesh h {m.bounds.size.y:0.000}, ratio {AhRatio:0.0000})");
                }
            }
            catch (Exception e) { Debug.LogWarning("[PolyApp] [face3d] ah measure: " + e.Message); }
        }

        /// <summary>[face gain] profile "faceGain": {"talk": 3.5, "surprised": 2.5, ...} (opt-in): multiplies those shapes' weights;
        /// "talk" = the vowels ah / e / o. The VRoid conversions came out with 2-3 mm vowels (Alicia's "ah" moves the lips 2.3 mm,
        /// "surprised" 2.7 mm): her mouth read as shut on every line (judge round 5). Absent = every face as before.</summary>
        float[] gain;
        public void SetGain(Dictionary<string, object> g)
        {
            if (g == null || cur == null) return;
            gain = new float[cur.Length]; for (int i = 0; i < gain.Length; i++) gain[i] = 1f;
            foreach (var kv in g)
            {
                float v; try { v = Mathf.Clamp(Convert.ToSingle(kv.Value, System.Globalization.CultureInfo.InvariantCulture), 0f, 5f); } catch { continue; }
                if (kv.Key == "talk") { foreach (var n in new[] { "ah", "e", "o" }) if (idx.TryGetValue(n, out int ti)) gain[ti] = v; }
                else if (idx.TryGetValue(kv.Key, out int gi)) gain[gi] = v;
            }
            Debug.Log($"[PolyApp] [face gain] {smr.name}: " + string.Join(", ", g.Keys));
        }
        float G(int i) => gain != null && i < gain.Length ? gain[i] : 1f;

        public string[] MoodNames { get { var l = new List<string>(Moods.Keys); if (Expressive && HasExpressiveShapes) foreach (var k in XMoods.Keys) if (!l.Contains(k)) l.Add(k); l.Sort(); return l.ToArray(); } }
        public string ResolveName(string mood)
        {
            if (Expressive && HasExpressiveShapes) return FindX(mood, out var xk) != null ? "3dx:" + xk : "3dx:neutral (unknown " + mood + ")";
            return Find(mood, out var key) != null ? "3d:" + key : "3d:neutral (unknown " + mood + ")";
        }

        /// <summary>"angry+blush", "sad blush" ...: the first known word wins (blush has no 3D layer: ignored).</summary>
        static Mood Find(string mood, out string key)
        {
            key = "neutral";
            if (string.IsNullOrEmpty(mood)) return Moods["neutral"];
            if (Moods.TryGetValue(mood.Trim(), out var m)) { key = mood.Trim(); return m; }
            foreach (var w in mood.Split(new[] { '+', ' ', ',' }, StringSplitOptions.RemoveEmptyEntries))
                if (!w.Equals("blush", StringComparison.OrdinalIgnoreCase) && Moods.TryGetValue(w, out m)) { key = w; return m; }
            return null;
        }

        static float Hash(int a, uint seed)
        {
            uint h = unchecked((uint)a * 0x9E3779B1u) ^ seed;
            h ^= h >> 16; h = unchecked(h * 0x7feb352du); h ^= h >> 15; h = unchecked(h * 0x846ca68bu); h ^= h >> 16;
            return (h & 0xFFFFFF) / 16777216f;
        }

        void Add(float[] a, string shape, float w) { if (w != 0f && idx.TryGetValue(shape, out int i)) a[i] += w; }

        /// <summary>[lash fix 2026-11-18] how much the mood's mouth gives way while she talks: 0..1, rising in ~.12 s when a line
        /// starts and falling in ~.4 s after it, NOT the voice level of each syllable. The mood shapes also move the cheeks and the
        /// lower lids (smile = CheekRaiser ...): scaled by the syllable level they pumped the lashes with every "a, a, a".</summary>
        float talkEnv;
        float TalkEnvelope(float talk, float dt)
        {
            float on = talk > 0.001f ? 1f : 0f;
            if (dt < 0f || dt > .25f) { talkEnv = on; return talkEnv; }
            float tau = on > talkEnv ? .12f : .4f;
            talkEnv += (on - talkEnv) * (1f - Mathf.Exp(-dt / tau));
            return Mathf.Clamp01(talkEnv);
        }

        public void Update(string mood, float talk, float t, uint seed)
        {
            if (Expressive && HasExpressiveShapes) { UpdateExpressive(mood, talk, t, seed); return; }   // [expressive face]
            var m = Find(mood, out _) ?? Moods["neutral"];
            Array.Clear(tgt, 0, tgt.Length);
            foreach (var (sn, sw) in m.sh) Add(tgt, sn, sw);
            // gaze: the mood's own + small idle glances (neutral only; same rhythm as FaceFrames)
            float lx = m.lx, ly = m.ly;
            if (m.glances)
            {
                const float block = 2.6f; int g = Mathf.FloorToInt(t / block);
                if (Hash(g, seed ^ 0x61A9u) < 0.45f)
                {
                    float start = g * block + 0.3f + Hash(g, seed ^ 0x1234u) * 0.6f, dur = 0.7f + 0.6f * Hash(g, seed ^ 0x777u);
                    if (t >= start && t < start + dur)
                    {
                        int gx = Mathf.RoundToInt((Hash(g, seed ^ 0x3131u) * 2f - 1f) * 2f), gy = Mathf.FloorToInt(Hash(g, seed ^ 0x9999u) * 3f) - 1;
                        if (gx == 0 && gy == 0) gx = 1;
                        lx += gx * 0.25f; ly += gy * 0.35f;
                    }
                }
            }
            lx = Mathf.Clamp(lx + GazeX, -1f, 1f); ly = Mathf.Clamp(ly + GazeY, -1f, 1f);   // [eye gaze] (0 when off)
            Add(tgt, lx >= 0 ? "look_left" : "look_right", Mathf.Abs(lx));
            Add(tgt, ly >= 0 ? "look_up" : "look_down", Mathf.Abs(ly));

            // smooth mood / gaze changes (~80 ms); a jump in time (seek, review sheet) snaps
            float dt = float.IsNaN(lastT) ? 1f : t - lastT; lastT = t;
            float k = dt < 0f || dt > 0.25f ? 1f : 1f - Mathf.Exp(-dt / 0.08f);
            for (int i = 0; i < cur.Length; i++) cur[i] += (tgt[i] - cur[i]) * k;

            var w = (float[])cur.Clone();
            // talking: the mood's mouth (smile corners, pressed lips ...) gives way to the vowels, so the two never stack into a grin
            float lvT = TalkEnvelope(talk, dt);   // [lash fix 2026-11-18] smooth 'she is speaking', not the per-syllable level (the mood's cheeks / lids pulsed with every vowel)
            if (lvT > 0f && !m.keepTalk) foreach (var ms in MouthMoods) if (idx.TryGetValue(ms, out int mi)) w[mi] *= 1f - 0.55f * lvT;
            // eyes: the mood's closing + blink closes the rest (one closed shape per eye, so a blink never over-closes)
            float b = m.noBlink ? 0f : FaceFrames.BlinkAmount(t, seed);
            float cl = Mathf.Clamp01(m.ecL + b * (1f - m.ecL)), cr = Mathf.Clamp01(m.ecR + b * (1f - m.ecR));
            float both = Mathf.Min(cl, cr);
            Add(w, "closed", both); Add(w, "closed_l", cl - both); Add(w, "closed_r", cr - both);
            // talking: a vowel per syllable (~9 per second): ah / e / o, sometimes closed lips; opening follows the voice level
            if (talk > 0.001f)
            {
                float lv = Mathf.Clamp01((talk - 0.03f) * 1.7f), sp = t * 9f; int syl = Mathf.FloorToInt(sp); float ph = sp - syl;   // small mouth: open strongly
                float h = Hash(syl, seed ^ 0xA0E1u);
                string v = h < 0.52f ? "ah" : h < 0.70f ? "e" : h < 0.92f ? "o" : "mm";   // soft teeth: E (widest, shows teeth) less often
                float open = lv * (0.45f + 0.55f * Mathf.Sin(ph * Mathf.PI)) * (v == "e" ? 0.8f : 1f) * TalkOpen;
                Add(w, v, v == "mm" ? lv : open);
            }
            ScriptedMouth(w);   // [mouth] (nothing when no "mouth" / "chew" event is active)
            for (int i = 0; i < w.Length; i++) smr.SetBlendShapeWeight(i, Mathf.Clamp(w[i], 0f, 1.2f) * G(i) * 100f);
        }
    
        // ================================================================== [expressive face 2026-11-18]
        // a mood = shapes + eye closing (L, R; blink closes the rest) + gaze (x + = character's left, y + = up) + how much of the
        // resting life plays on top (1 = neutral, 0 = held still). Shape names: rbx_face3d_more.py (brow_*, cheek_up, smile_l ...,
        // iris_small / iris_big = pupil size) and the 18 old ones. Weights are tuned on Kailani; the same for every master girl.
        class XMood { public (string s, float w)[] sh; public float ecL, ecR, lx, ly, life = .5f; public bool noBlink; }
        static readonly Dictionary<string, XMood> XMoods = new Dictionary<string, XMood>(StringComparer.OrdinalIgnoreCase);
        static void X(string names, float ec, float life, params (string, float)[] sh) => X(names, ec, ec, 0f, 0f, life, false, sh);
        static void X(string names, float ecL, float ecR, float lx, float ly, float life, bool noBlink, params (string, float)[] sh)
        {
            var m = new XMood { sh = sh, ecL = ecL, ecR = ecR, lx = lx, ly = ly, life = life, noBlink = noBlink };
            foreach (var n in names.Split(',')) XMoods[n.Trim()] = m;
        }
        static readonly string[] XMouth = { "happy", "sad", "angry", "smug", "wink", "worried", "mm", "smile_l", "smile_r", "mouth_down",
            "lip_press", "pout", "cheek_puff", "stretch", "jaw_open", "mouth_l", "mouth_r", "dimple", "nose_wrinkle", "o" };
        static readonly bool xReady = InitX();
        static bool InitX()
        {
            X("neutral,normal,default", 0f, 1f, ("smile_l", .1f), ("smile_r", .1f));
            X("calm,content,relaxed", .22f, .9f, ("smile_l", .22f), ("smile_r", .22f), ("brow_in_up", .08f));
            X("happy,smile", .22f, .7f, ("happy", 1.1f), ("smile_l", .3f), ("smile_r", .3f), ("cheek_up", .8f), ("brow_out_up", .22f), ("brow_in_up", .12f));
            X("joy,grin", .3f, .6f, ("happy", 1f), ("cheek_up", .9f), ("ah", .25f), ("brow_out_up", .3f), ("brow_in_up", .2f));
            X("laugh,laughing", .6f, .5f, ("happy", 1f), ("cheek_up", 1f), ("ah", .45f), ("brow_in_up", .35f), ("brow_out_up", .2f));
            X("excited,sparkle,thrilled,eager", 0f, 0f, 0f, .12f, .5f, false, ("happy", 1.2f), ("cheek_up", .4f), ("lids_wide", .65f), ("brow_out_up", .6f), ("brow_in_up", .4f), ("iris_big", 1f), ("ah", .3f));
            X("love,adoring,dreamy,lovestruck,smitten", .18f, .18f, 0f, .05f, .6f, false, ("happy", .6f), ("cheek_up", .55f), ("brow_in_up", .4f), ("iris_big", 1f));
            X("proud,confident", .22f, .22f, 0f, .12f, .6f, false, ("smile_l", .45f), ("smile_r", .4f), ("brow_out_up", .3f), ("cheek_up", .2f));
            X("relieved", .3f, .6f, ("smile_l", .35f), ("smile_r", .35f), ("brow_in_up", .45f), ("cheek_up", .2f));
            X("sad,down,hurt", .36f, .36f, 0f, -.35f, .45f, false, ("sad", .7f), ("brow_in_up", 1f), ("mouth_down", 1.2f), ("pout", .35f), ("iris_big", .15f));
            X("pout", .15f, .15f, -.35f, -.1f, .5f, false, ("pout", 1.4f), ("cheek_puff", .8f), ("brow_down", .3f), ("brow_in_up", .3f));
            X("very_sad,verysad,cry,crying,sob,sobbing,tears,weeping,devastated,heartbroken,grief", .46f, .46f, 0f, -.42f, .35f, false,
              ("sad", .9f), ("brow_in_up", 1.1f), ("mouth_down", 1.3f), ("pout", .6f), ("stretch", .35f), ("iris_big", .35f));
            X("angry,mad", .26f, .3f, ("brow_down", 1.2f), ("lip_press", .8f), ("mouth_down", .7f), ("nose_wrinkle", .8f), ("iris_small", .45f));
            X("annoyed,irritated", .3f, .4f, ("brow_down", .55f), ("mouth_down", .3f), ("mouth_l", .25f), ("lip_press", .3f));
            X("grit,gritted,teeth,clench,strain,furious,rage,fierce,fired_up", 0f, .15f, ("brow_down", 1.3f), ("lip_press", 1.1f), ("mm", .2f), ("nose_wrinkle", 1f), ("lids_wide", .35f), ("iris_small", .75f));
            X("frown,displeased,disapproving,sulk,grumpy", .2f, .4f, ("brow_down", .5f), ("mouth_down", .6f), ("pout", .25f));
            X("disgust,disgusted,gross,yuck", .35f, .35f, -.25f, 0f, .3f, false, ("nose_wrinkle", 1.4f), ("brow_down", .7f), ("mouth_down", .8f), ("mouth_l", .5f), ("smile_r", .3f));
            X("surprised,surprise,oh", 0f, .2f, ("lids_wide", .9f), ("brow_in_up", .9f), ("brow_out_up", 1f), ("jaw_open", .45f), ("o", .2f), ("iris_small", .35f));
            X("shocked,horrified,terrified,panic,pupils,stunned,shock,gasp", 0f, .1f, ("lids_wide", 1f), ("brow_in_up", 1f), ("brow_out_up", .8f), ("jaw_open", .6f), ("stretch", .4f), ("iris_small", 1f));
            X("scared,afraid,fear,frightened", 0f, 0f, 0f, 0f, .35f, false, ("lids_wide", .8f), ("brow_in_up", 1f), ("stretch", .7f), ("jaw_open", .15f), ("iris_small", .7f));
            X("worried,nervous,anxious,uneasy", .06f, .9f, ("worried", .7f), ("brow_in_up", 1f), ("stretch", .6f), ("lip_press", .35f), ("lids_wide", .2f), ("iris_small", .25f));
            X("awkward", .1f, .8f, ("brow_in_up", .45f), ("smile_l", .3f), ("stretch", .25f), ("mouth_r", .2f));
            X("sleepy,tired,drowsy", .62f, .4f, ("brow_in_up", .15f), ("mouth_down", .15f));
            X("bored,unimpressed", .45f, .45f, -.15f, -.05f, .5f, false, ("mouth_down", .25f), ("mouth_r", .25f), ("brow_down", .1f));
            X("smug,cool,teasing,cat,sly", .45f, .25f, .15f, -.05f, .6f, false, ("smile_l", 1.3f), ("brow_up_r", .6f), ("brow_down_l", .3f), ("mouth_l", .4f));
            X("skeptical,doubt,doubtful,suspicious", .1f, .45f, 0f, 0f, .5f, false, ("brow_up_l", 1f), ("brow_down_r", .8f), ("mouth_down", .4f), ("mouth_l", .45f));
            X("determined,serious,focused,resolute", .2f, .5f, ("brow_down", .8f), ("lip_press", .8f), ("iris_small", .2f));
            X("curious,interested,intrigued", 0f, 0f, 0f, .05f, .8f, false, ("brow_out_up", .5f), ("brow_in_up", .3f), ("lids_wide", .3f), ("smile_l", .12f), ("smile_r", .12f), ("iris_big", .2f));
            X("wink", 0f, 1f, 0f, 0f, .5f, true, ("wink", 1f), ("smile_l", .4f), ("brow_down_r", .3f));
            X("thinking,pondering,hmm", .1f, .2f, .35f, .55f, .4f, false, ("mouth_r", .6f), ("pout", .35f), ("brow_up_l", .5f), ("brow_down_r", .3f));
            X("shy,blush,embarrassed,bashful", .3f, .3f, .3f, -.5f, .6f, false, ("smile_l", .45f), ("smile_r", .45f), ("brow_in_up", .5f), ("cheek_up", .45f));
            X("confused,dizzy,puzzled,huh", .05f, .3f, 0f, 0f, .5f, false, ("brow_up_l", 1.1f), ("brow_down_r", .7f), ("mouth_r", .6f), ("pout", .35f), ("iris_small", .1f));
            X("closed,eyes_closed", 1f, 1f, 0f, 0f, 0f, true);
            X("blink,neutral_blink", .5f, .5f, 0f, 0f, 0f, true);
            X("look_left", 0f, 0f, .8f, 0f, .6f, false); X("look_right", 0f, 0f, -.8f, 0f, .6f, false);
            X("look_up", 0f, 0f, 0f, .6f, .6f, false); X("look_down", 0f, 0f, 0f, -.6f, .6f, false);
            X("ah,mouth_ah", 0f, 0f, ("ah", 1f)); X("o,mouth_o", 0f, 0f, ("o", 1f)); X("e,mouth_e", 0f, 0f, ("e", 1f)); X("mm,mouth0", 0f, 0f, ("mm", 1f));
            return true;
        }

        static XMood FindX(string mood, out string key)
        {
            key = "neutral";
            if (string.IsNullOrEmpty(mood)) return XMoods["neutral"];
            if (XMoods.TryGetValue(mood.Trim(), out var m)) { key = mood.Trim(); return m; }
            foreach (var w in mood.Split(new[] { '+', ' ', ',' }, StringSplitOptions.RemoveEmptyEntries))
                if (XMoods.TryGetValue(w, out m)) { key = w; return m; }      // "angry+blush": blush itself is in the mood list (shy face)
            return null;
        }

        float[] vel; string xKey; float xChangeT = -99f;
        // a smooth 0..1..0 bump between a and a + d
        static float Bump(float t, float a, float d) { if (t <= a || t >= a + d) return 0f; float u = (t - a) / d; return Mathf.Sin(u * Mathf.PI) * (u < .3f ? Mathf.SmoothStep(0f, 1f, u / .3f) : 1f); }

        void UpdateExpressive(string mood, float talk, float t, uint seed)
        {
            var m = FindX(mood, out var key) ?? XMoods["neutral"];
            if (vel == null) vel = new float[cur.Length];
            Array.Clear(tgt, 0, tgt.Length);
            foreach (var (sn, sw) in m.sh) Add(tgt, sn, sw);
            float life = m.life, lx = m.lx, ly = m.ly, ecAdd = 0f;
            bool talking = talk > 0.001f;
            if (life > 0f)
            {
                // brows: a small lift / knit every few seconds (the face thinks)
                const float bb = 2.3f; int gb = Mathf.FloorToInt(t / bb);
                if (Hash(gb, seed ^ 0xB10Bu) < .6f)
                {
                    float a = gb * bb + Hash(gb, seed ^ 0x51u) * 1.2f, d = .5f + .7f * Hash(gb, seed ^ 0x52u), amp = (.12f + .2f * Hash(gb, seed ^ 0x53u)) * life;
                    float v = Bump(t, a, d) * amp, kind = Hash(gb, seed ^ 0x54u);
                    if (kind < .5f) { Add(tgt, "brow_out_up", v * .9f); Add(tgt, "brow_in_up", v * .6f); }
                    else if (kind < .7f) Add(tgt, "brow_in_up", v);
                    else if (kind < .85f) Add(tgt, Hash(gb, seed ^ 0x55u) < .5f ? "brow_up_l" : "brow_up_r", v);
                    else Add(tgt, "brow_down", v * .7f);
                }
                // mouth: a moment of warmth / a pressed lip / a small shift, now and then
                const float mb = 3.7f; int gm = Mathf.FloorToInt(t / mb);
                if (!talking && Hash(gm, seed ^ 0x3A11u) < .3f)
                {
                    float a = gm * mb + Hash(gm, seed ^ 0x61u) * 1.5f, d = .8f + .8f * Hash(gm, seed ^ 0x62u), v = Bump(t, a, d) * life, kind = Hash(gm, seed ^ 0x63u);
                    if (kind < .45f) { Add(tgt, "smile_l", .16f * v); Add(tgt, "smile_r", .16f * v); Add(tgt, "cheek_up", .1f * v); }
                    else if (kind < .7f) Add(tgt, "lip_press", .3f * v);
                    else Add(tgt, kind < .85f ? "mouth_l" : "mouth_r", .22f * v);
                }
                // eyes: saccades (quick small looks) + a micro-jitter + the lids drifting a little
                const float sb = 1.7f; int gs = Mathf.FloorToInt(t / sb);
                if (Hash(gs, seed ^ 0x5ACCu) < .55f)
                {
                    float a = gs * sb + .2f + Hash(gs, seed ^ 0x71u) * .7f, d = .35f + .55f * Hash(gs, seed ^ 0x72u);
                    if (t >= a && t < a + d)
                    {
                        float e = Mathf.Clamp01((t - a) / .06f) * Mathf.Clamp01((a + d - t) / .06f);   // fast in, fast out (a saccade)
                        lx += (Hash(gs, seed ^ 0x73u) * 2f - 1f) * .4f * e * life; ly += (Hash(gs, seed ^ 0x74u) * 2f - 1f) * .3f * e * life;
                    }
                }
                int gj = Mathf.FloorToInt(t * 2.3f);
                lx += (Hash(gj, seed ^ 0x77u) * 2f - 1f) * .035f * life; ly += (Hash(gj, seed ^ 0x78u) * 2f - 1f) * .03f * life;
                ecAdd = (.03f + .035f * Mathf.Sin(t * .41f + (seed & 255) * .1f)) * life;
                Add(tgt, "iris_big", (.06f + .05f * Mathf.Sin(t * .23f + (seed & 127) * .2f)) * life);   // pupils breathe a little
            }
            if (talking)
            {
                // brows lift on the stressed words; a speaking face is never frozen
                const float ab = .9f; int ga = Mathf.FloorToInt(t / ab);
                float lvA = Mathf.Clamp01((talk - .03f) * 1.7f);
                if (Hash(ga, seed ^ 0xACCEu) < .55f)
                {
                    float a = ga * ab + Hash(ga, seed ^ 0x81u) * .4f, v = Bump(t, a, .4f) * (.25f + .2f * Hash(ga, seed ^ 0x82u)) * lvA * Mathf.Max(.4f, life);
                    Add(tgt, "brow_out_up", v); Add(tgt, "brow_in_up", v * .7f);
                }
            }
            lx = Mathf.Clamp(lx + GazeX, -1f, 1f); ly = Mathf.Clamp(ly + GazeY, -1f, 1f);   // [eye gaze] (0 when off)
            Add(tgt, lx >= 0 ? "look_left" : "look_right", Mathf.Abs(lx));
            Add(tgt, ly >= 0 ? "look_up" : "look_down", Mathf.Abs(ly));

            // springy smoothing (a little overshoot = alive); a jump in time (seek, review sheet) snaps
            float dt = float.IsNaN(lastT) ? 1f : t - lastT; lastT = t;
            if (key != xKey) { if (xKey != null && dt >= 0f && dt <= .25f) xChangeT = t; xKey = key; }
            if (dt < 0f || dt > .25f) { Array.Copy(tgt, cur, cur.Length); Array.Clear(vel, 0, vel.Length); xChangeT = -99f; }
            else
            {
                const float w0 = 2f * Mathf.PI * 6f, zeta = .72f;
                int n = Mathf.Max(1, Mathf.CeilToInt(dt / (1f / 240f))); float h = dt / n;
                for (int s = 0; s < n; s++)
                    for (int i = 0; i < cur.Length; i++)
                    {
                        float acc = w0 * w0 * (tgt[i] - cur[i]) - 2f * zeta * w0 * vel[i];
                        vel[i] += acc * h; cur[i] += vel[i] * h;
                    }
            }
            var w = (float[])cur.Clone();
            float lvT = TalkEnvelope(talk, dt);   // [lash fix] smooth, see TalkEnvelope
            if (lvT > 0f) foreach (var ms in XMouth) if (idx.TryGetValue(ms, out int mi)) w[mi] *= ms == "cheek_puff" ? 1f - lvT : 1f - 0.55f * lvT;
            // eyes: mood closing + lid drift + blink (+ one blink with every mood change: people blink when the feeling turns)
            float b = m.noBlink ? 0f : Mathf.Max(FaceFrames.BlinkAmount(t, seed), Bump(t, xChangeT, .17f));
            float cl = Mathf.Clamp01(m.ecL + ecAdd + b * (1f - m.ecL)), cr = Mathf.Clamp01(m.ecR + ecAdd + b * (1f - m.ecR));
            float both = Mathf.Min(cl, cr);
            Add(w, "closed", both); Add(w, "closed_l", cl - both); Add(w, "closed_r", cr - both);
            if (talking)
            {
                float lv = Mathf.Clamp01((talk - 0.03f) * 1.7f), sp = t * 9f; int syl = Mathf.FloorToInt(sp); float ph = sp - syl;
                float hh = Hash(syl, seed ^ 0xA0E1u);
                string v = hh < 0.52f ? "ah" : hh < 0.70f ? "e" : hh < 0.92f ? "o" : "mm";
                float open = lv * (0.45f + 0.55f * Mathf.Sin(ph * Mathf.PI)) * (v == "e" ? 0.8f : 1f) * TalkOpen;
                Add(w, v, v == "mm" ? lv : open);
            }
            ScriptedMouth(w);   // [mouth]
            // never both pupil shapes at once: they cancel into one signed size
            if (idx.TryGetValue("iris_small", out int isi) && idx.TryGetValue("iris_big", out int ibi))
            { float sz = w[ibi] - w[isi]; w[ibi] = Mathf.Max(0f, sz); w[isi] = Mathf.Max(0f, -sz); }
            for (int i = 0; i < w.Length; i++) smr.SetBlendShapeWeight(i, Mathf.Clamp(w[i], 0f, 1.6f) * G(i) * 100f);   // expressive: up to 1.6 (the small mouth needs it)
        }
    }
}
