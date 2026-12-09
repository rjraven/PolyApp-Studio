// [face tuner] Live face adjustment inside PolyApp, for characters with a pixel face (faceframes.json "pixelface", e.g. Alice's
// Soft B face; Character/PixelFace.cs). Button "🙂 Face" next to "🎨 Paint". While open: a panel on the LEFT of the preview
// with a live close-up of the face, and every slider redraws the face at once - in the close-up AND in the real shot.
//   Place:   size (+ height), left / right, up / down, eye gap, eye tilt, mouth left / right / up / down, mouth width / height
//   Colours: iris presets, then any of the 9 kit colours (R G B sliders or #hex); the iris tones can follow the mid tone
//   Preview: "Follow the script" (default, and always while the scene plays: moods, talking and blinks come from the
//            script, so sliders are judged on the real shot) or "Preview here" (mood buttons, blinking, idle glances,
//            talking on the tuner's own clock; clicking any of them switches to it). The script is never changed.
//   Save:    writes the settings into the character's faceframes.json (the old file is copied to
//            Documents/PolyApp/FaceBackups/<character>/ first). Revert = back to the last saved settings.
// MCP: GET /face  (open=<cast id>, close=1, set=anchorY:560,cellW:15, palette=<i>:#rrggbb, mood=, talk=0|1, blink=0|1,
//                  glance=0|1, save=1, revert=1) -> the current settings + checks. See Link().
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace PolyApp
{
    public class FaceTuner : MonoBehaviour
    {
        public class Host
        {
            public Func<Rect> Area;                 // preview area (GUI coords)
            public Func<float> UiScale;
            public Action MarkDirty;                 // re-render the shot
            public Func<IEnumerable<KeyValuePair<string, PolyCharacter>>> Chars;   // cast id -> character in the scene
            public Func<Camera> Camera;              // the render camera (the close-up copies its look)
            public Action<string> Status;
            public Func<bool> Playing;               // the timeline is playing: the face always follows the script then
        }
        public static FaceTuner Instance { get; private set; }
        public static bool IsOpen => Instance != null && Instance.On;
        public bool On { get; private set; }
        Host host;

        string who; PolyCharacter ch; FaceFrames face; PixelFace px;
        Dictionary<string, object> saved;            // settings as last loaded / saved (Revert)
        bool dirty; string msg = "";
        bool preview;                                 // false = the face follows the script (mouth talks on lines); true = tuner preview drives it
        bool PlayingNow => host?.Playing != null && host.Playing();
        bool Driving => preview && !PlayingNow;
        int sel = 7; bool irisFollow = true, square = true, mouthEven = true; string hexBuf = "";
        float zoom = 0.42f; Vector2 scroll;
        float hidE, hidM; int gap; bool checksDirty = true;
        Rect panel; Camera cam; RenderTexture rt;
        GUIStyle sHead, sLbl, sSmall, sBtn, sOn, sWarn, sOk, sTog; bool stylesOk;

        static readonly (int idx, string name)[] Swatches = { (3, "Iris dark"), (7, "Iris mid"), (5, "Iris light"), (0, "Eye white"), (2, "Eye white shadow"),
                                                              (1, "Lashes / outline"), (4, "Mouth line"), (8, "Inside of mouth"), (6, "Yandere shadow") };
        static readonly (string name, Color32 d, Color32 m, Color32 l)[] Presets = {
            ("Violet", new Color32(79, 37, 119, 255), new Color32(136, 83, 173, 255), new Color32(169, 118, 192, 255)),
            ("Crimson", new Color32(104, 18, 34, 255), new Color32(172, 42, 60, 255), new Color32(222, 112, 122, 255)),
            ("Ice blue", new Color32(26, 62, 118, 255), new Color32(62, 124, 194, 255), new Color32(140, 190, 234, 255)),
            ("Emerald", new Color32(16, 80, 58, 255), new Color32(38, 142, 100, 255), new Color32(122, 204, 160, 255)),
            ("Amber", new Color32(116, 60, 10, 255), new Color32(192, 120, 30, 255), new Color32(236, 186, 98, 255)),
            ("Silver", new Color32(58, 60, 70, 255), new Color32(116, 120, 134, 255), new Color32(182, 186, 198, 255)),
            ("Ink", new Color32(14, 12, 18, 255), new Color32(44, 40, 54, 255), new Color32(96, 90, 110, 255)) };

        public static FaceTuner Attach(Host h)
        {
            if (Instance == null) { var go = new GameObject("FaceTuner"); DontDestroyOnLoad(go); Instance = go.AddComponent<FaceTuner>(); }
            Instance.host = h; return Instance;
        }

        // ---------------------------------------------------------------- characters
        List<(string id, PolyCharacter c)> Tunable()
        {
            var l = new List<(string, PolyCharacter)>();
            if (host?.Chars != null) foreach (var kv in host.Chars()) if (kv.Value != null && kv.Value.Face != null && kv.Value.Face.Pixel != null) l.Add((kv.Key, kv.Value));
            return l;
        }

        public void Toggle() { if (On) Close(); else Open(null); }

        public void Open(string id)
        {
            var list = Tunable();
            if (list.Count == 0) { On = true; Bind(null, null); msg = "No character in this script has a live pixel face (faceframes.json with \"pixelface\")."; return; }
            var pick = list[0];
            if (id != null) foreach (var x in list) if (x.id == id) pick = x;
            if (PaintStudio.IsOpen) PaintStudio.Instance.Close(true);
            On = true; Bind(pick.id, pick.c);
        }

        void Bind(string id, PolyCharacter c)
        {
            if (face != null) { face.Tuning = false; face.Invalidate(); }
            who = id; ch = c; face = c != null ? c.Face : null; px = face?.Pixel;
            if (px != null)
            {
                saved = px.Settings(); dirty = false; checksDirty = true; hexBuf = Hex(px.palette[sel]);
                preview = false; face.Tuning = false; face.TuneMood = "neutral"; face.Invalidate();
                square = Mathf.Approximately(px.cellW, px.cellH); mouthEven = Mathf.Approximately(px.mouthW, px.mouthH);
                msg = "Tuning " + (c.Key ?? id) + ". Changes show live; Save writes them into the character.";
            }
            host?.MarkDirty?.Invoke();
        }

        public void Close()
        {
            if (face != null) { face.Tuning = false; face.Invalidate(); }
            if (dirty) host?.Status?.Invoke("Face tuner closed with unsaved changes (they stay until the character reloads).");
            On = false; face = null; px = null; ch = null;
            host?.MarkDirty?.Invoke();
        }

        void Changed() { dirty = true; checksDirty = true; face?.PixelChanged(); host?.MarkDirty?.Invoke(); }

        // ---------------------------------------------------------------- frame
        void LateUpdate()
        {
            if (!On) return;
            if (face != null && (ch == null || ch.Face != face)) { var w0 = who; Bind(null, null); Open(w0); }   // the character was reloaded
            if (face == null) return;
            bool drive = Driving;
            if (face.Tuning != drive) { face.Tuning = drive; face.Invalidate(); host?.MarkDirty?.Invoke(); }
            if (drive) { face.TuneTick(Time.realtimeSinceStartup); host?.MarkDirty?.Invoke(); }
            if (checksDirty && px != null) { px.Hidden(out hidE, out hidM); gap = px.MouthGap(); checksDirty = false; }
            RenderCloseUp();
        }

        void RenderCloseUp()
        {
            var hc = host?.Camera?.Invoke(); var head = ch != null ? ch.Head : null;
            if (hc == null || head == null) return;
            if (cam == null)
            {
                var go = new GameObject("FaceTunerCam"); go.transform.SetParent(transform, false);
                cam = go.AddComponent<Camera>(); cam.enabled = false;
            }
            if (rt == null) rt = new RenderTexture(560, 420, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4, name = "FaceTunerRT" };
            cam.CopyFrom(hc);
            var ud = cam.GetUniversalAdditionalCameraData(); ud.renderPostProcessing = false; ud.antialiasing = AntialiasingMode.None;
            float k = Mathf.Max(0.2f, ch.transform.lossyScale.y);
            Vector3 fwd = Vector3.ProjectOnPlane(head.forward.sqrMagnitude > 0 ? ch.transform.forward : Vector3.forward, Vector3.up).normalized;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            Vector3 look = head.position + Vector3.up * (0.045f * k);
            cam.transform.position = look + fwd * (zoom * k);
            cam.transform.rotation = Quaternion.LookRotation(look - cam.transform.position, Vector3.up);
            cam.fieldOfView = 24f; cam.nearClipPlane = 0.02f; cam.farClipPlane = 30f;
            cam.targetTexture = rt; cam.aspect = rt.width / (float)rt.height;
            try { cam.Render(); } finally { cam.targetTexture = null; }
        }

        // ---------------------------------------------------------------- layout
        /// <summary>Called by PolyAppMain before it draws the shot: the tuner takes a panel on the left while open.</summary>
        public Rect LayoutPreview(Rect area)
        {
            if (!On) return area;
            float us = host?.UiScale != null ? host.UiScale() : 1f;
            float pw = Mathf.Min(330f * us, area.width * 0.45f);
            panel = new Rect(area.x, area.y, pw, area.height);
            return new Rect(panel.xMax + 6, area.y, area.width - pw - 6, area.height);
        }

        void Styles()
        {
            if (stylesOk) return;
            sHead = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold }; sHead.normal.textColor = new Color(1f, 0.9f, 0.6f);
            sLbl = new GUIStyle(GUI.skin.label) { fontSize = 12, wordWrap = true }; sLbl.normal.textColor = new Color(0.92f, 0.95f, 1f);
            sSmall = new GUIStyle(sLbl) { fontSize = 10 }; sSmall.normal.textColor = new Color(0.75f, 0.8f, 0.9f);
            sBtn = new GUIStyle(GUI.skin.button) { fontSize = 12 };
            sOn = new GUIStyle(sBtn) { fontStyle = FontStyle.Bold }; sOn.normal.textColor = sOn.hover.textColor = new Color(1f, 0.85f, 0.35f);
            sWarn = new GUIStyle(sSmall); sWarn.normal.textColor = new Color(1f, 0.55f, 0.5f);
            sOk = new GUIStyle(sSmall); sOk.normal.textColor = new Color(0.6f, 0.95f, 0.7f);
            sTog = new GUIStyle(GUI.skin.toggle) { fontSize = 12 }; sTog.normal.textColor = sTog.onNormal.textColor = sTog.hover.textColor = sTog.onHover.textColor = new Color(0.92f, 0.95f, 1f);
            stylesOk = true;
        }

        void OnGUI()
        {
            if (host == null) return;
            GUI.depth = -55;
            Styles();
            var area = host.Area();
            if (!On)
            {
                if (PaintStudio.IsOpen || (PoseEditor.Instance != null && PoseEditor.Instance.On)) return;
                var eb = PoseEditor.EditButtonRect.width > 0 ? PoseEditor.EditButtonRect : new Rect(area.x + 2, area.y + 2, 92, 22);
                var fb = new Rect(eb.xMax + 108, eb.y, 86, eb.height);
                if (GUI.Button(fb, new GUIContent("🙂 Face", "Adjust a pixel face live (place, size, tilt, colours)"))) Open(null);
                return;
            }
            float us = host.UiScale != null ? host.UiScale() : 1f;
            var prev = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(new Vector3(panel.x, panel.y, 0), Quaternion.identity, new Vector3(us, us, 1));
            GUILayout.BeginArea(new Rect(0, 0, panel.width / us, panel.height / us), GUI.skin.box);
            scroll = GUILayout.BeginScrollView(scroll);
            try { PanelGUI(panel.width / us - 24); } catch (Exception e) { GUILayout.Label("Face tuner error: " + e.Message, sWarn); }
            GUILayout.EndScrollView();
            GUILayout.EndArea();
            GUI.matrix = prev;
        }

        bool Btn(string t, bool on = false, float w = 0, string tip = null)
        {
            var gc = new GUIContent(t, tip);
            return w > 0 ? GUILayout.Button(gc, on ? sOn : sBtn, GUILayout.Width(w)) : GUILayout.Button(gc, on ? sOn : sBtn);
        }

        /// <summary>Label, − / + nudge, slider, value. Snaps to step. Returns true when the value changed.</summary>
        bool Row(string label, ref float v, float min, float max, float step, string fmt = "0.##")
        {
            float old = v;
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, sLbl, GUILayout.Width(92));
            if (GUILayout.Button("−", sBtn, GUILayout.Width(22))) v -= step;
            float s = GUILayout.HorizontalSlider(v, min, max, GUILayout.MinWidth(60));
            if (!Mathf.Approximately(s, v)) v = s;
            if (GUILayout.Button("+", sBtn, GUILayout.Width(22))) v += step;
            v = Mathf.Clamp(Mathf.Round(v / step) * step, min, max);
            GUILayout.Label(v.ToString(fmt, CultureInfo.InvariantCulture), sSmall, GUILayout.Width(34));
            GUILayout.EndHorizontal();
            return !Mathf.Approximately(old, v);
        }
        bool RowI(string label, ref int v, int min, int max) { float f = v; bool c = Row(label, ref f, min, max, 1f, "0"); v = Mathf.RoundToInt(f); return c; }

        void PanelGUI(float w)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("🙂 Face tuner", sHead);
            GUILayout.FlexibleSpace();
            if (Btn("Close", false, 60)) { Close(); return; }
            GUILayout.EndHorizontal();
            var list = Tunable();
            if (list.Count > 1)
            {
                GUILayout.BeginHorizontal();
                foreach (var x in list) if (Btn(x.id, x.id == who)) Bind(x.id, x.c);
                GUILayout.EndHorizontal();
            }
            if (px == null) { GUILayout.Label(msg, sLbl); return; }

            // close-up
            float vh = w * 0.75f;
            var vr = GUILayoutUtility.GetRect(w, vh, GUILayout.Width(w), GUILayout.Height(vh));
            if (rt != null) GUI.DrawTexture(vr, rt, ScaleMode.ScaleAndCrop, false);
            Row("Close-up zoom", ref zoom, 0.2f, 1.2f, 0.02f);

            GUILayout.Space(4); GUILayout.Label("Place", sHead);
            bool c = false; float f;
            f = px.cellW; if (Row("Size", ref f, 3f, 24f, 0.25f)) { px.cellW = f; if (square) px.cellH = f; c = true; }
            f = px.cellH; if (Row("Height", ref f, 3f, 24f, 0.25f)) { px.cellH = f; if (square) px.cellW = f; c = true; }
            square = GUILayout.Toggle(square, " Keep pixels square", sTog);
            f = px.anchorX; if (Row("Left / right", ref f, 0, px.size, 1f, "0")) { px.anchorX = f; c = true; }
            f = px.anchorY; if (Row("Up / down", ref f, 0, px.size, 1f, "0")) { px.anchorY = f; c = true; }
            int i = px.eyeGap; if (RowI("Eye gap", ref i, -8, 16)) { px.eyeGap = i; c = true; }
            f = px.eyeTilt; if (Row("Eye tilt", ref f, -25f, 25f, 1f, "0")) { px.eyeTilt = f; c = true; }
            i = px.mouthDx; if (RowI("Mouth L / R", ref i, -12, 12)) { px.mouthDx = i; c = true; }
            i = px.mouthDy; if (RowI("Mouth up / down", ref i, -12, 45)) { px.mouthDy = i; c = true; }
            f = px.mouthW; if (Row("Mouth width", ref f, 0.2f, 3f, 0.05f)) { px.mouthW = f; if (mouthEven) px.mouthH = f; c = true; }
            f = px.mouthH; if (Row("Mouth height", ref f, 0.2f, 3f, 0.05f)) { px.mouthH = f; if (mouthEven) px.mouthW = f; c = true; }
            mouthEven = GUILayout.Toggle(mouthEven, " Scale the mouth evenly", sTog);
            GUILayout.Label("Plus tilt lifts the outer eye corners. Mouth size 1 = the eyes' pixel size.", sSmall);

            GUILayout.Space(4); GUILayout.Label("Colours", sHead);
            GUILayout.BeginHorizontal(); int n = 0;
            foreach (var p in Presets)
            {
                if (n++ == 4) { GUILayout.EndHorizontal(); GUILayout.BeginHorizontal(); }
                if (Btn(p.name)) { px.palette[3] = p.d; px.palette[7] = p.m; px.palette[5] = p.l; hexBuf = Hex(px.palette[sel]); c = true; }
            }
            GUILayout.EndHorizontal();
            // swatches
            GUILayout.BeginHorizontal();
            foreach (var s in Swatches)
            {
                var r = GUILayoutUtility.GetRect(26, 22, GUILayout.Width(26), GUILayout.Height(22));
                var col = (Color)px.palette[s.idx];
                if (sel == s.idx) { GUI.color = new Color(1f, 0.85f, 0.35f); GUI.DrawTexture(new Rect(r.x - 2, r.y - 2, r.width + 4, r.height + 4), Texture2D.whiteTexture); }
                GUI.color = col; GUI.DrawTexture(r, Texture2D.whiteTexture); GUI.color = Color.white;
                if (GUI.Button(r, new GUIContent("", s.name), GUIStyle.none)) { sel = s.idx; hexBuf = Hex(px.palette[sel]); }
            }
            GUILayout.EndHorizontal();
            string sname = ""; foreach (var s in Swatches) if (s.idx == sel) sname = s.name;
            GUILayout.Label(sname, sLbl);
            var pc = px.palette[sel]; float rr = pc.r, gg = pc.g, bb = pc.b; bool cc = false, fromHex = false;
            cc |= Row("Red", ref rr, 0, 255, 1, "0"); cc |= Row("Green", ref gg, 0, 255, 1, "0"); cc |= Row("Blue", ref bb, 0, 255, 1, "0");
            GUILayout.BeginHorizontal();
            GUILayout.Label("Hex", sLbl, GUILayout.Width(92));
            var nh = GUILayout.TextField(hexBuf, 7, GUILayout.Width(80));
            if (nh != hexBuf) { hexBuf = nh; if (TryHex(nh, out var hc)) { rr = hc.r; gg = hc.g; bb = hc.b; cc = true; fromHex = true; } }
            GUILayout.EndHorizontal();
            if (cc)
            {
                var nc = new Color32((byte)rr, (byte)gg, (byte)bb, 255); px.palette[sel] = nc;
                if (sel == 7 && irisFollow) { px.palette[3] = Mul(nc, 0.58f); px.palette[5] = Lift(nc, 0.42f); }
                if (!fromHex) hexBuf = Hex(nc);
                c = true;
            }
            if (sel == 7) irisFollow = GUILayout.Toggle(irisFollow, " Dark and light iris follow the mid tone", sTog);
            if (c) Changed();

            GUILayout.Space(4); GUILayout.Label("Preview", sHead);
            GUILayout.BeginHorizontal();
            if (Btn("Follow the script", !preview, 0, "Moods, talking and blinks come from the script at the current time")) { preview = false; face.Invalidate(); host?.MarkDirty?.Invoke(); }
            if (Btn("Preview here", preview, 0, "Try moods and talking with the buttons below")) { preview = true; face.Invalidate(); }
            GUILayout.EndHorizontal();
            if (PlayingNow) GUILayout.Label("Playing: the face follows the script (pause to preview here).", sSmall);
            GUILayout.BeginHorizontal(); n = 0;
            foreach (var m in px.MoodNames)
            {
                if (n++ == 3) { GUILayout.EndHorizontal(); GUILayout.BeginHorizontal(); }
                if (Btn(m, preview && face.TuneMood == m)) { face.TuneMood = m; preview = true; face.Invalidate(); }
            }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            bool tt = GUILayout.Toggle(face.TuneTalk, " Talking", sTog), tb = GUILayout.Toggle(face.TuneBlink, " Blinking", sTog), tg = GUILayout.Toggle(face.TuneGlance, " Glances", sTog);
            if (tt != face.TuneTalk || tb != face.TuneBlink || tg != face.TuneGlance) { face.TuneTalk = tt; face.TuneBlink = tb; face.TuneGlance = tg; preview = true; face.Invalidate(); }
            GUILayout.EndHorizontal();

            // checks
            GUILayout.Space(4);
            int pe = Mathf.RoundToInt(hidE * 100), pm = Mathf.RoundToInt(hidM * 100);
            GUILayout.Label(pe > 12 ? $"⚠ {pe}% of the eyes are hidden (fringe / mask edge): move down or make smaller." : pe > 0 ? $"Up to {pe}% of the eyes tuck under the fringe." : "✓ Eyes fully visible.", pe > 12 ? sWarn : sOk);
            GUILayout.Label(pm > 0 ? $"⚠ {pm}% of the mouth is hidden." : "✓ Mouth fully visible.", pm > 0 ? sWarn : sOk);
            GUILayout.Label(gap < 1 ? "⚠ The talking mouth reaches the eyes: move the mouth down." : $"✓ Mouth stays {gap} art pixels below the eyes.", gap < 1 ? sWarn : sOk);

            GUILayout.Space(6);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent(dirty ? "💾 Save into character" : "Saved", "Writes these settings into the character's faceframes.json (the old file goes to Documents/PolyApp/FaceBackups)"), sOn, GUILayout.Height(28))) Save();
            if (Btn("Revert", false, 60, "Back to the last saved settings")) Revert();
            GUILayout.EndHorizontal();
            if (!string.IsNullOrEmpty(msg)) GUILayout.Label(msg, sSmall);
        }

        // ---------------------------------------------------------------- save / revert
        public string Save()
        {
            if (px == null || face == null) return msg = "Nothing to save.";
            var path = face.SourcePath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return msg = "Save failed: faceframes.json not found.";
            try
            {
                var text = File.ReadAllText(path);
                var d = Json.Parse(text) as Dictionary<string, object>;
                var b = d?.O("pixelface"); if (b == null) return msg = "Save failed: no pixelface block in " + path;
                var bdir = Path.Combine(PolyPaths.UserRoot, "FaceBackups", Safe(ch != null && ch.Key != null ? ch.Key : who ?? "face"));
                Directory.CreateDirectory(bdir);
                File.Copy(path, Path.Combine(bdir, "faceframes-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json"), true);
                b["settings"] = px.Settings();
                var tmp = path + ".tmp"; File.WriteAllText(tmp, Json.Write(d, false));
                File.Copy(tmp, path, true); File.Delete(tmp);
                saved = px.Settings(); dirty = false;
                msg = "Saved into " + Path.GetFileName(Path.GetDirectoryName(path)) + "/faceframes.json (backup in Documents/PolyApp/FaceBackups).";
                host?.Status?.Invoke(msg);
            }
            catch (Exception e) { msg = "Save failed: " + e.Message; }
            return msg;
        }

        public void Revert()
        {
            if (px == null || saved == null) return;
            px.Apply(saved); dirty = false; checksDirty = true; hexBuf = Hex(px.palette[sel]);
            face.PixelChanged(); host?.MarkDirty?.Invoke(); msg = "Back to the saved face.";
        }

        static string Safe(string s) { foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_'); return s.Replace('/', '_').Replace('\\', '_').Replace("..", "_"); }
        static string Hex(Color32 c) => "#" + c.r.ToString("x2") + c.g.ToString("x2") + c.b.ToString("x2");
        static bool TryHex(string s, out Color32 c)
        {
            c = default; s = (s ?? "").Trim().TrimStart('#');
            if (s.Length != 6 || !int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v)) return false;
            c = new Color32((byte)(v >> 16), (byte)(v >> 8), (byte)v, 255); return true;
        }
        static Color32 Mul(Color32 c, float k) => new Color32((byte)(c.r * k), (byte)(c.g * k), (byte)(c.b * k), 255);
        static Color32 Lift(Color32 c, float k) => new Color32((byte)(c.r + (255 - c.r) * k), (byte)(c.g + (255 - c.g) * k), (byte)(c.b + (255 - c.b) * k), 255);

        System.Collections.IEnumerator GrabWindow(string path)
        {
            yield return new WaitForEndOfFrame();
            var tex = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0); tex.Apply();
            Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllBytes(path, tex.EncodeToPNG()); Destroy(tex);
        }

        // ---------------------------------------------------------------- MCP link
        public object Link(Dictionary<string, string> q)
        {
            var r = new Dictionary<string, object>();
            try
            {
                if (q.ContainsKey("close")) Close();
                if (q.TryGetValue("open", out var oid)) Open(string.IsNullOrEmpty(oid) ? null : oid);
                if (px != null)
                {
                    if (q.TryGetValue("set", out var sv))
                    {
                        var s = new Dictionary<string, object>();
                        foreach (var kv in sv.Split(',')) { var p = kv.Split(':'); if (p.Length == 2 && double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var dv)) s[p[0].Trim()] = dv; }
                        px.Apply(s); Changed();
                    }
                    if (q.TryGetValue("palette", out var pv))
                        foreach (var kv in pv.Split(',')) { var p = kv.Split(':'); if (p.Length == 2 && int.TryParse(p[0], out int pi) && pi >= 0 && pi < px.palette.Length && TryHex(p[1], out var pc)) { px.palette[pi] = pc; Changed(); } }
                    if (q.TryGetValue("mood", out var mv)) { face.TuneMood = mv; preview = true; face.Invalidate(); }
                    if (q.TryGetValue("talk", out var tv)) { face.TuneTalk = tv == "1"; preview = true; }
                    if (q.TryGetValue("blink", out var bv)) { face.TuneBlink = bv == "1"; preview = true; }
                    if (q.TryGetValue("glance", out var gv)) { face.TuneGlance = gv == "1"; preview = true; }
                    if (q.TryGetValue("preview", out var pvw)) { preview = pvw == "1"; face.Invalidate(); host?.MarkDirty?.Invoke(); }
                    if (q.ContainsKey("revert")) Revert();
                    if (q.TryGetValue("save", out var sav) && sav == "1") r["saved"] = Save();
                    px.Hidden(out hidE, out hidM); gap = px.MouthGap(); checksDirty = false;
                    r["settings"] = px.Settings(); r["dirty"] = dirty;
                    r["checks"] = new Dictionary<string, object> { { "eyes_hidden_pct", Mathf.RoundToInt(hidE * 100) }, { "mouth_hidden_pct", Mathf.RoundToInt(hidM * 100) }, { "mouth_gap_art_px", gap } };
                    r["mood"] = face.TuneMood; r["file"] = face.SourcePath; r["preview"] = preview; r["follows_script"] = !Driving;
                }
                if (q.TryGetValue("ui", out var up)) { StartCoroutine(GrabWindow(up)); r["ui"] = up + " (written at the end of this frame)"; }   // whole window, panel included
            }
            catch (Exception e) { r["error"] = e.Message; }
            r["open"] = On; r["who"] = who; r["msg"] = msg;
            var tl = new List<object>(); foreach (var x in Tunable()) tl.Add(x.id); r["tunable"] = tl;
            return r;
        }
    }
}
