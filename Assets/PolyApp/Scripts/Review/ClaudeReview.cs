// Claude review — FOR CLAUDE ONLY (nothing shows in the app UI; the preview keeps its last image while it runs).
// CHANGE > PREVIEW > FIX > LOOP: after every change Claude calls
//   /review    (MCP polyapp_review)     -> contact sheet JPEG(s): at key times the real video frame (shot camera + captions) and
//                                          inspector views of the subject (front / side / back / top / 3q, orthographic section
//                                          views with the skeleton drawn on top, floor line, red rings on problem points)
//                                          + the pose check over the whole range;
//   /posecheck (MCP polyapp_pose_check) -> numbers only: feet vs floor, seat contact, body points inside furniture / walls,
//                                          hands / arms through body or head, joints past human range, knee / elbow
//                                          hyperextension, spine lean, neck twist, look target vs head direction, speaker
//                                          framing (face off-screen, tiny, full body while talking, head cropped, hidden behind
//                                          furniture), camera inside furniture / outside the room, skin squash / stretch.
// Rules: pose, wait ONE engine frame, then render (Unity skins once per frame). The user's time / camera are restored afterwards.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace PolyApp.Review
{
    public class Issue
    {
        public float t, sev; public string who, what, detail, fix; public Vector3? at;
    }

    public class ClaudeReview : MonoBehaviour
    {
        public Director director;
        public Camera shotCam;
        public Func<PolyWorld> world;
        public Action<float> restore;   // re-pose the scene at the user's time
        public Func<float> userTime;
        public bool Running { get; private set; }

        Camera insp;
        readonly Dictionary<PolyCharacter, SkinProbe> skins = new Dictionary<PolyCharacter, SkinProbe>();
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;

        // ------------------------------------------------------------------ run context
        class Ctx
        {
            public List<TrackView> tracks; public Dictionary<PolyCharacter, Body> bodies = new Dictionary<PolyCharacter, Body>(); public Solids solids;
            public List<Issue> issues = new List<Issue>(); public Dictionary<string, Dictionary<string, float>> stats = new Dictionary<string, Dictionary<string, float>>();
            public string who; public int samples; public List<(string name, Vector3 hip)> seats = new List<(string, Vector3)>();
            public void Stat(string id, string k, float v, bool max)
            {
                if (!stats.TryGetValue(id, out var d)) stats[id] = d = new Dictionary<string, float>();
                if (!d.TryGetValue(k, out var o)) d[k] = v; else d[k] = max ? Mathf.Max(o, v) : Mathf.Min(o, v);
            }
        }

        Ctx NewCtx(string who)
        {
            var c = new Ctx { tracks = DirSpy.Tracks(director), solids = Solids.Build(world?.Invoke()), who = string.IsNullOrEmpty(who) ? null : who };
            foreach (var tv in c.tracks) if (tv.ch && !c.bodies.ContainsKey(tv.ch)) c.bodies[tv.ch] = new Body(tv.ch);
            var w = world?.Invoke();
            if (w != null) foreach (var n in w.Names) if (w.TryGetSeat(n, out var hp, out _)) { bool dup = false; foreach (var s in c.seats) if ((s.hip - hp).sqrMagnitude < 1e-4f) dup = true; if (!dup) c.seats.Add((n, hp)); }
            return c;
        }

        static float R2(float v) => (float)Math.Round(v, 2);
        static string Cm(float m) => Mathf.RoundToInt(m * 100).ToString(CI) + " cm";
        static string Deg(float d) => Mathf.RoundToInt(d).ToString(CI) + " deg";

        void Add(Ctx c, float t, string who, float sev, string what, string detail, string fix, Vector3? at = null)
            => c.issues.Add(new Issue { t = R2(t), who = who, sev = sev, what = what, detail = detail, fix = fix, at = at });

        static readonly System.Text.RegularExpressions.Regex Ground = new System.Text.RegularExpressions.Regex("lay|lie|death|die|roll|crouch|kneel|fixing|climb|sleep|pickup|jump|hit_|fall", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        static readonly System.Text.RegularExpressions.Regex Air = new System.Text.RegularExpressions.Regex("jump|climb|roll|fall|death", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        // ------------------------------------------------------------------ one sample (scene already posed at t)
        void Sample(Ctx c, float t)
        {
            c.samples++;
            var cam = shotCam; var camPos = cam.transform.position;
            Line line = null; try { line = director.LineAt(t); } catch { }

            // ---- camera ----
            var inS = c.solids.InsideAny(camPos, out var cd);
            if (inS != null) Add(c, t, "camera", 40 + cd * 100, "camera inside " + inS.name, Cm(cd) + " deep", "Change this shot's angle / distance (the rig avoids walls but not this prop), or pin the camera with \"angle\" / \"pos\".", camPos);
            float outR = c.solids.OutsideRoom(camPos, out var side, true);
            if (outR > 0.03f) Add(c, t, "camera", 35, "camera outside the room (" + side + ")", Cm(outR) + " beyond it: that wall fills the view", "Change the shot angle so the camera stays inside the room.", camPos);
            // [lint] a missing clip plays a nod instead: that stretch is a script mistake, not "clean"
            foreach (var fb in director.ClipFallbacks)
                if (t >= fb.t - 1e-3f && t <= fb.t1 + 1e-3f && (c.who == null || fb.who == c.who))
                    Add(c, t, fb.who, 32, "no animation \"" + fb.name + "\" (a nod plays instead)", "that clip does not exist for " + fb.who,
                        "Use a clip this character has (polyapp_animations list, or /inventory), or fix the spelling.");

            foreach (var tv in c.tracks)
            {
                if (c.who != null && tv.id != c.who) continue;
                var st = tv.state; if (st == null || !st.visible || !tv.ch || !c.bodies.TryGetValue(tv.ch, out var b)) continue;
                string id = tv.id; float k = b.K;
                var span = tv.SpanAt(t); string kind = span != null ? span.kind : "Stand";
                var next = span != null ? tv.NextSpan(span) : null;
                float age = span != null ? t - span.t0 : 99, left = next != null ? next.t0 - t : 99;
                bool sitting = kind == "Sit" && age > 0.8f, sitTrans = kind == "Sit" && age <= 0.8f || (kind != "Sit" && age < 0.8f && PrevIsSit(tv, span));
                var clipsL = new List<string>(); foreach (var L in st.layers) if (L.weight > 0.25f && !clipsL.Contains(L.clip)) clipsL.Add(L.clip);
                string clips = string.Join(" + ", clipsL); string cl = " [clips: " + clips + "]";
                string act = null; foreach (var a in tv.acts) if (t >= a.t0 && t <= a.t1) act = a.clip;
                bool ground = Ground.IsMatch(clips), air = Air.IsMatch(clips);
                string fixClip = act != null ? "the action clip '" + act + "'" : "the clip '" + (clipsL.Count > 0 ? clipsL[clipsL.Count - 1] : "?") + "'";

                // ---- feet vs floor ----
                float sl = b.Sole("Left", out var slAt), sr = b.Sole("Right", out var srAt);
                float mn = Mathf.Min(sl, sr);
                { var gw = GlbWorld.Of(director.World); if (gw != null) { float fl = gw.FloorUnder(new Vector3(st.position.x, Mathf.Min(sl, sr) + .2f, st.position.z)); sl -= fl; sr -= fl; mn -= fl; } } // + [terrain] the hill under the person // [glb world] stacked floors
                if (!sitting && !sitTrans) { c.Stat(id, "sole_min_cm", mn * 100, false); c.Stat(id, "sole_low_max_cm", mn * 100, true); }
                if (!sitting && !sitTrans && !air && mn > 0.05f)
                    Add(c, t, id, 12 + mn * 100, "feet float above the floor", "lowest sole " + Cm(mn) + cl, "The clip's hips height does not match " + id + " (check the clip's hips offset / root motion), or use another clip.", sl < sr ? slAt : srAt);
                if (Mathf.Min(sl, sr) < -0.03f && !ground)
                    Add(c, t, id, 12 - mn * 100, "foot sinks into the floor", "sole " + Cm(mn) + cl, "Raise the hips / use another clip; if sitting, the seat hip target is too low.", sl < sr ? slAt : srAt);
                // ---- [ground clamp 2026-11-09] WHOLE body vs the floor (the sole check above skips lying / fallen clips, so a
                // body sunk into the ground was never reported). Real mesh: lowest of the 8 box corners per bone. ----
                {
                    float lo = tv.ch.BodyLowest(out var loAt);
                    { float lr = tv.ch.BodyLowestReal(); if (lr < float.MaxValue) lo = lr; }   // [floor sit 2026-11-12] real surface points, not the oversized boxes
                    if (lo < float.MaxValue)
                    {
                        float flr = st.position.y; { var gw2 = GlbWorld.Of(director.World); if (gw2 != null) flr = gw2.FloorUnder(new Vector3(st.position.x, st.position.y + .2f, st.position.z)); }
                        float sink = flr - lo;
                        c.Stat(id, "body_sink_max_cm", sink * 100, true);
                        if (sink > 0.04f) Add(c, t, id, 14 + sink * 100, "body sinks into the floor", "lowest body point " + Cm(sink) + " under the floor" + cl + (tv.ch.GroundLift > 0 ? " (ground_clamp lifted " + Cm(tv.ch.GroundLift) + ")" : ""), "Add \"ground_clamp\": true at the script top (lifts the body out of the floor), or raise it with the clip's \"lift\".", loAt);
                    }
                }
                if (sitting && mn > 0.15f) Add(c, t, id, 6, "feet dangle while sitting", "lowest sole " + Cm(mn) + " above the floor", "Natural only on a high seat; lower the seat hip target or use a sit clip with the feet down.", sl < sr ? slAt : srAt);

                // ---- seat contact ----
                var probes = b.Probes(); Solid seatSolid = null;
                if (sitting && span != null)
                {
                    var hips = b.P("Hips"); string seatName = "seat"; float best = 9;
                    foreach (var s in c.seats) { float d = Vector3.Distance(s.hip, span.p1); if (d < best) { best = d; seatName = s.name; } }
                    float off = Vector2.Distance(new Vector2(hips.x, hips.z), new Vector2(span.p1.x, span.p1.z));
                    if (off > 0.15f) Add(c, t, id, 20 + off * 60, "hips not over the seat", seatName + ": hips " + Cm(off) + " from the seat target", "Check the seat hip position in the world (TryGetSeat) and the sit clip's hips offset.", hips);
                    if (probes.TryGetValue("butt", out var butt))
                    {
                        var hit = c.solids.Ray(butt + Vector3.up * 0.25f, Vector3.down, 1.5f, out var hd);
                        if (hit != null)
                        {
                            seatSolid = hit; float gap = hd - 0.25f;
                            c.Stat(id, "seat_gap_max_cm", gap * 100, true); c.Stat(id, "seat_gap_min_cm", gap * 100, false);
                            if (gap > 0.05f) Add(c, t, id, 15 + gap * 100, "sits floating above the seat", seatName + ": butt " + Cm(gap) + " above " + hit.name + cl, "Lower the seat hip target (world seats) or fix the sit clip's hips height.", butt);
                        }
                    }
                    b.Lean(out var lt, out var lb, out var lsd);
                    c.Stat(id, "sit_lean_back_max_deg", lb, true);
                }

                // ---- body inside furniture / walls ----
                foreach (var kv in probes)
                {
                    var hitS = c.solids.InsideAny(kv.Value, out var dep);
                    if (hitS != null)
                    {
                        bool soft = hitS.soft || (sitting && (kv.Key == "butt" || kv.Key.EndsWith("Thigh")));
                        float lim = soft ? 0.05f : 0.02f;
                        if (dep >= lim && !(sitTrans && soft)) Add(c, t, id, 12 + dep * 300, kv.Key + " inside " + hitS.name, Cm(dep) + " deep" + (soft ? " (more than a cushion compresses)" : "") + cl,
                            "Move " + id + " (walk to another place or [x, z]) away from " + hitS.name + ", or use another clip; for seats check the seat target.", kv.Value);
                    }
                    float o = c.solids.OutsideRoom(kv.Value, out var wall, true);
                    if (o > 0.03f && wall != "floor") Add(c, t, id, 20 + o * 200, kv.Key + " passes through the " + wall, Cm(o) + cl, "Stand further from the " + wall + " (walk target / \"at\"), or use an action with a smaller reach.", kv.Value);
                }
                { float o = c.solids.OutsideRoom(b.HeadTop, out var wall, true); if (o > 0.03f && wall == "ceiling") Add(c, t, id, 20, "head passes through the ceiling", Cm(o), "Lower the character / avoid jumping here.", b.HeadTop); }

                // ---- hands / arms through body or head ----
                var hc = b.HeadCenter; float rHead = 0.075f * k, rTorso = 0.06f * k;
                Vector3 tA = b.P("Hips") + Vector3.up * 0.04f * k, tB = b.ChestP;
                foreach (var s in new[] { "Left", "Right" })
                {
                    string x = s == "Left" ? "l" : "r";
                    if (!b.Has(s + "Hand") || !b.Has(s + "LowerArm")) continue;
                    var hand = probes[x + "Hand"]; var el = b.P(s + "LowerArm"); var fa = Vector3.Lerp(el, b.P(s + "Hand"), 0.5f);
                    float dHead = SegDist(hc, el, hand), dHand = Vector3.Distance(hand, hc);
                    c.Stat(id, "arm_to_head_min_k", dHead / k, false);
                    if (dHand < rHead) Add(c, t, id, 45, s.ToLower() + " hand inside the head", Cm(rHead - dHand) + " deep" + cl, "Fix or avoid " + fixClip + " here (the hand path crosses the head).", hand);
                    else if (dHead < rHead) Add(c, t, id, 35, s.ToLower() + " forearm passes through the head", "forearm " + Cm(dHead) + " from the head centre (head radius ~" + Cm(rHead) + ")" + cl, "Fix or avoid " + fixClip + " here (raise the arm further out / rotate the shoulder out).", Vector3.Lerp(el, hand, 0.5f));
                    else if (dHead < rHead * 1.35f) Add(c, t, id, 8, s.ToLower() + " arm brushes the head", "forearm " + Cm(dHead) + " from the head centre" + cl, "Looks like the arm touches the head; move the arm out a bit in " + fixClip + ".", Vector3.Lerp(el, hand, 0.5f));
                    float dT = SegDist(hand, tA, tB), dF = SegDist(fa, tA, tB);
                    c.Stat(id, "hand_to_torso_min_k", dT / k, false);
                    if (dT < rTorso) Add(c, t, id, 30, s.ToLower() + " hand inside the body", "hand " + Cm(dT) + " from the spine" + cl, "Fix or avoid " + fixClip + " here (or the idle arm lowering pushes the hand into the hips).", hand);
                    else if (dF < rTorso * 0.9f) Add(c, t, id, 25, s.ToLower() + " forearm inside the body", "forearm " + Cm(dF) + " from the spine" + cl, "Fix or avoid " + fixClip + " here.", fa);
                }

                // ---- joints vs human range (bind pose = A-pose) ----
                foreach (var n in Body.Names)
                {
                    if (n == "Hips" || n.Contains("Toes") || n.Contains("Proximal") || !b.Has(n)) continue;
                    var key = n.Replace("Left", "").Replace("Right", "");
                    if (!Body.Lim.TryGetValue(key, out var L)) continue;
                    b.SwingTwist(n, out var tw, out var bd);
                    c.Stat(id, "twist_max_deg", tw, true);
                    if (tw > L.x) Add(c, t, id, 30 + (tw - L.x), n + " twisted past human range", "twist " + Deg(tw) + " (limit " + Deg(L.x) + ")" + cl, "Avoid " + fixClip + " here or fix its " + n + " keys (no twist bones: the skin wraps).", b.P(n));
                    else if (bd > L.y) Add(c, t, id, 30 + (bd - L.y), n + " bent past human range", "bend " + Deg(bd) + " (limit " + Deg(L.y) + ")" + cl, "Avoid " + fixClip + " here or fix its " + n + " keys.", b.P(n));
                }
                foreach (var s in new[] { "Left", "Right" })
                {
                    if (b.Hinge(s + "LowerLeg", true, out var kb, out var ks))
                    {
                        c.Stat(id, "knee_min_deg", kb, false);
                        if (kb < -10) Add(c, t, id, 30 - kb, s.ToLower() + " knee hyperextended", "bends the wrong way by " + Deg(-kb) + cl, "Fix or avoid " + fixClip + " here.", b.P(s + "LowerLeg"));
                        else if (Mathf.Abs(ks) > 25 && kb > 15) Add(c, t, id, 20 + Mathf.Abs(ks) - 25, s.ToLower() + " knee bends sideways", Deg(ks) + " sideways" + cl, "Fix or avoid " + fixClip + " here.", b.P(s + "LowerLeg"));
                    }
                    if (b.Hinge(s + "LowerArm", false, out var eb, out var es))
                    {
                        c.Stat(id, "elbow_min_deg", eb, false);
                        if (eb < -15) Add(c, t, id, 30 - eb, s.ToLower() + " elbow hyperextended", "bends the wrong way by " + Deg(-eb) + cl, "Fix or avoid " + fixClip + " here.", b.P(s + "LowerArm"));
                    }
                }

                // ---- spine lean / neck ----
                b.Lean(out var lean, out var back, out var sideL);
                if (!sitting && !sitTrans) { c.Stat(id, "lean_back_max_deg", back, true); c.Stat(id, "lean_fwd_max_deg", -back, true); }
                if (!ground && !sitTrans)
                {
                    float limB = sitting ? 25 : 15, limF = sitting ? 45 : 35;
                    if (back > limB) Add(c, t, id, 25 + (back - limB) * 1.5f, "spine leans back unnaturally", "hips->neck " + Deg(back) + " back from vertical (limit " + Deg(limB) + ")" + cl,
                        "The clip tilts the body back (clip hips rotation). Use another action, or re-posture the clip (spine keys forward so the neck stays over the hips).", b.P("Neck"));
                    else if (-back > limF) Add(c, t, id, 15 + (-back - limF), "spine leans forward a lot", Deg(-back) + " forward" + cl, "Check that this is intended (bowing / picking up); otherwise use another clip.", b.P("Neck"));
                    if (Mathf.Abs(sideL) > 20) Add(c, t, id, 15 + Mathf.Abs(sideL) - 20, "spine leans sideways", Deg(sideL) + cl, "Check the clip; a standing body rarely leans > 20 deg sideways.", b.P("Neck"));
                }
                var hf = b.HeadFwd; var cf = b.ChestFwd;
                float yawRel = Vector3.Angle(Flat(hf), Flat(cf));
                c.Stat(id, "neck_twist_max_deg", yawRel, true);
                if (Flat(hf).sqrMagnitude > 0.05f && Flat(cf).sqrMagnitude > 0.05f && yawRel > 75) Add(c, t, id, 25 + yawRel - 75, "neck twisted unnaturally", "head turned " + Deg(yawRel) + " from the chest" + cl, "Turn the body toward what she looks at (\"turn\" event) instead of only the head.", b.HeadCenter);
                float pitchRel = (Mathf.Asin(Mathf.Clamp(hf.y, -1, 1)) - Mathf.Asin(Mathf.Clamp(cf.y, -1, 1))) * Mathf.Rad2Deg;
                if (Mathf.Abs(pitchRel) > 50) Add(c, t, id, 15 + Mathf.Abs(pitchRel) - 50, pitchRel > 0 ? "head tilted far up" : "head tilted far down", Deg(pitchRel) + " vs the chest" + cl, "Check the look target height / nod.", b.HeadCenter);

                // ---- look target ----
                if (st.lookAt.HasValue)
                {
                    var to = st.lookAt.Value - hc;
                    if (Flat(to).magnitude > 0.3f)
                    {
                        float off = Vector3.Angle(Flat(hf), Flat(to));
                        float bodyOff = Vector3.Angle(Flat(b.Fw), Flat(to));
                        bool isCam = (st.lookAt.Value - camPos).sqrMagnitude < 0.01f || (st.lookAt.Value - director.Rig.LastPosition).sqrMagnitude < 0.01f;
                        string tgt = isCam ? "the camera" : "its look target " + V(st.lookAt.Value);
                        c.Stat(id, "look_off_max_deg", off, true);
                        // the gaze is still easing in (FluidLook: lookWeight rises from 0 over ~0.3 s): not a miss yet
                        if (off > 35 && kind != "Walk" && st.lookWeight > .5f) Add(c, t, id, 15 + (off - 35) * 0.5f, "not looking at " + (isCam ? "the camera" : "its look target"),
                            "head is " + Deg(off) + " off " + tgt + "; the target is " + Deg(bodyOff) + " from where the body faces" + (bodyOff > 70 ? " (the head only turns 70 deg)" : ""),
                            bodyOff > 70 ? "Turn her toward it first ({\"do\":\"turn\",\"who\":\"" + id + "\",\"to\":...}) or change the camera side." : "Check the look event / head nod-shake at this time.", hc);
                    }
                }

                // ---- framing of the speaker ----
                if (line != null && line.who == id && t >= line.start && t < line.end)
                {
                    var eye = tv.ch.HeadWorld; var ve = cam.WorldToViewportPoint(eye);
                    bool onScreen = ve.z > 0 && ve.x > 0.02f && ve.x < 0.98f && ve.y > 0.02f && ve.y < 0.98f;
                    if (!onScreen) Add(c, t, "camera", 40, "speaker " + id + "'s face is off-screen", "eyes at viewport " + V2(ve) + " while talking (\"" + Short(line.text) + "\")", "Give the line a shot on the speaker (\"camera\": {\"shot\": \"closeup\", \"target\": \"" + id + "\"}) or move her into the shot.", eye);
                    else
                    {
                        var vt = cam.WorldToViewportPoint(b.HeadTop); var vn = cam.WorldToViewportPoint(b.Has("Neck") ? b.P("Neck") : b.P("Head"));
                        float hh = Mathf.Abs(vt.y - vn.y);
                        c.Stat(id, "talk_head_frac_min", hh, false);
                        if (hh < 0.06f) Add(c, t, "camera", 20, "speaker " + id + " is tiny in frame", "head = " + Mathf.RoundToInt(hh * 100) + " % of the frame height", "Use a closer shot (closeup / face) for this line.", eye);
                        if (vt.y > 1.03f) Add(c, t, "camera", 5, "top of " + id + "'s head is cropped", "head top at " + R2(vt.y).ToString(CI) + " (1 = frame top)", "Fine for an extreme close-up; otherwise tilt / pull back a little.", b.HeadTop);
                        var v1 = cam.WorldToViewportPoint(slAt); var v2 = cam.WorldToViewportPoint(srAt);
                        bool feetIn = In(v1) && In(v2) && vt.y < 1f;
                        if (feetIn) Add(c, t, "camera", 18, "full-body shot while " + id + " talks", "both feet and the head are in frame (user rule: half-body / face shots while talking)", "Give this line a closer shot: \"camera\": {\"shot\": \"closeup\"} (or \"face\" / \"medium\").", eye);
                        // hidden behind furniture
                        var dir = eye - camPos; float dist = dir.magnitude;
                        var blk = c.solids.Ray(camPos, dir / dist, dist - 0.15f, out var bd2, s => s == seatSolid);
                        if (blk != null)
                        {
                            var ch2 = b.ChestP; var d2 = ch2 - camPos;
                            var blk2 = c.solids.Ray(camPos, d2.normalized, d2.magnitude - 0.15f, out _, s => s == seatSolid);
                            Add(c, t, "camera", blk2 != null ? 35 : 22, "speaker " + id + "'s face hidden behind " + blk.name, (blk2 != null ? "face and chest" : "face") + " blocked " + Cm(bd2) + " from the camera", "Change the angle (\"angle\": +-40) or move her away from " + blk.name + ".", eye);
                        }
                        else
                        {
                            // [cam los] house walls are too big to be furniture solids: ask the world's camera blockers (also catches a
                            // camera INSIDE a building, e.g. an over-shoulder from a person with the back to a wall - L19)
                            var gwl = GlbWorld.Of(director.World);
                            if (gwl != null && gwl.SightBlocked(eye, camPos, out var wname, out var wd))
                                Add(c, t, "camera", 38, "speaker " + id + " hidden behind a wall (" + wname + ")", "world geometry " + Cm(wd) + " from the face cuts the line to the camera (a camera inside a building reads like this)", "Put the camera on the open side: another angle, the reverse over-shoulder, or stand the pair along the wall (L19).", eye);
                        }
                    }
                }
            }
        }

        static bool PrevIsSit(TrackView tv, SpanView s) { int i = tv.spans.IndexOf(s); return i > 0 && tv.spans[i - 1].kind == "Sit"; }
        static bool In(Vector3 v) => v.z > 0 && v.x >= 0 && v.x <= 1 && v.y >= 0 && v.y <= 1;
        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0, v.z);
        static string V(Vector3 v) => "[" + v.x.ToString("0.0", CI) + ", " + v.y.ToString("0.0", CI) + ", " + v.z.ToString("0.0", CI) + "]";
        static string V2(Vector3 v) => "(" + v.x.ToString("0.00", CI) + ", " + v.y.ToString("0.00", CI) + (v.z <= 0 ? ", behind" : "") + ")";
        static string Short(string s) { s = s ?? ""; return s.Length > 40 ? s.Substring(0, 39) + "~" : s; }
        static float SegDist(Vector3 p, Vector3 a, Vector3 b)
        {
            var ab = b - a; float l = ab.sqrMagnitude; if (l < 1e-8f) return Vector3.Distance(p, a);
            float u = Mathf.Clamp01(Vector3.Dot(p - a, ab) / l); return Vector3.Distance(p, a + ab * u);
        }

        void SkinSample(Ctx c, float t)
        {
            foreach (var tv in c.tracks)
            {
                if (c.who != null && tv.id != c.who) continue;
                if (tv.state == null || !tv.state.visible || !tv.ch) continue;
                if (!skins.TryGetValue(tv.ch, out var sp) || sp == null)
                {
                    try { sp = new SkinProbe(tv.ch); CalibrateSkin(sp, tv.ch); } catch (Exception e) { Debug.LogWarning("ClaudeReview skin: " + e.Message); sp = null; }
                    skins[tv.ch] = sp;
                    SafeEval(t);   // the calibration posed the character: back to the sample time
                }
                if (sp == null) continue;
                foreach (var r in sp.Check())
                    Add(c, t, tv.id, r.pct * 3 + (r.squash + r.stretch) * 0.2f, "skin " + (r.squash >= r.stretch ? "squashed" : "stretched") + " at " + r.bone,
                        R2(r.pct).ToString(CI) + " % of its skin (" + r.squash + " squashed min " + R2(r.min).ToString(CI) + "x, " + r.stretch + " stretched max " + R2(r.max).ToString(CI) + "x; " + r.where + ")",
                        "The pose at this time twists / bends " + r.bone + " too far for the skin (candy-wrapper); avoid the clip here or reduce that rotation.");
            }
        }

        /// <summary>Skin calibration on known-good poses (standing idle with the arms lowered, the talking idle, sitting idle):
        /// what the skin does there is normal for this mesh and never reported.</summary>
        static void CalibrateSkin(SkinProbe sp, PolyCharacter ch)
        {
            var refs = new (string clip, float time, float armRest)[] { ("idle", 1f, 1f), ("idle", 2.5f, 1f), ("ual_idle_talking", 1.2f, 0.45f), ("ual_idle_talking", 3f, 0.45f), ("ual_sitting_idle", 1.5f, 0f) };
            foreach (var r in refs)
            {
                if (!ch.HasClip(r.clip)) continue;
                var st = new CharState { position = ch.transform.position, yawDeg = ch.transform.eulerAngles.y, armRest = r.armRest };
                if (r.clip != "idle" && ch.HasClip("idle")) { st.layers.Add(new ClipLayer("idle", r.time, 1)); st.layers.Add(new ClipLayer(r.clip, r.time, 0.55f)); }
                else st.layers.Add(new ClipLayer(r.clip, r.time, 1));
                ch.Apply(st, r.time);
                sp.AddReference();
            }
        }

        // ------------------------------------------------------------------ results
        static string Level(float sev) => sev >= 30 ? "high" : sev >= 15 ? "medium" : "low";

        Dictionary<string, object> Result(Ctx c, float from, float to, float step, float ms)
        {
            var merged = new Dictionary<string, (Issue worst, float first, float last, int n)>();
            var order = new List<string>();
            foreach (var i in c.issues)
            {
                string key = i.who + "|" + i.what;
                if (!merged.TryGetValue(key, out var m)) { merged[key] = (i, i.t, i.t, 1); order.Add(key); continue; }
                m.n++; m.last = i.t; if (i.sev > m.worst.sev) m.worst = i; merged[key] = m;
            }
            order.Sort((a, b2) => merged[b2].worst.sev.CompareTo(merged[a].worst.sev));
            var list = new List<object>();
            foreach (var key in order)
            {
                var m = merged[key];
                list.Add(new Dictionary<string, object> {
                    { "who", m.worst.who }, { "level", Level(m.worst.sev) }, { "what", m.worst.what }, { "worst_t", m.worst.t },
                    { "seen", m.first == m.last ? m.first.ToString("0.00", CI) + " s" : m.first.ToString("0.00", CI) + "-" + m.last.ToString("0.00", CI) + " s (" + m.n + " samples)" },
                    { "detail", m.worst.detail }, { "fix", m.worst.fix } });
            }
            int high = 0; foreach (var key in order) if (merged[key].worst.sev >= 30) high++;
            var stats = new Dictionary<string, object>();
            foreach (var kv in c.stats) { var d = new Dictionary<string, object>(); foreach (var s in kv.Value) d[s.Key] = R2(s.Value); stats[kv.Key] = d; }
            return new Dictionary<string, object> {
                { "verdict", list.Count == 0 ? "clean" : list.Count + " problem(s), " + high + " high" },
                { "from", R2(from) }, { "to", R2(to) }, { "step", R2(step) }, { "samples", c.samples }, { "ms", Mathf.RoundToInt(ms) },
                { "issues", list }, { "stats", stats },
                { "read_me", "Measured on the real bones each sample. Probe points like Polybox (butt, back, head, thighs, knees, shins, feet, hands, elbows); inside = inside a furniture mesh box (soft = cushions). Joint twist / bend vs the bind A-pose (Polybox limits). Knee / elbow hinge < 0 = hyperextended. Lean = hips->neck from vertical. Clean means no limit crossed: still LOOK at polyapp_review for natural pose / position / framing." } };
        }

        public static string Summary(Dictionary<string, object> r, int max = 6)
        {
            var sb = new StringBuilder();
            sb.Append("pose check ").Append(r["verdict"]).Append(" (").Append(r["samples"]).Append(" samples)");
            if (r["issues"] is List<object> l)
            {
                int n = 0;
                foreach (Dictionary<string, object> i in l)
                {
                    if (n++ >= max) { sb.Append("\n  ... ").Append(l.Count - max).Append(" more"); break; }
                    sb.Append("\n  [").Append(i["level"]).Append("] ").Append(i["who"]).Append(": ").Append(i["what"]).Append(" @").Append(((float)i["worst_t"]).ToString("0.00", CI)).Append("s (").Append(i["seen"]).Append(") ").Append(i["detail"]);
                }
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------------ pose check (numbers)
        public IEnumerator PoseCheck(float from, float to, float step, string who, bool skin, Action<Dictionary<string, object>> done)
        {
            Running = true;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var c = NewCtx(who);
            float dur = director.Duration;
            from = Mathf.Clamp(from, 0, dur); to = Mathf.Clamp(to <= 0 ? dur : to, from, dur); step = Mathf.Clamp(step <= 0 ? 0.2f : step, 0.05f, 2f);
            // settle into the first sample like playback (springs)
            for (float x = Mathf.Max(0, from - 0.3f); x < from; x += 1f / 30f) SafeEval(x);
            float nextSkin = from; int n = 0;
            for (float t = from; t <= to + 1e-4f; t += step)
            {
                SafeEval(t);   // samples in time order, so springs behave close to playback
                try { Sample(c, t); if (skin && t >= nextSkin - 1e-4f) { SkinSample(c, t); nextSkin += Mathf.Max(0.5f, step); } }
                catch (Exception e) { Debug.LogWarning("ClaudeReview sample " + t + ": " + e); }
                if (++n % 40 == 0) yield return null;
            }
            // [anticlip] scripted spots the separation solver had to move by more than its "warn" distance
            foreach (var mv in director.ClipMoves)
                if (mv.t >= from - 1e-3f && mv.t <= to + 1e-3f && (c.who == null || mv.who == c.who))
                    Add(c, mv.t, mv.who, 18 + mv.dist * 30, "anticlip moved " + mv.who + " out of " + mv.what, Cm(mv.dist) + string.Format(CI, " (scripted [{0:0.00}, {1:0.00}] -> [{2:0.00}, {3:0.00}])", mv.from.x, mv.from.z, mv.to.x, mv.to.z),
                        "Put the scripted spot where it is free (e.g. the pushed spot), or give the cast \"anticlip\": false / the prop \"solid\": false.", mv.to + Vector3.up);
            var res = Result(c, from, to, step, (float)sw.Elapsed.TotalMilliseconds);
            Running = false;
            RestorePreview();
            done(res);
        }

        /// <summary>Back to the user's time and draw the preview right away (the preview camera is off while a review runs;
        /// MarkDirty in restore re-renders it on the next frames too, so it never stays black).</summary>
        void RestorePreview()
        {
            restore?.Invoke(userTime != null ? userTime() : 0);
            try { if (shotCam && shotCam.targetTexture) { shotCam.ResetAspect(); shotCam.Render(); UiPass.After(shotCam); } } catch (Exception e) { Debug.LogWarning("ClaudeReview preview: " + e.Message); }
            StartCoroutine(RestoreLater());
        }

        IEnumerator RestoreLater()
        {
            yield return null;   // skinning lags one engine frame: pose + render once more
            if (Running) yield break;
            restore?.Invoke(userTime != null ? userTime() : 0);
            try { if (shotCam && shotCam.targetTexture) { shotCam.Render(); UiPass.After(shotCam); } } catch { }
        }

        void SafeEval(float t) { try { director.Evaluate(t); } catch (Exception e) { Debug.LogWarning("ClaudeReview evaluate: " + e.Message); } }

        // ------------------------------------------------------------------ key times
        public List<(float t, string label)> AutoTimes(int max)
        {
            var cand = new List<(float t, int pri, string label)>();
            var M = director.M; float dur = director.Duration;
            if (M == null) return new List<(float, string)>();
            for (int i = 0; i < M.lines.Count; i++)
            {
                var l = M.lines[i];
                cand.Add((l.start + 0.3f, 1, "L" + (i + 1) + " start"));
                if (l.end - l.start > 1.6f) cand.Add(((l.start + l.end) * 0.5f, 2, "L" + (i + 1) + " mid"));
            }
            foreach (var tv in DirSpy.Tracks(director))
            {
                foreach (var a in tv.acts) cand.Add(((a.t0 + a.t1) * 0.5f, 1, tv.id + " " + a.clip));
                for (int i = 0; i < tv.spans.Count; i++)
                {
                    var s = tv.spans[i]; float end = i + 1 < tv.spans.Count ? tv.spans[i + 1].t0 : dur;
                    if (s.kind == "Walk") cand.Add(((s.t0 + end) * 0.5f, 2, tv.id + " walking"));
                    else if (s.kind == "Sit") { cand.Add((Mathf.Min(s.t0 + 1.2f, end - 0.1f), 1, tv.id + " sitting")); cand.Add((s.t0 + 0.35f, 4, tv.id + " sitting down")); }
                    else if (i > 0 && tv.spans[i - 1].kind == "Sit") cand.Add((s.t0 + 0.9f, 3, tv.id + " stood up"));
                    else if (i > 0 && tv.spans[i - 1].kind == "Walk") cand.Add((s.t0 + 0.6f, 3, tv.id + " arrived"));
                }
            }
            try
            {
                foreach (var o in director.Rig.DebugShots())
                {
                    var s = o as string; if (s == null) continue; int sp = s.IndexOf(' ');
                    if (sp > 0 && float.TryParse(s.Substring(0, sp), NumberStyles.Float, CI, out var ct) && ct > 0.1f) cand.Add((ct + 0.3f, 3, "cut " + s.Substring(sp + 1).Split(' ')[0]));
                }
            }
            catch { }
            foreach (var fb in director.ClipFallbacks) cand.Add((fb.t + 0.4f, 1, fb.who + " MISSING " + fb.name));   // [lint] the nod that stands in for a missing clip
            cand.Add((0.6f, 4, "start")); cand.Add((Mathf.Max(0, dur - 0.4f), 5, "end"));
            cand.Sort((a, b) => a.pri != b.pri ? a.pri.CompareTo(b.pri) : a.t.CompareTo(b.t));
            var pick = new List<(float t, string label)>();
            foreach (var c in cand)
            {
                float t = Mathf.Clamp(c.t, 0, dur);
                bool near = false; foreach (var p in pick) if (Mathf.Abs(p.t - t) < 0.45f) near = true;
                if (near) continue;
                pick.Add((t, c.label));
                if (pick.Count >= max) break;
            }
            pick.Sort((a, b) => a.t.CompareTo(b.t));
            return pick;
        }

        // ------------------------------------------------------------------ review render
        public class ReviewArgs
        {
            public List<float> times; public string[] views = { "shot", "front", "side" }; public int width = 1500, maxH = 1500, max = 12;
            public string who; public float step = 0.2f; public bool check = true, skin = true, skeleton = true;
            /// <summary>[onion skin] OPT-IN: 0 = off (default, the sheet is unchanged). N >= 2 = N ghost skeletons from t - span
            /// to t + span (blue = before, red = after) + head / hand / foot / hips trails, so one tile shows timing and arcs.</summary>
            public int ghosts = 0; public float span = 0.5f;
            /// <summary>[clip probe] OPT-IN x-ray: the subject's forearm / hand / finger vertices drawn on every view (cyan = left
            /// arm, yellow = right arm) and every vertex INSIDE her body (real posed mesh, skin + clothes) as a red dot, with the
            /// depth in the tile label. Use it with the views front, side, back, top, 3q to check every side.</summary>
            public bool clip = false;
        }

        struct Seg { public Vector2 a, b; public Color32 c; public int w; }

        // ---------------- [onion skin] ----------------
        static readonly string[] TrailParts = { "Hips", "Head", "LeftHand", "RightHand", "LeftFoot", "RightFoot" };
        /// <summary>World points of one ghost: every skeleton chain node (NaN = no bone), then the trail parts.</summary>
        static Vector3[] GhostPoints(Body b)
        {
            var l = new List<Vector3>(); var nan = new Vector3(float.NaN, float.NaN, float.NaN);
            foreach (var chain in Body.Skeleton) foreach (var n in chain) { var tr = b.T(n); l.Add(tr ? tr.position : nan); }
            foreach (var n in TrailParts) { if (n == "Head") { l.Add(b.HeadCenter); continue; } var tr = b.T(n); l.Add(tr ? tr.position : nan); }
            return l.ToArray();
        }
        static bool Ok(Vector3 p) => !float.IsNaN(p.x);
        static Color32 GhostCol(float u, float fade)   // u 0 = first ghost (blue) .. 1 = last (red); fade toward the sheet grey
        {
            var c = Color.Lerp(new Color(0.25f, 0.55f, 1f), new Color(1f, 0.3f, 0.25f), u);
            return Color.Lerp(new Color(0.17f, 0.18f, 0.21f), c, fade);
        }
        /// <summary>Ghost skeletons (thin) + trails (thick) projected with proj; trailsOnly for the film frame.</summary>
        void GhostSegs(List<Vector3[]> G, Func<Vector3, Vector2?> proj, bool trailsOnly, List<Seg> outSegs)
        {
            int n = G.Count, nTrail = TrailParts.Length, nSkel = G[0].Length - nTrail;
            for (int g = 0; g < n && !trailsOnly; g++)
            {
                float u = n > 1 ? g / (n - 1f) : 0.5f, fade = 0.8f + 0.2f * (1f - Mathf.Abs(u * 2f - 1f));   // strong colours: grey-faded lines vanished over the rendered body
                var col = GhostCol(u, fade); int k = 0;
                foreach (var chain in Body.Skeleton)
                {
                    Vector2? prev = null;
                    foreach (var _ in chain)
                    {
                        var p = G[g][k++]; Vector2? q = Ok(p) ? proj(p) : null;
                        if (prev.HasValue && q.HasValue) outSegs.Add(new Seg { a = prev.Value, b = q.Value, c = col, w = 2 });
                        if (q.HasValue) prev = q;
                    }
                }
            }
            for (int pi = 0; pi < nTrail; pi++)
                for (int g = 1; g < n; g++)
                {
                    var p0 = G[g - 1][nSkel + pi]; var p1 = G[g][nSkel + pi]; if (!Ok(p0) || !Ok(p1)) continue;
                    var a = proj(p0); var b = proj(p1); if (!a.HasValue || !b.HasValue) continue;
                    float u = (g - 0.5f) / Mathf.Max(1, n - 1);
                    outSegs.Add(new Seg { a = a.Value, b = b.Value, c = GhostCol(u, 1f), w = 2 });
                    if (g == 1) outSegs.Add(new Seg { a = a.Value + new Vector2(-2, -2), b = a.Value + new Vector2(2, 2), c = GhostCol(0, 1f), w = 2 });
                    outSegs.Add(new Seg { a = b.Value + new Vector2(-2, -2), b = b.Value + new Vector2(2, 2), c = GhostCol(u, 1f), w = 2 });   // a tick at every sample: spacing = speed
                }
        }

        public IEnumerator Review(ReviewArgs A, bool portrait, Action<Dictionary<string, object>> done)
        {
            Running = true;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Dictionary<string, object> check = null;
            if (A.check) yield return PoseCheck(0, director.Duration, A.step, A.who, A.skin, r => check = r);
            Running = true;

            var times = new List<(float t, string label)>();
            if (A.times != null && A.times.Count > 0) foreach (var t in A.times) times.Add((Mathf.Clamp(t, 0, director.Duration), "")); else times = AutoTimes(Mathf.Clamp(A.max, 1, 24));
            var views = new List<string>(); foreach (var v in A.views) { var s = v.Trim().ToLowerInvariant(); if (s.Length > 0 && !views.Contains(s)) views.Add(s); }
            if (views.Count == 0) views.Add("shot");

            // ---- layout ----
            float shotAsp = portrait ? 9f / 16f : 16f / 9f, inspAsp = 0.75f;
            int nInsp = 0; foreach (var v in views) if (v != "shot") nInsp++;
            float unit = (views.Contains("shot") ? shotAsp : 0) + nInsp * inspAsp;
            int cols = times.Count <= 1 ? 1 : Mathf.Max(1, Mathf.Min(times.Count, Mathf.FloorToInt((A.width - 8) / (unit * 200f + 8))));
            int tileH = Mathf.Clamp(Mathf.FloorToInt(((A.width - 8f) / cols - 8f) / unit), 120, 420);
            int shotW = Mathf.RoundToInt(tileH * shotAsp) & ~1, inspW = Mathf.RoundToInt(tileH * inspAsp) & ~1;
            int cellW = (views.Contains("shot") ? shotW : 0) + nInsp * inspW + 2 * Mathf.Max(0, views.Count - 1);
            const int lblH = 3 * (ReviewCanvas.CharH + 2) + 4;
            int cellH = lblH + tileH;
            int rowsPer = Mathf.Max(1, (A.maxH - 8) / (cellH + 8));
            int perPage = rowsPer * cols;
            int pages = Mathf.CeilToInt(times.Count / (float)perPage);

            // characters: skin every frame while rendering off-screen
            var smrs = new List<(SkinnedMeshRenderer r, bool v)>();
            foreach (var tv in DirSpy.Tracks(director)) if (tv.ch) foreach (var r in tv.ch.GetComponentsInChildren<SkinnedMeshRenderer>(true)) { smrs.Add((r, r.updateWhenOffscreen)); r.updateWhenOffscreen = true; }

            var c = NewCtx(A.who);
            EnsureInsp();
            var images = new List<object>(); var tiles = new List<object>();
            int idx = 0;
            for (int pg = 0; pg < pages; pg++)
            {
                int nHere = Mathf.Min(perPage, times.Count - idx);
                int rows = Mathf.CeilToInt(nHere / (float)cols), colsHere = Mathf.Min(cols, nHere);
                int W = 8 + colsHere * (cellW + 8), H = 8 + rows * (cellH + 8);
                var sheet = new Texture2D(W, H, TextureFormat.RGB24, false);
                var bg = new Color32[W * H]; for (int i = 0; i < bg.Length; i++) bg[i] = new Color32(24, 25, 30, 255);
                sheet.SetPixels32(bg);
                var overlays = new List<Action<ReviewCanvas>>();
                for (int k = 0; k < nHere; k++, idx++)
                {
                    float t = times[idx].t; string label = times[idx].label;
                    int col = k % cols, row = k / cols;
                    int cx = 8 + col * (cellW + 8), cy = 8 + row * (cellH + 8);

                    // [onion skin] OPT-IN ghosts: sampled BEFORE the spring settle below (the settle jumps back in time, which
                    // resets hair / chest springs and the pose spring, so the tile itself is posed exactly as without ghosts)
                    List<Vector3[]> ghostPts = null; List<float> ghostT = null; Body gsubj = null;
                    if (A.ghosts >= 2)
                    {
                        SafeEval(t);
                        Line gl = null; try { gl = director.LineAt(t); } catch { }
                        gsubj = Subject(c, A.who, gl);
                        if (gsubj != null)
                        {
                            ghostPts = new List<Vector3[]>(); ghostT = new List<float>();
                            for (int g = 0; g < A.ghosts; g++)
                            {
                                float tg = Mathf.Clamp(t - A.span + 2f * A.span * g / (A.ghosts - 1), 0, director.Duration);
                                SafeEval(tg); ghostPts.Add(GhostPoints(gsubj)); ghostT.Add(tg);
                            }
                        }
                    }

                    // pose (settle springs like playback), wait one engine frame, pose again, render
                    for (int i = 0; i < 6; i++) SafeEval(Mathf.Max(0, t - 0.1f + i * 0.02f));
                    SafeEval(t);
                    yield return null;
                    SafeEval(t);
                    int before = c.issues.Count;
                    try { Sample(c, t); } catch (Exception e) { Debug.LogWarning("ClaudeReview: " + e.Message); }
                    var here = c.issues.GetRange(before, c.issues.Count - before);
                    here.Sort((a, b) => b.sev.CompareTo(a.sev));

                    Line line = null; try { line = director.LineAt(t); } catch { }
                    var subj = Subject(c, A.who, line);
                    // [clip probe] the real-mesh test on the subject as posed for this tile
                    ClipProbe clipP = null; List<ClipProbe.Hit> clipH = null;
                    if (A.clip && subj != null)
                    {
                        try
                        {
                            clipP = ClipTrace.For(subj.ch); clipH = clipP.Check(true);
                            foreach (var ch0 in clipH)
                            {
                                var h = ch0; if (h.depth * 100f < .3f) continue;
                                var loc = clipP.Local(h.deepest);
                                here.Insert(0, new Issue { t = t, sev = h.depth > .01f ? 45 : 25, who = SubjId(c, subj), at = h.deepest,
                                    what = "CLIP " + (h.side == 0 ? "L " : "R ") + h.part + " " + (h.depth * 100f).ToString("0.0", CI) + " cm into " + h.surf,
                                    detail = h.count + " vertices inside; deepest at x " + loc.x.ToString("0", CI) + " y " + loc.y.ToString("0", CI) + " z " + loc.z.ToString("0", CI) + " cm (her frame)" });
                            }
                        }
                        catch (Exception ex) { Debug.LogWarning("ClaudeReview clip: " + ex.Message); clipP = null; }
                    }
                    void ClipDots(Func<Vector3, Vector2?> projF, List<Seg> outS)
                    {
                        if (clipP == null) return;
                        foreach (var xr in clipP.Xray) { var qq = projF(xr.p); if (qq.HasValue) outS.Add(new Seg { a = qq.Value, b = qq.Value + new Vector2(1, 1), c = xr.side == 0 ? new Color32(60, 230, 255, 255) : new Color32(255, 230, 60, 255), w = 2 }); }
                        foreach (var xi in clipP.Inside) { var qq = projF(xi.p); if (qq.HasValue) outS.Add(new Seg { a = qq.Value - new Vector2(1, 1), b = qq.Value + new Vector2(2, 2), c = new Color32(255, 30, 30, 255), w = xi.d > .01f ? 5 : 3 }); }
                    }
                    if (ghostPts != null && (subj == null || subj.ch != gsubj.ch)) ghostPts = null;   // [onion skin] another subject at t: no ghosts
                    string shotName = director.Rig != null ? director.Rig.LastShot : "";
                    int x = cx;
                    foreach (var v in views)
                    {
                        int tw = v == "shot" ? shotW : inspW;
                        var segs = new List<Seg>(); var marks = new List<(Vector2 p, Color32 c)>(); string tag = v.ToUpperInvariant();
                        if (v == "shot")
                        {
                            RenderInto(shotCam, sheet, tw, tileH, x, H - (cy + lblH) - tileH, true);
                            if (clipP != null) { int twc = tw; ClipDots(p => ProjShot(p, twc, tileH), segs); tag += " +xray"; }
                            if (ghostPts != null)   // [onion skin] trails only on the film frame (it stays readable)
                            {
                                int tww0 = tw;
                                GhostSegs(ghostPts, p => ProjShot(p, tww0, tileH), true, segs);
                                tag += " +trails";
                            }
                            foreach (var iss in here) if (iss.at.HasValue) { var sp = ProjShot(iss.at.Value, tw, tileH); if (sp.HasValue) marks.Add((sp.Value, iss.sev >= 30 ? new Color32(255, 50, 50, 255) : new Color32(255, 170, 40, 255))); }
                        }
                        else if (subj != null)
                        {
                            if (!SetupView(v, subj, tw, tileH, ghostPts)) { tag += " ?"; }
                            else
                            {
                                var hidden = HideRoom(); float vhs = Shader.GetGlobalFloat("_PolyVHS"), fx = Shader.GetGlobalFloat("_PolyFx");
                                Shader.SetGlobalFloat("_PolyVHS", 0f); Shader.SetGlobalFloat("_PolyFx", 0f);
                                RenderInto(insp, sheet, tw, tileH, x, H - (cy + lblH) - tileH, false);
                                Shader.SetGlobalFloat("_PolyVHS", vhs); Shader.SetGlobalFloat("_PolyFx", fx);
                                foreach (var h in hidden) if (h.r) h.r.shadowCastingMode = h.m;
                                if (ghostPts != null) { int tw1 = tw; GhostSegs(ghostPts, p => Proj(p, tw1, tileH), false, segs); tag += " +ghosts"; }   // [onion skin] under the current skeleton
                                if (A.skeleton) Skeleton(subj, tw, tileH, segs);
                                if (clipP != null) { int twc = tw; ClipDots(p => Proj(p, twc, tileH), segs); tag += " +xray"; }
                                if (v != "top") { var f0 = Proj(subj.ch.transform.position - subj.Rt * 3, tw, tileH); var f1 = Proj(subj.ch.transform.position + subj.Rt * 3 + subj.Fw * 0.001f, tw, tileH); var ff = Proj(subj.ch.transform.position - subj.Fw * 3, tw, tileH); var fb = Proj(subj.ch.transform.position + subj.Fw * 3, tw, tileH);
                                    var A0 = v == "side" || v == "left" ? ff : f0; var A1 = v == "side" || v == "left" ? fb : f1; segs.Insert(0, new Seg { a = A0, b = A1, c = new Color32(60, 220, 90, 255) }); }
                                foreach (var iss in here) if (iss.at.HasValue && iss.who == SubjId(c, subj)) { var p = Proj(iss.at.Value, tw, tileH); marks.Add((p, iss.sev >= 30 ? new Color32(255, 50, 50, 255) : new Color32(255, 170, 40, 255))); }
                            }
                        }
                        else tag += " (no subject)";
                        int ox = x, oy = cy + lblH; string tg = tag; var sg = segs; var mk = marks; int tww = tw;
                        overlays.Add(cv =>
                        {
                            cv.Clip(ox, oy, tww, tileH);   // nothing of this tile may draw over its neighbours
                            foreach (var s in sg) cv.Line(ox + s.a.x, oy + s.a.y, ox + s.b.x, oy + s.b.y, s.c, s.w > 0 ? s.w : 2);
                            foreach (var m in mk)
                            {   // off-tile problem points (e.g. a face off-screen) sit on the tile edge
                                float px2 = Mathf.Clamp(m.p.x, 9, tww - 10), py2 = Mathf.Clamp(m.p.y, 9, tileH - 10);
                                cv.Ring(ox + px2, oy + py2, 7, m.c); cv.Ring(ox + px2, oy + py2, 8, m.c);
                            }
                            cv.Text(ox + 3, oy + 3, tg, new Color32(255, 255, 255, 255), tww - 6);
                            cv.Frame(ox, oy, tww, tileH, new Color32(70, 72, 80, 255));
                            cv.NoClip();
                        });
                        x += tw + 2;
                    }

                    // labels
                    string l1 = t.ToString("0.00", CI) + "s" + (label.Length > 0 ? "  " + label : "") + (shotName.Length > 0 ? "  | " + shotName : "");
                    string l2 = line != null ? (line.who ?? "") + ": \"" + line.text + "\"" : "(no line)";
                    string l3; Color32 c3;
                    if (here.Count == 0) { l3 = "pose/position/framing: ok"; c3 = new Color32(110, 230, 120, 255); }
                    else { var w0 = here[0]; l3 = here.Count + " issue(s): " + w0.who + " " + w0.what + (here.Count > 1 ? "; " + here[1].what : ""); c3 = w0.sev >= 30 ? new Color32(255, 90, 80, 255) : new Color32(255, 190, 70, 255); }
                    int lx = cx, ly = cy, lw = cellW;
                    overlays.Add(cv =>
                    {
                        cv.Clip(lx, ly, lw, lblH);
                        cv.Text(lx + 2, ly + 2, l1, new Color32(255, 255, 255, 255), lw - 4, false);
                        cv.Text(lx + 2, ly + 2 + ReviewCanvas.CharH + 2, l2, new Color32(170, 200, 255, 255), lw - 4, false);
                        cv.Text(lx + 2, ly + 2 + 2 * (ReviewCanvas.CharH + 2), l3, c3, lw - 4, false);
                        cv.NoClip();
                    });
                    var tileIssues = new List<object>(); foreach (var iss in here) tileIssues.Add(iss.who + ": " + iss.what + " (" + iss.detail + ")");
                    var tileD = new Dictionary<string, object> { { "t", R2(t) }, { "label", label }, { "shot", shotName }, { "line", line != null ? line.text : null }, { "subject", subj != null ? SubjId(c, subj) : null }, { "issues", tileIssues }, { "page", pg } };
                    if (ghostPts != null)   // [onion skin] the numbers behind the picture: spacing per part between ghosts (cm)
                    {
                        int nSkel = ghostPts[0].Length - TrailParts.Length; var gd = new Dictionary<string, object>();
                        var tl = new List<object>(); foreach (var gt in ghostT) tl.Add(R2(gt)); gd["times"] = tl;
                        for (int pi = 0; pi < TrailParts.Length; pi++)
                        {
                            var sp = new List<object>(); float mx = 0f, sum = 0f; int cnt = 0;
                            for (int g = 1; g < ghostPts.Count; g++)
                            {
                                var p0 = ghostPts[g - 1][nSkel + pi]; var p1 = ghostPts[g][nSkel + pi]; if (!Ok(p0) || !Ok(p1)) continue;
                                float cm = (p1 - p0).magnitude * 100f; sp.Add(Mathf.Round(cm * 10f) / 10f); mx = Mathf.Max(mx, cm); sum += cm; cnt++;
                            }
                            gd[TrailParts[pi]] = new Dictionary<string, object> { { "spacing_cm", sp }, { "max_cm", Mathf.Round(mx * 10f) / 10f }, { "max_vs_mean", cnt > 0 && sum > 1e-4f ? Mathf.Round(mx / (sum / cnt) * 100f) / 100f : 0f } };
                        }
                        tileD["ghosts"] = gd;
                    }
                    tiles.Add(tileD);
                }
                var px = sheet.GetPixels32();
                var cvs = new ReviewCanvas(W, H, px);
                foreach (var o in overlays) o(cvs);
                sheet.SetPixels32(px);
                var jpg = sheet.EncodeToJPG(82);
                Destroy(sheet);
                images.Add(new Dictionary<string, object> { { "mime", "image/jpeg" }, { "data", Convert.ToBase64String(jpg) }, { "width", W }, { "height", H } });
            }

            foreach (var s in smrs) if (s.r) s.r.updateWhenOffscreen = s.v;
            Running = false;
            RestorePreview();
            var res = new Dictionary<string, object> { { "images", images }, { "tiles", tiles }, { "views", views }, { "ms", Mathf.RoundToInt((float)sw.Elapsed.TotalMilliseconds) } };
            if (check != null) res["check"] = check;
            done(res);
        }

        string SubjId(Ctx c, Body b) { foreach (var tv in c.tracks) if (tv.ch == b.ch) return tv.id; return "?"; }

        Body Subject(Ctx c, string who, Line line)
        {
            TrackView pick = null;
            foreach (var tv in c.tracks) if (who != null && tv.id == who) pick = tv;
            if (pick == null && line != null) foreach (var tv in c.tracks) if (tv.id == line.who && tv.state != null && tv.state.visible) pick = tv;
            if (pick == null) foreach (var tv in c.tracks) if (tv.state != null && tv.state.visible) { pick = tv; break; }
            return pick != null && c.bodies.TryGetValue(pick.ch, out var b) ? b : null;
        }

        void EnsureInsp()
        {
            if (insp) return;
            var go = new GameObject("ClaudeReviewCam"); go.transform.SetParent(transform, false);
            insp = go.AddComponent<Camera>(); insp.enabled = false;
            insp.clearFlags = CameraClearFlags.SolidColor; insp.backgroundColor = new Color(0.17f, 0.18f, 0.21f);
            insp.allowHDR = true; insp.allowMSAA = false;
            var d = insp.GetUniversalAdditionalCameraData(); d.renderPostProcessing = false; d.renderShadows = true; d.antialiasing = AntialiasingMode.None;
        }

        List<(Renderer r, ShadowCastingMode m)> HideRoom()
        {
            var l = new List<(Renderer, ShadowCastingMode)>();
            var w = world?.Invoke(); if (w == null) return l;
            foreach (var r in w.GetComponentsInChildren<Renderer>())
                if (Solids.Starts(r.gameObject.name, Solids.Hide)) { l.Add((r, r.shadowCastingMode)); r.shadowCastingMode = ShadowCastingMode.ShadowsOnly; }
            return l;
        }

        void RenderInto(Camera cam, Texture2D sheet, int w, int h, int dx, int dyBottom, bool isShot)
        {
            var rt = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32);
            var prev = cam.targetTexture;
            cam.targetTexture = rt; cam.ResetAspect();
            if (!isShot && insp.orthographic) cam.aspect = w / (float)h;
            cam.Render();
            if (isShot) UiPass.After(cam);
            var active = RenderTexture.active; RenderTexture.active = rt;
            sheet.ReadPixels(new Rect(0, 0, w, h), dx, dyBottom, false);
            RenderTexture.active = active;
            cam.targetTexture = prev; cam.ResetAspect();
            RenderTexture.ReleaseTemporary(rt);
        }

        /// <summary>Orthographic section views (only geometry from the subject's box backwards is drawn, so furniture in front
        /// never hides the body) and a perspective 3/4 view.</summary>
        bool SetupView(string v, Body b, int w, int h, List<Vector3[]> extra = null)
        {
            Vector3 fw = Flat(b.Fw).normalized, rt = Flat(b.Rt).normalized, up = Vector3.up;
            if (fw.sqrMagnitude < 0.5f) { fw = Vector3.forward; rt = Vector3.right; }
            Vector3 camDir, camUp = up;
            switch (v)
            {
                case "front": camDir = fw; break;
                case "back": camDir = -fw; break;
                case "side": case "right": camDir = rt; break;
                case "left": camDir = -rt; break;
                case "top": camDir = up; camUp = fw; break;
                case "3q": case "34": case "three_quarter": camDir = (fw * 0.72f + rt * 0.62f + up * 0.32f).normalized; break;
                default: return false;
            }
            var pts = new List<Vector3>();
            // [review fix] frame the BODY: the skeleton chain bones only. Every node of the rig (b.B) also held non-body nodes
            // that stay near the world origin while a ship deck / platform lifts the body 8 m: the body came out tiny.
            foreach (var chain in Body.Skeleton) foreach (var n in chain) { var tr = b.T(n); if (tr) pts.Add(tr.position); }
            if (pts.Count < 4) foreach (var kv in b.B) pts.Add(kv.Value.position);
            // [review fix] the floor line at the character's OWN floor (root height), not world 0: on a raised floor (a ship deck
            // 8 m up) the view used to span 0..9 m and the body came out a few pixels tall
            pts.Add(b.HeadTop); var root = b.ch.transform.position; pts.Add(new Vector3(root.x, root.y, root.z));
            if (b.Has("Hips")) { var hp = b.P("Hips"); pts.Add(new Vector3(hp.x, root.y, hp.z)); }
            if (extra != null) foreach (var arr in extra) foreach (var p in arr) if (Ok(p)) pts.Add(p);   // [onion skin] frame the ghosts too
            var f = -camDir; var r = Vector3.Cross(camUp, f).normalized; var u = Vector3.Cross(f, r).normalized;
            float minR = 1e9f, maxR = -1e9f, minU = 1e9f, maxU = -1e9f, maxD = -1e9f, minD = 1e9f;
            foreach (var p in pts) { float pr = Vector3.Dot(p, r), pu = Vector3.Dot(p, u), pd = Vector3.Dot(p, camDir); minR = Mathf.Min(minR, pr); maxR = Mathf.Max(maxR, pr); minU = Mathf.Min(minU, pu); maxU = Mathf.Max(maxU, pu); maxD = Mathf.Max(maxD, pd); minD = Mathf.Min(minD, pd); }
            float m = 0.16f; minR -= m; maxR += m; minU -= m; maxU += m;
            var centre = r * (minR + maxR) * 0.5f + u * (minU + maxU) * 0.5f;
            float asp = w / (float)h;
            if (v == "3q" || v == "34" || v == "three_quarter")
            {
                insp.orthographic = false; insp.fieldOfView = 32;
                float rad = Mathf.Max((maxU - minU) * 0.5f, (maxR - minR) * 0.5f / asp);
                float dist = rad / Mathf.Tan(16 * Mathf.Deg2Rad) + 0.1f;
                var mid = centre + camDir * (minD + maxD) * 0.5f;
                insp.transform.SetPositionAndRotation(mid + camDir * dist, Quaternion.LookRotation(f, camUp));
                insp.nearClipPlane = Mathf.Max(0.02f, dist - (maxD - minD) * 0.5f - 0.35f); insp.farClipPlane = dist + 12;
            }
            else
            {
                insp.orthographic = true;
                insp.orthographicSize = Mathf.Max((maxU - minU) * 0.5f, (maxR - minR) * 0.5f / asp);
                insp.transform.SetPositionAndRotation(centre + camDir * (maxD + 0.1f), Quaternion.LookRotation(f, camUp));
                insp.nearClipPlane = 0.01f; insp.farClipPlane = 14;
            }
            insp.aspect = asp;
            return true;
        }

        // [review fix] the tile's aspect, not the screen's: RenderInto resets the camera's aspect after the render, and every overlay
        // (skeleton, rings, onion skin, x-ray) came out squeezed toward the middle of the front / side / top / 3q tiles (x by ~0.4)
        Vector2 Proj(Vector3 p, int w, int h) { insp.aspect = w / (float)h; var vp = insp.WorldToViewportPoint(p); insp.ResetAspect(); return new Vector2(vp.x * w, (1 - vp.y) * h); }
        Vector2? ProjShot(Vector3 p, int w, int h) { shotCam.aspect = w / (float)h; var vp = shotCam.WorldToViewportPoint(p); shotCam.ResetAspect(); return vp.z > 0 ? new Vector2(vp.x * w, (1 - vp.y) * h) : (Vector2?)null; }

        void Skeleton(Body b, int w, int h, List<Seg> segs)
        {
            var spine = new Color32(80, 230, 255, 255); var left = new Color32(255, 230, 60, 255); var right = new Color32(255, 80, 220, 255);
            foreach (var chain in Body.Skeleton)
            {
                Transform prev = null; var col = chain[1].StartsWith("Left") ? left : chain[1].StartsWith("Right") ? right : spine;
                foreach (var n in chain)
                {
                    var tr = b.T(n); if (!tr) continue;
                    if (prev) segs.Add(new Seg { a = Proj(prev.position, w, h), b = Proj(tr.position, w, h), c = col });
                    prev = tr;
                }
            }
            // head direction (where the face points)
            var hc = b.HeadCenter; segs.Add(new Seg { a = Proj(hc, w, h), b = Proj(hc + b.HeadFwd * 0.25f, w, h), c = new Color32(255, 255, 255, 255) });
        }

        void OnDestroy() { foreach (var s in skins.Values) s?.Dispose(); skins.Clear(); }
    }
}
