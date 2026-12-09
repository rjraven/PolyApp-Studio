// [rbx hands] Open / relaxed / fist hands for Roblox characters ONLY (profile "type": "roblox").
// A Roblox hand is one rigid part with no finger bones, and every avatar's hand mesh is different (mitten, sculpted fingers,
// glove), so single fingers cannot be found reliably. At character load the far part of each hand gets two curl bones
// ("LeftHandFingers1" at the knuckles, "LeftHandFingers2" at the middle of the fingers): the hand's own skin weights are
// shared out along the hand, model.glb is never changed. Script: {"do": "hand", "who", "hand": "fist" | "open" | "relaxed"}
// or {"hand": {"l": "fist", "r": "open"}} (the engine's normal hand verb). Same code for male and female bodies.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public class RbxHands
    {
        readonly Transform[][] bone = { new Transform[2], new Transform[2] };   // [side][0 = knuckles, 1 = finger middle]
        readonly Vector3[] hinge = new Vector3[2];                              // curl axis in the knuckle bone's local frame
        public bool Ok => bone[0][0] || bone[1][0];
        public const float KnuckleDeg = 78f, MiddleDeg = 88f, RelaxedCurl = 0.2f;

        static readonly string[] HandName = { "LeftHand", "RightHand" }, ArmName = { "LeftLowerArm", "RightLowerArm" };

        static float WeightOf(BoneWeight w, int b) =>
            (w.boneIndex0 == b ? w.weight0 : 0f) + (w.boneIndex1 == b ? w.weight1 : 0f) + (w.boneIndex2 == b ? w.weight2 : 0f) + (w.boneIndex3 == b ? w.weight3 : 0f);

        /// <summary>Call in the bind pose (after the Roblox shape is applied). Null when the model has no usable hands.</summary>
        public static RbxHands Build(GlbModel model)
        {
            if (model == null || model.skinned.Count == 0) return null;
            var h = new RbxHands(); var root = model.root.transform;
            for (int side = 0; side < 2; side++)
            {
                var hand = model.Find(HandName[side]); var arm = model.Find(ArmName[side]);
                if (!hand || !arm) continue;
                Vector3 ax = hand.position - arm.position; if (ax.sqrMagnitude < 1e-8f) continue; ax.Normalize();
                // pass 1: how long the hand is along the forearm line (real mesh), and where its middle is
                float d0 = float.MaxValue, d1 = float.MinValue; Vector3 sum = Vector3.zero; int n = 0;
                foreach (var smr in model.skinned)
                {
                    var mesh = smr ? smr.sharedMesh : null; if (mesh == null || !mesh.isReadable) continue;
                    int hb = Array.IndexOf(smr.bones, hand); if (hb < 0) continue;
                    var bw = mesh.boneWeights; var vs = mesh.vertices; var m2w = hand.localToWorldMatrix * mesh.bindposes[hb];
                    for (int i = 0; i < vs.Length && i < bw.Length; i++)
                    {
                        if (WeightOf(bw[i], hb) < 0.5f) continue;
                        var p = m2w.MultiplyPoint3x4(vs[i]); float d = Vector3.Dot(p - hand.position, ax);
                        d0 = Mathf.Min(d0, d); d1 = Mathf.Max(d1, d); sum += p; n++;
                    }
                }
                if (n < 12) continue;
                float a0 = Mathf.Max(d0, 0f), len = d1 - a0; if (len < 1e-4f) continue;
                float dk = a0 + 0.40f * len, dm = a0 + 0.70f * len, bl = 0.10f * len;
                Vector3 c = sum / n; Vector3 line = c - ax * Vector3.Dot(c - hand.position, ax);   // the point of the hand's middle line at d = 0
                // the palm faces the body's middle line (Roblox arms hang with the palms toward the thighs)
                Vector3 palm = root.position - hand.position; palm -= root.up * Vector3.Dot(palm, root.up); palm -= ax * Vector3.Dot(palm, ax);
                if (palm.sqrMagnitude < 1e-8f) continue; palm.Normalize();
                Vector3 hg = Vector3.Cross(ax, palm).normalized;
                if (Vector3.Dot(Quaternion.AngleAxis(30f, hg) * ax, palm) < 0f) hg = -hg;
                var k = new GameObject(HandName[side] + "Fingers1").transform; k.SetParent(hand, false); k.SetPositionAndRotation(line + ax * dk, hand.rotation);
                var m = new GameObject(HandName[side] + "Fingers2").transform; m.SetParent(k, false); m.SetPositionAndRotation(line + ax * dm, hand.rotation);
                // pass 2: share the hand's weights out along the hand
                int moved = 0;
                foreach (var smr in model.skinned)
                {
                    var mesh = smr ? smr.sharedMesh : null; if (mesh == null || !mesh.isReadable) continue;
                    var bones = smr.bones; int hb = Array.IndexOf(bones, hand); if (hb < 0) continue;
                    var bp = mesh.bindposes; var m2w = hand.localToWorldMatrix * bp[hb];
                    var bw = mesh.boneWeights; var vs = mesh.vertices; int ik = bones.Length, im = ik + 1;
                    var list = new List<KeyValuePair<int, float>>(8);
                    for (int i = 0; i < vs.Length && i < bw.Length; i++)
                    {
                        var w = bw[i]; float wh = WeightOf(w, hb); if (wh <= 0.001f) continue;
                        float d = Vector3.Dot(m2w.MultiplyPoint3x4(vs[i]) - hand.position, ax);
                        float t1 = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(dk - bl, dk + bl, d)); if (t1 <= 0.001f) continue;
                        float t2 = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(dm - bl, dm + bl, d));
                        list.Clear();
                        if (w.boneIndex0 != hb && w.weight0 > 0f) list.Add(new KeyValuePair<int, float>(w.boneIndex0, w.weight0));
                        if (w.boneIndex1 != hb && w.weight1 > 0f) list.Add(new KeyValuePair<int, float>(w.boneIndex1, w.weight1));
                        if (w.boneIndex2 != hb && w.weight2 > 0f) list.Add(new KeyValuePair<int, float>(w.boneIndex2, w.weight2));
                        if (w.boneIndex3 != hb && w.weight3 > 0f) list.Add(new KeyValuePair<int, float>(w.boneIndex3, w.weight3));
                        if (wh * (1f - t1) > 0.001f) list.Add(new KeyValuePair<int, float>(hb, wh * (1f - t1)));
                        if (wh * t1 * (1f - t2) > 0.001f) list.Add(new KeyValuePair<int, float>(ik, wh * t1 * (1f - t2)));
                        if (wh * t1 * t2 > 0.001f) list.Add(new KeyValuePair<int, float>(im, wh * t1 * t2));
                        list.Sort((x, y) => y.Value.CompareTo(x.Value));
                        float tot = 0f; for (int j = 0; j < list.Count && j < 4; j++) tot += list[j].Value; if (tot <= 0f) continue;
                        var nw = new BoneWeight();
                        if (list.Count > 0) { nw.boneIndex0 = list[0].Key; nw.weight0 = list[0].Value / tot; }
                        if (list.Count > 1) { nw.boneIndex1 = list[1].Key; nw.weight1 = list[1].Value / tot; }
                        if (list.Count > 2) { nw.boneIndex2 = list[2].Key; nw.weight2 = list[2].Value / tot; }
                        if (list.Count > 3) { nw.boneIndex3 = list[3].Key; nw.weight3 = list[3].Value / tot; }
                        bw[i] = nw; moved++;
                    }
                    var nb = new Transform[bones.Length + 2]; Array.Copy(bones, nb, bones.Length); nb[ik] = k; nb[im] = m;
                    var nbp = new Matrix4x4[bp.Length + 2]; Array.Copy(bp, nbp, bp.Length); nbp[ik] = k.worldToLocalMatrix * m2w; nbp[im] = m.worldToLocalMatrix * m2w;
                    mesh.bindposes = nbp; smr.bones = nb; mesh.boneWeights = bw;
                }
                if (moved == 0) { UnityEngine.Object.Destroy(k.gameObject); continue; }
                h.bone[side][0] = k; h.bone[side][1] = m; h.hinge[side] = k.InverseTransformDirection(hg);
                h.handBone[side] = hand; h.palmLocal[side] = hand.InverseTransformDirection(palm);   // [rbx hold]
                // [rbx palm surface] how far the PALM SIDE of this hand mesh is from its middle line (a bare hand ~2 cm, a
                // knight's gauntlet ~5 cm): held items sit on that surface, not inside the hand. 90th percentile of the palm-side
                // vertices of the middle of the hand (wrist and finger tips left out). Hand-bone units (follows the body scale).
                {
                    var dl = new List<float>();
                    foreach (var smr in model.skinned)
                    {
                        var mesh = smr ? smr.sharedMesh : null; if (mesh == null || !mesh.isReadable) continue;
                        var bones = smr.bones; int hb = Array.IndexOf(bones, hand); if (hb < 0) continue;
                        var bw = mesh.boneWeights; var vs = mesh.vertices; var bp = mesh.bindposes;
                        if (hb >= bp.Length) continue; var m2w = hand.localToWorldMatrix * bp[hb];
                        for (int i = 0; i < vs.Length && i < bw.Length; i++)
                        {
                            if (WeightOf(bw[i], hb) + WeightOf(bw[i], bones.Length - 2) + WeightOf(bw[i], bones.Length - 1) < 0.5f) continue;
                            var p = m2w.MultiplyPoint3x4(vs[i]); float d = Vector3.Dot(p - hand.position, ax);
                            if (d < a0 + 0.25f * len || d > a0 + 0.75f * len) continue;
                            var lp = line + ax * d; float o = Vector3.Dot(p - lp, palm);
                            if (o > 0f) dl.Add(o);
                        }
                    }
                    if (dl.Count > 8) { dl.Sort(); h.palmDepth[side] = dl[Mathf.Min(dl.Count - 1, (int)(dl.Count * 0.9f))] / Mathf.Max(1e-5f, hand.lossyScale.x); }
                }
            }
            return h.Ok ? h : null;
        }

        // [rbx hold] where a held thing sits on a Roblox hand: the middle of the palm (between the wrist and the knuckles) and
        // the way the palm faces. Measured on this avatar's own hand mesh, so every Roblox body holds things in its palm.
        readonly Transform[] handBone = new Transform[2];
        readonly Vector3[] palmLocal = new Vector3[2];
        readonly float[] palmDepth = { 0.02f, 0.02f };   // [rbx palm surface] hand-bone units
        /// <summary>[rbx palm surface] the point ON the palm (the hand's middle + its measured palm-side depth) and the palm normal.</summary>
        public bool PalmSurface(int side, out Vector3 point, out Vector3 normal)
        {
            if (!Palm(side, out point, out normal)) return false;
            var hb = handBone[side]; point += normal * palmDepth[side] * (hb ? hb.lossyScale.x : 1f);
            return true;
        }
        public bool Palm(int side, out Vector3 point, out Vector3 normal)
        {
            point = normal = Vector3.zero; var k = bone[side][0]; var hb = handBone[side]; if (!k || !hb) return false;
            point = Vector3.Lerp(hb.position, k.position, 0.85f); normal = hb.TransformDirection(palmLocal[side]).normalized;
            return true;
        }

        /// <summary>[rbx hold] close the fingers round a held thing (0 = open, 1 = fist). Called by the hand-item code AFTER the
        /// pose of this frame is applied, so it wins over the hand shape of the clip for as long as the thing is held.</summary>
        public void Grip(int side, float curl)
        {
            var k = bone[side][0]; var m = bone[side][1]; if (!k) return;
            float c = Mathf.Clamp01(curl);
            k.localRotation = Quaternion.AngleAxis(KnuckleDeg * c, hinge[side]);
            if (m) m.localRotation = Quaternion.AngleAxis(MiddleDeg * c, hinge[side]);
        }

        static float CurlOf(int shape) => shape == 2 ? 1f : shape == 1 ? 0f : RelaxedCurl;

        /// <summary>shape / prev: 0 relaxed, 1 open, 2 fist; blend 0..1 from prev to shape; t = script time (a small living drift).</summary>
        public void Apply(int side, int shape, int prev, float blend, float t, float seedK, bool life)
        {
            var k = bone[side][0]; var m = bone[side][1]; if (!k) return;
            float c = Mathf.Lerp(CurlOf(prev), CurlOf(shape), Mathf.Clamp01(blend));
            if (life && shape == 0) c += 0.06f * Mathf.Sin(t * 0.9f + seedK + side * 1.7f);
            c = Mathf.Clamp(c, 0f, 1f);
            k.localRotation = Quaternion.AngleAxis(KnuckleDeg * c, hinge[side]);
            if (m) m.localRotation = Quaternion.AngleAxis(MiddleDeg * c, hinge[side]);
        }
    }
}
