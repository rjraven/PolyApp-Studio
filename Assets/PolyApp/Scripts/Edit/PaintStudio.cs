// [paint] Paint studio: the Polybox "Paint texture" step inside PolyApp. Button "🎨 Paint (P)" next to Edit; when open, a tool
// panel on the LEFT of the preview area and the character in its own view (orbit / pan / zoom) on the right of it.
// Mouse in the view: left = current tool, right-drag = orbit, middle-drag or Ctrl+left = pan, wheel = zoom to the cursor.
// Keys: B brush, E eraser, I pick, F fill, L lasso, O orbit, [ ] brush size, Ctrl+Z / Ctrl+Y undo / redo,
// lasso: click corners, click the first point / double-click / Enter closes it, Backspace removes the last corner, Esc cancels.
// Save writes Documents/PolyApp/Characters/<key>/model.glb (the character loads it instead of the bundled one; older saves
// go to backup/), then the characters in the scene reload. Engine: PaintKit.cs. MCP: GET /paint (see Link()).
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace PolyApp
{
    public partial class PaintStudio : MonoBehaviour   // [rbx shape] Roblox Body / Hair / Outfit tabs: PaintStudio.Rbx.cs
    {
        public class Host
        {
            public Func<Rect> Area;              // the preview area (GUI coords, before any panel)
            public Func<float> UiScale;
            public Action Pause;
            public Action ReloadCharacters;
            public Action<string> Status;
            public Func<IEnumerable<string>> CastKeys; // character keys used by the open script (shown first)
        }
        public static PaintStudio Instance { get; private set; }
        public static bool IsOpen => Instance != null && Instance.On;
        Host host;
        public bool On { get; private set; }

        static readonly Vector3 Origin = new Vector3(0, -3000, 0);
        PaintKit kit; string key = "noa"; string msg = "";
        BlockSkin bs;   // [block skin] block characters only (null = the normal texture painter, unchanged)
        bool Edited() => bs != null ? bs.Edited || (ep != null && ep.Edited) : kit != null && (kit.IsEdited() || rxDirty);
        // [block eyes] eye-pack editor (block characters): Skin / Eyes tabs
        EyePack ep; string epFrame = "happy"; bool eyesTab; float eyeZoom = 18f; Vector2 eyeScroll; char epChar = 'k';
        string eyeTool = "brush"; bool eyeMirror = true, showFrames, epStroke, palDrag; Texture2D faceTex; bool faceDirty = true;
        readonly List<PaintKit.Part> faceParts = new List<PaintKit.Part>();
        Camera cam; RenderTexture rt; Light keyLight;
        // camera: orbit around target
        Vector3 target; float yaw, pitch = 0.08f, dist = 2.4f; bool turntable, lit;
        string tool = "brush";
        Rect panel, view; Vector2 scroll; bool confirmClose, confirmReset;
        readonly List<Color32> recent = new List<Color32>();
        // input state
        enum Drag { None, Orbit, Pan, Paint }
        Drag drag; Vector2 last; bool strokeOn;
        readonly List<Vector2> lasso = new List<Vector2>(); Vector2 mouse;
        string hexBuf = "";
        GUIStyle sHead, sLbl, sSmall, sBtn, sOn; bool stylesOk;

        public static PaintStudio Attach(Host h)
        {
            if (Instance == null) { var go = new GameObject("PaintStudio"); DontDestroyOnLoad(go); Instance = go.AddComponent<PaintStudio>(); }
            Instance.host = h; return Instance;
        }

        // ---------------------------------------------------------------- open / close
        public void Toggle() { if (On) Close(false); else Open(key); }

        public void Open(string k)
        {
            try
            {
                if (PoseEditor.Instance != null && PoseEditor.Instance.On) PoseEditor.Instance.Toggle();
                host?.Pause?.Invoke();
                CloseKit();
                key = k;
                kit = PaintKit.Open(k, Origin);
                bs = BlockSkin.IsBlock(k) ? new BlockSkin(kit, k) : null;   // [block skin]
                RbxOpen(k);   // [rbx shape] Roblox characters: load the saved shape and show it
                ep = null; faceParts.Clear(); faceDirty = true;
                if (bs != null)
                {
                    try { ep = new EyePack(k); if (!ep.states.ContainsKey(epFrame)) epFrame = ep.names.Count > 0 ? ep.names[0] : epFrame; if (!ep.palette.ContainsKey(epChar) && ep.palOrder.Count > 0) epChar = ep.palOrder[0]; }
                    catch (Exception ee) { ep = null; Debug.LogWarning("[Paint] eye pack: " + ee.Message); }
                    foreach (var p in kit.parts) if (p.T != null && p.T != bs.T) faceParts.Add(p);
                }
                if (bs != null && (tool == "lasso" || tool == "orbit")) tool = "brush";
                Physics.SyncTransforms();
                EnsureCamera();
                FrameAll(0f);
                kit.SetLit(lit);
                On = true; confirmClose = confirmReset = false; lasso.Clear();
                msg = kit.fromOverride ? "Your painted version of " + k + " is loaded." : "Original " + k + " loaded.";
                if (k == "noa") msg += " (Her eyes and mouth are drawn on top from face frames: painting the face only changes the skin.)";
                if (bs != null) msg = "Block skin: " + k + "'s own skin" + (bs.loadedFile ? " (skin.png)" : "") + ". One click = one skin pixel.";
                if (RbxOn) msg = RbxOpenMsg(k);   // [rbx shape]
            }
            catch (Exception e) { msg = "Could not open " + k + ": " + e.Message; Debug.LogError("[Paint] " + e); CloseKit(); On = false; }
        }

        public void Close(bool force)
        {
            if (!force && Edited() && !confirmClose) { confirmClose = true; msg = "Unsaved paint — press Close again to throw it away."; return; }
            CloseKit(); On = false; confirmClose = false; RbxForget();
        }

        void CloseKit()
        {
            kit?.Dispose(); kit = null; bs = null; ep = null; faceParts.Clear(); lasso.Clear(); drag = Drag.None;
            if (strokeOn) strokeOn = false;
        }

        void EnsureCamera()
        {
            if (cam == null)
            {
                var go = new GameObject("PaintCam"); go.transform.SetParent(transform, false);
                cam = go.AddComponent<Camera>(); cam.enabled = false;
                cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.082f, 0.086f, 0.11f);
                cam.cullingMask = 1 << PaintKit.Layer; cam.nearClipPlane = 0.02f; cam.farClipPlane = 50f; cam.fieldOfView = 35f;
                var ud = cam.GetUniversalAdditionalCameraData(); ud.renderPostProcessing = false; ud.volumeLayerMask = 0; ud.antialiasing = AntialiasingMode.None; // exact colours: no grain / grading
                var lg = new GameObject("PaintKey"); lg.transform.SetParent(transform, false);
                keyLight = lg.AddComponent<Light>(); keyLight.type = LightType.Directional; keyLight.intensity = 1.1f; keyLight.cullingMask = 1 << PaintKit.Layer; keyLight.enabled = false;
            }
            // the main render camera must never see the studio
            foreach (var c in Camera.allCameras) if (c != cam) c.cullingMask &= ~(1 << PaintKit.Layer);
        }

        void FrameAll(float yawDeg)
        {
            var b = kit.bounds; target = b.center; yaw = yawDeg * Mathf.Deg2Rad; pitch = 0.08f;
            float h = Mathf.Max(b.size.y, Mathf.Max(b.size.x, b.size.z) * 0.8f);
            dist = h * 0.5f / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.15f;
        }

        void PlaceCamera()
        {
            var dir = new Vector3(Mathf.Sin(yaw) * Mathf.Cos(pitch), Mathf.Sin(pitch), Mathf.Cos(yaw) * Mathf.Cos(pitch));
            cam.transform.position = target + dir * dist;
            cam.transform.rotation = Quaternion.LookRotation(-dir, Mathf.Abs(dir.y) > 0.995f ? Vector3.back : Vector3.up);
            keyLight.transform.rotation = Quaternion.LookRotation(-dir + Vector3.down * 0.6f + cam.transform.right * 0.35f);
        }

        /// <summary>Ctrl+Z / Ctrl+Y while the studio is open (called by PolyAppMain's undo, which runs once per frame).</summary>
        public void UndoKey(bool redo) { if (RbxOn && rxTab != 3) { RbxUndo(redo); return; } if (bs != null && eyesTab && ep != null) { var f = redo ? ep.Redo() : ep.Undo(); if (f != null) epFrame = f; faceDirty = true; return; } if (bs != null) { if (redo) bs.Redo(); else bs.Undo(); return; } if (kit == null) return; if (redo) kit.Redo(); else kit.Undo(); }

        // ---------------------------------------------------------------- frame
        void LateUpdate()
        {
            if (!On || kit == null || cam == null) return;
            if (turntable && drag == Drag.None) yaw += Time.unscaledDeltaTime * 0.6f;
            kit.Upload();
            if (bs != null && ep != null && faceParts.Count > 0) UpdateFaceTex();   // [block eyes] the frame being edited, live on her face
            int w = Mathf.Max(64, Mathf.RoundToInt(view.width)), h = Mathf.Max(64, Mathf.RoundToInt(view.height));
            if (rt == null || rt.width != w || rt.height != h)
            {
                if (rt != null) { rt.Release(); Destroy(rt); }
                rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4, name = "PaintRT" };
            }
            PlaceCamera();
            cam.targetTexture = rt; cam.aspect = w / (float)h;
            RenderClean();
        }

        // the look's VHS / grain full-screen pass runs on every URP camera: switch it off for the studio render
        static readonly int VhsId = Shader.PropertyToID("_PolyVHS"), FxId = Shader.PropertyToID("_PolyFx"); // VHS + look textures
        void RenderClean()
        {
            float vhs = Shader.GetGlobalFloat(VhsId), fx = Shader.GetGlobalFloat(FxId);
            Shader.SetGlobalFloat(VhsId, 0f); Shader.SetGlobalFloat(FxId, 0f); keyLight.enabled = lit;
            try { cam.Render(); } finally { keyLight.enabled = false; Shader.SetGlobalFloat(VhsId, vhs); Shader.SetGlobalFloat(FxId, fx); }
        }

        // ---------------------------------------------------------------- GUI
        void Styles()
        {
            if (stylesOk) return;
            sHead = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold }; sHead.normal.textColor = new Color(1f, 0.9f, 0.6f);
            sLbl = new GUIStyle(GUI.skin.label) { fontSize = 12, wordWrap = true }; sLbl.normal.textColor = new Color(0.92f, 0.95f, 1f);
            sSmall = new GUIStyle(sLbl) { fontSize = 10 }; sSmall.normal.textColor = new Color(0.75f, 0.8f, 0.9f);
            sBtn = new GUIStyle(GUI.skin.button) { fontSize = 12 };
            sOn = new GUIStyle(sBtn) { fontStyle = FontStyle.Bold }; sOn.normal.textColor = sOn.hover.textColor = new Color(1f, 0.85f, 0.35f);
            stylesOk = true;
        }

        void OnGUI()
        {
            if (host == null) return;
            GUI.depth = -60;
            Styles();
            var e = Event.current;
            // P toggles (not while typing)
            if (e.type == EventType.KeyDown && GUIUtility.keyboardControl == 0 && e.keyCode == KeyCode.P && !e.control && !e.alt && !(PoseEditor.Instance != null && PoseEditor.Instance.On)) { Toggle(); e.Use(); return; }
            var area = host.Area();
            if (e.type == EventType.Repaint) { overButton = false; wantCursor = null; }
            try { OnGUIInner(e, area); }
            finally { if (e.type == EventType.Repaint) { if (!On) { overButton = false; wantCursor = null; } ApplyCursor(); } }
        }

        void OnGUIInner(Event e, Rect area)
        {
            if (!On)
            {
                // the toggle under the Edit button (grey margin when there is one)
                if (PoseEditor.Instance != null && PoseEditor.Instance.On) return;
                var eb = PoseEditor.EditButtonRect.width > 0 ? PoseEditor.EditButtonRect : new Rect(area.x + 2, area.y + 2, 92, 22);
                var pb = new Rect(eb.xMax + 4, eb.y, 100, eb.height);
                if (GUI.Button(pb, new GUIContent("🎨 Paint (P)", "Clean up a character's texture"), GUI.skin.button)) Open(PickDefaultKey());
                return;
            }
            float us = host.UiScale != null ? host.UiScale() : 1f;
            float pw = Mathf.Min(320f * us, area.width * 0.45f);
            panel = new Rect(area.x, area.y, pw, area.height);
            view = new Rect(panel.xMax + 6, area.y, area.width - pw - 6, area.height);

            // view
            GUI.color = Color.white;
            if (rt != null) GUI.DrawTexture(view, rt, ScaleMode.StretchToFill, false);
            bool rxView = RbxOn && rxTab != 3;   // [rbx shape] Body / Hair / Outfit tab: the paint tools are off
            if (rxView && rxPending && GUIUtility.hotControl == 0 && drag == Drag.None && e.type == EventType.Repaint) RbxApply(true);
            if (e.type == EventType.Repaint && view.Contains(e.mousePosition) && (rxView ? RbxFit : tool != "orbit") && drag != Drag.Orbit && drag != Drag.Pan) wantCursor = !rxView && tool == "pick" ? "pick" : "paint";
            ViewInput(e);
            DrawOverlay();

            // panel (scaled)
            var prev = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(new Vector3(panel.x, panel.y, 0), Quaternion.identity, new Vector3(us, us, 1));
            GUILayout.BeginArea(new Rect(0, 0, panel.width / us, panel.height / us), GUI.skin.box);
            scroll = GUILayout.BeginScrollView(scroll);
            PanelGUI();
            GUILayout.EndScrollView();
            GUILayout.EndArea();
            GUI.matrix = prev;
        }

        string PickDefaultKey()
        {
            if (host?.CastKeys != null) foreach (var k in host.CastKeys()) if (File.Exists(PaintKit.OriginalPath(k))) return k;
            return "noa";
        }

        IEnumerable<string> AllKeys()
        {
            var dir = Path.Combine(PolyPaths.Content, "Characters");
            if (Directory.Exists(dir)) foreach (var d in Directory.GetDirectories(dir)) if (File.Exists(Path.Combine(d, "model.glb"))) yield return Path.GetFileName(d);
        }

        // [char picker] the character list as grouped rows (3 per row) with a search box, instead of one endless horizontal row:
        // Characters (noa, robot, Corona ...), Block characters (profile type mcskin), Backups / parts (folded by default).
        // The folder scan is cached (re-read every 5 s), not done on every GUI event.
        string charSearch = ""; readonly bool[] groupOpen = new bool[4]; float keysAt = -99; readonly List<(string key, int group)> keyCache = new List<(string, int)>();
        static readonly string[] GroupNames = { "Characters", "Block characters", "Roblox characters", "Backups / parts" };
        void RefreshKeys()
        {
            if (Time.realtimeSinceStartup - keysAt < 5f && keyCache.Count > 0) return;
            keysAt = Time.realtimeSinceStartup; keyCache.Clear();
            foreach (var k in AllKeys())
            {
                int g = 0; string lk = k.ToLowerInvariant();
                if (lk.Contains("backup") || lk.Contains("_parts") || lk.Contains("_old")) g = 3;
                else
                {
                    try { var pp = Path.Combine(PolyPaths.Character(k), "profile.json"); if (File.Exists(pp) && File.ReadAllText(pp).Contains("\"mcskin\"")) g = 1; } catch { }
                    if (g == 0 && RbxShape.IsRoblox(k)) g = 2;   // [rbx shape] own group: these open with the Body / Hair / Outfit tabs
                }
                keyCache.Add((k, g));
            }
            keyCache.Sort((a, b) => a.group != b.group ? a.group.CompareTo(b.group) : string.Compare(a.key, b.key, System.StringComparison.OrdinalIgnoreCase));
        }
        void CharPickerGUI()
        {
            RefreshKeys();
            GUILayout.BeginHorizontal();
            GUILayout.Label("🔍", sLbl, GUILayout.Width(22));
            charSearch = GUILayout.TextField(charSearch ?? "", GUILayout.MinWidth(80));
            if (charSearch.Length > 0 && Btn("✕", false, 26, "clear the search")) charSearch = "";
            GUILayout.EndHorizontal();
            string q = (charSearch ?? "").Trim().ToLowerInvariant();
            const int perRow = 3;
            for (int g = 0; g < GroupNames.Length; g++)
            {
                var list = new List<string>();
                foreach (var e in keyCache) if (e.group == g && (q.Length == 0 || e.key.ToLowerInvariant().Contains(q))) list.Add(e.key);
                if (list.Count == 0) continue;
                // every group is folded by default (user); a search opens the groups with matches
                bool open = groupOpen[g] || q.Length > 0;
                string cur = list.Contains(key) ? "  · " + key : "";
                if (Btn((open ? "▼ " : "▶ ") + GroupNames[g] + " (" + list.Count + ")" + cur, list.Contains(key), 0, "show / hide")) groupOpen[g] = !groupOpen[g];
                if (!open) continue;
                for (int i = 0; i < list.Count; i += perRow)
                {
                    GUILayout.BeginHorizontal();
                    for (int j = i; j < Mathf.Min(i + perRow, list.Count); j++)
                    {
                        var k = list[j];
                        if (Btn(k, k == key)) { if (k != key) { if (Edited() && !confirmClose) { confirmClose = true; msg = "Unsaved paint — click the character again to switch anyway."; } else Open(k); } }
                    }
                    for (int j = list.Count; j < i + perRow; j++) GUILayout.FlexibleSpace();   // keep the last row's buttons the same width
                    GUILayout.EndHorizontal();
                }
            }
        }

        bool Btn(string t, bool on = false, float w = 0, string tip = null)
        {
            var gc = new GUIContent(t, tip);
            bool r = w > 0 ? GUILayout.Button(gc, on ? sOn : sBtn, GUILayout.Width(w)) : GUILayout.Button(gc, on ? sOn : sBtn);
            Feedback(GUILayoutUtility.GetLastRect(), r, on);
            return r;
        }
        bool BigBtn(string t, string tip)
        {
            bool r = GUILayout.Button(new GUIContent(t, tip), sOn, GUILayout.Height(30));
            Feedback(GUILayoutUtility.GetLastRect(), r, false);
            return r;
        }

        // [ui feedback] hovered button = yellow outline, the selected tool = a yellow bar under it, a click = a short yellow
        // flash; over a paint area the cursor becomes a crosshair (pick = a ring), so it is always clear what the mouse does.
        Rect flashRect; float flashT = -9;
        void Feedback(Rect rr, bool clicked, bool on)
        {
            var ev = Event.current;
            if (clicked) { flashRect = rr; flashT = Time.realtimeSinceStartup; }
            if (ev.type != EventType.Repaint) return;
            var gold = new Color(1f, 0.82f, 0.3f, 1f);
            if (on) Fill(new Rect(rr.x + 3, rr.yMax - 3, rr.width - 6, 2), gold);
            if (rr.Contains(ev.mousePosition))
            {
                Fill(new Rect(rr.x, rr.y, rr.width, 2), gold); Fill(new Rect(rr.x, rr.yMax - 2, rr.width, 2), gold);
                Fill(new Rect(rr.x, rr.y, 2, rr.height), gold); Fill(new Rect(rr.xMax - 2, rr.y, 2, rr.height), gold);
                Fill(rr, new Color(1f, 0.85f, 0.35f, 0.08f));
                overButton = true;
            }
            float age = Time.realtimeSinceStartup - flashT;
            if (age < 0.3f && rr == flashRect) Fill(rr, new Color(1f, 0.85f, 0.35f, 0.45f * (1f - age / 0.3f)));
        }
        bool overButton; string wantCursor, curCursor; Texture2D curCross, curRing;
        void ApplyCursor()
        {
            string want = overButton ? null : wantCursor;
            if (want == curCursor) return; curCursor = want;
            if (curCross == null) { curCross = MakeCursor(false); curRing = MakeCursor(true); }
            if (want == null) Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
            else Cursor.SetCursor(want == "pick" ? curRing : curCross, new Vector2(15, 15), CursorMode.Auto);
        }
        static Texture2D MakeCursor(bool ring)
        {
            var t = new Texture2D(32, 32, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point }; var px = new Color32[32 * 32];
            void P(int x, int y, Color32 c) { if (x >= 0 && y >= 0 && x < 32 && y < 32) px[y * 32 + x] = c; }
            var k = new Color32(0, 0, 0, 255); var w = new Color32(255, 255, 255, 255);
            for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i < 32; i++)
                {
                    var c = pass == 0 ? k : w; int o = pass == 0 ? 1 : 0;
                    if (ring) { for (int a = 0; a < 64; a++) { float an = a / 64f * Mathf.PI * 2; for (int d = -o; d <= o; d++) P(15 + Mathf.RoundToInt(Mathf.Cos(an) * (7 + d)), 15 + Mathf.RoundToInt(Mathf.Sin(an) * (7 + d)), c); } P(15, 15, c); break; }
                    if (i < 12 || i > 18) for (int d = -o; d <= o; d++) { P(i, 15 + d, c); P(15 + d, i, c); }
                }
            t.SetPixels32(px); t.Apply(false); return t;
        }

        void PanelGUI()
        {
            GUILayout.Label(RbxOn ? "🎨 Roblox character editor" : "🎨 Paint texture", sHead);
            CharPickerGUI();
            if (!string.IsNullOrEmpty(msg)) GUILayout.Label(msg, sSmall);
            GUILayout.Space(4);
            if (bs != null) { BlockPanelGUI(); return; }   // [block skin]
            if (RbxOn && !RbxPanelGUI()) return;           // [rbx shape] Body / Hair / Outfit tabs (true = the Paint tab: tools below)

            // tools
            GUILayout.Label("Tool", sLbl);
            GUILayout.BeginHorizontal();
            if (Btn("Brush", tool == "brush", 0, "B")) SetTool("brush");
            if (Btn("Eraser", tool == "eraser", 0, "E: back to the original")) SetTool("eraser");
            if (Btn("Pick", tool == "pick", 0, "I: take a colour from the model")) SetTool("pick");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (Btn("Fill", tool == "fill", 0, "F: smart fill (connected, similar colour)")) SetTool("fill");
            if (Btn("Lasso", tool == "lasso", 0, "L: click corners, close on the first point / Enter")) SetTool("lasso");
            if (Btn("Orbit", tool == "orbit", 0, "O: left-drag turns the view")) SetTool("orbit");
            GUILayout.EndHorizontal();

            // colour
            GUILayout.Space(4);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Colour", sLbl, GUILayout.Width(52));
            var sw = GUILayoutUtility.GetRect(36, 20, GUILayout.Width(36)); var oc = GUI.color; GUI.color = kit != null ? (Color)kit.color : Color.white; GUI.DrawTexture(sw, Texture2D.whiteTexture); GUI.color = oc;
            if (kit != null)
            {
                string hx = "#" + ColorUtility.ToHtmlStringRGB(kit.color);
                if (GUIUtility.keyboardControl == 0 || hexBuf == "") hexBuf = hx;
                hexBuf = GUILayout.TextField(hexBuf, GUILayout.Width(80));
                if (hexBuf != hx && ColorUtility.TryParseHtmlString(hexBuf.StartsWith("#") ? hexBuf : "#" + hexBuf, out var pc) && hexBuf.TrimStart('#').Length == 6) kit.color = (Color32)pc;
            }
            GUILayout.EndHorizontal();
            if (kit != null)
            {
                var c = kit.color;
                c.r = (byte)Slider("R", c.r, 0, 255); c.g = (byte)Slider("G", c.g, 0, 255); c.b = (byte)Slider("B", c.b, 0, 255);
                kit.color = c;
                if (recent.Count > 0)
                {
                    GUILayout.BeginHorizontal();
                    foreach (var rc in recent.ToArray())
                    {
                        var r = GUILayoutUtility.GetRect(22, 18, GUILayout.Width(22)); GUI.color = rc; GUI.DrawTexture(r, Texture2D.whiteTexture); GUI.color = Color.white;
                        if (Event.current.type == EventType.MouseDown && r.Contains(Event.current.mousePosition)) { kit.color = rc; Event.current.Use(); }
                    }
                    GUILayout.EndHorizontal();
                }
            }

            // tool settings
            if (kit != null)
            {
                GUILayout.Space(4);
                if (tool == "brush" || tool == "eraser") { kit.size = Slider("Size", kit.size, 2, 200); kit.strength = Slider("Strength", kit.strength * 100, 3, 100) / 100f; }
                if (tool == "brush" || tool == "fill" || tool == "lasso")
                {
                    kit.tolerance = Slider("Tolerance", kit.tolerance, 2, 120);
                    kit.smart = GUILayout.Toggle(kit.smart, new GUIContent(" Smart: only similar colours", "Brush: only paints colours near where the stroke started. Fill: only texels near the clicked colour."));
                    kit.shade = GUILayout.Toggle(kit.shade, new GUIContent(" Keep shading", "Keeps the light / dark of what you paint over"));
                }
                if (tool == "lasso")
                {
                    GUILayout.Label("Lasso does", sLbl);
                    GUILayout.BeginHorizontal();
                    foreach (var a in new[] { "paint", "erase", "hide", "unhide" })
                        if (Btn(a == "erase" ? "restore" : a, kit.lassoAction == a)) kit.lassoAction = a;
                    GUILayout.EndHorizontal();
                    kit.lassoSeed = GUILayout.Toggle(kit.lassoSeed, new GUIContent(" Paint only the first point's colour", "Lasso paint: only texels similar to the colour under the first corner"));
                    GUILayout.Label("Click corners · close on the first point, double-click or Enter · Backspace = undo corner · Esc = cancel", sSmall);
                }
            }

            // edit + save
            GUILayout.Space(6);
            GUILayout.BeginHorizontal();
            GUI.enabled = kit != null && kit.CanUndo; if (Btn("↶ Undo", false, 0, "Ctrl+Z")) kit.Undo();
            GUI.enabled = kit != null && kit.CanRedo; if (Btn("↷ Redo", false, 0, "Ctrl+Y")) kit.Redo();
            GUI.enabled = kit != null;
            if (Btn(confirmReset ? "Sure? reset" : "Reset all", confirmReset, 0, "All paint back to the loaded texture (can be undone)")) { if (confirmReset) { kit.ResetAll(); confirmReset = false; msg = "Back to the loaded texture."; } else confirmReset = true; }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.Space(4);
            GUI.enabled = kit != null;
            if (GUILayout.Button(new GUIContent("💾 Save into character", "Writes Documents/PolyApp/Characters/" + key + "/model.glb; older saves go to backup/"), sOn, GUILayout.Height(30))) Save();
            GUI.enabled = true;
            GUILayout.BeginHorizontal();
            if (File.Exists(PaintKit.OverridePath(key)) && Btn("↺ Back to original", false, 0, "The bundled model loads again; your painted file moves to backup/"))
            { PaintKit.MoveToBackup(key); host?.ReloadCharacters?.Invoke(); Open(key); msg = "Back to the original model (your painted file is in backup/)."; }
            if (Btn("Close")) Close(false);
            GUILayout.EndHorizontal();
            // view
            GUILayout.Space(6);
            GUILayout.Label("View", sLbl);
            GUILayout.BeginHorizontal();
            if (Btn("Front")) SetView(0, 0.08f); if (Btn("Back")) SetView(180, 0.08f); if (Btn("Left")) SetView(-90, 0.08f); if (Btn("Right")) SetView(90, 0.08f); if (Btn("Top")) SetView(yaw * Mathf.Rad2Deg, 1.45f);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (Btn("Fit")) { if (kit != null) FrameAll(yaw * Mathf.Rad2Deg); }
            if (Btn("Turntable", turntable)) turntable = !turntable;
            if (Btn("Flat", !lit, 0, "Exact texture colours")) { lit = false; kit?.SetLit(false); }
            if (Btn("Lit", lit, 0, "With light and shade")) { lit = true; kit?.SetLit(true); }
            GUILayout.EndHorizontal();
            GUILayout.Label("Right-drag = turn · middle-drag / Ctrl+drag = move · wheel = zoom to the cursor · [ ] = brush size", sSmall);

        }

        float Slider(string label, float v, float min, float max)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, sLbl, GUILayout.Width(70));
            v = GUILayout.HorizontalSlider(v, min, max);
            GUILayout.Label(Mathf.RoundToInt(v).ToString(), sSmall, GUILayout.Width(30));
            GUILayout.EndHorizontal();
            return v;
        }

        void SetTool(string t) { tool = t; if (t != "lasso") lasso.Clear(); }
        void SetView(float yawDeg, float p) { yaw = yawDeg * Mathf.Deg2Rad; pitch = p; turntable = false; }

        // ---------------------------------------------------------------- [block skin] panel (block characters only)
        void BlockPanelGUI()
        {
            GUILayout.BeginHorizontal();
            if (Btn("Skin", !eyesTab, 0, "Recolour the skin: outfit, hair, face")) { eyesTab = false; faceDirty = true; }
            GUI.enabled = ep != null;
            if (Btn("Eyes" + (ep == null ? " (no pack)" : ""), eyesTab, 0, "Draw the eye expressions")) { eyesTab = true; faceDirty = true; }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            if (eyesTab && ep != null) { EyePanelGUI(); return; }
            GUILayout.Label("Tool", sLbl);
            GUILayout.BeginHorizontal();
            if (Btn("Brush", tool == "brush", 0, "B: paint skin pixels")) SetTool("brush");
            if (Btn("Eraser", tool == "eraser", 0, "E: back to the skin as opened")) SetTool("eraser");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (Btn("Pick", tool == "pick", 0, "I: take a colour")) SetTool("pick");
            if (Btn("Fill", tool == "fill", 0, "F: connected similar pixels")) SetTool("fill");
            GUILayout.EndHorizontal();
            if (Btn("Recolour (whole outfit part)", tool == "recolour", 0, "R: every similar pixel on the whole skin, shading kept")) SetTool("recolour");
            // colour
            GUILayout.Space(4);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Colour", sLbl, GUILayout.Width(52));
            var sw = GUILayoutUtility.GetRect(36, 20, GUILayout.Width(36)); var oc = GUI.color; GUI.color = kit.color; GUI.DrawTexture(sw, Texture2D.whiteTexture); GUI.color = oc;
            string hx = "#" + ColorUtility.ToHtmlStringRGB(kit.color);
            if (GUIUtility.keyboardControl == 0 || hexBuf == "") hexBuf = hx;
            hexBuf = GUILayout.TextField(hexBuf, GUILayout.Width(80));
            if (hexBuf != hx && ColorUtility.TryParseHtmlString(hexBuf.StartsWith("#") ? hexBuf : "#" + hexBuf, out var pc) && hexBuf.TrimStart('#').Length == 6) kit.color = (Color32)pc;
            GUILayout.EndHorizontal();
            var c = kit.color;
            c.r = (byte)Slider("R", c.r, 0, 255); c.g = (byte)Slider("G", c.g, 0, 255); c.b = (byte)Slider("B", c.b, 0, 255); c.a = 255;
            kit.color = c;
            if (recent.Count > 0)
            {
                GUILayout.BeginHorizontal();
                foreach (var rc in recent.ToArray())
                {
                    var r = GUILayoutUtility.GetRect(22, 18, GUILayout.Width(22)); GUI.color = rc; GUI.DrawTexture(r, Texture2D.whiteTexture); GUI.color = Color.white;
                    if (Event.current.type == EventType.MouseDown && r.Contains(Event.current.mousePosition)) { kit.color = rc; Event.current.Use(); }
                }
                GUILayout.EndHorizontal();
            }
            if (tool == "brush" || tool == "eraser") bs.brush = Mathf.RoundToInt(Slider("Size (px)", bs.brush, 1, 3));
            if (tool == "fill" || tool == "recolour") bs.tolerance = Slider("Tolerance", bs.tolerance, 0, 80);
            // the flat skin (64 x 64 layout): click / drag paints here too, also on see-through outer-layer pixels
            GUILayout.Space(4);
            GUILayout.Label("Skin (click or drag to paint)", sLbl);
            float cs = 3.75f; var cr = GUILayoutUtility.GetRect(64 * cs, 64 * cs, GUILayout.Width(64 * cs), GUILayout.Height(64 * cs));
            if (Event.current.type == EventType.Repaint)
            {
                for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++) Fill(new Rect(cr.x + x * 8 * cs, cr.y + y * 8 * cs, 8 * cs, 8 * cs), (x + y) % 2 == 0 ? new Color(0.2f, 0.2f, 0.24f) : new Color(0.26f, 0.26f, 0.3f));
                GUI.DrawTexture(cr, bs.T.gpu, ScaleMode.StretchToFill, true);
                if (cr.Contains(Event.current.mousePosition))
                {
                    wantCursor = tool == "pick" ? "pick" : "paint";
                    int hx2 = Mathf.FloorToInt((Event.current.mousePosition.x - cr.x) / cs), hy2 = Mathf.FloorToInt((Event.current.mousePosition.y - cr.y) / cs);
                    var hr = new Rect(cr.x + hx2 * cs - 1, cr.y + hy2 * cs - 1, cs * bs.brush + 2, cs * bs.brush + 2);   // the pixel(s) the click will change
                    Fill(new Rect(hr.x, hr.y, hr.width, 1), Color.white); Fill(new Rect(hr.x, hr.yMax - 1, hr.width, 1), Color.white); Fill(new Rect(hr.x, hr.y, 1, hr.height), Color.white); Fill(new Rect(hr.xMax - 1, hr.y, 1, hr.height), Color.white);
                }
            }
            var ev = Event.current;
            if ((ev.type == EventType.MouseDown || (ev.type == EventType.MouseDrag && canvasStroke)) && ev.button == 0 && cr.Contains(ev.mousePosition))
            {
                var s = new Vector2Int(Mathf.Clamp(Mathf.FloorToInt((ev.mousePosition.x - cr.x) / cs), 0, 63), Mathf.Clamp(Mathf.FloorToInt((ev.mousePosition.y - cr.y) / cs), 0, 63));
                if (ev.type == EventType.MouseDown) canvasStroke = tool == "brush" || tool == "eraser";
                BlockAction(s, ev.type == EventType.MouseDown, true);
                ev.Use();
            }
            if (ev.type == EventType.MouseUp && canvasStroke) { canvasStroke = false; if (tool == "brush") RememberColor(); }
            // edit + save
            GUILayout.Space(6);
            GUILayout.BeginHorizontal();
            GUI.enabled = bs.CanUndo; if (Btn("↶ Undo", false, 0, "Ctrl+Z")) bs.Undo();
            GUI.enabled = bs.CanRedo; if (Btn("↷ Redo", false, 0, "Ctrl+Y")) bs.Redo();
            GUI.enabled = true;
            if (Btn(confirmReset ? "Sure? reset" : "Reset all", confirmReset, 0, "Back to the skin as opened (can be undone)")) { if (confirmReset) { bs.ResetAll(); confirmReset = false; msg = "Back to the skin as opened."; } else confirmReset = true; }
            GUILayout.EndHorizontal();
            GUILayout.Space(4);
            if (BigBtn("💾 Save into character", "Writes " + key + "/skin.png (old one in backup/); the character uses it right away")) Save();
            GUILayout.BeginHorizontal();
            if (Btn("Close")) Close(false);
            GUILayout.EndHorizontal();
            GUILayout.Label("Eye colours and expressions: the Skin Studio page's eye editor.", sSmall);
            // view
            GUILayout.Space(6);
            GUILayout.Label("View", sLbl);
            GUILayout.BeginHorizontal();
            if (Btn("Front")) SetView(0, 0.08f); if (Btn("Back")) SetView(180, 0.08f); if (Btn("Left")) SetView(-90, 0.08f); if (Btn("Right")) SetView(90, 0.08f); if (Btn("Top")) SetView(yaw * Mathf.Rad2Deg, 1.45f);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (Btn("Fit")) FrameAll(yaw * Mathf.Rad2Deg);
            if (Btn("Turntable", turntable)) turntable = !turntable;
            if (Btn("Flat", !lit, 0, "Exact skin colours")) { lit = false; kit.SetLit(false); }
            if (Btn("Lit", lit, 0, "With light and shade")) { lit = true; kit.SetLit(true); }
            GUILayout.EndHorizontal();
            GUILayout.Label("Right-drag = turn · middle-drag / Ctrl+drag = move · wheel = zoom", sSmall);
        }
        bool canvasStroke;

        // ---------------------------------------------------------------- [block eyes] eye-pack editor
        void EyePanelGUI()
        {
            var face = EyePack.ReadFace(bs.SkinAt);
            // frame
            ExpressionPicker();
            // zoomable grid with guide lines: face colours behind, hatched = under the bangs (hidden in game),
            // thin line = half pixel, strong line = one skin pixel, green dashed line = the face's middle (mirror axis)
            eyeZoom = Slider("Zoom", eyeZoom, 8, 48);
            float z = eyeZoom, side = 16 * z;
            eyeScroll = GUILayout.BeginScrollView(eyeScroll, GUILayout.Height(Mathf.Min(side + 18, 360)));
            var gr = GUILayoutUtility.GetRect(side, side, GUILayout.Width(side), GUILayout.Height(side));
            var ev = Event.current; var g = ep.states[epFrame];
            if (ev.type == EventType.ScrollWheel && gr.Contains(ev.mousePosition) && (ev.control || ev.command || ev.alt)) { eyeZoom = Mathf.Clamp(eyeZoom * (ev.delta.y > 0 ? 0.9f : 1.1f), 8, 48); ev.Use(); }
            if (ev.type == EventType.Repaint)
            {
                for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++)
                    {
                        var cell = new Rect(gr.x + x * z, gr.y + y * z, z, z); int fp = (y >> 1) * 8 + (x >> 1);
                        Fill(cell, face.comp[fp]);
                        char ch = g[y, x];
                        if (ch != '.' && ch != ' ' && ep.palette.TryGetValue(ch, out var pc)) Fill(cell, pc);
                        if (face.bangs[fp]) { var hc = new Color(1, 1, 1, 0.22f); DrawLine(new Vector2(cell.x, cell.yMax), new Vector2(cell.xMax, cell.y), hc); DrawLine(new Vector2(cell.x, cell.center.y), new Vector2(cell.center.x, cell.y), hc); DrawLine(new Vector2(cell.center.x, cell.yMax), new Vector2(cell.xMax, cell.center.y), hc); }
                        if (ch != '.' && ch != ' ') Fill(new Rect(cell.x + 1, cell.y + 1, Mathf.Max(2, z * 0.12f), Mathf.Max(2, z * 0.12f)), new Color(0.4f, 1f, 0.45f, 0.9f));   // drawn by this frame
                    }
                for (int i = 0; i <= 16; i++)
                {
                    var lc = i % 2 == 0 ? new Color(1, 1, 1, 0.33f) : new Color(1, 1, 1, 0.12f);
                    Fill(new Rect(gr.x + i * z - 0.5f, gr.y, 1, side), lc); Fill(new Rect(gr.x, gr.y + i * z - 0.5f, side, 1), lc);
                }
                for (float y = 0; y < side; y += 8) Fill(new Rect(gr.x + 8 * z - 1, gr.y + y, 2, 4), new Color(0.4f, 1f, 0.45f, 0.75f));
                if (gr.Contains(ev.mousePosition))
                {
                    // the cell(s) the click will change (+ the mirrored one)
                    wantCursor = eyeTool == "pick" ? "pick" : "paint";
                    int hx = Mathf.FloorToInt((ev.mousePosition.x - gr.x) / z), hy = Mathf.FloorToInt((ev.mousePosition.y - gr.y) / z);
                    void Box(int cx) { var b = new Rect(gr.x + cx * z, gr.y + hy * z, z, z); var col = new Color(1f, 0.85f, 0.3f, 1f); Fill(new Rect(b.x, b.y, b.width, 2), col); Fill(new Rect(b.x, b.yMax - 2, b.width, 2), col); Fill(new Rect(b.x, b.y, 2, b.height), col); Fill(new Rect(b.xMax - 2, b.y, 2, b.height), col); }
                    Box(hx); if (eyeMirror && eyeTool != "pick") Box(15 - hx);
                }
            }
            if ((ev.type == EventType.MouseDown || (ev.type == EventType.MouseDrag && epStroke)) && ev.button == 0 && gr.Contains(ev.mousePosition))
            {
                int x = Mathf.Clamp(Mathf.FloorToInt((ev.mousePosition.x - gr.x) / z), 0, 15), y = Mathf.Clamp(Mathf.FloorToInt((ev.mousePosition.y - gr.y) / z), 0, 15);
                if (eyeTool == "pick")
                {
                    // a drawn pixel = that palette colour; an empty cell = the face colour under it (added to the palette)
                    char ch = g[y, x];
                    if (ch != '.' && ch != ' ' && ep.palette.ContainsKey(ch)) epChar = ch;
                    else epChar = ep.AddColour(face.comp[(y >> 1) * 8 + (x >> 1)]);
                    var pc = ep.palette[epChar]; kit.color = pc;
                    eyeTool = "brush"; msg = "Picked #" + ColorUtility.ToHtmlStringRGB(pc) + " (colour '" + epChar + "') — Brush is on, click to draw with it.";
                }
                else
                {
                    if (ev.type == EventType.MouseDown) { ep.Begin(epFrame); epStroke = true; }
                    ep.Set(epFrame, x, y, eyeTool == "erase" ? '.' : epChar, eyeMirror); faceDirty = true;
                }
                ev.Use();
            }
            if (ev.rawType == EventType.MouseUp) { epStroke = false; palDrag = false; }
            GUILayout.EndScrollView();
            GUILayout.Label("Hatched = under the bangs (hidden in game) · Ctrl+wheel = zoom · green dots = drawn by this frame", sSmall);
            // tools
            GUILayout.BeginHorizontal();
            if (Btn("Brush", eyeTool == "brush")) eyeTool = "brush";
            if (Btn("Erase", eyeTool == "erase")) eyeTool = "erase";
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (Btn("Pick", eyeTool == "pick")) eyeTool = "pick";
            if (Btn("⇋ Mirror", eyeMirror, 0, "Draw both eyes at once")) eyeMirror = !eyeMirror;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUI.enabled = ep.CanUndo; if (Btn("↶ Undo")) { var f = ep.Undo(); if (f != null) epFrame = f; faceDirty = true; }
            GUI.enabled = ep.CanRedo; if (Btn("↷ Redo")) { var f = ep.Redo(); if (f != null) epFrame = f; faceDirty = true; }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            if (Btn("Reset frame", false, 0, "This frame back to how it was when opened")) { ep.ResetFrame(epFrame); faceDirty = true; }
            // palette: click = use; the sliders below recolour the chosen colour in EVERY frame
            GUILayout.Label("Palette (click = use)", sLbl);
            GUILayout.BeginHorizontal();
            int n = 0;
            foreach (var ch in ep.palOrder)
            {
                if (!ep.palette.TryGetValue(ch, out var pc)) continue;
                var r = GUILayoutUtility.GetRect(26, 26, GUILayout.Width(26));
                if (ev.type == EventType.Repaint) { if (ch == epChar) Fill(new Rect(r.x - 2, r.y - 2, r.width + 4, r.height + 4), new Color(1f, 0.85f, 0.35f)); Fill(r, pc); }
                if (ev.type == EventType.MouseDown && r.Contains(ev.mousePosition)) { epChar = ch; eyeTool = "brush"; ev.Use(); }
                if (++n % 6 == 0) { GUILayout.EndHorizontal(); GUILayout.BeginHorizontal(); }
            }
            if (Btn("+", false, 26, "Add the colour below as a new palette colour")) { epChar = ep.AddColour(kit.color); eyeTool = "brush"; }
            GUILayout.EndHorizontal();
            if (ep.palette.TryGetValue(epChar, out var cur))
            {
                GUILayout.Label("Colour '" + epChar + "' #" + ColorUtility.ToHtmlStringRGB(cur) + " — sliders recolour it in every frame", sSmall);
                byte r2 = (byte)Slider("R", cur.r, 0, 255), g2 = (byte)Slider("G", cur.g, 0, 255), b2 = (byte)Slider("B", cur.b, 0, 255);
                if (r2 != cur.r || g2 != cur.g || b2 != cur.b)
                {
                    if (!palDrag) { ep.Begin(epFrame); palDrag = true; }
                    ep.palette[epChar] = new Color32(r2, g2, b2, 255); faceDirty = true;
                }
            }
            GUILayout.BeginHorizontal();
            GUILayout.Label("New colour", sLbl, GUILayout.Width(74));
            var sw = GUILayoutUtility.GetRect(30, 18, GUILayout.Width(30)); if (ev.type == EventType.Repaint) Fill(sw, kit.color);
            GUILayout.Label("= the Skin tab's colour (pick one there), + adds it", sSmall);
            GUILayout.EndHorizontal();
            // save
            GUILayout.Space(6);
            if (BigBtn("💾 Save into character", "Writes the eye pack + faceframes.json (old ones in backup/) and the skin")) Save();
            if (Btn("Close")) Close(false);
            GUILayout.Label("The frame you edit shows on her face in the view. Moods use these frames in your scripts after Save.", sSmall);
        }

        // ---------------------------------------------------------------- [tidy] expression picker: family -> version -> pupils
        static readonly Dictionary<string, string> VerLabel = new Dictionary<string, string> { { "front", "● Front" }, { "left", "◀ Left" }, { "right", "Right ▶" }, { "up", "▲ Up" }, { "down", "▼ Down" }, { "blink", "– Blink" } };
        static string Nice(string fam) => fam.Length == 0 ? fam : char.ToUpperInvariant(fam[0]) + fam.Substring(1).Replace('_', ' ');
        void ExpressionPicker()
        {
            EyePack.Split(epFrame, out var fam, out var ver, out bool blank);
            var fams = ep.Families();
            GUILayout.Label("Expression", sLbl);
            int perRow = 3;
            for (int i = 0; i < fams.Count; i += perRow)
            {
                GUILayout.BeginHorizontal();
                for (int j = i; j < Mathf.Min(fams.Count, i + perRow); j++)
                {
                    var f = fams[j];
                    if (Btn(Nice(f), f == fam))
                    {
                        var vs = ep.VersionsOf(f); string v = vs.Contains(ver) ? ver : vs.Contains("front") ? "front" : vs[0];
                        string n = EyePack.Join(f, v, blank); if (!ep.states.ContainsKey(n)) n = EyePack.Join(f, v, !blank);
                        epFrame = n; preview = null; faceDirty = true;
                    }
                }
                GUILayout.EndHorizontal();
            }
            // versions of this expression (🔒 = fixed by hand: auto-fix keeps it)
            var vers = ep.VersionsOf(fam);
            GUILayout.Label(Nice(fam) + " — look direction", sLbl);
            for (int i = 0; i < vers.Count; i += 3)
            {
                GUILayout.BeginHorizontal();
                for (int j = i; j < Mathf.Min(vers.Count, i + 3); j++)
                {
                    var v = vers[j]; string n = EyePack.Join(fam, v, blank); if (!ep.states.ContainsKey(n)) n = EyePack.Join(fam, v, !blank);
                    if (Btn((ep.locked.Contains(n) ? "🔒 " : "") + VerLabel[v], v == ver, 0, ep.locked.Contains(n) ? "Fixed by hand: auto-fix keeps it" : null)) { epFrame = n; faceDirty = true; }
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.BeginHorizontal();
            string other = EyePack.Join(fam, ver, !blank);
            GUI.enabled = ep.states.ContainsKey(other);
            if (Btn("👁 Pupils", !blank, 0, "Normal eyes")) { if (blank) { epFrame = other; faceDirty = true; } }
            if (Btn("○ No pupils", blank, 0, "The blank-eyes version (moods without pupils)")) { if (!blank) { epFrame = other; faceDirty = true; } }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (Btn(ep.locked.Contains(epFrame) ? "🔒 Locked (click to unlock)" : "🔓 Unlocked", ep.locked.Contains(epFrame), 0, "Locked frames are never changed by auto-fix"))
            { if (!ep.locked.Remove(epFrame)) ep.locked.Add(epFrame); }
            GUILayout.EndHorizontal();
            AutoFixGUI();   // quick auto fix buttons right under the directions
            GUILayout.Label("Editing: " + epFrame.Replace('_', ' '), sSmall);
        }

        // ---------------------------------------------------------------- [auto-fix] rebuild the other versions from this frame
        Dictionary<string, char[,]> preview; readonly List<string> previewNotes = new List<string>(); string previewFrom;
        void AutoFixGUI()
        {
            GUILayout.Space(6);
            GUILayout.Label("Auto fix", sHead);
            EyePack.Split(epFrame, out var fam, out var ver, out _);
            // QUICK: correct the Front, then one button per direction. Applies + saves at once (Undo still works).
            if (ver != "front") { GUILayout.Label("Go to ● Front of " + Nice(fam) + " to auto fix its directions.", sSmall); return; }
            var dirs = new List<string>(); foreach (var v in ep.VersionsOf(fam)) if (v != "front" && v != "blink") dirs.Add(v);
            if (dirs.Count == 0) { GUILayout.Label(Nice(fam) + " has no left / right versions.", sSmall); return; }
            if (ep.pupil.Count == 0)
            {
                GUILayout.Label("Click the PUPIL colour in the palette, then:", sSmall);
                if (Btn("This is the pupil colour")) ep.SetPupilColours(new[] { epChar }, ep.white);
                return;
            }
            GUILayout.Label("Your Front is the model: lashes + colours are copied, only the pupils move.", sSmall);
            GUILayout.BeginHorizontal();
            foreach (var v in dirs)
            {
                string lab = v == "left" ? "◀ Auto fix Left" : v == "right" ? "Auto fix Right ▶" : v == "up" ? "▲ Auto fix Up" : "▼ Auto fix Down";
                if (BigBtn(lab, "Rebuilds " + Nice(fam) + " " + v + " from this Front and saves"))
                {
                    var g = ep.FixOne(fam, v, out var note);
                    if (g == null) msg = "Could not auto fix: " + note;
                    else { ep.ApplyQuick(epFrame, g); faceDirty = true; Save(); eyesTab = true; if (ep != null && ep.states.ContainsKey(EyePack.Join(fam, v, false))) epFrame = EyePack.Join(fam, v, false); faceDirty = true; msg = "✔ " + Nice(fam) + " " + v + " fixed and saved (showing it now)."; }
                }
            }
            GUILayout.EndHorizontal();
            if (true) return;   // the old preview tools below are kept but hidden (too confusing)
            // pupil colours (learned from the pack; click a palette colour then a button to change)
            var pl = new System.Text.StringBuilder(); foreach (var c in ep.pupil) pl.Append(c).Append(' ');
            GUILayout.Label("Pupil colours: " + (pl.Length > 0 ? pl.ToString() : "?") + "· eye white: " + ep.white, sSmall);
            GUILayout.BeginHorizontal();
            if (Btn("Selected = pupil ±", false, 0, "Add / remove the selected palette colour as a pupil colour"))
            { var p = new List<char>(ep.pupil); if (!p.Remove(epChar)) p.Add(epChar); ep.SetPupilColours(p, ep.white); preview = null; }
            if (Btn("Selected = eye white", false, 0, "The selected palette colour is the eye white")) { ep.SetPupilColours(new List<char>(ep.pupil), epChar); preview = null; }
            GUILayout.EndHorizontal();
            if (preview == null || previewFrom != epFrame)
            {
                if (BigBtn("⟳ Update " + Nice(fam) + "'s other directions from this frame", "Shows a preview first"))
                {
                    previewNotes.Clear(); preview = ep.Siblings(epFrame, previewNotes); previewFrom = epFrame;
                    msg = preview.Count == 0 ? "Nothing to change." + (previewNotes.Count > 0 ? " " + previewNotes[0] : "") : "Preview: " + preview.Count + " frame(s) would change. Apply or Cancel.";
                }
                return;
            }
            // preview: the frames that would change
            var face = EyePack.ReadFace(bs.SkinAt);
            GUILayout.Label("Preview (" + preview.Count + " frame" + (preview.Count == 1 ? "" : "s") + " change):", sLbl);
            int k = 0; float cz = 4f;
            GUILayout.BeginHorizontal();
            foreach (var kv in preview)
            {
                GUILayout.BeginVertical(GUILayout.Width(16 * cz + 6));
                var r = GUILayoutUtility.GetRect(16 * cz, 16 * cz, GUILayout.Width(16 * cz), GUILayout.Height(16 * cz));
                if (Event.current.type == EventType.Repaint)
                    for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++)
                        {
                            char ch = kv.Value[y, x]; var cell = new Rect(r.x + x * cz, r.y + y * cz, cz, cz);
                            Fill(cell, ch != '.' && ch != ' ' && ep.palette.TryGetValue(ch, out var pc) ? (Color)pc : (Color)face.comp[(y >> 1) * 8 + (x >> 1)]);
                        }
                GUILayout.Label(kv.Key.Replace('_', ' '), sSmall, GUILayout.Width(16 * cz + 6));
                GUILayout.EndVertical();
                if (++k % 4 == 0) { GUILayout.EndHorizontal(); GUILayout.BeginHorizontal(); }
            }
            GUILayout.EndHorizontal();
            foreach (var n in previewNotes) GUILayout.Label(n, sSmall);
            GUILayout.BeginHorizontal();
            if (Btn("✔ Apply", true)) { ep.Apply(epFrame, preview); msg = "Updated " + preview.Count + " frame(s) from " + epFrame.Replace('_', ' ') + " (Undo reverts all of them)."; preview = null; faceDirty = true; }
            if (Btn("✖ Cancel")) { preview = null; msg = "Auto-fix cancelled."; }
            GUILayout.EndHorizontal();
        }

        /// <summary>[block eyes] the frame being edited on the 3D face planes (512 x 512 atlas, top half = the strip).</summary>
        void UpdateFaceTex()
        {
            if (!faceDirty) return; faceDirty = false;
            if (faceTex == null) faceTex = new Texture2D(512, 512, TextureFormat.RGBA32, false, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "BlockEyesEdit" };
            var all = new Color32[512 * 512];
            var strip = ep.Strip(eyesTab ? epFrame : (ep.states.ContainsKey("normal") ? "normal" : epFrame), EyePack.ReadFace(bs.SkinAt));
            Array.Copy(strip, 0, all, 256 * 512, strip.Length);
            faceTex.SetPixels32(all); faceTex.Apply(false);
            foreach (var p in faceParts) { if (p.flat) p.flat.SetTexture("_BaseMap", faceTex); if (p.lit) p.lit.SetTexture("_BaseMap", faceTex); }
        }

        /// <summary>[block skin] one tool action at a skin pixel (begin = mouse down; canvas = on the flat skin).</summary>
        void BlockAction(Vector2Int s, bool begin, bool canvas)
        {
            faceDirty = true;
            switch (tool)
            {
                case "pick":
                    {
                        var p = bs.Pick(s);
                        if (p.a < 128) { msg = "That pixel is see-through (nothing to pick). Click a coloured pixel."; break; }
                        kit.color = new Color32(p.r, p.g, p.b, 255); hexBuf = ""; RememberColor(); tool = "brush";
                        msg = "Picked #" + ColorUtility.ToHtmlStringRGB(kit.color) + " — Brush is on, click to paint with it.";
                        break;
                    }
                case "fill": if (begin) { int n = bs.Fill(s, kit.color); RememberColor(); msg = "Filled " + n + " pixel(s)."; } break;
                case "recolour": if (begin) { int n = bs.Recolour(s, kit.color); RememberColor(); msg = "Recoloured " + n + " pixel(s)."; } break;
                default:
                    if (begin) bs.Begin();
                    if (canvas && tool == "brush") bs.PaintSolid(s, kit.color); else bs.Paint(s, kit.color, tool == "eraser");
                    break;
            }
        }

        void Save()
        {
            if (bs != null)   // [block skin]
            {
                try
                {
                    string note;
                    if (ep != null)
                    {
                        // face recolours on the skin also recolour the eye pack's matching colours (lid skin keeps matching)
                        int sw = 0;
                        foreach (var kv in bs.FaceColourMap())
                            foreach (var ch in new List<char>(ep.palette.Keys)) { var pc = ep.palette[ch]; if ((pc.r << 16 | pc.g << 8 | pc.b) == kv.Key) { ep.palette[ch] = kv.Value; sw++; } }
                        bs.SaveSkinOnly();
                        ep.Save(EyePack.ReadFace(bs.SkinAt));
                        note = "skin.png + eye pack + faceframes.json saved" + (sw > 0 ? " (" + sw + " eye colour(s) follow the face)" : "");
                    }
                    else note = bs.Save();
                    RememberColor();
                    host?.ReloadCharacters?.Invoke();
                    string k = key; Open(k);
                    msg = "Saved into " + k + ": " + note + ". The characters in your script use it now.";
                    host?.Status?.Invoke("Skin saved: " + k);
                }
                catch (Exception ex) { msg = "Could not save: " + ex.Message; Debug.LogError("[Paint] block save: " + ex); }
                return;
            }
            try
            {
                string p = kit.SaveOverride();
                RememberColor();
                host?.ReloadCharacters?.Invoke();
                string k = key; Open(k); // reload the saved file (now the "painted version")
                msg = "Saved into " + k + " (" + p + "). The characters in your script use it now.";
                host?.Status?.Invoke("Paint saved: " + k);
            }
            catch (Exception ex) { msg = "Could not save: " + ex.Message; Debug.LogError("[Paint] save: " + ex); }
        }

        void RememberColor()
        {
            if (kit == null) return; var c = kit.color;
            recent.RemoveAll(x => x.r == c.r && x.g == c.g && x.b == c.b); recent.Insert(0, c); if (recent.Count > 10) recent.RemoveAt(recent.Count - 1);
        }

        // ---------------------------------------------------------------- view input
        Ray RayAt(Vector2 gui) => cam.ScreenPointToRay(GuiToCam(gui));
        Vector3 GuiToCam(Vector2 gui) => new Vector3((gui.x - view.x) / view.width * rt.width, (view.yMax - gui.y) / view.height * rt.height, 0);

        float WorldRadius(PaintKit.Hit h)
        {
            float d = Vector3.Distance(cam.transform.position, h.pos);
            return (kit.size / 2f) * 2f * d * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(1f, view.height);
        }

        void ViewInput(Event e)
        {
            if (kit == null || rt == null || cam == null) return;
            if (e.type == EventType.KeyDown && GUIUtility.keyboardControl == 0) Keys(e);
            if (!e.isMouse && e.type != EventType.ScrollWheel) return;
            mouse = e.mousePosition;
            bool inView = view.Contains(e.mousePosition);
            if (e.type == EventType.ScrollWheel && inView)
            {
                float f = Mathf.Pow(1.12f, e.delta.y > 0 ? 1 : -1);
                // zoom toward the point under the cursor
                var ray = RayAt(e.mousePosition); Vector3 focus = kit.Pick(ray, out var zh) ? zh.pos : target;
                target = Vector3.Lerp(focus, target, f); dist = Mathf.Clamp(dist * f, 0.15f, 20f);
                e.Use(); return;
            }
            if (e.type == EventType.MouseDown && inView)
            {
                last = e.mousePosition;
                if (e.button == 1 || (e.button == 0 && e.alt) || (e.button == 0 && tool == "orbit")) { drag = Drag.Orbit; turntable = false; e.Use(); return; }
                if (e.button == 2 || (e.button == 0 && (e.control || e.command))) { drag = Drag.Pan; e.Use(); return; }
                if (e.button != 0) return;
                if (RbxOn && rxTab != 3) { RbxMouseDown(e); e.Use(); return; }   // [rbx shape] Fit brush, else left-drag turns the view
                if (bs != null)   // [block skin] one click = one skin pixel
                {
                    if (kit.Pick(RayAt(e.mousePosition), out var bh0) && bh0.p.T == bs.T)
                    {
                        BlockAction(bs.SkinPx(bh0.tx, bh0.ty), true, false);
                        if (tool == "brush" || tool == "eraser") { strokeOn = true; drag = Drag.Paint; }
                    }
                    e.Use(); return;
                }
                switch (tool)
                {
                    case "pick": if (kit.Pick(RayAt(e.mousePosition), out var ph)) { var c = kit.PickColor(ph); if (c != null) { kit.color = new Color32(c.Value.r, c.Value.g, c.Value.b, 255); msg = "Picked #" + ColorUtility.ToHtmlStringRGB(kit.color); } } break;
                    case "fill": if (kit.Pick(RayAt(e.mousePosition), out var fh)) { int n = kit.Fill(fh); RememberColor(); msg = "Filled " + n + " triangle(s)."; } break;
                    case "lasso": LassoClick(e.mousePosition, e.clickCount >= 2); break;
                    default: // brush / eraser
                        if (kit.Pick(RayAt(e.mousePosition), out var bh)) { kit.BeginStroke(bh); strokeOn = true; drag = Drag.Paint; kit.Stamp(bh, WorldRadius(bh), tool == "eraser"); }
                        break;
                }
                e.Use(); return;
            }
            if (e.type == EventType.MouseDrag && drag != Drag.None)
            {
                var d = e.mousePosition - last;
                if (drag == Drag.Orbit) { yaw -= d.x * 0.008f; pitch = Mathf.Clamp(pitch + d.y * 0.008f, -1.45f, 1.45f); last = e.mousePosition; }
                else if (drag == Drag.Pan)
                {
                    float k = 2f * dist * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(1f, view.height);
                    target += (-cam.transform.right * d.x + cam.transform.up * d.y) * k; last = e.mousePosition;
                }
                else if (drag == Drag.Paint && rxStroke) { RbxMouseDrag(e); last = e.mousePosition; }   // [rbx shape]
                else if (drag == Drag.Paint && strokeOn && bs != null)   // [block skin]
                {
                    int n = Mathf.Max(1, Mathf.CeilToInt(d.magnitude / 3f));
                    for (int i = 1; i <= n; i++) { var p = last + d * (i / (float)n); if (kit.Pick(RayAt(p), out var h) && h.p.T == bs.T) bs.Paint(bs.SkinPx(h.tx, h.ty), kit.color, tool == "eraser"); }
                    last = e.mousePosition;
                }
                else if (drag == Drag.Paint && strokeOn)
                {
                    float len = d.magnitude, step = Mathf.Max(2f, kit.size * 0.25f); int n = Mathf.Max(1, Mathf.CeilToInt(len / step));
                    for (int i = 1; i <= n; i++) { var p = last + d * (i / (float)n); if (kit.Pick(RayAt(p), out var h)) kit.Stamp(h, WorldRadius(h), tool == "eraser"); }
                    last = e.mousePosition;
                }
                e.Use(); return;
            }
            if (e.type == EventType.MouseUp && drag != Drag.None)
            {
                if (rxStroke) RbxMouseUp();   // [rbx shape]
                if (drag == Drag.Paint && strokeOn) { if (bs == null) kit.EndStroke(); strokeOn = false; if (tool == "brush") RememberColor(); }
                drag = Drag.None; e.Use();
            }
        }

        void Keys(Event e)
        {
            if (e.control || e.command) return; // Ctrl+Z / Y: PolyAppMain.UndoApp / RedoApp route here (one undo per frame)
            if (tool == "lasso")
            {
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) { CloseLasso(); e.Use(); return; }
                if (e.keyCode == KeyCode.Backspace) { if (lasso.Count > 0) lasso.RemoveAt(lasso.Count - 1); e.Use(); return; }
                if (e.keyCode == KeyCode.Escape) { lasso.Clear(); e.Use(); return; }
            }
            switch (e.keyCode)
            {
                case KeyCode.B: SetTool("brush"); e.Use(); break;
                case KeyCode.E: SetTool("eraser"); e.Use(); break;
                case KeyCode.I: SetTool("pick"); e.Use(); break;
                case KeyCode.F: SetTool("fill"); e.Use(); break;
                case KeyCode.L: SetTool("lasso"); e.Use(); break;
                case KeyCode.O: SetTool("orbit"); e.Use(); break;
                case KeyCode.R: if (bs != null) { SetTool("recolour"); e.Use(); } break;
                case KeyCode.LeftBracket: kit.size = Mathf.Max(2, kit.size / 1.2f); e.Use(); break;
                case KeyCode.RightBracket: kit.size = Mathf.Min(200, kit.size * 1.2f); e.Use(); break;
                case KeyCode.Escape: if (!Edited()) { Close(true); e.Use(); } break;
            }
        }

        void LassoClick(Vector2 p, bool dbl)
        {
            if (lasso.Count >= 3 && ((p - lasso[0]).magnitude < 10f || dbl)) { CloseLasso(); return; }
            lasso.Add(p);
        }

        void CloseLasso()
        {
            if (lasso.Count < 3) { lasso.Clear(); return; }
            var poly = new List<Vector2>(); foreach (var g in lasso) { var c = GuiToCam(g); poly.Add(new Vector2(c.x, c.y)); }
            Color32? seed = null;
            if (kit.lassoSeed && kit.Pick(RayAt(lasso[0]), out var sh)) seed = kit.PickColor(sh);
            int n = kit.Lasso(cam, poly, seed);
            if (kit.lassoAction == "paint") RememberColor();
            msg = "Lasso " + kit.lassoAction + ": " + n + " texel(s).";
            lasso.Clear();
        }

        // brush ring + lasso lines
        void DrawOverlay()
        {
            if (Event.current.type != EventType.Repaint) return;
            if (RbxOn && rxTab != 3) { RbxOverlay(); return; }   // [rbx shape]
            if (bs == null && (tool == "brush" || tool == "eraser") && view.Contains(mouse) && kit != null) DrawCircle(mouse, kit.size / 2f, tool == "eraser" ? new Color(1f, 0.5f, 0.5f, 0.9f) : new Color(1f, 1f, 1f, 0.9f));
            if (tool == "lasso" && lasso.Count > 0)
            {
                for (int i = 1; i < lasso.Count; i++) DrawLine(lasso[i - 1], lasso[i], new Color(1f, 0.85f, 0.3f, 1f));
                if (view.Contains(mouse)) DrawLine(lasso[lasso.Count - 1], mouse, new Color(1f, 0.85f, 0.3f, 0.5f));
                foreach (var p in lasso) Fill(new Rect(p.x - 3, p.y - 3, 6, 6), new Color(1f, 0.85f, 0.3f, 1f));
                Fill(new Rect(lasso[0].x - 5, lasso[0].y - 5, 10, 10), new Color(0.3f, 1f, 0.5f, 0.9f));
            }
        }
        static void Fill(Rect r, Color c) { var o = GUI.color; GUI.color = c; GUI.DrawTexture(r, Texture2D.whiteTexture); GUI.color = o; }
        static void DrawLine(Vector2 a, Vector2 b, Color c)
        {
            float len = (b - a).magnitude; if (len < 0.5f) return;
            var m = GUI.matrix; float ang = Mathf.Atan2(b.y - a.y, b.x - a.x) * Mathf.Rad2Deg;
            GUIUtility.RotateAroundPivot(ang, a); Fill(new Rect(a.x, a.y - 1, len, 2), c); GUI.matrix = m;
        }
        static void DrawCircle(Vector2 c, float r, Color col)
        {
            int n = Mathf.Clamp(Mathf.RoundToInt(r * 0.8f), 16, 64); Vector2 prev = c + new Vector2(r, 0);
            for (int i = 1; i <= n; i++) { float a = i / (float)n * Mathf.PI * 2; var p = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r; DrawLine(prev, p, col); prev = p; }
        }

        // ---------------------------------------------------------------- MCP: GET /paint
        // open=<key> | close=1 | ui=<path> (PNG of the whole app window) | view=front|back|left|right|top | shot=<path> (PNG of the paint view) | test=1 (self-test:
        // brush + undo + lasso hide/unhide + fill + GLB export round-trip, nothing saved) ; always returns the state.
        public object Link(Dictionary<string, string> q)
        {
            var r = new Dictionary<string, object>();
            try
            {
                if (q.TryGetValue("open", out var ok)) Open(ok);
                if (q.ContainsKey("close")) Close(true);
                if (q.TryGetValue("view", out var vw) && kit != null)
                    switch (vw) { case "back": SetView(180, 0.08f); break; case "left": SetView(-90, 0.08f); break; case "right": SetView(90, 0.08f); break; case "top": SetView(0, 1.45f); break; default: SetView(0, 0.08f); break; }
                if (q.TryGetValue("eyes", out var et) && bs != null) { eyesTab = et == "1"; faceDirty = true; }   // [block eyes]
                if (q.TryGetValue("frame", out var fr) && ep != null && ep.states.ContainsKey(fr)) { epFrame = fr; faceDirty = true; }
                if (q.TryGetValue("save", out var svq) && svq == "1" && bs != null && ep != null) { Save(); r["saved"] = msg; }
            if (q.TryGetValue("zoom", out var zm) && float.TryParse(zm, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var zf)) eyeZoom = Mathf.Clamp(zf, 8, 48);
                if (q.TryGetValue("quickfix", out var qv) && ep != null)   // [auto-fix] quick: rebuild one direction from the Front (NO save)
                {
                    EyePack.Split(epFrame, out var qf, out _, out _);
                    var g = ep.FixOne(qf, qv, out var qn);
                    if (g == null) r["quickfix"] = "failed: " + qn;
                    else
                    {
                        var rows = new Dictionary<string, object>();
                        foreach (var kv in g) { var l = new List<object>(); for (int y = 4; y < 14; y++) { var cs = new char[16]; for (int x = 0; x < 16; x++) cs[x] = kv.Value[y, x]; l.Add(new string(cs)); } rows[kv.Key] = l; }
                        r["quickfix"] = rows;
                    }
                }
                if (q.ContainsKey("autofix") && ep != null)   // [auto-fix] dry run from the current frame (nothing applied)
                {
                    var notes = new List<string>(); var res = ep.Siblings(epFrame, notes);
                    var fams = new List<object>(); foreach (var f in ep.Families()) fams.Add(f + ": " + string.Join(",", ep.VersionsOf(f)));
                    var ch = new Dictionary<string, object>();
                    foreach (var kv in res) { var rows = new List<object>(); for (int y = 4; y < 14; y++) { var cs = new char[16]; for (int x = 0; x < 16; x++) cs[x] = kv.Value[y, x]; rows.Add(new string(cs)); } ch[kv.Key] = rows; }
                    r["autofix"] = new Dictionary<string, object> { { "from", epFrame }, { "pupil", new string(new List<char>(ep.pupil).ToArray()) }, { "white", ep.white.ToString() }, { "would_change", ch }, { "notes", new List<object>(notes) }, { "families", fams } };
                }
                if (q.ContainsKey("eyetest") && ep != null)
                {
                    var g = ep.states[epFrame]; char was = g[10, 4]; ep.Begin(epFrame); ep.Set(epFrame, 4, 10, epChar, true);
                    bool both = ep.states[epFrame][10, 4] == epChar && ep.states[epFrame][10, 11] == epChar;
                    ep.Undo(); r["eyetest"] = new Dictionary<string, object> { { "mirror_set_both", both }, { "undo_restored", ep.states[epFrame][10, 4] == was }, { "frames", ep.names.Count }, { "palette", ep.palOrder.Count } };
                }
                RbxLink(q, r);   // [rbx shape] tab / body / piece / pset / fit / rbxundo / rbxredo / rbxreset / rbxsave
                if (q.ContainsKey("test")) r["test"] = bs != null ? BlockTest() : SelfTest();
                if (q.TryGetValue("shot", out var sp) && On && kit != null) r["shot"] = Shot(sp);
                if (q.TryGetValue("ui", out var up)) { StartCoroutine(GrabWindow(up)); r["ui"] = up + " (written at the end of this frame)"; }
            }
            catch (Exception e) { r["error"] = e.Message; }
            r["open"] = On; r["key"] = key; r["msg"] = msg;
            if (kit != null)
            {
                r["source"] = kit.sourcePath; r["painted_override"] = kit.fromOverride; r["edited"] = kit.IsEdited();
                var tl = new List<object>(); foreach (var t in kit.texByImage.Values) tl.Add(t.name + " " + t.w + "x" + t.h);
                r["textures"] = tl; r["parts"] = kit.parts.Count;
            }
            return r;
        }

        System.Collections.IEnumerator GrabWindow(string path)
        {
            yield return new WaitForEndOfFrame();
            var tex = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0); tex.Apply();
            Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllBytes(path, tex.EncodeToPNG()); Destroy(tex);
        }

        string Shot(string path)
        {
            int w = 900, h = Mathf.RoundToInt(900 * Mathf.Max(0.4f, view.height / Mathf.Max(1f, view.width)));
            var t = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32);
            PlaceCamera(); kit.Upload(); cam.targetTexture = t; cam.aspect = w / (float)h; RenderClean();
            var prev = RenderTexture.active; RenderTexture.active = t;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
            RenderTexture.active = prev; RenderTexture.ReleaseTemporary(t); cam.targetTexture = rt;
            Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllBytes(path, tex.EncodeToPNG()); Destroy(tex);
            return path;
        }

        /// <summary>[block skin] self-test: 3D pick on the chest maps to a skin pixel, brush / recolour / fill change pixels, undo
        /// restores them (nothing saved).</summary>
        Dictionary<string, object> BlockTest()
        {
            var r = new Dictionary<string, object>();
            SetView(0, 0.08f); FrameAll(0); int W = 900, H = 1200; var t = RenderTexture.GetTemporary(W, H, 24); cam.targetTexture = t; cam.aspect = W / (float)H; PlaceCamera();
            try
            {
                bool hit = kit.Pick(cam.ScreenPointToRay(new Vector3(W * 0.5f, H * 0.6f, 0)), out var h); r["pick_chest"] = hit; r["on_skin"] = hit && h.p.T == bs.T;
                if (!hit || h.p.T != bs.T) return r;
                var s = bs.SkinPx(h.tx, h.ty); r["skin_px"] = s.x + "," + s.y;
                var before = bs.Pick(s); r["colour_before"] = "#" + ColorUtility.ToHtmlStringRGB(before);
                var keep = kit.color; kit.color = new Color32(255, 0, 255, 255);
                string keepTool = tool;
                tool = "brush"; BlockAction(s, true, false); r["brush_changed"] = !bs.Pick(s).Equals(before) && bs.Edited;
                bs.Undo(); r["undo_restored"] = bs.Pick(s).Equals(before) && !bs.Edited;
                tool = "recolour"; BlockAction(s, true, false); r["recolour_changed"] = bs.Edited; bs.Undo();
                tool = "fill"; BlockAction(s, true, false); r["fill_changed"] = bs.Edited; bs.Undo();
                r["clean_at_end"] = !bs.Edited; tool = keepTool; kit.color = keep;
            }
            finally { cam.targetTexture = rt; RenderTexture.ReleaseTemporary(t); }
            return r;
        }

        /// <summary>Automatic check of every tool on the open character (all edits undone at the end; nothing saved).</summary>
        Dictionary<string, object> SelfTest()
        {
            var r = new Dictionary<string, object>();
            if (kit == null) Open(PickDefaultKey());
            if (kit == null) { r["error"] = "no character"; return r; }
            SetView(0, 0.08f); FrameAll(0); PlaceCamera();
            int W = 900, H = 1200; var t = RenderTexture.GetTemporary(W, H, 24); cam.targetTexture = t; cam.aspect = W / (float)H; PlaceCamera();
            try
            {
                var center = cam.ScreenPointToRay(new Vector3(W * 0.5f, H * 0.62f, 0)); // chest
                bool hit = kit.Pick(center, out var h); r["pick_chest"] = hit;
                if (!hit) return r;
                var before = kit.PickColor(h).Value; r["chest_colour_before"] = "#" + ColorUtility.ToHtmlStringRGB(before);
                var save = kit.color; kit.color = new Color32(255, 0, 255, 255); bool sm = kit.smart; kit.smart = false;
                kit.BeginStroke(h); kit.Stamp(h, 0.03f, false); kit.EndStroke();
                var after = kit.PickColor(h).Value; r["brush_changed"] = after.r != before.r || after.g != before.g || after.b != before.b;
                r["edited_after_brush"] = kit.IsEdited();
                kit.Undo(); var und = kit.PickColor(h).Value; r["undo_restored"] = und.r == before.r && und.g == before.g && und.b == before.b && !kit.IsEdited();
                kit.Redo(); r["redo_reapplied"] = kit.IsEdited(); kit.Undo();
                // lasso hide a box around the chest, then the ray must pass through; unhide restores
                var box = new List<Vector2> { new Vector2(W * 0.45f, H * 0.58f), new Vector2(W * 0.55f, H * 0.58f), new Vector2(W * 0.55f, H * 0.66f), new Vector2(W * 0.45f, H * 0.66f) };
                kit.lassoAction = "hide"; int nh = kit.Lasso(cam, box, null); r["lasso_hide_texels"] = nh;
                bool through = !kit.Pick(center, out var h2) || h2.pos != h.pos; r["hidden_area_is_see_through"] = through;
                kit.lassoAction = "unhide"; int nu = kit.Lasso(cam, box, null); r["lasso_unhide_texels"] = nu;
                kit.Undo(); kit.Undo(); r["clean_after_lasso_undo"] = !kit.IsEdited();
                kit.lassoAction = "paint";
                // fill
                int nf = kit.Fill(h); r["fill_triangles"] = nf; r["fill_changed"] = kit.IsEdited();
                // export round-trip (in memory, nothing written)
                var glb = kit.ExportGlb(); PaintKit.ParseGlb(glb, out var js, out var bin);
                var go = new GameObject("rt"); var m = GlbLoader.Load(glb, "", go.transform, "Model");
                r["export_bytes"] = glb.Length; r["export_reloads"] = m != null && m.renderers.Count > 0; m?.DestroyAssets(); Destroy(go);
                kit.Undo(); r["clean_at_end"] = !kit.IsEdited();
                kit.color = save; kit.smart = sm;
            }
            finally { cam.targetTexture = rt; RenderTexture.ReleaseTemporary(t); }
            return r;
        }
    }
}
