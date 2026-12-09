// Pose editor: joint handles and the drag math (screen drag -> bone rotation / 2-bone IK / floor move / turn).
// Everything here works on the live bone transforms and writes the result into the draft, so the UI and the MCP
// endpoint ("/edit" drag / nudge / ik) run exactly the same code.
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public partial class PoseEditor
    {
        enum HKind { Swing, ArmIK, LegIK }

        struct HandleDef
        {
            public string label; public int joint; public HKind kind; public string help;
            public HandleDef(string l, int j, HKind k, string h) { label = l; joint = j; kind = k; help = h; }
        }

        // like Polybox: P pelvis, S lower back, C chest, N neck, H head, l/r elbows (turn the shoulder), L/R hands (reach),
        // LK/RK knees (turn the hip), LF/RF feet (reach)
        static readonly HandleDef[] Handles =
        {
            new HandleDef("P", PoseJoints.Hips, HKind.Swing, "pelvis: drag = tip / turn the whole body · Alt = twist"),
            new HandleDef("S", PoseJoints.Spine, HKind.Swing, "lower back: drag = lean · Alt = twist"),
            new HandleDef("C", PoseJoints.Chest, HKind.Swing, "chest: drag = lean / bend · Alt = twist"),
            new HandleDef("N", PoseJoints.Neck, HKind.Swing, "neck: drag = turn / nod · Alt = tilt"),
            new HandleDef("H", PoseJoints.Head, HKind.Swing, "head: drag = turn / nod · Alt = tilt"),
            new HandleDef("Ls", PoseJoints.LCl, HKind.Swing, "L shoulder (collarbone): drag up / down = shrug / relax the shoulder, sideways = forward / back · the arm follows · Alt = roll"),
            new HandleDef("Rs", PoseJoints.RCl, HKind.Swing, "R shoulder (collarbone): drag up / down = shrug / relax the shoulder, sideways = forward / back · the arm follows · Alt = roll"),
            new HandleDef("l", PoseJoints.LSh, HKind.Swing, "L elbow: drag = swing the upper arm (hand follows) · Alt = twist the arm"),
            new HandleDef("r", PoseJoints.RSh, HKind.Swing, "R elbow: drag = swing the upper arm (hand follows) · Alt = twist the arm"),
            new HandleDef("L", PoseJoints.LWr, HKind.ArmIK, "L hand: drag = reach (elbow bends by itself) · Alt = bend the wrist · wheel = nearer / farther"),
            new HandleDef("R", PoseJoints.RWr, HKind.ArmIK, "R hand: drag = reach (elbow bends by itself) · Alt = bend the wrist · wheel = nearer / farther"),
            new HandleDef("LK", PoseJoints.LHip, HKind.Swing, "L knee: drag = swing the thigh (foot follows) · Alt = twist"),
            new HandleDef("RK", PoseJoints.RHip, HKind.Swing, "R knee: drag = swing the thigh (foot follows) · Alt = twist"),
            new HandleDef("LF", PoseJoints.LAnk, HKind.LegIK, "L foot: drag = place the foot (knee bends by itself) · Alt = tilt the foot"),
            new HandleDef("RF", PoseJoints.RAnk, HKind.LegIK, "R foot: drag = place the foot (knee bends by itself) · Alt = tilt the foot"),
        };

        static int HandleIndex(string label)
        {
            if (string.IsNullOrEmpty(label)) return -1;
            for (int i = 0; i < Handles.Length; i++) if (Handles[i].label == label) return i;
            int j = PoseJoints.Index(label); // a joint name also works (the handle that turns it)
            if (j >= 0) for (int i = 0; i < Handles.Length; i++) if (Handles[i].joint == j) return i;
            if (j == PoseJoints.LEl) return HandleIndex("L"); if (j == PoseJoints.REl) return HandleIndex("R");
            if (j == PoseJoints.LKnee) return HandleIndex("LF"); if (j == PoseJoints.RKnee) return HandleIndex("RF");
            return -1;
        }

        Transform B(int j) => Ch != null ? Ch.JointBone(j) : null;
        float Scale => Ch != null ? Ch.Height / 1.86f : 1f;

        // tip points (crown, fingertips, toes) are found once per drag and then ride with their own bone, so a dot follows
        // its bone exactly while you drag (cleared at every new drag / session)
        readonly Dictionary<int, Vector3> tipLocal = new Dictionary<int, Vector3>();

        Vector3 Crown()
        {
            var h = B(PoseJoints.Head); var n = B(PoseJoints.Neck);
            if (!h) return Ch.transform.position + Vector3.up * Ch.Height;
            if (tipLocal.TryGetValue(PoseJoints.Head, out var lp)) return h.TransformPoint(lp);
            var up = n ? (h.position - n.position).normalized : Vector3.up;
            var w = h.position + up * 0.16f * Scale;
            tipLocal[PoseJoints.Head] = h.InverseTransformPoint(w);
            return w;
        }

        Vector3 Tip(int j) // a point past the end bone (fingertips / toes) for wrist / ankle bends
        {
            var b = B(j); if (!b) return Vector3.zero;
            if (tipLocal.TryGetValue(j, out var lp)) return b.TransformPoint(lp);
            Vector3 w;
            if (j == PoseJoints.LWr || j == PoseJoints.RWr) { var el = B(j - 2); var dir = el ? (b.position - el.position).normalized : Vector3.down; w = b.position + dir * 0.09f * Scale; }
            else w = b.position + Ch.transform.forward * 0.14f * Scale + Vector3.down * 0.04f * Scale;
            tipLocal[j] = b.InverseTransformPoint(w);
            return w;
        }

        /// <summary>Where a handle's dot is drawn.</summary>
        Vector3 HandlePos(int h)
        {
            var hd = Handles[h];
            switch (hd.joint)
            {
                case PoseJoints.Hips: { var b = B(PoseJoints.Hips); return b ? b.position + Ch.transform.forward * 0.11f * Scale : Vector3.zero; }
                case PoseJoints.Spine: return Pos(PoseJoints.Chest);
                case PoseJoints.Chest: return Pos(PoseJoints.Neck);
                case PoseJoints.Neck: return Pos(PoseJoints.Head);
                case PoseJoints.Head: return Crown();
                case PoseJoints.LSh: return Pos(PoseJoints.LEl);
                case PoseJoints.RSh: return Pos(PoseJoints.REl);
                case PoseJoints.LHip: return Pos(PoseJoints.LKnee);
                case PoseJoints.RHip: return Pos(PoseJoints.RKnee);
                case PoseJoints.LCl: return Pos(PoseJoints.LSh);   // the shoulder tip (where the arm hangs)
                case PoseJoints.RCl: return Pos(PoseJoints.RSh);
                default: return Pos(hd.joint);
            }
        }

        Vector3 Pos(int j) { var b = B(j); return b ? b.position : Vector3.zero; }

        /// <summary>The point that follows the mouse when a swing handle turns its joint.</summary>
        Vector3 Lever(int j)
        {
            switch (j)
            {
                case PoseJoints.Hips: case PoseJoints.Spine: return Pos(PoseJoints.Chest);
                case PoseJoints.Chest: return Pos(PoseJoints.Neck);
                case PoseJoints.Neck: return Pos(PoseJoints.Head);
                case PoseJoints.Head: return Crown();
                case PoseJoints.LSh: return Pos(PoseJoints.LEl);
                case PoseJoints.RSh: return Pos(PoseJoints.REl);
                case PoseJoints.LEl: return Pos(PoseJoints.LWr);
                case PoseJoints.REl: return Pos(PoseJoints.RWr);
                case PoseJoints.LHip: return Pos(PoseJoints.LKnee);
                case PoseJoints.RHip: return Pos(PoseJoints.RKnee);
                case PoseJoints.LKnee: return Pos(PoseJoints.LAnk);
                case PoseJoints.RKnee: return Pos(PoseJoints.RAnk);
                case PoseJoints.LCl: return Pos(PoseJoints.LSh);
                case PoseJoints.RCl: return Pos(PoseJoints.RSh);
                default: return Tip(j);
            }
        }

        // ---------------- screen <-> world ----------------
        Rect fit; // where the preview image actually is (GUI coordinates)

        Rect FitRect()
        {
            if (host == null || host.PreviewRect == null) return new Rect(0, 0, 540, 960);
            var r = host.PreviewRect(); var tex = host.PreviewTexture?.Invoke();
            float aspect = tex != null && tex.height > 0 ? tex.width / (float)tex.height : 9f / 16f;
            float w = r.width, h = r.width / aspect;
            if (h > r.height) { h = r.height; w = h * aspect; }
            return new Rect(r.x + (r.width - w) * 0.5f, r.y + (r.height - h) * 0.5f, w, h);
        }

        bool ToGui(Vector3 world, out Vector2 g)
        {
            g = default; var cam = Cam; if (!cam) return false;
            var vp = cam.WorldToViewportPoint(world);
            if (vp.z <= 0.01f) return false;
            g = new Vector2(fit.x + vp.x * fit.width, fit.y + (1 - vp.y) * fit.height);
            return true;
        }

        Ray GuiRay(Vector2 g)
        {
            var cam = Cam;
            return cam.ViewportPointToRay(new Vector3((g.x - fit.x) / Mathf.Max(1, fit.width), 1 - (g.y - fit.y) / Mathf.Max(1, fit.height), 0));
        }

        /// <summary>World movement for a mouse move of dPix (GUI pixels) at the depth of `at`, in the camera plane.</summary>
        Vector3 ScreenMove(Vector3 at, Vector2 dPix)
        {
            var cam = Cam; if (!cam) return Vector3.zero;
            var ct = cam.transform;
            float depth = Mathf.Max(0.1f, Vector3.Dot(at - ct.position, ct.forward));
            float wpp = 2f * depth * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(100f, fit.height);
            return (ct.right * dPix.x - ct.up * dPix.y) * wpp;
        }

        bool FloorHit(Vector2 g, float y, out Vector3 p)
        {
            p = default; if (!Cam) return false;
            var ray = GuiRay(g);
            if (Mathf.Abs(ray.direction.y) < 1e-4f) return false;
            float k = (y - ray.origin.y) / ray.direction.y;
            if (k <= 0) return false;
            p = ray.origin + ray.direction * k; return true;
        }

        static float Mod(bool shift, bool ctrl) => shift ? 0.25f : ctrl ? 3f : 1f;

        // ---------------- pose operations (draft) ----------------
        void Swing(int j, Vector3 move)
        {
            var b = B(j); if (!b) return;
            Vector3 P = b.position, r = Lever(j) - P;
            if (r.sqrMagnitude < 1e-6f) return;
            // short bones (head, neck, chest, wrists, feet) turn as if their lever were 32 cm: same slow feel everywhere
            float len = r.magnitude, minL = 0.32f * Scale;
            if (len < minL) move *= len / minL;
            b.rotation = Quaternion.FromToRotation(r, r + move) * b.rotation;
            Touch(j);
        }

        void Twist(int j, float deg)
        {
            var b = B(j); if (!b) return;
            Vector3 r = Lever(j) - b.position;
            if (r.sqrMagnitude < 1e-6f) return;
            b.rotation = Quaternion.AngleAxis(deg, r.normalized) * b.rotation;
            Touch(j);
        }

        /// <summary>Analytic 2-bone IK: bend the middle joint to the right length, then swing the upper bone at the target.
        /// The end bone keeps its world rotation when keepEnd (feet stay flat).</summary>
        void SolveIK(int upperJ, int lowerJ, int endJ, Vector3 target, bool keepEnd)
        {
            Transform A = B(upperJ), Bm = B(lowerJ), E = B(endJ);
            if (!A || !Bm || !E) return;
            Quaternion endRot = E.rotation;
            Vector3 a = A.position, b = Bm.position, c = E.position;
            float lab = (b - a).magnitude, lbc = (c - b).magnitude;
            float lat = Mathf.Clamp((target - a).magnitude, Mathf.Abs(lab - lbc) + 0.02f * (lab + lbc), (lab + lbc) * 0.999f);
            float thB = Mathf.Acos(Mathf.Clamp((lab * lab + lbc * lbc - lat * lat) / (2 * lab * lbc), -1f, 1f));
            thB = Mathf.Max(thB, 25f * Mathf.Deg2Rad); // never fold flat
            Vector3 ba = a - b, bc = c - b;
            float phB = Vector3.Angle(ba, bc) * Mathf.Deg2Rad;
            Vector3 n = Vector3.Cross(ba, bc);
            if (n.sqrMagnitude < 1e-8f) // straight limb: elbows bend forward, knees backward
            {
                var fwd = Ch.transform.forward;
                n = Vector3.Cross(ba, upperJ == PoseJoints.LHip || upperJ == PoseJoints.RHip ? -fwd : fwd);
            }
            n.Normalize();
            Bm.rotation = Quaternion.AngleAxis((thB - phB) * Mathf.Rad2Deg, n) * Bm.rotation;
            c = E.position;
            A.rotation = Quaternion.FromToRotation(c - a, target - a) * A.rotation;
            if (keepEnd) E.rotation = endRot;
            Touch(upperJ); Touch(lowerJ); if (keepEnd) Touch(endJ);
        }

        Vector3 ikTarget; bool ikTargetSet;

        /// <summary>Move a handle by a world vector (drag / arrow nudge / MCP). alt = the handle's second action.</summary>
        void MoveHandle(int h, Vector3 move, bool alt, float twistDeg)
        {
            if (h < 0 || h >= Handles.Length || Ch == null || draft == null) return;
            var hd = Handles[h];
            switch (hd.kind)
            {
                case HKind.Swing:
                    if (alt) Twist(hd.joint, twistDeg); else Swing(hd.joint, move);
                    break;
                case HKind.ArmIK:
                case HKind.LegIK:
                    {
                        bool arm = hd.kind == HKind.ArmIK;
                        int end = hd.joint, lower = end - 2, upper = end - 4; // Wr -> El -> Sh, Ank -> Knee -> Hip
                        if (alt) { Swing(end, move); break; }
                        if (!ik) { Swing(lower, move); break; } // IK off: the hand / foot dot only bends the elbow / knee
                        if (!ikTargetSet) { ikTarget = Pos(end); ikTargetSet = true; }
                        ikTarget += move;
                        SolveIK(upper, lower, end, ikTarget, !arm);
                        break;
                    }
            }
            Dirty();
        }

        /// <summary>Mouse drag of dPix GUI pixels on handle h, with the drag sensitivity and modifiers.</summary>
        void DragHandle(int h, Vector2 dPix, bool alt, bool shift, bool ctrl)
        {
            float k = sens * Mod(shift, ctrl);
            MoveHandle(h, ScreenMove(HandlePos(h), dPix) * k, alt, dPix.x * 0.6f * k);
        }

        static readonly Dictionary<string, Vector2> ArrowDirs = new Dictionary<string, Vector2>
        { { "U", new Vector2(0, -1) }, { "D", new Vector2(0, 1) }, { "L", new Vector2(-1, 0) }, { "R", new Vector2(1, 0) }, { "F", Vector2.zero }, { "N", Vector2.zero } };

        /// <summary>Guide-arrow step: 1 cm (Ctrl 5 cm, Shift 2.5 mm) in screen directions, F / N = farther / nearer.</summary>
        void Nudge(int h, string dir, bool shift, bool ctrl)
        {
            if (Cam == null || !ArrowDirs.TryGetValue(dir, out var d2)) return;
            float st = 0.01f * Scale * (ctrl ? 5f : shift ? 0.25f : 1f);
            var ct = Cam.transform;
            Vector3 m = dir == "F" ? ct.forward * st : dir == "N" ? -ct.forward * st : (ct.right * d2.x - ct.up * d2.y) * st;
            ikTargetSet = false;
            MoveHandle(h, m, false, 0);
        }

        static readonly int[][] Parts =
        {
            new[] { PoseJoints.LSh, PoseJoints.LEl, PoseJoints.LWr, PoseJoints.LCl }, new[] { PoseJoints.RSh, PoseJoints.REl, PoseJoints.RWr, PoseJoints.RCl },
            new[] { PoseJoints.LHip, PoseJoints.LKnee, PoseJoints.LAnk }, new[] { PoseJoints.RHip, PoseJoints.RKnee, PoseJoints.RAnk },
            new[] { PoseJoints.Neck, PoseJoints.Head }, new[] { PoseJoints.Hips, PoseJoints.Spine, PoseJoints.Chest },
        };

        static int[] PartOf(int j) { foreach (var p in Parts) foreach (var x in p) if (x == j) return p; return new[] { j }; }

        /// <summary>Copy the selected arm / leg onto the other side (mirrored).</summary>
        bool MirrorPart(int fromJoint)
        {
            var ch = Ch; if (ch == null || draft == null) return false;
            var part = PartOf(fromJoint);
            if (part[0] < PoseJoints.LSh) { Say("Pick an arm or a leg to mirror."); return false; }
            PushDraftUndo();
            foreach (var j in part)
            {
                var b = ch.JointBone(j); var o = ch.JointBone(PoseJoints.Mirror(j));
                if (!b || !o) continue;
                o.localRotation = PoseJoints.MirrorRot(b.localRotation);
                draft.Set(PoseJoints.Mirror(j), o.localRotation);
            }
            draftDirty = true; Dirty();
            Say("Mirrored onto the " + (PoseJoints.IsLeft(part[0]) ? "right" : "left") + " side.");
            return true;
        }

        void ResetPart(int j)
        {
            if (draft == null) return;
            PushDraftUndo();
            foreach (var x in PartOf(j)) draft.Clear(x);
            if (j == PoseJoints.LWr || j == PoseJoints.LSh) draft.handL = null;
            if (j == PoseJoints.RWr || j == PoseJoints.RSh) draft.handR = null;
            draftDirty = true; Dirty(); Say("Part reset (back to the animation).");
        }

        void ResetAll()
        {
            if (draft == null) return;
            PushDraftUndo();
            for (int j = 0; j < PoseJoints.Count; j++) draft.Clear(j);
            draft.handL = draft.handR = null; draft.hasPos = draft.hasYaw = false;
            draftDirty = true; Dirty(); Say("Pose reset (back to the animation).");
        }

        // ---------------- [shoulders] collarbone raise / forward (settings box + link "shoulders") ----------------
        // Angles of the shoulder tip (upper-arm joint) seen from the collarbone root, in the character's frame, relative to the
        // pose WITHOUT this edit (PoseBase): raise + = up (shrug), - = down (relaxed); forward + = toward the front.
        static int ClJoint(int sd) => sd == 0 ? PoseJoints.LCl : PoseJoints.RCl;

        bool ShoulderDirs(int sd, out Vector3 d0, out Vector3 d1)
        {
            d0 = d1 = Vector3.zero;
            var ch = Ch; int j = ClJoint(sd); var b = B(j); var up = B(sd == 0 ? PoseJoints.LSh : PoseJoints.RSh);
            if (ch == null || !b || !up || !b.parent) return false;
            Vector3 lp = up.localPosition; if (up.parent != b) lp = b.InverseTransformPoint(up.position);
            Quaternion pr = b.parent.rotation;
            d0 = pr * ch.PoseBase[j] * lp; d1 = pr * b.localRotation * lp;
            return d0.sqrMagnitude > 1e-10f;
        }

        void ElevFwd(Vector3 d, out float el, out float fw)
        {
            var v = Quaternion.Inverse(Ch.transform.rotation) * d;
            float h = Mathf.Sqrt(v.x * v.x + v.z * v.z);
            el = Mathf.Atan2(v.y, h) * Mathf.Rad2Deg; fw = Mathf.Atan2(v.z, Mathf.Abs(v.x)) * Mathf.Rad2Deg;
        }

        /// <summary>The shoulder's current raise / forward (degrees) vs the pose without the edit.</summary>
        public bool ShoulderGet(int sd, out float raise, out float fwd)
        {
            raise = fwd = 0f;
            if (!ShoulderDirs(sd, out var d0, out var d1)) return false;
            ElevFwd(d0, out var e0, out var f0); ElevFwd(d1, out var e1, out var f1);
            raise = e1 - e0; fwd = f1 - f0; return true;
        }

        /// <summary>Set the shoulder to raise / forward degrees from the pose without the edit (writes the collarbone into the draft).</summary>
        public void ShoulderSet(int sd, float raise, float fwd)
        {
            var ch = Ch; if (ch == null || draft == null) return;
            int j = ClJoint(sd); var b = B(j);
            if (!b || !ShoulderDirs(sd, out var d0, out _)) return;
            var v0 = Quaternion.Inverse(ch.transform.rotation) * d0;
            float len = v0.magnitude, h = Mathf.Sqrt(v0.x * v0.x + v0.z * v0.z), sx = v0.x >= 0 ? 1f : -1f;
            float el = Mathf.Atan2(v0.y, h) * Mathf.Rad2Deg + Mathf.Clamp(raise, -45f, 45f);
            float fw = Mathf.Atan2(v0.z, Mathf.Abs(v0.x)) * Mathf.Rad2Deg + Mathf.Clamp(fwd, -45f, 45f);
            float ce = Mathf.Cos(el * Mathf.Deg2Rad), se = Mathf.Sin(el * Mathf.Deg2Rad), cf = Mathf.Cos(fw * Mathf.Deg2Rad), sf = Mathf.Sin(fw * Mathf.Deg2Rad);
            var v1 = new Vector3(sx * ce * cf, se, ce * sf) * len;
            Vector3 d1 = ch.transform.rotation * v1;
            Quaternion baseW = b.parent.rotation * ch.PoseBase[j];
            b.rotation = Quaternion.FromToRotation(d0, d1) * baseW;
            if (Mathf.Abs(raise) < 0.05f && Mathf.Abs(fwd) < 0.05f) { b.localRotation = ch.PoseBase[j]; draft.Clear(j); }
            else draft.Set(j, b.localRotation);
            draftDirty = true; Dirty();
        }

        // ---------------- position ----------------
        Vector3 RootPos => Ch != null ? Ch.transform.position : Vector3.zero;
        float RootYaw => Ch != null ? Ch.transform.eulerAngles.y : 0f;

        public struct Guide { public Vector3 a, b; public Color c; public string label; }
        readonly List<Guide> guides = new List<Guide>();

        void SetPlace(Vector3 p, bool snap)
        {
            if (draft == null) return;
            guides.Clear();
            if (snap) p = Snap(p);
            var w = host.World?.Invoke();
            if (w != null) { var r = w.WalkArea; p.x = Mathf.Clamp(p.x, r.xMin, r.xMax); p.z = Mathf.Clamp(p.z, r.yMin, r.yMax); }
            draft.hasPos = true; draft.pos = new Vector3(p.x, RootPos.y, p.z);
            draftDirty = true; Dirty();
        }

        void SetYaw(float yaw, bool snap)
        {
            if (draft == null) return;
            if (snap) { float s15 = Mathf.Round(yaw / 15f) * 15f; if (Mathf.Abs(Mathf.DeltaAngle(yaw, s15)) < 3f) yaw = s15; }
            draft.hasYaw = true; draft.yaw = yaw;
            draftDirty = true; Dirty();
        }

        /// <summary>Snap to landmarks / seats / other characters (within 12 cm) and align on their x or z (within 3 cm).</summary>
        Vector3 Snap(Vector3 p)
        {
            var pts = new List<(Vector3 p, string n)>();
            var w = host.World?.Invoke();
            if (w != null)
                foreach (var n in w.Names)
                {
                    if (w.TryGetLandmark(n, out var lp, out _)) pts.Add((new Vector3(lp.x, 0, lp.z), n));
                    else if (w.TryGetSeat(n, out var sp, out _)) pts.Add((new Vector3(sp.x, 0, sp.z), n));
                }
            var d = D;
            if (d != null) foreach (var id in d.CastIds) if (id != who) { var c = d.CharacterOf(id); if (c) pts.Add((new Vector3(c.transform.position.x, 0, c.transform.position.z), id)); }
            float best = 0.12f; int bi = -1;
            for (int i = 0; i < pts.Count; i++) { float dd = Vector2.Distance(new Vector2(p.x, p.z), new Vector2(pts[i].p.x, pts[i].p.z)); if (dd < best) { best = dd; bi = i; } }
            if (bi >= 0)
            {
                p.x = pts[bi].p.x; p.z = pts[bi].p.z;
                guides.Add(new Guide { a = p, b = pts[bi].p, c = new Color(1f, 0.85f, 0.3f), label = "snap: " + pts[bi].n });
                return p;
            }
            foreach (var q in pts)
            {
                if (Mathf.Abs(p.x - q.p.x) < 0.03f) { p.x = q.p.x; guides.Add(new Guide { a = new Vector3(p.x, 0, Mathf.Min(p.z, q.p.z) - 0.4f), b = new Vector3(p.x, 0, Mathf.Max(p.z, q.p.z) + 0.4f), c = new Color(0.4f, 0.9f, 1f, 0.8f), label = "x = " + q.n }); break; }
            }
            foreach (var q in pts)
            {
                if (Mathf.Abs(p.z - q.p.z) < 0.03f) { p.z = q.p.z; guides.Add(new Guide { a = new Vector3(Mathf.Min(p.x, q.p.x) - 0.4f, 0, p.z), b = new Vector3(Mathf.Max(p.x, q.p.x) + 0.4f, 0, p.z), c = new Color(0.4f, 0.9f, 1f, 0.8f), label = "z = " + q.n }); break; }
            }
            return p;
        }
    }
}
