// [flow] Starts tools/flow-dropbox/flow_dropbox.py (127.0.0.1:5179) in the background when the app runs, unless it is
// already running. That drop-box lets Claude move pictures between PolyApp and Google Flow without file pickers:
// FLOW OUTBOX (screenshots for Flow) -> Flow page -> FLOW INBOX (drawn panels for "do":"panel" lines). See CLAUDE INFO.
using System;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace PolyApp
{
    public static class FlowDropbox
    {
        public const int Port = 5179;
        static bool tried;

        public static bool Running()
        {
            try { using (var c = new TcpClient()) { var r = c.BeginConnect("127.0.0.1", Port, null, null); bool ok = r.AsyncWaitHandle.WaitOne(150) && c.Connected; return ok; } }
            catch { return false; }
        }

        public static void EnsureRunning()
        {
            if (tried) return; tried = true;
            if (Application.platform != RuntimePlatform.WindowsEditor && Application.platform != RuntimePlatform.WindowsPlayer) return;
            try
            {
                string project = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
                Directory.CreateDirectory(Path.Combine(project, "FLOW OUTBOX")); Directory.CreateDirectory(Path.Combine(project, "FLOW INBOX"));
                if (Running()) return;
                string script = Path.Combine(project, "tools", "flow-dropbox", "flow_dropbox.py");
                if (!File.Exists(script)) return;
                foreach (var (exe, pre) in new[] { ("pyw", "-3 "), ("py", "-3 "), ("pythonw", ""), ("python", "") })
                {
                    try
                    {
                        // UseShellExecute = true: the child must NOT inherit Unity's handles. With false (handle inheritance on) the
                        // drop-box kept Unity's HTTP request queues alive after a script reload, and the app / editor links
                        // (ports 47811 / 47812) accepted connections but never answered (found 2026-11-12).
                        var p = Process.Start(new ProcessStartInfo(exe, pre + "\"" + script + "\"") { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Path.GetDirectoryName(script) });
                        if (p != null) { Debug.Log("[PolyApp] Flow drop-box started (" + exe + ") on 127.0.0.1:" + Port); return; }
                    }
                    catch (Exception) { }
                }
                Debug.LogWarning("[PolyApp] Flow drop-box not started: Python not found (tools/flow-dropbox/Start Flow Dropbox.bat)");
            }
            catch (Exception e) { Debug.LogWarning("[PolyApp] Flow drop-box: " + e.Message); }
        }
    }
}
