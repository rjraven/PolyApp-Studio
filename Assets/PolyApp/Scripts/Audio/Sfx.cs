// [sfx] Sound effects: {"do": "sfx", "name": "thud", "vol": 0.8} at the event time. Samples are the Kenney CC0 set
// Polybox ships (StreamingAssets/Sfx/<name>_<n>.wav, converted from Polybox's Opus .ogg; a variation picked by time so repeats differ), plus a few made in
// code: whoosh (camera whips / fast moves), rumble (big low boom), impact (heavy hit + low thump).
// User rule (2026-11-01): MINIMAL — a few effects that fit (falls, impacts, whips), never one on every line.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace PolyApp
{
    public static class Sfx
    {
        public const int Rate = 44100;
        static readonly Dictionary<string, List<float[]>> samples = new Dictionary<string, List<float[]>>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> loading = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public static string Dir => Path.Combine(PolyPaths.Content, "Sfx");

        static readonly Dictionary<string, string> Alias = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "fall", "thud" }, { "land", "impact_soft" }, { "hit", "heavy_hit" }, { "rock", "rock_hit" }, { "step", "footstep" },
            { "boom", "rumble" }, { "swoosh", "whoosh" }, { "whip", "whoosh" },
            // [ep1 sfx 2026-11-08] friendly names used in the Vault 7 script
            { "knocks", "knock3" }, { "three_knocks", "knock3" }, { "hologram", "chime" }, { "holo", "chime" }, { "speaker", "crackle" },
            { "intercom", "crackle" }, { "camera_whirr", "whirr" }, { "servo", "whirr" }, { "clang", "clank" }, { "water_drip", "drip" },
            { "monitor_beep", "beep" }, { "vault_hum", "hum" }, { "electric_hum", "hum" }, { "generator", "genhum" }, { "servers", "genhum" },
            { "pages", "paper" }, { "vault_knock", "vaultknock" }, { "door_knock", "vaultknock" }, { "chime_out", "chimeout" }, { "vanish", "chimeout" }, { "hiss", "door_slide" }, { "glitch", "cam_glitch" },
        };
        public static string Canon(string n) { n = (n ?? "").Trim().ToLowerInvariant(); if (AshenAlias.TryGetValue(n, out var b)) return b; return Alias.TryGetValue(n, out var a) ? a : n; }
        static bool Synth(string n) => n == "whoosh" || n == "rumble" || n == "impact" || AshenNames.Contains(n);
        // [ashen] made in code: sword_swing, demon_laugh, ink_rise, tea_pour, bolt, chant, coins, ash_crack, floor_crack, burn, cup
        static readonly HashSet<string> AshenNames = new HashSet<string> { "sword_swing", "demon_laugh", "ink_rise", "tea_pour", "bolt", "chant", "coins", "ash_crack", "floor_crack", "burn", "cup" };
        static readonly Dictionary<string, string> AshenAlias = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        { { "sword", "sword_swing" }, { "swing", "sword_swing" }, { "slash", "sword_swing" }, { "laugh", "demon_laugh" }, { "shadow_laugh", "demon_laugh" },
          { "shadow_rise", "ink_rise" }, { "rise", "ink_rise" }, { "pour", "tea_pour" }, { "bolt_slide", "bolt" }, { "chanting", "chant" }, { "coin", "coins" },
          { "purse", "coins" }, { "crack", "ash_crack" }, { "crumble", "ash_crack" }, { "floorboards", "floor_crack" }, { "creak", "floor_crack" },
          { "sizzle", "burn" }, { "saucer", "cup" }, { "fire", "crackle" } };

        /// <summary>[lint] Is there a sound for this name (or its alias)? A synth name, a loaded set, or Sfx/<name>_0.wav / _1.wav.</summary>
        public static bool Exists(string raw)
        {
            string n = Canon(raw); if (n == "impact") return true;
            if (Synth(n) || samples.ContainsKey(n)) return true;
            try { return File.Exists(Path.Combine(Dir, n + "_0.wav")) || File.Exists(Path.Combine(Dir, n + "_1.wav")); } catch { return true; }
        }

        /// <summary>Loads the sample sets the names need (synth ones are made on the spot).</summary>
        public static IEnumerator Preload(IEnumerable<string> names)
        {
            foreach (var raw in names)
            {
                string n = Canon(raw);
                var need = new List<string> { n }; if (n == "impact") need = new List<string> { "heavy_hit" };
                foreach (var set in need)
                {
                    if (Synth(set) || samples.ContainsKey(set) || loading.Contains(set)) continue;
                    loading.Add(set);
                    var list = new List<float[]>();
                    for (int i = 0; i < 12; i++)
                    {
                        // WAV (the Polybox .ogg files are Opus, which Unity cannot decode)
                        string p = Path.Combine(Dir, set + "_" + i + ".wav");
                        if (!File.Exists(p)) { if (i > 0) break; else continue; }
                        AudioClip clip = null; string err = null;
                        yield return AudioMix.LoadClip(p, (c, e) => { clip = c; err = e; });
                        if (clip == null) { Debug.LogWarning("[Sfx] " + p + ": " + err); continue; }
                        int ch = Mathf.Max(1, clip.channels), n2 = clip.samples; var d = new float[n2 * ch]; clip.GetData(d, 0);
                        var mono = new float[n2]; for (int k = 0; k < n2; k++) { float a = 0; for (int c = 0; c < ch; c++) a += d[k * ch + c]; mono[k] = a / ch; }
                        if (clip.frequency != Rate) mono = Resample(mono, clip.frequency, Rate);
                        UnityEngine.Object.Destroy(clip);
                        list.Add(mono);
                    }
                    samples[set] = list; loading.Remove(set);
                    if (list.Count == 0) Debug.LogWarning("[Sfx] no samples for '" + set + "' in " + Dir);
                }
            }
        }

        /// <summary>The sound for an effect at time t (mono, Rate), or null when unknown / not loaded yet.</summary>
        public static float[] Get(string raw, float t)
        {
            string n = Canon(raw);
            uint seed = (uint)Mathf.RoundToInt(t * 997f) * 2654435761u;
            switch (n)
            {
                case "whoosh": return Whoosh(seed);
                case "rumble": return Rumble(seed);
                case "impact":
                    {
                        var hit = Pick("heavy_hit", seed); var low = Rumble(seed, 0.7f, 0.55f);
                        if (hit == null) return low;
                        var o = new float[Mathf.Max(hit.Length, low.Length)];
                        for (int i = 0; i < hit.Length; i++) o[i] += hit[i];
                        for (int i = 0; i < low.Length; i++) o[i] += low[i] * 0.8f;
                        return o;
                    }
                case "door_slide": return Soft(n, Pick(n, seed), 1.2f, 1800f, 0.45f);   // [ears] was a 2.4 s hiss, 95 % above 2.5 kHz
                case "light_on": case "light_off": return Soft(n, Pick(n, seed), 0.7f, 2200f, 0.55f); // [ears] 3 s, centroid 3.6 kHz
                default: return AshenNames.Contains(n) ? Ashen(n, seed) : Pick(n, seed);
            }
        }

        // [ashen] synthesized one-shots for The Ashen Village (pure in seed, peak-normalised to a gentle level)
        static readonly Dictionary<string, float[]> ashenCache = new Dictionary<string, float[]>();
        static float[] Ashen(string n, uint seed)
        {
            string key = n + "|" + (seed % 4); if (ashenCache.TryGetValue(key, out var c)) return c;
            var rng = new System.Random((int)((seed % 4) * 7919 + n.Length * 131));
            float R() => (float)rng.NextDouble() * 2 - 1;
            float len = n == "chant" ? 4f : n == "tea_pour" ? 2.2f : n == "demon_laugh" ? 2.2f : n == "ink_rise" ? 2f : n == "ash_crack" ? 2.5f : n == "burn" ? 1.5f : n == "coins" ? .9f : n == "floor_crack" ? 1.2f : n == "bolt" ? .6f : n == "cup" ? .5f : .45f;
            int N = (int)(len * Rate); var o = new float[N]; float lp = 0, lp2 = 0, bp = 0, hp = 0, ph = 0, ph2 = 0, peakTarget = .4f;
            var hits = new List<(int at, float f, float k)>();
            if (n == "coins") for (int i = 0; i < 9; i++) hits.Add(((int)((.02f + i * .07f + R() * .03f) * Rate), 3200f + R() * 1400f, .5f + .5f * Mathf.Abs(R())));
            if (n == "ash_crack" || n == "floor_crack") for (float t = 0; t < len * .8f; t += .03f + Mathf.Abs(R()) * (n == "ash_crack" ? .18f : .1f)) hits.Add(((int)(t * Rate), 0, .4f + .6f * Mathf.Abs(R())));
            for (int i = 0; i < N; i++)
            {
                float t = i / (float)Rate, u = t / len, x = R(), s = 0;
                switch (n)
                {
                    case "sword_swing": // heavy blade through air: a low swish, a bit brighter than the transition whoosh
                        { float env = Mathf.Sin(Mathf.PI * u); env *= env; float fc = Mathf.Lerp(300f, 1400f, Mathf.Sin(Mathf.PI * u)); float f = 2f * Mathf.Sin(Mathf.PI * fc / Rate); lp += f * bp; hp = x - lp - 1.1f * bp; bp += f * hp; s = bp * env; break; }
                    case "demon_laugh": // child-like "ha" syllables pitched down, doubled an octave lower, breathy
                        { float syl = t * 5.2f, sp = syl - Mathf.Floor(syl); float env = Mathf.Sin(Mathf.PI * Mathf.Clamp01(sp / .7f)) * (1f - u * .6f); env = sp < .7f ? env : 0;
                          float fr = 210f - 40f * u + 25f * sp; ph += 2 * Mathf.PI * fr / Rate; ph2 += 2 * Mathf.PI * fr * .5f / Rate;
                          float voice = Mathf.Sin(ph) + .5f * Mathf.Sin(2 * ph) + .3f * Mathf.Sin(3 * ph) + .8f * Mathf.Sin(ph2) + .4f * Mathf.Sin(2 * ph2);
                          lp += (x - lp) * .2f; s = (voice * .6f + lp * 1.2f) * env; break; }
                    case "ink_rise": // wet, rising bubbling hiss with a low swell
                        { lp += (x - lp) * (.02f + .1f * u); lp2 += (lp - lp2) * .05f; ph += 2 * Mathf.PI * (45f + 40f * u) / Rate; float bub = Mathf.Sin(t * 40f + 3f * Mathf.Sin(t * 13f)) > .85f ? 1 : 0;
                          s = (lp2 * 6f + Mathf.Sin(ph) * .5f + bub * lp * 2f) * Mathf.Sin(Mathf.PI * Mathf.Min(1f, u * 1.4f)); break; }
                    case "tea_pour": // trickling liquid: band-passed noise, gurgle modulation, then the cup filling (pitch rises)
                        { float fc = 900f + 900f * u; float f = 2f * Mathf.Sin(Mathf.PI * fc / Rate); lp += f * bp; hp = x - lp - .25f * bp; bp += f * hp;
                          float g = .6f + .4f * Mathf.Sin(t * 37f + 4f * Mathf.Sin(t * 9f)); float env = Mathf.Min(1f, t / .1f) * Mathf.Min(1f, (len - t) / .3f); s = bp * g * env * .7f; break; }
                    case "bolt": // iron bolt sliding: scrape then a clack
                        { lp += (x - lp) * .3f; float scrape = t < .4f ? (x - lp) * (.5f + .5f * Mathf.Sin(t * 180f)) * Mathf.Sin(Mathf.PI * t / .4f) : 0;
                          float clack = t > .42f ? Mathf.Exp(-(t - .42f) * 40f) * (Mathf.Sin(2 * Mathf.PI * 900f * t) + x * .6f) : 0; s = scrape * .5f + clack; break; }
                    case "chant": // distant voices droning one low phrase (two voices, slow vowel swells), wide and soft
                        { float sw = .5f + .5f * Mathf.Sin(2 * Mathf.PI * t / 1.3f - 1.5f); ph += 2 * Mathf.PI * 147f / Rate; ph2 += 2 * Mathf.PI * 220.5f / Rate;
                          float v = Mathf.Sin(ph) + .6f * Mathf.Sin(2 * ph) + .4f * Mathf.Sin(3 * ph) + .5f * Mathf.Sin(ph2) + .3f * Mathf.Sin(2 * ph2);
                          lp += (v * sw - lp) * .08f; s = lp * Mathf.Min(1f, t / .6f) * Mathf.Min(1f, (len - t) / .8f); peakTarget = .25f; break; }
                    case "burn": // sizzle: crackly high noise with pops, fading
                        { lp += (x - lp) * .5f; float hi = x - lp; float pop = Mathf.Abs(R()) > .9993f ? 1 : 0; s = (hi * (.5f + .5f * Mathf.Abs(Mathf.Sin(t * 70f))) + pop * 3f) * Mathf.Exp(-u * 1.5f); break; }
                    case "cup": // cup set down on a saucer: two quick ceramic ticks
                        { float a = Mathf.Exp(-t * 60f), b = t > .09f ? Mathf.Exp(-(t - .09f) * 70f) : 0; s = (Mathf.Sin(2 * Mathf.PI * 2300f * t) + .5f * Mathf.Sin(2 * Mathf.PI * 3700f * t)) * (a + .7f * b); break; }
                }
                foreach (var hh in hits)
                {
                    float hu = (i - hh.at) / (float)Rate; if (hu < 0 || hu > .25f) continue;
                    if (n == "coins") s += Mathf.Exp(-hu * 35f) * hh.k * (Mathf.Sin(2 * Mathf.PI * hh.f * hu) + .6f * Mathf.Sin(2 * Mathf.PI * hh.f * 1.48f * hu));
                    else { float e = Mathf.Exp(-hu * (n == "ash_crack" ? 55f : 30f)) * hh.k; s += x * e * (n == "floor_crack" ? 1.4f : 1f) + (n == "floor_crack" ? Mathf.Sin(2 * Mathf.PI * 180f * hu) * e : 0); }
                }
                if (n == "ash_crack") { lp2 += (x - lp2) * .02f; s += lp2 * 1.5f * Mathf.Clamp01(u * 2f) * (1f - u); } // falling ash hush
                o[i] = s;
            }
            float peak = 1e-6f; foreach (var v in o) peak = Mathf.Max(peak, Mathf.Abs(v));
            float gn = peakTarget / peak; for (int i = 0; i < N; i++) o[i] *= gn;
            int fo = Mathf.Min(N / 4, (int)(.02f * Rate)); for (int i = 0; i < fo; i++) o[N - 1 - i] *= i / (float)fo;
            ashenCache[key] = o; return o;
        }

        // [ears 2026-11-08] user: the door / light sounds "shhhh" hurt. Shorten (fade out), 2-pole low-pass (no hiss),
        // fixed gain. Cached per source array (Get runs for every cue on each rebuild).
        static readonly Dictionary<float[], float[]> softCache = new Dictionary<float[], float[]>();
        static float[] Soft(string n, float[] src, float maxLen, float cutoff, float gain)
        {
            if (src == null) return null;
            if (softCache.TryGetValue(src, out var c)) return c;
            int len = Mathf.Min(src.Length, (int)(maxLen * Rate)); var o = new float[len];
            float a = 1f - Mathf.Exp(-2f * Mathf.PI * cutoff / Rate), s1 = 0, s2 = 0;
            int fade = Mathf.Min(len, (int)(0.25f * Rate)), att = (int)(0.01f * Rate);
            for (int i = 0; i < len; i++)
            {
                s1 += a * (src[i] - s1); s2 += a * (s1 - s2);
                float env = 1f;
                if (i < att) env = i / (float)att;
                if (i > len - fade) env *= (len - i) / (float)fade;
                o[i] = s2 * env * gain;
            }
            softCache[src] = o; return o;
        }

        static float[] Pick(string set, uint seed)
        {
            if (!samples.TryGetValue(set, out var l) || l.Count == 0) return null;
            return l[(int)(seed % (uint)l.Count)];
        }

        // soft, low "air" whoosh, 0.5 s. [ears 2026-11-08] user: the old one (noise sweeping to 2.6 kHz, resonant
        // filter, 0.42 s) "hurts my ears" -> centre now 220-900 Hz, a damped filter (no whistle), a 2-pole low-pass
        // that removes the hiss above ~1.5 kHz, slow smooth attack + release, and the result normalised to a fixed
        // gentle peak (0.32) so no seed can come out louder than another.
        static float[] Whoosh(uint seed)
        {
            int n = (int)(0.5f * Rate); var o = new float[n]; var rng = new System.Random((int)(seed & 0x7fffffff));
            float lp = 0, bp = 0, hp, s1 = 0, s2 = 0, peak = 1e-6f;
            float a = 1f - Mathf.Exp(-2f * Mathf.PI * 1500f / Rate);                 // one-pole coefficient (~1.5 kHz)
            for (int i = 0; i < n; i++)
            {
                float u = i / (float)n;
                float env = Mathf.Sin(Mathf.PI * u); env *= env * env;                 // smooth in AND out (no click, no sharp front)
                float fc = Mathf.Lerp(220f, 900f, Mathf.Sin(Mathf.PI * u));            // low, airy sweep
                float f = 2f * Mathf.Sin(Mathf.PI * fc / Rate), q = 1.3f;              // damped state-variable filter
                float x = (float)(rng.NextDouble() * 2 - 1);
                lp += f * bp; hp = x - lp - q * bp; bp += f * hp;
                s1 += a * (bp - s1); s2 += a * (s1 - s2);                              // 2-pole low-pass: no hiss
                o[i] = s2 * env;
                peak = Mathf.Max(peak, Mathf.Abs(o[i]));
            }
            float g = 0.32f / peak;
            for (int i = 0; i < n; i++) o[i] *= g;
            return o;
        }

        // low boom: a falling sine + low-passed noise, 1.4 s
        static float[] Rumble(uint seed, float len = 1.4f, float gain = 0.9f)
        {
            int n = (int)(len * Rate); var o = new float[n]; var rng = new System.Random((int)((seed >> 1) & 0x7fffffff));
            float lp = 0, ph = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate, u = i / (float)n;
                float env = Mathf.Min(1f, t / 0.012f) * Mathf.Exp(-u * 4.2f);
                float fr = Mathf.Lerp(70f, 34f, u); ph += 2 * Mathf.PI * fr / Rate;
                float x = (float)(rng.NextDouble() * 2 - 1); lp += (x - lp) * 0.02f;
                o[i] = (Mathf.Sin(ph) * 0.7f + lp * 3.2f) * env * gain;
            }
            return o;
        }

        static float[] Resample(float[] src, int from, int to)
        {
            int n = Mathf.Max(1, (int)((long)src.Length * to / from)); var o = new float[n];
            for (int i = 0; i < n; i++) { float p = i * (float)from / to; int a = (int)p; float f = p - a; float x0 = src[Mathf.Min(a, src.Length - 1)], x1 = src[Mathf.Min(a + 1, src.Length - 1)]; o[i] = x0 + (x1 - x0) * f; }
            return o;
        }
    }
}
