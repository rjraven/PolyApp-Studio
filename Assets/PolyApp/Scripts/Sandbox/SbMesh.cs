// [sandbox] Mesh builder for the sandbox parts. Everything is added in metres; UVs are in METRES too (the material's tile
// scales them), so any part gets correctly sized texture without unwrapping. M = transform applied to what is added next,
// tint = vertex colour of what is added next (rgb = colour multiply, a = baked shade / wind weight on foliage).
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PolyApp
{
    public class SbMesh
    {
        public readonly List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
        public readonly List<Vector2> uv = new List<Vector2>();
        public readonly List<Color32> col = new List<Color32>();
        public readonly List<int> tri = new List<int>();
        public Matrix4x4 M = Matrix4x4.identity;
        public Color32 tint = new Color32(255, 255, 255, 255);
        public Vector2 uvOff;
        public bool recalcNormals;   // smooth shapes added without good normals (rocks)
        public int Count => v.Count;

        public int Add(Vector3 p, Vector3 nrm, Vector2 t)
        {
            v.Add(M.MultiplyPoint3x4(p)); n.Add(M.MultiplyVector(nrm).normalized); uv.Add(t + uvOff); col.Add(tint);
            return v.Count - 1;
        }
        public int Add(Vector3 p, Vector3 nrm, Vector2 t, Color32 c)
        {
            v.Add(M.MultiplyPoint3x4(p)); n.Add(M.MultiplyVector(nrm).normalized); uv.Add(t + uvOff); col.Add(c);
            return v.Count - 1;
        }

        /// <summary>Quad a-b-c-d (round the edge); the side facing `want` is the front, whatever the order given.</summary>
        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 ta, Vector2 tb, Vector2 tc, Vector2 td, Vector3 want)
        {
            var nn = Vector3.Cross(b - a, c - a);
            if (nn.sqrMagnitude < 1e-12f) nn = Vector3.Cross(c - a, d - a);
            if (Vector3.Dot(nn, want) < 0) { var t = b; b = d; d = t; var tt = tb; tb = td; td = tt; nn = -nn; }
            nn.Normalize();
            int i = Add(a, nn, ta); Add(b, nn, tb); Add(c, nn, tc); Add(d, nn, td);
            tri.Add(i); tri.Add(i + 1); tri.Add(i + 2); tri.Add(i); tri.Add(i + 2); tri.Add(i + 3);
        }
        /// <summary>Quad with UVs taken from two axes (metres along U and V from the point a).</summary>
        public void QuadM(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 U, Vector3 V, Vector3 want, Vector2 uv0 = default)
        {
            Vector2 T(Vector3 p) => uv0 + new Vector2(Vector3.Dot(p - a, U), Vector3.Dot(p - a, V));
            Quad(a, b, c, d, T(a), T(b), T(c), T(d), want);
        }
        public void Tri(Vector3 a, Vector3 b, Vector3 c, Vector2 ta, Vector2 tb, Vector2 tc, Vector3 want)
        {
            var nn = Vector3.Cross(b - a, c - a);
            if (Vector3.Dot(nn, want) < 0) { var t = b; b = c; c = t; var tt = tb; tb = tc; tc = tt; nn = -nn; }
            nn.Normalize();
            int i = Add(a, nn, ta); Add(b, nn, tb); Add(c, nn, tc);
            tri.Add(i); tri.Add(i + 1); tri.Add(i + 2);
        }

        /// <summary>Box. upright = true: texture upright on the sides (masonry, plaster: courses stay level);
        /// false: the texture's U runs along the longest side (wood grain along a beam).</summary>
        public void Box(Vector3 c, Vector3 size, Quaternion r, bool upright = false)
        {
            Vector3 X = r * Vector3.right, Y = r * Vector3.up, Z = r * Vector3.forward;
            var ax = new[] { X, Y, Z }; var hs = new[] { size.x * .5f, size.y * .5f, size.z * .5f };
            int L = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
            for (int k = 0; k < 3; k++)
            {
                int i = (k + 1) % 3, j = (k + 2) % 3; int ui, vi;
                if (upright) { if (k == 1) { ui = 0; vi = 2; } else { ui = k == 0 ? 2 : 0; vi = 1; } }
                else if (k == L) { ui = i; vi = j; }
                else { ui = L; vi = i == L ? j : i; }
                for (int sgn = -1; sgn <= 1; sgn += 2)
                {
                    Vector3 N = ax[k] * sgn, U = ax[ui], V = ax[vi]; float hu = hs[ui], hv = hs[vi];
                    Vector3 o = c + N * hs[k];
                    Vector3 a = o - U * hu - V * hv, b = o - U * hu + V * hv, cc = o + U * hu + V * hv, d = o + U * hu - V * hv;
                    QuadM(a, b, cc, d, U, V, N, new Vector2(k * 0.37f + (sgn > 0 ? .19f : 0), k * 0.23f));
                }
            }
        }
        public void Box(Vector3 c, Vector3 size, float yaw = 0, bool upright = false) => Box(c, size, Quaternion.Euler(0, yaw, 0), upright);

        /// <summary>A beam / plank with a rectangular section along a path (2 points = straight, more = bent). w = across,
        /// h = along `up`. Texture U runs along the path.</summary>
        public void Sweep(IList<Vector3> pts, float w, float h, Vector3 up, bool caps = true)
        {
            int np = pts.Count; if (np < 2) return;
            var S = new Vector3[np]; var Uv = new Vector3[np]; var len = new float[np];
            for (int i = 0; i < np; i++)
            {
                Vector3 t = (pts[Mathf.Min(i + 1, np - 1)] - pts[Mathf.Max(i - 1, 0)]).normalized;
                Vector3 u0 = up; if (Mathf.Abs(Vector3.Dot(t, u0)) > .97f) u0 = Mathf.Abs(t.y) > .9f ? Vector3.forward : Vector3.up;
                S[i] = Vector3.Cross(u0, t).normalized; Uv[i] = Vector3.Cross(t, S[i]).normalized;
                len[i] = i == 0 ? 0 : len[i - 1] + (pts[i] - pts[i - 1]).magnitude;
            }
            float hw = w * .5f, hh = h * .5f;
            // corners: 0 = -S-U, 1 = -S+U, 2 = +S+U, 3 = +S-U
            Vector3 Cn(int i, int k) => pts[i] + S[i] * (k >= 2 ? hw : -hw) + Uv[i] * (k == 1 || k == 2 ? hh : -hh);
            for (int side = 0; side < 4; side++)
            {
                int k0 = side, k1 = (side + 1) % 4; float wid = side % 2 == 0 ? h : w; float vo = side * .31f;
                for (int i = 0; i < np - 1; i++)
                {
                    Vector3 a = Cn(i, k0), b = Cn(i, k1), c = Cn(i + 1, k1), d = Cn(i + 1, k0);
                    Vector3 mid = (pts[i] + pts[i + 1]) * .5f, want = (a + b + c + d) * .25f - mid;
                    Quad(a, b, c, d, new Vector2(len[i], vo), new Vector2(len[i], vo + wid), new Vector2(len[i + 1], vo + wid), new Vector2(len[i + 1], vo), want);
                }
            }
            if (caps)
            {
                Vector3 t0 = (pts[0] - pts[1]).normalized, t1 = (pts[np - 1] - pts[np - 2]).normalized;
                Quad(Cn(0, 0), Cn(0, 1), Cn(0, 2), Cn(0, 3), new Vector2(0, 0), new Vector2(0, h), new Vector2(w, h), new Vector2(w, 0), t0);
                Quad(Cn(np - 1, 0), Cn(np - 1, 1), Cn(np - 1, 2), Cn(np - 1, 3), new Vector2(.5f, 0), new Vector2(.5f, h), new Vector2(.5f + w, h), new Vector2(.5f + w, 0), t1);
            }
        }
        public void Beam(Vector3 a, Vector3 b, float w, float h, Vector3 up) => Sweep(new[] { a, b }, w, h, up);
        public void Beam(Vector3 a, Vector3 b, float w, float h) => Sweep(new[] { a, b }, w, h, Vector3.up);

        /// <summary>A round section along a path (logs, poles, ropes, trunks, branches). radii per point. around = how
        /// many times the texture repeats round it; alongU = true: texture U along the path (wood), false: V along (bark).</summary>
        public void Tube(IList<Vector3> pts, IList<float> radii, int sides, bool caps = true, float around = 1, bool alongU = false, float tile = 1f)
        {
            int np = pts.Count; if (np < 2) return;
            int baseI = v.Count; float len = 0;
            Vector3 prevS = Vector3.zero;
            for (int i = 0; i < np; i++)
            {
                Vector3 t = (pts[Mathf.Min(i + 1, np - 1)] - pts[Mathf.Max(i - 1, 0)]).normalized;
                Vector3 s = i == 0 ? Vector3.Cross(Mathf.Abs(t.y) > .9f ? Vector3.forward : Vector3.up, t).normalized : (prevS - t * Vector3.Dot(prevS, t)).normalized;
                if (s.sqrMagnitude < .5f) s = Vector3.Cross(Vector3.right, t).normalized;
                prevS = s; Vector3 u = Vector3.Cross(t, s);
                if (i > 0) len += (pts[i] - pts[i - 1]).magnitude;
                float r = radii[Mathf.Min(i, radii.Count - 1)];
                for (int k = 0; k <= sides; k++)
                {
                    float a = k / (float)sides * Mathf.PI * 2; Vector3 dir = s * Mathf.Cos(a) + u * Mathf.Sin(a);
                    float ua = k / (float)sides * around * tile, ul = len;
                    Add(pts[i] + dir * r, dir, alongU ? new Vector2(ul, ua) : new Vector2(ua, ul));
                }
            }
            int ring = sides + 1;
            for (int i = 0; i < np - 1; i++)
                for (int k = 0; k < sides; k++)
                {
                    int a = baseI + i * ring + k, b = a + 1, c = a + ring, d = c + 1;
                    tri.Add(a); tri.Add(b); tri.Add(c); tri.Add(b); tri.Add(d); tri.Add(c);
                }
            if (caps)
            {
                for (int e = 0; e < 2; e++)
                {
                    int i = e == 0 ? 0 : np - 1; Vector3 nn = e == 0 ? (pts[0] - pts[1]).normalized : (pts[np - 1] - pts[np - 2]).normalized;
                    float r = radii[Mathf.Min(i, radii.Count - 1)]; if (r < .002f) continue;
                    int c0 = Add(pts[i], nn, new Vector2(.5f, .5f) * r * 2); int first = v.Count;
                    for (int k = 0; k <= sides; k++)
                    {
                        var p = M.inverse.MultiplyPoint3x4(v[baseI + i * ring + k]);
                        float a = k / (float)sides * Mathf.PI * 2;
                        Add(p, nn, new Vector2(.5f + Mathf.Cos(a) * .5f, .5f + Mathf.Sin(a) * .5f) * r * 2);
                    }
                    for (int k = 0; k < sides; k++) { if (e == 0) { tri.Add(c0); tri.Add(first + k + 1); tri.Add(first + k); } else { tri.Add(c0); tri.Add(first + k); tri.Add(first + k + 1); } }
                }
            }
        }
        public void Cylinder(Vector3 basePos, float r, float h, int sides = 16, float rTop = -1, bool alongU = false)
            => Tube(new[] { basePos, basePos + Vector3.up * h }, new[] { r, rTop < 0 ? r : rTop }, sides, true, Mathf.Max(1, Mathf.Round(2 * Mathf.PI * r)), alongU);

        /// <summary>A sheet between four corners (a-b top edge, d-c bottom edge order: a, b, c, d round the edge) that sags
        /// in the middle (awnings, banners, hanging cloth). Both sides are drawn by a two-sided material.</summary>
        public void Sheet(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float sag, int seg = 8)
        {
            int baseI = v.Count; float wu = (b - a).magnitude, wv = (d - a).magnitude;
            Vector3 P(float s, float t) { var p = Vector3.Lerp(Vector3.Lerp(a, b, s), Vector3.Lerp(d, c, s), t); p.y -= sag * Mathf.Sin(s * Mathf.PI) * Mathf.Sin(t * Mathf.PI); return p; }
            for (int j = 0; j <= seg; j++)
                for (int i = 0; i <= seg; i++)
                {
                    float s = i / (float)seg, t = j / (float)seg; const float e = .02f;
                    Vector3 p = P(s, t), du = P(Mathf.Min(1, s + e), t) - P(Mathf.Max(0, s - e), t), dv = P(s, Mathf.Min(1, t + e)) - P(s, Mathf.Max(0, t - e));
                    Vector3 nn = Vector3.Cross(dv, du).normalized; if (nn.y < 0) nn = -nn;
                    Add(p, nn, new Vector2(s * wu, t * wv));
                }
            int row = seg + 1;
            for (int j = 0; j < seg; j++)
                for (int i = 0; i < seg; i++)
                {
                    int q = baseI + j * row + i;
                    Vector3 fn = Vector3.Cross(v[q + 1] - v[q], v[q + row] - v[q]);
                    if (Vector3.Dot(fn, n[q]) >= 0) { tri.Add(q); tri.Add(q + 1); tri.Add(q + row); tri.Add(q + 1); tri.Add(q + row + 1); tri.Add(q + row); }
                    else { tri.Add(q); tri.Add(q + row); tri.Add(q + 1); tri.Add(q + 1); tri.Add(q + row); tri.Add(q + row + 1); }
                }
        }

        /// <summary>Darken / tint the vertices by height (dirt and damp near the ground, shade under the eaves).</summary>
        public void ShadeByHeight(float y0, float y1, Color32 low, int from = 0)
        {
            for (int i = from; i < v.Count; i++)
            {
                float t = Mathf.InverseLerp(y1, y0, v[i].y); if (t <= 0) continue;
                t = Mathf.Clamp01(t); var c = col[i];
                col[i] = new Color32((byte)(c.r * Mathf.Lerp(1, low.r / 255f, t)), (byte)(c.g * Mathf.Lerp(1, low.g / 255f, t)), (byte)(c.b * Mathf.Lerp(1, low.b / 255f, t)), (byte)(c.a * Mathf.Lerp(1, low.a / 255f, t)));
            }
        }

        public Mesh ToMesh(string name, bool tangents = true, bool keepReadable = true)
        {
            var m = new Mesh { name = name };
            if (v.Count > 65000) m.indexFormat = IndexFormat.UInt32;
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetColors(col); m.SetTriangles(tri, 0, true);
            if (recalcNormals) m.RecalculateNormals();
            m.RecalculateBounds();
            if (tangents) m.RecalculateTangents();
            if (!keepReadable) m.UploadMeshData(true);
            return m;
        }
        public void Clear() { v.Clear(); n.Clear(); uv.Clear(); col.Clear(); tri.Clear(); M = Matrix4x4.identity; uvOff = Vector2.zero; tint = new Color32(255, 255, 255, 255); }
    }
}
