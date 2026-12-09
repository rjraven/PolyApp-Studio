// "Animations" tab of the PolyApp panel (IMGUI, drawn inside PolyAppMain's right-hand panel):
//   Clips        browse / search every clip of a character, preview it on the character, copy a "play" line
//   Mixamo       sign in with your mixamo.com token, search, download + auto-convert into the character's clips
//   MotionBricks generate a new move with NVIDIA MotionBricks between key poses of existing clips
//   Import       any FBX animation (Mixamo, Blender, Unreal, VRM... humanoid names) from a file or Documents/PolyApp/Animations
// PolyAppMain calls AnimationsPanel.Draw() for the tab. New clips are stored in Documents/PolyApp/Characters/<key>/motions-user.json.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace PolyApp
{
    public static class AnimationsPanel
    {
        static int sub;
        static string key = "noa";
        static string filter = "", group = "All";
        static Vector2 listScroll, mxScroll, logScroll;
        static string mxQuery = "";
        static bool mxInPlace = true, showTokenHelp;
        static string importMsg = "";
        static readonly MotionBricks.Request gen = new MotionBricks.Request
        {
            name = "mb_my_move",
            segments = new List<MotionBricks.Segment> { new MotionBricks.Segment { clip = "ual_idle", from = 0, to = 0.3f }, new MotionBricks.Segment { clip = "ual_punch_jab", forward = 0.3f } },
        };
        static int pickFor = -1;
        static bool checkedOnce, hooked;
        static Action appCallback;
        static GUIStyle small, bold, rowBtn;
        static readonly string[] Groups = { "All", "Mixamo", "UAL", "MotionBricks", "Mine", "Other" };
        static readonly List<MotionClip> rows = new List<MotionClip>();
        static string rowsKey; static int rowsFrame = -1;

        static void Styles()
        {
            if (small != null) return;
            small = new GUIStyle(GUI.skin.label) { fontSize = 11, wordWrap = true };
            bold = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold };
            rowBtn = new GUIStyle(GUI.skin.button) { fontSize = 11, padding = new RectOffset(4, 4, 2, 2) };
        }

        /// <summary>Draws the tab. onLibraryChanged (optional): called after clips were added so the app can rebuild the
        /// script (new clip names resolve). Safe to call every OnGUI.</summary>
        public static void Draw(Action onLibraryChanged = null)
        {
            Styles();
            if (Application.isPlaying) { var _ = MotionJobs.I; }
            if (onLibraryChanged != null) appCallback = onLibraryChanged;
            if (!hooked) { hooked = true; ClipStore.LibraryChanged += () => { rowsKey = null; appCallback?.Invoke(); }; }

            var keys = ClipStore.CharacterKeys();
            if (keys.Count > 1)
            {
                int ki = Mathf.Max(0, keys.IndexOf(key));
                // rows of 4: one long row of every character made the whole panel wider than the window (buttons cut off on the right)
                int nk = GUILayout.SelectionGrid(ki, keys.ToArray(), 4);
                if (nk != ki) key = keys[nk];
            }
            else key = keys[0];

            sub = GUILayout.Toolbar(sub, new[] { "Clips", "Mixamo", "MotionBricks", "Import" });
            GUILayout.Space(4);
            switch (sub)
            {
                case 0: ClipsTab(); break;
                case 1: MixamoTab(); break;
                case 2: BricksTab(); break;
                case 3: ImportTab(); break;
            }
        }

        // ------------------------------------------------------------------ clips
        static bool InGroup(MotionClip c, string g)
        {
            string n = c.name.ToLowerInvariant();
            switch (g)
            {
                case "Mixamo": return n.StartsWith("mx_");
                case "UAL": return n.StartsWith("ual_");
                case "MotionBricks": return n.StartsWith("mb_");
                case "Mine": return c.file == ClipStore.UserFileName;
                case "Other": return !n.StartsWith("mx_") && !n.StartsWith("ual_") && !n.StartsWith("mb_") && c.file != ClipStore.UserFileName;
                default: return true;
            }
        }

        static void BuildRows(MotionLibrary lib)
        {
            string k = key + "|" + filter + "|" + group + "|" + lib.Count + "|" + lib.GetHashCode();
            if (k == rowsKey && Time.frameCount - rowsFrame < 120) return;
            rowsKey = k; rowsFrame = Time.frameCount;
            rows.Clear();
            string f = (filter ?? "").Trim().ToLowerInvariant();
            foreach (var n in lib.Names)
            {
                var c = lib.Get(n);
                if (c == null || !InGroup(c, group)) continue;
                if (f.Length > 0 && n.ToLowerInvariant().IndexOf(f, StringComparison.Ordinal) < 0 && (c.source ?? "").ToLowerInvariant().IndexOf(f, StringComparison.Ordinal) < 0) continue;
                rows.Add(c);
            }
            rows.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
        }

        static void ClipsTab()
        {
            var lib = ClipStore.Library(key);
            var ch = ClipStore.FindCharacter(key);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Search", GUILayout.Width(48));
            filter = GUILayout.TextField(filter ?? "");
            if (GUILayout.Button("✕", GUILayout.Width(24))) filter = "";
            GUILayout.EndHorizontal();
            int gi = Array.IndexOf(Groups, group);
            int ng = GUILayout.SelectionGrid(Mathf.Max(0, gi), Groups, 6, rowBtn);
            group = Groups[ng];
            BuildRows(lib);
            GUILayout.Label($"{rows.Count} of {lib.Count} clips · ▶ = preview on {key} · ⧉ = copy a \"play\" line for the script", small);

            if (PolyCharacter.PreviewClip != null)
            {
                GUILayout.BeginHorizontal(GUI.skin.box);
                GUILayout.Label("Previewing: " + PolyCharacter.PreviewClip, bold);
                GUILayout.Label("speed", GUILayout.Width(38));
                PolyCharacter.PreviewSpeed = GUILayout.HorizontalSlider(PolyCharacter.PreviewSpeed, 0.25f, 2f, GUILayout.Width(70));
                if (GUILayout.Button("■ Stop", GUILayout.Width(60))) PolyCharacter.StopPreview();
                GUILayout.EndHorizontal();
            }
            if (ch == null) GUILayout.Label("Load a script with " + key + " in it to preview clips.", small);

            listScroll = GUILayout.BeginScrollView(listScroll, GUILayout.Height(330));
            int shown = 0;
            foreach (var c in rows)
            {
                if (++shown > 400) { GUILayout.Label("… narrow the search to see more", small); break; }
                GUILayout.BeginHorizontal();
                GUI.enabled = ch != null;
                bool on = PolyCharacter.PreviewClip == c.name;
                if (GUILayout.Button(on ? "■" : "▶", rowBtn, GUILayout.Width(24)))
                {
                    if (on) PolyCharacter.StopPreview(); else PolyCharacter.StartPreview(key, c.name);
                }
                GUI.enabled = true;
                if (GUILayout.Button("⧉", rowBtn, GUILayout.Width(24)))
                    GUIUtility.systemCopyBuffer = "{\"t\": 0, \"do\": \"play\", \"who\": \"" + key + "\", \"anim\": \"" + c.name + "\"}";
                GUILayout.Label(new GUIContent(c.name, c.source ?? c.file), GUILayout.Width(190));
                GUILayout.Label(c.dur.ToString("0.0") + " s" + (c.loop ? " ↻" : ""), small, GUILayout.Width(52));
                if (c.file == ClipStore.UserFileName && GUILayout.Button("🗑", rowBtn, GUILayout.Width(26)))
                {
                    if (PolyCharacter.PreviewClip == c.name) PolyCharacter.StopPreview();
                    ClipStore.RemoveUserClip(key, c.name); rowsKey = null;
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
            GUILayout.Label("In a script: {\"t\": 2, \"do\": \"play\", \"who\": \"" + key + "\", \"anim\": \"mx_idle_happy\", \"dur\": 3, \"speed\": 1}", small);
        }

        // ------------------------------------------------------------------ mixamo
        static void MixamoTab()
        {
            if (!Application.isPlaying) { GUILayout.Label("Enter Play mode to use Mixamo.", small); return; }
            GUILayout.BeginVertical(GUI.skin.box);
            bool has = !string.IsNullOrEmpty(Mixamo.Token);
            if (Mixamo.SignedIn == -1 && has && Mixamo.AccountStatus == "") MotionJobs.Run(Mixamo.CheckAccount());
            GUILayout.Label(has ? (Mixamo.SignedIn == 1 ? "✓ Signed in to Mixamo" : Mixamo.SignedIn == 0 ? "✗ Token not accepted" : "Token saved") : "Not signed in (search works; downloading needs your Mixamo sign-in)", bold);
            if (!string.IsNullOrEmpty(Mixamo.AccountStatus)) GUILayout.Label(Mixamo.AccountStatus, small);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("1. Open mixamo.com")) Application.OpenURL("https://www.mixamo.com/");
            if (GUILayout.Button("2. Paste token")) { Mixamo.Token = GUIUtility.systemCopyBuffer; Mixamo.AccountStatus = ""; MotionJobs.Run(Mixamo.CheckAccount()); }
            if (has && GUILayout.Button("Sign out", GUILayout.Width(70))) { Mixamo.Token = ""; Mixamo.AccountStatus = "Signed out (token deleted from this computer)."; }
            GUILayout.EndHorizontal();
            showTokenHelp = GUILayout.Toggle(showTokenHelp, " How do I get my token?");
            if (showTokenHelp)
                GUILayout.Label("Sign in on mixamo.com in your browser (Adobe account, free). Then press F12, open the Console tab, type\n" +
                                "    copy(localStorage.access_token)\nand press Enter. The token is now on your clipboard: click \"2. Paste token\".\n" +
                                "PolyApp never asks for your password; the token stays on this computer and expires after a while (paste a new one then).", small);
            GUILayout.EndVertical();

            GUILayout.BeginHorizontal();
            mxQuery = GUILayout.TextField(mxQuery ?? "");
            GUI.enabled = !Mixamo.Searching;
            if (GUILayout.Button("Search", GUILayout.Width(70)) || (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Return && mxQuery.Length > 0 && GUI.GetNameOfFocusedControl() == ""))
                MotionJobs.Run(Mixamo.Search(mxQuery));
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            mxInPlace = GUILayout.Toggle(mxInPlace, " In place (walks / runs stay on the spot; the app moves the character)");
            if (!string.IsNullOrEmpty(Mixamo.SearchStatus)) GUILayout.Label(Mixamo.SearchStatus, small);
            mxScroll = GUILayout.BeginScrollView(mxScroll, GUILayout.Height(250));
            foreach (var it in Mixamo.Results)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(new GUIContent(it.description.Length > 0 ? it.description : it.name, it.name), small, GUILayout.Width(270));
                GUI.enabled = !Mixamo.Downloading && !string.IsNullOrEmpty(Mixamo.Token);
                if (GUILayout.Button(it.downloaded ? "✓ again" : "⬇ Get", rowBtn, GUILayout.Width(62)))
                    MotionJobs.Run(Mixamo.Download(it, key, null, mxInPlace, n => { if (n != null) PolyCharacter.StartPreview(key, n); }));
                GUI.enabled = true;
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
            if (Mixamo.Downloading) Bar(Mixamo.DownloadProgress);
            if (!string.IsNullOrEmpty(Mixamo.DownloadStatus)) GUILayout.Label(Mixamo.DownloadStatus, small);
            if (Mixamo.LastClip != null)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("▶ Preview " + Mixamo.LastClip)) PolyCharacter.StartPreview(key, Mixamo.LastClip);
                if (GUILayout.Button("⧉ Copy play line", GUILayout.Width(120)))
                    GUIUtility.systemCopyBuffer = "{\"t\": 0, \"do\": \"play\", \"who\": \"" + key + "\", \"anim\": \"" + Mixamo.LastClip + "\"}";
                GUILayout.EndHorizontal();
            }
            GUILayout.Label("Files: Documents/PolyApp/Animations/Mixamo · clips: Documents/PolyApp/Characters/" + key + "/motions-user.json", small);
        }

        // ------------------------------------------------------------------ motionbricks
        static void BricksTab()
        {
            if (!Application.isPlaying) { GUILayout.Label("Enter Play mode to use MotionBricks.", small); return; }
            if (!checkedOnce) { checkedOnce = true; MotionBricks.Check(); }
            GUILayout.Label("NVIDIA MotionBricks makes natural motion between key poses (taken from existing clips). Runs on the CPU, a few seconds per move.", small);
            GUILayout.BeginVertical(GUI.skin.box);
            string py = MotionBricks.Checking ? "… checking" : MotionBricks.PythonExe != null ? "✓ Python " + MotionBricks.PythonVersion : "✗ Python 3 not found";
            GUILayout.Label(py, small);
            if (MotionBricks.PythonExe == null && !MotionBricks.Checking)
            {
                GUILayout.Label("Install Python 3.11+ from python.org (tick \"Add python.exe to PATH\"), then click Check again — or paste the full path of python.exe:", small);
                GUILayout.BeginHorizontal();
                MotionBricks.PythonOverride = GUILayout.TextField(MotionBricks.PythonOverride);
                if (GUILayout.Button("python.org", GUILayout.Width(80))) Application.OpenURL("https://www.python.org/downloads/");
                GUILayout.EndHorizontal();
            }
            if (MotionBricks.PythonExe != null)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(MotionBricks.Missing == "" ? "✓ numpy, scipy, onnxruntime" : MotionBricks.Missing == "?" ? "packages: not checked" : "✗ missing: " + MotionBricks.Missing, small);
                GUI.enabled = !MotionBricks.Installing && MotionBricks.Missing != "" && MotionBricks.Missing != "?";
                if (GUILayout.Button(MotionBricks.Installing ? "Installing…" : "Install packages", GUILayout.Width(120))) MotionBricks.InstallPackages();
                GUI.enabled = true;
                GUILayout.EndHorizontal();
            }
            GUILayout.BeginHorizontal();
            GUILayout.Label(MotionBricks.ModelReady ? "✓ model (758 MB)" : "✗ model not downloaded (758 MB, NVIDIA Open Model Agreement: commercial use OK)", small);
            GUI.enabled = !MotionBricks.ModelDownloading && !MotionBricks.ModelReady;
            if (GUILayout.Button(MotionBricks.ModelDownloading ? "Downloading…" : "Download model", GUILayout.Width(120))) MotionJobs.Run(MotionBricks.DownloadModel());
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            if (MotionBricks.ModelDownloading) Bar(MotionBricks.ModelProgress);
            if (GUILayout.Button("Check again")) MotionBricks.Check();
            GUILayout.EndVertical();

            // ---- request
            GUILayout.Label("New move", bold);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Name", GUILayout.Width(40));
            gen.name = GUILayout.TextField(gen.name ?? "");
            GUILayout.EndHorizontal();
            GUILayout.Label("Key poses, in order. The first plays as given (start pose); MotionBricks generates the motion into each next one. " +
                            "from / to = seconds of that clip (to -1 = its end); forward = metres to step forward into it.", small);
            var lib = ClipStore.Library(key);
            for (int i = 0; i < gen.segments.Count; i++)
            {
                var s = gen.segments[i];
                GUILayout.BeginVertical(GUI.skin.box);
                GUILayout.BeginHorizontal();
                GUILayout.Label((i == 0 ? "Start" : "Then " + i), GUILayout.Width(44));
                s.clip = GUILayout.TextField(s.clip ?? "");
                if (GUILayout.Button(pickFor == i ? "▴" : "pick", rowBtn, GUILayout.Width(40))) { pickFor = pickFor == i ? -1 : i; filter = ""; rowsKey = null; }
                if (gen.segments.Count > 2 && GUILayout.Button("✕", rowBtn, GUILayout.Width(22))) { gen.segments.RemoveAt(i); GUILayout.EndHorizontal(); GUILayout.EndVertical(); break; }
                GUILayout.EndHorizontal();
                bool ok = lib.Get(s.clip) != null;
                if (!ok) GUILayout.Label("unknown clip", small);
                GUILayout.BeginHorizontal();
                s.from = NumField("from", s.from); s.to = NumField("to", s.to); s.forward = NumField("fwd", s.forward);
                GUILayout.EndHorizontal();
                if (pickFor == i) Picker(lib, s);
                GUILayout.EndVertical();
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("+ key pose")) gen.segments.Add(new MotionBricks.Segment { clip = "ual_idle", from = 0, to = 0.3f });
            gen.returnToStart = GUILayout.Toggle(gen.returnToStart, " back to start");
            gen.loop = GUILayout.Toggle(gen.loop, " loop");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label("Transition", GUILayout.Width(70));
            var tr = new[] { "short", "normal", "long" };
            int ti = Mathf.Max(0, Array.IndexOf(tr, gen.transition));
            gen.transition = tr[GUILayout.Toolbar(ti, tr)];
            GUILayout.EndHorizontal();
            gen.key = key;
            GUI.enabled = MotionBricks.Ready && !MotionBricks.Running;
            if (GUILayout.Button(MotionBricks.Running ? "Generating…" : "✨ Generate with MotionBricks", GUILayout.Height(28))) MotionBricks.Generate(gen);
            GUI.enabled = true;
            if (MotionBricks.Running) Bar(MotionBricks.GenProgress);
            if (!string.IsNullOrEmpty(MotionBricks.Status)) GUILayout.Label(MotionBricks.Status, small);
            if (MotionBricks.LastClip != null && !MotionBricks.Running && GUILayout.Button("▶ Preview " + MotionBricks.LastClip)) PolyCharacter.StartPreview(key, MotionBricks.LastClip);
            if (MotionBricks.Log.Count > 0)
            {
                logScroll = GUILayout.BeginScrollView(logScroll, GUILayout.Height(90));
                for (int i = Mathf.Max(0, MotionBricks.Log.Count - 40); i < MotionBricks.Log.Count; i++) GUILayout.Label(MotionBricks.Log[i], small);
                GUILayout.EndScrollView();
            }
        }

        static void Picker(MotionLibrary lib, MotionBricks.Segment s)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("find", GUILayout.Width(30));
            filter = GUILayout.TextField(filter ?? "");
            GUILayout.EndHorizontal();
            string f = (filter ?? "").ToLowerInvariant();
            int n = 0;
            var names = new List<string>(lib.Names); names.Sort(StringComparer.Ordinal);
            GUILayout.BeginHorizontal();
            foreach (var nm in names)
            {
                if (f.Length > 0 && nm.ToLowerInvariant().IndexOf(f, StringComparison.Ordinal) < 0) continue;
                if (n > 0 && n % 3 == 0) { GUILayout.EndHorizontal(); GUILayout.BeginHorizontal(); }
                if (GUILayout.Button(nm, rowBtn, GUILayout.Width(118))) { s.clip = nm; pickFor = -1; }
                if (++n >= 30) break;
            }
            GUILayout.EndHorizontal();
        }

        static float NumField(string label, float v)
        {
            GUILayout.Label(label, GUILayout.Width(label.Length * 7 + 6));
            string t = GUILayout.TextField(v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture), GUILayout.Width(44));
            return float.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var r) ? r : v;
        }

        // ------------------------------------------------------------------ import
        static void ImportTab()
        {
            GUILayout.Label("Bring in any FBX animation (binary FBX): Mixamo, Blender, Unreal, VRM or Unity-humanoid bone names are recognised. " +
                            "It is retargeted to " + key + " by rest pose and added to her clips.", small);
#if UNITY_EDITOR
            if (GUILayout.Button("Import FBX file…"))
            {
                string p = UnityEditor.EditorUtility.OpenFilePanel("FBX animation", ClipStore.AnimationsDir, "fbx");
                if (!string.IsNullOrEmpty(p)) ImportOne(p);
            }
#endif
            var news = SafeNew();
            if (GUILayout.Button($"Import new files from Documents/PolyApp/Animations ({news.Count})"))
                foreach (var f in news) ImportOne(f);
            if (GUILayout.Button("Open the Animations folder")) Application.OpenURL("file:///" + ClipStore.AnimationsDir.Replace('\\', '/'));
            if (!string.IsNullOrEmpty(importMsg)) GUILayout.Label(importMsg, small);
        }

        static List<string> newCache = new List<string>(); static float newAt = -10;
        static List<string> SafeNew()
        {
            if (Time.realtimeSinceStartup - newAt > 3f) { newAt = Time.realtimeSinceStartup; try { newCache = ClipStore.NewAnimationFiles(key); } catch { newCache = new List<string>(); } }
            return newCache;
        }

        static void ImportOne(string path)
        {
            try
            {
                string n = ClipStore.ImportFbx(key, path, null, null, "Imported", out var info);
                importMsg = "Added \"" + n + "\" (" + info + ")";
                newAt = -10;
                if (Application.isPlaying) PolyCharacter.StartPreview(key, n);
            }
            catch (Exception e) { importMsg = "✗ " + Path.GetFileName(path) + ": " + e.Message; }
        }

        static void Bar(float f)
        {
            var r = GUILayoutUtility.GetRect(10, 8, GUILayout.ExpandWidth(true));
            GUI.Box(r, ""); GUI.Box(new Rect(r.x, r.y, r.width * Mathf.Clamp01(f), r.height), "");
        }
    }
}
