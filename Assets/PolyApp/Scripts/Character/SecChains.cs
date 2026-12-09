// [sec chains] Real spring chains for VRoid dolls: skirt, hair, animal ears, tail.
// The bones are put back into the doll by tools/vroid-springs/build.py (names Sec_... / Opt_..., the VRM's own chains and
// skin weights). This moves them: each bone's tip is a point that wants to stay where the rest pose puts it (stiffness),
// is pulled down (gravity), keeps some of its motion (follow-through) and may not enter the body, the seat or the floor.
//   skirt: lies over the thighs when she sits, hangs past the knees, spreads on the seat, never goes through legs / floor
//   hair:  [hair v2] see below
//   ears, tail: springy, no gravity
// Time: steps of 1/60 s on an absolute grid while the time runs forward; after a jump (seek, frame grab) the chains are
// settled from the rest shape with damped steps, so a still frame is always the same picture.
// A doll without Sec_ / Opt_ bones: Build returns null and nothing changes.
//
// [hair v2] 2026-11-23, user: "the hair feels so flat instead of smooth, sometimes it gets inside the body, it moves like a
// straight line instead of how natural hair moves - make the fix the default and trash the older hair engine".
// The old hair (TRASH FOLDER/Assets/PolyApp/Scripts/Character/SecChains (old hair engine, before 2026-11-23).cs) gave every
// bone of a strand the same stiffness and heavy damping (a strand swung as one rigid rod) and only kept the bone TIPS out of
// a head ball, a neck, a chest and the upper arms (the middle of a long strand went through the body; nothing at the waist,
// hips, shoulders, forearms or hands). Now:
//   - graded strands: stiff and damped at the root, soft and free at the tip (t = position along the strand), so the tip
//     trails the root and the strand CURVES (an S-wave on a head turn), with follow-through and a soft settle;
//   - [v2.1] tuned by frequency like a pendulum (long hair ~1 Hz, short ~2.4 Hz at the tip), damping ratio 0.85: one
//     soft swing after a fast turn, no spring bounce (measured with /hairtrace: v2 was 4.8 Hz, 11 reversals);
//   - 2 sub-steps per 1/60 s (120 Hz): smoother and stable with the softer tips;
//   - each bone may bend only so far from its parent (28 deg at the root .. 50 deg at the tip): no kinks, no
//     strand flipping into the face, no candy-wrapper skin; [v2.1] long strands (>= 35 cm) 42 .. 72 deg: room to bend
//     on a fast spin instead of hitting the stop and springing back;
//   - air drag that grows with speed (fast tips are held back the way air holds real hair), so a quick turn makes the
//     strands trail in a curve instead of flying out as a flat straight sheet (V19 turn at 23.6 s, first try);
//   - drape: the lower strand wants its rest shape as seen from the HEAD, not only "carry on from the bone above" (a
//     strand a shoulder pushed sideways used to carry on straight out - the flat sheet at the V19 turn, 23.6 s);
//   - strands differ a little (stiffness / drag / weight +-20 % per strand, the breeze travels down each strand), so
//     the hair never moves as one solid block (user, same day: "it feels like a solid draft");
//   - a body part that pushes hair aside moves it but does not THROW it (the push is not turned into speed): an arm
//     swinging round in a turn no longer paddles the hair out horizontally;
//   - collisions on the tip AND the middle of every bone (a long segment can no longer cut through), against head, neck,
//     upper chest, chest / spine, hips, both shoulders, upper arms, forearms, hands and thighs; hair that already lies
//     inside a body part in the VRoid rest shape keeps that rest distance (it is not pushed out further);
//   - a faint breeze on the tips (deterministic in time) so standing hair is never frozen.
// >>> OWNER-APPROVED DEFAULT for every VRoid doll (2026-11-23). Do not retune per doll, do not use the old "hair" (shown
// amount) knob as a fix, do not bring back the old engine. Measure any change with /hairtrace (Review/HairTrace.cs) first. <<<
// Profile "chains" tuning (all optional): "hairStiff" (x, default 1), "hairGrav" (x, default 1), "hairLife" (breeze x,
// default 1, 0 = none), plus the old "bangs", "hair" (shown amount) and "colliders" (extra capsules).
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public class SecChains
    {
        const float H = 1f / 60f, MaxGap = 0.5f, HairAir = 5f, HairSlide = .85f, HairZeta = .85f; const int Settle = 40, HairSub = 2, HairSettle = 60;
        // [hair v2.2] owner: "her hair snaps violently when she moves suddenly, it should not snap like a solid object". A fast
        // body move (lunge, a start) left the long strands 30 cm behind the head in .13 s and threw them back (/hairtrace at the
        // lunge: tips 30 cm off, 250 cm/s, 4 snap frames). The hair now carries this share of the head's own TRAVEL each step
        // (the swing from turning the head and from gravity is solved as before), so it trails a sudden move instead of whipping.
        const float HairCarry = .6f, HairCarryRot = .5f;   // and half of the head's TURN (a fast turn whipped the tips 19 cm in a frame)
        // [hair v2.3] the part of the head's travel the hair is NOT carried by follows a SMOOTHED head (its speed eased over
        // HairCarryTau): a sudden lunge / stop no longer reaches the tips as one-frame acceleration spikes (Test 3 lunge: 18 snap
        // frames at 4.8 Hz), it reaches them as a quick, soft swing. The same total trail, only without the spike.
        const float HairCarryTau = .22f;   // (.12: the Test 3 lunge still rang at ~4 Hz in the head's frame)
        Vector3 hairHeadPrev, hairHeadVel; Quaternion hairHeadRotPrev = Quaternion.identity; bool hairHeadOk;
        /// <summary>[performer hair] set by PolyCharacter for performer dolls (profile "perform"): the hair's bend limit is inelastic.</summary>
        public bool InelasticLimit;
        public bool SoftLimbPush;   // [performer hair] arms / hands / thighs push the hair out over a few sub-steps (PushHair)
        public static float[] DiagPushLog; public static HashSet<Transform> DiagPushSet;   // diagnostics only: the largest push (cm) per hair capsule for one strand's bones
        public static bool DiagNoHairCollide;   // diagnostics only: /hairtrace?...&collide=0 turns hair collisions off for that run
        enum Kind { Skirt, Hair, Ear, Tail }
        class Bone
        {
            public Transform t; public Kind kind; public Vector3 tailLocal; public Quaternion restLocal;
            public float len, stiff, drag, grav, radius; public Vector3 cur, prev; public int depth;
            public bool pinned;   // [bangs] "bangs": 1 = the fringe keeps its VRoid rest shape exactly (no spring: it flickered while she talked)
            public Transform thighUp, thighLow;   // the thigh this skirt panel hangs from (null: it hangs from the hips)
            // [hair v2]
            public float tt, maxAng, life, phase;  // position along the strand 0 root .. 1 tip, bend limit (deg), breeze amount, breeze phase
            public float[] slack;                  // per static body part: how far the rest shape already lies inside it (m)
            public Vector3 shapeDir; public float shapeW;   // rest direction in the HEAD's frame + how much the bone wants it (drape)
        }
        readonly List<Bone> bones = new List<Bone>();
        Transform root, hips, head, neck, chest, lUp, lLow, lFoot, rUp, rLow, rFoot, lArm, lFore, rArm, rFore;
        Transform spine, chestMid, lSh, rSh, lHand, rHand;   // [hair v2]
        bool valid; long lastStep; float k = 1f, restHipH = .88f;
        // [doll tune] profile "chains" (opt-in, other dolls unchanged):
        //   "hair": 0..1   = how much of the solved hair motion is shown (0.7 = 30 % less swing and sag; 1 / absent = as before)
        //   "colliders": [{"bone": "UpperChest", "a": [side, up, fwd], "b": [side, up, fwd], "r": m}, ...]
        //                = extra capsules the HAIR stays out of (e.g. a bust the default chest capsule does not cover).
        //                Points in metres from the bone in the doll's rest frame (side = her right, up, fwd = the way she faces).
        float hairScale = 1f, hairStiff = 1f, hairGrav = 1f, hairLife = 1f;
        struct ExtraCap { public Transform t; public Vector3 a, b; public float r; }
        readonly List<ExtraCap> extraCaps = new List<ExtraCap>();
        public int Count => bones.Count;

        public static SecChains Build(IList<Transform> nodes, System.Func<string, Transform> find, Transform root, object profileCfg)
        {
            if (profileCfg is bool pb && !pb) return null;
            if (nodes == null) return null;
            var sc = new SecChains { root = root };
            foreach (var n in nodes)
            {
                if (n == null || !IsSec(n.name)) continue;
                Transform tail = null;
                for (int i = 0; i < n.childCount; i++) { var c = n.GetChild(i); if (IsSec(c.name)) { tail = c; break; } }
                if (tail == null) continue;   // a tip: it only marks where the last bone ends
                string u = n.name;
                Kind kd = u.Contains("Skirt") ? Kind.Skirt : u.Contains("Hair") ? Kind.Hair : u.Contains("Tail") ? Kind.Tail : Kind.Ear;
                int depth = 0; for (var p = n.parent; p != null && IsSec(p.name); p = p.parent) depth++;
                var b = new Bone { t = n, kind = kd, tailLocal = tail.localPosition, restLocal = n.localRotation, depth = depth };
                switch (kd)
                {
                    case Kind.Skirt: b.stiff = .10f; b.drag = .30f; b.grav = .0026f; b.radius = .02f; break;
                    case Kind.Hair: b.stiff = .09f; b.drag = .28f; b.grav = .0016f; b.radius = .012f; break;
                    case Kind.Tail: b.stiff = .22f; b.drag = .35f; b.grav = 0f; b.radius = .02f; break;
                    default: b.stiff = .30f; b.drag = .35f; b.grav = 0f; b.radius = .01f; break;
                }
                sc.bones.Add(b);
            }
            if (sc.bones.Count == 0) return null;
            sc.bones.Sort((a, b) => a.depth.CompareTo(b.depth));   // parents first
            sc.hips = find("Hips"); sc.head = find("Head");
            if (sc.hips) { float sy = sc.hips.lossyScale.y; var legL = find("LeftUpperLeg"); var kn = find("LeftLowerLeg"); var ft = find("LeftFoot");
                // standing hips height in model metres: hip joint drop + thigh + shin + ankle height
                if (legL && kn && ft && sy > 1e-6f) sc.restHipH = (-legL.localPosition.y + kn.localPosition.magnitude + ft.localPosition.magnitude) + .09f; } sc.neck = find("Neck"); sc.chest = find("UpperChest") ?? find("Chest");
            sc.lUp = find("LeftUpperLeg"); sc.lLow = find("LeftLowerLeg"); sc.lFoot = find("LeftFoot");
            sc.rUp = find("RightUpperLeg"); sc.rLow = find("RightLowerLeg"); sc.rFoot = find("RightFoot");
            sc.lArm = find("LeftUpperArm"); sc.lFore = find("LeftLowerArm"); sc.rArm = find("RightUpperArm"); sc.rFore = find("RightLowerArm");
            sc.spine = find("Spine"); sc.chestMid = find("Chest"); sc.lSh = find("LeftShoulder"); sc.rSh = find("RightShoulder");
            sc.lHand = find("LeftHand"); sc.rHand = find("RightHand");
            // [bangs] profile "chains": {"bangs": 0..1} (opt-in): hair chains that start in front of the head (the fringe) keep
            // their VRoid rest shape - stiffer, no gravity - so short bangs no longer sag into the forehead. 0 / absent = as before.
            float bangs = profileCfg is Dictionary<string, object> pc ? Mathf.Clamp01(pc.F("bangs", 0f)) : 0f;
            if (bangs > 0f && sc.head && root)
            {
                Vector3 fw = root.forward; float kk = sc.hips ? sc.hips.lossyScale.x : 1f; int nb = 0;
                foreach (var b in sc.bones)
                {
                    if (b.kind != Kind.Hair) continue;
                    var top = b.t; while (top.parent != null && IsSec(top.parent.name)) top = top.parent;
                    Vector3 rel = top.position - sc.head.position;
                    if (Vector3.Dot(rel, fw) < .035f * kk || Vector3.Dot(rel, Vector3.up) < -.02f * kk) continue;   // not in front of the forehead
                    b.stiff = Mathf.Lerp(b.stiff, .65f, bangs); b.grav *= 1f - bangs; b.pinned = bangs >= .999f; nb++;
                }
                Debug.Log("[PolyApp] [sec chains] bangs: " + nb + " fringe bones kept near their rest shape");
            }
            if (profileCfg is Dictionary<string, object> tc)
            {
                sc.hairScale = Mathf.Clamp01(tc.F("hair", 1f));
                sc.hairStiff = Mathf.Clamp(tc.F("hairStiff", 1f), .2f, 5f);
                sc.hairGrav = Mathf.Clamp(tc.F("hairGrav", 1f), 0f, 5f);
                sc.hairLife = Mathf.Clamp(tc.F("hairLife", 1f), 0f, 5f);
                var cl = tc.L("colliders");
                if (cl != null && root)
                {
                    float kk = sc.hips ? sc.hips.lossyScale.x : 1f;
                    foreach (var o in cl)
                    {
                        if (!(o is Dictionary<string, object> cd)) continue;
                        var bt = find(cd.S("bone", "UpperChest")); if (!bt) continue;
                        Vector3 W(List<object> v) { if (v == null || v.Count < 3) return bt.position;
                            float x = System.Convert.ToSingle(v[0]), y = System.Convert.ToSingle(v[1]), z = System.Convert.ToSingle(v[2]);
                            return bt.position + (root.right * x + root.up * y + root.forward * z) * kk; }
                        Vector3 wa = W(cd.L("a")), wb = cd.L("b") != null ? W(cd.L("b")) : wa;
                        sc.extraCaps.Add(new ExtraCap { t = bt, a = bt.InverseTransformPoint(wa), b = bt.InverseTransformPoint(wb), r = cd.F("r", .05f) });
                    }
                }
                if (sc.hairScale < 1f || sc.extraCaps.Count > 0)
                    Debug.Log("[PolyApp] [sec chains] doll tune: hair motion x" + sc.hairScale.ToString("0.00") + ", " + sc.extraCaps.Count + " extra hair collider(s)");
            }
            foreach (var b in sc.bones)
            {
                if (b.kind != Kind.Skirt) continue;
                var p = b.t.parent; while (p != null && IsSec(p.name)) p = p.parent;
                if (p == sc.lUp) { b.thighUp = sc.lUp; b.thighLow = sc.lLow; } else if (p == sc.rUp) { b.thighUp = sc.rUp; b.thighLow = sc.rLow; }
            }
            sc.InitHair();
            Debug.Log("[PolyApp] [sec chains] " + sc.bones.Count + " spring bones (skirt / hair / ears / tail), hair v2");
            return sc;
        }
        // [hair v2.1] length of the whole strand this bone belongs to (rest pose, world m)
        static float StrandLen(Bone b)
        {
            float L = 0f; var c = b.t;
            while (c.parent != null && IsSec(c.parent.name)) { L += (c.position - c.parent.position).magnitude; c = c.parent; }
            c = b.t;
            while (true)
            {
                Transform nx = null;
                for (int i = 0; i < c.childCount; i++) { var ch = c.GetChild(i); if (IsSec(ch.name)) { nx = ch; break; } }
                if (nx == null) break;
                L += (nx.position - c.position).magnitude; c = nx;
            }
            return L;
        }
        static float Hash01(string s, uint salt)
        {
            uint h = 2166136261u ^ (salt * 16777619u);
            for (int i = 0; i < s.Length; i++) { h ^= s[i]; h *= 16777619u; }
            return (h & 0xFFFF) / 65535f;
        }
        static bool IsSec(string n) => n != null && (n.StartsWith("Sec_", System.StringComparison.Ordinal) || n.StartsWith("Opt_", System.StringComparison.Ordinal));

        public void Reset() { valid = false; }

        // ---- [hair v2] per-bone strand data, measured once in the rest pose ----
        void InitHair()
        {
            k = hips ? hips.lossyScale.x : 1f;
            Colliders();
            int nh = 0;
            foreach (var b in bones)
            {
                if (b.kind != Kind.Hair) continue;
                nh++;
                // how many bones hang below this one (first Sec child chain)
                int below = 0; var c = b.t;
                while (true)
                {
                    Transform nx = null;
                    for (int i = 0; i < c.childCount; i++) { var ch = c.GetChild(i); if (IsSec(ch.name)) { nx = ch; break; } }
                    if (nx == null) break;
                    bool hasTail = false; for (int i = 0; i < nx.childCount; i++) if (IsSec(nx.GetChild(i).name)) { hasTail = true; break; }
                    if (!hasTail) break;
                    below++; c = nx;
                }
                int total = b.depth + below;
                b.tt = total > 0 ? b.depth / (float)total : 1f;
                if (b.pinned) continue;
                float bangsStiff = b.stiff > .2f ? Mathf.InverseLerp(.09f, .65f, b.stiff) : 0f;   // a partly held fringe stays stiffer
                // [hair v2.1] tuned by FREQUENCY, measured with /hairtrace (user: "her hair still snaps when she turns fast,
                // like a spring"). v2 had stiffness .12 -> .025 with damping .22 -> .10 per sub-step: a 49 cm strand swung at
                // 4.8 Hz and turned round 11-12 times after a fast turn (damping ratio ~0.35) = a spring. Real hair swings
                // like a pendulum: slow for long hair, a little quicker for short hair, and it does not bounce back. Now:
                // each bone gets a natural frequency (tip: 1.0 Hz for a strand >= 45 cm .. 2.4 Hz for <= 12 cm; root 2.5 x
                // that, max 4.5 Hz), stiffness = (2 pi f dt)^2, damping set for a damping ratio of 0.85 (one soft swing,
                // no bounce). Gravity grows with strand length squared (long hair hangs; short hair holds its shape - a
                // cantilever sags with length^3).
                float sL = StrandLen(b) / Mathf.Max(1e-4f, k);
                float fTip = Mathf.Lerp(2.4f, 1.0f, Mathf.InverseLerp(.12f, .45f, sL)), fRoot = Mathf.Min(4.5f, fTip * 2.2f);
                float wdt = 2f * Mathf.PI * Mathf.Lerp(fRoot, fTip, Mathf.Pow(b.tt, .6f)) * (H / HairSub);
                b.stiff = Mathf.Lerp(wdt * wdt * hairStiff, .5f, bangsStiff);
                // the part near the scalp is over-damped (ratio 1.3: it follows, never bounces), the tip 0.85 (one soft swing)
                b.drag = Mathf.Lerp(1f - Mathf.Exp(-2f * Mathf.Lerp(1.3f, HairZeta, b.tt) * wdt), .3f, bangsStiff);
                b.grav = Mathf.Lerp(.00015f, .00045f, b.tt) * Mathf.Clamp(sL * sL / (.45f * .45f), .08f, 1f) * hairGrav * (1f - bangsStiff);
                // per joint, vs the parent, by strand length (measured): LONG hair needs room to bend on a fast spin - a
                // tight limit (28-50 deg) made it hit the stop and spring back, a soft limit even more; SHORT strands keep
                // 28-50 (a fringe-side strand's skin squashed at 40-80)
                float longW = Mathf.InverseLerp(.20f, .35f, sL);
                b.maxAng = Mathf.Lerp(Mathf.Lerp(28f, 50f, b.tt), Mathf.Lerp(42f, 72f, b.tt), longW);
                b.life = b.tt * hairLife * (1f - bangsStiff);
                // strands are not one solid sheet: each strand gets its own stiffness / drag / weight (+-20 %, from its
                // name, so always the same) and the breeze travels down it (phase grows root -> tip)
                var top = b.t; while (top.parent != null && IsSec(top.parent.name)) top = top.parent;
                float sv = Hash01(top.name, 1) * 2f - 1f, sg = Hash01(top.name, 2) * 2f - 1f;
                b.stiff *= 1f + .22f * sv * (1f - bangsStiff); b.drag *= 1f - .15f * sv; b.grav *= 1f + .15f * sg;
                b.phase = Hash01(top.name, 3) * 6.283f + b.tt * 1.6f;
                // drape: besides "carry on from my parent", the lower strand also wants its rest shape as seen from the head.
                // Without it a strand that a shoulder pushed sideways carried on straight out (each bone continued its
                // parent): the flat horizontal sheet in the V19 turn. Hair hangs from the head, not from the bone above.
                if (head) { b.shapeDir = Quaternion.Inverse(head.rotation) * (ParentRot(b) * b.restLocal * b.tailLocal); b.shapeW = Mathf.Lerp(.15f, .65f, b.tt) * (1f - bangsStiff); }
                // rest-shape slack against the static body parts (hair that sits inside one at rest keeps that distance)
                b.slack = new float[StaticCaps];
                Vector3 hd = b.t.position, tp = hd + ParentRot(b) * b.restLocal * b.tailLocal, md = .5f * (hd + tp);
                float r = b.radius * k;
                for (int ci = 0; ci < StaticCaps && ci < hairCaps.Count; ci++)
                {
                    var cp = hairCaps[ci]; if (cp.r <= 0f) continue;
                    float need = cp.r + r;
                    b.slack[ci] = Mathf.Max(0f, Mathf.Max(need - CapDist(cp, tp), need - CapDist(cp, md)));
                }
            }
            if (nh > 0) Debug.Log("[PolyApp] [sec chains] hair v2: " + nh + " hair bones graded root -> tip, 120 Hz, body: head / neck / chest / spine / hips / shoulders / arms / hands / thighs");
        }

        // ---- colliders of this frame (world) ----
        struct Cap { public Vector3 a, b; public float r; }
        readonly List<Cap> legCaps = new List<Cap>(), bodyCaps = new List<Cap>(), hairCaps = new List<Cap>();
        const int StaticCaps = 7;   // hairCaps[0..6] = head, neck, upper chest, chest / spine, hips, left / right shoulder (rest slack kept)
        float floorY, seatY, seatW, skirtGrav = 1f; Vector3 hipFwd, hipPos; float kneeFwd;

        static float CapDist(Cap c, Vector3 p)
        {
            Vector3 ab = c.b - c.a; float l2 = ab.sqrMagnitude;
            float u = l2 > 1e-10f ? Mathf.Clamp01(Vector3.Dot(p - c.a, ab) / l2) : 0f;
            return (p - (c.a + ab * u)).magnitude;
        }

        void Colliders()
        {
            legCaps.Clear(); bodyCaps.Clear(); hairCaps.Clear();
            k = hips ? hips.lossyScale.x : 1f;
            floorY = !float.IsNaN(groundY) ? groundY : root ? root.position.y : 0f;
            // a standing skirt keeps its bell shape (weak gravity); once the body tips over (lying, flying, falling) the
            // petticoat cannot hold it against gravity any more: 3.5x, so it falls flat instead of standing up like a wheel
            skirtGrav = hips ? Mathf.Lerp(3.5f, 1f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.45f, .9f, hips.up.y))) : 1f;
            void C(List<Cap> l, Transform a, Transform b, float r) { if (a && b) l.Add(new Cap { a = a.position, b = b.position, r = r * k }); }
            C(legCaps, lUp, lLow, .080f); C(legCaps, rUp, rLow, .080f); C(legCaps, lLow, lFoot, .052f); C(legCaps, rLow, rFoot, .052f);
            if (hips) legCaps.Add(new Cap { a = hips.position, b = hips.position + hips.up * (.06f * k), r = .105f * k });
            if (head) bodyCaps.Add(new Cap { a = head.position + head.up * (.09f * k), b = head.position + head.up * (.10f * k), r = .092f * k });
            if (neck && head) bodyCaps.Add(new Cap { a = neck.position, b = head.position, r = .045f * k });
            if (chest) bodyCaps.Add(new Cap { a = chest.position - chest.up * (.06f * k), b = chest.position + chest.up * (.07f * k), r = .105f * k });
            C(bodyCaps, lArm, lFore, .045f); C(bodyCaps, rArm, rFore, .045f);
            for (int i = 0; i < extraCaps.Count; i++) { var e = extraCaps[i]; if (e.t) bodyCaps.Add(new Cap { a = e.t.TransformPoint(e.a), b = e.t.TransformPoint(e.b), r = e.r * k }); }
            // [hair v2] the hair's body: fixed order (0..6 keep their rest slack), a missing bone = an empty slot (r 0)
            void HC(Transform a, Vector3 pa, Transform b, Vector3 pb, float r) =>
                hairCaps.Add(a && b ? new Cap { a = pa, b = pb, r = r * k } : new Cap { r = 0f });
            HC(head, head ? head.position + head.up * (.09f * k) : default, head, head ? head.position + head.up * (.10f * k) : default, .092f);
            HC(neck, neck ? neck.position : default, head, head ? head.position : default, .046f);
            HC(chest, chest ? chest.position - chest.up * (.06f * k) : default, chest, chest ? chest.position + chest.up * (.07f * k) : default, .105f);
            Transform sp = spine ? spine : hips, ch = chestMid ? chestMid : chest;
            HC(sp, sp ? sp.position : default, ch, ch ? ch.position : default, .100f);
            HC(hips, hips ? hips.position - hips.up * (.03f * k) : default, sp, sp ? sp.position : default, .110f);
            HC(lSh, lSh ? lSh.position : default, lArm, lArm ? lArm.position : default, .050f);
            HC(rSh, rSh ? rSh.position : default, rArm, rArm ? rArm.position : default, .050f);
            // upper arms start 30 % down from the shoulder joint: the top of the shoulder is the (static, rest-slack)
            // shoulder capsule's. From the joint itself the arm capsule held short hair resting on the shoulder and pushed
            // it every step of a walk while the arm swung = jitter (measured on Pinky, /hairtrace, 2026-11-23)
            Vector3 ArmFrom(Transform u, Transform l) => Vector3.Lerp(u.position, l.position, .3f);
            HC(lArm, lArm && lFore ? ArmFrom(lArm, lFore) : default, lFore, lFore ? lFore.position : default, .046f);
            HC(rArm, rArm && rFore ? ArmFrom(rArm, rFore) : default, rFore, rFore ? rFore.position : default, .046f);
            HC(lFore, lFore ? lFore.position : default, lHand, lHand ? lHand.position : default, .038f);
            HC(rFore, rFore ? rFore.position : default, rHand, rHand ? rHand.position : default, .038f);
            Vector3 HandEnd(Transform f, Transform h) => h.position + (h.position - f.position).normalized * (.075f * k);
            HC(lHand, lHand ? lHand.position : default, lHand, lHand && lFore ? HandEnd(lFore, lHand) : default, .040f);
            HC(rHand, rHand ? rHand.position : default, rHand, rHand && rFore ? HandEnd(rFore, rHand) : default, .040f);
            HC(lUp, lUp ? lUp.position : default, lLow, lLow ? lLow.position : default, .078f);
            HC(rUp, rUp ? rUp.position : default, rLow, rLow ? rLow.position : default, .078f);
            for (int i = 0; i < extraCaps.Count; i++) { var e = extraCaps[i]; if (e.t) hairCaps.Add(new Cap { a = e.t.TransformPoint(e.a), b = e.t.TransformPoint(e.b), r = e.r * k }); }
            // sitting: the thighs are raised -> a seat under them, from the hips to just behind the knees
            seatW = 0f;
            if (hips && lUp && lLow && rUp && rLow)
            {
                float ang = .5f * (Vector3.Angle(lLow.position - lUp.position, Vector3.down) + Vector3.Angle(rLow.position - rUp.position, Vector3.down));
                seatW = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(40f, 70f, ang));
                // only when she is really sitting on something: hips clearly lower than standing (in the air - flying,
                // falling with the knees up - there is no seat, the skirt just hangs)
                seatW *= 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.80f, .92f, (hips.position.y - floorY) / Mathf.Max(.2f, restHipH * k)));
                seatY = Mathf.Min(lUp.position.y, rUp.position.y) - .085f * k;
                hipPos = hips.position; hipFwd = Vector3.ProjectOnPlane(.5f * (lLow.position + rLow.position) - hipPos, Vector3.up);
                kneeFwd = hipFwd.magnitude; hipFwd = kneeFwd > 1e-4f ? hipFwd / kneeFwd : hips.forward;
                // the lap: cloth spans from thigh to thigh, it does not drop into the gap between the legs. A bar down the
                // middle (hip joints' midpoint -> knees' midpoint) carries it while the knees are less than 40 cm apart.
                if (seatW > .3f && (lLow.position - rLow.position).magnitude < .40f * k)
                    legCaps.Add(new Cap { a = .5f * (lUp.position + rUp.position), b = .5f * (lLow.position + rLow.position), r = .080f * k });
            }
        }

        // skirt / ears / tail (unchanged from before hair v2)
        Vector3 Collide(Bone b, Vector3 p)
        {
            float r = b.radius * k;
            var caps = b.kind == Kind.Skirt ? legCaps : b.kind == Kind.Hair ? bodyCaps : null;
            // sitting: cloth that is under the thighs is SAT ON - it lies flat on the seat. Pushing it out of the thigh from
            // below squeezed it out sideways and the skirt bulged round the hips ("outfit bloated", user screenshot)
            bool satOn = false;
            if (b.kind == Kind.Skirt && seatW > .5f)
            {
                float f = Vector3.Dot(p - hipPos, hipFwd);
                satOn = f < kneeFwd - .06f * k && p.y < seatY + .085f * k;
            }
            if (caps != null && !satOn)
                for (int i = 0; i < caps.Count; i++)
                {
                    var c = caps[i]; Vector3 ab = c.b - c.a; float l2 = ab.sqrMagnitude;
                    float u = l2 > 1e-10f ? Mathf.Clamp01(Vector3.Dot(p - c.a, ab) / l2) : 0f;
                    Vector3 q = c.a + ab * u, d = p - q; float m = d.magnitude, need = c.r + r;
                    if (m < need) p = m > 1e-6f ? q + d * (need / m) : q + Vector3.up * need;
                }
            if (b.kind == Kind.Skirt && seatW > 0f)
            {
                float f = Vector3.Dot(p - hipPos, hipFwd);
                if (f < kneeFwd - .06f * k) { float y = seatY + r; if (p.y < y) p.y = Mathf.Lerp(p.y, y, seatW); }
            }
            if (b.kind == Kind.Skirt || b.kind == Kind.Hair) { float y = floorY + r; if (p.y < y) p.y = y; }
            return p;
        }

        // [hair v2] push a point out of the hair's body (rest slack kept for the static parts)
        Vector3 PushHair(Bone b, Vector3 p, float r)
        {
            for (int i = 0; i < hairCaps.Count; i++)
            {
                var c = hairCaps[i]; if (c.r <= 0f) continue;
                Vector3 ab = c.b - c.a; float l2 = ab.sqrMagnitude;
                float u = l2 > 1e-10f ? Mathf.Clamp01(Vector3.Dot(p - c.a, ab) / l2) : 0f;
                Vector3 q = c.a + ab * u, d = p - q; float m = d.magnitude;
                float need = c.r + r - (b.slack != null && i < b.slack.Length ? b.slack[i] : 0f);
                if (need <= 0f) continue;
                if (m < need)
                {
                    Vector3 np = m > 1e-6f ? q + d * (need / m) : q + Vector3.up * need;
                    // [performer hair] SoftLimbPush: an arm / hand / thigh (moving parts) moves the hair out over a few sub-steps
                    // (30 % of the depth each) instead of all at once: a forearm sweeping across her front teleported a strand out
                    // of it in one sub-step = a flick (Test 3 round 13, /hairtrace 35.92 s: acceleration 222 vs 12-28 for the rest)
                    // (the shoulders too, 5 / 6: they move with the arms - Pinky's left shoulder pushed a strand 5.6 cm in one step on his
                    // walk-in, the tip at 770 cm/s, /hairtrace pushlog round 14)
                    if (SoftLimbPush && i >= 5 && i < StaticCaps + 8) np = Vector3.Lerp(p, np, .12f);
                    if (DiagPushLog != null && b.t && DiagPushSet != null && DiagPushSet.Contains(b.t)) { float pd = (np - p).magnitude / k * 100f; if (i < DiagPushLog.Length && pd > DiagPushLog[i]) DiagPushLog[i] = pd; }
                    p = np;
                }
            }
            return p;
        }

        // [hair v2] tip and middle of the bone out of the body, length kept
        Vector3 CollideHair(Bone b, Vector3 head, Vector3 tip, float len)
        {
            float r = b.radius * k;
            for (int pass = 0; pass < 2; pass++)
            {
                tip = PushHair(b, tip, r);
                Vector3 mid = .5f * (head + tip), mid2 = PushHair(b, mid, r);
                if ((mid2 - mid).sqrMagnitude > 1e-12f) tip = head + (mid2 - head) * 2f;
                Vector3 d = tip - head; float m = d.magnitude; tip = m > 1e-6f ? head + d * (len / m) : tip;
            }
            float y = floorY + r; if (tip.y < y) tip.y = y;
            return tip;
        }

        Quaternion ParentRot(Bone b) => b.t.parent ? b.t.parent.rotation : Quaternion.identity;

        void StepOnce(float drag01)
        {
            // skirt / ears / tail: one step of 1/60 s (unchanged)
            for (int i = 0; i < bones.Count; i++)
            {
                var b = bones[i]; if (b.kind == Kind.Hair) continue;
                Quaternion pr = ParentRot(b) * b.restLocal; Vector3 head = b.t.position;
                Vector3 restDir = pr * b.tailLocal; float len = restDir.magnitude; if (len < 1e-6f) continue;
                Vector3 target = head + restDir;
                if (b.pinned) { b.t.localRotation = b.restLocal; b.prev = b.cur = target; continue; }
                float drag = Mathf.Max(b.drag, drag01);
                // a seated skirt goes limp: the thigh carries it, so it does not stand off the leg at its standing flare angle
                // (tried: laying the thigh panels along the thigh by force - it turned cloth inside out at the side. Limp + the
                // lap bar is the version that was looked at from above, the side and behind.)
                float stiff = b.kind == Kind.Skirt ? b.stiff * Mathf.Lerp(1f, .22f, seatW) : b.stiff;
                float gsc = b.kind == Kind.Skirt ? Mathf.Max(skirtGrav, Mathf.Lerp(1f, 3f, seatW)) : 1f;
                Vector3 next = b.cur + (b.cur - b.prev) * (1f - drag) + (target - b.cur) * stiff + Vector3.down * (b.grav * k * gsc);
                Vector3 d = next - head; float m = d.magnitude; next = m > 1e-6f ? head + d * (len / m) : target;
                next = Collide(b, next);
                d = next - head; m = d.magnitude; next = m > 1e-6f ? head + d * (len / m) : target;
                b.prev = b.cur; b.cur = next;
                b.t.rotation = Quaternion.FromToRotation(restDir, Shown(b, restDir, next - head)) * pr;
            }
            // [hair v2.2] the head's travel since the last step, part of it carried by every hair point (cur and prev alike: the
            // carried part adds no speed of its own)
            {
                Vector3 hp = this.head ? this.head.position : (root ? root.position : Vector3.zero);
                Quaternion hq = this.head ? this.head.rotation : (root ? root.rotation : Quaternion.identity);
                Vector3 dh = hairHeadOk ? hp - hairHeadPrev : Vector3.zero;
                // carried = all of the travel minus the share the hair simulates, and that share follows the smoothed head speed
                hairHeadVel += (dh / H - hairHeadVel) * (1f - Mathf.Exp(-H / HairCarryTau));
                Vector3 carry = dh - (1f - HairCarry) * H * hairHeadVel;
                Quaternion dq = hairHeadOk ? Quaternion.Slerp(Quaternion.identity, hq * Quaternion.Inverse(hairHeadRotPrev), HairCarryRot) : Quaternion.identity;
                hairHeadPrev = hp; hairHeadRotPrev = hq; hairHeadOk = true;
                if (drag01 <= 0f && (carry.sqrMagnitude > 1e-12f || Quaternion.Angle(dq, Quaternion.identity) > .01f))
                    for (int i = 0; i < bones.Count; i++)
                    {
                        var b = bones[i]; if (b.kind != Kind.Hair || b.pinned) continue;
                        b.cur = hp + dq * (b.cur + carry - hp); b.prev = hp + dq * (b.prev + carry - hp);
                    }
            }
            // [hair v2] two sub-steps of 1/120 s, parents first so each bone hangs from its parent's new tip
            for (int s = 0; s < HairSub; s++)
            {
                float tNow = stepTime + (s + 1) * (H / HairSub);
                Vector3 wx = root ? root.right : Vector3.right, wz = root ? root.forward : Vector3.forward;
                for (int i = 0; i < bones.Count; i++)
                {
                    var b = bones[i]; if (b.kind != Kind.Hair) continue;
                    Quaternion pr = ParentRot(b) * b.restLocal; Vector3 head = b.t.position;
                    Vector3 restDir = pr * b.tailLocal; float len = restDir.magnitude; if (len < 1e-6f) continue;
                    Vector3 target = head + restDir;
                    if (b.pinned) { b.t.localRotation = b.restLocal; b.prev = b.cur = target; continue; }
                    if (b.shapeW > 0f && this.head) target = head + Vector3.Slerp(restDir, this.head.rotation * b.shapeDir, b.shapeW);
                    float drag = Mathf.Max(b.drag, drag01);
                    Vector3 breeze = Vector3.zero;
                    if (b.life > 0f && drag01 <= 0f)
                    {
                        float w1 = Mathf.Sin(tNow * 1.3f + b.phase) + .5f * Mathf.Sin(tNow * 2.9f + b.phase * 1.7f);
                        float w2 = Mathf.Sin(tNow * 1.1f + b.phase * 2.3f + 1.2f);
                        breeze = (wx * w1 + wz * (.6f * w2)) * (.000045f * k * b.life);
                    }
                    // follow-through, then air drag that grows with speed (m per sub-step, scale-free): slow sway keeps its
                    // swing, a fast whip is held back so the strand trails in a curve instead of flying out straight
                    Vector3 vel = (b.cur - b.prev) * (1f - drag);
                    float vs = vel.magnitude / k; if (vs > 1e-7f) vel /= 1f + HairAir * vs;
                    Vector3 next = b.cur + vel + (target - b.cur) * b.stiff + Vector3.down * (b.grav * k) + breeze;
                    Vector3 d = next - head; float m = d.magnitude; next = m > 1e-6f ? head + d * (len / m) : target;
                    // bend limit vs the parent (no kinks, no flips)
                    // [performer hair] InelasticLimit: the limit's push is not kept as speed (like a body push): kept, a strand
                    // bounced off its limit every sub-step - Pinky's short hair buzzed at 10-18 Hz for ~1.5 s after a walk start
                    Vector3 freeL = next;
                    float ang = Vector3.Angle(restDir, next - head);
                    if (ang > b.maxAng) next = head + Vector3.Slerp(restDir / len, (next - head).normalized, b.maxAng / ang) * len;
                    Vector3 free = InelasticLimit ? freeL : next;
                    if (!DiagNoHairCollide) next = CollideHair(b, head, next, len);
                    // a body part moves the hair aside but does not throw it: most of the push is not kept as speed
                    b.prev = b.cur + (next - free) * HairSlide; b.cur = next;
                    b.t.rotation = Quaternion.FromToRotation(restDir, Shown(b, restDir, next - head)) * pr;
                }
            }
        }

        float groundY = float.NaN, stepTime;
        public void Step(float t, float ground = float.NaN)
        {
            if (bones.Count == 0) return;
            groundY = ground;
            Colliders();
            // [performer hair] frame times that are whole steps (t = n / 60, n / 30) land a hair under the step in float (46.99999):
            // the step count then went 0, 2, 0, 2 ... and the hair stood still and caught up on alternate frames - in the head's
            // frame a 15-18 Hz zigzag (Pinky's walk, judge round 11). A small tolerance keeps it 1, 1, 1 (performer dolls only)
            long target = (long)System.Math.Floor(t / H + (InelasticLimit ? 1e-3 : 0.0));
            if (!valid || target < lastStep || (target - lastStep) * H > MaxGap)
            {
                // a jump: start from the rest shape and let it settle (always the same result for the same pose)
                for (int i = 0; i < bones.Count; i++) { var b = bones[i]; b.t.localRotation = b.restLocal; }
                for (int i = 0; i < bones.Count; i++) { var b = bones[i]; b.cur = b.prev = b.t.position + ParentRot(b) * b.restLocal * b.tailLocal; }
                stepTime = target * H;
                for (int s = 0; s < Mathf.Max(Settle, HairSettle); s++) StepOnce(s < Settle ? .6f : .45f);
                for (int i = 0; i < bones.Count; i++) bones[i].prev = bones[i].cur;
                hairHeadPrev = this.head ? this.head.position : (root ? root.position : Vector3.zero); hairHeadRotPrev = this.head ? this.head.rotation : Quaternion.identity; hairHeadOk = true; hairHeadVel = Vector3.zero;
                lastStep = target; valid = true; return;
            }
            int steps = Mathf.Min((int)(target - lastStep), 8);
            if (steps <= 0) { Hold(); return; }
            for (int s = 0; s < steps; s++) { stepTime = (target - steps + s) * H; StepOnce(0f); }
            lastStep = target;
        }

        // same time step again (a second Apply in one frame): keep the solved shape on the freshly posed body
        void Hold()
        {
            for (int i = 0; i < bones.Count; i++)
            {
                var b = bones[i]; if (b.pinned) { b.t.localRotation = b.restLocal; continue; }
                Quaternion pr = ParentRot(b) * b.restLocal; Vector3 head = b.t.position;
                Vector3 restDir = pr * b.tailLocal; Vector3 d = b.cur - head; if (d.sqrMagnitude < 1e-10f || restDir.sqrMagnitude < 1e-10f) continue;
                b.t.rotation = Quaternion.FromToRotation(restDir, Shown(b, restDir, d)) * pr;
            }
        }

        // [doll tune] "hair" < 1: the hair is drawn that much of the way from its rest direction to the solved one (the
        // simulation itself runs in full, so the motion keeps its timing; only the swing / sag is smaller)
        Vector3 Shown(Bone b, Vector3 restDir, Vector3 solved)
        {
            if (b.kind != Kind.Hair || hairScale >= .999f) return solved;
            return Vector3.Slerp(restDir.normalized, solved.normalized, hairScale) * solved.magnitude;
        }
    }
}
