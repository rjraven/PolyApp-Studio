// [anime cut] The automatic camera for PERFORMER casts (profile "perform": true = the Pinky Series VRoid dolls), measured
// from Uma Musume fan animation (gruntoro): the BODY carries most of the motion. Level shots, no handheld / drift; a shot
// held 3 s or longer gets a slow push-in (Uma style, ~7 % closer over the shot, only when the framing still holds), a face
// punch-in a small alternating dutch (4 deg): chest-up singles framed off-centre with look room, each speaker
// always seen from his own side of the line between them (shot / reverse never jumps the line), a cut on the speaker
// change in the pause BEFORE the line (up to 0.7 s early, never inside a line: captions / bubbles and the coach rule),
// the same speaker going on = hold (or a new size after ~2 s), waist-up while a "body" key holds a GESTURE (the hands read),
// a punch-in = a CUT to a close face shot on a punchy line (! or *emphasis*), now and then the other person's shoulder in
// the foreground. Measured target: ~3 s shots shrinking toward ~1 s when the lines get short.
// Script: "camera": {"style": "anime_cut"} (the default when the cast has a performer; NOT the rejected top-level "anime"
// look), "camera": {"auto": false} still turns every automatic shot off, and any camera written inside a line wins.
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public partial class CameraRig
    {
        bool animeCut;

        /// <summary>[anime cut] style "anime_cut", or no style written and the cast has a performer character.</summary>
        public static bool AnimeCutStyle(ScriptModel m, Director d)
        {
            var c = m?.raw?.O("camera");
            string st = c != null ? (c.S("style", null) ?? "").ToLowerInvariant() : "";
            if (st == "anime_cut") return true;
            if (st.Length > 0) return false;
            return d != null && d.AnyPerformCast;
        }

        /// <summary>[anime cut] the camera globals this style needs when the script did not set them: no handheld, no dutch,
        /// one held line-of-sight pull per shot (no per-frame snap-zoom).</summary>
        void AnimeCutDefaults(Dictionary<string, object> camCfg)
        {
            if (camCfg == null || !camCfg.Has("handheld")) handheld = 0f;
            if (camCfg == null || !camCfg.Has("dutch")) codeDutch = 0f;
            if (camCfg == null || !camCfg.Has("los")) { losGlobal = "hold"; GlbWorld.LosPerFrame = false; }
        }

        /// <summary>A punch-in line: an exclamation, or a short stressed line (scripts stress a word in most lines, so *emphasis*
        /// alone would make every other shot a face shot; the reference keeps the face for the climax).</summary>
        static bool PunchyLine(Line l)
        {
            string t = l.text ?? "";
            return t.Contains("!") || (t.Contains("*") && l.end - l.start <= 1.8f);
        }

        /// <summary>[anime cut] a locked single built from HER body (not the Noa proportions the shot codes assume: on the high-hipped
        /// VRoid dolls the codes' chest crop sat at the bust and centred her eyes): level camera a little under her eyes, normal
        /// lens (fov 30, VRoid rule: no long lens), eyes on the upper third (37 % from the top), placed off-centre with look room
        /// on the side she faces, 3/4 from her own side of the line. size 1 face, 2 chest-up, 3 waist-up, 4 full.</summary>
        CamShot AnimeSingle(string who, float T, float t0, int size, int side, ref int seq, float t1 = -1f, int variant = 0, bool lunge = false, float handDrop = 0f, float lungeM = 0f)
        {
            if (!dir.BodyAt(who, t0, out _, out _, out var eye, out var yaw, out var H)) return null;
            // [face] a speaker who TURNS inside her line (a turn-back on her first word) is framed on the facing she says most of
            // the line with, not the one she had at the cut (judge round 4: 31.1-33.4 s was the back of her head for the whole line)
            if (t1 > t0 + .3f && dir.BodyAt(who, Mathf.Lerp(t0, t1, .4f), out _, out _, out var eyeM, out var yawM, out _) && Mathf.Abs(Mathf.DeltaAngle(yaw, yawM)) > 25f)
            { eye = eyeM; yaw = yawM; }
            float hs = H / 1.7f;
            // a LUNGE shot is framed from her pose BEFORE the lunge (BodyAt already carries the part of it reached by t0)
            if (lunge)
            {
                float done = dir.PerformLungeEased(who, t0);
                if (Mathf.Abs(done) > 1e-3f)
                {
                    var hd = new Vector3(Mathf.Sin(yaw * Mathf.Deg2Rad), 0f, Mathf.Cos(yaw * Mathf.Deg2Rad));
                    eye -= hd * (.95f * done * hs) - Vector3.up * (.2f * Mathf.Abs(done) * hs);
                }
            }
            float hf = (size <= 1 ? .40f : size == 2 ? .62f : size == 3 ? .95f : 1.2f * H / hs) * hs;   // frame height (m) at her
            // the hands she ACTS with stay in the picture: the frame bottom ~8 cm under the lowest held home (a fold, a hand on her
            // chest), between chest-up and waist-up (judge: chest-up cropped her folded arms and hold_elbow)
            if (size == 2 && handDrop > 0f && !lunge) hf = Mathf.Clamp((handDrop + .04f * hs) / .65f, hf, .95f * hs);
            float fov0 = size >= 4 ? 34f : size <= 1 ? 26f : 30f;              // a face shot on a slightly longer (still normal) lens: the lens stays > .85 m away
            // angles from her facing: a close punch-in comes round toward the front (a new angle, not a cut to itself); 37 deg keeps
            // the other person's shoulder to about a third of the frame. The first angle with NOBODY between the lens and her face wins
            // (a person on that line covered her face in a close-up); talking faces stay within 45 deg of the lens. A LUNGE line is
            // framed from the front (bust shot), so the body comes AT the lens and grows into a close-up inside the locked shot.
            // A LUNGE comes at the one she faces: the lens sits just off HIS shoulder (18 / 22 / 14 deg), his back allowed as a big
            // foreground (up to 45 %), so her face grows straight at the lens (judge: at 40 deg she slid sideways and turned away)
            float[] angs = lunge ? new[] { 18f, 22f, 14f, 27f, 33f, 40f } : size <= 1 ? new[] { 33f, 40f, 27f, 16f } : size == 2 ? new[] { 37f, 44f, 29f, 52f } : new[] { 44f, 37f, 52f, 30f };   // wider shots: the foreground person grows, so start further round
            float fgMax = lunge ? .45f : .3f;
            // the same speaker again: start somewhere else in the list (judge: "3R 52" three times). The LAST angle of each list
            // (52 deg: his face near profile; 16: flat front) stays last - rotated to the front it made 3 of Pinky's 4 singles
            // profiles (judge round 10: "his apology in profile")
            if (variant > 0 && angs.Length > 2 && !lunge)
            {
                int m = angs.Length - 1; var rot = new float[angs.Length];
                for (int i = 0; i < m; i++) rot[i] = angs[(i + variant) % m];
                rot[m] = angs[m]; angs = rot;
            }
            bool lookDownAt = false;
            foreach (var oid in dir.CastIds)
                if (oid != who && dir.VisibleAt(oid, t0) && dir.BodyAt(oid, t0, out _, out _, out var oEye, out _, out _) && oEye.y < eye.y - .10f * hs) { lookDownAt = true; break; }
            CamShot best = null; float bestScore = -1f; bool passed = false; int sq = seq;   // (a local function cannot use the ref)
            float tm = t1 > t0 ? Mathf.Min(t1, t0 + 1.5f) : t0;
            bool Try(float ang, float fov, float room)
            {
                float d = hf * .5f / Mathf.Tan(fov * .5f * Mathf.Deg2Rad);
                float az = (yaw + side * ang) * Mathf.Deg2Rad;
                var away = new Vector3(Mathf.Sin(az), 0f, Mathf.Cos(az));      // from her toward the lens
                var camR = Vector3.Cross(Vector3.up, -away).normalized;         // the lens' right
                // eyes on the upper third (~35 % from the top). The analytic eye (hips + eye height measured in the bind pose) sits
                // ~4 cm above the real eyes of the standing VRoid dolls (their stand rig curves the spine): measured on frames
                // (eyes at 47-57 % from the top with the first numbers)
                var look = eye - Vector3.up * (.15f * hf + .04f * hs);
                look += camR * (side * room * hf * aspect);                     // look room on the side she faces (the other one's shoulder fills it)
                // a LUNGE is framed on her END pose: the lens looks at where her eyes ARRIVE (her face's travel along her facing, the
                // drop of the lean) from the distance where her face, forehead to chin, fills the frame - an anime close-up. She
                // starts smaller and off-centre and comes INTO the centre. Measured on Test 3 (lunge .3): the eyes came 34 cm and
                // dropped ~8 cm; framed on her start pose she slid out of the frame's bottom-right corner, only her hair left.
                if (lunge && lungeM > 0f)
                {
                    float trav = (.95f * lungeM + .05f) * hs;
                    var fdir = new Vector3(Mathf.Sin(yaw * Mathf.Deg2Rad), 0f, Mathf.Cos(yaw * Mathf.Deg2Rad));
                    // (the eyes a little higher at the end: in the middle her mouth sat under the caption; higher (.08) cut her forehead; a
                    // farther lens (.32 x height) put HIS shoulder over half the opening frame)
                    // (a bigger lunge - .45 in Test 3, judge round 6: "the face grows 1.5x, the reference 2.35x" - starts higher in the
                    // frame: the frame grows a little with it and the drop is .2 x the lunge, so her forehead stays in at the start;
                    // the face still doubles: (d + travel) / d ~ 2)
                    // (round 11: the arrival eye sat on the frame centre and the real end pose lands ~3 cm lower: her mouth and chin
                    // ended under the caption (measured eyes at 43 % from the bottom). The aim now sits 9 % of the end frame under
                    // the arrival eyes, so they end a little above the centre; the start frame moves up the same 2-3 cm)
                    float fhL = (.26f + .15f * Mathf.Max(0f, lungeM - .3f)) * hs;
                    look = eye + fdir * trav - Vector3.up * ((.2f * lungeM + .05f) * hs + .09f * fhL);
                    d = fhL * .5f / Mathf.Tan(fov * .5f * Mathf.Deg2Rad);
                }
                var pos = look + away * d;
                // a speaker who looks DOWN at the other one (eyes 10 cm+ higher): the lens at his eye height, tipped a little down
                // onto the same framing - from under his eyes he seemed to look over her head (judge round 12: Pinky's mask tipped
                // back in every single)
                if (!lunge && lookDownAt) pos.y = Mathf.Max(pos.y, eye.y - .01f * hs);
                float clear = Mathf.Min(PeopleClear(who, pos, t0), PeopleClear(who, pos, tm));
                float fg = Mathf.Max(ForegroundFrac(who, pos, look, fov, t0), ForegroundFrac(who, pos, look, fov, tm));
                // nobody's HANDS over her face for the whole line either (judge round 3: the listener's raised hands crossed the
                // speaker's face in her shot) - sampled every .25 s from the body keys
                float hclr = HandsClear(who, pos, t0, t1 > t0 ? t1 : t0 + 1f);
                // her FACE toward the lens over the line (from a third of the way in: a turn on the first word is allowed): over
                // ~70 deg the shot is her ear / the back of her head
                // (a face punch-in from the cut itself: judge round 5, 31.1 s opened on the back of her head for .35 s)
                float faceOff = FaceAway(who, pos, size <= 1 || t1 <= t0 + .3f ? t0 : Mathf.Lerp(t0, t1, .33f), t1 > t0 ? t1 : t0 + 1f);
                // [eyeline] a look AWAY (at a point) never goes into the lens: at least 25 deg off it over the shot (judge round 13: her
                // look-away in the face punch-in sat on the lens axis and read as a stare at the viewer)
                float gaze = 180f;
                for (int gi = 0; gi < 3; gi++)
                {
                    float tg = Mathf.Lerp(t0, t1 > t0 ? Mathf.Min(t1, t0 + 2f) : t0 + 1f, gi * .5f);
                    if (dir.LookPointTargetAt(who, tg, out var lpT) && dir.BodyAt(who, tg, out _, out _, out var eG, out _, out _))
                        gaze = Mathf.Min(gaze, Vector3.Angle(lpT - eG, pos - eG));
                }
                // a foreground shoulder is wanted, but no more than ~30 % of the frame width (owner rule), and nobody over her face
                clampSubject = null; float off = Vector3.Distance(KeepInside(pos), pos);   // a lens the wall clamp moves comes out turned / wide
                // [hands meet] the foreground person's hands stay >= 8 % of the frame width off hers on screen (no "handshake")
                float meet = HandsMeet(who, pos, look, fov, t0, t1 > t0 ? t1 : t0 + 1f);
                bool ok = clear >= .2f * hs && hclr >= .1f * hs && fg <= fgMax && off < .04f && faceOff <= 70f && gaze >= 25f && meet >= .08f;
                float score = Mathf.Min(1f, clear / (.2f * hs)) + Mathf.Min(1f, hclr / (.1f * hs)) + Mathf.Min(1f, fgMax / Mathf.Max(fg, 1e-3f)) + Mathf.Clamp01((110f - faceOff) / 40f) + Mathf.Clamp01(gaze / 25f) + Mathf.Clamp01(meet / .08f) + (ok ? 1f : 0f);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = new CamShot { T = T, shot = "free", target = who, pos = pos, look = new List<object> { (double)look.x, (double)look.y, (double)look.z }, fov = fov, auto = true, animType = null, drift = false, transition = "cut", recipe = $"anime_cut {who} single {size}{(side > 0 ? "R" : "L")} {ang:0} fg{fg * 100f:0}{(fov != fov0 ? $" fov{fov:0}" : "")}{(lunge ? " lunge" : "")}", seq = sq };
                }
                return ok;
            }
            foreach (var ang in angs) if (Try(ang, fov0, .08f)) { passed = true; break; }
            // nothing passed (the other one's shoulder / hair over 30 %: judge measured fg 35-40 % on 4 of 6 singles): no look room,
            // a slightly longer lens (still normal, fov 24) and two angles further round toward her front
            // (a lunge never goes round to 60 deg - her face slid out of the frame there - it tries the wider bust angles once more on
            // a slightly longer lens: a big lunge ends close to him, so the lens has to sit beside his head, not behind it)
            if (!passed)
                foreach (var ang in lunge ? new List<float> { 33f, 40f, 46f } : new List<float>(angs) { 60f, 66f })
                    if (Try(ang, lunge ? 26f : Mathf.Max(24f, fov0 - 6f), 0f)) { passed = true; break; }
            if (best != null) seq++;
            return best;
        }

        /// <summary>How far (m) the nearest OTHER person's head / chest is from the line between the lens and `who`'s eyes
        /// (99 = nobody on it). A foreground shoulder at the frame edge is wanted; a head on that line covers her face.</summary>
        float PeopleClear(string who, Vector3 cam, float t)
        {
            if (!dir.BodyAt(who, t, out _, out _, out var eye, out _, out _)) return 99f;
            float best = 99f; Vector3 seg = eye - cam; float L2 = seg.sqrMagnitude; if (L2 < 1e-6f) return 99f;
            foreach (var id in dir.CastIds)
            {
                if (id == who || !dir.VisibleAt(id, t) || !dir.BodyAt(id, t, out _, out var hp, out var oe, out _, out _)) continue;
                foreach (var p in new[] { oe, Vector3.Lerp(oe, hp, .4f) })
                {
                    float u = Vector3.Dot(p - cam, seg) / L2; if (u < .03f || u > .97f) continue;
                    best = Mathf.Min(best, Vector3.Distance(p, cam + seg * u));
                }
            }
            return best;
        }

        /// <summary>How far (m) the OTHER performers' hands come to the line between the lens and `who`'s eyes over [t0, t1]
        /// (99 = never near). Sampled every .25 s (at most 24 samples) from the body keys.</summary>
        float HandsClear(string who, Vector3 cam, float t0, float t1)
        {
            float best = 99f; var hw = new Vector3[2];
            int n = Mathf.Clamp(Mathf.CeilToInt((t1 - t0) / .25f), 1, 24);
            for (int k = 0; k <= n; k++)
            {
                float t = Mathf.Lerp(t0, t1, k / (float)n);
                if (!dir.BodyAt(who, t, out _, out _, out var eye, out _, out _)) continue;
                Vector3 seg = eye - cam; float L2 = seg.sqrMagnitude; if (L2 < 1e-6f) continue;
                foreach (var id in dir.CastIds)
                {
                    if (id == who || !dir.VisibleAt(id, t) || !dir.PerformHandSpots(id, t, hw)) continue;
                    foreach (var p in hw)
                    {
                        float u = Vector3.Dot(p - cam, seg) / L2; if (u < .03f || u > .97f) continue;
                        best = Mathf.Min(best, Vector3.Distance(p, cam + seg * u));
                    }
                }
            }
            return best;
        }

        /// <summary>[hands meet] the smallest on-screen distance (fraction of the frame width) between a hand of `who` and a hand of
        /// anyone IN FRONT of her (the dirty-single foreground) over [t0, t1], both inside the frame (every .25 s; 9 = none). Judge
        /// round 13: her foreground forearm met his palm_up hand on screen (65 cm apart in 3D) and read as a handshake.</summary>
        float HandsMeet(string who, Vector3 cam, Vector3 look, float fov, float t0, float t1)
        {
            float best = 9f; var hs = new Vector3[2]; var ho = new Vector3[2];
            Vector3 fwd = (look - cam).normalized, right = Vector3.Cross(Vector3.up, fwd).normalized, up = Vector3.Cross(fwd, right);
            float th = Mathf.Tan(fov * .5f * Mathf.Deg2Rad), tw = th * aspect;
            bool InFrame(Vector3 p, out Vector2 s)
            {
                var d = p - cam; float z = Vector3.Dot(d, fwd); s = default; if (z < .05f) return false;
                s = new Vector2(Vector3.Dot(d, right) / z / tw, Vector3.Dot(d, up) / z / th);
                return Mathf.Abs(s.x) <= 1f && Mathf.Abs(s.y) <= 1f;
            }
            int n = Mathf.Clamp(Mathf.CeilToInt((t1 - t0) / .25f), 1, 24);
            for (int k = 0; k <= n; k++)
            {
                float t = Mathf.Lerp(t0, t1, k / (float)n);
                if (!dir.PerformHandSpots(who, t, hs)) continue;
                foreach (var id in dir.CastIds)
                {
                    if (id == who || !dir.VisibleAt(id, t) || !dir.PerformHandSpots(id, t, ho)) continue;
                    foreach (var a in hs)
                    {
                        if (!InFrame(a, out var sa)) continue;
                        foreach (var b in ho)
                        {
                            if (!InFrame(b, out var sb) || Vector3.Dot(b - cam, fwd) > Vector3.Dot(a - cam, fwd)) continue;   // only a hand in FRONT of hers
                            float dx = (sa.x - sb.x) * .5f, dy = (sa.y - sb.y) * .5f / aspect;
                            best = Mathf.Min(best, Mathf.Sqrt(dx * dx + dy * dy));
                        }
                    }
                }
            }
            return best;
        }

        /// <summary>The largest angle (deg) between `who`'s facing and the direction to the lens over [t0, t1] (every .25 s).</summary>
        float FaceAway(string who, Vector3 cam, float t0, float t1)
        {
            float worst = 0f; int n = Mathf.Clamp(Mathf.CeilToInt((t1 - t0) / .25f), 1, 24);
            for (int k = 0; k <= n; k++)
            {
                float t = Mathf.Lerp(t0, t1, k / (float)n);
                if (!dir.BodyAt(who, t, out _, out _, out var e, out var yw, out _)) continue;
                Vector3 toCam = Vector3.ProjectOnPlane(cam - e, Vector3.up); if (toCam.sqrMagnitude < 1e-6f) continue;
                float yr = yw * Mathf.Deg2Rad; var fw = new Vector3(Mathf.Sin(yr), 0f, Mathf.Cos(yr));
                worst = Mathf.Max(worst, Vector3.Angle(fw, toCam));
            }
            return worst;
        }

        /// <summary>[anime cut] Uma-style slow push-in on long holds (owner decision): every automatic single that holds 3 s or
        /// longer creeps ~7 % closer over the shot - kept only if the framing still passes with it (a push-in can bring a
        /// shoulder over the face or crop the head). A lunge shot stays locked (the body comes at the lens), a reaction too.</summary>
        void AnimePushIns()
        {
            var all = new List<CamShot>(shots); all.Sort((a, b) => a.T.CompareTo(b.T));
            for (int i = 0; i < all.Count; i++)
            {
                var c = all[i];
                if (!c.auto || c.shot != "free" || c.animType != null || c.recipe == null || !c.recipe.StartsWith("anime_cut") || c.recipe.Contains("two-shot")
                    || c.recipe.Contains("(reaction)") || c.recipe.Contains("(opening)") || c.recipe.Contains("lunge")) continue;
                float end = i + 1 < all.Count ? all[i + 1].T : dir.Duration;
                if (end - c.T < 3f) continue;
                c.animType = "push_in"; c.animStr = .25f; c.animDur = 0f;
                if (ShotBad(c, c.T + .05f, end, c.target, true, out _) > 0) { c.animType = null; c.animStr = 1f; continue; }
                c.recipe += " +push";
            }
        }

        /// <summary>[anime cut] a locked, level full TWO-shot of `a` and `b` from the side of the line of action (side = a's
        /// single side, so the cut-ins that follow never jump the line): both in frame with room, eyes on the upper third.</summary>
        CamShot AnimeTwo(string a, string b, float t, int side, ref int seq, float size = 1.25f)
        {
            if (!dir.BodyAt(a, t, out _, out _, out var ea, out _, out var Ha) || !dir.BodyAt(b, t, out _, out _, out var eb, out _, out var Hb)) return null;
            Vector3 line = Vector3.ProjectOnPlane(eb - ea, Vector3.up); float sep = line.magnitude; if (sep < .2f) return null;
            Vector3 perp = Vector3.Cross(Vector3.up, line / sep) * side;       // side +1 = the right of a's facing (as AnimeSingle)
            float H = Mathf.Max(Ha, Hb), hs = H / 1.7f, fov = 34f;
            float hf = Mathf.Max(size * H, (sep + 1.1f * hs) / aspect);      // size: frame height in body heights (1.25 full, ~.9 knees up)
            float d = hf * .5f / Mathf.Tan(fov * .5f * Mathf.Deg2Rad);
            Vector3 mid = .5f * (ea + eb), look = mid - Vector3.up * (.15f * hf + .04f * hs);
            // square to the line between them: both faces in profile, nobody's back to the lens
            Vector3 away = perp.normalized;
            var pos = look + away * d;
            return new CamShot { T = 0f, shot = "free", target = b, pos = pos, look = new List<object> { (double)look.x, (double)look.y, (double)look.z }, fov = fov, auto = true, animType = null, drift = false, transition = "cut", recipe = $"anime_cut {a}+{b} two-shot", seq = seq++ };
        }

        /// <summary>How much of the frame WIDTH (0..1, from the nearer edge) the nearest other person covers in a shot from
        /// `cam` looking at `look` (a shoulder / back in the foreground; the owner rule keeps it to about a third).</summary>
        float ForegroundFrac(string who, Vector3 cam, Vector3 look, float fov, float t)
        {
            Vector3 fwd = (look - cam).normalized, right = Vector3.Cross(Vector3.up, fwd).normalized;
            float tanH = Mathf.Tan(fov * .5f * Mathf.Deg2Rad) * aspect;   // fov is vertical
            float worst = 0f;
            foreach (var id in dir.CastIds)
            {
                if (id == who || !dir.VisibleAt(id, t) || !dir.BodyAt(id, t, out _, out var hp, out var oe, out _, out var oh)) continue;
                for (int pi = 0; pi < 2; pi++)
                {
                    Vector3 p = pi == 0 ? Vector3.Lerp(oe, hp, .4f) : oe;
                    float z = Vector3.Dot(p - cam, fwd); if (z < .05f) continue;
                    float x = Vector3.Dot(p - cam, right) / (z * tanH);           // -1..1 across the frame
                    float hw = (pi == 0 ? .19f : .12f) * (oh / 1.7f) / (z * tanH); // half the shoulder (hair included) / head width
                    float inner = Mathf.Abs(x) - hw;                               // the body's inner edge
                    if (inner >= 1f) continue;
                    worst = Mathf.Max(worst, Mathf.Clamp01((1f - inner) / 2f));
                }
            }
            return worst;
        }

        CamShot AnimeShot(string who, string other, float T, int size, int side, bool ots, ref int seq)
        {
            if (ots)
                return new CamShot { T = T, shot = "over_shoulder", target = who, from = other, auto = true, animType = null, drift = false, transition = "cut", recipe = $"anime_cut {who} over {other}", seq = seq++ };
            string code = (side > 0 ? "SQL" : "SQR") + size + " - LEVEL";
            var s = new CamShot { T = T, shot = "code", target = who, auto = true, animType = null, drift = false, transition = "cut", recipe = $"anime_cut {who} {code}", seq = seq++ };
            s.code = CameraCodes.Parse(code); s.targets = new List<string> { who }; s.angle = null;
            return s;
        }

        /// <summary>[anime cut] one locked shot per speaker change (see the file header).</summary>
        void AutoDirectAnime(ScriptModel m, ref int seqRef)
        {
            if (m.lines.Count == 0 || dir.FirstCastId == null) return;
            int seq = seqRef;
            var script = new List<CamShot>(shots);
            bool Covered(Line l)
            {
                if (camOpts.Count > 0 && !AutoAt(l.start)) return true;
                foreach (var s in script)
                {
                    if (s.T >= l.start - .6f && s.T <= l.end - .25f) return true;
                    if (s.dur > 0 && s.T <= l.start && s.T + s.dur > l.start) return true;
                }
                foreach (var f in focusEvs) if (f.T >= l.start - .3f && f.T <= l.end - .25f) return true;
                return false;
            }
            // each speaker keeps his side of the line of action: the first speaker is seen 3/4 from one side, the second from
            // the mirrored side (both cameras end up on the same side of the line between them)
            var sideOf = new Dictionary<string, int>(); int nextSide = 1;
            int Side(string w) { if (!sideOf.TryGetValue(w, out var sd)) { sd = nextSide; nextSide = -nextSide; sideOf[w] = sd; } return sd; }

            string prevWho = null; float prevT = -99f, lastReactT = -99f; int prevSize = 0, count = 0, dutchSignA = 1;
            var lastSizeOf = new Dictionary<string, int>(); var shotsOf = new Dictionary<string, int>();
            bool scriptOpens = false; foreach (var s in script) if (s.T <= .05f) scriptOpens = true;
            for (int i = 0; i < m.lines.Count; i++)
            {
                var l = m.lines[i];
                string who = dir.HasCast(l.who) ? l.who : dir.FirstCastId;
                if (Covered(l) || !dir.VisibleAt(who, l.start + .1f)) { prevWho = null; continue; }
                // the cut: in the pause before the line (the next speaker is seen a beat before she talks), never inside the last line
                float T;
                if (i == 0 && l.start >= 2.5f && !scriptOpens)
                {
                    // a scene that opens on movement (a walk-in) before anyone talks: a wide tracking shot first, the single
                    // comes a beat before the first line (one held shot for the whole opening would run too long)
                    // locked on where she will stand when she speaks: a walker walks INTO the frame (the reference opens that way);
                    // a tracking shot code only when that does not frame
                    // free locked shots first (normal lens; the codes' full shot came out at fov 48), both sides, full then
                    // waist-up; a code only when none of them frames
                    CamShot op = null; int sd0 = Side(who);
                    // two people meeting: an establishing TWO-shot from the side of the line both singles use (the reference
                    // opens wide, then cuts in); one person: a full single on her arrival spot
                    string oth = OtherNear(who, Mathf.Max(.1f, l.start - .1f));
                    if (oth != null)
                    {
                        // the two-shot must FIT in the room: a camera the wall clamp moves comes out turned and on a wide lens
                        // (judge: Alicia seen 3/4 from behind). Full, then knees-up, on this side of the line, then the same on the
                        // other side - then both people's singles move to that side too (the line is never jumped)
                        foreach (var (sz2, sg2) in new[] { (1.25f, 1), (.95f, 1), (1.25f, -1), (.95f, -1), (.8f, 1), (.8f, -1) })
                        {
                            var c2 = AnimeTwo(who, oth, Mathf.Max(.1f, l.start - .1f), sd0 * sg2, ref seq, sz2);
                            if (c2 == null) continue;
                            clampSubject = null; Vector3 cp2 = c2.pos ?? Vector3.zero; float off = Vector3.Distance(KeepInside(cp2), cp2);
                            int nb2 = off > .04f ? 99 : ShotBad(c2, Mathf.Max(0f, l.start - 1.2f), l.start, who, false, out var why2);
                            if (debugCam) dir.Warnings.Add($"anime_cut opening {c2.recipe} size {sz2:0.00} side {sd0 * sg2}: {(off > .04f ? $"clamped {off:0.00} m" : nb2 == 0 ? "ok" : "bad")}");
                            if (nb2 != 0) continue;
                            c2.recipe += sz2 < 1f ? " knees-up" : "";
                            op = c2;
                            if (sg2 < 0) { sideOf[who] = -sd0; sideOf[oth] = sd0; sd0 = -sd0; }
                            break;
                        }
                    }
                    if (op == null)
                    foreach (var (sz, sg) in new[] { (4, 1), (4, -1), (3, 1), (3, -1) })
                    {
                        var c = AnimeSingle(who, 0f, Mathf.Max(.1f, l.start - .1f), sz, sd0 * sg, ref seq, l.start);
                        if (c == null) continue;
                        int nb = ShotBad(c, Mathf.Max(0f, l.start - 1.2f), l.start, who, false, out var why);
                        if (debugCam) dir.Warnings.Add($"anime_cut opening {c.recipe}: {(nb == 0 ? "ok" : why)}");
                        if (nb == 0) { op = c; break; }
                    }
                    if (op == null) op = AnimeShot(who, null, 0f, 4, sd0, false, ref seq);
                    if (op.shot != "free" && ShotBad(op, 0f, l.start, who, false, out _) > 0) op = AnimeShot(who, null, 0f, 3, sd0, false, ref seq);
                    op.recipe += " (opening)"; shots.Add(op); count++;
                    T = Mathf.Max(.8f, l.start - .6f);
                }
                else if (i == 0) T = l.start < 1f || !scriptOpens ? 0f : Mathf.Max(0f, l.start - .6f);
                else
                {
                    float gap = l.start - m.lines[i - 1].end;
                    // after a REACTION shot the speaker's next cut comes at most .35 s before her line (not .7): the reaction keeps its
                    // time (the climax: "W-what?!" -> his recoil -> "Don't say stuff like that!", ~1 s shots as in the reference)
                    float lead = lastReactT == m.lines[i - 1].end ? .35f : .7f;
                    // never under the previous speaker's caption (it fades out ~.3 s after the line: judge round 6 saw "I know." on her
                    // face for .24 s after the cut), but never inside this line either
                    T = Mathf.Min(l.start, Mathf.Max(m.lines[i - 1].end + .32f, l.start - Mathf.Clamp(gap - .1f, .05f, lead)));
                    // a short line's shot keeps at least 1.4 s (the cut comes later, at the latest on this line's start): judge round 11,
                    // the one-word refusal "...No." got .83 s. Not after a reaction shot (the climax keeps its ~1 s shots)
                    if (lastReactT != m.lines[i - 1].end && i > 0) T = Mathf.Max(T, Mathf.Min(l.start, prevT + 1.4f));
                }
                bool same = who == prevWho;
                if (same && T - prevT < 2.2f) continue;   // the same speaker goes straight on: hold the shot
                bool gesture = dir.PerformGestureIn(who, l.start - .25f, l.end);
                // a punchy line (! or a short stressed one) wins over a held gesture (judge: no face shot in 25 s, the climax fist
                // always went waist-up); a LUNGE line is a front bust shot the body grows into; a speaker who had a waist-up last
                // time gets chest-up now (the same setup three times read as one camera)
                float lungeAmt = dir.PerformLungeIn(who, l.start - .5f, l.end);
                bool lungeLine = lungeAmt > .08f;
                bool punch = count >= 2 && prevSize != 1 && PunchyLine(l);
                lastSizeOf.TryGetValue(who, out int mySize);
                int size = lungeLine ? 2 : punch ? 1 : gesture ? (mySize == 3 ? 2 : 3) : same ? (prevSize == 2 ? 3 : 2) : 2;
                string other = OtherNear(who, T);
                // no over_shoulder CODE shot: the free single already carries the other one's shoulder (dirty single), and the
                // code put the listener's back over the whole speaker (Test 2 at 7.5 s: Alicia hidden behind Pinky)
                bool ots = false;
                int side = Side(who);
                var cand = new List<CamShot>();
                // first choice: a locked single built from her own body (a walking speaker gets a tracking shot code instead)
                float t0 = Mathf.Max(T, l.start) + .2f;
                shotsOf.TryGetValue(who, out int nMine);
                if (!ots && !dir.WalkingAt(who, t0) && !dir.WalkingAt(who, Mathf.Min(l.end, t0 + 1.5f)))
                { var fs = AnimeSingle(who, T, t0, size, side, ref seq, l.end, nMine, lungeLine, dir.PerformHandDropIn(who, l.start - .25f, l.end), lungeLine ? lungeAmt : 0f); if (fs != null) cand.Add(fs); }
                if (size == 1 && !dir.WalkingAt(who, t0))   // a face shot that does not hold: a free chest-up single (waist-up when the line
                {                                           // has a gesture: judge round 6, hands_up was cut by the frame edge), never a code first
                    var f2 = AnimeSingle(who, T, t0, gesture ? 3 : 2, side, ref seq, l.end, nMine, false, dir.PerformHandDropIn(who, l.start - .25f, l.end)); if (f2 != null) cand.Add(f2);
                }
                cand.Add(AnimeShot(who, other, T, size, side, ots, ref seq));
                // fallbacks when the framing does not hold (furniture, face turned away, too close): wider, no foreground, other side
                if (ots) cand.Add(AnimeShot(who, other, T, size, side, false, ref seq));
                if (size < 3) cand.Add(AnimeShot(who, other, T, size + 1, side, false, ref seq));
                cand.Add(AnimeShot(who, other, T, Mathf.Min(size + 1, 3), -side, false, ref seq));
                cand.Add(AnimeShot(who, other, T, 4, side, false, ref seq));
                CamShot best = null; int bestBad = int.MaxValue;
                // a speaker who turns on her first words (a turn-back): the framing is judged from a third of the line on, when she
                // faces the way the single was built for (from the cut it read "camera behind her" and a side-on code shot won)
                float tJudge = T;
                if (dir.BodyAt(who, t0, out _, out _, out _, out var yA, out _) && dir.BodyAt(who, Mathf.Lerp(t0, l.end, .4f), out _, out _, out _, out var yB, out _)
                    && Mathf.Abs(Mathf.DeltaAngle(yA, yB)) > 25f) tJudge = Mathf.Lerp(Mathf.Max(T, l.start), l.end, .33f);
                foreach (var c in cand)
                {
                    int nb = ShotBad(c, tJudge, l.end, who, true, out var why);
                    if (debugCam) dir.Warnings.Add($"anime_cut {T:0.00} {c.recipe}: {(nb == 0 ? "ok" : why)}");
                    if (nb < bestBad) { bestBad = nb; best = c; }
                    if (nb == 0) break;
                }
                if (best == null) continue;
                if (best != cand[0]) best.recipe += " (fallback)";
                // a face punch-in on a punchy line gets a small dutch, the sign alternating (owner decision: Uma-style camera)
                if (punch && size == 1 && best.shot == "free" && best == cand[0]) { best.roll = 4f * dutchSignA; dutchSignA = -dutchSignA; best.recipe += " dutch"; }
                shots.Add(best);
                prevWho = who; prevT = T; prevSize = size; count++;
                lastSizeOf[who] = size; shotsOf[who] = nMine + 1;
                // the listener's REACTION (file 10 "cut to the listener on the emotional word", made to fit "no cut inside a
                // spoken line"): after an emotional line (! / ? / a short stressed one) the listener ACTS on (a body key from the
                // line to .8 s after it), or after one of the last two lines (the climax), CUT to the listener in the pause after
                // the line. To land the reaction ON a word, the script ends the line at that word and leaves the pause (>= 2 s when
                // the same speaker goes on). At most one reaction per 3 s; never inside a line (judge: the last shot ran 4.7 s
                // and Pinky's reaction to "Idiot" was never seen; the reference's shots drop to ~1 s there).
                bool last2 = i >= m.lines.Count - 2;
                // (a line that TRAILS OFF ("the smartest...") is a beat for the listener too: judge round 6, her shock at "smartest"
                // happened inside his shot)
                bool emo = other != null && (PunchyLine(l) || (l.text ?? "").Contains("?") || (l.text ?? "").TrimEnd().EndsWith("...")) && dir.PerformKeyIn(other, l.start, l.end + .8f);
                if ((last2 || emo) && other != null && l.end - lastReactT >= 3f)   // (3 s apart: the climax has two, ~1 s shots as in the reference)
                {
                    float nextT = i + 1 < m.lines.Count ? m.lines[i + 1].start : m.duration;
                    bool goesOn = i + 1 < m.lines.Count && m.lines[i + 1].who == who;
                    float tr0 = l.end + .45f;   // after the caption has gone (judge: "...Idiot." still on screen at the cut)
                    float gapN = nextT - l.end;
                    // the next line's own cut comes up to .7 s before it: a reaction needs ~.8 s of its own in front of that
                    // (the same speaker going on: 1.45 s of pause = a ~.65 s reaction, her next cut .35 s before her line)
                    bool room = last2 && !goesOn ? gapN >= 1.0f : goesOn ? gapN >= 1.45f : gapN >= 1.95f;
                    if (room && dir.VisibleAt(other, tr0 + .2f) && !dir.WalkingAt(other, tr0 + .2f))
                    {
                        bool coveredR = false; foreach (var s in script) if (s.T >= l.end - .2f && s.T <= tr0 + .9f) coveredR = true;   // a written shot right there wins
                        string whyR = "covered / none"; CamShot rs = null;
                        // chest-up, else waist-up (a nod / shrug can crop the head of a close one); waist-up FIRST when the listener reacts
                        // with his hands or shoulders (judge round 13: his hip hand and shrug fell outside the chest-up reaction shot)
                        bool bodyR = dir.PerformBodyActsIn(other, l.end - .3f, tr0 + 1.2f);
                        foreach (int szR in bodyR ? new[] { 3, 2 } : new[] { 2, 3 })
                        {
                            var cR = coveredR ? null : AnimeSingle(other, tr0, tr0 + .2f, szR, Side(other), ref seq, Mathf.Min(nextT, tr0 + 1.5f), shotsOf.TryGetValue(other, out int nO) ? nO : 0);
                            // (the waist-up first only on a normal angle: from the fallback pass it came round to 66 deg = his mask in profile)
                            if (bodyR && szR == 3 && cR != null && cR.recipe.Contains(" fov")) continue;
                            if (cR != null && ShotBad(cR, tr0, Mathf.Min(nextT, tr0 + 1.5f), other, true, out whyR) == 0) { rs = cR; break; }
                        }
                        if (rs != null)
                        {
                            rs.recipe += " (reaction)"; shots.Add(rs); lastReactT = l.end;
                            prevWho = other; prevT = tr0; prevSize = 2; count++; lastSizeOf[other] = 2; shotsOf[other] = (shotsOf.TryGetValue(other, out int n2) ? n2 : 0) + 1;
                        }
                        else if (debugCam) dir.Warnings.Add($"anime_cut reaction {other} at {tr0:0.00}: {whyR}");
                    }
                }
            }
            AnimePushIns();
            seqRef = seq;
        }
    }
}
