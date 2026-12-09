// NVIDIA MotionBricks inside PolyApp: generates a new move between key poses taken from the character's own clips, by
// running the Polybox pipeline (copied to <project>/tools/motionbricks: soma.py, rig.py, lib.py + polyapp_mb.py) with the
// computer's Python. Needs: Python 3 with numpy, scipy, onnxruntime, and the 758 MB model
// %LOCALAPPDATA%/PolyApp/MotionBricks/mmm_v6_soma_fp32.onnx. The panel shows what is missing with a button for each
// (install packages with pip, download the model). The result is added to the user's clips (ClipStore).
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;
using Debug = UnityEngine.Debug;

namespace PolyApp
{
    public static class MotionBricks
    {
        public const string ModelUrl = "https://media.githubusercontent.com/media/NVlabs/motionbricks/main/motionbricks/assets/onnx/soma/mmm_v6_soma_fp32.onnx";
        public const long ModelBytes = 757864273;
        const string PrefPython = "polyapp.python";

        /// <summary>%LOCALAPPDATA%/PolyApp/MotionBricks: NOT in Documents (that folder syncs to OneDrive; the model is 758 MB).</summary>
        public static string ModelDir { get { var p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PolyApp", "MotionBricks"); Directory.CreateDirectory(p); return p; } }
        public static string ModelPath => Path.Combine(ModelDir, "mmm_v6_soma_fp32.onnx");
        public static string ScriptsDir => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "tools", "motionbricks"));
        public static bool ModelReady { get { try { var f = new FileInfo(ModelPath); return f.Exists && f.Length == ModelBytes; } catch { return false; } } }

        // ---- state (written by worker threads, read by the panel)
        public static volatile string PythonExe;          // full path of a working python.exe, null = not found
        public static volatile string PythonVersion = "";
        public static volatile string Missing = "?";     // missing packages ("" = all there, "?" = not checked)
        public static volatile bool Checking, Installing, Running;
        public static float ModelProgress, GenProgress;
        public static string Status = "", LastClip;
        public static readonly List<string> Log = new List<string>();

        public static bool Ready => PythonExe != null && Missing == "" && ModelReady;

        /// <summary>User override for python.exe (Animations panel > MotionBricks > Python path).</summary>
        public static string PythonOverride { get => PlayerPrefs.GetString(PrefPython, ""); set { PlayerPrefs.SetString(PrefPython, value ?? ""); PlayerPrefs.Save(); } }

        static readonly ConcurrentQueue<string> lines = new ConcurrentQueue<string>();
        static readonly ConcurrentQueue<Action> mainThread = new ConcurrentQueue<Action>();

        static void AddLog(string s)
        {
            Log.Add(s);
            if (Log.Count > 200) Log.RemoveRange(0, Log.Count - 200);
        }

        /// <summary>Called every frame by MotionJobs (main thread).</summary>
        public static void Pump()
        {
            while (lines.TryDequeue(out var l)) HandleLine(l);
            while (mainThread.TryDequeue(out var a)) { try { a(); } catch (Exception e) { AddLog("✗ " + e.Message); } }
        }

        // ------------------------------------------------------------------ python detection
        /// <summary>Finds Python and checks the packages (background thread).</summary>
        public static void Check()
        {
            if (Checking) return;
            Checking = true; Status = "Looking for Python…";
            string over = PythonOverride;
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            Task.Run(() =>
            {
                try
                {
                    var cands = new List<(string exe, string pre)>();
                    if (!string.IsNullOrEmpty(over)) cands.Add((over, ""));
                    cands.Add(("py", "-3")); cands.Add(("python", "")); cands.Add(("python3", ""));
                    foreach (var root in new[] { Path.Combine(local, "Programs", "Python"), @"C:\Program Files", @"C:\" })
                        try { foreach (var d in Directory.GetDirectories(root, "Python3*")) cands.Add((Path.Combine(d, "python.exe"), "")); } catch { }
                    foreach (var d in new[] { "anaconda3", "miniconda3", "Anaconda3", "Miniconda3" }) cands.Add((Path.Combine(home, d, "python.exe"), ""));
                    string found = null, ver = "";
                    foreach (var (exe, pre) in cands)
                    {
                        var r = RunQuick(exe, pre + " -c \"import sys;print(sys.executable);print(sys.version.split()[0])\"", 15000);
                        if (r == null) continue;
                        var parts = r.Trim().Split('\n');
                        if (parts.Length >= 2 && File.Exists(parts[0].Trim()) && parts[1].Trim().StartsWith("3")) { found = parts[0].Trim(); ver = parts[1].Trim(); break; }
                    }
                    PythonExe = found; PythonVersion = ver;
                    if (found == null) { Missing = "python"; mainThread.Enqueue(() => Status = "Python 3 not found on this computer."); return; }
                    var m = RunQuick(found, "-c \"import importlib.util as u;print(','.join(m for m in ['numpy','scipy','onnxruntime'] if u.find_spec(m) is None) or 'OK')\"", 30000);
                    Missing = m == null ? "numpy,scipy,onnxruntime" : (m.Trim() == "OK" ? "" : m.Trim());
                    mainThread.Enqueue(() => Status = Missing == "" ? "Python " + ver + " ready." : "Python " + ver + " found; missing packages: " + Missing);
                }
                catch (Exception e) { mainThread.Enqueue(() => Status = "Python check failed: " + e.Message); }
                finally { Checking = false; }
            });
        }

        /// <summary>Runs a short command; returns stdout if it exited with 0, else null.</summary>
        static string RunQuick(string exe, string args, int timeoutMs)
        {
            try
            {
                var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
                using (var p = Process.Start(psi))
                {
                    if (p == null) return null;
                    var outTask = p.StandardOutput.ReadToEndAsync();
                    p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } return null; }
                    return p.ExitCode == 0 ? outTask.Result : null;
                }
            }
            catch { return null; }
        }

        // ------------------------------------------------------------------ setup
        /// <summary>pip install --user numpy scipy onnxruntime (output goes to the log).</summary>
        public static void InstallPackages()
        {
            if (PythonExe == null || Installing || Running) return;
            Installing = true; Status = "Installing numpy, scipy, onnxruntime with pip (a few minutes)…";
            StartProcess(PythonExe, "-m pip install --user numpy scipy onnxruntime", code =>
            {
                Installing = false;
                Status = code == 0 ? "Packages installed." : "pip failed (exit " + code + "), see the log.";
                Check();
            });
        }

        /// <summary>Downloads the 758 MB ONNX model (NVIDIA Open Model Agreement) into %LOCALAPPDATA%/PolyApp/MotionBricks.
        /// Uses Windows' curl.exe as a separate process with resume (-C -), so it keeps going when Play mode stops or scripts
        /// reload, and a second click continues where it stopped. Falls back to UnityWebRequest without curl.</summary>
        public static IEnumerator DownloadModel()
        {
            if (ModelDownloading || ModelReady) yield break;
            string curl = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "curl.exe");
            if (File.Exists(curl))
            {
                try
                {
                    var psi = new ProcessStartInfo(curl, "-L -s -S --retry 5 -C - -o \"" + ModelPath + "\" \"" + ModelUrl + "\"")
                    { UseShellExecute = false, CreateNoWindow = true };
                    Process.Start(psi);
                    Status = "Downloading the MotionBricks model (758 MB) in the background…";
                }
                catch (Exception e) { Status = "Could not start curl: " + e.Message; }
                yield break;
            }
            ModelDownloadingUwr = true; ModelProgress = 0; Status = "Downloading the MotionBricks model (758 MB)…";
            string part = ModelPath + ".part";
            using (var r = new UnityWebRequest(ModelUrl, "GET") { downloadHandler = new DownloadHandlerFile(part) { removeFileOnAbort = true } })
            {
                var op = r.SendWebRequest();
                while (!op.isDone) { ModelProgress = r.downloadProgress; yield return null; }
                if (r.result != UnityWebRequest.Result.Success) Status = "Model download failed: " + r.error;
                else
                {
                    try
                    {
                        if (File.Exists(ModelPath)) File.Delete(ModelPath);
                        File.Move(part, ModelPath);
                        Status = ModelReady ? "Model downloaded." : "Model file has the wrong size: " + new FileInfo(ModelPath).Length + " bytes";
                    }
                    catch (Exception e) { Status = "Could not save the model: " + e.Message; }
                }
            }
            ModelDownloadingUwr = false; ModelProgress = 1;
        }

        static bool ModelDownloadingUwr;
        static long lastSize = -1; static float lastGrow = -100;
        /// <summary>True while the model file is growing (curl in the background) or the in-app download runs.</summary>
        public static bool ModelDownloading
        {
            get
            {
                if (ModelDownloadingUwr) return true;
                try
                {
                    var f = new FileInfo(ModelPath);
                    if (!f.Exists || f.Length >= ModelBytes) return false;
                    if (f.Length != lastSize) { lastSize = f.Length; lastGrow = Time.realtimeSinceStartup; }
                    ModelProgress = f.Length / (float)ModelBytes;
                    return Time.realtimeSinceStartup - lastGrow < 15f;
                }
                catch { return false; }
            }
        }

        // ------------------------------------------------------------------ generation
        public class Segment { public string clip = "ual_idle"; public float from = 0, to = -1, forward = 0, side = 0; }

        public class Request
        {
            public string key = "noa", name = "mb_new_move", about = "", transition = "normal";
            public bool loop, returnToStart = true;
            public List<Segment> segments = new List<Segment>();
        }

        static string pendingKey, pendingOut;

        public static bool Generate(Request q)
        {
            if (Running || Installing) { Status = "Busy."; return false; }
            if (!Ready) { Status = "MotionBricks is not set up yet (see above)."; return false; }
            if (q.segments.Count < 2) { Status = "Add at least two key poses (start + target)."; return false; }
            string charDir = PolyPaths.Character(q.key);
            var files = new List<object>();
            foreach (var dir in new[] { charDir, ClipStore.UserDir(q.key) })
                if (Directory.Exists(dir)) foreach (var f in Directory.GetFiles(dir, "motions*.json")) files.Add(f);
            string tmp = Path.Combine(Application.temporaryCachePath, "motionbricks"); Directory.CreateDirectory(tmp);
            string reqPath = Path.Combine(tmp, "request.json"), outPath = Path.Combine(tmp, "result.json");
            try { if (File.Exists(outPath)) File.Delete(outPath); } catch { }
            var segs = new List<object>();
            foreach (var s in q.segments)
                segs.Add(new Dictionary<string, object> { { "clip", s.clip }, { "from", (double)s.from }, { "to", (double)s.to }, { "forward", (double)s.forward }, { "side", (double)s.side } });
            var req = new Dictionary<string, object>
            {
                { "glb", Path.Combine(charDir, "model.glb") }, { "motions", files }, { "onnx", ModelPath }, { "out", outPath },
                { "name", ClipStore.Slug(q.name) }, { "about", q.about ?? "" }, { "loop", q.loop }, { "return", q.returnToStart },
                { "transition", q.transition ?? "normal" }, { "segments", segs },
            };
            File.WriteAllText(reqPath, Json.Write(req, true));
            Running = true; GenProgress = 0; LastClip = null; pendingKey = q.key; pendingOut = outPath;
            Status = "MotionBricks: generating…";
            AddLog("— generate " + q.name);
            string script = Path.Combine(ScriptsDir, "polyapp_mb.py");
            StartProcess(PythonExe, "-u \"" + script + "\" \"" + reqPath + "\"", code =>
            {
                Running = false;
                if (code != 0 || !File.Exists(pendingOut)) { if (!Status.StartsWith("✗")) Status = "✗ MotionBricks failed (exit " + code + "), see the log."; return; }
                try
                {
                    var names = ClipStore.AddClipsFromFile(pendingKey, pendingOut);
                    LastClip = names.Count > 0 ? names[0] : null;
                    Status = "Added \"" + LastClip + "\" to " + pendingKey + "'s clips.";
                }
                catch (Exception e) { Status = "✗ Could not add the clip: " + e.Message; }
            });
            return true;
        }

        static void HandleLine(string l)
        {
            if (l.StartsWith("PROGRESS "))
            {
                var p = l.Split(' ');
                if (p.Length >= 3 && float.TryParse(p[1], out var a) && float.TryParse(p[2], out var b) && b > 0) GenProgress = a / b;
                if (p.Length >= 4) Status = "MotionBricks: " + string.Join(" ", p, 3, p.Length - 3) + "…";
                return;
            }
            if (l.StartsWith("ERROR ")) Status = "✗ " + l.Substring(6);
            AddLog(l);
        }

        static void StartProcess(string exe, string args, Action<int> exited)
        {
            try
            {
                var psi = new ProcessStartInfo(exe, args)
                {
                    UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
                    WorkingDirectory = ScriptsDir, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
                };
                psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
                var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
                p.OutputDataReceived += (s, e) => { if (e.Data != null) lines.Enqueue(e.Data); };
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) lines.Enqueue(e.Data); };
                p.Exited += (s, e) =>
                {
                    int code = -1;
                    try { p.WaitForExit(); code = p.ExitCode; } catch { }
                    mainThread.Enqueue(() => { Pump(); exited(code); });
                };
                p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
            }
            catch (Exception e)
            {
                AddLog("✗ could not start " + exe + ": " + e.Message);
                mainThread.Enqueue(() => exited(-1));
            }
        }
    }
}
