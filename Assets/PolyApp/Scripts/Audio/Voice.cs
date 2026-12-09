// ElevenLabs text-to-speech with character timestamps, an on-disk cache, word timings and a loudness envelope for lip sync.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace PolyApp
{
    /// <summary>One word with times relative to the start of its line (seconds).</summary>
    public struct WordTiming
    {
        public string word;
        public float start, end;
        public WordTiming(string word, float start, float end) { this.word = word; this.start = start; this.end = end; }
    }

    /// <summary>A generated (or cached) voice line: raw mono samples + word timings.</summary>
    public class VoiceLine
    {
        public string text, voiceId, model;
        /// <summary>Mono samples, -1..1.</summary>
        public float[] samples;
        public int sampleRate = 44100;
        /// <summary>Word timings relative to line start.</summary>
        public List<WordTiming> words = new List<WordTiming>();

        public float Duration => samples == null || sampleRate <= 0 ? 0f : samples.Length / (float)sampleRate;

        AudioClip _clip;
        /// <summary>AudioClip made from the samples, created lazily.</summary>
        public AudioClip Clip
        {
            get
            {
                if (_clip == null && samples != null && samples.Length > 0)
                {
                    _clip = AudioClip.Create("voice_" + (voiceId ?? "x"), samples.Length, 1, sampleRate, false);
                    _clip.SetData(samples, 0);
                }
                return _clip;
            }
        }

        // ---- loudness envelope (100 Hz) ----
        const float EnvRate = 100f;
        float[] _env;
        float[] _envFor; // samples array the envelope was built from

        /// <summary>0..1 smoothed loudness at tLocal seconds into the line (0 outside the line).</summary>
        public float LoudnessAt(float tLocal)
        {
            if (samples == null || samples.Length == 0) return 0f;
            if (tLocal < 0f || tLocal >= Duration) return 0f;
            if (_env == null || !ReferenceEquals(_envFor, samples)) BuildEnvelope();
            float x = tLocal * EnvRate;
            int i = (int)x;
            if (i >= _env.Length - 1) return _env[_env.Length - 1];
            float f = x - i;
            return _env[i] + (_env[i + 1] - _env[i]) * f;
        }

        /// <summary>Precompute the RMS envelope (30 ms window, 100 Hz), normalised by the 95th percentile and smoothed.</summary>
        public void BuildEnvelope()
        {
            _envFor = samples;
            if (samples == null || samples.Length == 0 || sampleRate <= 0) { _env = new float[1]; return; }
            int n = Mathf.Max(1, Mathf.CeilToInt(samples.Length / (float)sampleRate * EnvRate));
            var rms = new float[n];
            int half = Mathf.Max(1, Mathf.RoundToInt(0.015f * sampleRate));
            for (int k = 0; k < n; k++)
            {
                int c = Mathf.RoundToInt(k / EnvRate * sampleRate);
                int a = Math.Max(0, c - half), b = Math.Min(samples.Length, c + half);
                double s = 0;
                for (int j = a; j < b; j++) s += samples[j] * (double)samples[j];
                rms[k] = b > a ? (float)Math.Sqrt(s / (b - a)) : 0f;
            }
            // 95th percentile normaliser
            var sorted = (float[])rms.Clone();
            Array.Sort(sorted);
            float p95 = sorted[Mathf.Clamp(Mathf.FloorToInt(0.95f * (n - 1)), 0, n - 1)];
            if (p95 < 1e-4f) p95 = sorted[n - 1];
            if (p95 < 1e-6f) p95 = 1f;
            const float gate = 0.06f; // below this (after normalising) counts as silence
            for (int k = 0; k < n; k++)
            {
                float v = rms[k] / p95;
                v = (v - gate) / (1f - gate);
                rms[k] = Mathf.Clamp01(v);
            }
            // zero-phase smoothing: forward then backward one-pole (~25 ms)
            const float a1 = 0.55f;
            for (int k = 1; k < n; k++) rms[k] = rms[k - 1] + (rms[k] - rms[k - 1]) * a1;
            for (int k = n - 2; k >= 0; k--) rms[k] = rms[k + 1] + (rms[k] - rms[k + 1]) * a1;
            for (int k = 0; k < n; k++) rms[k] = Mathf.Clamp01(rms[k]);
            _env = rms;
        }
    }

    /// <summary>ElevenLabs voice generation + cache.</summary>
    public static class Voice
    {
        const string KeyPref = "polyapp.elevenlabs.key";
        const string ModelPref = "polyapp.elevenlabs.model";
        const string DefaultModel = "eleven_v4";   // like Polybox: Eleven v4 only
        const int PcmRate = 44100;

        public static string ApiKey
        {
            get => PlayerPrefs.GetString(KeyPref, "");
            set { PlayerPrefs.SetString(KeyPref, value ?? ""); PlayerPrefs.Save(); }
        }

        /// <summary>Always Eleven v4 (same as Polybox). Setting it is ignored.</summary>
        public static string Model { get => DefaultModel; set { } }

        // Eleven v4 settings, Polybox defaults: stability .45, similarity .8 (no style / speed)
        public static float Stability
        {
            get => PlayerPrefs.GetFloat("polyapp.v4.stability", 0.45f);
            set { PlayerPrefs.SetFloat("polyapp.v4.stability", Mathf.Clamp01(value)); PlayerPrefs.Save(); }
        }
        public static float Similarity
        {
            get => PlayerPrefs.GetFloat("polyapp.v4.similarity", 0.8f);
            set { PlayerPrefs.SetFloat("polyapp.v4.similarity", Mathf.Clamp01(value)); PlayerPrefs.Save(); }
        }
        public static void ResetDefaults() { Stability = 0.45f; Similarity = 0.8f; Silence.ResetDefaults(); }
        static string SettingsTag => Stability.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "/" + Similarity.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

        // ---------------- cache ----------------
        static string CacheKey(string model, string voiceId, string text)
        {
            using (var sha = SHA1.Create())
            {
                var h = sha.ComputeHash(Encoding.UTF8.GetBytes((model ?? "") + "|" + (voiceId ?? "") + "|" + (text ?? "")));
                var sb = new StringBuilder(h.Length * 2);
                foreach (var b in h) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        static string CacheBase(string text, string voiceId) => Path.Combine(PolyPaths.VoiceCache, CacheKey(Model + "|" + SettingsTag, voiceId, text));

        /// <summary>True while "Make new takes" runs: saved takes are ignored and replaced (the new take overwrites the cache).</summary>
        public static bool Fresh;

        public static bool TryGetCached(string text, string voiceId, out VoiceLine line)
        {
            line = null;
            if (Fresh) return false;
            try
            {
                string b = CacheBase(text, voiceId);
                string pcm = b + ".pcm", js = b + ".json";
                if (!File.Exists(pcm) || !File.Exists(js)) return false;
                var meta = Json.Parse(File.ReadAllText(js)) as Dictionary<string, object>;
                if (meta == null) return false;
                var l = new VoiceLine
                {
                    text = text,
                    voiceId = voiceId,
                    model = Model,
                    sampleRate = meta.I("rate", PcmRate),
                    samples = Pcm16ToFloats(File.ReadAllBytes(pcm)),
                };
                var ws = meta.L("words");
                if (ws != null)
                    foreach (var o in ws)
                        if (o is Dictionary<string, object> w)
                            l.words.Add(new WordTiming(w.S("word", ""), w.F("start"), w.F("end")));
                line = Silence.Apply(l, meta.Get("edges_only") is bool eo && eo);   // [keep lines] a line cut from a dialogue take keeps its own pauses
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Voice] cache read failed: " + e.Message);
                return false;
            }
        }

        /// <summary>[keep lines 2026-11-25] Saves a line that came from a dialogue take into the per-line cache (free, no API
        /// call), so it survives when OTHER lines of its take are rewritten: the whole-take key no longer matches, the line's own
        /// key still does (RestoreVoices falls back to it). Read back with edge trimming only, like the take it came from.</summary>
        public static void KeepLine(VoiceLine line)
        {
            if (line == null || line.samples == null || string.IsNullOrEmpty(line.text)) return;
            WriteCache(line, FloatsToPcm16(line.samples), true);
        }

        static void WriteCache(VoiceLine line, byte[] pcm, bool edgesOnly = false)
        {
            try
            {
                string b = CacheBase(line.text, line.voiceId);
                File.WriteAllBytes(b + ".pcm", pcm);
                var words = new List<object>();
                foreach (var w in line.words)
                    words.Add(new Dictionary<string, object> { { "word", w.word }, { "start", (double)w.start }, { "end", (double)w.end } });
                var meta = new Dictionary<string, object>
                {
                    { "text", line.text }, { "voiceId", line.voiceId }, { "model", line.model },
                    { "rate", line.sampleRate }, { "words", words },
                };
                if (edgesOnly) meta["edges_only"] = true;
                File.WriteAllText(b + ".json", Json.Write(meta));
            }
            catch (Exception e) { Debug.LogWarning("[Voice] cache write failed: " + e.Message); }
        }

        static byte[] FloatsToPcm16(float[] f)
        {
            var b = new byte[f.Length * 2];
            for (int i = 0; i < f.Length; i++)
            {
                short v = (short)Mathf.Clamp(Mathf.RoundToInt(f[i] * 32767f), -32768, 32767);
                b[2 * i] = (byte)(v & 0xff); b[2 * i + 1] = (byte)((v >> 8) & 0xff);
            }
            return b;
        }

        static float[] Pcm16ToFloats(byte[] b)
        {
            int n = b.Length / 2;
            var s = new float[n];
            for (int i = 0; i < n; i++) s[i] = (short)(b[2 * i] | (b[2 * i + 1] << 8)) / 32768f;
            return s;
        }

        // ---------------- generate ----------------
        public static IEnumerator Generate(string text, string voiceId, Action<VoiceLine, string> done)
        {
            if (string.IsNullOrWhiteSpace(text)) { done?.Invoke(null, "Empty text"); yield break; }
            if (string.IsNullOrEmpty(voiceId)) { done?.Invoke(null, "No voice id"); yield break; }
            if (TryGetCached(text, voiceId, out var cached)) { done?.Invoke(cached, null); yield break; }
            string key = ApiKey;
            if (string.IsNullOrEmpty(key)) { done?.Invoke(null, "No ElevenLabs API key set"); yield break; }

            string model = Model;
            string url = "https://api.elevenlabs.io/v1/text-to-speech/" + UnityWebRequest.EscapeURL(voiceId) +
                         "/with-timestamps?output_format=mp3_44100_128"; // MP3 like Polybox: PCM output needs the Pro tier
            var body = new Dictionary<string, object>
            {
                { "text", text },
                { "model_id", model },
                { "voice_settings", new Dictionary<string, object> { { "stability", (double)Stability }, { "similarity_boost", (double)Similarity } } },
            };
            var req = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST)
            {
                uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(Json.Write(body, false))),
                downloadHandler = new DownloadHandlerBuffer(),
                timeout = 120,
            };
            req.SetRequestHeader("Content-Type", "application/json");
            req.SetRequestHeader("Accept", "application/json");
            req.SetRequestHeader("xi-api-key", key);

            yield return req.SendWebRequest();

            VoiceLine line = null;
            string err = null;
            byte[] mp3 = null;
            List<WordTiming> words = null;
            try
            {
                if (req.result != UnityWebRequest.Result.Success)
                {
                    err = "ElevenLabs error " + req.responseCode + " (" + req.error + "): " + (req.downloadHandler?.text ?? "");
                }
                else
                {
                    var resp = Json.Parse(req.downloadHandler.text) as Dictionary<string, object>;
                    string b64 = resp.S("audio_base64");
                    if (string.IsNullOrEmpty(b64)) err = "ElevenLabs response had no audio";
                    else
                    {
                        mp3 = Convert.FromBase64String(b64);
                        words = WordsFromAlignment(resp.O("alignment") ?? resp.O("normalized_alignment"));
                        if (words.Count == 0) words = EstimateWords(text);
                    }
                }
            }
            catch (Exception e) { err = "ElevenLabs response could not be read: " + e.Message; }
            finally { req.Dispose(); }

            if (err == null && mp3 != null)
            {
                // decode the MP3 with Unity (write it next to the cache, load it as a decompressed AudioClip)
                string tmp = CacheBase(text, voiceId) + ".mp3";
                AudioClip clip = null; string derr = null;
                try { File.WriteAllBytes(tmp, mp3); } catch (Exception e) { derr = e.Message; }
                if (derr == null) yield return AudioMix.LoadClip(tmp, (c, e) => { clip = c; derr = e; });
                if (clip == null) err = "Could not decode the voice MP3: " + (derr ?? "unknown error");
                else
                {
                    try
                    {
                        int ch = Mathf.Max(1, clip.channels), n = clip.samples;
                        var data = new float[n * ch];
                        clip.GetData(data, 0);
                        var mono = new float[n];
                        for (int i = 0; i < n; i++) { float acc = 0; for (int c = 0; c < ch; c++) acc += data[i * ch + c]; mono[i] = acc / ch; }
                        line = new VoiceLine { text = text, voiceId = voiceId, model = model, sampleRate = clip.frequency, samples = mono };
                        line.words = words;
                        WriteCache(line, FloatsToPcm16(mono));   // the cache keeps the raw (untrimmed) take
                        line = Silence.Apply(line);               // auto cut: trim pauses (captions follow)
                    }
                    catch (Exception e) { err = "Could not read the decoded voice: " + e.Message; line = null; }
                    finally { UnityEngine.Object.Destroy(clip); }
                }
            }

            done?.Invoke(line, err);
        }

        static List<WordTiming> WordsFromAlignment(Dictionary<string, object> al)
        {
            var words = new List<WordTiming>();
            if (al == null) return words;
            var chars = al.L("characters");
            var st = JsonExt.Floats(al.Get("character_start_times_seconds"));
            var en = JsonExt.Floats(al.Get("character_end_times_seconds"));
            if (chars == null || st == null || en == null) return words;
            int n = Math.Min(chars.Count, Math.Min(st.Length, en.Length));
            var sb = new StringBuilder();
            float ws = 0, we = 0;
            for (int i = 0; i < n; i++)
            {
                string c = chars[i] as string ?? "";
                bool space = c.Length == 0 || string.IsNullOrWhiteSpace(c);
                if (space)
                {
                    if (sb.Length > 0) { words.Add(new WordTiming(sb.ToString(), ws, we)); sb.Clear(); }
                    continue;
                }
                if (sb.Length == 0) ws = st[i];
                sb.Append(c);
                we = Mathf.Max(en[i], ws);
            }
            if (sb.Length > 0) words.Add(new WordTiming(sb.ToString(), ws, we));
            return words;
        }

        // ---------------- "Full tone" (Polybox's default): the whole conversation in ONE take ----------------
        // Port of Polybox 10_app.js voiceFullTone + main.js eleven:dialogue: ElevenLabs Text to Dialogue with every line
        // (and every voice) in order, so each line is read with the context of the whole script (emotion, reactions,
        // rhythm). The recording is cut back into one clip per line at the quietest point between neighbouring lines;
        // only the silence before / after each clip is trimmed (a take keeps its own pauses, laughs, breaths).
        // Chunks of <= 1000 characters / 10 voices (timestamps drift on longer takes); a refused chunk is halved;
        // a line whose cut is clearly wrong (< 4 or > 40 chars/s) is voiced alone.
        const int DlgMaxChars = 1000;

        /// <summary>[voice parts] Chunks never cross a voice part: each part (index group from ScriptModel.VoiceParts) is its
        /// own take(s) with its own cache entries, so re-recording one part leaves the others' saved takes valid.
        /// parts == null = the whole script is one part.</summary>
        static List<List<int>> DlgChunks(List<(string text, string voiceId)> items, List<List<int>> parts)
        {
            if (parts == null) return DlgChunks(items);
            var all = new List<List<int>>();
            foreach (var p in parts)
            {
                var sub = new List<(string, string)>(); foreach (int k in p) sub.Add(items[k]);
                foreach (var ch in DlgChunks(sub)) { var m = new List<int>(); foreach (int j in ch) m.Add(p[j]); all.Add(m); }
            }
            return all;
        }

        static List<List<int>> DlgChunks(List<(string text, string voiceId)> items)
        {
            var chunks = new List<List<int>>(); var cur = new List<int>(); int chars = 0; var vset = new HashSet<string>();
            for (int i = 0; i < items.Count; i++)
            {
                var nv = new HashSet<string>(vset) { items[i].voiceId };
                if (cur.Count > 0 && (chars + items[i].text.Length > DlgMaxChars || nv.Count > 10)) { chunks.Add(cur); cur = new List<int>(); chars = 0; vset.Clear(); }
                cur.Add(i); chars += items[i].text.Length; vset.Add(items[i].voiceId);
            }
            if (cur.Count > 0) chunks.Add(cur);
            return chunks;
        }

        /// <summary>Saved whole-script takes (free, no API call): fills res[i] for every line whose take is on disk.
        /// Used when a script loads, so a restart brings back the dialogue take, not old single-line takes.</summary>
        // ---------------- cache housekeeping ----------------
        /// <summary>The cache files (without extension) a script's voices use: its whole-script take(s) and the single-line
        /// takes of every line (fallback), at the CURRENT voice settings.</summary>
        public static HashSet<string> KeepBases(List<(string text, string voiceId)> items, List<List<int>> parts = null)
        {
            var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (items == null || items.Count == 0) return keep;
            foreach (var part in DlgChunks(items, parts))
            {
                var inputs = new List<(string, string)>(); foreach (int k in part) inputs.Add((items[k].text.Trim(), items[k].voiceId));
                keep.Add(Path.GetFullPath(DlgBase(inputs)));
                // a chunk ElevenLabs refused is recorded as halves: keep those too
                if (part.Count > 1) { int h = (part.Count + 1) / 2; keep.Add(Path.GetFullPath(DlgBase(inputs.GetRange(0, h)))); keep.Add(Path.GetFullPath(DlgBase(inputs.GetRange(h, inputs.Count - h)))); }
            }
            foreach (var it in items) keep.Add(Path.GetFullPath(CacheBase(it.text, it.voiceId)));
            return keep;
        }

        /// <summary>Deletes cached takes no saved script uses and that are older than maxAgeDays (0 = any age).
        /// Returns (takes removed, bytes freed). Only touches files inside Documents/PolyApp/VoiceCache.</summary>
        public static (int takes, long bytes) CleanCache(HashSet<string> keep, double maxAgeDays)
        {
            int takes = 0; long bytes = 0;
            try
            {
                string dir = PolyPaths.VoiceCache; if (!Directory.Exists(dir)) return (0, 0);
                var groups = new Dictionary<string, List<FileInfo>>(StringComparer.OrdinalIgnoreCase);
                foreach (var f in new DirectoryInfo(dir).GetFiles())
                {
                    string ext = f.Extension.ToLowerInvariant(); if (ext != ".pcm" && ext != ".json" && ext != ".mp3") continue;
                    string b = Path.Combine(f.DirectoryName, Path.GetFileNameWithoutExtension(f.Name));
                    if (!groups.TryGetValue(b, out var l)) groups[b] = l = new List<FileInfo>(); l.Add(f);
                }
                var now = DateTime.UtcNow;
                foreach (var kv in groups)
                {
                    if (keep != null && keep.Contains(Path.GetFullPath(kv.Key))) continue;
                    DateTime newest = DateTime.MinValue; foreach (var f in kv.Value) if (f.LastWriteTimeUtc > newest) newest = f.LastWriteTimeUtc;
                    if ((now - newest).TotalDays < maxAgeDays) continue;
                    foreach (var f in kv.Value) { try { long sz = f.Length; f.Delete(); bytes += sz; } catch (Exception e) { Debug.LogWarning("[Voice] cache delete: " + e.Message); } }
                    takes++;
                }
            }
            catch (Exception e) { Debug.LogWarning("[Voice] cache clean: " + e.Message); }
            return (takes, bytes);
        }

        public static VoiceLine[] TryLoadDialogue(List<(string text, string voiceId)> items, List<List<int>> parts = null)
        {
            var res = new VoiceLine[items.Count];
            if (Fresh || items.Count == 0) return res;
            foreach (var part in DlgChunks(items, parts))
            {
                var inputs = new List<(string, string)>(); foreach (int k in part) inputs.Add((items[k].text.Trim(), items[k].voiceId));
                if (!ReadDlgCache(inputs, out var mono, out int rate, out var info)) continue;
                List<VoiceLine> got;
                try { got = CutDialogue(mono, rate, info, inputs); } catch (Exception e) { Debug.LogWarning("[Voice] dialogue cut: " + e.Message); continue; }
                for (int k = 0; k < part.Count; k++) res[part[k]] = got[k];
            }
            return res;
        }

        static string DlgBase(List<(string text, string voiceId)> inputs)
        {
            var sbKey = new StringBuilder("DLG");
            foreach (var x in inputs) sbKey.Append('|').Append(x.voiceId).Append(':').Append(x.text);
            return CacheBase(sbKey.ToString(), "dialogue");
        }

        static bool ReadDlgCache(List<(string text, string voiceId)> inputs, out float[] mono, out int rate, out Dictionary<string, object> info)
        {
            mono = null; rate = PcmRate; info = null;
            string b = DlgBase(inputs);
            try
            {
                if (!File.Exists(b + ".pcm") || !File.Exists(b + ".json")) return false;
                info = Json.Parse(File.ReadAllText(b + ".json")) as Dictionary<string, object>;
                if (info == null) return false;
                mono = Pcm16ToFloats(File.ReadAllBytes(b + ".pcm")); rate = info.I("rate", PcmRate);
                return true;
            }
            catch (Exception e) { Debug.LogWarning("[Voice] dialogue cache: " + e.Message); mono = null; return false; }
        }

        public static IEnumerator GenerateDialogue(List<(string text, string voiceId)> items, Action<List<VoiceLine>, string> done, List<List<int>> parts = null)
        {
            var res = new VoiceLine[items.Count];
            var queue = new List<List<int>>(DlgChunks(items, parts));
            while (queue.Count > 0)
            {
                var part = queue[0]; queue.RemoveAt(0);
                string err = null; int status = 0; List<VoiceLine> got = null;
                var inputs = new List<(string, string)>(); foreach (int k in part) inputs.Add((items[k].text.Trim(), items[k].voiceId));
                yield return DialogueChunk(inputs, (g, e, st) => { got = g; err = e; status = st; });
                if (err != null)
                {
                    if (part.Count > 1 && (status == 422 || status == 400 || err.IndexOf("length", StringComparison.OrdinalIgnoreCase) >= 0 || err.IndexOf("characters", StringComparison.OrdinalIgnoreCase) >= 0))
                    { int h = (part.Count + 1) / 2; queue.Insert(0, part.GetRange(h, part.Count - h)); queue.Insert(0, part.GetRange(0, h)); continue; }
                    done?.Invoke(null, err); yield break;
                }
                for (int k = 0; k < part.Count; k++)
                {
                    var line = got[k];
                    if (line == null)
                    {   // cut clearly wrong: this line alone
                        string e1 = null; VoiceLine one = null;
                        yield return Generate(items[part[k]].text, items[part[k]].voiceId, (v, e) => { one = v; e1 = e; });
                        if (e1 != null) { done?.Invoke(null, e1); yield break; }
                        line = one;
                    }
                    res[part[k]] = line;
                }
            }
            done?.Invoke(new List<VoiceLine>(res), null);
        }

        static IEnumerator DialogueChunk(List<(string text, string voiceId)> inputs, Action<List<VoiceLine>, string, int> done)
        {
            string b = DlgBase(inputs);
            float[] mono = null; int rate = PcmRate; Dictionary<string, object> info = null;
            if (Fresh || !ReadDlgCache(inputs, out mono, out rate, out info)) { mono = null; info = null; rate = PcmRate; }
            if (mono == null)
            {
                string key = ApiKey;
                if (string.IsNullOrEmpty(key)) { done?.Invoke(null, "No ElevenLabs API key set", 0); yield break; }
                var inl = new List<object>();
                foreach (var x in inputs) inl.Add(new Dictionary<string, object> { { "text", x.text }, { "voice_id", x.voiceId } });
                // Polybox voiceSettings(s, model, dialogue = true): { stability, similarity }
                var body = new Dictionary<string, object>
                {
                    { "inputs", inl }, { "model_id", Model },
                    { "settings", new Dictionary<string, object> { { "stability", (double)Stability }, { "similarity", (double)Similarity } } },
                };
                var req = new UnityWebRequest("https://api.elevenlabs.io/v1/text-to-dialogue/with-timestamps?output_format=mp3_44100_128", UnityWebRequest.kHttpVerbPOST)
                {
                    uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(Json.Write(body, false))),
                    downloadHandler = new DownloadHandlerBuffer(), timeout = 300,
                };
                req.SetRequestHeader("Content-Type", "application/json"); req.SetRequestHeader("Accept", "application/json"); req.SetRequestHeader("xi-api-key", key);
                yield return req.SendWebRequest();
                byte[] mp3 = null; string err = null; int status = (int)req.responseCode;
                try
                {
                    if (req.result != UnityWebRequest.Result.Success) err = "ElevenLabs error " + req.responseCode + " (" + req.error + "): " + (req.downloadHandler?.text ?? "");
                    else
                    {
                        var j = Json.Parse(req.downloadHandler.text) as Dictionary<string, object>;
                        mp3 = Convert.FromBase64String(j.S("audio_base64"));
                        info = new Dictionary<string, object> { { "segments", j.Get("voice_segments") ?? new List<object>() }, { "alignment", j.Get("alignment") ?? j.Get("normalized_alignment") } };
                    }
                }
                catch (Exception e) { err = "ElevenLabs response could not be read: " + e.Message; }
                finally { req.Dispose(); }
                if (err != null) { done?.Invoke(null, err, status); yield break; }
                AudioClip clip = null; string derr = null;
                try { File.WriteAllBytes(b + ".mp3", mp3); } catch (Exception e) { derr = e.Message; }
                if (derr == null) yield return AudioMix.LoadClip(b + ".mp3", (c, e) => { clip = c; derr = e; });
                if (clip == null) { done?.Invoke(null, "Could not decode the voice MP3: " + derr, 0); yield break; }
                int chn = Mathf.Max(1, clip.channels), n = clip.samples; var data = new float[n * chn]; clip.GetData(data, 0);
                mono = new float[n]; for (int i = 0; i < n; i++) { float acc = 0; for (int c = 0; c < chn; c++) acc += data[i * chn + c]; mono[i] = acc / chn; }
                rate = clip.frequency; UnityEngine.Object.Destroy(clip);
                info["rate"] = rate;
                try { File.WriteAllBytes(b + ".pcm", FloatsToPcm16(mono)); File.WriteAllText(b + ".json", Json.Write(info, false)); }
                catch (Exception e) { Debug.LogWarning("[Voice] dialogue cache write: " + e.Message); }
            }
            done?.Invoke(CutDialogue(mono, rate, info, inputs), null, 200);
        }

        struct Span { public float s0, s1; public int c0, c1; public bool ok; }

        static List<VoiceLine> CutDialogue(float[] full, int sr, Dictionary<string, object> info, List<(string text, string voiceId)> inputs)
        {
            int n = inputs.Count; float dur = full.Length / (float)sr;
            var al = info.O("alignment"); var chars = al?.L("characters");
            var st = al != null ? JsonExt.Floats(al.Get("character_start_times_seconds")) : null;
            var en = al != null ? JsonExt.Floats(al.Get("character_end_times_seconds")) : null;
            var spans = new Span[n];
            var segs = info.L("segments");
            if (segs != null)
                foreach (var o in segs)
                {
                    if (!(o is Dictionary<string, object> g)) continue;
                    int j = g.I("dialogue_input_index", -1); if (j < 0 || j >= n) continue;
                    float a = g.F("start_time_seconds"), z = g.F("end_time_seconds"); int ca = g.I("character_start_index"), cz = g.I("character_end_index");
                    if (!spans[j].ok) spans[j] = new Span { s0 = a, s1 = z, c0 = ca, c1 = cz, ok = true };
                    else { spans[j].s0 = Mathf.Min(spans[j].s0, a); spans[j].s1 = Mathf.Max(spans[j].s1, z); spans[j].c0 = Math.Min(spans[j].c0, ca); spans[j].c1 = Math.Max(spans[j].c1, cz); }
                }
            float Quietest(float t0, float t1)
            {
                if (t1 - t0 < 0.03f) return (t0 + t1) * 0.5f;
                int win = Mathf.Max(1, sr / 100); float best = (t0 + t1) * 0.5f; double bestE = double.MaxValue;
                for (float t = t0; t + 0.01f <= t1; t += 0.005f)
                {
                    int a = Mathf.FloorToInt(t * sr); double e = 0;
                    for (int i = a; i < a + win && i < full.Length; i++) e += full[i] * full[i];
                    float centre = Mathf.Abs(t + 0.005f - (t0 + t1) * 0.5f) / Mathf.Max(0.01f, t1 - t0); e *= 1 + centre * 0.3f;
                    if (e < bestE) { bestE = e; best = t + 0.005f; }
                }
                return best;
            }
            // first / last REAL word of a span (skips [tags] and punctuation), like Polybox spokenEdges
            bool Edges(Span sp, out float ws, out float we)
            {
                ws = we = 0; if (chars == null || st == null || en == null) return false; int tag = 0; bool any = false;
                int lim = Math.Min(sp.c1, Math.Min(chars.Count, Math.Min(st.Length, en.Length)));
                for (int i = sp.c0; i < lim; i++)
                {
                    string ch = chars[i] as string ?? ""; if (ch.Trim().Length == 0) continue;
                    if (ch == "[") { tag = 1; continue; } if (tag == 1) { if (ch == "]") tag = 0; continue; }
                    if (char.IsPunctuation(ch[0]) || char.IsSymbol(ch[0])) continue;
                    if (!any) { ws = st[i]; any = true; } we = en[i];
                }
                return any;
            }
            // the first real silence (>= 40 ms under -42 dB) after the last word of the first line and before the first
            // word of the next: ElevenLabs' character / segment times end too early on drawn-out endings ("distance" ->
            // "...nceee" still sounding 0.2 s after its end time, and the next line's [tag] "starts" inside it), so a cut
            // placed by the timestamps alone chopped the ending onto the next line. Measured on moon_tides: cut was at
            // 7.855 s (rms 38 / 1000, mid-"nce"), the real gap is 7.95-8.38 s.
            // [cut fix 2026-11-07] the LONGEST quiet run in the gap, not the first one: the stop before "-cked" in "locked" is a
            // 60 ms silence too, and the first-run rule cut "It's lo | cked" (Vault 7 Part 1: real gap 3.64-3.77 s, cut was 3.28 s).
            // A breath / laugh that opens the next line ("[nervous laugh] I assure you") stays with that next line.
            float FirstSilence(float t0, float t1)
            {
                const float thr = 0.008f, step = 0.005f, need = 0.04f; int win = Mathf.Max(1, sr / 100);
                float runStart = -1, bestA = -1, bestLen = 0;
                void Close(float t) { float L = t - runStart; if (L >= need && L >= bestLen) { bestLen = L; bestA = runStart; } runStart = -1; }
                for (float t = t0; t + 0.01f <= t1; t += step)
                {
                    int a = Mathf.FloorToInt(t * sr); double e = 0; int c = 0;
                    for (int i = a; i < a + win && i < full.Length; i++) { e += full[i] * full[i]; c++; }
                    bool quiet = c > 0 && Math.Sqrt(e / c) < thr;
                    if (quiet) { if (runStart < 0) runStart = t; }
                    else if (runStart >= 0) Close(t);
                }
                if (runStart >= 0) Close(t1);
                return bestA < 0 ? -1 : bestA + Mathf.Min(bestLen * 0.5f, 0.12f);
            }
            var cuts = new float?[n + 1];
            for (int j = 1; j < n; j++)
            {
                var p = spans[j - 1]; var q = spans[j]; if (!p.ok || !q.ok) continue;
                float g0 = Mathf.Min(p.s1, q.s0), g1 = Mathf.Max(p.s1, q.s0);
                if (Edges(p, out _, out float pe) && Edges(q, out float qs, out _) && qs > pe + 0.06f)
                {
                    float c = FirstSilence(pe + 0.02f, qs - 0.03f);
                    cuts[j] = c >= 0 ? c : Quietest(pe + 0.02f, qs - 0.03f);
                }
                else cuts[j] = Quietest(Mathf.Max(p.s0 + 0.05f, g0 - 0.05f), Mathf.Min(q.s1 - 0.05f, g1 + 0.02f));
            }
            var outL = new List<VoiceLine>();
            for (int j = 0; j < n; j++)
            {
                var sp = spans[j]; if (!sp.ok) { outL.Add(null); continue; }
                float a = j > 0 && cuts[j].HasValue ? cuts[j].Value : Mathf.Max(0, sp.s0 - 0.15f);
                float z = j < n - 1 && cuts[j + 1].HasValue ? cuts[j + 1].Value : Mathf.Min(dur, sp.s1 + 0.25f);
                z = Mathf.Max(z, a + 0.05f);
                string text = inputs[j].text;
                if (text.Length > 8) { float cps = text.Length / (z - a); if (cps > 40 || cps < 4) { outL.Add(null); continue; } }
                int ia = Mathf.Clamp(Mathf.RoundToInt(a * sr), 0, full.Length), iz = Mathf.Clamp(Mathf.RoundToInt(z * sr), ia, full.Length);
                var seg = new float[iz - ia]; Array.Copy(full, ia, seg, 0, seg.Length);
                int f = Mathf.Min(seg.Length / 2, Mathf.RoundToInt(0.006f * sr));
                for (int q = 0; q < f; q++) { float gg = q / (float)f; seg[q] *= gg; seg[seg.Length - 1 - q] *= gg; }
                var line = new VoiceLine { text = text, voiceId = inputs[j].voiceId, model = Model, sampleRate = sr, samples = seg };
                // words from the character times (skip [tags])
                if (chars != null && st != null && en != null)
                {
                    var sb = new StringBuilder(); float ws = 0, we = 0; int tag = 0;
                    for (int i = sp.c0; i < Math.Min(sp.c1, Math.Min(chars.Count, Math.Min(st.Length, en.Length))); i++)
                    {
                        string ch = chars[i] as string ?? "";
                        if (ch == "[") { tag = 1; } if (tag == 1) { if (ch == "]") tag = 0; continue; }
                        if (ch.Trim().Length == 0) { if (sb.Length > 0) { line.words.Add(new WordTiming(sb.ToString(), Mathf.Max(0, ws - a), Mathf.Max(0, we - a))); sb.Clear(); } continue; }
                        if (sb.Length == 0) ws = st[i];
                        sb.Append(ch); we = Mathf.Max(en[i], ws);
                    }
                    if (sb.Length > 0) line.words.Add(new WordTiming(sb.ToString(), Mathf.Max(0, ws - a), Mathf.Max(0, we - a)));
                }
                if (line.words.Count == 0) line.words = EstimateWords(text);
                outL.Add(Silence.Apply(line, true)); // edges only: the take keeps its own pauses and breaths
            }
            return outL;
        }

        // ---------------- voices ----------------
        public static IEnumerator ListVoices(Action<List<(string id, string name)>, string> done)
        {
            string key = ApiKey;
            if (string.IsNullOrEmpty(key)) { done?.Invoke(null, "No ElevenLabs API key set"); yield break; }
            var req = UnityWebRequest.Get("https://api.elevenlabs.io/v1/voices");
            req.timeout = 30;
            req.SetRequestHeader("xi-api-key", key);
            req.SetRequestHeader("Accept", "application/json");
            yield return req.SendWebRequest();

            List<(string id, string name)> list = null;
            string err = null;
            try
            {
                if (req.result != UnityWebRequest.Result.Success)
                    err = "ElevenLabs error " + req.responseCode + " (" + req.error + "): " + (req.downloadHandler?.text ?? "");
                else
                {
                    list = new List<(string id, string name)>();
                    var resp = Json.Parse(req.downloadHandler.text) as Dictionary<string, object>;
                    var vs = resp.L("voices");
                    if (vs != null)
                        foreach (var o in vs)
                            if (o is Dictionary<string, object> v)
                            {
                                string id = v.S("voice_id");
                                if (!string.IsNullOrEmpty(id)) list.Add((id, v.S("name", id)));
                            }
                }
            }
            catch (Exception e) { err = "Voice list could not be read: " + e.Message; list = null; }
            finally { req.Dispose(); }
            done?.Invoke(list, err);
        }

        // ---------------- estimate ----------------
        /// <summary>Timings without audio: 0.36 s per word, +0.25 s after commas, +0.4 s after . ! ?</summary>
        public static List<WordTiming> EstimateWords(string text)
        {
            var r = new List<WordTiming>();
            if (string.IsNullOrWhiteSpace(text)) return r;
            text = System.Text.RegularExpressions.Regex.Replace(text, @"\[[^\]]*\]", " "); // ElevenLabs audio tags ([excited], [laughs]) are spoken as delivery, never shown
            var parts = text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            float t = 0;
            foreach (var w in parts)
            {
                r.Add(new WordTiming(w, t, t + 0.36f));
                t += 0.36f;
                string tw = w.TrimEnd('"', '\'', ')', ']', '”', '’');
                char last = tw.Length > 0 ? tw[tw.Length - 1] : ' ';
                if (last == ',' || last == ';' || last == ':') t += 0.25f;
                else if (last == '.' || last == '!' || last == '?' || last == '…') t += 0.4f;
            }
            return r;
        }
    }

    /// <summary>Auto cut, same as Polybox ("Remove Silence From Audio", Super Strict): any quiet run below Db that is longer
    /// than MinSil is cut down to Keep seconds on each side of the speech; word timings are remapped so captions stay exact.</summary>
    public static class Silence
    {
        public static bool On { get => PlayerPrefs.GetInt("polyapp.sil.on", 1) == 1; set { PlayerPrefs.SetInt("polyapp.sil.on", value ? 1 : 0); PlayerPrefs.Save(); } }
        public static float Keep { get => PlayerPrefs.GetFloat("polyapp.sil.keep", 0.05f); set { PlayerPrefs.SetFloat("polyapp.sil.keep", Mathf.Max(0, value)); PlayerPrefs.Save(); } }
        public static float Db { get => PlayerPrefs.GetFloat("polyapp.sil.db", -45f); set { PlayerPrefs.SetFloat("polyapp.sil.db", value); PlayerPrefs.Save(); } }
        public static float MinSil { get => PlayerPrefs.GetFloat("polyapp.sil.min", 0.1f); set { PlayerPrefs.SetFloat("polyapp.sil.min", Mathf.Max(0.02f, value)); PlayerPrefs.Save(); } }
        /// <summary>"Cut dead air": pull lines together (gap = 2 x Keep, .08-.4 s) unless the script left a beat (> .9 s).</summary>
        public static bool CutDeadAir { get => PlayerPrefs.GetInt("polyapp.sil.tight", 1) == 1; set { PlayerPrefs.SetInt("polyapp.sil.tight", value ? 1 : 0); PlayerPrefs.Save(); } }
        public static float LineGap => Mathf.Clamp(2 * Keep, 0.08f, 0.4f);
        public static void ResetDefaults() { On = true; Keep = 0.05f; Db = -45f; MinSil = 0.1f; CutDeadAir = true; }

        /// <summary>Returns a trimmed copy (or the same line when off / nothing to cut). Always builds the lip-sync envelope.</summary>
        public static VoiceLine Apply(VoiceLine line, bool edgesOnly = false)
        {
            if (line == null || line.samples == null || line.samples.Length == 0 || !On) { line?.BuildEnvelope(); return line; }
            var src = line.samples; int sr = line.sampleRate, N = src.Length;
            // edgesOnly (Polybox trimSilence minSil 1e3): only the silence before / after the line is cut
            float keep = Mathf.Max(0, Keep), minSil = edgesOnly ? 1000f : Mathf.Max(0.02f, MinSil);
            int win = Mathf.Max(1, sr * 5 / 1000), nW = (N + win - 1) / win;
            var rms = new float[nW]; double sum = 0;
            for (int w = 0; w < nW; w++)
            {
                double acc = 0; int a = w * win, b = Mathf.Min(N, a + win);
                for (int i = a; i < b; i++) acc += src[i] * src[i];
                rms[w] = (float)Math.Sqrt(acc / Mathf.Max(1, b - a)); sum += acc;
            }
            float thr = Mathf.Pow(10, Db / 20f);
            bool anyLoud = false; for (int w = 0; w < nW; w++) if (rms[w] > thr) { anyLoud = true; break; }
            if (!anyLoud) { float dbfs = 20 * Mathf.Log10((float)Math.Sqrt(sum / Mathf.Max(1, N)) + 1e-9f); thr = Mathf.Pow(10, (dbfs - 16) / 20f); }
            var loud = new byte[nW];
            for (int w = 0; w < nW; w++) loud[w] = (byte)(rms[w] > thr ? 1 : 0);
            float soft = thr / 4; // grow speech outward over soft consonants / breaths
            for (int w = 1; w < nW; w++) if (loud[w - 1] == 1 && loud[w] == 0 && rms[w] > soft) loud[w] = 2;
            for (int w = nW - 2; w >= 0; w--) if (loud[w + 1] != 0 && loud[w] == 0 && rms[w] > soft) loud[w] = 2;
            int fl = -1; for (int w = 0; w < nW; w++) if (loud[w] != 0) { fl = w; break; }
            int ll = nW - 1; while (ll >= 0 && loud[ll] == 0) ll--;
            if (fl < 0) { line.BuildEnvelope(); return line; }
            int lead = (int)(Mathf.Max(keep, 0.06f) * sr), tail = (int)(Mathf.Max(keep, 0.04f) * sr);
            var keepR = new List<int[]>(); int cursor = Mathf.Max(0, fl * win - lead);
            int ww = fl;
            while (ww <= ll)
            {
                if (loud[ww] != 0) { ww++; continue; }
                int e = ww; while (e <= ll && loud[e] == 0) e++;
                if ((e - ww) * win / (float)sr >= minSil && (e - ww) * win > lead + tail) { keepR.Add(new[] { cursor, ww * win + tail }); cursor = e * win - lead; }
                ww = e;
            }
            keepR.Add(new[] { cursor, Mathf.Min(N, (ll + 1) * win + tail) });
            int X = (int)(sr * 0.012f);
            foreach (var r in keepR) X = Mathf.Min(X, (r[1] - r[0]) / 3);
            X = Mathf.Max(0, X);
            int len = -X * (keepR.Count - 1); foreach (var r in keepR) len += r[1] - r[0];
            if (len <= 0 || len >= N) { line.BuildEnvelope(); return line; }
            var dst = new float[len]; var starts = new int[keepR.Count]; int pos = 0;
            for (int k = 0; k < keepR.Count; k++) { starts[k] = pos; pos += keepR[k][1] - keepR[k][0] - X; }
            for (int k = 0; k < keepR.Count; k++)
            {
                int s0 = keepR[k][0], L = keepR[k][1] - s0, o0 = starts[k];
                for (int i = 0; i < L; i++)
                {
                    int j = o0 + i; if (j < 0 || j >= len) continue;
                    float g = 1;
                    if (k > 0 && X > 0 && i < X) g = Mathf.Sin(i / (float)X * Mathf.PI / 2);
                    if (k < keepR.Count - 1 && X > 0 && i >= L - X) g *= Mathf.Cos((i - (L - X)) / (float)X * Mathf.PI / 2);
                    int si = s0 + i; if (si < N) dst[j] += src[si] * g;
                }
            }
            // time map original -> trimmed
            float Map(float t)
            {
                for (int k = 0; k < keepR.Count; k++)
                {
                    float a0 = keepR[k][0] / (float)sr, e0 = keepR[k][1] / (float)sr, b0 = starts[k] / (float)sr;
                    if (t < a0) return b0;
                    if (t <= e0) return b0 + (t - a0);
                }
                return len / (float)sr;
            }
            var outL = new VoiceLine { text = line.text, voiceId = line.voiceId, model = line.model, sampleRate = sr, samples = dst };
            foreach (var w in line.words) outL.words.Add(new WordTiming(w.word, Map(w.start), Mathf.Max(Map(w.start) + 0.02f, Map(w.end))));
            outL.BuildEnvelope();
            return outL;
        }
    }
}
