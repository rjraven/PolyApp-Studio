// Built-in music tracks, ported line by line from Polybox Studio: 08b_music.js (generated synth / anime / cinematic
// tracks, MUSIC_TRACKS) and 08bb_compose.js (composed classical tracks on the real orchestra, COMP). Same tables, same
// random streams (mulberry32 seeded the same way), same note choices, so a track sounds like it does in Polybox.
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using static PolyApp.MusicUtil;

namespace PolyApp
{
    public sealed class ClassicTrack
    {
        public string name; public double bpm; public int key; public int[][] prog; public bool minor;
        public double gain, sgain, rev; public string[] orch = new string[0];
    }

    public sealed class CompTrack
    {
        public double lvl = 1, bpm, intensity, rev; public int bpb = 4, key; public bool minor;
        public string[] prog; public Dictionary<string, string> voices; public string accPat, rh; public string[] inst; public int[] melRange;
    }

    /// <summary>Options of one orchestra note (the "o" object of orchNote).</summary>
    public sealed class NOpt
    {
        public double? a, r, pan, wet; public double g = 1, swell, bright = 1, detune; public OrchSample buf; public bool mel;
    }

    /// <summary>Options of one oscillator note (the "o" object of osc0).</summary>
    public struct OOpt
    {
        public double a, r, decay, sus, lp, q, detune, slide;
    }

    public static partial class MusicTracks
    {
        static int[][] P(params int[][] x) => x;
        static int[] C(params int[] x) => x;

        public static readonly Dictionary<string, ClassicTrack> Classic = new Dictionary<string, ClassicTrack>
        {
            { "synthwave", new ClassicTrack { name = "Synthwave night", bpm = 100, key = 45, prog = P(C(0, 3, 7), C(-4, 0, 3), C(-7, -3, 0), C(-2, 2, 5)), minor = true } },
            { "lofi", new ClassicTrack { name = "Lo-fi study", bpm = 78, key = 48, prog = P(C(5, 9, 12, 16), C(4, 7, 11, 14), C(2, 5, 9, 12), C(0, 4, 7, 11)) } },
            { "chiptune", new ClassicTrack { name = "Chiptune bounce", bpm = 132, key = 57, prog = P(C(0, 3, 7), C(-4, 0, 3), C(3, 7, 10), C(-2, 2, 5)), minor = true } },
            { "upbeat", new ClassicTrack { name = "Upbeat explainer", bpm = 116, key = 50, prog = P(C(0, 4, 7), C(7, 11, 14), C(9, 12, 16), C(5, 9, 12)) } },
            { "chill", new ClassicTrack { name = "Chill ambient", bpm = 70, key = 48, prog = P(C(0, 4, 7, 11, 14), C(9, 12, 16, 19), C(5, 9, 12, 16), C(7, 11, 14, 17)) } },
            { "mystery_synth", new ClassicTrack { name = "Curious mystery (synth)", bpm = 92, key = 50, prog = P(C(0, 3, 7), C(0, 3, 8), C(-2, 2, 5), C(-5, -2, 2)), minor = true } },
            { "funny_synth", new ClassicTrack { name = "Silly bounce (synth)", bpm = 124, key = 55, prog = P(C(0, 4, 7), C(5, 9, 12), C(7, 11, 14), C(0, 4, 7)) } },
            { "emotional", new ClassicTrack { name = "Anime emotional piano", bpm = 74, key = 52, prog = P(C(0, 4, 7), C(7, 11, 14), C(9, 12, 16), C(5, 9, 12)), gain = 3.2, rev = .5, orch = new[] { "piano", "violins", "violas", "cellos" } } },
            { "battle", new ClassicTrack { name = "Anime battle", bpm = 156, key = 50, prog = P(C(0, 3, 7), C(-4, 0, 3), C(-2, 2, 5), C(-5, -1, 2)), minor = true, gain = 0.4, rev = .25, orch = new[] { "violins", "violas", "cellos", "bass", "horn", "timp", "perc" } } },
            { "adventure", new ClassicTrack { name = "Fantasy adventure", bpm = 112, key = 50, prog = P(C(0, 4, 7), C(-3, 0, 4), C(5, 9, 12), C(7, 11, 14)), gain = 1.9, rev = .4, orch = new[] { "violins", "violas", "cellos", "bass", "horn", "flute", "timp" } } },
            { "epic", new ClassicTrack { name = "Epic choir & taiko", bpm = 88, key = 45, prog = P(C(0, 3, 7), C(-4, 0, 3), C(-7, -3, 0), C(-2, 2, 5)), minor = true, gain = 0.5, rev = .45, orch = new[] { "violas", "cellos", "bass", "horn", "timp", "perc", "vpizz" } } },
            { "slice_of_life", new ClassicTrack { name = "Slice of life", bpm = 104, key = 55, prog = P(C(0, 4, 7, 11), C(5, 9, 12, 16), C(2, 5, 9, 12), C(7, 11, 14, 17)), gain = 2, rev = .3, orch = new[] { "piano", "vpizz", "cpizz", "glock" } } },
            { "tension", new ClassicTrack { name = "Dark tension", bpm = 64, key = 43, prog = P(C(0, 3, 7), C(1, 4, 8), C(0, 3, 6), C(-1, 3, 6)), minor = true, gain = 1.7, rev = .55, orch = new[] { "violins", "violas", "cellos", "bass", "piano", "timp" } } },
            { "forest", new ClassicTrack { name = "Enchanted forest", bpm = 70, key = 53, prog = P(C(0, 4, 7, 14), C(-3, 0, 4, 11), C(5, 9, 12, 16), C(7, 11, 14, 17)), gain = 2.4, rev = .55, orch = new[] { "harp", "violins", "violas", "cellos", "flute", "glock" } } },
            { "nocturne", new ClassicTrack { name = "Classical nocturne (solo piano)", bpm = 56, key = 50, prog = P(C(0, 3, 7), C(-4, 0, 3), C(5, 8, 12), C(-5, -1, 2)), minor = true, gain = 3.6, sgain = 1.5, rev = .6, orch = new[] { "piano" } } },
            { "lament", new ClassicTrack { name = "Classical lament (piano + cello)", bpm = 52, key = 45, prog = P(C(0, 3, 7), C(-2, 2, 5), C(-4, 0, 3), C(-5, -1, 2)), minor = true, gain = 4, sgain = 1.3, rev = .65, orch = new[] { "cellos", "bass", "piano", "solovln" } } },
            { "sad", new ClassicTrack { name = "Sad strings", bpm = 60, key = 50, prog = P(C(0, 3, 7), C(-4, 0, 3), C(-9, -5, -2), C(-5, -1, 2)), minor = true, gain = 6, rev = .6, orch = new[] { "violins", "violas", "cellos", "bass", "piano" } } },
        };

        static Dictionary<string, string> V(params string[] kv) { var d = new Dictionary<string, string>(); for (int i = 0; i + 1 < kv.Length; i += 2) d[kv[i]] = kv[i + 1]; return d; }

        public static readonly Dictionary<string, CompTrack> Comp = new Dictionary<string, CompTrack>
        {
            { "prelude", new CompTrack { lvl = 1.62, bpm = 66, key = 0, prog = new[] { "C", "Dm7/C", "G7/B", "C", "Am/C", "D7/C", "G/B", "Cmaj7/B", "Am7", "D7/A", "G", "C#dim7/G", "Dm/F", "Fm6", "C/E", "Fmaj7/E", "Dm7", "G7", "C", "C7", "Fmaj7", "F#dim7", "G7sus4", "G7", "C/G", "G7", "C" },
                voices = V("acc", "piano"), inst = new[] { "piano" }, intensity = .7, rev = .35 } },
            { "nocturne2", new CompTrack { lvl = 2.32, bpm = 58, key = -3, minor = true, prog = new[] { "Am", "Am/G", "Dm/F", "E7", "Am", "F", "Dm", "E7", "C", "G/B", "Am", "E/G#", "F", "Dm/F", "E7", "Am" },
                voices = V("acc", "piano", "mel", "piano"), accPat = "nocturne", inst = new[] { "piano" }, melRange = new[] { 69, 88 }, rh = "lyric", intensity = .7, rev = .45 } },
            { "chamber", new CompTrack { lvl = 2.88, bpm = 96, key = 2, prog = new[] { "C", "G/B", "Am", "Em/G", "F", "C/E", "Dm7", "G7", "C", "Am", "F", "G", "Em", "Am", "Dm7", "G7", "F", "G", "Em7", "Am", "Dm", "G7", "Csus4", "C" },
                voices = V("mel", "violins", "inner", "violas", "bass", "cellos", "low", "bass"), accPat = "chamber", inst = new[] { "violins", "violas", "cellos", "bass", "vpizz" }, melRange = new[] { 67, 86 }, rh = "flow", intensity = .6, rev = .4 } },
            { "canon", new CompTrack { lvl = 1.8, bpm = 66, key = 2, prog = new[] { "C", "G", "Am", "Em", "F", "C", "F", "G" },
                voices = V("mel", "violins", "mel2", "solovln", "bass", "cellos", "low", "bass", "harp", "harp"), accPat = "canon", inst = new[] { "violins", "solovln", "cellos", "bass", "harp", "violas" }, melRange = new[] { 69, 86 }, rh = "canon", intensity = .65, rev = .5 } },
            { "waltz", new CompTrack { lvl = 2.0, bpm = 168, bpb = 3, key = 5, prog = new[] { "C", "C", "G7", "G7", "G7", "G7", "C", "C", "C", "C7", "F", "F", "C/G", "G7", "C", "C" },
                voices = V("mel", "flute", "mel2", "clarinet", "bass", "cpizz", "chord", "vpizz", "pad", "violas"), accPat = "waltz", inst = new[] { "flute", "clarinet", "cpizz", "vpizz", "violas", "glock" }, melRange = new[] { 72, 91 }, rh = "waltz", intensity = .6, rev = .35 } },
            { "sneaky", new CompTrack { lvl = 2.51, bpm = 112, key = 0, minor = true, prog = new[] { "Am", "Am", "E7", "Am", "Dm", "Am", "E7", "Am", "F", "E7", "Am", "E7" },
                voices = V("mel", "bassoon", "mel2", "clarinet", "bass", "cpizz", "chord", "vpizz"), accPat = "tiptoe", inst = new[] { "bassoon", "clarinet", "cpizz", "vpizz", "timp", "glock" }, melRange = new[] { 48, 67 }, rh = "staccato", intensity = .6, rev = .25 } },
            { "funny", new CompTrack { lvl = 1.95, bpm = 126, key = 7, prog = new[] { "C", "G7", "C", "G7", "F", "C", "G7", "C", "Am", "Dm", "G7", "C", "F", "G7", "C", "C" },
                voices = V("mel", "clarinet", "mel2", "bassoon", "bass", "cpizz", "chord", "vpizz", "bell", "glock"), accPat = "oompah", inst = new[] { "clarinet", "bassoon", "cpizz", "vpizz", "glock", "marimba" }, melRange = new[] { 67, 86 }, rh = "bouncy", intensity = .65, rev = .25 } },
            { "allegro", new CompTrack { lvl = 2.69, bpm = 126, key = 0, minor = true, prog = new[] { "Am", "Dm/A", "E7/G#", "Am", "C", "F", "Dm", "E", "Am", "G", "F", "E", "Dm", "Am/C", "E7", "Am" },
                voices = V("mel", "violins", "inner", "violas", "bass", "cellos", "low", "bass", "keys", "piano"), accPat = "baroque", inst = new[] { "violins", "violas", "cellos", "bass", "piano", "timp" }, melRange = new[] { 69, 88 }, rh = "driving", intensity = .7, rev = .35 } },
            { "pastoral", new CompTrack { lvl = 1.74, bpm = 100, bpb = 3, key = 7, prog = new[] { "C", "F/C", "C", "G/B", "Am", "F", "G", "C", "F", "C/E", "Dm", "G", "Em", "Am", "Dsus4", "G" },
                voices = V("mel", "flute", "mel2", "oboe", "pad", "violas", "bass", "cellos", "harp", "harp"), accPat = "pastoral", inst = new[] { "flute", "oboe", "violas", "cellos", "harp", "clarinet" }, melRange = new[] { 72, 91 }, rh = "six8", intensity = .6, rev = .45 } },
            { "inspire", new CompTrack { lvl = 1.76, bpm = 80, key = 2, prog = new[] { "C", "G/B", "Am", "F", "C", "G", "F", "G", "Am", "F", "C", "G", "Am", "F", "Gsus4", "G" },
                voices = V("mel", "horn", "mel2", "violins", "pad", "violas", "bass", "cellos", "low", "bass", "ost", "violins", "keys", "piano"), accPat = "cinematic", inst = new[] { "horn", "violins", "violas", "cellos", "bass", "piano", "timp", "perc" }, melRange = new[] { 60, 79 }, rh = "broad", intensity = .65, rev = .55 } },
            { "wonder", new CompTrack { lvl = 2.95, bpm = 88, key = 5, prog = new[] { "Cmaj7", "Fmaj7", "Am7", "G6", "Cmaj7", "Fmaj7", "Dm7", "Gsus4", "Em7", "Am7", "Fmaj7", "G", "Cmaj7", "Am7", "Dm7", "G7" },
                voices = V("harp", "harp", "mel", "glock", "mel2", "flute", "pad", "violins", "bass", "cpizz"), accPat = "wonder", inst = new[] { "harp", "glock", "flute", "violins", "cpizz", "perc" }, melRange = new[] { 76, 96 }, rh = "sparkle", intensity = .55, rev = .55 } },
            { "marimba", new CompTrack { lvl = 2.04, bpm = 112, key = 2, prog = new[] { "C", "Am", "F", "G", "C", "Am", "Dm7", "G", "F", "G", "Em", "Am", "F", "G", "C", "C" },
                voices = V("mar", "marimba", "bass", "cpizz", "pad", "violins", "mel", "flute", "stab", "vpizz"), accPat = "marimba", inst = new[] { "marimba", "cpizz", "violins", "flute", "vpizz", "perc" }, melRange = new[] { 72, 91 }, rh = "bouncy", intensity = .55, rev = .3 } },
            { "elegy", new CompTrack { lvl = 2.07, bpm = 58, key = -3, minor = true, prog = new[] { "Am", "F", "C", "G", "Am", "Dm", "E7", "Am", "F", "G", "C", "Am", "Dm", "Am/E", "E7", "Am" },
                voices = V("mel", "cellos", "mel2", "solovln", "pad", "violas", "low", "bass", "keys", "piano"), accPat = "elegy", inst = new[] { "cellos", "solovln", "violas", "bass", "piano", "violins" }, melRange = new[] { 50, 69 }, rh = "lyric", intensity = .6, rev = .55 } },
            { "mystery", new CompTrack { lvl = 2.37, bpm = 84, key = 2, minor = true, prog = new[] { "Am", "Am", "Fmaj7", "E", "Dm", "Am", "Bdim", "E7" },
                voices = V("mel", "clarinet", "bass", "cpizz", "chord", "vpizz", "pad", "trem", "harp", "harp"), accPat = "mystery", inst = new[] { "clarinet", "cpizz", "vpizz", "trem", "harp", "bass", "glock" }, melRange = new[] { 57, 76 }, rh = "curious", intensity = .55, rev = .5 } },
            { "heroic", new CompTrack { lvl = 2.24, bpm = 104, key = 3, prog = new[] { "C", "C", "F", "C", "Am", "F", "G", "G", "C", "Em", "F", "C", "Dm", "G", "C", "C" },
                voices = V("mel", "horn", "mel2", "violins", "inner", "violas", "bass", "cellos", "low", "bass"), accPat = "march", inst = new[] { "horn", "violins", "violas", "cellos", "bass", "timp", "perc" }, melRange = new[] { 60, 79 }, rh = "march", intensity = .7, rev = .45 } },
        };

        /// <summary>Display names of the composed tracks (MUSIC_TRACKS entries with comp: true).</summary>
        public static readonly Dictionary<string, string> CompNames = new Dictionary<string, string>
        {
            { "prelude", "Piano prelude (Bach style)" }, { "nocturne2", "Nocturne (piano, Chopin style)" }, { "chamber", "String quartet explainer" },
            { "canon", "Canon (strings + harp)" }, { "waltz", "Little waltz (flute + strings)" }, { "pastoral", "Morning pastoral (flute + oboe)" },
            { "allegro", "Baroque allegro (Vivaldi style)" }, { "sneaky", "Sneaky pizzicato (comedy)" }, { "funny", "Silly pizzicato (clarinet + bassoon)" },
            { "mystery", "Curious mystery (clarinet + harp)" }, { "wonder", "Wonder (harp + glockenspiel)" }, { "marimba", "Bright marimba (modern explainer)" },
            { "inspire", "Inspiring strings (cinematic)" }, { "heroic", "Heroic march (horns + timpani)" }, { "elegy", "Elegy (cello + strings)" },
        };

        /// <summary>Every built-in track id, in Polybox's menu order.</summary>
        public static readonly string[] Order =
        {
            "synthwave", "lofi", "chiptune", "upbeat", "chill", "mystery_synth", "funny_synth",
            "emotional", "battle", "adventure", "epic", "slice_of_life", "tension", "forest", "nocturne", "lament",
            "prelude", "nocturne2", "chamber", "canon", "waltz", "pastoral", "allegro", "sneaky", "funny", "mystery", "wonder", "marimba", "inspire", "heroic", "elegy",
            "sad",
        };

        public static readonly Dictionary<string, string> Aliases = new Dictionary<string, string>
        {
            { "classical", "prelude" }, { "bach", "prelude" }, { "classical_piano", "nocturne2" }, { "chopin", "nocturne2" }, { "quartet", "chamber" }, { "string_quartet", "chamber" },
            { "strings_explainer", "chamber" }, { "vivaldi", "allegro" }, { "baroque", "allegro" }, { "comedy", "sneaky" }, { "sneaky_pizzicato", "sneaky" }, { "pizzicato", "funny" },
            { "curious", "mystery" }, { "magical", "wonder" }, { "curiosity", "wonder" }, { "inspiring", "inspire" }, { "motivational", "inspire" }, { "march", "heroic" },
            { "heroic_march", "heroic" }, { "elegy_cello", "elegy" }, { "morning", "pastoral" }, { "explainer", "marimba" }, { "bright", "marimba" }, { "pachelbel", "canon" },
            { "cello", "lament" }, { "requiem", "lament" }, { "anime_emotional", "emotional" }, { "piano", "emotional" }, { "anime_battle", "battle" }, { "fight", "battle" },
            { "action", "battle" }, { "fantasy", "adventure" }, { "anime_adventure", "adventure" }, { "choir", "epic" }, { "cinematic", "epic" }, { "daily", "slice_of_life" },
            { "cute", "slice_of_life" }, { "horror", "tension" }, { "suspense", "tension" }, { "dark", "tension" }, { "magic", "forest" }, { "calm_forest", "forest" },
            { "strings", "sad" }, { "sorrow", "sad" },
        };

        public static bool Exists(string id) => id != null && (Classic.ContainsKey(id) || Comp.ContainsKey(id));
        public static string Title(string id) => id == null ? "" : Comp.ContainsKey(id) ? CompNames[id] : Classic.TryGetValue(id, out var c) ? c.name : id;
        /// <summary>Reverb send level of a track (0 = none).</summary>
        public static double Rev(string id) => Comp.TryGetValue(id, out var c) ? c.rev : Classic.TryGetValue(id, out var t) ? t.rev : 0;
        /// <summary>The orchestra instruments a track needs (trackInstruments).</summary>
        public static string[] Instruments(string id) => Comp.TryGetValue(id, out var c) ? c.inst : Classic.TryGetValue(id, out var t) ? t.orch : new string[0];

        // =====================================================================================================
        // Generation environment shared by both generators (one musicInto1 call)
        // =====================================================================================================
        public sealed class Env
        {
            public MusicRender R; public int sr;
            public double from, startAt, dur;
            public float[] noise;
            public HashSet<string> allowed;   // instruments "loaded" for this track (fresh-session orchHas)
            public bool wet;
            public double At(double tt) => startAt + (tt - from);
            public bool OrchHas(string inst) => allowed.Contains(inst) && MusicSamples.Has(inst);
            public OrchSample Tag(string inst, string tag, double seed) => allowed.Contains(inst) ? MusicSamples.Tag(inst, tag, seed) : null;
        }

        /// <summary>orchNote: one real note. Returns false when the instrument / sample is not available.</summary>
        public static bool OrchNoteAdd(Env E, int bus, string inst, double midi, double when, double dur, double vel, NOpt o)
        {
            if (inst == null || !MusicSamples.Inst.TryGetValue(inst, out var P)) return false;
            o = o ?? new NOpt();
            when = Math.Max(when, 0);
            if (double.IsNaN(when) || double.IsInfinity(when) || double.IsNaN(dur) || double.IsInfinity(dur)) return false;
            if (!E.allowed.Contains(inst)) return false;
            OrchSample s; double sm;
            if (o.buf != null) { s = o.buf; sm = midi; }
            else { s = MusicSamples.Pick(inst, midi, vel); if (s == null) return false; sm = s.m; }
            if (s.data == null) return false;
            double rate = Math.Pow(2, (midi - sm) / 12) * (o.detune != 0 ? Math.Pow(2, o.detune / 1200) : 1);
            double bufDur = s.Duration;
            double usable = Math.Max(.2, (bufDur - .4) / rate);
            double a = o.a ?? P.a, rel = o.r ?? P.r;
            double end = when + Math.Max(.03, dur);
            if (P.decay && o.buf == null) end = Math.Min(end, when + usable);
            double peak = Clamp(vel, 0, 1.4) * P.g * o.g;
            var g = new AParam(1);
            g.Set(0, when); g.Lin(peak, when + a);
            if (o.swell != 0) g.Lin(peak * o.swell, end);
            else g.Set(peak, Math.Max(when + a, end));
            g.Target(0, Math.Max(when + a, end), rel / 3);
            var n = new OrchNote
            {
                data = s.data, srcRate = s.rate, rate = rate, bufDur = bufDur, gain = g, bus = bus, stereo = true,
                pan = Clamp(o.pan ?? P.pan, -1, 1), t0 = when,
                wet = E.wet ? (float)(o.wet ?? 1) : 0,
            };
            if (P.lp > 0) { n.hasLp = true; n.lpFreq = Math.Min(18000, P.lp * (.35 + .65 * Clamp(vel, 0, 1)) * o.bright); }
            double stopAt = end + rel * 1.6 + .05;
            double segT = when, off = 0; bool first = true; int guard = 0; double last = when;
            while (guard++ < 40)
            {
                double segLen = (bufDur - off - .4) / rate, xf = .5;
                AParam sg = null;
                if (!first) { sg = new AParam(1); sg.Set(0, segT); sg.Lin(1, segT + xf); }
                if (P.decay || o.buf != null || segT + segLen >= stopAt)
                {
                    double st = Math.Min(stopAt, segT + segLen + .4 / rate);
                    n.segs.Add(new OrchNote.Seg { start = segT, offset = off, stop = st, g = sg }); last = Math.Max(last, st);
                    break;
                }
                double nx = segT + segLen - xf;
                if (sg == null) sg = new AParam(1);
                sg.Set(1, nx); sg.Lin(0, nx + xf);
                n.segs.Add(new OrchNote.Seg { start = segT, offset = off, stop = nx + xf + .02, g = sg }); last = Math.Max(last, nx + xf + .02);
                segT = nx; off = Math.Min(1.1, bufDur * .3); first = false;
            }
            n.t1 = last;
            E.R.notes.Add(n);
            return true;
        }

        // =====================================================================================================
        // chords / voicing / melody (08bb_compose.js)
        // =====================================================================================================
        public sealed class Chord { public int root; public List<int> pcs; public int bass; public int third = -1; }
        static readonly Dictionary<char, int> NotePc = new Dictionary<char, int> { { 'C', 0 }, { 'D', 2 }, { 'E', 4 }, { 'F', 5 }, { 'G', 7 }, { 'A', 9 }, { 'B', 11 } };
        static readonly Regex ChordRx = new Regex(@"^([A-G])([#b]?)([^/]*)(?:/([A-G])([#b]?))?$");

        public static Chord ParseChord(string s)
        {
            var m = ChordRx.Match((s ?? "").Trim());
            if (!m.Success) return new Chord { root = 0, pcs = new List<int> { 0, 4, 7 }, bass = 0 };
            int acc(string x) => x == "#" ? 1 : x == "b" ? -1 : 0;
            int root = (NotePc[m.Groups[1].Value[0]] + acc(m.Groups[2].Value) + 12) % 12;
            string q = m.Groups[3].Value;
            var iv = new List<int> { 0, 4, 7 };
            if (Regex.IsMatch(q, "^m(?!aj)")) iv = new List<int> { 0, 3, 7 };
            if (q.Contains("dim")) iv = new List<int> { 0, 3, 6 };
            if (Regex.IsMatch(q, @"aug|\+")) iv = new List<int> { 0, 4, 8 };
            if (q.Contains("sus4")) iv = new List<int> { 0, 5, 7 };
            if (q.Contains("sus2")) iv = new List<int> { 0, 2, 7 };
            if (q.Contains("maj7")) iv.Add(11); else if (q.Contains("dim7")) iv.Add(9); else if (q.Contains("7")) iv.Add(10);
            if (q.Contains("6") && !q.Contains("7")) iv.Add(9);
            if (Regex.IsMatch(q, "add9|9")) iv.Add(14);
            int bass = m.Groups[4].Success && m.Groups[4].Value.Length > 0 ? (NotePc[m.Groups[4].Value[0]] + acc(m.Groups[5].Value) + 12) % 12 : root;
            var pcs = new List<int>();
            foreach (var x in iv) { int p = (root + x) % 12; if (!pcs.Contains(p)) pcs.Add(p); }
            return new Chord { root = root, pcs = pcs, bass = bass, third = (root + iv[1]) % 12 };
        }

        /// <summary>Smoothest voicing of n notes in [lo, hi] (keeps common tones, moves by step).</summary>
        public static int[] VoiceChord(Chord ch, int[] prev, int lo, int hi, int n, int key)
        {
            var pcs = new List<int>(); foreach (var p in ch.pcs) pcs.Add((p + key) % 12);
            var cand = new List<int>(); for (int m = lo; m <= hi; m++) if (pcs.Contains(Mod(m, 12))) cand.Add(m);
            int[] best = null; double bc = 1e9; int N = cand.Count;
            var pick = new List<int>();
            void Rec(int start)
            {
                if (pick.Count == n)
                {
                    var have = new HashSet<int>(); foreach (var m in pick) have.Add(Mod(m, 12));
                    double c = 0;
                    for (int i = 0; i < Math.Min(pcs.Count, n); i++) if (!have.Contains(pcs[i])) c += 9;
                    if (!have.Contains((ch.root + key) % 12)) c += 6;
                    if (!have.Contains((ch.third + key) % 12)) c += 8;
                    for (int i = 1; i < n; i++) { int g = pick[i] - pick[i - 1]; if (g < 2) c += 6; if (g > 9) c += (g - 9) * 1.5; }
                    if (prev != null) for (int i = 0; i < n; i++) c += Math.Abs(pick[i] - prev[Math.Min(i, prev.Length - 1)]) * 1.1;
                    else c += Math.Abs(pick[0] - (lo + hi) / 2.0 + 4) * .3;
                    if (c < bc) { bc = c; best = pick.ToArray(); }
                    return;
                }
                for (int i = start; i < N; i++) { pick.Add(cand[i]); Rec(i + 1); pick.RemoveAt(pick.Count - 1); }
            }
            Rec(0);
            if (best != null) return best;
            return cand.GetRange(0, Math.Min(n, cand.Count)).ToArray();
        }

        public struct TuneNote { public int bar; public double beat, dur, m; public bool accent; }

        static readonly Dictionary<string, double[][][]> Rhythms = new Dictionary<string, double[][][]>
        {
            { "lyric", R3(R2(0, 2, 2, 1, 3, 1), R2(0, 3, 3, 1), R2(0, 1.5, 1.5, .5, 2, 2), R2(0, 4), R2(1, 1, 2, 2)) },
            { "flow", R3(R2(0, 1, 1, 1, 2, 1.5, 3.5, .5), R2(0, 2, 2, 1, 3, 1), R2(0, .5, .5, .5, 1, 1, 2, 2), R2(0, 1.5, 1.5, .5, 2, 1, 3, 1)) },
            { "canon", R3(R2(0, 1, 1, 1, 2, 1, 3, 1), R2(0, .5, .5, .5, 1, .5, 1.5, .5, 2, 1, 3, 1), R2(0, 2, 2, 2)) },
            { "waltz", R3(R2(0, 2, 2, 1), R2(0, 1, 1, 1, 2, 1), R2(0, 3), R2(0, 1.5, 1.5, .5, 2, 1)) },
            { "staccato", R3(R2(0, .4, 1, .4, 2, .4, 3, .4), R2(0, .4, .5, .4, 1, .4, 2, .9), R2(0, .4, 1.5, .4, 2, .4, 3, .4), R2(0, .4, .5, .4, 1, .4, 1.5, .4, 2, 1.5)) },
            { "bouncy", R3(R2(0, .5, .5, .5, 1, 1, 2, .5, 3, 1), R2(0, 1.5, 1.5, .5, 2, 1, 3, .5, 3.5, .5), R2(0, .5, 1, .5, 1.5, .5, 2, 2)) },
            { "driving", R3(R2(0, .5, .5, .5, 1, .5, 1.5, .5, 2, .5, 2.5, .5, 3, 1), R2(0, 1, 1, .5, 1.5, .5, 2, 1, 3, 1), R2(0, .25, .25, .25, .5, .5, 1, 1, 2, 2)) },
            { "six8", R3(R2(0, 1.5, 1.5, .5, 2, 1), R2(0, .5, .5, .5, 1, .5, 1.5, 1.5), R2(0, 3), R2(0, 1, 1, 1, 2, 1)) },
            { "broad", R3(R2(0, 3, 3, 1), R2(0, 2, 2, 2), R2(0, 1.5, 1.5, .5, 2, 2), R2(0, 4)) },
            { "sparkle", R3(R2(0, 1, 1.5, .5, 2, 1, 3, 1), R2(0, .5, .5, .5, 1, 2), R2(1, 1, 2, 1, 3, 1)) },
            { "curious", R3(R2(0, 1, 1.5, .5, 2, 2), R2(0, .5, .5, .5, 1, 1, 3, 1), R2(0, 3), R2(1, .5, 1.5, .5, 2, 2)) },
            { "march", R3(R2(0, 1.5, 1.5, .5, 2, 1, 3, 1), R2(0, 1, 1, 1, 2, 2), R2(0, .75, .75, .25, 1, 1, 2, 1, 3, 1)) },
        };
        static double[][] R2(params double[] p) { var r = new double[p.Length / 2][]; for (int i = 0; i < r.Length; i++) r[i] = new[] { p[2 * i], p[2 * i + 1] }; return r; }
        static double[][][] R3(params double[][][] x) => x;

        /// <summary>Motif-based 8-bar phrases over the chords (makeTune).</summary>
        public static List<TuneNote> MakeTune(Rng r, Chord[] chords, int key, int chordKey, bool minor, int bpb, int loM, int hiM, double[][][] RH)
        {
            int[] scale = minor ? new[] { 0, 2, 3, 5, 7, 8, 10 } : new[] { 0, 2, 4, 5, 7, 9, 11 };
            int K = key, CK = chordKey;
            int degMidi(int d) => K + 12 * (int)Math.Floor(d / 7.0) + scale[Mod(d, 7)];
            int midiDeg(double m) { int best = 0; double bd = 99; for (int d = -14; d < 35; d++) { double x = Math.Abs(degMidi(d) - m); if (x < bd) { bd = x; best = d; } } return best; }
            int lo = midiDeg(loM), hi = midiDeg(hiM);
            var outL = new List<TuneNote>();
            double[][] pickR() => RH[(int)Math.Floor(r.Next() * RH.Length)];
            int cur = midiDeg((loM + hiM) / 2.0);
            for (int p0 = 0; p0 < chords.Length; p0 += 8)
            {
                var A1 = pickR(); var A2 = pickR(); var B1 = pickR(); var B2 = pickR();
                var conA = new int[16]; var conB = new int[16];
                for (int i = 0; i < 16; i++)
                {
                    double s = r.Next(); conA[i] = s < .45 ? 1 : s < .8 ? -1 : s < .9 ? 2 : -2;
                    double t = r.Next(); conB[i] = t < .4 ? -1 : t < .75 ? 1 : t < .88 ? 3 : -3;
                }
                int phraseIdx = p0 / 8;
                for (int b = 0; b < 8 && p0 + b < chords.Length; b++)
                {
                    int bar = p0 + b; var ch = chords[bar];
                    char role = b < 2 ? 'A' : b < 4 ? 'A' : b < 6 ? 'B' : b == 6 ? 'A' : 'C';
                    double[][] Rr = role == 'C' ? new[] { new[] { 0, bpb * .75 } } : (role == 'A' ? (b % 2 == 1 ? A2 : A1) : (b % 2 == 1 ? B2 : B1));
                    var con = role == 'B' ? conB : conA;
                    if (b == 2) cur += r.Next() < .5 ? 1 : 2;
                    if (b == 6) cur -= 1;
                    for (int i = 0; i < Rr.Length; i++)
                    {
                        double on = Rr[i][0], du = Rr[i][1];
                        if (role == 'C')
                        {
                            int target = phraseIdx % 2 == 0 ? (r.Next() < .5 ? 4 : 1) : 0;
                            int best = cur, bd = 99;
                            for (int d = cur - 5; d <= cur + 5; d++) if (Mod(d, 7) == target && Math.Abs(d - cur) < bd) { bd = Math.Abs(d - cur); best = d; }
                            cur = best;
                        }
                        else cur += con[(i + (b % 2) * 4) % 16];
                        if (cur < lo) cur = lo + (lo - cur);
                        if (cur > hi) cur = hi - (cur - hi);
                        double m = degMidi(cur);
                        if (minor && Mod(cur, 7) == 6 && ch.pcs.Exists(p => (p + CK) % 12 == (K + 11) % 12)) m += 1; // harmonic minor over V
                        bool strong = on == 0 || (bpb == 4 && on == 2);
                        if (strong && role != 'C')
                        {
                            int best = cur, bd = 9;
                            for (int d = cur - 2; d <= cur + 2; d++)
                            {
                                int mm = degMidi(d);
                                bool inChord = false; foreach (var p in ch.pcs) if ((p + CK) % 12 == Mod(mm, 12)) { inChord = true; break; }
                                if (inChord && Math.Abs(d - cur) < bd) { bd = Math.Abs(d - cur); best = d; }
                            }
                            cur = best; m = degMidi(cur);
                        }
                        outL.Add(new TuneNote { bar = bar, beat = on, dur = du, m = m, accent = on == 0 });
                    }
                }
            }
            return outL;
        }

        public static double[][][] RhythmSet(string name) => name != null && Rhythms.TryGetValue(name, out var r) ? r : Rhythms["flow"];
    }
}
