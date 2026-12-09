// The orchestra sample bank (port of Polybox 08a_orch.js): VSCO 2 CE recordings in
// StreamingAssets/Audio/Orchestra/*.ogg + index.json, loaded once and kept as float arrays (thread-safe reads).
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace PolyApp
{
    public sealed class OrchSample
    {
        public string key, inst, tag;
        public double m = double.NaN;   // recorded MIDI note (NaN for tagged hits / rolls)
        public int v;                   // piano layer 1 = soft, 2 = medium
        public float[] data;            // mono
        public int rate;
        public double Duration => data == null || rate <= 0 ? 0 : data.Length / (double)rate;
    }

    /// <summary>Per instrument: attack, release (s), level, stereo seat, brightness filter (Hz at full velocity), decays naturally.</summary>
    public struct OrchInst
    {
        public double a, r, g, pan, lp; public bool decay;
        public OrchInst(double a, double r, double g, double pan, double lp, bool decay = false) { this.a = a; this.r = r; this.g = g; this.pan = pan; this.lp = lp; this.decay = decay; }
    }

    public static class MusicSamples
    {
        public static readonly Dictionary<string, OrchInst> Inst = new Dictionary<string, OrchInst>
        {
            { "piano",    new OrchInst(.003, .35, 1.0,  0,    9000, true) },
            { "harp",     new OrchInst(.002, .9,  .9,  -.38,  9000, true) },
            { "violins",  new OrchInst(.12,  .45, .55, -.32,  7000) },
            { "solovln",  new OrchInst(.1,   .4,  .6,  -.15,  8000) },
            { "violas",   new OrchInst(.12,  .45, .55,  .12,  6000) },
            { "cellos",   new OrchInst(.12,  .5,  .6,   .3,   5000) },
            { "bass",     new OrchInst(.1,   .5,  .6,   .4,   3500) },
            { "trem",     new OrchInst(.15,  .5,  .45, -.25,  7000) },
            { "flute",    new OrchInst(.08,  .3,  .55, -.1,   9000) },
            { "oboe",     new OrchInst(.06,  .25, .45,  .1,   8000) },
            { "clarinet", new OrchInst(.06,  .3,  .5,  -.18,  7000) },
            { "bassoon",  new OrchInst(.05,  .25, .55,  .2,   5000) },
            { "horn",     new OrchInst(.09,  .4,  .5,  -.22,  5000) },
            { "vpizz",    new OrchInst(.002, .25, .8,  -.3,   8000, true) },
            { "cpizz",    new OrchInst(.002, .3,  .85,  .3,   6000, true) },
            { "glock",    new OrchInst(.001, .8,  .5,   .2,  12000, true) },
            { "marimba",  new OrchInst(.002, .4,  .8,   .05, 10000, true) },
            { "timp",     new OrchInst(.002, .9,  .9,   .08,     0, true) },
            { "perc",     new OrchInst(.002, 1.2, .7,   .15,     0, true) },
        };

        static readonly Dictionary<string, List<OrchSample>> byInst = new Dictionary<string, List<OrchSample>>();
        static readonly HashSet<string> loaded = new HashSet<string>();
        static readonly HashSet<string> loading = new HashSet<string>();
        static bool indexRead;
        public static string Error;

        public static string Folder => Path.Combine(Application.streamingAssetsPath, "Audio", "Orchestra");

        static void ReadIndex()
        {
            if (indexRead) return;
            indexRead = true;
            try
            {
                var path = Path.Combine(Folder, "index.json");
                if (!File.Exists(path)) { Error = "Orchestra samples missing (" + path + ")"; return; }
                var d = Json.Parse(File.ReadAllText(path)) as Dictionary<string, object>;
                if (d == null) return;
                var keys = new List<string>(d.Keys);
                keys.Sort(StringComparer.Ordinal);   // JS object key order = insertion order of index.json (sorted file names)
                foreach (var k in keys)
                {
                    if (!(d[k] is Dictionary<string, object> o)) continue;
                    var s = new OrchSample { key = k, inst = o.S("i", ""), tag = o.S("tag", "") ?? "", v = o.I("v", 0) };
                    if (o.Get("m") is double mm) s.m = mm;
                    if (!byInst.TryGetValue(s.inst, out var L)) byInst[s.inst] = L = new List<OrchSample>();
                    L.Add(s);
                }
            }
            catch (Exception e) { Error = "Orchestra index: " + e.Message; }
        }

        /// <summary>True when every sample of the instrument is in memory (Polybox orchHas).</summary>
        public static bool Has(string inst) { lock (loaded) return loaded.Contains(inst); }
        public static bool HasAll(IEnumerable<string> insts) { foreach (var i in insts) if (!Has(i)) return false; return true; }

        /// <summary>Loads every sample of these instruments (coroutine; later calls are free).</summary>
        public static IEnumerator Load(IEnumerable<string> insts)
        {
            ReadIndex();
            var todo = new List<string>();
            foreach (var i in insts) if (Inst.ContainsKey(i) && !Has(i) && !todo.Contains(i)) todo.Add(i);
            foreach (var inst in todo)
            {
                while (loading.Contains(inst)) yield return null;   // another caller is loading it
                if (Has(inst)) continue;
                loading.Add(inst);
                if (byInst.TryGetValue(inst, out var list))
                {
                    int pending = 0;
                    foreach (var s in list)
                    {
                        if (s.data != null) continue;
                        pending++;
                        var smp = s;
                        MusicSystem.Runner.StartCoroutine(AudioMix.LoadClip(Path.Combine(Folder, s.key + ".ogg"), (clip, err) =>
                        {
                            if (clip != null)
                            {
                                smp.data = ClipMono(clip, out smp.rate);
                                UnityEngine.Object.Destroy(clip);
                            }
                            else Debug.LogWarning("[Music] " + err);
                            pending--;
                        }));
                    }
                    while (pending > 0) yield return null;
                }
                lock (loaded) loaded.Add(inst);
                loading.Remove(inst);
            }
        }

        /// <summary>Clip samples as mono floats (stereo files are averaged).</summary>
        public static float[] ClipMono(AudioClip clip, out int rate)
        {
            rate = clip.frequency;
            int ch = Mathf.Max(1, clip.channels);
            var all = new float[clip.samples * ch];
            clip.GetData(all, 0);
            if (ch == 1) return all;
            var m = new float[clip.samples];
            for (int i = 0; i < m.Length; i++) { float s = 0; for (int c = 0; c < ch; c++) s += all[i * ch + c]; m[i] = s / ch; }
            return m;
        }

        /// <summary>Nearest recorded note (piano: soft or medium layer by velocity). Null when none (orchPick).</summary>
        public static OrchSample Pick(string inst, double midi, double vel)
        {
            if (!byInst.TryGetValue(inst, out var ks) || double.IsNaN(midi)) return null;
            OrchSample best = null; double bd = 1e9;
            int layer = inst == "piano" ? (vel < .5 ? 1 : 2) : 0;
            foreach (var s in ks)
            {
                if (double.IsNaN(s.m) || s.data == null) continue;
                double d = Math.Abs(s.m - midi) + (midi > s.m ? .4 : 0) + (layer != 0 && s.v != layer ? 3 : 0);
                if (d < bd) { bd = d; best = s; }
            }
            return best;
        }

        /// <summary>A tagged recording (timpani hits, cymbals...), chosen by seed (orchTagBuf).</summary>
        public static OrchSample Tag(string inst, string tag, double seed)
        {
            if (!byInst.TryGetValue(inst, out var all)) return null;
            List<OrchSample> ks = null;
            foreach (var s in all) if (s.tag == tag && s.data != null) (ks ??= new List<OrchSample>()).Add(s);
            if (ks == null) return null;
            int sd = Math.Abs(unchecked((int)(long)seed));
            return ks[sd % ks.Count];
        }
    }
}
