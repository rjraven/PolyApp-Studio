// The camera, ported from Polybox Studio (06_compile.js camera verbs + 07_frame.js updateCamera): named shots framed
// from the characters, free cameras, POV, shot codes, smooth moves ("move"), transitions (cut / smooth / whip / zoom),
// timed shots ("dur") that hand back to the running shot, face shots on lines, camera shakes, bounces, punch-in focus,
// handheld breathing drift and the automatic "living camera" (CameraAuto.cs) that gives every narration line its own angle.
// Everything is a pure function of t (preview == export, frame by frame).
// Unity specifics kept from before: the dorm walls stop the camera and the lens widens so the planned framing still fits.
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public partial class CameraRig
    {
        class Kick { public float T, dur, amt; }
        class FocusEv { public float T, dur; public CamShot cam; }

        readonly Director dir;
        readonly Camera cam;
        float joltCam;
        public Camera Cam => cam;   // [sandbox rock] the world may move the finished camera (PolyWorld.OnCamera)
        ScriptModel model;
        readonly List<CamShot> shots = new List<CamShot>();
        readonly List<Kick> shakes = new List<Kick>(), bounces = new List<Kick>();
        readonly List<FocusEv> focusEvs = new List<FocusEv>();
        bool portrait; float aspect = 9f / 16f;
        float handheld = .25f, codeDutch = 3;
        // [full film] {"do":"cam_opts","handheld":0.3,"auto":false,"inside":true}: camera options that change from a moment on (one script holding several parts)
        class CamOpt { public float T; public float? handheld; public bool? auto, inside, exact; }
        readonly List<CamOpt> camOpts = new List<CamOpt>();
        bool autoGlobal = true, insideGlobal = false, exactGlobal = false;
        string losGlobal = "";   // [cam exact] "" (old per-frame pull) | "hold" | "off"
        bool ExactAt(float t) { bool v = exactGlobal; foreach (var o in camOpts) { if (o.T > t + 1e-4f) break; if (o.exact.HasValue) v = o.exact.Value; } return v; }
        bool AutoAt(float t) { bool v = autoGlobal; foreach (var o in camOpts) { if (o.T > t) break; if (o.auto.HasValue) v = o.auto.Value; } return v; }
        bool InsideAt(float t) { bool v = insideGlobal; foreach (var o in camOpts) { if (o.T > t) break; if (o.inside.HasValue) v = o.inside.Value; } return v; }
        float HandheldAt(float t) { float v = handheld; foreach (var o in camOpts) { if (o.T > t) break; if (o.handheld.HasValue) v = Mathf.Clamp(o.handheld.Value, 0, 2); } return v; }
        public Vector3 LastPosition { get; private set; } = new Vector3(0, 1.6f, 2);
        /// <summary>Name of the shot drawn last (debug / UI).</summary>
        public string LastShot { get; private set; } = "";

        readonly List<Renderer> frontWalls = new List<Renderer>();   // the dorm's see-through front wall

        public CameraRig(Director d, Camera c) { dir = d; cam = c; }

        // ---------------- build ----------------
        public void Build(ScriptModel m)
        {
            model = m;
            shots.Clear(); shakes.Clear(); bounces.Clear(); focusEvs.Clear();
            portrait = m.portrait; aspect = portrait ? 9f / 16f : 16f / 9f;
            handheld = Mathf.Clamp(m.handheld, 0, 2);
            var camCfg = m.raw != null ? m.raw.O("camera") : null;
            codeDutch = camCfg != null && camCfg.Has("dutch") ? camCfg.F("dutch", 3) : 3;
            bool autoOn = camCfg == null || camCfg.B("auto", true);
            autoGlobal = autoOn; insideGlobal = camCfg != null && camCfg.B("inside", false); camOpts.Clear();
            exactGlobal = camCfg != null && camCfg.B("exact", false);                                        // [cam exact]
            // [cam exact] OPT-IN: "camera": {"los": "hold"} = plan clear angles + one held pull-in per shot; "off" = never pull in.
            // Not set (every existing script) = the old per-frame line-of-sight pull, unchanged.
            losGlobal = camCfg != null ? (camCfg.S("los", "") ?? "").ToLowerInvariant() : "";
            GlbWorld.LosPerFrame = losGlobal != "hold" && losGlobal != "off";
            foreach (var e in m.events)
                if (e.kind == "cam_opts")
                    camOpts.Add(new CamOpt { T = e.T, handheld = e.d.Has("handheld") ? e.F("handheld") : (float?)null, auto = e.d.Has("auto") ? e.d.B("auto", true) : (bool?)null, inside = e.d.Has("inside") ? e.d.B("inside", false) : (bool?)null, exact = e.d.Has("exact") ? e.d.B("exact", true) : (bool?)null });
            camOpts.Sort((a, b) => a.T.CompareTo(b.T));
            foreach (var o in camOpts) if (o.auto == true) autoOn = true;
            cinema = CinemaStyle(m, dir);   // [cinema] also shapes hand-written over-the-shoulder shots
            animeCut = AnimeCutStyle(m, dir); if (animeCut) AnimeCutDefaults(camCfg);   // [anime cut] (CameraAnimeCut.cs)
            debugCam = camCfg != null && camCfg.B("debug", false);
            CollectBlockers();
            frontWalls.Clear();
            if (dir.World != null) foreach (var r in dir.World.GetComponentsInChildren<Renderer>(true)) if (r.gameObject.name == "WallFront") frontWalls.Add(r); // [scenes] (true: the dorm may not be the first scene)

            joltCam = Director.JoltCam(m);   // [jolt] camera share of a character's sudden beat (applied in Evaluate)
            int seq = 0;
            foreach (var e in m.events)
            {
                switch (e.kind)
                {
                    case "camera": case "cam": case "shot":
                        { var s = ParseShot(e.d, e.T); if (s != null) { s.seq = seq++; shots.Add(s); } break; }
                    case "shake": case "tremble": case "shiver":
                        if (e.who == null || e.who == "camera") shakes.Add(new Kick { T = e.T, dur = e.F("dur", .6f), amt = e.d.Has("amount") ? Mathf.Clamp(e.F("amount"), 0, 3) : 1 });
                        break;
                    case "bounce": case "kick": case "impact":
                        bounces.Add(new Kick { T = e.T, dur = e.F("dur", .5f), amt = e.d.Has("amount") ? Mathf.Clamp(e.F("amount"), 0, 3) : 1 });
                        break;
                    case "fireball":   // [impact] opt-in "impact": the hit shakes and kicks the camera on t + charge + fly
                        {
                            float fik = e.F("impact", 0);
                            if (fik > 0)
                            {
                                float fhit = e.T + Mathf.Max(0f, e.F("charge", .6f)) + Mathf.Max(.1f, e.F("fly", .45f));
                                shakes.Add(new Kick { T = fhit, dur = .5f, amt = Mathf.Clamp(.9f * fik, 0, 3) });
                                bounces.Add(new Kick { T = fhit, dur = .4f, amt = Mathf.Clamp(.8f * fik, 0, 3) });
                            }
                            break;
                        }
                    case "focus": case "zoom_face": case "punch":
                        {
                            if (e.kind == "punch" && e.d.Has("target") && e.who != null) break; // a punch between two characters is not a camera punch-in
                            string tg = e.S("who", e.S("target", dir.FirstCastId)); if (!dir.HasCast(tg)) break;
                            float dur = e.F("dur", 1.4f), z = e.F("zoom", 0);
                            focusEvs.Add(new FocusEv { T = e.T, dur = dur, cam = new CamShot { T = e.T, shot = e.S("shot", "") == "face" ? "face" : "closeup", target = tg, drift = false, zoom = z > 0 ? 1 / z : 1 } });
                            break;
                        }
                }
            }

            // per-line camera ("camera": {...} or "shot": "low" on a narration / say line) and "face": true lines
            var lineRaw = LineDicts(m);
            foreach (var l in m.lines)
            {
                lineRaw.TryGetValue(l, out var n);
                object lc = n?.Get("camera") ?? (n != null && n.Has("shot") ? (object)n.S("shot") : null);
                if (lc != null)
                {
                    var d = lc as Dictionary<string, object> ?? new Dictionary<string, object> { { "shot", lc as string ?? "closeup" } };
                    if (!d.Has("target") && !d.Has("who") && !d.Has("pos")) d["target"] = l.who;
                    var s = ParseShot(d, Mathf.Max(0, l.start - .05f)); if (s != null) { s.seq = seq++; s.face = true; shots.Add(s); }
                }
                else if (l.face || (n != null && n.Get("face") is string))
                {
                    // Polybox: "face": true -> closeup (or the named shot) on the speaker at angle 15 ("faceAngle"), then back to the running shot
                    string fs = n != null && n.Get("face") is string fstr ? fstr : "closeup";
                    string sh = NormShot(fs, out _, out _) ?? "closeup";
                    CamShot prev = null; SortShots(); foreach (var c in shots) if (c.T <= l.start + 1e-4f) prev = c;
                    shots.Add(new CamShot { T = l.start, shot = SHOTS.ContainsKey(sh) ? sh : "closeup", target = l.who, angle = n != null && n.Has("faceAngle") ? n.F("faceAngle") : 15, face = true, seq = seq++ });
                    bool back = false; foreach (var c in shots) if (c.T > l.start && c.T <= l.end + .3f && !c.face) back = true;
                    if (prev != null && !back) { var r = prev.Clone(); r.T = l.end + .05f; r.move = 0; r.transition = null; r.seq = seq++; r.ret = true; shots.Add(r); }
                }
            }

            if (autoOn) AutoDirect(m, lineRaw, ref seq);

            // timed shots ("dur"): the shot that was running comes back at the end
            SortShots();
            var baseList = new List<CamShot>(shots);
            foreach (var c in baseList)
            {
                if (c.dur <= 0) continue; float end = c.T + c.dur;
                bool Inside(CamShot o) => o != c && o.T > c.T + 1e-4f && o.T < end - 1e-4f;
                bool any = false; foreach (var o in baseList) if (Inside(o)) any = true;
                if (!c.manual && any) continue;
                CamShot prev = null; foreach (var o in baseList) if (o != c && o.T <= end + 1e-4f && !(o.manual && Inside(o))) prev = o;
                if (c.manual) shots.RemoveAll(o => !o.manual && Inside(o));
                bool exists = false; foreach (var o in baseList) if (o != c && Mathf.Abs(o.T - end) < 1e-4f) exists = true;
                if (prev != null && !exists) { var r = prev.Clone(); r.T = end; r.move = 0; r.ret = true; r.animType = null; r.dur = 0; r.transition = null; r.seq = seq++; shots.Add(r); }
            }
            SortShots();
            for (int i = 0; i < shots.Count; i++)
            {
                var c = shots[i]; c.idx = i; var nx = i + 1 < shots.Count ? shots[i + 1] : null;
                float until = nx != null ? Mathf.Max(.3f, nx.T - c.T) : Mathf.Max(.3f, dir.Duration - c.T);
                c.endT = c.dur > 0 ? c.T + c.dur : nx != null ? nx.T : dir.Duration;
                if (c.code != null) c.codeDur = c.dur > 0 ? c.dur : until;
                if (c.animType != null) c.animD = c.dur > 0 ? c.dur : c.animDur > 0 ? c.animDur : until;
            }
            if (shots.Count == 0 || shots[0].T > 0)
                shots.Insert(0, new CamShot { T = 0, shot = "wide", target = dir.FirstCastId, auto = true });
            // [cam exact] a shot the script wrote is exact when it says so, when it is a free camera ("pos"), or when
            // "camera": {"exact": true} / {"do":"cam_opts","exact":true} is on at its time. Automatic shots never are.
            // OPT-IN: nothing is exact unless the script says so (existing scripts render unchanged).
            foreach (var s in shots) s.exact = !s.auto && (s.exactSet ?? ExactAt(s.T));
            if (camCfg != null && camCfg.B("debug", false)) // "camera": {"debug": true} lists the shots in the app warnings
                foreach (var s in shots) { if (!s.offDone && s.code == null && s.pov == null && !s.pos.HasValue) FindClearAngle(s); dir.Warnings.Add("cam " + DebugShot(s)); }
        }

        void SortShots() => shots.Sort((a, b) => a.T != b.T ? a.T.CompareTo(b.T) : a.seq.CompareTo(b.seq));

        /// <summary>The raw JSON of every line (narration entries and timeline "say"), for per-line camera options.</summary>
        static Dictionary<Line, Dictionary<string, object>> LineDicts(ScriptModel m)
        {
            var r = new Dictionary<Line, Dictionary<string, object>>();
            var all = new List<Dictionary<string, object>>();
            var nar = m.raw?.L("narration"); if (nar != null) foreach (var o in nar) if (o is Dictionary<string, object> d) all.Add(d);
            var tl = m.raw?.L("timeline"); if (tl != null) foreach (var o in tl) if (o is Dictionary<string, object> d && (d.S("do", "") ?? "").ToLowerInvariant() == "say") all.Add(d);
            foreach (var l in m.lines)
                foreach (var d in all)
                    if ((d.S("text", "") ?? "") == l.text && Mathf.Abs(d.F("t", 0) - l.scriptT) < 1e-4f && !r.ContainsValue(d)) { r[l] = d; break; }
            return r;
        }

        /// <summary>A camera entry -> a shot (Polybox camera verb options).</summary>
        CamShot ParseShot(Dictionary<string, object> e, float T)
        {
            var s = new CamShot { T = T };
            s.manual = e.B("manual", false);
            s.move = Mathf.Max(0, e.F("move", 0)); s.dur = e.F("dur", 0);
            s.zoom = e.F("zoom", 1); if (s.zoom <= 0) s.zoom = 1;
            s.roll = e.Has("roll") ? e.F("roll") : e.F("dutch", 0);
            s.fov = e.F("fov", 0); s.speed = e.F("speed", 0); s.shake = e.F("shake", 0);
            if (e.Has("angle")) s.angle = e.F("angle"); if (e.Has("yaw")) s.yaw = e.F("yaw");
            if (e.Has("drift")) { s.drift = e.B("drift", true); s.driftSet = true; }
            if (e.Has("exact")) s.exactSet = e.B("exact", true);   // [cam exact]
            s.los = (e.S("los", null) ?? "").ToLowerInvariant(); if (s.los == "") s.los = null;
            s.from = e.S("from", null);
            string tr = (e.S("transition", null) ?? "").ToLowerInvariant();
            if (tr == "whip" || tr == "whip_pan" || tr == "swish") { s.transition = "whip"; if (s.move <= 0) s.move = .32f; }
            else if (tr == "zoom" || tr == "zoom_cut" || tr == "crash_zoom") { s.transition = "zoom"; if (s.move <= 0) s.move = .36f; }
            else if (tr == "smooth" || tr == "ease" || tr == "glide") { s.transition = "smooth"; if (s.move <= 0) s.move = .8f; }
            // target: id, [ids] (two shot / codes), [x, z] point
            var tg = e.Get("target") ?? e.Get("who") ?? e.Get("at");
            if (tg is string ts) s.target = ts;
            else if (tg is List<object> tl && tl.Count > 0)
            {
                if (tl[0] is double) s.targetPoint = JsonExt.Vec(tg);
                else { s.targets = new List<string>(); foreach (var o in tl) if (o is string os) s.targets.Add(os); if (s.targets.Count > 0) s.target = s.targets[0]; }
            }
            // anim: "push_in" or {"type", "strength": small | medium | big | number, "dur"}
            var an = e.Get("anim");
            if (an is string ast) s.animType = NormAnim(ast);
            else if (an is Dictionary<string, object> ad)
            {
                s.animType = NormAnim(ad.S("type", null));
                var st = ad.Get("strength"); s.animStr = st is double sd ? (float)sd : st is string ss ? (ss == "small" ? .5f : ss == "big" ? 1.7f : 1f) : 1f;
                s.animDur = ad.F("dur", 0);
            }
            if (e.Has("code"))
            {
                s.code = CameraCodes.Parse(e.S("code", "S3"));
                foreach (var w in s.code.warn) dir.Warnings.Add($"shot at {T:0.0}s: {w}");
                s.shot = "code";
                if (s.code.baseK == "W") { s.targets = null; }
                return s;
            }
            if (e.Has("pov"))
            {
                // [first person] "first": true (or "mode": "first") = HER own eyes: in front of the face, live eye height, no lag
                // [pov body 2026-11-08] "body": true / "mode": "body" = first person that shows her chest, hands and held items:
                // eye at the head centre, near clip trims the head, view tilted down ("look_h", "look_ahead", "near")
                s.body = e.B("body", false) || e.S("mode", "") == "body";
                s.first = s.body || e.B("first", false) || e.S("mode", "") == "first";
                s.lookAhead = e.F("look_ahead", .6f); s.nearClip = e.F("near", .04f);
                s.pov = e.S("pov", null); s.behind = e.F("behind", s.body ? 0f : s.first ? -.2f : .65f); s.side = e.F("side", s.first ? 0f : .3f); s.height = e.F("height", 1.62f);
                s.lag = e.F("lag", s.first ? 0f : .14f); if (e.Has("heading")) s.heading = e.F("heading"); s.keepDir = e.B("keep_dir", e.B("keepDir", false));
                if (e.Has("look_h") || e.Has("lookH")) s.lookH = e.F("look_h", e.F("lookH", 1.45f)); s.povLook = e.Get("look");
                s.shot = "pov"; return s;
            }
            if (e.Get("pos") is List<object>)
            {
                var p = JsonExt.Vec(e.Get("pos")).Value; if (((List<object>)e.Get("pos")).Count < 3) p = new Vector3(p.x, 1.6f, p.z);
                s.pos = p; s.look = e.Get("look"); if (e.Has("look_h")) s.lookH = e.F("look_h"); s.shot = "free"; return s;
            }
            string raw = e.S("shot", e.S("name", "wide"));
            string sh = NormShot(raw, out var defA, out var defR);
            if (sh == null) { dir.Warnings.Add($"Unknown shot \"{raw}\" at {T:0.0}s, using medium."); sh = "medium"; }
            if (sh == "pov") { s.pov = s.target ?? dir.FirstCastId; s.povLook = e.Get("look"); s.shot = "pov"; return s; }
            if (sh == "free") sh = "medium";
            s.shot = sh;
            if (!s.angle.HasValue && defA.HasValue) s.angle = defA;
            if (s.roll == 0 && defR != 0) s.roll = defR;
            return s;
        }

        static string NormAnim(string a)
        {
            if (string.IsNullOrEmpty(a)) return null;
            a = a.Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');
            switch (a)
            {
                case "push": case "pushin": case "dolly_in": case "dolly": return "push_in";
                case "pull": case "pullout": case "dolly_out": return "pull_out";
                case "zoomin": return "zoom_in"; case "zoomout": return "zoom_out";
                case "orbit": case "orbitl": case "arc_left": return "orbit_left"; case "orbitr": case "arc_right": return "orbit_right";
                case "crane": case "craneup": return "crane_up"; case "cranedown": return "crane_down";
                case "track_left": case "truck_left": return "slide_left"; case "track_right": case "truck_right": return "slide_right";
            }
            return a;
        }

        // ---------------- evaluation (Polybox updateCamera) ----------------
        Vector3? clampSubject; // [glb world] who the shot being clamped looks at
        Vector3 KeepInside(Vector3 p)
        {
            if (dir.World != null && dir.World.ClampCamera(ref p, clampSubject ?? p)) return p; // [glb world]
            if (dir.World == null || !dir.World.IsRoom) return p; // [scenes] open worlds: no walls
            var r = dir.World.WalkArea;
            // the cast area is ~0.35 m inside the walls; the camera may go a bit closer, and further toward +Z (front wall is see-through)
            p.x = Mathf.Clamp(p.x, r.xMin - 0.2f, r.xMax + 0.2f);
            // past the open front only near the middle: from a corner the side walls would end inside the view
            float cx = (r.xMin + r.xMax) * .5f, half = (r.xMax - r.xMin) * .5f;
            float front = Mathf.Lerp(0.3f, 0.9f, Mathf.Clamp01((half - 0.35f - Mathf.Abs(p.x - cx)) / 0.6f));
            p.z = Mathf.Clamp(p.z, r.yMin - 0.2f, r.yMax + front);
            p.y = Mathf.Clamp(p.y, 0.3f, 2.5f);
            return p;
        }

        /// <summary>A wall stopped the camera: widen the lens so the planned framing still fits (horizontal walls only;
        /// a ceiling clamp just lowers the camera, like Polybox rooms). Used by Evaluate and by the shot check.</summary>
        CamPose ClampToRoom(CamPose P)
        {
            var subj = P.subject ?? P.look;
            float before = Vector3.Distance(P.pos, subj);
            clampSubject = subj;
            var inside = KeepInside(P.pos);
            var flatOnly = new Vector3(inside.x, P.pos.y, inside.z);
            float after = Vector3.Distance(flatOnly, subj);
            if (after > 0.05f && before > after * 1.02f)
                P.fov = Mathf.Min(90f, 2f * Mathf.Atan(Mathf.Tan(P.fov * 0.5f * Mathf.Deg2Rad) * before / after) * Mathf.Rad2Deg);
            P.pos = inside;
            return P;
        }

        static CamPose Blend(CamPose a, CamPose b, float k) => new CamPose
        {
            pos = Vector3.Lerp(a.pos, b.pos, k), look = Vector3.Lerp(a.look, b.look, k), fov = Mathf.Lerp(a.fov, b.fov, k), roll = Mathf.Lerp(a.roll, b.roll, k),
            up = k < .5f ? a.up : b.up,
            subject = a.subject.HasValue || b.subject.HasValue ? Vector3.Lerp(a.subject ?? a.look, b.subject ?? b.look, k) : (Vector3?)null,
        };

        // ---- smoothness (fix for "snappy" camera, measured with /camtrace) ----
        // Causes found: (1) shots follow the subject rigidly, so the camera starts / stops at her walking speed in one frame;
        // (2) wall clamping + lens widening jumps fov / position frame to frame; (3) "ease back" / smooth moves had a fixed
        // 0.9 s even across 2-4 m (peaks 4-8 m/s, 200 deg/s); (4) automatic whip pans. Fix: the camera pose is a time-
        // smoothed version of the raw pose (deterministic: a fixed kernel over the last SmoothWin seconds, never reaching back
        // across a hard cut), moves last long enough for their travel, and the automatic director no longer whips.
        const float SmoothWin = 0.45f;   // seconds of history in the kernel
        const int SmoothTaps = 10;
        const float MaxMoveSpeed = 0.9f;  // m/s for an automatic smooth move
        const float MaxMoveTurn = 55f;    // deg/s

        /// <summary>Index of the shot active at t (-1 = none).</summary>
        int ShotIndex(float t) { int i = -1; for (int k = 0; k < shots.Count; k++) if (shots[k].T <= t) i = k; else break; return i; }

        /// <summary>Time of the last hard cut at or before t (a shot without a move): smoothing never reaches back past it.
        /// A whip / zoom cut counts as a cut that ENDS when its move ends: averaging in the frames before it made the
        /// camera land on the new shot, swing back toward the old one when the whip ended, and glide in again
        /// ("transition plays twice", measured at 20.0-20.8 s of moon_tides).</summary>
        float CutTime(float t)
        {
            for (int k = ShotIndex(t); k >= 0; k--)
            {
                var c = shots[k];
                if (k > 0 && (c.transition == "whip" || c.transition == "zoom")) { float end = c.T + Mathf.Max(EffMove(k), 0) + 0.1f; return Mathf.Min(end, t); }
                if (EffMove(k) <= 0 || k == 0) return c.T;
            }
            return 0;
        }

        /// <summary>[coach / camtrace] start times of the shots that begin with a HARD cut (no blend from the shot before):
        /// written cuts and smooth moves the rig turned into a cut. Read-only.</summary>
        public List<float> HardCutTimes()
        {
            var l = new List<float>();
            for (int k = 1; k < shots.Count; k++) if (EffMove(k) <= 0) l.Add(shots[k].T);
            return l;
        }

        /// <summary>[camtrace] why the camera is where it is at t (read-only; the same math as Evaluate, nothing is stored):
        /// shot index, hard cut at this shot's start, a written move the rig turned into a cut (and the time it would need),
        /// how far the room clamp / line-of-sight pull moved the raw shot position.</summary>
        public Dictionary<string, object> Diagnose(float t)
        {
            var d = new Dictionary<string, object>();
            int i = ShotIndex(t); d["shot"] = i;
            if (i < 0 || i >= shots.Count) return d;
            var c = shots[i];
            d["shot_t"] = c.T;
            float mv = EffMove(i);
            d["hard_cut"] = i > 0 && mv <= 0;
            d["move_turned_into_cut"] = i > 0 && c.move > 0 && mv <= 0 && !c.exact;
            d["written_move"] = c.move;
            var raw = ShotPose(c, t);
            var held = Held(c, raw);
            d["hold_pull_m"] = (held.pos - raw.pos).magnitude;
            if (!c.exact)
            {
                var clamped = ClampToRoom(held);
                d["clamp_m"] = (clamped.pos - held.pos).magnitude;
                d["fov_widened"] = clamped.fov - held.fov;
                d["los_per_frame"] = GlbWorld.LosPerFrame && dir.World != null && dir.World.HasCamBlockers;
                if (dir.World != null && dir.World.HasCamBlockers) d["los_fraction"] = dir.World.LosFraction(held.pos, held.subject ?? held.look);
            }
            return d;
        }

        /// <summary>The blend length of shot k: its "move", stretched so smooth moves never travel faster than
        /// MaxMoveSpeed / MaxMoveTurn (whips and zoom cuts keep theirs).</summary>
        float EffMove(int k)
        {
            var c = shots[k];
            if (k == 0) return c.move;
            if (c.effMove >= 0) return c.effMove;
            if (c.exact) { c.effMove = c.move; return c.effMove; }   // [cam exact] the written move: not stretched, not turned into a cut
            if (c.move <= 0)
            {
                // an automatic cut to an almost identical framing reads as a jump cut: glide there instead
                c.effMove = 0;
                if (c.auto && c.transition == null)
                {
                    var a0 = ClampToRoom(ShotPose(shots[k - 1], c.T)); var b0 = ClampToRoom(ShotPose(c, c.T));
                    float tr0 = Vector3.Distance(a0.pos, b0.pos), tu0 = Vector3.Angle(a0.look - a0.pos, b0.look - b0.pos);
                    if (tr0 < 0.8f && tu0 < 25f) c.effMove = Mathf.Clamp(Mathf.Max(0.9f, tr0 / MaxMoveSpeed * 1.5f, tu0 / MaxMoveTurn * 1.5f), 0.9f, 2f);
                }
                return c.effMove;
            }
            float m = c.move;
            if (c.transition != "whip" && c.transition != "zoom")
            {
                var a = ClampToRoom(ShotPose(shots[k - 1], c.T)); var b = ClampToRoom(ShotPose(c, c.T));
                float travel = Vector3.Distance(a.pos, b.pos);
                float turn = Vector3.Angle(a.look - a.pos, b.look - b.pos);
                float need = Mathf.Max(m, travel / MaxMoveSpeed * 1.5f, turn / MaxMoveTurn * 1.5f); // eased: peak ~1.5x mean
                // a move that would still rush (big swing around her, e.g. an "ease back" that has to dodge furniture) reads
                // as a snap: cut instead (clean editorial cut on the pause)
                m = need > 2.6f ? 0f : need;
            }
            c.effMove = m;
            return m;
        }

        /// <summary>The camera pose before smoothing / handheld / shakes (shot + transition + focus punch + room clamp).</summary>
        CamPose RawPose(float t, out CamShot c)
        {
            CamPose P; c = null;
            if (camOpts.Count > 0 && !ScriptModel.ParseOnly) GlbWorld.KeepCameraInside = InsideAt(t);   // [full film]
            int i = ShotIndex(t);
            if (i < 0)
            {
                Vector3 p0, l0; if (dir.World != null) dir.World.DefaultWide(out p0, out l0); else { p0 = new Vector3(0, 1.6f, 3); l0 = Vector3.up; }
                P = new CamPose { pos = p0, look = l0, fov = 45 };
                if (shots.Count > 0) { c = shots[0]; P = Held(c, ShotPose(c, t)); }
            }
            else
            {
                c = shots[i]; P = Held(c, ShotPose(c, t));
                float mv = EffMove(i);
                if (mv > 0 && i > 0 && t < c.T + mv)
                {
                    var Q = Held(shots[i - 1], ShotPose(shots[i - 1], t)); float u = (t - c.T) / mv;
                    if (c.transition == "whip")
                    {
                        float k = EaseIO(u); P = Blend(Q, P, k);
                        var f = P.look - P.pos; float side = ((c.idx % 2) == 0 ? 1 : -1) * 28f * Mathf.Sin(Mathf.PI * Mathf.Clamp01(u));
                        P.look = P.pos + Quaternion.AngleAxis(side, Vector3.up) * f; P.roll += side * .12f;
                    }
                    else if (c.transition == "zoom")
                    {
                        if (u < .5f) { float k = Mathf.Pow(u * 2, 2); P = Q; P.fov = Q.fov * (1 - .45f * k); }
                        else { float k = 1 - Mathf.Pow(1 - (u - .5f) * 2, 3); P.fov = P.fov * (1 + .3f * (1 - k)); }
                    }
                    else P = Blend(Q, P, EaseIO(u));
                }
            }
            // punch-in focus (Polybox "focus" / "zoom_face")
            foreach (var fc in focusEvs)
            {
                float tau = t - fc.T; if (tau < 0 || tau > fc.dur) continue;
                var F = ShotPose(fc.cam, t);
                float k = Mathf.Min(1 - Mathf.Pow(1 - Mathf.Clamp01(tau / .22f), 3), Smooth((fc.dur - tau) / .28f));
                P = new CamPose { pos = Vector3.Lerp(P.pos, F.pos, k), look = Vector3.Lerp(P.look, F.look, k), fov = Mathf.Lerp(P.fov, F.fov * .92f, k), roll = Mathf.Lerp(P.roll, 0, k), up = P.up, subject = P.subject.HasValue ? Vector3.Lerp(P.subject.Value, F.look, k) : (Vector3?)null };
            }
            return c != null && c.exact ? P : ClampToRoom(P);   // [cam exact] a written shot is never clamped or re-lensed
        }

        /// <summary>[cam exact 2026-11-09] Automatic / non-exact shots in worlds with blocking meshes: ONE pull-in for the whole shot
        /// (the closest clear distance over its start..end, sampled), never a per-frame grab-and-release, and no lens widening.
        /// "los": "off" on a shot = never pull in.</summary>
        CamPose Held(CamShot s, CamPose P)
        {
            if (s == null || s.exact || dir.World == null || !dir.World.HasCamBlockers) return P;
            string mode = s.los ?? losGlobal; if (mode != "hold") return P;   // OPT-IN only
            if (!s.losDone) { s.losDone = true; s.losK = HoldK(s); }
            if (s.losK >= .999f) return P;
            var subj = P.subject ?? P.look;
            P.pos = subj + (P.pos - subj) * s.losK;
            return P;
        }

        float HoldK(CamShot s)
        {
            float t0 = s.T, t1 = s.endT > s.T + .2f ? Mathf.Min(s.endT - .05f, s.T + 8) : s.T;
            float k = 1;
            for (int i = 0; i <= 6; i++)
            {
                float tt = Mathf.Lerp(t0, t1, i / 6f);
                var Q = ShotPose(s, tt); var subj = Q.subject ?? Q.look;
                k = Mathf.Min(k, dir.World.LosFraction(Q.pos, subj));
            }
            return k;
        }

        /// <summary>RawPose low-passed over the last SmoothWin s (raised-cosine kernel), clipped at the last hard cut.
        /// Pure function of t, so preview and export match.</summary>
        CamPose SmoothPose(float t, out CamShot c)
        {
            var P0 = RawPose(t, out c);
            if (c != null && c.exact) return P0;   // [cam exact] no smoothing lag on a written shot (its own move / anim eases)
            float cut = CutTime(t);
            float win = Mathf.Min(SmoothWin, t - cut);
            if (win < 1f / 240f) return P0;
            // explicit whips / zoom cuts and focus punches stay sharp
            if (c != null && (c.transition == "whip" || c.transition == "zoom") && t < c.T + Mathf.Max(c.move, 0.01f) + 0.1f) return P0;
            foreach (var fc in focusEvs) if (t >= fc.T && t <= fc.T + fc.dur + 0.1f) return P0;
            Vector3 pos = Vector3.zero, look = Vector3.zero; float fov = 0, roll = 0, wsum = 0;
            Vector3 subj = Vector3.zero; bool hasSubj = false;
            for (int k = 0; k < SmoothTaps; k++)
            {
                float a = k / (float)(SmoothTaps - 1);           // 0 = now, 1 = oldest
                float w = 0.5f + 0.5f * Mathf.Cos(Mathf.PI * a);  // raised cosine: recent samples weigh most
                var Pk = k == 0 ? P0 : RawPose(t - a * win, out _);
                pos += Pk.pos * w; look += Pk.look * w; fov += Pk.fov * w; roll += Pk.roll * w; wsum += w;
                if (Pk.subject.HasValue) { subj += Pk.subject.Value * w; hasSubj = true; }
            }
            var P = P0;
            P.pos = pos / wsum; P.look = look / wsum; P.fov = fov / wsum; P.roll = roll / wsum;
            if (hasSubj) P.subject = subj / wsum;
            return P;
        }

        /// <summary>Where the camera is at t (smoothed, without handheld / shakes): what "look at the camera" aims at.
        /// Pure function of t, unlike LastPosition (the previously rendered frame).</summary>
        public Vector3 PositionAt(float t) => shots.Count == 0 && cam == null ? LastPosition : SmoothPose(t, out _).pos;

        public void Evaluate(float t)
        {
            if (cam == null) return;
            CamPose P = SmoothPose(t, out var c);

            // handheld breathing drift (Polybox: "camera": {"handheld": 0-2}, default .25), scaled by distance
            float dist = Vector3.Distance(P.pos, P.subject ?? P.look);
            float hhNow = camOpts.Count > 0 ? HandheldAt(t) : handheld;   // [full film]
            if (hhNow > 0)
            {
                float hs = hhNow * Mathf.Clamp(dist / 4, .4f, 3);
                P.pos.x += Noise1(t * .9f) * .05f * hs; P.pos.y += Noise1(t * .7f + 3) * .04f * hs;
                P.look.x += Noise1(t * .6f + 7) * .035f * hs; P.look.y += Noise1(t * .8f + 11) * .03f * hs;
            }
            // camera shakes ({"do": "shake"} without "who")
            foreach (var sh in shakes)
            {
                float tau = t - sh.T; if (tau < 0 || tau > sh.dur) continue;
                float a = sh.amt * (1 - tau / sh.dur) * Mathf.Clamp(dist / 4, .5f, 2.5f);
                P.pos.x += Mathf.Sin(t * 61) * .06f * a; P.pos.y += Mathf.Sin(t * 47 + 1) * .06f * a; P.look.x += Mathf.Sin(t * 53 + 2) * .04f * a;
            }
            // impact bounce ({"do": "bounce"}): a damped vertical kick, like a heavy landing
            foreach (var b in bounces)
            {
                float tau = t - b.T; if (tau < 0 || tau > b.dur) continue;
                float env = Mathf.Exp(-tau * 7) * (1 - tau / b.dur);
                float y = -Mathf.Sin(tau * 26) * .06f * b.amt * env * Mathf.Clamp(dist / 3, .5f, 2f);
                P.pos.y += y; P.look.y += y * .4f; P.roll += Mathf.Sin(tau * 21 + 1) * 1.2f * b.amt * env;
            }
            // [jolt] the camera stretches toward what a character suddenly looks / points at and springs back; a shock pulls it
            // back a little (DirectorJolt.cs). Mostly a pan (the aim moves 3x more than the camera), never a shake.
            if (joltCam > 0f && dir != null && dir.JoltCamPull != Vector3.zero)
            {
                Vector3 jp = dir.JoltCamPull * joltCam * Mathf.Clamp(dist / 3f, .5f, 2.5f);
                Vector3 f0 = (P.look - P.pos).normalized, r0 = Vector3.Cross(Vector3.up, f0).normalized, u0 = Vector3.Cross(f0, r0);
                Vector3 pan = (r0 * jp.x + u0 * jp.y) * .2f;
                P.look += pan; P.pos += pan * .33f - f0 * (jp.z * .1f);
            }
            if (c != null && c.shake != 0) { P.pos.x += Mathf.Sin(t * 37) * .03f * c.shake; P.pos.y += Mathf.Sin(t * 29) * .03f * c.shake; }

            var fwd = P.look - P.pos; if (fwd.sqrMagnitude < 1e-8f) fwd = Vector3.forward;
            var upHint = P.up ?? Vector3.up;
            if (P.up == null && Mathf.Abs(fwd.normalized.y) > .985f) upHint = Vector3.back;
            var rot = Quaternion.LookRotation(fwd, upHint);
            if (P.roll != 0) rot *= Quaternion.Euler(0, 0, P.roll);
            // the open front wall is only see-through while the camera stands in front of it; from inside the room
            // (looking across or back) it is drawn, so the view never shows the void outside the set
            FrontWallsFor(P.pos);
            cam.transform.SetPositionAndRotation(P.pos, rot);
            cam.fieldOfView = Mathf.Clamp(P.fov, 6, 110);
            cam.nearClipPlane = P.near > 0 ? P.near : 0.03f; // [pov body]
            LastPosition = P.pos;
            LastShot = c == null ? "default" : (c.code != null ? "code " + c.code.raw : c.shot) + (c.recipe != null ? " (" + c.recipe + ")" : "") + (c.auto ? " auto" : "");
        }

        /// <summary>The dorm's open front wall: drawn only while the camera at `pos` is inside the room (also used by the
        /// preview-only free cam, FreeCam.cs; the next script evaluation sets it back for the script camera).</summary>
        public void FrontWallsFor(Vector3 pos)
        {
            foreach (var w in frontWalls)
            {
                if (w == null) continue;
                var mode = pos.z < w.bounds.min.z - .02f ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
                if (w.shadowCastingMode != mode) w.shadowCastingMode = mode;
            }
        }

        /// <summary>Debug list of the shots (time, kind, angle) for the UI / MCP.</summary>
        public List<object> DebugShots()
        {
            var r = new List<object>();
            foreach (var s in shots) r.Add(DebugShot(s));
            return r;
        }

        static string DebugShot(CamShot s) =>
            $"{s.T:0.00} {(s.code != null ? "code " + s.code.raw : s.shot)} {(s.angle.HasValue ? "angle " + s.angle.Value.ToString("0") : "")} {(s.roll != 0 ? "roll " + s.roll.ToString("0") : "")} {(s.zoom != 1 ? "zoom " + s.zoom.ToString("0.##") : "")} {(s.animType ?? "")} {(s.move > 0 ? "move " + s.move.ToString("0.00") : "")} {s.transition ?? ""} {(s.offDone && (s.off != 0 || s.zk != 1) ? $"off {s.off:0.00} zk {s.zk:0.00}" : "")} {(s.auto ? "auto: " + s.recipe : "")}".Replace("  ", " ").Trim();
    }
}
