// [captions] Where the faces are on screen at time t, for caption placement (never cover a face; "head" captions sit
// next to the speaker). Uses the smoothed camera pose (pure in t, no handheld) and the analytic eye points.
using UnityEngine;

namespace PolyApp
{
    public partial class CameraRig
    {
        /// <summary>Fills buf with visible faces at t: x, y (0..1 of the frame, y up), radius (fraction of the frame
        /// height, head + hair). Returns the count; speaker = index of cast member `who` (or -1).</summary>
        public int CaptionFaces(float t, Vector4[] buf, string who, out int speaker)
        {
            speaker = -1;
            if (dir == null || (shots.Count == 0 && cam == null)) return 0;
            var P = SmoothPose(t, out _);
            var fwd = P.look - P.pos; if (fwd.sqrMagnitude < 1e-8f) fwd = Vector3.forward;
            var upHint = P.up ?? Vector3.up;
            if (P.up == null && Mathf.Abs(fwd.normalized.y) > .985f) upHint = Vector3.back;
            var rot = Quaternion.LookRotation(fwd, upHint);
            if (P.roll != 0) rot *= Quaternion.Euler(0, 0, P.roll);
            var inv = Quaternion.Inverse(rot);
            float tanV = Mathf.Tan(Mathf.Clamp(P.fov, 6, 110) * .5f * Mathf.Deg2Rad);
            int n = 0;
            foreach (var id in dir.CastIds)
            {
                if (n >= buf.Length) break;
                if (!dir.VisibleAt(id, t)) continue;
                if (!dir.BodyAt(id, t, out _, out _, out var eye, out _, out float height)) continue;
                var v = inv * (eye + Vector3.up * .03f * height / 1.8f - P.pos);
                if (v.z < .05f) continue;
                float nx = v.x / (v.z * tanV * aspect), ny = v.y / (v.z * tanV);
                float r = .17f * height / 1.8f / (v.z * tanV) * .5f;
                float x = nx * .5f + .5f, y = ny * .5f + .5f;
                if (x < -r || x > 1 + r || y < -r * 2 || y > 1 + r * 2) continue;
                if (id == who) speaker = n;
                buf[n++] = new Vector4(x, y, r, 0);
            }
            return n;
        }

        /// <summary>[bubbles] The face of `who` at t on the smoothed camera: x, y (0..1, y up), r (fraction of the frame
        /// height), facing = 0..1 how much the face points at the lens (0 = back of the head). false = not in front of the lens.</summary>
        public bool BubbleFace(float t, string who, out float x, out float y, out float r, out float facing)
        {
            x = y = r = facing = 0;
            if (dir == null || (shots.Count == 0 && cam == null)) return false;
            if (!dir.VisibleAt(who, t)) return false;
            if (!dir.BodyAt(who, t, out _, out _, out var eye, out float yaw, out float height)) return false;
            var P = SmoothPose(t, out _);
            var fwd = P.look - P.pos; if (fwd.sqrMagnitude < 1e-8f) fwd = Vector3.forward;
            var upHint = P.up ?? Vector3.up;
            if (P.up == null && Mathf.Abs(fwd.normalized.y) > .985f) upHint = Vector3.back;
            var rot = Quaternion.LookRotation(fwd, upHint);
            if (P.roll != 0) rot *= Quaternion.Euler(0, 0, P.roll);
            var v = Quaternion.Inverse(rot) * (eye - P.pos);
            if (v.z < .05f) return false;
            float tanV = Mathf.Tan(Mathf.Clamp(P.fov, 6, 110) * .5f * Mathf.Deg2Rad);
            x = v.x / (v.z * tanV * aspect) * .5f + .5f; y = v.y / (v.z * tanV) * .5f + .5f;
            r = .17f * height / 1.8f / (v.z * tanV) * .5f;
            var face = new Vector3(Mathf.Sin(yaw * Mathf.Deg2Rad), 0, Mathf.Cos(yaw * Mathf.Deg2Rad));
            var toCam = P.pos - eye; toCam.y = 0;
            facing = toCam.sqrMagnitude < 1e-6f ? 1f : Mathf.Clamp01(Vector3.Dot(face, toCam.normalized) * .5f + .5f);
            if (dir.LyingAt(who, t)) facing = 1f;   // lying face-up: the face points at the ceiling, not along the yaw
            return true;
        }
        /// <summary>[bubbles live 2026-11-13] BubbleFace for the frame being drawn: the FINISHED camera (after PolyWorld.OnCamera,
        /// e.g. a camera riding the sea next to a float) and the character's real eye point (after ride_sea / swim depth / poses).
        /// The analytic BubbleFace knows neither, so at sea the text drifted off the face and rode the waves on its own.
        /// Call only for the time the scene was just evaluated at (Director.Evaluate draws bubbles after posing + OnCamera).</summary>
        public bool BubbleFaceLive(float t, string who, out float x, out float y, out float r, out float facing)
        {
            bool planned = BubbleFace(t, who, out x, out y, out r, out facing);
            var ch = dir != null ? dir.CharacterOf(who) : null;
            if (cam == null || ch == null) return planned;
            if (dir == null || !dir.VisibleAt(who, t)) return false;
            // facing from the real head too (a kneeling / leaning body: the planned eye is at standing height and off-frame)
            {
                var fwdH = ch.transform.forward; fwdH.y = 0; var toCamH = cam.transform.position - ch.HeadWorld; toCamH.y = 0;
                facing = toCamH.sqrMagnitude < 1e-6f || fwdH.sqrMagnitude < 1e-6f ? 1f : Mathf.Clamp01(Vector3.Dot(fwdH.normalized, toCamH.normalized) * .5f + .5f);
                if (dir.LyingAt(who, t)) facing = 1f;
            }
            var eye = ch.HeadWorld;
            var v = Quaternion.Inverse(cam.transform.rotation) * (eye - cam.transform.position);
            if (v.z < .05f) return false;
            float tanV = Mathf.Tan(Mathf.Clamp(cam.fieldOfView, 6, 110) * .5f * Mathf.Deg2Rad);
            float height = dir.BodyAt(who, t, out _, out _, out _, out _, out float h) ? h : 1.8f;
            x = v.x / (v.z * tanV * aspect) * .5f + .5f; y = v.y / (v.z * tanV) * .5f + .5f;
            r = .17f * height / 1.8f / (v.z * tanV) * .5f;
            return true;
        }
        public float Aspect => aspect;
        /// <summary>[captions] true when cast member `who` is a performer doll (profile "perform"): scopes the performer caption rules.</summary>
        public bool PerformerCast(string who) { var ch = dir != null && who != null ? dir.CharacterOf(who) : null; return ch != null && ch.Perform; }
    }
}
