// [feel] FOLLOW-THROUGH / OVERLAP for the whole upper body (Roblox characters by default; script "feel" sets it).
// After the pose of a frame is complete (clips + IK + script poses), each upper-body bone CHASES its animated rotation through
// an under-damped spring instead of jumping onto it: the chest leads, the neck / head and the arms -> forearms -> hands follow
// a few frames later and overshoot a little before they settle (overlapping action, follow-through, settle). Legs and hips
// are never touched (feet stay planted). A hand that reaches / touches something (reach, desk, contact) is left exact.
// Stateful like the hair springs: plays forward in real time; a jump in time (seek, scrub, a check sampling every 0.2 s)
// resets it to the exact pose, so single-frame checks and screenshots show the animated pose itself.
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public class PoseSpring
    {
        class B { public Transform t; public float f, z; public int arm = -1; public bool trunk; public Quaternion q; public Vector3 w; public bool init; }
        readonly List<B> bones = new List<B>();
        float lastT = float.NaN;
        public float Strength = 1f;   // 0 = off, 1 = normal, up to 2 = loose / cartoony

        public static PoseSpring Build(System.Func<string, Transform> find)
        {
            var p = new PoseSpring();
            void Add(string n, float f, float z, int arm = -1) { var t = find(n); if (t) p.bones.Add(new B { t = t, f = f, z = z, arm = arm }); }
            // frequency (Hz): lower = more lag; damping: < 1 overshoots a little. Distal parts lag more (overlap).
            Add("Spine", 6.5f, .75f); Add("Chest", 6f, .7f); Add("UpperChest", 5.5f, .7f);
            foreach (var b in p.bones) b.trunk = true;
            Add("Neck", 5f, .62f); Add("Head", 4.2f, .55f);
            Add("LeftShoulder", 5.5f, .7f, 0); Add("RightShoulder", 5.5f, .7f, 1);
            Add("LeftUpperArm", 4.6f, .6f, 0); Add("RightUpperArm", 4.6f, .6f, 1);
            Add("LeftLowerArm", 4.0f, .55f, 0); Add("RightLowerArm", 4.0f, .55f, 1);
            Add("LeftHand", 3.6f, .5f, 0); Add("RightHand", 3.6f, .5f, 1);
            return p.bones.Count > 0 ? p : null;
        }

        public void Reset() { lastT = float.NaN; foreach (var b in bones) { b.init = false; b.w = Vector3.zero; } }

        /// <summary>Call once per frame AFTER the pose is final. armExact[side] 0..1 = that arm must stay exactly where the pose put it.</summary>
        public void Step(float t, float lArmExact, float rArmExact)
        {
            float k = Mathf.Clamp(Strength, 0f, 2f);
            float dt = float.IsNaN(lastT) ? -1f : t - lastT; lastT = t;
            bool jump = dt <= 0f || dt > 0.1f;
            foreach (var b in bones)
            {
                var target = b.t.localRotation;
                if (jump || !b.init || k <= 0.001f) { b.q = target; b.w = Vector3.zero; b.init = true; continue; }
                // looser with Strength > 1, stiffer below 1 (k = 0.5 -> frequency x1.4)
                float om = 2f * Mathf.PI * b.f / Mathf.Lerp(0.6f, 1.25f, Mathf.Clamp01(k * 0.5f + 0.25f)), zeta = b.z;
                int n = Mathf.Max(1, Mathf.CeilToInt(dt / (1f / 240f))); float h = dt / n;
                for (int i = 0; i < n; i++)
                {
                    var d = target * Quaternion.Inverse(b.q); d.ToAngleAxis(out float ang, out Vector3 ax);
                    if (ang > 180f) ang -= 360f;
                    Vector3 e = float.IsInfinity(ax.x) || float.IsNaN(ax.x) ? Vector3.zero : ax * (ang * Mathf.Deg2Rad);   // error, rotation vector (local)
                    b.w += (om * om * e - 2f * zeta * om * b.w) * h;
                    float wl = b.w.magnitude;
                    if (wl > 1e-6f) b.q = Quaternion.AngleAxis(wl * h * Mathf.Rad2Deg, b.w / wl) * b.q;
                }
                // never further than 35 deg from the animated pose (a fast spin / cut cannot fling a limb)
                float off = Quaternion.Angle(b.q, target);
                if (off > 35f) b.q = Quaternion.Slerp(target, b.q, 35f / off);
                // a touching hand stays exact: its arm AND the trunk under it (a lagging spine would carry the shoulder off the target)
                float either = Mathf.Max(Mathf.Clamp01(lArmExact), Mathf.Clamp01(rArmExact));
                float wgt = Mathf.Min(1f, k) * (b.arm == 0 ? 1f - Mathf.Clamp01(lArmExact) : b.arm == 1 ? 1f - Mathf.Clamp01(rArmExact) : b.trunk ? 1f - either : 1f);
                b.t.localRotation = Quaternion.Slerp(target, b.q, wgt);
            }
        }
    }
}
