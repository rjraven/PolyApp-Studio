// [soft sway 2026-11-20] Hair / skirt / ear follow-through for characters that have NO spring bones for them.
// Why: vroid_doll.py folds every VRoid spring chain (hair, skirt, ears, tail: 45 chains on AvatarSample_E) into the body,
// so those parts were rigid and every held pose looked dead. This needs no bones and no per-model work: it applies to
// every character whose materials use PolyApp/CharacterToon (= every VRoid doll, also future ones), found by VRoid's own
// material names:  *HAIR* -> hair (hangs from the Head),  *Onepiece* / *Skirt* / *Bottoms* -> skirt (hangs from the Hips),
// *Ear* accessories -> ears (stand up from the Head). The doll's ink shells (VRInkNN) follow their part (VRXNN_...).
// How: per group one point mass on a spring follows a point hanging under (or standing over) the bone, like
// SpringBones.cs (120 Hz on an absolute time grid, settles after a jump: deterministic). Its lag is handed to the
// shader (_SwayVec), which moves each vertex by lag x weight, weight = 0 near the bone, 1 at the tips (_SwayRange).
// The spring runs on the REAL time even when poses are held on twos / threes, so hair and cloth keep moving through a
// held pose (the anime convention). A slow, tiny drift keeps them alive when she stands still.
// Profile (optional): "sway": false = off, or {"hair": {"amount": 1, "hz": 1.4, "damp": 0.35, "max": 0.06}, "skirt": {...}, "ears": {...}}.
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public class SoftSway
    {
        const float H = 1f / 120f, MaxGap = 0.5f;
        const int SettleSteps = 90;

        class Group
        {
            public string name; public Transform bone; public Vector3 local;   // the hanging point, bone local (model m)
            public float k, c, maxOff, amount, h0, h1, above, seed;
            public Vector3 pos, vel, prevT, curT, off;
            public readonly List<Material> mats = new List<Material>();
        }

        readonly List<Group> groups = new List<Group>();
        float scale = 1f; bool valid; long lastStep;
        static readonly int VecId = Shader.PropertyToID("_SwayVec"), AnchorId = Shader.PropertyToID("_SwayAnchor"), UpId = Shader.PropertyToID("_SwayUp"), RangeId = Shader.PropertyToID("_SwayRange");

        static Group Make(string name, Transform bone, Vector3 local, float hz, float damp, float maxOff, float h0, float h1, float above, Dictionary<string, object> cfg, float seed)
        {
            var g = cfg != null ? cfg.O(name) : null;
            if (g != null) { hz = g.F("hz", hz); damp = g.F("damp", damp); maxOff = g.F("max", maxOff); }
            float w = 2f * Mathf.PI * Mathf.Max(0.05f, hz);
            return new Group { name = name, bone = bone, local = local, k = w * w, c = 2f * Mathf.Max(0f, damp) * w, maxOff = maxOff, amount = g != null ? g.F("amount", 1f) : 1f, h0 = h0, h1 = h1, above = above, seed = seed };
        }

        /// <summary>null when the character has nothing to sway (no CharacterToon hair / skirt / ear material, or profile "sway": false).</summary>
        public static SoftSway Build(Renderer[] renderers, System.Func<string, Transform> find, object profileSway, float modelScale)
        {
            if (profileSway is bool pb && !pb) return null;
            if (renderers == null) return null;
            var cfg = profileSway as Dictionary<string, object>;
            Transform head = find("Head"), hips = find("Hips");
            var all = new List<Material>();
            foreach (var r in renderers) if (r != null) foreach (var m in r.sharedMaterials) if (m != null && m.shader != null && m.shader.name == "PolyApp/CharacterToon" && !all.Contains(m)) all.Add(m);
            if (all.Count == 0) return null;
            var sw = new SoftSway { scale = modelScale };
            Group hair = head ? Make("hair", head, new Vector3(0f, -0.26f, 0f), 1.4f, 0.35f, 0.06f, 0.0f, 0.32f, 0f, cfg, 0.0f) : null;
            Group ears = head ? Make("ears", head, new Vector3(0f, 0.34f, 0f), 2.3f, 0.30f, 0.035f, 0.14f, 0.36f, 1f, cfg, 1.7f) : null;
            // [socks bug 2026-11-20] the skirt group is OFF unless the profile asks for it ("sway": {"skirt": {}}): VRoid's
            // "Onepiece" material also holds the socks and leg accessories, and everything lower than the hem got the full
            // offset while the legs got none, so socks / leg accessories came apart from the legs when she walked.
            Group skirt = hips && cfg != null && cfg.O("skirt") != null ? Make("skirt", hips, new Vector3(0f, -0.30f, 0f), 1.15f, 0.40f, 0.07f, -0.10f, 0.30f, 0f, cfg, 3.1f) : null;
            System.Func<string, Group> classify = n =>
            {
                string u = n.ToUpperInvariant();
                if (u.Contains("FACE") || u.Contains("BODY")) return null;
                if (u.Contains("HAIR")) return hair;
                if (u.Contains("EAR") && u.Contains("ACCESSORY")) return ears;
                if (u.Contains("ONEPIECE") || u.Contains("SKIRT") || u.Contains("BOTTOMS")) return skirt;
                return null;
            };
            foreach (var m in all)
            {
                string n = m.name ?? ""; Group g = null;
                if (n.StartsWith("VRInk", System.StringComparison.Ordinal))
                {
                    // an ink shell follows the part it outlines: "VRInk08" <-> "VRX08_..."
                    string num = n.Substring(5);
                    if (num.Length > 0) foreach (var o in all) if (o.name != null && o.name.StartsWith("VRX" + num + "_", System.StringComparison.Ordinal)) { g = classify(o.name); break; }
                }
                else g = classify(n);
                if (g != null) g.mats.Add(m);
            }
            foreach (var g in new[] { hair, ears, skirt }) if (g != null && g.mats.Count > 0) sw.groups.Add(g);
            if (sw.groups.Count == 0) return null;
            string s = ""; foreach (var g in sw.groups) s += g.name + " " + g.mats.Count + " materials, ";
            Debug.Log("[PolyApp] [soft sway] " + s.TrimEnd(' ', ','));
            return sw;
        }

        public void Reset() { valid = false; }

        Vector3 Target(Group g, float t)
        {
            return g.bone.TransformPoint(g.local);
        }

        // A slow drift added straight to the offset, so a standing character is never frozen (pure in t). Measured lesson:
        // drifting the TARGET did nothing (the spring follows a slow target exactly, lag = 0; under 30 changed pixels).
        Vector3 Drift(Group g, float t)
        {
            float a = 0.016f * scale;
            return g.bone.right * (a * (Mathf.Sin(t * 1.31f + g.seed) + 0.5f * Mathf.Sin(t * 2.73f + g.seed * 2.1f)))
                 + g.bone.forward * (a * 0.7f * Mathf.Sin(t * 0.97f + g.seed * 1.3f + 1f));
        }

        public void Step(float t)
        {
            int n = groups.Count; if (n == 0) return;
            for (int i = 0; i < n; i++) groups[i].curT = Target(groups[i], t);
            long target = (long)System.Math.Floor(t / H);
            if (!valid || target < lastStep || (target - lastStep) * H > MaxGap)
            {
                foreach (var g in groups) { g.pos = g.curT; g.vel = Vector3.zero; }
                lastStep = target; valid = true;
            }
            else if (target > lastStep)
            {
                int steps = (int)(target - lastStep); float inv = 1f / steps;
                foreach (var g in groups)
                {
                    Vector3 tv = (g.curT - g.prevT) / (steps * H);
                    for (int k = 1; k <= steps; k++)
                    {
                        Vector3 tg = Vector3.LerpUnclamped(g.prevT, g.curT, k * inv);
                        Vector3 acc = -g.k * (g.pos - tg) - g.c * (g.vel - tv);
                        g.vel += acc * H; g.pos += g.vel * H;
                    }
                }
                lastStep = target;
            }
            foreach (var g in groups)
            {
                g.prevT = g.curT;
                Vector3 off = (g.pos - g.curT) * (g.amount * 1.8f) + Drift(g, t) * g.amount;
                float mx = g.maxOff * 1.5f * scale, d = off.magnitude;
                if (d > mx && d > 1e-6f) off *= mx / d;
                g.off = off;
                Vector4 anchor = g.bone.position, up = g.bone.up, vec = off, range = new Vector4(g.h0 * scale, g.h1 * scale, g.above, 0f);
                for (int i = 0; i < g.mats.Count; i++)
                {
                    var m = g.mats[i]; if (m == null) continue;
                    m.SetVector(VecId, vec); m.SetVector(AnchorId, anchor); m.SetVector(UpId, up); m.SetVector(RangeId, range);
                }
            }
        }

        /// <summary>Largest offset right now (metres), for checks.</summary>
        public float MaxOffset { get { float m = 0; foreach (var g in groups) m = Mathf.Max(m, g.off.magnitude); return m; } }
    }
}
