// Background music (port of Polybox Studio's music system: 08b_music.js musicSpec / musicSegs / musicInto / musicInto1,
// 08bb_compose.js, 08a_orch.js). Script syntax:
//   "music": "chamber" | {"track": "chamber", "vol": .45, "intensity", "tempo", "key", "melody": "auto|on|off",
//            "ending": "cadence|fade", "build": true} | {"file": "song.mp3", "vol": .4, "loop": true} | "none"
//   | [{"t": 0, "track": "chamber"}, {"t": 12, "track": "wonder"}]   (music changes, crossfaded)
// Built-in tracks are generated for the whole clip and duck under every spoken line (resolved line timing).
// The music is rendered OFFLINE (worker thread, 48 kHz stereo) once per script / timing change and cached;
// AudioMix.MixStereo (export) adds it, PreviewAudio plays the same render, so preview == export.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace PolyApp
{
    /// <summary>One resolved music choice (musicSpec()).</summary>
    public sealed class MusicSpec
    {
        public string track, file, filePath;
        public double vol = .5; public bool duck = true, loop = true;
        public MusicTracks.CompSpec comp = new MusicTracks.CompSpec();
        public override string ToString()
        {
            var c = comp;
            return string.Format(CultureInfo.InvariantCulture, "{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}|{8}|{9}|{10}|{11}", track, filePath, vol, duck, loop,
                c.tempo, c.key, c.intensity, c.melody, c.ending, c.build, c.intro);
        }
    }

    public static class MusicSystem
    {
        public const int Rate = 48000;
        const float Debounce = 0.3f;

        // ------------------------------------------------------------------ public API
        /// <summary>Every built-in track id (Polybox menu order), for a dropdown.</summary>
        public static string[] TrackIds => MusicTracks.Order;
        /// <summary>Human name of a built-in track ("String quartet explainer").</summary>
        public static string TrackTitle(string id) => MusicTracks.Title(id);
        /// <summary>Short status for the UI while instruments load / the music renders ("" when ready or no music).</summary>
        public static string Status { get; private set; } = "";
        /// <summary>What plays now, e.g. "chamber (String quartet explainer)", "file noa-vhs-funk.mp3", "none".</summary>
        public static string Current { get; private set; } = "none";
        /// <summary>Peak / RMS of the last render (debug).</summary>
        public static string DebugInfo { get; private set; } = "";
        /// <summary>The current music render as a stereo 48 kHz clip for the live preview (null = none / not ready).</summary>
        public static AudioClip PreviewClip { get; private set; }
        /// <summary>True when the music for the bound script is rendered (or the script has no music).</summary>
        public static bool Ready => pendingKey == null || (result != null && result.key == pendingKey);

        /// <summary>UI override of the script's music (Polybox Step 3 > Music): a track id or file name; "" = use the script.</summary>
        public static string OverrideTrack
        {
            get => overrideTrack;
            set { overrideTrack = value ?? ""; if (bound != null) Bind(bound); }
        }
        /// <summary>Music mix level 0..2 (Polybox Volume > Music), saved in PlayerPrefs "polyapp.mix.music".</summary>
        public static float Level
        {
            get { if (level < 0) level = Mathf.Clamp(PlayerPrefs.GetFloat("polyapp.mix.music", 1f), 0, 2); return level; }
            set { level = Mathf.Clamp(value, 0, 2); PlayerPrefs.SetFloat("polyapp.mix.music", level); } // [live level] no re-render
        }

        /// <summary>Music files the script can name with "file": Documents/PolyApp/Music + the bundled ones.</summary>
        public static List<string> MusicFiles()
        {
            var r = new List<string>();
            foreach (var dir in FileDirs())
                try { if (Directory.Exists(dir)) foreach (var f in Directory.GetFiles(dir)) if (IsAudio(f) && !r.Contains(Path.GetFileName(f))) r.Add(Path.GetFileName(f)); }
                catch { }
            return r;
        }

        /// <summary>Tells the music system which script (and line timing) to score. Called automatically at the end of
        /// ScriptModel.ResolveTiming; safe to call again.</summary>
        public static void Bind(ScriptModel m)
        {
            if (!Application.isPlaying || m == null) return;
            bound = m;
            Job job;
            try { job = BuildJob(m, null, 0); }
            catch (Exception e) { Debug.LogWarning("[Music] " + e.Message); job = null; }
            pendingJob = job;
            pendingKey = job?.key;
            Current = job == null ? "none" : job.desc;
            if (job == null) { SetResult(null); Status = ""; return; }
            if (result != null && result.key == job.key) { Status = ""; return; }
            // a different piece of music: stop the old one now; same music with new timing keeps playing until re-rendered
            if (result != null && result.specKey != job.specKey) SetResult(null);
            dueAt = Time.realtimeSinceStartup + Debounce;
            EnsureRunner();
        }

        /// <summary>Waits (coroutine) until the music of the bound script is rendered, or timeout. Export calls this
        /// before AudioMix.MixStereo so the export never misses the music.</summary>
        public static IEnumerator WaitReady(float timeout = 60f)
        {
            dueAt = 0; // skip the debounce
            float t0 = Time.realtimeSinceStartup;
            while (!Ready && Time.realtimeSinceStartup - t0 < timeout) yield return null;
        }

        /// <summary>Interleaved stereo music for the bound script at the given rate (null = no music). If the render is not
        /// finished yet but the instruments are loaded, renders right now (blocking).</summary>
        public static float[] TakeMix(float duration, int rate)
        {
            if (pendingJob == null) return null;
            var job = pendingJob;
            float[] data = null;
            if (result != null && result.key == job.key) data = result.data;
            else if (ResourcesReady(job))
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                data = RenderJob(job, () => false);
                Debug.Log($"[PolyApp] Music: rendered for export in {sw.ElapsedMilliseconds} ms (preview render was not finished)");
            }
            else { Debug.LogWarning("[Music] instruments still loading - export has no music. Call MusicSystem.WaitReady() first."); return null; }
            if (data == null) return null;
            // [live level 2026-11-08] music is rendered at level 1; the user's Level is applied here (export) and live in the preview
            if (!Mathf.Approximately(Level, 1f)) { var sc = new float[data.Length]; float lv = Level; for (int i = 0; i < sc.Length; i++) sc[i] = data[i] * lv; data = sc; }
            if (rate == Rate) return data;
            // other mix rate: linear resample
            int frames = Mathf.CeilToInt(duration * rate), src = data.Length / 2;
            var o = new float[frames * 2]; double step = Rate / (double)rate;
            for (int i = 0; i < frames; i++)
            {
                double p = i * step; int a = (int)p; if (a >= src) break; int b = Math.Min(src - 1, a + 1); float f = (float)(p - a);
                o[2 * i] = data[2 * a] + (data[2 * b] - data[2 * a]) * f; o[2 * i + 1] = data[2 * a + 1] + (data[2 * b + 1] - data[2 * a + 1]) * f;
            }
            return o;
        }

        /// <summary>Renders a few seconds of a track or file on its own (Polybox "Preview music": no ducking, vol .6).</summary>
        public static IEnumerator RenderPreview(string trackOrFile, float seconds, Action<AudioClip> done)
        {
            EnsureRunner();
            var raw = new Dictionary<string, object> { { "vol", 0.6 } };
            if (FindFile(trackOrFile) != null) raw["file"] = trackOrFile; else raw["track"] = trackOrFile;
            var job = BuildJob(null, raw, seconds);
            if (job == null) { done?.Invoke(null); yield break; }
            yield return LoadResources(job);
            float[] data = null;
            var task = Task.Run(() => data = RenderJob(job, () => false));
            while (!task.IsCompleted) yield return null;
            if (data == null) { done?.Invoke(null); yield break; }
            var clip = AudioClip.Create("music_preview", data.Length / 2, 2, Rate, false);
            clip.SetData(data, 0);
            done?.Invoke(clip);
        }

        /// <summary>Loads the whole orchestra in the background (optional warm-up so the first track renders sooner).</summary>
        public static void Preload() { EnsureRunner(); Runner.StartCoroutine(MusicSamples.Load(MusicSamples.Inst.Keys)); }

        // ------------------------------------------------------------------ state
        static string overrideTrack = "";
        static float level = -1;
        static ScriptModel bound;
        static Job pendingJob; static string pendingKey;
        static float dueAt = float.MaxValue;
        static Result result;
        static Job building; static int generation;
        static readonly Dictionary<string, FileAudio> files = new Dictionary<string, FileAudio>(StringComparer.OrdinalIgnoreCase);
        static float[] noise;
        static string streamingPath;

        sealed class Result { public string key, specKey; public float[] data; }
        sealed class FileAudio { public float[] data; public int ch, rate; }
        sealed class Seg { public MusicSpec spec; public double t0, t1; public bool last; }
        sealed class Job
        {
            public string key, specKey, desc, seed; public double duration; public bool multi, preview;
            public List<double[]> speech = new List<double[]>(); public List<Seg> segs = new List<Seg>(); public float level;
        }

        // ------------------------------------------------------------------ runner (coroutines + polling)
        public static MonoBehaviour Runner { get; private set; }
        sealed class MusicRunner : MonoBehaviour
        {
            Task<float[]> task; Job taskJob; int taskGen;
            bool loadingRes;
            void Update()
            {
                if (task != null && task.IsCompleted)
                {
                    float[] data = null;
                    try { data = task.Result; } catch (Exception e) { Debug.LogWarning("[Music] render failed: " + (e.InnerException ?? e).Message); }
                    var j = taskJob; task = null; taskJob = null; building = null;
                    if (taskGen == generation && j != null && j.key == pendingKey && data != null)
                    {
                        var swSet = System.Diagnostics.Stopwatch.StartNew(); // [music prof]
                        SetResult(new Result { key = j.key, specKey = j.specKey, data = data });
                        Debug.Log($"[PolyApp] [music prof] SetResult (preview AudioClip {data.Length / 2 / (float)Rate:0} s) {swSet.ElapsedMilliseconds} ms on the main thread");
                        Status = "";
                    }
                }
                if (task == null && !loadingRes && pendingJob != null && Time.realtimeSinceStartup >= dueAt &&
                    (result == null || result.key != pendingKey))
                {
                    dueAt = float.MaxValue;
                    StartCoroutine(Build(pendingJob));
                }
            }
            IEnumerator Build(Job job)
            {
                loadingRes = true;
                var swLoad = System.Diagnostics.Stopwatch.StartNew(); // [music prof]
                if (!ResourcesReady(job)) { Status = "Loading the instruments…"; yield return LoadResources(job); }
                Debug.Log($"[PolyApp] [music prof] resources ready after {swLoad.ElapsedMilliseconds} ms (wall clock, incl. frames)");
                loadingRes = false;
                if (job != pendingJob) { dueAt = 0; yield break; }   // the script changed meanwhile: start over
                Status = "Preparing the music…";
                int gen = ++generation; building = job; taskJob = job; taskGen = gen;
                task = Task.Run(() =>
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var d = RenderJob(job, () => generation != gen);
                    if (d != null) Debug.Log($"[PolyApp] Music: {job.desc}: {job.duration:0.0} s rendered in {sw.ElapsedMilliseconds} ms · {DebugInfo}");
                    return d;
                });
            }
        }

        static void EnsureRunner()
        {
            if (Runner != null) return;
            var go = new GameObject("PolyApp Music") { hideFlags = HideFlags.HideInHierarchy };
            UnityEngine.Object.DontDestroyOnLoad(go);
            Runner = go.AddComponent<MusicRunner>();
            streamingPath = Application.streamingAssetsPath;
        }

        static void SetResult(Result r)
        {
            result = r;
            if (PreviewClip != null) { UnityEngine.Object.Destroy(PreviewClip); PreviewClip = null; }
            if (r?.data != null && r.data.Length >= 2)
            {
                PreviewClip = AudioClip.Create("music", r.data.Length / 2, 2, Rate, false);
                PreviewClip.SetData(r.data, 0);
            }
        }

        // ------------------------------------------------------------------ spec resolution (main thread)
        static IEnumerable<string> FileDirs()
        {
            yield return PolyPaths.Music;
            var sa = streamingPath ?? Application.streamingAssetsPath;
            yield return Path.Combine(sa, "Audio", "Bundled");
            yield return Path.Combine(sa, "Music");
        }
        static bool IsAudio(string f) { var e = Path.GetExtension(f).ToLowerInvariant(); return e == ".mp3" || e == ".wav" || e == ".ogg" || e == ".aif" || e == ".aiff"; }

        /// <summary>AE.findBuffer: exact name (any case) or same name with another extension, in the music folders.</summary>
        public static string FindFile(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            try
            {
                if (Path.IsPathRooted(name) && File.Exists(name)) return name;
                string k = Path.GetFileName(name).ToLowerInvariant(), kb = Path.GetFileNameWithoutExtension(k);
                bool hasExt = IsAudio(k);
                foreach (var dir in FileDirs())
                {
                    if (!Directory.Exists(dir)) continue;
                    string baseHit = null;
                    foreach (var f in Directory.GetFiles(dir))
                    {
                        if (!IsAudio(f)) continue;
                        var fn = Path.GetFileName(f).ToLowerInvariant();
                        if (fn == k) return f;
                        if (baseHit == null && Path.GetFileNameWithoutExtension(fn) == (hasExt ? kb : k)) baseHit = f;
                    }
                    if (baseHit != null) return baseHit;
                }
            }
            catch { }
            return null;
        }

        static double Num(object v, double def)
        {
            if (v is double d) return d;
            if (v is bool b) return b ? 1 : 0;
            if (v is string s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var p)) return p;
            return def;
        }
        static double? NumOpt(object v) { if (v == null) return null; var d = Num(v, double.NaN); return d; }

        /// <summary>musicSpec(): raw script value -> resolved spec (null = no music).</summary>
        static MusicSpec ResolveSpec(object m, object scriptMusic, bool fromOverride)
        {
            if (m is List<object> list) { m = null; foreach (var x in list) if (x != null) { m = x; break; } }
            Dictionary<string, object> d = null;
            if (m is Dictionary<string, object> md) d = md;
            else if (m is string s)
            {
                if (s == "none" || s.Length == 0) return null;
                d = new Dictionary<string, object>();
                if (FindFile(s) != null) d["file"] = s; else d["track"] = s;
            }
            if (d == null) return null;
            var spec = new MusicSpec();
            spec.vol = Num(d.Get("vol"), .5);
            if (fromOverride && scriptMusic is Dictionary<string, object> so && so.Get("vol") != null) spec.vol = Num(so.Get("vol"), .5);
            spec.duck = !(d.Get("duck") is bool db && !db);
            spec.loop = !(d.Get("loop") is bool lb && !lb);
            spec.file = d.Get("file") as string;
            spec.track = d.Get("track") is string ts ? ts : d.Get("track") != null ? Convert.ToString(d.Get("track"), CultureInfo.InvariantCulture) : null;
            var c = spec.comp;
            c.tempo = NumOpt(d.Get("tempo")); c.key = NumOpt(d.Get("key")); c.intensity = NumOpt(d.Get("intensity"));
            c.melody = d.Get("melody") as string; c.ending = d.Get("ending") as string;
            c.build = !(d.Get("build") is bool bb && !bb);
            c.intro = !(d.Get("intro") is bool ib && !ib);
            if (!string.IsNullOrEmpty(spec.file))
            {
                spec.filePath = FindFile(spec.file);
                if (spec.filePath == null) return null;
                spec.track = null;
                return spec;
            }
            spec.file = null;
            var tr = (spec.track ?? "").Trim();
            // [bug 2026-11-14] {"t": 501.4, "track": "none"} in a music list = silence there, like "music": "none". It fell through
            // to the unknown-track fallback below and played synthwave (and loaded its instruments) in the gap.
            if (tr.Equals("none", StringComparison.OrdinalIgnoreCase) || tr.Equals("off", StringComparison.OrdinalIgnoreCase)) return null;
            if (MusicTracks.Aliases.TryGetValue(tr, out var al)) tr = al;
            if (!MusicTracks.Exists(tr)) tr = "synthwave";
            spec.track = tr;
            return spec;
        }

        static string SeedOf(ScriptModel m)
        {
            // JS: spec.track + (S.world ? S.world.seed : 1)
            var w = m?.raw?.Get("world");
            if (w == null) return "1";
            if (w is Dictionary<string, object> wd && wd.Get("seed") != null)
            {
                var s = wd.Get("seed");
                if (s is double d) return d.ToString("R", CultureInfo.InvariantCulture);
                if (s is string ss) return ss;
                if (s is bool b) return b ? "true" : "false";
            }
            return "undefined";
        }

        static Job BuildJob(ScriptModel m, Dictionary<string, object> previewRaw, float previewSecs)
        {
            var job = new Job { level = 1f }; // [live level] Level is applied at playback / in TakeMix, no re-render
            if (previewRaw != null)
            {
                var sp = ResolveSpec(previewRaw, null, false);
                if (sp == null) return null;
                sp.duck = false;
                job.preview = true; job.duration = previewSecs; job.seed = "1";
                job.segs.Add(new Seg { spec = sp, t0 = 0, t1 = previewSecs, last = true });
                job.desc = Describe(sp);
            }
            else
            {
                job.duration = Math.Max(.5, m.duration);
                job.seed = SeedOf(m);
                object raw = !string.IsNullOrEmpty(overrideTrack) ? overrideTrack : m.musicRaw;
                bool ov = !string.IsNullOrEmpty(overrideTrack);
                // speech ranges (speechRanges): narration [t0-.15, t1+.25], says [t0-.15, t1+.2]
                foreach (var l in m.lines) job.speech.Add(new[] { l.start - .15, l.end + (l.isSay ? .2 : .25) });
                job.speech.Sort((a, b) => a[0].CompareTo(b[0]));
                // music changes (musicSegs)
                if (!ov && raw is List<object> list && list.Count > 0)
                {
                    var L = new List<KeyValuePair<double, object>>();
                    foreach (var x in list)
                    {
                        if (x == null) continue;
                        double t = x is Dictionary<string, object> xd ? Math.Max(0, Num(xd.Get("t"), 0)) : 0;
                        if (double.IsNaN(t)) t = 0;
                        // [music warp 2026-11-11] "t" is SCRIPT time like every event: with voices the lines are retimed, so a change
                        // written at a scene's script time must land on that scene (it stayed raw and came minutes late: the father
                        // scene's piano was still playing in the fight). No voices = unchanged.
                        t = Math.Max(0, m.ToTime((float)t));
                        L.Add(new KeyValuePair<double, object>(t, x));
                    }
                    var idx = new List<int>(); for (int i = 0; i < L.Count; i++) idx.Add(i);
                    idx.Sort((a, b) => L[a].Key != L[b].Key ? L[a].Key.CompareTo(L[b].Key) : a.CompareTo(b));
                    var segs = new List<Seg>();
                    for (int i = 0; i < idx.Count; i++)
                    {
                        double t0 = L[idx[i]].Key, t1 = i + 1 < idx.Count ? L[idx[i + 1]].Key : job.duration;
                        if (t1 > t0 + .05) segs.Add(new Seg { spec = ResolveSpec(StripT(L[idx[i]].Value), null, false), t0 = t0, t1 = t1 });
                    }
                    if (segs.Count >= 2)
                    {
                        segs[segs.Count - 1].last = true;
                        job.multi = true; job.segs = segs;
                        var sbd = new StringBuilder();
                        foreach (var s in segs) sbd.Append(sbd.Length > 0 ? " → " : "").Append(s.spec == null ? "none" : Describe(s.spec));
                        job.desc = sbd.ToString();
                    }
                }
                if (!job.multi)
                {
                    var sp = ResolveSpec(raw is Dictionary<string, object> rd ? StripT(rd) : raw, m.musicRaw, ov);
                    if (sp == null) return null;
                    job.segs.Add(new Seg { spec = sp, t0 = 0, t1 = job.duration, last = true });
                    job.desc = Describe(sp);
                }
            }
            var kb = new StringBuilder();
            foreach (var s in job.segs) kb.Append(s.spec?.ToString() ?? "-").Append('@').Append(s.t0.ToString("0.###", CultureInfo.InvariantCulture)).Append(';');
            kb.Append(job.multi).Append('|').Append(job.preview).Append('|').Append(job.seed).Append('|').Append(job.level.ToString(CultureInfo.InvariantCulture));
            job.specKey = kb.ToString();
            kb.Append('|').Append(job.duration.ToString("0.00", CultureInfo.InvariantCulture)).Append('|');
            foreach (var r in job.speech) kb.Append(r[0].ToString("0.00", CultureInfo.InvariantCulture)).Append(',').Append(r[1].ToString("0.00", CultureInfo.InvariantCulture)).Append(';');
            job.key = kb.ToString();
            return job;
        }

        static object StripT(object x)
        {
            if (!(x is Dictionary<string, object> d) || !d.ContainsKey("t")) return x;
            var c = new Dictionary<string, object>(d); c.Remove("t"); return c;
        }

        static string Describe(MusicSpec s) => s.filePath != null ? "file " + Path.GetFileName(s.filePath) : s.track + " (" + MusicTracks.Title(s.track) + ")";

        // ------------------------------------------------------------------ resources (main thread)
        static bool ResourcesReady(Job job)
        {
            foreach (var s in job.segs)
            {
                if (s.spec == null) continue;
                if (s.spec.filePath != null) { lock (files) if (!files.ContainsKey(s.spec.filePath)) return false; }
                else if (!MusicSamples.HasAll(MusicTracks.Instruments(s.spec.track))) return false;
            }
            return true;
        }

        static IEnumerator LoadResources(Job job)
        {
            var insts = new List<string>();
            foreach (var s in job.segs)
            {
                if (s.spec == null) continue;
                if (s.spec.filePath != null)
                {
                    bool have; lock (files) have = files.ContainsKey(s.spec.filePath);
                    if (have) continue;
                    AudioClip clip = null; string err = null;
                    var swDec = System.Diagnostics.Stopwatch.StartNew(); // [music prof]
                    yield return AudioMix.LoadClip(s.spec.filePath, (c, e) => { clip = c; err = e; });
                    long msDec = swDec.ElapsedMilliseconds;
                    if (clip != null)
                    {
                        int ch = Mathf.Max(1, clip.channels);
                        var fa = new FileAudio { ch = ch, rate = clip.frequency, data = new float[clip.samples * ch] };
                        clip.GetData(fa.data, 0);
                        Debug.Log($"[PolyApp] [music prof] decode {Path.GetFileName(s.spec.filePath)}: {msDec} ms load+decode, {swDec.ElapsedMilliseconds - msDec} ms GetData · {clip.length:0.0} s {ch}ch {clip.frequency} Hz · {new FileInfo(s.spec.filePath).Length / 1048576f:0.0} MB");
                        UnityEngine.Object.Destroy(clip);
                        lock (files) files[s.spec.filePath] = fa;
                    }
                    else { Debug.LogWarning("[Music] " + err); lock (files) files[s.spec.filePath] = new FileAudio { data = new float[0], ch = 1, rate = Rate }; }
                }
                else insts.AddRange(MusicTracks.Instruments(s.spec.track));
            }
            if (insts.Count > 0)
            {
                var swI = System.Diagnostics.Stopwatch.StartNew(); // [music prof]
                yield return MusicSamples.Load(insts);
                Debug.Log($"[PolyApp] [music prof] instruments ({string.Join(",", insts)}): {swI.ElapsedMilliseconds} ms");
            }
        }

        // ------------------------------------------------------------------ the render (any thread)
        static float[] RenderJob(Job job, Func<bool> cancelled)
        {
            var swAll = System.Diagnostics.Stopwatch.StartNew(); var prof = new StringBuilder(); // [music prof]
            if (noise == null) noise = MusicUtil.MakeNoise(Rate);
            int total = (int)Math.Ceiling(job.duration * Rate);
            var outL = new float[total]; var outR = new float[total];
            prof.Append($"alloc+noise {swAll.ElapsedMilliseconds} ms; ");
            double from = 0, dur = job.duration;
            if (job.multi)
            {
                const double XF = .35;
                foreach (var sg in job.segs)
                {
                    if (cancelled()) return null;
                    double a = Math.Max(from, sg.t0), b = Math.Min(from + dur, sg.last ? sg.t1 : sg.t1 + XF);
                    if (b <= a + .01) continue;
                    var g = new AParam(1);
                    bool fin = sg.t0 > 0 && a < sg.t0 + XF;
                    g.Set(fin ? 0 : 1, a); if (fin) g.Lin(1, sg.t0 + XF);
                    if (!sg.last && sg.t1 < from + dur) { g.Set(1, Math.Max(a, sg.t1 - .05)); g.Lin(0, sg.t1 + XF); }
                    long ms0 = swAll.ElapsedMilliseconds;
                    MusicInto1(job, sg.spec, a, a, b - a, -sg.t0, sg.t1 - sg.t0, g, outL, outR, cancelled, prof);
                    prof.Append($"| seg {(sg.spec == null ? "none" : Describe(sg.spec))} {a:0.0}-{b:0.0} s (len {b - a:0.0} s, buffer {(total - (long)Math.Floor(a * Rate)) / (double)Rate:0.0} s): {swAll.ElapsedMilliseconds - ms0} ms; ");
                }
            }
            else
            {
                var sg = job.segs[0];
                double endT = job.preview ? from + dur : job.duration;
                long ms0 = swAll.ElapsedMilliseconds;
                MusicInto1(job, sg.spec, from, 0, dur, 0, endT, null, outL, outR, cancelled, prof);
                prof.Append($"| single seg: {swAll.ElapsedMilliseconds - ms0} ms; ");
            }
            if (cancelled()) return null;
            long msStats0 = swAll.ElapsedMilliseconds;
            // interleave (x music mix level)
            var data = new float[total * 2]; float lv = job.level; double sum = 0; float peak = 0; double ck = 0; // [music prof] ck = fingerprint of the render
            for (int i = 0; i < total; i++)
            {
                float l = outL[i] * lv, r = outR[i] * lv;
                data[2 * i] = l; data[2 * i + 1] = r;
                float a = Math.Max(Math.Abs(l), Math.Abs(r)); if (a > peak) peak = a; sum += l * (double)l + r * (double)r;
                ck += l * (double)(i % 1009 + 1) + r * (double)(i % 1013 + 1);
            }
            prof.Append($"| interleave+peak: {swAll.ElapsedMilliseconds - msStats0} ms; "); msStats0 = swAll.ElapsedMilliseconds;
            // debug: loudness while someone talks vs between lines (shows the ducking)
            // [perf 2026-11-14] same result as testing every speech range per sample (measured 12.6 s for 127 lines x 710 s),
            // but the ranges are merged once and swept with a pointer (job.speech is sorted by start).
            double sIn = 0, sOut = 0; long nIn = 0, nOut = 0;
            var uTalk = UnionRanges(job.speech, .4, 0); var uNear = UnionRanges(job.speech, -.2, 1.2); int pTalk = 0, pNear = 0;
            for (int i = (int)(1.2 * Rate); i < total - (int)(1.6 * Rate); i += 4)
            {
                double t = i / (double)Rate;
                while (pTalk < uTalk.Count && uTalk[pTalk][1] < t) pTalk++;
                while (pNear < uNear.Count && uNear[pNear][1] < t) pNear++;
                bool talk = pTalk < uTalk.Count && t >= uTalk[pTalk][0], near = pNear < uNear.Count && t >= uNear[pNear][0];
                double e = data[2 * i] * (double)data[2 * i] + data[2 * i + 1] * (double)data[2 * i + 1];
                if (talk) { sIn += e; nIn++; } else if (!near) { sOut += e; nOut++; }
            }
            DebugInfo = string.Format(CultureInfo.InvariantCulture, "peak {0:0.000} rms {1:0.0000} · rms talking {2:0.0000} / between lines {3:0.0000}",
                peak, Math.Sqrt(sum / Math.Max(1, 2 * total)), Math.Sqrt(sIn / Math.Max(1, 2 * nIn)), Math.Sqrt(sOut / Math.Max(1, 2 * nOut)));
            prof.Append($"| debug loudness stats ({job.speech.Count} speech ranges): {swAll.ElapsedMilliseconds - msStats0} ms; TOTAL {swAll.ElapsedMilliseconds} ms · fingerprint {ck.ToString("R", CultureInfo.InvariantCulture)} · {DebugInfo}");
            Debug.Log("[PolyApp] [music prof] " + prof);
            return data;
        }

        /// <summary>Union of the closed ranges [r0 + da, r1 + db] (rs sorted by r0), sorted and non-overlapping.</summary>
        static List<double[]> UnionRanges(List<double[]> rs, double da, double db)
        {
            var u = new List<double[]>();
            foreach (var r in rs)
            {
                double a = r[0] + da, b = r[1] + db; if (b < a) continue;
                if (u.Count > 0 && a <= u[u.Count - 1][1]) u[u.Count - 1][1] = Math.Max(u[u.Count - 1][1], b);
                else u.Add(new[] { a, b });
            }
            return u;
        }

        /// <summary>musicInto1: one piece of music (track or file) through its bus (fades + ducking) into out.</summary>
        static void MusicInto1(Job job, MusicSpec spec, double from, double startAt, double dur, double ofs, double endT, AParam segGain,
                               float[] outL, float[] outR, Func<bool> cancelled, StringBuilder prof = null)
        {
            if (spec == null) return;
            var swP = System.Diagnostics.Stopwatch.StartNew(); // [music prof]
            void Mark(string what) { if (prof != null) { prof.Append(what).Append(' ').Append(swP.ElapsedMilliseconds).Append(" ms, "); swP.Restart(); } }
            int sr = Rate, total = outL.Length;
            double vol = MusicUtil.Clamp(spec.vol, 0, 1.5);   // hasMainVoice: PolyApp has no separate main voiceover track
            from += ofs;
            double end = startAt + dur;
            // Steady ducking (user 2026-11-01 "music unstable, loud / low between transitions", measured): the music sits
            // at one level under the whole talk. Lines less than 1.6 s apart count as ONE talk (no +3.3 dB bump in every
            // 0.1 s pause), the duck is gentler (x.55 = -5.2 dB) and slower, and a line at the very start is ducked too
            // (before, a line starting < .3 s in played under full music).
            const double Duck = .55, Bridge = 1.6;
            var talk = new List<double[]>();
            if (spec.duck && !job.preview)
            {
                var rs = new List<double[]>(job.speech); rs.Sort((x, y) => x[0].CompareTo(y[0]));
                foreach (var r in rs)
                {
                    if (talk.Count > 0 && r[0] - talk[talk.Count - 1][1] < Bridge) talk[talk.Count - 1][1] = Math.Max(talk[talk.Count - 1][1], r[1]);
                    else talk.Add(new[] { r[0], r[1] });
                }
            }
            bool talkAtStart = false;
            foreach (var r in talk) { double a = r[0] + ofs, b = r[1] + ofs; if (a <= from + .4 && b > from) talkAtStart = true; }
            var bus = new AParam(1);
            bus.Set(0, startAt); bus.Lin(talkAtStart ? vol * Duck : vol, startAt + Math.Min(1, dur / 3));
            foreach (var rg in talk)
            {
                double a = rg[0] + ofs, b = rg[1] + ofs; if (b < from || a > from + dur) continue;
                double ta = startAt + Math.Max(0, a - from), tb = startAt + Math.Max(0, b - from);
                if (ta > startAt + .3) bus.Target(vol * Duck, ta - .15, .2);
                bus.Target(vol, tb + .2, .7);
            }
            bus.Target(0, Math.Max(startAt, end - 1.2), .35);

            long baseFrame = (long)Math.Floor(startAt * sr);
            // [perf 2026-11-14] render only up to this piece's end (+1 frame), not to the end of the whole clip: after `end`
            // a crossfaded piece's segment gain is exactly 0 (and the last / single piece ends at the clip end anyway), so the
            // rest was rendered, compressed, enveloped and mixed as silence. Same samples, measured with a render fingerprint.
            long endFrame = Math.Min(total, (long)Math.Ceiling(end * sr) + 1);
            int frames = (int)Math.Max(0, endFrame - baseFrame);
            if (frames == 0) return;
            var sigL = new float[frames]; var sigR = new float[frames];
            Mark($"[duck plan {talk.Count} talks + alloc {frames / (double)sr:0} s]");

            if (spec.filePath != null)
            {
                FileAudio fa; lock (files) files.TryGetValue(spec.filePath, out fa);
                if (fa == null || fa.data.Length == 0) return;
                int fFrames = fa.data.Length / fa.ch; double bufDur = fFrames / (double)fa.rate;
                double off = spec.loop ? from % bufDur : from;
                for (int i = 0; i < frames; i++)
                {
                    double t = (baseFrame + i) / (double)sr;
                    if (t < startAt || t >= end) continue;
                    double pos = off + (t - startAt);
                    if (spec.loop) pos %= bufDur; else if (pos >= bufDur) break;
                    double p = pos * fa.rate; int p0 = (int)p; if (p0 >= fFrames) continue;
                    int p1 = p0 + 1 < fFrames ? p0 + 1 : (spec.loop ? 0 : p0); float f = (float)(p - p0);
                    if (fa.ch == 1) { float v = fa.data[p0] + (fa.data[p1] - fa.data[p0]) * f; sigL[i] = v; sigR[i] = v; }
                    else
                    {
                        int c = fa.ch;
                        sigL[i] = fa.data[p0 * c] + (fa.data[p1 * c] - fa.data[p0 * c]) * f;
                        sigR[i] = fa.data[p0 * c + 1] + (fa.data[p1 * c + 1] - fa.data[p0 * c + 1]) * f;
                    }
                }
                Mark("file resample");
            }
            else
            {
                string track = spec.track;
                bool isComp = MusicTracks.Comp.ContainsKey(track);
                double rev = MusicTracks.Rev(track);
                var R = new MusicRender(sr, baseFrame, frames, rev > 0);
                var E = new MusicTracks.Env
                {
                    R = R, sr = sr, from = from, startAt = startAt, dur = dur, noise = noise, wet = rev > 0,
                    allowed = new HashSet<string>(MusicTracks.Instruments(track)),
                };
                var rng = new MusicUtil.Rng(MusicUtil.HashStr(track + job.seed));
                AParam melEnv = null; double lvl = 1;
                if (isComp)
                {
                    lvl = MusicTracks.Comp[track].lvl;   // COMP_GAIN = 1
                    melEnv = new AParam(1);
                    if (spec.comp.melody != "on" && !job.preview)
                        foreach (var rg in job.speech)
                        {
                            double a = rg[0] + ofs, b = rg[1] + ofs; if (b < from || a > from + dur) continue;
                            double ta = startAt + Math.Max(0, a - from), tb = startAt + Math.Max(0, b - from);
                            melEnv.Target(.45, ta, .15); melEnv.Target(1, tb, .5);
                        }
                    MusicTracks.Compose(E, track, spec.comp, rng, endT);
                }
                else MusicTracks.GenerateClassic(E, track, rng);
                Mark("compose");
                if (cancelled()) return;
                R.RenderAll(cancelled);
                Mark("synth notes");
                if (cancelled()) return;
                // the comp input: notes + reverb
                var T = isComp ? null : MusicTracks.Classic[track];
                double sdest = T != null ? (T.sgain != 0 ? T.sgain : 1) / (T.gain != 0 ? T.gain : 1) : 1;
                var me = melEnv != null ? new float[frames] : null;
                if (me != null) melEnv.Fill(me, frames, baseFrame / (double)sr, 1.0 / sr);
                for (int bI = 0; bI < MusicRender.BusCount; bI++)
                {
                    var bl = R.L(bI); var br = R.R(bI); if (bl == null) continue;
                    float g = (float)(isComp ? lvl : bI == MusicRender.BusSamples ? sdest : 1);
                    if (bI == MusicRender.BusMel && me != null) for (int i = 0; i < frames; i++) { float k = g * me[i]; sigL[i] += bl[i] * k; sigR[i] += br[i] * k; }
                    else for (int i = 0; i < frames; i++) { sigL[i] += bl[i] * g; sigR[i] += br[i] * g; }
                }
                Mark("bus sum");
                if (R.hasWet && R.wetL != null)
                {
                    MusicUtil.HallImpulse(sr, 2.8, out var irL, out var irR);
                    float scale = Convolver.NormalizationScale(irL, irR, sr) * (float)rev;
                    Convolver.Convolve(R.wetL, R.wetR, frames, irL, irR, scale, out var wl, out var wr);
                    for (int i = 0; i < frames; i++) { sigL[i] += wl[i]; sigR[i] += wr[i]; }
                    Mark("reverb");
                }
                if (cancelled()) return;
                new WebCompressor(-16, 30, 3, .003f, .25f, sr).Process(sigL, sigR, 0, frames);
                Mark("compressor");
                if (T != null && T.gain != 0) { float tg = (float)T.gain; for (int i = 0; i < frames; i++) { sigL[i] *= tg; sigR[i] *= tg; } }
            }
            // bus envelope (+ segment crossfade) into the music output
            var env = new float[frames]; bus.Fill(env, frames, baseFrame / (double)sr, 1.0 / sr);
            float[] sg = null; if (segGain != null) { sg = new float[frames]; segGain.Fill(sg, frames, baseFrame / (double)sr, 1.0 / sr); }
            for (int i = 0; i < frames; i++)
            {
                float k = env[i] * (sg != null ? sg[i] : 1f);
                outL[baseFrame + i] += sigL[i] * k; outR[baseFrame + i] += sigR[i] * k;
            }
            Mark("envelope+mix");
        }
    }
}
