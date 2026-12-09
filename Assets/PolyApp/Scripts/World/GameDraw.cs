// [history] Animated mini-game displays drawn on a PixCanvas, each a pure function of u = seconds since the prop appeared:
//   tennis (Tennis for Two side view), radar (1947 cathode-ray tube amusement device: dot arcs to plane overlays, blurs on a hit),
//   spacewar (two ships, central star, torpedoes), pong, oxo (noughts and crosses), senet (30 squares, pieces moving),
//   bertie (lit 3x3 bulb grid), patent (blueprint drawing of the 1947 patent), tape (punched paper tape scrolling), text (typed).
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public static class GameDraw
    {
        public static readonly string[] Shows = { "tennis", "radar", "spacewar", "pong", "oxo", "senet", "bertie", "patent", "tape", "text" };

        public static void Draw(PixCanvas c, string show, float u, string text, Color ph, Color bg)
        {
            u = Mathf.Max(0, u);
            c.additive = true;
            switch (show)
            {
                case "tennis": c.Clear(bg); Tennis(c, u, ph); break;
                case "radar": c.Clear(bg); Radar(c, u, ph); break;
                case "spacewar": c.Clear(bg); Spacewar(c, u, ph); break;
                case "pong": c.Clear(bg); Pong(c, u, ph); break;
                case "senet": c.Clear(bg); Senet(c, u, ph); break;
                case "bertie": c.Clear(bg); Oxo(c, u, ph, true); break;
                case "patent": Patent(c, u); break;
                case "tape": Tape(c, u, ph, bg); break;
                case "text": c.Clear(bg); TextMode(c, u, text, ph); break;
                default: c.Clear(bg); Oxo(c, u, ph, false); break;
            }
        }

        static float H(float x) => HistKit.Hash(x);
        static float Smooth(float x) { x = Mathf.Clamp01(x); return x * x * (3 - 2 * x); }

        // ------------------------------------------------------------ Tennis for Two (side view, oscilloscope)
        static Vector2 TennisBall(float u, float W, float Hh)
        {
            const float D = 1.5f;
            int k = Mathf.FloorToInt(u / D); float v = (u - k * D) / D;
            bool fromLeft = (k & 1) == 0;
            float g = Hh * 0.2f, x0 = W * 0.1f, x1 = W * 0.9f;
            float hit = g + Hh * (0.12f + 0.08f * H(k * 3.1f)), apex = Hh * (0.28f + 0.12f * H(k * 7.7f));
            float bv = 0.66f + 0.08f * H(k * 1.9f);
            float x = Mathf.Lerp(fromLeft ? x0 : x1, fromLeft ? x1 : x0, v);
            float y;
            if (v < bv) { float s = v / bv; y = Mathf.Lerp(hit, g, s) + apex * 4 * s * (1 - s); }
            else { float s = (v - bv) / (1 - bv); y = g + Mathf.Lerp(0, hit - g, s) + Hh * 0.16f * 4 * s * (1 - s) * 0.8f; }
            return new Vector2(x, y);
        }
        static void Tennis(PixCanvas c, float u, Color ph)
        {
            float W = c.w, Hh = c.h, g = Hh * 0.2f;
            c.Line(W * 0.04f, g, W * 0.96f, g, ph, 0.8f, 0.7f);
            c.Line(W * 0.5f, g, W * 0.5f, g + Hh * 0.13f, ph, 0.8f, 0.7f);
            for (int i = 14; i >= 0; i--)
            {
                var p = TennisBall(Mathf.Max(0, u - i * 0.022f), W, Hh);
                c.Dot(p.x, p.y, i == 0 ? 1.6f : 1.1f, ph, i == 0 ? 1f : 0.55f * (1 - i / 15f));
            }
        }

        // ------------------------------------------------------------ 1947 cathode-ray tube amusement device
        static readonly Vector2[] Planes = { new Vector2(0.25f, 0.72f), new Vector2(0.55f, 0.82f), new Vector2(0.78f, 0.62f) };
        static void PlaneShape(PixCanvas c, Vector2 p, float s, Color col)
        {
            float x = p.x * c.w, y = p.y * c.h; s *= c.w;
            c.Line(x - s, y, x + s, y, col, 0.9f, 0.9f, 0.1f);                 // fuselage
            c.Line(x - s * 0.15f, y, x - s * 0.45f, y + s * 0.65f, col, 0.9f, 0.8f, 0.1f); // wings
            c.Line(x - s * 0.15f, y, x - s * 0.45f, y - s * 0.65f, col, 0.9f, 0.8f, 0.1f);
            c.Line(x + s * 0.8f, y, x + s * 0.95f, y + s * 0.3f, col, 0.9f, 0.7f, 0.1f);  // tail
        }
        static void Radar(PixCanvas c, float u, Color ph)
        {
            var paper = new Color(0.75f, 0.78f, 0.75f);
            // the overlay: planes drawn on the screen + a faint grid
            for (int i = 0; i < 5; i++) c.Line(0, c.h * (0.1f + i * 0.2f), c.w, c.h * (0.1f + i * 0.2f), ph, 0.08f, 0.4f, 0f);
            foreach (var p in Planes) PlaneShape(c, p, 0.07f, paper * 0.35f);
            const float D = 3.2f;
            int k = Mathf.FloorToInt(u / D); float v = (u - k * D) / D;
            var tgt = Planes[k % 3];
            bool hit = H(k * 5.3f) > 0.3f;
            var start = new Vector2(0.15f + 0.7f * H(k * 2.2f), 0.06f);
            var end = hit ? tgt : tgt + new Vector2(0.09f * (H(k) > 0.5f ? 1 : -1), 0.08f);
            float fly = 0.7f;
            Vector2 P(float s) { var q = Vector2.Lerp(start, end, s); q.x += Mathf.Sin(s * Mathf.PI) * 0.12f * (end.x > start.x ? -1 : 1); q.y += Mathf.Sin(s * Mathf.PI) * 0.18f; return new Vector2(q.x * c.w, q.y * c.h); }
            if (v < fly)
            {
                float s = v / fly;
                for (int i = 10; i >= 0; i--) { float si = Mathf.Max(0, s - i * 0.012f); var q = P(si); c.Dot(q.x, q.y, i == 0 ? 1.6f : 1.1f, ph, i == 0 ? 1 : 0.5f * (1 - i / 11f)); }
            }
            else
            {
                float s = (v - fly) / (1 - fly); var q = P(1);
                if (hit) { float r = 1.5f + s * c.w * 0.07f; c.Dot(q.x, q.y, r, ph, 0.9f * (1 - s * 0.85f), 1.2f); }   // the dot blurs: "hit"
                else c.Dot(q.x, q.y, 1.5f, ph, 1 - s);
            }
            // knob markers along the bottom (the player's aim) as a small tick
            c.Line(start.x * c.w, 2, start.x * c.w, 6, ph, 0.6f, 0.5f);
        }

        // ------------------------------------------------------------ Spacewar!
        static void Ship(PixCanvas c, Vector2 p, float ang, bool wedge, Color col, float s)
        {
            Vector2 R(Vector2 v) { float cs = Mathf.Cos(ang), sn = Mathf.Sin(ang); return p + new Vector2(v.x * cs - v.y * sn, v.x * sn + v.y * cs) * s; }
            Vector2[] pts = wedge ? new[] { new Vector2(1.2f, 0), new Vector2(-0.8f, 0.7f), new Vector2(-0.4f, 0), new Vector2(-0.8f, -0.7f), new Vector2(1.2f, 0) }
                                  : new[] { new Vector2(1.4f, 0), new Vector2(0.4f, 0.25f), new Vector2(-1f, 0.25f), new Vector2(-1.2f, 0.6f), new Vector2(-1f, 0f), new Vector2(-1.2f, -0.6f), new Vector2(-1f, -0.25f), new Vector2(0.4f, -0.25f), new Vector2(1.4f, 0) };
            for (int i = 0; i < pts.Length - 1; i++) { var a = R(pts[i]); var b = R(pts[i + 1]); c.Line(a.x, a.y, b.x, b.y, col, 0.9f, 0.55f, 0.6f); }
        }
        static void Spacewar(PixCanvas c, float u, Color ph)
        {
            float W = c.w, Hh = c.h, cx = W * 0.5f, cy = Hh * 0.5f, S = Mathf.Min(W, Hh);
            // background stars (the "Expensive Planetarium" drifts slowly)
            for (int i = 0; i < 70; i++)
            {
                float x = Mathf.Repeat(H(i * 3.3f) * W - u * 1.5f, W), y = H(i * 7.1f + 2) * Hh;
                c.Dot(x, y, 0.45f, ph, 0.25f + 0.4f * H(i * 1.7f), 0.5f);
            }
            // central star: flickering rays
            int fr = Mathf.FloorToInt(u * 20);
            for (int r = 0; r < 6; r++) { float a = H(fr * 13 + r) * 6.28f, L = 2 + 5 * H(fr * 7 + r); c.Line(cx, cy, cx + Mathf.Cos(a) * L, cy + Mathf.Sin(a) * L, ph, 0.9f, 0.5f, 0.6f); }
            c.Dot(cx, cy, 1.4f, ph, 1);
            // ships on slow orbits; one explodes every 10 s and comes back
            for (int sIdx = 0; sIdx < 2; sIdx++)
            {
                float ph0 = sIdx * 3.1f, rad = S * (0.30f + 0.06f * sIdx);
                float a = ph0 + u * (0.32f + sIdx * 0.05f) * (sIdx == 0 ? 1 : -1);
                var p = new Vector2(cx + Mathf.Cos(a) * rad * 1.25f, cy + Mathf.Sin(a) * rad * 0.85f);
                float heading = a + (sIdx == 0 ? 1.57f : -1.57f) + 0.5f * Mathf.Sin(u * 0.7f + sIdx);
                float cyc = Mathf.Repeat(u + sIdx * 5f, 10f);
                if (cyc > 8.6f && sIdx == Mathf.FloorToInt((u + sIdx * 5f) / 10f) % 2)
                {
                    float e = (cyc - 8.6f) / 1.4f;
                    for (int i = 0; i < 18; i++) { float aa = H(i * 3 + sIdx) * 6.28f, rr = e * S * 0.12f * (0.4f + H(i + 9)); c.Dot(p.x + Mathf.Cos(aa) * rr, p.y + Mathf.Sin(aa) * rr, 0.7f, ph, 1 - e); }
                    continue;
                }
                Ship(c, p, heading, sIdx == 1, ph, S * 0.035f);
                // exhaust flicker
                if (H(fr + sIdx * 31) > 0.4f) { var back = p - new Vector2(Mathf.Cos(heading), Mathf.Sin(heading)) * S * 0.055f; c.Dot(back.x, back.y, 0.6f, ph, 0.7f); }
                // torpedoes
                for (int k = 0; k < 3; k++)
                {
                    float tf = Mathf.Repeat(u * 0.9f + k * 0.33f + sIdx * 0.17f, 1f);
                    float t0 = u - tf / 0.9f; float a0 = ph0 + t0 * (0.32f + sIdx * 0.05f) * (sIdx == 0 ? 1 : -1);
                    var p0 = new Vector2(cx + Mathf.Cos(a0) * rad * 1.25f, cy + Mathf.Sin(a0) * rad * 0.85f);
                    float h0 = a0 + (sIdx == 0 ? 1.57f : -1.57f) + 0.5f * Mathf.Sin(t0 * 0.7f + sIdx);
                    var tp = p0 + new Vector2(Mathf.Cos(h0), Mathf.Sin(h0)) * tf * S * 0.55f;
                    c.Dot(tp.x, tp.y, 0.7f, ph, 1 - tf * 0.6f);
                }
            }
        }

        // ------------------------------------------------------------ Pong
        static void Pong(PixCanvas c, float u, Color ph)
        {
            float W = c.w, Hh = c.h; float px0 = W * 0.08f, px1 = W * 0.92f, ph2 = Hh * 0.09f;
            const float D = 1.15f;
            int k = Mathf.FloorToInt(u / D); float v = (u - k * D) / D;
            int scoreL = 0, scoreR = 0;
            for (int i = 2; i < k; i++) if (H(i * 4.7f) < 0.2f) { if ((i & 1) == 0) scoreL++; else scoreR++; }
            float Y(int i) => Hh * (0.15f + 0.7f * H(i * 2.9f + 1));
            bool miss = k > 1 && H(k * 4.7f) < 0.2f;
            bool toRight = (k & 1) == 0;
            float bx = Mathf.Lerp(toRight ? px0 : px1, toRight ? px1 : px0, v);
            if (miss && v > 0.85f) bx = Mathf.Lerp(toRight ? px1 : px0, toRight ? W + 6 : -6, (v - 0.85f) / 0.15f);
            float y0 = Y(k), y1 = Y(k + 1);
            float by = Mathf.Lerp(y0, y1, v);
            // a bounce off the top or bottom on some volleys
            if (H(k * 1.3f) > 0.5f) { float m = Hh * (H(k) > 0.5f ? 0.96f : 0.04f); by = v < 0.5f ? Mathf.Lerp(y0, m, v * 2) : Mathf.Lerp(m, y1, (v - 0.5f) * 2); }
            // paddles: the receiver tracks the ball, the other drifts back to the middle
            float recvTarget = miss ? y1 + (y1 > Hh / 2 ? -Hh * 0.3f : Hh * 0.3f) : y1;
            float pr = Mathf.Lerp(Y(k), recvTarget, Smooth(v * 1.3f)), po = Mathf.Lerp(Y(k), Hh * 0.5f, Smooth(v));
            float pl = toRight ? po : pr, prr = toRight ? pr : po;
            c.Rect(px0 - 2, pl - ph2, px0 + 1, pl + ph2, ph);
            c.Rect(px1 - 1, prr - ph2, px1 + 2, prr + ph2, ph);
            for (float y = 2; y < Hh; y += 8) c.Rect(W * 0.5f - 0.8f, y, W * 0.5f + 0.8f, y + 4, ph, 0.8f);
            c.Rect(bx - 1.6f, by - 1.6f, bx + 1.6f, by + 1.6f, ph);
            int s = Mathf.Max(2, c.h / 45);
            c.TextCentered(W * 0.3f, Hh - 9 * s, (scoreL % 16).ToString(), s, ph);
            c.TextCentered(W * 0.7f, Hh - 9 * s, (scoreR % 16).ToString(), s, ph);
        }

        // ------------------------------------------------------------ noughts and crosses (EDSAC OXO / Bertie)
        static readonly int[][] Games = { new[] { 4, 1, 0, 8, 6, 2, 3 }, new[] { 4, 0, 8, 2, 1, 7, 6, 3, 5 }, new[] { 0, 4, 1, 2, 6, 3, 5, 8, 7 }, new[] { 2, 4, 6, 0, 8, 5, 7 } };
        static readonly int[][] Lines = { new[] { 0, 1, 2 }, new[] { 3, 4, 5 }, new[] { 6, 7, 8 }, new[] { 0, 3, 6 }, new[] { 1, 4, 7 }, new[] { 2, 5, 8 }, new[] { 0, 4, 8 }, new[] { 2, 4, 6 } };
        /// <summary>Board at local time u: cells 0 empty / 1 X / 2 O, the winning line (or null) and the index of the newest move.</summary>
        public static int[] OxoBoard(float u, out int[] win, out int last, out float sinceMove)
        {
            const float step = 0.9f, hold = 2.6f;
            float t = u; int g = 0;
            while (true)
            {
                var seq = Games[g % Games.Length];
                int n = PlayLength(seq);
                float len = n * step + hold;
                if (t < len || g > 400) break;
                t -= len; g++;
            }
            var s = Games[g % Games.Length]; int nn = PlayLength(s);
            int shown = Mathf.Clamp(Mathf.FloorToInt(t / step) + 1, 0, nn);
            var b = new int[9]; last = -1;
            for (int i = 0; i < shown; i++) { b[s[i]] = (i & 1) == 0 ? 1 : 2; last = s[i]; }
            sinceMove = t - (shown - 1) * step;
            win = Winner(b);
            return b;
        }
        static int PlayLength(int[] seq)
        {
            var b = new int[9];
            for (int i = 0; i < seq.Length; i++) { b[seq[i]] = (i & 1) == 0 ? 1 : 2; if (Winner(b) != null) return i + 1; }
            return seq.Length;
        }
        static int[] Winner(int[] b) { foreach (var l in Lines) if (b[l[0]] != 0 && b[l[0]] == b[l[1]] && b[l[1]] == b[l[2]]) return l; return null; }

        static void Oxo(PixCanvas c, float u, Color ph, bool bulbs)
        {
            float S = Mathf.Min(c.w, c.h) * (bulbs ? 0.7f : 0.82f), x0 = (c.w - S) * 0.5f, y0 = (c.h - S) * 0.5f - (bulbs ? c.h * 0.06f : 0), cs = S / 3;
            var b = OxoBoard(u, out var win, out var last, out var since);
            if (bulbs)
            {
                int ts = Mathf.Max(1, c.h / 70);
                while (ts > 1 && PixCanvas.TextWidth("BERTIE THE BRAIN", ts) > c.w - 6) ts--;
                c.TextCentered(c.w * 0.5f, c.h - 9 * ts - 2, "BERTIE THE BRAIN", ts, ph * 0.9f);
            }
            for (int i = 1; i < 3; i++)
            {
                c.Line(x0 + i * cs, y0, x0 + i * cs, y0 + S, ph, 0.7f, 0.6f, 0.4f);
                c.Line(x0, y0 + i * cs, x0 + S, y0 + i * cs, ph, 0.7f, 0.6f, 0.4f);
            }
            for (int i = 0; i < 9; i++)
            {
                int col = i % 3, row = 2 - i / 3;
                float cx = x0 + (col + 0.5f) * cs, cy = y0 + (row + 0.5f) * cs, r = cs * 0.3f;
                float a = i == last ? Smooth(since / 0.25f) : 1;
                if (bulbs) c.Disc(cx, cy, cs * 0.42f, ph * 0.12f, 1);
                if (b[i] == 1) { c.Line(cx - r, cy - r, cx + r, cy + r, ph, a, 1.0f, 0.8f); c.Line(cx - r, cy + r, cx + r, cy - r, ph, a, 1.0f, 0.8f); }
                else if (b[i] == 2) c.Ring(cx, cy, r, ph, a, 1.0f);
            }
            if (win != null && Mathf.Repeat(u * 3, 1) < 0.7f)
            {
                int a = win[0], z = win[2];
                Vector2 P(int i) => new Vector2(x0 + (i % 3 + 0.5f) * cs, y0 + (2 - i / 3 + 0.5f) * cs);
                var pa = P(a); var pz = P(z); c.Line(pa.x, pa.y, pz.x, pz.y, ph, 0.9f, 1.2f, 1f);
            }
        }

        // ------------------------------------------------------------ Senet (3 x 10, boustrophedon)
        public static Vector2Int SenetCell(int sq) { sq = Mathf.Clamp(sq, 0, 29); int row = sq / 10, col = sq % 10; if (row == 1) col = 9 - col; return new Vector2Int(col, row); }
        /// <summary>Piece squares at local time u (5 light + 5 dark), moving one throw every .8 s.</summary>
        public static int[] SenetPieces(float u, out int mover, out float since)
        {
            var sq = new int[10]; for (int i = 0; i < 10; i++) sq[i] = i;  // start: alternating on the first 10 squares
            int steps = Mathf.FloorToInt(u / 0.8f); mover = -1; since = u - steps * 0.8f;
            steps = Mathf.Min(steps, 5000);
            for (int s = 0; s < steps; s++)
            {
                int side = s & 1; int throwv = 1 + Mathf.FloorToInt(H(s * 3.7f + 0.3f) * 4.99f);
                // move the hindmost piece of that side that can move
                int best = -1;
                for (int i = side; i < 10; i += 2) if (best < 0 || sq[i] < sq[best]) best = i;
                int to = sq[best] + throwv; if (to > 29) to = to - 30;
                for (int j = 0; j < 10; j++) if (j != best && sq[j] == to) sq[j] = sq[best];   // swap with an opponent there
                sq[best] = to; mover = best;
            }
            return sq;
        }
        static void Senet(PixCanvas c, float u, Color ph)
        {
            float cw = c.w / 11f, chh = c.h / 4.2f, x0 = cw * 0.5f, y0 = (c.h - chh * 3) * 0.5f;
            for (int i = 0; i <= 10; i++) c.Line(x0 + i * cw, y0, x0 + i * cw, y0 + 3 * chh, ph, 0.5f, 0.5f, 0.3f);
            for (int j = 0; j <= 3; j++) c.Line(x0, y0 + j * chh, x0 + 10 * cw, y0 + j * chh, ph, 0.5f, 0.5f, 0.3f);
            // marked squares (15 "house of rebirth", 26-30 special): small symbols
            foreach (int m in new[] { 14, 25, 26, 27, 28, 29 }) { var cc = SenetCell(m); float x = x0 + (cc.x + 0.5f) * cw, y = y0 + (2 - cc.y + 0.5f) * chh; c.Ring(x, y, Mathf.Min(cw, chh) * 0.12f, ph, 0.4f, 0.5f); }
            var sq = SenetPieces(u, out int mover, out float since);
            for (int i = 0; i < 10; i++)
            {
                var cc = SenetCell(sq[i]); float x = x0 + (cc.x + 0.5f) * cw, y = y0 + (2 - cc.y + 0.5f) * chh;
                float r = Mathf.Min(cw, chh) * 0.3f;
                float a = i == mover ? 0.5f + 0.5f * Smooth(since / 0.3f) : 1;
                if ((i & 1) == 0) c.Disc(x, y, r, ph, a); else c.Ring(x, y, r, ph, a, 1f);
            }
        }

        // ------------------------------------------------------------ the 1947 patent drawing (blueprint)
        static void Patent(PixCanvas c, float u)
        {
            var bgc = new Color(0.10f, 0.22f, 0.45f, 1); var ink = new Color(0.85f, 0.92f, 1f);
            c.Clear(bgc); c.additive = true;
            float W = c.w, Hh = c.h, k = Smooth(u / 4f);
            int s = Mathf.Max(1, c.h / 90);
            const string title1 = "CATHODE-RAY TUBE AMUSEMENT DEVICE", title2 = "PAT. 2,455,992 - FILED JAN. 25, 1947";
            while (s > 1 && PixCanvas.TextWidth(title2, s) > W - 8) s--;
            c.TextCentered(W * 0.5f, Hh - 10 * s, title1, s, ink, Smooth(u / 0.8f));
            c.TextCentered(W * 0.5f, Hh - 19 * s, title2, s, ink * 0.8f, Smooth((u - 0.5f) / 0.8f));
            // the tube (side view): neck + flare + screen, drawn progressively
            float cx = W * 0.38f, cy = Hh * 0.45f, L = W * 0.42f, R = Hh * 0.22f;
            var pts = new List<Vector2> { new Vector2(cx - L * 0.5f, cy + R * 0.18f), new Vector2(cx - L * 0.05f, cy + R * 0.18f), new Vector2(cx + L * 0.35f, cy + R), new Vector2(cx + L * 0.5f, cy + R * 0.9f),
                new Vector2(cx + L * 0.52f, cy), new Vector2(cx + L * 0.5f, cy - R * 0.9f), new Vector2(cx + L * 0.35f, cy - R), new Vector2(cx - L * 0.05f, cy - R * 0.18f), new Vector2(cx - L * 0.5f, cy - R * 0.18f), new Vector2(cx - L * 0.5f, cy + R * 0.18f) };
            int n = pts.Count - 1; float drawn = k * n;
            for (int i = 0; i < n; i++)
            {
                if (drawn <= i) break; float f = Mathf.Clamp01(drawn - i);
                var a = pts[i]; var b = Vector2.Lerp(pts[i], pts[i + 1], f); c.Line(a.x, a.y, b.x, b.y, ink, 0.9f, 0.5f, 0.2f);
            }
            // deflection plates + the beam arc + numbered leaders
            if (u > 1.5f)
            {
                float a = Smooth((u - 1.5f) / 1f);
                c.Rect(cx - L * 0.2f, cy + R * 0.3f, cx - L * 0.1f, cy + R * 0.36f, ink, a); c.Rect(cx - L * 0.2f, cy - R * 0.36f, cx - L * 0.1f, cy - R * 0.3f, ink, a);
                for (int i = 0; i < 20; i++) { float t0 = i / 20f, t1 = (i + 1) / 20f; float x0 = Mathf.Lerp(cx - L * 0.4f, cx + L * 0.5f, t0), x1 = Mathf.Lerp(cx - L * 0.4f, cx + L * 0.5f, t1); float y0 = cy + Mathf.Sin(t0 * 2.4f) * R * 0.55f * t0, y1 = cy + Mathf.Sin(t1 * 2.4f) * R * 0.55f * t1; if (i % 2 == 0) c.Line(x0, y0, x1, y1, ink, a * 0.8f, 0.4f, 0.2f); }
            }
            if (u > 2.5f)
            {
                float a = Smooth((u - 2.5f) / 1f);
                // screen face (front view) with the planes overlay
                float fx = W * 0.82f, fy = Hh * 0.45f, fr = Hh * 0.22f;
                c.Ring(fx, fy, fr, ink, a, 0.6f);
                foreach (var p in Planes) { var q = new Vector2(fx + (p.x - 0.5f) * fr * 1.6f, fy + (p.y - 0.5f) * fr * 1.6f); c.Line(q.x - 4, q.y, q.x + 4, q.y, ink, a, 0.5f, 0.1f); c.Line(q.x - 1, q.y - 3, q.x - 1, q.y + 3, ink, a, 0.5f, 0.1f); }
                string[] num = { "10", "12", "14", "16" };
                for (int i = 0; i < num.Length; i++) { float lx = cx - L * 0.4f + i * L * 0.3f, ly = cy - R * 1.6f; c.Text(lx, ly - 8 * s, num[i], s, ink, a); c.Line(lx + 4, ly, lx + 10, cy - R * 0.25f, ink, a * 0.7f, 0.4f, 0.1f); }
            }
        }

        // ------------------------------------------------------------ punched paper tape
        static void Tape(PixCanvas c, float u, Color ph, Color bg)
        {
            c.Clear(new Color(bg.r * 0.6f, bg.g * 0.6f, bg.b * 0.6f, Mathf.Max(bg.a, 0.6f))); c.additive = false;
            float th = c.h * 0.5f, ty = (c.h - th) * 0.5f;
            var paper = new Color(0.92f, 0.86f, 0.62f, 1);
            c.Rect(0, ty, c.w, ty + th, paper);
            float pitch = th / 9.5f, off = u * 40f;
            int col0 = Mathf.FloorToInt(off / pitch);
            for (int k = col0; k < col0 + Mathf.CeilToInt(c.w / pitch) + 2; k++)
            {
                float x = k * pitch - off;
                for (int tr = 0; tr < 8; tr++)
                {
                    float y = ty + pitch * (tr + 0.8f) + (tr >= 3 ? pitch * 0.4f : 0);
                    if (H(k * 8.3f + tr * 1.7f) > 0.55f) c.Disc(x, y, pitch * 0.33f, new Color(0.08f, 0.07f, 0.06f, 1));
                }
                c.Disc(x, ty + pitch * 3.4f, pitch * 0.15f, new Color(0.1f, 0.09f, 0.07f, 1));
            }
            c.additive = true;
            c.Rect(c.w * 0.5f - 1, ty - 6, c.w * 0.5f + 1, ty + th + 6, ph, 0.9f);
            int s = Mathf.Max(1, c.h / 60);
            string msg = "READ ";
            for (int i = 0; i < 6; i++) msg += (char)('A' + Mathf.FloorToInt(H(col0 + i * 3.1f) * 26));
            c.Text(4, 4, msg, s, ph);
        }

        // ------------------------------------------------------------ typed text
        static void TextMode(PixCanvas c, float u, string text, Color ph)
        {
            text = (text ?? "").ToUpperInvariant();
            var lines = text.Split('\n');
            int longest = 1; foreach (var l in lines) longest = Mathf.Max(longest, l.Length);
            int s = Mathf.Clamp(Mathf.FloorToInt((c.w - 16) / (longest * 6f)), 1, 6);
            while (s > 1 && lines.Length * 10 * s > c.h - 10) s--;
            int shown = Mathf.FloorToInt(u * 22f);
            float y = c.h * 0.5f + lines.Length * 10 * s * 0.5f - 8 * s;
            int count = 0; float cx = 0, cy = y;
            foreach (var l in lines)
            {
                int n = Mathf.Clamp(shown - count, 0, l.Length);
                float x = (c.w - PixCanvas.TextWidth(l, s)) * 0.5f;
                if (n > 0) c.Text(x, y, l.Substring(0, n), s, ph);
                if (shown >= count && shown <= count + l.Length) { cx = x + n * 6 * s; cy = y; }
                count += l.Length + 1; y -= 10 * s;
            }
            if (shown > count) { cx = -100; }
            if (Mathf.Repeat(u * 2, 1) < 0.6f && cx > 0) c.Rect(cx, cy, cx + 5 * s, cy + 7 * s, ph, 0.8f);
        }
    }
}
