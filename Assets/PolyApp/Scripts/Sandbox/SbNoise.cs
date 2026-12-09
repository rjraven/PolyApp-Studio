// [sandbox] Tileable noise for the sandbox's texture and terrain generators. Pure functions (safe on worker threads).
// px / py = the period in cells (the pattern repeats after that many units), 0 = not periodic.
using UnityEngine;

namespace PolyApp
{
    public static class SbNoise
    {
        public static uint Hash(int x, int y, int s)
        {
            unchecked
            {
                uint h = (uint)x * 374761393u + (uint)y * 668265263u + (uint)s * 2246822519u + 0x9E3779B9u;
                h = (h ^ (h >> 13)) * 1274126177u; h ^= h >> 16; h *= 2654435761u; h ^= h >> 15;
                return h;
            }
        }
        /// <summary>0..1 from three integers.</summary>
        public static float H(int x, int y, int s) => (Hash(x, y, s) & 0xFFFFFF) / 16777216f;
        static int Wrap(int a, int p) { if (p <= 0) return a; a %= p; return a < 0 ? a + p : a; }
        static float Q(float t) => t * t * t * (t * (t * 6 - 15) + 10);
        public static float SS(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3 - 2 * t); }

        /// <summary>Value noise 0..1.</summary>
        public static float Value(float x, float y, int px, int py, int s)
        {
            int ix = Mathf.FloorToInt(x), iy = Mathf.FloorToInt(y); float fx = Q(x - ix), fy = Q(y - iy);
            int x0 = Wrap(ix, px), x1 = Wrap(ix + 1, px), y0 = Wrap(iy, py), y1 = Wrap(iy + 1, py);
            float a = H(x0, y0, s), b = H(x1, y0, s), c = H(x0, y1, s), d = H(x1, y1, s);
            return a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy;
        }

        static readonly float[] GX = { 1, .9239f, .7071f, .3827f, 0, -.3827f, -.7071f, -.9239f, -1, -.9239f, -.7071f, -.3827f, 0, .3827f, .7071f, .9239f };
        static readonly float[] GY = { 0, .3827f, .7071f, .9239f, 1, .9239f, .7071f, .3827f, 0, -.3827f, -.7071f, -.9239f, -1, -.9239f, -.7071f, -.3827f };
        static float Grad(int ix, int iy, float dx, float dy, int s) { int k = (int)(Hash(ix, iy, s) >> 8) & 15; return GX[k] * dx + GY[k] * dy; }
        /// <summary>Gradient noise about -1..1.</summary>
        public static float Perlin(float x, float y, int px, int py, int s)
        {
            int ix = Mathf.FloorToInt(x), iy = Mathf.FloorToInt(y); float tx = x - ix, ty = y - iy; float fx = Q(tx), fy = Q(ty);
            int x0 = Wrap(ix, px), x1 = Wrap(ix + 1, px), y0 = Wrap(iy, py), y1 = Wrap(iy + 1, py);
            float a = Grad(x0, y0, tx, ty, s), b = Grad(x1, y0, tx - 1, ty, s), c = Grad(x0, y1, tx, ty - 1, s), d = Grad(x1, y1, tx - 1, ty - 1, s);
            return (a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy) * 1.5f;
        }

        /// <summary>Fractal noise 0..1 (octaves of gradient noise, each twice as fine).</summary>
        public static float Fbm(float x, float y, int px, int py, int s, int oct, float gain = .5f)
        {
            float sum = 0, amp = 1, norm = 0;
            for (int i = 0; i < oct; i++)
            {
                sum += Perlin(x, y, px, py, s + i * 131) * amp; norm += amp;
                x *= 2; y *= 2; px *= 2; py *= 2; amp *= gain;
            }
            return Mathf.Clamp01(sum / norm * .5f + .5f);
        }
        /// <summary>Ridged fractal noise 0..1 (sharp crests: rock, bark).</summary>
        public static float Ridged(float x, float y, int px, int py, int s, int oct, float gain = .5f)
        {
            float sum = 0, amp = 1, norm = 0;
            for (int i = 0; i < oct; i++)
            {
                float r = 1 - Mathf.Abs(Perlin(x, y, px, py, s + i * 131)); sum += r * r * amp; norm += amp;
                x *= 2; y *= 2; px *= 2; py *= 2; amp *= gain;
            }
            return sum / norm;
        }

        /// <summary>Cell noise: distance to the nearest (f1) and second nearest (f2) cell point, the nearest cell's id and
        /// the vector from the sample to that point.</summary>
        public static void Worley(float x, float y, int px, int py, int s, float jitter, out float f1, out float f2, out int id, out float cx, out float cy)
        {
            int ix = Mathf.FloorToInt(x), iy = Mathf.FloorToInt(y);
            f1 = 9; f2 = 9; id = 0; cx = 0; cy = 0;
            for (int j = -1; j <= 1; j++)
                for (int i = -1; i <= 1; i++)
                {
                    int gx = ix + i, gy = iy + j; int wx = Wrap(gx, px), wy = Wrap(gy, py);
                    uint h = Hash(wx, wy, s);
                    float ox = .5f + ((h & 0xFFFF) / 65536f - .5f) * jitter, oy = .5f + (((h >> 16) & 0xFFFF) / 65536f - .5f) * jitter;
                    float dx = gx + ox - x, dy = gy + oy - y; float d = Mathf.Sqrt(dx * dx + dy * dy);
                    if (d < f1) { f2 = f1; f1 = d; id = (int)(h & 0x7FFFFFFF); cx = dx; cy = dy; }
                    else if (d < f2) f2 = d;
                }
        }
        public static void Worley(float x, float y, int px, int py, int s, float jitter, out float f1, out float f2, out int id)
            => Worley(x, y, px, py, s, jitter, out f1, out f2, out id, out _, out _);
    }
}
