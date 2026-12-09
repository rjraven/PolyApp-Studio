// Editor-side Claude link (127.0.0.1:47811). Works even when the app scripts do not compile, because it lives in its own
// assembly: Claude can read compile errors, ask Unity to recompile, start/stop Play mode and run menu items.
// Also: menu "PolyApp/Add MCP to Claude app" registers tools/polyapp-mcp/server.js in the Claude desktop app's config.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace PolyAppLogger
{
    [InitializeOnLoad]
    static class PolyAppBridge
    {
        const int Port = 47811;
        static HttpListener listener;
        static Thread thread;
        static volatile bool running;
        static readonly ConcurrentQueue<HttpListenerContext> queue = new ConcurrentQueue<HttpListenerContext>();

#if UNITY_EDITOR_WIN
        // [wake] an unfocused, idle editor (not in Play mode) waits for window messages and never runs EditorApplication.update, so
        // a request sat in the queue unanswered for minutes (it died every time Play mode was stopped while Unity was in the
        // background, and woke when the owner clicked the window). The listener thread posts a harmless WM_NULL to the editor's
        // main window for every request: the message loop wakes and the next update answers it.
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr w, IntPtr l);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool EnumThreadWindows(uint threadId, EnumWnd cb, IntPtr l);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        delegate bool EnumWnd(IntPtr hWnd, IntPtr l);
        static readonly System.Collections.Generic.List<IntPtr> mainWnds = new System.Collections.Generic.List<IntPtr>();
        static void FindMainWindows()
        {
            mainWnds.Clear();
            try { var h = System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle; if (h != IntPtr.Zero) mainWnds.Add(h); } catch { }
            try { EnumThreadWindows(GetCurrentThreadId(), (w, l) => { if (!mainWnds.Contains(w)) mainWnds.Add(w); return true; }, IntPtr.Zero); } catch { }
        }
        static void Wake() { foreach (var w in mainWnds) try { PostMessage(w, 0, IntPtr.Zero, IntPtr.Zero); } catch { } }

        // [free port] a helper the app started with handle inheritance on (ffmpeg, curl, python, a motion tool) holds a copy of the
        // old listening socket: after a domain reload the port stays taken until that helper ends, and the link is dead for as
        // long as it hangs. They are the app's own short jobs: when the port has been refused for 10 s, end the ones still alive
        // (this editor's child processes only, by name) and say so in the console.
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        struct PROCESSENTRY32
        {
            public uint dwSize, cntUsage, th32ProcessID; public IntPtr th32DefaultHeapID; public uint th32ModuleID, cntThreads, th32ParentProcessID; public int pcPriClassBase; public uint dwFlags;
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
        }
        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern bool Process32FirstW(IntPtr snap, ref PROCESSENTRY32 e);
        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern bool Process32NextW(IntPtr snap, ref PROCESSENTRY32 e);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        static void FreePort()
        {
            try
            {
                uint me = (uint)System.Diagnostics.Process.GetCurrentProcess().Id; var snap = CreateToolhelp32Snapshot(2, 0); if (snap == (IntPtr)(-1)) return;
                var e = new PROCESSENTRY32 { dwSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(PROCESSENTRY32)) };
                var all = new List<KeyValuePair<uint, KeyValuePair<uint, string>>>();
                if (Process32FirstW(snap, ref e)) do { all.Add(new KeyValuePair<uint, KeyValuePair<uint, string>>(e.th32ProcessID, new KeyValuePair<uint, string>(e.th32ParentProcessID, e.szExeFile))); } while (Process32NextW(snap, ref e));
                CloseHandle(snap);
                var mine = new HashSet<uint> { me }; bool grew = true;
                while (grew) { grew = false; foreach (var p in all) if (p.Key != me && mine.Contains(p.Value.Key) && mine.Add(p.Key)) grew = true; }
                var sb = new StringBuilder();
                foreach (var p in all)
                {
                    if (p.Key == me || !mine.Contains(p.Key)) continue;
                    string n = (p.Value.Value ?? "").ToLowerInvariant();
                    bool ours = n.StartsWith("ffmpeg") || n.StartsWith("ffprobe") || n.StartsWith("curl") || n.StartsWith("python") || n.StartsWith("node") || n.Contains("motionbricks") || n.StartsWith("cmd.exe") || n.StartsWith("conhost");
                    if (ours) { try { System.Diagnostics.Process.GetProcessById((int)p.Key).Kill(); sb.Append(" ENDED " + p.Value.Value + " (" + p.Key + ")"); } catch (Exception ex) { sb.Append(" could not end " + p.Value.Value + ": " + ex.Message); } }
                    else sb.Append(" kept " + p.Value.Value);
                }
                Debug.LogWarning("[PolyApp] editor link: port " + Port + " refused for 10 s; this editor's child processes:" + (sb.Length > 0 ? sb.ToString() : " none"));
            }
            catch (Exception ex) { Debug.LogWarning("[PolyApp] editor link: FreePort failed: " + ex.Message); }
        }
#else
        static void FreePort() { }
        static void FindMainWindows() { }
        static void Wake() { }
#endif

        static PolyAppBridge()
        {
            // [import workers] Unity's asset import worker processes load the editor assemblies too. One of them used to win the
            // port after a domain reload: it accepted the requests and never answered (its update loop does not pump), while the
            // real editor logged "port not open yet" for as long as the worker lived. The link belongs to the main editor only.
            if (AssetDatabase.IsAssetImportWorkerProcess()) return;
            FindMainWindows();   // on the main thread: its windows are the editor's message loop
            StartServer();
            AssemblyReloadEvents.beforeAssemblyReload += StopServer;
            EditorApplication.quitting += StopServer;
            EditorApplication.update += Pump;
            // the running app pumps this link too (EditorApplication.update stops while Unity sits in the background): it gets THIS
            // domain's pump here. Finding the class by reflection over the loaded assemblies could return a stale copy from before a
            // recompile, and the link stayed asleep for minutes.
            AppDomain.CurrentDomain.SetData("PolyAppBridge.Pump", (Action)Pump);
            // the app keeps running (and pumping) while Unity is in the background
            if (!PlayerSettings.runInBackground) PlayerSettings.runInBackground = true;
        }

        // [retry thread] a port still held after a domain reload (an old socket or a child process that inherited it) used to be
        // retried only from Pump(), and Pump() does not run while an idle editor sits in the background: the link stayed dead
        // until the owner clicked the window. The retry now also runs on its own thread, so the link comes back by itself as
        // soon as the port is free (the next request's wake then lets the editor answer it). The clock is a Stopwatch because
        // EditorApplication.timeSinceStartup is main-thread only.
        static readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        static readonly object gate = new object();
        static Thread retry;
        static volatile bool stopping;
        static double nextTry, lastWarn = -99.0, firstRefused = -1.0, lastFree = -999.0;

        static void EnsureRetry()
        {
            if (stopping || (retry != null && retry.IsAlive)) return;
            retry = new Thread(() =>
            {
                try { while (!running && !stopping) { Thread.Sleep(2000); if (!stopping) StartServer(); } }
                catch { }
            }) { IsBackground = true, Name = "PolyAppBridge retry" };
            retry.Start();
        }

        static void StartServer()
        {
            lock (gate) StartServerLocked();
        }

        static void StartServerLocked()
        {
            if (running || stopping) return;
            try
            {
                listener = new HttpListener();
                listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
                listener.Start();
                running = true;
                thread = new Thread(() =>
                {
                    while (running)
                    {
                        try { queue.Enqueue(listener.GetContext()); Wake(); }
                        catch { if (!running) break; }
                    }
                }) { IsBackground = true, Name = "PolyAppBridge" };
                thread.Start();
            }
            catch (Exception e)
            {
                // the port is often still held for a moment after a domain reload: retry quietly (Pump() and the retry thread)
                double now = clock.Elapsed.TotalSeconds;
                if (now > lastWarn + 30.0) { lastWarn = now; Debug.LogWarning("[PolyApp] editor link port " + Port + " not open yet (retrying): " + e.Message); }
                try { listener?.Close(); } catch { }
                listener = null; running = false;
                if (firstRefused < 0) firstRefused = now;
                if (now - firstRefused > 10.0 && now > lastFree + 60.0) { lastFree = now; FreePort(); }
                nextTry = clock.Elapsed.TotalSeconds + 2.0;
                EnsureRetry();
            }
        }

        static void StopServer()
        {
            stopping = true;
            running = false;
            try { listener?.Stop(); listener?.Close(); } catch { }
            listener = null;
        }

        static void Pump()
        {
            if (!running && clock.Elapsed.TotalSeconds >= nextTry) StartServer();
            while (queue.TryDequeue(out var ctx))
            {
                object result; int code = 200;
                try { result = Handle(ctx); }
                catch (Exception e) { result = new Dictionary<string, object> { { "error", e.Message } }; code = 500; }
                try
                {
                    var bytes = Encoding.UTF8.GetBytes(LJson.Write(result, false));
                    ctx.Response.StatusCode = code;
                    ctx.Response.ContentType = "application/json";
                    ctx.Response.ContentLength64 = bytes.Length;
                    ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                    ctx.Response.OutputStream.Close();
                }
                catch { }
            }
        }

        static Dictionary<string, object> Status() => new Dictionary<string, object>
        {
            { "editor", "Unity " + Application.unityVersion }, { "project", Path.GetFullPath(Path.Combine(Application.dataPath, "..")) },
            { "playing", EditorApplication.isPlaying }, { "paused", EditorApplication.isPaused }, { "compiling", EditorApplication.isCompiling }, { "updating", EditorApplication.isUpdating },
            { "appPort", 47812 },
        };

        static object Handle(HttpListenerContext ctx)
        {
            string path = ctx.Request.Url.AbsolutePath.TrimEnd('/');
            var q = ctx.Request.QueryString;
            switch (path)
            {
                case "":
                case "/status": return Status();
                case "/refresh":
                    AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
                    CompilationPipeline.RequestScriptCompilation();
                    return Status();
                case "/play":
                    if (!EditorApplication.isPlaying)
                    {
                        // open the app scene first if it exists
                        const string scene = "Assets/PolyApp/PolyApp.unity";
                        if (File.Exists(scene) && UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene().path != scene)
                            UnityEditor.SceneManagement.EditorSceneManager.OpenScene(scene);
                        EditorApplication.isPlaying = true;
                    }
                    EditorApplication.isPaused = false;   // never leave the app frozen (Error Pause / pause button)
                    return Status();
                case "/unpause":
                    EditorApplication.isPaused = false;
                    return Status();
                case "/stop":
                    EditorApplication.isPlaying = false;
                    return Status();
                case "/menu":
                    {
                        string item = q["item"];
                        bool ok = !string.IsNullOrEmpty(item) && EditorApplication.ExecuteMenuItem(item);
                        var s = Status(); s["menu"] = item; s["ran"] = ok; return s;
                    }
                case "/clear":
                    try { File.Delete(Path.Combine(Application.dataPath, "..", "PolyAppLogs", "console.txt")); } catch { }
                    return Status();
            }
            return new Dictionary<string, object> { { "error", "unknown path " + path } };
        }

        // ------------------------------------------------------------ Claude app registration
        [MenuItem("PolyApp/Add MCP to Claude app")]
        static void AddToClaude()
        {
            string project = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string server = Path.Combine(project, "tools", "polyapp-mcp", "server.js");
            if (!File.Exists(server)) { EditorUtility.DisplayDialog("PolyApp", "server.js not found:\n" + server, "OK"); return; }
            string node = FindNode();

            var configs = new List<string>();
            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            void Look(string dir)
            {
                try { if (Directory.Exists(dir)) configs.AddRange(Directory.GetFiles(dir, "claude_desktop_config.json", SearchOption.AllDirectories)); } catch { }
            }
            Look(Path.Combine(roaming, "Claude"));
            Look(Path.Combine(local, "Claude-Data"));
            try { foreach (var d in Directory.GetDirectories(Path.Combine(local, "Packages"), "Claude*")) Look(d); } catch { }
            if (configs.Count == 0)
            {
                var p = Path.Combine(roaming, "Claude", "claude_desktop_config.json");
                Directory.CreateDirectory(Path.GetDirectoryName(p));
                File.WriteAllText(p, "{}");
                configs.Add(p);
            }

            var done = new List<string>();
            foreach (var cfgPath in configs)
            {
                try
                {
                    var text = File.ReadAllText(cfgPath);
                    var root = (LJson.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text) as Dictionary<string, object>) ?? new Dictionary<string, object>();
                    File.WriteAllText(cfgPath + ".bak-polyapp", text);
                    if (!(root.TryGetValue("mcpServers", out var ms) && ms is Dictionary<string, object> servers))
                    {
                        servers = new Dictionary<string, object>(); root["mcpServers"] = servers;
                    }
                    servers["polyapp-unity"] = new Dictionary<string, object>
                    {
                        { "command", node },
                        { "args", new List<object> { server } },
                        { "env", new Dictionary<string, object> { { "POLYAPP_PROJECT", project }, { "POLYAPP_UNITY", EditorApplication.applicationPath } } },
                    };
                    File.WriteAllText(cfgPath, LJson.Write(root));
                    done.Add(cfgPath);
                }
                catch (Exception e) { Debug.LogWarning("[PolyApp] Could not update " + cfgPath + ": " + e.Message); }
            }
            string msg = done.Count > 0
                ? "Added \"polyapp-unity\" to:\n" + string.Join("\n", done) + "\n\nNow fully quit the Claude app (tray icon → Quit) and open it again."
                : "No Claude config could be updated. See the Console.";
            Debug.Log("[PolyApp] " + msg);
            EditorUtility.DisplayDialog("PolyApp MCP", msg, "OK");
        }

        static string FindNode()
        {
            var path = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var dir in path.Split(Path.PathSeparator))
            {
                try { var p = Path.Combine(dir.Trim('"'), "node.exe"); if (File.Exists(p)) return p; } catch { }
            }
            foreach (var p in new[] { @"C:\Program Files\nodejs\node.exe", @"C:\Program Files (x86)\nodejs\node.exe" })
                if (File.Exists(p)) return p;
            return "node";
        }
    }
}
