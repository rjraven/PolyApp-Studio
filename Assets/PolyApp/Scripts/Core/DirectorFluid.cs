// [fluid] Fluid, not robotic: the body-wide half of the natural-motion rules (the hand half is "[reach natural]").
// Animation practice (guide section 9, [F1][F2][F3], Williams "The Animator's Survival Kit": overlap, spacing,
// anticipation, follow-through, moving holds, arcs): parts never start / arrive on the same frame, no move is linear,
// and nothing is ever frozen.
//
// ON by default for VRoid dolls (materials on PolyApp/CharacterToon); every other character is unchanged unless the
// script asks. Script top switches:
//   "fluid": true | false      all of it, for every character in the script
//   "offset_timing": false     1. pose joints one after the other; turn: hips lead, chest and head follow; look travels
//   "easing": false            2. pose joints leave fast and settle softly, each body part on its own curve
//   "anticipation": false      3. a small opposite move before a pose / turn, a small overshoot after it
//   "alive_holds": false       4. breathing, weight shift over planted feet, head drift
//   "asymmetry": false         5. a two-arm pose: one arm 0.07 s later and 3.5 % smaller
//   "weight": false            6. a turn is stepped (feet planted, one lifts after the other, hips over the standing foot,
//                                 a small dip); sitting down and stopping a walk compress and recover
//   "arcs": false              7. the head dips through a look change instead of sliding level
//
// 1. pose  - hips, spine, chest, collarbones, upper arms, forearms, hands, neck, head: 0.04 s per link, measured from the
//            first joint the key uses (a key keeps its time); a blend shorter than 0.25 s is staggered less.
//    turn  - the chest follows the hips 0.07 s later, the head another 0.05 s (a head with a look target stays on it).
//    look  - a blink, the head goes first (fast out, soft landing), the chest follows 0.09 s later and slower; a
//            released look eases back.
// 3. pose  - up to 10 % the other way over the 0.16 s before the blend, up to 5 % past the pose and back in 0.3 s (only
//            joints that move more than 12 / 20 deg, only blends of 0.15 s or longer).
//    turn  - the chest winds 12 % the other way before the hips start and swings about 2 deg past at the end.
// Everything is a pure function of t (the same frame always looks the same).
using System;
using UnityEngine;

namespace PolyApp
{
    public partial class Director
    {
        /// <summary>[exaggerate] 2026-11-23 owner asked for "cartoon exaggeration": script top "exaggerate": 0..3 scales the
        /// anticipation, overshoot, turn wind-up / follow-through, step lift / hip dip and the stop-settle (1 = as before).</summary>
        float FluidExag()
        {
            var r = M != null ? M.raw : null;
            return r != null && r.ContainsKey("exaggerate") ? Mathf.Clamp(r.F("exaggerate", 1f), 0f, 3f) : 1f;
        }

        bool FluidFlag(Track tr, string key)
        {
            var r = M != null ? M.raw : null;
            if (r != null && r.Get(key) is bool b) return b;
            if (r != null && r.Get("fluid") is bool f) return f;
            return tr.ch != null && tr.ch.FluidToon;
        }

        // seconds after the hips, by PoseJoints index
        static readonly float[] FluidDelay =
        {
            0f, .04f, .08f, .17f, .21f,          // hips spine chest neck head
            .14f, .14f, .18f, .18f, .22f, .22f,  // upper arms, forearms, hands
            0f, 0f, .03f, .03f, .06f, .06f,      // hips, knees, ankles
            .11f, .11f                           // collarbones
        };
        // ease power by PoseJoints index (1 = plain smoothstep; larger = leaves faster, settles longer)
        static readonly float[] FluidPower =
        {
            1.25f, 1.25f, 1.3f, 1.4f, 1.55f,
            1.5f, 1.5f, 1.65f, 1.65f, 1.8f, 1.8f,
            1.25f, 1.25f, 1.25f, 1.25f, 1.25f, 1.25f,
            1.4f, 1.4f
        };

        /// <summary>PoseWeightAt with an own ease power, a dip before the blend (antic) and a bump after it (over).</summary>
        static float FluidPoseW(PoseSpan p, float t, float pw, float over, float antic)
        {
            if (p.peak >= 0) return PoseWeightAt(p, t);
            float b = Mathf.Max(.001f, p.blend), a0 = p.t0 - b;
            if (t > p.t1) return 0f;
            if (t < a0)
            {
                float ad = .16f; if (antic <= 0f || t <= a0 - ad) return 0f;
                float sn = Mathf.Sin(Mathf.PI * (t - (a0 - ad)) / ad); return -antic * sn * sn;
            }
            float w;
            if (t >= p.t0) { float v = (t - p.t0) / .30f; w = 1f + (over > 0f && v < 1f ? over * Mathf.Sin(Mathf.PI * v) * (1f - v) : 0f); }
            else w = 1f - Mathf.Pow(1f - Smooth((t - a0) / b), pw);
            if (!p.hold && !float.IsInfinity(p.t1)) w *= Mathf.Pow(Smooth((p.t1 - t) / b), pw);
            return w;
        }

        /// <summary>Per-joint weights of a pose span at t (null = nothing of it shows). w = the largest of them.</summary>
        float[] FluidPoseWeights(PoseSpan ps, float t, ref float w, bool offs, bool ease, bool ao, bool asym)
        {
            var d = ps.data;
            float min = 9f; for (int j = 0; j < PoseJoints.Count; j++) if (d.has[j]) min = Mathf.Min(min, FluidDelay[j]);
            if (min > 8f) return null;
            float k = Mathf.Clamp01(ps.blend / .25f); bool big = ps.blend >= .15f;
            int late = -1;   // the arm that comes second in a two-arm pose (0 = left)
            if (asym && ((d.has[PoseJoints.LSh] && d.has[PoseJoints.RSh]) || (d.has[PoseJoints.LEl] && d.has[PoseJoints.REl])
                      || (d.has[PoseJoints.LWr] && d.has[PoseJoints.RWr]) || (d.has[PoseJoints.LCl] && d.has[PoseJoints.RCl]))) late = ps.ev.order & 1;
            if (ps.wj == null) ps.wj = new float[PoseJoints.Count];
            float max = 0f; bool any = false;
            for (int j = 0; j < PoseJoints.Count; j++)
            {
                float v = 0f;
                if (d.has[j])
                {
                    bool arm = (j >= PoseJoints.LSh && j <= PoseJoints.RWr) || j == PoseJoints.LCl || j == PoseJoints.RCl;
                    float dl = offs ? (FluidDelay[j] - min) * k : 0f, amp = 1f, over = 0f, antic = 0f;
                    if (late >= 0 && arm && (PoseJoints.IsLeft(j) ? 0 : 1) == late) { dl += .07f * k; if (j != PoseJoints.LWr && j != PoseJoints.RWr) amp = .965f; }
                    if (ao && big)
                    {
                        float ang = d.add ? Quaternion.Angle(Quaternion.identity, d.rot[j]) : 30f;
                        if (ang > 12f) over = (arm ? .05f : .035f) * FluidExag();
                        if (ang > 20f) antic = (d.add ? .10f : .06f) * FluidExag();
                    }
                    v = FluidPoseW(ps, t - dl, ease ? FluidPower[j] : 1f, over, antic) * amp;
                }
                ps.wj[j] = v; if (v > max) max = v; if (v != 0f) any = true;
            }
            if (!any) return null;
            w = Mathf.Max(w, Mathf.Max(max, 1e-4f));
            return ps.wj;
        }

        float FluidYaw(Track tr, float t)
        {
            if (t < 0f) t = 0f;
            int i = Mathf.Clamp(SpanIndex(tr, t), 0, tr.spans.Count - 1); var s = tr.spans[i];
            RootAt(tr, s, t, out _, out float yaw);
            if (i > 0 && s.fade > 0 && t - s.t0 < s.fade)
            {
                var prev = tr.spans[i - 1];
                RootAt(tr, prev, Mathf.Min(t, prev.t1), out _, out float py);
                yaw = py + Mathf.DeltaAngle(py, yaw) * Smooth((t - s.t0) / s.fade);
            }
            return yaw;
        }

        static float FluidNoise(float t, float p1, float p2, float ph) =>
            .6f * Mathf.Sin(t * (6.2832f / p1) + ph) + .4f * Mathf.Sin(t * (6.2832f / p2) + ph * 1.7f + 1.3f);

        static float FluidOut(float x) { x = 1f - Mathf.Clamp01(x); return 1f - x * x * x; }
        static float FluidSin2(float x) { if (x <= 0f || x >= 1f) return 0f; float s = Mathf.Sin(Mathf.PI * x); return s * s; }
        static bool FluidJump(float a, float b) => Mathf.Abs(Mathf.DeltaAngle(a, b)) > 30f;

        static bool FluidIsTurn(Span s) => s.kind == SpanKind.Stand && s.turnDur > .05f && s.slide <= 0f && s.slideClip == null && !s.lie
            && Mathf.Abs(Mathf.DeltaAngle(s.yaw0, s.yaw1)) > 8f;

        /// <summary>Turn lag, stepped turn, settle and moving hold amounts for this frame (after the root, the arm weights and
        /// the talk head are known).</summary>
        void EvalFluid(Track tr, Span s, int i, float t, CharState st, bool floating)
        {
            bool stand = s.kind == SpanKind.Stand && !s.lie && !floating;
            if (stand && t > .25f && FluidFlag(tr, "offset_timing"))
            {
                // the root's facing a moment ago; a jump (teleport, scene change) is not a turn
                float y0 = st.yawDeg, ya = FluidYaw(tr, t - .035f), y1 = FluidYaw(tr, t - .07f), yb = FluidYaw(tr, t - .095f), y2 = FluidYaw(tr, t - .12f);
                if (!(FluidJump(y0, ya) || FluidJump(ya, y1) || FluidJump(y1, yb) || FluidJump(yb, y2)))
                {
                    float k = 1f - st.armWalk;
                    float lag = Mathf.DeltaAngle(y0, y1);
                    if (FluidFlag(tr, "anticipation"))
                    {
                        // wind-up: the chest goes a little the other way before the hips start; follow-through: it swings past at the end
                        float f1 = FluidYaw(tr, t + .045f), f2 = FluidYaw(tr, t + .09f), f3 = FluidYaw(tr, t + .13f);
                        float ex = FluidExag();
                        if (!(FluidJump(y0, f1) || FluidJump(f1, f2) || FluidJump(f2, f3))) lag -= .12f * ex * Mathf.DeltaAngle(y0, f3);
                        float y3 = FluidYaw(tr, t - .16f), y4 = FluidYaw(tr, t - .20f);
                        if (!(FluidJump(y2, y3) || FluidJump(y3, y4))) lag += .15f * ex * Mathf.DeltaAngle(y4, yb);
                    }
                    st.turnLag = Mathf.Clamp(lag, -18f * Mathf.Max(1f, FluidExag()), 18f * Mathf.Max(1f, FluidExag())) * k;
                    st.turnLagHead = Mathf.Clamp(Mathf.DeltaAngle(y1, y2), -10f, 10f) * k;
                }
            }
            if (stand && FluidFlag(tr, "weight")) FluidStep(tr, s, i, t, st);
            if (i > 0 && !floating && FluidFlag(tr, "weight"))
            {
                // compress and recover: sitting down, stopping a walk
                float tau = -1f, amp = 0f;
                if (s.kind == SpanKind.Sit && !s.lie) { tau = t - (s.t0 + s.fade * .8f); amp = 1f; }
                else if (stand && tr.spans[i - 1].kind == SpanKind.Walk) { tau = t - (s.t0 + .12f); amp = .5f; }
                if (tau > 0f && tau < 1.2f) st.settle = amp * FluidExag() * Mathf.Exp(-tau / .22f) * Mathf.Sin(2f * Mathf.PI * 1.6f * tau);
            }
            if (!floating && !s.lie && FluidFlag(tr, "alive_holds"))
            {
                float actW = 0f;
                foreach (var a in tr.acts) if (t >= a.t0 && t <= a.t1) actW = Mathf.Max(actW, a.W(t));
                float k = (1f - st.armWalk) * (1f - .5f * actW);
                st.alive = k;
                st.aliveShift = stand ? k * (1f - actW) : 0f;
                float ph = 0f; foreach (char c in tr.def.id ?? "") ph = (ph * 31f + c) % 1000f; ph *= .00628f;
                st.shake += .014f * k * FluidNoise(t, 9.1f, 5.7f, ph);
                st.nod += .010f * k * FluidNoise(t, 7.3f, 4.9f, ph + 2f);
                st.roll += .008f * k * FluidNoise(t, 11.3f, 6.1f, ph + 4f);
            }
        }

        /// <summary>A turn on the spot is stepped: the feet stay where they are on the floor while the hips turn, the foot on
        /// the turning side lifts and lands first, the other follows (two steps each past 100 deg); the hips go over the
        /// standing foot before each step and dip a little. Offsets are relative to the root's own facing, so the root path
        /// and every camera stay as they were.</summary>
        void FluidStep(Track tr, Span s, int i, float t, CharState st)
        {
            Span tn = null;
            if (FluidIsTurn(s) && i > 0 && tr.spans[i - 1].kind == SpanKind.Stand) tn = s;
            else if (i + 1 < tr.spans.Count && FluidIsTurn(tr.spans[i + 1]) && tr.spans[i + 1].t0 - t < .16f) tn = tr.spans[i + 1];
            if (tn == null) return;
            float d = Mathf.DeltaAngle(tn.yaw0, tn.yaw1), sg = Mathf.Sign(d), ad = Mathf.Abs(d);
            float u = (t - tn.t0) / tn.turnDur, size = Mathf.Clamp01(ad / 60f), k = 1f - st.armWalk;
            float ex = Mathf.Lerp(1f, FluidExag(), .6f);
            float A = .015f * size * k * ex;
            st.hipX = -sg * A * FluidSin2((u + .3f) / .8f) + sg * .7f * A * FluidSin2((u - .5f) / .6f);
            st.hipDip = .012f * size * k * ex * FluidSin2(u);
            if (tn != s || u <= 0f) return;
            float rp = Mathf.DeltaAngle(tn.yaw0, st.yawDeg) / d;   // how far the root really is (span crossfade included)
            int n = ad > 100f ? 2 : 1; float un = Mathf.Clamp01(u) * n; int sk = Mathf.Min(n - 1, (int)un); float uk = un - sk;
            float xl = Mathf.Clamp01(uk / .55f), xt = Mathf.Clamp01((uk - .45f) / .55f);
            float offLead = Mathf.Clamp(d * ((sk + Smooth(xl)) / n - rp), -40f, 40f) * k, offTrail = Mathf.Clamp(d * ((sk + Smooth(xt)) / n - rp), -40f, 40f) * k;
            float h = .03f * size * k * ex, liftLead = h * Mathf.Sin(Mathf.PI * xl), liftTrail = h * Mathf.Sin(Mathf.PI * xt);
            if (sg > 0f) { st.stepOffR = offLead; st.stepLiftR = liftLead; st.stepOffL = offTrail; st.stepLiftL = liftTrail; }
            else { st.stepOffL = offLead; st.stepLiftL = liftLead; st.stepOffR = offTrail; st.stepLiftR = liftTrail; }
        }

        /// <summary>The gaze travels to a new look target: head first, chest later (st.lookBody). Not at the desk (own easing).</summary>
        void FluidLook(Track tr, float t, CharState st, object look, bool hasLook, float lookT, object prevLook, bool hasPrev, Func<object, Vector3?> point)
        {
            if (!hasLook || lookT <= .05f || st.deskW > 0f || st.headOnly) return;
            float dt = t - lookT;
            // (performers: the slow look of up to 1.4 s moves the chest's point until .13 + 1.4 x 1.4 = ~2.1 s - cut off at 1.3 s, the
            // chest jumped the rest of the way in one frame: a 10-15 cm jump of both hands after every big look, Test 3 round 13)
            if (dt < 0f || dt > (tr.ch.Perform ? 2.2f : 1.3f)) return;
            if (look == null)   // the look is let go: ease back instead of snapping
            {
                if (!hasPrev || prevLook == null || dt > .45f) return;
                var back = point(prevLook); if (!back.HasValue) return;
                st.lookAt = back; st.lookWeight = 1f - Smooth(dt / .45f);
                return;
            }
            if (!st.lookAt.HasValue) return;
            if (dt < st.animSince) st.animSince = dt;   // a blink goes with the look
            var eye = EyeEstimate(tr, t);
            Vector3 d1 = st.lookAt.Value - eye; float m1 = d1.magnitude; if (m1 < 1e-3f) return;
            var pl = hasPrev && prevLook != null ? point(prevLook) : null;
            Vector3 d0 = pl.HasValue ? pl.Value - eye : Quaternion.Euler(0f, st.yawDeg, 0f) * Vector3.forward * m1;
            // [perform] the new look starts from where her head CAN be: the old point, held within 110 deg of the way she faced when
            // the look began (past ~105 her head and chest are already at their full turn, so nothing moves at the start). A turn
            // had carried her old look point right behind her; the look then travelled through the back of her head, the head and
            // chest swapping shoulders on the way (Test 3 round 13, 34.2-34.5 s: head 538-614 deg/s, both hands 8 cm)
            if (tr.ch.Perform && pl.HasValue)
            {
                BodyRoot(tr, lookT, out _, out var yaw0, out _);
                Vector3 fw0 = Quaternion.Euler(0f, yaw0, 0f) * Vector3.forward, h0 = Vector3.ProjectOnPlane(d0, Vector3.up);
                if (h0.sqrMagnitude > 1e-6f)
                {
                    float a0 = Vector3.SignedAngle(fw0, h0, Vector3.up);
                    if (Mathf.Abs(a0) > 110f) d0 = Quaternion.AngleAxis(Mathf.Sign(a0) * 110f - a0, Vector3.up) * d0;
                }
            }
            float m0 = d0.magnitude; if (m0 < 1e-3f) return;
            float ang = Vector3.Angle(d0, d1);
            // [perform] in a big TURN the look travels the way the BODY turns: the short way round (in the world) went the other way,
            // through the back of her head - she turned her back on him (175 deg) with a look-away given at the turn's start, and
            // the head swapped shoulders at 1782 deg/s (Test 3 round 14, 38.1 s). The yaw then runs the long way, the pitch eases.
            float longYaw = 0f, yaw0L = 0f, el0 = 0f, el1 = 0f;
            if (tr.ch.Perform && pl.HasValue)
            {
                BodyRoot(tr, lookT, out _, out var yA, out _); BodyRoot(tr, lookT + 1.8f, out _, out var yB, out _);
                float bodyD = Mathf.DeltaAngle(yA, yB);
                float y0 = Mathf.Atan2(d0.x, d0.z) * Mathf.Rad2Deg, y1 = Mathf.Atan2(d1.x, d1.z) * Mathf.Rad2Deg, dyS = Mathf.DeltaAngle(y0, y1);
                if (Mathf.Abs(bodyD) > 60f && Mathf.Abs(dyS) > 60f && Mathf.Sign(dyS) != Mathf.Sign(bodyD))
                {
                    longYaw = dyS - 360f * Mathf.Sign(dyS); yaw0L = y0;
                    el0 = Mathf.Atan2(d0.y, new Vector2(d0.x, d0.z).magnitude); el1 = Mathf.Atan2(d1.y, new Vector2(d1.x, d1.z).magnitude);
                    ang = Mathf.Abs(longYaw);
                }
            }
            Vector3 Way(float u)
            {
                if (longYaw == 0f) return Vector3.Slerp(d0 / m0, d1 / m1, u);
                float y = (yaw0L + longYaw * Mathf.Clamp01(u)) * Mathf.Deg2Rad, e = Mathf.Lerp(el0, el1, Mathf.Clamp01(u));
                return new Vector3(Mathf.Cos(e) * Mathf.Sin(y), Mathf.Sin(e), Mathf.Cos(e) * Mathf.Cos(y));
            }
            float dur = Mathf.Clamp(.26f + ang * .0045f, .26f, .62f);
            // [perform] a big look change is not a whip: ~120 deg/s on average, up to 1.4 s (a 140 deg turn-back had whipped her head
            // at 841-925 deg/s and snapped her long hair; at 140 deg/s a 180 deg look still peaked at 270-279 deg/s)
            if (tr.ch.Perform) dur = Mathf.Max(dur, Mathf.Min(1.4f, ang / 120f));
            float uh = FluidOut((dt - .04f) / dur), ub = Smooth((dt - .13f) / (dur * 1.4f));
            // [perform] a BIG look (60-120 deg and more) eases in and out instead: the fast-out ease peaks at 3x its average, and a
            // 160 deg look back over her shoulder after a turn still swung the head at 352 deg/s (Test 3 round 13, 34.45 s; judge:
            // <= 250). The even ease peaks at 1.5x (~210 deg/s). Small looks keep their snap.
            if (tr.ch.Perform) uh = Mathf.Lerp(uh, Smooth((dt - .04f) / dur), Mathf.Clamp01((ang - 60f) / 60f));
            if (pl.HasValue) st.lookAt = eye + Way(uh) * Mathf.Lerp(m0, m1, uh);
            else st.lookWeight *= uh;
            st.lookBody = eye + Way(ub) * Mathf.Lerp(m0, m1, ub);
            // arc: the head dips through the turn (up to 3.5 deg for a look change of 50 deg or more)
            if (FluidFlag(tr, "arcs")) st.nod += .061f * Mathf.Clamp01(ang / 50f) * FluidSin2((dt - .04f) / dur);
        }
    }
}
