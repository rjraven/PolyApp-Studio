// MeshKit: small procedural mesh generators (bevelled box, cylinder/lathe, sphere, soft cushion, quad, plane, cloth).
// All meshes get proper normals, metric UVs (tiles per metre = uvScale) and tangents (for normal maps).
// Conventions: Box / Cushion / Sphere / Quad / Plane / Cloth(x-centred) are centred on the origin (Cylinder / Lathe / Cloth start at y = 0).
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PolyApp
{
    public static class MeshKit
    {
        // ------------------------------------------------------------------ builder
        sealed class MB
        {
            public readonly List<Vector3> v = new List<Vector3>();
            public readonly List<Vector3> n = new List<Vector3>();
            public readonly List<Vector2> uv = new List<Vector2>();
            public readonly List<int> t = new List<int>();

            public int Add(Vector3 p, Vector3 nn, Vector2 u)
            {
                v.Add(p); n.Add(nn); uv.Add(u);
                return v.Count - 1;
            }

            // Triangle whose winding is flipped automatically so that it faces along the vertex normals.
            public void Tri(int a, int b, int c)
            {
                Vector3 g = Vector3.Cross(v[b] - v[a], v[c] - v[a]);
                if (g.sqrMagnitude < 1e-14f) return; // degenerate (poles etc.)
                Vector3 nn = n[a] + n[b] + n[c];
                if (Vector3.Dot(g, nn) < 0f) { int tmp = b; b = c; c = tmp; }
                t.Add(a); t.Add(b); t.Add(c);
            }

            // a=(i,j) b=(i,j+1) c=(i+1,j) d=(i+1,j+1)
            public void Quad(int a, int b, int c, int d)
            {
                Tri(a, b, c);
                Tri(b, d, c);
            }

            public Mesh ToMesh(string name, bool tangents = true)
            {
                var m = new Mesh();
                m.name = name;
                if (v.Count > 65000) m.indexFormat = IndexFormat.UInt32;
                m.SetVertices(v);
                m.SetNormals(n);
                m.SetUVs(0, uv);
                m.SetTriangles(t, 0);
                m.RecalculateBounds();
                if (tangents) m.RecalculateTangents();
                return m;
            }
        }

        // ------------------------------------------------------------------ box
        static float[] AxisCoords(float h, float r, int seg)
        {
            if (r <= 0f) return new float[] { -h, h };
            var c = new List<float>();
            for (int i = seg; i >= 0; i--)
            {
                float a = (i / (float)seg) * (Mathf.PI * 0.25f);
                c.Add(-(h - r + r * Mathf.Tan(a)));
            }
            for (int i = 0; i <= seg; i++)
            {
                float a = (i / (float)seg) * (Mathf.PI * 0.25f);
                c.Add(h - r + r * Mathf.Tan(a));
            }
            return c.ToArray();
        }

        static MB BoxCore(Vector3 size, float bevel, int seg, float uvScale, Vector3 uvShift, bool useCell, Rect cell)
        {
            var mb = new MB();
            Vector3 h = size * 0.5f;
            float minH = Mathf.Min(h.x, Mathf.Min(h.y, h.z));
            float r = Mathf.Min(bevel, minH * 0.98f);
            if (r < 1e-4f) { r = 0f; seg = 0; }
            else if (seg < 1) seg = 1;

            float[][] coords = new float[3][];
            for (int k = 0; k < 3; k++) coords[k] = AxisCoords(h[k], r, seg);

            for (int a = 0; a < 3; a++)
            {
                for (int s = -1; s <= 1; s += 2)
                {
                    int b = (a + 1) % 3, c = (a + 2) % 3;
                    float[] cu = coords[b], cv = coords[c];
                    Vector3 nFace = Vector3.zero; nFace[a] = s;
                    int nu = cu.Length, nv = cv.Length;
                    int baseIdx = mb.v.Count;
                    for (int i = 0; i < nu; i++)
                    {
                        for (int j = 0; j < nv; j++)
                        {
                            Vector3 p = Vector3.zero;
                            p[a] = s * h[a]; p[b] = cu[i]; p[c] = cv[j];
                            Vector3 pos = p, nrm = nFace;
                            if (r > 0f)
                            {
                                Vector3 inner = new Vector3(
                                    Mathf.Clamp(p.x, -(h.x - r), h.x - r),
                                    Mathf.Clamp(p.y, -(h.y - r), h.y - r),
                                    Mathf.Clamp(p.z, -(h.z - r), h.z - r));
                                Vector3 d = p - inner;
                                nrm = d.normalized;
                                pos = inner + nrm * r;
                            }
                            Vector2 uv;
                            if (useCell)
                            {
                                float fu = (cu[i] + h[b]) / Mathf.Max(1e-5f, 2f * h[b]);
                                float fv = (cv[j] + h[c]) / Mathf.Max(1e-5f, 2f * h[c]);
                                uv = new Vector2(cell.x + fu * cell.width, cell.y + fv * cell.height);
                            }
                            else
                            {
                                Vector3 q = pos + uvShift;
                                if (a == 0) uv = new Vector2(q.z, q.y);
                                else if (a == 1) uv = new Vector2(q.x, q.z);
                                else uv = new Vector2(q.x, q.y);
                                uv *= uvScale;
                            }
                            mb.Add(pos, nrm, uv);
                        }
                    }
                    for (int i = 0; i < nu - 1; i++)
                        for (int j = 0; j < nv - 1; j++)
                            mb.Quad(baseIdx + i * nv + j, baseIdx + i * nv + j + 1, baseIdx + (i + 1) * nv + j, baseIdx + (i + 1) * nv + j + 1);
                }
            }
            return mb;
        }

        /// <summary>Bevelled box centred on the origin. bevel = edge radius (m). UVs are metric: uvScale tiles per metre,
        /// uvShift lets neighbouring pieces continue the same texture (pass the piece centre in room space).</summary>
        public static Mesh Box(Vector3 size, float bevel = 0f, int bevelSegs = 2, float uvScale = 1f, Vector3 uvShift = default(Vector3), string name = "Box")
        {
            return BoxCore(size, bevel, bevelSegs, uvScale, uvShift, false, default(Rect)).ToMesh(name);
        }

        /// <summary>Bevelled box where every face shows the whole atlas cell (used for books with a spine atlas).</summary>
        public static Mesh BoxCell(Vector3 size, float bevel, int bevelSegs, Rect cell, string name = "BoxCell")
        {
            return BoxCore(size, bevel, bevelSegs, 1f, Vector3.zero, true, cell).ToMesh(name);
        }

        // ------------------------------------------------------------------ welded smooth normals (cushions)
        static Vector3Int Key(Vector3 p)
        {
            return new Vector3Int(Mathf.RoundToInt(p.x * 10000f), Mathf.RoundToInt(p.y * 10000f), Mathf.RoundToInt(p.z * 10000f));
        }

        static void Weld(MB mb)
        {
            var acc = new Dictionary<Vector3Int, Vector3>();
            for (int i = 0; i < mb.t.Count; i += 3)
            {
                int a = mb.t[i], b = mb.t[i + 1], c = mb.t[i + 2];
                Vector3 g = Vector3.Cross(mb.v[b] - mb.v[a], mb.v[c] - mb.v[a]);
                for (int k = 0; k < 3; k++)
                {
                    int idx = mb.t[i + k];
                    Vector3Int key = Key(mb.v[idx]);
                    Vector3 cur;
                    if (acc.TryGetValue(key, out cur)) acc[key] = cur + g; else acc[key] = g;
                }
            }
            for (int i = 0; i < mb.v.Count; i++)
            {
                Vector3 s;
                if (acc.TryGetValue(Key(mb.v[i]), out s) && s.sqrMagnitude > 1e-18f) mb.n[i] = s.normalized;
            }
        }

        /// <summary>Soft box (mattress, pillow, blanket, cushion): big rounded edges, optional domed top/bottom and a little lumpy wobble.
        /// Normals are welded so it shades smoothly.</summary>
        public static Mesh Cushion(Vector3 size, float bevel, float domeTop = 0f, float domeBottom = 0f, float wobble = 0f,
            int bevelSegs = 5, float uvScale = 1f, Vector3 uvShift = default(Vector3), int seed = 1, string name = "Cushion")
        {
            var mb = BoxCore(size, bevel, bevelSegs, uvScale, uvShift, false, default(Rect));
            Vector3 h = size * 0.5f;
            for (int i = 0; i < mb.v.Count; i++)
            {
                Vector3 p = mb.v[i];
                float nx = h.x > 1e-5f ? p.x / h.x : 0f;
                float nz = h.z > 1e-5f ? p.z / h.z : 0f;
                float ny = h.y > 1e-5f ? p.y / h.y : 0f;
                float edge = Mathf.Max(0f, (1f - nx * nx)) * Mathf.Max(0f, (1f - nz * nz));
                if (ny > 0f)
                {
                    p.y += domeTop * edge * ny;
                    if (wobble > 0f)
                        p.y += wobble * edge * ny * Mathf.Sin(p.x * 17.3f + seed * 1.7f) * Mathf.Sin(p.z * 13.1f + seed * 3.1f);
                }
                else p.y += domeBottom * edge * ny;
                mb.v[i] = p;
            }
            Weld(mb);
            var m = mb.ToMesh(name);
            return m;
        }

        // ------------------------------------------------------------------ lathe (cylinder, sphere, cone, mug, lamp shade ...)
        static MB LatheCore(IList<Vector2> pts, IList<Vector2> nrm, int segs, float uvScale)
        {
            var mb = new MB();
            int np = pts.Count;
            float maxR = 0.0001f;
            for (int i = 0; i < np; i++) maxR = Mathf.Max(maxR, pts[i].x);
            float[] vAcc = new float[np];
            for (int i = 1; i < np; i++) vAcc[i] = vAcc[i - 1] + (pts[i] - pts[i - 1]).magnitude;
            for (int s = 0; s <= segs; s++)
            {
                float ang = s / (float)segs * Mathf.PI * 2f;
                float cs = Mathf.Cos(ang), sn = Mathf.Sin(ang);
                for (int p = 0; p < np; p++)
                {
                    Vector3 pos = new Vector3(pts[p].x * cs, pts[p].y, pts[p].x * sn);
                    Vector3 nn = new Vector3(nrm[p].x * cs, nrm[p].y, nrm[p].x * sn);
                    if (nn.sqrMagnitude < 1e-8f) nn = Vector3.up;
                    mb.Add(pos, nn.normalized, new Vector2(s / (float)segs * Mathf.PI * 2f * maxR * uvScale, vAcc[p] * uvScale));
                }
            }
            for (int s = 0; s < segs; s++)
                for (int p = 0; p < np - 1; p++)
                    mb.Quad(s * np + p, s * np + p + 1, (s + 1) * np + p, (s + 1) * np + p + 1);
            return mb;
        }

        /// <summary>Surface of revolution around Y from a profile (x = radius, y = height). Walk the profile so the visible side is on
        /// the right of the walking direction (bottom to top on the outside; top to bottom on an inner wall). Repeat a point to get a hard edge.</summary>
        public static Mesh Lathe(Vector2[] profile, int segs = 24, float uvScale = 1f, string name = "Lathe")
        {
            int np = profile.Length;
            var nrm = new Vector2[np];
            var segN = new Vector2[np - 1];
            for (int i = 0; i < np - 1; i++)
            {
                Vector2 d = profile[i + 1] - profile[i];
                segN[i] = d.sqrMagnitude < 1e-12f ? Vector2.zero : new Vector2(d.y, -d.x).normalized;
            }
            for (int i = 0; i < np; i++)
            {
                Vector2 sum = Vector2.zero;
                if (i > 0) sum += segN[i - 1];
                if (i < np - 1) sum += segN[i];
                nrm[i] = sum.sqrMagnitude < 1e-12f ? new Vector2(0f, 1f) : sum.normalized;
            }
            return LatheCore(profile, nrm, segs, uvScale).ToMesh(name);
        }

        /// <summary>Cylinder with its BASE at y = 0 and optional rounded rim.</summary>
        public static Mesh Cylinder(float radius, float height, int segs = 24, float bevel = 0f, int bevelSegs = 2,
            float uvScale = 1f, bool capBottom = true, bool capTop = true, string name = "Cylinder")
        {
            var pts = new List<Vector2>();
            var nrm = new List<Vector2>();
            float b = Mathf.Min(bevel, Mathf.Min(radius, height * 0.5f) * 0.98f);
            if (b < 1e-4f)
            {
                if (capBottom) { pts.Add(new Vector2(0f, 0f)); nrm.Add(new Vector2(0f, -1f)); }
                pts.Add(new Vector2(radius, 0f)); nrm.Add(capBottom ? new Vector2(0f, -1f) : new Vector2(1f, 0f));
                pts.Add(new Vector2(radius, 0f)); nrm.Add(new Vector2(1f, 0f));
                pts.Add(new Vector2(radius, height)); nrm.Add(new Vector2(1f, 0f));
                pts.Add(new Vector2(radius, height)); nrm.Add(capTop ? new Vector2(0f, 1f) : new Vector2(1f, 0f));
                if (capTop) { pts.Add(new Vector2(0f, height)); nrm.Add(new Vector2(0f, 1f)); }
            }
            else
            {
                if (bevelSegs < 1) bevelSegs = 1;
                if (capBottom) { pts.Add(new Vector2(0f, 0f)); nrm.Add(new Vector2(0f, -1f)); }
                for (int k = 0; k <= bevelSegs; k++)
                {
                    float phi = Mathf.Deg2Rad * (-90f + 90f * k / bevelSegs);
                    pts.Add(new Vector2(radius - b + b * Mathf.Cos(phi), b + b * Mathf.Sin(phi)));
                    nrm.Add(new Vector2(Mathf.Cos(phi), Mathf.Sin(phi)));
                }
                for (int k = 0; k <= bevelSegs; k++)
                {
                    float phi = Mathf.Deg2Rad * (90f * k / bevelSegs);
                    pts.Add(new Vector2(radius - b + b * Mathf.Cos(phi), height - b + b * Mathf.Sin(phi)));
                    nrm.Add(new Vector2(Mathf.Cos(phi), Mathf.Sin(phi)));
                }
                if (capTop) { pts.Add(new Vector2(0f, height)); nrm.Add(new Vector2(0f, 1f)); }
            }
            return LatheCore(pts, nrm, segs, uvScale).ToMesh(name);
        }

        /// <summary>UV sphere centred on the origin (scale it for leaves / ellipsoids).</summary>
        public static Mesh Sphere(float radius, int lonSegs = 20, int latSegs = 12, float uvScale = 1f, string name = "Sphere")
        {
            var pts = new List<Vector2>();
            var nrm = new List<Vector2>();
            for (int i = 0; i <= latSegs; i++)
            {
                float t = i / (float)latSegs * Mathf.PI;
                float sn = Mathf.Sin(t), cs = -Mathf.Cos(t);
                pts.Add(new Vector2(radius * sn, radius * cs));
                nrm.Add(new Vector2(sn, cs));
            }
            return LatheCore(pts, nrm, lonSegs, uvScale).ToMesh(name);
        }

        // ------------------------------------------------------------------ flat things
        /// <summary>Quad in the XY plane facing +Z, centred. UV 0..tileU, 0..tileV (upright and unmirrored seen from +Z).</summary>
        public static Mesh Quad(float w, float h, float tileU = 1f, float tileV = 1f, string name = "Quad")
        {
            var mb = new MB();
            // u runs toward -X so the picture is not mirrored when seen from +Z (the side this quad faces)
            int a = mb.Add(new Vector3(-w * 0.5f, -h * 0.5f, 0f), Vector3.forward, new Vector2(tileU, 0f));
            int b = mb.Add(new Vector3(-w * 0.5f, h * 0.5f, 0f), Vector3.forward, new Vector2(tileU, tileV));
            int c = mb.Add(new Vector3(w * 0.5f, -h * 0.5f, 0f), Vector3.forward, new Vector2(0f, 0f));
            int d = mb.Add(new Vector3(w * 0.5f, h * 0.5f, 0f), Vector3.forward, new Vector2(0f, tileV));
            mb.Quad(a, b, c, d);
            return mb.ToMesh(name);
        }

        /// <summary>Horizontal plane (XZ) facing +Y, centred. Metric UVs (uvScale tiles per metre).</summary>
        public static Mesh Plane(float w, float d, float uvScale = 1f, string name = "Plane")
        {
            var mb = new MB();
            int a = mb.Add(new Vector3(-w * 0.5f, 0f, -d * 0.5f), Vector3.up, new Vector2(-w * 0.5f, -d * 0.5f) * uvScale);
            int b = mb.Add(new Vector3(-w * 0.5f, 0f, d * 0.5f), Vector3.up, new Vector2(-w * 0.5f, d * 0.5f) * uvScale);
            int c = mb.Add(new Vector3(w * 0.5f, 0f, -d * 0.5f), Vector3.up, new Vector2(w * 0.5f, -d * 0.5f) * uvScale);
            int e = mb.Add(new Vector3(w * 0.5f, 0f, d * 0.5f), Vector3.up, new Vector2(w * 0.5f, d * 0.5f) * uvScale);
            mb.Quad(a, b, c, e);
            return mb.ToMesh(name);
        }

        // ------------------------------------------------------------------ cloth (curtains)
        /// <summary>Hanging cloth: x centred, y from 0 (hem) to height (top), folds along x. Two surfaces (front faces +Z, back faces -Z)
        /// so it can be lit from both sides. Marked dynamic so vertices can be updated for a gentle sway.</summary>
        public static Mesh Cloth(float width, float height, float foldAmp, float folds, int segX, int segY, float thickness,
            float tileU, float tileV, string name = "Cloth")
        {
            var mb = new MB();
            for (int layer = 0; layer < 2; layer++)
            {
                int baseIdx = mb.v.Count;
                for (int i = 0; i <= segX; i++)
                {
                    float fx = i / (float)segX;
                    float x = (fx - 0.5f) * width;
                    for (int j = 0; j <= segY; j++)
                    {
                        float fy = j / (float)segY;
                        float y = fy * height;
                        float amp = foldAmp * (1f - 0.35f * fy); // wider folds toward the hem
                        float ph = fx * folds * Mathf.PI * 2f;
                        float z = amp * Mathf.Sin(ph);
                        float dz = amp * Mathf.Cos(ph) * folds * Mathf.PI * 2f / width;
                        Vector3 nn = new Vector3(-dz, 0f, 1f).normalized;
                        if (layer == 1) { z -= thickness; nn = -nn; }
                        mb.Add(new Vector3(x, y, z), nn, new Vector2(fx * tileU, fy * tileV));
                    }
                }
                for (int i = 0; i < segX; i++)
                    for (int j = 0; j < segY; j++)
                        mb.Quad(baseIdx + i * (segY + 1) + j, baseIdx + i * (segY + 1) + j + 1, baseIdx + (i + 1) * (segY + 1) + j, baseIdx + (i + 1) * (segY + 1) + j + 1);
            }
            var m = mb.ToMesh(name);
            m.MarkDynamic();
            return m;
        }

        // ------------------------------------------------------------------ combine
        /// <summary>Merge meshes (each transformed by its matrix) into one mesh with a single submesh.</summary>
        public static Mesh Combine(IList<Mesh> meshes, IList<Matrix4x4> xforms, string name = "Combined")
        {
            var ci = new CombineInstance[meshes.Count];
            int verts = 0;
            for (int i = 0; i < meshes.Count; i++)
            {
                ci[i].mesh = meshes[i];
                ci[i].transform = xforms[i];
                ci[i].subMeshIndex = 0;
                verts += meshes[i].vertexCount;
            }
            var m = new Mesh();
            m.name = name;
            if (verts > 65000) m.indexFormat = IndexFormat.UInt32;
            m.CombineMeshes(ci, true, true);
            m.RecalculateBounds();
            return m;
        }
    }
}
