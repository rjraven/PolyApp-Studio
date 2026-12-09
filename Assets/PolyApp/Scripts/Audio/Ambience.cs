// [ambience] Quiet background sound per scene, made in code (no files, no credits), like Polybox's "ambience" bus:
//   sea   = surf (waves arriving every 5-9 s, a crash then a hiss wash) + soft wind; calmer at night
//   space = a very low, slowly swelling hum
//   dorm  = nothing (a room tone reads as noise on phone speakers)
//   egypt = soft desert wind in random gusts · expo = room tone + distant murmur + far footsteps
//   lab = 60 Hz machine hum + fan + rare relay clicks · tavern = muffled bar murmur + rare glass clinks
//   (all noise-based with randomised event times from the seed: nothing loops)
// Script: "ambience": false (off) | {"vol": 0.5} (0..1, default 0.5). Ducked a little under the voice like the music.
// Pure function of (scene, length, seed), so preview and export match. User request 2026-11-01.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public static class Ambience
    {
        public const int Rate = 44100;
        static readonly Dictionary<string, float[]> cache = new Dictionary<string, float[]>();

        public static float[] Make(string preset, string time, float seconds, int seed)
        {
            preset = EraRooms.Base((preset ?? "").ToLowerInvariant()); time = (time ?? "day").ToLowerInvariant(); // [rooms] halls murmur, labs hum
            if (seconds < 0.3f || (preset != "sea" && preset != "space" && preset != "egypt" && preset != "expo" && preset != "lab" && preset != "tavern" && preset != "ashen_village" && !preset.StartsWith("sb_"))) return null;
            string key = preset + "|" + time + "|" + seconds.ToString("0.00") + "|" + seed;
            if (cache.TryGetValue(key, out var hit)) return hit;
            if (cache.Count > 24) cache.Clear();
            int n = Mathf.CeilToInt(seconds * Rate);
            float[] o;
            switch (preset)
            {
                case "sea": o = Sea(n, time == "night", seed); break;
                case "egypt": o = Desert(n, time == "night", seed); break;
                case "expo": o = Hall(n, seed); break;
                case "lab": o = Machine(n, seed); break;
                case "tavern": o = Bar(n, seed); break;
                case "ashen_village": o = Village(n, time, seed); break;
                // [sandbox] a sandbox world's blueprint names its bed ("ambience": "sea" | "beach" | "storm" | "none")
                case "sb_storm": o = Storm(n, seed); break;
                // louder than the old beds on purpose (the user could not hear them at -37..-47 dBFS): storm ~ -30, beach ~ -33, sea ~ -36 dBFS rms at vol .5
                case "sb_beach": o = Sea(n, time == "night", seed); for (int i = 0; i < n; i++) o[i] *= 2.5f; break;
                case "sb_sea": o = Sea(n, true, seed); for (int i = 0; i < n; i++) o[i] *= 2.7f; break;
                default: o = Space(n, seed); break;
            }
            // fade in / out with the scene (0.6 s, shorter for very short scenes)
            int f = Mathf.Min(n / 3, (int)(0.6f * Rate));
            for (int i = 0; i < f; i++) { float g = i / (float)f; g = g * g * (3 - 2 * g); o[i] *= g; o[n - 1 - i] *= g; }
            cache[key] = o;
            return o;
        }

        static float[] Sea(int n, bool night, int seed)
        {
            var o = new float[n]; var rng = new System.Random(seed);
            float calm = night ? 0.65f : 1f;
            // wave schedule: crash times with their own size and length
            var waves = new List<(int at, float size, float len)>();
            float t = (float)rng.NextDouble() * 2f;
            while (t * Rate < n + Rate * 10)
            {
                float len = 5f + (float)rng.NextDouble() * 4f;
                waves.Add(((int)(t * Rate), 0.6f + (float)rng.NextDouble() * 0.4f, len));
                t += len * (0.75f + (float)rng.NextDouble() * 0.35f);
            }
            float lpS = 0, lpS2 = 0, lpH = 0, lpW = 0, lpW2 = 0;
            int wi = 0;
            for (int i = 0; i < n; i++)
            {
                float x = (float)(rng.NextDouble() * 2 - 1);
                // surf body: low rumble of water (two one-pole low-passes ~ 500 Hz)
                lpS += (x - lpS) * 0.07f; lpS2 += (lpS - lpS2) * 0.07f;
                // wash: the hiss of foam (high part of the noise)
                lpH += (x - lpH) * 0.35f; float hiss = x - lpH;
                // wind: very low, slowly breathing
                lpW += (x - lpW) * 0.012f; lpW2 += (lpW - lpW2) * 0.012f;
                float ts = i / (float)Rate;
                float wind = lpW2 * 9f * (0.55f + 0.45f * Mathf.Sin(ts * 0.43f + seed) * Mathf.Sin(ts * 0.17f + 1.3f));
                // the current waves' envelopes
                while (wi < waves.Count - 1 && waves[wi + 1].at <= i) wi++;
                float body = 0, foam = 0;
                for (int k = Mathf.Max(0, wi - 1); k <= wi && k < waves.Count; k++)
                {
                    var w = waves[k]; float u = (i - w.at) / (float)Rate; if (u < 0) continue;
                    float rise = Mathf.Clamp01(u / 1.1f); rise = rise * rise;
                    float fall = Mathf.Exp(-Mathf.Max(0, u - 1.1f) / (w.len * 0.35f));
                    body += w.size * rise * fall;
                    float fu = u - 1.0f; if (fu > 0) foam += w.size * Mathf.Exp(-fu / 1.6f) * Mathf.Min(1f, fu / 0.25f);
                }
                // levels measured offline: rms ~ -34 dBFS here, ~ -40 dBFS at the default "vol" .5 (voice ~ -26 dBFS)
                o[i] = (calm * (lpS2 * 5.5f * (0.25f + body) + hiss * 0.05f * foam) * 0.11f + wind * 0.035f * (night ? 0.7f : 1f)) * 0.62f;
            }
            return o;
        }

        // [sandbox] storm at sea: the swell (the sea bed, a little heavier) + steady rain hiss + wind in gusts + a far thunder roll
        // every 9-16 s. Kept quiet (user rule: minimal): about the level of the beach bed.
        static float[] Storm(int n, int seed)
        {
            var o = Sea(n, false, seed); var rng = new System.Random(seed * 13 + 5);
            var th = new List<(float at, float k)>();
            float t = 3f + (float)rng.NextDouble() * 6f;
            while (t * Rate < n) { th.Add((t, .5f + (float)rng.NextDouble() * .5f)); t += 9f + (float)rng.NextDouble() * 7f; }
            float lpR = 0, lpW = 0, lpW2 = 0, lpT = 0, lpT2 = 0; int ti = 0;
            for (int i = 0; i < n; i++)
            {
                float x = (float)(rng.NextDouble() * 2 - 1), ts = i / (float)Rate;
                lpR += (x - lpR) * 0.5f; float rain = (x - lpR) * (0.8f + 0.2f * Mathf.Sin(ts * 0.7f + seed));
                lpW += (x - lpW) * 0.03f; lpW2 += (lpW - lpW2) * 0.03f;
                float g = 0.5f + 0.5f * Mathf.Sin(ts * 0.31f + seed) * Mathf.Sin(ts * 0.13f + 2f); g = 0.35f + 0.65f * g * g;
                lpT += (x - lpT) * 0.004f; lpT2 += (lpT - lpT2) * 0.004f;
                while (ti < th.Count - 1 && th[ti + 1].at <= ts) ti++;
                float env = 0;
                if (th.Count > 0) { float u = ts - th[ti].at; if (u >= 0 && u < 7f) env = th[ti].k * Mathf.Min(1f, u / .15f) * Mathf.Exp(-u / 1.8f) * (0.7f + 0.3f * Mathf.Sin(u * 9f)); }
                o[i] = (o[i] * 1.25f + rain * 0.011f + lpW2 * 9f * g * 0.05f + lpT2 * 70f * env * 0.05f) * 2.25f;
            }
            return o;
        }

        // [history] egypt = soft desert wind: low-passed noise whose level and brightness drift in random gusts (no loop)
        static float[] Desert(int n, bool night, int seed)
        {
            var o = new float[n]; var rng = new System.Random(seed * 7 + 1);
            // gust schedule: every 3-8 s a gust with its own strength and length
            var gusts = new List<(float at, float k, float len)>();
            for (float t = 0; t < n / (float)Rate + 10; t += 3f + (float)rng.NextDouble() * 5f) gusts.Add((t, 0.4f + (float)rng.NextDouble() * 0.8f, 2.5f + (float)rng.NextDouble() * 4f));
            float lp = 0, lp2 = 0, bp = 0, bpl = 0; int gi = 0;
            for (int i = 0; i < n; i++)
            {
                float ts = i / (float)Rate;
                while (gi < gusts.Count - 1 && gusts[gi + 1].at <= ts) gi++;
                float g = 0.35f;
                for (int k = Mathf.Max(0, gi - 1); k <= gi; k++) { var q = gusts[k]; float u = (ts - q.at) / q.len; if (u > 0 && u < 1) g += q.k * Mathf.Sin(u * Mathf.PI) * Mathf.Sin(u * Mathf.PI); }
                float x = (float)(rng.NextDouble() * 2 - 1);
                float c = 0.004f + 0.012f * Mathf.Clamp01(g);          // brighter while it gusts
                lp += (x - lp) * c; lp2 += (lp - lp2) * c;
                // a thin whistle of sand: band-passed noise
                bpl += (x - bpl) * 0.25f; float hi = x - bpl; bp += (hi - bp) * 0.08f;
                o[i] = (lp2 * 13f * g + bp * 0.05f * g * g) * (night ? 0.6f : 1f) * 0.7f * 0.06f; // ~ -43 dBFS at vol .5
            }
            return o;
        }

        // expo = soft indoor room tone + a distant murmur of many voices (formant-ish noise bursts, randomised) + far footsteps
        static float[] Hall(int n, int seed)
        {
            var o = new float[n]; var rng = new System.Random(seed * 13 + 5);
            float lpR = 0, lpR2 = 0; float[] fl = new float[6], fb = new float[6], env = new float[6], target = new float[6]; float[] fc = { 0.035f, 0.05f, 0.028f, 0.06f, 0.042f, 0.032f };
            int[] next = new int[6];
            float stepNext = 1f + (float)rng.NextDouble() * 2; float stepEnv = 0; float stepLp = 0;
            for (int i = 0; i < n; i++)
            {
                float x = (float)(rng.NextDouble() * 2 - 1);
                lpR += (x - lpR) * 0.01f; lpR2 += (lpR - lpR2) * 0.01f;
                float mur = 0;
                for (int v = 0; v < 6; v++)
                {
                    if (i >= next[v]) { target[v] = rng.NextDouble() > 0.35 ? 0.4f + (float)rng.NextDouble() * 0.6f : 0; next[v] = i + (int)(Rate * (0.12f + (float)rng.NextDouble() * 0.35f)); }
                    env[v] += (target[v] - env[v]) * 0.0006f;
                    float y = (float)(rng.NextDouble() * 2 - 1);
                    fl[v] += (y - fl[v]) * fc[v]; fb[v] += (fl[v] - fb[v]) * fc[v];
                    mur += (fl[v] - fb[v]) * env[v];
                }
                float ts = i / (float)Rate;
                if (ts >= stepNext) { stepEnv = 0.6f + 0.4f * (float)rng.NextDouble(); stepNext = ts + 0.45f + (float)rng.NextDouble() * (rng.NextDouble() > 0.8 ? 3f : 0.25f); }
                stepEnv *= 0.9985f; stepLp += (x * stepEnv - stepLp) * 0.05f;
                o[i] = (lpR2 * 7f + mur * 0.35f + stepLp * 0.07f) * 0.42f * 0.16f; // ~ -44 dBFS at vol .5
            }
            return o;
        }

        // lab = machine hum (60 Hz + harmonics, slight drift) + a fan (broadband, a faint blade whir) + rare relay clicks
        static float[] Machine(int n, int seed)
        {
            var o = new float[n]; var rng = new System.Random(seed * 17 + 3);
            float p1 = 0, p2 = 0, p3 = 0, pf = 0, lp = 0, lp2 = 0, hp = 0;
            float clickNext = 1.5f + (float)rng.NextDouble() * 3; float clickEnv = 0;
            for (int i = 0; i < n; i++)
            {
                float ts = i / (float)Rate;
                float drift = 1 + 0.002f * Mathf.Sin(ts * 0.13f + seed);
                p1 += 2 * Mathf.PI * 60f * drift / Rate; p2 += 2 * Mathf.PI * 120f * drift / Rate; p3 += 2 * Mathf.PI * 180.4f * drift / Rate;
                pf += 2 * Mathf.PI * 23f / Rate;
                float x = (float)(rng.NextDouble() * 2 - 1);
                lp += (x - lp) * 0.06f; lp2 += (lp - lp2) * 0.06f; hp += (x - hp) * 0.4f;
                float fan = lp2 * (1 + 0.25f * Mathf.Sin(pf));
                if (ts >= clickNext) { clickEnv = 1; clickNext = ts + 2f + (float)rng.NextDouble() * 7f; }
                clickEnv *= 0.992f;
                float hum = Mathf.Sin(p1) * 0.5f + Mathf.Sin(p2) * 0.35f + Mathf.Sin(p3) * 0.12f;
                o[i] = (hum * 0.016f * (0.9f + 0.1f * Mathf.Sin(ts * 0.37f)) + fan * 0.07f + (x - hp) * clickEnv * 0.03f) * 0.9f * 1.7f; // ~ -45 dBFS at vol .5
            }
            return o;
        }

        // tavern = muffled bar room tone (low murmur, muffled through walls) + rare glass clinks (random times, pitches)
        static float[] Bar(int n, int seed)
        {
            var o = new float[n]; var rng = new System.Random(seed * 23 + 9);
            float lpR = 0, lpR2 = 0, lpR3 = 0; float[] fl = new float[4], fb = new float[4], env = new float[4], target = new float[4]; float[] fc = { 0.022f, 0.03f, 0.018f, 0.026f };
            int[] next = new int[4];
            // clinks: decaying sines with 2-3 partials
            var clinks = new List<(int at, float f, float k)>();
            for (float t = 2f + (float)rng.NextDouble() * 4; t < n / (float)Rate; t += 4f + (float)rng.NextDouble() * 9f)
            { clinks.Add(((int)(t * Rate), 2400f + (float)rng.NextDouble() * 1800f, 0.5f + (float)rng.NextDouble() * 0.5f)); if (rng.NextDouble() > 0.6) clinks.Add(((int)((t + 0.09f + (float)rng.NextDouble() * 0.1f) * Rate), 2600f + (float)rng.NextDouble() * 1500f, 0.4f)); }
            int ci = 0;
            for (int i = 0; i < n; i++)
            {
                float x = (float)(rng.NextDouble() * 2 - 1);
                lpR += (x - lpR) * 0.012f; lpR2 += (lpR - lpR2) * 0.012f;
                float mur = 0;
                for (int v = 0; v < 4; v++)
                {
                    if (i >= next[v]) { target[v] = rng.NextDouble() > 0.3 ? 0.5f + (float)rng.NextDouble() * 0.5f : 0.1f; next[v] = i + (int)(Rate * (0.15f + (float)rng.NextDouble() * 0.4f)); }
                    env[v] += (target[v] - env[v]) * 0.0005f;
                    float y = (float)(rng.NextDouble() * 2 - 1);
                    fl[v] += (y - fl[v]) * fc[v]; fb[v] += (fl[v] - fb[v]) * fc[v];
                    mur += (fl[v] - fb[v]) * env[v];
                }
                lpR3 += (mur - lpR3) * 0.3f; // muffled
                float clink = 0;
                while (ci < clinks.Count && clinks[ci].at + Rate * 1.2f < i) ci++;
                for (int k = ci; k < clinks.Count && clinks[k].at <= i; k++)
                {
                    float u = (i - clinks[k].at) / (float)Rate; if (u > 1.2f) continue;
                    float e = Mathf.Exp(-u * 9f) * clinks[k].k;
                    clink += e * (Mathf.Sin(2 * Mathf.PI * clinks[k].f * u) + 0.5f * Mathf.Sin(2 * Mathf.PI * clinks[k].f * 2.71f * u) * Mathf.Exp(-u * 12f));
                }
                o[i] = (lpR2 * 8f + lpR3 * 0.5f) * 0.4f * 0.16f + clink * 0.006f; // ~ -43 dBFS at vol .5 (clinks peak above)
            }
            return o;
        }

        // [ashen] village = soft wind always; NIGHT: two crickets + a rare owl; DAWN: birdsong + a far rooster;
        // DAY / AFTERNOON: birdsong + hens clucking now and then; SUNSET: a few birds + the first crickets.
        static float[] Village(int n, string time, int seed)
        {
            var o = new float[n]; var rng = new System.Random(seed * 31 + 11);
            bool night = time == "night" || time == "midnight", dawn = time == "dawn" || time == "sunrise" || time == "morning", sunset = time == "sunset" || time == "dusk" || time == "evening";
            float secs = n / (float)Rate;
            float R() => (float)rng.NextDouble();
            // event lists (start sample, kind, params)
            var ev = new List<(int at, int kind, float a, float b, float c)>();
            if (night || sunset)
                for (int c = 0; c < 2; c++) { float f = 4200f + c * 520f + R() * 200f; for (float t = R() * .8f; t < secs; t += .55f + R() * .45f) ev.Add(((int)(t * Rate), 0, f, (night ? 1f : .5f) * (.6f + R() * .4f), 0)); }
            if (night) for (float t = 4f + R() * 8f; t < secs; t += 14f + R() * 14f) { ev.Add(((int)(t * Rate), 1, 360f + R() * 40f, 1, 0)); ev.Add(((int)((t + .55f) * Rate), 1, 340f + R() * 30f, .8f, 0)); }
            if (!night)
                for (float t = R() * 1.5f; t < secs; t += (sunset ? 2.5f : .6f) + R() * (sunset ? 4f : 2.2f))
                { int notes = 2 + rng.Next(5); float f0 = 2600f + R() * 2000f, sw = (R() - .5f) * 3000f; for (int k = 0; k < notes; k++) ev.Add(((int)((t + k * (.09f + R() * .07f)) * Rate), 2, f0 + R() * 300f, sw, .05f + R() * .1f)); }
            if (dawn) for (float t = 2.5f + R() * 3f; t < secs; t += 22f + R() * 12f) ev.Add(((int)(t * Rate), 3, 1, 0, 0));
            if (!night && !dawn && !sunset) for (float t = 3f + R() * 4f; t < secs; t += 5f + R() * 7f) { int k = 2 + rng.Next(3); for (int j = 0; j < k; j++) ev.Add(((int)((t + j * (.13f + R() * .1f)) * Rate), 4, 300f + R() * 120f, 1, 0)); }
            ev.Sort((x, y) => x.at.CompareTo(y.at));
            float lp = 0, lp2 = 0, bpl = 0, bp = 0; int ei = 0;
            for (int i = 0; i < n; i++)
            {
                float ts = i / (float)Rate, x = R() * 2 - 1;
                float g = .5f + .3f * Mathf.Sin(ts * .21f + seed) * Mathf.Sin(ts * .07f + 2f);
                lp += (x - lp) * .006f; lp2 += (lp - lp2) * .006f;
                float s = lp2 * 11f * g * .045f; // wind
                while (ei < ev.Count && ev[ei].at + Rate * 2.2f < i) ei++;
                for (int k = ei; k < ev.Count && ev[k].at <= i; k++)
                {
                    var e = ev[k]; float u = (i - e.at) / (float)Rate;
                    switch (e.kind)
                    {
                        case 0: // cricket chirp: 3 pulses of a ~4.5 kHz tone, 30 per second
                            if (u < .1f) { float pu = u * 30f; float pe = pu - Mathf.Floor(pu) < .55f ? Mathf.Sin((pu - Mathf.Floor(pu)) / .55f * Mathf.PI) : 0; s += Mathf.Sin(2 * Mathf.PI * e.a * u) * pe * e.b * .006f; }
                            break;
                        case 1: // owl hoot: soft low tone with a gentle swell
                            if (u < .45f) { float en = Mathf.Sin(u / .45f * Mathf.PI); s += (Mathf.Sin(2 * Mathf.PI * e.a * u) + .25f * Mathf.Sin(4 * Mathf.PI * e.a * u)) * en * en * e.b * .012f; }
                            break;
                        case 2: // bird note: quick pitch sweep
                            if (u < e.c) { float k2 = u / e.c, fr = e.a + e.b * k2 + 180f * Mathf.Sin(u * 90f); float en = Mathf.Sin(k2 * Mathf.PI); s += Mathf.Sin(2 * Mathf.PI * fr * u) * en * .0075f; }
                            break;
                        case 3: // far rooster: four rising-then-falling harmonic syllables
                            if (u < 1.6f) { int sy = Mathf.Min(3, (int)(u / .3f)); float su = (u - sy * .3f) / (sy == 3 ? .7f : .3f); if (su <= 1) { float fr = sy == 3 ? Mathf.Lerp(820f, 560f, su) : 600f + sy * 70f; float en = Mathf.Sin(Mathf.Clamp01(su) * Mathf.PI); float w = 0; for (int hh = 1; hh <= 4; hh++) w += Mathf.Sin(2 * Mathf.PI * fr * hh * u) / hh; s += w * en * .0045f; } }
                            break;
                        case 4: // hen cluck: short low tone + a bit of breath
                            if (u < .08f) { float en = Mathf.Sin(u / .08f * Mathf.PI); bpl += (x - bpl) * .2f; bp += ((x - bpl) - bp) * .1f; s += (Mathf.Sin(2 * Mathf.PI * e.a * u) * .8f + bp * .6f) * en * .006f; }
                            break;
                    }
                }
                o[i] = s;
            }
            return o;
        }

        static float[] Space(int n, int seed)
        {
            var o = new float[n]; var rng = new System.Random(seed);
            float p1 = 0, p2 = 0, p3 = 0, lp = 0, lp2 = 0;
            for (int i = 0; i < n; i++)
            {
                float ts = i / (float)Rate;
                p1 += 2 * Mathf.PI * 47f / Rate; p2 += 2 * Mathf.PI * 47.6f / Rate; p3 += 2 * Mathf.PI * 94.3f / Rate;
                float x = (float)(rng.NextDouble() * 2 - 1); lp += (x - lp) * 0.015f; lp2 += (lp - lp2) * 0.015f;
                float swell = 0.65f + 0.35f * Mathf.Sin(ts * 0.31f + seed * 0.7f);
                o[i] = (Mathf.Sin(p1) * 0.5f + Mathf.Sin(p2) * 0.45f + Mathf.Sin(p3) * 0.12f + lp2 * 6f) * swell * 0.0255f; // ~ -46 dBFS at vol .5
            }
            return o;
        }
    }
}
