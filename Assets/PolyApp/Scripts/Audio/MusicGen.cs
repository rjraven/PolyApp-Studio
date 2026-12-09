// The two note generators: classic generated tracks (musicInto1 body of 08b_music.js) and the composer
// (composeInto of 08bb_compose.js). Line-for-line ports; comments name the Polybox helpers they mirror.
using System;
using System.Collections.Generic;
using static PolyApp.MusicUtil;

namespace PolyApp
{
    public static partial class MusicTracks
    {
        // =====================================================================================================
        // classic tracks (synth / anime / cinematic)
        // =====================================================================================================
        sealed class ClassicGen
        {
            public Env E; public Rng r, hr; public ClassicTrack T0;

            bool InRange(double tt, double d) => tt + d > E.from && tt < E.from + E.dur;

            // SN: real sample when the instrument is loaded, else false (caller plays the synth version)
            bool SN(string inst, double m, double tt, double d, double vel, NOpt o = null)
            {
                if (!E.OrchHas(inst) || !InRange(tt, d) || tt < E.from) return false;
                double w = E.At(tt) + (hr.Next() - .5) * .012, vv = vel * (.92 + hr.Next() * .16);
                OrchNoteAdd(E, MusicRender.BusSamples, inst, m, w, d, vv, o);
                return true;
            }

            void Osc(string type, double f, double tt, double d, double v, OOpt o = default)
            {
                if (!InRange(tt, d)) return;
                double s = Math.Max(tt, E.from), t0 = E.At(s);
                double a = o.a != 0 ? o.a : .01, rl = o.r != 0 ? o.r : .08;
                var fq = new AParam(440); fq.Set(f, t0); if (o.slide != 0) fq.Exp(o.slide, E.At(tt + d));
                var g = new AParam(1);
                g.Set(0, t0); g.Lin(v, t0 + a);
                if (o.decay != 0) g.Target(v * o.sus, t0 + a, o.decay);
                g.Set(o.decay != 0 ? v * o.sus : v, E.At(tt + d)); g.Lin(0, E.At(tt + d) + rl);
                var n = new OscNote
                {
                    type = OscNote.TypeOf(type), freq = fq, gain = g, detuneMul = o.detune != 0 ? Math.Pow(2, o.detune / 1200) : 1,
                    bus = MusicRender.BusDirect, wet = E.wet ? 1 : 0, t0 = t0, t1 = E.At(tt + d) + rl + .05, stereo = false,
                };
                if (o.lp != 0) { n.hasLp = true; n.lpFreq = o.lp; n.lpQ = o.q != 0 ? o.q : .7; }
                E.R.notes.Add(n);
            }

            void Nz(double tt, double d, string type, double f, double v, double q = 0)
            {
                if (!InRange(tt, d)) return;
                double ro = r.Next() * .5;
                double s = Math.Max(tt, E.from), t0 = E.At(s);
                var g = new AParam(1); g.Set(v, t0); g.Exp(.001, E.At(tt + d));
                E.R.notes.Add(new NoiseNote
                {
                    noise = E.noise, offset = ro, ftype = type, f = f, q = q != 0 ? q : 1, gain = g,
                    bus = MusicRender.BusDirect, wet = E.wet ? 1 : 0, t0 = t0, t1 = E.At(tt + d) + .02, stereo = false,
                });
            }

            void Kick(double tt, double v = .9) => Osc("sine", 120, tt, .28, v, new OOpt { slide = 42, a = .003, r = .05 });
            void Snare(double tt, double v = .35) { Nz(tt, .18, "bandpass", 1900, v, .8); Osc("triangle", 200, tt, .08, v * .4, new OOpt { slide = 140 }); }
            void Hat(double tt, double v = .08) => Nz(tt, .04, "highpass", 7500, v);
            void Clap(double tt, double v = .3) { for (int i = 0; i < 3; i++) Nz(tt + i * .012, .12, "bandpass", 1400, v); }
            void Piano(double m, double tt, double d, double v)
            {
                if (SN("piano", m, tt, d, v * 7)) return;
                double f = MidiHz(m);
                Osc("triangle", f, tt, d, v, new OOpt { a = .003, decay = .45, sus = .05, r = .5, lp = 3200 });
                Osc("sine", f * 2, tt, d * .6, v * .28, new OOpt { a = .002, decay = .2, sus = 0, r = .3 });
                Osc("sine", f * 3, tt, .15, v * .08, new OOpt { a = .002, decay = .08, sus = 0 });
            }
            sealed class SO { public double? a, r, lp; public bool solo; }
            void Strings(double m, double tt, double d, double v, SO o = null)
            {
                o = o ?? new SO();
                string si = o.solo && m >= 55 ? "solovln" : m < 43 ? "bass" : m < 55 ? "cellos" : m < 64 ? "violas" : "violins";
                double oa = o.a ?? .45, orr = (o.r.HasValue && o.r.Value != 0) ? o.r.Value : .9;
                if (SN(si, m, tt, d, v * (o.solo ? 8 : 9), new NOpt { a = Math.Max(.02, oa * .6), r = Math.Min(1.2, orr * .7), bright = o.lp.HasValue && o.lp.Value != 0 ? Clamp(o.lp.Value / 2500, .45, 1.4) : 1 })) return;
                double f = MidiHz(m);
                bool one = o.solo || d < .3;
                double[] dts = one ? new double[] { 0 } : new double[] { -9, 0, 9 };
                foreach (var dt in dts)
                    Osc("sawtooth", f, tt, d, one ? v * .7 : v / 3, new OOpt { a = oa, r = orr, lp = o.lp.HasValue && o.lp.Value != 0 ? o.lp.Value : 2000, detune = dt });
            }
            void Pizz(double m, double tt, double v)
            {
                if (SN(m < 55 ? "cpizz" : "vpizz", m, tt, .5, v * 8)) return;
                Osc("triangle", MidiHz(m), tt, .25, v, new OOpt { a = .002, decay = .07, sus = 0, r = .1, lp = 2600 });
            }
            void Brass(double m, double tt, double d, double v)
            {
                if (SN("horn", m, tt, d, v * 9, new NOpt { a = .05 })) return;
                double f = MidiHz(m);
                Osc("sawtooth", f, tt, d, v, new OOpt { a = .07, decay = .3, sus = .65, r = .25, lp = 1300, q = 1.4 });
                Osc("sawtooth", f, tt, d, v * .6, new OOpt { a = .09, decay = .3, sus = .6, r = .25, lp = 900, detune = 6 });
            }
            void Flute(double m, double tt, double d, double v)
            {
                if (SN("flute", m, tt, d, v * 10)) return;
                double f = MidiHz(m);
                Osc("sine", f, tt, d, v, new OOpt { a = .09, r = .25 }); Osc("triangle", f * 2, tt, d, v * .12, new OOpt { a = .12, r = .2 }); Nz(tt, .12, "bandpass", f * 2, v * .25, 4);
            }
            void Harp(double m, double tt, double v)
            {
                if (SN("harp", m, tt, 1.6, v * 9)) return;
                double f = MidiHz(m);
                Osc("triangle", f, tt, 1.6, v, new OOpt { a = .002, decay = .5, sus = 0, r = .6 }); Osc("sine", f * 2, tt, .8, v * .3, new OOpt { a = .002, decay = .25, sus = 0 });
            }
            void Glock(double m, double tt, double v)
            {
                if (SN("glock", m, tt, .8, v * 10)) return;
                double f = MidiHz(m);
                Osc("sine", f, tt, .8, v, new OOpt { a = .001, decay = .3, sus = 0, r = .4 }); Osc("sine", f * 2.76, tt, .3, v * .3, new OOpt { a = .001, decay = .08, sus = 0 });
            }
            void Choir(double m, double tt, double d, double v)
            {
                SN(m < 55 ? "cellos" : "violas", m, tt, d, v * 4, new NOpt { a = .6 });
                double f = MidiHz(m);
                Osc("sawtooth", f, tt, d, v, new OOpt { a = .9, r = 1.2, lp = 800, q = 4 }); Osc("sawtooth", f, tt, d, v * .6, new OOpt { a = 1, r = 1.2, lp = 1500, q = 6, detune = 7 });
            }
            void Taiko(double tt, double v = .9) { Osc("sine", 95, tt, .55, v, new OOpt { slide = 42, a = .002, r = .1 }); Nz(tt, .3, "lowpass", 380, v * .5); }
            void Cymbal(double tt, double v = .12)
            {
                if (SN("perc", 0, tt, 2, v * 5, new NOpt { buf = E.Tag("perc", "susp_mp", JsRound(tt)) })) return;
                Nz(tt, 1.6, "highpass", 6000, v);
            }
            void Timp(double m, double tt, double v)
            {
                if (SN("timp", 0, tt, 1.5, v * 3, new NOpt { buf = E.Tag("timp", "hit" + (1 + Mod((int)m % 5, 5)), JsRound(tt * 3)) })) return;
                Osc("sine", MidiHz(m - 12), tt, .9, v, new OOpt { a = .004, decay = .4, sus = .1, r = .3 }); Nz(tt, .2, "lowpass", 250, v * .3);
            }

            public void Run(string track)
            {
                double beat = 60 / T0.bpm, bar = beat * 4;
                double from = E.from, dur = E.dur;
                int nBars = (int)Math.Ceiling((from + dur) / bar) + 1, firstBar = (int)Math.Floor(from / bar);
                int[] scale = T0.minor ? new[] { 0, 3, 5, 7, 10, 12, 15 } : new[] { 0, 2, 4, 7, 9, 12, 14 };
                var melody = new int?[16];
                {
                    var mot = new int?[4];
                    for (int i = 0; i < 4; i++) mot[i] = r.Next() < .82 ? Pick(r, scale) : (int?)null;
                    int? step(int? x) { if (x == null) return null; int idx = Array.IndexOf(scale, x.Value); return scale[(int)Clamp(idx + (r.Next() < .5 ? 1 : -1), 0, scale.Length - 1)]; }
                    var mot2 = new int?[4]; for (int i = 0; i < 4; i++) mot2[i] = step(mot[i]);
                    for (int i = 0; i < 16; i++) melody[i] = i < 8 ? mot[i % 4] : i < 12 ? mot2[i - 8] : i == 12 ? scale[0] : i == 13 ? mot[1] : i == 14 ? scale[0] : (int?)null;
                }
                int key = T0.key;
                for (int b = firstBar; b < nBars; b++)
                {
                    double t = b * bar; var ch = T0.prog[b % T0.prog.Length]; int root = key + ch[0];
                    int K = key;
                    int? mel(int i) => melody[(b * 8 + i) % 16];
                    switch (track)
                    {
                        case "emotional":
                            for (int i = 0; i < 8; i++) Piano(K + ch[i % 3] + (i >= 4 ? 12 : 0) + (i % 4 == 3 ? 12 : 0), t + i * beat / 2, beat * 1.2, .09);
                            Piano(root - 12, t, bar, .14); Strings(K + ch[0], t, bar, .05, new SO { lp = 1600 }); Strings(K + ch[2], t, bar, .04, new SO { lp = 1600 });
                            if (b % 4 >= 1) for (int i = 0; i < 4; i++) { var m = mel(i * 2); if (m != null) Piano(K + 24 + m.Value, t + i * beat, beat * 1.5, .1); }
                            break;
                        case "battle":
                            for (int i = 0; i < 16; i++) Strings(K + 12 + ch[(i >> 1) % 3], t + i * beat / 4, beat / 4 * .8, .09, new SO { a = .01, r = .06, lp = 2800 });
                            for (int i = 0; i < 8; i++) Osc("sawtooth", MidiHz(root - 12), t + i * beat / 2, beat / 2 * .7, .09, new OOpt { lp = 500, r = .04 });
                            Taiko(t); Taiko(t + beat * 1.5, .7); Taiko(t + beat * 2); Taiko(t + beat * 2.75, .6); Taiko(t + beat * 3.5, .8);
                            for (int i = 0; i < 4; i++) { Snare(t + i * beat + beat / 2, .18); Hat(t + i * beat, .07); }
                            if (b % 4 == 0) Cymbal(t, .14);
                            if (b % 2 == 1) { Brass(K + ch[0], t, beat * 1.5, .07); Brass(K + ch[2], t + beat * 2, beat * 1.5, .07); }
                            if (b % 4 >= 2) for (int i = 0; i < 8; i++) { var m = mel(i); if (m != null) Strings(K + 24 + m.Value, t + i * beat / 2, beat / 2 * .9, .07, new SO { a = .02, r = .1, lp = 3500 }); }
                            break;
                        case "adventure":
                            {
                                int[] pat = { 0, 1, 2, 1 };
                                for (int i = 0; i < 8; i++) Strings(K + ch[pat[i % 4]] + 12, t + i * beat / 2, beat / 2 * .85, .06, new SO { a = .02, r = .08, lp = 2400 });
                                Timp(root, t, .25); Timp(root + 7, t + beat * 2, .2); Kick(t, .35); Snare(t + beat, .12); Snare(t + beat * 3, .12); for (int i = 0; i < 8; i++) Hat(t + i * beat / 2, .04);
                                Strings(root - 12, t, bar, .06, new SO { lp = 900 });
                                if (b % 4 >= 1)
                                {
                                    var m0 = mel(0); var m1 = mel(3); var m2 = mel(5);
                                    if (m0 != null) Brass(K + 12 + m0.Value, t, beat * 1.4, .06);
                                    if (m1 != null) Brass(K + 12 + m1.Value, t + beat * 1.5, beat, .06);
                                    if (m2 != null) Flute(K + 24 + m2.Value, t + beat * 2.5, beat * 1.4, .06);
                                }
                                break;
                            }
                        case "epic":
                            foreach (var n in ch) Choir(K + n, t, bar, .05);
                            Strings(root - 12, t, bar, .07, new SO { lp = 700 }); Brass(root - 12, t, beat * 3.5, .05);
                            Taiko(t, 1); Taiko(t + beat * .75, .5); Taiko(t + beat * 2, .9); Taiko(t + beat * 3, .55); Taiko(t + beat * 3.5, .7);
                            if (b % 4 == 3) { for (int i = 0; i < 4; i++) Taiko(t + beat * 3 + i * beat / 4, .5 + i * .12); Cymbal(t + bar - .05, .18); }
                            for (int i = 0; i < 8; i++) Pizz(K + 12 + ch[i % 3] + (i % 2 == 1 ? 12 : 0), t + i * beat / 2, .05);
                            break;
                        case "slice_of_life":
                            for (int i = 0; i < 8; i++) if (i % 2 == 0) Piano(K + ch[(i >> 1) % 4], t + i * beat / 2, beat * .9, .06); else Pizz(K + 12 + ch[i % 4], t + i * beat / 2, .07);
                            Pizz(root - 12, t, .14); Pizz(root - 5, t + beat * 2, .12); Kick(t, .3); Kick(t + beat * 2, .3); for (int i = 0; i < 4; i++) Nz(t + i * beat + beat / 2, .05, "highpass", 6000, .05);
                            for (int i = 0; i < 8; i++) { var m = mel(i); if (m != null && i % 2 == 0) Glock(K + 24 + m.Value, t + i * beat / 2, .06); }
                            break;
                        case "tension":
                            Strings(root - 12, t, bar, .07, new SO { a = 1.2, lp = 600 }); Strings(K + ch[1] + 1, t, bar, .03, new SO { a = 1.5, lp = 1400 }); Strings(K + 12 + ch[2], t, bar, .025, new SO { a = 2, lp = 2600 });
                            Osc("sine", 55, t, .14, .5, new OOpt { slide = 40, a = .004 }); Osc("sine", 55, t + .26, .14, .35, new OOpt { slide = 40, a = .004 }); Osc("sine", 55, t + beat * 2, .14, .45, new OOpt { slide = 40, a = .004 }); Osc("sine", 55, t + beat * 2 + .26, .14, .3, new OOpt { slide = 40, a = .004 });
                            if (b % 4 == 3) { Nz(t + beat * 2, beat * 2, "bandpass", 2400, .06, 8); Timp(root, t + bar - beat * .5, .3); }
                            if (b % 2 == 1) Piano(K + 24 + ch[0] + 1, t + beat * 1.5, beat * 2, .05);
                            break;
                        case "forest":
                            for (int i = 0; i < 8; i++) Harp(K + ch[i % 4] + (i >= 4 ? 12 : 0), t + i * beat / 2, .07);
                            Strings(K + ch[0], t, bar, .035, new SO { a = 1, lp = 1300 }); Strings(K + ch[2], t, bar, .03, new SO { a = 1, lp = 1300 }); Osc("sine", MidiHz(root - 12), t, bar, .1, new OOpt { a = .5, r = 1 });
                            if (b % 2 == 1) for (int i = 0; i < 4; i++) { var m = mel(i * 2); if (m != null) Flute(K + 24 + m.Value, t + i * beat, beat * 1.4, .055); }
                            if (b % 4 == 0) Glock(K + 36 + ch[0], t + beat * 3.5, .04);
                            break;
                        case "nocturne":
                            {
                                int[] arp = { root - 12, root - 5, K + ch[1], K + ch[2], K + ch[1], root - 5 };
                                for (int i = 0; i < 6; i++) Piano(arp[i], t + i * bar / 6, bar / 3, i != 0 ? .055 : .08);
                                if (b % 4 != 3) for (int i = 0; i < 2; i++) { var m = mel(i * 3 + (b % 2)); if (m != null) Piano(K + 24 + m.Value, t + i * beat * 2 + (i != 0 ? beat * .25 : 0), beat * 2, .095); }
                                else Piano(K + 24 + ch[2], t + beat, beat * 3, .07);
                                break;
                            }
                        case "lament":
                            {
                                Strings(root - 12, t, bar, .075, new SO { solo = true, a = .9, r = 1.6, lp = 900 });
                                foreach (var n in ch) Piano(K + n, t + beat * .02 * (n & 3), bar * .9, .045);
                                var m = mel(b % 8); if (m != null && b % 2 == 0) Strings(K + 12 + m.Value, t + beat * 2, beat * 2.2, .045, new SO { solo = true, a = .6, r = 1.2, lp = 1800 });
                                if (b % 2 == 1) { var q = mel((b * 3) % 16); if (q != null) Piano(K + 24 + q.Value, t + beat * 2.5, beat * 1.5, .06); }
                                break;
                            }
                        case "sad":
                            foreach (var n in ch) Strings(K + n, t, bar, .05, new SO { a = 1.1, r = 1.4, lp = 1500 });
                            Strings(root - 12, t, bar, .06, new SO { a = .8, lp = 700 });
                            for (int i = 0; i < 4; i++) { var m = mel(i * 2); if (m != null) Strings(K + 12 + m.Value, t + i * beat, beat * 1.6, .05, new SO { a = .35, r = .8, lp = 2600 }); }
                            if (b % 2 == 1) Piano(K + 24 + ch[2], t + beat * 3, beat * 2, .05);
                            break;
                        case "lofi":
                            foreach (var n in ch) { double st = t + .02 * r.Next(); double dt = (r.Next() - .5) * 12; Osc("triangle", MidiHz(key + n), st, bar * .95, .05, new OOpt { a = .03, r = .4, lp = 1500, detune = dt }); }
                            Osc("sine", MidiHz(root - 12), t, beat * 1.5, .22, new OOpt { a = .01, r = .1 }); Osc("sine", MidiHz(root - 12), t + beat * 2.5, beat, .18);
                            Kick(t); Kick(t + beat * 2.5, .7); Snare(t + beat, .22); Snare(t + beat * 3, .22);
                            for (int i = 0; i < 8; i++) Hat(t + i * beat / 2 + (i % 2 == 1 ? beat * .08 : 0), i % 2 == 1 ? .04 : .06);
                            if (b % 2 == 1) for (int i = 0; i < 4; i++) { var m = melody[(b * 4 + i) % 16]; if (m != null) Osc("sine", MidiHz(key + 12 + m.Value), t + i * beat + beat * .5, beat * .7, .045, new OOpt { a = .02, r = .3 }); }
                            break;
                        case "chiptune":
                            for (int i = 0; i < 16; i++) Osc("square", MidiHz(key + 12 + ch[i % ch.Length]), t + i * beat / 4, beat / 4 * .9, .035, new OOpt { a = .002, r = .01 });
                            for (int i = 0; i < 8; i++) Osc("triangle", MidiHz(root - 12 + (i % 2 == 1 ? 12 : 0)), t + i * beat / 2, beat / 2 * .8, .18, new OOpt { a = .002, r = .02 });
                            for (int i = 0; i < 4; i++) { Kick(t + i * beat, .6); if (i % 2 == 1) Nz(t + i * beat, .1, "highpass", 2500, .2); }
                            for (int i = 0; i < 8; i++) { var m = melody[(b * 8 + i) % 16]; if (m != null && i % 2 == 0) Osc("square", MidiHz(key + 24 + m.Value), t + i * beat / 2, beat / 2 * .9, .03, new OOpt { a = .002, r = .03 }); }
                            break;
                        case "upbeat":
                            for (int i = 0; i < 4; i++) { Kick(t + i * beat, .7); Hat(t + i * beat + beat / 2, .07); }
                            Clap(t + beat); Clap(t + beat * 3);
                            for (int i = 0; i < 8; i++) if (i % 2 == 1) foreach (var n in ch) Osc("triangle", MidiHz(key + 12 + n), t + i * beat / 2, beat / 2 * .6, .045, new OOpt { a = .003, decay = .08, sus = .2, r = .05 });
                            for (int i = 0; i < 4; i++) Osc("sawtooth", MidiHz(root - 12), t + i * beat, beat * .8, .08, new OOpt { lp = 600, r = .05 });
                            for (int i = 0; i < 8; i++) { var m = melody[(b * 8 + i) % 16]; if (m != null && b % 4 >= 2) Osc("square", MidiHz(key + 24 + m.Value), t + i * beat / 2, beat / 2 * .8, .02, new OOpt { lp = 2500 }); }
                            break;
                        case "chill":
                            foreach (var n in ch) { double dt = (r.Next() - .5) * 14; Osc("sawtooth", MidiHz(key + n), t, bar, .022, new OOpt { a = 1.2, r = 1.5, lp = 900, detune = dt }); }
                            Osc("sine", MidiHz(root - 12), t, bar, .12, new OOpt { a = .4, r = 1 });
                            for (int i = 0; i < 3; i++) if (r.Next() < .5) { int pk = Pick(r, scale); Osc("sine", MidiHz(key + 24 + pk), t + i * beat * 1.33, beat * 2, .04, new OOpt { a = .005, decay = .4, sus = 0, r = 1 }); }
                            break;
                        case "mystery_synth":
                        case "funny_synth":
                            {
                                bool pz = track == "funny_synth";
                                for (int i = 0; i < 8; i++) { int n = ch[i % ch.Length] + (i % 4 == 3 ? 12 : 0); Osc(pz ? "triangle" : "sine", MidiHz(key + n), t + i * beat / 2, beat / 2 * .3, pz ? .1 : .08, new OOpt { a = .003, decay = .05, sus = 0, r = .05 }); }
                                Osc("triangle", MidiHz(root - 12), t, beat * 1.8, .14, new OOpt { a = .01, decay = .3, sus = .2 }); Osc("triangle", MidiHz(root - 5), t + beat * 2, beat * 1.8, .12, new OOpt { a = .01, decay = .3, sus = .2 });
                                if (pz) { Kick(t, .4); Kick(t + beat * 2, .4); Nz(t + beat, .06, "highpass", 4000, .1); Nz(t + beat * 3, .06, "highpass", 4000, .1); }
                                else { foreach (var n in ch) Osc("sawtooth", MidiHz(key - 12 + n), t, bar, .015, new OOpt { a = .8, r = 1, lp = 500 }); if (b % 2 == 1) Nz(t + beat * 3.5, .3, "bandpass", 900, .05); }
                                break;
                            }
                        default: // synthwave
                            foreach (var n in ch) { Osc("sawtooth", MidiHz(key + n), t, bar, .022, new OOpt { a = .25, r = .6, lp = 1100, detune = -8 }); Osc("sawtooth", MidiHz(key + n), t, bar, .022, new OOpt { a = .25, r = .6, lp = 1100, detune = 8 }); }
                            for (int i = 0; i < 8; i++) Osc("sawtooth", MidiHz(root - 12 + (i % 2 == 1 ? 12 : 0)), t + i * beat / 2, beat / 2 * .85, .07, new OOpt { lp = 420, q = 4, a = .005 });
                            for (int i = 0; i < 16; i++) Osc("square", MidiHz(key + 12 + ch[i % ch.Length] + (i % 8 >= 4 ? 12 : 0)), t + i * beat / 4, beat / 4 * .7, .018, new OOpt { lp = 2400, a = .003, r = .03 });
                            for (int i = 0; i < 4; i++) { Kick(t + i * beat, .55); Hat(t + i * beat + beat / 2, .05); }
                            Snare(t + beat, .3); Snare(t + beat * 3, .3);
                            if (b % 4 >= 2) for (int i = 0; i < 4; i++) { var m = melody[(b * 4 + i) % 16]; if (m != null) Osc("triangle", MidiHz(key + 24 + m.Value), t + i * beat, beat * .9, .045, new OOpt { a = .02, r = .3, lp = 3000 }); }
                            break;
                    }
                }
            }
        }

        public static void GenerateClassic(Env E, string track, Rng r)
        {
            var g = new ClassicGen { E = E, r = r, hr = new Rng(7), T0 = Classic[track] };
            g.Run(track);
        }

        // =====================================================================================================
        // composed classical tracks (composeInto)
        // =====================================================================================================
        public sealed class CompSpec { public double? tempo, key, intensity; public string melody, ending; public bool build = true, intro = true; }

        public static void Compose(Env E, string track, CompSpec spec, Rng r, double endT)
        {
            var st = Comp[track];
            double tempo = Clamp(spec.tempo.HasValue && spec.tempo.Value != 0 && !double.IsNaN(spec.tempo.Value) ? spec.tempo.Value : 1, .6, 1.5);
            double bpm = st.bpm * tempo; int bpb = st.bpb; double beat = 60 / bpm, bar = beat * bpb;
            int key = 48 + st.key + (int)Clamp(JsRound(spec.key.HasValue && !double.IsNaN(spec.key.Value) ? spec.key.Value : 0), -6, 6);
            var chords = new Chord[st.prog.Length]; for (int i = 0; i < chords.Length; i++) chords[i] = ParseChord(st.prog[i]);
            int ks = Mod(key, 12);
            double inten0 = Clamp(spec.intensity.HasValue && !double.IsNaN(spec.intensity.Value) ? spec.intensity.Value : st.intensity, 0, 1);
            bool build = spec.build;
            double tail = spec.ending == "fade" ? 0 : Math.Min(3, Math.Max(1.6, bar * .9));
            double cutAt = spec.ending == "fade" || double.IsInfinity(endT) ? double.PositiveInfinity : endT - tail;
            double lvlAt(double tt)
            {
                double u = !double.IsInfinity(endT) && endT > 0 ? Clamp(tt / endT, 0, 1) : .5;
                return Clamp(inten0 * (build ? .72 + .28 * Math.Min(1, u / .45) : 1) + (u > .45 && u < .85 && build ? .08 : 0), 0, 1);
            }
            double hum() => (r.Next() - .5) * .018;
            void N(string inst, double m, double t, double d, double v, NOpt o = null)
            {
                if (t >= cutAt - .02) return;
                if (t + d > cutAt) d = Math.Max(.08, cutAt - t + .1);
                if (t + d < E.from || t > E.from + E.dur) return;
                if (t < E.from) return;
                int bus = o != null && o.mel ? MusicRender.BusMel : MusicRender.BusOut;
                double w = E.At(t + hum()), vv = v * (.92 + r.Next() * .16);
                OrchNoteAdd(E, bus, inst, m, w, d, vv, o);
            }
            var V = st.voices;
            string Vo(string k) => V.TryGetValue(k, out var s) ? s : null;
            var melTune = Vo("mel") != null
                ? MakeTune(r, chords, key + (st.minor ? 9 : 0), key, st.minor, bpb, st.melRange[0], st.melRange[1], RhythmSet(st.rh))
                : new List<TuneNote>();
            bool melOff = spec.melody == "off";
            int nBars = (int)Math.Ceiling((E.from + E.dur) / bar) + 1, L = chords.Length;
            int[] prevUp = null, prevIn = null, prevPv = null;
            double U(int[] a, int i) => a != null && i < a.Length ? a[i] : double.NaN;   // JS out-of-range index = undefined
            for (int b = 0; b < nBars; b++)
            {
                double t = b * bar; if (t > cutAt) break;
                int ci = b % L; var ch = chords[ci]; double lv = lvlAt(t); double vb = .55 + .45 * lv;
                int bassM = 36 + Mod(Mod(ch.bass + key - 36, 12) + 12, 12); int bassLow = bassM - 12 < 28 ? bassM : bassM - 12;
                var up = VoiceChord(ch, prevUp, key + 7, key + 24, 3, ks) ?? new int[0]; prevUp = up;
                var inner = VoiceChord(ch, prevIn, key, key + 14, 3, ks); prevIn = inner;
                int sec = (int)Math.Floor(b / 8.0) % 4;
                void add(string inst, double[] ms, double tt, double d, double v, NOpt o = null) { foreach (var m in ms) N(inst, m, tt, d, v, o); }
                double up0 = U(up, 0), up1 = U(up, 1), up2 = U(up, 2), in0 = U(inner, 0), in1 = U(inner, 1), in2 = U(inner, 2);
                switch (st.accPat ?? "prelude")
                {
                    case "prelude":
                        {
                            var pv = VoiceChord(ch, prevPv, key + 4, key + 19, 3, ks); prevPv = pv; double s16 = beat / 4;
                            for (int h = 0; h < 2; h++)
                            {
                                double t0 = t + h * beat * 2;
                                N("piano", bassM - 12 >= 33 ? bassM - 12 : bassM, t0, beat * 2, .5 * vb);
                                double pv0 = U(pv, 0);
                                N("piano", pv0 - 12 >= bassM ? pv0 - 12 : bassM + 7, t0 + s16, beat * 2 - s16, .38 * vb);
                                for (int k = 0; k < 6; k++) N("piano", U(pv, k % 3), t0 + s16 * (2 + k), s16 * 1.4, (k % 3 == 0 ? .42 : .34) * vb);
                            }
                            break;
                        }
                    case "nocturne":
                        {
                            double[] arp = { bassLow, bassLow + 7, up0 - 12 > bassLow + 7 ? up0 - 12 : up0, up1, up2 - 12 > up1 ? up2 - 12 : up2, up1 };
                            for (int i = 0; i < 6; i++) N("piano", arp[i], t + i * bar / 6, bar / 6 * 2.2, (i != 0 ? .3 : .42) * vb);
                            break;
                        }
                    case "chamber":
                        N(Vo("bass"), bassM, t, beat * 2 * .95, .5 * vb); N(Vo("bass"), bassM, t + beat * 2, beat * 2 * .95, .45 * vb);
                        if (lv > .5) N(Vo("low"), bassLow, t, bar, .35 * vb);
                        for (int i = 0; i < 8; i++) if (i % 2 == 1 || lv > .62) N(Vo("inner"), U(inner, i % 3), t + i * beat / 2, beat / 2 * .8, .28 * vb, new NOpt { a = .03, r = .15 });
                        if (lv > .72 && sec == 2) add("vpizz", new[] { up0 + 12 }, t + beat, beat * .5, .4 * vb);
                        break;
                    case "canon":
                        {
                            N(Vo("bass"), bassM, t, beat * 1.9, .55 * vb); N(Vo("bass"), bassM, t + beat * 2, beat * 1.9, .5 * vb); N(Vo("low"), bassLow, t, bar, .4 * vb);
                            double[] hp = { in0, in1, in2, in0 + 12, in1 + 12, in2 + 12, in1 + 12 };
                            for (int i = 0; i < 8; i++) N(Vo("harp"), i < hp.Length ? hp[i] : double.NaN, t + i * beat / 2, beat * 1.5, .32 * vb);
                            if (lv > .55) add("violas", new[] { in0, in1, in2 }, t, bar * .98, .2 * vb, new NOpt { a = .35 });
                            break;
                        }
                    case "waltz":
                        N(Vo("bass"), bassM, t, beat * .9, .6 * vb);
                        foreach (var k in new[] { 1, 2 }) add(Vo("chord"), new[] { up0, up1, up2 }, t + k * beat, beat * .5, .32 * vb);
                        if (lv > .55) add(Vo("pad"), new[] { in0, in1, in2 }, t, bar, .16 * vb, new NOpt { a = .3 });
                        if (lv > .7 && b % 4 == 3) N("glock", up2 + 24, t + beat * 2, beat, .35);
                        break;
                    case "tiptoe":
                        for (int i = 0; i < 4; i++) N(Vo("bass"), i % 2 == 1 ? bassM + 7 : bassM, t + i * beat, beat * .4, .55 * vb);
                        for (int i = 0; i < 4; i++) if (lv > .45 || i % 2 == 1) N(Vo("chord"), U(up, i % 3) + 12, t + i * beat + beat / 2, beat * .3, .28 * vb);
                        if (b % 4 == 3) N("timp", 45, t + beat * 3, 1, .45, new NOpt { buf = E.Tag("timp", "hit3", b) });
                        if (lv > .7 && b % 8 == 7) N("glock", key + 36, t + beat * 3.5, .4, .3);
                        break;
                    case "oompah":
                        for (int i = 0; i < 4; i++) { if (i % 2 == 0) N(Vo("bass"), i == 2 ? bassM + 7 : bassM, t + i * beat, beat * .5, .6 * vb); else add(Vo("chord"), new[] { up0, up1, up2 }, t + i * beat, beat * .3, .3 * vb); }
                        if (lv > .6) for (int i = 0; i < 2; i++) N("marimba", U(up, (b + i) % 3) + 12, t + beat * (1.5 + i * 2), beat * .4, .35 * vb);
                        if (b % 4 == 3 && lv > .5) N(Vo("bell"), key + 36 + 7, t + beat * 3.5, .4, .3);
                        break;
                    case "baroque":
                        {
                            for (int i = 0; i < 8; i++) N(Vo("bass"), i % 2 == 1 ? bassM + 12 : bassM, t + i * beat / 2, beat / 2 * .75, .42 * vb, new NOpt { a = .015, r = .08 });
                            N(Vo("low"), bassLow, t, beat * 1.8, .4 * vb);
                            int[] pat = { 0, 1, 2, 1 };
                            for (int i = 0; i < 16; i++) if (lv > .55 || i % 2 == 0) N(Vo("inner"), U(inner, pat[i % 4]), t + i * beat / 4, beat / 4 * .85, .2 * vb, new NOpt { a = .01, r = .06 });
                            if (lv > .6) add(Vo("keys"), new[] { up0, up1, up2 }, t, beat * .4, .3 * vb);
                            if (lv > .6) add(Vo("keys"), new[] { up0, up1, up2 }, t + beat * 2, beat * .4, .26 * vb);
                            if (b % 8 == 7) N("timp", 45, t + beat * 3, 1, .5, new NOpt { buf = E.Tag("timp", "hit2", b) });
                            break;
                        }
                    case "pastoral":
                        {
                            N(Vo("bass"), bassM, t, bar * .95, .4 * vb, new NOpt { a = .2 }); add(Vo("pad"), new[] { in0, in1, in2 }, t, bar, .17 * vb, new NOpt { a = .4 });
                            double[] hp = { in0, in1, in2, in0 + 12, in2, in1 };
                            for (int i = 0; i < 6; i++) N(Vo("harp"), hp[i], t + i * beat / 2, beat * 1.5, .3 * vb);
                            break;
                        }
                    case "cinematic":
                        {
                            add(Vo("pad"), new[] { in0, in1, in2 }, t, bar, .2 * vb, new NOpt { a = .6 }); N(Vo("bass"), bassM, t, bar, .45 * vb, new NOpt { a = .3 });
                            if (lv > .55) N(Vo("low"), bassLow, t, bar, .4 * vb, new NOpt { a = .3 });
                            int[] pat = { 0, 1, 2, 1 };
                            if (lv > .5) for (int i = 0; i < 8; i++) N(Vo("ost"), U(up, pat[i % 4]) + 12, t + i * beat / 2, beat / 2 * .7, .2 * vb * (lv > .7 ? 1.2 : 1), new NOpt { a = .02, r = .1 });
                            if (lv <= .5) for (int i = 0; i < 4; i++) N(Vo("keys"), U(up, i % 3) + 12, t + i * beat, beat * 1.4, .3 * vb);
                            if (lv > .62 && b % 2 == 0) N("timp", 45, t, 1.6, .45, new NOpt { buf = E.Tag("timp", "hit1", b) });
                            if (b % 8 == 7 && lv > .55) N("perc", 0, t + beat * 2, 2.5, .8, new NOpt { buf = E.Tag("perc", "swell", b) });
                            break;
                        }
                    case "wonder":
                        {
                            double[] hp = { in0, in1, in2, up1, up2, up1, in2, in1 };
                            for (int i = 0; i < 8; i++) N(Vo("harp"), hp[i], t + i * beat / 2, beat * 1.6, .28 * vb);
                            if (lv > .5) add(Vo("pad"), new[] { up0, up1, up2 }, t, bar, .1 * vb, new NOpt { a = .8 });
                            N(Vo("bass"), bassM, t, beat, .4 * vb); if (lv > .6) N(Vo("bass"), bassM + 7, t + beat * 2.5, beat, .3 * vb);
                            if (b % 8 == 7) N("perc", 0, t + beat * 3, 3, .5, new NOpt { buf = E.Tag("perc", "tri_pp", b) });
                            break;
                        }
                    case "marimba":
                        {
                            int[] pat = { 0, 2, 1, 2, 0, 2, 1, 2 };
                            for (int i = 0; i < 8; i++) if (i != 3 || lv > .6) N(Vo("mar"), U(up, pat[i]) + (i % 4 == 2 ? 12 : 0), t + i * beat / 2, beat * .45, (i % 2 == 1 ? .3 : .38) * vb);
                            N(Vo("bass"), bassM, t, beat * .6, .55 * vb); N(Vo("bass"), bassM, t + beat * 1.5, beat * .4, .4 * vb); N(Vo("bass"), bassM + 7, t + beat * 2.5, beat * .5, .45 * vb);
                            if (lv > .55) add(Vo("pad"), new[] { in0 + 12, in1 + 12, in2 + 12 }, t, bar, .09 * vb, new NOpt { a = .5 });
                            if (lv > .68) add(Vo("stab"), new[] { up0 + 12, up2 + 12 }, t + beat * 3.5, beat * .3, .25 * vb);
                            if (lv > .62) for (int i = 0; i < 4; i++) N("perc", 0, t + i * beat + beat / 2, .3, .14, new NOpt { buf = E.Tag("perc", "tri_pp", 3) });
                            break;
                        }
                    case "elegy":
                        add(Vo("pad"), new[] { in0, in1, in2 }, t, bar, .2 * vb, new NOpt { a = .7 }); N(Vo("low"), bassLow, t, bar, .4 * vb, new NOpt { a = .5 });
                        for (int i = 0; i < 4; i++) if (i != 1 || lv > .6) N(Vo("keys"), U(up, i % 3), t + i * beat, beat * 1.8, .24 * vb);
                        break;
                    case "mystery":
                        N(Vo("bass"), bassM, t, beat * .5, .55 * vb); N(Vo("bass"), bassM, t + beat * 2.5, beat * .5, .45 * vb);
                        if (lv > .45) add(Vo("pad"), new[] { in0, in2 }, t, bar, .09 * vb, new NOpt { a = .8 });
                        for (int i = 0; i < 4; i++) if (i % 2 == 1 || lv > .6) N(Vo("chord"), U(up, i % 3) + 12, t + i * beat + beat * .5, beat * .3, .25 * vb);
                        if (b % 2 == 1) N(Vo("harp"), up2 + 12, t + beat * 3, 1.5, .3);
                        if (b % 8 == 7) N("glock", up0 + 24, t + beat * 3.5, .8, .25);
                        break;
                    case "march":
                        for (int i = 0; i < 4; i++) N(i % 2 == 1 ? Vo("inner") : Vo("bass"), i % 2 == 1 ? in0 : bassM, t + i * beat, beat * .7, (i % 2 == 1 ? .25 : .5) * vb);
                        N(Vo("low"), bassLow, t, beat * 1.8, .4 * vb);
                        for (int i = 0; i < 4; i++) if (i % 2 == 1) add(Vo("inner"), new[] { in1, in2 }, t + i * beat, beat * .5, .22 * vb);
                        N("timp", 45, t, 1.2, .5 * vb, new NOpt { buf = E.Tag("timp", "hit2", b) });
                        if (lv > .6) N("timp", 45, t + beat * 2, 1, .4 * vb, new NOpt { buf = E.Tag("timp", "hit4", b) });
                        if (b % 8 == 7) N("perc", 0, t + beat * 3, 3, .7, new NOpt { buf = E.Tag("perc", "crash_mp", b) });
                        break;
                }
            }
            // melody (+ a second voice answering it on repeats)
            if (!melOff && melTune.Count > 0)
            {
                string mel = Vo("mel"), mel2 = Vo("mel2");
                for (int b = 0; b < nBars; b++)
                {
                    double t = b * bar; if (t > cutAt) break; double lv = lvlAt(t); int sec = (int)Math.Floor(b / (double)L);
                    if (b < 2 && st.accPat != "prelude" && b < L && spec.intro && L >= 8) continue; // short intro: accompaniment first
                    foreach (var n in melTune)
                    {
                        if (n.bar != b % L) continue;
                        string inst = (sec % 2 == 1 && mel2 != null) ? mel2 : mel;
                        bool leg = inst == "violins" || inst == "cellos" || inst == "violas" || inst == "solovln" || inst == "horn" || inst == "flute" || inst == "oboe" || inst == "clarinet";
                        N(inst, n.m + (inst == "solovln" && n.m < 67 ? 12 : 0) + (inst == "glock" && n.m < 84 ? 12 : 0), t + n.beat * beat, n.dur * beat * (leg ? 1.02 : .9), (n.accent ? .62 : .52) * (.7 + .4 * lv), new NOpt { mel = true, a = leg ? .06 : (double?)null });
                        if (lv > .7 && mel2 != null && sec % 2 == 0 && (b % 8) >= 4)
                            N(mel2, n.m - (mel2 == "bassoon" ? 12 : 9 - JsMod(n.m, 2)), t + n.beat * beat, n.dur * beat, .3 * lv, new NOpt { mel = true });
                    }
                }
            }
            // the ending: a real final chord on the last frames (tonic, rolled, with the low strings)
            if (!double.IsInfinity(cutAt) && cutAt >= E.from && cutAt <= E.from + E.dur + .01)
            {
                var fc = ParseChord(st.minor ? "Am" : "C"); int keyT = key;
                var up = VoiceChord(fc, prevUp, keyT + 7, keyT + 24, 3, ks);
                int bm = 36 + Mod(Mod(fc.bass + keyT - 36, 12) + 12, 12);
                double T0 = cutAt + .02, d = tail + .5;
                void at(string inst, double m, double dt, double v, NOpt o = null) => OrchNoteAdd(E, MusicRender.BusOut, inst, m, E.At(T0 + dt), d - dt, v, o);
                bool has(string i) => Array.IndexOf(st.inst, i) >= 0;
                double u0 = U(up, 0), u1 = U(up, 1), u2 = U(up, 2);
                if (has("piano")) { at("piano", bm - 12, 0, .45); var ms = new double[] { bm, u0, u1, u2 }; for (int i = 0; i < ms.Length; i++) at("piano", ms[i], .05 + i * .06, .36); }
                if (has("harp")) { var ms = new double[] { bm, u0, u1, u2, u0 + 12 }; for (int i = 0; i < ms.Length; i++) at("harp", ms[i], i * .05, .32); }
                foreach (var p in new[] { "violas", "violins", "cellos" }) if (has(p)) foreach (var m in new[] { u0, u1, u2 }) at(p, p == "cellos" ? m - 12 : m, 0, .22, new NOpt { a = .25 });
                if (has("cellos")) at("cellos", bm, 0, .4, new NOpt { a = .2 });
                if (has("bass")) at("bass", bm - 12, 0, .35, new NOpt { a = .2 });
                if (has("cpizz")) at("cpizz", bm, 0, .55);
                if (has("vpizz")) foreach (var m in new[] { u0, u1, u2 }) at("vpizz", m + 12, .02, .3);
                if (has("horn")) foreach (var m in new[] { u0, u1, u2 }) at("horn", m - 12, 0, .3, new NOpt { a = .15 });
                if (has("clarinet")) at("clarinet", u2, 0, .3, new NOpt { a = .1 });
                if (has("flute")) at("flute", u2 + 12, 0, .28, new NOpt { a = .1 });
                if (has("marimba")) { var ms = new double[] { bm, u0, u1, u2 }; for (int i = 0; i < ms.Length; i++) at("marimba", ms[i] + 12, i * .04, .35); }
                if (has("glock")) at("glock", u2 + 24, .1, .3);
                if (has("timp")) { var b2 = E.Tag("timp", "roll", 1); if (b2 != null) OrchNoteAdd(E, MusicRender.BusOut, "timp", 0, E.At(T0 - .6), 1.4, .45, new NOpt { buf = b2 }); }
                if (has("perc") && (track.Contains("inspire") || track.Contains("heroic"))) { var cb = E.Tag("perc", "crash_mp", 2); if (cb != null) OrchNoteAdd(E, MusicRender.BusOut, "perc", 0, E.At(T0), 3, .45, new NOpt { buf = cb }); }
            }
        }

        /// <summary>JS % for doubles (sign of the dividend).</summary>
        static double JsMod(double a, double m) => a - m * Math.Truncate(a / m);
    }
}
