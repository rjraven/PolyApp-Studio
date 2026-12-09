// [sandbox] The land of a sandbox world: a height field (1 m grid) shaped by rolling noise + features (hill, ridge, valley,
// pond, flat), then cut by roads and levelled under buildings; per-vertex layer masks (road, rock on steep slopes, paving,
// shade) for the PolySandbox/Terrain shader; a coarse outer ring of far hills closes the horizon. Height(x, z) answers for
// everything placed on it (buildings, trees, grass, places).
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PolyApp
{
    public class SbTerrain
    {
        public float x0, z0, cell = 1f, sizeX, sizeZ; public int nx, nz, seed;
        public float[] h, mPath, mRock, mPaved, shade;
        float baseY, nAmp, nScale, rim, rockSlope;
        class Feat { public string type; public Vector2 at, to; public float r, hgt, blend, w; }
        readonly List<Feat> feats = new List<Feat>();
        public class PathDef { public string name, mat; public List<Vector2> pts = new List<Vector2>(); public float width = 3; public bool paved, level = true; }
        public class Area { public string name, mat; public Vector2 at; public float r, hx, hz, yaw; public bool circle, paved, flat; public float blend = 4, edge = 1.6f; }
        public class Pad { public Vector2 at; public float hx, hz, yaw, y, blend = 2.5f; public string id; }
        public readonly List<PathDef> paths = new List<PathDef>();
        public readonly List<Area> areas = new List<Area>();
        public readonly List<Pad> pads = new List<Pad>();

        static Vector2 V2(object o, Vector2 def) { var f = JsonExt.Floats(o); return f != null && f.Length >= 2 ? new Vector2(f[0], f[f.Length >= 3 ? 2 : 1]) : def; }

        public void Init(Dictionary<string, object> t, float sx, float sz, int sd)
        {
            sizeX = sx; sizeZ = sz; seed = sd; x0 = -sx * .5f; z0 = -sz * .5f;
            nx = Mathf.RoundToInt(sx / cell) + 1; nz = Mathf.RoundToInt(sz / cell) + 1;
            baseY = t.F("base", 0); nAmp = t.F("roll", 1.2f); nScale = Mathf.Max(8, t.F("roll_size", 70)); rim = t.F("rim", 30); rockSlope = t.F("rock_slope", .27f);
            var fl = t.L("features");
            if (fl != null)
                foreach (var o in fl)
                {
                    if (!(o is Dictionary<string, object> d)) continue;
                    var f = new Feat { type = d.S("type", "hill").ToLowerInvariant(), at = V2(d.Get("at"), Vector2.zero), r = Mathf.Max(1, d.F("radius", d.F("r", 20))), hgt = d.F("height", d.F("h", 6)), blend = d.F("blend", 10), w = d.F("width", 12) };
                    f.to = V2(d.Get("to"), f.at);
                    if (f.type == "valley" || f.type == "pond" || f.type == "hollow") { f.hgt = -Mathf.Abs(d.F("depth", Mathf.Abs(f.hgt))); f.type = "hill"; }
                    feats.Add(f);
                }
            h = new float[nx * nz]; mPath = new float[nx * nz]; mRock = new float[nx * nz]; mPaved = new float[nx * nz]; shade = new float[nx * nz];
            for (int j = 0; j < nz; j++) for (int i = 0; i < nx; i++) { h[j * nx + i] = Base(x0 + i * cell, z0 + j * cell); shade[j * nx + i] = 1; }
        }

        /// <summary>The whole land was raised by `up` (keeps Base() in step with the grid).</summary>
        public void Lift(float up) { baseY += up; }

        static float Fall(float d) { d = Mathf.Clamp01(d); float k = 1 - d * d; return k * k; }
        static float SegDist(Vector2 p, Vector2 a, Vector2 b, out float t)
        {
            var ab = b - a; float l2 = ab.sqrMagnitude; t = l2 > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / l2) : 0;
            return (a + ab * t - p).magnitude;
        }

        /// <summary>The land before roads and buildings (also the far hills beyond the grid).</summary>
        public float Base(float x, float z)
        {
            float y = baseY + (SbNoise.Fbm(x / nScale, z / nScale, 0, 0, seed, 4) - .5f) * 2f * nAmp
                + (SbNoise.Fbm(x / (nScale * .23f), z / (nScale * .23f), 0, 0, seed + 51, 3) - .5f) * nAmp * .3f;
            var p = new Vector2(x, z);
            foreach (var f in feats)
            {
                switch (f.type)
                {
                    case "hill":
                        {
                            float wob = 1 + (SbNoise.Fbm(x / (f.r * .6f), z / (f.r * .6f), 0, 0, seed + 7, 3) - .5f) * .5f;
                            y += f.hgt * Fall((p - f.at).magnitude / (f.r * wob)); break;
                        }
                    case "ridge":
                        {
                            float d = SegDist(p, f.at, f.to, out _);
                            float wob = 1 + (SbNoise.Fbm(x / 25f, z / 25f, 0, 0, seed + 9, 3) - .5f) * .6f;
                            y += f.hgt * wob * Fall(d / f.w); break;
                        }
                    case "flat": case "plateau":
                        {
                            float d = (p - f.at).magnitude;
                            y = Mathf.Lerp(y, f.hgt, 1 - SbNoise.SS(f.r, f.r + Mathf.Max(.5f, f.blend), d)); break;
                        }
                }
            }
            if (rim > 0)
            {
                float de = Mathf.Max(Mathf.Abs(x) - sizeX * .5f, Mathf.Abs(z) - sizeZ * .5f);
                if (de > -25) y += SbNoise.SS(-25, 170, de) * rim * (.45f + 1.1f * SbNoise.Fbm(x / 95f, z / 95f, 0, 0, seed + 23, 3));
            }
            return y;
        }

        // ---------------------------------------------------------------- queries
        float Bil(float[] a, float x, float z)
        {
            float fx = Mathf.Clamp((x - x0) / cell, 0, nx - 1.001f), fz = Mathf.Clamp((z - z0) / cell, 0, nz - 1.001f);
            int ix = (int)fx, iz = (int)fz; float tx = fx - ix, tz = fz - iz; int k = iz * nx + ix;
            return Mathf.Lerp(Mathf.Lerp(a[k], a[k + 1], tx), Mathf.Lerp(a[k + nx], a[k + nx + 1], tx), tz);
        }
        public bool Inside(float x, float z) => x >= x0 && z >= z0 && x <= x0 + sizeX && z <= z0 + sizeZ;
        public float Height(float x, float z) => Inside(x, z) ? Bil(h, x, z) : Base(x, z);
        public float Path(float x, float z) => Inside(x, z) ? Bil(mPath, x, z) : 0;
        public float Paved(float x, float z) => Inside(x, z) ? Bil(mPaved, x, z) : 0;
        public float Rock(float x, float z) => Inside(x, z) ? Bil(mRock, x, z) : 0;
        public Vector3 Normal(float x, float z)
        {
            float e = cell; return new Vector3(Height(x - e, z) - Height(x + e, z), 2 * e, Height(x, z - e) - Height(x, z + e)).normalized;
        }
        public float Slope(float x, float z) => 1 - Normal(x, z).y;

        // ---------------------------------------------------------------- roads, areas, building pads
        void ForBox(float ax, float az, float bx, float bz, System.Action<int, float, float> f)
        {
            int i0 = Mathf.Max(0, Mathf.FloorToInt((ax - x0) / cell)), i1 = Mathf.Min(nx - 1, Mathf.CeilToInt((bx - x0) / cell));
            int j0 = Mathf.Max(0, Mathf.FloorToInt((az - z0) / cell)), j1 = Mathf.Min(nz - 1, Mathf.CeilToInt((bz - z0) / cell));
            for (int j = j0; j <= j1; j++) for (int i = i0; i <= i1; i++) f(j * nx + i, x0 + i * cell, z0 + j * cell);
        }

        public void ApplyPath(PathDef p)
        {
            if (p.pts.Count < 2) return;
            paths.Add(p);
            // samples every half metre, heights smoothed along the road
            var sm = new List<Vector2>();
            for (int i = 0; i < p.pts.Count - 1; i++)
            {
                float L = (p.pts[i + 1] - p.pts[i]).magnitude; int n = Mathf.Max(1, Mathf.CeilToInt(L / .5f));
                for (int k = 0; k < n; k++) sm.Add(Vector2.Lerp(p.pts[i], p.pts[i + 1], k / (float)n));
            }
            sm.Add(p.pts[p.pts.Count - 1]);
            var hc = new float[sm.Count]; for (int i = 0; i < sm.Count; i++) hc[i] = Height(sm[i].x, sm[i].y);
            for (int pass = 0; pass < 3; pass++)
            {
                var t = new float[hc.Length];
                for (int i = 0; i < hc.Length; i++) { float s = 0; int c = 0; for (int k = -8; k <= 8; k++) { int q = i + k; if (q < 0 || q >= hc.Length) continue; s += hc[q]; c++; } t[i] = s / c; }
                hc = t;
            }
            float hw = p.width * .5f, R = hw + 4f;
            var best = new Dictionary<int, (float d, float y)>();
            for (int s = 0; s < sm.Count; s++)
            {
                var q = sm[s]; float y = hc[s];
                ForBox(q.x - R, q.y - R, q.x + R, q.y + R, (k, x, z) =>
                {
                    float d = Mathf.Sqrt((x - q.x) * (x - q.x) + (z - q.y) * (z - q.y)); if (d > R) return;
                    if (!best.TryGetValue(k, out var b) || d < b.d) best[k] = (d, y);
                });
            }
            foreach (var kv in best)
            {
                float d = kv.Value.d;
                if (p.level) h[kv.Key] = Mathf.Lerp(h[kv.Key], kv.Value.y - .04f, 1 - SbNoise.SS(hw, hw + 3f, d));
                float m = Mathf.Clamp01(.5f + (hw - d) / 2.4f);
                if (p.paved) mPaved[kv.Key] = Mathf.Max(mPaved[kv.Key], m); else mPath[kv.Key] = Mathf.Max(mPath[kv.Key], m);
            }
        }

        static float BoxSd(Vector2 p, Vector2 c, float hx, float hz, float yaw)
        {
            float a = -yaw * Mathf.Deg2Rad; var d = p - c;
            // world -> local of a box turned by yaw about Y (Unity: +yaw turns +Z toward +X)
            float lx = d.x * Mathf.Cos(a) + d.y * Mathf.Sin(a), lz = -d.x * Mathf.Sin(a) + d.y * Mathf.Cos(a);
            float qx = Mathf.Abs(lx) - hx, qz = Mathf.Abs(lz) - hz;
            return new Vector2(Mathf.Max(qx, 0), Mathf.Max(qz, 0)).magnitude + Mathf.Min(Mathf.Max(qx, qz), 0);
        }

        public void ApplyArea(Area a)
        {
            areas.Add(a);
            float R = (a.circle ? a.r : Mathf.Sqrt(a.hx * a.hx + a.hz * a.hz)) + a.blend + 3;
            float target = Height(a.at.x, a.at.y);
            ForBox(a.at.x - R, a.at.y - R, a.at.x + R, a.at.y + R, (k, x, z) =>
            {
                var p = new Vector2(x, z);
                float sd = a.circle ? (p - a.at).magnitude - a.r : BoxSd(p, a.at, a.hx, a.hz, a.yaw);
                // an organic edge
                sd += (SbNoise.Fbm(x / 6f, z / 6f, 0, 0, seed + 77, 3) - .5f) * a.edge;
                if (a.flat) h[k] = Mathf.Lerp(h[k], target, 1 - SbNoise.SS(0, a.blend, sd));
                float m = Mathf.Clamp01(.5f - sd / 2.4f);
                if (a.paved) mPaved[k] = Mathf.Max(mPaved[k], m); else if (a.mat != "grass") mPath[k] = Mathf.Max(mPath[k], m);
            });
        }

        /// <summary>Level the ground under a building (its y is set here from the ground at its centre) and wear the ground round it.</summary>
        public void ApplyPad(Pad p, bool wear = true)
        {
            pads.Add(p);
            float R = Mathf.Sqrt(p.hx * p.hx + p.hz * p.hz) + p.blend + 2;
            ForBox(p.at.x - R, p.at.y - R, p.at.x + R, p.at.y + R, (k, x, z) =>
            {
                float sd = BoxSd(new Vector2(x, z), p.at, p.hx, p.hz, p.yaw);
                h[k] = Mathf.Lerp(h[k], p.y, 1 - SbNoise.SS(.3f, p.blend, sd));
                if (wear)
                {
                    float n = SbNoise.Fbm(x / 3f, z / 3f, 0, 0, seed + 31, 3);
                    mPath[k] = Mathf.Max(mPath[k], Mathf.Clamp01(.5f + (.5f + n * .9f - sd) / 2f));
                    shade[k] = Mathf.Min(shade[k], Mathf.Lerp(.55f, 1f, Mathf.Clamp01(sd / 1.6f)));
                }
            });
        }
        public float PadSd(float x, float z)
        {
            float best = 1e9f; var q = new Vector2(x, z);
            foreach (var p in pads) best = Mathf.Min(best, BoxSd(q, p.at, p.hx, p.hz, p.yaw));
            return best;
        }
        /// <summary>Darker ground in a circle (under a tree's crown).</summary>
        public void Darken(float cx, float cz, float r, float k)
        {
            ForBox(cx - r, cz - r, cx + r, cz + r, (i, x, z) =>
            {
                float d = Mathf.Sqrt((x - cx) * (x - cx) + (z - cz) * (z - cz)) / r; if (d >= 1) return;
                shade[i] = Mathf.Min(shade[i], Mathf.Lerp(k, 1f, d * d));
            });
        }

        // ---------------------------------------------------------------- meshes
        public Mesh ToMesh()
        {
            var v = new Vector3[nx * nz]; var n = new Vector3[nx * nz]; var c = new Color32[nx * nz];
            for (int j = 0; j < nz; j++)
                for (int i = 0; i < nx; i++)
                {
                    int k = j * nx + i; float x = x0 + i * cell, z = z0 + j * cell;
                    v[k] = new Vector3(x, h[k], z);
                    float hl = h[j * nx + Mathf.Max(i - 1, 0)], hr = h[j * nx + Mathf.Min(i + 1, nx - 1)], hd = h[Mathf.Max(j - 1, 0) * nx + i], hu = h[Mathf.Min(j + 1, nz - 1) * nx + i];
                    var nn = new Vector3(hl - hr, 2 * cell, hd - hu).normalized; n[k] = nn;
                    float slope = 1 - nn.y;
                    mRock[k] = Mathf.Clamp01(.5f + (slope - rockSlope) / .18f) * (1 - Mathf.Clamp01(mPaved[k] * 2));
                    c[k] = new Color32((byte)(Mathf.Clamp01(mPath[k]) * 255), (byte)(mRock[k] * 255), (byte)(Mathf.Clamp01(mPaved[k]) * 255), (byte)(Mathf.Clamp01(shade[k]) * 255));
                }
            var t = new int[(nx - 1) * (nz - 1) * 6]; int q = 0;
            for (int j = 0; j < nz - 1; j++)
                for (int i = 0; i < nx - 1; i++)
                {
                    int a = j * nx + i, b = a + 1, d = a + nx, e = d + 1;
                    t[q++] = a; t[q++] = d; t[q++] = b; t[q++] = b; t[q++] = d; t[q++] = e;
                }
            var m = new Mesh { name = "SbTerrain", indexFormat = IndexFormat.UInt32 };
            m.vertices = v; m.normals = n; m.colors32 = c; m.triangles = t; m.RecalculateBounds();
            return m;
        }

        /// <summary>Coarse land beyond the grid (far hills), tucked 0.5 m under the grid's edge.</summary>
        public Mesh FarMesh(float reach = 280, float step = 14)
        {
            int cx = Mathf.CeilToInt((sizeX * .5f + reach) / step), cz = Mathf.CeilToInt((sizeZ * .5f + reach) / step);
            int w = cx * 2 + 1, d = cz * 2 + 1;
            var v = new Vector3[w * d]; var n = new Vector3[w * d]; var c = new Color32[w * d];
            for (int j = 0; j < d; j++)
                for (int i = 0; i < w; i++)
                {
                    float x = (i - cx) * step, z = (j - cz) * step;
                    bool inner = Mathf.Abs(x) < sizeX * .5f + 1 && Mathf.Abs(z) < sizeZ * .5f + 1;
                    float y = Base(x, z) - (inner ? 1.2f : 0);
                    v[j * w + i] = new Vector3(x, y, z);
                }
            for (int j = 0; j < d; j++)
                for (int i = 0; i < w; i++)
                {
                    float hl = v[j * w + Mathf.Max(i - 1, 0)].y, hr = v[j * w + Mathf.Min(i + 1, w - 1)].y, hd = v[Mathf.Max(j - 1, 0) * w + i].y, hu = v[Mathf.Min(j + 1, d - 1) * w + i].y;
                    var nn = new Vector3(hl - hr, 2 * step, hd - hu).normalized; n[j * w + i] = nn;
                    c[j * w + i] = new Color32(0, (byte)(Mathf.Clamp01(.5f + (1 - nn.y - rockSlope) / .18f) * 255), 0, 255);
                }
            var t = new List<int>();
            for (int j = 0; j < d - 1; j++)
                for (int i = 0; i < w - 1; i++)
                {
                    float xa = (i - cx) * step, za = (j - cz) * step;
                    // skip cells fully under the fine grid
                    if (xa > -sizeX * .5f + step && xa + step < sizeX * .5f - step && za > -sizeZ * .5f + step && za + step < sizeZ * .5f - step) continue;
                    int a = j * w + i, b = a + 1, e = a + w, f = e + 1;
                    t.Add(a); t.Add(e); t.Add(b); t.Add(b); t.Add(e); t.Add(f);
                }
            var m = new Mesh { name = "SbTerrainFar", indexFormat = IndexFormat.UInt32 };
            m.vertices = v; m.normals = n; m.colors32 = c; m.SetTriangles(t, 0); m.RecalculateBounds();
            return m;
        }
    }
}
