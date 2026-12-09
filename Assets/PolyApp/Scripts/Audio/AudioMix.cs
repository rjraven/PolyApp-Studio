// Offline stereo mixdown: voices + the background music (MusicSystem render, already ducked under every line) +
// legacy music cues, through Polybox's master chain (0.8 output volume + safety limiter). Also an audio file loader.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace PolyApp
{
    /// <summary>One sound placed on the timeline. Either clip (any channels / rate) or mono (+ rate) is set.</summary>
    public struct AudioCue
    {
        public AudioClip clip;
        public float[] mono;
        public int rate;        // sample rate of mono (0 = same as the mix)
        public float start;     // seconds on the timeline (may be negative)
        public float volume;
        public bool isVoice;
        public bool noDuck;     // [sfx] sound effects are not ducked under the voice
        public int bus;         // [buses 2026-11-08] 0 = sound effects, 1 = music, 2 = video clips, 3 = voice-over
    }

    public static class AudioMix
    {
        const float EnvRate = 100f;      // voice-presence envelope rate
        const float DuckAttack = 0.15f;  // seconds
        const float DuckRelease = 0.4f;  // seconds
        const float VoiceThreshold = 0.01f;
        /// <summary>Polybox OUT_VOL: every sound 20% quieter by default (music, voices; preview and export).</summary>
        public const float OutVol = 0.8f;
        static float makeup = -1;
        /// <summary>Gain of the master chain for normal levels (OUT_VOL x the safety limiter's make-up gain); PreviewAudio uses it.</summary>
        public static float PreviewGain { get { if (makeup < 0) makeup = SafetyLimiter(48000).MakeupGain; return OutVol * makeup * UnityEngine.Mathf.Max(1f, Master); } } // [master] above 100% boosts here; 0-100% the preview applies Master on the AudioListener (every source)
        /// <summary>[master volume 2026-11-08] user master level 0..2 (preview + export), saved in PlayerPrefs.</summary>
        static float master = -1;
        public static float Master
        {
            get { if (master < 0) master = UnityEngine.PlayerPrefs.GetFloat("polyapp_master_vol", 1f); return master; }
            set { master = UnityEngine.Mathf.Clamp(value, 0f, 2f); UnityEngine.PlayerPrefs.SetFloat("polyapp_master_vol", master); }
        }
        // [buses 2026-11-08] separate levels 0..2 (preview live + export), saved in PlayerPrefs. Music = MusicSystem.Level.
        public const int BusSfx = 0, BusMusic = 1, BusVideo = 2, BusVoice = 3;
        static readonly float[] busLv = { -1, -1, -1, -1 };
        static readonly string[] busKey = { "polyapp_vol_sfx", "", "polyapp_vol_video", "polyapp_vol_voice" };
        public static float Bus(int b)
        {
            if (b == BusMusic) return MusicSystem.Level;
            if (b < 0 || b > 3) return 1f;
            if (busLv[b] < 0) busLv[b] = UnityEngine.PlayerPrefs.GetFloat(busKey[b], 1f);
            return busLv[b];
        }
        public static void SetBus(int b, float v)
        {
            v = UnityEngine.Mathf.Clamp(v, 0f, 2f);
            if (b == BusMusic) { MusicSystem.Level = v; return; }
            if (b < 0 || b > 3) return;
            busLv[b] = v; UnityEngine.PlayerPrefs.SetFloat(busKey[b], v);
        }
        /// <summary>Polybox safetyLimiter(): DynamicsCompressor threshold -2.5 dB, knee 1, ratio 20, attack 2 ms, release 120 ms.</summary>
        public static WebCompressor SafetyLimiter(int sampleRate) => new WebCompressor(-2.5f, 1f, 20f, .002f, .12f, sampleRate);

        /// <summary>Interleaved stereo mix of duration seconds: voices + the bound script's background music (MusicSystem)
        /// + legacy music cues (isVoice=false, ducked by musicDuck while voices play), then the master chain.</summary>
        public static float[] MixStereo(IList<AudioCue> cues, float duration, int sampleRate, float musicDuck = 0.35f)
        {
            if (sampleRate <= 0) sampleRate = 48000;
            int frames = Mathf.Max(0, Mathf.CeilToInt(duration * sampleRate));
            var outBuf = new float[frames * 2];
            if (frames == 0) return outBuf;
            // background music (rendered offline with its own fades + ducking, same render the preview plays)
            float[] music = null;
            try { music = MusicSystem.TakeMix(duration, sampleRate); } catch (Exception ex) { Debug.LogWarning("[AudioMix] music: " + ex.Message); }
            if (music != null) { int n = Math.Min(music.Length, outBuf.Length); for (int i = 0; i < n; i++) outBuf[i] += music[i]; }
            if (cues == null) cues = new AudioCue[0];

            int blocks = Mathf.CeilToInt(frames / (float)sampleRate * EnvRate) + 1;
            var voiceLevel = new float[blocks];
            int blockLen = Mathf.Max(1, Mathf.RoundToInt(sampleRate / EnvRate));
            var clipCache = new Dictionary<AudioClip, float[]>();

            // pass 1: voices (also measure voice presence per block)
            for (int c = 0; c < cues.Count; c++)
            {
                var cue = cues[c];
                if (!cue.isVoice) continue;
                if (!GetData(cue, sampleRate, clipCache, out var data, out int ch, out int srcRate)) continue;
                AddCue(outBuf, frames, sampleRate, data, ch, srcRate, cue.start, cue.volume * Bus(cue.bus), null, 0, voiceLevel, blockLen);
            }

            // presence envelope with attack / release
            var env = new float[blocks];
            float dt = 1f / EnvRate;
            float aA = 1f - Mathf.Exp(-dt / DuckAttack), aR = 1f - Mathf.Exp(-dt / DuckRelease);
            float e = 0f;
            for (int k = 0; k < blocks; k++)
            {
                float target = voiceLevel[k] > VoiceThreshold ? 1f : 0f;
                e += (target - e) * (target > e ? aA : aR);
                env[k] = e;
            }

            // pass 2: music, ducked
            for (int c = 0; c < cues.Count; c++)
            {
                var cue = cues[c];
                if (cue.isVoice) continue;
                if (!GetData(cue, sampleRate, clipCache, out var data, out int ch, out int srcRate)) continue;
                AddCue(outBuf, frames, sampleRate, data, ch, srcRate, cue.start, cue.volume * Bus(cue.bus), cue.noDuck ? null : env, cue.noDuck ? 0f : Mathf.Clamp01(musicDuck), null, blockLen);
            }

            // master chain (Polybox): OUT_VOL, then the safety limiter (catches stacked peaks), then a hard clip guard
            // (the limiter's 6 ms look-ahead delay is compensated so the voices stay frame-exact with the picture)
            int pd = (int)(0.006f * sampleRate);
            var L = new float[frames + pd]; var R = new float[frames + pd];
            for (int i = 0; i < frames; i++) { L[i] = outBuf[2 * i] * OutVol * Master; R[i] = outBuf[2 * i + 1] * OutVol * Master; }
            SafetyLimiter(sampleRate).Process(L, R, 0, frames + pd);
            for (int i = 0; i < frames; i++) { outBuf[2 * i] = Mathf.Clamp(L[i + pd], -1f, 1f); outBuf[2 * i + 1] = Mathf.Clamp(R[i + pd], -1f, 1f); }
            return outBuf;
        }

        static bool GetData(AudioCue cue, int mixRate, Dictionary<AudioClip, float[]> cache, out float[] data, out int channels, out int rate)
        {
            data = null; channels = 1; rate = mixRate;
            if (cue.mono != null && cue.mono.Length > 0)
            {
                data = cue.mono; channels = 1; rate = cue.rate > 0 ? cue.rate : mixRate;
                return true;
            }
            var clip = cue.clip;
            if (clip == null || clip.samples <= 0) return false;
            channels = Mathf.Max(1, clip.channels);
            rate = clip.frequency > 0 ? clip.frequency : mixRate;
            if (!cache.TryGetValue(clip, out data))
            {
                if (clip.loadState != AudioDataLoadState.Loaded) clip.LoadAudioData();
                data = new float[clip.samples * channels];
                if (!clip.GetData(data, 0))
                {
                    Debug.LogWarning("[AudioMix] GetData failed for clip '" + clip.name + "' (needs Decompress On Load).");
                    data = null;
                }
                cache[clip] = data;
            }
            return data != null;
        }

        /// <summary>Adds a (possibly multi-channel, other-rate) source into the interleaved stereo buffer with linear resampling.</summary>
        static void AddCue(float[] outBuf, int frames, int mixRate, float[] data, int ch, int srcRate, float start, float volume,
                           float[] duckEnv, float duck, float[] measure, int blockLen)
        {
            int srcFrames = data.Length / ch;
            if (srcFrames == 0 || volume == 0f) return;
            double ratio = srcRate / (double)mixRate;
            double startF = start * (double)mixRate;
            double lenOut = srcFrames / ratio;
            int j0 = Math.Max(0, (int)Math.Ceiling(startF));
            int j1 = (int)Math.Min(frames, Math.Floor(startF + lenOut));
            int envLast = duckEnv != null ? duckEnv.Length - 1 : 0;
            for (int j = j0; j < j1; j++)
            {
                double sp = (j - startF) * ratio;
                if (sp < 0) sp = 0;
                int s0 = (int)sp;
                if (s0 >= srcFrames) break;
                int s1 = s0 + 1 < srcFrames ? s0 + 1 : s0;
                float f = (float)(sp - s0);
                float l, r;
                if (ch == 1)
                {
                    float a = data[s0], b = data[s1];
                    l = r = a + (b - a) * f;
                }
                else
                {
                    int i0 = s0 * ch, i1 = s1 * ch;
                    float a = data[i0], b = data[i1];
                    l = a + (b - a) * f;
                    a = data[i0 + 1]; b = data[i1 + 1];
                    r = a + (b - a) * f;
                }
                float g = volume;
                if (duckEnv != null && duck > 0f)
                {
                    float x = j / (float)blockLen;
                    int k = (int)x;
                    float ev;
                    if (k >= envLast) ev = duckEnv[envLast];
                    else ev = duckEnv[k] + (duckEnv[k + 1] - duckEnv[k]) * (x - k);
                    g *= 1f - duck * ev;
                }
                l *= g; r *= g;
                outBuf[2 * j] += l;
                outBuf[2 * j + 1] += r;
                if (measure != null)
                {
                    int k = j / blockLen;
                    if (k < measure.Length)
                    {
                        float m = Math.Max(Math.Abs(l), Math.Abs(r));
                        if (m > measure[k]) measure[k] = m;
                    }
                }
            }
        }

        // ---------------- loader ----------------
        /// <summary>Loads an audio file (mp3 / wav / ogg / aiff) fully decompressed so GetData works.</summary>
        public static IEnumerator LoadClip(string path, Action<AudioClip, string> done)
        {
            if (string.IsNullOrEmpty(path)) { done?.Invoke(null, "No audio path"); yield break; }
            string ext = Path.GetExtension(path).ToLowerInvariant();
            AudioType type;
            switch (ext)
            {
                case ".mp3": type = AudioType.MPEG; break;
                case ".wav": type = AudioType.WAV; break;
                case ".ogg": type = AudioType.OGGVORBIS; break;
                case ".aif":
                case ".aiff": type = AudioType.AIFF; break;
                default: type = AudioType.UNKNOWN; break;
            }
            string uri;
            if (path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
                uri = path;
            else
            {
                if (!File.Exists(path)) { done?.Invoke(null, "Audio file not found: " + path); yield break; }
                uri = new Uri(Path.GetFullPath(path)).AbsoluteUri;
            }

            var req = UnityWebRequestMultimedia.GetAudioClip(uri, type);
            var dh = (DownloadHandlerAudioClip)req.downloadHandler;
            dh.streamAudio = false;
            dh.compressed = false; // decompress on load -> GetData works

            yield return req.SendWebRequest();

            AudioClip clip = null;
            string err = null;
            try
            {
                if (req.result != UnityWebRequest.Result.Success)
                    err = "Could not load audio '" + path + "': " + req.error;
                else
                {
                    clip = DownloadHandlerAudioClip.GetContent(req);
                    if (clip == null) err = "Could not decode audio '" + path + "'";
                    else clip.name = Path.GetFileNameWithoutExtension(path);
                }
            }
            catch (Exception e) { err = "Could not load audio '" + path + "': " + e.Message; clip = null; }
            finally { req.Dispose(); }

            if (clip != null && clip.loadState != AudioDataLoadState.Loaded && clip.loadState != AudioDataLoadState.Failed)
            {
                clip.LoadAudioData();
                float t0 = Time.realtimeSinceStartup;
                while (clip.loadState == AudioDataLoadState.Loading && Time.realtimeSinceStartup - t0 < 30f) yield return null;
            }
            if (clip != null && clip.loadState == AudioDataLoadState.Failed) { err = "Could not decode audio '" + path + "'"; clip = null; }
            done?.Invoke(clip, err);
        }
    }
}
