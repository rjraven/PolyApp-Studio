// Offline DSP building blocks for the music engine: a faithful C# port of the Web Audio pieces Polybox Studio uses
// (AudioParam automation, BiquadFilter, band-limited OscillatorNode, StereoPanner, AudioBufferSource playback,
// ConvolverNode with Chromium's IR normalisation, DynamicsCompressorNode = Chromium's compressor kernel).
// Everything here is plain C# (no Unity API) so it can run on worker threads.
using System;
using System.Collections.Generic;

namespace PolyApp
{
    /// <summary>Polybox's tiny helpers (01_util_render.js): mulberry32 rng, FNV-1a string hash, pick, clamp.</summary>
    public static class MusicUtil
    {
        public sealed class Rng
        {
            uint a;
            public Rng(uint seed) { a = seed; }
            /// <summary>mulberry32, bit-exact with Polybox rng().</summary>
            public double Next()
            {
                unchecked
                {
                    a = a + 0x6D2B79F5u;
                    uint t = (a ^ (a >> 15)) * (1u | a);
                    t = (t + ((t ^ (t >> 7)) * (61u | t))) ^ t;
                    return (t ^ (t >> 14)) / 4294967296.0;
                }
            }
        }

        public static Rng MakeRng(double seed) => new Rng(unchecked((uint)(long)seed));

        /// <summary>FNV-1a over UTF-16 code units (JS hashStr).</summary>
        public static uint HashStr(string s)
        {
            unchecked
            {
                uint h = 2166136261;
                for (int i = 0; i < s.Length; i++) { h ^= s[i]; h *= 16777619; }
                return h;
            }
        }

        public static T Pick<T>(Rng r, IList<T> arr) => arr[(int)Math.Floor(r.Next() * arr.Count) % arr.Count];
        public static double Clamp(double v, double a, double b) => Math.Max(a, Math.Min(b, v));
        public static double MidiHz(double m) => 440.0 * Math.Pow(2, (m - 69) / 12.0);
        /// <summary>JS Math.round (halves round up).</summary>
        public static double JsRound(double x) => Math.Floor(x + 0.5);
        /// <summary>Positive modulo for ints.</summary>
        public static int Mod(int a, int m) { int r = a % m; return r < 0 ? r + m : r; }

        /// <summary>The 1 s white-noise buffer (makeNoise: rng(99), r*2-1) at the given rate.</summary>
        public static float[] MakeNoise(int sr)
        {
            var d = new float[sr]; var r = new Rng(99);
            for (int i = 0; i < d.Length; i++) d[i] = (float)(r.Next() * 2 - 1);
            return d;
        }

        /// <summary>hallImpulse(ctx, secs): stereo noise IR with a (1-x)^2.6 decay and 12 ms fade-in, rng(4242).</summary>
        public static void HallImpulse(int sr, double secs, out float[] l, out float[] r)
        {
            int n = (int)Math.Floor(sr * secs);
            l = new float[n]; r = new float[n];
            var g = new Rng(4242);
            double fade = sr * .012;
            for (int c = 0; c < 2; c++)
            {
                var d = c == 0 ? l : r;
                for (int i = 0; i < n; i++)
                    d[i] = (float)((g.Next() * 2 - 1) * Math.Pow(1 - i / (double)n, 2.6) * (i < fade ? i / fade : 1));
            }
        }
    }

    /// <summary>AudioParam automation timeline (setValueAtTime / linearRamp / exponentialRamp / setTargetAtTime),
    /// evaluated the way Web Audio does for events that were all scheduled before rendering started.</summary>
    public sealed class AParam
    {
        const int SET = 0, LIN = 1, EXP = 2, TGT = 3;
        struct Ev { public int type; public double t, v, tau; }
        readonly List<Ev> evs = new List<Ev>(6);
        readonly double def;
        double[] vBefore;   // value at each event's time from the events before it
        bool dirty = true;

        public AParam(double defaultValue) { def = defaultValue; }
        public bool Empty => evs.Count == 0;

        void Add(Ev e)
        {
            int i = evs.Count;
            while (i > 0 && evs[i - 1].t > e.t) i--;
            evs.Insert(i, e); dirty = true;
        }
        public AParam Set(double v, double t) { Add(new Ev { type = SET, t = t, v = v }); return this; }
        public AParam Lin(double v, double t) { Add(new Ev { type = LIN, t = t, v = v }); return this; }
        public AParam Exp(double v, double t) { Add(new Ev { type = EXP, t = t, v = v }); return this; }
        public AParam Target(double v, double t, double tau) { Add(new Ev { type = TGT, t = t, v = v, tau = Math.Max(1e-9, tau) }); return this; }

        void Prepare()
        {
            if (!dirty) return;
            int n = evs.Count;
            vBefore = new double[n];
            for (int i = 0; i < n; i++)
            {
                if (i == 0) { vBefore[i] = def; continue; }
                var p = evs[i - 1];
                if (p.type == TGT) vBefore[i] = p.v + (vBefore[i - 1] - p.v) * Math.Exp(-(evs[i].t - p.t) / p.tau);
                else vBefore[i] = p.v;
            }
            dirty = false;
        }

        // start point (T0, V0) of a ramp at index k
        void RampStart(int k, out double t0, out double v0)
        {
            if (k == 0) { t0 = 0; v0 = def; return; }
            var p = evs[k - 1];
            t0 = p.t;
            v0 = p.type == TGT ? vBefore[k - 1] : p.v; // a ramp after a not-yet-started setTarget replaces it
        }

        public double ValueAt(double t)
        {
            Prepare();
            int n = evs.Count, k = 0;
            while (k < n && evs[k].t <= t) k++;
            if (k < n && (evs[k].type == LIN || evs[k].type == EXP)) return RampValue(k, t);
            if (k == 0) return def;
            var p = evs[k - 1];
            if (p.type == TGT) return p.v + (vBefore[k - 1] - p.v) * Math.Exp(-(t - p.t) / p.tau);
            return p.v;
        }

        double RampValue(int k, double t)
        {
            RampStart(k, out double t0, out double v0);
            var e = evs[k];
            double span = e.t - t0;
            if (span <= 0) return e.v;
            double u = (t - t0) / span; if (u < 0) u = 0;
            if (e.type == LIN) return v0 + (e.v - v0) * u;
            if (v0 == 0 || v0 * e.v <= 0) return v0;
            return v0 * Math.Pow(e.v / v0, u);
        }

        /// <summary>Fills dst[0..count) with the value at times tStart + i * dt.</summary>
        public void Fill(float[] dst, int count, double tStart, double dt)
        {
            Prepare();
            int n = evs.Count;
            if (n == 0) { for (int i = 0; i < count; i++) dst[i] = (float)def; return; }
            int k = 0, idx = 0;
            while (idx < count)
            {
                double t = tStart + idx * dt;
                while (k < n && evs[k].t <= t) k++;
                int end = count;
                if (k < n)
                {
                    double e = Math.Ceiling((evs[k].t - tStart) / dt);
                    if (e < end) end = Math.Max(idx + 1, (int)e);
                }
                if (k < n && (evs[k].type == LIN || evs[k].type == EXP))
                {
                    RampStart(k, out double t0, out double v0);
                    var ev = evs[k]; double span = ev.t - t0;
                    if (ev.type == LIN || span <= 0)
                    {
                        for (int i = idx; i < end; i++)
                        {
                            double u = span <= 0 ? 1 : (tStart + i * dt - t0) / span; if (u < 0) u = 0;
                            dst[i] = (float)(v0 + (ev.v - v0) * u);
                        }
                    }
                    else if (v0 == 0 || v0 * ev.v <= 0) { for (int i = idx; i < end; i++) dst[i] = (float)v0; }
                    else
                    {
                        double ratio = ev.v / v0, u0 = (tStart + idx * dt - t0) / span; if (u0 < 0) u0 = 0;
                        double v = v0 * Math.Pow(ratio, u0), step = Math.Pow(ratio, dt / span);
                        for (int i = idx; i < end; i++) { dst[i] = (float)v; v *= step; }
                    }
                }
                else if (k == 0) { for (int i = idx; i < end; i++) dst[i] = (float)def; }
                else
                {
                    var p = evs[k - 1];
                    if (p.type == TGT)
                    {
                        double d0 = (vBefore[k - 1] - p.v) * Math.Exp(-(tStart + idx * dt - p.t) / p.tau), f = Math.Exp(-dt / p.tau);
                        for (int i = idx; i < end; i++) { dst[i] = (float)(p.v + d0); d0 *= f; }
                    }
                    else { float v = (float)p.v; for (int i = idx; i < end; i++) dst[i] = v; }
                }
                idx = end;
            }
        }
    }

    /// <summary>Web Audio BiquadFilterNode (Chromium coefficients; lowpass/highpass Q in dB, bandpass Q linear).</summary>
    public struct Biquad
    {
        double b0, b1, b2, a1, a2, x1, x2, y1, y2;

        public static Biquad Make(string type, double freq, double q, int sr)
        {
            var f = new Biquad();
            double nyq = sr * 0.5, cutoff = MusicUtil.Clamp(freq / nyq, 0, 1);
            double B0, B1, B2, A0, A1, A2;
            if (type == "bandpass")
            {
                if (cutoff > 0 && cutoff < 1)
                {
                    if (q > 0)
                    {
                        double w0 = Math.PI * cutoff, alpha = Math.Sin(w0) / (2 * q), k = Math.Cos(w0);
                        B0 = alpha; B1 = 0; B2 = -alpha; A0 = 1 + alpha; A1 = -2 * k; A2 = 1 - alpha;
                    }
                    else { B0 = 1; B1 = 0; B2 = 0; A0 = 1; A1 = 0; A2 = 0; }
                }
                else { B0 = 0; B1 = 0; B2 = 0; A0 = 1; A1 = 0; A2 = 0; }
            }
            else
            {
                bool hp = type == "highpass";
                if (cutoff >= 1)
                {
                    if (hp) { B0 = 0; B1 = 0; B2 = 0; } else { B0 = 1; B1 = 0; B2 = 0; }
                    A0 = 1; A1 = 0; A2 = 0;
                }
                else if (cutoff > 0)
                {
                    double res = Math.Pow(10, q / 20), theta = Math.PI * cutoff, alpha = Math.Sin(theta) / (2 * res), cosw = Math.Cos(theta);
                    double beta = hp ? (1 + cosw) / 2 : (1 - cosw) / 2;
                    B0 = beta; B1 = hp ? -2 * beta : 2 * beta; B2 = beta; A0 = 1 + alpha; A1 = -2 * cosw; A2 = 1 - alpha;
                }
                else
                {
                    if (hp) { B0 = 1; B1 = 0; B2 = 0; } else { B0 = 0; B1 = 0; B2 = 0; }
                    A0 = 1; A1 = 0; A2 = 0;
                }
            }
            f.b0 = B0 / A0; f.b1 = B1 / A0; f.b2 = B2 / A0; f.a1 = A1 / A0; f.a2 = A2 / A0;
            return f;
        }

        public float Process(float x)
        {
            double y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
            x2 = x1; x1 = x; y2 = y1; y1 = y;
            return (float)y;
        }
    }

    /// <summary>Chromium's DynamicsCompressorKernel (the engine behind DynamicsCompressorNode), stereo, offline.</summary>
    public sealed class WebCompressor
    {
        readonly float dbThreshold, dbKnee, ratio, attack, release, sr;
        float linearThreshold, kneeThresholdDb, kneeThreshold, yKneeThresholdDb, K, slope;
        const float PiOver2 = (float)(Math.PI / 2);

        public WebCompressor(float thresholdDb, float kneeDb, float ratio, float attack, float release, int sampleRate)
        {
            dbThreshold = thresholdDb; dbKnee = kneeDb; this.ratio = ratio; this.attack = attack; this.release = release; sr = sampleRate;
            linearThreshold = DbToLin(dbThreshold);
            slope = 1 / ratio;
            K = KAtSlope(1 / ratio);
            kneeThresholdDb = dbThreshold + dbKnee;
            kneeThreshold = DbToLin(kneeThresholdDb);
            yKneeThresholdDb = LinToDb(KneeCurve(kneeThreshold, K));
        }

        static float DbToLin(float db) => (float)Math.Pow(10, 0.05 * db);
        static float LinToDb(float lin) => lin <= 0 ? -1000f : 20f * (float)Math.Log10(lin);

        float KneeCurve(float x, float k)
        {
            if (x < linearThreshold) return x;
            return linearThreshold + (1 - (float)Math.Exp(-k * (x - linearThreshold))) / k;
        }
        float Saturate(float x, float k)
        {
            if (x < kneeThreshold) return KneeCurve(x, k);
            float xDb = LinToDb(x), yDb = yKneeThresholdDb + slope * (xDb - kneeThresholdDb);
            return DbToLin(yDb);
        }
        float SlopeAt(float x, float k)
        {
            if (x < linearThreshold) return 1;
            float x2 = x * 1.001f, xDb = LinToDb(x), x2Db = LinToDb(x2);
            float yDb = LinToDb(KneeCurve(x, k)), y2Db = LinToDb(KneeCurve(x2, k));
            return (y2Db - yDb) / (x2Db - xDb);
        }
        float KAtSlope(float desired)
        {
            float x = DbToLin(dbThreshold + dbKnee), minK = 0.1f, maxK = 10000, k = 5;
            for (int i = 0; i < 15; i++)
            {
                float s = SlopeAt(x, k);
                if (s < desired) maxK = k; else minK = k;
                k = (float)Math.Sqrt(minK * maxK);
            }
            return k;
        }

        /// <summary>Gain the compressor applies to a quiet signal (its automatic make-up gain).</summary>
        public float MakeupGain => (float)Math.Pow(1 / Saturate(1, K), 0.6);

        /// <summary>Processes L/R in place (with Chromium's 6 ms pre-delay, i.e. the output is 6 ms late, like the node).</summary>
        public void Process(float[] L, float[] R, int start, int count)
        {
            int preDelay = (int)(0.006f * sr);
            const int MaxPre = 1024, Mask = MaxPre - 1;
            var dl = new float[MaxPre]; var dr = new float[MaxPre];
            int rIdx = 0, wIdx = preDelay;
            float detectorAverage = 0, compressorGain = 1, maxAttackDiffDb = -1;
            float masterLinearGain = MakeupGain; // post gain 0 dB
            float attackFrames = Math.Max(0.001f, attack) * sr, releaseFrames = sr * release;
            float satReleaseFrames = 0.0025f * sr;
            float y1 = releaseFrames * 0.09f, y2 = releaseFrames * 0.16f, y3 = releaseFrames * 0.42f, y4 = releaseFrames * 0.98f;
            float kA = 0.9999999999999998f * y1 + 1.8432219684323923e-16f * y2 - 1.9373394351676423e-16f * y3 + 8.824516011816245e-18f * y4;
            float kB = -1.5788320352845888f * y1 + 2.3305837032074286f * y2 - 0.9141194204840429f * y3 + 0.1623677525612032f * y4;
            float kC = 0.5334142869106424f * y1 - 1.272736789213631f * y2 + 0.9258856042207512f * y3 - 0.18656310191776226f * y4;
            float kD = 0.08783463138207234f * y1 - 0.1694162967925622f * y2 + 0.08588057951595272f * y3 - 0.00429891410546283f * y4;
            float kE = -0.042416883008123074f * y1 + 0.1115693827987602f * y2 - 0.09764676325265872f * y3 + 0.028494263462021576f * y4;
            float k = K;
            const int Div = 32;
            int frame = start, endFrame = start + count;
            while (frame < endFrame)
            {
                if (float.IsNaN(detectorAverage) || float.IsInfinity(detectorAverage)) detectorAverage = 1;
                float desiredGain = detectorAverage;
                float scaledDesired = (float)Math.Asin(desiredGain) / PiOver2;
                float envelopeRate;
                bool isReleasing = scaledDesired > compressorGain;
                float diffDb = LinToDb(compressorGain / scaledDesired);
                if (isReleasing)
                {
                    maxAttackDiffDb = -1;
                    if (float.IsNaN(diffDb) || float.IsInfinity(diffDb)) diffDb = -1;
                    float x = Math.Max(-12f, Math.Min(0f, diffDb));
                    x = 0.25f * (x + 12);
                    float x2 = x * x, x3 = x2 * x, x4 = x2 * x2;
                    float relFrames = kA + kB * x + kC * x2 + kD * x3 + kE * x4;
                    envelopeRate = DbToLin(5f / relFrames);
                }
                else
                {
                    if (float.IsNaN(diffDb) || float.IsInfinity(diffDb)) diffDb = 1;
                    if (maxAttackDiffDb == -1 || maxAttackDiffDb < diffDb) maxAttackDiffDb = diffDb;
                    float eff = Math.Max(0.5f, maxAttackDiffDb);
                    float x = 0.25f / eff;
                    envelopeRate = 1 - (float)Math.Pow(x, 1 / attackFrames);
                }
                int n = Math.Min(Div, endFrame - frame);
                for (int j = 0; j < n; j++, frame++)
                {
                    float l = L[frame], r = R[frame];
                    dl[wIdx] = l; dr[wIdx] = r;
                    float input = Math.Max(Math.Abs(l), Math.Abs(r));
                    float shaped = Saturate(input, k);
                    float atten = input <= 0.0001f ? 1 : shaped / input;
                    float attenDb = Math.Max(2f, -LinToDb(atten));
                    float satRate = DbToLin(attenDb / satReleaseFrames) - 1;
                    float rate = atten > detectorAverage ? satRate : 1;
                    detectorAverage += (atten - detectorAverage) * rate;
                    detectorAverage = Math.Min(1f, detectorAverage);
                    if (float.IsNaN(detectorAverage) || float.IsInfinity(detectorAverage)) detectorAverage = 1;
                    if (envelopeRate < 1) compressorGain += (scaledDesired - compressorGain) * envelopeRate;
                    else { compressorGain *= envelopeRate; compressorGain = Math.Min(1f, compressorGain); }
                    float postWarp = (float)Math.Sin(PiOver2 * compressorGain);
                    float total = masterLinearGain * postWarp;
                    L[frame] = dl[rIdx] * total; R[frame] = dr[rIdx] * total;
                    rIdx = (rIdx + 1) & Mask; wIdx = (wIdx + 1) & Mask;
                }
            }
        }
    }

    /// <summary>ConvolverNode (normalize = true) for a stereo impulse response: L*irL, R*irR. FFT overlap-add, zero latency.</summary>
    public static class Convolver
    {
        /// <summary>Chromium Reverb::CalculateNormalizationScale.</summary>
        public static float NormalizationScale(float[] irL, float[] irR, int sr)
        {
            double power = 0; int len = irL.Length;
            for (int i = 0; i < len; i++) power += irL[i] * (double)irL[i] + irR[i] * (double)irR[i];
            power = Math.Sqrt(power / (2.0 * len));
            if (double.IsNaN(power) || double.IsInfinity(power) || power < 0.000125) power = 0.000125;
            double scale = 1 / power;
            scale *= 0.00125;            // gain calibration
            scale *= 44100.0 / sr;       // sample-rate dependence
            return (float)scale;
        }

        /// <summary>Returns the wet signal (length n) of inL/inR convolved with the (scaled) IR.</summary>
        public static void Convolve(float[] inL, float[] inR, int n, float[] irL, float[] irR, float scale, out float[] outL, out float[] outR)
        {
            outL = new float[n]; outR = new float[n];
            int irLen = irL.Length;
            // last non-silent input frame (skip work on the silent tail)
            int last = n - 1; while (last >= 0 && inL[last] == 0 && inR[last] == 0) last--;
            if (last < 0) return;
            int N = 1 << 18; while (N - irLen + 1 < 65536 || (N < (1 << 20) && N - irLen + 1 < last + 1)) N <<= 1;
            int B = N - irLen + 1;
            // IR spectrum: z = irL + i*irR, then split into HL, HR
            var hr = new double[N]; var hi = new double[N];
            for (int i = 0; i < irLen; i++) { hr[i] = irL[i] * scale; hi[i] = irR[i] * scale; }
            Fft.Transform(hr, hi, false);
            var HLr = new double[N]; var HLi = new double[N]; var HRr = new double[N]; var HRi = new double[N];
            for (int k = 0; k < N; k++)
            {
                int m = (N - k) & (N - 1);
                // X = (Z[k] + conj Z[N-k]) / 2 ; Y = (Z[k] - conj Z[N-k]) / (2i)
                HLr[k] = (hr[k] + hr[m]) * .5; HLi[k] = (hi[k] - hi[m]) * .5;
                HRr[k] = (hi[k] + hi[m]) * .5; HRi[k] = -(hr[k] - hr[m]) * .5;
            }
            var xr = new double[N]; var xi = new double[N];
            for (int b0 = 0; b0 <= last; b0 += B)
            {
                int len = Math.Min(B, n - b0);
                Array.Clear(xr, 0, N); Array.Clear(xi, 0, N);
                for (int i = 0; i < len; i++) { xr[i] = inL[b0 + i]; xi[i] = inR[b0 + i]; }
                Fft.Transform(xr, xi, false);
                for (int k = 0; k <= N / 2; k++)
                {
                    int m = (N - k) & (N - 1);
                    double zr = xr[k], zi = xi[k], wr = xr[m], wi = xi[m];
                    // XL[k], XR[k]
                    double lr = (zr + wr) * .5, li = (zi - wi) * .5;
                    double rr = (zi + wi) * .5, ri = -(zr - wr) * .5;
                    // YL = XL*HL, YR = XR*HR
                    double ylr = lr * HLr[k] - li * HLi[k], yli = lr * HLi[k] + li * HLr[k];
                    double yrr = rr * HRr[k] - ri * HRi[k], yri = rr * HRi[k] + ri * HRr[k];
                    // Z = YL + i*YR at k ; at N-k use conjugate symmetry of YL, YR
                    xr[k] = ylr - yri; xi[k] = yli + yrr;
                    if (m != k) { xr[m] = ylr + yri; xi[m] = -yli + yrr; }
                }
                Fft.Transform(xr, xi, true);
                int outLen = Math.Min(N, n - b0);
                for (int i = 0; i < outLen; i++) { outL[b0 + i] += (float)xr[i]; outR[b0 + i] += (float)xi[i]; }
            }
        }
    }

    /// <summary>Iterative radix-2 complex FFT (inverse is scaled by 1/N).</summary>
    public static class Fft
    {
        public static void Transform(double[] re, double[] im, bool inverse)
        {
            int n = re.Length;
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j) { double t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; }
            }
            for (int len = 2; len <= n; len <<= 1)
            {
                double ang = 2 * Math.PI / len * (inverse ? 1 : -1);
                double wlr = Math.Cos(ang), wli = Math.Sin(ang);
                int half = len >> 1;
                // twiddles for this stage
                var tr = new double[half]; var ti = new double[half];
                double cr = 1, ci = 0;
                for (int k = 0; k < half; k++)
                {
                    tr[k] = cr; ti[k] = ci;
                    if ((k & 63) == 63) { double a = ang * (k + 1); cr = Math.Cos(a); ci = Math.Sin(a); }
                    else { double ncr = cr * wlr - ci * wli; ci = cr * wli + ci * wlr; cr = ncr; }
                }
                for (int i = 0; i < n; i += len)
                {
                    for (int k = 0; k < half; k++)
                    {
                        int a = i + k, b = a + half;
                        double vr = re[b] * tr[k] - im[b] * ti[k], vi = re[b] * ti[k] + im[b] * tr[k];
                        re[b] = re[a] - vr; im[b] = im[a] - vi;
                        re[a] += vr; im[a] += vi;
                    }
                }
            }
            if (inverse) { double s = 1.0 / n; for (int i = 0; i < n; i++) { re[i] *= s; im[i] *= s; } }
        }
    }
}
