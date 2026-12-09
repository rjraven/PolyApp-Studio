// [sit styles 2026-11-12] Ten LIVING ways to sit on the ground: five for girls, five for boys (any character can use any).
// Script:  {"do":"pose","who":"a","sit":"girl_1","t":1,"until":9,"blend":0.6}
//   girl_1 side sit (legs swept aside, leaning on a hand)      boy_1 legs apart, leaning back on both hands
//   girl_2 knees hugged                                        boy_2 cross-legged, hands on the knees
//   girl_3 legs out, ankles crossed, leaning back              boy_3 one knee up, arm over it, leaning on the other hand
//   girl_4 kneeling sit (on the heels), hands on the thighs    boy_4 knees up, forearms on the knees, hands together
//   girl_5 one knee up, other leg folded                       boy_5 one leg folded, chin on the fist ("thinker")
// The pose is built from DIRECTIONS in the character's own space (thigh, shin, foot, torso lean) and hand TARGETS on the body
// (knee, thigh, shin, floor, head), so it fits every skeleton (Noa, block bodies, Roblox R15).
// RULES (user, 2026-11-12):
//  - The SEAT IS AN ANCHOR: pelvis, legs and planted hands never move (no sliding, no shaking). Life goes UP the body only:
//    a little in the lower back, more in the chest (breathing, slow weight shifts), most in the head (glances), and the
//    free hand / wrists / toes on their own. A moving hand never drags the body along.
//  - HANDS ARE NEVER BROKEN: a resting hand lies palm-down on what it rests on, fingers along the forearm; the forearm turns
//    (pronation, at most 100 deg) and the wrist bends at most 80 deg. A hand in the air stays in line with its forearm.
// The seat, feet and planted hands are put ON the floor (PolyCharacter [floor sit] + the contact step here). Pure in t.
using System;
using UnityEngine;

namespace PolyApp
{
    public partial class PolyCharacter
    {
        float sitW, curT;   // weight of the ground-sit style this frame (0 = none), script time of this frame

        // hand target kinds
        const int AFloor = 0, AKneeSame = 1, AKneeOther = 2, AShinSame = 3, AThighSame = 5, AChest = 7, AHead = 8, AKneesMid = 9, AShinsMid = 10;

        class SitArm
        {
            public int kind; public Vector3 o, pole, palm, finger;   // palm = where the palm faces (zero = hand in line with the forearm)
            public SitArm(int kind, float ox, float oy, float oz, float px, float py, float pz)
            { this.kind = kind; o = new Vector3(ox, oy, oz); pole = new Vector3(px, py, pz); }
            public SitArm Palm(float nx, float ny, float nz, float gx = 0, float gy = 0, float gz = 0)
            { palm = new Vector3(nx, ny, nz).normalized; finger = new Vector3(gx, gy, gz); return this; }
        }
        class SitStyle
        {
            public string name, alias;
            public Vector3 pelvis, spine, chest, head;         // world lean, degrees: x forward(+)/back, y turn right(+), z roll (+ = to her left)
            public Vector3[] thigh = new Vector3[2], shin = new Vector3[2], toe = new Vector3[2];   // 0 left, 1 right
            public SitArm[] arm = new SitArm[2];
            public int fidSide; public SitArm fid; public float fidEvery = 9f, fidLen = 2.8f, fidOsc = 0f; public Vector3 fidOscDir = Vector3.up;
            public float footWag = 0f, rock = 0f, tap = 0f;
        }

        /// <summary>Direction: az degrees from straight ahead (+ = to her right), el degrees above the floor.</summary>
        static Vector3 SD(float az, float el)
        {
            float a = az * Mathf.Deg2Rad, e = el * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(a) * Mathf.Cos(e), Mathf.Sin(e), Mathf.Cos(a) * Mathf.Cos(e));
        }
        static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);

        static SitStyle[] sitStyles;
        static SitStyle[] SitTable()
        {
            if (sitStyles != null) return sitStyles;
            var L = new System.Collections.Generic.List<SitStyle>();
            // ---------------- girls ----------------
            {   // side sit: legs swept to her left, leaning on the right hand, left hand on the thigh; tucks her hair
                var s = new SitStyle { name = "girl_1", alias = "girl_side", pelvis = V(-3, -8, -7), spine = V(0, -4, -4), chest = V(3, 4, -1), head = V(2, 8, 3) };
                s.thigh[0] = SD(-80, 0); s.shin[0] = SD(-172, -2); s.toe[0] = s.shin[0];
                s.thigh[1] = SD(-15, 3); s.shin[1] = SD(-125, -2); s.toe[1] = s.shin[1];
                s.arm[1] = new SitArm(AFloor, 0.27f, 0, 0.0f, 0.3f, 0.2f, -1f).Palm(0, -1, 0, 0.6f, 0, 0.8f);
                s.arm[0] = new SitArm(AThighSame, 0.02f, 0.10f, 0.03f, -1f, -0.3f, -0.3f).Palm(0, -1, 0);
                s.fidSide = 0; s.fid = new SitArm(AHead, -0.105f, 0.0f, 0.05f, -1f, -0.5f, 0.2f); s.fidEvery = 9.5f; s.fidLen = 2.6f; s.fidOsc = 0.008f; s.fidOscDir = V(0, 1, -0.5f);
                L.Add(s);
            }
            {   // knees hugged: both knees up, arms around the shins; rocks a little, one hand pats the knee
                var s = new SitStyle { name = "girl_2", alias = "girl_hug", pelvis = V(-10, 0, 0), spine = V(4, 0, 0), chest = V(14, 0, 0), head = V(6, 0, 0) };
                s.thigh[0] = SD(-5, 54); s.shin[0] = SD(-3, -66); s.toe[0] = SD(-4, 0);
                s.thigh[1] = SD(5, 54); s.shin[1] = SD(3, -66); s.toe[1] = SD(4, 0);
                s.arm[0] = new SitArm(AShinsMid, -0.03f, 0.03f, 0.085f, -1f, -0.6f, 0.2f).Palm(0, 0, -1, 1, 0, 0);
                s.arm[1] = new SitArm(AShinsMid, 0.03f, 0.0f, 0.095f, 1f, -0.6f, 0.2f).Palm(0, 0, -1, -1, 0, 0);
                s.fidSide = 1; s.fid = new SitArm(AKneeSame, 0.0f, 0.08f, 0.01f, 1f, -0.6f, 0f).Palm(0, -1, 0); s.fidEvery = 10.5f; s.fidLen = 3.0f; s.fidOsc = 0.010f;
                s.rock = 1.6f; s.tap = 1f; L.Add(s);
            }
            {   // lounge: legs out, ankles crossed, leaning back on both hands; toes wag, tucks her hair
                var s = new SitStyle { name = "girl_3", alias = "girl_lounge", pelvis = V(-16, 0, 0), spine = V(-20, 0, 0), chest = V(-22, 0, 0), head = V(-6, 0, 0) };
                s.thigh[0] = SD(-5, 1); s.shin[0] = SD(4, -1); s.toe[0] = SD(-14, 70);
                s.thigh[1] = SD(5, 3); s.shin[1] = SD(-6, 4); s.toe[1] = SD(12, 66);
                s.arm[0] = new SitArm(AFloor, -0.20f, 0, -0.25f, -0.3f, 0.1f, -1f).Palm(0, -1, 0, -0.6f, 0, -0.8f);
                s.arm[1] = new SitArm(AFloor, 0.20f, 0, -0.25f, 0.3f, 0.1f, -1f).Palm(0, -1, 0, 0.6f, 0, -0.8f);
                s.fidSide = 0; s.fid = new SitArm(AHead, -0.105f, 0.0f, 0.05f, -1f, -0.5f, 0.2f); s.fidEvery = 11f; s.fidLen = 2.6f; s.fidOsc = 0.008f; s.fidOscDir = V(0, 1, -0.5f);
                s.footWag = 8f; L.Add(s);
            }
            {   // kneeling sit on her heels, hands on the thighs; touches her cheek
                var s = new SitStyle { name = "girl_4", alias = "girl_kneel", pelvis = V(2, 0, 0), spine = V(0, 0, 0), chest = V(-2, 0, 0), head = V(0, 0, 0) };
                s.thigh[0] = SD(-7, -14); s.shin[0] = SD(-177, 1); s.toe[0] = s.shin[0];
                s.thigh[1] = SD(7, -14); s.shin[1] = SD(177, 1); s.toe[1] = s.shin[1];
                s.arm[0] = new SitArm(AThighSame, 0.02f, 0.095f, 0.02f, -1f, -0.5f, -0.4f).Palm(0, -1, 0);
                s.arm[1] = new SitArm(AThighSame, -0.02f, 0.095f, 0.02f, 1f, -0.5f, -0.4f).Palm(0, -1, 0);
                s.fidSide = 1; s.fid = new SitArm(AHead, 0.085f, -0.07f, 0.085f, 1f, -1f, 0.2f); s.fidEvery = 9f; s.fidLen = 3.0f; s.fidOsc = 0.005f;
                L.Add(s);
            }
            {   // left knee up with her hand on it, right leg folded flat, right hand on the floor; fiddles at her collar
                var s = new SitStyle { name = "girl_5", alias = "girl_knee", pelvis = V(-6, 6, 2), spine = V(2, 0, 0), chest = V(8, -4, 0), head = V(2, -6, 0) };
                s.thigh[0] = SD(-10, 52); s.shin[0] = SD(-6, -64); s.toe[0] = SD(-8, 0);
                s.thigh[1] = SD(42, 2); s.shin[1] = SD(-105, -2); s.toe[1] = s.shin[1];
                s.arm[0] = new SitArm(AKneeSame, 0.0f, 0.085f, 0.02f, -0.8f, -0.6f, 0f).Palm(0, -1, 0);
                s.arm[1] = new SitArm(AFloor, 0.26f, 0, -0.10f, 0.3f, 0.1f, -1f).Palm(0, -1, 0, 0.8f, 0, -0.3f);
                s.fidSide = 1; s.fid = new SitArm(AChest, 0.02f, 0.10f, 0.15f, 1f, -1f, 0f); s.fidEvery = 10f; s.fidLen = 3.0f; s.fidOsc = 0.006f; s.fidOscDir = V(1, 0, 0);
                s.tap = 1f; L.Add(s);
            }
            // ---------------- boys ----------------
            {   // legs apart, leaning back on both hands; scratches the back of his head
                var s = new SitStyle { name = "boy_1", alias = "boy_lounge", pelvis = V(-14, 0, 0), spine = V(-18, 0, 0), chest = V(-18, 0, 0), head = V(-4, 0, 0) };
                s.thigh[0] = SD(-24, 9); s.shin[0] = SD(-22, -10); s.toe[0] = SD(-35, 62);
                s.thigh[1] = SD(24, 9); s.shin[1] = SD(22, -10); s.toe[1] = SD(35, 62);
                s.arm[0] = new SitArm(AFloor, -0.25f, 0, -0.22f, -0.4f, 0.1f, -1f).Palm(0, -1, 0, -0.7f, 0, -0.7f);
                s.arm[1] = new SitArm(AFloor, 0.25f, 0, -0.22f, 0.4f, 0.1f, -1f).Palm(0, -1, 0, 0.7f, 0, -0.7f);
                s.fidSide = 1; s.fid = new SitArm(AHead, 0.06f, 0.05f, -0.09f, 1f, 0.2f, -0.3f); s.fidEvery = 10f; s.fidLen = 2.8f; s.fidOsc = 0.012f;
                s.footWag = 6f; L.Add(s);
            }
            {   // cross-legged, hands on the knees; scratches his chin
                var s = new SitStyle { name = "boy_2", alias = "boy_cross", pelvis = V(-4, 0, 0), spine = V(6, 0, 0), chest = V(13, 0, 0), head = V(2, 0, 0) };
                s.thigh[0] = SD(-56, 12); s.shin[0] = SD(96, -8); s.toe[0] = s.shin[0];
                s.thigh[1] = SD(56, 10); s.shin[1] = SD(-88, -5); s.toe[1] = s.shin[1];
                s.arm[0] = new SitArm(AKneeSame, 0.03f, 0.08f, -0.03f, -1f, -0.4f, -0.2f).Palm(0, -1, 0);
                s.arm[1] = new SitArm(AKneeSame, -0.03f, 0.08f, -0.03f, 1f, -0.4f, -0.2f).Palm(0, -1, 0);
                s.fidSide = 1; s.fid = new SitArm(AHead, 0.05f, -0.10f, 0.10f, 1f, -1f, 0.2f); s.fidEvery = 9f; s.fidLen = 2.8f; s.fidOsc = 0.008f;
                s.rock = 1.0f; L.Add(s);
            }
            {   // right knee up with the hand on it, left leg out, leaning on the left hand; rubs his neck
                var s = new SitStyle { name = "boy_3", alias = "boy_drape", pelvis = V(-12, 0, 2), spine = V(-8, 0, 0), chest = V(-6, 6, 0), head = V(0, 4, 0) };
                s.thigh[1] = SD(10, 50); s.shin[1] = SD(6, -62); s.toe[1] = SD(8, 0);
                s.thigh[0] = SD(-14, 2); s.shin[0] = SD(-12, -2); s.toe[0] = SD(-25, 66);
                s.arm[1] = new SitArm(AKneeSame, 0.0f, 0.085f, 0.03f, 0.5f, -1f, 0f).Palm(0, -1, 0);
                s.arm[0] = new SitArm(AFloor, -0.25f, 0, -0.18f, -0.4f, 0.1f, -1f).Palm(0, -1, 0, -0.7f, 0, -0.7f);
                s.fidSide = 1; s.fid = new SitArm(AHead, 0.07f, 0.0f, -0.08f, 1f, 0.2f, -0.3f); s.fidEvery = 11f; s.fidLen = 2.8f; s.fidOsc = 0.01f; s.fidOscDir = V(0.4f, 1, 0);
                s.footWag = 6f; s.tap = 1f; L.Add(s);
            }
            {   // both knees up and apart, forearms on the knees, hands together; rubs his chin
                var s = new SitStyle { name = "boy_4", alias = "boy_elbows", pelvis = V(-8, 0, 0), spine = V(10, 0, 0), chest = V(22, 0, 0), head = V(-6, 0, 0) };
                s.thigh[0] = SD(-24, 44); s.shin[0] = SD(-16, -60); s.toe[0] = SD(-20, 0);
                s.thigh[1] = SD(24, 44); s.shin[1] = SD(16, -60); s.toe[1] = SD(20, 0);
                s.arm[0] = new SitArm(AKneesMid, -0.035f, -0.05f, 0.07f, -1f, -0.3f, 0.3f);
                s.arm[1] = new SitArm(AKneesMid, 0.035f, -0.05f, 0.07f, 1f, -0.3f, 0.3f);
                s.fidSide = 0; s.fid = new SitArm(AHead, -0.05f, -0.10f, 0.10f, -1f, -1f, 0.2f); s.fidEvery = 9.5f; s.fidLen = 3.0f; s.fidOsc = 0.008f;
                s.tap = 1f; L.Add(s);
            }
            {   // thinker: left leg folded flat, right knee up, chin on the right fist, left hand on the shin; the hand drops onto the knee
                var s = new SitStyle { name = "boy_5", alias = "boy_think", pelvis = V(-6, -4, -2), spine = V(6, 0, 0), chest = V(14, 4, 0), head = V(4, 0, -3) };
                s.thigh[0] = SD(-46, 3); s.shin[0] = SD(108, -3); s.toe[0] = s.shin[0];
                s.thigh[1] = SD(14, 50); s.shin[1] = SD(8, -63); s.toe[1] = SD(10, 0);
                s.arm[1] = new SitArm(AHead, 0.03f, -0.115f, 0.09f, 0.4f, -1f, 0.5f);
                s.arm[0] = new SitArm(AShinSame, 0.0f, 0.085f, 0.0f, -1f, -0.3f, -0.2f).Palm(0, -1, 0);
                s.fidSide = 1; s.fid = new SitArm(AKneeSame, 0.0f, 0.085f, 0.03f, 0.5f, -1f, 0f).Palm(0, -1, 0); s.fidEvery = 10f; s.fidLen = 3.2f;
                s.tap = 1f; L.Add(s);
            }
            return sitStyles = L.ToArray();
        }

        /// <summary>Names for script warnings / docs.</summary>
        public static string SitStyleNames()
        {
            var t = SitTable(); var txt = new System.Text.StringBuilder();
            foreach (var s in t) { if (txt.Length > 0) txt.Append(", "); txt.Append(s.name); }
            return txt.ToString();
        }
        /// <summary>Index of a ground-sit style ("girl_1" ... "boy_5", "sit_girl_1", "girl_side" ...), -1 if unknown.</summary>
        public static int SitStyleIndex(string name)
        {
            if (string.IsNullOrEmpty(name)) return -1;
            string n = name.Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');
            if (n.StartsWith("sit_")) n = n.Substring(4);
            n = n.Replace("girl", "girl_").Replace("boy", "boy_").Replace("__", "_");
            var t = SitTable();
            for (int i = 0; i < t.Length; i++) if (t[i].name == n || t[i].alias == n) return i;
            return -1;
        }

        // ---- bind pose of the driven bones ----
        // 0 hips 1 spine 2 chest 3 neck 4 head | 5 6 7 left thigh shin foot | 8 9 10 right | 11 12 13 left upper arm, forearm, hand | 14 15 16 right
        Transform[] sb; Quaternion[] sbRot, sbLocal; Vector3[] sbDir;
        readonly Quaternion[] sbPre = new Quaternion[17];
        bool sitOk, sitArmsOk;

        void SitBind()
        {
            sitOk = sitArmsOk = false;
            if (model == null || floorLegs == null || !hips) return;
            sb = new Transform[17]; sbRot = new Quaternion[17]; sbLocal = new Quaternion[17]; sbDir = new Vector3[17];
            sb[0] = hips; sb[1] = model.Find("Spine"); sb[2] = model.Find("UpperChest") ?? model.Find("Chest"); sb[3] = neck; sb[4] = head;
            for (int i = 0; i < 6; i++) { sb[5 + i] = floorLegs[i]; sb[11 + i] = floorArms != null ? floorArms[i] : null; }
            for (int i = 5; i < 11; i++) if (!sb[i]) return;
            var inv = Quaternion.Inverse(transform.rotation);
            for (int i = 0; i < 17; i++) if (sb[i]) { sbRot[i] = inv * sb[i].rotation; sbLocal[i] = sb[i].localRotation; }
            foreach (int i in new[] { 5, 6, 8, 9, 11, 12, 14, 15 })
                if (sb[i] && sb[i + 1]) sbDir[i] = (inv * (sb[i + 1].position - sb[i].position)).normalized;
            sitArmsOk = sb[11] && sb[12] && sb[13] && sb[14] && sb[15] && sb[16];
            sitOk = true;
        }

        static Vector3 SRej(Vector3 v, Vector3 n) => v - n * Vector3.Dot(v, n);
        static Quaternion SFrame(Vector3 d, Vector3 f)
        {
            f = SRej(f, d);
            if (f.sqrMagnitude < 1e-6f) f = SRej(Vector3.forward, d);
            if (f.sqrMagnitude < 1e-6f) f = SRej(Vector3.up, d);
            return Quaternion.LookRotation(f.normalized, -d);
        }
        static float SHash(int k, uint sd) { uint h = (uint)(k * 374761393) ^ (sd * 668265263u); h = (h ^ (h >> 13)) * 1274126177u; h ^= h >> 16; return (h & 0xFFFFFF) / 16777216f; }
        static float SSmooth(float x) { x = Mathf.Clamp01(x); return x * x * (3 - 2 * x); }

        /// <summary>Bone i so that it points along d (character space) with its front along f.</summary>
        void SAim(int i, Vector3 d, Vector3 f, Quaternion R)
        {
            sb[i].rotation = R * SFrame(d, f) * Quaternion.Inverse(SFrame(sbDir[i], Vector3.forward)) * sbRot[i];
        }
        void STorso(int i, Vector3 e, Quaternion R) { if (sb[i]) sb[i].rotation = R * Quaternion.Euler(e) * sbRot[i]; }

        Vector3 SArmTarget(SitArm a, int sd, Quaternion R, float u, float floorY)
        {
            int own = 5 + sd * 3, other = 5 + (1 - sd) * 3;
            Vector3 o = a.o * u;
            switch (a.kind)
            {
                case AFloor: { var p = hips.position + R * new Vector3(o.x, 0, o.z); p.y = floorY + 0.03f * u + o.y; return p; }
                case AKneeSame: return sb[own + 1].position + R * o;
                case AKneeOther: return sb[other + 1].position + R * o;
                case AShinSame: return Vector3.Lerp(sb[own + 1].position, sb[own + 2].position, 0.6f) + R * o;
                case AThighSame: return Vector3.Lerp(sb[own].position, sb[own + 1].position, 0.6f) + R * o;
                case AKneesMid: return (sb[6].position + sb[9].position) * 0.5f + R * o;
                case AShinsMid: return (Vector3.Lerp(sb[6].position, sb[7].position, 0.4f) + Vector3.Lerp(sb[9].position, sb[10].position, 0.4f)) * 0.5f + R * o;
                case AChest: { var c = sb[2] ? sb[2] : sb[1] ? sb[1] : hips; int ci = sb[2] ? 2 : sb[1] ? 1 : 0; return c.position + c.rotation * Quaternion.Inverse(sbRot[ci]) * Quaternion.Inverse(R) * (R * o); }
                default: { var h = sb[4] ? sb[4] : sb[3] ? sb[3] : hips; int hi = sb[4] ? 4 : sb[3] ? 3 : 0; return h.position + h.rotation * Quaternion.Inverse(sbRot[hi]) * Quaternion.Inverse(R) * (R * o); }
            }
        }

        /// <summary>Hand of one arm spec: the forearm turn (degrees about the forearm, from its neutral turn) and the hand's rotation
        /// in character space, for forearm direction fd with neutral front f2n. Palm zero = hand in line with the forearm.</summary>
        const float SitWristMax = 35f, SitAnkleMax = 42f;
        void SHandFor(SitArm a, int sd, Vector3 fd, Vector3 f2n, out float turn, out Quaternion handRot, out bool free)
        {
            turn = 0f; handRot = Quaternion.identity; free = a.palm.sqrMagnitude < 0.01f;
            if (free) return;
            float sg = sd == 0 ? -1f : 1f;
            Vector3 n = a.palm;
            // fingers: the given hint, else along the forearm; lie in the palm plane; the wrist bends at most 80 deg
            // [wrist 2026-11-12] block / Roblox hands are RIGID pieces with a wrist stub inside the sleeve: bent more than ~35 deg the
            // stub comes out of the forearm ("the wrist got cut off", user screenshot: hand flat on the floor under a vertical arm =
            // 90 deg). So: a hand on the floor points where its forearm points (seen from above) and the wrist bends at most
            // SitWristMax; with a steep arm the hand rests on its fingers instead of lying flat.
            Vector3 g = SRej(a.kind != AFloor && a.finger.sqrMagnitude > 0.01f ? a.finger : fd, n);
            if (g.sqrMagnitude < 1e-4f) g = SRej(Vector3.forward, n);
            g.Normalize();
            float bend = Vector3.Angle(fd, g);
            if (bend > SitWristMax) { g = Vector3.Slerp(fd, g, SitWristMax / bend).normalized; n = SRej(n, g); if (n.sqrMagnitude < 1e-4f) n = a.palm; n.Normalize(); }
            // forearm: turned so its palm side faces n as far as a forearm can (100 deg), the wrist does the rest
            Vector3 np = SRej(n, fd);
            if (np.sqrMagnitude > 0.01f)
            {
                Vector3 f2d = sg * Vector3.Cross(np.normalized, fd);
                turn = Mathf.Clamp(Vector3.SignedAngle(f2n, f2d, fd), -100f, 100f) * 0.7f;
            }
            int il = 12 + sd * 3;
            Vector3 dB = sbDir[il], fB = SRej(Vector3.forward, dB);
            if (fB.sqrMagnitude < 1e-4f) fB = SRej(Vector3.up, dB);
            fB.Normalize();
            Vector3 pB = sg * Vector3.Cross(dB, fB);
            handRot = Quaternion.LookRotation(g, n) * Quaternion.Inverse(Quaternion.LookRotation(dB, pB)) * sbRot[il + 1];
        }

        void SArmIK(int sd, Vector3 T, Vector3 pole, Quaternion R, SitArm A, SitArm B, float mix, Vector3 wrist)
        {
            int iu = 11 + sd * 3; Transform up = sb[iu], lo = sb[iu + 1], hd = sb[iu + 2];
            Vector3 H = up.position;
            float l1 = (lo.position - H).magnitude, l2 = (hd.position - lo.position).magnitude;
            Vector3 d = T - H; float dist = d.magnitude;
            if (dist < 1e-4f) return;
            float mx = (l1 + l2) * 0.985f, mn = Mathf.Abs(l1 - l2) + 0.02f;
            if (dist > mx) { T = H + d / dist * mx; dist = mx; } else if (dist < mn) { T = H + d / dist * mn; dist = mn; }
            Vector3 dir = (T - H) / dist;
            Vector3 pk = SRej(R * pole, dir);
            if (pk.sqrMagnitude < 1e-6f) pk = SRej(-(R * Vector3.forward), dir);
            pk.Normalize();
            float a = (l1 * l1 - l2 * l2 + dist * dist) / (2f * dist), h = Mathf.Sqrt(Mathf.Max(0f, l1 * l1 - a * a));
            Vector3 Kn = H + dir * a + pk * h;
            var inv = Quaternion.Inverse(R);
            Vector3 ud = (inv * (Kn - H)).normalized, fd = (inv * (T - Kn)).normalized;
            Vector3 f1 = SRej(fd, ud); if (f1.sqrMagnitude < 0.01f) f1 = SRej(Vector3.forward, ud);
            Vector3 f2 = -SRej(ud, fd); if (f2.sqrMagnitude < 0.01f) f2 = SRej(f1, fd);
            f2.Normalize();
            SHandFor(A, sd, fd, f2, out float turnA, out Quaternion hrA, out bool freeA);
            float turn = turnA; Quaternion hrB = Quaternion.identity; bool freeB = true;
            if (B != null && mix > 0f) { SHandFor(B, sd, fd, f2, out float turnB, out hrB, out freeB); turn = Mathf.Lerp(turnA, turnB, mix); }
            SAim(iu, ud, f1, R);
            SAim(iu + 1, fd, Quaternion.AngleAxis(turn, fd) * f2, R);
            // the hand: in line with the forearm (free), or lying on its support (palm), blended while the hand travels
            hd.localRotation = sbLocal[iu + 2];
            Quaternion freeRot = hd.rotation;
            Quaternion rA = freeA ? freeRot : R * hrA, rB = B == null || freeB ? freeRot : R * hrB;
            hd.rotation = B != null && mix > 0f ? Quaternion.Slerp(rA, rB, mix) : rA;
            hd.localRotation = hd.localRotation * Quaternion.Euler(wrist);
        }

        /// <summary>Applies ground-sit style si with weight w at script time t (called from ApplyPoseLayers).</summary>
        // [sit transitions 2026-11-12] SITTING DOWN / STANDING UP IS A MOVE, NOT A BLEND. Before: the standing pose was slerped
        // straight into the sit pose (legs swung through the air, the body sank like a lift = "stiff, robotic", user).
        // Now the body goes through a CROUCH: knees bend and the hips go back and down over planted feet while the torso
        // leans forward and the hands go to the knees; the seat lands behind the feet; then the legs go to the style's place
        // and the torso comes up. Standing up is the same path backwards (lean forward, feet under, push up, torso last).
        // Parts overlap: torso leads, arms and head follow. The body stands on whatever is lowest (feet, then the seat).
        static SitStyle sitCrouch;
        static SitStyle SitCrouch()
        {
            if (sitCrouch != null) return sitCrouch;
            var s = new SitStyle { name = "crouch", pelvis = V(28, 0, 0), spine = V(38, 0, 0), chest = V(44, 0, 0), head = V(14, 0, 0) };
            s.thigh[0] = SD(-10, 18); s.shin[0] = SD(-172, -72); s.toe[0] = SD(-10, 0);
            s.thigh[1] = SD(10, 18); s.shin[1] = SD(172, -72); s.toe[1] = SD(10, 0);
            s.arm[0] = new SitArm(AKneeSame, 0.0f, 0.07f, 0.03f, -1f, -0.3f, -0.5f).Palm(0, -1, 0);
            s.arm[1] = new SitArm(AKneeSame, 0.0f, 0.07f, 0.03f, 1f, -0.3f, -0.5f).Palm(0, -1, 0);
            return sitCrouch = s;
        }
        const float SitBack = 0.22f;   // the seat lands this far (m at 1.6 m height) behind where she stood
        readonly Quaternion[] sbC = new Quaternion[17];
        static float SEase(float x) { x = Mathf.Clamp01(x); return x * x * x * (x * (6f * x - 15f) + 10f); }

        void SitApply(int si, float w, float t)
        {
            var tab = SitTable();
            if (!sitOk || si < 0 || si >= tab.Length || w <= 0f) return;
            var S = tab[si];
            for (int i = 0; i < 17; i++) if (sb[i]) sbPre[i] = sb[i].localRotation;
            // the anchor does not ride on the clip under it: the idle clip's hips bob / sway (4 cm up-down, measured) is taken out
            hips.localPosition = Vector3.Lerp(hips.localPosition, hipsRest, Mathf.Clamp01(w));
            float u0 = Height / 1.6f;
            if (w >= 0.999f)
            {
                transform.position -= transform.rotation * Vector3.forward * (SitBack * u0);
                SitBuild(S, si, t, true);
                return;
            }
            // progress 0..1 of the move (the Director's weight is a smoothstep of it)
            float x = 0.5f - Mathf.Sin(Mathf.Asin(Mathf.Clamp(1f - 2f * w, -1f, 1f)) / 3f);
            transform.position -= transform.rotation * Vector3.forward * (SitBack * u0 * SEase(x / 0.55f));
            SitBuild(SitCrouch(), -1, t, false);
            for (int i = 0; i < 17; i++) if (sb[i]) sbC[i] = sb[i].localRotation;
            SitBuild(S, si, t, true);
            for (int i = 0; i < 17; i++)
            {
                if (!sb[i]) continue;
                // overlap: torso leads into the lean (and straightens last on the way up), arms and head follow
                float off = i == 1 || i == 2 ? 0.06f : i == 3 || i == 4 ? -0.10f : i >= 11 ? -0.07f : 0f;
                float c = SEase((x + off) / 0.5f), s = SEase((x + off - 0.45f) / 0.55f);
                sb[i].localRotation = Quaternion.Slerp(Quaternion.Slerp(sbPre[i], sbC[i], c), sb[i].localRotation, s);
            }
        }

        /// <summary>Puts the body into style S at time t (full weight). life = breathing, glances, fidgets, contact with the floor.</summary>
        void SitBuild(SitStyle S, int si, float t, bool life)
        {
            Quaternion R = transform.rotation;
            float u = Height / 1.6f;
            float ph = (seed % 1000u) * 0.00628f + si * 1.7f;
            float lf = life ? 1f : 0f;

            // ---- life signals (all pure in t) ----
            float breath = lf * Mathf.Sin(t * 1.75f + ph);                                                            // one breath ~3.6 s
            float sw1 = lf * (Mathf.Sin(t * 0.83f + ph * 1.3f) * 0.6f + Mathf.Sin(t * 0.47f + ph * 2.1f) * 0.4f);       // slow weight shifts (upper body only)
            float sw2 = lf * (Mathf.Sin(t * 0.61f + ph * 0.7f + 1.3f) * 0.6f + Mathf.Sin(t * 0.29f + ph) * 0.4f);
            float sw3 = lf * (Mathf.Sin(t * 1.07f + ph * 1.9f + 0.4f) * 0.6f + Mathf.Sin(t * 0.53f + ph * 0.3f) * 0.4f);
            // head glances: every ~3.4 s she looks somewhere else (or back to the front)
            const float GL = 3.4f;
            float gt = t + ph * 2f; int gk = Mathf.FloorToInt(gt / GL); float gf = SSmooth((gt - gk * GL) / 0.9f);
            Vector2 gl = Vector2.Lerp(SGlance(gk - 1), SGlance(gk), gf) * lf;
            // fidget: every fidEvery s one hand does something for fidLen s
            float ft = Mathf.Repeat(t + S.fidEvery - 2.2f - SHash(si, seed) * 2.5f, S.fidEvery);
            float fz = life && S.fid != null && ft < S.fidLen ? SSmooth(ft / 0.75f) * SSmooth((S.fidLen - ft) / 0.75f) : 0f;
            // toe tapping in bursts
            float tb = Mathf.Repeat(t + 1.5f + ph, 7.3f);
            float tap = life && S.tap > 0 && tb < 2.2f ? SSmooth(tb / 0.3f) * SSmooth((2.2f - tb) / 0.3f) * Mathf.Max(0f, Mathf.Sin(tb * 9.5f)) : 0f;

            // ---- the anchor: pelvis + legs, exactly the same every frame ----
            STorso(0, S.pelvis, R);
            for (int sd = 0; sd < 2; sd++)
            {
                Vector3 th = S.thigh[sd], sh = S.shin[sd], toe = S.toe[sd];
                Vector3 f1 = -SRej(sh, th); if (f1.sqrMagnitude < 0.03f) f1 = SRej(Vector3.up, th);
                Vector3 f2 = SRej(th, sh); if (f2.sqrMagnitude < 0.03f) f2 = SRej(f1, sh);
                int i0 = 5 + sd * 3;
                SAim(i0, th, f1, R); SAim(i0 + 1, sh, f2, R);
                // [ankle 2026-11-12] the ankle bends at most SitAnkleMax from its rest (foot square to the shin). Pointed feet
                // (90-100 deg) blew the default girl's boots up ("shoes get inflated", user): the boot shaft is skinned to shin + foot.
                {
                    Vector3 nt = f2.normalized; float ab = Vector3.Angle(nt, toe);
                    if (ab > SitAnkleMax) toe = Vector3.Slerp(nt, toe.normalized, SitAnkleMax / ab).normalized;
                }
                Vector3 fu = f2.normalized * 0.7f - sh;
                if (Vector3.Cross(toe, fu).sqrMagnitude < 1e-4f) fu = Vector3.up;
                sb[i0 + 2].rotation = R * Quaternion.LookRotation(toe, fu) * sbRot[i0 + 2];
            }
            // contact: where the floor will be (the seat rests on it), feet onto it. Arms are not part of this (see BodyLowestSplit).
            STorso(1, sb[2] ? S.spine : (S.spine + S.chest * 2f) / 3f, R); STorso(2, S.chest, R);
            float rest = BodyLowestSplit(out float fL, out float fR, out _, out _);
            float floorY = rest < float.MaxValue ? rest : transform.position.y;
            if (rest < float.MaxValue && life)
            {
                if (fL < float.MaxValue) LiftLimb(sb[5], sb[6], sb[7], Mathf.Clamp(floorY + 0.006f - fL, -0.25f, 0.3f));
                if (fR < float.MaxValue) LiftLimb(sb[8], sb[9], sb[10], Mathf.Clamp(floorY + 0.006f - fR, -0.25f, 0.3f));
            }
            // toes only (the heel / ankle stays where it is): wagging toes on a stretched leg, a tapping foot on a flat one
            for (int sd = 0; sd < 2; sd++)
            {
                Vector3 toe = S.toe[sd], sh = S.shin[sd]; var ftb = sb[7 + sd * 3];
                bool flatFoot = Mathf.Abs(toe.y) < 0.3f && Vector3.Dot(toe, sh) < 0.7f, toesUp = toe.y > 0.5f;
                if (toesUp && S.footWag > 0f)
                    ftb.rotation = Quaternion.AngleAxis(S.footWag * (sd == 0 ? sw3 : sw1) + 2.5f * Mathf.Sin(t * 2.1f + ph + sd * 1.7f), R * sh) * ftb.rotation;
                else if (flatFoot && tap > 0f && sd == si % 2)
                    ftb.rotation = Quaternion.AngleAxis(-11f * tap, R * Vector3.Cross(Vector3.up, toe).normalized) * ftb.rotation;
            }

            // ---- the living part: lower back a little, chest more, head most ----
            float rock = S.rock * Mathf.Sin(t * 1.15f + ph);
            Vector3 spineE = S.spine + V(-0.5f * breath + rock * 0.6f, 0.6f * sw1, -0.4f * sw2);
            Vector3 chestE = S.chest + V(-1.7f * breath + rock + 0.8f * sw3, 2.2f * sw1, -0.8f * sw2);
            Vector3 headE = S.head + V(gl.y - 0.7f * breath + (S.fid != null && S.fid.kind == AHead ? 3f * fz : 0f), gl.x, 2.5f * sw3);
            if (sb[2]) { STorso(1, spineE, R); STorso(2, chestE, R); } else STorso(1, (spineE + chestE * 2f) / 3f, R);
            if (sb[4]) { STorso(3, (chestE + headE) * 0.5f, R); STorso(4, headE, R); } else STorso(3, headE, R);

            // ---- arms: resting hands stay exactly on their spot (the arm absorbs the breathing), one hand fidgets ----
            if (sitArmsOk)
                for (int sd = 0; sd < 2; sd++)
                {
                    var A = S.arm[sd]; if (A == null) continue;
                    float sg = sd == 0 ? -1f : 1f;
                    Vector3 T = SArmTarget(A, sd, R, u, floorY), pole = A.pole.normalized;
                    if (A.kind == AFloor)
                    {
                        // a planted hand goes as far out from the shoulder as the arm reaches (94 %): the arm slants, the wrist bends less
                        Vector3 H = sb[11 + sd * 3].position;
                        float reach = 0.94f * ((sb[12 + sd * 3].position - H).magnitude + (sb[13 + sd * 3].position - sb[12 + sd * 3].position).magnitude);
                        float dy = H.y - T.y; Vector3 hd2 = T - H; hd2.y = 0;
                        if (dy > 0f && dy < reach && hd2.sqrMagnitude > 1e-6f)
                        {
                            float r = Mathf.Sqrt(reach * reach - dy * dy);
                            Vector3 p = H + hd2.normalized * r; p.y = T.y; T = p;
                        }
                    }
                    Vector3 wrist = A.kind == AFloor ? Vector3.zero : new Vector3(2.5f * (sd == 0 ? sw2 : sw1), 2f * sw3, 2f * Mathf.Sin(t * 1.3f + ph + sd * 2f));
                    SitArm B = null; float mix = 0f;
                    if (fz > 0f && S.fidSide == sd)
                    {
                        B = S.fid; mix = fz;
                        Vector3 T2 = SArmTarget(B, sd, R, u, floorY);
                        T2 += R * S.fidOscDir.normalized * (S.fidOsc * u * Mathf.Sin(t * 8.5f));
                        Vector3 arc = (R * new Vector3(sg * 0.6f, 0.5f, 0.4f)) * (0.07f * u * Mathf.Sin(Mathf.PI * fz));
                        T = Vector3.Lerp(T, T2, fz) + arc;
                        pole = Vector3.Slerp(pole, B.pole.normalized, fz);
                        wrist = Vector3.Lerp(wrist, new Vector3(0, 0, 7f * Mathf.Sin(t * 8.5f)), fz);
                    }
                    SArmIK(sd, T, pole, R, A, B, mix, wrist);
                }
        }

        Vector2 SGlance(int k)
        {
            if (SHash(k * 3 + 1, seed) < 0.38f) return Vector2.zero;
            return new Vector2((SHash(k * 3 + 2, seed) * 2f - 1f) * 20f, (SHash(k * 3 + 3, seed) * 2f - 1f) * 7f);
        }
    }
}
