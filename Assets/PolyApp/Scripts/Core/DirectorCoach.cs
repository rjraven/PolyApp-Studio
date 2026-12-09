// DirectorCoach.cs - [coach] "/coach": ONE read-only call that turns the loaded script into a PASS / FAIL checklist with
// the fix for every failure, so a smaller model has a number and a next step for each directing rule (LESSON STUDIO
// L19 / L20). Script-level only (spans, shots, lines): nothing is rendered, nothing is changed. Parts inside the
// top-level "alive": {"off": [[t0, t1]]} windows are on-purpose WRONG beats and are not reported.
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public partial class Director
    {
        /// <summary>[scenes] Is this cast member in the scene that plays at t? (true without scenes)</summary>
        public bool InScene(string id, float t) => Stage == null || Stage.CastIn(id, t);

        static float CoachSegDist(Vector2 p, Vector2 a, Vector2 b, out float u)
        {
            var ab = b - a; u = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
            return Vector2.Distance(p, a + ab * u);
        }

        /// <summary>brief = only the verdict and the failed checks (a pass is then one line in total).</summary>
        public Dictionary<string, object> Coach(bool brief = false)
        {
            if (M == null) return new Dictionary<string, object> { { "error", "no script" } };
            float D = Duration;
            var checks = new List<object>(); var todo = new List<object>(); int fails = 0;
            void Check(string name, bool pass, string value, List<object> items, string fix)
            {
                var c = new Dictionary<string, object> { { "check", name }, { "result", pass ? "PASS" : "FAIL" }, { "value", value } };
                if (!pass) { fails++; if (items != null && items.Count > 0) c["items"] = items; c["fix"] = fix; todo.Add(name + " -> " + fix); }
                if (pass) checks.Add("PASS " + name + ": " + value); else checks.Add(c);   // a pass is one short line
            }

            // on-purpose WRONG parts
            var off = new List<Vector2>();
            if (M.raw != null && M.raw.Get("alive") is Dictionary<string, object> al && al.Get("off") is List<object> ol)
                foreach (var o in ol)
                    if (o is List<object> w && w.Count >= 2)
                    {
                        try { off.Add(new Vector2(M.ToTime(System.Convert.ToSingle(w[0])) - 0.5f, M.ToTime(System.Convert.ToSingle(w[1])))); } catch { }
                    }
            // "alive": {"from": t} = everything before t is an on-purpose frozen part too (L16)
            if (M.raw != null && M.raw.Get("alive") is Dictionary<string, object> al2 && al2.Has("from"))
            {
                try { off.Add(new Vector2(-1f, M.ToTime(System.Convert.ToSingle(al2.Get("from"))))); } catch { }
            }
            bool InOff(float t) { foreach (var w in off) if (t >= w.x - 1e-3f && t <= w.y + 1e-3f) return true; return false; }

            // 1. load warnings
            var warn = new List<object>();
            foreach (var s in Warnings)
            {
                if (s.IndexOf("walking straight") >= 0) continue;
                // "17.4s corvin: ..." / "[anticlip] 17.4s ...": a warning timed inside an on-purpose WRONG part is not counted
                var wm = System.Text.RegularExpressions.Regex.Match(s, @"(\d+(?:\.\d+)?)s\b");
                if (wm.Success && float.TryParse(wm.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float wt) && InOff(wt)) continue;
                warn.Add(s);
            }
            Check("load warnings", warn.Count == 0, warn.Count + " (hill walks 'walking straight' are not counted)", warn,
                "Fix each one: a warning means the engine dropped or changed what you wrote.");

            // 2. alive / statues / loops / lockstep (script text)
            bool allPerf = AllPerformCast;   // [perform] performers keep moving by themselves (body keys, emphasis accents, idle life)
            bool alive = (M.raw != null && M.raw.Has("alive")) || allPerf;
            Check("alive switched on", alive, allPerf ? "performer cast: body keys + idle life (no alive clips)" : alive ? "script top has \"alive\"" : "missing", null,
                "Add \"alive\": true at the script top (people holding a blade: {\"pool\": [\"mx_idle_weight_shift\", \"mx_idle_breathing\", \"mx_idle_bored\"]}).");
            var notes = DirectorNotes(6f, 12f, 5f);
            List<object> N(string k) => notes.TryGetValue(k, out var v) && v is List<object> l ? l : new List<object>();
            Check("no statue", N("statues").Count == 0, N("statues").Count + " people with nothing written for 6 s or more", N("statues"),
                "Give each listed person a clip, a look or a walk in that range, or switch \"alive\" on for them.");
            Check("no loop over 12 s", N("loops").Count == 0, N("loops").Count + " long loops", N("loops"),
                "End the play with \"until\" after 8-10 s and start another clip (or the same one with another \"speed\").");
            Check("no lockstep", N("lockstep").Count == 0, N("lockstep").Count + " pairs start the same clip together", N("lockstep"),
                "Move one start 0.3-1 s later or give it another \"speed\".");

            // 3. shots
            var shots = new List<KeyValuePair<float, string>>();
            foreach (var o in Rig != null ? Rig.DebugShots() : new List<object>())
            {
                string str = o as string; if (string.IsNullOrEmpty(str)) continue; int sp = str.IndexOf(' ');
                string head = sp < 0 ? str : str.Substring(0, sp), desc = sp < 0 ? "" : str.Substring(sp + 1);
                if (float.TryParse(head, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float st)) shots.Add(new KeyValuePair<float, string>(st, desc));
            }
            var longS = new List<object>(); var rep = new List<object>(); float longest = 0f; int counted = 0; float sum = 0f;
            for (int i = 0; i < shots.Count; i++)
            {
                float a = shots[i].Key, b = i + 1 < shots.Count ? shots[i + 1].Key : D;
                if (InOff(a + 0.1f)) continue;
                counted++; sum += b - a; longest = Mathf.Max(longest, b - a);
                if (b - a > 5f) longS.Add($"{a:0.0}-{b:0.0} s ({b - a:0.0} s): {shots[i].Value}");
                if (i > 0 && !InOff(shots[i - 1].Key + 0.1f) && shots[i].Value == shots[i - 1].Value && !shots[i].Value.StartsWith("free") && !shots[i].Value.StartsWith("pov")) rep.Add($"{a:0.0} s: {shots[i].Value} again");
            }
            Check("a new shot every 2-4 s", longS.Count == 0, $"{counted} shots, average {(counted > 0 ? sum / counted : 0f):0.0} s, longest {longest:0.0} s (limit 5 s)", longS,
                "Add a camera event with another shot type inside each listed range (at a word, never inside a spoken line).");
            Check("no shot twice in a row", rep.Count == 0, rep.Count + " repeats", rep, "Change the shot type, or the \"angle\" by 30 degrees or more.");
            var cutIn = new List<object>();
            foreach (var l in M.lines)
            {
                if (!l.isSay || InOff(l.start)) continue;
                foreach (var s in shots) if (s.Key > l.start + 0.15f && s.Key < l.end - 0.15f) cutIn.Add($"{s.Key:0.0} s cuts inside {l.who}'s line ({l.start:0.0}-{l.end:0.0} s)");
            }
            Check("no cut inside a spoken line", cutIn.Count == 0, cutIn.Count + " cuts", cutIn, "Move the camera event to the line start (a cut ends the bubble text), or split the line.");

            // 4. walks
            var walkRows = new List<object>(); var late = new List<object>(); var moved = new List<object>(); var crowd = new List<object>();
            var sceneT = new List<float>(); foreach (var e in M.events) if (e.kind == "scene") sceneT.Add(e.T);
            foreach (var tr in tracks)
            {
                string id = tr.def.id;
                foreach (var s in tr.spans)
                {
                    if (s.kind != SpanKind.Walk) continue;
                    Ev src = null; foreach (var x in tr.spans) if (x.kind == SpanKind.Stand && x.src != null && Mathf.Abs(x.t0 - s.t1) < 0.02f) { src = x.src; break; }
                    walkRows.Add($"{id}: {s.t0:0.00}-{s.t1:0.00} s ({s.t1 - s.t0:0.0} s) [{s.p0.x:0.0}, {s.p0.z:0.0}] -> [{s.p1.x:0.0}, {s.p1.z:0.0}]");
                    if (InOff(s.t0)) continue;
                    foreach (var st in sceneT) if (st > s.t0 + 0.05f && st < s.t1 - 0.05f) late.Add($"{id}: still walking at the scene change {st:0.0} s (would arrive {s.t1:0.0} s) - the cut drops the rest of the walk");
                    if (src != null)
                    {
                        // a waypoint chain (the next leg written within 1 s of the leg before it) queues on purpose
                        bool chain = false;
                        foreach (var e in M.events) if (e != src && e.who == id && (e.kind == "walk" || e.kind == "run" || e.kind == "go") && e.T <= src.T && src.T - e.T < 1f) chain = true;
                        // [walk turn-in] a performer's on-the-spot turn before the walk starts it later on purpose
                        float turnIn = 0f;
                        foreach (var x in tr.spans) if (x.kind == SpanKind.Stand && x.src == src && Mathf.Abs(x.t0 + x.turnDur - s.t0) < 0.02f) turnIn = x.turnDur;
                        if (s.t0 > src.T + 0.1f + turnIn && !chain) late.Add($"{id}: the walk written at {src.T:0.0} s starts at {s.t0:0.0} s (the walk before it was still going)");
                        var wv = JsonExt.Vec(src.d.Get("to"));
                        if (wv.HasValue)
                        {
                            float mv = Vector2.Distance(new Vector2(wv.Value.x, wv.Value.z), new Vector2(s.p1.x, s.p1.z));
                            if (mv > 0.3f) moved.Add($"{id} {src.T:0.0} s: target [{wv.Value.x:0.0}, {wv.Value.z:0.0}] ends {mv:0.0} m away at [{s.p1.x:0.0}, {s.p1.z:0.0}]");
                        }
                    }
                    foreach (var e in M.events)
                        if (e.who == id && (e.kind == "play" || e.kind == "action" || e.kind == "turn" || (e.kind == "reach" && !e.d.B("local", false))) && e.T > s.t0 + 0.05f && e.T < s.t1 - 0.2f)
                            late.Add($"{id}: \"{e.kind}\" written at {e.T:0.0} s, but he is walking until {s.t1:0.0} s");
                    foreach (var ot in tracks)
                    {
                        if (ot == tr || ot.def.hidden || !InScene(ot.def.id, s.t0) || !InScene(id, s.t0)) continue;
                        Span os = null; foreach (var x in ot.spans) if (x.t0 <= s.t0 + 1e-3f && (os == null || x.t0 >= os.t0)) os = x;
                        if (os == null || os.kind == SpanKind.Walk) continue;
                        var op = os.kind == SpanKind.Sit ? os.p1 : os.p0;
                        float dl = CoachSegDist(new Vector2(op.x, op.z), new Vector2(s.p0.x, s.p0.z), new Vector2(s.p1.x, s.p1.z), out float u);
                        if (dl < 0.9f && u > 0.02f && u < 0.98f)
                            crowd.Add($"{id} {s.t0:0.0} s: {ot.def.id} stands {dl:0.00} m from the walk line (needs 0.9 m)");
                    }
                }
            }
            Check("walks start and end when written", late.Count == 0, late.Count + " timing problems", late,
                "Read \"walks\" below for the real times. Move the next event after the arrival, or start the walk earlier. A walk must end before a scene change.");
            Check("walk targets on open ground", moved.Count == 0, moved.Count + " targets moved by the engine", moved,
                "Write a target at least 1 m from walls and furniture (the listed end point is free), and your own waypoint at the corner.");
            Check("nobody on a walk line", crowd.Count == 0, crowd.Count + " people closer than 0.9 m to a walk line", crowd,
                "Split the walk in two with a waypoint 1 m beside that person, or move the person before the walk.");

            // 4b. look targets the head cannot reach (the head turns 70 degrees; the body does not follow a "look")
            var behind = new List<object>();
            Span SpanAt(Track k, float tt) { Span r = null; foreach (var x in k.spans) if (x.t0 <= tt && (r == null || x.t0 >= r.t0)) r = x; return r; }
            Vector3 PosAt(Span x, float tt) => x.kind == SpanKind.Walk ? Vector3.Lerp(x.p0, x.p1, Mathf.InverseLerp(x.t0, x.t1, tt)) : x.p0;
            foreach (var e in M.events)
            {
                if (e.kind != "look" || e.who == null || InOff(e.T) || !byId.TryGetValue(e.who, out var lt) || !InScene(e.who, e.T)) continue;
                var ls = SpanAt(lt, e.T + 0.3f); if (ls == null || ls.kind != SpanKind.Stand) continue;
                Vector3? tp = null; var la = e.d.Get("at");
                if (la is string lid) { if (!byId.TryGetValue(lid, out var ot2) || !InScene(lid, e.T)) continue; var os2 = SpanAt(ot2, e.T); if (os2 != null) tp = PosAt(os2, e.T); }
                else tp = JsonExt.Vec(la);
                if (!tp.HasValue) continue;
                var dv = tp.Value - ls.p0; if (new Vector2(dv.x, dv.z).magnitude < 0.3f) continue;
                float want = Mathf.Atan2(dv.x, dv.z) * Mathf.Rad2Deg, offA = Mathf.Abs(Mathf.DeltaAngle(ls.yaw1, want));
                if (offA > 100f) behind.Add($"{e.who}, look written at t {e.scriptT:0.0}: the target is {offA:0} deg from where the body faces - write {{\"t\": {e.scriptT - 0.1f:0.0}, \"do\": \"turn\", \"who\": \"{e.who}\", \"facing\": {want:0}}}");
            }
            Check("look targets in front of the body", behind.Count == 0, behind.Count + " look targets over 100 deg from the body (the head turns 70)", behind,
                "Add the listed \"turn\" just before each look, or look at something in front.");

            // 4c. [snap] look / place / turn are (near) instant: 0.02-0.35 s AFTER a hard cut they read as a jump inside the new
            // shot (file 14, measured with /motion fps 60). ON the cut (same t) or before it is fine.
            var afterCut = new List<object>();
            var hard = Rig != null ? Rig.HardCutTimes() : new List<float>();
            foreach (var e in M.events)
            {
                if (e.who == null || InOff(e.T)) continue;
                if (e.kind != "look" && e.kind != "place" && e.kind != "turn" && e.kind != "face") continue;
                foreach (var ct in hard)
                {
                    float dt = e.T - ct;
                    if (dt >= 0.02f && dt <= 0.35f) { afterCut.Add($"{e.who} \"{e.kind}\" written at t {e.scriptT:0.00} plays at {e.T:0.00} s, {dt:0.00} s after the cut at {ct:0.00} s - move it onto that cut"); break; }
                }
            }
            Check("no look / turn / place just after a cut", afterCut.Count == 0, afterCut.Count + " jumps inside a new shot", afterCut,
                "Give each listed event the same t as the cut (or put it 0.4 s+ later as a visible move).");

            // 5. sound effects
            int sfxN = 0; foreach (var e in M.events) if (e.kind == "sfx" || e.kind == "sound") sfxN++;
            float perMin = D > 1f ? sfxN / (D / 60f) : 0f;
            Check("sound effects sparing", perMin <= 10.5f, $"{sfxN} in {D:0} s = {perMin:0.0} per minute (rule: 10 or fewer)", null,
                "Keep sounds for physical events only (a hit, a door, a fall); remove the rest.");

            if (brief)
            {
                var failed = new List<object>(); foreach (var c in checks) if (!(c is string)) failed.Add(c);
                return new Dictionary<string, object>
                {
                    { "verdict", fails == 0 ? "PASS " + checks.Count + " of " + checks.Count + " (script level) - now measure" : fails + " FAIL of " + checks.Count },
                    { "failed", failed },
                };
            }
            return new Dictionary<string, object>
            {
                { "verdict", fails == 0 ? "PASS (script level) - now measure" : fails + " FAIL - fix these first" },
                { "todo", todo }, { "checks", checks }, { "walks", walkRows },
                { "skipped_ranges", off.ConvertAll(w => (object)$"{w.x:0.0}-{w.y:0.0} s") },
                { "then_measure", new List<object> { "/motion?who=all  (no standing hold over 1.5 s)", "/camtrace?summary=1  (snaps 0)",
                    "/posecheck?step=0.25&skin=0&brief=1  (no high you cannot name)", "/holdcheck?from=&to=&step=0.25&compact=1&only=issues  (when anyone holds an item)", "2-6 frames at key moments" } },
            };
        }
    }
}
