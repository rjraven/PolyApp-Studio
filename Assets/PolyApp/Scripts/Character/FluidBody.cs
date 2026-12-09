// [fluid] The character half of Core/DirectorFluid.cs: the chest trails a turn, and a held body breathes and shifts its
// weight. Runs after the clips and BEFORE the look, the arm placement and the reaches, so the head still ends on its look
// target and a reaching / holding hand still lands exactly on its point. Pure in t.
using UnityEngine;

namespace PolyApp
{
    public partial class PolyCharacter
    {
        bool fluidChecked, fluidToon, fluidBones; Transform fluidSpine, fluidClL, fluidClR;

        /// <summary>A VRoid doll (materials on PolyApp/CharacterToon): gets the fluid-motion defaults.</summary>
        public bool FluidToon
        {
            get
            {
                if (!fluidChecked && model != null)
                {
                    fluidChecked = true;
                    if (model.materials != null) foreach (var mm in model.materials) if (mm != null && mm.shader != null && mm.shader.name == "PolyApp/CharacterToon") { fluidToon = true; break; }
                }
                return fluidToon;
            }
        }

        static void FluidRot(Transform b, float deg, Vector3 axis) { if (b) b.rotation = Quaternion.AngleAxis(deg, axis) * b.rotation; }

        // the foot goes back to where it was (T) after the hips moved: thigh and shin re-aimed. The knee keeps its side, but
        // never bends backwards: a clip that locks the knee behind the hip-ankle line (the girl's idle does, by 2 cm) would
        // fold the leg the wrong way as soon as it has to shorten, so such a knee goes to the front (fwd = where the foot points).
        void FluidLeg(int sd, Vector3 T, Quaternion footRot, Vector3 fwd, float w)
        {
            Transform up = floorLegs[sd * 3], lo = floorLegs[sd * 3 + 1], ft = floorLegs[sd * 3 + 2];
            Vector3 H = up.position, K = lo.position, A = ft.position;
            float l1 = (K - H).magnitude, l2 = (A - K).magnitude;
            Vector3 d = T - H; float dist = d.magnitude; if (dist < 1e-4f) return;
            if (dist > (l1 + l2) * .999f) { T = H + d / dist * (l1 + l2) * .999f; d = T - H; dist = d.magnitude; }
            if (dist < Mathf.Abs(l1 - l2) + .01f) return;
            Vector3 dirv = d / dist, ha = (A - H).normalized;
            Vector3 pk = (K - H) - ha * Vector3.Dot(K - H, ha);
            if (Vector3.Dot(pk, fwd) < .012f) pk = fwd;
            pk -= dirv * Vector3.Dot(pk, dirv);
            if (pk.sqrMagnitude < 1e-8f) return;
            pk.Normalize();
            float a = (l1 * l1 - l2 * l2 + dist * dist) / (2f * dist), h = Mathf.Sqrt(Mathf.Max(0f, l1 * l1 - a * a));
            Vector3 Kn = H + dirv * a + pk * h;
            Quaternion u0 = up.rotation, l0 = lo.rotation, f0 = ft.rotation;
            up.rotation = Quaternion.FromToRotation(K - H, Kn - H) * u0;
            lo.rotation = Quaternion.FromToRotation(ft.position - lo.position, T - lo.position) * lo.rotation;
            if (w < .999f)   // fading in / out: part of the way from the clip's leg
            {
                Quaternion l1r = lo.rotation;
                up.rotation = Quaternion.Slerp(u0, up.rotation, w);
                lo.rotation = Quaternion.Slerp(up.rotation * (Quaternion.Inverse(u0) * l0), l1r, w);
                ft.rotation = Quaternion.Slerp(up.rotation * (Quaternion.Inverse(u0) * f0), footRot, w);
            }
            else ft.rotation = footRot;
        }

        void FluidTorso(CharState s, float t)
        {
            bool lag = Mathf.Abs(s.turnLag) > 1e-3f || Mathf.Abs(s.turnLagHead) > 1e-3f;
            bool step = Mathf.Abs(s.stepOffL) + Mathf.Abs(s.stepOffR) > 1e-3f || s.stepLiftL + s.stepLiftR > 1e-4f || Mathf.Abs(s.hipX) > 1e-5f || s.hipDip > 1e-5f;
            bool settle = Mathf.Abs(s.settle) > 1e-3f;
            if (!lag && !step && !settle && s.alive <= 1e-3f) return;
            if (!fluidBones) { fluidBones = true; fluidSpine = model.Find("Spine"); fluidClL = model.Find("LeftShoulder"); fluidClR = model.Find("RightShoulder"); }
            Vector3 U = Vector3.up, R = transform.right, F = transform.forward;
            float ph = (seed % 997) * .0063f;
            bool legs = hips && floorLegs != null && floorLegs[0] && floorLegs[1] && floorLegs[2] && floorLegs[3] && floorLegs[4] && floorLegs[5];

            // a stepped turn: each foot keeps its own facing on the floor (and lifts on its step) while the hips turn over it
            if (step && legs)
            {
                Vector3 O = transform.position;
                Quaternion rl = Quaternion.AngleAxis(s.stepOffL, U), rr = Quaternion.AngleAxis(s.stepOffR, U);
                Vector3 tL = O + rl * (floorLegs[2].position - O) + U * s.stepLiftL, tR = O + rr * (floorLegs[5].position - O) + U * s.stepLiftR;
                Quaternion fL = rl * floorLegs[2].rotation, fR = rr * floorLegs[5].rotation;
                hips.position += (R * s.hipX - U * s.hipDip) * (Height / 1.7f);
                // the whole leg turns in the hip with its foot (knee keeps pointing where the foot points: no twisted ankle)
                floorLegs[0].rotation = rl * floorLegs[0].rotation; floorLegs[3].rotation = rr * floorLegs[3].rotation;
                float wS = Mathf.Clamp01((Mathf.Abs(s.hipX) + s.hipDip + s.stepLiftL + s.stepLiftR) / .003f + (Mathf.Abs(s.stepOffL) + Mathf.Abs(s.stepOffR)) / 3f);
                FluidLeg(0, tL, fL, rl * F, wS); FluidLeg(1, tR, fR, rr * F, wS);
            }

            // compress and recover (sat down, stopped walking): the back gives and comes up again, the head stays level
            if (settle)
            {
                FluidRot(fluidSpine, 1.2f * s.settle, R); FluidRot(chest, 2.2f * s.settle, R);
                FluidRot(neck ? neck : head, -1.6f * s.settle, R);
            }

            // weight shift: the hips drift over one foot and tip, the shoulders tip the other way; the feet stay where they were
            float sh = s.aliveShift;
            if (sh > 1e-3f && legs)
            {
                float sw = (.6f * Mathf.Sin(t * (6.2832f / 8.7f) + ph * 3f) + .4f * Mathf.Sin(t * (6.2832f / 5.3f) + ph * 5f)) * sh;
                Vector3 aL = floorLegs[2].position, aR = floorLegs[5].position; Quaternion qL = floorLegs[2].rotation, qR = floorLegs[5].rotation;
                hips.position += (R * (.012f * sw) - U * (.004f * sw * sw)) * (Height / 1.7f);   // sinks a little into the hip (the legs never over-stretch)
                hips.rotation = Quaternion.AngleAxis(.7f * sw, F) * hips.rotation;
                float wA = Mathf.Clamp01(sh * 3f);
                FluidLeg(0, aL, qL, F, wA); FluidLeg(1, aR, qR, F, wA);
                FluidRot(fluidSpine, -1.1f * sw, F);
            }

            // a turn: the chest arrives after the hips, the head after the chest
            if (lag)
            {
                FluidRot(fluidSpine, s.turnLag * .45f, U); FluidRot(chest, s.turnLag * .55f, U);
                FluidRot(neck ? neck : head, s.turnLagHead, U);
            }

            // breathing: in a little faster than out; the head stays level a beat late
            float a = s.alive;
            if (a > 1e-3f)
            {
                float w = 6.2832f / (3.7f + (seed % 9) * .11f);
                float bp = t * w + ph, br = Mathf.Sin(bp + .4f * Mathf.Sin(bp)) * a;
                float bh = (t - .18f) * w + ph, brH = Mathf.Sin(bh + .4f * Mathf.Sin(bh)) * a;
                FluidRot(fluidSpine, .30f * br, R); FluidRot(chest, -1.05f * br, R);
                FluidRot(fluidClL, -.5f * br, F); FluidRot(fluidClR, .5f * br, F);
                FluidRot(neck ? neck : head, .6f * brH, R);
            }
        }
    }
}
