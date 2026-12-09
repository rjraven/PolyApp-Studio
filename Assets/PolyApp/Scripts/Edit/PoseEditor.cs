// Pose + position editor (like Polybox Studio's Director mode): in the paused preview, click a character, drag joint dots
// to pose her, drag on the floor to move her, drag the ring to turn her. Every edit becomes a normal script "pose" event
// (Polybox syntax, see Edit/PoseJoints.cs + Director "[pose edit]") over a chosen span: this moment / this line /
// until the next action / until the pose is changed / from-to. So preview, export and Claude all see it.
// Files: PoseEditor.cs (state, sessions, writing the script, undo), PoseEditor.Gizmo.cs (handles + drag math),
//        PoseEditor.Gui.cs (IMGUI overlay, toolbar, timeline strip), PoseEditor.Link.cs (MCP "/edit"), ScriptText.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace PolyApp
{
    [DefaultExecutionOrder(-500)]
    public partial class PoseEditor : MonoBehaviour
    {
        /// <summary>What the editor needs from the app. PolyAppMain passes one with PoseEditor.Attach(...); without it the
        /// editor binds itself to PolyAppMain's fields by reflection.</summary>
        public class Host
        {
            public Func<Director> Director;
            public Func<Camera> Camera;
            public Func<PolyWorld> World;
            public Func<float> GetT;
            public Action<float> SetT;          // seek + pause
            public Func<bool> Playing, Busy;    // Busy = export / voice generation running
            public Action Pause;
            public Func<string> GetScript;
            public Action<string> SetScript;    // set the script text and apply it (keeps the current time)
            public Func<string> Save;           // writes the script file, returns a message
            public Action MarkDirty;
            public Action FreeCamOff;           // [free cam] back to the script camera (explicit Apply / Save)
            public Func<Rect> PreviewRect;      // the rect the preview texture is drawn into (ScaleToFit), GUI coordinates
            public Func<Texture> PreviewTexture;
            public Action<string> Status;
        }

        public static PoseEditor Instance { get; private set; }
        Host host; bool explicitHost; float bindRetry;

        /// <summary>Hook for PolyAppMain.Start(): PoseEditor.Attach(new PoseEditor.Host { ... }).</summary>
        public static PoseEditor Attach(Host h)
        {
            if (Instance == null) new GameObject("PoseEditor").AddComponent<PoseEditor>();
            Instance.host = h; Instance.explicitHost = true;
            return Instance;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot() { if (Instance == null) new GameObject("PoseEditor").AddComponent<PoseEditor>(); }

        // ---------------- state ----------------
        public enum SpanMode { Moment, Line, NextAction, Change, Custom }
        static readonly string[] SpanNames = { "moment", "line", "next_action", "change", "custom" };
        static readonly string[] SpanLabels = { "This moment", "This line", "Until next action", "Until changed", "From – to" };

        public bool On;                   // edit mode (E)
        string who;                       // selected cast id
        int selHandle = -1;               // selected joint handle
        SpanMode span = SpanMode.NextAction;
        bool addLayer = true;             // add on top of the clips (keeps idle alive) vs replace (hold exactly)
        float blend = 0.25f;
        float sens = 0.35f;               // drag sensitivity (slow by default; Shift finer, Ctrl coarser)
        bool ik = true, autoApply = true;
        float customFrom, customTo;
        string msg = "";

        // session = editing one character at one moment; the draft is shown on top of the script
        float sessionT = float.NaN;
        int sessionOrder = -1;            // Ev.order of the pose event being re-done (left out while the draft shows it)
        PoseData draft;
        bool draftDirty;

        readonly List<string> undo = new List<string>(), redo = new List<string>();
        readonly List<PoseData> draftUndo = new List<PoseData>();

        const string Pref = "polyapp.edit.";

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            sens = PlayerPrefs.GetFloat(Pref + "sens", 0.35f);
            span = (SpanMode)Mathf.Clamp(PlayerPrefs.GetInt(Pref + "span", (int)SpanMode.NextAction), 0, 4);
            addLayer = PlayerPrefs.GetInt(Pref + "add", 1) == 1;
            blend = PlayerPrefs.GetFloat(Pref + "blend", 0.25f);
            ik = PlayerPrefs.GetInt(Pref + "ik", 1) == 1;
            autoApply = PlayerPrefs.GetInt(Pref + "auto", 1) == 1;
            PolyLink.Routes["/edit"] = HandleLink;
        }

        void OnDestroy()
        {
            if (Instance == this) { Instance = null; PolyLink.Routes.Remove("/edit"); }
            if (lineMat) Destroy(lineMat);
        }

        void SavePrefs()
        {
            PlayerPrefs.SetFloat(Pref + "sens", sens); PlayerPrefs.SetInt(Pref + "span", (int)span); PlayerPrefs.SetInt(Pref + "add", addLayer ? 1 : 0);
            PlayerPrefs.SetFloat(Pref + "blend", blend); PlayerPrefs.SetInt(Pref + "ik", ik ? 1 : 0); PlayerPrefs.SetInt(Pref + "auto", autoApply ? 1 : 0);
        }

        // ---------------- access ----------------
        Director D => host?.Director?.Invoke();
        Camera Cam => host?.Camera?.Invoke();
        PolyCharacter Ch => who != null && D != null ? D.CharacterOf(who) : null;
        bool Live => host != null && D != null && D.M != null && !host.Busy() && !host.Playing();
        void Dirty() => host?.MarkDirty?.Invoke();
        void Say(string s) { msg = s; }

        void Update()
        {
            if (host == null || (!explicitHost && Time.realtimeSinceStartup > bindRetry && D == null))
            {
                if (!explicitHost && Time.realtimeSinceStartup > bindRetry) { bindRetry = Time.realtimeSinceStartup + 1f; host = FromApp(); }
                if (host == null) return;
            }
            var d = D;
            if (d == null || d.M == null) return;
            // never during playback / export: drop the draft and show the script
            if (!Live) { if (!float.IsNaN(sessionT)) EndSession(); return; }
            if (who != null && D.CharacterOf(who) == null) { EndSession(); who = null; selHandle = -1; }
            if (On && who != null)
            {
                float t = host.GetT();
                if (float.IsNaN(sessionT) || Mathf.Abs(t - sessionT) > 1e-4f) StartSession(t);
            }
            else if (!float.IsNaN(sessionT) && !linkSession) EndSession();
            ArrowRepeat();
        }

        // ---------------- sessions ----------------
        /// <summary>Start editing `who` at time t: an existing manual pose event of this character at this moment is picked
        /// up (its joints become the draft, the event itself is left out while editing), else an empty draft.</summary>
        void StartSession(float t)
        {
            EndSession();
            var d = D; var ch = Ch;
            if (d == null || ch == null) return;
            sessionT = t;
            tipLocal.Clear();
            draft = new PoseData();
            Director.PoseSpanInfo hit = FindManualPose(t);
            if (hit != null)
            {
                d.ExcludePoseOrder = -1;
                d.Evaluate(t); // the pose as shown, with the event
                foreach (var key in new[] { "joints", "bones" })
                {
                    var jo = hit.d.O(key); if (jo == null) continue;
                    foreach (var kv in jo) { int j = PoseJoints.Index(kv.Key); var b = ch.JointBone(j); if (b) draft.Set(j, b.localRotation); }
                }
                var hand = hit.d.Get("hand");
                if (hand is string hs) draft.handL = draft.handR = hs;
                else if (hand is Dictionary<string, object> ho) { draft.handL = ho.S("l", null); draft.handR = ho.S("r", null); }
                if (hit.d.Has("at")) { draft.hasPos = true; draft.pos = ch.transform.position; }
                if (hit.d.Has("facing")) { draft.hasYaw = true; draft.yaw = ch.transform.eulerAngles.y; }
                // the panel takes over the event's settings
                addLayer = hit.d.B("add", false);
                blend = hit.d.F("blend", 0.25f);
                span = SpanOf(hit, out customFrom, out customTo);
                sessionOrder = hit.order;
                d.ExcludePoseOrder = hit.order;
            }
            else { customFrom = t; customTo = t + 2f; }
            ch.Draft = draft;
            draftDirty = false;
            draftUndo.Clear();
            Dirty();
        }

        void EndSession()
        {
            var d = D;
            if (d != null) d.ExcludePoseOrder = -1;
            if (host != null && d != null) foreach (var id in d.CastIds) { var c = d.CharacterOf(id); if (c) c.Draft = null; }
            sessionT = float.NaN; sessionOrder = -1; draft = null; draftDirty = false; draftUndo.Clear();
            Dirty();
        }

        Director.PoseSpanInfo FindManualPose(float t)
        {
            var d = D; if (d == null) return null;
            var L = d.LineFor(t);
            Director.PoseSpanInfo hit = null;
            foreach (var p in d.PoseSpans(who))
            {
                if (!p.manual) continue;
                float et = (float)p.d.F("t", 0); et = d.M.ToTime(et);
                bool at = Mathf.Abs(et - t) < 0.02f;
                bool line = p.until == "line" && L != null && t >= L.start - 0.05f && t < L.end && Mathf.Abs(L.start - et) < 0.06f;
                if (at || line) hit = p;
            }
            return hit;
        }

        SpanMode SpanOf(Director.PoseSpanInfo p, out float from, out float to)
        {
            from = p.t0; to = float.IsInfinity(p.t1) ? p.t0 + 2 : p.t1;
            switch (p.until)
            {
                case "moment": return SpanMode.Moment;
                case "line": return SpanMode.Line;
                case "next_action": case "transition": case "next": return SpanMode.NextAction;
                case "change": case "hold": return SpanMode.Change;
            }
            if (p.d.Get("until") is double || p.d.F("dur", 0) > 0) return SpanMode.Custom;
            return SpanMode.Change;
        }

        void PushDraftUndo()
        {
            if (draft == null) return;
            draftUndo.Add(draft.Clone()); if (draftUndo.Count > 60) draftUndo.RemoveAt(0);
        }

        void SetDraft(PoseData p)
        {
            var ch = Ch; if (ch == null || p == null) return;
            draft = p; ch.Draft = p; draftDirty = true; Dirty();
        }

        /// <summary>Puts a bone's current local rotation into the draft (neck + head always together: the look-at stops for both).</summary>
        void Touch(int j)
        {
            var ch = Ch; if (ch == null || draft == null) return;
            var b = ch.JointBone(j); if (!b) return;
            draft.Set(j, b.localRotation);
            if (j == PoseJoints.Head || j == PoseJoints.Neck)
            {
                int o = j == PoseJoints.Head ? PoseJoints.Neck : PoseJoints.Head;
                if (!draft.has[o]) { var ob = ch.JointBone(o); if (ob) draft.Set(o, ob.localRotation); }
            }
            draftDirty = true;
        }

        // ---------------- writing the script ----------------
        static float R2(float v) => (float)PoseJoints.R(v, 2);

        static int IndexOfOrder(List<object> tl, int order)
        {
            int n = 0;
            for (int i = 0; i < tl.Count; i++) if (tl[i] is Dictionary<string, object>) { if (n == order) return i; n++; }
            return -1;
        }
        static int OrderOfIndex(List<object> tl, int index)
        {
            int n = 0;
            for (int i = 0; i < tl.Count && i < index; i++) if (tl[i] is Dictionary<string, object>) n++;
            return n;
        }

        Dictionary<string, object> ParseRaw(out string err)
        {
            err = null;
            try { var o = Json.Parse(host.GetScript()) as Dictionary<string, object>; if (o == null) err = "The script must be a JSON object."; return o; }
            catch (Exception e) { err = "Fix the script JSON first: " + e.Message; return null; }
        }

        void WriteScript(Dictionary<string, object> raw, string label)
        {
            string before = host.GetScript();
            undo.Add(before); if (undo.Count > 60) undo.RemoveAt(0);
            redo.Clear();
            float keepT = host.GetT();
            host.SetScript(ScriptText.Format(raw));
            if (Mathf.Abs(host.GetT() - keepT) > 1e-4f) host.SetT(keepT);
            Say(label);
        }

        /// <summary>Writes the draft as a "pose" event (or cast "at" / walk target) over the chosen span. Keeps editing.</summary>
        public bool Commit(out string err)
        {
            err = null;
            var d = D; var ch = Ch;
            if (d == null || ch == null || draft == null || float.IsNaN(sessionT)) { err = "Pick a character first (click her in the preview)."; return false; }
            var raw = ParseRaw(out err); if (raw == null) return false;
            var tl = raw.L("timeline"); if (tl == null) { tl = new List<object>(); raw["timeline"] = tl; }
            float T = sessionT;

            // span
            float t0 = T, dur = 0; string until = null;
            switch (span)
            {
                case SpanMode.Moment: until = "moment"; break;
                case SpanMode.Line:
                    {
                        var L = d.LineFor(T);
                        if (L == null || T < L.start - 0.05f || T > L.end) { err = "No line is playing here: pick another span (moment, next action, until changed, from-to)."; return false; }
                        t0 = L.start; until = "line"; break;
                    }
                case SpanMode.NextAction: until = "next_action"; break;
                case SpanMode.Change: until = "change"; break;
                case SpanMode.Custom:
                    t0 = Mathf.Min(customFrom, customTo); dur = Mathf.Abs(customTo - customFrom);
                    if (dur < 0.05f) { err = "From – to: the end must be after the start."; return false; }
                    if (T < t0 - 0.01f || T > t0 + dur + 0.01f) { err = "From – to must include the current time (" + T.ToString("0.00") + " s)."; return false; }
                    break;
            }

            var ev = new Dictionary<string, object>();
            ev["t"] = (double)PoseJoints.R(d.M.ToScriptTime(t0), 2);
            ev["do"] = "pose";
            ev["who"] = who;

            // joints
            var J = new Dictionary<string, object>();
            for (int j = 0; j < PoseJoints.Count; j++)
            {
                if (!draft.has[j]) continue;
                if (addLayer)
                {
                    var delta = draft.rot[j] * Quaternion.Inverse(ch.PoseBase[j]);
                    if (Quaternion.Angle(delta, Quaternion.identity) < 0.2f) continue;
                    J[PoseJoints.Keys[j]] = PoseJoints.Round(PoseJoints.ToEuler(delta));
                }
                else J[PoseJoints.Keys[j]] = PoseJoints.Round(PoseJoints.ToAbs(j, draft.rot[j]));
            }
            if (J.Count > 0) { ev["joints"] = J; if (addLayer) ev["add"] = true; }
            if (draft.handL != null || draft.handR != null)
            {
                if (draft.handL == draft.handR) ev["hand"] = draft.handL;
                else { var h = new Dictionary<string, object>(); if (draft.handL != null) h["l"] = draft.handL; if (draft.handR != null) h["r"] = draft.handR; ev["hand"] = h; }
            }

            // position: from the start of the script -> the cast entry; standing after a walk (and kept) -> that walk's target;
            // otherwise "at" / "facing" on the pose event (slides there over the blend, slides back after a limited span)
            string where = null;
            if (draft.hasPos || draft.hasYaw)
            {
                bool keep = span == SpanMode.NextAction || span == SpanMode.Change;
                int src = d.PlacementSource(who, T);
                if (src == -3) { err = "She is sitting here: stand her up first (position edits are ignored while sitting)."; return false; }
                var at = new List<object> { PoseJoints.R(draft.pos.x, 2), PoseJoints.R(draft.pos.z, 2) };
                double facing = Math.Round(Mathf.Repeat(draft.yaw + 180f, 360f) - 180f);
                if (keep && src == -1 && T < 0.3f)
                {
                    foreach (var co in raw.L("cast") ?? new List<object>())
                        if (co is Dictionary<string, object> c && c.S("id", "noa") == who)
                        { if (draft.hasPos) c["at"] = at; if (draft.hasYaw) c["facing"] = facing; where = "cast"; }
                }
                else if (keep && src >= 0)
                {
                    int wi = IndexOfOrder(tl, src);
                    if (wi >= 0 && tl[wi] is Dictionary<string, object> we)
                    { if (draft.hasPos) we["to"] = at; if (draft.hasYaw) we["facing"] = facing; where = "walk"; }
                }
                if (where == null) { if (draft.hasPos) ev["at"] = at; if (draft.hasYaw) ev["facing"] = facing; where = "pose"; }
            }

            bool hasContent = ev.ContainsKey("joints") || ev.ContainsKey("hand") || ev.ContainsKey("at") || ev.ContainsKey("facing");
            if (until != null) ev["until"] = until;
            if (dur > 0) ev["dur"] = (double)PoseJoints.R(dur, 2);
            if (Mathf.Abs(blend - 0.25f) > 0.001f) ev["blend"] = (double)PoseJoints.R(blend, 2);
            ev["manual"] = true;

            int idx = sessionOrder >= 0 ? IndexOfOrder(tl, sessionOrder) : -1;
            if (!hasContent && where == null)
            {
                if (idx < 0) { err = "Nothing changed yet: drag a joint dot, the floor ring or the character first."; return false; }
                tl.RemoveAt(idx); idx = -1;
            }
            else if (hasContent)
            {
                if (idx >= 0) tl[idx] = ev;
                else
                {
                    double tt = (double)ev["t"]; int k = tl.Count;
                    for (int i = 0; i < tl.Count; i++) if (tl[i] is Dictionary<string, object> x && x.F("t", 0) > tt) { k = i; break; }
                    tl.Insert(k, ev); idx = k;
                }
            }
            else if (idx >= 0) { tl.RemoveAt(idx); idx = -1; }

            string what = SpanLabels[(int)span].ToLowerInvariant();
            WriteScript(raw, where == "cast" ? $"{who}: start place set" : where == "walk" ? $"{who}: walk target moved" :
                (J.Count == 0 && !ev.ContainsKey("hand") ? $"{who}: placed ({what})" : $"{who}: pose set ({what}, {(addLayer ? "added on top" : "held exactly")})"));

            // keep editing the same event
            var ch2 = Ch;
            sessionOrder = idx >= 0 ? OrderOfIndex(raw.L("timeline"), idx) : -1;
            if (D != null) D.ExcludePoseOrder = sessionOrder;
            if (where == "cast" || where == "walk") { draft.hasPos = false; draft.hasYaw = false; }
            if (ch2 != null) ch2.Draft = draft;
            draftDirty = false; draftUndo.Clear();
            Dirty();
            return true;
        }

        public bool DeleteEvent(int order, out string err)
        {
            err = null;
            var raw = ParseRaw(out err); if (raw == null) return false;
            var tl = raw.L("timeline"); int i = tl != null ? IndexOfOrder(tl, order) : -1;
            if (i < 0) { err = "No such event."; return false; }
            var e = tl[i] as Dictionary<string, object>;
            if (e == null || e.S("do", "") != "pose") { err = "Only pose events can be removed here."; return false; }
            tl.RemoveAt(i);
            EndSession();
            WriteScript(raw, "Pose removed");
            return true;
        }

        /// <summary>Retime a pose event: new start / end (resolved seconds; NaN = keep). Moving the end makes it a "from-to" span.</summary>
        public bool Retime(int order, float newT0, float newT1, out string err)
        {
            err = null;
            var d = D; var raw = ParseRaw(out err); if (raw == null) return false;
            var tl = raw.L("timeline"); int i = tl != null ? IndexOfOrder(tl, order) : -1;
            if (i < 0 || !(tl[i] is Dictionary<string, object> e)) { err = "No such event."; return false; }
            Director.PoseSpanInfo info = null;
            foreach (var p in d.PoseSpans()) if (p.order == order) info = p;
            if (info == null) { err = "Not a pose event."; return false; }
            float t0 = float.IsNaN(newT0) ? info.t0 : Mathf.Max(0, newT0);
            if (!float.IsNaN(newT1))
            {
                float t1 = Mathf.Max(t0 + 0.1f, newT1);
                e.Remove("until"); e["dur"] = (double)PoseJoints.R(t1 - t0, 2);
            }
            else if (!float.IsNaN(newT0) && !float.IsInfinity(info.t1) && (e.Get("until") is double || (e.Get("until") == null && e.F("dur", 0) > 0)))
            { e.Remove("until"); e["dur"] = (double)PoseJoints.R(Mathf.Max(0.1f, info.t1 - t0), 2); } // move the whole span
            e["t"] = (double)PoseJoints.R(d.M.ToScriptTime(t0), 2);
            EndSession();
            WriteScript(raw, "Pose retimed");
            return true;
        }

        public bool HasUnsavedDraft => draftDirty && draftUndo.Count > 0;

        public void Undo()
        {
            if (draftDirty && draftUndo.Count > 0) { var p = draftUndo[draftUndo.Count - 1]; draftUndo.RemoveAt(draftUndo.Count - 1); SetDraft(p); Say("Undo (unsaved drag)"); return; }
            if (undo.Count == 0) { Say("Nothing to undo"); return; }
            redo.Add(host.GetScript());
            string s = undo[undo.Count - 1]; undo.RemoveAt(undo.Count - 1);
            float keepT = host.GetT(); EndSession(); host.SetScript(s); host.SetT(keepT); Say("Undo");
        }

        public void Redo()
        {
            if (redo.Count == 0) { Say("Nothing to redo"); return; }
            undo.Add(host.GetScript());
            string s = redo[redo.Count - 1]; redo.RemoveAt(redo.Count - 1);
            float keepT = host.GetT(); EndSession(); host.SetScript(s); host.SetT(keepT); Say("Redo");
        }

        /// <summary>The picked cast id (null = none).</summary>
        public string Who => who;

        // ---------------- [save to pose] manual offsets -> the character's reusable profile pose ----------------
        // "Save to pose ▸ <character> <pose>": the joints of the current draft, measured as offsets from what she shows without
        // this edit (exactly what "Add on top" would write into the script), are merged into profile.json
        // "stand"."poses"."<pose>"."joints" (composed with joints already saved there). A backup of the old profile goes to
        // <character folder>/backup/profile.<yyyyMMdd_HHmmss>.json. Characters without a "stand" block get
        // {"on": false, "poses": {...}}: joints only, the stand rig stays off. Use it in any script with cast "stand": "<pose>"
        // (or make it the profile "default"). The script's own manual pose events are NOT removed (they would add twice).
        string poseNameBuf = ""; string poseNameFor;

        public string DefaultPoseName()
        {
            var ch = Ch; if (ch == null) return "pose1";
            return ch.StandPoseNow ?? "custom1";
        }

        public bool SaveToPose(string poseName, out string message)
        {
            message = null;
            var d = D; var ch = Ch;
            if (d == null || ch == null || draft == null || float.IsNaN(sessionT)) { message = "Pick a character first (click her in the preview)."; return false; }
            poseName = (poseName ?? "").Trim();
            if (poseName.Length == 0 || poseName.IndexOfAny(new[] { '"', '\\', '/' }) >= 0) { message = "Type a pose name (e.g. pose4)."; return false; }
            string path = ch.ProfilePath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) { message = "This character has no profile.json to save into."; return false; }
            // the offsets (same math as Commit with "Add on top")
            var J = new Dictionary<int, Quaternion>();
            for (int j = 0; j < PoseJoints.Count; j++)
            {
                if (!draft.has[j]) continue;
                var delta = draft.rot[j] * Quaternion.Inverse(ch.PoseBase[j]);
                if (Quaternion.Angle(delta, Quaternion.identity) < 0.2f) continue;
                J[j] = delta;
            }
            if (J.Count == 0) { message = "No joint offsets to save here (drag a joint first, or go to a time with a manual pose)."; return false; }
            try
            {
                string text = File.ReadAllText(path);
                var prof = Json.Parse(text) as Dictionary<string, object>;
                if (prof == null) { message = "profile.json is not a JSON object."; return false; }
                var stand = prof.O("stand");
                if (stand == null) { stand = new Dictionary<string, object> { { "on", false } }; prof["stand"] = stand; }
                var poses = stand.O("poses");
                if (poses == null) { poses = new Dictionary<string, object>(); stand["poses"] = poses; }
                var pose = poses.O(poseName);
                if (pose == null) { pose = new Dictionary<string, object>(); poses[poseName] = pose; }
                var old = pose.O("joints") ?? new Dictionary<string, object>();
                // the offsets were measured on top of the pose IN USE; joints already saved in that pose are composed
                bool sameAsShown = poseName == ch.StandPoseNow;
                var nj = new Dictionary<string, object>();
                foreach (var kv in old) nj[kv.Key] = kv.Value;
                foreach (var kv in J)
                {
                    string key = PoseJoints.Keys[kv.Key];
                    Quaternion q0 = Quaternion.identity;
                    string oldKey = null;
                    foreach (var ok in old.Keys) if (PoseJoints.Index(ok) == kv.Key) oldKey = ok;
                    if (oldKey != null && sameAsShown) { var v = JsonExt.Floats(old[oldKey]); if (v != null && v.Length >= 3) q0 = PoseJoints.FromEuler(v[0], v[1], v[2]); }
                    if (oldKey != null) nj.Remove(oldKey);
                    nj[key] = PoseJoints.Round(PoseJoints.ToEuler(kv.Value * q0));
                }
                pose["joints"] = nj;
                // backup, then write
                string dir = Path.GetDirectoryName(path), bdir = Path.Combine(dir, "backup");
                Directory.CreateDirectory(bdir);
                string backup = Path.Combine(bdir, "profile." + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".json");
                File.WriteAllText(backup, text);
                File.WriteAllText(path, ProfileText.Format(prof));
                ch.ReloadStandNow();
                Dirty();
                var names = new List<string>(); foreach (var k in J.Keys) names.Add(PoseJoints.Keys[k]);
                message = $"Saved {string.Join(", ", names)} into {ch.Key} \"{poseName}\" (profile.json; backup {Path.GetFileName(backup)}). Use it with cast \"stand\": \"{poseName}\"." +
                          (sessionOrder >= 0 ? " This script's manual pose here still adds the same offset: remove it (✕ on the strip) so it does not count twice." : "");
                Say(message);
                return true;
            }
            catch (Exception e) { message = "Save to pose failed: " + e.Message; Say(message); return false; }
        }

        public string SaveFile()
        {
            if (draftDirty && !Commit(out var err)) return err;
            var r = host.Save != null ? host.Save() : "Save is not available";
            Say(r); return r;
        }

        // ---------------- reflection binding (until PolyAppMain calls Attach) ----------------
        Host FromApp()
        {
            var app = FindAnyObjectByType<PolyAppMain>();
            if (app == null) return null;
            const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            var T = typeof(PolyAppMain);
            FieldInfo f(string n) => T.GetField(n, F);
            var fDir = f("director"); var fCam = f("renderCam"); var fWorld = f("world"); var fT = f("t"); var fPlay = f("playing");
            var fBusy = f("busy"); var fText = f("scriptText"); var fPath = f("scriptPath"); var fFull = f("fullPreview"); var fRT = f("previewRT");
            var fModel = f("model"); var fStatus = f("status");
            var mApply = T.GetMethod("ApplyScript", F); var mDirty = T.GetMethod("MarkDirty", F);
            if (fDir == null || fCam == null || fT == null || fPlay == null || fText == null || mApply == null || mDirty == null || fRT == null)
            { Debug.LogWarning("[PoseEditor] could not bind to PolyAppMain (fields renamed?) - call PoseEditor.Attach from PolyAppMain."); return null; }
            return new Host
            {
                Director = () => (Director)fDir.GetValue(app),
                Camera = () => (Camera)fCam.GetValue(app),
                World = () => fWorld != null ? (PolyWorld)fWorld.GetValue(app) : null,
                GetT = () => (float)fT.GetValue(app),
                SetT = v => { fT.SetValue(app, v); fPlay.SetValue(app, false); mDirty.Invoke(app, null); },
                Playing = () => (bool)fPlay.GetValue(app),
                Busy = () => fBusy != null && (bool)fBusy.GetValue(app),
                Pause = () => fPlay.SetValue(app, false),
                GetScript = () => (string)fText.GetValue(app),
                SetScript = s => { fText.SetValue(app, s); mApply.Invoke(app, null); },
                MarkDirty = () => mDirty.Invoke(app, null),
                PreviewRect = () => fFull != null && (bool)fFull.GetValue(app) ? new Rect(0, 4, Screen.width, Screen.height - 64) : new Rect(8, 8, Screen.width - 416, Screen.height - 16),
                PreviewTexture = () => (Texture)fRT.GetValue(app),
                Status = s => fStatus?.SetValue(app, s),
                Save = () =>
                {
                    try
                    {
                        string text = (string)fText.GetValue(app), path = fPath != null ? (string)fPath.GetValue(app) : null;
                        var m = fModel != null ? fModel.GetValue(app) as ScriptModel : null;
                        if (string.IsNullOrEmpty(path) || !path.StartsWith(PolyPaths.Scripts)) path = Path.Combine(PolyPaths.Scripts, SafeName(m != null ? m.title : "script") + ".json");
                        File.WriteAllText(path, text);
                        fPath?.SetValue(app, path); PlayerPrefs.SetString("polyapp.lastScript", path);
                        return "Saved " + path;
                    }
                    catch (Exception e) { return "Save failed: " + e.Message; }
                },
            };
        }

        static string SafeName(string s)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char c in s ?? "script") sb.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_');
            var r = sb.ToString().Trim('_');
            return r.Length == 0 ? "script" : r;
        }
    }
}
