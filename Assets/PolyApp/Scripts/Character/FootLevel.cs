// [foot level] 2026-11-23, user: "why are they tip toeing?" (V19, Pinky and Alicia standing).
// The VRoid converter leaves the feet tipped toe-down at the bind pose: the shoe sole's toe is lower than its heel
// (pinky_vroid: heel +0.6 cm, toe -2.4 cm = 6.6 deg; hime / Alicia: +1.0 / -2.0 cm = 8 deg; girlbase itself is flat).
// Every clip turns the foot from that bind, so every VRoid doll stood on tiptoe with the heel off the floor.
// Measured once at load from the real skinned mesh at the bind pose: vertices weighted > 50 % to the foot or toes bone,
// the lowest point of the back 15 % (heel) and of the front 15 % (toe) along the body's forward axis. If the sole is
// tipped more than 2 deg, each frame the foot is turned toe-up by that angle around the ankle, in the foot's OWN bind
// frame (so it rides on top of every clip, walk and sit), and - unless seated - the body is lowered by what the level
// sole gained, so the sole sits where the toe was (on the floor). Pure in t. Profile "footLevel": false = off.
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public partial class PolyCharacter
    {
        readonly Transform[] flFoot = new Transform[2];
        readonly Quaternion[] flCorr = new Quaternion[2];   // local post-rotation (foot bind frame), identity = none
        float flDrop;                                        // how far the level sole rose at the bind (character m, scaled with the model)
        bool flOn;

        void InitFootLevel(Dictionary<string, object> profile)
        {
            flOn = false;
            if (profile != null && profile.Get("footLevel") is bool fb && !fb) return;
            if (model == null || model.skinned == null) return;
            string[] fn = { "LeftFoot", "RightFoot" }, tn = { "LeftToes", "RightToes" };
            var pts = new List<Vector3>[2] { new List<Vector3>(), new List<Vector3>() };
            Transform[] toe = new Transform[2];
            for (int sd = 0; sd < 2; sd++) { flFoot[sd] = model.Find(fn[sd]); toe[sd] = model.Find(tn[sd]); flCorr[sd] = Quaternion.identity; }
            if (!flFoot[0] || !flFoot[1]) return;
            Vector3 F = transform.forward, U = transform.up, R = transform.right;
            foreach (var smr in model.skinned)
            {
                if (!smr || !smr.sharedMesh) continue;
                var m = new Mesh(); smr.BakeMesh(m, true); var v = m.vertices; Destroy(m);
                var bw = smr.sharedMesh.boneWeights; var bones = smr.bones;
                if (bw == null || bw.Length != v.Length) continue;
                for (int i = 0; i < v.Length; i++)
                {
                    var w = bw[i]; if (w.weight0 < 0.5f || w.boneIndex0 >= bones.Length) continue;
                    var bt = bones[w.boneIndex0];
                    for (int sd = 0; sd < 2; sd++)
                        if (bt == flFoot[sd] || (toe[sd] && bt == toe[sd])) { pts[sd].Add(smr.transform.TransformPoint(v[i])); break; }
                }
            }
            float rise = 0f; int done = 0; string log = "";
            for (int sd = 0; sd < 2; sd++)
            {
                var p = pts[sd]; if (p.Count < 40) continue;
                Vector3 ank = flFoot[sd].position;
                var zs = new List<float>(); foreach (var q in p) zs.Add(Vector3.Dot(q - ank, F)); zs.Sort();
                float zb = zs[(int)(zs.Count * .15f)], zf = zs[(int)(zs.Count * .85f)];
                float hb = float.MaxValue, hf = float.MaxValue, zhb = 0, zhf = 0;
                foreach (var q in p)
                {
                    float z = Vector3.Dot(q - ank, F), y = Vector3.Dot(q - ank, U);
                    if (z <= zb && y < hb) { hb = y; zhb = z; }
                    if (z >= zf && y < hf) { hf = y; zhf = z; }
                }
                if (hb == float.MaxValue || hf == float.MaxValue || zhf - zhb < 0.05f) continue;
                float pitch = Mathf.Atan2(hb - hf, zhf - zhb) * Mathf.Rad2Deg;   // + = toe lower than heel
                if (Mathf.Abs(pitch) < 2f || Mathf.Abs(pitch) > 20f) { log += $" {fn[sd]} {pitch:0.0} deg (left)"; continue; }
                // pick the turn that LEVELS heel and toe (checked on the two points, so the sign never guesses)
                Vector3 heel = F * zhb + U * hb, tip = F * zhf + U * hf;
                Quaternion best = Quaternion.identity; float bestErr = Mathf.Abs(hb - hf);
                foreach (float sg in new[] { 1f, -1f })
                {
                    var qw = Quaternion.AngleAxis(sg * pitch, R);
                    float err = Mathf.Abs(Vector3.Dot(qw * heel, U) - Vector3.Dot(qw * tip, U));
                    if (err < bestErr) { bestErr = err; best = qw; }
                }
                if (best == Quaternion.identity) continue;
                // world turn at the bind -> the same turn in the foot's own frame (post-multiplied on any clip rotation)
                flCorr[sd] = Quaternion.Inverse(flFoot[sd].rotation) * best * flFoot[sd].rotation;
                float lowBefore = Mathf.Min(hb, hf), lowAfter = float.MaxValue;
                foreach (var q in p) lowAfter = Mathf.Min(lowAfter, Vector3.Dot(best * (q - ank), U));
                rise = Mathf.Max(rise, lowAfter - lowBefore); done++;
                log += $" {fn[sd]} {pitch:0.0} deg";
            }
            float sc = Mathf.Max(1e-4f, transform.lossyScale.y);
            flDrop = Mathf.Clamp(rise, 0f, 0.05f) / sc;
            flOn = done > 0;
            Debug.Log($"[PolyApp] [foot level] {Key}:{log}{(flOn ? $", body lowered {flDrop * 100f:0.0} cm while not seated" : " - nothing to do")}");
        }

        void FootLevel(CharState s)
        {
            if (!flOn) return;
            for (int sd = 0; sd < 2; sd++) if (flFoot[sd]) flFoot[sd].localRotation = flFoot[sd].localRotation * flCorr[sd];
            float seated = Mathf.Clamp01(Mathf.Max(s.armSit, s.seatW));
            // [perform] a WALKING performer keeps most of the height: the levelled sole rolls heel -> toe in the walk clip and its
            // heel went 3-4 cm under the floor at the stops (judge round 6: Pinky -4 cm at 2.2 s, Alicia -3.4 cm at 26.8 s)
            float walkK = Perform ? 1f - .6f * Mathf.Clamp01(s.armWalk) : 1f;
            if (hips && flDrop > 0f && seated < 0.999f) hips.position -= transform.up * (flDrop * transform.lossyScale.y * (1f - seated) * walkK);
        }
    }
}
