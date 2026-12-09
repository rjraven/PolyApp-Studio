// Note voices for the offline music render: sampled orchestra notes (orchNote), Web Audio style oscillators (osc0)
// and filtered noise bursts (nz0). Each note renders itself into a small local buffer; MusicRender sums them into buses.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace PolyApp
{
    public abstract class MNote
    {
        public int bus;            // MusicRender.BusDirect / BusSamples / BusOut / BusMel
        public float wet;          // reverb send gain (0 = none)
        public double t0, t1;      // active window, timeline seconds
        public bool stereo;        // false: mono note (upmixed L = R)
        /// <summary>Render absolute frames [f0, f0 + n) into L (and R when stereo).</summary>
        public abstract void Render(float[] L, float[] R, long f0, int n, int sr);

        [ThreadStatic] static float[] s1, s2, s3;
        protected static float[] Scratch1(int n) { if (s1 == null || s1.Length < n) s1 = new float[Math.Max(n, 4096)]; return s1; }
        protected static float[] Scratch2(int n) { if (s2 == null || s2.Length < n) s2 = new float[Math.Max(n, 4096)]; return s2; }
        protected static float[] Scratch3(int n) { if (s3 == null || s3.Length < n) s3 = new float[Math.Max(n, 4096)]; return s3; }
    }

    /// <summary>One real recorded note (Polybox orchNote): sample playback at a pitch ratio, gain envelope,
    /// velocity-dependent lowpass, stereo seat; long notes chain overlapping copies with a crossfade.</summary>
    public sealed class OrchNote : MNote
    {
        public float[] data; public int srcRate; public double rate, bufDur;
        public AParam gain;
        public bool hasLp; public double lpFreq;
        public double pan;
        public struct Seg { public double start, offset, stop; public AParam g; }
        public readonly List<Seg> segs = new List<Seg>(2);

        public override void Render(float[] L, float[] R, long f0, int n, int sr)
        {
            double dt = 1.0 / sr;
            var sum = Scratch1(n); Array.Clear(sum, 0, n);
            var gs = Scratch2(n);
            int frames = data.Length;
            foreach (var s in segs)
            {
                if (s.g != null) s.g.Fill(gs, n, f0 * dt, dt);
                for (int i = 0; i < n; i++)
                {
                    double t = (f0 + i) * dt;
                    if (t < s.start || t >= s.stop) continue;
                    double pos = (s.offset + (t - s.start) * rate) * srcRate;
                    int p0 = (int)pos; if (p0 >= frames) continue;
                    float fr = (float)(pos - p0);
                    float a = data[p0], b = p0 + 1 < frames ? data[p0 + 1] : 0f;
                    float v = a + (b - a) * fr;
                    sum[i] += s.g != null ? v * gs[i] : v;
                }
            }
            gain.Fill(gs, n, f0 * dt, dt);
            var bq = hasLp ? Biquad.Make("lowpass", lpFreq, .5, sr) : default;
            double x = (MusicUtil.Clamp(pan, -1, 1) + 1) / 2;
            float gl = (float)Math.Cos(x * Math.PI / 2), gr = (float)Math.Sin(x * Math.PI / 2);
            for (int i = 0; i < n; i++)
            {
                float v = sum[i] * gs[i];
                if (hasLp) v = bq.Process(v);
                L[i] = v * gl; R[i] = v * gr;
            }
        }
    }

    /// <summary>Web Audio OscillatorNode (band-limited sine / square / sawtooth / triangle, normalised like Chromium's
    /// PeriodicWave) with optional exponential pitch slide and lowpass, through a gain envelope.</summary>
    public sealed class OscNote : MNote
    {
        public int type;          // 0 sine, 1 square, 2 sawtooth, 3 triangle
        public AParam freq, gain;
        public double detuneMul = 1;
        public bool hasLp; public double lpFreq, lpQ;
        const float BandLimitNorm = 0.8482f;   // 1 / Gibbs peak of Chromium's band-limited square/saw tables

        public static int TypeOf(string s) => s == "square" ? 1 : s == "sawtooth" ? 2 : s == "triangle" ? 3 : 0;

        static double Blep(double t, double dt)
        {
            if (t < dt) { t /= dt; return t + t - t * t - 1; }
            if (t > 1 - dt) { t = (t - 1) / dt; return t * t + t + t + 1; }
            return 0;
        }

        public override void Render(float[] L, float[] R, long f0, int n, int sr)
        {
            double dt = 1.0 / sr;
            var fq = Scratch1(n); var gs = Scratch2(n);
            freq.Fill(fq, n, f0 * dt, dt); gain.Fill(gs, n, f0 * dt, dt);
            var bq = hasLp ? Biquad.Make("lowpass", lpFreq, lpQ, sr) : default;
            long startF = (long)Math.Ceiling(t0 * sr - 1e-9), stopF = (long)Math.Ceiling(t1 * sr - 1e-9);
            double ph = 0;
            for (int i = 0; i < n; i++)
            {
                long f = f0 + i;
                if (f < startF || f >= stopF) { L[i] = hasLp ? bq.Process(0) : 0; continue; }
                double inc = fq[i] * detuneMul * dt; if (inc > 0.5) inc = 0.5; if (inc < 0) inc = 0;
                double v;
                switch (type)
                {
                    case 1: v = (ph < .5 ? 1 : -1) + Blep(ph, inc) - Blep((ph + .5) % 1.0, inc); v *= BandLimitNorm; break;
                    case 2: { double q = (ph + .5) % 1.0; v = (2 * q - 1 - Blep(q, inc)) * BandLimitNorm; break; }
                    case 3: v = ph < .25 ? 4 * ph : ph < .75 ? 2 - 4 * ph : 4 * ph - 4; break;
                    default: v = Math.Sin(2 * Math.PI * ph); break;
                }
                ph += inc; if (ph >= 1) ph -= 1;
                float s = (float)v;
                if (hasLp) s = bq.Process(s);
                L[i] = s * gs[i];
            }
        }
    }

    /// <summary>Polybox nz0: the shared 1 s noise buffer from an offset, filtered, with an exponential decay.</summary>
    public sealed class NoiseNote : MNote
    {
        public float[] noise; public double offset; public string ftype; public double f, q;
        public AParam gain;

        public override void Render(float[] L, float[] R, long f0, int n, int sr)
        {
            double dt = 1.0 / sr;
            var gs = Scratch2(n);
            gain.Fill(gs, n, f0 * dt, dt);
            var bq = Biquad.Make(ftype, f, q, sr);
            long startF = (long)Math.Ceiling(t0 * sr - 1e-9), stopF = (long)Math.Ceiling(t1 * sr - 1e-9);
            for (int i = 0; i < n; i++)
            {
                long fr = f0 + i; float x = 0;
                if (fr >= startF && fr < stopF)
                {
                    double pos = offset * sr + (fr - startF);
                    int p = (int)pos;
                    if (p < noise.Length) x = noise[p];
                }
                L[i] = bq.Process(x) * gs[i];
            }
        }
    }

    /// <summary>Collects notes per bus and renders them (parallel, summed in creation order so the result is deterministic).</summary>
    public sealed class MusicRender
    {
        public const int BusDirect = 0, BusSamples = 1, BusOut = 2, BusMel = 3, BusCount = 4;
        public readonly int sr;
        public readonly long baseFrame;   // first frame (timeline) of the buses
        public readonly int frames;
        public readonly List<MNote> notes = new List<MNote>(1024);
        public float[][] busL = new float[BusCount][], busR = new float[BusCount][];
        public float[] wetL, wetR;
        public bool hasWet;

        public MusicRender(int sr, long baseFrame, int frames, bool wet)
        {
            this.sr = sr; this.baseFrame = baseFrame; this.frames = Math.Max(0, frames); hasWet = wet;
        }

        public float[] L(int bus) => busL[bus];
        public float[] R(int bus) => busR[bus];

        public void RenderAll(Func<bool> cancelled)
        {
            const int Batch = 48;
            var bufL = new float[Batch][]; var bufR = new float[Batch][];
            var f0s = new long[Batch]; var ns = new int[Batch];
            long endFrame = baseFrame + frames;
            for (int b0 = 0; b0 < notes.Count; b0 += Batch)
            {
                if (cancelled != null && cancelled()) return;
                int cnt = Math.Min(Batch, notes.Count - b0);
                Parallel.For(0, cnt, j =>
                {
                    var nt = notes[b0 + j];
                    long a = Math.Max(baseFrame, (long)Math.Floor(nt.t0 * sr));
                    long b = Math.Min(endFrame, (long)Math.Ceiling(nt.t1 * sr) + 1);
                    int n = (int)Math.Max(0, b - a);
                    f0s[j] = a; ns[j] = n;
                    if (n == 0) return;
                    if (bufL[j] == null || bufL[j].Length < n) { bufL[j] = new float[Math.Max(n, 8192)]; bufR[j] = new float[Math.Max(n, 8192)]; }
                    nt.Render(bufL[j], bufR[j], a, n, sr);
                });
                for (int j = 0; j < cnt; j++)
                {
                    int n = ns[j]; if (n == 0) continue;
                    var nt = notes[b0 + j];
                    var tl = Bus(ref busL[nt.bus]); var tr = Bus(ref busR[nt.bus]);
                    int o = (int)(f0s[j] - baseFrame);
                    var sl = bufL[j]; var srr = nt.stereo ? bufR[j] : bufL[j];
                    for (int i = 0; i < n; i++) { tl[o + i] += sl[i]; tr[o + i] += srr[i]; }
                    if (hasWet && nt.wet != 0)
                    {
                        var wl = Bus(ref wetL); var wr = Bus(ref wetR); float w = nt.wet;
                        for (int i = 0; i < n; i++) { wl[o + i] += sl[i] * w; wr[o + i] += srr[i] * w; }
                    }
                }
            }
        }

        float[] Bus(ref float[] b) => b ??= new float[frames];
    }
}
