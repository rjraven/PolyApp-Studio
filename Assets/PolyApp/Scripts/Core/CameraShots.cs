// Camera shots, ported from Polybox Studio (07_frame.js SHOTS / shotPose / shotPoseRaw / camAnim).
// Same table, same numbers: d = distance, h = camera height, lh = look height (metres for a 1.6 m character, scaled by
// height / 1.6), fov = vertical field of view. Everything is a pure function of t (cached values only depend on the shot).
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public struct CamPose
    {
        public Vector3 pos, look; public float fov, roll; // roll in degrees
        public Vector3? up;                                 // optional up hint (straight-down top shots)
        public Vector3? subject;                            // what the shot frames, when the look point is not on it (shot codes): the lens widens against this
        public float near;                                  // [pov body] near clip (0 = default .03): trims her own head away
    }

    /// <summary>One camera shot of the timeline (script, automatic, face line, return).</summary>
    public class CamShot
    {
        public float T, move, dur, zoom = 1, roll, fov, speed, shake;
        public float effMove = -1;            // cached blend length after the travel-speed limit (CameraRig.EffMove)
        public float? angle, yaw;
        public string shot = "wide", target, from, transition, animType, recipe;
        public List<string> targets;          // two_shot ids / shot-code "who"
        public Vector3? targetPoint;          // target given as [x, z] / [x, y, z]
        public Vector3? pos; public object look;
        public float animStr = 1, animDur, animD = 3, endT;   // endT: when the next shot takes over (set in Build)
        public bool drift = true, face, auto, ret, manual;
        public CameraCodes.Code code; public float codeDur = 3; public int idx, seq;
        // POV camera (walks with a character)
        public bool body; public float lookAhead = 1.25f, nearClip = .17f; // [pov body]
        public string pov; public float behind = .65f, side = .3f, height = 1.62f, lag = .14f; public float? heading, lookH; public bool keepDir; public object povLook;
        public bool first;   // [first person] camera at HER eyes (live eye height), just in front of the face, no lag: her own view
        // caches (depend only on the shot, never on the frame being drawn)
        public bool offDone, f0Done, yoDone, kfDone; public float off, zk = 1, f0, yo, kf;
        // [cam exact 2026-11-09] exact = drawn exactly as written: no clear-angle search, no creeping drift (unless "drift": true),
        // no wall / room clamp, no line-of-sight pull, no lens widening, "move" used as written, no smoothing lag.
        public bool exact; public bool? exactSet; public bool driftSet;
        public string los;                    // "hold" (default: one pull-in for the whole shot) | "off" (never pull in)
        public bool losDone; public float losK = 1;   // cached held pull-in (fraction of the planned distance)
        public CamShot Clone() => (CamShot)MemberwiseClone();
    }

    public partial class CameraRig
    {
        class ShotDef
        {
            public float d, h, lh, fov, rel, spd; public bool top, live, orbit, ots;
            public ShotDef(float d, float h, float lh, float fov) { this.d = d; this.h = h; this.lh = lh; this.fov = fov; }
        }

        // Polybox SHOTS (07_frame.js), unchanged
        static readonly Dictionary<string, ShotDef> SHOTS = new Dictionary<string, ShotDef>
        {
            { "establishing", new ShotDef(22, 10, .8f, 50) },
            { "wide", new ShotDef(9.5f, 4, .9f, 45) },
            { "full", new ShotDef(4.4f, 1.5f, .92f, 42) },
            { "medium", new ShotDef(3.1f, 1.55f, 1.12f, 40) },
            { "closeup", new ShotDef(2.15f, 1.55f, 1.3f, 38) },
            { "face", new ShotDef(1.35f, 1.5f, 1.38f, 36) },
            { "low", new ShotDef(2.8f, .3f, 1.15f, 48) },
            { "high", new ShotDef(4.5f, 5.5f, .8f, 44) },
            { "top", new ShotDef(.01f, 13, 0, 45) { top = true } },
            { "follow", new ShotDef(4.2f, 2.2f, 1.0f, 44) },
            { "side", new ShotDef(3.6f, 1.5f, 1.05f, 42) { rel = 90 } },
            { "back", new ShotDef(3.2f, 1.9f, 1.25f, 44) { rel = 180 } },
            { "chase", new ShotDef(3.6f, 2.0f, 1.2f, 46) { rel = 180, live = true } },
            { "orbit", new ShotDef(4.6f, 2.2f, 1.0f, 44) { orbit = true } },
            { "over_shoulder", new ShotDef(1, 1.6f, 1.35f, 40) { ots = true } },
            { "two_shot", new ShotDef(3.6f, 1.6f, 1.15f, 42) },
            { "aerial", new ShotDef(14, 17, 0, 46) },
            { "drone", new ShotDef(17, 11, 1, 46) { orbit = true, spd = .12f } },
            { "street", new ShotDef(9, .8f, 1.5f, 54) },
            { "skyline", new ShotDef(5, 1.1f, 9, 58) },
        };

        /// <summary>Shot name -> Polybox shot, with friendly aliases. defAngle / defRoll apply when the script gives none.</summary>
        static string NormShot(string s, out float? defAngle, out float defRoll)
        {
            defAngle = null; defRoll = 0;
            s = (s ?? "wide").Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');
            switch (s)
            {
                case "close": case "close_up": case "cu": case "half_body": case "halfbody": return "closeup";
                case "mid": case "medium_shot": case "waist": return "medium";
                case "full_body": case "fullbody": return "full";
                case "ecu": case "extreme_closeup": case "face_shot": return "face";
                case "ots": case "over_the_shoulder": case "overshoulder": return "over_shoulder";
                case "overhead": case "top_view": case "topdown": case "top_down": case "birds_eye": case "bird_eye": case "birdseye": return "top";
                case "low_angle": case "lowangle": case "worm": case "worms_eye": return "low";
                case "high_angle": case "highangle": return "high";
                case "profile": case "side_view": return "side";
                case "behind": case "rear": return "back";
                case "track": case "tracking": return "follow";
                case "two": case "twoshot": case "2shot": return "two_shot";
                case "three_quarter": case "3/4": case "3_4": case "34": case "quarter": defAngle = 35; return "closeup";
                case "dutch": case "dutch_tilt": case "dutch_angle": defRoll = 8; return "closeup";
            }
            return SHOTS.ContainsKey(s) || s == "free" || s == "pov" ? s : null;
        }

        static float Noise1(float x) => Mathf.Sin(x * 1.7f) * .5f + Mathf.Sin(x * 3.1f + 1.3f) * .3f + Mathf.Sin(x * 5.3f + 2.1f) * .2f;
        static float EaseIO(float t) { t = Mathf.Clamp01(t); return t < .5f ? 2 * t * t : 1 - Mathf.Pow(-2 * t + 2, 2) / 2; }
        static float Smooth(float x) { x = Mathf.Clamp01(x); return x * x * (3 - 2 * x); }
        static float WrapA(float a) { a = (a + Mathf.PI) % (2 * Mathf.PI); if (a < 0) a += 2 * Mathf.PI; return a - Mathf.PI; }
        const float DEG = Mathf.Deg2Rad;

        // ---------------- targets ----------------
        struct Tgt
        {
            public bool ok, isChar; public string id;
            public Vector3 p;      // x, floor y, z
            public float h, f;     // height, facing (radians)
            public float eyeRel;   // live eye height above the floor (characters)
            public bool isProp;    // [props] a prop (moon, earth...): p = bottom of its sphere, h = diameter
        }

        Tgt CharTgt(string id, float t)
        {
            var g = new Tgt();
            if (!dir.BodyAt(id, t, out var feet, out _, out var eye, out var yaw, out var height)) return g;
            g.ok = true; g.isChar = true; g.id = id; g.p = feet; g.h = height; g.f = yaw * DEG; g.eyeRel = eye.y - feet.y;
            return g;
        }

        Tgt NameTgt(string name, float t)
        {
            if (name == null) name = dir.FirstCastId;
            if (name == null) return new Tgt();
            if (dir.HasCast(name)) return CharTgt(name, t);
            if (dir.Stage != null && dir.Stage.TryProp(name, t, out var pc, out var pr)) // [props] frame a prop like a body of its size
                return new Tgt { ok = true, isProp = true, id = name, p = pc - Vector3.up * pr, h = 2 * pr, f = 0 };
            if (dir.World != null && (dir.World.TryGetLandmark(name, out var p, out var y) || dir.World.TryGetSeat(name, out p, out y)))
                return new Tgt { ok = true, id = name, p = new Vector3(p.x, 0, p.z), h = 1.6f, f = y * DEG };
            return dir.FirstCastId != null && name != dir.FirstCastId ? CharTgt(dir.FirstCastId, t) : new Tgt();
        }

        Tgt ShotTgt(CamShot c, float t)
        {
            if (c.targetPoint.HasValue) return new Tgt { ok = true, p = c.targetPoint.Value, h = 1.6f };
            if (c.targets != null && c.targets.Count > 0) return NameTgt(c.targets[0], t);
            return NameTgt(c.target, t);
        }

        // ---------------- shot pose (Polybox shotPose) ----------------
        CamPose ShotPose(CamShot c, float t)
        {
            dir.Stage?.Focus(t); // [scenes] room clamp / blockers / places of the scene at t
            if (c.code != null)
            {
                var R = CodePose(c, t);
                if (R.HasValue) { var r = R.Value; if (c.animType != null) CamAnim(c, t, ref r); return r; }
                c = c.Clone(); c.code = null; c.shot = "medium"; if (c.targets != null && c.targets.Count > 0) c.target = c.targets[0]; c.targets = null;
            }
            if (c.pov != null && dir.HasCast(c.pov)) { var r = PovPose(c, t); if (c.animType != null) CamAnim(c, t, ref r); return r; }
            if (c.pos.HasValue)
            {
                var r = new CamPose { pos = c.pos.Value, fov = c.fov > 0 ? c.fov : 42, roll = c.roll };
                var L = c.look ?? (object)c.target;
                if (L is List<object> ll && ll.Count >= 2 && ll[0] is double)
                {
                    var v = JsonExt.Vec(L).Value; if (ll.Count < 3) v.y = 1.2f; r.look = v;
                }
                else
                {
                    var tg = NameTgt(L as string, t);
                    r.look = tg.ok ? new Vector3(tg.p.x, tg.p.y + (c.lookH ?? tg.h * .6f), tg.p.z) : new Vector3(0, 1, 0);
                }
                if (c.animType != null) CamAnim(c, t, ref r);
                return r;
            }
            if (!c.offDone) { if (c.exact) { c.offDone = true; c.off = 0; c.zk = 1; } else FindClearAngle(c); } // [cam exact] the written angle stays
            var P = ShotPoseRaw(c, t, c.off, c.zk);
            if (c.animType != null) CamAnim(c, t, ref P);
            return P;
        }

        CamPose ShotPoseRaw(CamShot c, float t, float off, float zk)
        {
            var S0 = SHOTS.TryGetValue(c.shot ?? "medium", out var sd) ? sd : SHOTS["medium"];
            float zoom = c.zoom > 0 ? c.zoom : 1;
            Tgt tgt; float spread = 0; Vector3 pA = default, pB = default; bool two = false;
            if (c.targets != null && c.targets.Count > 1 && c.code == null)
            {
                var ps = new List<Tgt>();
                foreach (var id in c.targets) { var g = NameTgt(id, t); if (g.ok) ps.Add(g); }
                tgt = ps.Count > 0 ? ps[0] : ShotTgt(c, t);
                if (ps.Count > 1)
                {
                    Vector3 s = Vector3.zero; float hm = 0; foreach (var g in ps) { s += g.p; hm = Mathf.Max(hm, g.h); }
                    s /= ps.Count; tgt = new Tgt { ok = true, p = new Vector3(s.x, 0, s.z), h = hm };
                    pA = ps[0].p; pB = ps[1].p; two = true; spread = Vector2.Distance(new Vector2(pA.x, pA.z), new Vector2(pB.x, pB.z));
                }
            }
            else tgt = ShotTgt(c, t);
            if (!tgt.ok) tgt = new Tgt { ok = true, p = Vector3.zero, h = 1.6f };

            float hk = tgt.isChar || tgt.isProp ? tgt.h / 1.6f : 1;
            float d = S0.d * hk * zoom, h = S0.h * hk, lh = S0.lh * hk;
            if (tgt.isProp && !S0.top) { float mid = tgt.h * .5f; h = mid + (h - lh) * .6f; lh = mid; } // [props] aim at the middle of a sphere
            if (tgt.isChar)
            {
                if (c.shot == "closeup" || c.shot == "face") { float eye = tgt.eyeRel; h = eye; lh = eye - (c.shot == "face" ? .02f : .1f); } // eye-level close-ups
                else if (!S0.top) { float dy = tgt.eyeRel - tgt.h * .93f; h += dy; lh += dy; }                                           // sitting / crouching: frame the body where it is
            }
            if (spread > 0)
            {
                float hf = Mathf.Atan(Mathf.Tan(S0.fov * DEG / 2) * aspect); float lat = spread * Mathf.Cos(.95f);
                d = Mathf.Max(d, (lat / 2 + .7f) / Mathf.Tan(hf));
            }
            d *= zk > 0 ? zk : 1;
            if (!S0.orbit && c.drift && (!c.exact || c.driftSet)) d *= 1 - .012f * Mathf.Min(t - c.T, 6); // [cam exact] no creep unless asked

            float yaw;
            if (c.yaw.HasValue) yaw = c.yaw.Value * DEG;
            else if (two)
            {
                float dx = pB.x - pA.x, dz = pB.z - pA.z; yaw = Mathf.Atan2(dx, dz) + Mathf.PI / 2; if (Mathf.Cos(yaw) < 0) yaw += Mathf.PI;
                yaw += Mathf.Sin(yaw) >= 0 ? -.95f : .95f; if (c.angle.HasValue) yaw += c.angle.Value * DEG;
            }
            else if (!tgt.isChar) yaw = (c.angle ?? 18) * DEG;
            else
            {
                if (!c.f0Done) { c.f0Done = true; var g0 = NameTgt(tgt.id, c.T + .5f); c.f0 = g0.ok ? g0.f : tgt.f; }
                float f = S0.live ? tgt.f : c.f0, rel = S0.rel * DEG;
                if (c.angle.HasValue) yaw = f + rel + c.angle.Value * DEG;
                else { float a1 = f + rel + .5f, a2 = f + rel - .5f; yaw = Mathf.Cos(a1) >= Mathf.Cos(a2) ? a1 : a2; if (S0.rel != 0) yaw = f + rel; }
            }
            yaw += off;
            if (S0.orbit) yaw += (t - c.T) * (c.speed != 0 ? c.speed : S0.spd > 0 ? S0.spd : .35f);

            var look = new Vector3(tgt.p.x, tgt.p.y + lh, tgt.p.z);
            Vector3 pos; bool posSet = false; Vector3? up = null;
            if (S0.top) { pos = new Vector3(tgt.p.x, h * zoom, tgt.p.z + .01f); posSet = true; up = Vector3.back; } // like Polybox: the far side (-Z) is the top of the frame
            else pos = default;
            if (!posSet && S0.ots && c.from != null && dir.HasCast(c.from))
            {
                var fp = CharTgt(c.from, t);
                float dx = tgt.p.x - fp.p.x, dz = tgt.p.z - fp.p.z, dd = Mathf.Sqrt(dx * dx + dz * dz); if (dd < 1e-4f) dd = 1;
                float ux = dx / dd, uz = dz / dd, sc = fp.h / 1.6f;
                // [cinema] further out to the side: the foreground head sits at the frame edge, the speaker's face stays clear
                float side = cinema ? .66f : .38f;
                pos = new Vector3(fp.p.x - ux * 1.7f * sc + uz * side * sc, fp.p.y + 1.86f * sc, fp.p.z - uz * 1.7f * sc - ux * side * sc);
                look = new Vector3(tgt.p.x, tgt.p.y + 1.35f * hk, tgt.p.z); posSet = true;
            }
            if (!posSet) pos = new Vector3(tgt.p.x + Mathf.Sin(yaw) * d, tgt.p.y + h, tgt.p.z + Mathf.Cos(yaw) * d);
            float fov = c.fov > 0 ? c.fov : S0.fov;
            // stepped closer to see past furniture / people: widen the lens so the shot keeps its size (Unity rooms are small)
            if (zk > 0 && zk < 1 && !S0.top) fov = Mathf.Min(90, 2 * Mathf.Atan(Mathf.Tan(fov * .5f * DEG) / zk) / DEG);
            return new CamPose { pos = pos, look = look, fov = fov, roll = c.roll, up = up };
        }

        // ---------------- POV (Polybox 1.37b) ----------------
        CamPose PovPose(CamShot c, float t)
        {
            // [first person] ride HER posed head bone (follows punches / ducks / nods): eyes ~ .45 of the head above the joint,
            // just in front of the face so her own head + 3D hair never fill the lens
            if (c.first && dir.CharacterOf(c.pov) is PolyCharacter pc && pc.Head != null)
            {
                // position from the posed head bone; direction = her facing (the bone's own axes differ per rig)
                var hd = pc.Head; float hh = Mathf.Max(.2f, pc.Height * .17f);
                var bt = CharTgt(c.pov, t); float fa = c.heading.HasValue ? c.heading.Value * DEG : bt.f;
                Vector3 hf = new Vector3(Mathf.Sin(fa), 0, Mathf.Cos(fa)), hu = Vector3.up;
                if (c.body)
                {
                    // [pov body] eye inside the head (near clip trims it), tilted down: her chest, hands and held items + the room
                    var ep = hd.position + hu * (hh * .42f) + hf * (hh * .62f);   // just in front of the face: nothing of the head is cut
                    var el = new Vector3(ep.x + hf.x * c.lookAhead, bt.p.y + (c.lookH ?? .2f), ep.z + hf.z * c.lookAhead);
                    if (c.povLook is string bls && bls != "ahead" && NameTgt(bls, t) is var bg && bg.ok) el = new Vector3(bg.p.x, bg.p.y + bg.h * .6f, bg.p.z);
                    return new CamPose { pos = ep, look = el, fov = c.fov > 0 ? c.fov : 84, roll = c.roll, near = c.nearClip };
                }
                var hp = hd.position + hu * (hh * .45f) + hf * (hh * .95f);   // clear of a turned head + 3D hair / cap
                Vector3 hl;
                if (c.povLook is string pls && pls != "ahead" && NameTgt(pls, t) is var pg && pg.ok) hl = new Vector3(pg.p.x, pg.p.y + pg.h * .6f, pg.p.z);
                else hl = hp + (hf - hu * .18f) * 5f;
                return new CamPose { pos = hp, look = hl, fov = c.fov > 0 ? c.fov : 70, roll = c.roll };
            }
            float tt = Mathf.Max(0, t - c.lag);
            var at = CharTgt(c.pov, tt); var p = at.p;
            float f;
            if (c.heading.HasValue) f = c.heading.Value * DEG;
            else if (c.keepDir) { if (!c.kfDone) { c.kfDone = true; c.kf = CharTgt(c.pov, Mathf.Max(0, c.T - c.lag * 2.2f)).f; } f = c.kf; }
            else f = CharTgt(c.pov, Mathf.Max(0, t - c.lag * 2.2f)).f;
            float fx = Mathf.Sin(f), fz = Mathf.Cos(f), rx = -fz, rz = fx;
            float x = p.x - fx * c.behind + rx * c.side, z = p.z - fz * c.behind + rz * c.side;
            var p2 = CharTgt(c.pov, tt + .1f).p; float sp = new Vector2(p2.x - p.x, p2.z - p.z).magnitude / .1f;
            float bob = Mathf.Clamp01(sp / 1.4f) * .03f * Mathf.Sin(t * 2 * Mathf.PI * 1.7f);
            // heights are above HER floor (p.y): vault7 floors sit at y 0 / 4.5 / 9 / 13.5 (was world y = the camera ended up a floor down)
            float fy = p.y, camH = c.first ? at.eyeRel + .03f : c.height;
            var pos = new Vector3(x, fy + camH + bob * (c.first ? .5f : 1f), z);
            Vector3 look; var L = c.povLook;
            string ls = L as string;
            if (L is List<object> ll && ll.Count >= 2 && ll[0] is double) { var v = JsonExt.Vec(L).Value; if (ll.Count < 3) v.y = fy + 1.2f; look = v; }
            else if (ls == "her" || ls == c.pov) look = new Vector3(p.x, fy + at.h * .9f, p.z);
            else if (ls == "left" || ls == "right" || ls == "up" || ls == "down")
            {
                float sg = ls == "left" ? -1 : 1, side2 = ls == "left" || ls == "right" ? 3.2f * sg : 0;
                look = new Vector3(p.x + fx * 4 + rx * side2, fy + (ls == "up" ? 3.4f : ls == "down" ? .1f : .5f), p.z + fz * 4 + rz * side2);
            }
            else if (ls != null && ls != "ahead") { var g = NameTgt(ls, t); look = g.ok ? new Vector3(g.p.x, g.p.y + g.h * .6f, g.p.z) : new Vector3(p.x + fx * 4, fy + 1, p.z + fz * 4); }
            else if (c.first && c.body) look = new Vector3(x + fx * c.lookAhead, fy + (c.lookH ?? .45f), z + fz * c.lookAhead); // [pov body] down at her chest + hands, the room ahead
            else if (c.first) look = new Vector3(x + fx * 5, fy + (c.lookH ?? camH - .35f), z + fz * 5);   // ahead, a little down (her hands show)
            else look = new Vector3(p.x + fx * 5 + rx * c.side * .5f, fy + (c.lookH ?? 1.45f), p.z + fz * 5 + rz * c.side * .5f);
            return new CamPose { pos = pos, look = look, fov = c.fov > 0 ? c.fov : (c.body ? 80 : c.first ? 70 : 56), roll = c.roll, near = c.body ? c.nearClip : 0 };
        }

        // ---------------- camera motion on a shot (Polybox camAnim) ----------------
        // pan / tilt / zoom / push / pull / slide, plus orbit_left / orbit_right / crane_up / crane_down (from the shot codes).
        // Left / right are as seen on screen.
        void CamAnim(CamShot c, float t, ref CamPose R)
        {
            float k = EaseIO((t - c.T) / Mathf.Max(.1f, c.animD)) * c.animStr;
            var f = R.look - R.pos; float d = f.magnitude; if (d < 1e-4f) return;
            var fn = f / d;
            var right = Vector3.Cross(Vector3.up, fn); if (right.sqrMagnitude < 1e-6f) right = Vector3.right; right.Normalize(); // screen right
            var up = Vector3.Cross(fn, right).normalized;
            switch (c.animType)
            {
                case "pan_left": case "pan_right":
                    { float a = (c.animType == "pan_left" ? -1 : 1) * 20 * DEG * k; R.look = R.pos + (fn * Mathf.Cos(a) + right * Mathf.Sin(a)) * d; break; }
                case "tilt_up": case "tilt_down":
                    { float a = (c.animType == "tilt_up" ? 1 : -1) * 15 * DEG * k; R.look = R.pos + (fn * Mathf.Cos(a) + up * Mathf.Sin(a)) * d; break; }
                case "zoom_in": R.fov = Mathf.Max(6, R.fov * (1 - .3f * k)); break;
                case "zoom_out": R.fov = Mathf.Min(110, R.fov * (1 + .3f * k)); break;
                case "push_in": R.pos += f * .3f * k; break;
                case "pull_out": R.pos -= f * .3f * k; break;
                case "slide_left": case "slide_right":
                    { var m = right * ((c.animType == "slide_right" ? .3f : -.3f) * d * k); R.pos += m; R.look += m; break; }
                case "orbit_left": case "orbit_right":
                    { float a = (c.animType == "orbit_left" ? 1 : -1) * 28 * k; R.pos = R.look + Quaternion.AngleAxis(a, Vector3.up) * (R.pos - R.look); break; }
                case "crane_up": R.pos += Vector3.up * .35f * d * k; break;
                case "crane_down": R.pos -= Vector3.up * .25f * d * k; break;
            }
        }

        // ---------------- keep the view clear (Polybox shotPose _off search) ----------------
        readonly List<Bounds> blockers = new List<Bounds>();
        static readonly List<Bounds> noBlockers = new List<Bounds>();
        /// <summary>[scenes] furniture only counts in a room world (space / sea have none).</summary>
        List<Bounds> Blockers => dir.World != null && dir.World.IsRoom ? blockers : noBlockers;

        void CollectBlockers()
        {
            blockers.Clear();
            if (dir.World == null) return;
            foreach (var r in dir.World.GetComponentsInChildren<Renderer>(true))
            {
                if (!(r is MeshRenderer) || !r.enabled || r.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly) continue;
                var pw = r.GetComponentInParent<PolyWorld>(true); if (pw == null || pw is SceneWorld || !pw.IsRoom) continue; // [scenes] room furniture only
                var b = r.bounds; var s = b.size;
                if (s.y < .12f || b.max.y > 2.45f || b.min.y > 2.0f) continue;            // flat things (rug), walls, ceiling fixtures
                if (Mathf.Min(s.x, s.z) < .06f || Mathf.Max(s.x, s.z) < .3f || Mathf.Max(s.x, s.z) > 3f) continue; // posters, small props, floor
                blockers.Add(b);
            }
        }

        static bool InBlocker(Bounds b, float x, float z, float m) => x > b.min.x - m && x < b.max.x + m && z > b.min.z - m && z < b.max.z + m;

        void FindClearAngle(CamShot c)
        {
            c.offDone = true; c.off = 0; c.zk = 1;
            if (c.shot == "top") return;
            var ids = new HashSet<string>();
            if (c.target != null) ids.Add(c.target); if (c.targets != null) foreach (var x in c.targets) ids.Add(x); if (c.from != null) ids.Add(c.from);
            if (c.target == null && c.targets == null && !c.targetPoint.HasValue && dir.FirstCastId != null) ids.Add(dir.FirstCastId);
            var others = new List<string>();
            foreach (var id in dir.CastIds) if (!ids.Contains(id) && (dir.VisibleAt(id, c.T) || dir.VisibleAt(id, c.T + 1.5f))) others.Add(id);
            bool worldLos = dir.World != null && dir.World.HasCamBlockers && (c.los ?? losGlobal) == "hold";   // [cam exact] OPT-IN: plan around village / vault meshes
            if (others.Count == 0 && Blockers.Count == 0 && !worldLos) return;
            var P0 = ShotPoseRaw(c, c.T, 0, 1); float yaw0 = Mathf.Atan2(P0.pos.x - P0.look.x, P0.pos.z - P0.look.z);
            // the shot follows a moving subject: check the view at the start, the middle and the end of the shot
            float tEnd = c.endT > c.T + .2f ? Mathf.Min(c.endT, c.T + 8) : c.T;
            float[] times = tEnd > c.T ? new[] { c.T, (c.T + tEnd) * .5f, tEnd - .05f } : new[] { c.T };
            float[] zks = { 1, .72f, .5f, .34f };
            float[] offs = { 0, .55f, -.55f, 1.0f, -1.0f, WrapA(0 - yaw0), WrapA(Mathf.PI - yaw0), 1.5f, -1.5f, 2.2f, -2.2f };
            foreach (var zk in zks)
                foreach (var off in offs)
                {
                    bool blocked = false;
                    foreach (var tt in times)
                    {
                        if (blocked) break;
                        var Pt = ShotPoseRaw(c, tt, off, zk); var cp = KeepInside(Pt.pos);
                        // [cam exact] a house / fence / roof between the lens and the subject at any of start / middle / end
                        if (worldLos && dir.World.LosFraction(cp, Pt.subject ?? Pt.look) < .92f) { blocked = true; break; }
                        foreach (var b in Blockers)
                        {
                            if (blocked) break;
                            for (float u = 0; u <= .9f; u += .06f)
                            {
                                var q = Vector3.Lerp(cp, Pt.look, u);
                                if (q.y < b.max.y + (u == 0 ? .3f : 0) && InBlocker(b, q.x, q.z, u == 0 ? .45f : .1f)) { blocked = true; break; }
                            }
                        }
                    }
                    var P = ShotPoseRaw(c, c.T, off, zk); var cp0 = KeepInside(P.pos);
                    foreach (var o in others)
                        for (float dt = 0; dt <= 3 && !blocked; dt += .5f)
                        {
                            if (!dir.BodyAt(o, c.T + dt, out var p, out _, out _, out _, out _)) break;
                            float ax = cp0.x, az = cp0.z, bx = P.look.x - ax, bz = P.look.z - az, L2 = bx * bx + bz * bz; if (L2 < 1e-6f) L2 = 1;
                            float u = ((p.x - ax) * bx + (p.z - az) * bz) / L2; if (u < 0 || u > .97f) continue;
                            if (new Vector2(ax + bx * u - p.x, az + bz * u - p.z).magnitude < .75f) blocked = true;
                        }
                    if (!blocked) { c.off = off; c.zk = zk; return; }
                }
        }
    }
}
