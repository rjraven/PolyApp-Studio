// Spring-damper jiggle for leaf spring bones (Spring_hair_*, Spring_chest_*).
// Each spring bone is a point mass that follows its animated rest position (parent.TransformPoint(restLocal)):
//   a = -k (p - target) - c (v - targetVel) + gravityDeviation,  k = (2 pi f)^2, c = 2 zeta (2 pi f)
// The displacement (in parent-local model metres) is scaled per axis and by `amount`, clamped to max_offset_m and
// applied as the bone's local translation. Gravity is measured relative to the rest pose (no sag when upright).
// Steps at a fixed 120 Hz on an absolute time grid; a backward jump or a gap > 0.5 s resets and settles. Deterministic.
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public class SpringBones
    {
        const float H = 1f / 120f;
        const float MaxGap = 0.5f;
        const int SettleSteps = 72;

        class Spring
        {
            public Transform bone, parent;
            public Vector3 restLocal;
            public float k, c, grav, amount, maxOff;
            public Vector3 axis;
            public Vector3 pos, vel, prevTarget, curTarget, prevG, curG;
            public int kind;   // 1 = chest group, 2 = hair group, 0 = other
            public bool noForward;   // [cape] group "no_forward": true = never moves toward the body (model +Z = the front)
        }

        // [physics gain 2026-11-09] user rule: chest jiggle -30 %, hair -20 % as the DEFAULT for every project (multiplies
        // the profile "amount" and "max_offset_m"). A script can set its own: top-level "physics_scale": {"chest": 1, "hair": 1}
        // (1 = the old, full profile values). Set by the Director on every script load.
        public const float DefaultChestGain = 0.7f, DefaultHairGain = 0.8f;
        public static float ChestGain = DefaultChestGain, HairGain = DefaultHairGain;
        static float Gain(int kind) => kind == 1 ? ChestGain : kind == 2 ? HairGain : 1f;

        class SphereCol
        {
            public Transform bone;
            public Vector3 offset; // bone local (model metres)
            public float radius;   // model metres
        }

        readonly List<Spring> springs = new List<Spring>();
        readonly List<SphereCol> colliders = new List<SphereCol>();
        Transform root;
        float scale = 1f;
        bool valid;
        long lastStep;

        public int Count => springs.Count;

        /// <summary>physics = profile.json "physics". candidates = every node of the model.
        /// root = the character root (yaw only). modelScale = world metres per model metre.</summary>
        public static SpringBones Build(Dictionary<string, object> physics, IList<Transform> candidates, System.Func<string, Transform> find, Transform root, float modelScale)
        {
            if (physics == null || !physics.B("on", true)) return null;
            var groups = physics.O("groups");
            if (groups == null) return null;
            var sb = new SpringBones { root = root, scale = modelScale };
            foreach (var kv in groups)
            {
                var g = kv.Value as Dictionary<string, object>;
                if (g == null) continue;
                string prefix = "Spring_" + kv.Key;
                float f = Mathf.Max(0.05f, g.F("frequency_hz", 2f));
                float z = Mathf.Max(0f, g.F("damping_ratio", 0.5f));
                float w = 2f * Mathf.PI * f;
                var ax = JsonExt.Floats(g.Get("axis_scale_local_xyz"));
                Vector3 axis = ax != null && ax.Length >= 3 ? new Vector3(ax[0], ax[1], ax[2]) : Vector3.one;
                foreach (var t in candidates)
                {
                    if (t == null || t.parent == null) continue;
                    string n = t.name;
                    if (!n.StartsWith(prefix, System.StringComparison.OrdinalIgnoreCase)) continue;
                    // "Spring_hair" must not also match "Spring_hairband..." groups: require end or '_' / digit after prefix
                    if (n.Length > prefix.Length && n[prefix.Length] != '_' && !char.IsDigit(n[prefix.Length])) continue;
                    sb.springs.Add(new Spring
                    {
                        bone = t, parent = t.parent, restLocal = t.localPosition,
                        k = w * w, c = 2f * z * w,
                        grav = g.F("gravity", 0f), amount = g.F("amount", 1f), maxOff = Mathf.Max(0f, g.F("max_offset_m", 0.05f)),
                        axis = axis, noForward = g.B("no_forward", false),
                        kind = kv.Key.ToLowerInvariant().Contains("chest") || kv.Key.ToLowerInvariant().Contains("breast") ? 1 : kv.Key.ToLowerInvariant().Contains("hair") ? 2 : 0
                    });
                }
            }
            var cl = physics.L("colliders");
            if (cl != null)
            {
                foreach (var o in cl)
                {
                    var c = o as Dictionary<string, object>;
                    var bone = find(c?.S("bone"));
                    if (bone == null) continue;
                    var off = JsonExt.Floats(c.Get("offset_m"));
                    sb.colliders.Add(new SphereCol
                    {
                        bone = bone,
                        offset = off != null && off.Length >= 3 ? new Vector3(-off[0], off[1], off[2]) : Vector3.zero,
                        radius = c.F("radius_m", 0.05f)
                    });
                }
            }
            return sb.springs.Count > 0 ? sb : null;
        }

        public void Reset() { valid = false; }

        /// <summary>Puts every spring bone back at rest (local).</summary>
        public void RestoreRest()
        {
            for (int i = 0; i < springs.Count; i++) springs[i].bone.localPosition = springs[i].restLocal;
        }

        Vector3 GravityDeviation(Spring s)
        {
            if (s.grav == 0f) return Vector3.zero;
            // parent rotation relative to the character's facing; rest rotations are identity, so at rest this is zero.
            Quaternion rel = s.parent.rotation * Quaternion.Inverse(root.rotation);
            return s.grav * 9.81f * (Vector3.down - rel * Vector3.down);
        }

        public void Step(float t)
        {
            int n = springs.Count;
            if (n == 0) return;
            for (int i = 0; i < n; i++)
            {
                var s = springs[i];
                s.curTarget = s.parent.TransformPoint(s.restLocal);
                s.curG = GravityDeviation(s);
            }
            long target = (long)System.Math.Floor(t / H);
            if (!valid || target < lastStep || (target - lastStep) * H > MaxGap)
            {
                Settle();
                lastStep = target;
                valid = true;
            }
            else if (target > lastStep)
            {
                int steps = (int)(target - lastStep);
                float inv = 1f / steps;
                for (int i = 0; i < n; i++)
                {
                    var s = springs[i];
                    Vector3 tv = (s.curTarget - s.prevTarget) / (steps * H);
                    for (int k = 1; k <= steps; k++)
                    {
                        float a = k * inv;
                        Integrate(s, Vector3.LerpUnclamped(s.prevTarget, s.curTarget, a), tv, Vector3.LerpUnclamped(s.prevG, s.curG, a));
                    }
                }
                lastStep = target;
            }
            for (int i = 0; i < n; i++)
            {
                var s = springs[i];
                s.prevTarget = s.curTarget;
                s.prevG = s.curG;
                ApplyBone(s);
            }
        }

        void Settle()
        {
            for (int i = 0; i < springs.Count; i++)
            {
                var s = springs[i];
                s.pos = s.curTarget;
                s.vel = Vector3.zero;
                for (int k = 0; k < SettleSteps; k++) Integrate(s, s.curTarget, Vector3.zero, s.curG);
                s.vel = Vector3.zero;
            }
        }

        void Integrate(Spring s, Vector3 tgt, Vector3 tgtVel, Vector3 g)
        {
            Vector3 rel = s.pos - tgt;
            Vector3 relVel = s.vel - tgtVel;
            Vector3 acc = -s.k * rel - s.c * relVel + g;
            s.vel += acc * H;
            s.pos += s.vel * H;

            // max offset (world)
            float maxW = s.maxOff * scale;
            rel = s.pos - tgt;
            float d = rel.magnitude;
            if (maxW > 0f && d > maxW)
            {
                Vector3 nrm = rel / d;
                s.pos = tgt + nrm * maxW;
                relVel = s.vel - tgtVel;
                float outward = Vector3.Dot(relVel, nrm);
                if (outward > 0f) s.vel -= nrm * outward;
            }

            // sphere colliders: never push deeper than the rest target already is
            for (int i = 0; i < colliders.Count; i++)
            {
                var c = colliders[i];
                Vector3 cp = c.bone.TransformPoint(c.offset);
                float r = c.radius * scale;
                float rEff = Mathf.Min(r, (tgt - cp).magnitude);
                Vector3 dv = s.pos - cp;
                float dm = dv.magnitude;
                if (dm < rEff && dm > 1e-6f)
                {
                    Vector3 nrm = dv / dm;
                    s.pos = cp + nrm * rEff;
                    float inward = Vector3.Dot(s.vel - tgtVel, nrm);
                    if (inward < 0f) s.vel -= nrm * inward;
                }
            }
        }

        void ApplyBone(Spring s)
        {
            Vector3 local = s.parent.InverseTransformVector(s.pos - s.curTarget); // model metres, parent axes
            float gain = Gain(s.kind);
            local = Vector3.Scale(local, s.axis) * s.amount * gain;
            float m = local.magnitude, mo = s.maxOff * gain;
            if (mo > 0f && m > mo) local *= mo / m;
            if (s.noForward && local.z > 0f) local.z = 0f;   // [cape] backwards / sideways only: never into the body or between the legs
            s.bone.localPosition = s.restLocal + local;
        }
    }
}
