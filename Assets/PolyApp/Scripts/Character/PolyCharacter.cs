// A loaded character: GLB model + baked clips + face frames + spring bones. The Director drives it with Apply(state, t).
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace PolyApp
{
    public partial class PolyCharacter : MonoBehaviour
    {
        public string Key;
        public float Height = 1.7f;

        GlbModel model;
        MotionLibrary lib;
        FaceFrames face;
        Face3D face3d;   // [face3d] real 3D face (blend shapes in the glb): takes the place of faceframes.json
        // [neck follows head] the clips' head TURN (twist about the neck axis) relative to the neck is moved into the neck, the head
        // keeps its exact world rotation. Measured: ual_idle_talking turns chest + neck 13 deg while the head turns back 12 deg, so on
        // the master girl's long thin neck the chin sat over one side of the neck while she talked. Profile "neckFollowsHead"
        // (0..1); default 1 for a face3d character, 0 for every other one.
        float neckFollow; Quaternion headBind = Quaternion.identity;
        // [neck drop] profile "neckDrop" (cm, default 0): the head sits that much lower on the chest; the neck mesh between the
        // chest and the head shortens with it (its chest-weighted base stays put). Unity only: the Roblox rig is not changed.
        float neckDrop; Vector3 neckPos0;
        public string TalkClip = "ual_idle_talking", SitTalkClip = "ual_sitting_talking"; public float TalkWeight = 0.55f;   // [talk clip]
        public string SitClip;   // [sit clip] profile "sitClip" (null = the default seated idle)
        // [action clips] profile "actionClips": {"wave": "rbx_wave2", ...} = this character's own clip for a script action verb,
        // checked before the Director's default table (a MIXED clip set: Noa's body / talk clips + Roblox gestures). Empty = as before.
        public Dictionary<string, string> ActionOverrides;
        public bool SitMoves = true;   // [mb sit] MotionBricks sit-down / stand-up on seats (Director) when the clips exist
        SpringBones springs;
        Transform modelRoot;
        float modelScale = 1f;
        uint seed;

        Transform hips, head, neck, chest;
        Transform lUpper, lLower, rUpper, rLower;
        Transform[] motionBones;     // MotionLibrary.Bones order
        Quaternion[] pose, tmp;
        Vector3 hipsRest;            // hips local position at rest (parent space, model metres)
        Vector3 hipsRestModel;       // hips at rest in the model-root frame (model metres)

        // hands: [side 0 = left, 1 = right] -> bones and 3 poses (relaxed, open, fist)
        Transform[][] handBones = new Transform[2][];
        Quaternion[][][] handPoses = new Quaternion[2][][];

        Renderer[] renderers = new Renderer[0];
        bool lastVisible = true;

        static readonly Vector3 EyeLocal = new Vector3(0f, 0.07f, 0.10f);   // head-bone local, model metres (measured from the face mesh)
        static readonly Vector3 ChestLocal = new Vector3(0f, 0.03f, 0.08f);

        public Transform Head => head;
        /// <summary>[face tuner] the painted-frame face (null for 3D / no face). Pixel faces (Face.Pixel != null) can be tuned live.</summary>
        public FaceFrames Face => face;
        public Transform Hips => hips;
        public Renderer[] Renderers => renderers;
        public float ModelScale => modelScale;
        /// <summary>[mood tags] emotion tag ("excited", "nervous laugh") -> mood name, from profile "moodFromTags"; null = off.</summary>
        public Dictionary<string, string> MoodTags;
        public string FaceResolve(string mood) => face3d != null ? face3d.ResolveName(mood) : face != null ? face.ResolveName(noBlush ? NoBlushMood(mood) : mood) : "(no face)";
        /// <summary>[lint moods] true / false = this face shows / does not show that mood (same lookup as Apply: blush overlay,
        /// no-blush, 3D face); null = no face to check.</summary>
        public bool? MoodKnown(string mood)
        {
            if (string.IsNullOrEmpty(mood)) return true;
            if (face3d != null) return face3d.ResolveName(mood).IndexOf("(unknown", StringComparison.Ordinal) < 0;
            if (face == null) return null;
            string m = mood;
            if (face.HasOverlay("blush")) { m = SplitBlush(mood, out _); if (string.IsNullOrEmpty(m)) return true; }
            else if (noBlush) m = NoBlushMood(mood);
            return face.ResolveName(m).IndexOf("(unknown", StringComparison.Ordinal) < 0;
        }
        /// <summary>[lint moods] the moods this face knows (for the warning text).</summary>
        public string[] MoodList() => face3d != null ? face3d.MoodNames : face != null ? face.MoodNames : new string[0];
        bool noBlush;   // [no blush] profile "noBlush"
        static string NoBlushMood(string m)
        {
            if (string.IsNullOrEmpty(m)) return m;
            switch (m.ToLowerInvariant()) { case "blush": case "shy": case "embarrassed": case "blushing": case "flustered": return "neutral"; }
            return m;
        }
        /// <summary>[blush overlay] faces with a "blush" overlay (Roblox default kit): blush is a LAYER, not an expression.
        /// "blush" / "shy" / "embarrassed" / "flustered" alone = the current eyes stay neutral + blush; "angry+blush",
        /// "sad blush", "cry,blush" = that mood + blush. Returns the mood without the blush words.</summary>
        static string SplitBlush(string m, out bool blush)
        {
            blush = false; if (string.IsNullOrEmpty(m)) return m;
            string lm = m.ToLowerInvariant();
            if (lm.IndexOf("blush", StringComparison.Ordinal) < 0 && lm != "shy" && lm != "embarrassed" && lm != "flustered") return m;
            var keep = new List<string>();
            foreach (var tok in lm.Split(new[] { '+', ' ', ',', '&' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (tok == "blush" || tok == "blushing" || tok == "shy" || tok == "embarrassed" || tok == "flustered") { blush = true; continue; }
                keep.Add(tok);
            }
            return keep.Count > 0 ? string.Join("_", keep) : "neutral";
        }
        /// <summary>[rig debug] cast "seed": use another key's random sequence (living hands / gesture drift / face).</summary>
        public void SetSeed(string s) { seed = Fnv(string.IsNullOrEmpty(s) ? (Key ?? "") : s); }
        // ---- [arm retarget] profile "armRetarget": {"elbow": [x,y,z], "wrist": [x,y,z]} (Noa's LEFT elbow / wrist offsets from
        // her shoulder joint at bind, model m; the right side is mirrored). Clips are authored on Noa: same local rotations on
        // a body whose upper-arm : forearm ratio differs (Corona 1.16, Noa 0.68) put the hand somewhere else (hand-to-chin
        // ends at the chest). So after the clip, the hand target = Noa's forward kinematics with these offsets, scaled by the
        // arm-length ratio; a 2-bone IK puts this character's wrist there with the elbow in Noa's elbow plane; the hand keeps
        // the clip's world rotation. Bone rotations stay those of the clip wherever the proportions already agree.
        bool retargetOn; Vector3 rtElbow, rtWrist; float rtScale = 1f;
        void ReadRetarget(Dictionary<string, object> r)
        {
            retargetOn = false; if (r == null) return;
            var e = JsonExt.Vec(r.Get("elbow")); var w = JsonExt.Vec(r.Get("wrist"));
            if (!e.HasValue || !w.HasValue) return;
            rtElbow = e.Value; rtWrist = w.Value;
            var A = arms[0]; if (A == null) return;
            float mine = (Vector3.Distance(A.up.position, A.low.position) + Vector3.Distance(A.low.position, A.hand.position)) / Mathf.Max(1e-4f, modelScale * transform.lossyScale.x);
            float noa = rtElbow.magnitude + (rtWrist - rtElbow).magnitude;
            rtScale = mine / Mathf.Max(1e-4f, noa);
            retargetOn = true;
            Debug.Log($"[PolyApp] [arm retarget] {Key}: arm {mine:F3} / ref {noa:F3} = scale {rtScale:F3}");
        }

        void ArmRetarget()
        {
            if (!retargetOn) return;
            for (int sd = 0; sd < 2; sd++)
            {
                var A = arms[sd]; if (A == null) continue;
                Vector3 m = sd == 0 ? Vector3.one : new Vector3(-1f, 1f, 1f);
                Vector3 eN = Vector3.Scale(rtElbow, m) * rtScale, wN = Vector3.Scale(rtWrist, m) * rtScale;
                Vector3 S = A.up.position;
                Vector3 Ep = S + A.up.TransformVector(eN);                    // Noa's elbow (scaled), this pose
                Vector3 T = Ep + A.low.TransformVector(wN - eN);              // Noa's wrist (scaled), this pose
                Quaternion handW = A.hand.rotation;
                Vector3 E = A.low.position, W = A.hand.position;
                float a = Vector3.Distance(S, E), b = Vector3.Distance(E, W);
                Vector3 st = T - S; float d = st.magnitude; if (d < 1e-5f) continue;
                Vector3 dir = st / d; d = Mathf.Clamp(d, Mathf.Abs(a - b) + 1e-3f, (a + b) * 0.999f);
                float x = (a * a + d * d - b * b) / (2f * d), h = Mathf.Sqrt(Mathf.Max(0f, a * a - x * x));
                Vector3 pp = Vector3.ProjectOnPlane(Ep - S, dir); if (pp.sqrMagnitude < 1e-10f) pp = Vector3.ProjectOnPlane(E - S, dir);
                if (pp.sqrMagnitude < 1e-10f) continue; pp.Normalize();
                Vector3 E2 = S + dir * x + pp * h, W2 = S + dir * d;
                A.up.rotation = Quaternion.FromToRotation(E - S, E2 - S) * A.up.rotation;
                // keep the upper-arm roll of the clip around its new axis: re-align the forearm in the bend plane
                Vector3 Ec = A.low.position;
                A.low.rotation = Quaternion.FromToRotation(A.hand.position - Ec, W2 - Ec) * A.low.rotation;
                A.hand.rotation = handW;
            }
        }

        // ---- [rig fix] profile "rigFix": {"shoulder": 1, "maxMove": 0.08} ----
        // A converted rig can have its upper-arm pivot far from the real shoulder joint (Corona: at armpit height, 4-6 cm too
        // low / medial), so every arm rotation swings the deltoid around the wrong point (dented / dropped shoulder). At load
        // the glenohumeral centre is measured on the bind mesh (the upper-arm skin cylinder's axis, extended up to one arm
        // radius below the top of the deltoid), the UpperArm bone is moved there (children keep their world positions) and
        // the bind poses of the moved bones are updated (bp' = L2W_old * ... so the rest mesh is exactly unchanged).
        // The amount ("shoulder" 0..1) blends between the old pivot and the measured one. Bone rotations are not touched, so
        // clips still give the same local rotations as on Noa.
        void RigFix(Dictionary<string, object> cfg)
        {
            if (cfg == null) return;
            float amt = Mathf.Clamp01(cfg.F("shoulder", 0f)), maxMove = cfg.F("maxMove", 0.08f);
            // "deltoid": true = also move the pivot OUT to one arm radius inside the outermost deltoid skin (the shoulder head
            // measured on the mesh, top third of the upper arm); "out": extra lateral metres (model m); "chain": 0..1 = the
            // elbow / wrist pivots move out by that share of the lateral shift too (the arm chain off the chest)
            bool delt = cfg.B("deltoid", false); float outX = cfg.F("out", 0f), chain = Mathf.Clamp01(cfg.F("chain", 0f));
            if (amt <= 0f && !delt && Mathf.Abs(outX) < 1e-5f) return;
            var chestB = model.Find("UpperChest") ?? model.Find("Chest") ?? model.Find("Spine");
            string[] sn = { "Left", "Right" };
            var baked = new List<(SkinnedMeshRenderer smr, Vector3[] v, BoneWeight[] bw)>();
            foreach (var smr in model.skinned)
            {
                if (!smr || !smr.sharedMesh) continue;
                var m = new Mesh(); smr.BakeMesh(m, false);
                var v = m.vertices; for (int i = 0; i < v.Length; i++) v[i] = smr.transform.TransformPoint(v[i]);
                baked.Add((smr, v, smr.sharedMesh.boneWeights)); Destroy(m);
            }
            for (int sd = 0; sd < 2; sd++)
            {
                var up = model.Find(sn[sd] + "UpperArm"); var low = model.Find(sn[sd] + "LowerArm");
                if (!up || !low) continue;
                Vector3 S = up.position, E = low.position; float L = Vector3.Distance(S, E); if (L < 1e-4f) continue;
                Vector3 u = (E - S) / L;
                var sec1 = new List<Vector3>(); var sec2 = new List<Vector3>(); var topC = new List<Vector3>();
                foreach (var b in baked)
                {
                    int iu = Array.IndexOf(b.smr.bones, up); if (iu < 0) continue;
                    for (int i = 0; i < b.v.Length; i++)
                    {
                        var w = b.bw[i];
                        float wu = (w.boneIndex0 == iu ? w.weight0 : 0) + (w.boneIndex1 == iu ? w.weight1 : 0) + (w.boneIndex2 == iu ? w.weight2 : 0) + (w.boneIndex3 == iu ? w.weight3 : 0);
                        if (wu < 0.3f) continue;
                        float al = Vector3.Dot(b.v[i] - S, u);
                        if (wu >= 0.6f && al > 0.3f * L && al < 0.45f * L) sec1.Add(b.v[i]);
                        else if (wu >= 0.6f && al > 0.55f * L && al < 0.7f * L) sec2.Add(b.v[i]);
                        if (al < 0.3f * L) topC.Add(b.v[i]);
                    }
                }
                if (sec1.Count < 20 || sec2.Count < 20 || topC.Count < 20) { Debug.Log($"[PolyApp] [rig fix] {Key} {sn[sd]}: not enough arm vertices"); continue; }
                Vector3 c1 = Vector3.zero, c2 = Vector3.zero; foreach (var p in sec1) c1 += p; c1 /= sec1.Count; foreach (var p in sec2) c2 += p; c2 /= sec2.Count;
                Vector3 a = (c1 - c2).normalized;   // arm axis, pointing up to the shoulder
                float r = 0; foreach (var p in sec1) r += Vector3.ProjectOnPlane(p - c1, a).magnitude; r /= sec1.Count;
                float top = -1e9f; foreach (var p in topC) { float d = Vector3.Dot(p - c1, a); if (Vector3.ProjectOnPlane(p - c1, a).magnitude < r * 1.6f && d > top) top = d; }
                Vector3 J = c1 + a * Mathf.Max(0f, top - r);
                Vector3 mv = (J - S) * amt;
                // [rig fix] lateral: the shoulder head = one arm radius inside the outermost deltoid skin
                Vector3 Cc = chestB ? chestB.position : S;
                Vector3 lat = Vector3.ProjectOnPlane(S - Cc, Vector3.up); lat = lat.sqrMagnitude > 1e-8f ? lat.normalized : Vector3.right;
                float latMv = 0f, outer = float.NaN;
                if (delt)
                {
                    outer = -1e9f;
                    foreach (var b in baked)
                    {
                        int iu = Array.IndexOf(b.smr.bones, up); if (iu < 0) continue;
                        for (int i = 0; i < b.v.Length; i++)
                        {
                            var w = b.bw[i];
                            float wu = (w.boneIndex0 == iu ? w.weight0 : 0) + (w.boneIndex1 == iu ? w.weight1 : 0) + (w.boneIndex2 == iu ? w.weight2 : 0) + (w.boneIndex3 == iu ? w.weight3 : 0);
                            if (wu < 0.5f) continue;
                            float al = Vector3.Dot(b.v[i] - S, u); if (al < -0.15f * L || al > 0.35f * L) continue;
                            outer = Mathf.Max(outer, Vector3.Dot(b.v[i] - Cc, lat));
                        }
                    }
                    float want = outer - r * 1.05f, cur = Vector3.Dot(S + mv - Cc, lat);
                    if (outer > -1e8f && want > cur) latMv = want - cur;
                }
                latMv += outX;
                mv += lat * latMv;
                if (mv.magnitude > maxMove) mv = mv.normalized * maxMove;
                // move the pivot, keep the children where they are; bind pose of the moved bone updated (rest mesh unchanged)
                void MoveBone(Transform bn, Vector3 to)
                {
                    var kids = new List<(Transform t, Vector3 p, Quaternion q)>(); foreach (Transform c in bn) kids.Add((c, c.position, c.rotation));
                    var oldL2W = bn.localToWorldMatrix;
                    bn.position = to;
                    foreach (var k in kids) { k.t.position = k.p; k.t.rotation = k.q; }
                    var newW2L = bn.worldToLocalMatrix;
                    foreach (var b in baked)
                    {
                        int ib = Array.IndexOf(b.smr.bones, bn); if (ib < 0) continue;
                        var bp = b.smr.sharedMesh.bindposes; bp[ib] = newW2L * oldL2W * bp[ib]; b.smr.sharedMesh.bindposes = bp;
                    }
                }
                MoveBone(up, S + mv);
                Vector3 chainMv = lat * (Vector3.Dot(mv, lat) * chain);
                if (chain > 0f)
                {
                    MoveBone(low, low.position + chainMv);
                    var hd = model.Find(sn[sd] + "Hand"); if (hd) MoveBone(hd, hd.position + chainMv);
                }
                float h = Mathf.Max(1e-3f, model.maxY - model.minY);
                Debug.Log($"[PolyApp] [rig fix] {Key} {sn[sd]}UpperArm pivot moved {mv.x:F3} {mv.y:F3} {mv.z:F3} (model m; {mv.magnitude / h * 100f:F1} % of height; lateral {Vector3.Dot(mv, lat):F3}, deltoid outer {outer:F3} from chest, arm radius {r:F3}), upper arm {L:F3} -> {Vector3.Distance(up.position, low.position):F3}, chain {chainMv.magnitude:F3}");
            }
        }

        // ---- [rig debug] bind pose of every node (captured right after load, model-root space, unscaled) ----
        public struct BindNode { public string name, parent; public Vector3 lp, mp; public Quaternion lr, mr; }
        public readonly Dictionary<string, BindNode> Bind = new Dictionary<string, BindNode>();
        public string[] ClipBones => lib != null ? lib.Bones : null;
        public Transform Bone(string n) => model != null ? model.Find(n) : null;

        // [eye gaze 2026-11-25] OPT-IN (script / cast "gaze": true, set by the Director): the irises of a 3D face (look_left /
        // _right / _up / _down shapes) turn toward the look's FINAL target, measured from the posed head, so the eyes arrive
        // first and come back to the middle as the head catches up (and stay off-centre when the head turns only part way).
        // GazeYawFull / GazePitchFull = the head-relative angle that gives the full look shape. Off = gaze 0 (unchanged faces).
        public bool GazeOn;
        /// <summary>[talk open] script override of the profile's "talkOpen" (Director, cast "talk_open")</summary>
        public void SetTalkOpen(float v) { if (face3d != null) face3d.TalkOpen = Mathf.Clamp01(v); }
        public float GazeYawFull = 26f, GazePitchFull = 20f;
        Vector3 gazeFwdL, gazeUpL;
        void EyeGaze(CharState s)
        {
            float gx = 0f, gy = 0f;
            if (GazeOn && s.gazeAt.HasValue && head && gazeFwdL.sqrMagnitude > 0.5f)
            {
                Vector3 d = s.gazeAt.Value - HeadWorld;
                if (d.sqrMagnitude > 1e-4f)
                {
                    d.Normalize();
                    Vector3 f = head.rotation * gazeFwdL, u = head.rotation * gazeUpL, r = Vector3.Cross(u, f);
                    float fz = Vector3.Dot(d, f);
                    float yaw = Mathf.Atan2(Vector3.Dot(d, r), Mathf.Max(fz, 0.05f)) * Mathf.Rad2Deg;   // + = toward her right
                    float pitch = Mathf.Asin(Mathf.Clamp(Vector3.Dot(d, u), -1f, 1f)) * Mathf.Rad2Deg;   // + = up
                    gx = Mathf.Clamp(-yaw / GazeYawFull, -1f, 1f);   // the face's x: + = her left
                    gy = Mathf.Clamp(pitch / GazePitchFull, -1f, 1f);
                    if (fz < 0.2f) { float k = Mathf.Clamp01((fz + 0.2f) / 0.4f); gx *= k; gy *= k; }   // never roll the eyes back
                }
            }
            face3d.GazeX = gx; face3d.GazeY = gy;
        }
        /// <summary>[pops] drawn at the last Apply (hidden characters are not measured).</summary>
        public bool Visible => lastVisible;
        public Transform ModelRootT => modelRoot;
        public float MeshHeight;   // bind mesh height (model m)
        void CaptureBind()
        {
            Bind.Clear();
            var rootInv = Quaternion.Inverse(modelRoot.rotation);
            for (int i = 0; i < model.nodes.Length; i++)
            {
                var t = model.nodes[i]; if (!t || Bind.ContainsKey(t.name)) continue;
                Bind[t.name] = new BindNode { name = t.name, parent = t.parent && t.parent != modelRoot ? t.parent.name : null, lp = t.localPosition, lr = t.localRotation,
                    mp = modelRoot.InverseTransformPoint(t.position), mr = rootInv * t.rotation };
            }
            MeshHeight = model.maxY - model.minY;
        }
        // ---- [ground clamp 2026-11-09] whole-body hull: per bone the box (8 corners, bone space) of the skinned vertices that
        // follow it (weight >= 0.6). Exact for block characters (rigid boxes), a little generous for smooth skins. ----
        public bool GroundClamp;                       // set by the Director from the script ("ground_clamp": true)
        // [rbx seat] (profile "seat" only)
        public float SeatUnder { get; private set; }   // m from the hips bone down to the underside of the seated body (0 = not set)
        bool seatFeet; Transform[] seatLegs; float seatAnkle;
        RbxHands rbxHands;   // [rbx hands] (Roblox characters only)
        // [feel] follow-through springs (PoseSpring) + anticipation (CharState.antic); FeelDefault = profile default
        PoseSpring poseSpring; public bool IsRobloxBody { get; private set; } public float FeelDefault { get; private set; }
        public void SetFeel(float follow) { if (poseSpring != null) { poseSpring.Strength = Mathf.Clamp(follow, 0f, 2f); poseSpring.Reset(); } }
        /// <summary>[rbx hold] Roblox characters only: the palm middle and the way the palm faces (false for every other character).</summary>
        public bool RbxPalm(bool left, out Vector3 point, out Vector3 normal)
        {
            point = normal = Vector3.zero;
            return rbxHands != null && rbxHands.Palm(left ? 0 : 1, out point, out normal);
        }
        /// <summary>[rbx palm surface] Roblox characters only: the point ON the palm (measured hand thickness), for held items.</summary>
        public bool RbxPalmSurface(bool left, out Vector3 point, out Vector3 normal)
        {
            point = normal = Vector3.zero;
            return rbxHands != null && rbxHands.PalmSurface(left ? 0 : 1, out point, out normal);
        }
        /// <summary>[finger hold 2026-11-20] Characters with real finger bones AND grip points in their model.glb (VRoid dolls
        /// after tools/vroid-fingers/build.py): closes this hand in the named grip shape ("grip" = round a thin shaft,
        /// "cup" = round a cup, "hook" = bag handle; glTF pose "Hands_&lt;kind&gt;") and tells where the held thing sits:
        /// centre = the middle of the shaft / handle inside the fingers, axis = along the shaft toward the thumb side,
        /// palmN = out of the palm. Call AFTER the frame's pose. False (nothing changed) for every other character.</summary>
        public bool FingerHold(bool left, string kind, out Vector3 centre, out Vector3 axis, out Vector3 palmN, bool pose = true)
        {
            centre = axis = palmN = Vector3.zero; if (model == null || model.poses == null) return false;
            string sd = left ? "Left" : "Right";
            var c = model.Find(sd + "Hold_" + kind); var a = model.Find(sd + "HoldAxis"); var p = model.Find(sd + "HoldPalm"); var hb = model.Find(sd + "Hand");
            if (!c || !a || !p || !hb || !model.poses.TryGetValue("Hands_" + kind, out var shape) || shape == null) return false;
            if (pose)
                foreach (var kv in shape)
                {
                    if (kv.Key < 0 || kv.Key >= model.nodes.Length || !model.nodes[kv.Key]) continue;
                    if (model.nodeNames[kv.Key].StartsWith(sd, StringComparison.Ordinal)) model.nodes[kv.Key].localRotation = kv.Value;
                }
            centre = c.position; axis = (a.position - hb.position).normalized; palmN = (p.position - hb.position).normalized;
            return true;
        }
        /// <summary>[extension grip] Characters with real finger bones: poses the bones of one hand from glTF shape
        /// "Hands_&lt;kindA&gt;", blended b (0..1) toward "Hands_&lt;kindB&gt;" (null = kindA only). part = only the bones whose name
        /// contains it (e.g. "Thumb"), null = the whole hand. b up to 2 bends on past kindB. False (nothing changed) when the
        /// model has no such shape.</summary>
        public bool HandChain(bool left, string part, string kindA, string kindB, float b)
        {
            if (model == null || model.poses == null || !model.poses.TryGetValue("Hands_" + kindA, out var A) || A == null) return false;
            Dictionary<int, Quaternion> B = null; if (kindB != null) model.poses.TryGetValue("Hands_" + kindB, out B);
            string sd = left ? "Left" : "Right";
            foreach (var kv in A)
            {
                int i = kv.Key; if (i < 0 || i >= model.nodes.Length || !model.nodes[i]) continue;
                var nm = model.nodeNames[i]; if (!nm.StartsWith(sd, StringComparison.Ordinal)) continue;
                if (part != null && nm.IndexOf(part, StringComparison.Ordinal) < 0) continue;
                var q = kv.Value; if (B != null && B.TryGetValue(i, out var qb)) q = Quaternion.SlerpUnclamped(q, qb, Mathf.Clamp(b, 0f, 2f));
                model.nodes[i].localRotation = q;
            }
            return true;
        }
        /// <summary>[named hand] the script's hand verb with a shape that is not relaxed / open / fist: used when the model.glb
        /// carries a pose "Hands_&lt;name&gt;" (VRoid dolls after tools/vroid-fingers: point, shake, grip, cup, hook, carry, tray,
        /// pinch). Blends from the hand as it is. Unknown names and other characters: nothing happens (relaxed, as before).</summary>
        void NamedHand(int side, string name, float blend)
        {
            if (string.IsNullOrEmpty(name) || model == null || model.poses == null) return;
            if (name == "relaxed" || name == "open" || name == "fist") return;
            if (!model.poses.TryGetValue("Hands_" + name, out var shape) || shape == null) return;
            string sd = side == 0 ? "Left" : "Right"; float b = Mathf.Clamp01(blend);
            foreach (var kv in shape)
            {
                if (kv.Key < 0 || kv.Key >= model.nodes.Length || !model.nodes[kv.Key]) continue;
                if (model.nodeNames[kv.Key].StartsWith(sd, StringComparison.Ordinal)) model.nodes[kv.Key].localRotation = Quaternion.Slerp(model.nodes[kv.Key].localRotation, kv.Value, b);
            }
        }
        /// <summary>[forearm twist] Models with the three forearm skin joints (LowerArmTwist0/1/2, VRoid dolls after
        /// tools/vroid-fingers): the roll of the forearm and of the hand is spread evenly from the elbow to the wrist, like a
        /// real forearm, instead of all of it sitting at one joint (the "candy wrapper" wrist / elbow). Call once per frame
        /// AFTER everything that poses the arm (clips, reach, pose layers, held items). No joints = nothing happens.</summary>
        public void SpreadForearmTwist()
        {
            for (int sd = 0; sd < 2; sd++)
            {
                var A = arms[sd]; if (A == null || !A.tw0 || !A.tw1 || !A.tw2 || !A.low || !A.hand || !A.mid) continue;
                float phi = Twist(A.low, A.bLow, A.hand.localPosition);    // roll of the forearm bone against the upper arm
                float th = Twist(A.hand, A.bHand, A.mid.localPosition);    // roll of the hand against the forearm bone
                Vector3 axL = A.hand.localPosition.normalized; float T = phi + th;
                A.tw0.localRotation = Quaternion.AngleAxis(-phi, axL);              // elbow end: no roll at all
                A.tw1.localRotation = Quaternion.AngleAxis(0.5f * T - phi, axL);    // middle: half of the total
                A.tw2.localRotation = Quaternion.AngleAxis(th, axL);                // wrist end: turns with the hand
            }
        }
        /// <summary>[rbx hold] Roblox characters only: fingers closed round a held item (0 open .. 1 fist). No-op for everyone else.</summary>
        public void RbxGrip(bool left, string item)
        {
            if (rbxHands == null) return;
            string it = item ?? "";
            float c = it.Contains("sword") || it == "knife" || it == "shovel" || it == "spade" ? 1f
                    : it == "book" || it == "folder" || it == "phone" || it == "paper" || it == "letter" ? 0.4f
                    : it.Contains("purse") ? 0.85f : 0.65f;
            rbxHands.Grip(left ? 0 : 1, c);
        }
        /// <summary>[spear grip 2026-11-18] Roblox characters only: fingers closed by an exact amount (0 open .. 1 fist), for a
        /// long shaft (spear, staff) held with "shaft". No-op for everyone else.</summary>
        public void RbxGripAmount(bool left, float c) { if (rbxHands != null) rbxHands.Grip(left ? 0 : 1, Mathf.Clamp01(c)); }
        /// <summary>[expressive face 2026-11-18] script / cast "face_style": "expressive" | "classic"; null = the profile's
        /// "faceStyle" (the master girls: expressive). Only for the 3D face; every other face is unchanged.</summary>
        public void SetFaceStyle(string style)
        {
            if (face3d == null) return;
            face3d.Expressive = style == null ? faceExpressiveProfile : style.Equals("expressive", StringComparison.OrdinalIgnoreCase);
        }
        bool faceExpressiveProfile;
        public bool FaceExpressive => face3d != null && face3d.Expressive && face3d.HasExpressiveShapes;
        /// <summary>[rbx seat] seated with profile "seat"."feet": each foot goes down (or up) to the floor under the seat. The
        /// thigh and shin are re-aimed with a two-bone IK that keeps the knee on the side it is on; the foot keeps its own
        /// direction. A seat too high for the legs leaves them hanging as the clip has them.</summary>
        void SeatFeet(CharState s)
        {
            if (!seatFeet || seatLegs == null || s.seatW <= 0.001f) return;
            float w = Mathf.Clamp01(s.seatW);
            for (int sd = 0; sd < 2; sd++)
            {
                Transform up = seatLegs[sd * 3], lo = seatLegs[sd * 3 + 1], ft = seatLegs[sd * 3 + 2];
                if (!up || !lo || !ft) continue;
                Vector3 H = up.position, K = lo.position, A = ft.position;
                float l1 = (K - H).magnitude, l2 = (A - K).magnitude;
                var T = new Vector3(A.x, s.seatFloorY + seatAnkle, A.z);
                if (Mathf.Abs(T.y - A.y) < 0.004f) continue;
                Vector3 d = T - H; float dist = d.magnitude;
                if (dist > (l1 + l2) * 0.998f) { if (T.y > A.y) continue; T = H + d / dist * (l1 + l2) * 0.998f; d = T - H; dist = d.magnitude; if (T.y - (s.seatFloorY + seatAnkle) > 0.12f) continue; }
                if (dist < Mathf.Abs(l1 - l2) + 0.01f) continue;
                Vector3 dirv = d / dist, ha = (A - H).normalized;
                Vector3 pk = (K - H) - ha * Vector3.Dot(K - H, ha);
                if (pk.sqrMagnitude < 1e-6f) pk = transform.forward + Vector3.up * 0.3f;
                pk -= dirv * Vector3.Dot(pk, dirv);
                if (pk.sqrMagnitude < 1e-8f) continue;
                pk.Normalize();
                float a = (l1 * l1 - l2 * l2 + dist * dist) / (2f * dist), h = Mathf.Sqrt(Mathf.Max(0f, l1 * l1 - a * a));
                Vector3 Kn = H + dirv * a + pk * h;
                var footRot = ft.rotation;
                up.rotation = Quaternion.Slerp(up.rotation, Quaternion.FromToRotation(K - H, Kn - H) * up.rotation, w);
                Vector3 K2 = lo.position, A2 = ft.position;
                lo.rotation = Quaternion.Slerp(lo.rotation, Quaternion.FromToRotation(A2 - K2, T - K2) * lo.rotation, w);
                ft.rotation = footRot;
            }
        }
        public float GroundLift { get; private set; }  // m raised this frame by the clamp (0 = untouched)
        List<(Transform bone, Vector3 local)> hull, pts; bool hullBuilt;
        void BuildHull()
        {
            hullBuilt = true; hull = new List<(Transform, Vector3)>(); pts = new List<(Transform, Vector3)>(); ptHang = new List<bool>(); ptCat = null;
            int total = 0;
            foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>(true)) { var m = smr.sharedMesh; if (m != null && m.isReadable) total += m.vertexCount; }
            int step = Mathf.Max(1, total / 8000);
            bool hangOk = false; Vector3 hipP = Vector3.zero, downAx = Vector3.down; float hangAt = 0f;
            foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = smr.sharedMesh; if (mesh == null || !mesh.isReadable) continue;
                var bones = smr.bones; var bp = mesh.bindposes; var bw = mesh.boneWeights;
                if (bones == null || bw == null || bw.Length == 0) continue;
                var mn = new Vector3[bones.Length]; var mx = new Vector3[bones.Length]; var has = new bool[bones.Length];
                var v = new List<Vector3>(); mesh.GetVertices(v);
                // [floor sit v3] HANGING pieces never carry a sitting body: a point of the trunk (pelvis, back, head, an accessory
                // bone: not an arm, not a leg) that in the bind pose hangs lower than 35 % of the thigh under the hip joint is a
                // belt dagger, a tasset, a coat tail, long hair. Measured in the mesh's own bind space (hip joint -> knee = "down").
                // (the hip joint and the thigh are taken from any mesh of this character that is skinned to the legs: all its meshes
                // share one bind space, so a dagger that is a mesh of its own is found too)
                if (!hangOk)
                    foreach (var s2 in GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        var m2 = s2.sharedMesh; if (m2 == null) continue;
                        var b2 = s2.bones; var p2 = m2.bindposes; int iu = -1, il = -1;
                        for (int b = 0; b2 != null && b < b2.Length && b < p2.Length; b++)
                        {
                            if (!b2[b]) continue;
                            if (b2[b].name == "LeftUpperLeg") iu = b; else if (b2[b].name == "LeftLowerLeg") il = b;
                        }
                        if (iu < 0 || il < 0) continue;
                        hipP = p2[iu].inverse.MultiplyPoint3x4(Vector3.zero); Vector3 kneeP = p2[il].inverse.MultiplyPoint3x4(Vector3.zero);
                        float tl = (kneeP - hipP).magnitude;
                        if (tl > 1e-4f) { downAx = (kneeP - hipP) / tl; hangAt = 0.35f * tl; hangOk = true; break; }
                    }
                var limbBone = new bool[bones.Length];
                for (int b = 0; b < bones.Length; b++)
                    for (var q = bones[b]; q != null && q != transform; q = q.parent)
                        if (q.name == "LeftUpperLeg" || q.name == "RightUpperLeg" || q.name == "LeftUpperArm" || q.name == "RightUpperArm" || q.name == "LeftShoulder" || q.name == "RightShoulder") { limbBone[b] = true; break; }
                for (int i = 0; i < v.Count && i < bw.Length; i++)
                {
                    var w = bw[i]; int bi = w.boneIndex0;
                    if (bi < 0 || bi >= bones.Length || bi >= bp.Length || !bones[bi] || w.weight0 < 0.6f) continue;
                    var p = bp[bi].MultiplyPoint3x4(v[i]);
                    if (i % step == 0)   // [floor sit] real surface points (the boxes below are too big once a bone turns)
                    {
                        pts.Add((bones[bi], p));
                        ptHang.Add(hangOk && !limbBone[bi] && Vector3.Dot(v[i] - hipP, downAx) > hangAt);
                    }
                    if (!has[bi]) { mn[bi] = mx[bi] = p; has[bi] = true; } else { mn[bi] = Vector3.Min(mn[bi], p); mx[bi] = Vector3.Max(mx[bi], p); }
                }
                for (int b = 0; b < bones.Length; b++)
                    if (has[b]) for (int c = 0; c < 8; c++)
                        hull.Add((bones[b], new Vector3((c & 1) == 0 ? mn[b].x : mx[b].x, (c & 2) == 0 ? mn[b].y : mx[b].y, (c & 4) == 0 ? mn[b].z : mx[b].z)));
            }
        }
        /// <summary>[ground clamp] lowest world point of the posed mesh (float.MaxValue if the mesh is not readable).</summary>
        public float BodyLowest(out Vector3 at)
        {
            if (!hullBuilt) BuildHull();
            float best = float.MaxValue; at = transform.position;
            foreach (var (bone, local) in hull)
            {
                if (!bone) continue;
                var w = bone.localToWorldMatrix.MultiplyPoint3x4(local);
                if (w.y < best) { best = w.y; at = w; }
            }
            return best;
        }
        /// <summary>[floor sit] lowest point of the REAL surface (body K-th lowest point, so a dagger tip does not count; feet exact).</summary>
        public float BodyLowestReal()
        {
            if (!hullBuilt) BuildHull();
            if (pts == null || pts.Count == 0) return BodyLowest(out _);
            float r = BodyLowestSplit(out float a, out float b);
            return Mathf.Min(r, Mathf.Min(a, b));
        }
        public int HullPoints { get { if (!hullBuilt) BuildHull(); return hull.Count; } }

        // ---- [floor sit 2026-11-12] thick boots / shoes must not lift a body that sits / lies on the floor ----
        // In a ground sit the heels of thick-soled boots dip under the floor; the clamp then raised the WHOLE body and the hips
        // floated (user screenshot, pinkguard). Now: when the hips are near the floor the body rests on everything EXCEPT the
        // feet, and each foot still under the floor is lifted with a two-bone leg IK (thigh + shin re-aimed, foot keeps its turn).
        Transform[] floorLegs;
        float[] lowK;
        const float FloorSitHips = 0.42f;   // hips this close (m) above the floor = a floor pose (sit / kneel / lie)

        /// <summary>[floor sit] lowest world points: of the body without the feet, and of each foot (0 left, 1 right).</summary>
        float BodyLowestSplit(out float footL, out float footR) => BodyLowestSplit(out footL, out footR, out _, out _);

        // [floor sit v2 2026-11-12] The body rests on the lowest height where a REAL AREA of its surface is (seat, thighs, back):
        // the first 3 cm slab that holds 0.8 % of the body's surface points. A thin hanging piece (pinkguard's belt dagger:
        // 15 cm under the seat, more points than the old "K-th lowest point" allowed) can no longer hold him in the air.
        // Feet and hands are measured apart (they are placed on the floor by bending the leg / arm, they never carry the body).
        List<bool> ptHang; byte[] ptCat; int[] lowBin; float[] lowBinMin; Transform[] floorArms;
        const int LowBins = 260; const float LowBinSize = 0.01f;
        float BodyLowestSplit(out float footL, out float footR, out float handL, out float handR)
        {
            if (!hullBuilt) BuildHull();
            footL = footR = handL = handR = float.MaxValue;
            if (pts == null || pts.Count == 0) return float.MaxValue;
            if (ptCat == null || ptCat.Length != pts.Count)
            {
                ptCat = new byte[pts.Count];
                // the SHIN counts with its foot: the knee end of the thigh carries the body, a shin / boot under the floor is bent up
                // (thick greaves near the heel kept the seat ~9 cm in the air while the heel stood on the floor)
                Transform fl = floorLegs != null ? floorLegs[1] : null, fr = floorLegs != null ? floorLegs[4] : null;
                // the whole ARM counts with its hand (an arm never carries the seat; an arm under the floor bends at the elbow)
                Transform hl = floorArms != null ? floorArms[0] : null, hr = floorArms != null ? floorArms[3] : null;
                for (int i = 0; i < pts.Count; i++)
                {
                    var b = pts[i].bone; if (!b || (ptHang != null && i < ptHang.Count && ptHang[i])) { ptCat[i] = 9; continue; }
                    if (fl && (b == fl || b.IsChildOf(fl))) ptCat[i] = 1;
                    else if (fr && (b == fr || b.IsChildOf(fr))) ptCat[i] = 2;
                    else if (hl && (b == hl || b.IsChildOf(hl))) ptCat[i] = 3;
                    else if (hr && (b == hr || b.IsChildOf(hr))) ptCat[i] = 4;
                }
                lowBin = new int[LowBins]; lowBinMin = new float[LowBins];
            }
            for (int i = 0; i < LowBins; i++) { lowBin[i] = 0; lowBinMin[i] = float.MaxValue; }
            float y0 = transform.position.y - 1.0f; int nBody = 0;
            for (int i = 0; i < pts.Count; i++)
            {
                byte cat = ptCat[i]; if (cat == 9) continue;
                var (bone, local) = pts[i];
                if (!bone) continue;
                float y = bone.localToWorldMatrix.MultiplyPoint3x4(local).y;
                switch (cat)
                {
                    case 1: if (y < footL) footL = y; break;
                    case 2: if (y < footR) footR = y; break;
                    case 3: if (y < handL) handL = y; break;
                    case 4: if (y < handR) handR = y; break;
                    default:
                        nBody++;
                        int bi = Mathf.Clamp((int)((y - y0) / LowBinSize), 0, LowBins - 1);
                        lowBin[bi]++; if (y < lowBinMin[bi]) lowBinMin[bi] = y;
                        break;
                }
            }
            // low-poly block bodies have only a few points on a flat seat: a handful in the lowest 3 cm is enough (hanging
            // pieces are already left out above), which also ignores one or two stray points
            int need = Mathf.Clamp(nBody / 1500, 2, 6);
            for (int i = 0; i + 2 < LowBins; i++)
            {
                if (lowBin[i] == 0 || lowBin[i] + lowBin[i + 1] + lowBin[i + 2] < need) continue;
                return lowBinMin[i];
            }
            return float.MaxValue;
        }

        /// <summary>[floor sit] raises one foot by `lift` metres: the thigh and shin are re-aimed (knee keeps its side).</summary>
        void LiftFoot(int sd, float lift)
        {
            if (floorLegs == null || lift <= 0.001f) return;
            LiftLimb(floorLegs[sd * 3], floorLegs[sd * 3 + 1], floorLegs[sd * 3 + 2], lift);
        }
        /// <summary>[floor sit] the same for a hand that is under the floor (the elbow bends).</summary>
        void LiftHand(int sd, float lift)
        {
            if (floorArms == null || lift <= 0.001f) return;
            LiftLimb(floorArms[sd * 3], floorArms[sd * 3 + 1], floorArms[sd * 3 + 2], lift);
        }
        /// <summary>Moves the end of a two-bone limb up (lift &gt; 0) or down (lift &lt; 0) by re-aiming both bones; the end keeps its turn.</summary>
        void LiftLimb(Transform up, Transform lo, Transform ft, float lift)
        {
            if (!up || !lo || !ft || Mathf.Abs(lift) <= 0.001f) return;
            Vector3 H = up.position, K = lo.position, A = ft.position, T = A + Vector3.up * lift;
            float l1 = (K - H).magnitude, l2 = (A - K).magnitude;
            Vector3 d = T - H; float dist = d.magnitude;
            if (dist > (l1 + l2) * 0.998f) { T = H + d / dist * (l1 + l2) * 0.998f; d = T - H; dist = d.magnitude; }
            if (dist < Mathf.Abs(l1 - l2) + 0.01f) return;
            Vector3 dirv = d / dist, ha = (A - H).normalized;
            Vector3 pk = (K - H) - ha * Vector3.Dot(K - H, ha);
            if (pk.sqrMagnitude < 1e-6f) pk = transform.forward + Vector3.up * 0.3f;
            pk -= dirv * Vector3.Dot(pk, dirv);
            if (pk.sqrMagnitude < 1e-8f) return;
            pk.Normalize();
            float a = (l1 * l1 - l2 * l2 + dist * dist) / (2f * dist), h = Mathf.Sqrt(Mathf.Max(0f, l1 * l1 - a * a));
            Vector3 Kn = H + dirv * a + pk * h;
            var footRot = ft.rotation;
            up.rotation = Quaternion.FromToRotation(K - H, Kn - H) * up.rotation;
            Vector3 K2 = lo.position, A2 = ft.position;
            lo.rotation = Quaternion.FromToRotation(A2 - K2, T - K2) * lo.rotation;
            ft.rotation = footRot;
        }

        /// <summary>[hand trace] world position of the hand bone (0 left, 1 right), or null.</summary>
        public Vector3? HandWorld(int side) => side >= 0 && side < 2 && arms[side] != null ? arms[side].hand.position : (Vector3?)null;

        // [tint] cast "color" / "tint": multiplies the character's main body materials (never the face / eyes) by a colour so one
        // model can play several bots. Materials are per-instance (GlbLoader builds them on every Load); the original colour is
        // remembered, so calling this again (script reload) never stacks, and a null colour restores the original.
        Dictionary<Material, Color> tintBase;
        public void SetTint(string colorText, float amount)
        {
            if (renderers == null || IsExtra) return; // [extras] colours come from the outfit
            Color col = Color.white;
            bool on = !string.IsNullOrEmpty(colorText) && ColorUtility.TryParseHtmlString(colorText.Trim(), out col);
            float a = Mathf.Clamp01(amount);
            if (!on && tintBase == null) return;
            if (tintBase == null) tintBase = new Dictionary<Material, Color>();
            var mul = Color.Lerp(Color.white, col, on ? a : 0f);
            foreach (var r in renderers)
            {
                if (r == null) continue;
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null || !m.HasProperty("_BaseColor")) continue;
                    string n = m.name ?? "";
                    if (n.IndexOf("face", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("eye", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    if (!tintBase.TryGetValue(m, out var orig)) { orig = m.GetColor("_BaseColor"); tintBase[m] = orig; }
                    m.SetColor("_BaseColor", new Color(orig.r * mul.r, orig.g * mul.g, orig.b * mul.b, orig.a));
                }
            }
        }

        public Vector3 HeadWorld => extra != null ? extra.FaceWorld : head ? head.TransformPoint(EyeLocal) : transform.position + Vector3.up * Height * 0.93f;

        // ---- [extras] cast type "extra": Noa's skeleton (no mesh) + a procedural cartoon body (ExtraBody / ExtraKit)
        ExtraBody extra; ExtraLook extraLook;
        /// <summary>[extras] build signature (outfit, seed, colours ...): the cast member is rebuilt when it changes.</summary>
        public string ExtraSig;
        public bool IsExtra => extraLook != null;
        /// <summary>[talk head] block character (profile type "mcskin"): no mouth, so talking moves the head, floating dialogue on.</summary>
        public bool IsBlock { get; private set; }
        /// <summary>[extras] eye height above the hips (m) for camera framing; -1 = use the height rule.</summary>
        public float EyeAboveHips => extra != null ? extra.EyeAboveHips : perfEyeAboveHips;
        float perfEyeAboveHips = -1f;   // [perform] measured at load (bind pose); -1 = the height rule
        public uint Seed => seed;

        public static PolyCharacter LoadExtra(CastDef c, Transform parent)
        {
            GameObject go = null;
            try
            {
                string dir = PolyPaths.Character("noa");
                go = new GameObject("Character_extra");
                if (parent) go.transform.SetParent(parent, false);
                var pc = go.AddComponent<PolyCharacter>();
                pc.Key = "extra";
                pc.extraLook = ExtraKit.Resolve(c.raw ?? new Dictionary<string, object>(), c.id);
                pc.ExtraSig = ExtraBody.Signature(c);
                pc.Init(dir);
                return pc;
            }
            catch (Exception e)
            {
                Debug.LogError("PolyCharacter: failed to build extra '" + c?.id + "': " + e);
                if (go) Destroy(go);
                return null;
            }
        }
        public Vector3 ChestWorld => chest ? chest.TransformPoint(ChestLocal) : transform.position + Vector3.up * Height * 0.72f;

        // ------------------------------------------------------------------ loading
        /// <summary>[cast hologram] the script cast's "hologram" turned into hologram settings (null = none given).
        /// true = hologram in the character's OWN colours; false = never a hologram (even if the profile says so);
        /// {...} = settings ("own": false = the classic one-colour hologram like VERA).</summary>
        public static Dictionary<string, object> CastHologram(CastDef c)
        {
            if (c?.raw == null || !c.raw.TryGetValue("hologram", out var v) || v == null) return null;
            if (v is bool b) return b ? new Dictionary<string, object> { { "own", true } } : new Dictionary<string, object> { { "off", true } };
            if (v is Dictionary<string, object> d) { var o = new Dictionary<string, object>(d); if (!o.ContainsKey("own")) o["own"] = true; return o; }
            return null;
        }
        public string HoloSig;   // [cast hologram] reload the character when the cast's hologram changes

        public static PolyCharacter Load(string key, Transform parent, Dictionary<string, object> castHolo = null)
        {
            GameObject go = null;
            try
            {
                string dir = PolyPaths.Character(key);
                string glbPath = Path.Combine(dir, "model.glb");
                if (!File.Exists(glbPath)) { Debug.LogError("PolyCharacter: missing " + glbPath); return null; }

                go = new GameObject("Character_" + key);
                if (parent) go.transform.SetParent(parent, false);
                var pc = go.AddComponent<PolyCharacter>();
                pc.Key = key;
                pc.castHolo = castHolo;
                pc.HoloSig = castHolo == null ? null : Json.Write(castHolo, false);
                pc.Init(dir);
                return pc;
            }
            catch (Exception e)
            {
                Debug.LogError("PolyCharacter: failed to load '" + key + "': " + e);
                if (go) Destroy(go);
                return null;
            }
        }

        void Init(string dir)
        {
            seed = Fnv(Key ?? "");

            Dictionary<string, object> profile = null;
            string pp = Path.Combine(dir, "profile.json");
            if (File.Exists(pp)) profile = Json.Parse(File.ReadAllText(pp)) as Dictionary<string, object>;
            if (IsExtra)
            {
                // [extras] Noa's arm-rest settings, no hair / chest springs, a wider body for the hanging-arm IK (the bean)
                profile = profile ?? new Dictionary<string, object>();
                profile.Remove("physics"); profile.Remove("measureArm"); profile.Remove("aliases");
                profile["armBody"] = new Dictionary<string, object> { { "hip", 0.27 }, { "belly", 0.22 }, { "thigh", 0.15 } };
            }

            // [paint] a texture cleaned in the Paint studio (Documents/PolyApp/Characters/<key>/model.glb) replaces the bundled one
            string glb = Path.Combine(dir, "model.glb"), painted = PaintKit.OverridePath(Key ?? "");
            if (File.Exists(painted) && !IsExtra) glb = painted;
            model = IsExtra ? GlbLoader.LoadSkeleton(glb, transform, "Model") : GlbLoader.Load(glb, transform, "Model");
            modelRoot = model.root.transform;

            // [rbx shape] Roblox characters only: the saved Body / Hair / Outfit shape (Documents/PolyApp/Characters/<key>/shape.json,
            // made in the Paint studio) reshapes the rest mesh + joints here, before anything measures the bind pose
            float shapeH = 1f;
            if (!IsExtra && profile != null && profile.S("type", "") == "roblox")
            {
                float h0 = model.maxY - model.minY; var shp = RbxShape.Load(Key);
                // [shape height only 2026-11-13] a shape that only changes the height is a UNIFORM scale of the whole model.
                // The vertex reshape works on the body mesh alone: the separate face mesh (3D face) and clothes kept their
                // old size on the moved joints - a giantess's face came out stretched (chin / cheeks) or small in her head
                float onlyH = shp != null ? shp.B("height") : 1f;
                if (shp != null && Mathf.Abs(onlyH - 1f) > 1e-4f) { shp.SetB("height", 1f); if (shp.IsDefault) { shapeH = onlyH; shp = null; } else shp.SetB("height", onlyH); }
                try { if (shp != null && RbxRig.ApplyTo(model, shp)) shapeH = shp.B("height") * (profile.Has("height") && h0 > 1e-4f ? (model.maxY - model.minY) / h0 : 1f); }
                catch (Exception e) { Debug.LogWarning("[PolyApp] [rbx shape] " + Key + ": " + e.Message); }
            }
            ShapeScale = shapeH;
            // [rbx hands] Roblox characters only: two curl bones per hand (open / relaxed / fist); model.glb is not changed
            rbxHands = null;
            // [finger hold 2026-11-20] a doll with REAL finger bones (VRoid dolls after tools/vroid-fingers) uses them, not the two
            // made-up curl bones (those would fold its palm in half)
            if (!IsExtra && profile != null && profile.S("type", "") == "roblox" && !(profile.Get("hands") is bool hb0 && !hb0)
                && model.Find("LeftIndexProximal") == null && model.Find("RightIndexProximal") == null)
            {
                try { rbxHands = RbxHands.Build(model); }
                catch (Exception e) { Debug.LogWarning("[PolyApp] [rbx hands] " + Key + ": " + e.Message); rbxHands = null; }
            }
            // [feel] follow-through / overlap springs on the upper body: ON for Roblox characters (profile "feel" or the
            // script's "feel" overrides), off for everyone else (finished films with block / Noa bodies render unchanged)
            poseSpring = null; IsRobloxBody = !IsExtra && profile != null && profile.S("type", "") == "roblox";
            try { poseSpring = PoseSpring.Build(n => model.Find(n)); } catch (Exception e) { Debug.LogWarning("[PolyApp] [feel] " + e.Message); }
            FeelDefault = IsRobloxBody ? (profile.Has("feel") ? profile.F("feel", 1f) : 1f) : 0f;
            if (poseSpring != null) poseSpring.Strength = FeelDefault;
            float measured = model.maxY > model.minY ? model.maxY - model.minY : 1.7f;
            Height = (IsExtra ? extraLook.height : profile != null ? profile.F("height", measured) : measured) * shapeH;
            // [mood tags] profile "moodFromTags": { "tag": "mood", ... } (or true = defaults): line emotion tags set the face
            MoodTags = null;
            if (profile != null && profile.Get("moodFromTags") is Dictionary<string, object> mt)
            { MoodTags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); foreach (var kv in mt) if (kv.Value is string sv) MoodTags[kv.Key] = sv; }
            if (Height <= 0) Height = measured;
            if (IsExtra) MoodTags = ExtraKit.DefaultMoodTags();
            // [no blush] profile "noBlush": true = blush / shy / embarrassed face frames are never shown (neutral instead)
            noBlush = profile != null && profile.Get("noBlush") is bool nbv && nbv;
            // [role clips] profile "clips": {"idle": .., "walk": .., "run": ..} = this character's OWN default clips (block
            // characters: from their preset, never Noa's); a script's cast "gait" / "run_gait" still wins
            RoleClips.Clear();
            if (profile?.O("clips") is Dictionary<string, object> rc) foreach (var kv in rc) if (kv.Value is string cs && cs.Length > 0) RoleClips[kv.Key] = cs;

            // [rbx seat] profile "seat": {"under": m, "feet": true} (Roblox avatars, written by rbx_custom_anims.py): the seated body
            // ends `under` m below the hips bone (thick thighs), so the hips go that far above the seat top; "feet" = the feet are
            // planted on the floor under the seat (two-bone IK), whatever the seat height. No "seat" entry = nothing changes.
            SeatUnder = 0f; seatFeet = false;
            if (profile?.O("seat") is Dictionary<string, object> seatO) { SeatUnder = Mathf.Max(0f, seatO.F("under", 0f)) * shapeH; seatFeet = seatO.Get("feet") is bool sfb && sfb; }

            RigFix(profile?.O("rigFix"));   // [rig fix] joint centres moved to the anatomy (bind poses updated, rest mesh unchanged)
            CaptureBind();   // [rig debug] before any scaling / clip
            hips = model.Find("Hips");
            head = model.Find("Head");
            neck = model.Find("Neck");
            chest = model.Find("UpperChest") ?? model.Find("Chest") ?? model.Find("Spine");
            if (head && chest) headBind = Quaternion.Inverse(chest.rotation) * head.rotation;   // [neck follows head] head vs chest at bind, before any clip
            if (head && chest) { chinChestR = Quaternion.Inverse(chest.rotation) * transform.right; chinChestF = Quaternion.Inverse(chest.rotation) * transform.forward; chinFace = Quaternion.Inverse(head.rotation) * transform.forward; }   // [chin guard]
            chinProfile = profile != null && profile.ContainsKey("chinGuard") ? profile.F("chinGuard", 12f) : -1f; chinLimit = -1f;
            if (neck) neckPos0 = neck.localPosition;                                            // [neck drop]
            neckDrop = profile != null ? Mathf.Clamp(profile.F("neckDrop", 0f), 0f, 40f) * 0.01f : 0f;
            // [talk clip] profile "talkClip" / "talkWeight" / "sitTalkClip": the body clip layered on while she speaks
            // (Director). Defaults = the old fixed values: ual_idle_talking at 0.55, ual_sitting_talking (sit weight stays 0.8).
            TalkClip = profile?.S("talkClip", null) ?? "ual_idle_talking";
            SitTalkClip = profile?.S("sitTalkClip", null) ?? "ual_sitting_talking";
            SitClip = profile?.S("sitClip", null);   // [sit clip] the seated idle of this character (default: ual_sitting_idle)
            TalkWeight = profile != null ? Mathf.Clamp01(profile.F("talkWeight", 0.55f)) : 0.55f;
            StrideScale = profile != null ? Mathf.Clamp(profile.F("strideScale", 1f), 0.4f, 2f) : 1f;   // [stride scale]
            Male = (profile?.S("gender", "") ?? "").ToLowerInvariant() == "male";   // [male walk] picks a male walk when the profile names none
            SitMoves = !(profile?.Get("sitMoves") is bool smb && !smb);   // [mb sit] profile "sitMoves": false = the old sit / stand blend
            Perform = profile != null && profile.B("perform", false);   // [perform] acting layer (Character/Performer.cs; the Pinky Series dolls)
            // [masked] a face the camera cannot read (a VRoid mask accessory on the face; profile "masked" true / false overrides): the
            // performer engine gives his head and shoulders more of the acting (judge round 13: Pinky's reactions did not read)
            Masked = false;
            if (profile?.Get("masked") is bool mkb) Masked = mkb;
            else if (model != null && model.materialNames != null)
                foreach (var mn in model.materialNames) { var ml = (mn ?? "").ToLowerInvariant(); if (ml.Contains("accessory") && ml.Contains("mask")) { Masked = true; break; } }
            ActionOverrides = null;   // [action clips]
            if (profile?.O("actionClips") is Dictionary<string, object> acm)
            {
                ActionOverrides = new Dictionary<string, string>();
                foreach (var kv in acm) if (kv.Value is string sv && sv.Length > 0) ActionOverrides[kv.Key] = sv;
            }
            lUpper = model.Find("LeftUpperArm"); lLower = model.Find("LeftLowerArm");
            rUpper = model.Find("RightUpperArm"); rLower = model.Find("RightLowerArm");
            // [pose edit] joints of script "pose" events / the pose editor (PoseJoints order)
            jointBones = new Transform[PoseJoints.Count];
            for (int j = 0; j < PoseJoints.Count; j++) jointBones[j] = model.Find(PoseJoints.Bones[j]) ?? (j == PoseJoints.Chest ? model.Find("UpperChest") : null);
            if (hips)
            {
                hipsRest = hips.localPosition;
                hipsRestModel = modelRoot.InverseTransformPoint(hips.position);
            }

            // scale so the character stands Height tall, feet on the root
            modelScale = Height / measured;
            if (IsExtra && head)
            {
                // [extras] the skeleton is shorter than the drawn figure: head bone at Height - .92 x head diameter (the big
                // round head sits on top of it), so the bean torso + hose legs get the rest
                float headY = modelRoot.InverseTransformPoint(head.position).y - model.minY;
                modelScale = Mathf.Max(0.1f, (Height - 0.92f * extraLook.headK * Height) / Mathf.Max(0.1f, headY));
            }
            modelRoot.localScale = Vector3.one * modelScale;
            modelRoot.localPosition = new Vector3(0f, -model.minY * modelScale, 0f);
            // [rbx seat] leg bones + the ankle's height above the sole (bind pose)
            seatLegs = null;
            floorLegs = new[] { model.Find("LeftUpperLeg"), model.Find("LeftLowerLeg"), model.Find("LeftFoot"), model.Find("RightUpperLeg"), model.Find("RightLowerLeg"), model.Find("RightFoot") };   // [floor sit]
            floorArms = new[] { model.Find("LeftUpperArm"), model.Find("LeftLowerArm"), model.Find("LeftHand"), model.Find("RightUpperArm"), model.Find("RightLowerArm"), model.Find("RightHand") };
            ptCat = null; SitBind();   // [sit styles] bind pose of the bones the ground-sit styles drive
            if (seatFeet)
            {
                seatLegs = new[] { model.Find("LeftUpperLeg"), model.Find("LeftLowerLeg"), model.Find("LeftFoot"), model.Find("RightUpperLeg"), model.Find("RightLowerLeg"), model.Find("RightFoot") };
                if (seatLegs[2]) seatAnkle = (modelRoot.InverseTransformPoint(seatLegs[2].position).y - model.minY) * modelScale;
            }

            // motions: bundled clips + the user's own (Documents/PolyApp/Characters/<key>: Mixamo downloads, imports, MotionBricks)
            charDir = dir;
            LoadClips();

            // hands
            float fistBoost = profile != null ? profile.F("fistBoost", 1f) : 1f;
            BuildHands(fistBoost);
            BuildArms();   // [arm rest] (needs the bind pose: before any clip is applied)
            ReadArmBody(profile);
            ShoulderFix(profile?.O("shoulderFix"));   // [shoulder fix] (bind pose too)
            BuildThighs(profile?.O("armBody"));       // [thigh guard] (bind pose)
            ReadArmRef(profile?.O("armRef"));         // [arm ref]
            BuildTorso(profile?.O("armBody"));        // [chest guard] (bind pose)
            BuildHalfJoints();                        // [half joints] armpit helper bones (model nodes "<Side>ArmpitHalf")
            ReadRetarget(profile?.O("armRetarget"));  // [arm retarget]
            ReadRelax(profile?.O("relax"));           // [relax]
            ReadSitSpine(profile?.O("sitSpine"));     // [sit spine]
            InitStand(profile, pp);                   // [stand pose] (bind pose)
            // [perform] the camera frames performers on their OWN eye height above the hips (bind pose), not the Noa ratio
            // (.35 x height): VRoid proportions (high hips, height incl. hair) put that rule ~7 cm above Alicia's eyes, so her
            // close shots cut her face at the bottom of the frame
            perfEyeAboveHips = Perform && head && hips ? Mathf.Max(.2f, HeadWorld.y - hips.position.y) : -1f;
            InitSit(profile?.O("sit"));               // [sit pose] (bind pose; profile "sit" only)
            InitClavKeep(profile?.O("clavKeep"));     // [clav keep] (bind pose; profile "clavKeep" only)
            InitFootLevel(profile);                   // [foot level] (bind pose)
            if (profile?.O("armBody") is Dictionary<string, object> ab && ab.ContainsKey("measure")) MeasureBody();
            if (profile != null && profile.ContainsKey("measureArm")) MeasureArm();

            // materials + renderers
            var rl = new List<Renderer>(model.renderers);
            renderers = rl.ToArray();
            string faceMat = null;
            string ffPath = Path.Combine(dir, "faceframes.json");
            if (!IsExtra) face3d = Face3D.TryCreate(model.skinned);
            if (face3d != null) Debug.Log($"[PolyApp] [face3d] {Key}: 3D face ({face3d.smr.sharedMesh.blendShapeCount} shapes), faceframes.json not used");
            if (face3d != null && profile != null && profile.Has("talkOpen")) face3d.TalkOpen = Mathf.Clamp01(profile.F("talkOpen", 1f));
            if (face3d != null && profile != null && profile.Get("faceGain") is Dictionary<string, object> fgain) face3d.SetGain(fgain);   // [face gain] (opt-in)
            faceExpressiveProfile = face3d != null && profile != null && profile.S("faceStyle", "") == "expressive";   // [expressive face]
            if (face3d != null) face3d.Expressive = faceExpressiveProfile;
            if (face3d != null && head) { gazeFwdL = Quaternion.Inverse(head.rotation) * transform.forward; gazeUpL = Quaternion.Inverse(head.rotation) * transform.up; }   // [eye gaze] (bind pose)
            neckFollow = profile != null && profile.ContainsKey("neckFollowsHead") ? Mathf.Clamp01(profile.F("neckFollowsHead", 0f)) : (face3d != null ? 1f : 0f);
            if (File.Exists(ffPath) && !IsExtra && face3d == null)
            {
                try
                {
                    face = FaceFrames.Load(File.ReadAllText(ffPath));
                    face.SourcePath = ffPath;   // [face tuner] saves go back into this file
                    faceMat = face.MaterialName;
                    Debug.Log($"[PolyApp] [face] {Key} moods: {string.Join(",", face.MoodNames)}");
                }
                catch (Exception e) { Debug.LogWarning("PolyCharacter: faceframes failed: " + e.Message); face = null; }
            }
            for (int i = 0; i < model.materials.Length; i++)
            {
                var m = model.materials[i];
                if (!m) continue;
                // [face brow layer] a material named "VRFaceBrow_" + the face material (painted-doll face kits, e.g. Owliee) shares the
                // live face texture: its alpha holds only the brows, and "VRFaceBrow" + profile "browsOverHair" draw them over a close fringe
                bool isFace = faceMat != null && i < model.materialNames.Length && (model.materialNames[i] == faceMat || model.materialNames[i] == "VRFaceBrow_" + faceMat);
                // [rbx metal] Roblox metal armour keeps the polish from its own metal map (GlbLoader): resetting it to 0.3 made
                // the plates rough, so they showed a blurred pale sky instead of dark polished steel
                if (!m.IsKeywordEnabled("_METALLICSPECGLOSSMAP"))
                {
                    SetF(m, "_Smoothness", isFace ? 0.35f : 0.3f);
                    SetF(m, "_Metallic", 0f);
                }
                if (isFace && face != null)
                {
                    Texture old = m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap") : null;
                    if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", face.Texture);
                    if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", face.Texture);
                    if (old is Texture2D ot && ot != face.Texture)
                    {
                        model.textures.Remove(ot);
                        Destroy(ot);
                    }
                }
            }
            // [block skin] block characters (profile "type": "mcskin"): skin.png in the character folder IS the skin (the Paint
            // studio's block mode saves it there), so a recolour shows without a rebake. Point-sampled, no mips.
            IsBlock = profile != null && profile.S("type", "") == "mcskin";   // [talk head] no mouth: the head talks
            if (IsBlock) ApplyBlockSkin(Path.Combine(dir, "skin.png"));
            // [eye transition] eye changes go old -> blink -> new: ON for block characters, profile "eyeTransition": true / false overrides
            if (face != null) face.Transitions = profile != null && profile.Get("eyeTransition") is bool etv ? etv : IsBlock;
            // [rbx metal] Roblox metal armour: its own reflection capture so it reads as silver (RbxMetalProbe.cs); others unchanged
            if (!IsExtra && RbxMetalProbe.Needed(renderers) && GetComponent<RbxMetalProbe>() == null) gameObject.AddComponent<RbxMetalProbe>().height = Height;
            foreach (var smr in model.skinned)
            {
                smr.updateWhenOffscreen = false;
                // rootBone = Hips: generous box around it (covers sit / lie / crouch), model metres
                smr.localBounds = new Bounds(Vector3.zero, new Vector3(2.4f, 2.4f, 2.4f));
            }
            // [hologram] profile "hologram": {...} = drawn as a floating see-through hologram (VERA); others unchanged
            // [cast hologram] the script's cast "hologram" wins over the profile (same character: hologram early, real later)
            holo = IsExtra ? null : castHolo != null ? (castHolo.ContainsKey("off") ? null : castHolo) : profile?.O("hologram");
            if (holo != null) ApplyHologram(faceMat);

            // physics
            if (profile != null)
                springs = SpringBones.Build(profile.O("physics"), model.nodes, model.Find, transform, modelScale);
            // [soft sway] hair / skirt / ears of VRoid dolls follow through without bones (SoftSway.cs); others: null
            // [sec chains] real skirt / hair / ear / tail chains (tools/vroid-springs); a doll that has them needs no soft sway
            try { sec = IsExtra ? null : SecChains.Build(model.nodes, model.Find, transform, profile != null ? profile.Get("chains") : null); }
            catch (Exception e) { sec = null; Debug.LogWarning("[PolyApp] [sec chains] " + e.Message); }
            if (sec != null && profile != null && profile.Get("perform") is bool secPerf && secPerf) { sec.InelasticLimit = true; sec.SoftLimbPush = true; }   // [performer hair]
            try { sway = IsExtra || sec != null ? null : SoftSway.Build(renderers, model.Find, profile != null ? profile.Get("sway") : null, modelScale); }
            catch (Exception e) { sway = null; Debug.LogWarning("[PolyApp] [soft sway] " + e.Message); }
            // [face light] profile "faceLight": 0..1 (opt-in, VRoid dolls): the face skin / mouth are shaded from the camera side
            // like VRoid Studio's preview, so a scene light from above or behind no longer lays the shade tone over the chin
            // and jaw (it read as a beard). 0 / absent = the scene light, as before.
            if (profile != null && profile.F("faceLight", 0f) > 0f && model.materials != null)
                foreach (var fm in model.materials)
                    if (fm != null && fm.shader != null && fm.shader.name == "PolyApp/CharacterToon" && (fm.name.StartsWith("VRFaceSkin") || fm.name.StartsWith("VRFaceMouth")))
                        fm.SetFloat("_FaceLight", Mathf.Clamp01(profile.F("faceLight", 0f)));
            // [brows over hair] profile "browsOverHair": metres (opt-in, VRoid dolls; ~0.04): the eyebrows show through a fringe
            // that lies that close in front of them, as anime faces do. 0 / absent = hidden behind the hair, as before.
            if (profile != null && profile.F("browsOverHair", 0f) > 0f && model.materials != null)
                foreach (var bm in model.materials)
                    if (bm != null && bm.shader != null && bm.shader.name == "PolyApp/CharacterToon" && bm.name.StartsWith("VRFaceBrow"))
                        bm.SetFloat("_ThroughHair", Mathf.Clamp(profile.F("browsOverHair", 0f), 0f, 0.08f));
            // [anime HQ] the Genshin / Wuthering Waves style shading of PolyApp/CharacterToon (_HQ, see the shader) for the Pinky
            // Series dolls (profile "perform": true) or any VRoid doll with profile "toonHQ": true ("toonHQ": false = classic).
            // Scoped: every other doll and every older film without these dolls renders as before. The ink outline shells and
            // the see-through eye layers keep the classic shading.
            if (profile != null && model.materials != null && (profile.Get("toonHQ") is bool thq ? thq : profile.Get("perform") is bool tpf && tpf))
                foreach (var hm in model.materials)
                {
                    if (hm == null || hm.shader == null || hm.shader.name != "PolyApp/CharacterToon") continue;
                    string hn = hm.name ?? "";
                    bool face = hn.StartsWith("VRFaceSkin") || hn.StartsWith("VRFaceMouth");
                    if (hn.IndexOf("Ink", StringComparison.Ordinal) >= 0 || (hn.StartsWith("VRFace") && !face) || hm.renderQueue >= 3000) continue;
                    hm.SetFloat("_HQ", 1f);
                    hm.SetFloat("_HQFace", face ? 1f : 0f);
                    hm.SetFloat("_HQHair", hn.IndexOf("_HAIR", StringComparison.OrdinalIgnoreCase) >= 0 ? 1f : 0f);
                    hm.SetFloat("_HQSkin", face || hn.StartsWith("VRBody") ? 1f : 0f);
                    if (hn.StartsWith("VRFaceSkin")) (hqFace ??= new List<Material>()).Add(hm);   // [blush] set every frame (see the face)
                }
            if (profile != null && (profile.Get("toonHQ") is bool thq2 ? thq2 : profile.Get("perform") is bool tpf2 && tpf2)) HQSleeveSetup();

            if (IsExtra)
            {
                extra = new ExtraBody(this, extraLook);
                extra.Build();
                renderers = extra.Renderers.ToArray();
            }
        }

        string charDir;

        // [sleeves] wide sleeves squash against the body (the shader's SleeveWS): the cloth vertices weighted to a forearm / hand
        // are marked once (vertex colour alpha), and every frame four bands of her measured cross-section (the solid-body torso
        // slices: hips, belly, chest, upper chest) go to the cloth materials. Owner: "fix the sleeve"; judge round 6: clearing
        // Pinky's bell sleeves by swinging his arms out read as an A-pose (the arm swing-out is now capped at 3.5 cm).
        List<Material> hqSleeve; int[] slvRow;
        void HQSleeveSetup()
        {
            foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var m = smr.sharedMesh; if (!m || !m.isReadable) continue;
                var mats = smr.sharedMaterials; var bones = smr.bones; var bw = m.boneWeights;
                if (bw == null || bw.Length != m.vertexCount || bones == null) continue;
                Color32[] col = null; int nMark = 0;
                for (int sub = 0; sub < m.subMeshCount && sub < mats.Length; sub++)
                {
                    var mt = mats[sub];
                    if (!mt || mt.shader == null || mt.shader.name != "PolyApp/CharacterToon" || (mt.name ?? "").IndexOf("_CLOTH", StringComparison.Ordinal) < 0) continue;
                    var tris = m.GetTriangles(sub); int before = nMark;
                    foreach (int vi in tris)
                    {
                        var w = bw[vi]; if (w.weight0 < .4f || w.boneIndex0 < 0 || w.boneIndex0 >= bones.Length || !bones[w.boneIndex0]) continue;
                        string bn = bones[w.boneIndex0].name;
                        if (!bn.Contains("LowerArm") && !bn.Contains("Hand")) continue;
                        if (col == null)
                        {
                            var c0 = m.colors32; col = c0 != null && c0.Length == m.vertexCount ? c0 : new Color32[m.vertexCount];
                            if (c0 == null || c0.Length != m.vertexCount) for (int k = 0; k < col.Length; k++) col[k] = new Color32(255, 255, 255, 0);
                            else for (int k = 0; k < col.Length; k++) col[k].a = 0;
                        }
                        if (col[vi].a == 0) { col[vi].a = 255; nMark++; }
                    }
                    if (nMark > before) (hqSleeve ??= new List<Material>()).Add(mt);
                }
                if (col != null) m.colors32 = col;
                if (nMark > 0) Debug.Log($"[PolyApp] [sleeves] {Key}: {nMark} sleeve vertices squash against the body ({smr.name})");
            }
        }

        void HQSleeves()
        {
            if (hqSleeve == null || torso == null || torso.Length == 0 || !hips) return;
            float hs = Height / 1.7f;
            if (slvRow == null)
            {
                // the slice nearest each band height (relative to the hips bone): the hip / thigh side, the belly, the chest, the upper chest
                float[] want = { -.11f, -.01f, .14f, .28f };
                slvRow = new int[4];
                for (int r = 0; r < 4; r++)
                {
                    int bi = -1; float bd = 1e9f;
                    for (int k = 0; k < torso.Length; k++)
                    {
                        if (!torso[k].bone) continue;
                        float dy = Mathf.Abs(torso[k].bone.TransformPoint(torso[k].c).y - hips.position.y - want[r] * hs);
                        if (dy < bd) { bd = dy; bi = k; }
                    }
                    slvRow[r] = bi;
                }
            }
            var C = new Vector4[4]; var Rr = new Vector4[4]; var Ff = new Vector4[4]; var B = Vector4.zero;
            for (int r = 0; r < 4; r++)
            {
                int k = slvRow[r]; if (k < 0) continue; var sl = torso[k];
                float sc = sl.bone.lossyScale.x;
                Vector3 c = sl.bone.TransformPoint(sl.c), rt = sl.bone.TransformDirection(Vector3.right).normalized, fw = sl.bone.TransformDirection(Vector3.forward).normalized;
                float side = (sl.prof != null ? Mathf.Max(ProfR(sl.prof, Mathf.PI * .5f), ProfR(sl.prof, -Mathf.PI * .5f)) : sl.ax) * sc - .004f;
                float front = (sl.prof != null ? ProfR(sl.prof, 0f) : sl.front) * sc - .004f, back = (sl.prof != null ? ProfR(sl.prof, Mathf.PI) : sl.back) * sc - .004f;
                C[r] = new Vector4(c.x, c.y, c.z, .10f * hs); Rr[r] = new Vector4(rt.x, rt.y, rt.z, Mathf.Max(0f, side)); Ff[r] = new Vector4(fw.x, fw.y, fw.z, Mathf.Max(0f, front));
                B[r] = Mathf.Max(0f, back);
            }
            foreach (var m in hqSleeve)
            {
                if (!m) continue;
                m.SetFloat("_SlvOn", 1f);
                m.SetVector("_SlvC0", C[0]); m.SetVector("_SlvC1", C[1]); m.SetVector("_SlvC2", C[2]); m.SetVector("_SlvC3", C[3]);
                m.SetVector("_SlvR0", Rr[0]); m.SetVector("_SlvR1", Rr[1]); m.SetVector("_SlvR2", Rr[2]); m.SetVector("_SlvR3", Rr[3]);
                m.SetVector("_SlvF0", Ff[0]); m.SetVector("_SlvF1", Ff[1]); m.SetVector("_SlvF2", Ff[2]); m.SetVector("_SlvF3", Ff[3]);
                m.SetVector("_SlvB", B);
            }
        }

        // [blush] the VRoid 3D face (Face3D) has no blush layer - the script's `blush` (and a shy / embarrassed / "+blush" mood)
        // only reached flat picture faces, so Alicia's blush never showed (judge round 5). The anime HQ face shader draws it: two
        // cheek points under the eyes, from her head every frame.
        List<Material> hqFace;
        void HQBlush(CharState s)
        {
            if (hqFace == null || !head) return;
            SplitBlush(s.mood, out bool bm);
            float b = noBlush ? 0f : Mathf.Clamp01(Mathf.Max(s.blush, bm ? .8f : 0f));
            Vector4 l = Vector4.zero, r = Vector4.zero, f = Vector4.zero;
            if (b > .001f)
            {
                Vector3 fF = chinFace != Vector3.zero ? (head.rotation * chinFace).normalized : transform.forward;
                Vector3 fU = Vector3.ProjectOnPlane(head.up, fF); fU = fU.sqrMagnitude > 1e-6f ? fU.normalized : Vector3.up;
                Vector3 fR = Vector3.Cross(fU, fF).normalized;
                float k = modelScale; Vector3 e = HeadWorld - fU * (.028f * k) + fF * (.01f * k);
                Vector3 cl = e - fR * (.036f * k), cr = e + fR * (.036f * k);
                l = new Vector4(cl.x, cl.y, cl.z, .028f * k); r = new Vector4(cr.x, cr.y, cr.z, .028f * k); f = new Vector4(fF.x, fF.y, fF.z, 0f);
            }
            foreach (var m in hqFace)
            {
                if (!m) continue;
                m.SetFloat("_Blush", b);
                if (b > .001f) { m.SetVector("_BlushL", l); m.SetVector("_BlushR", r); m.SetVector("_BlushF", f); }
            }
        }

        // ---------------- [hologram] ----------------
        // profile "hologram": {"color": "#5ad8ff", "alpha": .55, "rim": 1, "scan": .35, "flicker": .06, "float": .22, "bob": .03}
        // (block characters: settings.json look.hologram, written by tools/tall-skin-rig/tools/build_block_character.py).
        // Every material keeps its textures but switches to PolyApp/Hologram (unlit, see-through, rim glow, scanlines);
        // no shadows; a soft glow pool on the floor; the body floats float + bob*sin(1.3 t) above the ground (Director.RootAt
        // adds HoloLift, so cameras / look-ats see her real height). Time = script t (_PolyHoloT): pure in t.
        Dictionary<string, object> holo, castHolo;
        GameObject holoGlow;
        static readonly int HoloTId = Shader.PropertyToID("_PolyHoloT");
        static readonly int HoloRevealId = Shader.PropertyToID("_HoloRevealY");
        public bool IsHologram => holo != null;
        public float HoloLift(float t) => holo == null ? 0f : holo.F("float", 0.22f) + holo.F("bob", 0.03f) * Mathf.Sin(t * 1.3f);

        void ApplyHologram(string faceMat)
        {
            var sh = Shader.Find("PolyApp/Hologram");
            if (sh == null) { Debug.LogWarning("[PolyApp] [hologram] shader PolyApp/Hologram missing"); holo = null; return; }
            // [cast hologram] "own": true = keeps the character's own colours (light cyan tint + rim/scanlines on top)
            bool own = holo.Get("own") is bool ob && ob;
            Color col = ColorUtility.TryParseHtmlString(holo.S("color", own ? "#7fe3ff" : "#5ad8ff"), out var c) ? c : new Color(0.35f, 0.85f, 1f);
            for (int i = 0; i < model.materials.Length; i++)
            {
                var m = model.materials[i];
                if (!m) continue;
                Texture tex = m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap") : m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") : null;
                Color bc = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : Color.white;
                string mode = i < model.materialAlphaModes.Length ? model.materialAlphaModes[i] : "OPAQUE";
                float cull = m.HasProperty("_Cull") ? m.GetFloat("_Cull") : 2f;
                m.shader = sh;                                   // same material object: face frames / block skin keep updating it
                m.SetTexture("_BaseMap", tex); m.SetColor("_BaseColor", bc);
                m.SetFloat("_Cutoff", mode == "MASK" ? 0.5f : 0.02f);
                m.SetFloat("_Cull", cull);
                m.SetColor("_HoloColor", col);
                m.SetFloat("_HoloAlpha", holo.F("alpha", own ? 0.72f : 0.55f)); m.SetFloat("_HoloRim", holo.F("rim", 1f));
                m.SetFloat("_HoloOwn", own ? 1f : 0f); m.SetFloat("_HoloTint", holo.F("tint", 0.3f));
                m.SetFloat("_HoloScan", holo.F("scan", 0.35f)); m.SetFloat("_HoloFlicker", holo.F("flicker", 0.06f));
                m.SetFloat("_HoloKeep", holo.Get("keepRed") is bool kr && kr ? 1f : 0f);   // VERA: glowing red eyes
                m.SetFloat("_HoloWater", Mathf.Clamp01(holo.F("water", 0f)));              // [holo water] Nerevia: a body of seawater
                bool isFace = faceMat != null && i < model.materialNames.Length && model.materialNames[i] == faceMat;
                // [holo water] "face_alpha": the face / head material less see-through than the body (readable eyes)
                string mn = i < model.materialNames.Length ? model.materialNames[i] ?? "" : "";
                if (holo.Has("face_alpha") && (isFace || mn.IndexOf("head", StringComparison.OrdinalIgnoreCase) >= 0 || mn.IndexOf("face", StringComparison.OrdinalIgnoreCase) >= 0))
                    m.SetFloat("_HoloAlpha", holo.F("face_alpha", 0.9f));
                m.renderQueue = 3000 + (isFace ? 2 : mode == "MASK" ? 1 : 0);   // body, then outer layer, then the eyes on top
            }
            foreach (var r in model.renderers) if (r) { r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false; }
            var gsh = Shader.Find("PolyApp/HoloGlow");
            if (gsh != null)
            {
                holoGlow = GameObject.CreatePrimitive(PrimitiveType.Quad);
                holoGlow.name = "HoloGlow";
                Destroy(holoGlow.GetComponent<Collider>());
                holoGlow.transform.SetParent(transform, false);
                holoGlow.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                holoGlow.transform.localScale = Vector3.one * holo.F("glow_size", 0.9f) * Mathf.Max(1f, ShapeScale);   // [holo water] wider pool on the sea
                var gm = new Material(gsh) { name = "HoloGlow" }; gm.SetColor("_Color", col); gm.SetFloat("_Strength", 0.35f);
                var gr = holoGlow.GetComponent<MeshRenderer>(); gr.sharedMaterial = gm; gr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; gr.receiveShadows = false;
            }
            // [holo water] "light": intensity = a soft point light at her chest in the hologram colour (lights the world around her;
            // character shaders only take the main light, so other characters are not lit by it)
            if (holo.F("light", 0f) > 0f)
            {
                var lgo = new GameObject("HoloLight"); lgo.transform.SetParent(transform, false);
                lgo.transform.localPosition = Vector3.up * Height * 0.62f;
                holoLight = lgo.AddComponent<Light>(); holoLight.type = LightType.Point; holoLight.color = col;
                holoLight.intensity = holo.F("light", 1f); holoLight.range = holo.F("light_range", 7f); holoLight.shadows = LightShadows.None;
            }
            if (holo.F("tears", 0f) > 0f) BuildTears(col);
            Debug.Log($"[PolyApp] [hologram] {Key}: {model.materials.Length} materials, float {holo.F("float", 0.22f)} m{(holo.F("water", 0f) > 0f ? ", water" : "")}{(tears != null ? ", tears" : "")}");
        }

        // ---------------- [tears] ----------------
        // cast "hologram" {"tears": 1, "tear_eye": [x, y, z], "tear_len": .07, "tear_back": .02, "tear_out": .006, "tear_width": .006,
        // "tear_speed": .35}: two LineRenderer strips (PolyApp/Tear) from under each eye down the cheek, a wet trail with a bright
        // drop sliding down it, the two eyes out of step. tear_eye = the RIGHT eye's lower lid in head-bone local metres (the
        // left is mirrored in x); the strip bends back by tear_back and out by tear_out over tear_len. Follows the head every
        // frame (after springs + face), hidden while the hologram builds up / dissolves. Pure in t (_PolyHoloT).
        Light holoLight;
        LineRenderer[] tears;
        Material[] tearMats;
        const int TearPts = 7;
        void BuildTears(Color col)
        {
            var sh = Shader.Find("PolyApp/Tear");
            if (sh == null || head == null) { Debug.LogWarning("[PolyApp] [tears] shader PolyApp/Tear or head bone missing"); return; }
            tears = new LineRenderer[2]; tearMats = new Material[2];
            for (int k = 0; k < 2; k++)
            {
                var go = new GameObject(k == 0 ? "TearR" : "TearL"); go.transform.SetParent(transform, false);
                var lr = go.AddComponent<LineRenderer>();
                lr.useWorldSpace = true; lr.positionCount = TearPts; lr.textureMode = LineTextureMode.Stretch;
                lr.alignment = LineAlignment.View; lr.numCapVertices = 2;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; lr.receiveShadows = false;
                var m = new Material(sh) { name = "Tear" };
                m.SetColor("_Color", Color.Lerp(Color.white, col, 0.35f) * 1.4f);
                m.SetFloat("_Speed", holo.F("tear_speed", 0.35f)); m.SetFloat("_Phase", k * 0.47f);
                m.SetFloat("_Trail", holo.F("tear_trail", 0.35f)); m.SetFloat("_Drop", holo.F("tears", 1f) * 1.8f);
                lr.sharedMaterial = m; tears[k] = lr; tearMats[k] = m;
            }
        }
        void UpdateTears(bool visible, float reveal)
        {
            if (tears == null) return;
            bool on = visible && reveal > 0.97f && head != null;
            float sc = modelRoot ? modelRoot.lossyScale.y : 1f;
            var tf = JsonExt.Floats(holo.Get("tear_eye"));
            var eye = tf != null && tf.Length >= 3 ? new Vector3(tf[0], tf[1], tf[2]) : new Vector3(0.03f, 0.06f, 0.095f);
            float len = holo.F("tear_len", 0.07f), back = holo.F("tear_back", 0.02f), outw = holo.F("tear_out", 0.006f);
            for (int k = 0; k < 2; k++)
            {
                var lr = tears[k]; if (!lr) continue;
                lr.enabled = on; if (!on) continue;
                float sx = k == 0 ? 1f : -1f;
                lr.widthMultiplier = holo.F("tear_width", 0.006f) * sc;
                for (int p = 0; p < TearPts; p++)
                {
                    float f = p / (float)(TearPts - 1);
                    var lp = new Vector3(sx * (eye.x + outw * f), eye.y - len * f, eye.z - back * f * f);
                    lr.SetPosition(p, head.TransformPoint(lp));
                }
            }
        }
        /// <summary>[rbx shape] the shape.json height multiplier (1 = as exported).</summary>
        public float ShapeScale { get; private set; } = 1f;

        void ApplyBlockSkin(string path)
        {
            if (!File.Exists(path)) return;
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, false) { name = "BlockSkin" };
            if (!tex.LoadImage(File.ReadAllBytes(path), false)) { Destroy(tex); return; }
            tex.filterMode = FilterMode.Point; tex.wrapMode = TextureWrapMode.Clamp; tex.anisoLevel = 0;
            int n = 0;
            foreach (var m in model.materials) if (m != null && m.name.StartsWith("Block_", StringComparison.Ordinal)) { m.SetTexture("_BaseMap", tex); n++; }
            model.textures.Add(tex);
            Debug.Log($"[PolyApp] [block skin] {Key}: skin.png {tex.width}x{tex.height} on {n} materials");
        }

        /// <summary>[role clips] profile "clips" (idle / walk / run ...).</summary>
        public readonly Dictionary<string, string> RoleClips = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>[role clips] this character's clip for a role ("idle", "walk", "run") when it has one and the clip exists, else null.</summary>
        public string RoleClip(string role) => RoleClips.TryGetValue(role, out var c) && HasClip(c) ? c : null;
        /// <summary>[role clips] the standing idle clip: profile "clips"."idle", else "idle", else "ual_idle".</summary>
        public string IdleClip => RoleClip("idle") ?? (HasClip("idle") ? "idle" : "ual_idle");

        void LoadClips()
        {
            // [robot] profile "clipsFrom": ["noa"] = also use that character's bundled clips (same identity-rest rig) for names this one lacks
            var dirs = new List<string> { charDir, ClipStore.UserDir(IsExtra ? "noa" : Key) };
            try
            {
                var pp = Path.Combine(charDir, "profile.json");
                var cf = File.Exists(pp) ? (Json.Parse(File.ReadAllText(pp)) as Dictionary<string, object>)?.L("clipsFrom") : null;
                if (cf != null) foreach (var o in cf) if (o is string s && s != Key) dirs.Add(PolyPaths.Character(s));
                // [clips user] profile "clipsFromUser": true = also that character's USER clips (Documents/PolyApp/Characters/<key>,
                // e.g. Noa's Mixamo downloads like mx_mx_typing_sit); only names this one lacks
                var pr = File.Exists(pp) ? Json.Parse(File.ReadAllText(pp)) as Dictionary<string, object> : null;
                if (cf != null && pr != null && pr.Get("clipsFromUser") is bool cu && cu && !IsExtra)
                    foreach (var o in cf) if (o is string s && s != Key) dirs.Add(ClipStore.UserDir(s));
            }
            catch (Exception e) { Debug.LogWarning("PolyCharacter: clipsFrom: " + e.Message); }
            lib = MotionLibrary.LoadDirs(dirs.ToArray());
            var bones = lib.Bones ?? new string[0];
            motionBones = new Transform[bones.Length];
            for (int i = 0; i < bones.Length; i++) motionBones[i] = model.Find(bones[i]);
            pose = new Quaternion[bones.Length];
            tmp = new Quaternion[bones.Length];
        }

        /// <summary>Re-reads every clip file (after a Mixamo download / import / MotionBricks generation).</summary>
        public void ReloadClips() { if (model != null) LoadClips(); }

        /// <summary>The clip library (names, durations, sources) for the Animations panel.</summary>
        public MotionLibrary Library => lib;

        // ---- clip preview (Animations panel): overrides the body clips of characters with this key, wall-clock timed.
        // Not part of the script; the panel turns it off again. Never active during export (VideoExporter does not set it).
        public static string PreviewClip, PreviewKey;
        public static float PreviewStart, PreviewSpeed = 1f;
        public static void StartPreview(string key, string clip) { PreviewKey = key; PreviewClip = clip; PreviewStart = Time.realtimeSinceStartup; }
        public static void StopPreview() { PreviewClip = null; }

        void BuildHands(float fistBoost)
        {
            model.poses.TryGetValue("Hands_relaxed", out var relaxed);
            model.poses.TryGetValue("Hands_open", out var open);
            model.poses.TryGetValue("Hands_fist", out var fist);
            var nodeSet = new SortedSet<int>();
            if (relaxed != null) nodeSet.UnionWith(relaxed.Keys);
            if (open != null) nodeSet.UnionWith(open.Keys);
            if (fist != null) nodeSet.UnionWith(fist.Keys);
            var lists = new[] { new List<int>(), new List<int>() };
            foreach (int ni in nodeSet)
            {
                if (ni < 0 || ni >= model.nodes.Length) continue;
                string n = model.nodeNames[ni];
                if (n.StartsWith("Left", StringComparison.Ordinal)) lists[0].Add(ni);
                else if (n.StartsWith("Right", StringComparison.Ordinal)) lists[1].Add(ni);
            }
            for (int side = 0; side < 2; side++)
            {
                var l = lists[side];
                handBones[side] = new Transform[l.Count];
                handPoses[side] = new Quaternion[3][];
                for (int p = 0; p < 3; p++) handPoses[side][p] = new Quaternion[l.Count];
                for (int i = 0; i < l.Count; i++)
                {
                    int ni = l[i];
                    handBones[side][i] = model.nodes[ni];
                    Quaternion r = relaxed != null && relaxed.TryGetValue(ni, out var a) ? a : Quaternion.identity;
                    handPoses[side][0][i] = r;
                    handPoses[side][1][i] = open != null && open.TryGetValue(ni, out var b) ? b : r;
                    Quaternion f = fist != null && fist.TryGetValue(ni, out var c) ? c : r;
                    handPoses[side][2][i] = Mathf.Approximately(fistBoost, 1f) ? f : Quaternion.SlerpUnclamped(Quaternion.identity, f, fistBoost);
                }
            }
        }

        static void SetF(Material m, string p, float v) { if (m.HasProperty(p)) m.SetFloat(p, v); }

        static uint Fnv(string s)
        {
            uint h = 2166136261u;
            for (int i = 0; i < s.Length; i++) { h ^= s[i]; h = unchecked(h * 16777619u); }
            return h;
        }

        void OnDestroy()
        {
            face?.Dispose();
            extra?.Dispose();
            model?.DestroyAssets();
        }

        // ------------------------------------------------------------------ clip queries
        public int ClipCount => lib != null ? lib.Count : 0;
        public bool HasClip(string name) => lib != null && lib.Get(name) != null;
        public float ClipDuration(string name) { var c = lib?.Get(name); return c != null ? c.dur : 0f; }
        public bool ClipLoops(string name) { var c = lib?.Get(name); return c != null && c.loop; }
        public float ClipSpeed(string name)
        {
            var c = lib?.Get(name);
            if (c == null || c.stride <= 0f || c.dur <= 0f) return 0f;
            return c.stride * modelScale / c.dur * StrideScale;
        }
        /// <summary>[stride scale] profile "strideScale" (default 1): the measured clip stride x this. A doll whose legs cover less
        /// ground per cycle than the clip's root travel slides its planted feet forward ("floaty" walk); measure the planted
        /// foot's world drift and set this to (foot speed back in the body frame) / (root speed).</summary>
        public float StrideScale = 1f;
        /// <summary>[male walk] profile "gender": "male". Without a gait of his own he walks "ual_walk", not the default
        /// "mx_walk_female" (hands near the hips, short swaying steps: read as a frozen-armed, floaty walk on a man).</summary>
        public bool Male;
        public bool Masked;   // [masked] the face is covered (a mask accessory): head / shoulder acting is bigger for performers
        /// <summary>[auto sfx] clip times (0..dur) of the foot plants of a walk/run cycle, found as the two lowest
        /// points of the hips (the body drops as each heel takes the weight). Empty if the clip has no clear rhythm.</summary>
        public List<float> FootfallTimes(string name)
        {
            var res = new List<float>();
            var c = lib?.Get(name); if (c == null || c.dur <= .1f) return res;
            const int N = 96; var y = new float[N];
            for (int i = 0; i < N; i++) y[i] = lib.SampleHips(c, c.dur * i / N).y;
            float lo = float.MaxValue, hi = float.MinValue; foreach (var v in y) { lo = Mathf.Min(lo, v); hi = Mathf.Max(hi, v); }
            if (hi - lo < 1e-4f) return res;
            var mins = new List<(int i, float v)>();
            for (int i = 0; i < N; i++) { float a = y[(i + N - 1) % N], b = y[(i + 1) % N]; if (y[i] <= a && y[i] < b) mins.Add((i, y[i])); }
            mins.Sort((p, q) => p.v.CompareTo(q.v));
            foreach (var m in mins)
            {
                if (res.Count >= 2) break;
                float tm = c.dur * m.i / N; bool near = false;
                foreach (var r in res) { float d = Mathf.Abs(r - tm); d = Mathf.Min(d, c.dur - d); if (d < c.dur * .3f) near = true; }
                if (!near) res.Add(tm);
            }
            res.Sort(); return res;
        }
        public IEnumerable<string> ClipNames => lib != null ? lib.Names : (IEnumerable<string>)new string[0];

        /// <summary>Hips position relative to the character root (root local frame, facing +Z, feet at the root), in world
        /// metres, when `clip` is sampled at `time`. Unknown clip -> rest hips.</summary>
        public Vector3 HipsLocalOffset(string clip, float time)
        {
            Vector3 off = Vector3.zero;
            var c = lib?.Get(clip);
            if (c != null) off = lib.SampleHips(c, time);
            return modelRoot.localPosition + (hipsRestModel + off) * modelScale;
        }

        // ------------------------------------------------------------------ per frame
        // ---- [pose edit] script pose layers + the pose editor's draft (Scripts/Edit) ----
        Transform[] jointBones;
        /// <summary>Joint locals after clips, arm rest and script poses, before the editor draft (the base an "add" pose is measured from).</summary>
        public readonly Quaternion[] PoseBase = new Quaternion[PoseJoints.Count];
        /// <summary>Pose editor only (never set during playback/export): absolute joint locals + root placement shown on top of everything.</summary>
        [NonSerialized] public PoseData Draft;
        public Transform JointBone(int j) => jointBones != null && j >= 0 && j < jointBones.Length ? jointBones[j] : null;

        /// <summary>[pose edit] how much each arm (0 left, 1 right) is held by a manual pose / the editor draft this frame.</summary>
        readonly float[] manualArm = new float[2];
        static bool TouchesArm(PoseData d, int sd) =>
            sd == 0 ? d.has[PoseJoints.LSh] || d.has[PoseJoints.LEl] || d.has[PoseJoints.LWr] || d.has[PoseJoints.LCl]
                    : d.has[PoseJoints.RSh] || d.has[PoseJoints.REl] || d.has[PoseJoints.RWr] || d.has[PoseJoints.RCl];

        /// <summary>Applies the script pose layers, records PoseBase, then the draft. Returns how much the head/neck are held
        /// by a replace pose (the look-at is reduced by that much).</summary>
        float ApplyPoseLayers(CharState s)
        {
            manualArm[0] = manualArm[1] = 0f;
            draftArm[0] = draftArm[1] = false;   // [hand block]
            if (jointBones == null) return 0f;
            float hold = 0f;
            for (int i = 0; i < s.poses.Count; i++)
            {
                var pw = s.poses[i]; var d = pw.data; float w = Mathf.Clamp01(pw.w);
                if (d == null || w <= 0f) continue;
                if (d.sit >= 0)   // [sit styles] a living ground-sit style (SitStyles.cs) drives the whole body
                {
                    SitApply(d.sit, w, curT);
                    if (sitOk) { sitW = Mathf.Max(sitW, w); manualArm[0] = Mathf.Max(manualArm[0], w); manualArm[1] = Mathf.Max(manualArm[1], w); hold = Mathf.Max(hold, w); }
                    continue;
                }
                if (d.manual) for (int sd = 0; sd < 2; sd++) if (TouchesArm(d, sd)) manualArm[sd] = Mathf.Max(manualArm[sd], w);
                for (int j = 0; j < PoseJoints.Count; j++)
                {
                    if (!d.has[j]) continue;
                    var b = jointBones[j]; if (!b) continue;
                    // [fluid] this joint's own weight: a little below 0 = anticipation, a little above 1 = overshoot
                    float wv = pw.wj != null ? Mathf.Clamp(pw.wj[j], -.15f, 1.1f) : w;
                    if (wv == 0f) continue;
                    if (d.add) b.localRotation = Quaternion.SlerpUnclamped(Quaternion.identity, d.rot[j], wv) * b.localRotation;
                    else
                    {
                        b.localRotation = Quaternion.SlerpUnclamped(b.localRotation, d.rot[j], wv);
                        if (j == PoseJoints.Neck || j == PoseJoints.Head) hold = Mathf.Max(hold, Mathf.Clamp01(wv));
                    }
                }
            }
            for (int j = 0; j < PoseJoints.Count; j++) PoseBase[j] = jointBones[j] ? jointBones[j].localRotation : Quaternion.identity;
            var dr = Draft;
            if (dr != null) for (int sd = 0; sd < 2; sd++) if (TouchesArm(dr, sd)) { manualArm[sd] = 1f; draftArm[sd] = true; }
            if (dr != null)
                for (int j = 0; j < PoseJoints.Count; j++)
                {
                    if (!dr.has[j] || !jointBones[j]) continue;
                    jointBones[j].localRotation = dr.add ? dr.rot[j] * PoseBase[j] : dr.rot[j];
                    if (j == PoseJoints.Neck || j == PoseJoints.Head) hold = 1f;
                }
            return hold;
        }

        public void Apply(CharState s, float t)
        {
            if (s == null || model == null) return;
            curT = t; sitW = 0f;   // [sit styles]
            var drp = Draft;
            if (drp != null && drp.hasPos) s.position = drp.pos;
            if (drp != null && drp.hasYaw) s.yawDeg = drp.yaw;
            {
                var rot = Quaternion.Euler(0f, s.yawDeg, 0f) * s.tilt; // [scenes] zero-g tilt pivots at mid-body
                var piv = Vector3.up * (Height * 0.5f);
                transform.SetPositionAndRotation(s.position + piv - rot * piv, rot);
            }
            if (holo != null)
            {
                Shader.SetGlobalFloat(HoloTId, t);                       // [hologram] scanlines / flicker follow script time
                if (holoGlow)
                {
                    holoGlow.SetActive(s.visible);
                    holoGlow.transform.position = s.position + Vector3.down * (HoloLift(t) - 0.005f);   // on the floor under her
                    holoGlow.GetComponent<MeshRenderer>().sharedMaterial.SetFloat("_Strength", (0.35f + 0.05f * Mathf.Sin(t * 1.3f)) * Mathf.Clamp01(s.reveal * 3f));
                }
                // [holo reveal] show / hide build the hologram up from the feet to the head (and take it away the same way):
                // everything above the reveal line is cut, a bright scan band rides on the line (shader _HoloRevealY)
                float feet = s.position.y - HoloLift(t) - 0.05f, top = s.position.y + Height + 0.25f;
                float ry = s.reveal >= 0.999f ? 1e5f : Mathf.Lerp(feet, top, s.reveal);
                foreach (var m in model.materials) if (m) { m.SetFloat(HoloRevealId, ry); }
            }

            if (s.visible != lastVisible)
            {
                lastVisible = s.visible;
                for (int i = 0; i < renderers.Length; i++) if (renderers[i]) renderers[i].enabled = s.visible;
            }
            if (!s.visible) { UpdateTears(false, 0f); return; }

            // ---- body clips ----
            Vector3 hipsOff;
            var prev = PreviewClip != null && (PreviewKey == null || PreviewKey == Key) ? lib.Get(PreviewClip) : null;
            if (prev != null)
            {
                float pt = (Time.realtimeSinceStartup - PreviewStart) * PreviewSpeed;
                if (!prev.loop) pt %= prev.dur + 0.6f;   // one-shots replay after a short hold
                lib.Sample(prev, pt, pose, out hipsOff);
            }
            else { EvaluateLayers(s.layers, t, out hipsOff); StandClip(s, t, ref hipsOff); }   // [stand pose] her own standing idle
            for (int b = 0; b < motionBones.Length; b++)
                if (motionBones[b]) motionBones[b].localRotation = pose[b];
            if (hips) hips.localPosition = hipsRest + hipsOff;
            ArmRetarget();   // [arm retarget] (profile only): the clip's hand goes where it goes on Noa (scaled), not where her proportions put it
            StandReload();                          // [stand pose] (profile "stand" only; editor: re-read when profile.json changes)
            if (prev == null) StandTorso(s, t);     // [stand pose] her own upright spine / level head while standing (before the look)
            if (neckDrop > 0f && neck && chest)   // [neck drop] lower the neck joint along the chest's up axis (world cm)
                neck.localPosition = neckPos0 + neck.parent.InverseTransformVector(-chest.up * neckDrop);
            if (neckFollow > 0f && neck && head && chest)   // [neck follows head] the head's turn vs the CHEST goes into the neck (head world unchanged)
            {
                // the Neck bone is only 0.4 cm long and turns with the head in the clips: the real twist is chest -> head, and the
                // neck mesh (flat front) is skinned chest / neck, so its front stayed with the chest while the chin turned away
                Quaternion hw = head.rotation;
                Quaternion d = Quaternion.Inverse(chest.rotation) * head.rotation * Quaternion.Inverse(headBind);   // head turn, chest frame
                var tw = new Quaternion(0f, d.y, 0f, d.w);                     // twist about the chest's up axis (identity-rest bones)
                float mag = Mathf.Sqrt(tw.y * tw.y + tw.w * tw.w);
                if (mag > 1e-5f)
                {
                    tw = new Quaternion(0f, tw.y / mag, 0f, tw.w / mag);
                    Quaternion want = chest.rotation * Quaternion.Slerp(Quaternion.identity, tw, neckFollow);   // neck faces where the head faces
                    Quaternion nb = Quaternion.Inverse(chest.rotation) * neck.rotation;                       // neck's own bend vs chest
                    var nt = new Quaternion(0f, nb.y, 0f, nb.w); float nm = Mathf.Sqrt(nt.y * nt.y + nt.w * nt.w);
                    if (nm > 1e-5f) nt = new Quaternion(0f, nt.y / nm, 0f, nt.w / nm); else nt = Quaternion.identity;
                    Quaternion swing = nb * Quaternion.Inverse(nt);                                           // keep the neck's bend, replace its twist
                    neck.rotation = want * swing;
                    head.rotation = hw;
                }
            }

            // ---- look-at / nod / shake (before the pose layers: an "add" pose rides on top of the look, a held head replaces it) ----
            if (prev == null) FootLevel(s);       // [foot level] soles flat (converted VRoid feet were tipped toe-down = tiptoe)
            if (prev == null) FluidTorso(s, t);   // [fluid] chest trails a turn; breathing + weight shift (Character/FluidBody.cs)
            if (prev == null) PerformTorso(s, t); // [perform] acting stance: weight on one leg, lean, bend, twist, shoulders (Character/Performer.cs)
            LookAt(s, s.lookWeight);
            ClavicleShare();   // [shoulder fix] (profile only)
            if (prev == null) PerformHead(s);     // [perform] head tilt / nod about the face's own axes (yaw stays with the look)

            // ---- [arm rest] natural arm / hand placement over the clips (after the look: the torso turn carries the shoulders) ----
            armContact[0] = armContact[1] = 0f;
            if (prev == null) SitSpine(s);   // [sit spine] (profile "sitSpine" only)
            if (prev == null) RelaxBody(s);   // [relax] (profile only)
            if (prev == null) SitShoulders(s);      // [sit pose] (profile "sit" only): her collarbones lowered while seated, before the arm IK
            if (prev == null) ClavKeep(s);          // [clav keep] (profile "clavKeep" only): collarbones never sag far below their rest line
            if (prev == null && (s.armRest > 0.001f || s.armSit > 0.001f || s.armWalk > 0.001f)) { ArmRest(0, s, t); ArmRest(1, s, t); }
            if (prev == null) StandArms(s, t);      // [stand pose] her own relaxed standing arms (replaces the hanging-arm IK while standing)
            if (prev == null) StandJoints(s);       // [stand pose] profile pose "joints": saved manual offsets (additive), before the script poses
            if (prev == null && s.deskW > 0.001f) DeskHands(s, t);   // [desk hands] (before the script poses: a manual pose rides on top of it)
            if (prev == null) PerformHands(s, t);   // [perform] hands to homes on her own body / gestures (a script reach still wins)
            if (prev == null && s.reachW > 0.001f && !s.reachLate) ReachHand(s);       // [reach] a hand goes to a world point (script "reach")
            if (prev == null && s.reach2W > 0.001f && !s.reach2Late) { s.SwapReach(); ReachHand(s); s.SwapReach(); }   // [two hand reach] the left hand's own track

            // ---- [pose edit] script "pose" events + editor draft (after every automatic arm / shoulder layer) ----
            if (prev == null) ApplyPoseLayers(s);
            if (prev == null) SeatFeet(s);          // [rbx seat] (profile "seat" only): feet on the floor under the seat

            // ---- hands ----
            // [living hands] blended hand shapes + small finger / wrist life (deterministic in t)
            // [stand pose] per-pose hand shape ("hand": "fist" on an arm spec, e.g. the hand gripping her forearm)
            if (standOn && prev == null && s.armRest > 0.5f)
            {
                if (stArmSpec[0]?.Get("hand") is string sh0) { s.handL = s.handPrevL = sh0; s.handBlendL = 1f; }
                if (stArmSpec[1]?.Get("hand") is string sh1) { s.handR = s.handPrevR = sh1; s.handBlendR = 1f; }
            }
            bool drL = drp != null && drp.handL != null, drR = drp != null && drp.handR != null;
            LiveHand(0, HandIndex(drL ? drp.handL : s.handL), HandIndex(drL ? drp.handL : s.handPrevL), drL ? 1 : s.handBlendL, s, t);
            LiveHand(1, HandIndex(drR ? drp.handR : s.handR), HandIndex(drR ? drp.handR : s.handPrevR), drR ? 1 : s.handBlendR, s, t);
            NamedHand(0, drL ? drp.handL : s.handL, drL ? 1 : s.handBlendL);   // [named hand] any other shape the model carries ("point", "shake", "grip" ...)
            NamedHand(1, drR ? drp.handR : s.handR, drR ? 1 : s.handBlendR);
            if (rbxHands != null)   // [rbx hands]
            {
                rbxHands.Apply(0, HandIndex(drL ? drp.handL : s.handL), HandIndex(drL ? drp.handL : s.handPrevL), drL ? 1 : s.handBlendL, t, (seed % 997) * 0.013f, handLife && fingerLife);
                rbxHands.Apply(1, HandIndex(drR ? drp.handR : s.handR), HandIndex(drR ? drp.handR : s.handPrevR), drR ? 1 : s.handBlendR, t, (seed % 997) * 0.013f, handLife && fingerLife);
                if (prev == null) GripCurl(s);   // [reach grip]
                if (prev == null && s.reach2W > 0.001f) { s.SwapReach(); GripCurl(s); s.SwapReach(); }   // [two hand reach]
            }

            // ---- [thigh guard] (profile armBody.thighGap) keep wrist / hand / fingers out of the thighs + hips in EVERY pose ----
            if (prev == null && (thighGap > 0f || chestGap > 0f))
            {
                // [stand pose] her stance already places the hands at the leg: the soft guards (which push them out) fade out while she stands
                float gk = standOn ? Mathf.Clamp01(s.armRest) * (1f - stGuards) : 0f;
                if (gk > 1e-3f) StandSaveArms();
                bool pk = perfContact[0] + perfContact[1] > 1e-3f; if (pk) PerfSaveArms();   // [perform] a palm placed ON her body stays there
                ThighGuard(0); ThighGuard(1);
                if (gk > 1e-3f) StandRestoreArms(gk);
                if (pk) PerfRestoreArms();
            }

            // ---- [feel] anticipation (a short gather before a gesture) + follow-through springs (after the pose is final) ----
            if (prev == null) Anticipate(s);
            if (prev == null) ChinGuard();
            if (prev == null && poseSpring != null)
            {
                float lx = Mathf.Max(armContact[0], s.reachSide == 0 ? s.reachW : 0f), rx = Mathf.Max(armContact[1], s.reachSide == 1 ? s.reachW : 0f);
                lx = Mathf.Max(lx, s.reach2Side == 0 ? s.reach2W : 0f); rx = Mathf.Max(rx, s.reach2Side == 1 ? s.reach2W : 0f);   // [two hand reach]
                poseSpring.Step(t, lx, rx);
            }

            // ---- [ground clamp 2026-11-09] OPT-IN (script "ground_clamp": true): no body part below the floor ----
            // Clips are made for Noa's thin body; block bodies are thicker, so lying / fallen / knocked-down poses sank into
            // the ground. After every bone is posed, the lowest point of the REAL mesh (8 box corners per bone, from the
            // skinned vertices) is compared with the floor under the character (its root height) and the whole body is
            // raised by what is below the floor (minus 2.5 cm so normal walking / standing is never touched). Pure in t.
            GroundLift = 0f;
            if ((GroundClamp && !s.noClamp) || sitW > 0.001f)   // (a ground-sit style always rests on the floor, with or without "ground_clamp")
            {
                float lo = BodyLowest(out _);
                if (lo < float.MaxValue)
                {
                    // [rbx seat] seated with planted feet: the floor is the one under the seat, not the height of the seated root
                    float floorRef = seatFeet && s.seatW > 0.001f ? Mathf.Lerp(s.position.y, Mathf.Min(s.position.y, s.seatFloorY), Mathf.Clamp01(s.seatW)) : s.position.y;
                    float d = floorRef - lo - 0.025f;
                    bool floorPose = hips != null && floorLegs != null && floorLegs[0] && floorLegs[1] && floorLegs[2]
                        && hips.position.y - floorRef < Mathf.Max(FloorSitHips, 0.62f * ((floorLegs[0].position - floorLegs[1].position).magnitude + (floorLegs[1].position - floorLegs[2].position).magnitude));
                    bool styleSit = sitW > 0.001f && floorLegs != null;   // [sit styles] a ground-sit style is on: always a floor pose
                    if (styleSit) floorPose = true;
                    float rest = float.MaxValue, fL = float.MaxValue, fR = float.MaxValue, hL = float.MaxValue, hR = float.MaxValue;
                    if (floorPose) rest = BodyLowestSplit(out fL, out fR, out hL, out hR);
                    // [floor sit] seat near the floor (not a crouch on the feet: then the seat is far above) = the body rests on its seat
                    // legs out in front (ankles far from the hips, seen from above) = sitting, not a crouch on the feet: the clip may
                    // carry the seat up to 45 cm over the root (rbx_sit_ground_down on short-legged armour bodies: it hung 7 cm high)
                    float seatMax = 0.2f;
                    if (floorPose && floorLegs[3] && floorLegs[4] && floorLegs[5])
                    {
                        Vector3 a0 = floorLegs[2].position - floorLegs[0].position, a1 = floorLegs[5].position - floorLegs[3].position; a0.y = 0; a1.y = 0;
                        float thighLen = (floorLegs[0].position - floorLegs[1].position).magnitude;
                        if (0.5f * (a0.magnitude + a1.magnitude) > 0.75f * thighLen) seatMax = 0.45f;
                    }
                    if (floorPose && rest < float.MaxValue && (rest - floorRef < seatMax || styleSit))
                    {
                        // move the body (up OR down) until the seat / legs touch the floor; feet / hands still under it are bent up
                        float want = floorRef + 0.005f - rest, shift;
                        // [sit transitions] while sitting down / standing up the body stands on whatever is lowest: the feet
                        // while she crouches, then the seat (never sinks like a lift, never hangs in the air)
                        if (styleSit) shift = sitW >= 0.999f ? want : floorRef + 0.005f - Mathf.Min(rest, Mathf.Min(fL, fR));
                        else shift = Mathf.Max(want, -0.3f);
                        if (Mathf.Abs(shift) > 0.002f) { GroundLift = shift; transform.position += Vector3.up * shift; }
                        if (fL < float.MaxValue) LiftFoot(0, floorRef - (fL + shift) + 0.004f);
                        if (fR < float.MaxValue) LiftFoot(1, floorRef - (fR + shift) + 0.004f);
                        if (hL < float.MaxValue) LiftHand(0, floorRef - (hL + shift) + 0.004f);
                        if (hR < float.MaxValue) LiftHand(1, floorRef - (hR + shift) + 0.004f);
                    }
                    else if (d > 0f) { GroundLift = d; transform.position += Vector3.up * d; }
                }
            }

            // ---- [reach prop] hands that hold a moving prop are solved LAST: the pose keys, guards and the ground clamp above
            // moved the body after the normal reach, which slid the hands off the prop. Nothing moves the body after this.
            bool late1 = prev == null && s.reachLate && s.reachW > 0.001f, late2 = prev == null && s.reach2Late && s.reach2W > 0.001f;
            if (late1 && late2 && Mathf.Abs(s.reach2Lean * s.reach2W) > Mathf.Abs(s.reachLean * s.reachW) + 0.01f)
            {
                // [late order 2026-11-25] the hand that LEANS the body goes first, the other is solved on the leaned body (Pinky's
                // left hand leaning in to push the bowl dragged his right fist, already solved, down into the counter)
                s.SwapReach(); ReachHand(s); s.SwapReach();
                ReachHand(s);
            }
            else
            {
                if (late1) ReachHand(s);
                if (late2) { s.SwapReach(); ReachHand(s); s.SwapReach(); }
            }

            // ---- [half joints] armpit helpers follow half of the final upper-arm rotation ----
            HalfJoints();

            // ---- springs ----
            springs?.Step(t);
            // [soft sway] on the REAL time (SwayTime, set by the Director each frame): hair / cloth keep moving while the
            // body is held on twos / threes
            sway?.Step(float.IsNaN(SwayTime) ? t : SwayTime);
            sec?.Step(float.IsNaN(SwayTime) ? t : SwayTime, SecFloorY);   // [sec chains]

            // ---- face ----
            if (face != null && face.HasOverlay("blush"))   // [blush overlay] the blush rides on top of any mood
            {
                string m0 = SplitBlush(s.mood, out bool b0), m1 = SplitBlush(s.moodHalf, out _), m2 = SplitBlush(s.moodPrev, out _);
                face.Blush = noBlush ? 0f : Mathf.Max(s.blush, b0 ? 1f : 0f);
                face.Update(m0, m1, m2, s.animSince, s.talk, t, seed);
            }
            else if (noBlush) face?.Update(NoBlushMood(s.mood), NoBlushMood(s.moodHalf), NoBlushMood(s.moodPrev), s.animSince, s.talk, t, seed);
            else face?.Update(s.mood, s.moodHalf, s.moodPrev, s.animSince, s.talk, t, seed);
            if (face3d != null) { EyeGaze(s); face3d.MouthOpen = s.mouthOpen; face3d.MouthShape = s.mouthShape; face3d.Chew = s.chew; }   // [eye gaze] (opt-in) + [mouth]
            face3d?.Update(s.mood, s.talk, t, seed);
            HQBlush(s);
            HQSleeves();
            UpdateTears(true, s.reveal);   // [tears] on the final head pose

            // ---- [extras] cartoon body on the posed bones (+ face, soft physics) ----
            extra?.Update(s, t);
        }

        void EvaluateLayers(List<ClipLayer> layers, float t, out Vector3 hipsOff)
        {
            hipsOff = Vector3.zero;
            bool any = false;
            int n = layers != null ? layers.Count : 0;
            for (int i = 0; i < n; i++)
            {
                var L = layers[i];
                var c = lib.Get(L.clip);
                if (c == null) continue;
                if (!any)
                {
                    lib.Sample(c, L.time, pose, out hipsOff);
                    any = true;
                    continue;
                }
                float w = Mathf.Clamp01(L.weight);
                if (w <= 0f) continue;
                lib.Sample(c, L.time, tmp, out var h);
                for (int b = 0; b < pose.Length; b++) pose[b] = Quaternion.Slerp(pose[b], tmp[b], w);
                hipsOff = Vector3.LerpUnclamped(hipsOff, h, w);
            }
            if (any) return;
            var idle = lib.Get(IdleClip) ?? lib.Get("idle");
            if (idle != null) { lib.Sample(idle, t, pose, out hipsOff); return; }
            for (int b = 0; b < pose.Length; b++) pose[b] = Quaternion.identity;
        }

        // ---------------- [arm rest] natural arm / hand placement ----------------
        // The idle clips hold the arms out in a stiff A-pose and the sitting clips twist the wrists. This layer places each
        // hand with a 2-bone IK (upper arm + forearm; the elbow points along a pole, the upper-arm roll comes from the bind
        // pose so the elbow bends like a hinge), rolls the forearm so the palm faces where it should (thigh / lap / the
        // other hand) and swings the wrist (no wrist twist). Targets come from her real geometry: hips / thigh bones and
        // the body widths measured on model.glb (model metres, x modelScale): hips 0.17 half-width, belly front 0.12,
        // thigh radius ~0.08. Pure in t (export renders frame by frame).
        class Arm
        {
            public Transform up, low, hand, index, little, mid, upLeg, lowLeg;
            public Quaternion bUp, bLow, bHand;
            public Vector3 backLocal;   // bind "behind the arm" direction in upper-arm space (the elbow points there)
            public float ksign = 1;     // palm normal = ksign * cross(forearm axis, knuckles little->index)
            public Transform tw0, tw1, tw2;   // [forearm twist] optional skin joints along the forearm (elbow end, middle, wrist end)
        }
        struct ArmGoal { public Vector3 T, pole, palm, fing; public float fingW, contact, straight; }
        readonly Arm[] arms = new Arm[2];
        readonly float[] armContact = new float[2];

        void BuildArms()
        {
            string[] sn = { "Left", "Right" };
            for (int sd = 0; sd < 2; sd++)
            {
                var A = new Arm
                {
                    up = model.Find(sn[sd] + "UpperArm"), low = model.Find(sn[sd] + "LowerArm"), hand = model.Find(sn[sd] + "Hand"),
                    index = model.Find(sn[sd] + "IndexProximal"), little = model.Find(sn[sd] + "LittleProximal"), mid = model.Find(sn[sd] + "MiddleProximal"),
                    upLeg = model.Find(sn[sd] + "UpperLeg"), lowLeg = model.Find(sn[sd] + "LowerLeg"),
                };
                if (!A.up || !A.low || !A.hand) continue;
                // [fingerless arms 2026-11-20] VRoid dolls have no finger bones (vroid_doll.py folds them into the hand), so
                // no arm was built and the whole arm system (arm rest = arms lowered from the A-pose and kept alive, guards,
                // anticipation) never ran: they stood and walked in the A-pose. Made-up knuckle points under the hand stand in
                // for the finger bones (fingers continue the forearm, index toward the front, little toward the back).
                bool madeUp = false;
                if (!A.index || !A.little || !A.mid)
                {
                    bool toon = false;
                    if (model.materials != null) foreach (var mm in model.materials) if (mm != null && mm.shader != null && mm.shader.name == "PolyApp/CharacterToon") { toon = true; break; }
                    if (!toon) continue;   // other fingerless characters: as before (no arm)
                    float u1 = modelScale * transform.lossyScale.x;
                    Vector3 fd = (A.hand.position - A.low.position).normalized, fw = Vector3.ProjectOnPlane(modelRoot.forward, fd).normalized;
                    System.Func<string, Vector3, Transform> mk = (nm, wp) => { var g = new GameObject(sn[sd] + nm).transform; g.SetParent(A.hand, false); g.position = wp; return g; };
                    A.mid = mk("MiddleProximal", A.hand.position + fd * (0.075f * u1));
                    A.index = mk("IndexProximal", A.hand.position + fd * (0.072f * u1) + fw * (0.022f * u1));
                    A.little = mk("LittleProximal", A.hand.position + fd * (0.062f * u1) - fw * (0.026f * u1));
                    madeUp = true;
                }
                A.bUp = A.up.localRotation; A.bLow = A.low.localRotation; A.bHand = A.hand.localRotation;
                Vector3 ax = (A.low.position - A.up.position).normalized;
                A.backLocal = A.up.InverseTransformDirection(Vector3.ProjectOnPlane(-modelRoot.forward, ax).normalized);
                if (madeUp)
                {
                    // palm side without a fist to measure: in the bind pose the palm faces the body
                    Vector3 fa0 = (A.hand.position - A.low.position).normalized;
                    Vector3 k0 = Vector3.ProjectOnPlane(A.index.position - A.little.position, fa0);
                    Vector3 inward = Vector3.ProjectOnPlane((hips ? hips.position : modelRoot.position) - A.hand.position, modelRoot.up);
                    A.ksign = Vector3.Dot(Vector3.Cross(fa0, k0), inward) >= 0 ? 1f : -1f;
                    arms[sd] = A; FingerlessHands = true;
                    continue;
                }
                // palm side = where the fingers curl to (fist pose), measured once on the bind pose
                var tip = model.Find(sn[sd] + "MiddleDistal") ?? A.mid;
                Vector3 p0 = tip.position - A.hand.position;
                var hb = handBones[sd];
                var keep = new Quaternion[hb != null ? hb.Length : 0];
                for (int i = 0; i < keep.Length; i++) if (hb[i]) keep[i] = hb[i].localRotation;
                SetHand(sd, 2);
                Vector3 p1 = tip.position - A.hand.position;
                for (int i = 0; i < keep.Length; i++) if (hb[i]) hb[i].localRotation = keep[i];
                Vector3 fa = (A.hand.position - A.low.position).normalized;
                Vector3 n = Vector3.ProjectOnPlane(p1 - p0, fa);
                Vector3 k = Vector3.ProjectOnPlane(A.index.position - A.little.position, fa);
                if (n.sqrMagnitude > 1e-12f && k.sqrMagnitude > 1e-12f) A.ksign = Vector3.Dot(Vector3.Cross(fa, k), n) >= 0 ? 1f : -1f;
                A.tw0 = model.Find(sn[sd] + "LowerArmTwist0"); A.tw1 = model.Find(sn[sd] + "LowerArmTwist1"); A.tw2 = model.Find(sn[sd] + "LowerArmTwist2");
                arms[sd] = A;
            }
        }

        // [arm rest] per-character body sizes (model metres, relative to the Hips bone, measured on the bind mesh without the
        // arms): profile.json "armBody": {"hip": half-width at the hips, "belly": belly front, "thigh": outer thigh half-width
        // 15-20 cm below the hips}. Defaults = Noa (hip .183, belly .14, thigh .127); the IK targets / wrist ellipse grow by
        // the difference (a slimmer body never pulls them in).
        // "thighTop": front/top of the thigh 15-20 cm below the hips (Noa .078) = how high the hand rests on the lap.
        const float NoaHip = 0.183f, NoaBelly = 0.14f, NoaThigh = 0.127f, NoaThighTop = 0.078f;
        float bodyDX, bodyDZ, bodyDT, bodyTop;
        void ReadArmBody(Dictionary<string, object> profile)
        {
            var b = profile?.O("armBody");
            bodyDX = b != null ? Mathf.Max(0f, b.F("hip", NoaHip) - NoaHip) : 0f;
            bodyDZ = b != null ? Mathf.Max(0f, b.F("belly", NoaBelly) - NoaBelly) : 0f;
            bodyDT = b != null ? Mathf.Max(0f, b.F("thigh", NoaThigh) - NoaThigh) : 0f;
            bodyTop = b != null ? Mathf.Max(0f, b.F("thighTop", NoaThighTop) - NoaThighTop) : 0f;
            // hanging arm: extra forward / outward offset (model m) and the reach used when the target is out of reach
            // (0.985 = Noa's ~18 deg soft elbow; lower = more elbow bend)
            hangFwd = b != null ? b.F("hangFwd", 0f) : 0f;
            hangOut = b != null ? b.F("hangOut", 0f) : 0f;
            hangReach = b != null ? Mathf.Clamp(b.F("reach", 0.985f), 0.8f, 0.985f) : 0.985f;
            hipPose = b == null || !(b.Get("hipPose") is bool hp) || hp;
        }
        float hangFwd, hangOut, hangReach = 0.985f;
        bool hipPose = true;
        // [arm ref] Noa's shoulder joint relative to her Hips bone (lateral, up, forward; model m) and arm length (shoulder ->
        // elbow -> wrist, model m), measured with /rigdiff. Profile "armRef": {} turns it on with these defaults.
        bool armRefOn; Vector3 armRefS = new Vector3(0.1395f, 0.394f, -0.008f); float armRefLen = 0.413f, myArmLen = 0.413f;
        // [relax] profile "relax": {"elbow": deg, "fwd": .., "out": .., "clavDown": deg, "sitBend": deg, "sitLean": deg, "asym": ..}
        bool relaxOn; float relaxElbow = 20f, relaxFwd = 0.15f, relaxOut = 0.06f, relaxClav = 4f, relaxSitBend = 65f, relaxSitLean = 8f, relaxAsym = 0.1f;
        void ReadRelax(Dictionary<string, object> r)
        {
            relaxOn = r != null; if (!relaxOn) return;
            relaxElbow = r.F("elbow", relaxElbow); relaxFwd = r.F("fwd", relaxFwd); relaxOut = r.F("out", relaxOut);
            relaxClav = r.F("clavDown", relaxClav); relaxSitBend = r.F("sitBend", relaxSitBend); relaxSitLean = r.F("sitLean", relaxSitLean);
            relaxAsym = r.F("asym", relaxAsym);
            for (int sd = 0; sd < 2; sd++) if (!clav[sd]) { clav[sd] = model.Find((sd == 0 ? "Left" : "Right") + "Shoulder"); if (clav[sd]) clavBind[sd] = clav[sd].localRotation; }
        }

        /// <summary>[relax] before the arm IK: shoulders a little down (clavicles) while the arms rest, and a small forward
        /// lean of the chest while sitting with hands on the lap. Weighted by the arm-rest / sit weights (clips with their
        /// own arm motion are untouched).</summary>
        // [sit spine] profile "sitSpine": {"spine": deg, "chest": deg, "upperChest": deg, "neck": deg, "head": deg} = a turn added
        // to those joints while seated (+ = bends forward, - = straightens / leans back), on top of the seated clip. For a
        // character whose seated idle slumps: a relaxed supported sit keeps the trunk upright to a little reclined, shoulders
        // over the hips, head balanced over the shoulders. No "sitSpine" entry = nothing changes.
        float[] sitSpineDeg; Transform[] sitSpineT;
        void ReadSitSpine(Dictionary<string, object> d)
        {
            sitSpineDeg = null; if (d == null) return;
            string[] names = { "Spine", "Chest", "UpperChest", "Neck", "Head" }, keys = { "spine", "chest", "upperChest", "neck", "head" };
            sitSpineDeg = new float[5]; sitSpineT = new Transform[5];
            for (int i = 0; i < 5; i++) { sitSpineDeg[i] = d.F(keys[i], 0f); sitSpineT[i] = model.Find(names[i]); }
        }
        void SitSpine(CharState s)
        {
            if (sitSpineDeg == null) return;
            float w = Mathf.Clamp01(Mathf.Max(s.armSit, s.seatW));
            if (w < 1e-3f) return;
            Vector3 ax = transform.right;
            for (int i = 0; i < 5; i++)
                if (sitSpineT[i] && Mathf.Abs(sitSpineDeg[i]) > 1e-3f) sitSpineT[i].rotation = Quaternion.AngleAxis(sitSpineDeg[i] * w, ax) * sitSpineT[i].rotation;
        }

        void RelaxBody(CharState s)
        {
            if (!relaxOn) return;
            float wr = Mathf.Clamp01(s.armRest + s.armWalk + s.armSit);
            if (wr > 1e-3f && relaxClav > 0f)
            {
                Vector3 Fw = transform.forward;
                for (int sd = 0; sd < 2; sd++)
                {
                    var c = clav[sd]; if (!c) continue;
                    float sg = sd == 0 ? 1f : -1f;   // left clavicle rolls down = + about forward in Unity's left-handed frame
                    var A = arms[sd]; Quaternion keep = A != null ? A.up.rotation : Quaternion.identity;
                    c.rotation = Quaternion.AngleAxis(-sg * relaxClav * wr, Fw) * c.rotation;
                    if (A != null) A.up.rotation = keep;   // the arm keeps its direction; only the shoulder point drops
                }
            }
            if (s.armSit > 1e-3f && Mathf.Abs(relaxSitLean) > 1e-3f)   // negative "sitLean" = leans BACK against the backrest (upright / reclined sitter)
            {
                var sp = model.Find("Spine"); var ch2 = model.Find("Chest");
                Vector3 ax = transform.right;
                if (sp) sp.rotation = Quaternion.AngleAxis(relaxSitLean * 0.5f * s.armSit, ax) * sp.rotation;
                if (ch2) ch2.rotation = Quaternion.AngleAxis(relaxSitLean * 0.5f * s.armSit, ax) * ch2.rotation;
            }
        }

        // ---------------- [sit pose] profile "sit": her own collarbones while seated ----------------
        // (Corona, 2026-11-03: seated she showed the model's raised-collarbone bind = shrugged shoulders near the ears; the
        // stand block lowers them only while standing.) While seated (sit idle / desk hands weight) each clavicle goes to HER
        // rest heading in the upper-chest frame, lowered by "clavDown" deg (+ pulled back by "clavBack"), BEFORE the arm IK,
        // so the lap / desk hands re-solve from the lowered shoulder. The upper arm keeps its direction (clips / actions that
        // own the arm keep their aim). Profile "sit": {"clavDown": 30, "clavBack": 0}. No "sit" entry = nothing changes.
        bool sitOn, sitLap; float sitClavDown, sitClavBack, sitLapAlong, sitLapIn, sitLapUp; Vector3 sitLapPole, sitLapPalm;
        Transform sitUC; Quaternion sitUCBindT;
        readonly Transform[] sitClav = new Transform[2];
        readonly Quaternion[] sitClavBind = new Quaternion[2];
        readonly Vector3[] sitClavDirUC = new Vector3[2];

        // [clav keep] profile "clavKeep": {"maxDrop": deg, "sit": 0..1}. Clips made for other bodies (talk / gesture / idle) can roll
        // the collarbones 25-30 deg below a doll's rest line: the shoulders sag like they have no bones. After the clips, each
        // collarbone is lifted back until its line to the shoulder joint sits at most maxDrop deg under its rest elevation (in the
        // upper-chest frame). The upper arm keeps its world aim, so gestures are unchanged; only the shoulder point rises.
        // "sit" = how much of it applies while seated (default 0: the sit pose's own clavDown rules there). No entry = off.
        float ckMax = -1f, ckSit; Transform ckUC; readonly Transform[] ckClav = new Transform[2], ckArm = new Transform[2];
        readonly Vector3[] ckDirUC = new Vector3[2];
        void InitClavKeep(Dictionary<string, object> d)
        {
            ckMax = -1f; if (d == null) return;
            ckUC = model.Find("UpperChest") ?? model.Find("Chest"); if (!ckUC) return;
            for (int sd = 0; sd < 2; sd++)
            {
                string sn = sd == 0 ? "Left" : "Right";
                ckClav[sd] = model.Find(sn + "Shoulder"); ckArm[sd] = model.Find(sn + "UpperArm");
                if (ckClav[sd] && ckArm[sd]) ckDirUC[sd] = Quaternion.Inverse(ckUC.rotation) * (ckArm[sd].position - ckClav[sd].position).normalized;
            }
            ckMax = Mathf.Max(0f, d.F("maxDrop", 6f)); ckSit = Mathf.Clamp01(d.F("sit", 0f));
        }
        void ClavKeep(CharState s)
        {
            if (ckMax < 0f || !ckUC) return;
            float sitW = Mathf.Clamp01(Mathf.Max(s.armSit, s.seatW));
            float w = Mathf.Lerp(1f, ckSit, sitW); if (w < 1e-3f) return;
            Vector3 up = ckUC.up;
            for (int sd = 0; sd < 2; sd++)
            {
                var c = ckClav[sd]; var ua = ckArm[sd]; if (!c || !ua) continue;
                Vector3 cur = (ua.position - c.position).normalized, rest = ckUC.rotation * ckDirUC[sd];
                float drop = Mathf.Asin(Mathf.Clamp(Vector3.Dot(rest, up), -1f, 1f)) * Mathf.Rad2Deg - Mathf.Asin(Mathf.Clamp(Vector3.Dot(cur, up), -1f, 1f)) * Mathf.Rad2Deg;
                if (drop <= ckMax) continue;
                Vector3 target = Vector3.RotateTowards(cur, up, (drop - ckMax) * w * Mathf.Deg2Rad, 0f);
                var uaRot = ua.rotation;
                c.rotation = Quaternion.FromToRotation(cur, target) * c.rotation;
                ua.rotation = uaRot;
            }
        }

        void InitSit(Dictionary<string, object> d)
        {
            sitOn = false;
            if (d == null || (d.Get("on") is bool on && !on)) return;
            sitUC = model.Find("UpperChest") ?? model.Find("Chest");
            if (!sitUC) return;
            sitUCBindT = Quaternion.Inverse(transform.rotation) * sitUC.rotation;
            for (int sd = 0; sd < 2; sd++)
            {
                var c = model.Find((sd == 0 ? "Left" : "Right") + "Shoulder");
                sitClav[sd] = c;
                if (!c || arms[sd] == null) { sitClav[sd] = null; continue; }
                sitClavBind[sd] = c.localRotation;
                sitClavDirUC[sd] = Quaternion.Inverse(sitUC.rotation) * (arms[sd].up.position - c.position);
            }
            sitClavDown = d.F("clavDown", 0f); sitClavBack = d.F("clavBack", 0f);
            sitLap = d.Has("lapPole") || d.Has("lapAlong") || d.Has("lapPalm");
            sitLapAlong = d.F("lapAlong", 0.45f); sitLapIn = d.F("lapIn", 0f); sitLapUp = d.F("lapUp", 0.105f);
            sitLapPole = JsonExt.Vec(d.Get("lapPole")) ?? new Vector3(0.82f, 0f, -0.57f);
            sitLapPalm = JsonExt.Vec(d.Get("lapPalm")) ?? new Vector3(-0.7f, -0.7f, 0f);
            sitOn = true;
            Debug.Log($"[PolyApp] [sit pose] {Key}: clavDown {sitClavDown}, clavBack {sitClavBack}");
        }

        void SitShoulders(CharState s)
        {
            if (!sitOn) return;
            float w = Mathf.Clamp01(s.armSit + (s.deskOne ? 0f : s.deskW));
            if (w <= 1e-3f) return;
            Quaternion ucF = sitUC.rotation * Quaternion.Inverse(sitUCBindT);
            Vector3 cU = ucF * Vector3.up, cF = ucF * Vector3.forward;
            for (int sd = 0; sd < 2; sd++)
            {
                var c = sitClav[sd]; var A = arms[sd]; if (!c || A == null) continue;
                Quaternion c0 = c.localRotation, keep = A.up.rotation;
                c.localRotation = sitClavBind[sd];
                Vector3 v = A.up.position - c.position;
                Vector3 dd = (sitUC.rotation * sitClavDirUC[sd]).normalized;
                dd = Toward(dd, -cU, sitClavDown);
                dd = Toward(dd, -cF, sitClavBack);
                c.rotation = Quaternion.FromToRotation(v, dd * v.magnitude) * c.rotation;
                c.localRotation = Quaternion.Slerp(c0, c.localRotation, w);
                A.up.rotation = keep;   // the arm keeps its aim; the IK after this re-solves the lap / desk hands
            }
        }

        // ---------------- [stand pose] profile "stand": a standing rest pose built on THIS character's own skeleton ----------------
        // (Corona, 2026-11-03: "stand straight and natural, don't reference her poses to Noa"). While she stands (CharState
        // armRest weight: not walking / sitting / playing an action) the clip's spine, neck, head, clavicles and arms are
        // replaced by: spine chain at her own rest (upright, no side bend, no twist vs the pelvis, tiny breathing), head =
        // her rest + a little of the clip's head life, clavicles lowered to "clavElev" deg above horizontal, upper arms
        // hanging with the smallest abduction (abdMin..abdMax) that keeps the palm "gap" m off her thigh / hip surface and the
        // arm outside her torso volume, elbows bent "elbow" deg, palms toward the thighs. Hips / legs keep the clip (sway).
        // Seated / walking / actions are untouched. Pure in t. Editor: profile.json is re-read when it changes (live tuning).
        bool standOn; string standPath; DateTime standStamp; float standNext;
        float stClavElev, stClavBack, stFlex, stElbow, stCarry, stAbdMin, stAbdMax, stGap, stPadU, stPadE, stPalmBack, stKeepHead,
              stLookTorso = 1f, stBreath, stGuards, stAsym, stSway, stWristFlex, stCalm, stHipYaw, stHandThick, stSpineShare,
              stUpright, stChestOpen, stNeckUp, stHeadLevel, stHeadRoll, stHeadPitch, stClipW, stClipOff;
        string stClip;
        Transform[] stB;                      // Spine, Chest, UpperChest, Neck, Head, LeftShoulder, RightShoulder
        Quaternion[] stBind; Quaternion stHipsBindT, stUCBindT, stHeadBindT;
        readonly Quaternion[] stSave = new Quaternion[8], stArmSave = new Quaternion[6];

        /// <summary>[stand pose] profile stand.clip: her own standing idle (weight shift, soft S spine) replaces the
        /// base / talking layers while she stands (weighted by armRest; actions / walk / sit untouched).</summary>
        Transform[] stLegB; Quaternion[] stLegBind;
        void StandClip(CharState s, float t, ref Vector3 hipsOff)
        {
            StandSelect(s.standPose);
            float w = Mathf.Clamp01(s.armRest) * stClipW;
            if (!standOn || stB == null || string.IsNullOrEmpty(stClip) || w <= 1e-3f) return;
            var c = lib.Get(stClip); if (c == null) return;
            lib.Sample(c, t + stClipOff, tmp, out var h);
            for (int b = 0; b < pose.Length; b++) pose[b] = Quaternion.Slerp(pose[b], tmp[b], w);
            hipsOff = Vector3.LerpUnclamped(hipsOff, h, w);
        }

        // [stand pose] several named poses: profile stand.poses {"pose1": {overrides}, ...}, stand.default; the cast picks one
        // with "stand": "pose3" (CharState.standPose). Each pose = the common stand values + its overrides (+ "left" / "right"
        // arm specs: {"mode": "hang"} or {"mode": "ik", "at": [x,y,z] wrist target (m, character frame x right / y up / z fwd,
        // from the hips bone), "pole", "palm", "fing": [x,y,z] in the same frame (x mirrored for nothing: absolute), "fingW",
        // "onArm": true = "at" is an offset from the OTHER forearm at "onArmAt" (0 elbow .. 1 wrist)}).
        Dictionary<string, object> stRoot; string stPoseName = "\u0001"; bool stDirty = true;
        readonly Dictionary<string, object>[] stArmSpec = new Dictionary<string, object>[2];
        readonly Vector3[] stClavDirUC = new Vector3[2];
        float stClavDown, stStraight, stLegs;
        public string StandPoseName => stPoseName;

        void ReadStand(Dictionary<string, object> d) { stRoot = d; stDirty = true; standOn = d != null && !(d.Get("on") is bool on && !on); }

        void StandSelect(string name)
        {
            if (stRoot == null) return;
            string def = stRoot.Get("default") as string;
            string n = string.IsNullOrEmpty(name) ? def : name;
            if (!stDirty && n == stPoseName) return;
            stDirty = false; stPoseName = n;
            var m = new Dictionary<string, object>();
            foreach (var kv in stRoot) if (kv.Key != "poses") m[kv.Key] = kv.Value;
            if (n != null && stRoot.O("poses")?.O(n) is Dictionary<string, object> p) foreach (var kv in p) m[kv.Key] = kv.Value;
            ParseStand(m);
        }

        void ParseStand(Dictionary<string, object> d)
        {
            stArmSpec[0] = d.O("left"); stArmSpec[1] = d.O("right");
            stClavDown = d.F("clavDown", 0f); stStraight = d.F("straight", 1f); stLegs = d.F("legs", 0f);
            stClavElev = d.F("clavElev", 6f); stClavBack = d.F("clavBack", 0f);
            stFlex = d.F("flex", 4f); stElbow = d.F("elbow", 15f); stCarry = d.F("carry", 3f);
            stAbdMin = d.F("abdMin", 1f); stAbdMax = d.F("abdMax", 30f); stGap = d.F("gap", 0.004f);
            stPadU = d.F("padUpper", 0.035f); stPadE = d.F("padElbow", 0.03f); stHandThick = d.F("handThick", 0.016f);
            stPalmBack = d.F("palmBack", 0.15f); stKeepHead = d.F("keepHead", 0.35f); stLookTorso = d.F("lookTorso", 0.25f);
            stBreath = d.F("breath", 1f); stGuards = d.F("guards", 0f); stAsym = d.F("asym", 3f); stSway = d.F("sway", 1f);
            stWristFlex = d.F("wristFlex", 10f); stCalm = d.F("calmWrist", 0.8f); stHipYaw = d.F("hipYaw", 0.7f);
            stSpineShare = d.F("spineShare", 0.55f);
            stUpright = d.F("upright", 0.6f); stChestOpen = d.F("chestOpen", 0f); stNeckUp = d.F("neckUp", 0.5f);
            stHeadLevel = d.F("headLevel", 0.8f); stHeadRoll = d.F("headRoll", 0.6f); stHeadPitch = d.F("headPitch", 0f);
            stClip = d.Get("clip") as string; stClipW = d.F("clipW", 1f); stClipOff = d.F("clipOffset", 0f);
            // "joints": {"lSh": [x, y, z], ...} = the manual pose editor's additive offsets (radians, Polybox "pose" event
            // convention with "add": true), turned on top of this pose while she stands. Written by the pose editor's
            // "Save to pose" button (PoseEditor.SaveToPose). Works even with "on": false (joints only, no stand rig).
            stJoints = null;
            if (d.O("joints") is Dictionary<string, object> jo)
                foreach (var kv in jo)
                {
                    int j = PoseJoints.Index(kv.Key); var v = JsonExt.Floats(kv.Value);
                    if (j < 0 || v == null || v.Length < 3) continue;
                    if (stJoints == null) stJoints = new PoseData { add = true };
                    stJoints.Set(j, PoseJoints.FromEuler(Mathf.Clamp(v[0], -3.2f, 3.2f), Mathf.Clamp(v[1], -3.2f, 3.2f), Mathf.Clamp(v[2], -3.2f, 3.2f)));
                }
        }

        // ---- [stand pose] profile pose "joints" (saved manual offsets) ----
        PoseData stJoints;
        /// <summary>profile.json this character was loaded from (null for extras).</summary>
        public string ProfilePath { get; private set; }
        /// <summary>The profile stand pose in use at the last evaluation (cast "stand" or the profile default; null = none).</summary>
        public string StandPoseNow => stRoot == null || stPoseName == "\u0001" ? null : stPoseName;
        /// <summary>The saved offsets of the pose in use (read only; null = none).</summary>
        public PoseData StandJointsNow => stJoints;

        void StandJoints(CharState s)
        {
            if (stRoot == null || jointBones == null) return;
            StandSelect(s.standPose);
            var d = stJoints; float w = Mathf.Clamp01(s.armRest);
            if (d == null || w <= 1e-3f) return;
            for (int j = 0; j < PoseJoints.Count; j++)
            {
                if (!d.has[j]) continue;
                var b = jointBones[j]; if (!b) continue;
                b.localRotation = Quaternion.Slerp(Quaternion.identity, d.rot[j], w) * b.localRotation;
            }
        }

        /// <summary>Re-read profile.json "stand" now (after the pose editor saved into it).</summary>
        public void ReloadStandNow()
        {
            if (standPath == null) return;
            try
            {
                standStamp = File.GetLastWriteTimeUtc(standPath);
                ReadStand((Json.Parse(File.ReadAllText(standPath)) as Dictionary<string, object>)?.O("stand"));
                if (stRoot != null) { stDirty = true; StandSelect(stPoseName == "\u0001" ? null : stPoseName); stDirty = true; }
            }
            catch (Exception e) { Debug.LogWarning("[stand pose] " + e.Message); }
        }

        void InitStand(Dictionary<string, object> profile, string path)
        {
            // [stand pose] every (non-extra) character watches its profile, so a "stand" block saved later by the pose
            // editor ("Save to pose") is picked up without a restart
            if (!IsExtra)
            {
                ProfilePath = path; standPath = path;
                try { standStamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default; } catch { }
            }
            var d = profile?.O("stand");
            if (d == null) return;
            string[] n = { "Spine", "Chest", "UpperChest", "Neck", "Head", "LeftShoulder", "RightShoulder" };
            stB = new Transform[n.Length]; stBind = new Quaternion[n.Length];
            for (int i = 0; i < n.Length; i++) { stB[i] = model.Find(n[i]); if (stB[i]) stBind[i] = stB[i].localRotation; }
            if (!hips || !stB[0] || !stB[2]) { stB = null; return; }
            var inv = Quaternion.Inverse(transform.rotation);
            stHipsBindT = inv * hips.rotation; stUCBindT = inv * stB[2].rotation; stHeadBindT = stB[4] ? inv * stB[4].rotation : Quaternion.identity;
            for (int sd = 0; sd < 2; sd++) if (stB[5 + sd] && arms[sd] != null) stClavDirUC[sd] = Quaternion.Inverse(stB[2].rotation) * (arms[sd].up.position - stB[5 + sd].position);
            string[] ln = { "LeftUpperLeg", "LeftLowerLeg", "LeftFoot", "RightUpperLeg", "RightLowerLeg", "RightFoot" };
            stLegB = new Transform[6]; stLegBind = new Quaternion[6];
            for (int i = 0; i < 6; i++) { stLegB[i] = model.Find(ln[i]); if (stLegB[i]) stLegBind[i] = stLegB[i].localRotation; }
            standPath = path;
            try { standStamp = File.GetLastWriteTimeUtc(path); } catch { }
            ReadStand(d);
            Debug.Log($"[PolyApp] [stand pose] {Key}: on {standOn}");
        }

        void StandReload()
        {
            if (standPath == null || !Application.isEditor || Time.realtimeSinceStartup < standNext) return;
            standNext = Time.realtimeSinceStartup + 1f;
            try
            {
                var st = File.GetLastWriteTimeUtc(standPath);
                if (st == standStamp) return;
                standStamp = st;
                ReadStand((Json.Parse(File.ReadAllText(standPath)) as Dictionary<string, object>)?.O("stand"));
                Debug.Log($"[PolyApp] [stand pose] {Key}: profile re-read, on {standOn}");
            }
            catch (Exception e) { Debug.LogWarning("[stand pose] " + e.Message); }
        }

        float StandBreath(float t) => Mathf.Sin(t * (2f * Mathf.PI / 4.6f) + (seed % 97) * 0.07f);

        void StandTorso(CharState s, float t)
        {
            StandSelect(s.standPose);
            float w = Mathf.Clamp01(s.armRest);
            if (!standOn || stB == null || w <= 1e-3f) return;
            // legs partly toward her rest (straighter knees); off by default
            if (stLegs > 0f && stLegB != null)
                for (int i = 0; i < 6; i++) if (stLegB[i]) stLegB[i].localRotation = Quaternion.Slerp(stLegB[i].localRotation, stLegBind[i], stLegs * w);
            for (int i = 0; i < 5; i++) if (stB[i]) stSave[i] = stB[i].localRotation;
            float br = StandBreath(t) * stBreath;
            Vector3 U = transform.up;
            var sp = stB[0]; var uc = stB[2]; var nk = stB[3]; var hdB = stB[4];
            // 1. upright: the upper chest's up axis partly back to her rest "up" (her mesh stands upright at bind; the
            //    clip's lean / side bend is reduced, its yaw and part of the sway stay). Shared by Spine (55 %) and Chest.
            if (stUpright > 0f)
            {
                Vector3 up0 = uc.rotation * Quaternion.Inverse(stUCBindT) * Vector3.up;
                var q = Quaternion.FromToRotation(up0, Vector3.Slerp(up0, U, stUpright));
                sp.rotation = Quaternion.Slerp(Quaternion.identity, q, stSpineShare) * sp.rotation;
                var ch2 = stB[1] ? stB[1] : sp;
                up0 = uc.rotation * Quaternion.Inverse(stUCBindT) * Vector3.up;
                q = Quaternion.FromToRotation(up0, Vector3.Slerp(up0, U, stUpright));
                ch2.rotation = q * ch2.rotation;
            }
            // 2. breathing + open chest (upper chest tips back a little: shoulders back, sternum up)
            Vector3 Fc = Vector3.ProjectOnPlane(uc.rotation * Quaternion.Inverse(stUCBindT) * Vector3.forward, U);
            if (Fc.sqrMagnitude < 1e-6f) Fc = transform.forward;
            Vector3 pitchAx = Vector3.Cross(Fc.normalized, U).normalized;   // + = forward tips up (chest opens)
            uc.rotation = Quaternion.AngleAxis(stChestOpen + 0.7f * br, pitchAx) * uc.rotation;
            // 2b. straight: no forward / backward lean of the Hips -> Head line (side view); the spine turns at its root
            if (hdB && stStraight > 0f)
            {
                Vector3 Fh = Fc.normalized, Hp = hips.position, Hd = hdB.position;
                Vector3 want = Hd - Fh * (Vector3.Dot(Hd - Hp, Fh) * stStraight);
                Vector3 a = Hd - sp.position, b = want - sp.position;
                if (a.sqrMagnitude > 1e-8f && b.sqrMagnitude > 1e-8f) sp.rotation = Quaternion.FromToRotation(a, b) * sp.rotation;
            }
            // 3. neck toward her rest neck (relative to the upper chest)
            if (nk && stNeckUp > 0f) nk.localRotation = Quaternion.Slerp(nk.localRotation, stBind[3], stNeckUp);
            // 4. head level (pitch toward headPitch, roll partly removed); the look-at turns it afterwards
            if (hdB)
            {
                Quaternion fr = hdB.rotation * Quaternion.Inverse(stHeadBindT);
                Vector3 f = fr * Vector3.forward;
                float elev = Mathf.Asin(Mathf.Clamp(Vector3.Dot(f, U), -1f, 1f)) * Mathf.Rad2Deg;
                Vector3 ax = Vector3.Cross(f, U);
                if (ax.sqrMagnitude > 1e-8f) hdB.rotation = Quaternion.AngleAxis((stHeadPitch - elev) * stHeadLevel, ax.normalized) * hdB.rotation;
                fr = hdB.rotation * Quaternion.Inverse(stHeadBindT);
                Vector3 r = fr * Vector3.right;
                float roll = Mathf.Asin(Mathf.Clamp(Vector3.Dot(r, U), -1f, 1f)) * Mathf.Rad2Deg;
                Vector3 ax2 = Vector3.Cross(r, U);
                if (ax2.sqrMagnitude > 1e-8f) hdB.rotation = Quaternion.AngleAxis(-roll * stHeadRoll, ax2.normalized) * hdB.rotation;
            }
            for (int i = 0; i < 5; i++) if (stB[i]) stB[i].localRotation = Quaternion.Slerp(stSave[i], stB[i].localRotation, w);
        }

        static Vector3 Toward(Vector3 a, Vector3 b, float deg)
        {
            Vector3 ax = Vector3.Cross(a, b);
            return ax.sqrMagnitude < 1e-10f ? a : Quaternion.AngleAxis(deg, ax.normalized) * a;
        }

        /// <summary>[stand pose] distance (world m) of point p outside the thigh / hip capsules (negative = inside).</summary>
        float StandThighDist(Vector3 p)
        {
            float best = 1e9f, k = modelScale;
            for (int leg = 0; leg < 2; leg++)
            {
                var L = arms[leg]; if (L == null || !L.upLeg || !L.lowLeg || thighR[leg] <= 0f) continue;
                Vector3 off = L.upLeg.TransformVector(thighC[leg]);
                Vector3 a = L.upLeg.position + off, e = L.lowLeg.position + off, ax = e - a;
                float len2 = ax.sqrMagnitude; if (len2 < 1e-8f) continue;
                float u = Mathf.Clamp01(Vector3.Dot(p - a, ax) / len2);
                best = Mathf.Min(best, Vector3.Distance(p, a + ax * u) - thighR[leg] * k);
            }
            return best;
        }

        /// <summary>[stand pose] true when p (padded by `pad` model m) is outside every torso slice ellipse.</summary>
        bool StandTorsoClear(Vector3 p, float pad)
        {
            if (torso == null) return true;
            foreach (var sl in torso)
            {
                Vector3 l = sl.bone.InverseTransformPoint(p) - sl.c;
                if (l.y < sl.y0 || l.y > sl.y1) continue;
                if (handBlock && sl.prof != null) { if (Mathf.Sqrt(l.x * l.x + l.z * l.z) < ProfR(sl.prof, Mathf.Atan2(l.x, l.z)) + pad) return false; continue; }
                float ax = sl.ax + pad, az = (l.z >= 0 ? sl.front : sl.back) + pad;
                if ((l.x / ax) * (l.x / ax) + (l.z / az) * (l.z / az) < 1f) return false;
            }
            return true;
        }

        /// <summary>[stand pose] how far (model m) p padded by `pad` is inside the deepest torso slice (negative = clear by that much).</summary>
        float StandTorsoDepth(Vector3 p, float pad)
        {
            float best = -1f;
            if (torso == null) return best;
            foreach (var sl in torso)
            {
                Vector3 l = sl.bone.InverseTransformPoint(p) - sl.c;
                if (l.y < sl.y0 || l.y > sl.y1) continue;
                float r = Mathf.Sqrt(l.x * l.x + l.z * l.z), rr;
                if (handBlock && sl.prof != null) rr = ProfR(sl.prof, Mathf.Atan2(l.x, l.z)) + pad;
                else
                {
                    float ax = sl.ax + pad, az = (l.z >= 0 ? sl.front : sl.back) + pad;
                    float q = Mathf.Sqrt((l.x / ax) * (l.x / ax) + (l.z / az) * (l.z / az));
                    rr = q > 1e-5f ? r / q : Mathf.Min(ax, az);
                }
                best = Mathf.Max(best, rr - r);
            }
            return best;
        }

        void StandSaveArms()
        {
            for (int sd = 0; sd < 2; sd++)
            {
                var A = arms[sd]; if (A == null) continue;
                stArmSave[sd * 3] = A.up.localRotation; stArmSave[sd * 3 + 1] = A.low.localRotation; stArmSave[sd * 3 + 2] = A.hand.localRotation;
            }
        }

        void StandRestoreArms(float k)
        {
            for (int sd = 0; sd < 2; sd++)
            {
                var A = arms[sd]; if (A == null) continue;
                A.up.localRotation = Quaternion.Slerp(A.up.localRotation, stArmSave[sd * 3], k);
                A.low.localRotation = Quaternion.Slerp(A.low.localRotation, stArmSave[sd * 3 + 1], k);
                A.hand.localRotation = Quaternion.Slerp(A.hand.localRotation, stArmSave[sd * 3 + 2], k);
            }
        }

        void StandArms(CharState s, float t)
        {
            float w = Mathf.Clamp01(s.armRest);
            if (!standOn || stB == null || w <= 1e-3f) return;
            Vector3 U = transform.up; float k = modelScale, br = StandBreath(t) * stBreath;
            bool Ik(int sd) => stArmSpec[sd] != null && (stArmSpec[sd].Get("mode") as string) == "ik";
            // hanging arms first, then IK arms (an IK hand may hold the other forearm)
            int[] order = Ik(0) && !Ik(1) ? new[] { 1, 0 } : new[] { 0, 1 };
            foreach (int sd in order)
            {
                var A = arms[sd]; if (A == null) continue;
                var c = stB[5 + sd];
                ArmFrame(sd, out var sv, out var F);
                // the arms hang from the (upright) chest frame: forward = the upper chest's heading
                Vector3 Fc = Vector3.ProjectOnPlane(stB[2].rotation * Quaternion.Inverse(stUCBindT) * Vector3.forward, U);
                if (Fc.sqrMagnitude > 1e-6f) { F = Fc.normalized; sv = Vector3.ProjectOnPlane(sv, F).normalized; }
                Quaternion c0 = c ? c.localRotation : Quaternion.identity, u0q = A.up.localRotation, l0q = A.low.localRotation, h0q = A.hand.localRotation;
                // clavicle: her rest heading, lowered to clavElev deg above horizontal (+ breathing)
                if (c)
                {
                    c.localRotation = stBind[5 + sd];
                    // in the upper chest's frame (the clip's shoulder tilt / sway carries): lateral, pulled back by clavBack,
                    // raised by clavElev (+ breathing)
                    Quaternion ucF = stB[2].rotation * Quaternion.Inverse(stUCBindT);
                    Vector3 cU = ucF * Vector3.up, cF = ucF * Vector3.forward, cR = ucF * Vector3.right;
                    Vector3 v = A.up.position - c.position;
                    // her rest direction (in the upper chest frame), lowered by clavDown and pulled back by clavBack
                    Vector3 d = (stB[2].rotation * stClavDirUC[sd]).normalized;
                    d = Toward(d, -cU, stClavDown - 0.5f * br);
                    d = Toward(d, -cF, stClavBack);
                    c.rotation = Quaternion.FromToRotation(v, d * v.magnitude) * c.rotation;
                }
                if (Ik(sd))
                {
                    var sp = stArmSpec[sd];
                    Vector3 Fr = F, Rr = Vector3.Cross(U, Fr).normalized;
                    Vector3 Fv(string key, Vector3 def) { var o = JsonExt.Vec(sp.Get(key)); var x = o ?? def; return Rr * x.x + U * x.y + Fr * x.z; }
                    float k1 = (seed % 997) * 0.017f + sd * 2.3f;
                    Vector3 T;
                    var other = arms[1 - sd];
                    if (sp.Get("onArm") is bool oa && oa && other != null)
                        T = Vector3.Lerp(other.low.position, other.hand.position, sp.F("onArmAt", 0.6f)) + Fv("at", Vector3.zero);
                    else
                        T = hips.position + Fv("at", new Vector3(0f, 0.1f, 0.2f));
                    T += (Fr * Wave(t * 0.5f, k1 + 1f) * 0.004f + U * 0.003f * br) * stSway;
                    Vector3 pole = Fv("pole", new Vector3(0f, -0.3f, -1f)), ikPalm = Fv("palm", new Vector3(0f, 0f, -1f)), fing = Fv("fing", Vector3.zero);
                    ArmSolve(A, T, pole.normalized, ikPalm.normalized, fing.sqrMagnitude > 1e-8f ? fing.normalized : Vector3.zero, sp.F("fingW", 0.5f), sp.F("straight", 0.4f), w, Vector3.zero);
                    if (c) c.localRotation = Quaternion.Slerp(c0, c.localRotation, w);
                    armContact[sd] = Mathf.Max(armContact[sd], stCalm * w);
                    continue;
                }
                var hs = stArmSpec[sd];   // per-arm hang overrides: flex, elbow, abdMin, palmBack
                // arm at its bind, then aimed
                A.up.localRotation = A.bUp; A.low.localRotation = A.bLow; A.hand.localRotation = A.bHand;
                Vector3 S = A.up.position, E0 = A.low.position, W0 = A.hand.position;
                float a = Vector3.Distance(S, E0), b = Vector3.Distance(E0, W0), pl = Vector3.Distance(W0, A.mid.position);
                if (a < 1e-5f || b < 1e-5f) continue;
                float k0 = (seed % 997) * 0.017f + sd * 2.3f, sgA = sd == 0 ? 1f : -1f;
                float flex = (hs != null ? hs.F("flex", stFlex) : stFlex) + sgA * stAsym * 0.3f + stSway * 1.2f * Wave(t * 0.5f, k0 + 1f);
                float elbow = (hs != null ? hs.F("elbow", stElbow) : stElbow) + sgA * stAsym * 0.5f + stSway * 1.5f * Wave(t * 0.43f, k0 + 4f);
                float abdMin = hs != null ? hs.F("abdMin", stAbdMin) : stAbdMin, palmBack = hs != null ? hs.F("palmBack", stPalmBack) : stPalmBack;
                Vector3 uDir = Vector3.zero, fDir = Vector3.zero;
                void Dirs(float abd)
                {
                    uDir = Toward(Toward(-U, sv, abd), F, flex);
                    fDir = Toward(Toward(uDir, F, elbow), sv, stCarry);
                }
                bool Ok(float abd)
                {
                    Dirs(abd);
                    Vector3 E = S + uDir * a, W = E + fDir * b, P = W + fDir * (0.5f * pl), tip = W + fDir * (1.7f * pl);
                    if (StandThighDist(P) - stHandThick * k < stGap * k) return false;
                    if (StandThighDist(tip) - 0.008f * k < stGap * 0.5f * k) return false;
                    if (!StandTorsoClear(S + uDir * (a * 0.6f), stPadU) || !StandTorsoClear(E, stPadE)) return false;
                    if (!StandTorsoClear(Vector3.Lerp(E, W, 0.5f), stPadE * 0.9f) || !StandTorsoClear(P, stHandThick)) return false;
                    return true;
                }
                // how deep (model m, + = inside) the deepest of the same test points would be at this abduction
                float Depth(float abd)
                {
                    Dirs(abd);
                    Vector3 E = S + uDir * a, W = E + fDir * b, P = W + fDir * (0.5f * pl), tip = W + fDir * (1.7f * pl);
                    float dd = Mathf.Max((stHandThick * k + stGap * k - StandThighDist(P)) / k, (0.008f * k + stGap * 0.5f * k - StandThighDist(tip)) / k);
                    dd = Mathf.Max(dd, Mathf.Max(StandTorsoDepth(S + uDir * (a * 0.6f), stPadU), StandTorsoDepth(E, stPadE)));
                    return Mathf.Max(dd, Mathf.Max(StandTorsoDepth(Vector3.Lerp(E, W, 0.5f), stPadE * 0.9f), StandTorsoDepth(P, stHandThick)));
                }
                float abdF;
                if (Perform)
                {
                    // [perform] a SOFT clearance: the share of the abduction range in which the arm would be in her (each 1-deg step
                    // weighted by its depth over +-1 cm), not the first clear angle. Her upper arm grazes the side of her bust along
                    // its swing; there the first clear angle ran from 25 to 6 deg in three frames while her shoulders came forward 3 mm
                    // (the shy stance) and the hanging hand jumped 10 cm (Test 3 round 13, 35.93 s). Same angle where the arm meets
                    // her squarely; no switch anywhere.
                    const int n = 29; const float eps = .01f; float acc = 0f;
                    for (int i = 0; i < n; i++) acc += Mathf.SmoothStep(0f, 1f, (Depth(abdMin + (stAbdMax - abdMin) * (i + .5f) / n) + eps) / (2f * eps));
                    abdF = abdMin + (stAbdMax - abdMin) * acc / n;
                }
                else if (Ok(abdMin)) abdF = abdMin;
                else if (!Ok(stAbdMax)) abdF = stAbdMax;
                else
                {
                    float lo = abdMin, hi = stAbdMax;
                    for (int it = 0; it < 12; it++) { float m = (lo + hi) * 0.5f; if (Ok(m)) hi = m; else lo = m; }
                    abdF = hi;
                }
                if (perfDbgOn && sd == 0) lookDbg = (lookDbg ?? "") + $"standL abd {abdF:F1} | ";
                Dirs(abdF);
                // upper arm: bind axis -> uDir, bind "back" -> the elbow's back (the elbow bends as a hinge)
                Vector3 ua = (E0 - S) / a, n0 = Vector3.ProjectOnPlane(A.up.TransformDirection(A.backLocal), ua);
                Vector3 bendDir = Vector3.ProjectOnPlane(fDir, uDir);
                Vector3 n1 = bendDir.sqrMagnitude > 1e-6f ? -bendDir.normalized : Vector3.ProjectOnPlane(-F, uDir).normalized;
                if (n0.sqrMagnitude > 1e-8f) A.up.rotation = Quaternion.LookRotation(uDir, n1) * Quaternion.Inverse(Quaternion.LookRotation(ua, n0.normalized)) * A.up.rotation;
                else A.up.rotation = Quaternion.FromToRotation(ua, uDir) * A.up.rotation;
                Vector3 Ec = A.low.position;
                A.low.rotation = Quaternion.FromToRotation(A.hand.position - Ec, fDir) * A.low.rotation;
                // forearm roll: palm toward the thigh (a little back), as in ArmSolve (limited, the rest in the wrist)
                Vector3 palm = (-sv - F * palmBack).normalized;
                Vector3 ax = (A.hand.position - A.low.position).normalized;
                Vector3 kn = Vector3.ProjectOnPlane(A.index.position - A.little.position, ax);
                Vector3 kd = Vector3.ProjectOnPlane(A.ksign * Vector3.Cross(palm, ax), ax);
                if (kn.sqrMagnitude > 1e-12f && kd.sqrMagnitude > 1e-12f)
                {
                    float need = Vector3.SignedAngle(kn, kd, ax);
                    float lt = Twist(A.low, A.bLow, A.hand.localPosition);
                    float fore = Mathf.Clamp(need, -LowerTwistMax - lt, LowerTwistMax - lt);
                    A.low.rotation = Quaternion.AngleAxis(fore, ax) * A.low.rotation;
                    float ht = Twist(A.hand, A.bHand, A.mid.localPosition);
                    float wr = Mathf.Clamp(need - fore, Mathf.Max(-25f, -HandTwistMax - ht), Mathf.Min(25f, HandTwistMax - ht));
                    if (Mathf.Abs(wr) > 0.01f) A.hand.rotation = Quaternion.AngleAxis(wr, ax) * A.hand.rotation;
                }
                // wrist: a soft flex toward the palm
                Vector3 f = (A.mid.position - A.hand.position).normalized;
                Vector3 nn = (A.ksign * Vector3.Cross(ax, Vector3.ProjectOnPlane(A.index.position - A.little.position, ax))).normalized;
                float wf = stWristFlex * Mathf.Deg2Rad;
                Vector3 wantF = (f * Mathf.Cos(wf) + nn * Mathf.Sin(wf)).normalized;
                A.hand.rotation = Quaternion.FromToRotation(f, wantF) * A.hand.rotation;
                // blend over whatever was there (walk / sit crossfades, actions)
                if (c) c.localRotation = Quaternion.Slerp(c0, c.localRotation, w);
                A.up.localRotation = Quaternion.Slerp(u0q, A.up.localRotation, w);
                A.low.localRotation = Quaternion.Slerp(l0q, A.low.localRotation, w);
                A.hand.localRotation = Quaternion.Slerp(h0q, A.hand.localRotation, w);
                armContact[sd] = Mathf.Max(armContact[sd], stCalm * w);   // calmer wrist life (the hand rests beside the leg)
            }
        }

        void ReadArmRef(Dictionary<string, object> r)
        {
            armRefOn = r != null;
            if (!armRefOn) return;
            armRefS = new Vector3(r.F("shoulderX", armRefS.x), r.F("shoulderY", armRefS.y), r.F("shoulderZ", armRefS.z));
            armRefLen = r.F("armLen", armRefLen);
            var A = arms[0] ?? arms[1];
            if (A != null) myArmLen = (Vector3.Distance(A.up.position, A.low.position) + Vector3.Distance(A.low.position, A.hand.position)) / Mathf.Max(1e-4f, modelScale * transform.lossyScale.x);
            Debug.Log($"[PolyApp] [arm ref] {Key}: arm {myArmLen:F3} vs ref {armRefLen:F3} (model m), ref shoulder {armRefS}");
        }

        // ---------------- [thigh guard] hands never inside the thighs / hips ----------------
        // Each thigh = a capsule around the UpperLeg bone, measured on the bind mesh at load (centre offset + radius of the
        // skin / shorts weighted to that leg, from 15 % above the hip joint to 75 % down the thigh). After every pose layer
        // the hand, knuckles, fingertip and lower forearm are tested; if one is closer than radius + thighGap the whole arm
        // swings about the shoulder (mostly FORWARD, a bit outward: no shoulder flare) until it clears. Pure in the pose.
        float thighGap;
        readonly Vector3[] thighC = new Vector3[2];   // capsule centre offset, UpperLeg local (model m)
        readonly float[] thighR = new float[2], thighLen = new float[2];

        void BuildThighs(Dictionary<string, object> b)
        {
            thighGap = b != null ? b.F("thighGap", 0f) : 0f;
            if (thighGap <= 0f) return;
            for (int sd = 0; sd < 2; sd++)
            {
                var A = arms[sd]; thighR[sd] = 0f;
                if (A == null || !A.upLeg || !A.lowLeg) continue;
                Vector3 a = A.upLeg.position, e = A.lowLeg.position; float L = Vector3.Distance(a, e); if (L < 1e-4f) continue;
                Vector3 u = (e - a) / L;
                var pts = new List<Vector3>();
                foreach (var smr in model.skinned)
                {
                    if (!smr || !smr.sharedMesh) continue;
                    var bones = smr.bones; int il = Array.IndexOf(bones, A.upLeg); if (il < 0) continue;
                    var bw = smr.sharedMesh.boneWeights; var vs = smr.sharedMesh.vertices;
                    for (int i = 0; i < vs.Length; i++)
                    {
                        var w = bw[i];
                        float wl = (w.boneIndex0 == il ? w.weight0 : 0) + (w.boneIndex1 == il ? w.weight1 : 0) + (w.boneIndex2 == il ? w.weight2 : 0) + (w.boneIndex3 == il ? w.weight3 : 0);
                        if (wl < 0.5f) continue;
                        Vector3 p = smr.transform.TransformPoint(vs[i]);
                        float s = Vector3.Dot(p - a, u) / L;
                        if (s < -0.15f || s > 0.75f) continue;
                        pts.Add(p - a - u * (s * L));
                    }
                }
                if (pts.Count < 20) continue;
                Vector3 c = Vector3.zero; foreach (var p in pts) c += p; c /= pts.Count;
                var ds = new List<float>(pts.Count); foreach (var p in pts) ds.Add((p - c).magnitude);
                ds.Sort(); float r = ds[(int)(ds.Count * 0.97f)];   // 97th percentile: the thigh + shorts, not stray verts
                // positions here are world (model root already scaled by modelScale): store model metres
                thighC[sd] = A.upLeg.InverseTransformVector(c); thighR[sd] = r / Mathf.Max(1e-4f, modelScale * transform.lossyScale.x); thighLen[sd] = L;
            }
            Debug.Log($"[PolyApp] [thigh guard] {Key}: thigh radius L {thighR[0]:F3} R {thighR[1]:F3} (model m), gap {thighGap}");
        }

        /// <summary>Smooth "max(d, R)" with a knee of +-band: d' = d far outside, = R deep inside, C1-continuous in between
        /// (no threshold: the push starts softly `band` before contact and is full at R - band).</summary>
        static float SoftOut(float d, float R, float band)
        {
            if (d >= R + band) return d;
            if (d <= R - band) return R;
            float x = R + band - d; return d + x * x / (4f * band);
        }

        /// <summary>[thigh guard] continuous push of a point out of both thigh capsules (radial, outward / forward only,
        /// never back or toward the midline), soft band; returns the displacement. Pure in the pose (no state).</summary>
        Vector3 ThighPush(int side, Vector3 p, float extraR)
        {
            Vector3 U = transform.up; ArmFrame(side, out var sv, out var F);
            float k = modelScale, band = 0.03f * k;
            Vector3 sum = Vector3.zero;
            for (int leg = 0; leg < 2; leg++)
            {
                var L = arms[leg]; if (L == null || !L.upLeg || !L.lowLeg || thighR[leg] <= 0f) continue;
                Vector3 off = L.upLeg.TransformVector(thighC[leg]);
                Vector3 a = L.upLeg.position + off, e = L.lowLeg.position + off;
                Vector3 ax = e - a; float len = ax.magnitude; if (len < 1e-5f) continue; ax /= len;
                float s = Vector3.Dot(p - a, ax);
                // fade the capsule in below the hip joint and out toward the knee (no hard ends)
                float along = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.05f * len, 0.12f * len, s)) * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.65f * len, 0.9f * len, s)));
                if (along <= 0f) continue;
                Vector3 q = a + ax * Mathf.Clamp(s, 0f, len), rad = Vector3.ProjectOnPlane(p - q, ax); float d = rad.magnitude;
                float R = (thighR[leg] + thighGap) * k + extraR;
                float d2 = SoftOut(d, R, band);
                if (d2 - d <= 1e-6f) continue;
                Vector3 rd = d > 1e-4f ? rad / d : sv;
                if (leg == side && Vector3.Dot(rd, sv) < 0f) rd -= sv * Vector3.Dot(rd, sv);   // never inward
                if (Vector3.Dot(rd, F) < 0f) rd -= F * Vector3.Dot(rd, F);                     // never backward
                rd = Vector3.ProjectOnPlane(rd + F * 0.35f + sv * 0.1f, U);                    // a little forward: soft elbow, no flare
                if (rd.sqrMagnitude < 1e-8f) rd = F;
                sum += rd.normalized * ((d2 - d) * along);
            }
            return sum;
        }

        // ---------------- [chest guard] torso / bust volume (profile armBody "chestGap") ----------------
        // At load the torso skin (no arm / leg / head influence) is cut into height slices from the hips to just below the
        // shoulder joints; each slice stores, in its spine bone's local frame, the centre and the 97th-percentile half-widths
        // (lateral, front, back). The hand, knuckles, finger tips, wrist, forearm and elbow are then kept a soft `chestGap`
        // outside that volume (same SoftOut band as the thighs), inside the arm-rest IK target and in the safety net.
        float chestGap;
        struct TorsoSlice { public Transform bone; public Vector3 c; public float y0, y1, ax, front, back; public bool leg; public float[] prof; }
        // [real profile] the slice's REAL cross-section: the body + clothes radius (model m, from the slice centre) in ProfN
        // directions round her (0 = straight forward, + toward her left... measured as atan2(x, z) in the model frame). The
        // ellipse (97th percentile half-widths) cut the bust and belly bulges: hands sank 1-3 cm into her tummy where the
        // ellipse said "outside" (owner screenshot). Hair and outline shells are left out (hair is not a wall).
        const int ProfN = 48;
        static float ProfR(float[] prof, float th)
        {
            float f = (th / (2f * Mathf.PI) + 1f) * ProfN; int i0 = Mathf.FloorToInt(f); float u = f - i0;
            int a = ((i0 % ProfN) + ProfN) % ProfN, b = (a + 1) % ProfN;
            return Mathf.Lerp(prof[a], prof[b], u);
        }
        TorsoSlice[] torso;
        // [hand block 2026-11-20] VRoid dolls (materials on PolyApp/CharacterToon), or profile armBody "block": true / false.
        // The torso volume is extended DOWN over the skirt / hips / upper thighs (slices on the Hips bone, built from the
        // clothes too), the guard runs with wider limits and several passes, and it also corrects arms posed by a script
        // "pose" event (only the pose editor's live draft is left alone). Other characters: unchanged.
        /// <summary>[fingerless arms] true = the hand is one rigid piece (VRoid dolls): it cannot close, and bending the wrist far shears the thumb.</summary>
        public bool FingerlessHands { get; private set; }
        /// <summary>A character on PolyApp/CharacterToon (VRoid dolls): the same test that turns the hand blocker on.</summary>
        public bool ToonBody => handBlock;
        SoftSway sway;                              // [soft sway]
        SecChains sec;                              // [sec chains]
        public float SecFloorY = float.NaN;         // [sec chains] ground height under her this frame (set by the Director)
        public static float SwayTime = float.NaN;   // [soft sway] unstepped script time of the frame being drawn
        bool handBlock;
        readonly bool[] draftArm = new bool[2];
        readonly Arm[] blockArm = new Arm[2];
        // [solid body] each forearm's measured radius (model units) near the elbow / near the wrist: the blocker tests points ON the
        // bone axis, so its margin must be the arm's own thickness (a fixed 1.2-1.5 cm left the forearm skin 2-4 cm inside her -
        // /clipcheck blocker_sees_cm showed the blocker knew). A sleeve counts 2 cm less (it may bunch into its own garment).
        readonly float[] foreRE = new float[2], foreRW = new float[2];
        Arm GuardArm(int side) => arms[side] ?? blockArm[side];

        void BuildTorso(Dictionary<string, object> b)
        {
            chestGap = b != null ? b.F("chestGap", 0f) : 0f;
            handBlock = false;
            object hbo = b != null ? b.Get("block") : null;
            if (hbo is bool hbv) handBlock = hbv;
            else if (model.materials != null) foreach (var mm in model.materials) if (mm != null && mm.shader != null && mm.shader.name == "PolyApp/CharacterToon") { handBlock = true; break; }
            if (handBlock && chestGap <= 0f) chestGap = 0.02f;
            // [hand block] VRoid dolls have NO finger bones (folded into the hand), so BuildArms made no arm for them and none
            // of the arm guards ever ran. The blocker gets its own minimal arm: shoulder, elbow, wrist + a made-up finger point.
            if (handBlock)
            {
                string[] sn = { "Left", "Right" };
                for (int sd = 0; sd < 2; sd++)
                {
                    blockArm[sd] = null;
                    if (arms[sd] != null) continue;
                    var A = new Arm { up = model.Find(sn[sd] + "UpperArm"), low = model.Find(sn[sd] + "LowerArm"), hand = model.Find(sn[sd] + "Hand"), upLeg = model.Find(sn[sd] + "UpperLeg"), lowLeg = model.Find(sn[sd] + "LowerLeg") };
                    if (!A.up || !A.low || !A.hand) continue;
                    var tip = new GameObject(sn[sd] + "HandBlockTip").transform; tip.SetParent(A.hand, false);
                    tip.position = A.hand.position + (A.hand.position - A.low.position).normalized * (0.075f * modelScale * transform.lossyScale.x);
                    A.mid = A.index = A.little = tip;
                    Vector3 axU = (A.low.position - A.up.position).normalized;
                    A.backLocal = A.up.InverseTransformDirection(Vector3.ProjectOnPlane(-modelRoot.forward, axU).normalized);
                    blockArm[sd] = A;
                }
            }
            if (chestGap <= 0f || !hips) return;
            var spineB = new List<Transform>(); foreach (var n in new[] { "Hips", "Spine", "Chest", "UpperChest" }) { var t = model.Find(n); if (t) spineB.Add(t); }
            float yTop = 1e9f; for (int sd = 0; sd < 2; sd++) if (GuardArm(sd) != null) yTop = Mathf.Min(yTop, modelRoot.InverseTransformPoint(GuardArm(sd).up.position).y);
            float yBot = modelRoot.InverseTransformPoint(hips.position).y;
            if (yTop > 1e8f || yTop <= yBot) return;
            float yHip = yBot;
            var ga0 = GuardArm(0);
            if (handBlock && ga0 != null && ga0.upLeg && ga0.lowLeg)   // [hand block] down to the lower thigh (skirt)
                yBot -= 0.8f * Mathf.Abs(modelRoot.InverseTransformPoint(ga0.upLeg.position).y - modelRoot.InverseTransformPoint(ga0.lowLeg.position).y);
            yTop -= 0.02f; int N = handBlock ? 20 : 12;
            var pts = new List<Vector3>[N]; for (int i = 0; i < N; i++) pts[i] = new List<Vector3>();
            var ptsP = new List<Vector3>[N]; for (int i = 0; i < N; i++) ptsP[i] = new List<Vector3>();   // [real profile] no hair / shells
            foreach (var smr in model.skinned)
            {
                if (!smr || !smr.sharedMesh) continue;
                string mnl = smr.name.ToLowerInvariant(); bool shellM = mnl.Contains("ink") || mnl.Contains("hair");
                // [real profile] the parts (sub-meshes) that are her body or clothes: a VRoid doll can be ONE renderer whose parts
                // include the outline shells (VRInk*, inverted hulls) and the hair - those are not walls
                bool[] bodyV = null;
                {
                    var sm = smr.sharedMesh; var mats = smr.sharedMaterials;
                    if (sm.isReadable && sm.subMeshCount > 1)
                    {
                        bodyV = new bool[sm.vertexCount];
                        for (int sub = 0; sub < sm.subMeshCount; sub++)
                        {
                            string mt = sub < mats.Length && mats[sub] ? mats[sub].name.ToLowerInvariant() : "";
                            if (mt.Contains("ink") || mt.Contains("hair") || mt.Contains("eye") || mt.Contains("mouth") || mt.Contains("lash") || mt.Contains("brow")) continue;
                            foreach (int vi in sm.GetTriangles(sub)) bodyV[vi] = true;
                        }
                    }
                }
                var m = new Mesh(); smr.BakeMesh(m, false); var v = m.vertices; Destroy(m);
                var bw = smr.sharedMesh.boneWeights; var bones = smr.bones;
                // [solid body] forearm radius of this renderer: distance of the forearm's vertices from its bone axis (median)
                var fd = new[] { new List<float>(), new List<float>(), new List<float>(), new List<float>() };   // L elbow, L wrist, R elbow, R wrist
                Vector3[] fe = new Vector3[2], fw = new Vector3[2]; bool[] fok = new bool[2];
                for (int sd = 0; sd < 2; sd++) { var GA = GuardArm(sd); if (GA == null || !GA.low || !GA.hand) continue; fe[sd] = modelRoot.InverseTransformPoint(GA.low.position); fw[sd] = modelRoot.InverseTransformPoint(GA.hand.position); fok[sd] = (fw[sd] - fe[sd]).sqrMagnitude > 1e-6f; }
                for (int i = 0; i < v.Length; i++)
                {
                    var w = bw[i]; var bt = w.boneIndex0 < bones.Length ? bones[w.boneIndex0] : null; if (!bt) continue;
                    string bn = bt.name;
                    if (handBlock && !shellM && w.weight0 >= 0.5f && bn.Contains("LowerArm") && (bodyV == null || (i < bodyV.Length && bodyV[i])))
                    {
                        int fs = bn.Contains("Left") ? 0 : bn.Contains("Right") ? 1 : -1;
                        if (fs >= 0 && fok[fs])
                        {
                            Vector3 fp = modelRoot.InverseTransformPoint(smr.transform.TransformPoint(v[i])), ax = fw[fs] - fe[fs];
                            float tt = Vector3.Dot(fp - fe[fs], ax) / ax.sqrMagnitude;
                            if (tt > 0.08f && tt < 0.92f) fd[fs * 2 + (tt < 0.45f ? 0 : 1)].Add((fp - (fe[fs] + ax * tt)).magnitude);
                        }
                    }
                    bool legV = bn.Contains("Leg");
                    if (legV && !(handBlock && bn.Contains("UpperLeg"))) continue;   // [hand block] skirt / thigh skin counts below the hips
                    if (bn.Contains("Arm") || bn.Contains("Elbow") || bn.Contains("Hand") || bn.Contains("Foot") || bn.Contains("Head") || bn.Contains("Neck") || bn.Contains("Thumb") || bn.Contains("Index") || bn.Contains("Middle") || bn.Contains("Ring") || bn.Contains("Little") || w.weight0 < 0.5f) continue;
                    Vector3 p = modelRoot.InverseTransformPoint(smr.transform.TransformPoint(v[i]));
                    if (legV && p.y > yHip) continue;
                    int k = Mathf.FloorToInt((p.y - yBot) / (yTop - yBot) * N); if (k < 0 || k >= N) continue;
                    pts[k].Add(p);
                    if (!shellM && !bn.Contains("Hair") && (bodyV == null || (i < bodyV.Length && bodyV[i]))) ptsP[k].Add(p);
                }
                {
                    bool skinM = mnl.Contains("body") || mnl.Contains("skin");
                    for (int q = 0; q < 4; q++)
                    {
                        if (fd[q].Count < 20) continue;
                        fd[q].Sort(); float r = fd[q][fd[q].Count / 2] - (skinM ? 0f : 0.02f);
                        if (q % 2 == 0) foreRE[q / 2] = Mathf.Max(foreRE[q / 2], r); else foreRW[q / 2] = Mathf.Max(foreRW[q / 2], r);
                    }
                }
            }
            if (handBlock) Debug.Log($"[PolyApp] [solid body] {Key}: forearm radius L {foreRE[0] * 100f:F1}/{foreRW[0] * 100f:F1} cm, R {foreRE[1] * 100f:F1}/{foreRW[1] * 100f:F1} cm (elbow / wrist)");
            var list = new List<TorsoSlice>();
            for (int k = 0; k < N; k++)
            {
                if (pts[k].Count < 30) continue;
                float y0 = yBot + (yTop - yBot) * k / N, y1 = yBot + (yTop - yBot) * (k + 1) / N, ym = (y0 + y1) * 0.5f;
                // the spine bone whose bind position is closest below the slice centre
                Transform bone = spineB[0]; foreach (var sb in spineB) if (modelRoot.InverseTransformPoint(sb.position).y <= ym) bone = sb;
                var xs = new List<float>(); var zs = new List<float>(); float cx = 0;
                foreach (var p in pts[k]) cx += p.x; cx /= pts[k].Count;
                var zl = new List<float>(); foreach (var p in pts[k]) zl.Add(p.z); zl.Sort(); float cz = (zl[(int)(zl.Count * 0.03f)] + zl[(int)(zl.Count * 0.97f)]) * 0.5f;
                foreach (var p in pts[k]) { xs.Add(Mathf.Abs(p.x - cx)); zs.Add(p.z - cz); }
                xs.Sort(); zs.Sort();
                float ax = xs[(int)(xs.Count * 0.97f)], fr = zs[(int)(zs.Count * 0.97f)], bk = -zs[(int)(zs.Count * 0.03f)];
                Vector3 cW = modelRoot.TransformPoint(new Vector3(cx, ym, cz));
                Vector3 cL = bone.InverseTransformPoint(cW);
                float sy = (y1 - y0) * 0.5f;
                // [real profile] the largest radius in each direction (a direction's neighbours count too: no gaps between bins);
                // directions with no vertex (a slit, a hole) take the ellipse
                float[] prof = null;
                if (ptsP[k].Count >= 30)
                {
                    prof = new float[ProfN]; var hasP = new bool[ProfN];
                    foreach (var p in ptsP[k])
                    {
                        float dx = p.x - cx, dz = p.z - cz, r = Mathf.Sqrt(dx * dx + dz * dz);
                        float f = (Mathf.Atan2(dx, dz) / (2f * Mathf.PI) + 1f) * ProfN; int bi = ((Mathf.RoundToInt(f) % ProfN) + ProfN) % ProfN;
                        for (int db = -1; db <= 1; db++) { int bb = (bi + db + ProfN) % ProfN; float rr = db == 0 ? r : r * .985f; if (rr > prof[bb]) { prof[bb] = rr; hasP[bb] = true; } }
                    }
                    for (int bb = 0; bb < ProfN; bb++)
                        if (!hasP[bb])
                        {
                            float th = (bb / (float)ProfN) * 2f * Mathf.PI, sx = Mathf.Sin(th), cz2 = Mathf.Cos(th);
                            float az0 = cz2 >= 0f ? Mathf.Max(.02f, fr) : Mathf.Max(.02f, bk);
                            prof[bb] = 1f / Mathf.Sqrt((sx / ax) * (sx / ax) + (cz2 / az0) * (cz2 / az0));
                        }
                }
                list.Add(new TorsoSlice { bone = bone, c = cL, y0 = -sy, y1 = sy, ax = ax, front = Mathf.Max(0.02f, fr), back = Mathf.Max(0.02f, bk), leg = ym < yHip, prof = prof });
            }
            torso = list.ToArray();
            string s = ""; foreach (var t in torso) s += $"[{t.bone.name} c.y {t.c.y:F2} x {t.ax:F3} f {t.front:F3} b {t.back:F3}{(t.prof != null ? $" real f {t.prof[0]:F3} side {t.prof[ProfN / 4]:F3}" : "")}] ";
            Debug.Log($"[PolyApp] [chest guard] {Key}: {torso.Length} slices {s}");
        }

        /// <summary>[chest guard] soft push of a world point out of the torso volume (outward along the slice ellipse normal,
        /// mixed toward forward / outward so arms never get pushed backward). Zero when clear. Pure in the pose.</summary>
        Vector3 TorsoPush(int side, Vector3 p, float extra)
        {
            if (torso == null || torso.Length == 0) return Vector3.zero;
            Vector3 sum = Vector3.zero; float band = 0.025f;
            ArmFrame(side, out var sv, out var F);
            // [hand block] the slices below the hips (skirt / thighs) only count while this side's thigh hangs down (standing,
            // walking): when she sits or kneels the skirt is no longer where it was measured
            float legK = 1f; var Al = GuardArm(side);
            if (Al != null && Al.upLeg && Al.lowLeg && hips)
                legK = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.6f, 0.85f, Vector3.Dot((Al.lowLeg.position - Al.upLeg.position).normalized, -hips.up)));
            foreach (var sl in torso)
            {
                // the bone's frame carries model-root scale; its local axes are the model axes at bind (identity rest)
                Vector3 l = sl.bone.InverseTransformPoint(p) - sl.c;
                float hy = (sl.y1 - sl.y0);
                float wy = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(hy * 0.5f, hy * 1.5f, Mathf.Abs(l.y)));
                if (sl.leg) wy *= legK;
                if (wy <= 0f) continue;
                float az = l.z >= 0 ? sl.front : sl.back;
                float ax = sl.ax + chestGap + extra, azz = az + chestGap + extra;
                float d, R; Vector3 nL;
                if (handBlock && sl.prof != null)
                {
                    // [real profile] the distance from the slice centre vs her real radius in that direction (+ the margin)
                    d = Mathf.Sqrt(l.x * l.x + l.z * l.z); R = ProfR(sl.prof, Mathf.Atan2(l.x, l.z)) + chestGap + extra;
                    nL = new Vector3(l.x, 0f, l.z); if (nL.sqrMagnitude < 1e-10f) nL = new Vector3(0, 0, 1);
                }
                else
                {
                    float r = Mathf.Sqrt((l.x / ax) * (l.x / ax) + (l.z / azz) * (l.z / azz));   // 1 = on the (padded) surface
                    if (r <= 1e-5f) r = 1e-5f;
                    float scaleR = Mathf.Sqrt(ax * azz);                                         // metres per unit of r (approx)
                    d = r * scaleR; R = scaleR;
                    nL = new Vector3(l.x / (ax * ax), 0f, l.z / (azz * azz)); if (nL.sqrMagnitude < 1e-10f) nL = new Vector3(0, 0, 1);
                }
                float d2 = SoftOut(d, R, band);
                if (d2 - d <= 1e-6f) continue;
                // [hands out fix] a wide, flat body (long coat: much wider than deep) has a surface normal that leans FORWARD
                // even beside the hip, and over the 3 passes a hanging hand crept round to the front of the coat ("hands out").
                // Push along the line from the body's middle through the hand instead: a hand at the side leaves sideways.
                if (handBlock) { nL = new Vector3(l.x, 0f, l.z); if (nL.sqrMagnitude < 1e-10f) nL = new Vector3(0, 0, 1); }
                Vector3 nW = sl.bone.TransformDirection(nL.normalized);
                if (!handBlock)
                {
                    if (Vector3.Dot(nW, F) < 0f) nW -= F * Vector3.Dot(nW, F) * 1.2f;   // never push backward (behind the body is not an exit)
                    nW = (nW + F * 0.4f).normalized;
                }
                // [hand block] straight out of the surface, also backward: a hand held BEHIND the back was pushed forward,
                // through the body (measured: "hand inside the body, 4 cm from the spine" in mx_idle_bashful)
                else nW = nW.normalized;
                sum += nW * ((d2 - d) * wy * modelScale);
            }
            return sum;
        }

        /// <summary>[x-ray] how deep (world m) the solid-body blocker's own body model (its torso slices, no margins) thinks a world
        /// point is inside her; below 0 = outside, -1 = no slice there. /clipcheck prints it next to the real-mesh depth: when the
        /// real mesh says "inside" and this says "outside", the blocker's body is too small there (fix the slices, not the pose).</summary>
        public float BlockerDepth(Vector3 p)
        {
            if (torso == null || torso.Length == 0) return -1f;
            float best = -1f;
            foreach (var sl in torso)
            {
                Vector3 l = sl.bone.InverseTransformPoint(p) - sl.c;
                float hy = sl.y1 - sl.y0; if (Mathf.Abs(l.y) > hy * 0.5f) continue;   // this slice's own band only
                float d, R;
                if (sl.prof != null) { d = Mathf.Sqrt(l.x * l.x + l.z * l.z); R = ProfR(sl.prof, Mathf.Atan2(l.x, l.z)); }
                else
                {
                    float az = l.z >= 0 ? sl.front : sl.back;
                    float r = Mathf.Sqrt((l.x / sl.ax) * (l.x / sl.ax) + (l.z / az) * (l.z / az)), sc = Mathf.Sqrt(sl.ax * az);
                    d = r * sc; R = sc;
                }
                best = Mathf.Max(best, (R - d) * modelScale);
            }
            return best;
        }

        /// <summary>[thigh guard] safety net after every layer (clips the arm rest does not drive): a SMALL, continuous swing
        /// of the upper arm (capped 8 deg) plus a little elbow flex, from the soft push of the hand + finger tips.
        /// No threshold and no iteration, so it can never pop between frames; the arm-rest IK already keeps its targets out.</summary>
        void ThighGuard(int side)
        {
            // [pose edit] an arm the user posed by hand (manual pose event / editor draft) is not pushed back by the guards:
            // they would undo the drag (the editor stores what it shows, so every drag step would ratchet the arm outward)
            float man = Mathf.Clamp01(manualArm[side]);
            if (handBlock) man = draftArm[side] ? 1f : 0f;   // [hand block] script poses are corrected too; only the editor's live draft is not
            if (man >= 0.999f) return;
            var A0 = GuardArm(side); if (A0 == null) return;
            Quaternion u0 = A0.up.localRotation, l0 = A0.low.localRotation;
            ThighGuardCore(side);
            if (man > 1e-3f) { A0.up.localRotation = Quaternion.Slerp(A0.up.localRotation, u0, man); A0.low.localRotation = Quaternion.Slerp(A0.low.localRotation, l0, man); }
        }

        void ThighGuardCore(int side)
        {
            var A = GuardArm(side); if (A == null) return;
            // [chest guard] forearm / wrist / hand out of the torso: swing the upper arm at the shoulder for the elbow, then
            // the forearm at the elbow for the hand (both soft, capped), so the arm keeps the clip's shape around the body
            if (torso != null && torso.Length > 0)
            {
                // [hand block] VRoid dolls: wider limits and 3 passes (each pass still smooth: no threshold, no pop)
                int passes = handBlock ? 3 : 1; float capE = handBlock ? 40f : 20f, capH = handBlock ? 60f : 30f;
                for (int pass = 0; pass < passes; pass++)
                {
                    Vector3 S0 = A.up.position, E0 = A.low.position;
                    Vector3 pe = TorsoPush(side, Vector3.Lerp(E0, A.hand.position, 0.25f), 0f);
                    if (handBlock) { Vector3 pe2 = TorsoPush(side, E0, 0f); if (pe2.sqrMagnitude > pe.sqrMagnitude) pe = pe2; }   // the elbow itself too
                    if (pe.sqrMagnitude > 1e-10f)
                    {
                        var qe = Quaternion.FromToRotation(E0 - S0, E0 - S0 + pe); qe.ToAngleAxis(out float ae, out Vector3 axe); if (ae > 180f) ae -= 360f;
                        A.up.rotation = Quaternion.AngleAxis(capE * (float)Math.Tanh(ae / capE), axe) * A.up.rotation;
                    }
                    Vector3 E1 = A.low.position, h1 = A.hand.position, m1 = A.mid.position, tip1 = m1 + (m1 - h1) * 0.9f;
                    Vector3 ph = TorsoPush(side, h1, 0.01f), pt = TorsoPush(side, tip1, 0f), pf = TorsoPush(side, Vector3.Lerp(E1, h1, 0.6f), 0f);
                    Vector3 pc = ph; if (pt.sqrMagnitude > pc.sqrMagnitude) pc = pt; if (pf.sqrMagnitude > pc.sqrMagnitude) pc = pf;
                    if (pc.sqrMagnitude > 1e-10f)
                    {
                        var qh = Quaternion.FromToRotation(h1 - E1, h1 - E1 + pc); qh.ToAngleAxis(out float ah, out Vector3 axh); if (ah > 180f) ah -= 360f;
                        A.low.rotation = Quaternion.AngleAxis(capH * (float)Math.Tanh(ah / capH), axh) * A.low.rotation;
                    }
                    else if (pe.sqrMagnitude <= 1e-10f) break;
                }
                // [hand block] the push may not bend the elbow the wrong way: a forearm that ends up behind the straight line
                // of the upper arm (toward the elbow's back side) is brought back to straight
                if (handBlock)
                {
                    Vector3 u = (A.low.position - A.up.position).normalized, f = (A.hand.position - A.low.position).normalized;
                    Vector3 bk = Vector3.ProjectOnPlane(A.up.TransformDirection(A.backLocal), u);
                    if (bk.sqrMagnitude > 1e-8f)
                    {
                        bk.Normalize(); float back = Vector3.Dot(f, bk);
                        if (back > 0f) { Vector3 f2 = (f - bk * back).normalized; A.low.rotation = Quaternion.FromToRotation(f, f2) * A.low.rotation; }
                    }
                }
            }
            if (thighGap <= 0f) return;
            Vector3 h = A.hand.position, m = A.mid.position, tip = m + (m - h) * 0.9f;
            Vector3 push = ThighPush(side, h, 0.02f * modelScale) * 0.6f + ThighPush(side, tip, 0.01f * modelScale) * 0.4f;
            if (push.sqrMagnitude < 1e-10f) return;
            Vector3 S = A.up.position, r0 = h - S;
            var q = Quaternion.FromToRotation(r0, r0 + push);
            q.ToAngleAxis(out float ang, out Vector3 axis);
            if (ang > 180f) ang -= 360f;
            float capped = 8f * (float)Math.Tanh(ang / 8f);   // smooth cap, no corner
            A.up.rotation = Quaternion.AngleAxis(capped * 0.75f, axis) * A.up.rotation;   // shoulder takes 3/4 ...
            Vector3 E = A.low.position, rh = A.hand.position - E;
            var q2 = Quaternion.FromToRotation(rh, rh + push * 0.35f);                    // ... the elbow / forearm the rest
            q2.ToAngleAxis(out float a2, out Vector3 ax2); if (a2 > 180f) a2 -= 360f;
            A.low.rotation = Quaternion.AngleAxis(6f * (float)Math.Tanh(a2 / 6f), ax2) * A.low.rotation;
        }

        // ---------------- [half joints] armpit helper bones (half-rotation joints) ----------------
        // Linear skinning collapses skin blended 50/50 between a still torso and an arm raised far overhead (the classic
        // armpit collapse / folding fins). A model may carry helper nodes "<Side>ArmpitHalf": child of <Side>Shoulder at the
        // upper-arm pivot, identity rest, no clip keys. Every frame each is set to HALF of <Side>UpperArm's local rotation
        // (from bind), so the armpit gusset weighted to it moves halfway along a true arc. No helper nodes = nothing changes.
        readonly List<Transform> halfH = new List<Transform>(), halfD = new List<Transform>();
        readonly List<Quaternion> halfHBind = new List<Quaternion>(), halfDBind = new List<Quaternion>();

        void BuildHalfJoints()
        {
            halfH.Clear(); halfD.Clear(); halfHBind.Clear(); halfDBind.Clear();
            // armpit helper "<Side>ArmpitHalf" = half of the upper-arm turn; elbow helper "<Side>ElbowHalf" (child of
            // <Side>UpperArm at the elbow pivot, identity rest) = half of the forearm bend, so the elbow keeps its volume.
            foreach (var sd in new[] { "Left", "Right" })
                foreach (var pr in new[] { ("ArmpitHalf", "UpperArm"), ("ElbowHalf", "LowerArm") })
                {
                    var h = model.Find(sd + pr.Item1); var d = model.Find(sd + pr.Item2);
                    if (!h || !d) continue;
                    halfH.Add(h); halfD.Add(d); halfHBind.Add(h.localRotation); halfDBind.Add(d.localRotation);
                }
            if (halfH.Count > 0) Debug.Log($"[PolyApp] [half joints] {Key}: {halfH.Count} half-joint helper(s)");
        }

        void HalfJoints()
        {
            for (int i = 0; i < halfH.Count; i++)
            {
                if (!halfH[i] || !halfD[i]) continue;
                var rel = Quaternion.Inverse(halfDBind[i]) * halfD[i].localRotation;
                halfH[i].localRotation = halfHBind[i] * Quaternion.Slerp(Quaternion.identity, rel, 0.5f);
            }
        }

        // ---------------- [shoulder fix] per-character shoulder skinning + clavicle share ----------------
        // Some converted rigs (Corona: Shoulder_Support folded 75 % into the upper arm) weight the deltoid / shoulder cap fully
        // to the upper arm, so the cap swings down with the arm and the shoulder line looks broken. profile "shoulderFix":
        //   "share": part of the upper-arm weight near the joint moved to the clavicle (LeftShoulder / RightShoulder),
        //   "chest": part of that moved on to UpperChest, "radius": how far down the arm (model m) the fix fades out,
        //   "clavicle": share of the arm raise above 45 deg given to the clavicle at runtime (max 25 deg).
        // Done on the loaded mesh (the GLB file is unchanged). No profile entry = nothing changes (Noa, girlbot).
        Transform[] clav = new Transform[2];
        readonly Quaternion[] clavBind = new Quaternion[2];
        readonly bool[] clavDriven = new bool[2];
        float clavShare;

        void ShoulderFix(Dictionary<string, object> cfg)
        {
            if (cfg == null) return;
            string[] sn = { "Left", "Right" };
            for (int sd = 0; sd < 2; sd++)
            {
                clav[sd] = model.Find(sn[sd] + "Shoulder");
                if (clav[sd]) clavBind[sd] = clav[sd].localRotation;
                clavDriven[sd] = clav[sd] && motionBones != null && Array.IndexOf(motionBones, clav[sd]) >= 0;
            }
            clavShare = Mathf.Clamp01(cfg.F("clavicle", 0f));
            float share = Mathf.Clamp01(cfg.F("share", 0.5f)), chestFrac = Mathf.Clamp01(cfg.F("chest", 0.2f)), radius = Mathf.Max(0.01f, cfg.F("radius", 0.12f));
            var uc = model.Find("UpperChest") ?? model.Find("Chest");
            int moved = 0;
            foreach (var smr in model.skinned)
            {
                if (!smr || !smr.sharedMesh) continue;
                var bones = smr.bones; var mesh = smr.sharedMesh;
                int Idx(Transform t) { if (!t) return -1; for (int i = 0; i < bones.Length; i++) if (bones[i] == t) return i; return -1; }
                int ic = Idx(uc);
                var bw = mesh.boneWeights; var vs = mesh.vertices;
                bool any = false;
                for (int sd = 0; sd < 2; sd++)
                {
                    var A = arms[sd]; if (A == null || !clav[sd]) continue;
                    int iu = Idx(A.up), ik = Idx(clav[sd]);
                    if (iu < 0 || ik < 0) continue;
                    // mesh space = model-root space (the skin renderer sits on the root, identity)
                    Vector3 S = smr.transform.InverseTransformPoint(A.up.position), E = smr.transform.InverseTransformPoint(A.low.position);
                    Vector3 u = (E - S).normalized; float armLen = (E - S).magnitude;
                    for (int i = 0; i < vs.Length; i++)
                    {
                        var w = bw[i];
                        float wu = (w.boneIndex0 == iu ? w.weight0 : 0) + (w.boneIndex1 == iu ? w.weight1 : 0) + (w.boneIndex2 == iu ? w.weight2 : 0) + (w.boneIndex3 == iu ? w.weight3 : 0);
                        if (wu < 1e-4f) continue;
                        Vector3 r = vs[i] - S;
                        float along = Vector3.Dot(r, u);
                        if (along > radius || (r - u * along).magnitude > armLen * 0.6f) continue;
                        float f = along <= 0f ? 1f : 1f - Mathf.SmoothStep(0f, 1f, along / radius);
                        float mv = wu * share * f;
                        if (mv < 1e-4f) continue;
                        var d = new Dictionary<int, float>();
                        void Add(int b, float x) { if (x <= 0f) return; d[b] = (d.TryGetValue(b, out var o) ? o : 0f) + x; }
                        Add(w.boneIndex0, w.weight0); Add(w.boneIndex1, w.weight1); Add(w.boneIndex2, w.weight2); Add(w.boneIndex3, w.weight3);
                        d[iu] -= mv;
                        if (ic >= 0) { Add(ik, mv * (1f - chestFrac)); Add(ic, mv * chestFrac); } else Add(ik, mv);
                        var top = new List<KeyValuePair<int, float>>(d); top.Sort((a, b) => b.Value.CompareTo(a.Value));
                        float s = 0; for (int q = 0; q < top.Count && q < 4; q++) s += Mathf.Max(0f, top[q].Value);
                        if (s < 1e-6f) continue;
                        var nw = new BoneWeight();
                        for (int q = 0; q < 4; q++)
                        {
                            int bi = q < top.Count ? top[q].Key : 0; float x = q < top.Count ? Mathf.Max(0f, top[q].Value) / s : 0f;
                            switch (q) { case 0: nw.boneIndex0 = bi; nw.weight0 = x; break; case 1: nw.boneIndex1 = bi; nw.weight1 = x; break; case 2: nw.boneIndex2 = bi; nw.weight2 = x; break; default: nw.boneIndex3 = bi; nw.weight3 = x; break; }
                        }
                        bw[i] = nw; moved++; any = true;
                    }
                }
                if (any) mesh.boneWeights = bw;
            }
            // wide, smooth gradients across the shoulder (no hard upper-arm / chest boundary that creases on a tight sweater)
            float smoothR = cfg.F("smooth", 0f);
            if (smoothR > 0f)
                for (int sd = 0; sd < 2; sd++)
                    if (arms[sd] != null) foreach (var smr in model.skinned) SmoothShoulder(smr, sd, uc, smoothR, cfg.F("region", 0.16f), (int)cfg.F("passes", 3f));
            Debug.Log($"[PolyApp] [shoulder fix] {Key}: {moved} vertices re-weighted (share {share}, chest {chestFrac}, radius {radius}), clavicle share {clavShare}");
        }

        /// <summary>[shoulder fix] spatial Gaussian smoothing of the shoulder weights (UpperArm / Shoulder / UpperChest / Chest
        /// shares only; every other influence keeps its weight). Region = within `region` (model m) of the shoulder joint,
        /// fading out over its outer 40 %; kernel radius `rho` (model m; handles UV seams and the dense mesh: it works on
        /// positions, not triangles). Max 4 influences, normalised.</summary>
        void SmoothShoulder(SkinnedMeshRenderer smr, int sd, Transform uc, float rho, float region, int passes)
        {
            if (!smr || !smr.sharedMesh) return;
            var A = arms[sd]; var cl = clav[sd];
            var bones = smr.bones; var mesh = smr.sharedMesh;
            int iu = Array.IndexOf(bones, A.up), ik = cl ? Array.IndexOf(bones, cl) : -1, ic = uc ? Array.IndexOf(bones, uc) : -1;
            var chT = model.Find("Chest"); int ich = chT ? Array.IndexOf(bones, chT) : -1;
            if (iu < 0) return;
            int[] set = { iu, ik, ic, ich };
            float k = modelScale; rho *= k; region *= k;
            var m = new Mesh(); smr.BakeMesh(m, false); var vs = m.vertices; Destroy(m);
            var bw = mesh.boneWeights;
            Vector3 J = smr.transform.InverseTransformPoint(A.up.position);
            float sk = 1f / Mathf.Max(1e-6f, smr.transform.lossyScale.x);   // baked verts are in renderer space
            float R = region * sk, rh = rho * sk;
            var idx = new List<int>(); var S = new List<float>(); var F = new List<float[]>();
            for (int i = 0; i < vs.Length; i++)
            {
                if ((vs[i] - J).sqrMagnitude > R * R) continue;
                var w = bw[i]; var f = new float[4]; float s = 0;
                for (int q = 0; q < 4; q++) { int b = set[q]; if (b < 0) continue; float x = (w.boneIndex0 == b ? w.weight0 : 0) + (w.boneIndex1 == b ? w.weight1 : 0) + (w.boneIndex2 == b ? w.weight2 : 0) + (w.boneIndex3 == b ? w.weight3 : 0); f[q] = x; s += x; }
                if (s < 0.05f) continue;
                for (int q = 0; q < 4; q++) f[q] /= s;
                idx.Add(i); S.Add(s); F.Add(f);
            }
            int n = idx.Count; if (n == 0) return;
            // spatial hash
            var grid = new Dictionary<long, List<int>>();
            long Key3(int x, int y, int z) => ((long)(x & 0x1FFFFF) << 42) | ((long)(y & 0x1FFFFF) << 21) | (long)(z & 0x1FFFFF);
            for (int j = 0; j < n; j++) { var p = vs[idx[j]]; long key = Key3(Mathf.FloorToInt(p.x / rh), Mathf.FloorToInt(p.y / rh), Mathf.FloorToInt(p.z / rh)); if (!grid.TryGetValue(key, out var l)) grid[key] = l = new List<int>(); l.Add(j); }
            float inv2 = 1f / (0.5f * rh * rh);
            var fall = new float[n];
            for (int j = 0; j < n; j++) { float d = (vs[idx[j]] - J).magnitude / R; fall[j] = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.6f, 1f, d)); }
            for (int pass = 0; pass < passes; pass++)
            {
                var NF = new float[n][];
                for (int j = 0; j < n; j++)
                {
                    var p = vs[idx[j]]; int cx = Mathf.FloorToInt(p.x / rh), cy = Mathf.FloorToInt(p.y / rh), cz = Mathf.FloorToInt(p.z / rh);
                    var acc = new float[4]; float ws = 0;
                    for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++) for (int dz = -1; dz <= 1; dz++)
                    {
                        if (!grid.TryGetValue(Key3(cx + dx, cy + dy, cz + dz), out var l)) continue;
                        foreach (int o in l)
                        {
                            float d2 = (vs[idx[o]] - p).sqrMagnitude; if (d2 > rh * rh) continue;
                            float g = Mathf.Exp(-d2 * inv2); var fo = F[o];
                            acc[0] += fo[0] * g; acc[1] += fo[1] * g; acc[2] += fo[2] * g; acc[3] += fo[3] * g; ws += g;
                        }
                    }
                    var nf = new float[4]; var f0 = F[j];
                    for (int q = 0; q < 4; q++) nf[q] = Mathf.Lerp(f0[q], ws > 0 ? acc[q] / ws : f0[q], fall[j]);
                    NF[j] = nf;
                }
                for (int j = 0; j < n; j++) F[j] = NF[j];
            }
            for (int j = 0; j < n; j++)
            {
                int i = idx[j]; var w = bw[i];
                var d = new Dictionary<int, float>();
                void Add(int b, float x) { if (x <= 0f) return; d[b] = (d.TryGetValue(b, out var o) ? o : 0f) + x; }
                bool InSet(int b) => b == set[0] || b == set[1] || b == set[2] || b == set[3];
                if (!InSet(w.boneIndex0)) Add(w.boneIndex0, w.weight0); if (!InSet(w.boneIndex1)) Add(w.boneIndex1, w.weight1);
                if (!InSet(w.boneIndex2)) Add(w.boneIndex2, w.weight2); if (!InSet(w.boneIndex3)) Add(w.boneIndex3, w.weight3);
                for (int q = 0; q < 4; q++) if (set[q] >= 0) Add(set[q], S[j] * F[j][q]);
                var top = new List<KeyValuePair<int, float>>(d); top.Sort((a, b) => b.Value.CompareTo(a.Value));
                float s = 0; for (int q = 0; q < top.Count && q < 4; q++) s += top[q].Value; if (s < 1e-6f) continue;
                var nw = new BoneWeight();
                for (int q = 0; q < 4; q++)
                {
                    int bi = q < top.Count ? top[q].Key : 0; float x = q < top.Count ? top[q].Value / s : 0f;
                    switch (q) { case 0: nw.boneIndex0 = bi; nw.weight0 = x; break; case 1: nw.boneIndex1 = bi; nw.weight1 = x; break; case 2: nw.boneIndex2 = bi; nw.weight2 = x; break; default: nw.boneIndex3 = bi; nw.weight3 = x; break; }
                }
                bw[i] = nw;
            }
            mesh.boneWeights = bw;
            Debug.Log($"[PolyApp] [shoulder fix] {Key} side {sd} {smr.name}: {n} vertices smoothed (rho {rho / k:F3}, region {region / k:F3}, {passes} passes)");
        }

        /// <summary>[shoulder fix] the clavicle takes a share of the arm raise (above 45 deg from hanging), the arm keeps its direction.</summary>
        void ClavicleShare()
        {
            if (clavShare <= 0f) return;
            Vector3 U = transform.up;
            for (int sd = 0; sd < 2; sd++)
            {
                var A = arms[sd]; var c = clav[sd];
                if (A == null || !c) continue;
                // clips that do not key the clavicle: start from its bind rotation every frame (never accumulate)
                if (!clavDriven[sd]) c.localRotation = clavBind[sd];
                Vector3 d = (A.low.position - A.up.position).normalized;
                float elev = Vector3.Angle(-U, d);
                float extra = Mathf.Min(15f, Mathf.Max(0f, elev - 80f) * clavShare);   // only well-raised arms (wave, cheer); never hanging / talking
                if (extra < 0.05f) continue;
                Vector3 ax = Vector3.Cross(-U, d);
                if (ax.sqrMagnitude < 1e-8f) continue;
                Quaternion keep = A.up.rotation;
                c.rotation = Quaternion.AngleAxis(extra, ax.normalized) * c.rotation;
                A.up.rotation = keep;
            }
        }

        /// <summary>[arm rest] diagnostic (profile "armBody": {"measure": true}): logs the body sizes for "armBody", model metres.</summary>
        void MeasureBody()
        {
            if (!hips) return;
            try
            {
                Vector3 H = modelRoot.InverseTransformPoint(hips.position);
                float hipX = 0, bellyZ = 0, backZ = 0, ribX = 0, waistX = 0; float tMin = 9, tMax = -9; float tzMin = 9, tzMax = -9;
                foreach (var smr in model.skinned)
                {
                    if (!smr || !smr.sharedMesh) continue;
                    var m = new Mesh(); smr.BakeMesh(m, false);
                    var v = m.vertices; var bw = smr.sharedMesh.boneWeights; var bones = smr.bones;
                    for (int i = 0; i < v.Length; i++)
                    {
                        if (i < bw.Length && bones != null && bw[i].boneIndex0 < bones.Length && bones[bw[i].boneIndex0])
                        {
                            string bn = bones[bw[i].boneIndex0].name;
                            if (bn.Contains("Arm") || bn.Contains("Elbow") || bn.Contains("Hand") || bn.Contains("Thumb") || bn.Contains("Index") || bn.Contains("Middle") || bn.Contains("Ring") || bn.Contains("Little")) continue;
                        }
                        Vector3 p = modelRoot.InverseTransformPoint(smr.transform.TransformPoint(v[i])) - H;
                        if (p.y > -0.04f && p.y < 0.04f) { hipX = Mathf.Max(hipX, Mathf.Abs(p.x)); }
                        if (p.y > 0.06f && p.y < 0.2f) { bellyZ = Mathf.Max(bellyZ, p.z); backZ = Mathf.Min(backZ, p.z); waistX = Mathf.Max(waistX, Mathf.Abs(p.x)); }
                        if (p.y > 0.26f && p.y < 0.34f) ribX = Mathf.Max(ribX, Mathf.Abs(p.x));
                        if (p.y > -0.2f && p.y < -0.14f && p.x > 0.01f) { tMin = Mathf.Min(tMin, p.x); tMax = Mathf.Max(tMax, p.x); tzMin = Mathf.Min(tzMin, p.z); tzMax = Mathf.Max(tzMax, p.z); }
                    }
                    Destroy(m);
                }
                Vector3 sh = arms[0] != null && arms[1] != null ? modelRoot.InverseTransformPoint(arms[1].up.position) - modelRoot.InverseTransformPoint(arms[0].up.position) : Vector3.zero;
                Debug.Log($"[PolyApp] [arm rest] {Key} body (model m): hipX {hipX:F3} waistX {waistX:F3} bellyZ {bellyZ:F3} backZ {backZ:F3} ribX {ribX:F3} thighX {tMin:F3}..{tMax:F3} thighZ {tzMin:F3}..{tzMax:F3} shoulders {sh.magnitude:F3} hipsY {H.y:F3}");
            }
            catch (Exception e) { Debug.LogWarning("[arm rest] measure: " + e.Message); }
        }

        /// <summary>[rig debug] profile "measureArm": true -> logs the arm's skin profile along shoulder->hand (2 cm slices:
        /// mean radius + vertex count) and where the joints sit, so a misplaced elbow / wrist shows as a mismatch.</summary>
        void MeasureArm()
        {
            try
            {
                var A = arms[0]; if (A == null) return;
                Vector3 S = A.up.position, E = A.low.position, W = A.hand.position;
                var tip = model.Find("LeftMiddleDistal"); Vector3 Tp = tip ? tip.position : W + (W - E) * 0.4f;
                Vector3 u = (Tp - S); float Ltot = u.magnitude; u /= Ltot;
                float k = modelScale * transform.lossyScale.x;
                int N = Mathf.CeilToInt(Ltot / (0.02f * k)) + 4;
                var sum = new float[N]; var cnt = new int[N]; var cen = new Vector3[N];
                var pts = new List<(int, Vector3)>();
                foreach (var smr in model.skinned)
                {
                    if (!smr || !smr.sharedMesh) continue;
                    var m = new Mesh(); smr.BakeMesh(m, false); var v = m.vertices; Destroy(m);
                    var bw = smr.sharedMesh.boneWeights; var bones = smr.bones;
                    for (int i = 0; i < v.Length; i++)
                    {
                        var b = bones[bw[i].boneIndex0]; if (!b) continue; string bn = b.name;
                        if (!bn.StartsWith("Left") || bn.Contains("Leg") || bn.Contains("Foot") || bn.Contains("Toe")) continue;
                        Vector3 p = smr.transform.TransformPoint(v[i]);
                        float al = Vector3.Dot(p - S, u); int s = Mathf.FloorToInt(al / (0.02f * k)) + 2; if (s < 0 || s >= N) continue;
                        cen[s] += p; cnt[s]++; pts.Add((s, p));
                    }
                }
                for (int s = 0; s < N; s++) if (cnt[s] > 0) cen[s] /= cnt[s];
                foreach (var (s, p) in pts) sum[s] += Vector3.ProjectOnPlane(p - cen[s], u).magnitude;
                var sb = new System.Text.StringBuilder();
                for (int s = 0; s < N; s++) if (cnt[s] > 0) sb.Append($"[{(s - 2) * 2}cm r{sum[s] / cnt[s] / k * 100f:F1} n{cnt[s]}] ");
                float e = Vector3.Dot(E - S, u) / k * 100f, w = Vector3.Dot(W - S, u) / k * 100f, tt = Ltot / k * 100f;
                Debug.Log($"[PolyApp] [measure arm] {Key}: elbow at {e:F1} cm, wrist {w:F1} cm, fingertip {tt:F1} cm (model cm from shoulder) :: {sb}");
            }
            catch (Exception ex) { Debug.LogWarning("[measure arm] " + ex.Message); }
        }

        /// <summary>Body frame: pelvis centre, outward unit vector for this arm's side, forward (horizontal).</summary>
        void ArmFrame(int side, out Vector3 sv, out Vector3 F)
        {
            Vector3 U = transform.up;
            var L = arms[0] != null ? arms[0].upLeg : null; var R = arms[1] != null ? arms[1].upLeg : null;
            Vector3 lat = L && R ? Vector3.ProjectOnPlane(R.position - L.position, U) : transform.right;
            lat = lat.sqrMagnitude > 1e-8f ? lat.normalized : transform.right;
            F = Vector3.Cross(lat, U);
            if (Vector3.Dot(F, transform.forward) < 0) F = -F;
            // the arm's own side (robust against mirrored rigs)
            var A = arms[side];
            float sg = A != null && hips ? Mathf.Sign(Vector3.Dot(A.up.position - hips.position, lat) + 1e-6f) : (side == 0 ? -1f : 1f);
            // [perform] measured against the OTHER shoulder, not the hips: a performer leaning and bending to one side (lunge + S-curve)
            // put her left shoulder over the middle of her hips, the sign flipped and the resting hand jumped 38-43 cm across her
            // body for single frames (Test 2 at 21.8-22.5 s, /pops)
            var Ao = arms[1 - side];
            if (Perform && A != null && Ao != null && A.up && Ao.up) { float d2 = Vector3.Dot(A.up.position - Ao.up.position, lat); if (Mathf.Abs(d2) > 1e-4f) sg = Mathf.Sign(d2); }
            sv = lat * sg;
        }

        bool ArmGoalFor(int side, int mode, float t, float speak, Vector3 lag, out ArmGoal g)
        {
            g = default;
            var A = arms[side];
            if (mode == ArmPose.Free || A == null || !hips) return false;
            if (Perform && mode == ArmPose.Walk) return PerfWalkGoal(side, t, lag, out g);   // [perform] walk arms hang from HER shoulder and swing (Character/Performer.cs)
            // armBody "hipPose": false = no hand-on-hip gesture (narrow shoulders + wide hips: the elbow would flare out sideways)
            if (mode == ArmPose.Hip && !hipPose) mode = ArmPose.Side;
            float k = modelScale, k0 = (seed % 997) * 0.017f + side * 2.3f;
            Vector3 U = transform.up, H = hips.position;
            ArmFrame(side, out var sv, out var F);
            float ex = 0.215f; bool push = true;
            // per-character body ([arm rest] armBody): wider hips / thighs push the hands out, a fuller belly pushes them forward
            float bx = bodyDX * k, bz = bodyDZ * k;   // the wrist ellipse lives at hip height: the hips count, not the thighs below
            float life = 0.35f + 0.65f * Mathf.Clamp01(speak);
            Vector3 gest = (U * 0.022f * Wave(t * 1.9f, k0) + sv * 0.016f * Wave(t * 1.4f, k0 + 3f) + F * 0.014f * Wave(t * 1.6f, k0 + 7f)) * k * life;
            switch (mode)
            {
                case ArmPose.Side:      // hanging beside the thigh, elbow soft, palm toward the leg
                    // user: elbows ~30 % closer to the waist / ribs, hands hanging straight down (not a mannequin A-shape)
                    g.T = H + (sv * 0.218f + U * 0.0f + F * 0.03f) * k + F * (0.006f * k * Wave(t * 0.6f, k0 + 1f));
                    g.pole = -F * 0.9f + sv * 0.12f; g.palm = -sv * 0.96f - F * 0.28f; g.straight = 1f; break;
                case ArmPose.Walk:      // close to the body, counter-swing to the legs: phase + amplitude from the posed thighs
                    {
                        float sw = 0f;
                        var la = arms[0]; var ra = arms[1];
                        if (la != null && ra != null && la.upLeg && la.lowLeg && ra.upLeg && ra.lowLeg)
                        {
                            float len = Mathf.Max(0.05f, Vector3.Distance(la.upLeg.position, la.lowLeg.position));
                            float d = (Vector3.Dot(ra.lowLeg.position - ra.upLeg.position, F) - Vector3.Dot(la.lowLeg.position - la.upLeg.position, F)) / len;
                            sw = Mathf.Clamp(d * 0.95f, -1f, 1f) * (side == 0 ? 1f : -1f);   // left hand forward with the right leg
                        }
                        float fw = Mathf.Max(0f, sw), bk = Mathf.Max(0f, -sw);
                        // forward swing: the elbow flexes (hand rises); back swing: the arm stays straighter and clears the buttocks
                        g.T = H + (sv * (0.235f + 0.012f * bk) + U * (0.02f + 0.045f * fw) + F * (0.035f + 0.13f * sw)) * k;
                        g.pole = -F * 0.85f + sv * 0.35f; g.palm = -sv * 0.9f - F * 0.43f; break;
                    }
                case ArmPose.Front:     // talking hand in front of the belly, palm in / up
                    g.T = H + (sv * 0.12f + U * 0.14f + F * 0.21f) * k + gest;
                    g.pole = -F * 0.75f + sv * 0.5f - U * 0.2f; g.palm = -sv * 0.65f + U * 0.6f + F * 0.1f; break;
                case ArmPose.Together:  // hands loosely together in front of the belly
                    g.T = H + (sv * 0.07f + U * 0.07f + F * 0.19f) * k + gest * 0.5f;
                    g.pole = -F * 0.7f + sv * 0.6f - U * 0.2f; g.palm = -sv * 0.85f + U * 0.35f; break;
                case ArmPose.Hip:       // hand on the hip, elbow out and back, fingers forward / down
                    g.T = H + (sv * 0.195f + U * 0.11f - F * 0.01f) * k;
                    g.pole = sv * 0.7f - F * 0.7f; g.palm = -sv * 0.9f - U * 0.25f;
                    g.fing = F * 0.45f - U * 0.85f; g.fingW = 0.7f; g.contact = 1f; ex = 0.17f; break;
                case ArmPose.SitFront:  // talking hand above the lap
                    g.T = H + (sv * 0.13f + U * 0.24f + F * 0.25f) * k + gest;
                    g.pole = -F * 0.7f + sv * 0.55f - U * 0.25f; g.palm = -sv * 0.6f + U * 0.65f; break;
                case ArmPose.Lap:       // hand resting on top of the thigh, palm down, fingers along the thigh
                    {
                        if (!A.upLeg || !A.lowLeg) return false;
                        Vector3 a = A.upLeg.position, b = A.lowLeg.position;
                        Vector3 td = (b - a).normalized;
                        g.T = Vector3.Lerp(a, b, 0.45f) + U * 0.105f * k + sv * 0.01f * k + F * (0.004f * k * Wave(t * 0.5f, k0 + 2f));
                        g.pole = -F * 0.57f + sv * 0.82f; g.palm = -U * 0.7f - sv * 0.7f;   // elbow out ~55 deg: the palm turns down without a forearm candy-wrap
                        g.fing = Vector3.ProjectOnPlane(td, U).normalized - U * 0.35f - sv * 0.12f; g.fingW = 0.85f; g.contact = 1f;
                        push = false; break;
                    }
                default: return false;
            }
            // [relax] profile "relax": hanging hand from THIS character's own shoulder: straight down, a little forward / out,
            // distance chosen so the elbow is softly bent (relax.elbow deg, never locked), slight left/right asymmetry.
            if (relaxOn && (mode == ArmPose.Side || mode == ArmPose.Walk))
            {
                float a = Vector3.Distance(A.up.position, A.low.position), b = Vector3.Distance(A.low.position, A.hand.position);
                float asym = 1f + relaxAsym * (side == 0 ? 1f : -1f);
                float bend = relaxElbow * asym * Mathf.Deg2Rad;
                float dd = Mathf.Sqrt(a * a + b * b + 2f * a * b * Mathf.Cos(bend));
                Vector3 dirH = (-U + F * (relaxFwd * asym) + sv * relaxOut).normalized;
                Vector3 Tn = A.up.position + dirH * dd;
                if (mode == ArmPose.Walk) Tn += (g.T - (H + (sv * 0.235f + U * 0.02f + F * 0.035f) * k)) * (myArmLen / armRefLen);   // keep the swing
                Tn += F * (0.006f * k * Wave(t * 0.6f, k0 + 1f));
                g.T = Tn; g.straight = 0.35f;
                g.pole = -F * 0.85f + sv * 0.3f - U * 0.2f;            // elbow back / slightly out
                g.palm = -sv * 0.9f - F * 0.15f;                       // palm to the thigh
            }
            // [sit pose] profile "sit": her own lap hands — elbows close to her sides (not winged out), hand along the thigh
            // ("lapAlong" 0 hip .. 1 knee, "lapIn" m toward the inside of the thigh, "lapUp" m above the thigh bone line,
            // "lapPole" [out, up, fwd] elbow direction, "lapPalm" [out, up, fwd] palm direction)
            if (sitOn && sitLap && mode == ArmPose.Lap && A.upLeg && A.lowLeg)
            {
                Vector3 la = A.upLeg.position, lb = A.lowLeg.position;
                g.T = Vector3.Lerp(la, lb, sitLapAlong) + U * (sitLapUp * k) - sv * (sitLapIn * k) + F * (0.004f * k * Wave(t * 0.5f, k0 + 2f));
                g.pole = sv * sitLapPole.x + U * sitLapPole.y + F * sitLapPole.z;
                g.palm = sv * sitLapPalm.x + U * sitLapPalm.y + F * sitLapPalm.z;
            }
            // sitting: hand on the thigh nearer the hip, elbow clearly bent (never locked), torso leaning a little forward
            if (relaxOn && mode == ArmPose.Lap && A.upLeg && A.lowLeg)
            {
                float a = Vector3.Distance(A.up.position, A.low.position), b = Vector3.Distance(A.low.position, A.hand.position);
                float maxD = Mathf.Sqrt(a * a + b * b + 2f * a * b * Mathf.Cos(relaxSitBend * Mathf.Deg2Rad));
                Vector3 la = A.upLeg.position, lb = A.lowLeg.position;
                // mid-thigh (not the knee), on top of the thigh; then pulled in toward the shoulder until the elbow bends
                g.T = Vector3.Lerp(la, lb, 0.32f) + U * ((0.105f + bodyTop) * k) + sv * 0.01f * k;
                Vector3 S0 = A.up.position, d0 = g.T - S0;
                if (d0.magnitude > maxD) { Vector3 dirT = d0.normalized; g.T = S0 + dirT * maxD; }
                g.pole = -F * 0.25f + sv * 0.9f - U * 0.35f;
            }
            // [arm ref] profile "armRef": the target was laid out for Noa's body; re-express it from Noa's shoulder joint
            // (direction kept, distance scaled by the arm-length ratio) so this character's arm makes the SAME angles as Noa's
            // (abduction, swing, elbow bend) instead of reaching for Noa's absolute hand positions with shorter / lower arms.
            if (armRefOn && mode != ArmPose.Lap && mode != ArmPose.Hip && !(relaxOn && (mode == ArmPose.Side || mode == ArmPose.Walk)))
            {
                Vector3 Sn = H + (sv * armRefS.x + U * armRefS.y + F * armRefS.z) * k;
                g.T = A.up.position + (g.T - Sn) * (myArmLen / armRefLen);
            }
            // wider / fuller body than Noa: shift the hand out (beside the hip / thigh) and forward (in front of the belly)
            if (!armRefOn && (mode == ArmPose.Side || mode == ArmPose.Walk)) g.T += (sv * hangOut + F * hangFwd) * k;
            if (armRefOn && mode == ArmPose.Hip) g.T += sv * (bodyDX * k) + F * (bz * 0.3f);   // the hand rests ON her (wider) hip
            if (!armRefOn && (bx > 0f || bz > 0f || bodyTop > 0f))
            {
                switch (mode)
                {
                    // hanging / walking: just clear the wider hips (the thighs are below the hand), mostly by moving FORWARD,
                    // so the upper arm stays close to the torso instead of abducting
                    case ArmPose.Side: case ArmPose.Walk: g.T += sv * (bodyDX * k) + F * (bz * 0.6f); break;
                    // hand ON the hip: the hip surface is only bodyDX wider (never push the elbow out further)
                    case ArmPose.Hip: g.T += sv * (bodyDX * k) + F * (bz * 0.3f); break;
                    // talking hands in front of the belly: forward only (elbows stay near the waist)
                    case ArmPose.Front: case ArmPose.Together: case ArmPose.SitFront: g.T += F * bz + sv * (bodyDX * 0.3f * k); break;
                    case ArmPose.Lap: if (!relaxOn) g.T += U * (bodyTop * k) + sv * (bodyDT * 0.3f * k); break;
                }
            }
            // light secondary motion: the hand trails the body a little (less when it rests on the lap / hip, never down into it)
            if (g.contact > 0f) { lag *= 0.3f; float dn = Vector3.Dot(lag, U); if (dn < 0f) lag -= U * dn; }
            g.T += lag;
            // keep the wrist outside the hips / belly (ellipse around the pelvis, hand thickness included)
            if (push)
            {
                Vector3 r = g.T - H;
                float y = Vector3.Dot(r, U) / k;
                if (y > -0.2f && y < 0.32f)
                {
                    float xl = Vector3.Dot(r, sv), zf = Vector3.Dot(r, F), ax = ex * k + bx, az = 0.165f * k + bz;
                    float e = (xl / ax) * (xl / ax) + (zf / az) * (zf / az);
                    if (e < 1f && e > 1e-6f) { float sc = 1f / Mathf.Sqrt(e) - 1f; g.T += (sv * xl + F * zf) * sc; }
                }
            }
            // the elbow pole lives in the chest frame (sit clips and the look-at turn the upper body away from the pelvis)
            var Lu = arms[0] != null ? arms[0].up : null; var Ru = arms[1] != null ? arms[1].up : null;
            if (Lu && Ru)
            {
                Vector3 latC = Vector3.ProjectOnPlane(Ru.position - Lu.position, U);
                Vector3 latP = Vector3.Cross(U, F);
                if (latC.sqrMagnitude > 1e-8f) g.pole = Quaternion.FromToRotation(latP, latC.normalized) * g.pole;
            }
            g.pole.Normalize(); g.palm.Normalize(); if (g.fingW > 0) g.fing.Normalize();
            return true;
        }

        // ---------------- [desk hands] seated at a desk (sit "hands_on": [x, y, z]) ----------------
        // A small forward lean toward the screen, shoulders relaxed down, both wrists resting on the desk at deskAt +-9.5 cm
        // (forearms on the desktop, elbows down, palms down, fingers toward the keys) with a small typing motion in bursts and
        // the right hand on the trackpad now and then. Pure in t (scrubbing / export give the same pose); weight = s.deskW.
        readonly Transform[] deskClav = new Transform[2]; Transform deskSpine, deskChest; bool deskFound;
        void DeskHands(CharState s, float t)
        {
            float w = Mathf.Clamp01(s.deskW);
            Vector3 R = transform.right, F = transform.forward, U = Vector3.up;
            if (!deskFound)
            {
                deskFound = true; deskSpine = model.Find("Spine"); deskChest = model.Find("Chest");
                deskClav[0] = model.Find("LeftShoulder"); deskClav[1] = model.Find("RightShoulder");
            }
            if (Mathf.Abs(s.deskLean) > 0.01f)
            {
                float L = s.deskLean * w;
                if (deskSpine) deskSpine.rotation = Quaternion.AngleAxis(L * 0.55f, R) * deskSpine.rotation;
                if (deskChest) deskChest.rotation = Quaternion.AngleAxis(L * 0.45f, R) * deskChest.rotation;
            }
            for (int sd = 0; sd < 2; sd++)
            {
                var c = deskClav[sd]; if (!c) continue;
                float sg = sd == 0 ? 1f : -1f;
                c.rotation = Quaternion.AngleAxis(-sg * 5f * w, F) * c.rotation;   // shoulders down (same roll as [relax])
            }
            float k0 = (seed % 997) * 0.013f;
            float burst = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(0.5f + 1.4f * Wave(t * 0.35f, k0 + 3f)));   // typing in bursts
            float ph = Mathf.Repeat(t + k0 * 7f, 9f);   // right hand to the trackpad for ~2.6 s every 9 s
            float pad = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(ph / 0.7f)) * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((2.6f - ph) / 0.7f));
            if (s.deskOne)
            {
                // watching: the right hand rests on the desk beside the trackpad, a slow small drift / scroll; the left stays on the lap
                var A = arms[1];
                if (A != null)
                {
                    Vector3 T = s.deskAt + R * (0.006f * Wave(t * 0.5f, k0 + 1f)) + F * (0.006f * Wave(t * 0.4f, k0 + 4f));
                    T += F * (0.008f * pad * Mathf.Sin(t * 1.3f));   // an occasional little scroll
                    Vector3 pole = (-U + R * 0.6f - F * 0.2f).normalized;
                    Vector3 fing = (F * 0.9f - R * 0.2f - U * 0.25f).normalized;
                    ArmSolve(A, T, pole, -U, fing, 0.8f, 0.6f, w, Vector3.zero);
                    armContact[1] = Mathf.Max(armContact[1], w);
                }
                return;
            }
            for (int sd = 0; sd < 2; sd++)
            {
                var A = arms[sd]; if (A == null) continue;
                float o = sd == 0 ? -1f : 1f;   // outward (left hand = -right)
                float kk = k0 + sd * 2.3f;
                Vector3 T = s.deskAt + R * (o * 0.095f);
                T += R * (0.010f * Wave(t * 0.9f, kk + 1f)) + F * (0.010f * Wave(t * 0.7f, kk + 4f));
                float tap = Mathf.Max(0f, Mathf.Sin(t * 7.3f + kk * 5f)) * Mathf.Max(0f, Mathf.Sin(t * 2.1f + kk));
                T += U * (0.006f * burst * tap);
                if (sd == 1 && pad > 0f)
                {
                    Vector3 P = s.deskAt + R * (0.035f + 0.012f * Mathf.Sin(t * 1.7f)) + F * (0.010f * Mathf.Sin(t * 1.1f + 1f));
                    T = Vector3.Lerp(T, P, pad);
                }
                Vector3 pole = (-U + R * (o * 0.5f) - F * 0.2f).normalized;   // elbows down, a little out and back
                Vector3 fing = (F * 0.9f - R * (o * 0.25f) - U * 0.25f).normalized;   // fingers toward the keys, a bit inward
                ArmSolve(A, T, pole, -U, fing, 0.8f, 0.6f, w, Vector3.zero);
                armContact[sd] = Mathf.Max(armContact[sd], w);
            }
        }

        // [reach] the wrist goes to s.reachAt (world); palm / fingers / elbow pole are given in the character frame. Eased in / out by s.reachW.
        public int ReachCalls; public string ReachDbg = "";
        void ReachHand(CharState s)
        {
            ReachCalls++;
            var A = arms[Mathf.Clamp(s.reachSide, 0, 1)];
            Vector3 R = transform.right, F = transform.forward, U = Vector3.up;
            Vector3 L(Vector3 v) => R * v.x + U * v.y + F * v.z;
            if (s.reachLocal) { s.reachAt = transform.position + L(s.reachAt); s.reachLocal = false; }   // [reach local] opt-in: "at" was in the character frame (moves with walks)
            Vector3 fing = L(s.reachFing);
            float w = Mathf.Clamp01(s.reachW);
            if (Mathf.Abs(s.reachLean) > 0.01f)   // lean toward the target (the shoulder goes with it), before the arm solve
            {
                if (!deskFound) { deskFound = true; deskSpine = model.Find("Spine"); deskChest = model.Find("Chest"); deskClav[0] = model.Find("LeftShoulder"); deskClav[1] = model.Find("RightShoulder"); }
                float Ln = s.reachLean * w;
                if (deskSpine) deskSpine.rotation = Quaternion.AngleAxis(Ln * 0.55f, R) * deskSpine.rotation;
                if (deskChest) deskChest.rotation = Quaternion.AngleAxis(Ln * 0.45f, R) * deskChest.rotation;
            }
            if (!s.reachGrip)
            {
                if (A == null) { SimpleReach(s, L(s.reachPole), w); return; }   // block characters (no finger bones -> no full arm rig): plain 2-bone IK
                ArmSolve(A, s.reachAt, L(s.reachPole).normalized, L(s.reachPalm).normalized, fing.sqrMagnitude > 1e-8f ? fing.normalized : Vector3.zero, 0.9f, 0.6f, w, Vector3.zero, UpperTwistMax, s.reachRoll);
                armContact[Mathf.Clamp(s.reachSide, 0, 1)] = Mathf.Max(armContact[Mathf.Clamp(s.reachSide, 0, 1)], w);
                return;
            }
            // [reach grip] the PALM lands on the target (every body: the wrist -> palm distance and the hand's own turn are measured,
            // not guessed), set back by the gap along the palm normal so the hand rests ON the surface. Solved at full weight twice
            // (the IK moves the wrist, the palm follows), then once at the real weight with the corrected aim.
            int sd = Mathf.Clamp(s.reachSide, 0, 1); bool lf = sd == 0; string sn = lf ? "Left" : "Right";
            Transform tu = model.Find(sn + "UpperArm"), tl = model.Find(sn + "LowerArm"), th = model.Find(sn + "Hand");
            if (!tu || !tl || !th) { if (A == null) SimpleReach(s, L(s.reachPole), w); return; }
            Quaternion q0u = tu.localRotation, q0l = tl.localRotation, q0h = th.localRotation;
            Vector3 palmW = s.reachPalmW.sqrMagnitude > 1e-6f ? s.reachPalmW.normalized : L(s.reachPalm).normalized;
            Vector3 goal = s.reachAt - palmW * s.reachGap, aim = goal, pole = L(s.reachPole).normalized;
            Vector3 fingN = fing.sqrMagnitude > 1e-8f ? fing.normalized : Vector3.zero;
            void Solve(float ww)
            {
                tu.localRotation = q0u; tl.localRotation = q0l; th.localRotation = q0h;
                if (A != null) ArmSolve(A, s.reachAt, pole, palmW, fingN, 0.9f, 0.6f, ww, Vector3.zero);
                else { SimpleReach(s, pole, ww); TurnPalm(lf, tl, th, palmW, ww); }
            }
            for (int it = 0; it < 3; it++)
            {
                s.reachAt = aim; Solve(1f);
                var pp = GripPalm(lf, tl, th); aim += goal - pp;
            }
            s.reachAt = aim; Solve(w); s.reachAt = goal + palmW * s.reachGap;
            armContact[sd] = Mathf.Max(armContact[sd], w);
        }

        // [reach grip] palm middle of this body's hand: Roblox = measured on the hand mesh; full rig = hand -> middle-finger base;
        // block = 6 cm past the wrist along the forearm
        Vector3 GripPalm(bool left, Transform low, Transform hand)
        {
            if (RbxPalm(left, out var p, out _)) return p;
            var A = arms[left ? 0 : 1]; if (A != null) return Vector3.Lerp(A.hand.position, A.mid.position, 0.5f);
            var d = hand.position - low.position; return d.sqrMagnitude > 1e-8f ? hand.position + d.normalized * 0.06f : hand.position;
        }

        // [reach grip] rigs without finger bones (Roblox, block): turn the forearm + hand about the forearm axis so the palm faces
        // `palm` (split half / half, at most 100 deg). Needs the Roblox palm normal; block hands keep their turn.
        void TurnPalm(bool left, Transform low, Transform hand, Vector3 palm, float w)
        {
            if (!RbxPalm(left, out _, out var pn) || palm.sqrMagnitude < 1e-6f) return;
            Vector3 ax = (hand.position - low.position).normalized;
            Vector3 have = Vector3.ProjectOnPlane(pn, ax), want = Vector3.ProjectOnPlane(palm, ax);
            if (have.sqrMagnitude < 1e-6f || want.sqrMagnitude < 1e-6f) return;
            float ang = Mathf.Clamp(Vector3.SignedAngle(have, want, ax), -100f, 100f) * Mathf.Clamp01(w);
            low.rotation = Quaternion.AngleAxis(ang * 0.5f, ax) * low.rotation;
            hand.rotation = Quaternion.AngleAxis(ang * 0.5f, ax) * hand.rotation;
        }

        /// <summary>[reach grip] fingers closed round what the hand holds (after the hand shapes of this frame).</summary>
        void GripCurl(CharState s)
        {
            if (rbxHands == null || !s.reachGrip || s.reachCurl < 0f || s.reachW <= 0.001f) return;
            int sd = Mathf.Clamp(s.reachSide, 0, 1);
            rbxHands.Grip(sd, Mathf.Lerp(RbxHands.RelaxedCurl, s.reachCurl, Mathf.Clamp01(s.reachW)));
        }

        // [reach] 2-bone IK on the upper arm / forearm / hand bones only (characters whose model has no finger bones have no `arms` rig).
        // The wrist goes to s.reachAt, the elbow bends toward `pole`; the hand keeps its local rotation. Blend w over the clip pose.
        void SimpleReach(CharState s, Vector3 pole, float w)
        {
            string sn = s.reachSide == 0 ? "Left" : "Right";
            var up = model.Find(sn + "UpperArm"); var low = model.Find(sn + "LowerArm"); var hand = model.Find(sn + "Hand");
            if (!up || !low || !hand) { ReachDbg = "bones missing: " + sn + " up " + (up != null) + " low " + (low != null) + " hand " + (hand != null); return; }
            Quaternion qu0 = up.localRotation, ql0 = low.localRotation;
            Vector3 S = up.position, E = low.position, W = hand.position;
            float a = (E - S).magnitude, b = (W - E).magnitude;
            Vector3 st = s.reachAt - S; float d = st.magnitude;
            if (a < 1e-4f || b < 1e-4f || d < 1e-4f) return;
            Vector3 dir = st / d;
            d = Mathf.Clamp(d, Mathf.Abs(a - b) + 0.02f, (a + b) * 0.985f);
            float x = (a * a + d * d - b * b) / (2f * d), h = Mathf.Sqrt(Mathf.Max(0f, a * a - x * x));
            Vector3 pp = Vector3.ProjectOnPlane(pole, dir);
            if (pp.sqrMagnitude < 1e-6f) pp = Vector3.ProjectOnPlane(-transform.forward, dir);
            pp.Normalize();
            Vector3 E2 = S + dir * x + pp * h, W2 = S + dir * d;
            up.rotation = Quaternion.FromToRotation(E - S, E2 - S) * up.rotation;
            low.rotation = Quaternion.FromToRotation(hand.position - low.position, W2 - low.position) * low.rotation;
            up.localRotation = Quaternion.Slerp(qu0, up.localRotation, w);
            low.localRotation = Quaternion.Slerp(ql0, low.localRotation, w);
            ReachDbg = "simple: wrist " + hand.position.ToString("F2") + " target " + s.reachAt.ToString("F2") + " arm " + (a + b).ToString("F2") + " dist " + st.magnitude.ToString("F2");
        }

        void ArmRest(int side, CharState s, float t)
        {
            var A = arms[side];
            if (A == null) return;
            float cb = Mathf.Clamp01(s.armComboBlend);
            int cc = Mathf.Clamp(s.armCombo, 0, ArmPose.Count - 1), cp = Mathf.Clamp(s.armComboPrev, 0, ArmPose.Count - 1);
            Vector3 T = Vector3.zero, pole = Vector3.zero, palm = Vector3.zero, fing = Vector3.zero;
            float wsum = 0, fingW = 0, contact = 0, straight = 0;
            for (int q = 0; q < 5; q++)   // (stand | sit) x (current | previous combo), + walking
            {
                bool sit = q >= 2, cur = (q & 1) == 0;
                float w = q == 4 ? s.armWalk : (sit ? s.armSit : s.armRest) * (cur ? cb : 1f - cb);
                if (w <= 1e-4f) continue;
                int mode = q == 4 ? ArmPose.Walk : (sit ? ArmPose.Sit : ArmPose.Stand)[cur ? cc : cp][side];
                if (!ArmGoalFor(side, mode, t, s.speaking, side == 0 ? s.armLagL : s.armLagR, out var g)) continue;   // Free: the clip shows through
                wsum += w; T += g.T * w; pole += g.pole * w; palm += g.palm * w; fing += g.fing * (w * g.fingW); fingW += g.fingW * w; contact += g.contact * w; straight += g.straight * w;
            }
            if (wsum <= 1e-4f) return;
            T /= wsum; fingW /= wsum; contact /= wsum; straight /= wsum;
            // [thigh guard] clearance is part of the IK: the wrist target (and the hanging finger tips below it) slide softly
            // out of the thigh capsules, so the elbow / upper arm / wrist all re-solve together (nothing rigid, no pop)
            if (thighGap > 0f && contact < 0.5f)
            {
                Vector3 Uu = transform.up;
                Vector3 pw = ThighPush(side, T, 0.03f * modelScale), pf = ThighPush(side, T - Uu * (0.11f * modelScale), 0.015f * modelScale);
                T += (pw.sqrMagnitude > pf.sqrMagnitude ? pw : pf) * (1f - contact);
            }
            float weight = Mathf.Clamp01(wsum);
            ArmSolve(A, T, pole.normalized, palm.normalized, fing.sqrMagnitude > 1e-8f ? fing.normalized : Vector3.zero, fingW, straight, weight, (side == 0 ? s.armLagL : s.armLagR) * (1f - 0.7f * contact));
            armContact[side] = contact * weight;
        }

        const float UpperTwistMax = 62f, LowerTwistMax = 62f, HandTwistMax = 35f;   // pose-check limits 80 / 75 / 55, with margin

        /// <summary>Signed twist (degrees) of a bone vs its bind local rotation, about the bone axis (toward `childLocal`).</summary>
        static float Twist(Transform b, Quaternion bindLocal, Vector3 childLocal)
        {
            var dq = Quaternion.Inverse(bindLocal) * b.localRotation;
            if (dq.w < 0f) dq = new Quaternion(-dq.x, -dq.y, -dq.z, -dq.w);
            Vector3 ax = childLocal.sqrMagnitude > 1e-12f ? childLocal.normalized : Vector3.up;
            float p = dq.x * ax.x + dq.y * ax.y + dq.z * ax.z;
            return 2f * Mathf.Atan2(p, dq.w) * Mathf.Rad2Deg;
        }

        /// <param name="twMax">the upper-arm roll limit (deg); the perform layer's crossed-arm homes may use up to ~76 (a forearm across
        /// her front needs the elbow forward = an inward roll; at 62 the elbow was swung back down to her side, the forearm through her)</param>
        void ArmSolve(Arm A, Vector3 T, Vector3 pole, Vector3 palm, Vector3 fing, float fingW, float straight, float w, Vector3 lag, float twMax = UpperTwistMax, float lowExtra = 0f)
        {
            Quaternion qu0 = A.up.localRotation, ql0 = A.low.localRotation, qh0 = A.hand.localRotation;
            A.up.localRotation = A.bUp; A.low.localRotation = A.bLow; A.hand.localRotation = A.bHand;
            Vector3 S = A.up.position, E = A.low.position, W = A.hand.position;
            float a = Vector3.Distance(S, E), b = Vector3.Distance(E, W);
            Vector3 st = T - S; float d = st.magnitude;
            if (d < 1e-5f || a < 1e-5f || b < 1e-5f) { A.up.localRotation = qu0; A.low.localRotation = ql0; A.hand.localRotation = qh0; return; }
            Vector3 dir = st / d;
            d = Mathf.Clamp(d, Mathf.Abs(a - b) + 0.05f * (a + b), (a + b) * hangReach);   // gravity hang: soft elbow (~18 deg), never locked straight
            float x = (a * a + d * d - b * b) / (2f * d), h = Mathf.Sqrt(Mathf.Max(0f, a * a - x * x));
            Vector3 pp = Vector3.ProjectOnPlane(pole, dir);
            if (pp.sqrMagnitude < 1e-6f) pp = Vector3.ProjectOnPlane(-transform.forward, dir);
            pp.Normalize();
            Vector3 E2 = S + dir * x + pp * h, W2 = S + dir * d;
            // upper arm: bind axis -> shoulder->elbow, bind "back" -> the elbow side (so the elbow bends as a hinge)
            Vector3 u0 = (E - S) / a, n0 = Vector3.ProjectOnPlane(A.up.TransformDirection(A.backLocal), u0);
            Vector3 u1 = (E2 - S).normalized, n1 = Vector3.ProjectOnPlane(pp, u1);
            if (n0.sqrMagnitude > 1e-8f && n1.sqrMagnitude > 1e-8f)
                A.up.rotation = Quaternion.LookRotation(u1, n1.normalized) * Quaternion.Inverse(Quaternion.LookRotation(u0, n0.normalized)) * A.up.rotation;
            else A.up.rotation = Quaternion.FromToRotation(u0, u1) * A.up.rotation;
            // forearm: elbow -> wrist target
            Vector3 Ec = A.low.position;
            A.low.rotation = Quaternion.FromToRotation(A.hand.position - Ec, W2 - Ec) * A.low.rotation;
            // keep the upper-arm roll inside human range (measured like the pose check: twist vs bind about the bone):
            // swivel the elbow around the shoulder->wrist line (the wrist stays put) by the smallest angle that fits
            {
                Quaternion r0 = A.up.rotation; float best = 0f, bestTw = Mathf.Abs(Twist(A.up, A.bUp, A.low.localPosition));
                if (bestTw > twMax && Perform)
                {
                    // [soft swivel] performers: the swivel that costs least = 3 per degree of roll over the limit + .5 per degree of
                    // swivel, on a 2-degree grid. When no swivel inside +-80 fits, the hard rule below took whichever END twisted
                    // least, and on a flat roll landscape that end flipped from -80 to +80 between frames: the elbow jumped over the
                    // shoulder (Pinky's hand to his head 39.1 s, Alicia's hair tuck 32.45-32.95 s: 26 cm in .1 s). Here the elbow only
                    // swivels as far as the roll it saves is worth, so it moves continuously; a fit still wins at the smallest swivel.
                    float bestC = float.MaxValue;
                    for (int gi = -40; gi <= 40; gi++)
                    {
                        float phi = gi * 2f;
                        A.up.rotation = Quaternion.AngleAxis(phi, dir) * r0;
                        float tw = Mathf.Abs(Twist(A.up, A.bUp, A.low.localPosition));
                        // (+12 per degree past the pose check's own 80: a held hair tuck stayed at 97 deg)
                        float c = Mathf.Max(0f, tw - twMax) * 3f + Mathf.Max(0f, tw - 80f) * 12f + Mathf.Abs(phi) * .5f;
                        if (c < bestC) { bestC = c; best = phi; bestTw = tw; }
                    }
                }
                else if (bestTw > twMax)
                {
                    float found = float.NaN;
                    for (int i = 1; i <= 8 && float.IsNaN(found); i++)
                        for (int sg = -1; sg <= 1; sg += 2)
                        {
                            float phi = sg * i * 10f;
                            A.up.rotation = Quaternion.AngleAxis(phi, dir) * r0;
                            float tw = Mathf.Abs(Twist(A.up, A.bUp, A.low.localPosition));
                            if (tw < bestTw - 0.5f) { bestTw = tw; best = phi; }
                            if (tw <= twMax) { found = phi; break; }
                        }
                    // [continuous swivel] the exact smallest swivel inside the 10-degree step (bisection): a whole 10-degree step at
                    // once moved the elbow ~4 cm in one frame whenever the twist crossed the limit
                    if (!float.IsNaN(found))
                    {
                        float lo = found - Mathf.Sign(found) * 10f, hi = found;
                        for (int it = 0; it < 6; it++)
                        {
                            float md = 0.5f * (lo + hi);
                            A.up.rotation = Quaternion.AngleAxis(md, dir) * r0;
                            if (Mathf.Abs(Twist(A.up, A.bUp, A.low.localPosition)) <= twMax) hi = md; else lo = md;
                        }
                        best = hi;
                    }
                }
                A.up.rotation = Quaternion.AngleAxis(best, dir) * r0;
                if (perfDbgOn) solveDbg = $"sw {best:F0} tw {bestTw:F0}/{twMax:F0} pp {Vector3.ProjectOnPlane(pole, dir).magnitude:F2}";
            }
            // forearm roll: the palm faces `palm` (no twist bones: up to 70 deg in the forearm, the rest (<= 25) in the wrist)
            Vector3 ax = (A.hand.position - A.low.position).normalized;
            Vector3 kn = Vector3.ProjectOnPlane(A.index.position - A.little.position, ax);
            Vector3 kd = Vector3.ProjectOnPlane(A.ksign * Vector3.Cross(palm, ax), ax);
            if (kn.sqrMagnitude > 1e-12f && kd.sqrMagnitude > 1e-12f)
            {
                // limits relative to the twist the forearm / wrist already have vs bind (signed, about the child bone)
                float need = Vector3.SignedAngle(kn, kd, ax);
                float lt = Twist(A.low, A.bLow, A.hand.localPosition);
                // [reach supinate] opt-in wider roll toward the palm turning UP only (supination: the right forearm turns negative
                // about elbow->wrist, the left positive); the symmetric first version let the solver take the short way round
                // into a thumb-down, palm-out hand (multi-angle check: the tub stood on its side in her hand)
                float lo = -LowerTwistMax - lt, hi = LowerTwistMax - lt;
                if (lowExtra > 0f)
                {
                    if (A == arms[1]) lo -= lowExtra; else hi += lowExtra;
                    float alt = need - 360f * Mathf.Sign(need);   // the same turn the other way round
                    if (Mathf.Abs(alt - Mathf.Clamp(alt, lo, hi)) < Mathf.Abs(need - Mathf.Clamp(need, lo, hi))) need = alt;
                }
                float fore = Mathf.Clamp(need, lo, hi);
                A.low.rotation = Quaternion.AngleAxis(fore, ax) * A.low.rotation;
                float ht = Twist(A.hand, A.bHand, A.mid.localPosition);
                float wr = Mathf.Clamp(need - fore, Mathf.Max(-25f, -HandTwistMax - ht), Mathf.Min(25f, HandTwistMax - ht));
                if (Mathf.Abs(wr) > 0.01f) A.hand.rotation = Quaternion.AngleAxis(wr, ax) * A.hand.rotation;
            }
            // wrist: relaxed flex toward the palm, or the fingers laid along `fing` (flat on the thigh / hip); swing only
            Vector3 f = (A.mid.position - A.hand.position).normalized;
            Vector3 n = (A.ksign * Vector3.Cross(ax, Vector3.ProjectOnPlane(A.index.position - A.little.position, ax))).normalized;
            Vector3 want = Vector3.Slerp((f * 0.978f + n * 0.208f).normalized, f, Mathf.Clamp01(straight));   // ~12 deg relaxed flex; hanging arms: straight
            if (fingW > 0f && fing.sqrMagnitude > 0.5f) want = Vector3.Slerp(want, fing, Mathf.Clamp01(fingW));
            want = (want + lag * (3f / Mathf.Max(0.1f, modelScale))).normalized;   // the fingers trail the motion a little more than the wrist
            float ang = Vector3.Angle(f, want);
            if (ang > 0.01f)
            {
                var sw = Quaternion.FromToRotation(f, want);
                if (ang > 60f) sw = Quaternion.Slerp(Quaternion.identity, sw, 60f / ang);
                A.hand.rotation = sw * A.hand.rotation;
            }
            // blend over the clip
            Quaternion cu = A.up.localRotation, cl = A.low.localRotation, ch = A.hand.localRotation;
            A.up.localRotation = Quaternion.Slerp(qu0, cu, w);
            A.low.localRotation = Quaternion.Slerp(ql0, cl, w);
            A.hand.localRotation = Quaternion.Slerp(qh0, ch, w);
        }

        static int HandIndex(string h)
        {
            if (string.IsNullOrEmpty(h)) return 0;
            if (string.Equals(h, "open", StringComparison.OrdinalIgnoreCase)) return 1;
            if (string.Equals(h, "fist", StringComparison.OrdinalIgnoreCase)) return 2;
            return 0;
        }

        // ---------------- [living hands] ----------------
        /// <summary>When true (default) the wrists drift a little on their own.</summary>
        public bool handLife = true;
        /// <summary>[still fingers] the fingers hold their hand shape exactly (owner: "remove that finger always moving"); true
        /// brings back the slow curl / open drift and the opening while speaking.</summary>
        public bool fingerLife = false;
        Transform[] wrists;

        static float Wave(float t, float k) =>
            0.5f * Mathf.Sin(t * 0.71f + k) + 0.3f * Mathf.Sin(t * 1.37f + k * 2.1f) + 0.2f * Mathf.Sin(t * 2.29f + k * 3.7f);

        void LiveHand(int side, int cur, int prev, float blend, CharState s, float t)
        {
            var bones = handBones[side];
            if (bones == null) return;
            var P = handPoses[side];
            float k0 = (seed % 997) * 0.013f + side * 1.9f;
            float speak = Mathf.Clamp01(s.speaking);
            bool life = handLife, fLife = handLife && fingerLife;
            for (int i = 0; i < bones.Length; i++)
            {
                if (!bones[i]) continue;
                Quaternion q = LifePose(P, cur, i, t, k0, speak, fLife);
                if (blend < 0.999f && prev != cur) q = Quaternion.Slerp(LifePose(P, prev, i, t, k0, speak, fLife), q, Mathf.Clamp01(blend));
                bones[i].localRotation = q;
            }
            if (life) LiveWrist(side, t, k0, speak, cur);
        }

        /// <summary>The hand shape p for finger bone i, with a slow curl / open drift; more open while she speaks (relaxed hands).</summary>
        static Quaternion LifePose(Quaternion[][] P, int p, int i, float t, float k0, float speak, bool life)
        {
            var baseQ = P[p][i];
            if (!life) return baseQ;
            // fingers move together but not in lockstep: a small phase per bone (later fingers lag a bit)
            // [finger rush fix] the speed used to be t * (1.5 + speak): when "speak" faded in or out at a line's start / end the
            // PHASE jumped by t radians (50 rad at t = 50 s), so the fingers raced for a few frames. Two steady waves, blended.
            float c = Mathf.Lerp(Wave(t * 1.5f, k0 + i * 0.6f), Wave(t * 2.5f, k0 + i * 0.6f), speak);
            if (p == 0) // relaxed: breathe between a little curl and a little open; open up while speaking
            {
                float open = Mathf.Clamp01(0.45f * Mathf.Max(0f, -c) + speak * (0.35f + 0.3f * Wave(t * 2.2f, k0 + 5f)));
                float curl = 0.4f * Mathf.Max(0f, c) * (1f - speak * 0.5f);
                var q = Quaternion.SlerpUnclamped(baseQ, P[1][i], open);
                return Quaternion.SlerpUnclamped(q, P[2][i], curl);
            }
            if (p == 1) return Quaternion.SlerpUnclamped(baseQ, P[0][i], 0.15f + 0.12f * c); // open: never stiff-flat
            return Quaternion.SlerpUnclamped(baseQ, P[0][i], 0.06f + 0.05f * c);              // fist: tiny squeeze
        }

        /// <summary>Small wrist flex / side bend / twist on top of whatever the clip does; livelier while speaking.</summary>
        void LiveWrist(int side, float t, float k0, float speak, int shape)
        {
            if (wrists == null) wrists = new[] { model.Find("LeftHand"), model.Find("RightHand") };
            var w = wrists[side];
            if (!w) return;
            float a = (shape == 2 ? 0.6f : 1f) * (1f + speak * 1.2f) * (1f - 0.6f * armContact[side]); // [arm rest] calmer on the lap / hip
            float flex = 10f * a * Wave(t * 1.3f, k0 + 11f);
            float dev = 6f * a * Wave(t * 1.1f, k0 + 17f);
            float twist = 5f * a * Wave(t * 0.9f, k0 + 23f);
            w.localRotation = w.localRotation * Quaternion.Euler(flex, twist, dev);
        }

        void SetHand(int side, int p)
        {
            var bones = handBones[side];
            if (bones == null) return;
            var q = handPoses[side][p];
            for (int i = 0; i < bones.Length; i++) if (bones[i]) bones[i].localRotation = q[i];
        }

        // [look turn] torso bones that share a look beyond ~35 deg (like a person turning in her seat toward the lens)
        Transform[] torsoBones; float[] torsoShare;
        const float NeckMax = 58f, TorsoMax = 55f, TorsoStart = 32f;

        /// <summary>Yaw (degrees, character frame) of a bone's forward axis, flattened.</summary>
        float BoneYaw(Transform b, Quaternion inv)
        {
            var f = inv * b.forward; f.y = 0;
            return f.sqrMagnitude < 1e-6f ? 0f : Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
        }

        // [chin guard 2026-11-13] dynamic-head bodies (face3d): the neck column is skinned to the chest, so a head bowed far
        // past the chest drops the chin and mouth BEHIND the neck (half the face vanished: no mouth, a neck stump in front).
        // After every layer (clip, look, pose keys) the head's bow below the chest is capped (profile "chinGuard", deg;
        // default 12 for face3d heads, 0 = off); the rest of the bow goes into the upper body, so the eyes still go down.
        Vector3 chinChestR, chinChestF, chinFace; float chinLimit = -1f, chinProfile = -1f;
        void ChinGuard()
        {
            if (!head || !chest || chinFace == Vector3.zero) return;
            // OFF by default since [rigid head] (rbx_neck_fix.rigid_head): the real cause was the head mesh's chin / jaw / mouth
            // skinned to Neck + UpperChest. The model is fixed, so the head is free; the guard only runs on a profile "chinGuard" > 0.
            if (chinLimit < 0f) chinLimit = chinProfile >= 0f ? chinProfile : 0f;
            if (chinLimit <= 0f) return;
            Vector3 R = chest.rotation * chinChestR, Fc = chest.rotation * chinChestF, Fh = head.rotation * chinFace;
            float bow = Vector3.SignedAngle(Vector3.ProjectOnPlane(Fc, R), Vector3.ProjectOnPlane(Fh, R), R);   // + = chin down
            float excess = bow - chinLimit; if (excess <= 0.01f) return;
            excess = Mathf.Min(excess, 60f);
            chest.rotation = Quaternion.AngleAxis(excess * 0.5f, R) * chest.rotation;    // the upper body bows a little (carries the head)
            Vector3 R2 = chest.rotation * chinChestR;
            head.rotation = Quaternion.AngleAxis(-excess, R2) * head.rotation;            // the head keeps its limit over the neck
        }

        void LookAt(CharState s, float amount = 1f)
        {
            if (!head || amount <= 0.001f) return;
            if (torsoBones == null)
            {
                var l = new List<Transform>(); var w = new List<float>();
                foreach (var (n, sh) in new[] { ("Spine", .3f), ("Chest", .35f), ("UpperChest", .35f) }) { var b = model.Find(n); if (b) { l.Add(b); w.Add(sh); } }
                float tot = 0; foreach (var x in w) tot += x; for (int i = 0; i < w.Count; i++) w[i] /= Mathf.Max(1e-3f, tot);
                torsoBones = l.ToArray(); torsoShare = w.ToArray();
            }
            Quaternion rootRot = transform.rotation, inv = Quaternion.Inverse(rootRot);
            float yaw = s.shake * Mathf.Rad2Deg;
            float pitch = s.nod * Mathf.Rad2Deg;
            float torso = 0f;
            if (s.lookAt.HasValue)
            {
                Vector3 d = inv * (s.lookAt.Value - HeadWorld);
                float hz = Mathf.Sqrt(d.x * d.x + d.z * d.z);
                if (hz > 1e-4f || Mathf.Abs(d.y) > 1e-4f)
                {
                    float ly = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
                    float lp = -Mathf.Atan2(d.y, hz) * Mathf.Rad2Deg; // + = down
                    // where the clip already points the chest and the head (sit clips turn the upper body)
                    float cy = chest ? BoneYaw(chest, inv) : 0f, hy = BoneYaw(head, inv);
                    float rel = Mathf.DeltaAngle(cy, ly);
                    // a target right behind her: no owl neck, she keeps looking ahead (fades in from 150 to 175 deg)
                    // [perform] she keeps looking over her shoulder up to 160 deg and lets go eased by 180: the 150-175 fade pulled her
                    // head from its full turn back toward the front and out again while a look point swung through 150-162 deg in a
                    // turn (Test 3 round 13, 34.17 s: the head at 538 deg/s)
                    float behind = Perform ? Mathf.SmoothStep(0f, 1f, (Mathf.Abs(rel) - 160f) / 20f) : Mathf.Clamp01((Mathf.Abs(rel) - 150f) / 25f);
                    float relRaw = rel;
                    rel *= 1f - behind;
                    // beyond ~32 deg the chest / spine turn too (shared), so the neck never twists past ~58 deg
                    float relB = rel;   // [fluid] the chest follows its own (later) look point
                    if (s.lookBody.HasValue)
                    {
                        Vector3 db = inv * (s.lookBody.Value - HeadWorld);
                        if (db.x * db.x + db.z * db.z > 1e-8f)
                        {
                            float lyB = Mathf.Atan2(db.x, db.z) * Mathf.Rad2Deg;
                            // [perform look] the chest's angle is measured FROM the head's target (unwrapped): measured from her chest
                            // it wrapped at 180 deg when its lagging point passed behind her in a turn, and the chest flipped from one
                            // side to the other and back (Test 3 round 13, 34.38 / 34.57 s: both hands 10-12 cm in one frame)
                            relB = Perform ? (relRaw + Mathf.DeltaAngle(ly, lyB)) * (1f - behind) : Mathf.DeltaAngle(cy, lyB) * (1f - behind);
                        }
                    }
                    float a = Mathf.Abs(rel), tz = Mathf.Min(TorsoMax, Mathf.Max(0f, Mathf.Abs(relB) - TorsoStart) * 0.75f);
                    float tsg = Mathf.Sign(relB);
                    if (Perform)
                    {
                        // [perform look] continuous: the chest follows its own look point, and only when the neck would pass its
                        // range does it turn just enough toward the head's target. The switch below flipped the chest from one side
                        // to the other when the head's target and the chest's (lagging) point were on opposite sides during a turn:
                        // a 40 deg chest jump, both hands 15 cm in one frame (Test 3 round 13, 34.4 s)
                        torso = tsg * tz;
                        float nr = rel - torso;
                        if (Mathf.Abs(nr) > NeckMax) torso = Mathf.Clamp(rel - Mathf.Sign(nr) * NeckMax, -TorsoMax, TorsoMax);
                    }
                    else
                    {
                        if (a - tz > NeckMax) { tz = Mathf.Min(TorsoMax, a - NeckMax); tsg = Mathf.Sign(rel); }
                        torso = tsg * tz;
                    }
                    torso *= 1f - 0.75f * Mathf.Max(Mathf.Clamp01(s.deskW), s.headOnly ? 1f : 0f);   // [desk hands] hands on the desk: head / neck turn, the torso stays square
                    if (standOn) torso *= 1f - (1f - stLookTorso) * Mathf.Clamp01(s.armRest);   // [stand pose] standing: mostly head / neck
                    float neckRel = Mathf.Clamp(rel - torso, -NeckMax, NeckMax);
                    if (perfDbgOn) lookDbg = $"look raw {relRaw:F0} rel {rel:F0} relB {relB:F0} cy {cy:F0} hy {hy:F0} torso {torso:F1} headW {transform.eulerAngles.y + Mathf.LerpAngle(hy, cy + torso + neckRel, 1f - behind):F0} root {transform.eulerAngles.y:F0} | ";
                    // head ends on the target (clamped to the neck range on top of the torso turn); fades out behind her
                    yaw += Mathf.DeltaAngle(hy, cy + torso + neckRel) * (1f - behind);
                    pitch += Mathf.Clamp(lp, -35f, 35f) * (1f - behind);
                }
            }
            yaw *= amount; pitch *= amount; torso *= amount; // [pose edit] a held head/neck pose keeps the head where it was put
            // torso first (Spine -> Chest -> UpperChest, parents before children: the turns add up)
            if (Mathf.Abs(torso) > 1e-3f)
                for (int i = 0; i < torsoBones.Length; i++)
                    if (torsoBones[i]) torsoBones[i].rotation = rootRot * Quaternion.Euler(0f, torso * torsoShare[i], 0f) * inv * torsoBones[i].rotation;
            yaw -= torso;   // the head already turned with the torso
            float roll = s.roll * Mathf.Rad2Deg * amount;   // [talk head]
            if (Mathf.Abs(yaw) < 1e-3f && Mathf.Abs(pitch) < 1e-3f && Mathf.Abs(roll) < 1e-3f) return;
            Quaternion extra = Quaternion.Euler(pitch, yaw, roll); // in the character's frame
            if (neck)
            {
                neck.rotation = rootRot * Quaternion.Slerp(Quaternion.identity, extra, 0.4f) * inv * neck.rotation;
                head.rotation = rootRot * Quaternion.Slerp(Quaternion.identity, extra, 0.6f) * inv * head.rotation;
            }
            else head.rotation = rootRot * extra * inv * head.rotation;
        }

        /// <summary>[feel] anticipation: s.antic 0..1 (Director, a bump just before a gesture starts) = the body gathers like
        /// a breath in: spine and chest ease back, the shoulders lift, the chin tucks - then the gesture releases out of it.</summary>
        void Anticipate(CharState s)
        {
            float a = s.antic; if (a <= 0.001f) return;
            // AngleAxis(+deg, Cross(a, b)) turns a toward b (Unity): built from directions, so it is right on every rig
            Vector3 F = transform.forward, U = Vector3.up;
            var back = Vector3.Cross(U, -F).normalized; var fwdAx = Vector3.Cross(U, F).normalized;
            var sp = model.Find("Spine"); var ch = model.Find("Chest") ?? model.Find("UpperChest"); var hd = model.Find("Head");
            if (sp) sp.rotation = Quaternion.AngleAxis(3.5f * a, back) * sp.rotation;        // lean back a little (gather)
            if (ch) ch.rotation = Quaternion.AngleAxis(3f * a, back) * ch.rotation;
            if (hd) hd.rotation = Quaternion.AngleAxis(6f * a, fwdAx) * hd.rotation;         // chin down (eyes stay on the target)
            foreach (var sn in new[] { "Left", "Right" })                                     // shoulders rise
            {
                var sh = model.Find(sn + "Shoulder"); var ua = model.Find(sn + "UpperArm");
                if (!sh || !ua) continue;
                var ax = Vector3.Cross(ua.position - sh.position, U);
                if (ax.sqrMagnitude > 1e-8f) sh.rotation = Quaternion.AngleAxis(7f * a, ax.normalized) * sh.rotation;
            }
        }

        public void ResetPhysics()
        {
            poseSpring?.Reset(); sec?.Reset();
            if (springs == null) return;
            springs.Reset();
            springs.RestoreRest();
        }

        /// <summary>Decodes every face frame now (avoids first-use hitches, e.g. before export).</summary>
        public void PrewarmFace() { face?.PrewarmAll(); }
    }
}
