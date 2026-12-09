// Finds ffmpeg on this PC (needed for AV1 export, like Polybox's AV1 option) and picks the best AV1 encoder it has:
// hardware first (NVIDIA / Intel / AMD), then SVT-AV1, then libaom. "Get ffmpeg" downloads the free gyan.dev build into
// <project>/tools/ffmpeg when the user clicks it.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using UnityEngine;
using UnityEngine.Networking;

namespace PolyApp
{
    public static class Ffmpeg
    {
        public const string DownloadUrl = "https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip";

        static string exe;
        static bool searched;
        static string av1;            // chosen AV1 encoder (null = none)
        static bool av1Probed;
        public static string Status = "";  // shown in the Export tab while probing / downloading
        public static bool Busy;

        static string projectDir;
        public static string ProjectDir => projectDir ?? (projectDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..")));
        static volatile bool probing;
        public static bool Probing => probing;
        /// <summary>True once the AV1 encoder check has finished (starts it if needed).</summary>
        public static bool Known { get { ProbeInBackground(); return av1Probed && !probing; } }

        /// <summary>Finds ffmpeg (main thread) and test-encodes the AV1 encoders on a worker thread.</summary>
        public static void ProbeInBackground()
        {
            if (av1Probed || probing) return;
            if (Exe == null) { av1Probed = true; return; }
            probing = true;
            System.Threading.Tasks.Task.Run(() => { try { var _ = Av1Encoder; } finally { probing = false; } });
        }
        public static string LocalDir => Path.Combine(ProjectDir, "tools", "ffmpeg");

        public static string Exe
        {
            get
            {
                if (searched && (exe == null || File.Exists(exe))) return exe;
                searched = true; exe = Find();
                return exe;
            }
        }

        public static void Rescan() { searched = false; av1Probed = false; av1 = null; exe = null; }

        static string Find()
        {
            var cands = new List<string>();
            try
            {
                if (Directory.Exists(LocalDir))
                    cands.AddRange(Directory.GetFiles(LocalDir, "ffmpeg.exe", SearchOption.AllDirectories));
            }
            catch { }
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(local))
            {
                cands.Add(Path.Combine(local, "Microsoft", "WinGet", "Links", "ffmpeg.exe"));
                try
                {
                    string pk = Path.Combine(local, "Microsoft", "WinGet", "Packages");
                    if (Directory.Exists(pk))
                        foreach (var d in Directory.GetDirectories(pk, "*FFmpeg*"))
                            cands.AddRange(Directory.GetFiles(d, "ffmpeg.exe", SearchOption.AllDirectories));
                }
                catch { }
            }
            try { cands.Add(Path.Combine(PolyPaths.UserRoot, "ffmpeg", "ffmpeg.exe")); } catch { }
            cands.Add(@"C:\ffmpeg\bin\ffmpeg.exe");
            cands.Add(@"C:\Program Files\ffmpeg\bin\ffmpeg.exe");
            string pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var p in pathVar.Split(Path.PathSeparator))
            {
                if (string.IsNullOrWhiteSpace(p)) continue;
                try { cands.Add(Path.Combine(p.Trim().Trim('"'), "ffmpeg.exe")); cands.Add(Path.Combine(p.Trim().Trim('"'), "ffmpeg")); } catch { }
            }
            foreach (var c in cands) { try { if (File.Exists(c)) return c; } catch { } }
            return null;
        }

        /// <summary>Runs ffmpeg with args, returns (exit code, stdout+stderr). Blocking; keep it to quick calls.</summary>
        public static int Run(string args, out string output, int timeoutMs = 20000)
        {
            output = "";
            if (Exe == null) return -1;
            try
            {
                var psi = new ProcessStartInfo(Exe, args)
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true,
                };
                using (var p = Process.Start(psi))
                {
                    var err = p.StandardError.ReadToEndAsync();
                    string o = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } output = "timeout"; return -2; }
                    output = o + err.Result;
                    return p.ExitCode;
                }
            }
            catch (Exception e) { output = e.Message; return -1; }
        }

        static readonly string[] Av1Order = { "av1_nvenc", "av1_qsv", "av1_amf", "libsvtav1", "libaom-av1", "librav1e" };

        /// <summary>The AV1 encoder that actually works on this PC (each is test-encoded once), or null.</summary>
        public static string Av1Encoder
        {
            get
            {
                if (av1Probed) return av1;
                av1Probed = true; av1 = null;
                if (Exe == null) return null;
                Run("-hide_banner -encoders", out var list);
                foreach (var enc in Av1Order)
                {
                    if (list.IndexOf(" " + enc + " ", StringComparison.Ordinal) < 0) continue;
                    // hardware encoders are listed even without the GPU: test one tiny frame
                    int code = Run($"-hide_banner -loglevel error -f lavfi -i color=c=gray:s=320x240:r=30 -frames:v 3 -pix_fmt yuv420p -c:v {enc} -f null -", out _);
                    if (code == 0) { av1 = enc; break; }
                }
                return av1;
            }
        }

        /// <summary>Encoder options for a target bitrate (bits/s).</summary>
        public static string Av1Args(string enc, long bitrate, int fps)
        {
            string b = (bitrate / 1000) + "k", max = (bitrate * 3 / 2 / 1000) + "k", buf = (bitrate * 2 / 1000) + "k";
            int gop = fps * 2; // keyframe every 2 s like Polybox
            switch (enc)
            {
                case "av1_nvenc": return $"-c:v av1_nvenc -preset p6 -tune hq -rc vbr -b:v {b} -maxrate {max} -bufsize {buf} -g {gop}";
                case "av1_qsv": return $"-c:v av1_qsv -preset slower -b:v {b} -maxrate {max} -bufsize {buf} -g {gop}";
                case "av1_amf": return $"-c:v av1_amf -usage transcoding -quality quality -rc vbr_peak -b:v {b} -maxrate {max} -bufsize {buf} -g {gop}";
                case "libsvtav1": return $"-c:v libsvtav1 -preset 8 -b:v {b} -g {gop} -svtav1-params tune=0";
                case "librav1e": return $"-c:v librav1e -speed 8 -b:v {b} -g {gop}";
                default: return $"-c:v libaom-av1 -cpu-used 8 -row-mt 1 -tiles 2x2 -usage good -b:v {b} -g {gop}";
            }
        }

        public static string Pretty(string enc)
        {
            switch (enc)
            {
                case "av1_nvenc": return "NVIDIA GPU";
                case "av1_qsv": return "Intel GPU";
                case "av1_amf": return "AMD GPU";
                case "libsvtav1": return "SVT-AV1 (CPU)";
                case "librav1e": return "rav1e (CPU)";
                case "libaom-av1": return "libaom (CPU, slow)";
                default: return enc ?? "none";
            }
        }

        /// <summary>Same rule as Polybox (08_audio_play.js pickVideoConfig): base by size/fps/grain, x quality, capped; AV1 = 55 %.</summary>
        public static long Bitrate(int w, int h, int fps, string quality, bool grainy, bool av1Codec)
        {
            bool big = Mathf.Max(w, h) >= 1920;
            double b = (big ? 16e6 : 9e6) * (fps > 60 ? 1.6 : 1) * (grainy ? 1.6 : 1);
            b *= quality == "max" ? 5 : quality == "high" ? 2.5 : 1;
            b = Math.Min(b, (big ? 40e6 : 20e6) * (fps > 30 ? 1.25 : 1));
            if (av1Codec) b *= .55;
            return (long)b;
        }

        /// <summary>Downloads + unzips the free ffmpeg build into tools/ffmpeg (only when the user clicks the button).</summary>
        public static IEnumerator Download()
        {
            if (Busy) yield break;
            Busy = true; Status = "Downloading ffmpeg…";
            string zip = Path.Combine(Application.temporaryCachePath, "ffmpeg.zip");
            using (var req = UnityWebRequest.Get(DownloadUrl))
            {
                req.downloadHandler = new DownloadHandlerFile(zip) { removeFileOnAbort = true };
                var op = req.SendWebRequest();
                while (!op.isDone) { Status = $"Downloading ffmpeg… {req.downloadProgress * 100:0}% ({req.downloadedBytes / 1e6:0} MB)"; yield return null; }
                if (req.result != UnityWebRequest.Result.Success) { Status = "Download failed: " + req.error; Busy = false; yield break; }
            }
            Status = "Unpacking ffmpeg…"; yield return null;
            try
            {
                Directory.CreateDirectory(LocalDir);
                using (var fs = File.OpenRead(zip))
                using (var za = new ZipArchive(fs, ZipArchiveMode.Read))
                    foreach (var e in za.Entries)
                    {
                        // keep only bin/*.exe (+ dlls if any) and the licence
                        string n = e.FullName.Replace('\\', '/');
                        bool keep = (n.Contains("/bin/") && !n.EndsWith("/")) || n.EndsWith("LICENSE") || n.EndsWith("README.txt");
                        if (!keep) continue;
                        string dest = Path.Combine(LocalDir, Path.GetFileName(n));
                        using (var src = e.Open())
                        using (var dst = File.Create(dest)) src.CopyTo(dst);
                    }
                File.Delete(zip);
                Rescan();
                Status = Exe != null ? "ffmpeg ready." : "ffmpeg not found in the download.";
            }
            catch (Exception ex) { Status = "Unpack failed: " + ex.Message; }
            Busy = false;
        }
    }
}
