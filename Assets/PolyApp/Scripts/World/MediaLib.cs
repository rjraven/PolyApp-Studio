// [history] Real media for the photo / video props: Documents/PolyApp/Media (+ credits.json).
//  - Image(src): cached Texture2D. CreditLine(src): "Photo: <author>, <license>, Wikimedia Commons" from credits.json.
//  - Video(src): VideoFrames = the clip decoded ONCE by ffmpeg into JPEG frames (30 fps, <= 960 px wide) in
//    Media/.frames/<name>/; Show(frame) loads one = frame-exact for paused preview, scrubbing and export (no VideoPlayer
//    timing). Muted (the clip's audio is never used).
//  - Link route /media (Claude only): GET /media/list · GET /media/commons?<api params> (read-only proxy to the Commons API:
//    file info / license / search) · GET /media/fetch?url=https://upload.wikimedia.org/...&name=x.jpg (download into Media;
//    only upload.wikimedia.org) · POST /media/credits (JSON {file: {author, license, title, source}} merged into credits.json)
//    · GET /media/convert?in=x.webm&out=y.mp4&ss=0&t=20&w=960 (ffmpeg -> H.264 mp4, no audio) · GET /media/b64?in=<project
//    file>&out=name (decode a base64 text file into Media).
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace PolyApp
{
    public class VideoFrames
    {
        public string dir; public int count, width, height; public float fps = 30; public Texture2D tex;
        int shown = -1;
        public void Show(int f)
        {
            if (count <= 0) return;
            f = Mathf.Clamp(f, 0, count - 1);
            if (f == shown) return; shown = f;
            var p = Path.Combine(dir, (f + 1).ToString("00000") + ".jpg");
            try { if (File.Exists(p)) tex.LoadImage(File.ReadAllBytes(p), false); } catch { }
        }
    }

    public static class MediaLib
    {
        public static string Dir => PolyPaths.Media;
        static readonly Dictionary<string, Texture2D> images = new Dictionary<string, Texture2D>();
        static readonly Dictionary<string, VideoFrames> videos = new Dictionary<string, VideoFrames>();
        static Dictionary<string, object> credits; static System.DateTime creditsStamp;

        public static string PathOf(string src) => string.IsNullOrEmpty(src) ? null : Path.Combine(Dir, Path.GetFileName(src));

        public static Texture2D Image(string src)
        {
            var p = PathOf(src); if (p == null || !File.Exists(p)) return null;
            var stamp = File.GetLastWriteTimeUtc(p).Ticks;
            string key = p + "|" + stamp;
            if (images.TryGetValue(key, out var t) && t != null) return t;
            t = new Texture2D(2, 2, TextureFormat.RGBA32, true, false) { name = Path.GetFileName(p), wrapMode = TextureWrapMode.Clamp, anisoLevel = 4 };
            try { t.LoadImage(File.ReadAllBytes(p), false); } catch (System.Exception e) { Debug.LogWarning("PolyApp media: " + e.Message); return null; }
            // keep it a sane size for the GPU (big Commons originals)
            if (t.width > 2048 || t.height > 2048)
            {
                float k = 2048f / Mathf.Max(t.width, t.height);
                var rt = RenderTexture.GetTemporary(Mathf.RoundToInt(t.width * k), Mathf.RoundToInt(t.height * k), 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                Graphics.Blit(t, rt);
                var s = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, true, false) { name = t.name, wrapMode = TextureWrapMode.Clamp, anisoLevel = 4 };
                var a = RenderTexture.active; RenderTexture.active = rt; s.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); s.Apply(true); RenderTexture.active = a;
                RenderTexture.ReleaseTemporary(rt); Object.Destroy(t); t = s;
            }
            t.Apply(true, true);
            images[key] = t;
            return t;
        }

        public static Dictionary<string, object> Credits()
        {
            var p = Path.Combine(Dir, "credits.json");
            if (!File.Exists(p)) return credits = new Dictionary<string, object>();
            var st = File.GetLastWriteTimeUtc(p);
            if (credits != null && st == creditsStamp) return credits;
            creditsStamp = st;
            try { credits = Json.Parse(File.ReadAllText(p)) as Dictionary<string, object> ?? new Dictionary<string, object>(); }
            catch { credits = new Dictionary<string, object>(); }
            return credits;
        }

        public static string CreditLine(string src)
        {
            if (string.IsNullOrEmpty(src)) return null;
            var c = Credits().O(Path.GetFileName(src));
            if (c == null) return null;
            if (c.Has("line")) return c.S("line");
            string a = c.S("author", "unknown"), l = c.S("license", "");
            return $"{a} · {l} · Wikimedia Commons";
        }

        public static VideoFrames Video(string src, out string error)
        {
            error = null;
            var p = PathOf(src);
            if (p == null || !File.Exists(p)) { error = "not found in Documents/PolyApp/Media"; return null; }
            var stamp = File.GetLastWriteTimeUtc(p).Ticks;
            string key = p + "|" + stamp;
            if (videos.TryGetValue(key, out var v)) return v;
            var dir = Path.Combine(Dir, ".frames", Path.GetFileNameWithoutExtension(p) + "_" + (stamp % 1000000007).ToString());
            var done = Path.Combine(dir, "done.txt");
            if (!File.Exists(done))
            {
                if (Ffmpeg.Exe == null) { error = "ffmpeg not found (Export tab > Get ffmpeg)"; return null; }
                Directory.CreateDirectory(dir);
                // at most 60 s of frames, 30 fps, <= 960 px wide
                string args = $"-y -v error -i \"{p}\" -t 60 -vf \"fps=30,scale='min(960,iw)':-2\" -q:v 3 \"{Path.Combine(dir, "%05d.jpg")}\"";
                int code = Ffmpeg.Run(args, out var outp, 180000);
                if (code != 0) { error = "ffmpeg failed: " + outp; return null; }
                File.WriteAllText(done, "ok");
            }
            var files = Directory.GetFiles(dir, "*.jpg");
            v = new VideoFrames { dir = dir, count = files.Length, fps = 30 };
            v.tex = new Texture2D(2, 2, TextureFormat.RGB24, false, false) { name = "video_" + Path.GetFileName(p), wrapMode = TextureWrapMode.Clamp };
            if (v.count > 0) { v.tex.LoadImage(File.ReadAllBytes(Path.Combine(dir, "00001.jpg")), false); v.width = v.tex.width; v.height = v.tex.height; }
            else { error = "no frames decoded"; return null; }
            videos[key] = v;
            return v;
        }

        // ---------------------------------------------------------------- link route (Claude)
        class Runner : MonoBehaviour { }
        static Runner runner;
        static Runner R { get { if (runner == null) { var go = new GameObject("PolyMedia") { hideFlags = HideFlags.HideAndDontSave }; Object.DontDestroyOnLoad(go); runner = go.AddComponent<Runner>(); } return runner; } }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Register() { PolyLink.Routes["/media"] = Route; }

        static object Err(string m) => new Dictionary<string, object> { { "error", m } };

        static object Route(string method, string path, Dictionary<string, string> q, string body)
        {
            string sub = path.Length > 6 ? path.Substring(6) : "";
            switch (sub)
            {
                case "":
                case "/list":
                    {
                        var l = new List<object>();
                        foreach (var f in Directory.GetFiles(Dir)) l.Add(new Dictionary<string, object> { { "name", Path.GetFileName(f) }, { "bytes", new FileInfo(f).Length } });
                        return new Dictionary<string, object> { { "dir", Dir }, { "files", l }, { "credits", Credits() } };
                    }
                case "/commons":
                    {
                        var sb = new System.Text.StringBuilder("https://commons.wikimedia.org/w/api.php?format=json&formatversion=2");
                        foreach (var kv in q) if (kv.Key != "format") sb.Append('&').Append(UnityWebRequest.EscapeURL(kv.Key)).Append('=').Append(UnityWebRequest.EscapeURL(kv.Value));
                        var pending = new PolyLink.Pending();
                        R.StartCoroutine(GetText(sb.ToString(), pending));
                        return pending;
                    }
                case "/fetch":
                    {
                        // allowed hosts: Wikimedia Commons + Minecraft skin textures (skinsmc S3, NameMC)
                        if (!q.TryGetValue("url", out var url) || !(url.StartsWith("https://upload.wikimedia.org/") || url.StartsWith("https://skinsmc.s3.us-east-2.amazonaws.com/") || url.StartsWith("https://s.namemc.com/i/")))
                            return Err("url must be an upload.wikimedia.org, skinsmc S3 or s.namemc.com/i/ file");
                        if (!q.TryGetValue("name", out var name) || string.IsNullOrEmpty(name)) return Err("name required");
                        name = Path.GetFileName(name);
                        string dstDir = Dir;
                        if (q.TryGetValue("to", out var to) && !string.IsNullOrEmpty(to))
                        {
                            // optional project-relative folder (e.g. "ASHEN VILLAGE ANIME/skins")
                            dstDir = Path.GetFullPath(Path.Combine(Ffmpeg.ProjectDir, to));
                            if (!dstDir.StartsWith(Path.GetFullPath(Ffmpeg.ProjectDir))) return Err("to must be inside the project");
                            Directory.CreateDirectory(dstDir);
                        }
                        var pending = new PolyLink.Pending();
                        R.StartCoroutine(Download(url, Path.Combine(dstDir, name), pending));
                        return pending;
                    }
                case "/credits":
                    {
                        if (method != "POST") return Credits();
                        var add = Json.Parse(body ?? "{}") as Dictionary<string, object>;
                        if (add == null) return Err("body must be a JSON object");
                        var cur = new Dictionary<string, object>(Credits());
                        foreach (var kv in add) cur[kv.Key] = kv.Value;
                        File.WriteAllText(Path.Combine(Dir, "credits.json"), Json.Write(cur, true));
                        credits = null;
                        return Credits();
                    }
                case "/convert":
                    {
                        if (!q.TryGetValue("in", out var i) || !q.TryGetValue("out", out var o)) return Err("in, out required");
                        var src = PathOf(i); var dst = PathOf(o);
                        if (!File.Exists(src)) return Err("input not found");
                        string ss = q.TryGetValue("ss", out var a) ? a : "0", tt = q.TryGetValue("t", out var b) ? b : "20", w = q.TryGetValue("w", out var c) ? c : "960";
                        string ext = Path.GetExtension(dst).ToLowerInvariant();
                        string sext = Path.GetExtension(src).ToLowerInvariant();
                        if (ext == ".png" && (sext == ".jpg" || sext == ".jpeg" || sext == ".png"))
                        {
                            // still image -> PNG in Unity (ffmpeg's png writer left no file on this laptop)
                            var tx = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                            if (!tx.LoadImage(File.ReadAllBytes(src))) return Err("could not decode " + i);
                            File.WriteAllBytes(dst, tx.EncodeToPNG()); int w0 = tx.width, h0 = tx.height; Object.Destroy(tx);
                            return new Dictionary<string, object> { { "bytes", new FileInfo(dst).Length }, { "w", w0 }, { "h", h0 } };
                        }
                        if (ext == ".png" || ext == ".jpg")
                        {
                            // image: one frame (also used for contact sheets: &sheet=cols x rows over the clip, every &every s)
                            string vf = $"scale='min({w},iw)':-2";
                            if (q.TryGetValue("sheet", out var sh)) vf = $"fps=1/{(q.TryGetValue("every", out var ev) ? ev : "3")},scale=320:-2,tile={sh}";
                            string a2 = $"-y -v error -ss {ss} -i \"{src}\" -vf \"{vf}\" -frames:v 1 -update 1 \"{dst}\"";
                            int c2 = Ffmpeg.Run(a2, out var o2, 120000);
                            return new Dictionary<string, object> { { "code", c2 }, { "output", o2 }, { "args", a2 }, { "bytes", File.Exists(dst) ? new FileInfo(dst).Length : 0 } };
                        }
                        string args = $"-y -v error -ss {ss} -i \"{src}\" -t {tt} -an -vf \"scale='min({w},iw)':-2,fps=30\" -c:v libx264 -pix_fmt yuv420p -crf 20 -movflags +faststart \"{dst}\"";
                        int code = Ffmpeg.Run(args, out var outp, 300000);
                        return new Dictionary<string, object> { { "code", code }, { "output", outp }, { "bytes", File.Exists(dst) ? new FileInfo(dst).Length : 0 } };
                    }
                case "/ambience":
                    {
                        // rms / peak (dBFS) of every ambience at the default script vol .5 (cue volume .5 * .85), 20 s
                        var r = new Dictionary<string, object>();
                        foreach (var pr in new[] { "sea", "space", "egypt", "expo", "lab", "tavern", "sb_sea", "sb_beach", "sb_storm" })
                        {
                            var s = Ambience.Make(pr, "day", 20f, 1000);
                            double sum = 0; float pk = 0; int i0 = Ambience.Rate; // skip the fade-in
                            for (int i = i0; i < s.Length - i0; i++) { float v = s[i] * 0.425f; sum += v * v; pk = Mathf.Max(pk, Mathf.Abs(v)); }
                            double rms = System.Math.Sqrt(sum / (s.Length - 2 * i0));
                            r[pr] = $"rms {20 * System.Math.Log10(rms + 1e-12):0.0} dBFS, peak {20 * System.Math.Log10(pk + 1e-12):0.0}";
                        }
                        return r;
                    }
                case "/probe":
                    {
                        if (!q.TryGetValue("in", out var i)) return Err("in required");
                        var src = PathOf(i);
                        Ffmpeg.Run($"-hide_banner -i \"{src}\"", out var outp, 20000);
                        return new Dictionary<string, object> { { "output", outp } };
                    }
                case "/b64":
                    {
                        if (!q.TryGetValue("in", out var i) || !q.TryGetValue("out", out var o)) return Err("in, out required");
                        var src = Path.GetFullPath(Path.Combine(Ffmpeg.ProjectDir, i));
                        if (!src.StartsWith(Ffmpeg.ProjectDir)) return Err("in must be a project file");
                        try
                        {
                            var bytes = System.Convert.FromBase64String(File.ReadAllText(src).Trim());
                            File.WriteAllBytes(Path.Combine(Dir, Path.GetFileName(o)), bytes);
                            var t = new Texture2D(2, 2); bool ok = t.LoadImage(bytes); int w = t.width, h = t.height; Object.Destroy(t);
                            return new Dictionary<string, object> { { "bytes", bytes.Length }, { "decodes", ok }, { "w", w }, { "h", h } };
                        }
                        catch (System.Exception e) { return Err(e.Message); }
                    }
            }
            return Err("unknown /media path " + sub);
        }

        static IEnumerator GetText(string url, PolyLink.Pending pending)
        {
            using (var r = UnityWebRequest.Get(url))
            {
                r.SetRequestHeader("User-Agent", "PolyApp/1.0 (personal video tool; media credits lookup)");
                r.timeout = 30;
                yield return r.SendWebRequest();
                if (r.result != UnityWebRequest.Result.Success) pending.Result = Err(r.error + " " + r.downloadHandler?.text);
                else pending.Result = Json.Parse(r.downloadHandler.text);
            }
            pending.Done = true;
        }

        static IEnumerator Download(string url, string dst, PolyLink.Pending pending)
        {
            using (var r = UnityWebRequest.Get(url))
            {
                r.SetRequestHeader("User-Agent", "PolyApp/1.0 (personal video tool; downloads a few Commons files)");
                r.timeout = 300;
                yield return r.SendWebRequest();
                if (r.result != UnityWebRequest.Result.Success) pending.Result = Err(r.error);
                else
                {
                    File.WriteAllBytes(dst, r.downloadHandler.data);
                    pending.Result = new Dictionary<string, object> { { "saved", dst }, { "bytes", r.downloadHandler.data.Length } };
                }
            }
            pending.Done = true;
        }
    }
}
