// Claude review (for Claude only, never shown in the app UI): a CPU canvas for the contact sheet — 7x13 bitmap text
// (ASCII 32..126, DejaVu Sans Mono Bold 11 px), lines, dots and rectangles drawn into a Color32[] with a TOP-LEFT origin.
using System;
using UnityEngine;

namespace PolyApp.Review
{
    public class ReviewCanvas
    {
        public readonly int W, H;
        public readonly Color32[] Px;   // Unity texture order: row 0 = bottom
        public ReviewCanvas(int w, int h, Color32[] px) { W = w; H = h; Px = px; }

        public const int CharW = 7, CharH = 13;
        static byte[] font;
        static byte[] Font => font ?? (font = Convert.FromBase64String(FontB64));

        // clip rectangle (top-left origin): every overlay of a tile is clipped to its own cell
        int cx0, cy0, cx1 = int.MaxValue, cy1 = int.MaxValue;
        public void Clip(int x, int y, int w, int h) { cx0 = x; cy0 = y; cx1 = x + w; cy1 = y + h; }
        public void NoClip() { cx0 = cy0 = 0; cx1 = cy1 = int.MaxValue; }
        bool Out(int x, int y) => x < 0 || y < 0 || x >= W || y >= H || x < cx0 || y < cy0 || x >= cx1 || y >= cy1;

        public void Set(int x, int y, Color32 c)
        {
            if (Out(x, y)) return;
            Px[(H - 1 - y) * W + x] = c;
        }

        public void Blend(int x, int y, Color32 c, float a)
        {
            if (Out(x, y)) return;
            int i = (H - 1 - y) * W + x; var o = Px[i];
            Px[i] = new Color32((byte)(o.r + (c.r - o.r) * a), (byte)(o.g + (c.g - o.g) * a), (byte)(o.b + (c.b - o.b) * a), 255);
        }

        public void Rect(int x, int y, int w, int h, Color32 c, float a = 1f)
        {
            for (int yy = y; yy < y + h; yy++) for (int xx = x; xx < x + w; xx++) { if (a >= 1f) Set(xx, yy, c); else Blend(xx, yy, c, a); }
        }

        public void Frame(int x, int y, int w, int h, Color32 c, int th = 1)
        {
            Rect(x, y, w, th, c); Rect(x, y + h - th, w, th, c); Rect(x, y, th, h, c); Rect(x + w - th, y, th, h, c);
        }

        public void Line(float x0, float y0, float x1, float y1, Color32 c, int th = 2)
        {
            float d = Mathf.Max(Mathf.Abs(x1 - x0), Mathf.Abs(y1 - y0));
            int n = Mathf.Max(1, Mathf.CeilToInt(d));
            if (n > 20000) return;
            for (int i = 0; i <= n; i++)
            {
                float u = i / (float)n; int x = Mathf.RoundToInt(Mathf.Lerp(x0, x1, u)), y = Mathf.RoundToInt(Mathf.Lerp(y0, y1, u));
                for (int a = 0; a < th; a++) for (int b = 0; b < th; b++) Set(x + a - th / 2, y + b - th / 2, c);
            }
        }

        public void Dot(float x, float y, int r, Color32 c)
        {
            int cx = Mathf.RoundToInt(x), cy = Mathf.RoundToInt(y);
            for (int yy = -r; yy <= r; yy++) for (int xx = -r; xx <= r; xx++) if (xx * xx + yy * yy <= r * r) Set(cx + xx, cy + yy, c);
        }

        public void Ring(float x, float y, int r, Color32 c)
        {
            int cx = Mathf.RoundToInt(x), cy = Mathf.RoundToInt(y);
            for (int yy = -r - 1; yy <= r + 1; yy++) for (int xx = -r - 1; xx <= r + 1; xx++)
            { int d2 = xx * xx + yy * yy; if (d2 <= (r + 1) * (r + 1) && d2 >= (r - 1) * (r - 1)) Set(cx + xx, cy + yy, c); }
        }

        /// <summary>Text with a dark backing box; clipped to maxW pixels (adds "…" as "~"). Returns the drawn width.</summary>
        public int Text(int x, int y, string s, Color32 c, int maxW = 100000, bool box = true)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            int maxChars = Mathf.Max(1, maxW / CharW);
            if (s.Length > maxChars) s = s.Substring(0, Mathf.Max(0, maxChars - 1)) + "~";
            int w = s.Length * CharW;
            if (box) Rect(x - 2, y - 1, w + 4, CharH + 2, new Color32(0, 0, 0, 255), 0.62f);
            var f = Font;
            for (int i = 0; i < s.Length; i++)
            {
                int ch = s[i];
                if (ch < 32 || ch > 126) ch = '?';
                int g = (ch - 32) * CharH;
                for (int row = 0; row < CharH; row++)
                {
                    int bits = f[g + row];
                    if (bits == 0) continue;
                    for (int col = 0; col < CharW; col++) if ((bits & (1 << col)) != 0) Set(x + i * CharW + col, y + row, c);
                }
            }
            return w;
        }

        const string FontB64 = "AAAAAAAAAAAAAAAAAAAACAgICAgACAgAAAAAABYWFgAAAAAAAAAAAAAsNH4UFj8aCgAAAAAACBwODjw4OhwICAAAAAYNJhAEMGgwAAAAAAAcFgYObzszPgAAAAAACAgIAAAAAAAAAAAAGAgMDAwMDAwIGAAAAAQMCAgYGAgIDAQAAAAACCocHCoIAAAAAAAAAAAACAg/CAgAAAAAAAAAAAAAAAAMDAwEAAAAAAAAABwcAAAAAAAAAAAAAAAAAAwMAAAAAAAgEBAICAwEBgIAAAAAHDYyMj4yNhwAAAAAAA4ICAgICAg+AAAAAAAeMDAQGAwGPgAAAAAAHjAwHDAwMB4AAAAAABgYHBYSPxAQAAAAAAAeAgIeMDAwHgAAAAAAPAYCHjYyNhwAAAAAAD4wGBgYDAwEAAAAAAAcNjYcNjI2HAAAAAAAHjIyMj4wEB4AAAAAAAAADAwAAAwMAAAAAAAAAAwMAAAMDAwEAAAAAAAgPAYGPCAAAAAAAAAAAD8APwAAAAAAAAAAAAMOODgOAwAAAAAAHDIQCAwADAwAAAAAABwiOy0lLTsmPAAAAAAMHBwWNj4yIwAAAAAAHjIyHjIiMh4AAAAAABwmBgYGBiYcAAAAAAAeMjIyMjIyHgAAAAAAPgYGPgYGBj4AAAAAAD4GBj4GBgYGAAAAAAAcJgYCMiYmPAAAAAAAMjIyPjIyMjIAAAAAAD4MDAwMDAw+AAAAAAAcEBAQEBAYHgAAAAAAMhoeDh4aMjIAAAAAAAYGBgYGBgY+AAAAAAA3Nz8/LyMjIwAAAAAAJiYmLjo6MjIAAAAAABw2MjMzMjYcAAAAAAAeNjY2HgYGBgAAAAAAHDYyMzMyNhwQAAAAAB4yMjIeGjIiAAAAAAAcBgYOPDAyHgAAAAAAPwwMDAwMDAwAAAAAADMzMzMzMjYeAAAAAAAjMjI2FhwcHAAAAAAAY2MvLz82NjYAAAAAADM2HAwcHDYzAAAAAAAjNhYcDAwMDAAAAAAAPjAYGAwGBj4AAAAAHAwMDAwMDAwMHAAAAAACBgQMCAgQECAAAAAMCAgICAgICAgMAAAAAAweMgAAAAAAAAAAAAAAAAAAAAAAAAAAfwAGDAAAAAAAAAAAAAAAAAAAHjA+NjI+AAAAAAICAh42MjI2HgAAAAAAAAA8BgYGBjwAAAAAMDAwPjYzMzY+AAAAAAAAABwyPgIGPAAAAAA4DAw+DAwMDAwAAAAAAAAAPjYyMjY+MB4AAAYGBh42NjY2NgAAAAAICAAOCAgICD4AAAAAGBgAHhgYGBgYGA4AAAYGBjYeDh42NgAAAAAPDAwMDAwMDDgAAAAAAAAAPysrKysrAAAAAAAAAB42NjY2NgAAAAAAAAAcNjIyNhwAAAAAAAAAHjYyMjYeAgIAAAAAAD42MzM2PjAwAAAAAAA+DgYGBgYAAAAAAAAAHAYePDAeAAAAAAAMDD4MDAwMOAAAAAAAAAA2NjY2Nj4AAAAAAAAAMjYWFhwcAAAAAAAAAGEjLz42NgAAAAAAAAA2HgwcHjIAAAAAAAAAMzYWHBwMDAYAAAAAAD4wGAwGPgAAAAA4CAgIDA4MCAg4AAAACAgICAgICAgICAgAAA4MDAgIOAgMDA4AAAAAAAAAAA44AAAAAAA=";
    }
}
