// Pose editor over the Claude link (PolyLink route "/edit", MCP tool polyapp_pose_edit). Same code paths as the mouse:
//   GET  /edit                 -> state (span settings, pose spans, the shown joints of `who` at t, dot positions on screen)
//   POST /edit  {who, t, span, layer, blend, from, to, ops...}   -> edits the draft, writes the pose event (apply != false)
//        ops (in this order): reset ("all" | joint/part name), joints {key: [x,y,z]} (absolute, Polybox convention),
//        rotate {key: [dx,dy,dz] degrees, turned on top of the shown pose}, drag [{handle, dx, dy, alt, shift, ctrl}] (screen
//        pixels, uses the drag speed exactly like the mouse), nudge [{handle, dir: U|D|L|R|F|N, n, shift, ctrl}],
//        ik {handle: "R"|"L"|"RF"|"LF", target: [x,y,z] world | offset: [dx,dy,dz] metres}, mirror (handle or joint),
//        hand ("fist" | {l, r}), at [x, z], facing deg, move {dx, dy} (floor drag in pixels from the feet)
//   POST /edit/delete {order} | /edit/retime {order, t0?, t1?} | /edit/undo | /edit/redo | /edit/save | /edit/toggle
using System;
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public partial class PoseEditor
    {
        bool linkSession;

        static Dictionary<string, object> Err(string m) => new Dictionary<string, object> { { "error", m } };

        object HandleLink(string method, string path, Dictionary<string, string> q, string body)
        {
            if (host == null) host = FromApp();
            if (host == null || D == null || D.M == null) return Err("app not ready (Play mode, script loaded?)");
            if (host.Busy()) return Err("busy (export / voices)");
            fit = FitRect();
            string sub = path.Length > 5 ? path.Substring(5) : "";
            Dictionary<string, object> o = null;
            if (!string.IsNullOrEmpty(body)) { try { o = Json.Parse(body) as Dictionary<string, object>; } catch (Exception e) { return Err("JSON: " + e.Message); } }
            o = o ?? new Dictionary<string, object>();
            foreach (var kv in q) if (!o.ContainsKey(kv.Key)) o[kv.Key] = TryF(kv.Value, out var fv) ? (object)(double)fv : kv.Value;
            string err;
            switch (sub)
            {
                case "": case "/state":
                    if (method == "GET" || sub == "/state") return State(o);
                    return Edit(o);
                case "/delete":
                    if (!DeleteEvent((int)o.F("order", -1), out err)) return Err(err);
                    return State(o);
                case "/retime":
                    if (!Retime((int)o.F("order", -1), o.Has("t0") ? o.F("t0") : float.NaN, o.Has("t1") ? o.F("t1") : float.NaN, out err)) return Err(err);
                    return State(o);
                case "/undo": Undo(); return State(o);
                case "/redo": Redo(); return State(o);
                case "/save": return new Dictionary<string, object> { { "message", SaveFile() } };
                case "/toggle": Toggle(); return State(o);
            }
            return Err("unknown " + path);
        }

        void ReadSettings(Dictionary<string, object> o)
        {
            var s = o.S("span", null);
            if (s != null)
            {
                int i = Array.IndexOf(SpanNames, s.ToLowerInvariant());
                if (s == "until_changed" || s == "hold") i = (int)SpanMode.Change;
                if (s == "next" || s == "transition") i = (int)SpanMode.NextAction;
                if (i >= 0) span = (SpanMode)i;
            }
            var l = o.S("layer", null);
            if (l != null) addLayer = l == "add" || l == "additive";
            if (o.Has("blend")) blend = Mathf.Clamp(o.F("blend"), 0.02f, 2f);
            if (o.Has("from")) customFrom = o.F("from");
            if (o.Has("to")) customTo = o.F("to");
            if (o.Has("from") || o.Has("to")) span = o.Has("span") ? span : SpanMode.Custom;
            if (o.Has("ik")) ik = o.B("ik", true);
            if (o.Has("sens")) { sens = Mathf.Clamp(o.F("sens"), 0.05f, 1.5f); SavePrefs(); }
        }

        object Edit(Dictionary<string, object> o)
        {
            var d = D;
            string id = o.S("who", who ?? d.FirstCastId);
            if (d.CharacterOf(id) == null) return Err("no cast member " + id);
            float t = o.Has("t") ? Mathf.Clamp(o.F("t"), 0, d.Duration) : host.GetT();
            ReadSettings(o);
            host.SetT(t);
            if (who != id) { EndSession(); who = id; }
            // a fresh session at exactly this moment, with the current settings
            var keepSpan = span; var keepAdd = addLayer; var keepBlend = blend; float kf = customFrom, kt = customTo;
            sessionT = float.NaN; StartSession(t);
            if (o.Has("span")) span = keepSpan; if (o.Has("layer")) addLayer = keepAdd; if (o.Has("blend")) blend = keepBlend;
            if (o.Has("from") || o.Has("to")) { customFrom = kf; customTo = kt; span = SpanMode.Custom; }
            d.Evaluate(t); // shown pose = script without the event being redone + draft
            var ch = Ch;
            var log = new List<object>();

            // reset
            var rs = o.S("reset", null);
            if (rs != null) { if (rs == "all") ResetAll(); else { int j = PoseJoints.Index(rs); int h = HandleIndex(rs); if (j < 0 && h >= 0) j = Handles[h].joint; if (j >= 0) ResetPart(j); } d.Evaluate(t); }
            // absolute joints
            var jo = o.O("joints") ?? o.O("bones");
            if (jo != null)
                foreach (var kv in jo)
                {
                    int j = PoseJoints.Index(kv.Key); var v = JsonExt.Floats(kv.Value); var b = ch.JointBone(j);
                    if (j < 0 || v == null || v.Length < 3 || !b) { log.Add("unknown joint " + kv.Key); continue; }
                    b.localRotation = PoseJoints.FromAbs(j, new Vector3(v[0], v[1], v[2])); Touch(j);
                }
            // relative turns (degrees, Polybox axes: x fwd/back, y twist, z sideways)
            var ro = o.O("rotate");
            if (ro != null)
                foreach (var kv in ro)
                {
                    int j = PoseJoints.Index(kv.Key); var v = JsonExt.Floats(kv.Value); var b = ch.JointBone(j);
                    if (j < 0 || v == null || v.Length < 3 || !b) { log.Add("unknown joint " + kv.Key); continue; }
                    b.localRotation = PoseJoints.FromEuler(v[0] * Mathf.Deg2Rad, v[1] * Mathf.Deg2Rad, v[2] * Mathf.Deg2Rad) * b.localRotation; Touch(j);
                }
            // [shoulders] {"l": [raise, fwd], "r": [raise, fwd]} degrees vs the pose without the edit (the settings box)
            var so = o.O("shoulders");
            if (so != null)
                for (int sd = 0; sd < 2; sd++)
                {
                    var v = JsonExt.Floats(so.Get(sd == 0 ? "l" : "r")); if (v == null || v.Length < 2) continue;
                    ShoulderSet(sd, v[0], v[1]); ShoulderGet(sd, out var ra, out var fw);
                    log.Add($"shoulder {(sd == 0 ? "L" : "R")}: raise {ra:0.0} fwd {fw:0.0} deg");
                }
            // drags (screen pixels, like the mouse)
            foreach (var x in Items(o.Get("drag")))
            {
                int h = HandleIndex(x.S("handle", x.S("joint", "")));
                if (h < 0) { log.Add("unknown handle " + x.S("handle", "")); continue; }
                ikTargetSet = false; tipLocal.Clear();
                Vector2 before = ToGui(HandlePos(h), out var g0) ? g0 : Vector2.zero;
                float dx = x.F("dx"), dy = x.F("dy"); int steps = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) / 4f), 1, 400);
                for (int s = 0; s < steps; s++) DragHandle(h, new Vector2(dx, dy) / steps, x.B("alt"), x.B("shift"), x.B("ctrl"));
                Vector2 after = ToGui(HandlePos(h), out var g1) ? g1 : Vector2.zero;
                log.Add($"drag {Handles[h].label} ({dx:0},{dy:0}) px -> dot moved ({after.x - before.x:0.0},{after.y - before.y:0.0}) px on screen");
            }
            foreach (var x in Items(o.Get("nudge")))
            {
                int h = HandleIndex(x.S("handle", x.S("joint", "")));
                if (h < 0) { log.Add("unknown handle"); continue; }
                int n = Mathf.Clamp((int)x.F("n", 1), 1, 200);
                for (int s = 0; s < n; s++) Nudge(h, x.S("dir", "U").ToUpperInvariant(), x.B("shift"), x.B("ctrl"));
            }
            var iko = o.O("ik");
            if (iko != null)
            {
                int h = HandleIndex(iko.S("handle", "R"));
                if (h >= 0 && Handles[h].kind != HKind.Swing)
                {
                    var end = Pos(Handles[h].joint);
                    var tv = JsonExt.Vec(iko.Get("target")); var ov = iko.Get("offset") is List<object> ol && ol.Count >= 3 ? new Vector3?(new Vector3(JsonExt.Floats(ol)[0], JsonExt.Floats(ol)[1], JsonExt.Floats(ol)[2])) : null;
                    var target = tv ?? (end + (ov ?? Vector3.zero));
                    bool keepIk = ik; ik = true; ikTargetSet = true; ikTarget = end;
                    MoveHandle(h, target - end, false, 0); ik = keepIk;
                    log.Add($"ik {Handles[h].label}: target {target}, reached {Pos(Handles[h].joint)} (miss {(Pos(Handles[h].joint) - target).magnitude * 100:0.0} cm)");
                    if (o.B("debug"))
                    {
                        int up = Handles[h].joint - 4, lo = Handles[h].joint - 2;
                        log.Add($"after ik: {PoseJoints.Keys[up]} local {ch.JointBone(up).localRotation.eulerAngles} draft {draft.rot[up].eulerAngles} | {PoseJoints.Keys[lo]} local {ch.JointBone(lo).localRotation.eulerAngles}; parent {ch.JointBone(up).parent.name} rot {ch.JointBone(up).parent.rotation.eulerAngles}");
                        d.Evaluate(t);
                        log.Add($"re-evaluated: hand {Pos(Handles[h].joint)} {PoseJoints.Keys[up]} local {ch.JointBone(up).localRotation.eulerAngles}; parent rot {ch.JointBone(up).parent.rotation.eulerAngles}; draft? {ch.Draft == draft} has {draft.has[up]}");
                    }
                }
            }
            var mi = o.S("mirror", null);
            if (mi != null) { int j = PoseJoints.Index(mi); int h = HandleIndex(mi); if (j < 0 && h >= 0) j = Handles[h].joint; if (j >= 0) MirrorPart(j); }
            var hand = o.Get("hand");
            if (hand is string hs) { draft.handL = draft.handR = hs; draftDirty = true; }
            else if (hand is Dictionary<string, object> ho) { if (ho.Has("l")) draft.handL = ho.S("l"); if (ho.Has("r")) draft.handR = ho.S("r"); draftDirty = true; }
            // position
            if (o.Has("at")) { var v = JsonExt.Vec(o.Get("at")); if (v.HasValue) SetPlace(new Vector3(v.Value.x, 0, v.Value.z), o.B("snap", false)); }
            var mv = o.O("move");
            if (mv != null && ToGui(RootPos, out var gf))
            {
                FloorHit(gf, RootPos.y, out var h0);
                if (FloorHit(gf + new Vector2(mv.F("dx"), mv.F("dy")), RootPos.y, out var h1))
                    SetPlace(RootPos + (h1 - h0) * Mathf.Min(1f, sens * Mod(mv.B("shift"), mv.B("ctrl")) * 1.6f), mv.B("snap", true));
                log.Add($"move -> {draft.pos}" + (guides.Count > 0 ? " snapped: " + guides[0].label : ""));
            }
            if (o.Has("facing")) SetYaw(o.F("facing"), false);
            Dirty();

            var res = new Dictionary<string, object> { { "log", log } };
            // [save to pose] "save_pose": "<pose name>" = the "Save to pose" button (before the script commit)
            if (o.S("save_pose", null) is string spn)
            {
                if (draftDirty) d.Evaluate(t); // (PoseBase = the pose without the draft, as on screen)
                res["save_pose"] = new Dictionary<string, object> { { "ok", SaveToPose(spn, out var sm) }, { "message", sm } };
            }
            if (o.B("apply", true))
            {
                if (!draftDirty && sessionOrder < 0) res["note"] = "nothing changed";
                else if (!Commit(out var cerr)) res["error"] = cerr;
                else res["message"] = msg;
            }
            if (sessionOrder >= 0)
            {
                var raw = Json.Parse(host.GetScript()) as Dictionary<string, object>;
                var tl = raw?.L("timeline"); int i = tl != null ? IndexOfOrder(tl, sessionOrder) : -1;
                if (i >= 0) { res["event"] = tl[i]; res["order"] = sessionOrder; }
            }
            if (!o.B("keep_draft", false)) { EndSession(); linkSession = false; } else linkSession = true;
            d.Evaluate(t);
            res["state"] = State(o);
            return res;
        }

        static IEnumerable<Dictionary<string, object>> Items(object v)
        {
            if (v is Dictionary<string, object> one) { yield return one; yield break; }
            if (v is List<object> l) foreach (var x in l) if (x is Dictionary<string, object> dx) yield return dx;
        }

        Dictionary<string, object> State(Dictionary<string, object> o)
        {
            var d = D; float t = host.GetT();
            var r = new Dictionary<string, object>
            {
                { "on", On }, { "who", who }, { "t", t }, { "span", SpanNames[(int)span] }, { "layer", addLayer ? "add" : "replace" }, { "blend", blend },
                { "from", customFrom }, { "to", customTo }, { "sens", sens }, { "ik", ik }, { "autoApply", autoApply }, { "message", msg },
                { "session", float.IsNaN(sessionT) ? null : (object)new Dictionary<string, object> { { "t", sessionT }, { "order", sessionOrder }, { "dirty", draftDirty } } },
            };
            var spans = new List<object>();
            foreach (var p in d.PoseSpans())
                spans.Add(new Dictionary<string, object> { { "order", p.order }, { "who", p.who }, { "t0", Math.Round(p.t0, 3) }, { "t1", float.IsInfinity(p.t1) ? "end" : (object)Math.Round(p.t1, 3) },
                    { "until", p.until ?? (p.hold ? "change" : "time") }, { "add", p.add }, { "blend", p.blend }, { "manual", p.manual }, { "joints", p.hasJoints }, { "at", p.hasAt } });
            r["poses"] = spans;
            string id = o != null ? o.S("who", who ?? d.FirstCastId) : who ?? d.FirstCastId;
            var ch = d.CharacterOf(id);
            if (ch != null)
            {
                var keepWho = who; who = id;
                var seen = new Dictionary<string, object>();
                for (int j = 0; j < PoseJoints.Count; j++) { var b = ch.JointBone(j); if (b) seen[PoseJoints.Keys[j]] = PoseJoints.Round(PoseJoints.ToAbs(j, b.localRotation)); }
                r["seen"] = seen;
                r["root"] = new Dictionary<string, object> { { "at", new List<object> { PoseJoints.R(RootPos.x, 3), PoseJoints.R(RootPos.z, 3) } }, { "facing", PoseJoints.R(Mathf.Repeat(RootYaw + 180, 360) - 180, 1) },
                    { "placement", d.PlacementSource(id, t) } };
                var dots = new Dictionary<string, object>();
                for (int i = 0; i < Handles.Length; i++)
                    if (ToGui(HandlePos(i), out var g)) dots[Handles[i].label] = new List<object> { Math.Round(g.x - fit.x), Math.Round(g.y - fit.y) };
                r["dots_px"] = dots; // relative to the preview image's top-left, in GUI pixels
                r["preview_px"] = new List<object> { Math.Round(fit.width), Math.Round(fit.height) };
                var L = d.LineFor(t);
                if (L != null) r["line"] = new Dictionary<string, object> { { "start", L.start }, { "end", L.end }, { "text", L.text } };
                float nt = d.NextTransition(id, t);
                r["next_action"] = float.IsInfinity(nt) ? null : (object)Math.Round(nt, 3);
                who = keepWho;
            }
            return r;
        }
    }
}
