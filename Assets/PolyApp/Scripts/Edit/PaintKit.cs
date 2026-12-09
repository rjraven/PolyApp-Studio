// [paint] Texture clean-up engine — a native Unity port of the Polybox Paint Kit (Polybox Studio 09c_paintkit.js), same
// behaviour: brush (size in screen pixels, strength, "smart" = only colours near the stroke's first colour, "keep shading" =
// keep the light / dark of what is painted over), eraser (back to the original texel), pick colour, smart fill (spreads over
// connected triangles of a similar colour), point-by-point lasso (paint / erase / hide / unhide everything visible inside),
// tile undo / redo (64 x 64), GLB export with the edited PNGs embedded (hidden texels = alpha 0 -> material alphaMode MASK).
// Texture painting only: rig, poses, motions and face frames are never touched.
// PaintStudio.cs is the UI (left panel + view) and owns the camera; this file has no UI.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace PolyApp
{
    public class PaintKit
    {
        public const int TILE = 64;
        public const int Layer = 29; // the studio's own layer (main camera never draws it)

        public class PTex
        {
            public int img; public string name; public int w, h;
            public Color32[] data, orig;
            public Texture2D gpu;
            public bool dirty;
        }
        public class Part
        {
            public PTex T;                       // null = no base colour texture (shown, not paintable)
            public Vector3[] P;                  // world positions (baked, studio space)
            public Vector2[] UV;                 // Unity uv (v already flipped by the loader: row 0 = bottom)
            public int[] I;                      // triangles
            public int m;                        // triangle count
            public int[] adj;                    // 3 per triangle: neighbour across each edge (-1 none)
            public Dictionary<long, List<int>> grid = new Dictionary<long, List<int>>();
            public float cell = 0.03f, maxR;
            public GameObject go; public Mesh mesh; public MeshCollider col; public MeshRenderer mr;
            public int gltfMaterial = -1;
            public Material flat, lit;
            public int sub = -1;                 // [rbx shape] sub-mesh of the Roblox body mesh this part shows (-1 = not reshapeable)
            public Color baseCol = Color.white;  // [rbx shape] material colour before any tint
        }
        // [rbx shape] Roblox characters only: the rest mesh split into pieces (null for every other character) + the unshaped view positions
        public RbxRig rbx; Vector3[] skinP0; Vector3 skinOrigin;

        public readonly List<Part> parts = new List<Part>();
        public readonly Dictionary<int, PTex> texByImage = new Dictionary<int, PTex>();
        public GameObject root;
        public Bounds bounds;
        public string key, sourcePath; public bool fromOverride;
        byte[] srcGlb; Dictionary<string, object> gJson;
        readonly Dictionary<Collider, Part> byCollider = new Dictionary<Collider, Part>();

        // ---------------------------------------------------------------- settings (same names / defaults as the Paint Kit)
        public Color32 color = new Color32(200, 80, 122, 255);
        public float size = 22, strength = 0.7f, tolerance = 24;
        public bool smart = true, shade = true, lassoSeed = false;
        public string lassoAction = "paint"; // paint | erase | hide | unhide

        // ---------------------------------------------------------------- load
        public static string OverridePath(string key) => Path.Combine(PolyPaths.UserRoot, "Characters", key, "model.glb");
        public static string OriginalPath(string key) => Path.Combine(PolyPaths.Character(key), "model.glb");

        public static PaintKit Open(string key, Vector3 origin)
        {
            var k = new PaintKit { key = key };
            string ov = OverridePath(key);
            k.fromOverride = File.Exists(ov);
            k.sourcePath = k.fromOverride ? ov : OriginalPath(key);
            k.srcGlb = File.ReadAllBytes(k.sourcePath);
            k.Build(origin);
            return k;
        }

        void Build(Vector3 origin)
        {
            ParseGlb(srcGlb, out gJson, out _);
            root = new GameObject("PaintStudio_" + key);
            root.transform.position = origin;
            var tmp = new GameObject("tmp");
            GlbModel model = null;
            try
            {
                model = GlbLoader.Load(srcGlb, Path.GetDirectoryName(sourcePath), tmp.transform, "Model");
                // material -> image (base colour) from the glTF json
                var mats = gJson.L("materials"); var texs = gJson.L("textures");
                int MatImage(int mi)
                {
                    if (mats == null || mi < 0 || mi >= mats.Count) return -1;
                    var bt = (mats[mi] as Dictionary<string, object>)?.O("pbrMetallicRoughness")?.O("baseColorTexture");
                    if (bt == null || texs == null) return -1;
                    int ti = bt.I("index", -1); if (ti < 0 || ti >= texs.Count) return -1;
                    var td = texs[ti] as Dictionary<string, object>; return td != null && td.Has("source") ? td.I("source") : -1;
                }
                var bmin = new Vector3(1e9f, 1e9f, 1e9f); var bmax = -bmin;
                var baked = new List<(Vector3[] pos, Vector2[] uv, int[] tris, int mat, Color col)>();
                var bakedSub = new List<int>();   // [rbx shape]
                SkinnedMeshRenderer rbxSmr = RbxShape.IsRoblox(key) && model.skinned.Count > 0 ? model.skinned[0] : null;
                if (rbxSmr != null) rbx = RbxRig.Build(rbxSmr, model);
                foreach (var r in model.renderers)
                {
                    Mesh src; Matrix4x4 m;
                    if (r is SkinnedMeshRenderer smr)
                    {
                        src = new Mesh(); src.indexFormat = IndexFormat.UInt32; smr.BakeMesh(src, true);
                        m = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
                    }
                    else
                    {
                        var mf = r.GetComponent<MeshFilter>(); if (mf == null || mf.sharedMesh == null) continue;
                        src = mf.sharedMesh; m = r.transform.localToWorldMatrix;
                    }
                    var v = src.vertices; var uv = src.uv; if (uv == null || uv.Length != v.Length) uv = new Vector2[v.Length];
                    var w = new Vector3[v.Length];
                    for (int i = 0; i < v.Length; i++) { w[i] = m.MultiplyPoint3x4(v[i]); bmin = Vector3.Min(bmin, w[i]); bmax = Vector3.Max(bmax, w[i]); }
                    var sm = r.sharedMaterials;
                    for (int s = 0; s < src.subMeshCount; s++)
                    {
                        var mat = s < sm.Length ? sm[s] : null;
                        int gi = mat != null && model.materials != null ? Array.IndexOf(model.materials, mat) : -1;
                        Color col = mat != null && mat.HasProperty("_BaseColor") ? mat.GetColor("_BaseColor") : Color.white;
                        baked.Add((w, uv, src.GetTriangles(s), gi, col));
                        bakedSub.Add(rbx != null && r == rbxSmr ? s : -1);
                    }
                    if (r is SkinnedMeshRenderer) UnityEngine.Object.Destroy(src);
                }
                bounds = new Bounds((bmin + bmax) * 0.5f, bmax - bmin);
                // center the model on the studio origin (feet on y = origin.y)
                Vector3 shift = origin - new Vector3(bounds.center.x, bmin.y, bounds.center.z);
                bounds.center += shift;
                var imgs = gJson.L("images");
                int bi = 0; skinOrigin = origin;
                foreach (var b in baked)
                {
                    var p = new Part { gltfMaterial = b.mat, sub = bakedSub[bi++] };
                    p.P = new Vector3[b.pos.Length]; for (int i = 0; i < p.P.Length; i++) p.P[i] = b.pos[i] + shift;
                    if (p.sub >= 0 && skinP0 == null) { if (p.P.Length == rbx.rest.Length) skinP0 = (Vector3[])p.P.Clone(); else { rbx = null; p.sub = -1; } }
                    if (rbx == null) p.sub = -1;
                    p.UV = b.uv; p.I = b.tris; p.m = b.tris.Length / 3;
                    int img = MatImage(b.mat);
                    if (img >= 0 && imgs != null && img < imgs.Count) p.T = GetTex(img, imgs);
                    BuildPart(p, b.col);
                    parts.Add(p);
                }
            }
            finally { if (model != null) model.DestroyAssets(); UnityEngine.Object.Destroy(tmp); }
        }

        PTex GetTex(int img, List<object> imgs)
        {
            if (texByImage.TryGetValue(img, out var t)) return t;
            var bytes = ImageBytes(gJson, srcGlb, img, Path.GetDirectoryName(sourcePath));
            if (bytes == null) return null;
            var dec = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            if (!dec.LoadImage(bytes, false)) { UnityEngine.Object.Destroy(dec); return null; }
            t = new PTex { img = img, name = (imgs[img] as Dictionary<string, object>)?.S("name") ?? ("image" + img), w = dec.width, h = dec.height };
            t.data = dec.GetPixels32(); t.orig = (Color32[])t.data.Clone();
            UnityEngine.Object.Destroy(dec);
            t.gpu = new Texture2D(t.w, t.h, TextureFormat.RGBA32, false, false) { name = "paint_" + t.name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Repeat };
            t.gpu.SetPixels32(t.data); t.gpu.Apply(false);
            texByImage[img] = t;
            return t;
        }

        void BuildPart(Part p, Color col)
        {
            p.go = new GameObject("part"); p.go.layer = Layer; p.go.transform.SetParent(root.transform, false);
            p.go.transform.position = Vector3.zero; // vertices are already in studio (world) space
            p.go.transform.SetParent(root.transform, true);
            p.mesh = new Mesh { indexFormat = IndexFormat.UInt32 };
            var local = new Vector3[p.P.Length]; var inv = p.go.transform.worldToLocalMatrix;
            for (int i = 0; i < local.Length; i++) local[i] = inv.MultiplyPoint3x4(p.P[i]);
            p.mesh.vertices = local; p.mesh.uv = p.UV; p.mesh.triangles = p.I; p.mesh.RecalculateNormals(); p.mesh.RecalculateBounds();
            p.go.AddComponent<MeshFilter>().sharedMesh = p.mesh;
            p.mr = p.go.AddComponent<MeshRenderer>(); p.mr.shadowCastingMode = ShadowCastingMode.Off; p.mr.receiveShadows = false;
            p.col = p.go.AddComponent<MeshCollider>(); p.col.sharedMesh = p.mesh; byCollider[p.col] = p;
            // materials: flat (exact texture colours, default) and lit
            var unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Texture");
            p.flat = new Material(unlit) { name = "paint_flat" };
            if (p.T != null) { p.flat.SetTexture("_BaseMap", p.T.gpu); if (p.flat.HasProperty("_MainTex")) p.flat.SetTexture("_MainTex", p.T.gpu); }
            p.flat.SetColor("_BaseColor", col); p.baseCol = col;
            p.flat.SetFloat("_AlphaClip", 1); p.flat.SetFloat("_Cutoff", 0.5f); p.flat.EnableKeyword("_ALPHATEST_ON"); p.flat.SetFloat("_Cull", 0);
            p.lit = GlbLoader.CreateLit("paint_lit", p.T != null ? p.T.gpu : null, col, 0f, 0.25f, "MASK", 0.5f, true);
            p.mr.sharedMaterial = p.flat;
            // adjacency (shared index pairs) + spatial grid
            p.adj = new int[p.m * 3]; for (int i = 0; i < p.adj.Length; i++) p.adj[i] = -1;
            var edge = new Dictionary<long, int>();
            float edgeSum = 0;
            for (int t = 0; t < p.m; t++)
                for (int k = 0; k < 3; k++)
                {
                    int a = p.I[3 * t + k], b = p.I[3 * t + (k + 1) % 3];
                    edgeSum += Vector3.Distance(p.P[a], p.P[b]);
                    long ek = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                    if (edge.TryGetValue(ek, out int o)) { int ot = o / 3, ok = o % 3; p.adj[3 * t + k] = ot; p.adj[3 * ot + ok] = t; edge.Remove(ek); }
                    else edge[ek] = 3 * t + k;
                }
            p.cell = Mathf.Max(0.01f, p.m > 0 ? edgeSum / (3 * p.m) * 2f : 0.03f);
            BuildGrid(p);
        }

        /// <summary>The part's triangle grid (painting looks triangles up by place); rebuilt when the part is reshaped.</summary>
        static void BuildGrid(Part p)
        {
            p.grid.Clear(); p.maxR = 0f;
            for (int t = 0; t < p.m; t++)
            {
                Vector3 a = p.P[p.I[3 * t]], b = p.P[p.I[3 * t + 1]], c = p.P[p.I[3 * t + 2]], ctr = (a + b + c) / 3f;
                p.maxR = Mathf.Max(p.maxR, Mathf.Max((a - ctr).magnitude, Mathf.Max((b - ctr).magnitude, (c - ctr).magnitude)));
                long gk = Cell(p, ctr);
                if (!p.grid.TryGetValue(gk, out var l)) p.grid[gk] = l = new List<int>();
                l.Add(t);
            }
        }

        static long Cell(Part p, Vector3 v) => CellKey(Mathf.FloorToInt(v.x / p.cell), Mathf.FloorToInt(v.y / p.cell), Mathf.FloorToInt(v.z / p.cell));
        static long CellKey(int x, int y, int z) => ((long)(x & 0x1FFFFF) << 42) | ((long)(y & 0x1FFFFF) << 21) | (long)(z & 0x1FFFFF);

        public void SetLit(bool lit) { foreach (var p in parts) p.mr.sharedMaterial = lit ? p.lit : p.flat; }

        // ---------------------------------------------------------------- [rbx shape] live preview of a reshaped Roblox character
        /// <summary>Show the reshaped mesh (RbxRig.Compute result). final = also refresh picking (colliders + paint grid): slow, so
        /// only when a slider / stroke is released.</summary>
        public void Reshape(Vector3[] pos, Vector3[] nrm, bool final, float scale = 1f, float dMinY = 0f)
        {
            if (rbx == null || skinP0 == null || pos == null || pos.Length != skinP0.Length) return;
            var P = new Vector3[pos.Length]; var rest = rbx.rest;
            var bmin = new Vector3(1e9f, 1e9f, 1e9f); var bmax = -bmin;
            // feet stay on the studio floor (dMinY = how far the lowest point moved), "Height" scales the whole figure from there
            Vector3 O = skinOrigin, down = new Vector3(0f, dMinY, 0f);
            for (int i = 0; i < P.Length; i++) P[i] = O + (skinP0[i] + (pos[i] - rest[i]) - down - O) * scale;
            foreach (var p in parts)
            {
                if (p.sub < 0) continue;
                p.P = P; p.mesh.vertices = P;   // part objects sit on the world origin (BuildPart): local = world
                if (nrm != null && nrm.Length == P.Length) p.mesh.normals = nrm;
                p.mesh.RecalculateBounds();
                if (!final) continue;
                p.col.sharedMesh = null; p.col.sharedMesh = p.mesh; BuildGrid(p);
                if (p.go.activeSelf) foreach (int v in p.I) { bmin = Vector3.Min(bmin, P[v]); bmax = Vector3.Max(bmax, P[v]); }
            }
            if (final && bmax.x >= bmin.x) bounds = new Bounds((bmin + bmax) * 0.5f, bmax - bmin);
        }

        /// <summary>Show / hide one piece and tint it (preview only).</summary>
        public void SetPiece(int sub, bool visible, Color tint)
        {
            foreach (var p in parts)
            {
                if (p.sub != sub) continue;
                if (p.go.activeSelf != visible) p.go.SetActive(visible);
                var c = new Color(p.baseCol.r * tint.r, p.baseCol.g * tint.g, p.baseCol.b * tint.b, p.baseCol.a);
                foreach (var m in new[] { p.flat, p.lit }) if (m) { if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c); if (m.HasProperty("_Color")) m.SetColor("_Color", c); }
            }
        }

        public void Dispose()
        {
            foreach (var p in parts) { if (p.mesh) UnityEngine.Object.Destroy(p.mesh); if (p.flat) UnityEngine.Object.Destroy(p.flat); if (p.lit) UnityEngine.Object.Destroy(p.lit); }
            foreach (var t in texByImage.Values) if (t.gpu) UnityEngine.Object.Destroy(t.gpu);
            if (root) UnityEngine.Object.Destroy(root);
            parts.Clear(); texByImage.Clear(); byCollider.Clear();
        }

        // ---------------------------------------------------------------- picking
        public struct Hit { public Part p; public int tri; public Vector3 pos; public int ti; public int tx, ty; public Vector3 bary; }

        /// <summary>First surface under the ray that is not hidden (alpha < 128 texels are see-through, like the Paint Kit).</summary>
        public bool Pick(Ray ray, out Hit h)
        {
            h = default;
            var hits = Physics.RaycastAll(ray, 100f, 1 << Layer, QueryTriggerInteraction.Ignore);
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            foreach (var rh in hits)
            {
                if (!byCollider.TryGetValue(rh.collider, out var p)) continue;
                var x = new Hit { p = p, tri = rh.triangleIndex, pos = rh.point, ti = -1, bary = rh.barycentricCoordinate };
                if (p.T != null)
                {
                    var uv = rh.textureCoord;
                    int tx = Mathf.Clamp(Mathf.FloorToInt(Frac(uv.x) * p.T.w), 0, p.T.w - 1), ty = Mathf.Clamp(Mathf.FloorToInt(Frac(uv.y) * p.T.h), 0, p.T.h - 1);
                    x.tx = tx; x.ty = ty; x.ti = ty * p.T.w + tx;
                    if (p.T.data[x.ti].a < 128) continue; // hidden: look through it
                }
                h = x; return true;
            }
            return false;
        }
        static float Frac(float v) { float f = v - Mathf.Floor(v); return v == 1f ? 1f - 1e-6f : f; }

        // ---------------------------------------------------------------- texel walk (port of forTexels: ~0.8 texel dilation)
        delegate void TexelFn(int i, Vector3 w, int x, int y);
        void ForTexels(Part p, int tri, TexelFn fn)
        {
            var T = p.T; if (T == null) return;
            int a = p.I[3 * tri], b = p.I[3 * tri + 1], c = p.I[3 * tri + 2];
            float ax = p.UV[a].x * T.w, ay = p.UV[a].y * T.h, bx = p.UV[b].x * T.w, by = p.UV[b].y * T.h, cx = p.UV[c].x * T.w, cy = p.UV[c].y * T.h;
            float d = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy); if (Mathf.Abs(d) < 1e-9f) return;
            int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(ax, Mathf.Min(bx, cx)) - 1)), x1 = Mathf.Min(T.w - 1, Mathf.CeilToInt(Mathf.Max(ax, Mathf.Max(bx, cx)) + 1));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(ay, Mathf.Min(by, cy)) - 1)), y1 = Mathf.Min(T.h - 1, Mathf.CeilToInt(Mathf.Max(ay, Mathf.Max(by, cy)) + 1));
            float la = Mathf.Sqrt((bx - cx) * (bx - cx) + (by - cy) * (by - cy)), lb = Mathf.Sqrt((cx - ax) * (cx - ax) + (cy - ay) * (cy - ay)), lc = Mathf.Sqrt((ax - bx) * (ax - bx) + (ay - by) * (ay - by));
            float area = Mathf.Abs(d) / 2;
            float ea = -0.8f * la / (2 * area), eb = -0.8f * lb / (2 * area), ec = -0.8f * lc / (2 * area);
            Vector3 A = p.P[a], B = p.P[b], C = p.P[c];
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float px = x + 0.5f, py = y + 0.5f;
                    float w1 = ((by - cy) * (px - cx) + (cx - bx) * (py - cy)) / d, w2 = ((cy - ay) * (px - cx) + (ax - cx) * (py - cy)) / d, w3 = 1 - w1 - w2;
                    if (w1 < ea || w2 < eb || w3 < ec) continue;
                    fn(y * T.w + x, A * w1 + B * w2 + C * w3, x, y);
                }
        }

        // ---------------------------------------------------------------- edits: tile undo / redo
        class Op { public readonly Dictionary<(PTex, int, int), Color32[]> tiles = new Dictionary<(PTex, int, int), Color32[]>(); }
        readonly List<Op> undo = new List<Op>(), redo = new List<Op>();
        Op op;
        public int EditStamp { get; private set; }
        public bool CanUndo => undo.Count > 0; public bool CanRedo => redo.Count > 0;

        void Begin() { op = new Op(); }
        void Touch(PTex T, int x, int y)
        {
            int tx = x / TILE, ty = y / TILE; var k = (T, tx, ty);
            if (op.tiles.ContainsKey(k)) return; op.tiles[k] = TileGet(T, tx, ty);
        }
        static Color32[] TileGet(PTex T, int tx, int ty)
        {
            int w = Mathf.Min(TILE, T.w - tx * TILE), h = Mathf.Min(TILE, T.h - ty * TILE); var o = new Color32[w * h];
            for (int r = 0; r < h; r++) Array.Copy(T.data, (ty * TILE + r) * T.w + tx * TILE, o, r * w, w);
            return o;
        }
        static void TileSet(PTex T, int tx, int ty, Color32[] d)
        {
            int w = Mathf.Min(TILE, T.w - tx * TILE), h = Mathf.Min(TILE, T.h - ty * TILE);
            for (int r = 0; r < h; r++) Array.Copy(d, r * w, T.data, (ty * TILE + r) * T.w + tx * TILE, w);
            T.dirty = true;
        }
        void End()
        {
            if (op != null && op.tiles.Count > 0)
            {
                undo.Add(op); redo.Clear();
                int n = 0; foreach (var o in undo) n += o.tiles.Count;
                while (undo.Count > 1 && n > 6000) { n -= undo[0].tiles.Count; undo.RemoveAt(0); }
                EditStamp++;
            }
            op = null;
        }
        Op Swap(Op o)
        {
            var back = new Op();
            foreach (var kv in o.tiles) { back.tiles[kv.Key] = TileGet(kv.Key.Item1, kv.Key.Item2, kv.Key.Item3); TileSet(kv.Key.Item1, kv.Key.Item2, kv.Key.Item3, kv.Value); }
            EditStamp++; return back;
        }
        public void Undo() { if (undo.Count == 0) return; var o = undo[undo.Count - 1]; undo.RemoveAt(undo.Count - 1); redo.Add(Swap(o)); }
        public void Redo() { if (redo.Count == 0) return; var o = redo[redo.Count - 1]; redo.RemoveAt(redo.Count - 1); undo.Add(Swap(o)); }

        void SetPx(PTex T, int i, int x, int y, byte r, byte g, byte b, int a = -1)
        {
            Touch(T, x, y); var c = T.data[i]; c.r = r; c.g = g; c.b = b; if (a >= 0) c.a = (byte)a; T.data[i] = c; T.dirty = true;
        }

        public bool IsEdited()
        {
            foreach (var T in texByImage.Values) { var a = T.data; var b = T.orig; for (int i = 0; i < a.Length; i++) if (a[i].r != b[i].r || a[i].g != b[i].g || a[i].b != b[i].b || a[i].a != b[i].a) return true; }
            return false;
        }

        /// <summary>Uploads edited textures (call once per frame).</summary>
        public void Upload() { foreach (var T in texByImage.Values) if (T.dirty) { T.dirty = false; T.gpu.SetPixels32(T.data); T.gpu.Apply(false); } }

        // ---------------------------------------------------------------- colour helpers
        static float Lum(Color32 c) => 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;
        static bool Near(Color32 c, Color32 s, float tol) { int dr = c.r - s.r, dg = c.g - s.g, db = c.b - s.b; return dr * dr + dg * dg + db * db <= tol * tol * 3; }
        Color32 ShadeTo(Color32 cur, Color32? refc)
        {
            if (!shade || refc == null) return color;
            float k = Mathf.Clamp((Lum(cur) + 4) / (Lum(refc.Value) + 4), 0.2f, 1.8f);
            return new Color32((byte)Mathf.Min(255, color.r * k), (byte)Mathf.Min(255, color.g * k), (byte)Mathf.Min(255, color.b * k), 255);
        }

        // ---------------------------------------------------------------- tools
        public Color32? PickColor(Hit h) => h.p != null && h.p.T != null && h.ti >= 0 ? h.p.T.data[h.ti] : (Color32?)null;

        Color32? strokeSeed; HashSet<int> strokeDone; PTex strokeTex;
        public void BeginStroke(Hit h) { Begin(); strokeSeed = PickColor(h); strokeDone = new HashSet<int>(); strokeTex = h.p?.T; }
        public void EndStroke() { End(); strokeSeed = null; strokeDone = null; strokeTex = null; }

        /// <summary>One brush stamp at h; worldR = brush radius in metres (from the on-screen size).</summary>
        public void Stamp(Hit h, float worldR, bool erase)
        {
            var p = h.p; if (p == null || p.T == null || strokeDone == null) return;
            if (strokeTex != p.T) { strokeDone.Clear(); strokeTex = p.T; }
            var T = p.T; float r2 = worldR * worldR, reach = worldR + p.maxR;
            int cx0 = Mathf.FloorToInt((h.pos.x - reach) / p.cell), cx1 = Mathf.FloorToInt((h.pos.x + reach) / p.cell);
            int cy0 = Mathf.FloorToInt((h.pos.y - reach) / p.cell), cy1 = Mathf.FloorToInt((h.pos.y + reach) / p.cell);
            int cz0 = Mathf.FloorToInt((h.pos.z - reach) / p.cell), cz1 = Mathf.FloorToInt((h.pos.z + reach) / p.cell);
            var seed = strokeSeed;
            for (int gx = cx0; gx <= cx1; gx++) for (int gy = cy0; gy <= cy1; gy++) for (int gz = cz0; gz <= cz1; gz++)
            {
                if (!p.grid.TryGetValue(CellKey(gx, gy, gz), out var l)) continue;
                foreach (int t in l)
                    ForTexels(p, t, (i, w, x, y) =>
                    {
                        float d2 = (w - h.pos).sqrMagnitude; if (d2 > r2) return;
                        if (strokeDone.Contains(i)) return;
                        if (smart && seed != null && !erase && !Near(T.data[i], seed.Value, tolerance)) return;
                        float fall = 1 - Mathf.Sqrt(d2) / worldR, a = Mathf.Min(1, strength * (0.35f + 0.65f * fall)); if (a < 0.03f) return;
                        strokeDone.Add(i);
                        var cur = T.data[i];
                        if (erase) { var o = T.orig[i]; SetPx(T, i, x, y, L(cur.r, o.r, a), L(cur.g, o.g, a), L(cur.b, o.b, a), o.a); }
                        else { var c = ShadeTo(cur, seed); SetPx(T, i, x, y, L(cur.r, c.r, a), L(cur.g, c.g, a), L(cur.b, c.b, a)); }
                    });
            }
        }
        static byte L(byte a, byte b, float t) => (byte)Mathf.Clamp(Mathf.RoundToInt(a + (b - a) * t), 0, 255);

        /// <summary>Smart fill: connected triangles of a similar colour (centroid texel), then their texels.</summary>
        public int Fill(Hit h)
        {
            var p = h.p; if (p == null || p.T == null || h.ti < 0) return 0;
            var T = p.T; var seed = T.data[h.ti];
            Color32 TriCol(int t)
            {
                float u = (p.UV[p.I[3 * t]].x + p.UV[p.I[3 * t + 1]].x + p.UV[p.I[3 * t + 2]].x) / 3f, v = (p.UV[p.I[3 * t]].y + p.UV[p.I[3 * t + 1]].y + p.UV[p.I[3 * t + 2]].y) / 3f;
                int x = Mathf.Clamp(Mathf.FloorToInt(Frac(u) * T.w), 0, T.w - 1), y = Mathf.Clamp(Mathf.FloorToInt(Frac(v) * T.h), 0, T.h - 1);
                return T.data[y * T.w + x];
            }
            var sel = new bool[p.m]; var q = new Stack<int>(); sel[h.tri] = true; q.Push(h.tri); int n = 0;
            while (q.Count > 0)
            {
                int t = q.Pop(); n++;
                for (int k = 0; k < 3; k++) { int o = p.adj[3 * t + k]; if (o < 0 || sel[o]) continue; if (!Near(TriCol(o), seed, tolerance * 1.2f)) continue; sel[o] = true; q.Push(o); }
            }
            Begin();
            for (int t = 0; t < p.m; t++)
                if (sel[t]) ForTexels(p, t, (i, w, x, y) => { if (!smart || Near(T.data[i], seed, tolerance)) { var c = ShadeTo(T.data[i], seed); SetPx(T, i, x, y, c.r, c.g, c.b); } });
            End(); return n;
        }

        /// <summary>Lasso: every texel inside the screen polygon (camera pixel coords, y up) on a triangle seen by the camera.
        /// Visibility = triangles hit by rays through the polygon (every `step` px) and their neighbours.</summary>
        public int Lasso(Camera cam, List<Vector2> poly, Color32? seedColor)
        {
            if (poly.Count < 3) return 0;
            float bx0 = 1e9f, by0 = 1e9f, bx1 = -1e9f, by1 = -1e9f;
            foreach (var v in poly) { bx0 = Mathf.Min(bx0, v.x); by0 = Mathf.Min(by0, v.y); bx1 = Mathf.Max(bx1, v.x); by1 = Mathf.Max(by1, v.y); }
            bool needVis = lassoAction != "unhide";
            var vis = new Dictionary<Part, HashSet<int>>();
            if (needVis)
            {
                float step = Mathf.Max(1.5f, Mathf.Sqrt((bx1 - bx0) * (by1 - by0) / 60000f));
                for (float y = by0; y <= by1; y += step)
                    for (float x = bx0; x <= bx1; x += step)
                    {
                        if (!InPoly(x, y, poly)) continue;
                        if (!Pick(cam.ScreenPointToRay(new Vector3(x, y, 0)), out var h)) continue;
                        if (!vis.TryGetValue(h.p, out var s)) vis[h.p] = s = new HashSet<int>();
                        if (s.Add(h.tri)) for (int k = 0; k < 3; k++) { int o = h.p.adj[3 * h.tri + k]; if (o >= 0) s.Add(o); }
                    }
            }
            int count = 0; Begin();
            foreach (var p in parts)
            {
                if (p.T == null) continue; var T = p.T;
                HashSet<int> vs = null; if (needVis && !vis.TryGetValue(p, out vs)) continue;
                for (int t = 0; t < p.m; t++)
                {
                    if (vs != null && !vs.Contains(t)) continue;
                    float x0 = 1e9f, y0 = 1e9f, x1 = -1e9f, y1 = -1e9f; bool behind = false;
                    for (int k = 0; k < 3; k++) { var s = cam.WorldToScreenPoint(p.P[p.I[3 * t + k]]); if (s.z <= 0) behind = true; x0 = Mathf.Min(x0, s.x); y0 = Mathf.Min(y0, s.y); x1 = Mathf.Max(x1, s.x); y1 = Mathf.Max(y1, s.y); }
                    if (behind || x1 < bx0 || x0 > bx1 || y1 < by0 || y0 > by1) continue;
                    ForTexels(p, t, (i, w, x, y) =>
                    {
                        var s = cam.WorldToScreenPoint(w); if (!InPoly(s.x, s.y, poly)) return;
                        var cur = T.data[i];
                        if (seedColor != null && lassoAction == "paint" && !Near(cur, seedColor.Value, tolerance)) return;
                        count++;
                        switch (lassoAction)
                        {
                            case "erase": { var o = T.orig[i]; SetPx(T, i, x, y, o.r, o.g, o.b, o.a); break; }
                            case "hide": SetPx(T, i, x, y, cur.r, cur.g, cur.b, 0); break;
                            case "unhide": if (cur.a < 255) SetPx(T, i, x, y, cur.r, cur.g, cur.b, 255); break;
                            default: { var c = shade ? ShadeTo(cur, seedColor ?? cur) : color; SetPx(T, i, x, y, c.r, c.g, c.b); break; }
                        }
                    });
                }
            }
            End(); return count;
        }

        public static bool InPoly(float x, float y, List<Vector2> pts)
        {
            bool c = false;
            for (int i = 0, j = pts.Count - 1; i < pts.Count; j = i++)
            {
                var a = pts[i]; var b = pts[j];
                if ((a.y > y) != (b.y > y) && x < (b.x - a.x) * (y - a.y) / (b.y - a.y) + a.x) c = !c;
            }
            return c;
        }

        /// <summary>Everything back to the original texture (one undo step).</summary>
        public void ResetAll()
        {
            Begin();
            foreach (var T in texByImage.Values)
                for (int i = 0; i < T.data.Length; i++)
                {
                    var a = T.data[i]; var o = T.orig[i];
                    if (a.r != o.r || a.g != o.g || a.b != o.b || a.a != o.a) { int x = i % T.w, y = i / T.w; SetPx(T, i, x, y, o.r, o.g, o.b, o.a); }
                }
            End();
        }

        // ---------------------------------------------------------------- GLB read / write
        public static void ParseGlb(byte[] data, out Dictionary<string, object> json, out byte[] bin)
        {
            json = null; bin = null;
            if (data == null || data.Length < 20 || BitConverter.ToUInt32(data, 0) != 0x46546C67u) throw new Exception("Not a GLB file");
            int total = Math.Min((int)BitConverter.ToUInt32(data, 8), data.Length), p = 12;
            while (p + 8 <= total)
            {
                int len = (int)BitConverter.ToUInt32(data, p); uint type = BitConverter.ToUInt32(data, p + 4); p += 8;
                if (type == 0x4E4F534Au) json = Json.Parse(Encoding.UTF8.GetString(data, p, len)) as Dictionary<string, object>;
                else if (type == 0x004E4942u) { bin = new byte[len]; Buffer.BlockCopy(data, p, bin, 0, len); }
                p += (len + 3) & ~3;
            }
            if (json == null) throw new Exception("GLB has no JSON chunk");
        }

        static byte[] ImageBytes(Dictionary<string, object> json, byte[] glb, int img, string baseDir)
        {
            ParseGlb(glb, out _, out var bin);
            var im = json.L("images")[img] as Dictionary<string, object>;
            if (im.Has("bufferView"))
            {
                var bv = json.L("bufferViews")[im.I("bufferView")] as Dictionary<string, object>;
                int off = bv.I("byteOffset"), len = bv.I("byteLength"); var o = new byte[len]; Buffer.BlockCopy(bin, off, o, 0, len); return o;
            }
            string uri = im.S("uri"); if (uri == null) return null;
            if (uri.StartsWith("data:", StringComparison.Ordinal)) return Convert.FromBase64String(uri.Substring(uri.IndexOf(',') + 1));
            var f = Path.Combine(baseDir ?? "", Uri.UnescapeDataString(uri)); return File.Exists(f) ? File.ReadAllBytes(f) : null;
        }

        /// <summary>The source model with every edited texture replaced by a PNG (embedded); hidden texels -> MASK.</summary>
        public byte[] ExportGlb()
        {
            ParseGlb(srcGlb, out var json, out var bin);
            var bvs = json.L("bufferViews") ?? new List<object>(); json["bufferViews"] = bvs;
            var views = new List<byte[]>();
            foreach (var o in bvs) { var bv = o as Dictionary<string, object>; int off = bv.I("byteOffset"), len = bv.I("byteLength"); var b = new byte[len]; if (bin != null) Buffer.BlockCopy(bin, off, b, 0, len); views.Add(b); }
            var imgs = json.L("images");
            foreach (var T in texByImage.Values)
            {
                bool changed = false;
                for (int i = 0; i < T.data.Length && !changed; i++) { var a = T.data[i]; var b = T.orig[i]; if (a.r != b.r || a.g != b.g || a.b != b.b || a.a != b.a) changed = true; }
                if (!changed) continue;
                T.gpu.SetPixels32(T.data); T.gpu.Apply(false);
                var png = T.gpu.EncodeToPNG();
                var im = imgs[T.img] as Dictionary<string, object>;
                if (im.Has("bufferView")) views[im.I("bufferView")] = png;
                else
                {
                    im.Remove("uri"); views.Add(png);
                    bvs.Add(new Dictionary<string, object> { { "buffer", 0.0 }, { "byteOffset", 0.0 }, { "byteLength", 0.0 } });
                    im["bufferView"] = (double)(bvs.Count - 1);
                }
                im["mimeType"] = "image/png";
                bool hidden = false; foreach (var c in T.data) if (c.a < 128) { hidden = true; break; }
                if (hidden)
                {
                    var texs = json.L("textures");
                    foreach (var mo in json.L("materials") ?? new List<object>())
                    {
                        var m = mo as Dictionary<string, object>;
                        var bt = m?.O("pbrMetallicRoughness")?.O("baseColorTexture"); if (bt == null || texs == null) continue;
                        var td = texs[bt.I("index")] as Dictionary<string, object>;
                        if (td != null && td.I("source", -1) == T.img && m.S("alphaMode") != "BLEND") { m["alphaMode"] = "MASK"; m["alphaCutoff"] = 0.5; }
                    }
                }
            }
            var asset = json.O("asset") ?? new Dictionary<string, object> { { "version", "2.0" } };
            var extras = asset.O("extras") ?? new Dictionary<string, object>();
            extras["polyapp_paint"] = new Dictionary<string, object> { { "version", 1.0 }, { "edited", DateTime.UtcNow.ToString("o") } };
            asset["extras"] = extras; json["asset"] = asset;
            // rebuild the binary chunk (4-byte aligned views)
            var ms = new MemoryStream();
            for (int i = 0; i < views.Count; i++)
            {
                while (ms.Length % 4 != 0) ms.WriteByte(0);
                var bv = bvs[i] as Dictionary<string, object>;
                bv["buffer"] = 0.0; bv["byteOffset"] = (double)ms.Length; bv["byteLength"] = (double)views[i].Length;
                ms.Write(views[i], 0, views[i].Length);
            }
            while (ms.Length % 4 != 0) ms.WriteByte(0);
            var newBin = ms.ToArray();
            var bufs = json.L("buffers") ?? new List<object>();
            if (bufs.Count == 0) bufs.Add(new Dictionary<string, object>());
            var b0 = bufs[0] as Dictionary<string, object>; b0.Remove("uri"); b0["byteLength"] = (double)newBin.Length;
            json["buffers"] = new List<object> { b0 };
            var js = Encoding.UTF8.GetBytes(Json.Write(json, false));
            int jsPad = (4 - js.Length % 4) % 4;
            var outS = new MemoryStream(); var bw = new BinaryWriter(outS);
            int total = 12 + 8 + js.Length + jsPad + 8 + newBin.Length;
            bw.Write(0x46546C67u); bw.Write(2u); bw.Write((uint)total);
            bw.Write((uint)(js.Length + jsPad)); bw.Write(0x4E4F534Au); bw.Write(js); for (int i = 0; i < jsPad; i++) bw.Write((byte)0x20);
            bw.Write((uint)newBin.Length); bw.Write(0x004E4942u); bw.Write(newBin);
            bw.Flush(); return outS.ToArray();
        }

        /// <summary>Writes the painted model as the character's override (Documents/PolyApp/Characters/key/model.glb);
        /// an older override is moved to backup/ first (never deleted). Returns the saved path.</summary>
        public string SaveOverride()
        {
            var glb = ExportGlb();
            ParseGlb(glb, out _, out _); // sanity: what we write must parse
            string path = OverridePath(key); Directory.CreateDirectory(Path.GetDirectoryName(path));
            if (File.Exists(path)) MoveToBackup(key);
            File.WriteAllBytes(path, glb);
            return path;
        }

        /// <summary>"Back to original": the override goes to backup/ (kept), the bundled model loads again.</summary>
        public static bool MoveToBackup(string key)
        {
            string path = OverridePath(key); if (!File.Exists(path)) return false;
            string dir = Path.Combine(Path.GetDirectoryName(path), "backup"); Directory.CreateDirectory(dir);
            File.Move(path, Path.Combine(dir, "model-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".glb"));
            return true;
        }
    }
}
