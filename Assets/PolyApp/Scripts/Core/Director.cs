// The Director turns a parsed script into the state of the whole scene at any time t.
// Evaluate(t) is a pure function of t (apart from spring physics), so the preview and the export match frame for frame.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PolyApp
{
    public partial class Director
    {
        // ---------------- types ----------------
        enum SpanKind { Stand, Walk, Sit }

        class Span
        {
            public SpanKind kind;
            public float t0, t1 = float.MaxValue;
            public Vector3 p0, p1;          // stand: p0; walk: p0 -> p1; sit: p0 = standing spot, p1 = hip target
            public float yaw0, yaw1;        // stand: turn from yaw0 to yaw1 over turnDur; walk: yaw1 = walking direction
            public float turnDur = 0.45f;
            public string clip;             // walk / sit clip
            public float rate = 1;          // clip playback rate (walks)
            public float fade = 0.3f;       // crossfade from the previous span
            public int seq;                 // insertion order (stable sort)
            // [pose edit] stand spans: slide from `from` to p0 over `slide` s (pose "at"); where the span came from
            public Vector3 from; public float slide;
            // [mb sit] stand spans: the root goes from `from` to p0 in step with the hips height of slideClip (0..slideEnd s):
            // the in-place MotionBricks sit-down / stand-up moves the hips straight down / up, so the body travels onto / off
            // the seat exactly as fast as she lowers / rises (feet stay planted, no slide after, no snap)
            public string slideClip; public float slideEnd; public float slideRate = 1f;   // slideRate: clip seconds per film second ([up speed])
            public Ev src; public bool initial, byPose;
            public bool glide;              // [scenes] zero-g: a smooth drift instead of steps
            // [desk hands] sit "hands_on": [x, y, z] = wrists rest there (desk / laptop) with a small typing motion; lean = deg
            public bool hands, handsOne; public Vector3 handsAt; public float lean;
            // [glb world] walk: corners of the routed path (p0 .. p1) with their running length; lie: sit span frozen at holdT of the clip
            public Vector3[] path; public float[] pathLen;
            public bool lie; public float holdT;
            public float floorY = float.NaN;   // [rbx seat] sit: the floor under the seat (only for characters with profile "seat")
        }

        /// <summary>[pose edit] a script "pose" event resolved to a time range (see Edit/PoseJoints.cs for the values).</summary>
        class PoseSpan { public Ev ev; public PoseData data; public float t0, t1, blend = 0.25f, peak = -1; public bool hold; public string until; public float[] wj; }

        class ActSpan
        {
            public float t0, t1, speed = 1, holdAt = -1, fadeOut = 0.25f, fadeIn = 0.2f, lift, liftEnd = -1; public string clip; public bool loop;
            // [act seal 2026-11-09] set by the script ("fade_in" / "fade_out" written) = never changed by SealActs;
            // holdAuto = a "hold" pose with no "until"/"dur" (dead, fallen, kneeling): lasts until the next pose or scene change
            public bool fadeInSet, fadeOutSet, holdAuto;
            // [reverse 2026-11-09] OPT-IN "reverse": true = the clip plays backwards (mx_kneel_down reversed = a real stand-up
            // from kneeling instead of a 0.25 s blend pop). Default false: old scripts unchanged.
            public bool reverse;
            public float height;   // [act height] constant metres above the ground while this act plays
            /// <summary>Weight at t: fades in over fadeIn ("fade_in": 0 = starts at full weight, e.g. right after a held
            /// first frame of the same clip, so no standing frame shows in between) and out over fadeOut.</summary>
            public float W(float t) => Mathf.Min(fadeIn <= 0 ? (t >= t0 ? 1f : 0f) : Smooth((t - t0) / fadeIn), fadeOut <= 0 ? (t < t1 ? 1f : 0f) : Smooth((t1 - t) / fadeOut));
            /// <summary>"lift": m the body is raised while the clip is near the floor (lying / getting up: the block bodies are
            /// thicker than Noa, whose hips heights the clips carry), fading to 0 at clip time "lift_end" (default: clip end).</summary>
            public float LiftAt(float lt, float clipDur) { if (lift == 0) return 0; float e = liftEnd > 0 ? liftEnd : clipDur; return lift * (1f - Smooth(lt / Mathf.Max(0.05f, e))); }
        }
        class HeadSpan { public float t0, t1; public bool shake; }
        class Key<T> { public float t; public T v; public Key(float t, T v) { this.t = t; this.v = v; } }
        // [reach] one key of a hand going to a world point; keys ease into each other (smoothstep); the last key holds
        class ReachKey
        {
            public bool late;   // [reach late]
            public float t, w, lean; public Vector3 at, palm, fing, pole; public int side; public bool local;   // local: "at" is in the character frame (x right, y up, z forward, from the root) = the hand travels WITH a walk
            // [reach grip] "to": cast id + "part" (rhand lhand rwrist rforearm lforearm rupperarm lupperarm head chest hips | bone) + "off"
            // [x,y,z] in that character's frame: the target is read LIVE every frame (it follows the other body); "grip": palm on the
            // target (default true with "to"), "gap" m (default .04 with "to", else 0), "curl" 0..1 (default .65 when gripping)
            public string toWho, toPart; public Vector3 toOff; public bool grip, palmGiven; public float gap, curl = -1f;
            // [reach prop] "prop": id of a sandbox build + "at" [x,y,z] in THAT BUILD'S OWN frame (the blueprint's part coordinates):
            // the target is read live for time t, so the hand stays on the prop while it rides the waves, tilts, drifts or is moved
            public string prop;
            public float roll;   // [reach supinate] extra forearm roll allowed (deg), opt-in
        }
        float reachEvalT;

        // [reach grip] live target of a key: the part of the other cast member (+ off in its frame), or the written point
        Vector3 ReachTarget(ReachKey k, PolyCharacter me, out Vector3 inward)
        {
            inward = Vector3.zero;
            if (k.prop != null) return GlbWorld.Of(World) is SandboxWorld psw && psw.PropPoint(k.prop, k.at, reachEvalT, out var pw) ? pw : k.at;   // [reach prop]
            if (k.toWho == null || !byId.TryGetValue(k.toWho, out var ot) || ot.ch == null) return k.at;
            var p = PolyAppMain.PartPos(ot.ch, k.toPart);
            if (!p.HasValue) return k.at;
            var tf = ot.ch.transform; var c = p.Value + tf.right * k.toOff.x + Vector3.up * k.toOff.y + tf.forward * k.toOff.z;
            // the hand comes from the reacher's shoulder side: the palm faces the part from there (gap = the hand stays on the surface)
            var sh = me != null ? me.Bone(k.side == 0 ? "LeftUpperArm" : "RightUpperArm") : null;
            Vector3 from = sh != null ? sh.position : (me != null ? me.transform.position + Vector3.up * 1.2f : c - tf.forward);
            Vector3 o = c - from; o.y *= 0.35f; if (o.sqrMagnitude < 1e-6f) o = -tf.forward; inward = o.normalized;
            return c;
        }

        // [feel] anticipation: a bump that rises over the .18 s BEFORE a gesture clip starts and releases over its first .14 s
        // (the clip's own fade-in carries the body out of the gathered pose = wind-up -> release). Idles, walks, sits, lying,
        // kneeling and the automatic "alive" clips get none. Pure in t.
        static bool IsGesture(string c)
        {
            if (string.IsNullOrEmpty(c)) return false;
            return !(c.Contains("idle") || c.Contains("walk") || c.Contains("run") || c.Contains("sit") || c.Contains("lie") || c.Contains("kneel")
                     || c.Contains("crouch") || c.Contains("breath") || c.Contains("jog") || c.Contains("dance") || c.Contains("sleep"));
        }
        static float AnticAt(Track tr, float t)
        {
            float best = 0f;
            foreach (var a in tr.acts)
            {
                if (a.t0 > t + 0.2f || a.t0 < t - 0.2f || !IsGesture(a.clip)) continue;
                float v = t < a.t0 ? Mathf.SmoothStep(0f, 1f, 1f - (a.t0 - t) / 0.18f) : 1f - Mathf.SmoothStep(0f, 1f, (t - a.t0) / 0.14f);
                if (v > best) best = v;
            }
            return Mathf.Clamp01(best);
        }

        // [feel] script "feel": number (both) | false | {"follow": 0..2, "anticipation": 0..2}; cast "feel" overrides per person
        void ApplyFeel(Track tr)
        {
            float fol = tr.ch.FeelDefault, ant = tr.ch.IsRobloxBody ? 1f : 0f;
            void Read(object o)
            {
                if (o is bool b) { if (!b) { fol = 0f; ant = 0f; } else { fol = Mathf.Max(fol, 1f); ant = Mathf.Max(ant, 1f); } }
                else if (o is double || o is float || o is long || o is int) { fol = ant = System.Convert.ToSingle(o); }
                else if (o is Dictionary<string, object> d) { fol = d.F("follow", fol); ant = d.F("anticipation", ant); }
            }
            if (M.raw != null && M.raw.Has("feel")) Read(M.raw.Get("feel"));
            if (tr.def.raw != null && tr.def.raw.Has("feel")) Read(tr.def.raw.Get("feel"));
            tr.ch.SetFeel(fol); tr.antic = Mathf.Clamp(ant, 0f, 2f);
            // [expressive face 2026-11-18] script "face_style": "classic" | "expressive" (cast "face_style" wins); none = the profile
            string fs = null;
            if (M.raw != null && M.raw.Get("face_style") is string sfs) fs = sfs;
            if (tr.def.raw != null && tr.def.raw.Get("face_style") is string cfs) fs = cfs;
            tr.ch.SetFaceStyle(fs);
            // [eye gaze 2026-11-25] OPT-IN: script "gaze": true (cast "gaze" wins) = the irises turn to the look target and lead
            // the head (3D faces with look_* shapes: VRoid dolls, Roblox dynamic heads). Absent = every face as before.
            bool gz = false;
            if (M.raw != null && M.raw.Get("gaze") is bool sgz) gz = sgz;
            if (tr.def.raw != null && tr.def.raw.Get("gaze") is bool cgz) gz = cgz;
            tr.ch.GazeOn = gz;
            // [talk open 2026-11-25] OPT-IN cast "talk_open": 0..1 = how far the talk vowels open the mouth for this script (the
            // profile's "talkOpen" otherwise): a deadpan speaker that never grins or bares teeth on "e" / "ah"
            if (tr.def.raw != null && tr.def.raw.Has("talk_open")) tr.ch.SetTalkOpen(tr.def.raw.F("talk_open", 1f));
        }

        void EvalReach(Track tr, float t, CharState st)
        {
            reachEvalT = t;
            EvalReachList(tr, tr.reach, t, st);
            if (tr.reach2.Count > 0) { st.SwapReach(); st.reachW = 0f; EvalReachList(tr, tr.reach2, t, st); st.SwapReach(); }   // [two hand reach] the left hand's own track
        }
        void EvalReachList(Track tr, List<ReachKey> k, float t, CharState st)
        {
            int n = k.Count; st.reachLocal = false; st.reachLate = false; st.reachGrip = false; st.reachCurl = -1f; st.reachGap = 0f; st.reachPalmW = Vector3.zero; st.reachRoll = 0f;
            if (n == 0 || t < k[0].t) return;
            int i = 0; while (i + 1 < n && k[i + 1].t <= t) i++;
            ReachKey a = k[i], b = i + 1 < n ? k[i + 1] : a;
            float u0 = b == a ? 0f : Mathf.Clamp01((t - a.t) / Mathf.Max(1e-3f, b.t - a.t));
            float u = Mathf.SmoothStep(0f, 1f, u0);
            Vector3 ta = ReachTarget(a, tr.ch, out _), tb = b == a ? ta : ReachTarget(b, tr.ch, out _);
            // [reach natural] a hand moved by keys read as robotic: straight path, same ease everywhere, everything arriving on
            // the same frame, frozen holds. Four fixes from animation practice (script top "reach_natural": false = the old
            // way). Not for hands that follow a prop / another character (those must stay exactly on their target).
            bool natural = (M.raw == null || M.raw.B("reach_natural", true)) && a.prop == null && b.prop == null && a.toWho == null && b.toWho == null;
            float uRot = u; Vector3 extra = Vector3.zero;
            if (natural)
            {
                Vector3 d = tb - ta; float dist = d.magnitude;
                if (dist > .02f)
                {
                    // 1 spacing: leaves fast, settles slowly (not the same ease in and out)
                    u = Mathf.Lerp(u, 1f - Mathf.Pow(1f - u0, 3f), .55f);
                    // 2 arc: the hand swings on a curve (up and away from the body), never along a ruler
                    Vector3 away = Vector3.ProjectOnPlane(.5f * (ta + tb) - tr.ch.transform.position, Vector3.up);
                    away = away.sqrMagnitude > 1e-6f ? away.normalized : Vector3.zero;
                    extra += (Vector3.up * .7f + away * .5f) * (Mathf.Sin(Mathf.PI * u) * Mathf.Min(.07f, .16f * dist));
                    // 3 offset: the wrist turn trails the arm (parts do not arrive together)
                    uRot = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((u0 - .18f) / .82f));
                }
                else
                {
                    // 4a follow-through: after arriving the hand goes a little past and comes back
                    if (i > 0) { var pk = k[i - 1]; if (pk.prop == null && pk.toWho == null)
                        { Vector3 pd = ta - ReachTarget(pk, tr.ch, out _); float pm = pd.magnitude, tau = t - a.t;
                          if (pm > .02f && tau < .8f) extra += pd / pm * (Mathf.Min(.022f, .07f * pm) * Mathf.Exp(-tau / .15f) * Mathf.Sin(2f * Mathf.PI * 2.2f * tau)); } }
                    // 4b moving hold: a held hand is never frozen (a few millimetres, slow, different per axis)
                    float ph = a.side * 1.9f + a.t;
                    extra += new Vector3(Mathf.Sin(t * 1.31f + ph), Mathf.Sin(t * 1.73f + ph * 1.7f), Mathf.Sin(t * 1.07f + ph * .6f)) * (.0045f * Mathf.Min(a.w, b.w));
                }
            }
            st.reachW = Mathf.Lerp(a.w, b.w, u); st.reachLean = Mathf.Lerp(a.lean, b.lean, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(u0 * 1.25f)));   // the body leads the hand
            st.reachRoll = Mathf.Max(a.roll, b.roll);   // [reach supinate] (opt-in) the wider roll for the whole move in or out
            st.reachAt = Vector3.Lerp(ta, tb, u) + extra; st.reachPalm = Vector3.Slerp(a.palm, b.palm, uRot);
            var kk = u < 0.5f ? a : b;
            if (kk.grip)
            {
                st.reachGrip = true; st.reachGap = kk.gap; st.reachCurl = kk.curl;
                if (!kk.palmGiven && kk.toWho != null) { ReachTarget(kk, tr.ch, out var inw); st.reachPalmW = inw; }   // palm faces the part (wraps the arm)
            }
            st.reachFing = Vector3.Slerp(a.fing, b.fing, uRot); st.reachPole = Vector3.Slerp(a.pole, b.pole, u);
            st.reachSide = u < 0.5f ? a.side : b.side;
            st.reachLocal = u < 0.5f ? a.local : b.local;   // [reach local] opt-in; keep one track's keys all local or all world
            if (a.prop != null || b.prop != null) { st.reachLocal = false; st.reachLate = true; }   // [reach prop] live world point, solved last
            if (a.late || b.late) st.reachLate = true;   // [reach late] opt-in "late": true = solved after the pose layers (hands stay on a desk while the body leans)
        }

        class Track
        {
            public CastDef def;
            public PolyCharacter ch;
            public readonly List<Vector3> jolts = new List<Vector3>();   // [jolt] (time, amount, kind: 0 shock, 1 look, 2 point)
            public readonly List<Span> spans = new List<Span>();
            public readonly List<ActSpan> acts = new List<ActSpan>();
            public readonly List<HeadSpan> heads = new List<HeadSpan>();
            public readonly List<Key<string>> moods = new List<Key<string>>();
            public readonly List<(Line l, float u, string mood)> moodTags = new List<(Line, float, string)>();   // [mood tags]
            public readonly List<Key<object>> looks = new List<Key<object>>();
            public readonly List<Key<object>> eyeLooks = new List<Key<object>>();   // [eye gaze] {"do":"look","eyes":true}: the irises only
            public readonly List<Key<string[]>> hands = new List<Key<string[]>>();
            public readonly List<Key<bool>> vis = new List<Key<bool>>();
            public readonly List<Line> lines = new List<Line>();
            public readonly List<PoseSpan> poses = new List<PoseSpan>(); // [pose edit]
            public readonly List<ReachKey> reach = new List<ReachKey>(); // [reach]
            public readonly List<ReachKey> reach2 = new List<ReachKey>(); // [two hand reach] left-hand keys when the script says "two_hand_reach": true
            public readonly List<BodyKey> body = new List<BodyKey>();    // [perform] acting keys ({"do":"body"}, performer characters only)
            public readonly List<Vector4> accents = new List<Vector4>(); // [perform] accents (t, head dip deg, tilt deg, hand beat 0..1): speech beats + listener nods
            public readonly List<(float t, float v, float fade)> blush = new List<(float, float, float)>(); // [blush overlay]
            public readonly List<Vector4> mouthKeys = new List<Vector4>();   // [mouth] (t, open 0..1, ease s, shape: 0 o, 1 ah, 2 e, 3 mm)
            public readonly List<Vector4> chews = new List<Vector4>();       // [chew] (t0, t1, chews a second, amount)
            public float antic;   // [feel] anticipation strength (0 = off; Roblox default 1; script / cast "feel")
            public readonly CharState state = new CharState();
            public Clearance.Offsets clr;   // [anticlip] smoothed push away from furniture / props / others (null = none)
        }

        /// <summary>[anticlip] the separation solver (World/Clearance.cs) and the moves it had to make (> warn), for the pose check.</summary>
        public readonly Clearance Clear = new Clearance();
        public readonly List<Clearance.Move> ClipMoves = new List<Clearance.Move>();
        /// <summary>[lint] stretches where a missing clip plays a nod instead (pose_check / review report them).</summary>
        public readonly List<(float t, float t1, string who, string name)> ClipFallbacks = new List<(float t, float t1, string who, string name)>();

        // ---------------- public ----------------
        public ScriptModel M { get; private set; }
        public PolyWorld World { get; private set; }
        /// <summary>[scenes] [props] scenes, props, tide, transitions of this script (World/SceneStage.cs).</summary>
        public SceneStage Stage { get; private set; }
        public CameraRig Rig { get; private set; }
        public OverlayUI Overlay;
        public Volume Volume;
        public string LookOverride;            // UI override of the script's filter (null = script)
        public LookParams LookCustom;          // UI Advanced slider values = the 100 % design (null = the look's design + the script's values)
        public float? LookStrengthOverride;    // UI master "Effect strength" (null = the script's strength)
        public LookParams CurrentLook { get; private set; }      // values actually shown (scaled by the strength)
        public LookParams CurrentDesign { get; private set; }    // the 100 % design of the look shown (Advanced sliders)
        public string CurrentLookName { get; private set; }
        public float CurrentStrength { get; private set; } = 1;
        class FilterKey { public float t, dur, strength; public string style; }
        // [fx] {"do":"fx","dof":.5,"bloom":.6,"dur":.6}: extra look values (absolute targets) laid ON TOP of the running look,
        // blended in over "dur"; {"do":"fx","off":true,"dur":.6} blends them back out. Used for soft focus during talk.
        class FxKey { public float t, dur; public Dictionary<string, float> vals; }
        readonly List<FxKey> fxKeys = new List<FxKey>();
        string appliedSig;
        public readonly List<string> Warnings = new List<string>();

        readonly List<Track> tracks = new List<Track>();
        readonly Dictionary<string, Track> byId = new Dictionary<string, Track>();
        List<CaptionWord> words = new List<CaptionWord>();
        // [captions] caption plan (treatments, placement) + per-frame glyph buffers
        public readonly CaptionDirector CaptionPlan = new CaptionDirector();
        readonly List<CapGlyph> capGlyphs = new List<CapGlyph>();
        readonly List<CapBar> capBars = new List<CapBar>();
        readonly List<FilterKey> filterKeys = new List<FilterKey>();
        readonly List<Ev> titles = new List<Ev>(), labels = new List<Ev>(), fades = new List<Ev>(), credits = new List<Ev>();
        string appliedLook; float appliedStrength = -1;

        public float Duration => M != null ? M.duration : 0;

        public void Setup(ScriptModel m, PolyWorld world, Dictionary<string, PolyCharacter> chars, Camera cam)
        {
            M = m; World = world; mainCam = cam; // [char lights]
            Warnings.Clear();
            Stage?.Destroy(); // [scenes]
            SceneStage.Prepare(m, world);
            Stage = new SceneStage(this, m, world, cam);
            tracks.Clear(); byId.Clear();
            // [physics gain] defaults chest 0.7 / hair 0.8 (user rule 2026-11-09); "physics_scale": {"chest", "hair"} overrides
            SpringBones.ChestGain = SpringBones.DefaultChestGain; SpringBones.HairGain = SpringBones.DefaultHairGain;
            var psc = m.raw?.O("physics_scale");
            if (psc != null) { SpringBones.ChestGain = Mathf.Max(0f, psc.F("chest", SpringBones.DefaultChestGain)); SpringBones.HairGain = Mathf.Max(0f, psc.F("hair", SpringBones.DefaultHairGain)); }
            animeAny = false; animeSceneLight = false;   // [anime look] DirectorAnime.cs
            foreach (var c in m.cast)
            {
                if (!chars.TryGetValue(c.id, out var ch) || ch == null) { Warnings.Add("No model for cast '" + c.id + "'"); continue; }
                var tr = new Track { def = c, ch = ch };
                ch.GroundClamp = m.raw != null && m.raw.B("ground_clamp", false);   // [ground clamp] opt-in, default off
                if (c.raw != null && c.raw.Get("ground_clamp") is bool gcb) ch.GroundClamp = gcb; // per cast member override
                tracks.Add(tr); byId[c.id] = tr;
                try { ApplyFeel(tr); } catch (Exception ex) { Warnings.Add("[feel] " + ex.Message); }
                try { ApplyAnime(tr); } catch (Exception ex) { Warnings.Add("[anime] " + ex.Message); }   // [anime look] opt-in, resets when absent
            }
            HitLog.Clear();
            try { ExpandHits(m, chars); } catch (Exception ex) { Warnings.Add("[hit] failed: " + ex.Message); }   // [hit] DirectorHits.cs
            Rebuild();
            Rig = new CameraRig(this, cam);
            Rig.Build(m);
            try { if (MeasureHits()) { Rebuild(); Rig.Build(m); } } catch (Exception ex) { Warnings.Add("[hit] measure failed: " + ex.Message); }
            hitFxBuilt = false;
            LintScript();   // [lint] warnings for inputs that would be dropped silently (DirectorLint.cs)
            appliedLook = null; appliedStrength = -1; appliedSig = null;
            foreach (var tr in tracks) tr.ch.ResetPhysics();
        }

        /// <summary>Call after voices change (timing moved).</summary>
        /// <summary>[act seal 2026-11-09] OPT-IN ("seal_poses": true at the top of a script; old scripts render unchanged).
        /// Stops standing-pose fragments: (1) a clip that ends at / up to .45 s before a scene change holds full weight up to
        /// the change (no 0.25 s fade back to standing inside the visible dip); (2) a clip starting at a scene change or at
        /// t=0 is in pose on the first frame (no 0.2 s blend up from standing); (3) a clip handed straight to the next one
        /// (next starts within .4 s of its end) stays at full weight until the next one is fully in; (4) a "hold" pose with no
        /// "until"/"dur" (dead, fallen, kneeling) lasts until that character's next clip or the next scene change, not
        /// clip + 1.5 s. Anything with "fade_in" / "fade_out" written in the script is left as written.</summary>
        void SealActs()
        {
            if (M?.raw == null || !M.raw.B("seal_poses", false)) return;
            var cuts = new List<float> { 0f };
            foreach (var e in M.events) if (e.kind == "scene") cuts.Add(e.T);
            cuts.Sort();
            float NextCut(float t) { foreach (var c in cuts) if (c > t + 1e-3f) return c; return Duration; }
            foreach (var tr in tracks)
            {
                var A = tr.acts; A.Sort((x, y) => x.t0.CompareTo(y.t0));
                for (int i = 0; i < A.Count; i++)
                {
                    var a = A[i];
                    ActSpan nx = i + 1 < A.Count ? A[i + 1] : null;
                    if (a.holdAuto)
                    {
                        float end = NextCut(a.t0);
                        if (nx != null && nx.t0 < end) end = nx.t0 + (nx.fadeInSet ? nx.fadeIn : 0f);
                        a.t1 = Mathf.Max(a.t1, end);
                        if (!a.fadeOutSet) a.fadeOut = 0f;
                    }
                    foreach (var c in cuts)
                    {
                        if (c <= 0f) { if (!a.fadeInSet && a.t0 < .35f) a.fadeIn = 0f; continue; }
                        if (!a.fadeInSet && Mathf.Abs(a.t0 - c) < .35f) a.fadeIn = 0f;
                        if (!a.fadeOutSet && a.t1 > c - .45f && a.t1 <= c + .3f) { a.fadeOut = 0f; a.t1 = Mathf.Max(a.t1, c); }
                    }
                    if (nx != null && !a.fadeOutSet && nx.t0 >= a.t1 - .4f && nx.t0 <= a.t1 + .05f)
                    { a.fadeOut = 0f; a.t1 = Mathf.Max(a.t1, nx.t0 + nx.fadeIn); }
                }
            }
        }

        public void Rebuild()
        {
            M.ResolveTiming();
            if (Stage != null) { Stage.Build(); Warnings.RemoveAll(w => w.StartsWith("[stage] ")); foreach (var w in Stage.Warnings) Warnings.Add("[stage] " + w); } // [scenes]
            words = M.AllWords();
            // Cross-cast targets (walk/turn "to": another cast id) read the OTHER track's spans, which may not be built yet
            // (cast order) or be stale (previous timing). Pass 1 builds every track's own spans; tracks that referenced
            // another cast member are rebuilt against the fresh spans (2 extra passes cover A -> B -> C chains).
            // [anticlip] obstacles of every scene (walk targets are moved off them while the tracks build)
            Clear.Options(M.raw); Clear.BuildWorld(Stage, World); ClipMoves.Clear(); ClipFallbacks.Clear(); Warnings.RemoveAll(w => w.StartsWith("[anticlip]"));
            foreach (var tr in tracks) tr.clr = null;
            BuildWorldMoves(); // [glb world]
            int warnStart = Warnings.Count;
            var crossRef = new HashSet<Track>();
            foreach (var tr in tracks) { crossRefHit = false; BuildTrack(tr); if (crossRefHit) crossRef.Add(tr); }
            for (int pass = 0; pass < 2 && crossRef.Count > 0; pass++)
                foreach (var tr in tracks) if (crossRef.Contains(tr)) BuildTrack(tr);
            crossRefHit = false;
            try { SealActs(); } catch (Exception ex) { Warnings.Add("[act seal] failed: " + ex.Message); }
            try { AutoLife(); } catch (Exception ex) { Warnings.Add("[alive] failed: " + ex.Message); }   // [alive] opt-in idle life (DirectorLint.cs)
            if (crossRef.Count > 0) // rebuilt tracks re-add their warnings: keep one of each
            {
                var seen = new HashSet<string>(); int w = warnStart;
                for (int k = warnStart; k < Warnings.Count; k++) if (seen.Add(Warnings[k])) Warnings[w++] = Warnings[k];
                Warnings.RemoveRange(w, Warnings.Count - w);
            }
            try { foreach (var pe in pendingProps) { Stage?.Focus(pe.T); var pg = GlbWorld.Of(World); if (pg != null) PropEvent(pg, pe, true); } Stage?.Focus(0); }
            catch (Exception ex) { Warnings.Add("[props] failed: " + ex.Message); }
            pendingProps.Clear();
            try { AutoDoors(); } catch (Exception ex) { Warnings.Add("[doors] auto failed: " + ex.Message); }
            try { AutoSteps(); } catch (Exception ex) { Warnings.Add("[sfx] footsteps failed: " + ex.Message); }
            if (!AutoSfxOn) AutoSfx.Clear();
            try { BuildClearance(); } catch (Exception ex) { Warnings.Add("[anticlip] failed: " + ex.Message); foreach (var tr in tracks) tr.clr = null; }
            Bubbles.Build(M, this);   // [bubbles] floating dialogue (default for block characters)
            CaptionPlan.Build(Bubbles.On && Bubbles.ReplacesCaptions ? null : M, this); // [captions]
            filterKeys.Clear(); fxKeys.Clear(); titles.Clear(); labels.Clear(); fades.Clear(); credits.Clear(); panels.Clear();
            foreach (var e in M.events)
            {
                switch (e.kind)
                {
                    case "filter": case "look":
                        if (e.who == null)
                        {
                            // {"do":"filter","style","strength","dur"}: a missing style keeps the previous one, a missing
                            // strength keeps the previous strength (scene filters: the scene's own or the script's)
                            var prevK = filterKeys.Count > 0 ? filterKeys[filterKeys.Count - 1] : null;
                            string st = e.S("style", e.S("name", null));
                            filterKeys.Add(new FilterKey
                            {
                                t = e.T, dur = Mathf.Max(0, e.F("dur", 0)),
                                style = string.IsNullOrEmpty(st) ? (prevK != null ? prevK.style : M.filter) : st,
                                strength = e.d.Has("strength") ? Mathf.Clamp(e.F("strength", 1), 0, 1.5f) : (prevK != null ? prevK.strength : M.filterStrength),
                            });
                        }
                        break;
                    case "fx":
                        if (e.who == null)
                        {
                            var fxk = new FxKey { t = e.T, dur = Mathf.Max(0, e.F("dur", 0.6f)) };
                            if (!(e.d.Has("off") && e.F("off", 1) != 0))
                            {
                                fxk.vals = new Dictionary<string, float>();
                                foreach (var sl in LookParams.Sliders) if (e.d.Has(sl.key)) fxk.vals[sl.key] = e.F(sl.key, 0);
                            }
                            fxKeys.Add(fxk);
                        }
                        break;
                    case "title": titles.Add(e); break;
                    case "label": labels.Add(e); break;
                    case "credit": credits.Add(e); break;   // [credit] corner text (+ logo), slow fade in / out
                    case "fade": fades.Add(e); break;
                    case "panel": case "cutin": case "cut_in": CollectPanel(e); break;   // [cut-in] DirectorPanels.cs
                }
            }
            Rig?.Build(M);
        }

        /// <summary>Design (100 %) of a look as the script means it: its own values merged when it is the script's base look.</summary>
        LookParams DesignOf(string style)
        {
            if (LookCustom != null) return LookCustom;
            var d = Looks.Defaults(style);
            // [performer look] a cast with a performer doll (the anime HQ shader) gets flat anime colours on the plain looks
            // (clean / cinematic): the Neutral tone curve showed their skin and clothes ~17 % greyer (judge: "washed out, grey").
            // A script that writes "flat_tone" itself keeps its own value; every other cast and look is unchanged.
            string ns = Looks.Normalize(style);
            if (AnyPerformCast && (ns == "clean" || ns == "cinematic") && !(M.filterParams != null && M.filterParams.ContainsKey("flat_tone"))) d.Set("flat_tone", 1f);
            if (ns == Looks.Normalize(M.filter)) d.Merge(M.filterParams);
            return d;
        }

        /// <summary>The look at time t: script base look, timeline/scene filter keys (cross-fade over "dur"), UI overrides,
        /// all scaled by the master strength. Applied only when a value changed.</summary>
        void ApplyLookAt(float t)
        {
            string name; float s; LookParams eff, design;
            if (!string.IsNullOrEmpty(LookOverride))
            {
                name = Looks.Normalize(LookOverride); s = LookStrengthOverride ?? 1f;
                design = DesignOf(name); eff = LookParams.Scale(design, s);
            }
            else
            {
                string pStyle = M.filter; float pS = M.filterStrength;
                int k = -1; for (int i = 0; i < filterKeys.Count; i++) if (filterKeys[i].t <= t) k = i;
                if (k > 0) { pStyle = filterKeys[k - 1].style; pS = filterKeys[k - 1].strength; }
                if (k < 0)
                {
                    name = Looks.Normalize(pStyle); s = LookStrengthOverride ?? pS;
                    design = DesignOf(name); eff = LookParams.Scale(design, s);
                }
                else
                {
                    var fk = filterKeys[k];
                    name = Looks.Normalize(fk.style); s = LookStrengthOverride ?? fk.strength;
                    design = DesignOf(name); eff = LookParams.Scale(design, s);
                    float u = fk.dur > 0.001f ? Mathf.Clamp01((t - fk.t) / fk.dur) : 1f;
                    if (u < 1f)
                    {
                        u = u * u * (3f - 2f * u);
                        var prev = LookParams.Scale(DesignOf(Looks.Normalize(pStyle)), LookStrengthOverride ?? pS);
                        eff = LookParams.Blend(prev, eff, u);
                        s = Mathf.Lerp(LookStrengthOverride ?? pS, s, u);
                    }
                }
            }
            CurrentLookName = name; CurrentStrength = s; CurrentDesign = design;
            ApplyFx(eff, t);
            if (CurrentLook == null || !eff.SameAs(CurrentLook) || appliedSig == null)
            {
                Looks.Apply(eff, Volume);
                appliedSig = "x"; appliedLook = name;
                CurrentLook = eff;
            }
        }

        /// <summary>[fx] lays the running "fx" values (soft focus, glow ...) over the look at time t.</summary>
        void ApplyFx(LookParams eff, float t)
        {
            if (eff == null || fxKeys.Count == 0) return;
            int k = -1; for (int i = 0; i < fxKeys.Count; i++) if (fxKeys[i].t <= t) k = i;
            if (k < 0) return;
            var fk = fxKeys[k];
            float u = fk.dur > 0.001f ? Mathf.Clamp01((t - fk.t) / fk.dur) : 1f; u = u * u * (3f - 2f * u);
            if (fk.vals != null)
            {
                foreach (var kv in fk.vals) eff.Set(kv.Key, Mathf.Lerp(eff.Get(kv.Key), kv.Value, u));
            }
            else if (k > 0 && fxKeys[k - 1].vals != null && u < 1f)
            {
                foreach (var kv in fxKeys[k - 1].vals) eff.Set(kv.Key, Mathf.Lerp(eff.Get(kv.Key), kv.Value, 1f - u));
            }
        }

        public IEnumerable<string> CastIds { get { foreach (var t in tracks) yield return t.def.id; } }

        // ---------------- building ----------------
        static readonly Dictionary<string, string> ActionClips = new Dictionary<string, string>
        {
            {"wave","mx_wave"},{"hello","mx_wave"},{"point","mx_point_aj"},{"point_forward","mx_point_forward"},{"angry_point","mx_angry_point"},{"point_vegas","mx_point_vegas"},
            {"kick","mx_fight_kick_side"},{"kick_side","mx_fight_kick_side"},{"kick_round","mx_fight_kick_roundhouse"},{"shove","ual_push"},{"punch","mx_hook"},{"hook","mx_hook"},{"jab","mx_jab"},{"combo","mx_punch_combo"},{"dance","ual_dance"},
            {"talk","ual_idle_talking"},{"present","ual_idle_talking"},{"explain","ual_idle_talking"},
            {"think","ual_idle_foldarms"},{"fold_arms","ual_idle_foldarms"},{"cross_arms","ual_idle_foldarms"},{"hands_on_hips","ual_idle_foldarms"},
            {"phone","ual_idle_talkingphone"},{"call","ual_idle_talkingphone"},{"text","mx_text_stand"},{"texting","mx_text_stand"},
            {"yes","ual_yes"},{"agree","ual_yes"},{"no","ual_idle_no"},{"disagree","ual_idle_no"},
            {"pickup","ual_pickup_table"},{"pick_up","ual_pickup_table"},{"interact","ual_interact"},{"press","ual_interact"},
            {"drink","ual_consume"},{"eat","ual_consume"},{"jump","ual_jump"},{"hit","ual_hit_chest"},{"hurt","ual_hit_head"},
            {"die","ual_death01"},{"crouch","ual_crouch_idle"},{"kneel","ual_fixing_kneeling"},{"fix","ual_fixing_kneeling"},
            {"magic","ual_spell_simple_shoot"},{"cast","ual_spell_simple_idle"},{"push","ual_push"},{"throw","ual_overhandthrow"},
            {"sword","ual_sword_attack"},{"roll","ual_roll"},{"open_chest","ual_chest_open"},{"climb","ual_climbup_1m"},
            {"lie","ual_laytoidle"},{"sleep","ual_laytoidle"},{"cheer","ual_jump"},{"zombie","ual_zombie_idle"},
        };

        // [glb world] {"do":"vault_door","open":true|false} and {"do":"node","name":"vault_wheel","offset":[x,y,z],"rot":[x,y,z],"dur":s}
        /// <summary>[auto sfx 2026-11-08] sounds the director adds by itself: footsteps on walks, door slides, light clicks,
        /// alarm loops during "alert". Script "auto_sfx": false = off. PolyAppMain mixes them (not ducked).</summary>
        public readonly List<(string name, float t, float vol)> AutoSfx = new List<(string, float, float)>();
        bool AutoSfxOn => !(M.raw != null && M.raw.TryGetValue("auto_sfx", out var o) && o is bool b && !b);

        void BuildWorldMoves()
        {
            AutoSfx.Clear();
            var alerts = new List<float>(); var lightTimes = new List<float>();
            int n = Stage != null ? Stage.SceneCount : 1;
            for (int k = 0; k < n; k++) (Stage != null ? Stage.WorldOf(k) as GlbWorld : World as GlbWorld)?.ClearMoves(null);
            propOff.Clear(); pendingProps.Clear(); propMoves.Clear(); charProp.Clear(); // [props]
            foreach (var e in M.events)
            {
                if (e.kind != "vault_door" && e.kind != "blast_door" && e.kind != "node" && e.kind != "door" && e.kind != "lights" && e.kind != "prop" && e.kind != "kick" && e.kind != "move_prop" && e.kind != "monitors" && e.kind != "screens" && e.kind != "grow" && e.kind != "plants_grow") continue;
                Stage?.Focus(e.T);
                var g = GlbWorld.Of(World);
                if (g == null) { Warnings.Add($"{e.T:0.0}s {e.kind}: this world has no moving parts"); continue; }
                if (e.kind == "grow" || e.kind == "plants_grow") // [grow 2026-11-08] plants sprout from the soil
                {
                    int gn = g.Grow(e.T, e.S("match", "plant"), e.F("dur", 4f), e.F("stagger", 2f), e.F("from", 0.03f), e.F("to", 1f));
                    if (gn > 0 && JsonExt.Vec(e.d.Get("color_from")) is Vector3 cf) g.GrowColor(new Color(cf.x, cf.y, cf.z));
                    else if (gn > 0 && e.d.B("color", true)) g.GrowColor(e.S("match", "plant").ToLowerInvariant().StartsWith("fruit") ? new Color(.35f, .75f, .18f) : new Color(.62f, .46f, .3f));
                    if (gn == 0) Warnings.Add($"{e.T:0.0}s grow: no object named like \"{e.S("match", "plant")}\"");
                    continue;
                }
                if (e.kind == "prop" || e.kind == "kick" || e.kind == "move_prop") { PropEvent(g, e, false); continue; }
                if (e.kind == "monitors" || e.kind == "screens") // [monitors] live CCTV feed on the SCREEN_* quads
                {
                    bool on = e.d.B("on", true); Vector3 fp = Vector3.zero, fl = Vector3.forward;
                    if (on)
                    {
                        if (e.S("from", null) is string fn && World.TryGetLandmark(fn, out var lp, out var ly))
                        { fp = lp + Vector3.up * e.F("height", 0f); fl = fp + Quaternion.Euler(0, ly, 0) * Vector3.forward * 3f + Vector3.down * 1.4f; }
                        else if (JsonExt.Vec(e.d.Get("pos")) is Vector3 pp) fp = pp;
                        else { Warnings.Add($"{e.T:0.0}s monitors: give \"from\" (a cctv_* place) or \"pos\""); continue; }
                        if (JsonExt.Vec(e.d.Get("look")) is Vector3 lk) fl = lk;
                        else if (e.S("look", null) is string ln && World.TryGetLandmark(ln, out var lkp, out _)) fl = lkp + Vector3.up * 1f;
                    }
                    g.Monitors(e.T, on, fp, fl, e.S("screens", ""), e.F("fov", 62f));
                    if (on && e.d.B("sound", true)) AutoSfx.Add(("static", e.T, .35f));
                    continue;
                }
                if (e.kind == "lights") // [lights]
                {
                    string st = (e.S("state", "on") ?? "on").ToLowerInvariant();
                    g.Lights(e.T, st, e.F("dur", .6f)); lightTimes.Add(e.T);
                    // [ears 2026-11-08] "sound": false = a silent light change (e.g. montage cuts that only recolour the room)
                    bool lsnd = e.d.B("sound", true);
                    if (st == "alert" || st == "red" || st == "alarm" || st == "emergency") { alerts.Add(e.T); if (lsnd) AutoSfx.Add(("light_on", e.T, .5f)); }
                    else if (lsnd) AutoSfx.Add((st == "off" || st == "dark" || st == "blackout" ? "light_off" : "light_on", e.T, .7f));
                    continue;
                }
                if (e.kind == "door")
                {
                    // [doors] {"do":"door","name":"L2_xm2" | "at":[x,y,z],"open":true|false,"dur":1.2}
                    string dk = g.DoorKey(e.S("name", null));
                    if (dk == null && JsonExt.Vec(e.d.Get("at")) is Vector3 dp) dk = g.NearestDoor(dp);
                    if (dk == null || !g.Door(e.T, dk, e.d.B("open", true), e.F("dur", 1.2f), "script"))
                        Warnings.Add($"{e.T:0.0}s door: no door '{e.S("name", "")}' (doors: {string.Join(", ", g.DoorNames)})");
                    else AutoSfx.Add(("door_slide", e.T, .6f));
                    continue;
                }
                if (e.kind == "vault_door") { g.VaultDoor(e.T, e.d.B("open", true), "script"); continue; }
                if (e.kind == "blast_door") { g.BlastDoor(e.T, e.d.B("open", true), "script"); continue; }
                string name = e.S("name", "");
                if (!g.HasNode(name)) { Warnings.Add($"{e.T:0.0}s node: no part called '{name}'"); continue; }
                var off = e.d.Get("offset") is List<object> ol && ol.Count >= 3 ? JsonExt.Vec(ol) ?? Vector3.zero : Vector3.zero;
                var rot = e.d.Get("rot") is List<object> rl && rl.Count >= 3 ? JsonExt.Vec(rl) ?? Vector3.zero : Vector3.zero;
                g.AddMove(name, e.T, e.F("dur", 1f), new Vector3(-off.x, off.y, off.z), rot, "script");
            }
            // [auto sfx] alarm loops from each "alert" until the next lights change (max 20 s)
            foreach (var a in alerts)
            {
                float end = a + 20f; foreach (var lt in lightTimes) if (lt > a + .01f && lt < end) end = lt;
                for (float s = a + .3f; s < end - .3f; s += 1.2f) AutoSfx.Add(("alarm", s, .45f));
            }
            Stage?.Focus(0);
        }

        /// <summary>[doors auto 2026-11-08] Every walk (and stair walk) that passes through a doorway opens that door ~1 s before
        /// and closes it ~1.2 s after (passes closer than 4 s apart share one opening). Doors the script moves itself are left
        /// alone. Script "auto_doors": false turns it off.</summary>
        void AutoDoors()
        {
            if (M.raw != null && M.raw.TryGetValue("auto_doors", out var ad) && ad is bool on && !on) return;
            if (Stage != null && Stage.SceneCount > 1) return;
            var g = GlbWorld.Of(World); if (g == null) return;
            var hits = new Dictionary<string, List<float>>();
            foreach (var tr in tracks)
                foreach (var s in tr.spans)
                {
                    if (s.kind != SpanKind.Walk || s.t1 >= float.MaxValue / 2 || s.t1 <= s.t0) continue;
                    var pts = s.path != null && s.path.Length >= 2 ? s.path : new[] { s.p0, s.p1 };
                    float len = 0; for (int i = 1; i < pts.Length; i++) len += Vector3.Distance(pts[i - 1], pts[i]);
                    if (len < .05f) continue;
                    float run = 0;
                    for (int i = 1; i < pts.Length; i++)
                    {
                        float seg = Vector3.Distance(pts[i - 1], pts[i]);
                        for (float d = 0; d < seg; d += .2f)
                        {
                            var p = Vector3.Lerp(pts[i - 1], pts[i], seg > 0 ? d / seg : 0);
                            string k = g.DoorAt(p, .75f);
                            if (k == null) continue;
                            if (!hits.TryGetValue(k, out var l)) hits[k] = l = new List<float>();
                            l.Add(s.t0 + (s.t1 - s.t0) * (run + d) / len);
                        }
                        run += seg;
                    }
                }
            foreach (var kv in hits)
            {
                if (g.HasScriptMoves(kv.Key)) continue;
                var ts = kv.Value; ts.Sort();
                float a = ts[0], b = a;
                for (int i = 1; i <= ts.Count; i++)
                {
                    if (i < ts.Count && ts[i] - b < 4f) { b = ts[i]; continue; }
                    g.Door(Mathf.Max(0, a - 1.1f), kv.Key, true, .9f, "auto");
                    g.Door(b + 1.2f, kv.Key, false, 1f, "auto");
                    AutoSfx.Add(("door_slide", Mathf.Max(0, a - 1.15f), .55f)); AutoSfx.Add(("door_slide", b + 1.15f, .5f));
                    if (i < ts.Count) a = b = ts[i];
                }
            }
        }

        /// <summary>[props 2026-11-08] {"do":"prop"|"kick"|"move_prop","name":"waiting_seat_A18","how":"kick|push|drag|tip|slide",
        /// "by":[dx,dy,dz] | "to":[x,y,z] | "who":"dante" (pushed away from that character), "dist","dur","spin","tip","sound"}.
        /// Keyframed, no physics: costs nothing per frame. The new spot also blocks walks (old spot stays blocked too).
        /// See CLAUDE INFO/OBJECT MOVING.md.</summary>
        readonly List<Ev> pendingProps = new List<Ev>();
        readonly Dictionary<string, Vector3> propOff = new Dictionary<string, Vector3>();
        readonly List<(string key, float t, Vector3 off)> propMoves = new List<(string, float, Vector3)>();
        /// <summary>push/drag with a "who": the character's track decides when the hands reach the object and how far it goes.</summary>
        readonly Dictionary<Ev, (float t, Vector3 off, float dur, string key)> charProp = new Dictionary<Ev, (float, Vector3, float, string)>();
        void PropEvent(GlbWorld g, Ev e, bool late)
        {
            string name = e.S("name", null) ?? e.S("prop", null) ?? e.S("what", null);
            string key = g.PropKey(name);
            if (key == null) { Warnings.Add($"{e.T:0.0}s prop: nothing called '{name}' in this world"); return; }
            string how = (e.S("how", e.kind == "kick" ? "kick" : "push") ?? "push").ToLowerInvariant();
            // [props] turn (CCTV swivel), show / hide (raise from / sink under the floor, e.g. PROP_floor_arrows)
            if (how == "turn" || how == "swivel" || how == "show" || how == "hide" || how == "raise" || how == "lower")
            {
                bool turn = how == "turn" || how == "swivel", up = how == "show" || how == "raise";
                var toff = turn ? Vector3.zero : new Vector3(0, (up ? 1 : -1) * e.F("lift", .06f), 0);
                g.PropMove(key, e.T, e.F("dur", turn ? .9f : .5f), toff, new Vector3(e.F("tip", 0), e.F("spin", turn ? 35f : 0f), e.F("roll", 0)), 0, "script");
                if (e.d.B("sound", true) && turn) AutoSfx.Add(("whirr", e.T, .45f));
                return;
            }
            string pwho = e.S("who", null) ?? e.who;
            if ((how == "push" || how == "drag") && pwho != null && byId.ContainsKey(pwho))
            {
                if (!late) { pendingProps.Add(e); return; }
                if (!charProp.TryGetValue(e, out var cp)) return;
                g.PropMove(key, cp.t, cp.dur, cp.off, Vector3.zero, 0, "script");
                propOff.TryGetValue(key, out var d1); propOff[key] = d1 + cp.off;
                var rb = g.PropBounds(key); rb.center += d1 + cp.off; rb.extents = new Vector3(rb.extents.x * .85f, rb.extents.y, rb.extents.z * .85f); g.AddBlocker(rb);
                if (e.d.B("sound", true)) for (float st = cp.t; st < cp.t + cp.dur - .3f; st += 1.3f) AutoSfx.Add(("prop_scrape", st, .5f));
                return;
            }
            propOff.TryGetValue(key, out var done);
            var rest = g.PropBounds(key); var now = rest.center + done;
            Vector3 off;
            if (JsonExt.Vec(e.d.Get("by")) is Vector3 by) off = by;
            else if (JsonExt.Vec(e.d.Get("to")) is Vector3 to) off = new Vector3(to.x - now.x, 0, to.z - now.z);
            else
            {
                string who = e.S("who", null) ?? e.who;
                if (who == null || !byId.TryGetValue(who, out var tr)) { Warnings.Add($"{e.T:0.0}s prop '{name}': give \"by\", \"to\" or \"who\""); return; }
                if (!late) { pendingProps.Add(e); return; } // needs the character's position: done after the tracks are built
                var cp = PositionAt(tr, e.T); var dir = new Vector3(now.x - cp.x, 0, now.z - cp.z);
                if (dir.sqrMagnitude < 1e-4f) dir = tr.ch != null ? tr.ch.transform.forward : Vector3.forward;
                float dist = e.F("dist", how == "kick" ? 1.3f : how == "tip" ? .25f : .8f);
                off = dir.normalized * dist;
            }
            float dur = e.F("dur", how == "kick" ? .55f : how == "tip" ? .4f : how == "drag" ? 1.8f : 1.4f);
            float spin = e.F("spin", how == "kick" ? (Mathf.Abs(off.x) > Mathf.Abs(off.z) ? 28f : -28f) : 0f);
            float tip = e.F("tip", how == "tip" ? 90f : 0f);
            int ease = how == "kick" || how == "tip" ? 1 : how == "drag" ? 0 : 2;
            g.PropMove(key, e.T, dur, off, new Vector3(tip, spin, 0), ease, "script");
            propOff[key] = done + off; propMoves.Add((key, e.T, off));
            // the new spot blocks walks (computed before the walks route when the move is explicit)
            var nb = rest; nb.center += done + off; nb.extents = new Vector3(nb.extents.x * .85f, nb.extents.y, nb.extents.z * .85f);
            if (off.sqrMagnitude > .01f && e.d.B("block", true)) g.AddBlocker(nb);   // [prop block] "block": false = a piece that falls away (ship halves, crates over the side) never blocks walks
            if (e.d.B("sound", true))
            {
                if (how == "kick") { AutoSfx.Add(("prop_kick", e.T, .7f)); AutoSfx.Add(("prop_scrape", e.T + .05f, .45f)); }
                else if (how == "tip") AutoSfx.Add(("prop_fall", e.T + dur * .8f, .7f));
                else AutoSfx.Add(("prop_scrape", e.T, .5f));
                if (tip >= 60f && how != "tip") AutoSfx.Add(("prop_fall", e.T + dur * .85f, .6f));
            }
        }

        /// <summary>[auto sfx] a footstep every ~0.5 s of walking (0.3 s running), alternating, soft.</summary>
        void AutoSteps()
        {
            foreach (var tr in tracks)
                foreach (var s in tr.spans)
                {
                    if (s.kind != SpanKind.Walk || s.t1 >= float.MaxValue / 2 || s.t1 - s.t0 < .3f || s.glide) continue;
                    bool run = s.clip != null && s.clip.Contains("run");
                    float vol = run ? .4f : .26f;
                    // [auto sfx] sync to the animation: clip time = (t - t0) * rate, plants come from the clip's hip dips
                    var plants = tr.ch != null && s.clip != null ? tr.ch.FootfallTimes(s.clip) : null;
                    float dur = tr.ch != null && s.clip != null ? tr.ch.ClipDuration(s.clip) : 0f;
                    if (plants != null && plants.Count > 0 && dur > .1f && s.rate > .05f)
                    {
                        const float lead = .03f; // heel strike lands a hair before the lowest hip point
                        for (int k = 0; ; k++)
                        {
                            bool past = false;
                            foreach (var pt in plants)
                            {
                                float t = s.t0 + (k * dur + pt) / s.rate - lead;
                                if (t >= s.t1 - .05f) { past = true; break; }
                                if (t >= s.t0 + .05f) AutoSfx.Add(("footstep", t, vol));
                            }
                            if (past || k > 2000) break;
                        }
                        continue;
                    }
                    float step = (run ? .3f : .52f) / Mathf.Max(.5f, s.rate);
                    for (float t = s.t0 + .15f; t < s.t1 - .05f; t += step) AutoSfx.Add(("footstep", t, vol));
                }
        }

        /// <summary>[glb world] A walk span along a routed path (null path = straight). Returns the end time.</summary>
        static float SetPath(Span s, List<Vector3> pts)
        {
            s.path = pts.ToArray(); s.pathLen = new float[pts.Count];
            for (int i = 1; i < pts.Count; i++) s.pathLen[i] = s.pathLen[i - 1] + Vector3.Distance(pts[i - 1], pts[i]);
            return s.pathLen[pts.Count - 1];
        }
        static Vector3 PathAt(Span s, float d)
        {
            var L = s.pathLen; int n = L.Length;
            if (d <= 0) return s.path[0];
            if (d >= L[n - 1]) return s.path[n - 1];
            int i = 1; while (i < n - 1 && L[i] < d) i++;
            float u = Mathf.InverseLerp(L[i - 1], L[i], d);
            return Vector3.Lerp(s.path[i - 1], s.path[i], u);
        }

        void BuildTrack(Track tr)
        {
            handItemsBuilt = false;   // [hand items] rebuilt from the (re)compiled events
            shadowsBuilt = false;     // [ashen] shadow demon
            slashBuilt = false;       // [ashen] anime slash effect
            hitFxBuilt = false;       // [hitfx] anime impact (ring, rays, embers, speed lines)
            burnBuilt = false;        // [ashen] arm burn effect
            fireballBuilt = false;    // [fireball] fireball effect
            videosBuilt = false;      // [video]
            tr.spans.Clear(); tr.acts.Clear(); tr.heads.Clear(); tr.body.Clear(); tr.reach.Clear(); tr.reach2.Clear(); tr.blush.Clear(); tr.moods.Clear(); tr.moodTags.Clear(); tr.looks.Clear(); tr.hands.Clear(); tr.vis.Clear(); tr.lines.Clear(); tr.poses.Clear(); talkStyle.Clear();
            var c = tr.def; var ch = tr.ch;
            Stage?.Focus(0); // [scenes] landmarks / walk area of the scene being compiled
            GlbWorld.Of(World)?.ClearMoves(c.id); // [glb world]
            // [glb world] cast "at": "control" = a place by name (keeps its height: the floor she starts on)
            if (c.raw != null && c.raw.Get("at") is string atName && World != null && World.TryGetLandmark(atName, out var atP, out _)) c.at = atP;
            Vector3 pos = ClampWalk(c.at); float yaw = c.facing;
            bool sitting = false; Vector3 standSpot = pos;
            var cur = new Span { kind = SpanKind.Stand, t0 = 0, p0 = pos, yaw0 = yaw, yaw1 = yaw, turnDur = 0, initial = true };
            tr.spans.Add(cur);
            tr.moods.Add(new Key<string>(0, c.mood ?? "neutral"));
            tr.vis.Add(new Key<bool>(0, !c.hidden));
            foreach (var l in M.lines) if (l.who == c.id) tr.lines.Add(l);
            // [mood tags] (profile "moodFromTags"): each line's emotion tags set the face for that part of the line, then the
            // previous mood comes back; a mood event inside the line after a tag wins (EvalTrack).
            if (ch.MoodTags != null && ch.MoodTags.Count > 0)
            {
                var rx = new System.Text.RegularExpressions.Regex(@"\[([^\]]+)\]");
                foreach (var l in tr.lines)
                {
                    string txt = l.text ?? ""; var ms = rx.Matches(txt); if (ms.Count == 0) continue;
                    int len = Mathf.Max(1, txt.Length);
                    for (int mi = 0; mi < ms.Count; mi++)
                    {
                        string tag = ms[mi].Groups[1].Value.Trim().ToLowerInvariant();
                        if (!ch.MoodTags.TryGetValue(tag, out var mood)) { if (!ch.MoodTags.TryGetValue("*", out mood)) continue; }
                        tr.moodTags.Add((l, ms[mi].Index / (float)len, mood));   // times resolved at evaluation (voice timing)
                    }
                }
            }

            string walkWant = string.IsNullOrEmpty(c.gait) ? ch.RoleClip("walk") : c.gait;
            string walkClip = ch.Male ? Pick(ch, walkWant, "ual_walk", "mx_walk_female") : Pick(ch, walkWant, "mx_walk_female", "ual_walk");   // [role clips] [male walk]
            string runClip = Pick(ch, string.IsNullOrEmpty(c.runGait) ? ch.RoleClip("run") : c.runGait, "mx_run", "ual_jog_fwd");
            string sitClip = Pick(ch, ch.SitClip ?? "", "ual_sitting_idle", "sit");   // [sit clip] profile "sitClip" = this character's own seated idle

            float busyUntil = 0; // end of the current walk, so later events wait for it
            float lastPlaceT = -99f; // [no pop-in blend] a "place" (hidden travel = a cut) at about the same time
            int moveSeq = 0;

            // [glb world] walk from pos to `to` (routed, or straight with direct = true), then stand; returns the arrival time
            float WalkTo(Vector3 to, float t0, bool direct, float speedK = 1f)
            {
                var g = GlbWorld.Of(World);
                var pts = g != null && !direct ? g.Route(pos, to) : null;
                var s = new Span { kind = SpanKind.Walk, t0 = t0, p0 = pos, p1 = to, clip = walkClip, rate = 1, fade = 0.25f, yaw0 = yaw };
                float len = Vector3.Distance(Flat(pos), Flat(to));
                if (pts != null && pts.Count >= 2) { len = SetPath(s, pts); to = pts[pts.Count - 1]; s.p1 = to; }
                if (len < .05f) return t0;
                float natural = ch.ClipSpeed(walkClip); if (natural <= 0.05f) natural = 1.25f;
                float dur = len / (natural * speedK); s.t1 = t0 + dur; s.rate = speedK;
                var lastFrom = s.path != null ? s.path[s.path.Length - 2] : pos;
                float dirYaw = Mathf.Atan2(to.x - lastFrom.x, to.z - lastFrom.z) * Mathf.Rad2Deg;
                var firstTo = s.path != null ? s.path[1] : to;
                s.yaw1 = Mathf.Atan2(firstTo.x - pos.x, firstTo.z - pos.z) * Mathf.Rad2Deg;
                // [perform] a performer TURNS first (a stepped turn at ~200 deg/s) and then walks: the walk's own start spun her
                // 120 deg in .3 s and whipped her hair (judge)
                float startTurn = Mathf.Abs(Mathf.DeltaAngle(yaw, s.yaw1));
                if (ch.Perform && startTurn > 50f)
                {
                    float td = Mathf.Clamp(.45f + (startTurn - 45f) / 60f * .25f, .45f, 1.1f);
                    cur = AddStand(tr, t0, pos, yaw, s.yaw1, td); yaw = s.yaw1;
                    t0 += td * .8f; s.t0 = t0; s.yaw0 = yaw; s.t1 = t0 + dur;
                }
                tr.spans.Add(s);
                cur = AddStand(tr, t0 + dur, to, dirYaw, dirYaw, 0f);
                pos = to; yaw = dirYaw; moveSeq++;
                return t0 + dur;
            }

            // [pose edit] position edits with an end ("line", "moment", a time) slide back afterwards, unless she moved meanwhile
            var returns = new List<(float t, Vector3 p, float yaw, int seq, float b)>();
            void FlushReturns(float upTo)
            {
                for (int k = 0; k < returns.Count;)
                {
                    var r = returns[k];
                    if (r.t > upTo) { k++; continue; }
                    returns.RemoveAt(k);
                    if (r.seq != moveSeq || sitting) continue;
                    float s0 = Mathf.Max(r.t - r.b, busyUntil);
                    cur = new Span { kind = SpanKind.Stand, t0 = s0, p0 = r.p, from = pos, slide = r.b, yaw0 = yaw, yaw1 = r.yaw, turnDur = r.b, fade = 0, byPose = true };
                    tr.spans.Add(cur);
                    pos = r.p; yaw = r.yaw; moveSeq++;
                }
            }

            foreach (var e in M.events)
            {
                Stage?.Focus(e.T); // [scenes]
                if (e.kind == "scene") // [scenes] entering a scene she is in: she stands at her spot there (no walk across worlds)
                {
                    if (Stage != null && Stage.SpawnFor(c, e, out var sp, out var sy))
                    {
                        FlushReturns(e.T); returns.Clear();
                        // [scenes] a walk still running at the scene change ends there: its queued arrival stand (and any queued
                        // walk after it) must not take over later in the new scene (he popped to the old target mid-scene)
                        tr.spans.RemoveAll(oldSpan => oldSpan.t0 > e.T + 1e-4f);
                        cur = AddStand(tr, e.T, sp, sy, sy, 0f); cur.fade = 0f;
                        pos = sp; yaw = sy; standSpot = sp; sitting = false; busyUntil = e.T; moveSeq++;
                    }
                    continue;
                }
                if (Stage != null && Stage.IsPropEvent(e)) continue; // [props] show / hide of a prop, not of her
                bool mine = e.who == c.id || (e.who == null && tracks.Count == 1 && IsCharEvent(e.kind));
                if (!mine) continue;
                float T = e.T;
                FlushReturns(T);
                switch (e.kind)
                {
                    case "walk":
                    case "run":
                    case "go":
                        {
                            if (!ResolveTarget(e.d.Get("to"), T, tr, out var target, out var landYaw)) { Warnings.Add($"{T:0.0}s: walk target not found"); break; }
                            bool targetIsChar = e.d.Get("to") is string ts && byId.ContainsKey(ts);
                            if (sitting) { T = Mathf.Max(T, busyUntil); T = StandUp(tr, T, ref standSpot, yaw, out cur); pos = standSpot; sitting = false; }   // [mb sit] gets up first
                            Vector3 from = pos, to = ClampWalk(target);
                            if (targetIsChar) { var dir = (from - to); dir.y = 0; to = to + (dir.sqrMagnitude > 1e-4f ? dir.normalized : Vector3.forward) * 0.75f; }
                            to = FreeWalkTarget(tr, e, T, to); // [anticlip] not inside a machine / table
                            // [glb world] another floor: only the elevator gets her there
                            var gw = GlbWorld.Of(World); List<Vector3> route = null;
                            if (gw != null && e.d.B("route", true))   // [walk route] "route": false = walk straight (open decks the router reads as one wall)
                            {
                                if (gw.FloorIndex(to.y) != gw.FloorIndex(from.y)) { Warnings.Add($"{T:0.0}s {c.id}: walk to another floor refused (use \"do\": \"elevator\")"); break; }
                                to.y = from.y; route = gw.Route(from, to);
                                if (route == null) Warnings.Add($"{T:0.0}s {c.id}: no way round the walls to [{to.x:0.0}, {to.z:0.0}], walking straight");
                                else
                                {
                                    // [walk target] a written [x, z] inside a building: the route ends at the nearest reachable spot - say so
                                    var rEnd = route[route.Count - 1]; float rMoved = Vector3.Distance(Flat(rEnd), Flat(to));
                                    if (rMoved > 0.3f && JsonExt.Vec(e.d.Get("to")).HasValue)
                                        Warnings.Add($"{T:0.0}s {c.id}: walk target [{to.x:0.0}, {to.z:0.0}] is inside a wall or not reachable - the walk ends {rMoved:0.0} m away at [{rEnd.x:0.0}, {rEnd.z:0.0}]");
                                    to = rEnd;
                                }
                            }
                            float dist = Vector3.Distance(Flat(from), Flat(to));
                            if (dist < 0.05f) break;
                            bool run = e.kind == "run";
                            string clip = run ? runClip : walkClip;
                            float natural = ch.ClipSpeed(clip); if (natural <= 0.05f) natural = run ? 3.2f : 1.25f;
                            float dur = e.F("dur", 0); if (dur <= 0) dur = dist / natural;
                            dur = Mathf.Max(dur, dist / 6f);
                            float t0 = Mathf.Max(T, busyUntil);
                            float dirYaw = Mathf.Atan2(to.x - from.x, to.z - from.z) * Mathf.Rad2Deg;
                            bool glide = Stage != null && Stage.FloatsAt(c.id, t0); // [scenes] floating in space: drift there, keep facing
                            if (glide) { dur = Mathf.Max(e.F("dur", 0), dist / 0.55f); dirYaw = yaw; }
                            cur = new Span { kind = SpanKind.Walk, t0 = t0, t1 = t0 + dur, p0 = from, p1 = to, yaw0 = yaw, yaw1 = dirYaw, clip = clip, rate = (dist / dur) / natural, fade = 0.25f, glide = glide };
                            if (route != null && route.Count >= 2)
                            {
                                float rlen = SetPath(cur, route); dur = e.F("dur", 0) > 0 ? dur : rlen / natural; dur = Mathf.Max(dur, rlen / 6f);
                                cur.t1 = t0 + dur; cur.rate = (rlen / dur) / natural;
                                var firstP = route[1]; cur.yaw1 = Mathf.Atan2(firstP.x - from.x, firstP.z - from.z) * Mathf.Rad2Deg;
                                var lastP = route[route.Count - 2]; dirYaw = Mathf.Atan2(to.x - lastP.x, to.z - lastP.z) * Mathf.Rad2Deg;
                            }
                            // [walk turn-in] performers: a walk that starts more than 60 deg off her facing first turns her on the spot
                            // at the natural-turn pace (.4 s + .22 s per 60 deg past 45, max .9 s), then walks: the walk's own .25 s
                            // blend spun Alicia 150 deg in a quarter second (judge round 10: "the walk-away spin"). Other casts unchanged.
                            if (ch.Perform && !glide)
                            {
                                float tAng0 = Mathf.Abs(Mathf.DeltaAngle(yaw, cur.yaw1));
                                if (tAng0 > 60f)
                                {
                                    // (at most ~125 deg/s on average, so the eased turn peaks near 250 deg/s: judge round 12
                                    // measured her head at 406 deg/s with the faster .4 s + .22 s per 60 deg)
                                    // (round 13: ~112 deg/s, max 1.6 s - the walk-away turn-in still reached 257 deg/s with her look)
                                    float pt = Mathf.Clamp(tAng0 / 112f, .5f, 1.6f);
                                    var tin = AddStand(tr, t0, from, yaw, cur.yaw1, pt); tin.src = e;
                                    cur.t0 += pt; cur.t1 += pt; cur.yaw0 = cur.yaw1; t0 += pt;
                                }
                            }
                            tr.spans.Add(cur);
                            float endYaw = !float.IsNaN(landYaw) && e.d.B("face_landmark", true) && !targetIsChar ? landYaw : dirYaw;
                            if (e.d.Has("facing")) endYaw = e.F("facing"); // [pose edit] facing after arriving
                            cur = AddStand(tr, t0 + dur, to, dirYaw, endYaw, Mathf.Abs(Mathf.DeltaAngle(dirYaw, endYaw)) > 5 ? 0.5f : 0f);
                            if (ch.Perform) cur.fade = 1f;   // [walk ease] performers: the walking body settles into the stand over the last steps, not in .3 s (judge round 5: .45 s still threw Pinky's head 12 cm out and back)
                            cur.src = e;
                            pos = to; yaw = endYaw; busyUntil = t0 + dur; moveSeq++;
                            break;
                        }
                    case "prop": case "move_prop": case "kick": // [props] push / drag WITH the object: walk to it, hands on it, move together
                        {
                            string phow = (e.S("how", e.kind == "kick" ? "kick" : "push") ?? "push").ToLowerInvariant();
                            if (phow != "push" && phow != "drag") break;   // kick / tip: the character does its own action line
                            var g = GlbWorld.Of(World); if (g == null) break;
                            string pkey = g.PropKey(e.S("name", null) ?? e.S("prop", null) ?? e.S("what", null)); if (pkey == null) break;
                            if (sitting) { T = Mathf.Max(T, busyUntil); cur = AddStand(tr, T, standSpot, yaw, yaw, 0.5f); pos = standSpot; sitting = false; T += 0.5f; }
                            var pb = g.PropBounds(pkey);
                            foreach (var pm in propMoves) if (pm.key == pkey && pm.t < T) pb.center += pm.off;
                            foreach (var kv in charProp) if (kv.Key != e && kv.Value.key == pkey && kv.Value.t < T) pb.center += kv.Value.off; // earlier pushes/drags
                            Vector3 poff;
                            if (JsonExt.Vec(e.d.Get("by")) is Vector3 pby) poff = new Vector3(pby.x, 0, pby.z);
                            else if (JsonExt.Vec(e.d.Get("to")) is Vector3 pto) poff = new Vector3(pto.x - pb.center.x, 0, pto.z - pb.center.z);
                            else { var d0 = new Vector3(pb.center.x - pos.x, 0, pb.center.z - pos.z); if (d0.sqrMagnitude < 1e-4f) d0 = Quaternion.Euler(0, yaw, 0) * Vector3.forward; poff = d0.normalized * e.F("dist", phow == "drag" ? 1.2f : .9f); }
                            if (poff.sqrMagnitude < 1e-4f) break;
                            var pdir = poff.normalized;
                            // push: stand behind it (away from where it goes); drag: stand on the side it goes to, facing it
                            var side = phow == "drag" ? pdir : -pdir;
                            float reach = Mathf.Abs(Vector3.Dot(pb.extents, new Vector3(Mathf.Abs(side.x), 0, Mathf.Abs(side.z))));
                            var grip = new Vector3(pb.center.x, pos.y, pb.center.z) + side * (reach + e.F("gap", .42f));
                            float a = Mathf.Max(T, busyUntil);
                            float arrive = Vector3.Distance(Flat(pos), Flat(grip)) > .08f ? WalkTo(grip, a, Vector3.Distance(Flat(pos), Flat(grip)) < 1.2f) : a;
                            float faceYaw = Mathf.Atan2(-side.x, -side.z) * Mathf.Rad2Deg;
                            if (Mathf.Abs(Mathf.DeltaAngle(yaw, faceYaw)) > 5) { cur = AddStand(tr, arrive, grip, yaw, faceYaw, .35f); arrive += .35f; }
                            pos = grip; yaw = faceYaw;
                            float pdur = e.F("dur", phow == "drag" ? 1.8f : 1.4f) * Mathf.Max(1f, poff.magnitude / .8f);
                            string pclip = phow == "drag" ? Pick(ch, "mx_walk_backwards", "mx_walk_backwards", walkClip) : Pick(ch, "ual_push", "ual_push", walkClip);
                            float nat = ch.ClipSpeed(pclip);
                            var ps = new Span { kind = SpanKind.Walk, t0 = arrive, t1 = arrive + pdur, p0 = grip, p1 = grip + poff, yaw0 = faceYaw, yaw1 = faceYaw, clip = pclip, rate = nat > .05f ? (poff.magnitude / pdur) / nat : 1f, fade = .25f };
                            tr.spans.Add(ps);
                            pos = grip + poff;
                            cur = AddStand(tr, arrive + pdur, pos, faceYaw, faceYaw, 0f); cur.src = e;
                            busyUntil = arrive + pdur; moveSeq++;
                            charProp[e] = (arrive, poff, pdur, pkey);
                            break;
                        }
                    case "place": // [glb world] hidden travel: she is simply there (put it under a cut or a fade)
                        {
                            if (!ResolveTarget(e.d.Get("at") ?? e.d.Get("to"), T, tr, out var pt, out var py)) { Warnings.Add($"{T:0.0}s place: target not found"); break; }
                            float ny = e.d.Has("facing") ? e.F("facing") : float.IsNaN(py) ? yaw : py;
                            // [place slide] "slide": seconds = the body GLIDES there (eased, height included) instead of jumping: someone
                            // lifted / carried / washed across a deck. No walk clip: play the clip that fits on top.
                            float psl = e.F("slide", 0f);
                            if (psl > 0.01f) { cur = new Span { kind = SpanKind.Stand, t0 = T, p0 = pt, from = pos, slide = psl, yaw0 = yaw, yaw1 = ny, turnDur = psl, fade = 0f }; tr.spans.Add(cur); cur.src = e; }
                            else { cur = AddStand(tr, T, pt, ny, ny, 0f); cur.fade = 0f; cur.src = e; }
                            pos = pt; yaw = ny; standSpot = pt; sitting = false; busyUntil = T; moveSeq++; lastPlaceT = T;
                            break;
                        }
                    case "stairs": // [glb world] {"do":"stairs","who":"noa","to":"l3","run":false}: the real switchback path, floor by floor
                        {
                            var g = GlbWorld.Of(World);
                            if (g == null || !g.ResolveFloor(e.d.Get("to"), out int toF)) { Warnings.Add($"{T:0.0}s stairs: no such floor"); break; }
                            int fromF = g.FloorIndex(pos.y);
                            float a = Mathf.Max(T, busyUntil);
                            if (sitting) { cur = AddStand(tr, a, standSpot, yaw, yaw, 0f); cur.fade = 0.6f; pos = standSpot; sitting = false; a += 0.6f; }
                            if (fromF == toF) break;
                            var pts = g.StairPath(fromF, toF);
                            if (pts == null) { Warnings.Add($"{T:0.0}s stairs: no stair path here"); break; }
                            a = WalkTo(pts[0], a, false);
                            bool srun = e.d.B("run", false); string sclip = srun ? runClip : walkClip;
                            float nat = ch.ClipSpeed(sclip); if (nat <= 0.05f) nat = srun ? 3.2f : 1.25f;
                            float k = srun ? .75f : .85f; // a little slower than on the flat
                            var sp = new Span { kind = SpanKind.Walk, t0 = a, p0 = pts[0], p1 = pts[pts.Count - 1], clip = sclip, rate = k, fade = 0.25f, yaw0 = yaw };
                            float slen = SetPath(sp, pts); float sdur = slen / (nat * k); sp.t1 = a + sdur;
                            sp.yaw1 = Mathf.Atan2(pts[1].x - pts[0].x, pts[1].z - pts[0].z) * Mathf.Rad2Deg;
                            tr.spans.Add(sp);
                            var last = pts[pts.Count - 1]; var prevP = pts[pts.Count - 2];
                            float ey = Mathf.Atan2(last.x - prevP.x, last.z - prevP.z) * Mathf.Rad2Deg;
                            cur = AddStand(tr, a + sdur, last, ey, ey, 0f);
                            pos = last; yaw = ey; standSpot = last; busyUntil = a + sdur; moveSeq++;
                            break;
                        }
                    case "elevator":
                    case "lift":
                        {
                            // [glb world] {"do":"elevator","who":"noa","to":"l3","elevator":"1"|"2"}: to the landing, call the car, doors
                            // open, in, doors close, ride, doors open, out, doors close
                            var g = GlbWorld.Of(World);
                            var lift = g?.LiftNear(e.S("elevator", null), pos.x);
                            if (lift == null) { Warnings.Add($"{T:0.0}s elevator: this world has none"); break; }
                            if (!g.ResolveFloor(e.d.Get("to"), out int toF)) { Warnings.Add($"{T:0.0}s elevator: unknown floor"); break; }
                            int fromF = g.FloorIndex(pos.y);
                            float a = Mathf.Max(T, busyUntil);
                            if (sitting) { cur = AddStand(tr, a, standSpot, yaw, yaw, 0f); cur.fade = 0.6f; pos = standSpot; sitting = false; a += 0.6f; }
                            if (fromF == toF) break;
                            var land0 = g.Landing(lift, fromF); var land1 = g.Landing(lift, toF); var car0 = g.CarSpot(lift, fromF); var car1 = g.CarSpot(lift, toF);
                            a = WalkTo(land0, a, false);
                            // call the car: she waits, facing the doors
                            cur = AddStand(tr, a, pos, yaw, 180f, 0.5f); yaw = 180f; a += 0.5f;
                            float carY = g.CarY(lift, a);
                            float dy = Mathf.Abs(carY - g.Floors[fromF]);
                            if (dy > .05f) { float cd = dy / 2.5f + 1f; g.MoveCar(lift, a, cd, fromF, c.id); a += cd; }
                            g.Doors(lift, fromF, a, true, c.id); a += 0.9f;
                            a = WalkTo(car0, a, true);
                            cur = AddStand(tr, a, pos, yaw, 0f, 0.6f); yaw = 0f; a += 0.6f;
                            g.Doors(lift, fromF, a, false, c.id); a += 1.0f;
                            float ride = Mathf.Abs(g.Floors[toF] - g.Floors[fromF]) / 1.6f + 1f;
                            g.MoveCar(lift, a, ride, toF, c.id);
                            cur = new Span { kind = SpanKind.Stand, t0 = a, p0 = car1, from = car0, slide = ride, yaw0 = 0, yaw1 = 0, turnDur = 0, fade = 0 }; tr.spans.Add(cur);
                            pos = car1; a += ride;
                            cur = AddStand(tr, a, pos, 0, 0, 0f); cur.fade = 0f;
                            g.Doors(lift, toF, a, true, c.id); a += 0.9f;
                            a = WalkTo(land1, a, true);
                            g.Doors(lift, toF, a, false, c.id);
                            busyUntil = a; standSpot = pos;
                            break;
                        }
                    case "turn":
                    case "face":
                        {
                            float newYaw = yaw;
                            if (e.d.Has("facing")) newYaw = e.F("facing");
                            else if (e.d.Has("deg")) newYaw = e.F("deg");
                            else if (ResolveTarget(e.d.Get("to") ?? e.d.Get("at"), T, tr, out var p, out _))
                            {
                                var dv = p - pos; if (Flat(dv).sqrMagnitude > 1e-4f) newYaw = Mathf.Atan2(dv.x, dv.z) * Mathf.Rad2Deg;
                            }
                            float t0 = Mathf.Max(T, busyUntil);
                            if (sitting) break;
                            // [natural turn] 2026-11-23 owner ("feels like a video game"): a fixed 0.45 s spun a 165 deg turn on the
                            // spot at ~950 deg/s. People turn at ~200-300 deg/s and step round: 0.45 s up to 45 deg, +0.25 s per
                            // further 60 deg (180 deg = 1.0 s), max 1.1 s. Fluid (VRoid) characters only; "dur" on the event wins.
                            float tAng = Mathf.Abs(Mathf.DeltaAngle(yaw, newYaw));
                            float tDur = e.d.Has("dur") ? Mathf.Max(.15f, e.F("dur"))
                                       : FluidFlag(tr, "weight") ? Mathf.Clamp(.45f + Mathf.Max(0f, tAng - 45f) / 60f * .25f, .45f, 1.1f) : .45f;
                            // [perform] a turn peaks near 200 deg/s at most - also when the script gives a shorter "dur" (judge round 13: her
                            // 175 deg tableau turn with "dur" 1.3 put her head at 252 deg/s with the look on top)
                            if (ch.Perform) tDur = Mathf.Max(tDur, Mathf.Min(1.6f, tAng / 112f));
                            cur = AddStand(tr, t0, pos, yaw, newYaw, tDur);
                            cur.src = e;
                            yaw = newYaw;
                            break;
                        }
                    case "action":
                    case "play":
                        {
                            string name = (e.S("name", e.S("anim", "")) ?? "").ToLowerInvariant();
                            float t0 = Mathf.Max(T, busyUntil);
                            if (name == "sit" || name == "sit_down")
                            {
                                string seat = e.S("on", "desk_chair");
                                if (World == null || !World.TryGetSeat(seat, out var hip, out var seatYaw)) { Warnings.Add($"{T:0.0}s: seat '{seat}' not found"); break; }
                                var fwd = Quaternion.Euler(0, seatYaw, 0) * Vector3.forward;
                                // [rbx seat] profile "seat" (Roblox avatars): a seat's hip target is its top + 7 cm (a thin body). These
                                // bodies end "under" m below the hips bone, so the hips go that far above the seat top; the floor under
                                // the seat is kept for the planted feet (PolyCharacter.SeatFeet). Other characters: unchanged.
                                float seatFloor = float.NaN;
                                if (ch.SeatUnder > 0f)
                                {
                                    float topY = hip.y - 0.07f; var gws = GlbWorld.Of(World);
                                    float fl = gws != null ? gws.FloorUnder(hip) : topY - 0.45f;
                                    if (fl > topY - 0.1f || fl < topY - 1.2f) fl = topY - 0.45f;
                                    seatFloor = fl; hip.y = topY + ch.SeatUnder;
                                }
                                // where to stand before sitting: the seat's own landmark (bed), the desk spot for desk chairs,
                                // else just behind the seat
                                Vector3 spot;
                                if (World.TryGetLandmark(seat, out var lm, out _)) spot = lm;
                                else if (seat.Contains("chair") && World.TryGetLandmark("desk", out lm, out _)) spot = lm;
                                else spot = new Vector3(hip.x, 0, hip.z) - fwd * 0.35f;
                                spot = ClampWalk(spot); // keeps the place's height ([glb world] stacked floors)
                                // "instant": true = already seated when the shot starts (no walk, no sit-down motion)
                                string instS = e.S("instant", "false"); bool instantSit = instS != null && instS != "false" && instS != "0";
                                float instT0 = t0;
                                // [mb sit] a real MotionBricks sit-down (mb_sit_down) when the character has it (profile "sitMoves": false = off):
                                // she stands 28 cm in front of the seat, sits down onto its front edge, then settles back onto it (0.5 s)
                                bool mbSit = !instantSit && !sitting && ch.SitMoves && ch.HasClip("mb_sit_down");
                                float mbDur = 0f; Vector3 mbSeatRoot = spot;
                                if (mbSit)
                                {
                                    // the clip is in place: the hips go straight down while the feet slide forward under her. So she starts
                                    // with her feet a thigh-length in front of where her hips will land, and the root travels back as she lowers
                                    mbDur = Mathf.Min(1.6f, ch.ClipDuration("mb_sit_down")); if (mbDur < 0.5f) mbDur = 1.6f;
                                    var hoff = Quaternion.Euler(0, seatYaw, 0) * ch.HipsLocalOffset("mb_sit_down", mbDur);
                                    mbSeatRoot = new Vector3(hip.x - hoff.x, spot.y, hip.z - hoff.z);
                                    var away = Flat(spot - mbSeatRoot);
                                    if (away.sqrMagnitude < 1e-4f || Vector3.Dot(away, fwd) < 0f) away = fwd; away.Normalize();
                                    spot = ClampWalk(mbSeatRoot + away * SitFeetAhead(ch));
                                }
                                if (instantSit)
                                {
                                    pos = spot;
                                    // the seat replaces the standing span she would show just before it (cast entry / scene entry),
                                    // so she is seated from that span's start (spans are picked by start time: an older start loses)
                                    for (int k = tr.spans.Count - 1; k >= 0; k--)
                                    {
                                        var sk = tr.spans[k];
                                        if (sk.kind != SpanKind.Stand || sk.t0 < T - 1f) break;
                                        instT0 = Mathf.Min(instT0, sk.t0); tr.spans.RemoveAt(k);
                                    }
                                }
                                float d = Vector3.Distance(Flat(pos), Flat(spot));
                                if (!sitting && d > 0.15f && GlbWorld.Of(World) != null) // [glb world] round the walls, then turn to the seat
                                {
                                    t0 = WalkTo(spot, t0, false);
                                    tr.spans.Add(new Span { kind = SpanKind.Stand, t0 = t0, p0 = spot, yaw0 = yaw, yaw1 = seatYaw, turnDur = 0.4f, fade = 0f });
                                    t0 += 0.4f;
                                }
                                else if (!sitting && d > 0.15f) // walk to the seat first
                                {
                                    float natural = ch.ClipSpeed(walkClip); if (natural <= 0.05f) natural = 1.25f;
                                    float dur = d / natural;
                                    float dirYaw = Mathf.Atan2(spot.x - pos.x, spot.z - pos.z) * Mathf.Rad2Deg;
                                    tr.spans.Add(new Span { kind = SpanKind.Walk, t0 = t0, t1 = t0 + dur, p0 = pos, p1 = spot, yaw0 = yaw, yaw1 = dirYaw, clip = walkClip, rate = 1, fade = 0.25f });
                                    tr.spans.Add(new Span { kind = SpanKind.Stand, t0 = t0 + dur, p0 = spot, yaw0 = dirYaw, yaw1 = seatYaw, turnDur = 0.4f, fade = 0.25f });
                                    t0 += dur + 0.4f; pos = spot;
                                }
                                if (mbSit)   // [mb sit] face away from the seat, then the sit-down: hips lower onto the seat as the root travels back
                                {
                                    if (Mathf.Abs(Mathf.DeltaAngle(yaw, seatYaw)) > 5f && d <= 0.15f) { tr.spans.Add(new Span { kind = SpanKind.Stand, t0 = t0, p0 = spot, yaw0 = yaw, yaw1 = seatYaw, turnDur = 0.4f, fade = 0.25f }); t0 += 0.4f; }
                                    // only the clip's first 1.6 s: it is seated at ~1.55 s and sinks too low after that
                                    tr.spans.Add(new Span { kind = SpanKind.Stand, t0 = t0, from = spot, p0 = mbSeatRoot, slideClip = "mb_sit_down", slideEnd = mbDur, yaw0 = seatYaw, yaw1 = seatYaw, turnDur = 0f, fade = 0f });
                                    tr.acts.Add(new ActSpan { t0 = t0, t1 = t0 + mbDur, clip = "mb_sit_down", speed = 1, loop = false, holdAt = -1, fadeOut = .35f, fadeIn = .25f, liftEnd = -1f });
                                    t0 += mbDur - 0.35f; pos = spot;
                                }
                                cur = new Span { kind = SpanKind.Sit, t0 = instantSit ? instT0 : t0, p0 = spot, p1 = hip, yaw0 = seatYaw, yaw1 = seatYaw, clip = sitClip, fade = instantSit ? 0f : (mbSit ? 0.35f : 0.7f), floorY = seatFloor };
                                // [desk hands] "scoot": m forward on the seat (closer to the desk); "hands_on": [x, y, z] wrists on the desk
                                float scoot = Mathf.Clamp(e.F("scoot", 0f), -0.2f, 0.2f);
                                if (Mathf.Abs(scoot) > 1e-4f) cur.p1 = hip + fwd * scoot;
                                float sitDrop = Mathf.Clamp(e.F("drop", 0f), -0.1f, 0.6f); // optional: lower the hips (m) when the seat target is too high for this body
                                if (Mathf.Abs(sitDrop) > 1e-4f) cur.p1 = cur.p1 + Vector3.down * sitDrop;
                                var hon = JsonExt.Vec(e.d.Get("hands_on"));
                                if (hon.HasValue) { cur.hands = true; cur.handsAt = hon.Value; cur.lean = Mathf.Clamp(e.F("lean", 8f), -10f, 25f); cur.handsOne = (e.S("hands", "both") ?? "both").ToLowerInvariant() == "one"; }
                                tr.spans.Add(cur);
                                sitting = true; standSpot = spot; yaw = seatYaw; busyUntil = t0 + 0.7f; moveSeq++;
                                if (mbSit) busyUntil = t0 + 0.35f;
                                float sd = e.F("dur", 0);
                                if (sd > 0) { busyUntil = StandUp(tr, t0 + sd, ref spot, yaw, out cur, e.F("up_speed", 1f)); standSpot = spot; pos = spot; }
                                if (sd > 0) sitting = false;
                                break;
                            }
                            if ((name == "sleep" || name == "lie" || name == "lie_down") && e.d.Has("on") && GlbWorld.Of(World) != null)
                            {
                                // [glb world] {"do":"action","name":"sleep","on":"bed_lia"}: to the bed, sit on the edge, lie back
                                var g = GlbWorld.Of(World); string bed = e.S("on", "");
                                if (!World.TryGetSeat(bed, out var edge, out var bedYaw) || !World.TryGetLandmark(bed, out var bedSpot, out _)) { Warnings.Add($"{T:0.0}s: bed '{bed}' not found"); break; }
                                // [lie instant 2026-11-09] OPT-IN "instant": true = already lying on the first frame (scene / part start):
                                // no walk, no sit-on-the-edge, no 1.4 s lie-back blend, and the standing span just before it is removed
                                // (same rule as sit "instant"). Default false: old scripts unchanged.
                                string instLs = e.S("instant", "false"); bool instLie = instLs != null && instLs != "false" && instLs != "0";
                                float lieT0 = t0;
                                if (instLie)
                                {
                                    for (int k = tr.spans.Count - 1; k >= 0; k--)
                                    {
                                        var sk = tr.spans[k];
                                        if (sk.kind != SpanKind.Stand || sk.t0 < T - 1f) break;
                                        lieT0 = Mathf.Min(lieT0, sk.t0); tr.spans.RemoveAt(k);
                                    }
                                }
                                else if (!sitting) { t0 = WalkTo(bedSpot, t0, false); tr.spans.Add(new Span { kind = SpanKind.Stand, t0 = t0, p0 = bedSpot, yaw0 = yaw, yaw1 = bedYaw, turnDur = 0.4f, fade = 0f }); t0 += 0.4f; }
                                // the calm standing pose laid flat on her back (fall clips end sprawled): legs together, arms at her sides; "clip" + "hold_at" override
                                string lieClip = e.S("clip", null); if (lieClip == null || !ch.HasClip(lieClip)) lieClip = ch.RoleClip("lie") ?? "idle";   // [role clips] profile "clips"."lie"
                                if (!instLie) tr.spans.Add(new Span { kind = SpanKind.Sit, t0 = t0, p0 = bedSpot, p1 = edge, yaw0 = bedYaw, yaw1 = bedYaw, clip = sitClip, fade = 0.7f });
                                var lieHip = g.LieHips(edge); float lieYaw = e.F("head", GlbWorld.LieYaw);
                                { var lieOff = JsonExt.Vec(e.d.Get("offset")); if (lieOff.HasValue) lieHip += lieOff.Value; } // optional [x,y,z] shift of the lying body (m), e.g. slide down the bed
                                float lt = instLie ? lieT0 : t0 + 1.1f;
                                cur = new Span { kind = SpanKind.Sit, t0 = lt, p0 = bedSpot, p1 = lieHip, yaw0 = lieYaw, yaw1 = lieYaw, clip = lieClip, lie = true, holdT = e.F("hold_at", 0.5f), fade = instLie ? 0f : 1.4f };
                                tr.spans.Add(cur);
                                sitting = true; standSpot = bedSpot; pos = bedSpot; yaw = lieYaw; busyUntil = lt + (instLie ? 0f : 1.4f); moveSeq++;
                                if (name == "sleep") { tr.moods.Add(new Key<string>(lt + 1f, e.S("mood", "sleepy"))); tr.moods.Sort((a, b) => a.t.CompareTo(b.t)); }
                                break;
                            }
                            if (name == "stand" || name == "stand_up")
                            {
                                if (sitting) { busyUntil = StandUp(tr, t0, ref standSpot, yaw, out cur); sitting = false; pos = standSpot; }
                                break;
                            }
                            if (name == "nod" || name == "shake" || name == "shake_head")
                            {
                                float dur = e.F("dur", 0.9f);
                                tr.heads.Add(new HeadSpan { t0 = T, t1 = T + dur, shake = name != "nod" });
                                break;
                            }
                            // [ep1 actions 2026-11-08] slide down the wall to the floor: sit-down motion blending into sitting on the floor
                            if (name == "slide_down" || name == "slide_down_wall" || name == "legs_give_out" || name == "collapse_sit")
                            {
                                string a = ch.HasClip("mx_sit_down") ? "mx_sit_down" : ActionClip(ch, "crouch"), b = ch.HasClip("mx_sitting_on_the_floor") ? "mx_sitting_on_the_floor" : ActionClip(ch, "crouch");
                                float sd = e.d.Get("until") is double sud ? Mathf.Max(2f, M.ToTime((float)sud) - T) : e.F("dur", 6f);
                                if (a != null) tr.acts.Add(new ActSpan { t0 = T, t1 = T + 1.7f, clip = a, speed = e.F("speed", 1.1f), loop = false, holdAt = -1, fadeOut = .6f, fadeIn = .25f, liftEnd = -1f });
                                if (b != null) tr.acts.Add(new ActSpan { t0 = T + 1.25f, t1 = T + sd, clip = b, speed = 1, loop = true, holdAt = -1, fadeOut = .5f, fadeIn = .6f, liftEnd = -1f });
                                break;
                            }
                            string clip = ActionClip(ch, name);
                            if (clip == null)
                            {
                                Warnings.Add($"{T:0.0}s: no animation for '{name}' (nodding instead)"); tr.heads.Add(new HeadSpan { t0 = T, t1 = T + 0.9f });
                                ClipFallbacks.RemoveAll(f => f.who == tr.def.id && Mathf.Abs(f.t - T) < 0.01f);   // a rebuilt track adds it again
                                ClipFallbacks.Add((T, T + 0.9f, tr.def.id, name));
                                break;
                            }
                            float speed = e.F("speed", 1);
                            bool loop = ch.ClipLoops(clip);
                            float adur = e.F("dur", 0);
                            // "hold": true | seconds into the clip -> freeze there (e.g. stay down after a fall) for "dur";
                            // "fade_out": 0 = end without blending back (hide the change behind a camera cut)
                            float holdAt = -1; var hv = e.d.Get("hold");
                            if (hv is bool hb && hb) holdAt = Mathf.Max(0, ch.ClipDuration(clip) - 0.02f);
                            else if (hv is double hd && hd >= 0) holdAt = Mathf.Min((float)hd, ch.ClipDuration(clip));
                            // "until": <script time> | "line": the action (or hold) lasts until then (follows the voice timing)
                            var pu = e.d.Get("until");
                            if (pu is double pud) adur = Mathf.Max(0.1f, M.ToTime((float)pud) - T);
                            else if (pu is string pus && pus.Trim().ToLowerInvariant() == "line") { var PL = LineCovering(T); if (PL != null) adur = Mathf.Max(0.1f, PL.end - T); }
                            bool holdAuto = adur <= 0 && holdAt >= 0;   // [act seal] a held pose with no end: SealActs keeps it until the next pose / scene change
                            if (adur <= 0) adur = holdAt >= 0 ? holdAt / Mathf.Max(0.05f, speed) + 1.5f : loop ? Mathf.Max(1.6f, ch.ClipDuration(clip)) : ch.ClipDuration(clip) / Mathf.Max(0.05f, speed);
                            tr.acts.Add(new ActSpan { t0 = T, t1 = T + adur, clip = clip, speed = speed, loop = loop, holdAt = holdAt, fadeOut = Mathf.Max(0, e.F("fade_out", 0.25f)),
                                fadeInSet = e.d.Has("fade_in"), fadeOutSet = e.d.Has("fade_out"), holdAuto = holdAuto,
                                reverse = e.d.Get("reverse") is bool rvb && rvb,
                                // a pose that starts with a place / cut must already be there on the first frame: no 0.2 s blend from
                                // the standing pose (seen as "stands up on the couch, then tips over into lying")
                                fadeIn = Mathf.Max(0, e.F("fade_in", T - lastPlaceT < 0.3f ? 0f : 0.2f)), lift = e.F("lift", 0f), liftEnd = e.F("lift_end", -1f), height = e.F("height", 0f) });   // [act height] "height": metres above the ground for the whole act (swimming, flying, falling); "lift" is the extra that eases out
                            break;
                        }
                    case "blush":   // [blush overlay] {"do":"blush","who","amount":1 (0 = off),"fade":0.4,"dur": optional seconds}
                        {
                            float bv = Mathf.Clamp01(e.d.Get("on") is bool bon ? (bon ? 1f : 0f) : e.F("amount", 1f)), bf = Mathf.Max(0.01f, e.F("fade", 0.4f));
                            tr.blush.Add((T, bv, bf));
                            float bd = e.F("dur", 0f); if (bd > 0f) tr.blush.Add((T + bd, 0f, bf));
                            tr.blush.Sort((x, y) => x.t.CompareTo(y.t));
                            break;
                        }
                    case "mouth":   // [mouth 2026-11-25] {"do":"mouth","who","shape":"o|ah|e|mm","open":0..1,"dur":0.25}: the mouth eases to that shape (open 0 = back to the face's own mouth)
                        {
                            string shp = (e.S("shape", "o") ?? "o").ToLowerInvariant();
                            float si = shp == "ah" || shp == "a" ? 1f : shp == "e" || shp == "i" ? 2f : shp == "mm" || shp == "m" || shp == "closed" ? 3f : 0f;
                            tr.mouthKeys.Add(new Vector4(T, Mathf.Clamp01(e.F("open", .6f)), Mathf.Max(.02f, e.F("dur", .25f)), si));
                            tr.mouthKeys.Sort((x, y) => x.x.CompareTo(y.x));
                            break;
                        }
                    case "chew":    // [chew] {"do":"chew","who","until" | "dur","rate":1.4 (chews a second),"amount":1}: closed-mouth chewing (jaw + lips)
                        tr.chews.Add(new Vector4(T, e.d.Has("until") ? M.ToTime(e.F("until")) : T + e.F("dur", 2f), e.F("rate", 1.4f), e.F("amount", 1f)));
                        break;
                    case "jolt":   // [jolt] a sudden beat: the body wobbles and settles (DirectorJolt.cs)
                        tr.jolts.Add(new Vector2(T, JoltAmount(M, e)));
                        break;
                    case "mood":
                        {
                            { float ja = JoltAmount(M, e); if (ja > 0f) tr.jolts.Add(new Vector2(T, ja)); }
                            string mood = e.S("mood", e.S("name", "neutral"));
                            tr.moods.Add(new Key<string>(T, mood));
                            float md = e.F("dur", 0);
                            if (md > 0) { string prev = MoodBefore(tr, T); tr.moods.Add(new Key<string>(T + md, prev)); tr.moods.Sort((a, b) => a.t.CompareTo(b.t)); }
                            break;
                        }
                    case "look":
                        // [eye gaze] "eyes": true = only the irises go there (needs "gaze": true); the head keeps its own look
                        if (e.d.Get("eyes") is bool eyo && eyo) { tr.eyeLooks.Add(new Key<object>(T, e.d.Get("at"))); break; }
                        { float ja = JoltAmount(M, e); if (ja > 0f) tr.jolts.Add(new Vector3(T, ja, 1f)); }
                        tr.looks.Add(new Key<object>(T, e.d.Get("at")));
                        break;
                    case "hand":
                    case "hands":
                        {
                            { float ja = JoltAmount(M, e); if (ja > 0f) tr.jolts.Add(new Vector3(T, ja, 2f)); }
                            var h = e.d.Get("hand") ?? e.d.Get("shape");
                            string l = "relaxed", r = "relaxed";
                            if (h is string hs) { l = r = hs; }
                            else if (h is Dictionary<string, object> ho) { l = ho.S("l", "relaxed"); r = ho.S("r", "relaxed"); }
                            tr.hands.Add(new Key<string[]>(T, new[] { l, r }));
                            break;
                        }
                    case "reach": // [reach] {"do":"reach","who","hand":"r|l","at":[x,y,z] WRIST target (world),"palm":[x,y,z],"fing":[x,y,z],"pole":[x,y,z] (character frame: x right, y up, z forward),"w":1 (0 = the hand is free again)}
                        {
                            var ra = JsonExt.Vec(e.d.Get("at")); string rTo = e.S("to", null);
                            if (rTo != null && !byId.ContainsKey(rTo)) { Warnings.Add($"{T:0.0}s: reach \"to\": no cast member \"{rTo}\""); rTo = null; }
                            if (!ra.HasValue && rTo == null) { Warnings.Add($"{T:0.0}s: reach needs \"at\" [x,y,z] or \"to\": <cast id>"); break; }
                            bool left = (e.S("hand", "r") ?? "r").ToLowerInvariant().StartsWith("l");
                            bool rGrip = e.d.Get("grip") is bool rgb ? rgb : rTo != null;
                            // [two hand reach] opt-in: left-hand keys go to their own track (both hands hold at once)
                            var rList = left && M.raw != null && M.raw.B("two_hand_reach", false) ? tr.reach2 : tr.reach;
                            string rProp = ra.HasValue ? e.S("prop", null) : null;
                            rList.Add(new ReachKey { t = T, late = e.d.Get("late") is bool rlate && rlate, prop = rProp, at = ra ?? Vector3.zero, w = e.F("w", 1f), lean = Mathf.Clamp(e.F("lean", 0f), -10f, 30f), side = left ? 0 : 1, local = e.d.Get("local") is bool rlb && rlb,
                                toWho = rTo, toPart = e.S("part", "rforearm"), toOff = JsonExt.Vec(e.d.Get("off")) ?? Vector3.zero, grip = rGrip, palmGiven = e.d.Has("palm"),
                                gap = Mathf.Clamp(e.F("gap", rTo != null ? 0.04f : 0f), 0f, 0.3f), curl = rGrip ? Mathf.Clamp01(e.F("curl", 0.65f)) : -1f,
                                roll = Mathf.Clamp(e.d.Get("supinate") is bool rsb && rsb ? 95f : e.F("roll_max", 0f), 0f, 110f),   // [reach supinate]
                                palm = (JsonExt.Vec(e.d.Get("palm")) ?? new Vector3(left ? 1f : -1f, 0f, 0f)).normalized,
                                fing = (JsonExt.Vec(e.d.Get("fing")) ?? new Vector3(0f, 0.3f, 1f)).normalized,
                                pole = (JsonExt.Vec(e.d.Get("pole")) ?? new Vector3(left ? -0.6f : 0.6f, -1f, -0.2f)).normalized });
                            rList.Sort((x, y) => x.t.CompareTo(y.t));
                            break;
                        }
                    case "body": ParseBody(tr, e, T); break;   // [perform] acting key (Core/DirectorPerform.cs)
                    case "hide": tr.vis.Add(new Key<bool>(T, false)); break;
                    case "show": tr.vis.Add(new Key<bool>(T, true)); break;
                    case "pose": // [pose edit] position part ("at" [x, z] / "facing" deg): slides there over "blend"; bones: BuildPoseSpans
                        {
                            bool hasAt = e.d.Has("at"), hasF = e.d.Has("facing");
                            if (!hasAt && !hasF) break;
                            if (sitting) { Warnings.Add($"{T:0.0}s: pose \"at\"/\"facing\" ignored while sitting"); break; }
                            float b = Mathf.Clamp(e.F("blend", 0.25f), 0.02f, 2f);
                            float s0 = Mathf.Max(T - b, busyUntil);
                            Vector3 np = pos;
                            if (hasAt) { var v = JsonExt.Vec(e.d.Get("at")); if (v.HasValue) np = ClampWalk(new Vector3(v.Value.x, 0, v.Value.z)); }
                            float ny = hasF ? e.F("facing") : yaw;
                            float tEnd = PlaceEnd(e, T, b);
                            cur = new Span { kind = SpanKind.Stand, t0 = s0, p0 = np, from = pos, slide = b, yaw0 = yaw, yaw1 = ny, turnDur = b, fade = 0, src = e, byPose = true };
                            tr.spans.Add(cur);
                            moveSeq++;
                            if (!float.IsNaN(tEnd)) returns.Add((tEnd, pos, yaw, moveSeq, b));
                            pos = np; yaw = ny;
                            break;
                        }
                }
            }
            FlushReturns(float.MaxValue);
            for (int k = 0; k < tr.spans.Count; k++) tr.spans[k].seq = k;
            tr.spans.Sort((a, b) => a.t0 != b.t0 ? a.t0.CompareTo(b.t0) : a.seq.CompareTo(b.seq));
            for (int i = 0; i < tr.spans.Count - 1; i++) if (tr.spans[i].t1 > tr.spans[i + 1].t0) tr.spans[i].t1 = tr.spans[i + 1].t0;
            BuildPoseSpans(tr);
            FinishBody(tr);   // [perform]
        }

        static bool IsCharEvent(string k) => k == "go" || k == "face" || k == "hands" || k == "stairs" || k == "place" || k == "elevator" || k == "lift" || k == "walk" || k == "run" || k == "turn" || k == "action" || k == "play" || k == "mood" || k == "look" || k == "hand" || k == "hide" || k == "show" || k == "pose" || k == "reach" || k == "blush" || k == "body";

        /// <summary>[mb sit] get up from a seat at t: the MotionBricks stand-up (mb_stand_up) when the character has it
        /// (profile "sitMoves" not false), else the old 0.6 s blend. -> the time she is free again.</summary>
        float StandUp(Track tr, float t, ref Vector3 at, float yaw, out Span stand, float upSpeed = 1f)
        {
            var ch = tr.ch; upSpeed = Mathf.Clamp(upSpeed, 0.5f, 3f);   // [up speed] OPT-IN sit "up_speed": a quicker (or slower) stand-up
            Span seat = null;
            for (int k = tr.spans.Count - 1; k >= 0; k--) if (tr.spans[k].kind == SpanKind.Sit && tr.spans[k].t0 <= t + 1e-3f) { seat = tr.spans[k]; break; }
            if (ch.SitMoves && ch.HasClip("mb_stand_up") && seat != null && !seat.lie)
            {
                float md = ch.ClipDuration("mb_stand_up"); if (md < 0.5f) md = 2.4f;
                // the clip is in place and starts seated: her hips start on the seat and the root travels forward as she
                // rises, so she ends standing with her feet where they were planted (no slide, no snap)
                var rot = Quaternion.Euler(0, yaw, 0);
                var h0 = rot * ch.HipsLocalOffset("mb_stand_up", 0f);
                var from = new Vector3(seat.p1.x - h0.x, at.y, seat.p1.z - h0.z);
                var end = ClampWalk(from + rot * Vector3.forward * SitFeetAhead(ch)); end.y = at.y;
                float rd = md / upSpeed;   // film seconds
                tr.acts.Add(new ActSpan { t0 = t, t1 = t + rd, clip = "mb_stand_up", speed = upSpeed, loop = false, holdAt = -1, fadeOut = .4f / Mathf.Sqrt(upSpeed), fadeIn = .3f / Mathf.Sqrt(upSpeed), liftEnd = -1f });
                stand = new Span { kind = SpanKind.Stand, t0 = t, from = from, p0 = end, slideClip = "mb_stand_up", slideEnd = md, slideRate = upSpeed, yaw0 = yaw, yaw1 = yaw, turnDur = 0f, fade = 0.3f / upSpeed };
                tr.spans.Add(stand);
                at = end;
                return t + rd - 0.3f / upSpeed;
            }
            stand = AddStand(tr, t, at, yaw, yaw, 0f); stand.fade = 0.6f;
            return t + 0.6f;
        }

        /// <summary>[mb sit] how far in front of the seated hips her feet are planted (sit-down start / stand-up end).</summary>
        static float SitFeetAhead(PolyCharacter ch) => Mathf.Clamp(0.25f * (ch.Height > 0.5f ? ch.Height : 1.75f), 0.25f, 0.55f);

        Span AddStand(Track tr, float t, Vector3 p, float yawFrom, float yawTo, float turn)
        {
            var s = new Span { kind = SpanKind.Stand, t0 = t, p0 = p, yaw0 = yawFrom, yaw1 = yawTo, turnDur = turn, fade = 0.3f };
            tr.spans.Add(s);
            return s;
        }

        static string Pick(PolyCharacter ch, string want, string a, string b)
        {
            if (!string.IsNullOrEmpty(want) && ch.HasClip(want)) return want;
            if (ch.HasClip(a)) return a;
            return b;
        }

        static string ActionClip(PolyCharacter ch, string name)
        {
            // [action clips] the character's own pick for this verb (profile "actionClips") comes first
            if (ch.ActionOverrides != null && ch.ActionOverrides.TryGetValue(name, out var own) && ch.HasClip(own)) return own;
            // [ep1 actions 2026-11-08] script verbs from Vault 7 Episode 1 (best clip available; a real Mixamo clip wins if downloaded)
            switch (name)
            {
                case "write": case "writing": case "write_arm": case "write_on_arm":
                    if (ch.HasClip("mx_write_seated")) return "mx_write_seated"; if (ch.HasClip("mx_mx_typing_sit")) return "mx_mx_typing_sit"; break;
                case "trace_shelf": case "finger_shelf": case "touch_shelf": case "run_finger": case "inspect": case "touch":
                    if (ch.HasClip("mx_trace_shelf")) return "mx_trace_shelf"; if (ch.HasClip("ual_interact")) return "ual_interact"; break;
                case "reach": case "reach_out": case "reach_hologram": case "hand_through": case "offer_hand":
                    if (ch.HasClip("mx_pair_handshake_b")) return "mx_pair_handshake_b"; break;
                case "count_fingers": case "counting":
                    if (ch.HasClip("ual_idle_talking")) return "ual_idle_talking"; break;
                case "look_around": case "scan_room":
                    if (ch.HasClip("mx_idle_look_around")) return "mx_idle_look_around"; break;
                case "check_pulse": case "wrist":
                    if (ch.HasClip("mx_taunt_wrist")) return "mx_taunt_wrist"; break;
                case "hands_up": case "back_off":
                    if (ch.HasClip("mx_react_surprised")) return "mx_react_surprised"; break;
                case "shove_door": case "push_door": case "bang_door":
                    if (ch.HasClip("ual_push")) return "ual_push"; break;
            }
            if (ActionClips.TryGetValue(name, out var c) && ch.HasClip(c)) return c;
            if (ch.HasClip(name)) return name;
            if (ch.HasClip("ual_" + name)) return "ual_" + name;
            if (ch.HasClip("mx_" + name)) return "mx_" + name;
            return null;
        }

        static string MoodBefore(Track tr, float t)
        {
            string m = "neutral";
            foreach (var k in tr.moods) if (k.t < t) m = k.v;
            return m;
        }

        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0, v.z);

        Vector3 ClampWalk(Vector3 p)
        {
            if (World == null) return p;
            var r = World.WalkArea;
            return new Vector3(Mathf.Clamp(p.x, r.xMin, r.xMax), p.y, Mathf.Clamp(p.z, r.yMin, r.yMax));
        }

        /// <summary>Resolve a target: cast id, landmark/seat name, "camera", or [x, z] / [x, y, z].</summary>
        bool crossRefHit; // set when ResolveTarget used another cast member's position (Rebuild re-runs those tracks)
        bool ResolveTarget(object target, float t, Track self, out Vector3 p, out float yaw)
        {
            p = default; yaw = float.NaN;
            if (target == null) return false;
            var v = JsonExt.Vec(target);
            if (v.HasValue) { p = v.Value; return true; }
            if (target is string s)
            {
                if (byId.TryGetValue(s, out var other) && other != self) { crossRefHit = true; p = PositionAt(other, t); return true; }
                if (Stage != null && Stage.TryProp(s, t, out p, out _)) return true; // [props] look at / walk toward a prop
                if (World != null && World.TryGetLandmark(s, out p, out yaw)) return true;
                if (World != null && World.TryGetSeat(s, out p, out yaw)) { p.y = 0; return true; }
            }
            return false;
        }

        // ---------------- [pose edit] script "pose" events ----------------
        // {"do":"pose","who":"noa","joints":{"rSh":[x,y,z],...} | "bones":{"RightUpperArm":[x,y,z]},"add":true,"until":"line"|"moment"|
        //  "next_action"|"change"|"action"|<script time>,"dur":s,"blend":.25,"hold":s,"hand":"fist"|{"l","r"},"at":[x,z],"facing":deg}
        // until: "moment" = reaches the pose at t and lets go again over blend (+ "hold" s) | "line" = the narration line playing at t |
        //        "next_action" = until the character's next walk/turn/sit/action/clip starts (or the running action ends) |
        //        "change" or nothing (Polybox: no dur) = held until the next held pose of this character, else to the end |
        //        "action" (Polybox "Fix this action") = exactly the action starting at t | a number = until that script time |
        //        "dur" without "until" = t .. t + dur.  Blend in before t, blend out before the end.

        /// <summary>Pose event (by Ev.order) the pose editor is re-doing: left out while its draft is shown (-1 = none).</summary>
        public int ExcludePoseOrder = -1;

        static string UntilOf(Ev e) => e.d.Get("until") is string u ? u.Trim().ToLowerInvariant() : null;

        Line LineCovering(float t)
        {
            Line best = null;
            foreach (var l in M.lines) if (t >= l.start - 0.05f && t < l.end && (best == null || l.start > best.start)) best = l;
            if (best == null) foreach (var l in M.lines) if (l.start >= t) { best = l; break; }
            return best;
        }

        /// <summary>End of a position edit, or NaN = she stays there (until "next_action" / "change" / none).</summary>
        float PlaceEnd(Ev e, float T, float b)
        {
            var uo = e.d.Get("until");
            if (uo is double ud) return Mathf.Max(T + b, M.ToTime((float)ud));
            string u = UntilOf(e);
            if (u == "line") { var L = LineCovering(T); return L != null ? Mathf.Max(T + b, L.end) : float.NaN; }
            if (u == "moment") return T + b + Mathf.Max(0, e.F("hold", 0));
            if (u == null && e.F("dur", 0) > 0) return T + e.F("dur", 0);
            return float.NaN;
        }

        static PoseData ParsePose(Ev e, List<string> warn)
        {
            var pd = new PoseData();
            string mode = e.S("mode", null);
            pd.add = e.d.B("add", false) || mode == "add" || mode == "additive";
            pd.manual = e.d.B("manual", false);
            bool any = false;
            foreach (var key in new[] { "joints", "bones" })
            {
                var jo = e.d.O(key);
                if (jo == null) continue;
                foreach (var kv in jo)
                {
                    int j = PoseJoints.Index(kv.Key);
                    var v = JsonExt.Floats(kv.Value);
                    if (j < 0 || v == null || v.Length < 3) { warn?.Add($"{e.T:0.0}s: pose: unknown joint \"{kv.Key}\""); continue; }
                    var r = new Vector3(Mathf.Clamp(v[0], -3.2f, 3.2f), Mathf.Clamp(v[1], -3.2f, 3.2f), Mathf.Clamp(v[2], -3.2f, 3.2f));
                    pd.Set(j, pd.add ? PoseJoints.FromEuler(r.x, r.y, r.z) : PoseJoints.FromAbs(j, r));
                    any = true;
                }
            }
            if (e.d.Get("sit") is string sitName)   // [sit styles] {"do":"pose","sit":"girl_1"}: a living ground-sit (SitStyles.cs)
            {
                int si = PolyCharacter.SitStyleIndex(sitName);
                if (si < 0) warn?.Add($"{e.T:0.0}s: pose: unknown sit style \"{sitName}\" (use: {PolyCharacter.SitStyleNames()})");
                else { pd.sit = si; pd.add = false; pd.manual = true; any = true; }
            }
            var h = e.d.Get("hand");
            if (h is string hs) { pd.handL = pd.handR = hs; any = true; }
            else if (h is Dictionary<string, object> ho) { pd.handL = ho.S("l", null); pd.handR = ho.S("r", null); any = true; }
            return any ? pd : null;
        }

        static bool IsHoldPose(Ev e)
        {
            if (!(e.d.Has("joints") || e.d.Has("bones") || e.d.Has("hand") || e.d.Has("sit"))) return false;
            var u = e.d.Get("until");
            if (u is double) return false;
            string us = UntilOf(e);
            return (us == null || us == "change" || us == "hold") && !(us == null && e.F("dur", 0) > 0);
        }

        void BuildPoseSpans(Track tr)
        {
            var c = tr.def;
            var mine = new List<Ev>();
            foreach (var e in M.events)
                if (e.kind == "pose" && (e.who == c.id || (e.who == null && tracks.Count == 1))) mine.Add(e);
            for (int i = 0; i < mine.Count; i++)
            {
                var e = mine[i];
                var data = ParsePose(e, Warnings);
                if (data == null) continue;
                var ps = new PoseSpan { ev = e, data = data, t0 = e.T, blend = Mathf.Clamp(e.F("blend", data.sit >= 0 ? 1.4f : 0.25f), 0.02f, data.sit >= 0 ? 4f : 2f), until = UntilOf(e) };
                var uo = e.d.Get("until");
                float dur = e.F("dur", 0);
                if (uo is double ud) ps.t1 = M.ToTime((float)ud);
                else switch (ps.until)
                    {
                        case "line": { var L = LineCovering(e.T); if (L != null) ps.t1 = L.end; else { ps.t1 = e.T + Mathf.Max(dur, 1f); Warnings.Add($"{e.T:0.0}s: pose until line: no line here"); } break; }
                        case "moment": ps.t1 = e.T + ps.blend + Mathf.Max(0, e.F("hold", 0)); break;
                        case "next_action": case "transition": case "next": ps.t1 = NextTransition(tr, e.T); break;
                        case "action":
                            {
                                ActSpan best = null;
                                foreach (var a in tr.acts) if (Mathf.Abs(a.t0 - e.T) < 0.08f || (e.T >= a.t0 && e.T < a.t1)) { if (best == null || Mathf.Abs(a.t0 - e.T) < Mathf.Abs(best.t0 - e.T)) best = a; }
                                if (best != null) { ps.t0 = best.t0; ps.t1 = best.t1; if (data.add && e.F("peak", 0) > 0) ps.peak = best.t0 + e.F("peak", 0); }
                                else ps.t1 = e.T + Mathf.Max(dur, 1f);
                                break;
                            }
                        default:
                            if (dur > 0) ps.t1 = e.T + dur;
                            else
                            {
                                ps.hold = true; ps.t1 = float.PositiveInfinity;
                                for (int k = i + 1; k < mine.Count; k++)
                                    if (mine[k].T > e.T + 0.01f && IsHoldPose(mine[k]) && ParsePose(mine[k], null) != null)
                                    { ps.t1 = mine[k].T + (data.add ? 0f : ps.blend); ps.hold = false; break; }
                            }
                            break;
                    }
                if (!ps.hold && ps.t1 < ps.t0 + 0.02f) ps.t1 = ps.t0 + 0.02f;
                tr.poses.Add(ps);
            }
            // [props] push: ual_push holds the hands at head height (pushing air over a chair) -> drop both arms onto the object
            foreach (var kv in charProp)
            {
                var pe = kv.Key; if (pe.who != c.id) continue;
                string ph = (pe.S("how", "push") ?? "push").ToLowerInvariant(); if (ph != "push") continue;
                float drop = pe.F("arm_drop", 1.15f); if (Mathf.Abs(drop) < .01f) continue;
                var pd = new PoseData { add = true };
                pd.Set(PoseJoints.Index("lSh"), PoseJoints.FromEuler(drop, 0, 0));
                pd.Set(PoseJoints.Index("rSh"), PoseJoints.FromEuler(drop, 0, 0));
                tr.poses.Add(new PoseSpan { ev = pe, data = pd, t0 = kv.Value.t, t1 = kv.Value.t + kv.Value.dur, blend = .3f });
            }
            tr.poses.Sort((a, b) => a.t0 != b.t0 ? a.t0.CompareTo(b.t0) : a.ev.order.CompareTo(b.ev.order));
        }

        static float PoseWeightAt(PoseSpan p, float t)
        {
            float b = Mathf.Max(0.001f, p.blend);
            if (t < p.t0 - b || t > p.t1) return 0;
            if (p.peak >= 0) // Polybox "add" + "until":"action": grows with the motion up to the fixed moment, eases out with the action
                return (t < p.peak ? Smooth((t - p.t0) / Mathf.Max(0.05f, p.peak - p.t0)) : 1) * Mathf.Clamp01((p.t1 - t) / Mathf.Min(0.3f, Mathf.Max(0.05f, p.t1 - p.peak)));
            float w = Smooth((t - p.t0 + b) / b);
            if (!p.hold && !float.IsInfinity(p.t1)) w *= Smooth((p.t1 - t) / b);
            return w;
        }

        /// <summary>When the character's next walk / turn / sit / stand / action / clip starts after t, or the action running at t ends.</summary>
        float NextTransition(Track tr, float t)
        {
            float best = float.PositiveInfinity;
            foreach (var sp in tr.spans) if (!sp.byPose && sp.t0 > t + 0.05f) { best = Mathf.Min(best, sp.t0); break; }
            foreach (var a in tr.acts)
            {
                if (a.t0 > t + 0.05f) best = Mathf.Min(best, a.t0);
                else if (t >= a.t0 && t < a.t1 - 0.05f) best = Mathf.Min(best, a.t1);
            }
            foreach (var h in tr.heads) if (h.t0 > t + 0.05f) best = Mathf.Min(best, h.t0);
            return best;
        }

        // ---- queries for the pose editor (Scripts/Edit) ----
        public class PoseSpanInfo
        {
            public int order; public string who, until; public float t0, t1, blend; public bool add, hold, manual, hasAt, hasJoints;
            public Dictionary<string, object> d;
        }

        public List<PoseSpanInfo> PoseSpans(string id = null)
        {
            var r = new List<PoseSpanInfo>();
            foreach (var tr in tracks)
            {
                if (id != null && tr.def.id != id) continue;
                var seen = new HashSet<int>();
                foreach (var ps in tr.poses)
                {
                    seen.Add(ps.ev.order);
                    r.Add(new PoseSpanInfo { order = ps.ev.order, who = tr.def.id, until = ps.until, t0 = ps.t0, t1 = ps.t1, blend = ps.blend, add = ps.data.add, hold = ps.hold,
                        manual = ps.ev.d.B("manual", false), hasAt = ps.ev.d.Has("at") || ps.ev.d.Has("facing"), hasJoints = ps.data.AnyJoint, d = ps.ev.d });
                }
                foreach (var sp in tr.spans) // position-only pose events
                    if (sp.byPose && sp.src != null && !seen.Contains(sp.src.order))
                    {
                        seen.Add(sp.src.order);
                        float b = Mathf.Clamp(sp.src.F("blend", 0.25f), 0.02f, 2f), te = PlaceEnd(sp.src, sp.src.T, b);
                        r.Add(new PoseSpanInfo { order = sp.src.order, who = tr.def.id, until = UntilOf(sp.src), t0 = sp.src.T, t1 = float.IsNaN(te) ? float.PositiveInfinity : te, blend = b,
                            hold = float.IsNaN(te), manual = sp.src.d.B("manual", false), hasAt = true, d = sp.src.d });
                    }
            }
            r.Sort((a, b) => a.t0.CompareTo(b.t0));
            return r;
        }

        public float NextTransition(string id, float t) => byId.TryGetValue(id ?? "", out var tr) ? NextTransition(tr, t) : float.PositiveInfinity;
        public PolyCharacter CharacterOf(string id) => id != null && byId.TryGetValue(id, out var tr) ? tr.ch : null;
        public string IdOf(PolyCharacter ch) { foreach (var tr in tracks) if (tr.ch == ch) return tr.def.id; return null; }
        public Line LineFor(float t) => M != null ? LineCovering(t) : null;

        /// <summary>Where a character's placement at t comes from: -1 = the cast entry (never moved yet), >= 0 = the Ev.order of the walk
        /// she arrived with (standing still after it), -2 = something else (turn, pose, slide back), -3 = sitting, -4 = walking.</summary>
        public int PlacementSource(string id, float t)
        {
            if (!byId.TryGetValue(id ?? "", out var tr)) return -2;
            var s = tr.spans[SpanIndex(tr, t)];
            if (s.kind == SpanKind.Sit) return -3;
            if (s.kind == SpanKind.Walk) return -4;
            if (s.initial) return -1;
            if (s.src != null && (s.src.kind == "walk" || s.src.kind == "run" || s.src.kind == "go")) return s.src.order;
            return -2;
        }

        // ---------------- evaluation ----------------
        int SpanIndex(Track tr, float t)
        {
            int i = 0;
            for (int k = 0; k < tr.spans.Count; k++) if (tr.spans[k].t0 <= t) i = k; else break;
            return i;
        }

        Vector3 PositionAt(Track tr, float t)
        {
            if (tr.spans.Count == 0) return tr.def != null ? tr.def.at : Vector3.zero; // track not built yet (targets another cast member)
            var s = tr.spans[SpanIndex(tr, t)];
            if (s.kind == SpanKind.Walk) return Vector3.Lerp(s.p0, s.p1, WalkU(s, t, WalkEases(tr)));
            return s.p0;
        }

        /// <summary>[walk ease] scoped to performer dolls (profile "perform": true): other walkers keep their constant-speed walk, so
        /// finished films render as before</summary>
        static bool WalkEases(Track tr) => tr != null && tr.ch != null && tr.ch.Perform;

        /// <summary>[walk ease] how far along its walk (0..1) a walker is at t: the root speeds up over the first step and slows into
        /// the stop (same start and arrival times, a little faster in between). At a constant speed into a dead stop the stand pose
        /// then pulled the head back 20 cm in .2 s (/pops: Pinky's walk-stop bounces, 11.8 cm hips / 23.6 cm head).</summary>
        static float WalkU(Span s, float t, bool ease)
        {
            if (!ease || s.t1 >= float.MaxValue / 2 || s.t1 <= s.t0) { float u0 = Mathf.InverseLerp(s.t0, s.t1, t); return s.glide ? Smooth(u0) : u0; }
            float D = s.t1 - s.t0, x = Mathf.Clamp(t - s.t0, 0f, D);
            if (s.glide) return Smooth(x / D);
            float ta = Mathf.Min(.30f, .25f * D), td = Mathf.Min(.45f, .30f * D);
            float v = 1f / (D - .5f * ta - .5f * td);
            if (x < ta) return v * x * x / (2f * ta);
            float ua = .5f * v * ta;
            if (x < D - td) return ua + v * (x - ta);
            float y = x - (D - td);
            return Mathf.Min(1f, ua + v * (D - td - ta) + v * (y - y * y / (2f * td)));
        }

        /// <summary>[walk ease] the walk clip's time: its steps follow the distance walked (they slow into the stop with the root,
        /// so the feet do not slide), and they stop with it.</summary>
        static float WalkClipTime(Span s, float t, bool ease)
        {
            if (!ease || s.t1 >= float.MaxValue / 2 || s.t1 <= s.t0 || s.glide) return (t - s.t0) * s.rate;
            return WalkU(s, t, true) * (s.t1 - s.t0) * s.rate;
        }

        static float Smooth(float x) { x = Mathf.Clamp01(x); return x * x * (3 - 2 * x); }

        /// <summary>Talk loudness 0..1 and how far into a line we are (presence 0..1 with soft edges).</summary>
        const float HandBlendTime = 0.18f; // [living hands]

        /// <summary>0..1 how much the narrator looks into the lens at t: eases in over .45 s from the line start (the shot cut
        /// lands .05 s before it), eases out over .5 s after the line. lineT = start of the line (or the last one, after it).</summary>
        static float LensLookWeight(Track tr, float t, out float lineT)
        {
            float w = 0; lineT = t;
            foreach (var l in tr.lines)
            {
                if (t < l.start || t > l.end + 0.5f) continue;
                float k = Mathf.Min(Smooth((t - l.start) / 0.45f), Smooth((l.end + 0.5f - t) / 0.5f));
                if (k > w) { w = k; lineT = l.start; }
            }
            return w;
        }
        static void TalkAt(Track tr, float t, out float talk, out float presence)
        {
            talk = 0; presence = 0;
            foreach (var l in tr.lines)
            {
                if (l.still) continue;   // [thought] no talking idle layer, no mouth
                if (t < l.start - 0.4f || t > l.end + 0.4f) continue;
                presence = Mathf.Max(presence, Mathf.Min(Smooth((t - l.start + 0.4f) / 0.6f), Smooth((l.end + 0.4f - t) / 0.6f)));
                if (t < l.start || t >= l.end) continue;
                if (l.voice != null) talk = l.voice.LoudnessAt(t - l.start);
                else
                {
                    foreach (var w in l.words)
                        if (t >= w.start && t < w.end) { talk = 0.35f + 0.3f * Mathf.Abs(Mathf.Sin((t - w.start) * 17f)); break; }
                }
            }
        }

        // layer for a span at time t
        ClipLayer BaseLayer(Track tr, Span s, float t, float w)
        {
            switch (s.kind)
            {
                case SpanKind.Walk: if (s.glide) goto default; return new ClipLayer(s.clip, WalkClipTime(s, t, WalkEases(tr)), w); // [scenes] glide = idle body
                case SpanKind.Sit: return new ClipLayer(s.clip, s.lie ? s.holdT : t, w);
                default: return new ClipLayer(tr.ch.IdleClip, t, w);   // [role clips] profile "clips"."idle" (block characters' preset)
            }
        }

        void RootAt(Track tr, Span s, float t, out Vector3 p, out float yaw)
        {
            RootRaw(tr, s, t, out p, out yaw);
            if (tr.clr != null && s.kind != SpanKind.Sit) { var o = tr.clr.At(t); p.x += o.x; p.z += o.y; } // [anticlip]
        }

        // ---------------- [anticlip] soft separation (World/Clearance.cs) ----------------
        float RadiusOf(Track tr) => tr.def.raw != null && tr.def.raw.Has("radius") ? Mathf.Clamp(tr.def.raw.F("radius", 0.25f), 0.05f, 1f) : (tr.ch != null && tr.ch.IsExtra ? 0.22f : 0.25f);
        // cast "calm": true = no talking arm gestures, and while seated her looks turn the head / neck only (torso stays square)
        /// <summary>[stand pose] cast "stand": "pose3" or a list [{"t": 0, "pose": "pose1"}, {"t": 6, "pose": "pose2"}] (last t <= now).</summary>
        static string StandPoseAt(Track tr, float t)
        {
            var v = tr.def.raw?.Get("stand");
            if (v is string sv) return sv;
            if (v is List<object> l)
            {
                string cur = null;
                foreach (var o in l)
                    if (o is Dictionary<string, object> d && d.Get("pose") is string p && d.F("t", 0f) <= t + 1e-4f) cur = p;
                return cur;
            }
            return null;
        }
        static bool Calm(Track tr) => tr.def.raw != null && tr.def.raw.Get("calm") is bool cb && cb;
        static bool Pinned(Track tr) => tr.def.raw != null && tr.def.raw.Get("anticlip") is bool b && !b;

        bool VisibleRaw(Track tr, float t)
        {
            bool v = !tr.def.hidden;
            foreach (var k in tr.vis) if (k.t <= t) v = k.v; else break;
            if (Stage != null && !Stage.CastIn(tr.def.id, t)) v = false;
            return v;
        }

        Vector3 FreeWalkTarget(Track tr, Ev e, float T, Vector3 to)
        {
            if (!Clear.on || Pinned(tr) || World == null) return to;
            int k = Stage != null ? Stage.IndexAt(T) : 0;
            if (!Clear.SceneOn(k)) return to;
            var obs = Clear.Obstacles(k, T, Stage?.Props);
            var f = Clearance.Free(obs, new Vector2(to.x, to.z), RadiusOf(tr), World.WalkArea, out var hit);
            float d = Vector2.Distance(f, new Vector2(to.x, to.z));
            if (d < 0.005f) return to;
            var nt = new Vector3(f.x, to.y, f.y);
            // a walk "to" a prop / landmark at a machine just stops at its edge; explicit coordinates inside something are reported
            if (d > Clear.warn && JsonExt.Vec(e.d.Get("to")).HasValue)
            {
                Warnings.Add($"[anticlip] {T:0.0}s {tr.def.id}: walk target [{to.x:0.00}, {to.z:0.00}] is inside {hit} - moved {d:0.00} m to [{nt.x:0.00}, {nt.z:0.00}]");
                ClipMoves.RemoveAll(m => m.who == tr.def.id && Mathf.Abs(m.t - T) < 0.01f);
                ClipMoves.Add(new Clearance.Move { t = T, who = tr.def.id, dist = d, what = "walk target inside " + hit, from = to, to = nt });
            }
            return nt;
        }

        /// <summary>[anticlip] Spans where two cast members are MEANT to touch (no separation between them, .3 s margin each
        /// side for the blend): {"do": "contact" | "hug" | "hold", "who": a, "with": b, "dur" | "until"} (default 3 s), and any
        /// other event that names a partner with "with" (e.g. a "play" of a paired clip; default 4 s).</summary>
        List<(string a, string b, float t0, float t1)> ScriptedContacts()
        {
            var l = new List<(string, string, float, float)>();
            foreach (var e in M.events)
            {
                string with = e.S("with"); if (string.IsNullOrEmpty(with) || string.IsNullOrEmpty(e.who)) continue;
                bool contact = e.kind == "contact" || e.kind == "hug" || e.kind == "hold";
                float until = e.d.Get("until") is string ? -1f : e.F("until", -1f), dur = e.F("dur", 0f);
                float t1 = until > e.T ? until : dur > 0 ? e.T + dur : e.T + (contact ? 3f : 4f);
                l.Add((e.who, with, e.T - 0.3f, t1 + 0.3f));
            }
            return l;
        }
        static bool InContact(List<(string a, string b, float t0, float t1)> l, string x, string y, float t)
        {
            foreach (var c in l) if (t >= c.t0 && t <= c.t1 && ((c.a == x && c.b == y) || (c.a == y && c.b == x))) return true;
            return false;
        }

        void BuildClearance()
        {
            foreach (var tr in tracks) tr.clr = null;
            if (!Clear.on || tracks.Count == 0) return;
            const float dt = Clearance.Dt;
            int n = Mathf.CeilToInt((Duration + 0.5f) / dt) + 1, T = tracks.Count;
            var raw = new Vector2[T][]; var bas = new Vector2[T][]; var pres = new bool[T][]; var why = new string[T][]; var scn = new int[n];
            var pos = new Vector2[T]; var b0 = new Vector2[T]; var rad = new float[T]; var fixd = new bool[T]; var act = new bool[T]; var hit = new string[T]; var hitM = new float[T];
            var yv = new float[T];   // floor height: only characters on the same floor push each other (vault7 has 4 stacked floors)
            for (int a = 0; a < T; a++) { raw[a] = new Vector2[n]; bas[a] = new Vector2[n]; pres[a] = new bool[n]; why[a] = new string[n]; }
            var contacts = ScriptedContacts();
            for (int i = 0; i < n; i++)
            {
                float t = i * dt;
                int k = Stage != null ? Stage.IndexAt(t) : 0; scn[i] = k;
                bool wOn = Clear.SceneOn(k), cOn = Clear.CharsOn(k);
                if (!wOn && !cOn) continue;
                Stage?.Focus(t);
                var walk = World != null ? World.WalkArea : new Rect(-50, -50, 100, 100);
                var obs = wOn ? Clear.Obstacles(k, t, Stage?.Props) : Clearance.None;
                for (int a = 0; a < T; a++)
                {
                    act[a] = false; var tr = tracks[a];
                    if (tr.spans.Count == 0 || !VisibleRaw(tr, t)) continue;
                    int si = SpanIndex(tr, t); var s = tr.spans[si];
                    bool seated = s.kind == SpanKind.Sit || (si > 0 && tr.spans[si - 1].kind == SpanKind.Sit && t - s.t0 < Mathf.Max(s.fade, 0.6f));
                    Vector3 p;
                    if (s.kind == SpanKind.Sit) p = s.p1; else RootRaw(tr, s, t, out p, out _);
                    pos[a] = b0[a] = new Vector2(p.x, p.z); yv[a] = p.y; rad[a] = RadiusOf(tr); fixd[a] = seated || Pinned(tr); act[a] = true; hit[a] = null; hitM[a] = 0;
                    pres[a][i] = true; bas[a][i] = b0[a];
                }
                for (int it = 0; it < 4; it++)
                {
                    bool moved = false;
                    for (int a = 0; a < T; a++)
                    {
                        if (!act[a] || fixd[a]) continue;
                        foreach (var b in obs)
                        {
                            var d = Clearance.Push(b, pos[a], rad[a]); float mm = d.sqrMagnitude;
                            if (mm < 1e-8f) continue;
                            pos[a] += d; moved = true; if (mm > hitM[a]) { hitM[a] = mm; hit[a] = b.name; }
                        }
                    }
                    if (cOn)
                        for (int a = 0; a < T; a++)
                        {
                            if (!act[a]) continue;
                            for (int c = a + 1; c < T; c++)
                            {
                                if (!act[c] || (fixd[a] && fixd[c])) continue;
                                if (Mathf.Abs(yv[a] - yv[c]) > 1.2f) continue;                                    // other floor
                                if (InContact(contacts, tracks[a].def.id, tracks[c].def.id, t)) continue;         // scripted hug / hand hold
                                var dv = pos[a] - pos[c]; float dist = dv.magnitude, min = rad[a] + rad[c] + Clear.gap;
                                if (dist >= min) continue;
                                var dir = dist > 1e-4f ? dv / dist : new Vector2(Mathf.Cos(a * 2.4f + c), Mathf.Sin(a * 2.4f + c)); // deterministic
                                float over = min - dist; moved = true;
                                float wa = fixd[a] ? 0 : fixd[c] ? 1 : 0.5f, wc = 1 - wa;
                                pos[a] += dir * over * wa; pos[c] -= dir * over * wc;
                                if (over * over > hitM[a] && wa > 0) { hitM[a] = over * over; hit[a] = tracks[c].def.id; }
                                if (over * over > hitM[c] && wc > 0) { hitM[c] = over * over; hit[c] = tracks[a].def.id; }
                            }
                        }
                    if (wOn) for (int a = 0; a < T; a++) if (act[a] && !fixd[a]) { pos[a].x = Mathf.Clamp(pos[a].x, walk.xMin, walk.xMax); pos[a].y = Mathf.Clamp(pos[a].y, walk.yMin, walk.yMax); }
                    if (!moved) break;
                }
                // stuck between two pieces of furniture (the pushes cancel): jump to the nearest free point
                for (int a = 0; a < T; a++)
                    if (act[a] && !fixd[a] && Clearance.Overlaps(obs, pos[a], rad[a]))
                    {
                        var q = Clearance.Escape(obs, pos[a], rad[a], walk);
                        if (hit[a] == null) foreach (var b in obs) if (Clearance.Push(b, pos[a], rad[a]).sqrMagnitude > 0.0004f) { hit[a] = b.name; break; }
                        pos[a] = q;
                    }
                for (int a = 0; a < T; a++) if (act[a]) { raw[a][i] = pos[a] - b0[a]; if (raw[a][i].sqrMagnitude > Clear.warn * Clear.warn) why[a][i] = hit[a]; }
            }
            int K = Mathf.RoundToInt(Clear.blend / dt), warned = 0, more = 0;
            for (int a = 0; a < T; a++)
            {
                bool any = false; foreach (var v in raw[a]) if (v.sqrMagnitude > 1e-6f) { any = true; break; }
                if (!any) continue;
                var sm = Clearance.Smooth(raw[a], scn, pres[a], K);
                tracks[a].clr = new Clearance.Offsets { dt = dt, v = sm };
                // one report per stretch moved more than "warn"
                for (int i = 0; i < n; i++)
                {
                    if (!pres[a][i] || sm[i].magnitude <= Clear.warn) continue;
                    int j = i, best = i; string what = null;
                    while (j < n && pres[a][j] && scn[j] == scn[i] && sm[j].magnitude > Clear.warn) { if (sm[j].magnitude > sm[best].magnitude) best = j; if (what == null) what = why[a][j]; j++; }
                    what = why[a][best] ?? what ?? "something";
                    var from = new Vector3(bas[a][best].x, 0, bas[a][best].y); var to = from + new Vector3(sm[best].x, 0, sm[best].y);
                    var id = tracks[a].def.id; float tt = best * dt;
                    ClipMoves.Add(new Clearance.Move { t = tt, who = id, dist = sm[best].magnitude, what = what, from = from, to = to });
                    if (warned < 40) { Warnings.Add($"[anticlip] {i * dt:0.0}-{j * dt:0.0}s {id}: pushed {sm[best].magnitude:0.00} m out of {what} (scripted [{from.x:0.00}, {from.z:0.00}] -> [{to.x:0.00}, {to.z:0.00}]); put the spot somewhere free"); warned++; }
                    else more++;
                    i = j;
                }
            }
            if (more > 0) Warnings.Add($"[anticlip] ... {more} more pushes > {Clear.warn:0.0} m (see the pose check)");
            Stage?.Focus(0);
        }

        void RootRaw(Track tr, Span s, float t, out Vector3 p, out float yaw)
        {
            switch (s.kind)
            {
                case SpanKind.Walk:
                    {
                        float u = WalkU(s, t, WalkEases(tr));   // [walk ease] performers: eased start and stop ([scenes] a zero-g drift eases in and out)
                        if (s.path != null) // [glb world] along the routed path; she looks a little ahead, so corners round off
                        {
                            float len = s.pathLen[s.pathLen.Length - 1], d = u * len;
                            p = PathAt(s, d);
                            var dv = PathAt(s, d + .35f) - PathAt(s, d - .35f);
                            float ky = Mathf.Abs(dv.x) + Mathf.Abs(dv.z) > 1e-3f ? Mathf.Atan2(dv.x, dv.z) * Mathf.Rad2Deg : s.yaw1;
                            float k0 = Smooth((t - s.t0) / 0.35f);
                            yaw = s.yaw0 + Mathf.DeltaAngle(s.yaw0, ky) * k0;
                            break;
                        }
                        p = Vector3.Lerp(s.p0, s.p1, u);
                        float k = Smooth((t - s.t0) / 0.35f);
                        yaw = s.yaw0 + Mathf.DeltaAngle(s.yaw0, s.yaw1) * k;
                        break;
                    }
                case SpanKind.Sit:
                    {
                        yaw = s.yaw0;
                        var off = tr.ch.HipsLocalOffset(s.clip, s.lie ? s.holdT : t);
                        var root = s.p1 - Quaternion.Euler(0, yaw, 0) * off;
                        if (s.lie) root = s.p1 - Vector3.up * (tr.ch.Height * 0.5f); // the tilt pivots at mid-body (PolyCharacter.Apply)
                        p = root;
                        break;
                    }
                default:
                    {
                        p = s.slide > 0 ? Vector3.Lerp(s.from, s.p0, Smooth((t - s.t0) / s.slide)) : s.p0; // [pose edit] slide
                        if (s.slideClip != null) // [mb sit] follow the clip's hips height
                        {
                            float h0 = tr.ch.HipsLocalOffset(s.slideClip, 0f).y, h1 = tr.ch.HipsLocalOffset(s.slideClip, s.slideEnd).y;
                            float ct = (t - s.t0) * s.slideRate;
                            float h = tr.ch.HipsLocalOffset(s.slideClip, Mathf.Clamp(ct, 0f, s.slideEnd)).y;
                            float u = Mathf.Abs(h1 - h0) > 1e-3f ? Mathf.Clamp01((h - h0) / (h1 - h0)) : Mathf.Clamp01(ct / Mathf.Max(0.05f, s.slideEnd));
                            p = Vector3.Lerp(s.from, s.p0, u);
                        }
                        float k = s.turnDur > 0 ? Smooth((t - s.t0) / s.turnDur) : 1;
                        yaw = s.yaw0 + Mathf.DeltaAngle(s.yaw0, s.yaw1) * k;
                        break;
                    }
            }
            if (s.kind != SpanKind.Sit && GlbWorld.Of(World) is VillageGlbWorld) p.y = 0f; // [village] places carry the hill height; the ground raycast below sets it (no double height)
            if (Stage != null) p.y += Stage.Lift(tr.def.id, t); // [scenes] zero-g: she floats above the platform
            if (tr.ch != null && tr.ch.IsHologram && s.kind != SpanKind.Sit) p.y += tr.ch.HoloLift(t); // [hologram] floats above the floor
            // [ride sea] cast "ride_sea": true = a swimmer rises and falls with the rocking sea (sandbox water.rock), like the props in "with"
            // [swim depth] cast "swim": true + "swim_depth": metres = over open water (no ground near the surface under him) the root
            // floats that far under the REST level of the sea, whatever hidden floor lies below (water at the shoulders is a matter
            // of body size). No floor ray there: a hidden floor that rides the sea gave last frame's height, so the body pumped up
            // and down against the float it held. A higher root set by the script (a lift out of the sea) wins, without a jump.
            bool swimming = false;
            if (tr.def.raw != null && tr.def.raw.Has("swim_depth") && tr.def.raw.Get("swim") is bool skb && skb && GlbWorld.Of(World) is SandboxWorld skw && skw.RestSea(p, out float seaRest))
            {
                float gy = p.y + skw.GroundOffset(p);
                if (gy < seaRest - .2f && p.y < seaRest - .2f) { swimming = true; p.y = Mathf.Max(p.y, seaRest - tr.def.raw.F("swim_depth", 1.5f)); }
            }
            // [ride prop] cast "ride_prop": {"id": "<build id>", "at": [x, y, z]} = the root stands on that point of the build (the build's
            // own frame), read live: feet stay on a boat's deck through every bob, lean and scripted move of the boat.
            bool onProp = false;
            if (tr.def.raw != null && tr.def.raw.O("ride_prop") is Dictionary<string, object> rpd && GlbWorld.Of(World) is SandboxWorld rpw)
            {
                var rpa = JsonExt.Floats(rpd.Get("at"));
                if (rpa != null && rpa.Length >= 3 && rpw.PropPoint(rpd.S("id", null), new Vector3(rpa[0], rpa[1], rpa[2]), t, out var rpp)) { p = rpp; onProp = true; }
            }
            if (!onProp && tr.def.raw != null && tr.def.raw.Get("ride_sea") is bool rsb && rsb && GlbWorld.Of(World) is SandboxWorld rsw) p += rsw.SeaOffset(p, t);   // full offset: stays with a riding barrel away from the pivot
            // a swimmer has no floor: the hidden swim floor may belong to a float that rides the sea, and the ray below then added
            // that float's height of the frame BEFORE on top of the swell (the body pumped up and down against the float it held)
            if (!onProp && !swimming && s.kind != SpanKind.Sit) { var gw = GlbWorld.Of(World); if (gw != null) p.y += gw.GroundOffset(p); } // [glb world] curbs
        }

        // [arm rest] light secondary motion ("weight" in the arms): each hand hangs on a damped spring (1.6 Hz, damping .35)
        // driven by the acceleration of a point beside the hips. Evaluated as a convolution of the spring's impulse response with
        // the body motion SAMPLED over the last .9 s (BodyRoot, no skeleton) -> a pure function of t: scrubbing, paused preview
        // and frame-by-frame export all give the same pose. Starts / stops of walks, turns, sit / stand make the hands trail and settle.
        const float LagDt = 1f / 30f; const int LagN = 27;
        static readonly float[] LagKernel = BuildLagKernel();
        static float[] BuildLagKernel()
        {
            var k = new float[LagN]; float w = 2f * Mathf.PI * 1.6f, z = 0.35f, wd = w * Mathf.Sqrt(1f - z * z);
            for (int i = 0; i < LagN; i++) { float tau = (i + 1) * LagDt; k[i] = Mathf.Exp(-z * w * tau) * Mathf.Sin(wd * tau) / wd * LagDt; }
            return k;
        }
        readonly Vector3[] lagQ = new Vector3[2 * (LagN + 2)];

        void ArmLag(Track tr, float t, out Vector3 lagL, out Vector3 lagR)
        {
            for (int i = 0; i < LagN + 2; i++)
            {
                BodyRoot(tr, Mathf.Max(0f, t - i * LagDt), out var p, out var yaw, out var hp);
                var r = Quaternion.Euler(0f, yaw, 0f);
                var c = new Vector3(p.x, hp.y, p.z);   // floor-plane motion of the root (no walk bob) + the hips height (sit / stand)
                lagQ[2 * i] = c + r * new Vector3(-0.2f, 0f, 0.03f);
                lagQ[2 * i + 1] = c + r * new Vector3(0.2f, 0f, 0.03f);
            }
            lagL = LagOf(0); lagR = LagOf(1);
        }

        Vector3 LagOf(int side)
        {
            Vector3 x = Vector3.zero; float inv = 1f / (LagDt * LagDt);
            for (int i = 1; i <= LagN; i++)
            {
                Vector3 acc = (lagQ[2 * (i - 1) + side] - 2f * lagQ[2 * i + side] + lagQ[2 * (i + 1) + side]) * inv;
                x -= acc * LagKernel[i - 1];
            }
            x.y *= 0.6f;
            x *= 0.6f;
            return Vector3.ClampMagnitude(x, 0.07f);
        }

        // [extras] soft physics for the cartoon extras: two damped springs (2.2 Hz / .3 = head, 3.4 Hz / .38 = hat, tie, squash)
        // driven by a point just in front of the hips, sampled every 1/30 s over the last .9 s (BodyRoot + the hips of running
        // actions such as a jump), convolved with each spring's impulse response. A jump of more than .35 m between two
        // samples (scene change / teleport) cuts the history there, so cuts never kick the springs.
        static readonly float[] SoftK1 = Kernel(2.2f, 0.3f), SoftK2 = Kernel(3.4f, 0.38f);
        static float[] Kernel(float hz, float z)
        {
            var k = new float[LagN]; float w = 2f * Mathf.PI * hz, wd = w * Mathf.Sqrt(1f - z * z);
            for (int i = 0; i < LagN; i++) { float tau = (i + 1) * LagDt; k[i] = Mathf.Exp(-z * w * tau) * Mathf.Sin(wd * tau) / wd * LagDt; }
            return k;
        }
        readonly Vector3[] softQ = new Vector3[LagN + 2];

        Vector3 HipsFull(Track tr, float t)
        {
            BodyRoot(tr, t, out var p, out var yaw, out var hips);
            var rot = Quaternion.Euler(0, yaw, 0);
            foreach (var a in tr.acts)
            {
                if (t < a.t0 || t > a.t1) continue;
                float w = a.W(t);
                if (w <= 0) continue;
                float lt = (t - a.t0) * a.speed; if (a.holdAt >= 0) lt = Mathf.Min(lt, a.holdAt);
                if (a.reverse) lt = Mathf.Max(0f, tr.ch.ClipDuration(a.clip) - lt);   // [reverse]
                hips = Vector3.Lerp(hips, p + rot * tr.ch.HipsLocalOffset(a.clip, lt) + Vector3.up * a.LiftAt(lt, tr.ch.ClipDuration(a.clip)), w);
            }
            return hips + rot * new Vector3(0, 0, 0.12f);
        }

        void SoftLag(Track tr, float t, CharState st)
        {
            int n = LagN + 2;
            for (int i = 0; i < n; i++)
            {
                softQ[i] = HipsFull(tr, Mathf.Max(0f, t - i * LagDt));
                if (i > 0 && (softQ[i] - softQ[i - 1]).sqrMagnitude > 0.35f * 0.35f) { for (int k = i; k < n; k++) softQ[k] = softQ[i - 1]; break; }
            }
            Vector3 a1 = Vector3.zero, a2 = Vector3.zero; float inv = 1f / (LagDt * LagDt);
            for (int i = 1; i <= LagN; i++)
            {
                Vector3 acc = (softQ[i - 1] - 2f * softQ[i] + softQ[i + 1]) * inv;
                a1 -= acc * SoftK1[i - 1]; a2 -= acc * SoftK2[i - 1];
            }
            st.softLag = Vector3.ClampMagnitude(a1, 0.12f); st.softLag2 = Vector3.ClampMagnitude(a2, 0.12f);
        }

        static uint ArmHash(uint h) { h ^= h << 13; h ^= h >> 17; h ^= h << 5; return h == 0 ? 0x9E3779B9u : h; }

        /// <summary>[arm rest] Which ArmPose row (Contracts) the hands follow at t: rest (row 0) between lines; while she
        /// speaks, a sequence seeded per line and cast id of gesture rows (hand in front, both hands, hands together, hand on
        /// the hip, the talking clip's own arm), 1.4-2.6 s each, never the same row twice in a row; blended over .55 s.
        /// Pure in t (export renders frame by frame).</summary>
        void ArmComboAt(Track tr, float t, out int cur, out int prev, out float blend)
        {
            cur = prev = 0; float tc = -99f;
            if (Calm(tr)) { blend = 1f; return; }
            if (tr.ch != null && tr.ch.Perform) { blend = 1f; return; }   // [perform] no random talking-hand rows: hands rest at her sides; "body" keys move them   // cast "calm": hands stay at rest while she talks (seated or standing; user 2026-11-03: standing gestures bent Corona's ribs)
            string id = tr.def.seed ?? tr.def.id ?? "";
            uint h0 = 2166136261u;
            for (int c = 0; c < id.Length; c++) { h0 ^= id[c]; h0 = unchecked(h0 * 16777619u); }
            int n = tr.lines.Count;
            for (int li = 0; li < n; li++)
            {
                var l = tr.lines[li];
                float a = l.start - 0.3f, e = l.end - 0.2f;
                if (a > t) break;
                uint h = ArmHash(h0 ^ unchecked((uint)(li * 7919 + 17)));
                float u = a; int row = cur; bool first = true;
                while (true)
                {
                    int pick;
                    int guard = 0;
                    do { h = ArmHash(h); pick = first ? 1 + (int)(h % (uint)(ArmPose.Count - 1)) : (int)(h % (uint)ArmPose.Count); } while (pick == row && ++guard < 8);
                    if (u > t) break;
                    prev = cur; cur = pick; tc = u; row = pick; first = false;
                    h = ArmHash(h);
                    float len = 1.4f + 1.2f * ((h % 1000u) / 1000f);
                    if (u + len > e - 0.9f) break;      // the last gesture holds to the end of the line (no tiny segments)
                    u += len;
                }
                // back to rest after the line, unless the next line starts right away
                float restT = l.end + 0.2f;
                float nextA = li + 1 < n ? tr.lines[li + 1].start - 0.3f : 1e9f;
                if (restT <= t && nextA - restT > 0.8f) { prev = cur; cur = 0; tc = restT; }
            }
            blend = Smooth((t - tc) / 0.55f);
        }

        void EvalTrack(Track tr, float t)
        {
            var st = tr.state;
            st.Clear();
            if (tr.spans == null || tr.spans.Count == 0) return; // cast member with no spans (e.g. only in scenes that never show)
            int i = SpanIndex(tr, t);
            if (i < 0 || i >= tr.spans.Count) i = Mathf.Clamp(i, 0, tr.spans.Count - 1);
            var s = tr.spans[i];

            TalkAt(tr, t, out float talk, out float presence);
            st.talk = talk;
            st.speaking = presence; // [living hands]

            // base pose (+ crossfade from the previous span)
            RootAt(tr, s, t, out var p, out var yaw);
            float wNew = 1;
            if (i > 0 && s.fade > 0 && t - s.t0 < s.fade)
            {
                var prev = tr.spans[i - 1];
                wNew = Smooth((t - s.t0) / s.fade);
                st.layers.Add(BaseLayer(tr, prev, t, 1));
                RootAt(tr, prev, Mathf.Min(t, prev.t1), out var pp, out var py);
                p = Vector3.Lerp(pp, p, wNew);
                yaw = py + Mathf.DeltaAngle(py, yaw) * wNew;
            }
            st.layers.Add(BaseLayer(tr, s, t, st.layers.Count == 0 ? 1 : wNew));
            // [arm rest] how much of the pose is the plain standing idle / the sitting idle (natural arm placement on top)
            float standW = s.kind == SpanKind.Stand ? (st.layers.Count > 1 ? wNew : 1) : 0;
            if (st.layers.Count > 1 && tr.spans[i - 1].kind == SpanKind.Stand) standW += 1 - wNew;
            float sitW = s.kind == SpanKind.Sit ? (st.layers.Count > 1 ? wNew : 1) : 0;
            if (st.layers.Count > 1 && tr.spans[i - 1].kind == SpanKind.Sit) sitW += 1 - wNew;
            if (s.lie) { sitW = 0; standW = st.layers.Count > 1 ? wNew : 1; } else if (st.layers.Count > 1 && tr.spans[i - 1].lie) sitW = wNew; // [glb world] lying: arms at her sides
            float walkW = s.kind == SpanKind.Walk ? (st.layers.Count > 1 ? wNew : 1) : 0;
            if (st.layers.Count > 1 && tr.spans[i - 1].kind == SpanKind.Walk) walkW += 1 - wNew;
            // [desk hands] wrists on the desk while seated with "hands_on" (eased with the span crossfade)
            float deskW = 0f; Span dsk = null;
            if (s.kind == SpanKind.Sit && s.hands) { deskW = st.layers.Count > 1 ? wNew : 1f; dsk = s; }
            else if (st.layers.Count > 1 && tr.spans[i - 1].kind == SpanKind.Sit && tr.spans[i - 1].hands) { deskW = 1f - wNew; dsk = tr.spans[i - 1]; }
            if (dsk != null) { st.deskAt = dsk.handsAt; st.deskLean = dsk.lean; st.deskOne = dsk.handsOne; }

            // [rbx seat] seated on a seat with a known floor (profile "seat"): weight follows the sit crossfade, in and out
            if (s.kind == SpanKind.Sit && !s.lie && !float.IsNaN(s.floorY)) { st.seatW = st.layers.Count > 1 ? wNew : 1f; st.seatFloorY = s.floorY; }
            else if (st.layers.Count > 1 && i > 0 && tr.spans[i - 1].kind == SpanKind.Sit && !tr.spans[i - 1].lie && !float.IsNaN(tr.spans[i - 1].floorY)) { st.seatW = 1f - wNew; st.seatFloorY = tr.spans[i - 1].floorY; }

            bool floating = Stage != null && Stage.FloatsAt(tr.def.id, t); // [scenes] zero-g in space
            if (floating) standW = sitW = walkW = 0; // the arms drift (float pose), no hanging-arm IK
            // talking idle on top while speaking (standing or sitting)
            // [perform] not for a STANDING performer: the talking clip stands wider and staggered (26 x 20 cm against 9 cm on the
            // idle), so the feet slid every time a line started or ended (judge); her body keys, speech beats and idle life act instead
            if (presence > 0 && s.kind != SpanKind.Walk && !floating && !s.lie && !(tr.ch.Perform && s.kind != SpanKind.Sit))
            {
                string tc = s.kind == SpanKind.Sit ? tr.ch.SitTalkClip : tr.ch.TalkClip;   // [talk clip] per character (profile)
                float tw = presence * (s.kind == SpanKind.Sit ? 0.8f : tr.ch.TalkWeight);
                if (tr.ch.HasClip(tc)) st.layers.Add(new ClipLayer(tc, t, tw)); // body / head life; the arms follow ArmComboAt
            }

            // actions
            float actLift = 0f;
            foreach (var a in tr.acts)
            {
                if (t < a.t0 || t > a.t1) continue;
                float w = a.W(t);
                if (w <= 0) continue;
                float lt = (t - a.t0) * a.speed; if (a.holdAt >= 0) lt = Mathf.Min(lt, a.holdAt);
                if (a.reverse) lt = Mathf.Max(0f, tr.ch.ClipDuration(a.clip) - lt);   // [reverse] opt-in: clip played backwards
                st.layers.Add(new ClipLayer(a.clip, lt, w));
                actLift += (a.LiftAt(lt, tr.ch.ClipDuration(a.clip)) + a.height) * w;
                standW *= 1 - w; sitW *= 1 - w; walkW *= 1 - w;
                string acl = a.clip ?? ""; if (!(acl.Contains("typing") || acl.Contains("sit"))) deskW *= 1 - w; // a gesture lifts the hands
            }
            st.deskW = Mathf.Clamp01(deskW);
            st.antic = tr.antic > 0f ? AnticAt(tr, t) * tr.antic : 0f;   // [feel]
            EvalReach(tr, t, st);   // [reach]
            EvalBody(tr, t, st);    // [perform] acting keys
            st.standPose = StandPoseAt(tr, t);   // [stand pose] cast "stand" (only characters whose profile has "stand" use it)
            st.headOnly = Calm(tr) && (s.kind == SpanKind.Sit || (i > 0 && tr.spans[i - 1].kind == SpanKind.Sit && wNew < 1f));
            if (!st.deskOne) sitW *= 1f - st.deskW;   // [desk hands] the hands are on the desk, not on the lap (one-hand: the left stays on the lap)
            st.armRest = Mathf.Clamp01(standW);
            // [toon arm rest] VRoid dolls: while the idle fades in or out against a walk / clip, the idle clip's own A-pose
            // showed through for a few frames (arms flick out to the sides; a held sword flicks up level). The arm rest now
            // stays nearly full until the idle is almost gone, so the arms go straight from "at the sides" to the new motion.
            if (tr.ch.ToonBody) st.armRest = 1f - Mathf.Pow(1f - st.armRest, 3f);
            st.armSit = Mathf.Clamp01(sitW);
            st.armWalk = Mathf.Clamp01(walkW);
            ArmComboAt(tr, t, out st.armCombo, out st.armComboPrev, out st.armComboBlend);
            if (st.armRest + st.armSit + st.armWalk > 0.001f) ArmLag(tr, t, out st.armLagL, out st.armLagR);

            // [perform] lunge (standing only): the first .25 m is the hips going over the front of the planted feet (Performer.cs
            // PerformTorso); only what is past that slides the whole body
            if (st.perfOn && Mathf.Abs(st.perf[11]) > .25f) p += Quaternion.Euler(0f, yaw, 0f) * Vector3.forward * (Mathf.Sign(st.perf[11]) * (Mathf.Abs(st.perf[11]) - .25f) * Mathf.Clamp01(standW + sitW * 0f));
            st.position = p + Vector3.up * actLift; st.yawDeg = yaw; tr.ch.SecFloorY = p.y;   // [sec chains] the real ground under a lifted body   // "lift" on a play: lying / getting-up clips off the floor
            // [swim] cast "swim": true = a body whose root is under a sandbox world's water has no floor: the ground clamp is off there (it
            // pushed the whole body up on every down-kick, so a swimmer bounced against the float he was holding)
            st.noClamp = tr.def.raw != null && tr.def.raw.Get("swim") is bool swb && swb && GlbWorld.Of(World) is SandboxWorld nsw && nsw.InWater(st.position, t);
            if (tr.def.raw != null && tr.def.raw.O("ride_prop") != null && GlbWorld.Of(World) is SandboxWorld) st.noClamp = true;   // [ride prop] the prop's point IS the floor (the clamp would chase last frame's deck)
            if (s.lie) st.tilt = Quaternion.Slerp(Quaternion.identity, Quaternion.Euler(-90f, 0f, 0f), i > 0 && s.fade > 0 ? wNew : 1f); // [glb world] on her back
            else if (i > 0 && tr.spans[i - 1].lie && s.fade > 0 && t - s.t0 < s.fade) st.tilt = Quaternion.Slerp(Quaternion.Euler(-90f, 0f, 0f), Quaternion.identity, wNew);
            if (floating) Stage.FloatState(tr.def.id, t, st); // [scenes] tilt, drift, relaxed floating limbs
            if (tr.ch.IsExtra) SoftLag(tr, t, st); // [extras] soft physics (pure in t)

            // [pose edit] script "pose" layers (on top of the clips; PolyCharacter.ApplyPoseLayers)
            string poseHandL = null, poseHandR = null;
            bool poseAny = tr.poses.Count > 0, poseOffs = poseAny && FluidFlag(tr, "offset_timing"), poseEase = poseAny && FluidFlag(tr, "easing"),
                poseAO = poseAny && FluidFlag(tr, "anticipation"), poseAsym = poseAny && FluidFlag(tr, "asymmetry"), poseFluid = poseOffs || poseEase || poseAO || poseAsym;
            foreach (var ps in tr.poses)
            {
                if (ps.ev.order == ExcludePoseOrder) continue;
                float w = PoseWeightAt(ps, t);
                float[] wj = poseFluid && ps.data.sit < 0 ? FluidPoseWeights(ps, t, ref w, poseOffs, poseEase, poseAO, poseAsym) : null;   // [fluid] joints arrive one after the other, each on its own curve
                if (w <= 0) continue;
                st.poses.Add(new PoseWeight(ps.data, w) { wj = wj });
                if (w > 0.5f) { if (ps.data.handL != null) poseHandL = ps.data.handL; if (ps.data.handR != null) poseHandR = ps.data.handR; }
            }

            // head nods / shakes
            foreach (var h in tr.heads)
            {
                if (t < h.t0 || t > h.t1) continue;
                float u = (t - h.t0) / (h.t1 - h.t0);
                float env = Mathf.Sin(u * Mathf.PI);
                float v = Mathf.Sin(u * Mathf.PI * 4) * env;
                if (h.shake) st.shake += v * 0.35f; else st.nod += Mathf.Max(0, v) * 0.3f;
            }
            TalkHead(tr, t, st);   // [talk head] no mouth: the head talks (Core/DirectorTalk.cs)
            EvalFluid(tr, s, i, t, st, floating);   // [fluid] turn lag + moving hold (Core/DirectorFluid.cs)

            // mood, hands, visibility
            {
                // explicit moods (script / mood events); [mood tags]: while a line runs (from .15 s before to .35 s after), the
                // latest emotion tag reached in it sets the face, unless a mood event happened inside the line after that tag
                st.mood = FaceMood(tr, t);
                {   // [blush overlay] eased from the previous level to each key's amount over its fade
                    float bl = 0f;
                    foreach (var bk in tr.blush) { if (bk.t > t) break; bl = Mathf.Lerp(bl, bk.v, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - bk.t) / bk.fade))); }
                    st.blush = bl;
                }
                {   // [mouth 2026-11-25] scripted mouth shapes (eating, a silent gasp): eased from key to key; chewing cycles on top
                    float mo = 0f; int msh = 0;
                    foreach (var mk in tr.mouthKeys)
                    {
                        if (mk.x > t) break;
                        float u = Mathf.Clamp01((t - mk.x) / Mathf.Max(.02f, mk.z)); u = u * u * (3f - 2f * u);
                        if (mk.y > 0.001f) msh = (int)mk.w;
                        mo = Mathf.Lerp(mo, mk.y, u);
                    }
                    float ch = 0f;
                    foreach (var ck in tr.chews)
                    {
                        if (t < ck.x || t > ck.y) continue;
                        float edge = Mathf.Clamp01((t - ck.x) / .2f) * Mathf.Clamp01((ck.y - t) / .25f);
                        float ph = (t - ck.x) * Mathf.Max(.2f, ck.z);
                        // one chew = the jaw drops a little (lips stay soft) and closes firm; a slower, smaller second beat every
                        // other cycle so it never reads as a metronome
                        float c = .5f - .5f * Mathf.Cos(ph * Mathf.PI * 2f);
                        c *= (Mathf.FloorToInt(ph) % 2 == 0) ? 1f : .7f;
                        ch = Mathf.Max(ch, c * Mathf.Clamp(ck.w, 0f, 2f) * edge);
                    }
                    st.mouthOpen = mo; st.mouthShape = msh; st.chew = ch;
                }
                // [eye transition] the face a moment ago (FaceFrames blinks between two different eye frames: old -> blink -> new)
                st.moodHalf = FaceMood(tr, t - FaceFrames.TransDur * 0.5f);
                st.moodPrev = FaceMood(tr, t - FaceFrames.TransDur);
                // ... and how long ago the body animation last changed (scripted action start / end, walk / stand / sit change)
                float since = 99f;
                foreach (var a in tr.acts)
                {
                    float d0 = t - a.t0; if (d0 >= 0 && d0 < since) since = d0;
                    if (a.t1 < 1e8f) { float d1 = t - a.t1; if (d1 >= 0 && d1 < since) since = d1; }
                }
                foreach (var sp in tr.spans)
                {
                    if (sp.initial || sp.t0 <= 0.01f) continue;
                    float d0 = t - sp.t0; if (d0 >= 0 && d0 < since) since = d0;
                }
                st.animSince = since;
            }
            // [living hands] remember the previous shape and blend into the new one over HandBlendTime
            {
                float tl = -99, trr = -99;
                foreach (var k in tr.hands)
                {
                    if (k.t > t) break;
                    if (k.v[0] != null && k.v[0] != st.handL) { st.handPrevL = st.handL; st.handL = k.v[0]; tl = k.t; }   // [perform] null = that hand unchanged
                    if (k.v[1] != null && k.v[1] != st.handR) { st.handPrevR = st.handR; st.handR = k.v[1]; trr = k.t; }
                }
                st.handBlendL = Smooth((t - tl) / HandBlendTime);
                st.handBlendR = Smooth((t - trr) / HandBlendTime);
            }
            if (poseHandL != null) st.handL = poseHandL;
            if (poseHandR != null) st.handR = poseHandR;
            foreach (var k in tr.vis) if (k.t <= t) st.visible = k.v;
            st.reveal = 1f;
            if (tr.ch != null && tr.ch.IsHologram)
            {
                // [holo reveal] a hologram builds up feet -> head over 1.3 s after "show" and dissolves head -> feet over 1.0 s
                // after "hide" (it stays drawn while it dissolves). Pure in t.
                bool vis = true, prev = true; float kt = -1f;
                foreach (var k in tr.vis) { if (k.t > t) break; prev = vis; vis = k.v; kt = k.t; }
                if (kt > 0f && vis && !prev) st.reveal = Smooth((t - kt) / 1.3f);
                else if (kt > 0f && !vis && prev) { float r = 1f - Smooth((t - kt) / 1.0f); if (r > 0f) { st.visible = true; st.reveal = r; } }
            }
            if (Stage != null && !Stage.CastIn(tr.def.id, t)) st.visible = false; // [scenes] not in the scene on screen

            // look target: script "look" wins; otherwise the narrator looks into the lens while talking
            object look = null; bool hasLook = false; float lookT = 0f; object prevLook = null; bool hasPrev = false;
            foreach (var k in tr.looks) if (k.t <= t) { if (hasLook) { prevLook = look; hasPrev = true; } look = k.v; hasLook = true; lookT = k.t; }
            Vector3? LookPoint(object lv)
            {
                if (lv == null) return null;
                if (lv is string ls && ls == "camera") return Rig != null ? Rig.PositionAt(t) : (Vector3?)null;
                if (!ResolveTarget(lv, t, tr, out var lp, out _)) return null;
                if (lv is string lid && byId.TryGetValue(lid, out var other)) lp = EyeEstimate(other, t);
                else if (lp.y < 0.01f) lp.y = 1.2f;
                return lp;
            }
            st.gazeAt = null;   // [eye gaze] the eyes go to the FINAL target at once (the head eases there on its own path)
            if (hasLook && look != null)
            {
                st.lookAt = LookPoint(look);
                st.gazeAt = st.lookAt;
                // [desk hands] seated at the desk: the head eases from the previous look target to the new one (no snap)
                if ((st.deskW > 0f || st.headOnly) && st.lookAt.HasValue && t - lookT < 0.75f)
                {
                    var pl = hasPrev ? LookPoint(prevLook) : null;
                    if (!pl.HasValue) { if (lookT - s.t0 > 0.2f) st.lookWeight = Smooth((t - lookT) / 0.75f); }   // first look: ease in (not when it starts with the seat)
                    else
                    {
                        // turn the gaze direction (not the point: a target behind her would swing through her head)
                        var eye = EyeEstimate(tr, t);
                        Vector3 d0 = pl.Value - eye, d1 = st.lookAt.Value - eye;
                        if (d0.sqrMagnitude > 1e-6f && d1.sqrMagnitude > 1e-6f)
                        {
                            float u = Smooth((t - lookT) / 0.75f);
                            var dv = Vector3.Slerp(d0.normalized, d1.normalized, u) * Mathf.Lerp(d0.magnitude, d1.magnitude, u);
                            st.lookAt = eye + dv;
                        }
                    }
                }
            }
            {   // [eye gaze] an eyes-only look written after the head's look leads the eyes there
                object ev = null; float evT = -1f;
                foreach (var k in tr.eyeLooks) if (k.t <= t) { ev = k.v; evT = k.t; }
                if (ev != null && (!hasLook || evT >= lookT)) { var gp = LookPoint(ev); if (gp.HasValue) st.gazeAt = gp; }
            }
            if (!hasLook && tr.def.narrator && Rig != null)
            {
                // The narrator looks into the lens while talking. Measured problem: she snapped to the OLD camera ~0.3 s before
                // each line (presence > .3 switched the look on instantly, at the camera of the previous shot, then the cut came).
                // Now: she eases into the look only once the line's own shot is up, looking at that shot's camera, and eases out after.
                float w = LensLookWeight(tr, t, out float lineT);
                if (w > 0.001f) { st.lookAt = Rig.PositionAt(Mathf.Max(t, lineT)); st.lookWeight = w; }
            }
            if (hasLook && FluidFlag(tr, "offset_timing")) FluidLook(tr, t, st, look, hasLook, lookT, prevLook, hasPrev, LookPoint);   // [fluid]
        }

        /// <summary>Approximate eye point at time t without posing the skeleton (used by the camera).</summary>
        public Vector3 EyeEstimate(string id, float t) => byId.TryGetValue(id, out var tr) ? EyeEstimate(tr, t) : Vector3.up * 1.6f;

        Vector3 EyeEstimate(Track tr, float t)
        {
            BodyRoot(tr, t, out var p, out var yaw, out var hips);
            var rot = Quaternion.Euler(0, yaw, 0);
            return hips + Vector3.up * (tr.ch.EyeAboveHips > 0 ? tr.ch.EyeAboveHips : 0.385f * tr.ch.Height) + rot * Vector3.forward * 0.05f; // [extras] big head: own eye height
        }

        /// <summary>Analytic root + hips at t with the same span crossfade as EvalTrack (sitting down / standing up blend over
        /// the span's fade), so the camera frames where the body really is, not where the next span will put it.</summary>
        void BodyRoot(Track tr, float t, out Vector3 p, out float yaw, out Vector3 hips)
        {
            int i = SpanIndex(tr, t); var s = tr.spans[i];
            RootAt(tr, s, t, out p, out yaw);
            hips = s.lie ? s.p1 : p + Quaternion.Euler(0, yaw, 0) * tr.ch.HipsLocalOffset(BaseLayer(tr, s, t, 1).clip, t);
            if (i > 0 && s.fade > 0 && t - s.t0 < s.fade)
            {
                var prev = tr.spans[i - 1]; float tp = Mathf.Min(t, prev.t1);
                float w = Smooth((t - s.t0) / s.fade);
                RootAt(tr, prev, tp, out var pp, out var py);
                var hp = pp + Quaternion.Euler(0, py, 0) * tr.ch.HipsLocalOffset(BaseLayer(tr, prev, t, 1).clip, t);
                p = Vector3.Lerp(pp, p, w); hips = Vector3.Lerp(hp, hips, w);
                yaw = py + Mathf.DeltaAngle(py, yaw) * w;
            }
        }

        public bool SubjectAt(string id, float t, out Vector3 eye, out Vector3 feet, out float yaw, out float height)
        {
            eye = feet = default; yaw = 0; height = 1.8f;
            if (id == null || !byId.TryGetValue(id, out var tr))
            {
                if (tracks.Count == 0) return false;
                tr = tracks[0];
            }
            var s = tr.spans[SpanIndex(tr, t)];
            RootAt(tr, s, t, out feet, out yaw);
            eye = EyeEstimate(tr, t);
            height = tr.ch.Height;
            return true;
        }

        // ---------------- camera helpers (CameraRig) ----------------
        /// <summary>Is this cast member walking / running at t?</summary>
        public bool WalkingAt(string id, float t) => id != null && byId.TryGetValue(id, out var tr) && tr.spans[SpanIndex(tr, t)].kind == SpanKind.Walk;

        /// <summary>Is an action / play clip (wave, point, dance...) running on this cast member around t (arms move out)?</summary>
        public bool ActingAt(string id, float t)
        {
            if (id == null || !byId.TryGetValue(id, out var tr)) return false;
            foreach (var a in tr.acts) if (t >= a.t0 - .2f && t <= a.t1 + .1f) return true;
            return false;
        }

        public bool HasCast(string id) => id != null && byId.ContainsKey(id);

        /// <summary>The face mood at t: explicit moods (script / mood events); [mood tags]: while a line runs (from .15 s before
        /// to .35 s after), the latest emotion tag reached in it sets the face, unless a mood event happened inside the line after that tag.</summary>
        static string FaceMood(Track tr, float t)
        {
            string baseMood = "neutral"; float baseT = -1e9f;
            foreach (var k in tr.moods) { if (k.t > t) break; baseMood = k.v; baseT = k.t; }
            string tagMood = null;
            foreach (var mt in tr.moodTags)
            {
                var l = mt.l; if (t < l.start - 0.15f || t > l.end + 0.35f) continue;
                float tt = Mathf.Lerp(l.start, l.end, mt.u) - 0.15f;
                if (tt <= t && tt >= baseT) tagMood = mt.mood;
            }
            return tagMood ?? baseMood;
        }

        /// <summary>[captions] The cast member's mood at t (mood events / cast mood), "neutral" when unknown.</summary>
        public string MoodAt(string id, float t)
        {
            if (id == null || !byId.TryGetValue(id, out var tr)) return "neutral";
            string m = "neutral";
            foreach (var k in tr.moods) if (k.t <= t) m = k.v;
            return m;
        }

        public bool VisibleAt(string id, float t)
        {
            if (id == null || !byId.TryGetValue(id, out var tr)) return false;
            bool v = true;
            foreach (var k in tr.vis) if (k.t <= t) v = k.v;
            if (Stage != null && !Stage.CastIn(id, t)) v = false; // [scenes]
            return v;
        }

        /// <summary>Analytic body at time t (no skeleton posing): feet (root), hips, eye point, facing (degrees), height.</summary>
        public bool BodyAt(string id, float t, out Vector3 feet, out Vector3 hips, out Vector3 eye, out float yaw, out float height)
        {
            feet = hips = eye = default; yaw = 0; height = 1.86f;
            if (id == null || !byId.TryGetValue(id, out var tr)) return false;
            BodyRoot(tr, t, out feet, out yaw, out hips);
            var rot = Quaternion.Euler(0, yaw, 0);
            eye = hips + Vector3.up * (tr.ch.EyeAboveHips > 0 ? tr.ch.EyeAboveHips : 0.35f * tr.ch.Height) + rot * Vector3.forward * 0.05f; // measured on Noa: eyes 1.67 m when standing (hips + .35 H)
            if (tr.ch.Perform)   // [perform] a lunge carries the face: ~.95 x the lunge along her facing, .2 x down (measured on Test 3)
            {
                float lg = PerformLungeEased(id, t);
                if (Mathf.Abs(lg) > 1e-3f) { float lh = tr.ch.Height / 1.7f; eye += rot * Vector3.forward * (.95f * lg * lh) - Vector3.up * (.2f * Mathf.Abs(lg) * lh); }
            }
            height = tr.ch.Height;
            { var sp = tr.spans[SpanIndex(tr, t)]; if (sp.lie) { float hd = tr.ch.EyeAboveHips > 0 ? tr.ch.EyeAboveHips : 0.35f * tr.ch.Height; eye = hips + rot * Vector3.back * hd + Vector3.up * 0.12f; } }   // lying: the eye is at the head end of the body (feet toward +yaw), not standing height above the hips
            return true;
        }

        /// <summary>Is this cast member in a lying span at t (face toward the ceiling)?</summary>
        public bool LyingAt(string id, float t) => id != null && byId.TryGetValue(id, out var tr) && tr.spans[SpanIndex(tr, t)].lie;

        /// <summary>Debug: scheduled actions and the clip layers / arm rest at time t for each cast member.</summary>
        public List<object> DebugInfo(float t)
        {
            var r = new List<object>();
            foreach (var tr in tracks)
            {
                EvalTrack(tr, t);
                var acts = new List<object>();
                foreach (var a in tr.acts) acts.Add($"{a.clip} {a.t0:0.00}-{a.t1:0.00} x{a.speed:0.##}");
                var layers = new List<object>();
                foreach (var l in tr.state.layers) layers.Add($"{l.clip} t={l.time:0.00} w={l.weight:0.00} known={tr.ch.HasClip(l.clip)}");
                var spans = new List<object>();
                foreach (var sp in tr.spans) spans.Add($"{sp.kind} {sp.t0:0.00} {sp.clip}");
                r.Add(new Dictionary<string, object> { { "id", tr.def.id }, { "acts", acts }, { "layers", layers }, { "spans", spans }, { "armRest", tr.state.armRest }, { "armSit", tr.state.armSit }, { "reachKeys", tr.reach.Count }, { "reachW", tr.state.reachW }, { "reachAt", tr.state.reachAt.ToString("F2") }, { "reachSide", tr.state.reachSide }, { "reachCalls", tr.ch.ReachCalls }, { "reachDbg", tr.ch.ReachDbg }, { "clips", tr.ch.ClipCount } });
            }
            return r;
        }

        public string FirstCastId => tracks.Count > 0 ? tracks[0].def.id : null;

        public Line LineAt(float t)
        {
            foreach (var l in M.lines) if (t >= l.start && t < l.end) return l;
            return null;
        }

        /// <summary>Set the whole scene to time t.</summary>
        // [perf] smoothed ms per part of Evaluate (GET /perf)
        public readonly Dictionary<string, float> PerfParts = new Dictionary<string, float>();
        void PerfAdd(string k, System.Diagnostics.Stopwatch sw)
        {
            float ms = (float)sw.Elapsed.TotalMilliseconds; sw.Restart();
            PerfParts[k] = PerfParts.TryGetValue(k, out var v) ? Mathf.Lerp(v, ms, 0.1f) : ms;
        }
        public void Evaluate(float t)
        {
            if (M == null) return;
            var psw = System.Diagnostics.Stopwatch.StartNew();   // [perf] breakdown for /perf
            Stage?.Apply(t); // [scenes] [props] the world of the scene at t, props, tide, transition overlay
            // camera first (uses analytic eye positions), so characters can look into the lens
            Rig?.Evaluate(t);
            PerfAdd("camera", psw);
            Stage?.Focus(t); // [scenes] the camera may have focused other times
            Stage?.ApplyAfterCamera(t); // [history] spin / glitch / rewind / slide transitions (camera + screen overlay)
            if (World != null && Rig != null) { SandboxWorld.CamT = t; World.OnCamera(Rig.Cam); } // [sandbox rock] a camera off the ship rides the sea
            // "anime stepping" (look slider twos): characters hold each pose for 2 or 3 frames of 24 (12 / 8 poses a second)
            // while the camera stays smooth — hides small in-between glitches, reads as a deliberate anime style
            float tc = t;
            int step = CurrentLook != null ? Mathf.RoundToInt(CurrentLook.twos) : 0;
            if (step > 0) { float rate = 24f / (step + 1); tc = Mathf.Floor(t * rate + 1e-4f) / rate; }
            PerfAdd("stage", psw);
            PolyCharacter.SwayTime = t;   // [soft sway] hair / cloth follow-through runs on the real time, not the held pose time
            // [reach grip] a hand that reaches FOR another cast member is posed after everyone else (it reads their pose of this frame)
            for (int pass = 0; pass < 2; pass++)
                foreach (var tr in tracks)
                {
                    bool dyn = false; foreach (var rk in tr.reach) if (rk.toWho != null) { dyn = true; break; }
                    if (!dyn) foreach (var rk in tr.reach2) if (rk.toWho != null) { dyn = true; break; }
                    if (dyn != (pass == 1)) continue;
                    EvalTrack(tr, tc);
                    PerfAdd("eval " + tr.def.id, psw);
                    tr.ch.Apply(tr.state, tc);
                    PerfAdd("apply " + tr.def.id, psw);
                }
            EvalJolts(tc);       // [jolt] sudden-beat wobble, before held items so they ride along
            EvalHandItems(tc);   // [hand items] glass / phone in a hand
            foreach (var twTr in tracks) if (twTr.ch != null) twTr.ch.SpreadForearmTwist();   // [forearm twist] after every arm pose of this frame
            EvalShadows(tc);     // [ashen] the shadow demon
            EvalSlashes(tc);     // [ashen] anime slash effect
            EvalHitFx(tc);       // [hitfx] anime impact
            EvalBurns(tc);       // [ashen] arm burn effect
            EvalFireballs(tc);   // [fireball] fireball effect
            EvalVideos(tc);      // [video] clips on screens / floating panels
            EvalCharLights(tc);  // [char lights] fill + rim on characters in dark scenes
            EvalAnime();         // [anime look] camera-side key light for "anime": true characters
            GlbWorld.Of(World)?.RenderFeed(); // [monitors] the live CCTV picture is drawn now (after poses / lights of this exact t), not by luck of the frame loop
            // shallow-focus target: the eyes of whoever is talking, else the nearest visible cast member
            if (Rig != null && tracks.Count > 0)
            {
                Vector3 cp = Rig.LastPosition; float best = float.MaxValue; Vector3 focus = cp + Vector3.forward * 2;
                foreach (var tr in tracks)
                {
                    if (!tr.state.visible) continue;
                    float d = Vector3.Distance(cp, tr.ch.HeadWorld) - (tr.state.talk > 0 || tr.state.speaking > 0.5f ? 100f : 0f);
                    if (d < best) { best = d; focus = tr.ch.HeadWorld; }
                }
                Looks.SetFocus(Vector3.Distance(cp, focus));
            }
            World?.Tick(t);
            if (Rig != null && tracks.Count > 0) // [glb world] the lamps around the camera, on the floor of who is on screen
            {
                float fy = Rig.LastPosition.y;
                foreach (var tr in tracks) if (tr.state.visible && tr.ch != null) { fy = tr.ch.HeadWorld.y; break; }
                GlbWorld.Of(World)?.PoolLamps(Rig.LastPosition, fy);
            }
            PerfAdd("world+lamps", psw);
            Looks.SetTime(t);

            // look / filter
            if (Volume != null) ApplyLookAt(t);

            // overlays
            if (Overlay != null)
            {
                CaptionPlan.Evaluate(t, Rig, Overlay, capGlyphs, capBars); // [captions]
                if (!PanelActive(t)) Bubbles.Evaluate(t, Rig, Overlay, capGlyphs);   // [bubbles] (none over a 2D cut-in: the 3D head is hidden)
                Overlay.SetCaptionGlyphs(capGlyphs, capBars, Bubbles.On ? Bubbles.CanvasSize : CaptionPlan.CanvasSize);
                Overlay.SetWatermark(M.watermark);
                string title = null, sub = null; float ta = 0;
                foreach (var e in titles)
                {
                    float d = e.F("dur", 2.5f);
                    if (t < e.T || t > e.T + d) continue;
                    ta = Mathf.Min(Smooth((t - e.T) / 0.3f), Smooth((e.T + d - t) / 0.3f));
                    title = e.S("text", ""); sub = e.S("sub", "");
                }
                Overlay.SetTitle(title, sub, ta);
                string lab = null; float la = 0;
                foreach (var e in labels)
                {
                    float d = e.F("dur", 1.6f);
                    if (t < e.T || t > e.T + d) continue;
                    la = Mathf.Min(Smooth((t - e.T) / 0.2f), Smooth((e.T + d - t) / 0.25f));
                    lab = e.S("text", "");
                }
                Overlay.SetLabel(lab, la);
                // [credit] {"do":"credit","t","dur","text","corner":"tl|tr|bl|br","size":42,"in":1.6,"out":2.6,"logo":"unity"}
                var crList = new List<OverlayUI.CreditDraw>();
                foreach (var e in credits)
                {
                    float d = Mathf.Max(0.5f, e.F("dur", 6f));
                    if (t < e.T || t > e.T + d) continue;
                    float fin = Mathf.Max(0.05f, e.F("in", 1.6f)), fout = Mathf.Max(0.05f, e.F("out", 2.6f));
                    float ca = Mathf.Min(Smooth((t - e.T) / fin), Smooth((e.T + d - t) / fout));
                    crList.Add(new OverlayUI.CreditDraw { text = e.S("text", ""), corner = e.S("corner", "tl"), size = e.F("size", 42f), alpha = ca, logo = e.S("logo", null), slot = crList.Count });
                }
                Overlay.SetCredits(crList);
                EvalPanels(t);   // [cut-in] full-frame 2D picture (DirectorPanels.cs), under captions / fade
                float fade = 0;
                foreach (var e in fades)
                {
                    if (e.T > t) break;
                    float d = Mathf.Max(0.01f, e.F("dur", 0.6f));
                    float u = Mathf.Clamp01((t - e.T) / d);
                    fade = e.S("dir", "out") == "in" ? 1 - u : u;
                }
                // automatic fade in at the very start — from half-dark, never pure black: a black first frame looked like a
                // broken preview at t = 0 and makes a bad video thumbnail
                if (t < 0.3f) fade = Mathf.Max(fade, 0.5f * (1 - t / 0.3f));
                Overlay.SetFade(fade);
            }
        }
    }
}
