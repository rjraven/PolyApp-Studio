// Offline MP4 export by stepping the timeline frame by frame.
// H.264: Unity's MediaEncoder (editor only). AV1 (like Polybox's AV1 option): raw frames piped into ffmpeg (Ffmpeg.cs),
// bitrate rule copied from Polybox (normal / high / max quality, AV1 = 55 % of the H.264 bits).
using System;
using System.Collections;
using System.IO;
using System.Text;
using UnityEngine;
#if UNITY_EDITOR
using Unity.Collections;
using UnityEditor.Media;
#endif

namespace PolyApp
{
    public class ExportJob
    {
        public string path;
        public int width = 1080, height = 1920, fps = 60;
        public float duration;
        /// <summary>Sets the scene to time t (Director.Evaluate).</summary>
        public Action<float> renderAt;
        /// <summary>Camera to render; its targetTexture is swapped for the export RT during the export.</summary>
        public Camera camera;
        /// <summary>Interleaved stereo, may be null (silence).</summary>
        public float[] audioStereo;
        public int audioRate = 48000;
        /// <summary>"h264" or "av1".</summary>
        public string codec = "h264";
        /// <summary>"normal", "high" (default, like Polybox) or "max".</summary>
        public string quality = "high";
        /// <summary>Film grain / VHS look: needs more bits (Polybox rule).</summary>
        public bool grainy;
        /// <summary>Filled in: what was used, e.g. "AV1 · NVIDIA GPU · 22 Mbps".</summary>
        public string info;
        public Action<float, string> progress;
        public bool cancel;
        public string error;
        public bool done;
    }

    public static class VideoExporter
    {
        /// <summary>PolyPaths.Exports/&lt;sanitized title&gt;_&lt;yyyyMMdd_HHmmss&gt;.mp4</summary>
        public static string DefaultPath(string title)
        {
            var sb = new StringBuilder();
            var bad = Path.GetInvalidFileNameChars();
            foreach (char c in (title ?? "").Trim())
            {
                if (Array.IndexOf(bad, c) >= 0 || char.IsWhiteSpace(c) || c == '.') sb.Append('_');
                else sb.Append(c);
            }
            string name = sb.ToString().Trim('_');
            if (name.Length == 0) name = "video";
            if (name.Length > 60) name = name.Substring(0, 60);
            return Path.Combine(PolyPaths.Exports, name + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".mp4");
        }

#if !UNITY_EDITOR
        public static IEnumerator Run(ExportJob job)
        {
            if (job != null) { job.error = "Export needs the Unity Editor"; job.done = true; }
            yield break;
        }
#else
        /// <summary>All export resources, so they can be released from any path (done, cancel, exception).</summary>
        sealed class Session
        {
            public ExportJob job;
            public MediaEncoder encoder;
            public RenderTexture rt;
            public Texture2D tex;
            public RenderTexture prevTarget;
            public bool swapped;
            public NativeArray<float> audioBuf;
            public int frames;
            public int audioRate;
            public bool finished;
            // AV1 through ffmpeg
            public System.Diagnostics.Process ff;
            public Stream ffIn;
            public byte[] frameBytes;
            public string wavPath;
            public readonly StringBuilder ffLog = new StringBuilder();
            public bool UseFfmpeg => job.codec == "av1";

            public void Begin()
            {
                var j = job;
                if (j.camera == null) throw new Exception("No camera to render");
                if (j.renderAt == null) throw new Exception("No renderAt callback");
                if (string.IsNullOrEmpty(j.path)) j.path = DefaultPath("video");
                if (!j.path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)) j.path += ".mp4";
                string dir = Path.GetDirectoryName(Path.GetFullPath(j.path));
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                if (File.Exists(j.path)) File.Delete(j.path);

                j.fps = Mathf.Clamp(j.fps <= 0 ? 60 : j.fps, 1, 240);
                j.width = Mathf.Max(2, j.width & ~1);
                j.height = Mathf.Max(2, j.height & ~1);
                audioRate = j.audioRate > 0 ? j.audioRate : 48000;
                frames = Mathf.Max(1, Mathf.CeilToInt(j.duration * j.fps - 1e-4f));

                rt = new RenderTexture(j.width, j.height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default)
                {
                    antiAliasing = 4,
                    name = "PolyExportRT",
                };
                rt.Create();
                tex = new Texture2D(j.width, j.height, TextureFormat.RGBA32, false) { name = "PolyExportFrame" };

                prevTarget = j.camera.targetTexture;
                j.camera.targetTexture = rt;
                j.camera.ResetAspect();
                swapped = true;

                if (UseFfmpeg) { StartFfmpeg(); return; }

                var vAttr = new VideoTrackAttributes
                {
                    frameRate = new MediaRational(j.fps),
                    width = (uint)j.width,
                    height = (uint)j.height,
                    includeAlpha = false,
                    bitRateMode = UnityEditor.VideoBitrateMode.High,
                };
                var aAttr = new AudioTrackAttributes
                {
                    sampleRate = new MediaRational(audioRate),
                    channelCount = 2,
                    language = "en",
                };
                encoder = new MediaEncoder(j.path, vAttr, aAttr);
                j.info = $"H.264 · {j.width}×{j.height} · {j.fps} fps";

                int maxChunk = Mathf.CeilToInt(audioRate / (float)j.fps) + 2;
                audioBuf = new NativeArray<float>(maxChunk * 2, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            }

            void StartFfmpeg()
            {
                var j = job;
                if (Ffmpeg.Exe == null) throw new Exception("AV1 needs ffmpeg — Export tab > Get ffmpeg");
                string enc = Ffmpeg.Av1Encoder;
                if (enc == null) throw new Exception("this ffmpeg has no working AV1 encoder");
                long br = Ffmpeg.Bitrate(j.width, j.height, j.fps, j.quality, j.grainy, true);

                // the mixed sound goes in as a 48 kHz 16-bit WAV next to the export
                wavPath = Path.Combine(Application.temporaryCachePath, "polyapp_export_audio.wav");
                WriteWav(wavPath, j.audioStereo, audioRate, j.duration);

                string vf = "vflip"; // ReadPixels rows are bottom-up
                string args = "-hide_banner -loglevel error -y " +
                              $"-f rawvideo -pix_fmt rgba -s {j.width}x{j.height} -r {j.fps} -i - " +
                              $"-i \"{wavPath}\" -map 0:v -map 1:a -vf {vf} -pix_fmt yuv420p " +
                              Ffmpeg.Av1Args(enc, br, j.fps) +
                              " -color_primaries bt709 -color_trc bt709 -colorspace bt709 " +
                              "-c:a aac -b:a 192k -ar 48000 -movflags +faststart -shortest " +
                              $"\"{j.path}\"";
                var psi = new System.Diagnostics.ProcessStartInfo(Ffmpeg.Exe, args)
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardInput = true, RedirectStandardError = true, RedirectStandardOutput = true,
                };
                ff = System.Diagnostics.Process.Start(psi);
                ff.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (ffLog) { if (ffLog.Length < 8000) ffLog.AppendLine(e.Data); } };
                ff.OutputDataReceived += (_, e) => { };
                ff.BeginErrorReadLine(); ff.BeginOutputReadLine();
                ffIn = ff.StandardInput.BaseStream;
                frameBytes = new byte[j.width * j.height * 4];
                j.info = $"AV1 · {Ffmpeg.Pretty(enc)} · {br / 1e6:0} Mbps · {j.width}×{j.height} · {j.fps} fps";
            }

            static void WriteWav(string path, float[] st, int rate, float dur)
            {
                int frames = Mathf.CeilToInt(dur * rate);
                using (var w = new BinaryWriter(File.Create(path)))
                {
                    int bytes = frames * 4;
                    w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + bytes); w.Write(Encoding.ASCII.GetBytes("WAVE"));
                    w.Write(Encoding.ASCII.GetBytes("fmt ")); w.Write(16); w.Write((short)1); w.Write((short)2);
                    w.Write(rate); w.Write(rate * 4); w.Write((short)4); w.Write((short)16);
                    w.Write(Encoding.ASCII.GetBytes("data")); w.Write(bytes);
                    var buf = new byte[4096 * 4]; int bi = 0;
                    for (int i = 0; i < frames * 2; i++)
                    {
                        float v = st != null && i < st.Length ? st[i] : 0f;
                        short sv = (short)Mathf.Clamp(Mathf.RoundToInt(v * 32767f), -32768, 32767);
                        buf[bi++] = (byte)sv; buf[bi++] = (byte)(sv >> 8);
                        if (bi == buf.Length) { w.Write(buf, 0, bi); bi = 0; }
                    }
                    if (bi > 0) w.Write(buf, 0, bi);
                }
            }

            /// <summary>AV1: close the pipe and wait for ffmpeg to write the file.</summary>
            public IEnumerator FinishFfmpeg()
            {
                if (ff == null) yield break;
                try { ffIn.Flush(); ffIn.Close(); } catch { }
                ffIn = null;
                while (!ff.HasExited) { job.progress?.Invoke(1f, "Finishing AV1 file…"); yield return null; }
                if (ff.ExitCode != 0) job.error = "ffmpeg failed: " + LastLines();
            }

            public string LastLines()
            {
                string s; lock (ffLog) s = ffLog.ToString().Trim();
                if (s.Length > 600) s = s.Substring(s.Length - 600);
                return s.Length > 0 ? s : "exit code " + (ff != null && ff.HasExited ? ff.ExitCode.ToString() : "?");
            }

            static long SampleAt(int frame, int rate, int fps) => (long)Math.Round(frame * (double)rate / fps);

            /// <summary>Pose the scene for frame i. Unity skins characters once per frame (after Update), so the frame is
            /// captured one engine frame later (Capture) — rendering right away would show the previous pose.</summary>
            public void Prepare(int i)
            {
                job.renderAt(i / (float)job.fps);
            }

            public void Frame(int i)
            {
                var j = job;
                j.camera.Render();
                UiPass.After(j.camera);
                var prevActive = RenderTexture.active;
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, j.width, j.height), 0, 0, false);
                RenderTexture.active = prevActive;
                if (ff != null)
                {
                    if (ff.HasExited) throw new Exception("ffmpeg stopped: " + LastLines());
                    tex.GetRawTextureData<byte>().CopyTo(frameBytes);
                    ffIn.Write(frameBytes, 0, frameBytes.Length);
                    return; // the audio went in as a WAV
                }
                tex.Apply(false);
                encoder.AddFrame(tex);

                // audio for [i/fps, (i+1)/fps)
                long s0 = SampleAt(i, audioRate, j.fps), s1 = SampleAt(i + 1, audioRate, j.fps);
                int n = (int)(s1 - s0);
                if (n <= 0) return;
                if (n * 2 > audioBuf.Length)
                {
                    audioBuf.Dispose();
                    audioBuf = new NativeArray<float>(n * 2, Allocator.Persistent, NativeArrayOptions.ClearMemory);
                }
                var src = j.audioStereo;
                int baseIdx = (int)(s0 * 2);
                int count = n * 2;
                for (int k = 0; k < count; k++)
                {
                    int si = baseIdx + k;
                    audioBuf[k] = src != null && si < src.Length ? src[si] : 0f;
                }
                if (count == audioBuf.Length) encoder.AddSamples(audioBuf);
                else encoder.AddSamples(audioBuf.GetSubArray(0, count));
            }

            /// <summary>Release everything. deleteFile removes the partial MP4.</summary>
            public void Cleanup(bool deleteFile)
            {
                if (finished) return;
                finished = true;
                try { encoder?.Dispose(); } catch (Exception e) { Debug.LogWarning("[Export] encoder dispose: " + e.Message); }
                encoder = null;
                if (ff != null)
                {
                    try { ffIn?.Close(); } catch { }
                    try { if (!ff.HasExited) { if (deleteFile) ff.Kill(); else ff.WaitForExit(30000); } } catch { }
                    try { ff.WaitForExit(5000); ff.Dispose(); } catch { }
                    ff = null;
                }
                try { if (wavPath != null && File.Exists(wavPath)) File.Delete(wavPath); } catch { }
                if (audioBuf.IsCreated) audioBuf.Dispose();
                if (swapped && job.camera != null)
                {
                    job.camera.targetTexture = prevTarget;
                    job.camera.ResetAspect();
                }
                swapped = false;
                if (RenderTexture.active == rt) RenderTexture.active = null;
                if (rt != null) { rt.Release(); Kill(rt); rt = null; }
                if (tex != null) { Kill(tex); tex = null; }
                if (deleteFile && !string.IsNullOrEmpty(job.path))
                {
                    try { if (File.Exists(job.path)) File.Delete(job.path); }
                    catch (Exception e) { Debug.LogWarning("[Export] could not delete partial file: " + e.Message); }
                }
            }

            static void Kill(UnityEngine.Object o)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(o);
                else UnityEngine.Object.DestroyImmediate(o);
            }
        }

        public static IEnumerator Run(ExportJob job)
        {
            if (job == null) yield break;
            job.error = null;
            job.done = false;

            var s = new Session { job = job };
            try { s.Begin(); }
            catch (Exception e)
            {
                job.error = "Export failed to start: " + e.Message;
                Debug.LogException(e);
                s.Cleanup(true);
                job.done = true;
                yield break;
            }

            int n = s.frames;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            bool ok = true, completed = false;
            // try/finally (no catch) may contain yield; the finally also runs if the iterator is disposed early.
            try
            {
                for (int i = 0; i < n; i++)
                {
                    if (job.cancel) { job.error = "Export cancelled"; ok = false; break; }
                    bool prepared = true;
                    try { s.Prepare(i); }
                    catch (Exception e)
                    {
                        job.error = "Export failed at frame " + i + ": " + e.Message;
                        Debug.LogException(e);
                        ok = false; prepared = false;
                    }
                    if (!prepared) break;
                    yield return null; // let Unity skin the characters with this frame's pose
                    try { s.Frame(i); }
                    catch (Exception e)
                    {
                        job.error = "Export failed at frame " + i + ": " + e.Message;
                        Debug.LogException(e);
                        ok = false;
                        break;
                    }

                    if (watch.ElapsedMilliseconds > 50 || (i & 7) == 7 || i == n - 1)
                    {
                        try { job.progress?.Invoke((i + 1) / (float)n, "Rendering frame " + (i + 1) + " of " + n); }
                        catch (Exception e) { Debug.LogException(e); }
                        watch.Reset(); watch.Start();
                    }
                }
                completed = true;
                if (ok && s.UseFfmpeg)
                {
                    yield return s.FinishFfmpeg();
                    if (!string.IsNullOrEmpty(job.error)) ok = false;
                }
            }
            finally
            {
                // runs on normal exit, break, and if the iterator is disposed early
                s.Cleanup(!(ok && completed));
            }

            if (ok)
            {
                try { job.progress?.Invoke(1f, "Saved " + job.path); } catch (Exception e) { Debug.LogException(e); }
            }
            job.done = true;
        }
#endif
    }
}
