// The automatic "living camera": every narration line the script did not shoot itself gets its own angle, the way
// Polybox scripts are directed (the polybox-living-camera style): half-body / face shots from varied angles (3/4 left and
// right, straight on, low angle, high angle, side, slow orbit, over-the-shoulder with two people), never the same angle twice
// in a row, the side alternates, a slow push-in (or slide / orbit) while she talks, a second angle on long lines, an eased
// pull-back between lines, a dutch tilt on punchy lines (! ? *emphasis*) and a whip pan now and then.
// Deterministic: choices are hashed from the line text + index, so preview and export always agree.
// Turn it off with "camera": {"auto": false}; any camera entry inside a line's time keeps that line manual.
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public partial class CameraRig
    {
        class Recipe
        {
            public string name, shot, anim, code; public float angle, zoom = 1, str = .5f; public int side; public bool special, ots;
        }

        // talking-head coverage only (half-body / face): Polybox shots + Polybox shot codes for the high / low / side angles,
        // because codes solve the framing from the body (head never cropped, no full body) even from above or below
        static readonly Recipe[] RECIPES =
        {
            new Recipe { name = "closeup 3/4 left", shot = "closeup", angle = -25, anim = "push_in", side = -1 },
            new Recipe { name = "face right", shot = "face", angle = 20, anim = "push_in", side = 1 },
            new Recipe { name = "3/4 right slide", shot = "closeup", angle = 35, anim = "slide_right", str = .2f, side = 1 },
            new Recipe { name = "face left", shot = "face", angle = -15, anim = "push_in", side = -1 },
            new Recipe { name = "low angle", shot = "code", code = "SQR3 - L1 PUSH SLOW", side = -1, special = true },
            new Recipe { name = "side view", shot = "code", code = "SSSL3 PUSH SLOW", side = 1, special = true },
            new Recipe { name = "high angle", shot = "code", code = "SQL3 - H2 PUSH SLOW", side = 1, special = true },
            new Recipe { name = "front closeup", shot = "closeup", angle = 4, zoom = .9f, anim = "push_in", side = 0 },
            new Recipe { name = "orbit left", shot = "closeup", angle = -10, anim = "orbit_left", side = -1, special = true },
            new Recipe { name = "face 3/4 right", shot = "face", angle = 35, anim = "pull_out", side = 1 },
            new Recipe { name = "low angle right", shot = "code", code = "SQL3 - L2 ZOOMIN SLOW", side = 1, special = true },
            new Recipe { name = "high angle left", shot = "code", code = "SQR3 - H1 TRACKR SLOW", side = -1, special = true },
            new Recipe { name = "closeup orbit right", shot = "closeup", angle = -35, anim = "orbit_right", side = -1 },
        };
        static readonly Recipe OTS = new Recipe { name = "over shoulder", shot = "over_shoulder", anim = "push_in", side = 0, ots = true };

        // [cinema] "camera": {"style": "cinema"} (default when the cast has block characters): Minecraft-animation directing —
        // close-ups and half-body shots, mostly from slightly LOW angles, slow push-ins / drifts, lots of over-the-shoulder
        // between two people, no dutch tilts. Same rules as the default style (new angle + side each cut, framing checked).
        static readonly Recipe[] CINEMA =
        {
            new Recipe { name = "low close 3/4 left", shot = "code", code = "SQR2 - L1 PUSH SLOW", side = -1 },
            new Recipe { name = "low half-body 3/4 right", shot = "code", code = "SQL3 - L1 PUSH SLOW", side = 1 },
            new Recipe { name = "close 3/4 right", shot = "closeup", angle = 30, anim = "push_in", str = .3f, side = 1 },
            new Recipe { name = "low half-body left drift", shot = "code", code = "SQR3 - L2 TRACKL SLOW", side = -1 },
            new Recipe { name = "face left", shot = "face", angle = -20, anim = "push_in", str = .3f, side = -1 },
            new Recipe { name = "half-body right slide", shot = "closeup", angle = 35, anim = "slide_right", str = .2f, side = 1 },
            new Recipe { name = "low close right", shot = "code", code = "SQL2 - L2 ZOOMIN SLOW", side = 1 },
            new Recipe { name = "low front close", shot = "code", code = "S2 - L1 PUSH SLOW", side = 0 },
            new Recipe { name = "close orbit left", shot = "closeup", angle = -25, anim = "orbit_left", str = .25f, side = -1, special = true },
            new Recipe { name = "high half-body right", shot = "code", code = "SQL3 - H1 PUSH SLOW", side = 1, special = true },
        };
        Recipe[] R = RECIPES; bool cinema;

        /// <summary>[cinema] camera style of the script: "cinema" (or "minecraft") / "default"; unset = cinema when the cast has
        /// block characters.</summary>
        public static bool CinemaStyle(ScriptModel m, Director d)
        {
            var c = m?.raw?.O("camera");
            string st = c != null ? (c.S("style", null) ?? "").ToLowerInvariant() : "";
            if (st == "cinema" || st == "minecraft" || st == "close") return true;
            if (st.Length > 0) return false;
            return d != null && d.AnyBlockCast;
        }

        static uint Hash(string s, int salt)
        {
            uint h = 2166136261u ^ (uint)(salt * 16777619);
            if (s != null) foreach (char ch in s) { h ^= ch; h *= 16777619u; }
            h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15; return h;
        }

        void AutoDirect(ScriptModel m, Dictionary<Line, Dictionary<string, object>> lineRaw, ref int seqRef)
        {
            if (m.lines.Count == 0 || dir.FirstCastId == null) return;
            if (animeCut) { AutoDirectAnime(m, ref seqRef); return; }       // [anime cut] performer casts: locked shots, cuts not moves (CameraAnimeCut.cs)
            cinema = CinemaStyle(m, dir); R = cinema ? CINEMA : RECIPES;   // [cinema]
            int seq = seqRef;
            var script = new List<CamShot>(shots);
            string prevName = null, prevShot = null; int prevSide = 0, sinceSpecial = 9, cuts = 0, dutchSign = 1;
            CamShot lastAuto = null;

            bool Covered(Line l)
            {
                if (camOpts.Count > 0 && !AutoAt(l.start)) return true;   // [full film] this part has the automatic camera off
                foreach (var s in script)
                {
                    if (s.T >= l.start - .6f && s.T <= l.end - .25f) return true;
                    if (s.dur > 0 && s.T <= l.start && s.T + s.dur > l.start) return true;
                }
                foreach (var f in focusEvs) if (f.T >= l.start - .3f && f.T <= l.end - .25f) return true;
                return false;
            }
            bool ScriptIn(float a, float b) { foreach (var s in script) if (s.T > a && s.T < b) return true; return false; }

            // every recipe allowed here, in a hashed order (the first one is what the old picker chose)
            List<Recipe> Candidates(uint h, string speaker, float T, bool allowSpecial)
            {
                var cand = new List<Recipe>();
                foreach (var r in R)
                {
                    if (r.name == prevName || r.shot == prevShot) continue;   // a new angle AND a new shot size every time
                    if (r.side != 0 && r.side == prevSide) continue;          // alternate the side
                    if (r.side == 0 && prevSide == 0 && prevName != null) continue;
                    if (r.special && !allowSpecial) continue;
                    cand.Add(r);
                }
                // two people: over-the-shoulder from the nearest other visible cast member
                if (OtherNear(speaker, T) != null && prevName != OTS.name) { cand.Add(OTS); cand.Add(OTS); if (cinema) cand.Add(OTS); }
                if (cand.Count == 0) cand.AddRange(R);
                int k = (int)(h % (uint)cand.Count);
                var ordered = new List<Recipe>();
                for (int i = 0; i < cand.Count; i++) { var r = cand[(k + i) % cand.Count]; if (!ordered.Contains(r)) ordered.Add(r); }
                // then the rest (rules relaxed), then safe eye-level fallbacks from every side
                foreach (var r in R) if (!ordered.Contains(r)) ordered.Add(r);
                ordered.AddRange(FALLBACKS);
                return ordered;
            }

            // the first candidate whose framing holds over [t0, t1] (her eyes / head / body on screen, not blocked, face visible)
            CamShot MakeValid(uint h, string who, float T, float t0, float t1, bool allowSpecial, bool punchy)
            {
                var cand = Candidates(h, who, t0, allowSpecial);
                string pn = prevName, ps = prevShot; int pside = prevSide, ss = sinceSpecial, ds = dutchSign;
                CamShot first = null; Recipe bestR = null; int bestBad = int.MaxValue;
                foreach (var r in cand)
                {
                    prevName = pn; prevShot = ps; prevSide = pside; sinceSpecial = ss; dutchSign = ds;
                    var s0 = Make(r, T, who, h, punchy);
                    if (first == null) first = s0;
                    int nb = ShotBad(s0, t0, t1, who, true, out var why);
                    if (nb > 0 && nb < bestBad) { bestBad = nb; bestR = r; }
                    if (nb == 0)
                    {
                        if (s0 != first) s0.recipe += " (checked)";
                        if (debugCam) dir.Warnings.Add($"cam {T:0.00} accepted {r.name} [{t0:0.00}-{t1:0.00}]: {lastCheck} blockers {blockers.Count}");
                        return s0;
                    }
                    if (debugCam) dir.Warnings.Add($"cam {T:0.00} rejected {r.name}: {why}");
                }
                // nothing holds the whole time: the angle that is good for the longest
                prevName = pn; prevShot = ps; prevSide = pside; sinceSpecial = ss; dutchSign = ds;
                var f = Make(bestR ?? cand[0], T, who, h, punchy);
                ShotBad(f, t0, t1, who, true, out _);
                f.recipe += " (best)";
                if (debugCam) dir.Warnings.Add($"camera at {T:0.0}s: no automatic angle keeps {who} framed the whole time; best = {f.recipe} ({bestBad} bad samples).");
                return f;
            }

            CamShot Make(Recipe r, float T, string who, uint h, bool punchy)
            {
                var s = new CamShot { T = T, shot = r.shot, target = who, angle = r.angle, zoom = r.zoom, animType = r.anim, animStr = r.str, auto = true, recipe = r.name, seq = seq++ };
                if (!portrait && r.code == null && !r.ots) s.zoom *= .8f; // 16:9 shows the same height: step in so talking shots stay half-body
                if (r.code != null) { s.code = CameraCodes.Parse(r.code); s.targets = new List<string> { who }; s.angle = null; s.animType = null; }
                if (r.ots) { s.from = OtherNear(who, T); s.angle = null; }
                if (punchy && !cinema && r.shot != "side" && r.shot != "high" && !r.ots) { s.roll = dutchSign * (4 + h % 3); dutchSign = -dutchSign; } // dutch on the punchline
                prevName = r.name; prevShot = r.shot; if (r.side != 0) prevSide = r.side; else prevSide = 0;
                sinceSpecial = r.special ? 0 : sinceSpecial + 1;
                return s;
            }

            var first = m.lines[0];
            bool scriptOpens = false; foreach (var s in script) if (s.T <= first.start + .05f) scriptOpens = true;
            if (!scriptOpens && first.start >= 1.0f)
            {
                // a quick establishing beat before the first line (wide shots only here, never while she talks)
                var est = new CamShot { T = 0, shot = "medium", target = dir.HasCast(first.who) ? first.who : dir.FirstCastId, animType = "push_in", animStr = .5f, auto = true, recipe = "establishing", seq = seq++ };
                if (!ShotFrames(est, 0, first.start, est.target, false, out _)) { est.shot = "full"; est.recipe = "establishing (full)"; est.offDone = false; est.f0Done = false; }
                shots.Add(est);
            }

            for (int i = 0; i < m.lines.Count; i++)
            {
                var l = m.lines[i];
                // [full film] one script holding several parts: each part's lines count from 0 again and the angle memory starts fresh,
                // so a part gets the same automatic angles it had as its own script
                int li = i;
                if (camOpts.Count > 0)
                {
                    float ts = float.NegativeInfinity; foreach (var o in camOpts) if (o.T <= l.start + 1e-3f) ts = o.T;
                    int pb = 0; for (int k = 0; k < m.lines.Count; k++) if (m.lines[k].start < ts - 1e-3f) pb = k + 1;
                    li = i - pb;
                    if (li == 0) { prevName = null; prevShot = null; prevSide = 0; sinceSpecial = 9; cuts = 0; dutchSign = 1; lastAuto = null; }
                }
                string who = dir.HasCast(l.who) ? l.who : dir.FirstCastId;
                if (Covered(l) || !dir.VisibleAt(who, l.start + .1f)) { prevName = null; prevShot = null; lastAuto = null; continue; }
                uint h = Hash(l.text, li);
                string txt = l.text ?? "";
                bool punchy = txt.Contains("!") || txt.Contains("?") || txt.Contains("*");
                float T = li == 0 && !scriptOpens && first.start < 1.0f ? 0 : Mathf.Max(0, l.start - .05f);
                float lineEnd = l.end, len0 = l.end - l.start;
                if (len0 > 3.4f) lineEnd = Mathf.Min(l.end, (l.start + l.end) * .5f + .3f); // a second angle takes over half-way
                var s = MakeValid(h, who, T, Mathf.Max(T, l.start), lineEnd, sinceSpecial >= 2 && li > 0, punchy);
                cuts++;
                // (no automatic whip pans: measured as the main "snappy" moment; whips stay available as "transition": "whip")
                shots.Add(s); lastAuto = s;

                // long line: a second angle half-way, reached with a smooth eased move ("moves close, then changes direction")
                float len = l.end - l.start;
                if (len > 3.4f)
                {
                    float mid = (l.start + l.end) * .5f, best = mid, bd = 1e9f;
                    foreach (var w in l.words) { float dd = Mathf.Abs(w.start - mid); if (dd < bd) { bd = dd; best = w.start; } }
                    if (!ScriptIn(l.start, l.end) && best > l.start + 1.2f && best < l.end - 1.0f)
                    {
                        var s2 = MakeValid(Hash(l.text, li + 101), who, best - .45f, best - .45f, l.end, sinceSpecial >= 2, false);
                        s2.move = .9f; s2.transition = "smooth";
                        shots.Add(s2); lastAuto = s2;
                    }
                }

                // a pause before the next line: ease back out (and the next line cuts to a new angle)
                float nextStart = i + 1 < m.lines.Count ? m.lines[i + 1].start : dir.Duration;
                if (lastAuto != null && nextStart - l.end >= .9f && !ScriptIn(l.end - .2f, nextStart))
                {
                    var b = lastAuto.Clone(); b.T = l.end + .1f; b.seq = seq++; b.move = .9f; b.transition = "smooth"; b.animType = null; b.roll = 0;
                    if (b.code != null) b.code = CameraCodes.Parse(b.code.raw.Split(' ')[0] + (b.code.elev != null ? " - " + b.code.elev : "") + " LOOSE");
                    else if (b.shot == "face") b.shot = "closeup"; else b.zoom *= 1.12f;
                    b.recipe = "ease back"; b.offDone = false; b.f0Done = false;
                    float pEnd = Mathf.Min(nextStart, l.end + 4f);
                    if (!ShotFrames(b, b.T, pEnd, who, false, out _))
                    {
                        b = new CamShot { T = l.end + .1f, shot = "medium", target = who, move = .9f, transition = "smooth", auto = true, recipe = "ease back (medium)", seq = seq++ };
                        if (!ShotFrames(b, b.T, pEnd, who, false, out _)) b = null;
                    }
                    if (b != null) shots.Add(b);
                }
            }
            seqRef = seq;
        }

        // safe eye-level shots from every side, tried after every recipe failed (sitting at a desk: the front is blocked)
        static readonly Recipe[] FALLBACKS =
        {
            new Recipe { name = "safe closeup", shot = "closeup", angle = 0, anim = "push_in", str = .3f },
            new Recipe { name = "safe closeup left", shot = "closeup", angle = -45, anim = "push_in", str = .3f },
            new Recipe { name = "safe closeup right", shot = "closeup", angle = 45, anim = "push_in", str = .3f },
            new Recipe { name = "safe side left", shot = "closeup", angle = -80, anim = "push_in", str = .3f },
            new Recipe { name = "safe side right", shot = "closeup", angle = 80, anim = "push_in", str = .3f },
            new Recipe { name = "safe medium left", shot = "medium", angle = -60 },
            new Recipe { name = "safe medium right", shot = "medium", angle = 60 },
        };

        bool debugCam; string lastCheck = "";

        /// <summary>Projects a world point with a shot pose (same lens as Evaluate): x, y = viewport 0..1, z = depth.</summary>
        Vector3 Project(CamPose P, Vector3 w)
        {
            var fwd = P.look - P.pos; if (fwd.sqrMagnitude < 1e-8f) fwd = Vector3.forward;
            var upHint = P.up ?? Vector3.up;
            if (P.up == null && Mathf.Abs(fwd.normalized.y) > .985f) upHint = Vector3.back;
            var rot = Quaternion.LookRotation(fwd, upHint); if (P.roll != 0) rot *= Quaternion.Euler(0, 0, P.roll);
            var L = Quaternion.Inverse(rot) * (w - P.pos);
            if (L.z < .02f) return new Vector3(.5f, .5f, -1);
            float th = Mathf.Tan(Mathf.Clamp(P.fov, 6, 110) * .5f * Mathf.Deg2Rad);
            return new Vector3((L.x / (L.z * th * aspect) + 1) * .5f, (L.y / (L.z * th) + 1) * .5f, L.z);
        }

        /// <summary>Does this shot keep `who` well framed from t0 to t1 (start / middle / end)? Talking shots: eyes inside the
        /// frame (not at the edge), head not cropped, chest on screen, the face toward the lens (she can turn ~110 deg with the
        /// upper body), nothing between the lens and her face; loose: only her eyes on screen and not blocked.</summary>
        bool ShotFrames(CamShot s, float t0, float t1, string who, bool talking, out string why) => ShotBad(s, t0, t1, who, talking, out why) == 0;

        /// <summary>How many samples of the shot fail the framing rules (0 = good); why = the first failure.</summary>
        int ShotBad(CamShot s, float t0, float t1, string who, bool talking, out string why)
        {
            why = null; lastCheck = "";
            if (who == null || !dir.HasCast(who)) return 0;
            // timing the shot needs (Build sets the real values later)
            float span = Mathf.Max(.3f, t1 - s.T);
            s.endT = s.T + span; if (s.code != null) s.codeDur = span; if (s.animType != null) s.animD = s.animDur > 0 ? s.animDur : span;
            int bad = 0;
            // dense samples: a moving subject drags the camera along, and a corner / wardrobe can sit between two samples
            var ts = new List<float>();
            if (t1 - t0 <= .3f) ts.Add(t0 + .05f);
            else { int n = Mathf.Clamp(Mathf.CeilToInt((t1 - t0 - .1f) / .25f), 2, 40); for (int k = 0; k <= n; k++) ts.Add(Mathf.Lerp(t0 + .05f, t1 - .05f, k / (float)n)); }
            foreach (var t in ts)
            {
                if (!dir.VisibleAt(who, t) || !dir.BodyAt(who, t, out var feet, out var hips, out var eye, out var yaw, out var H)) continue;
                var P = ClampToRoom(ShotPose(s, t));
                var ve = Project(P, eye);
                // [anime cut] a face punch-in and a lunge close-up may crop the top of the hair (anime close-ups do: Uma Musume's
                // face shots cut through the crown); the FOREHEAD stays in. Every face punch-in of Test 3 (15.1 / 23.3 / 31.1 s) and
                // the lunge close-up (20.2 s) were thrown out as "head cropped" and fell back to wider shots / a code shot.
                bool animeClose = s.recipe != null && s.recipe.StartsWith("anime_cut") && (s.recipe.Contains(" lunge") || s.recipe.Contains(" single 1"));
                var vt = Project(P, eye + Vector3.up * (animeClose ? .06f : .13f) * H / 1.7f);   // top of the hair (anime close-up: the forehead)
                var vc = Project(P, Vector3.Lerp(eye, hips, .45f));
                if (debugCam && (t == ts[0] || t == ts[ts.Count - 1])) lastCheck += $"{t:0.0}: eyes ({ve.x:0.00},{ve.y:0.00}) cam ({P.pos.x:0.00},{P.pos.y:0.00},{P.pos.z:0.00}); ";
                string w = null;
                float mx = talking ? (animeClose && !s.recipe.Contains(" lunge") ? .2f : .14f) : .02f;   // a face punch-in keeps the eyes off the edges (judge round 5: Pinky's back-off carried his head to the frame edge)
                if (ve.z <= 0) w = "behind the camera";
                else if (ve.x < mx || ve.x > 1 - mx || ve.y < (talking ? .3f : .05f) || ve.y > (talking ? .93f : .98f)) w = $"eyes at ({ve.x:0.00}, {ve.y:0.00}) @{t:0.0}";
                else if (talking && vt.y > .985f) w = "head cropped";
                else if (talking && (vc.z <= 0 || vc.x < -.05f || vc.x > 1.05f)) w = "body off-screen";
                if (w == null)
                {
                    // too close: her own hands / arms would fill the lens (a wave or point reaches ~.6 m from the chest)
                    var chestP = Vector3.Lerp(eye, hips, .4f); float hk = H / 1.7f;
                    float minD = (dir.ActingAt(who, t) ? 1.45f : .85f) * hk, dd = Vector3.Distance(P.pos, chestP);
                    // [anime cut] a LUNGE shot: her coming AT the lens is the point (the face doubles on screen); only inside .45 m
                    if (s.recipe != null && s.recipe.Contains(" lunge")) minD = .45f * hk;
                    if (dd < minD) w = $"too close ({dd:0.00} m, hands fill the lens)";
                }
                if (w == null && talking && !dir.WalkingAt(who, t))
                {
                    var toCam = P.pos - eye; toCam.y = 0;
                    var fw = new Vector3(Mathf.Sin(yaw * Mathf.Deg2Rad), 0, Mathf.Cos(yaw * Mathf.Deg2Rad));
                    if (toCam.sqrMagnitude > 1e-4f && Vector3.Angle(fw, toCam) > 105f) w = $"camera behind her ({Vector3.Angle(fw, toCam):0} deg)";
                }
                if (w == null)
                {
                    // furniture between the lens and her face (her own seat does not count)
                    var dv = eye - P.pos; float dist = dv.magnitude;
                    for (float u = 0; u < 1 && w == null; u += .04f)
                    {
                        if (dist * (1 - u) < .25f) break;
                        var q = P.pos + dv * u;
                        foreach (var b in Blockers)
                        {
                            if (q.y > b.max.y || q.y < b.min.y - .05f || !InBlocker(b, q.x, q.z, 0)) continue;
                            if (InBlocker(b, hips.x, hips.z, .05f) && b.max.y < hips.y + .35f) continue;
                            w = "blocked by furniture"; break;
                        }
                    }
                }
                if (w != null) { bad++; if (why == null) why = w; }
            }
            // the clear-angle / facing caches stay: what plays is exactly what was checked here
            return bad;
        }

        /// <summary>The nearest other visible cast member within 3.5 m of the speaker (for over-the-shoulder shots).</summary>
        string OtherNear(string who, float t)
        {
            if (!dir.BodyAt(who, t, out var p, out _, out _, out _, out _)) return null;
            string best = null; float bd = 3.5f;
            foreach (var id in dir.CastIds)
            {
                if (id == who || !dir.VisibleAt(id, t) || !dir.BodyAt(id, t, out var q, out _, out _, out _, out _)) continue;
                float d = new Vector2(q.x - p.x, q.z - p.z).magnitude; if (d < bd) { bd = d; best = id; }
            }
            return best;
        }
    }
}
