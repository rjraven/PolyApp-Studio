// [jolt] A small, fast wobble of the body on a SUDDEN beat (a shock, a hand that snaps out to point, a quick look), and the
// camera wobbles with it. Animation principle: a sudden stop is followed by overshoot and settle; the parts do not stop on
// the same frame (the head lags the chest). Opt-in, so finished films are unchanged.
//   one beat:  {"t": 3.2, "do": "jolt", "who": "e", "amount": 1}            (amount 0..3, default 1)
//   automatic: script top "jolt": true | 0.8 | {"auto": true, "amount": 1, "cam": 0.3}
//              -> every "mood" surprised / shocked / scared / alarmed (angry: 60 %), every "hand" set to "point" (70 %)
//                 and every "look" change (45 %) of a character gets a jolt at that time.
//   camera:    "cam" (default 1; 0 = body only). NOT a shake: the camera stretches toward where the character suddenly looks
//              or points (about 9 cm of pan for a look, 14 cm for a point at 3 m), swings a quarter of that back past home and
//              rests, all inside 0.6 s, starting a beat after the body. A shock or a hand-written jolt pulls it back 10 cm.
// The wobble: a damped swing (4.5 per second, gone in about half a second): spine and chest tip back and return, the head
// follows 45 ms later the other way, the shoulders lift a little, the hips bob 8 mm. Pure in t.
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public partial class Director
    {
        static void JoltConfig(ScriptModel m, out bool auto, out float amount, out float cam)
        {
            auto = false; amount = 1f; cam = 1f;
            object o = m != null && m.raw != null ? m.raw.Get("jolt") : null;
            if (o is bool b) auto = b;
            else if (o is double || o is float || o is long || o is int) { auto = true; amount = System.Convert.ToSingle(o); }
            else if (o is Dictionary<string, object> d) { auto = d.B("auto", true); amount = d.F("amount", 1f); cam = d.F("cam", 1f); }
        }

        /// <summary>How strong a jolt this event gives its character (0 = none).</summary>
        public static float JoltAmount(ScriptModel m, Ev e)
        {
            if (e == null) return 0f;
            if (e.kind == "jolt") return Mathf.Clamp(e.F("amount", 1f), 0f, 3f);
            JoltConfig(m, out bool auto, out float amount, out _);
            if (!auto || amount <= 0f) return 0f;
            switch (e.kind)
            {
                case "mood":
                    {
                        string md = (e.S("mood", e.S("name", "")) ?? "").ToLowerInvariant();
                        if (md == "surprised" || md == "shocked" || md == "shock" || md == "scared" || md == "afraid" || md == "alarmed") return amount;
                        return md == "angry" ? .6f * amount : 0f;
                    }
                case "hand": case "hands":
                    {
                        var h = e.d.Get("hand") ?? e.d.Get("shape");
                        bool point = h is string hs ? hs == "point" : h is Dictionary<string, object> ho && (ho.S("l", "") == "point" || ho.S("r", "") == "point");
                        return point ? .7f * amount : 0f;
                    }
                case "look": return e.who != null && e.who != "camera" && e.d.Has("at") ? .45f * amount : 0f;
            }
            return 0f;
        }
        /// <summary>Camera share of a jolt (script "jolt": {"cam": ..}, default 0.3).</summary>
        public static float JoltCam(ScriptModel m) { JoltConfig(m, out _, out _, out float cam); return Mathf.Max(0f, cam); }

        static float JoltEnv(float tau) => tau <= 0f || tau > .9f ? 0f : Mathf.Exp(-tau / .15f) * Mathf.Sin(2f * Mathf.PI * 4.5f * tau);

        /// <summary>Called every Evaluate after the characters are posed (before held items, so a held thing rides along).</summary>
        /// <summary>[jolt] Camera share of this frame: x = pan to the right, y = pan up (metres at the character), z = pull back.
        /// The camera STRETCHES toward what the character suddenly looks or points at and springs back (one quick swing out,
        /// a small swing past home, rest); on a shock it pulls back a little instead. Read by CameraRig.</summary>
        public Vector3 JoltCamPull { get; private set; }
        /// <summary>One swing out (peak 1 at 0.08 s), about a quarter back past home at 0.29 s, at rest by 0.6 s.</summary>
        static float JoltPull(float tau) => tau <= 0f || tau > .75f ? 0f : Mathf.Exp(-tau / .14f) * Mathf.Sin(2f * Mathf.PI * 2.6f * tau) / .545f;

        void EvalJoltCam(Track tr, float t)
        {
            if (Rig == null || Rig.Cam == null) return;
            Transform ct = Rig.Cam.transform; Vector3 cr = ct.right, cu = ct.up;
            foreach (var j in tr.jolts)
            {
                int kind = Mathf.RoundToInt(j.z);
                float e = JoltPull(t - j.x - (kind == 2 ? .12f : .05f)) * j.y;   // the camera follows a beat late
                if (Mathf.Abs(e) < 1e-4f) continue;
                Vector3 w = Vector3.zero;
                if (kind == 1 && tr.state.lookAt.HasValue) w = tr.state.lookAt.Value - tr.ch.HeadWorld;
                else if (kind == 2)
                {
                    var chest = tr.ch.Bone("Chest"); var lh = tr.ch.Bone("LeftHand"); var rh = tr.ch.Bone("RightHand");
                    if (chest && lh && rh)
                    {
                        Vector3 a = lh.position - chest.position, b = rh.position - chest.position;
                        w = new Vector2(a.x, a.z).sqrMagnitude > new Vector2(b.x, b.z).sqrMagnitude ? a : b; if (w.y < 0f) w.y = 0f;
                    }
                }
                if (kind == 0 || w.sqrMagnitude < 1e-6f) { JoltCamPull += new Vector3(0f, 0f, e); continue; }
                float inv = 1f / Mathf.Max(w.magnitude, .3f);
                JoltCamPull += new Vector3(Vector3.Dot(w, cr) * inv, Vector3.Dot(w, cu) * inv * .5f, 0f) * e;
            }
        }

        void EvalJolts(float t)
        {
            JoltCamPull = Vector3.zero;
            if (JoltCam(M) > 0f) foreach (var tr in tracks) if (tr.ch != null && tr.jolts.Count > 0 && tr.state.visible) EvalJoltCam(tr, t);
            foreach (var tr in tracks)
            {
                if (tr.ch == null || tr.jolts.Count == 0 || !tr.state.visible) continue;
                float a = 0f, b = 0f;
                foreach (var j in tr.jolts) { float tau = t - j.x; if (tau <= 0f || tau > .9f) continue; a += j.y * JoltEnv(tau); b += j.y * JoltEnv(tau - .045f); }
                if (Mathf.Abs(a) + Mathf.Abs(b) < 1e-4f) continue;
                var yaw = Quaternion.Euler(0, tr.state.yawDeg, 0); Vector3 right = yaw * Vector3.right, fwd = yaw * Vector3.forward;
                void Rot(string bone, float deg, Vector3 axis) { var bn = tr.ch.Bone(bone); if (bn) bn.rotation = Quaternion.AngleAxis(deg, axis) * bn.rotation; }
                var hips = tr.ch.Bone("Hips"); if (hips) hips.position += Vector3.up * (.008f * a);
                Rot("Spine", -1.6f * a, right); Rot("Chest", -2.6f * a, right);
                Rot("LeftShoulder", -2.0f * a, fwd); Rot("RightShoulder", 2.0f * a, fwd);
                Rot("Head", 3.0f * b, right);
            }
        }
    }
}
