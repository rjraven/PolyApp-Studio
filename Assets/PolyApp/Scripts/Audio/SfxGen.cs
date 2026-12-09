// [sfx gen] Sound effects made by ElevenLabs "text to sound effects", saved as StreamingAssets/Sfx/<name>_<n>.wav
// (mono 44.1 kHz, the format Sfx.cs plays). For Claude, through the app link:
//   POST /sfx/generate?name=chair_creak&seconds=2.5&loop=0&influence=0.4&variant=0&af=<ffmpeg audio filter>
//        body (or &prompt=) = the description of the sound, in English
//   GET  /sfx/jobs = what was asked in this session and how it went (state running | done | error, file, credits)
// It uses the key saved in the app (Voices tab); the key never leaves the app. It costs ElevenLabs credits: only when the
// user asked for new sounds. A new sound plays after Play mode is restarted (sounds are cached at Play start).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace PolyApp
{
    public static class SfxGen
    {
        static readonly Dictionary<string, Dictionary<string, object>> jobs = new Dictionary<string, Dictionary<string, object>>();
        static object Err(string m) => new Dictionary<string, object> { { "error", m } };

        public static object Link(MonoBehaviour host, string path, Dictionary<string, string> q, string body)
        {
            if (path == "/sfx/jobs")
            {
                var l = new List<object>(); foreach (var j in jobs.Values) l.Add(j);
                return new Dictionary<string, object> { { "jobs", l }, { "folder", Sfx.Dir } };
            }
            if (q == null || !q.TryGetValue("name", out var name) || string.IsNullOrEmpty(name)) return Err("name required (letters, digits, _)");
            name = name.ToLowerInvariant();
            foreach (char c in name) if (!(char.IsLetterOrDigit(c) || c == '_')) return Err("name: letters, digits and _ only");
            string prompt = q.TryGetValue("prompt", out var pq) && !string.IsNullOrEmpty(pq) ? pq : (body ?? "").Trim();
            if (string.IsNullOrEmpty(prompt)) return Err("the description of the sound is required (request body or &prompt=)");
            if (string.IsNullOrEmpty(Voice.ApiKey)) return Err("No ElevenLabs key saved in the app (Voices tab).");
            if (Ffmpeg.Exe == null) return Err("ffmpeg not found (Export tab > Get ffmpeg)");
            float seconds = q.TryGetValue("seconds", out var sq) && float.TryParse(sq, NumberStyles.Float, CultureInfo.InvariantCulture, out var sv) ? Mathf.Clamp(sv, 0.5f, 30f) : 0f;
            float infl = q.TryGetValue("influence", out var iq) && float.TryParse(iq, NumberStyles.Float, CultureInfo.InvariantCulture, out var iv) ? Mathf.Clamp01(iv) : 0.4f;
            bool loop = q.TryGetValue("loop", out var lq) && (lq == "1" || lq == "true");
            int variant = q.TryGetValue("variant", out var vq) && int.TryParse(vq, out var vi) ? Mathf.Clamp(vi, 0, 9) : 0;
            q.TryGetValue("af", out var af);
            string id = name + "_" + variant;
            if (jobs.TryGetValue(id, out var old) && (old["state"] as string) == "running") return Err(id + " is still being made");
            var job = new Dictionary<string, object> { { "name", id }, { "state", "running" }, { "prompt", prompt }, { "seconds", seconds }, { "loop", loop } };
            jobs[id] = job;
            host.StartCoroutine(Run(id, prompt, seconds, infl, loop, af, job));
            return job;
        }

        static string Esc(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s)
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c == '\n' || c == '\r' || c == '\t') sb.Append(' ');
                else sb.Append(c);
            }
            return sb.ToString();
        }

        static IEnumerator Run(string id, string prompt, float seconds, float infl, bool loop, string af, Dictionary<string, object> job)
        {
            var sb = new StringBuilder("{\"text\":\"" + Esc(prompt) + "\"");
            if (seconds > 0) sb.Append(",\"duration_seconds\":" + seconds.ToString("0.##", CultureInfo.InvariantCulture));
            sb.Append(",\"prompt_influence\":" + infl.ToString("0.##", CultureInfo.InvariantCulture));
            if (loop) sb.Append(",\"loop\":true");
            sb.Append("}");
            var req = new UnityWebRequest("https://api.elevenlabs.io/v1/sound-generation?output_format=mp3_44100_128", UnityWebRequest.kHttpVerbPOST)
            {
                uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(sb.ToString())),
                downloadHandler = new DownloadHandlerBuffer(),
                timeout = 180,
            };
            req.SetRequestHeader("Content-Type", "application/json");
            req.SetRequestHeader("xi-api-key", Voice.ApiKey);
            yield return req.SendWebRequest();
            try
            {
                if (req.result != UnityWebRequest.Result.Success)
                {
                    job["state"] = "error";
                    job["error"] = "ElevenLabs error " + req.responseCode + " (" + req.error + "): " + (req.downloadHandler?.text ?? "");
                    yield break;
                }
                string cost = req.GetResponseHeader("character-cost");
                if (!string.IsNullOrEmpty(cost)) job["credits"] = cost;
                string tmp = Path.Combine(Application.temporaryCachePath, "sfxgen_" + id + ".mp3");
                File.WriteAllBytes(tmp, req.downloadHandler.data);
                Directory.CreateDirectory(Sfx.Dir);
                string wav = Path.Combine(Sfx.Dir, id + ".wav");
                string filter = string.IsNullOrEmpty(af) ? "" : " -af \"" + af.Replace("\"", "") + "\"";
                int code = Ffmpeg.Run("-y -v error -i \"" + tmp + "\"" + filter + " -ac 1 -ar 44100 -c:a pcm_s16le \"" + wav + "\"", out var outp, 60000);
                try { File.Delete(tmp); } catch { }
                if (code != 0 || !File.Exists(wav)) { job["state"] = "error"; job["error"] = "ffmpeg failed: " + outp; yield break; }
                job["file"] = "Assets/StreamingAssets/Sfx/" + id + ".wav";
                job["length_s"] = Math.Round((new FileInfo(wav).Length - 44) / 88200.0, 2);
                job["state"] = "done";
                job["note"] = "restart Play mode before using it (sounds are cached at Play start)";
            }
            catch (Exception e) { job["state"] = "error"; job["error"] = e.Message; }
            finally { req.Dispose(); }
        }
    }
}
