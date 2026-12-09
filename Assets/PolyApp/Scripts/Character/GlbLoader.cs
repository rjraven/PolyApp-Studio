// Minimal glTF 2.0 binary (.glb) loader: nodes, skinned / static meshes, PBR base color materials (URP Lit),
// embedded PNG/JPG textures and the first key of every rotation channel of every animation (used as static poses).
// Converts glTF (right-handed) to Unity (left-handed) by mirroring X:
//   positions/normals (x,y,z)->(-x,y,z), rotations (x,y,z,w)->(x,-y,-z,w), triangle winding reversed,
//   matrices M -> S*M*S with S = diag(-1,1,1,1), texture V flipped (uv.y -> 1-uv.y).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace PolyApp
{
    public class GlbModel
    {
        public GameObject root;                       // scene root ("Model"), all glTF scene nodes are its children
        public Transform[] nodes;                     // by glTF node index
        public string[] nodeNames;
        public readonly Dictionary<string, Transform> byName = new Dictionary<string, Transform>();
        public readonly List<Renderer> renderers = new List<Renderer>();
        public readonly List<SkinnedMeshRenderer> skinned = new List<SkinnedMeshRenderer>();
        public Material[] materials;                  // by glTF material index
        public string[] materialNames;
        public string[] materialAlphaModes;
        public readonly List<Texture2D> textures = new List<Texture2D>();
        public readonly List<Mesh> meshes = new List<Mesh>();
        /// <summary>animation name -> (node index -> first rotation key, Unity space).</summary>
        public readonly Dictionary<string, Dictionary<int, Quaternion>> poses = new Dictionary<string, Dictionary<int, Quaternion>>();
        public float minY = float.MaxValue, maxY = float.MinValue; // vertex Y range in model space (bind pose)
        // [glb world] KHR_lights_punctual lamps + node "extras" (only filled by GlbLoader.LoadWorld)
        public readonly List<GlbLamp> lamps = new List<GlbLamp>();
        public readonly Dictionary<string, Dictionary<string, object>> extras = new Dictionary<string, Dictionary<string, object>>();

        public Transform Find(string name) => name != null && byName.TryGetValue(name, out var t) ? t : null;

        public void DestroyAssets()
        {
            foreach (var m in meshes) if (m) UnityEngine.Object.Destroy(m);
            if (materials != null) foreach (var m in materials) if (m) UnityEngine.Object.Destroy(m);
            foreach (var t in textures) if (t) UnityEngine.Object.Destroy(t);
        }
    }

    /// <summary>[glb world] One Blender lamp from KHR_lights_punctual.</summary>
    public class GlbLamp { public Transform node; public string type; public Color color; public float intensity, range, inner, outer; }

    public static class GlbLoader
    {
        // [glb world] world mode: URP Lit materials with mipmapped, compressed textures, KHR_texture_transform, normal maps,
        // emission, lamps and shared meshes. Character loading is untouched (mode off).
        static bool worldMode;

        /// <summary>[glb world] Load a Blender world (static scenery): see worldMode.</summary>
        public static GlbModel LoadWorld(string path, Transform parent, string rootName = "World")
        {
            worldMode = true;
            try { return Load(path, parent, rootName); }
            finally { worldMode = false; }
        }

        class Ctx
        {
            public readonly HashSet<int> linearImages = new HashSet<int>();  // [glb world] normal maps
            public readonly Dictionary<object, (Mesh mesh, Material[] mats)> built = new Dictionary<object, (Mesh, Material[])>(); // [glb world]
            public readonly Dictionary<int, Vector2> mrAvg = new Dictionary<int, Vector2>(); // [glb world] image -> (metal, rough) average
            public Dictionary<string, object> g;
            public List<object> accessors, bufferViews, images, textures, samplers, materials;
            public byte[][] buffers;
            public string baseDir;
            public Texture2D[] imageTex;
        }

        public static GlbModel Load(string path, Transform parent, string rootName = "Model")
        {
            return Load(File.ReadAllBytes(path), Path.GetDirectoryName(path), parent, rootName);
        }

        public static GlbModel Load(byte[] data, string baseDir, Transform parent, string rootName = "Model")
        {
            if (data == null || data.Length < 20) throw new Exception("GLB: file too small");
            if (BitConverter.ToUInt32(data, 0) != 0x46546C67u) throw new Exception("GLB: bad magic");
            int total = Math.Min((int)BitConverter.ToUInt32(data, 8), data.Length);
            string json = null; byte[] bin = null;
            int p = 12;
            while (p + 8 <= total)
            {
                int len = (int)BitConverter.ToUInt32(data, p);
                uint type = BitConverter.ToUInt32(data, p + 4);
                p += 8;
                if (type == 0x4E4F534Au) json = Encoding.UTF8.GetString(data, p, len);
                else if (type == 0x004E4942u) { bin = new byte[len]; Buffer.BlockCopy(data, p, bin, 0, len); }
                p += (len + 3) & ~3;
            }
            if (json == null) throw new Exception("GLB: no JSON chunk");

            var c = new Ctx { baseDir = baseDir };
            c.g = Json.Parse(json) as Dictionary<string, object>;
            if (c.g == null) throw new Exception("GLB: bad JSON");
            c.accessors = c.g.L("accessors") ?? new List<object>();
            c.bufferViews = c.g.L("bufferViews") ?? new List<object>();
            c.images = c.g.L("images") ?? new List<object>();
            c.textures = c.g.L("textures") ?? new List<object>();
            c.samplers = c.g.L("samplers") ?? new List<object>();
            c.materials = c.g.L("materials") ?? new List<object>();
            var bl = c.g.L("buffers") ?? new List<object>();
            c.buffers = new byte[bl.Count][];
            for (int i = 0; i < bl.Count; i++)
            {
                var b = bl[i] as Dictionary<string, object>;
                string uri = b.S("uri");
                if (uri == null) c.buffers[i] = bin;
                else if (uri.StartsWith("data:", StringComparison.Ordinal)) c.buffers[i] = Convert.FromBase64String(uri.Substring(uri.IndexOf(',') + 1));
                else c.buffers[i] = File.ReadAllBytes(Path.Combine(baseDir ?? "", Uri.UnescapeDataString(uri)));
            }

            var model = new GlbModel();
            model.root = new GameObject(rootName);
            if (parent) model.root.transform.SetParent(parent, false);

            BuildMaterials(c, model);

            // ---- nodes ----
            var nl = c.g.L("nodes") ?? new List<object>();
            model.nodes = new Transform[nl.Count];
            model.nodeNames = new string[nl.Count];
            for (int i = 0; i < nl.Count; i++)
            {
                var n = nl[i] as Dictionary<string, object>;
                string name = n.S("name", "node" + i);
                var go = new GameObject(name);
                var t = go.transform;
                t.SetParent(model.root.transform, false);
                var m = JsonExt.Floats(n.Get("matrix"));
                if (m != null && m.Length == 16)
                {
                    var mm = ConvMatrix(m, 0);
                    t.localPosition = mm.GetPosition();
                    t.localRotation = mm.rotation;
                    t.localScale = mm.lossyScale;
                }
                else
                {
                    var tr = JsonExt.Floats(n.Get("translation"));
                    var ro = JsonExt.Floats(n.Get("rotation"));
                    var sc = JsonExt.Floats(n.Get("scale"));
                    if (tr != null && tr.Length >= 3) t.localPosition = new Vector3(-tr[0], tr[1], tr[2]);
                    if (ro != null && ro.Length >= 4) t.localRotation = ConvQuat(ro[0], ro[1], ro[2], ro[3]);
                    if (sc != null && sc.Length >= 3) t.localScale = new Vector3(sc[0], sc[1], sc[2]);
                }
                model.nodes[i] = t;
                model.nodeNames[i] = name;
                if (!model.byName.ContainsKey(name)) model.byName[name] = t;
                if (worldMode && n.O("extras") != null) model.extras[name] = n.O("extras");
            }
            if (worldMode) ReadLamps(c, model, nl);
            for (int i = 0; i < nl.Count; i++)
            {
                var ch = (nl[i] as Dictionary<string, object>).L("children");
                if (ch == null) continue;
                foreach (var o in ch)
                {
                    int ci = (int)(double)o;
                    if (ci >= 0 && ci < nl.Count) model.nodes[ci].SetParent(model.nodes[i], false);
                }
            }

            // ---- meshes ----
            var meshList = c.g.L("meshes") ?? new List<object>();
            var skins = c.g.L("skins") ?? new List<object>();
            for (int i = 0; i < nl.Count; i++)
            {
                var n = nl[i] as Dictionary<string, object>;
                if (!n.Has("mesh")) continue;
                int mi = n.I("mesh");
                if (mi < 0 || mi >= meshList.Count) continue;
                int si = n.Has("skin") ? n.I("skin") : -1;
                BuildMesh(c, model, meshList[mi] as Dictionary<string, object>, model.nodes[i], si >= 0 && si < skins.Count ? skins[si] as Dictionary<string, object> : null);
            }

            // ---- animations: first rotation key per channel ----
            var anims = c.g.L("animations");
            if (anims != null)
            {
                for (int ai = 0; ai < anims.Count; ai++)
                {
                    var a = anims[ai] as Dictionary<string, object>;
                    string an = a.S("name", "anim" + ai);
                    var smp = a.L("samplers"); var chs = a.L("channels");
                    if (smp == null || chs == null) continue;
                    var pose = new Dictionary<int, Quaternion>();
                    foreach (var co in chs)
                    {
                        var ch = co as Dictionary<string, object>;
                        var tg = ch.O("target");
                        if (tg == null || tg.S("path") != "rotation" || !tg.Has("node")) continue;
                        var s = smp[ch.I("sampler")] as Dictionary<string, object>;
                        var v = ReadAccessor(c, s.I("output"), out int comps);
                        if (v.Length < 4) continue;
                        pose[tg.I("node")] = ConvQuat(v[0], v[1], v[2], v[3]);
                    }
                    model.poses[an] = pose;
                }
            }
            return model;
        }

        // ---------------- [extras] skeleton only ----------------
        // Node hierarchy + rest transforms + first-key poses (Hands_*) + bind height of a GLB, without meshes / materials /
        // textures. Parsed once per file (full load, data copied, model destroyed) and instantiated cheaply after that,
        // so a scene with 15 extras builds 15 bone sets, not 15 Noa meshes.
        class SkelTpl { public string[] names; public int[] parent; public Vector3[] lp, ls; public Quaternion[] lr; public Dictionary<string, Dictionary<int, Quaternion>> poses; public float minY, maxY; }
        static readonly Dictionary<string, SkelTpl> skelCache = new Dictionary<string, SkelTpl>();

        public static GlbModel LoadSkeleton(string path, Transform parent, string rootName = "Model")
        {
            string key = Path.GetFullPath(path) + "|" + File.GetLastWriteTimeUtc(path).Ticks;
            if (!skelCache.TryGetValue(key, out var T))
            {
                var full = Load(path, null, "SkelTemplate");
                full.root.SetActive(false);
                int n = full.nodes.Length;
                T = new SkelTpl { names = new string[n], parent = new int[n], lp = new Vector3[n], ls = new Vector3[n], lr = new Quaternion[n], poses = new Dictionary<string, Dictionary<int, Quaternion>>(), minY = full.minY, maxY = full.maxY };
                var index = new Dictionary<Transform, int>(); for (int i = 0; i < n; i++) index[full.nodes[i]] = i;
                for (int i = 0; i < n; i++)
                {
                    var t = full.nodes[i];
                    T.names[i] = full.nodeNames[i];
                    T.parent[i] = t.parent != null && index.TryGetValue(t.parent, out var pi) ? pi : -1;
                    T.lp[i] = t.localPosition; T.lr[i] = t.localRotation; T.ls[i] = t.localScale;
                }
                foreach (var kv in full.poses) T.poses[kv.Key] = new Dictionary<int, Quaternion>(kv.Value);
                full.DestroyAssets(); UnityEngine.Object.Destroy(full.root);
                skelCache[key] = T;
            }
            var model = new GlbModel { minY = T.minY, maxY = T.maxY, materials = new Material[0], materialNames = new string[0], materialAlphaModes = new string[0] };
            model.root = new GameObject(rootName);
            if (parent) model.root.transform.SetParent(parent, false);
            int N = T.names.Length;
            model.nodes = new Transform[N]; model.nodeNames = new string[N];
            for (int i = 0; i < N; i++)
            {
                var go = new GameObject(T.names[i]);
                model.nodes[i] = go.transform; model.nodeNames[i] = T.names[i];
                if (!model.byName.ContainsKey(T.names[i])) model.byName[T.names[i]] = go.transform;
            }
            for (int i = 0; i < N; i++)
            {
                var t = model.nodes[i];
                t.SetParent(T.parent[i] >= 0 ? model.nodes[T.parent[i]] : model.root.transform, false);
                t.localPosition = T.lp[i]; t.localRotation = T.lr[i]; t.localScale = T.ls[i];
            }
            foreach (var kv in T.poses) model.poses[kv.Key] = kv.Value;
            return model;
        }

        // ---------------- conversion ----------------
        public static Quaternion ConvQuat(float x, float y, float z, float w)
        {
            var q = new Quaternion(x, -y, -z, w);
            float m = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            if (m < 1e-8f) return Quaternion.identity;
            return new Quaternion(q.x / m, q.y / m, q.z / m, q.w / m);
        }

        /// <summary>glTF column-major 4x4 -> Unity matrix, mirrored (S*M*S, S = diag(-1,1,1,1)).</summary>
        public static Matrix4x4 ConvMatrix(float[] f, int o)
        {
            var m = new Matrix4x4();
            for (int i = 0; i < 16; i++)
            {
                int r = i % 4, col = i / 4;
                float v = f[o + i];
                if ((r == 0) != (col == 0)) v = -v;
                m[r, col] = v;
            }
            return m;
        }

        // ---------------- accessors ----------------
        static int Comps(string type)
        {
            switch (type)
            {
                case "SCALAR": return 1;
                case "VEC2": return 2;
                case "VEC3": return 3;
                case "VEC4": return 4;
                case "MAT2": return 4;
                case "MAT3": return 9;
                case "MAT4": return 16;
            }
            return 1;
        }

        static int CompSize(int ct)
        {
            switch (ct) { case 5120: case 5121: return 1; case 5122: case 5123: return 2; default: return 4; }
        }

        static float ReadComp(byte[] b, int o, int ct, bool norm)
        {
            switch (ct)
            {
                case 5126: return BitConverter.ToSingle(b, o);
                case 5121: return norm ? b[o] / 255f : b[o];
                case 5120: { sbyte v = (sbyte)b[o]; return norm ? Mathf.Max(v / 127f, -1f) : v; }
                case 5123: { int v = b[o] | (b[o + 1] << 8); return norm ? v / 65535f : v; }
                case 5122: { short v = (short)(b[o] | (b[o + 1] << 8)); return norm ? Mathf.Max(v / 32767f, -1f) : v; }
                case 5125: return BitConverter.ToUInt32(b, o);
            }
            return 0;
        }

        static float[] ReadAccessor(Ctx c, int index, out int comps)
        {
            var a = c.accessors[index] as Dictionary<string, object>;
            int count = a.I("count");
            comps = Comps(a.S("type"));
            var r = new float[count * comps];
            if (!a.Has("bufferView")) return r; // sparse-only / zero accessors: not supported (zeros)
            int ct = a.I("componentType");
            bool norm = a.B("normalized");
            var bv = c.bufferViews[a.I("bufferView")] as Dictionary<string, object>;
            byte[] buf = c.buffers[bv.I("buffer")];
            int off = bv.I("byteOffset") + a.I("byteOffset");
            int cs = CompSize(ct);
            int stride = bv.I("byteStride");
            if (stride <= 0) stride = cs * comps;
            if (ct == 5126 && stride == cs * comps)
            {
                Buffer.BlockCopy(buf, off, r, 0, r.Length * 4);
                return r;
            }
            for (int i = 0; i < count; i++)
            {
                int bo = off + i * stride;
                for (int k = 0; k < comps; k++) r[i * comps + k] = ReadComp(buf, bo + k * cs, ct, norm);
            }
            return r;
        }

        static int[] ReadIndices(Ctx c, int index)
        {
            var a = c.accessors[index] as Dictionary<string, object>;
            int count = a.I("count");
            var r = new int[count];
            if (!a.Has("bufferView")) return r;
            int ct = a.I("componentType");
            var bv = c.bufferViews[a.I("bufferView")] as Dictionary<string, object>;
            byte[] buf = c.buffers[bv.I("buffer")];
            int off = bv.I("byteOffset") + a.I("byteOffset");
            int cs = CompSize(ct);
            int stride = bv.I("byteStride");
            if (stride <= 0) stride = cs;
            for (int i = 0; i < count; i++)
            {
                int o = off + i * stride;
                switch (ct)
                {
                    case 5121: r[i] = buf[o]; break;
                    case 5123: r[i] = buf[o] | (buf[o + 1] << 8); break;
                    default: r[i] = (int)BitConverter.ToUInt32(buf, o); break;
                }
            }
            return r;
        }

        // ---------------- meshes ----------------
        static void BuildMesh(Ctx c, GlbModel model, Dictionary<string, object> mesh, Transform node, Dictionary<string, object> skin)
        {
            var prims = mesh.L("primitives");
            if (prims == null) return;
            if (worldMode && c.built.TryGetValue(mesh, out var done)) // [glb world] copies of one Blender mesh share it
            {
                node.gameObject.AddComponent<MeshFilter>().sharedMesh = done.mesh;
                var dr = node.gameObject.AddComponent<MeshRenderer>();
                dr.sharedMaterials = done.mats; dr.lightProbeUsage = LightProbeUsage.Off;
                model.renderers.Add(dr);
                return;
            }
            var pos = new List<Vector3>();
            var nrm = new List<Vector3>();
            var uv = new List<Vector2>();
            var uv2 = new List<Vector2>(); bool hasUv2 = false;   // [baked light] TEXCOORD_1 = the lightmap layout of a world model
            var bw = new List<BoneWeight>();
            var subs = new List<int[]>();
            var mats = new List<Material>();
            bool hasNormals = true, skinned = skin != null;
            // [face3d] glTF morph targets of a primitive (names in the primitive's extras "targetNames", else mesh extras)
            // -> Unity blend shapes over the whole mesh (zero on the other primitives). rbx_face3d_build.py writes them.
            var morphs = new List<(string name, int baseV, float[] dp, float[] dn)>();

            foreach (var po in prims)
            {
                var pr = po as Dictionary<string, object>;
                if (pr.Has("mode") && pr.I("mode") != 4) continue; // triangles only
                var at = pr.O("attributes");
                if (at == null || !at.Has("POSITION")) continue;
                int baseV = pos.Count;
                var P = ReadAccessor(c, at.I("POSITION"), out _);
                int vc = P.Length / 3;
                for (int i = 0; i < vc; i++)
                {
                    var v = new Vector3(-P[i * 3], P[i * 3 + 1], P[i * 3 + 2]);
                    pos.Add(v);
                    if (v.y < model.minY) model.minY = v.y;
                    if (v.y > model.maxY) model.maxY = v.y;
                }
                if (at.Has("NORMAL"))
                {
                    var N = ReadAccessor(c, at.I("NORMAL"), out _);
                    for (int i = 0; i < vc; i++) nrm.Add(new Vector3(-N[i * 3], N[i * 3 + 1], N[i * 3 + 2]));
                }
                else { hasNormals = false; for (int i = 0; i < vc; i++) nrm.Add(Vector3.up); }
                if (at.Has("TEXCOORD_0"))
                {
                    var T = ReadAccessor(c, at.I("TEXCOORD_0"), out _);
                    for (int i = 0; i < vc; i++) uv.Add(new Vector2(T[i * 2], 1f - T[i * 2 + 1]));
                }
                else for (int i = 0; i < vc; i++) uv.Add(Vector2.zero);
                if (worldMode && at.Has("TEXCOORD_1"))
                {
                    var T2 = ReadAccessor(c, at.I("TEXCOORD_1"), out _); hasUv2 = true;
                    for (int i = 0; i < vc; i++) uv2.Add(new Vector2(T2[i * 2], 1f - T2[i * 2 + 1]));
                }
                else for (int i = 0; i < vc; i++) uv2.Add(Vector2.zero);
                if (!worldMode && pr.L("targets") is List<object> tgl && tgl.Count > 0)
                {
                    var tn = pr.O("extras")?.L("targetNames") ?? mesh.O("extras")?.L("targetNames");
                    for (int k = 0; k < tgl.Count; k++)
                    {
                        if (!(tgl[k] is Dictionary<string, object> td) || !td.Has("POSITION")) continue;
                        string nm = tn != null && k < tn.Count ? tn[k] as string : "target" + k;
                        var dp = ReadAccessor(c, td.I("POSITION"), out _);
                        var dn = td.Has("NORMAL") ? ReadAccessor(c, td.I("NORMAL"), out _) : null;
                        morphs.Add((nm, baseV, dp, dn));
                    }
                }
                if (skinned)
                {
                    float[] J = at.Has("JOINTS_0") ? ReadAccessor(c, at.I("JOINTS_0"), out _) : null;
                    float[] W = at.Has("WEIGHTS_0") ? ReadAccessor(c, at.I("WEIGHTS_0"), out _) : null;
                    for (int i = 0; i < vc; i++)
                    {
                        var w = new BoneWeight();
                        if (J != null && W != null)
                        {
                            float w0 = W[i * 4], w1 = W[i * 4 + 1], w2 = W[i * 4 + 2], w3 = W[i * 4 + 3];
                            float s = w0 + w1 + w2 + w3;
                            if (s > 1e-6f) { w0 /= s; w1 /= s; w2 /= s; w3 /= s; } else w0 = 1;
                            w.boneIndex0 = (int)J[i * 4]; w.weight0 = w0;
                            w.boneIndex1 = (int)J[i * 4 + 1]; w.weight1 = w1;
                            w.boneIndex2 = (int)J[i * 4 + 2]; w.weight2 = w2;
                            w.boneIndex3 = (int)J[i * 4 + 3]; w.weight3 = w3;
                        }
                        else w.weight0 = 1;
                        bw.Add(w);
                    }
                }
                int[] idx = pr.Has("indices") ? ReadIndices(c, pr.I("indices")) : Sequence(vc);
                int tc = idx.Length / 3 * 3;
                var tri = new int[tc];
                for (int i = 0; i < tc; i += 3)
                {
                    tri[i] = idx[i] + baseV;       // reversed winding (mirror)
                    tri[i + 1] = idx[i + 2] + baseV;
                    tri[i + 2] = idx[i + 1] + baseV;
                }
                subs.Add(tri);
                int mi = pr.Has("material") ? pr.I("material") : -1;
                mats.Add(mi >= 0 && mi < model.materials.Length ? model.materials[mi] : DefaultMaterial(model));
            }
            if (pos.Count == 0) return;

            var m = new Mesh { name = mesh.S("name", node.name) };
            m.indexFormat = pos.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            m.SetVertices(pos);
            m.SetNormals(nrm);
            m.SetUVs(0, uv);
            if (hasUv2) m.SetUVs(1, uv2);
            m.subMeshCount = subs.Count;
            for (int i = 0; i < subs.Count; i++) m.SetTriangles(subs[i], i, true);
            if (!hasNormals) m.RecalculateNormals();
            if (morphs.Count > 0)                                   // [face3d] blend shapes (x mirrored like the vertices)
            {
                var order = new List<string>();
                foreach (var mo in morphs) if (!order.Contains(mo.name)) order.Add(mo.name);
                foreach (var nm in order)
                {
                    var dv = new Vector3[pos.Count]; var dnv = new Vector3[pos.Count];
                    foreach (var mo in morphs)
                    {
                        if (mo.name != nm) continue;
                        int cnt = mo.dp.Length / 3;
                        for (int i = 0; i < cnt && mo.baseV + i < dv.Length; i++)
                        {
                            dv[mo.baseV + i] = new Vector3(-mo.dp[i * 3], mo.dp[i * 3 + 1], mo.dp[i * 3 + 2]);
                            if (mo.dn != null) dnv[mo.baseV + i] = new Vector3(-mo.dn[i * 3], mo.dn[i * 3 + 1], mo.dn[i * 3 + 2]);
                        }
                    }
                    m.AddBlendShapeFrame(nm, 100f, dv, dnv, null);
                }
            }
            model.meshes.Add(m);

            if (skinned)
            {
                var jl = skin.L("joints");
                var bones = new Transform[jl.Count];
                for (int i = 0; i < bones.Length; i++) bones[i] = model.nodes[(int)(double)jl[i]];
                var bp = new Matrix4x4[bones.Length];
                if (skin.Has("inverseBindMatrices"))
                {
                    var ib = ReadAccessor(c, skin.I("inverseBindMatrices"), out _);
                    for (int i = 0; i < bones.Length; i++) bp[i] = ConvMatrix(ib, i * 16);
                }
                else
                {
                    var rootM = model.root.transform.localToWorldMatrix;
                    for (int i = 0; i < bones.Length; i++) bp[i] = bones[i].worldToLocalMatrix * rootM;
                }
                m.boneWeights = bw.ToArray();
                m.bindposes = bp;
                m.RecalculateBounds();
                { bool bump = false; foreach (var wm in mats) if (wm != null && wm.IsKeywordEnabled("_NORMALMAP")) bump = true; if (bump) m.RecalculateTangents(); }   // [rbx normal] normal maps need tangents

                // glTF ignores the transform of a skinned mesh node: put the renderer on its own child of the root.
                var go = new GameObject(node.name + "_Skin");
                go.transform.SetParent(model.root.transform, false);
                var smr = go.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = m;
                smr.bones = bones;
                Transform rootBone = skin.Has("skeleton") ? model.nodes[skin.I("skeleton")] : bones[0];
                smr.rootBone = rootBone;
                smr.forceMatrixRecalculationPerRender = true; // screenshots & export render several times per frame: skin with the bones as they are NOW
                smr.sharedMaterials = mats.ToArray();
                smr.quality = SkinQuality.Bone4;
                smr.updateWhenOffscreen = false;
                smr.shadowCastingMode = ShadowCastingMode.On;
                smr.receiveShadows = true;
                model.skinned.Add(smr);
                model.renderers.Add(smr);
            }
            else
            {
                m.RecalculateBounds();
                if (worldMode)
                {
                    bool bump = false; foreach (var wm in mats) if (wm != null && wm.IsKeywordEnabled("_NORMALMAP")) bump = true;
                    if (bump) m.RecalculateTangents();
                    c.built[mesh] = (m, mats.ToArray());
                }
                var mf = node.gameObject.AddComponent<MeshFilter>();
                mf.sharedMesh = m;
                var mr = node.gameObject.AddComponent<MeshRenderer>();
                mr.sharedMaterials = mats.ToArray();
                if (worldMode) mr.lightProbeUsage = LightProbeUsage.Off;
                mr.shadowCastingMode = ShadowCastingMode.On;
                mr.receiveShadows = true;
                model.renderers.Add(mr);
            }
        }

        static int[] Sequence(int n) { var r = new int[n]; for (int i = 0; i < n; i++) r[i] = i; return r; }

        static Material DefaultMaterial(GlbModel model)
        {
            var m = CreateLit("Default", null, Color.white, 0f, 0.3f, "OPAQUE", 0.5f, false);
            if (model.materials == null) model.materials = new Material[0];
            var l = new List<Material>(model.materials) { m };
            model.materials = l.ToArray();
            return m;
        }

        // ---------------- materials / textures ----------------
        static void BuildMaterials(Ctx c, GlbModel model)
        {
            c.imageTex = new Texture2D[c.images.Count];
            int n = c.materials.Count;
            model.materials = new Material[n];
            model.materialNames = new string[n];
            model.materialAlphaModes = new string[n];
            foreach (var mo in c.materials)
            {
                int mgi = (mo as Dictionary<string, object>).O("extras")?.I("polyappMetalGloss", -1) ?? -1;   // [rbx metal] metal + smoothness map: linear data
                if (mgi >= 0 && mgi < c.textures.Count) { var tm = c.textures[mgi] as Dictionary<string, object>; if (tm.Has("source")) c.linearImages.Add(tm.I("source")); }
                if (!worldMode && !RbxNormal(mo as Dictionary<string, object>)) continue;   // [rbx normal] characters: only materials the Roblox rig tool marked
                int ni = (mo as Dictionary<string, object>).O("normalTexture")?.I("index", -1) ?? -1;
                if (ni >= 0 && ni < c.textures.Count) { var td = c.textures[ni] as Dictionary<string, object>; if (td.Has("source")) c.linearImages.Add(td.I("source")); }
            }
            for (int i = 0; i < n; i++)
            {
                var md = c.materials[i] as Dictionary<string, object>;
                string name = md.S("name", "Material" + i);
                var pbr = md.O("pbrMetallicRoughness");
                if (worldMode)
                {
                    model.materials[i] = WorldMaterial(c, model, md, name, pbr);
                    model.materialNames[i] = name;
                    model.materialAlphaModes[i] = md.S("alphaMode", "OPAQUE");
                    continue;
                }
                Color col = Color.white;
                float metal = 1f, rough = 1f;
                Texture2D tex = null;
                if (pbr != null)
                {
                    var cf = JsonExt.Floats(pbr.Get("baseColorFactor"));
                    if (cf != null && cf.Length >= 4) col = new Color(cf[0], cf[1], cf[2], cf[3]).gamma; // glTF factors are linear
                    metal = pbr.F("metallicFactor", 1f);
                    rough = pbr.F("roughnessFactor", 1f);
                    var bt = pbr.O("baseColorTexture");
                    if (bt != null) tex = GetTexture(c, model, bt.I("index"));
                }
                string alpha = md.S("alphaMode", "OPAQUE");
                float cutoff = md.F("alphaCutoff", 0.5f);
                bool ds = md.B("doubleSided");
                float smooth = Mathf.Clamp(1f - rough, 0.1f, 0.6f);
                // [block chars] material extras "polyappSoft": true = a cut-out (MASK) layer shaded EXACTLY like the opaque
                // body (PolyApp/CharacterSoft + alpha clip), e.g. a block character's eye layer and skin outer layer. Without
                // it MASK goes to URP Lit, which shades darker = a visible box around the eyes. Opt-in: other models unchanged.
                if (alpha == "MASK" && md.O("extras") is Dictionary<string, object> mx && mx.Get("polyappSoft") is bool ps && ps && Shader.Find("PolyApp/CharacterSoft") is Shader softSh)
                {
                    var cm = new Material(softSh) { name = name };
                    if (tex != null) cm.SetTexture("_BaseMap", tex);
                    cm.SetColor("_BaseColor", col);
                    cm.SetFloat("_Cull", ds ? 0f : 2f);
                    cm.SetFloat("_Cutoff", cutoff);
                    cm.EnableKeyword("_ALPHATEST_ON");
                    cm.SetOverrideTag("RenderType", "TransparentCutout");
                    cm.renderQueue = (int)RenderQueue.AlphaTest;
                    model.materials[i] = cm; model.materialNames[i] = name; model.materialAlphaModes[i] = alpha;
                    continue;
                }
                // [vroid toon] material extras "polyappToon": { "shade": [r,g,b] (linear), "shift", "toony", "order" } = flat anime
                // shading (PolyApp/CharacterToon) with the model's own shade colour; MASK = cut-out, BLEND = see-through eye
                // layers drawn in "order". Opt-in (written by PAINTED DOLL/generator/vroid_doll.py): other models unchanged.
                if (md.O("extras") is Dictionary<string, object> tx && tx.Get("polyappToon") is Dictionary<string, object> tn && Shader.Find("PolyApp/CharacterToon") is Shader toonSh)
                {
                    var tm = new Material(toonSh) { name = name };
                    if (tex != null) tm.SetTexture("_BaseMap", tex);
                    tm.SetColor("_BaseColor", col);
                    var sc = JsonExt.Floats(tn.Get("shade"));
                    tm.SetColor("_ShadeColor", sc != null && sc.Length >= 3 ? new Color(sc[0], sc[1], sc[2], 1f).gamma : new Color(0.85f, 0.75f, 0.8f, 1f));
                    tm.SetFloat("_Shift", tn.F("shift", 0f));
                    tm.SetFloat("_Toony", tn.F("toony", 0.9f));
                    tm.SetFloat("_Cull", ds ? 0f : 2f);
                    if (alpha == "MASK")
                    {
                        tm.SetFloat("_Cutoff", cutoff);
                        tm.EnableKeyword("_ALPHATEST_ON");
                        tm.SetOverrideTag("RenderType", "TransparentCutout");
                        tm.renderQueue = (int)RenderQueue.AlphaTest;
                    }
                    else if (alpha == "BLEND")
                    {
                        tm.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                        tm.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                        tm.SetFloat("_ZWrite", 0f);
                        tm.SetOverrideTag("RenderType", "Transparent");
                        tm.renderQueue = (int)RenderQueue.Transparent + tn.I("order", 0);
                        tm.SetShaderPassEnabled("ShadowCaster", false);
                        tm.SetShaderPassEnabled("DepthOnly", false);
                        tm.SetShaderPassEnabled("DepthNormals", false);
                    }
                    model.materials[i] = tm; model.materialNames[i] = name; model.materialAlphaModes[i] = alpha;
                    continue;
                }
                bool rbxMetal = md.O("extras")?.I("polyappMetalGloss", -1) >= 0;   // [rbx metal] only materials the Roblox rig tool marked as metal
                model.materials[i] = CreateLit(name, tex, col, metal, smooth, alpha, cutoff, ds, rbxMetal);
                model.materialNames[i] = name;
                model.materialAlphaModes[i] = alpha;
                // [rbx normal] Roblox clothing: the export's normal map (folds, seams, weave). Opt-in by material extras
                // "polyappRbxNormal": true (written by tools/roblox-avatar-export/rbx_autorig.py); other models unchanged.
                if (RbxNormal(md) && md.O("normalTexture") is Dictionary<string, object> rn)
                {
                    var nm = GetTexture(c, model, rn.I("index"));
                    var lm = model.materials[i];
                    if (nm != null && lm.HasProperty("_BumpMap")) { lm.SetTexture("_BumpMap", nm); SetF(lm, "_BumpScale", rn.F("scale", 1f)); lm.EnableKeyword("_NORMALMAP"); }
                }
                // [rbx metal] Roblox armour: per-pixel metalness (R) + smoothness (A) from the export's spec map. Opt-in by material extras
                // "polyappMetalGloss": <texture index> (written only by tools/roblox-avatar-export/rbx_autorig.py); other models unchanged.
                if (!worldMode && md.O("extras") is Dictionary<string, object> mgx && mgx.I("polyappMetalGloss", -1) is int mgt && mgt >= 0)
                {
                    var mg = GetTexture(c, model, mgt);
                    var lm = model.materials[i];
                    if (mg != null && lm.HasProperty("_MetallicGlossMap"))
                    {
                        lm.SetTexture("_MetallicGlossMap", mg); lm.EnableKeyword("_METALLICSPECGLOSSMAP");
                        SetF(lm, "_Metallic", 1f); SetF(lm, "_Smoothness", 0.75f); SetF(lm, "_GlossMapScale", 1f);   // 0.75: a mirror polish (1) read as black-blue; softer reflections = grey steel SetF(lm, "_SmoothnessTextureChannel", 0f);
                        // CreateLit turns highlights + reflections OFF for every character (soft toon look): metal then reads as flat
                        // grey. Metal armour needs both to look like silver.
                        lm.DisableKeyword("_SPECULARHIGHLIGHTS_OFF"); SetF(lm, "_SpecularHighlights", 1f);
                        lm.DisableKeyword("_ENVIRONMENTREFLECTIONS_OFF"); SetF(lm, "_EnvironmentReflections", 1f);
                    }
                }
            }
        }

        // [rbx normal] material extras flag set by the Roblox rig tool
        static bool RbxNormal(Dictionary<string, object> md) => md != null && md.O("extras") is Dictionary<string, object> x && x.Get("polyappRbxNormal") is bool b && b;

        // ---------------- [glb world] ----------------
        static void ReadLamps(Ctx c, GlbModel model, List<object> nl)
        {
            var lights = c.g.O("extensions")?.O("KHR_lights_punctual")?.L("lights");
            if (lights == null) return;
            for (int i = 0; i < nl.Count; i++)
            {
                var e = (nl[i] as Dictionary<string, object>).O("extensions")?.O("KHR_lights_punctual");
                if (e == null || !e.Has("light")) continue;
                var ld = lights[e.I("light")] as Dictionary<string, object>;
                var cf = JsonExt.Floats(ld.Get("color"));
                var col = cf != null && cf.Length >= 3 ? new Color(cf[0], cf[1], cf[2]) : Color.white;
                var sp = ld.O("spot");
                model.lamps.Add(new GlbLamp
                {
                    node = model.nodes[i], type = ld.S("type", "point"), color = col, intensity = ld.F("intensity", 1f), range = ld.F("range", 0f),
                    inner = sp != null ? sp.F("innerConeAngle", 0f) * Mathf.Rad2Deg : 0f, outer = sp != null ? sp.F("outerConeAngle", 0.785f) * Mathf.Rad2Deg : 45f,
                });
            }
        }

        /// <summary>glTF KHR_texture_transform -> Unity _ST (the loader flips V, so the offset moves with it).</summary>
        static void TexTransform(Material m, Dictionary<string, object> texInfo)
        {
            var tt = texInfo?.O("extensions")?.O("KHR_texture_transform");
            if (tt == null) return;
            var s = JsonExt.Floats(tt.Get("scale")); var o = JsonExt.Floats(tt.Get("offset"));
            float sx = s != null && s.Length >= 2 ? s[0] : 1, sy = s != null && s.Length >= 2 ? s[1] : 1;
            float ox = o != null && o.Length >= 2 ? o[0] : 0, oy = o != null && o.Length >= 2 ? o[1] : 0;
            m.SetTextureScale("_BaseMap", new Vector2(sx, sy));
            m.SetTextureOffset("_BaseMap", new Vector2(ox, 1f - oy - sy));
        }

        /// <summary>The average metal / roughness of a glTF metallicRoughness image (blue / green); the image itself is not kept:
        /// URP Lit reads other channels, and a soft average keeps the look and the memory down.</summary>
        static Vector2 MrAverage(Ctx c, int texIndex)
        {
            if (texIndex < 0 || texIndex >= c.textures.Count) return new Vector2(1, 1);
            var td = c.textures[texIndex] as Dictionary<string, object>;
            if (!td.Has("source")) return new Vector2(1, 1);
            int src = td.I("source");
            if (c.mrAvg.TryGetValue(src, out var v)) return v;
            v = new Vector2(1, 1);
            var bytes = ImageBytes(c, src);
            if (bytes != null)
            {
                var t = new Texture2D(2, 2, TextureFormat.RGB24, false, true);
                if (t.LoadImage(bytes, false))
                {
                    float m = 0, r = 0; const int N = 10;
                    for (int y = 0; y < N; y++) for (int x = 0; x < N; x++) { var p = t.GetPixel((x * 2 + 1) * t.width / (2 * N), (y * 2 + 1) * t.height / (2 * N)); m += p.b; r += p.g; }
                    v = new Vector2(m / (N * N), r / (N * N));
                }
                UnityEngine.Object.Destroy(t);
            }
            c.mrAvg[src] = v;
            return v;
        }

        static Material WorldMaterial(Ctx c, GlbModel model, Dictionary<string, object> md, string name, Dictionary<string, object> pbr)
        {
            Color col = Color.white; float metal = 1f, rough = 1f; Texture2D tex = null;
            var bt = pbr?.O("baseColorTexture");
            if (pbr != null)
            {
                var cf = JsonExt.Floats(pbr.Get("baseColorFactor"));
                if (cf != null && cf.Length >= 4) col = new Color(cf[0], cf[1], cf[2], cf[3]).gamma;
                metal = pbr.F("metallicFactor", 1f); rough = pbr.F("roughnessFactor", 1f);
                if (bt != null) tex = GetTexture(c, model, bt.I("index"));
                var mr = pbr.O("metallicRoughnessTexture");
                if (mr != null) { var a = MrAverage(c, mr.I("index")); metal *= a.x; rough *= a.y; }
            }
            var m = CreateLit(name, tex, col, Mathf.Min(metal * 0.7f, 0.75f), Mathf.Clamp(1f - rough, 0.05f, 0.75f), md.S("alphaMode", "OPAQUE"), md.F("alphaCutoff", 0.5f), md.B("doubleSided"));
            m.DisableKeyword("_SPECULARHIGHLIGHTS_OFF"); SetF(m, "_SpecularHighlights", 1f);
            m.DisableKeyword("_ENVIRONMENTREFLECTIONS_OFF"); SetF(m, "_EnvironmentReflections", 1f);
            TexTransform(m, bt);
            var nt = md.O("normalTexture");
            if (nt != null)
            {
                var nm = GetTexture(c, model, nt.I("index"));
                if (nm != null) { m.SetTexture("_BumpMap", nm); SetF(m, "_BumpScale", nt.F("scale", 1f)); m.EnableKeyword("_NORMALMAP"); }
            }
            var ef = JsonExt.Floats(md.Get("emissiveFactor"));
            float strength = md.O("extensions")?.O("KHR_materials_emissive_strength")?.F("emissiveStrength", 1f) ?? 1f;
            if (ef != null && ef.Length >= 3 && (ef[0] + ef[1] + ef[2]) > 0.001f)
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", new Color(ef[0], ef[1], ef[2]) * Mathf.Min(strength, 3f));
                var et = md.O("emissiveTexture");
                if (et != null) { var em = GetTexture(c, model, et.I("index")); if (em != null) m.SetTexture("_EmissionMap", em); }
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            return m;
        }

        static byte[] ImageBytes(Ctx c, int src)
        {
            var im = c.images[src] as Dictionary<string, object>;
            if (im.Has("bufferView"))
            {
                var bv = c.bufferViews[im.I("bufferView")] as Dictionary<string, object>;
                var buf = c.buffers[bv.I("buffer")]; int len = bv.I("byteLength");
                var b = new byte[len]; Buffer.BlockCopy(buf, bv.I("byteOffset"), b, 0, len);
                return b;
            }
            string uri = im.S("uri");
            if (uri == null) return null;
            if (uri.StartsWith("data:", StringComparison.Ordinal)) return Convert.FromBase64String(uri.Substring(uri.IndexOf(',') + 1));
            return File.ReadAllBytes(Path.Combine(c.baseDir ?? "", Uri.UnescapeDataString(uri)));
        }

        static Texture2D GetTexture(Ctx c, GlbModel model, int texIndex)
        {
            if (texIndex < 0 || texIndex >= c.textures.Count) return null;
            var td = c.textures[texIndex] as Dictionary<string, object>;
            if (!td.Has("source")) return null;
            int src = td.I("source");
            if (src < 0 || src >= c.images.Count) return null;
            if (c.imageTex[src] != null) return c.imageTex[src];

            var im = c.images[src] as Dictionary<string, object>;
            byte[] bytes = null;
            if (im.Has("bufferView"))
            {
                var bv = c.bufferViews[im.I("bufferView")] as Dictionary<string, object>;
                var buf = c.buffers[bv.I("buffer")];
                int len = bv.I("byteLength");
                bytes = new byte[len];
                Buffer.BlockCopy(buf, bv.I("byteOffset"), bytes, 0, len);
            }
            else
            {
                string uri = im.S("uri");
                if (uri == null) return null;
                if (uri.StartsWith("data:", StringComparison.Ordinal)) bytes = Convert.FromBase64String(uri.Substring(uri.IndexOf(',') + 1));
                else bytes = File.ReadAllBytes(Path.Combine(c.baseDir ?? "", Uri.UnescapeDataString(uri)));
            }
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, worldMode, c.linearImages.Contains(src));   // [rbx normal] characters fill linearImages only for marked Roblox normal maps // no mipmaps on characters: Meshy atlases are many small islands and mips bleed dark seams onto the cloth
            tex.name = im.S("name", "Image" + src);
            if (!tex.LoadImage(bytes, !worldMode)) { UnityEngine.Object.Destroy(tex); return null; }
            if (worldMode) { tex.Apply(true, false); if (tex.width % 4 == 0 && tex.height % 4 == 0) tex.Compress(false); tex.Apply(false, true); } // small odd-sized poster images (e.g. 66x84) cannot be block-compressed: keep them uncompressed instead of logging an error // [glb world] 167 2k images: mipmapped + compressed (GPU only)

            // sampler
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 4;
            if (td.Has("sampler"))
            {
                int si = td.I("sampler");
                if (si >= 0 && si < c.samplers.Count)
                {
                    var s = c.samplers[si] as Dictionary<string, object>;
                    tex.wrapModeU = Wrap(s.I("wrapS", 10497));
                    tex.wrapModeV = Wrap(s.I("wrapT", 10497));
                    int mag = s.I("magFilter", 9729), min = s.I("minFilter", 9987);
                    if (mag == 9728) { tex.filterMode = FilterMode.Point; tex.anisoLevel = 0; }
                    else if (min == 9729 || min == 9728 || min == 9984 || min == 9985) tex.filterMode = FilterMode.Bilinear;
                    else tex.filterMode = FilterMode.Trilinear;
                }
            }
            c.imageTex[src] = tex;
            model.textures.Add(tex);
            return tex;
        }

        static TextureWrapMode Wrap(int w)
        {
            switch (w) { case 33071: return TextureWrapMode.Clamp; case 33648: return TextureWrapMode.Mirror; default: return TextureWrapMode.Repeat; }
        }

        /// <summary>URP Lit material (falls back to Simple Lit / Standard if URP Lit is missing).</summary>
        public static Material CreateLit(string name, Texture tex, Color color, float metallic, float smoothness, string alphaMode, float cutoff, bool doubleSided, bool forceLit = false)
        {
            // opaque character surfaces use the PolyApp character shader (soft wrapped light, no gloss / AO dirt)
            // [rbx metal] forceLit = Roblox metal armour: URP Lit (CharacterSoft has no metal / gloss / normal map)
            if (!worldMode && !forceLit && alphaMode != "MASK" && alphaMode != "BLEND")
            {
                var soft = Shader.Find("PolyApp/CharacterSoft");
                if (soft != null)
                {
                    var cm = new Material(soft) { name = name };
                    if (tex != null) cm.SetTexture("_BaseMap", tex);
                    cm.SetColor("_BaseColor", color);
                    cm.SetFloat("_Cull", doubleSided ? 0f : 2f);
                    bool face = name != null && name.IndexOf("face", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (face) { cm.SetFloat("_Glow", 0.09f); cm.SetFloat("_Rim", 0.15f); cm.SetFloat("_ShadowSoft", 0.5f); }
                    return cm;
                }
            }

            var sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Simple Lit");
            if (sh == null) sh = Shader.Find("Standard");
            var m = new Material(sh) { name = name };
            if (tex != null)
            {
                if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
                if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
            }
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Color")) m.SetColor("_Color", color);
            SetF(m, "_Metallic", metallic);
            SetF(m, "_Smoothness", smoothness);
            SetF(m, "_Glossiness", smoothness);
            SetF(m, "_SpecularHighlights", 0f);
            SetF(m, "_EnvironmentReflections", 0f);
            SetF(m, "_ReceiveShadows", 1f);
            m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            m.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            m.DisableKeyword("_RECEIVE_SHADOWS_OFF");
            SetF(m, "_Cull", doubleSided ? 0f : 2f);
            m.SetShaderPassEnabled("ShadowCaster", true);

            if (alphaMode == "MASK")
            {
                SetF(m, "_AlphaClip", 1f);
                SetF(m, "_Cutoff", cutoff);
                m.EnableKeyword("_ALPHATEST_ON");
                m.SetOverrideTag("RenderType", "TransparentCutout");
                m.renderQueue = (int)RenderQueue.AlphaTest;
            }
            else if (alphaMode == "BLEND")
            {
                SetF(m, "_Surface", 1f);
                SetF(m, "_Blend", 0f);
                SetF(m, "_SrcBlend", (float)BlendMode.SrcAlpha);
                SetF(m, "_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                SetF(m, "_SrcBlendAlpha", (float)BlendMode.One);
                SetF(m, "_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
                SetF(m, "_ZWrite", 0f);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.SetOverrideTag("RenderType", "Transparent");
                m.renderQueue = (int)RenderQueue.Transparent;
            }
            else
            {
                SetF(m, "_Surface", 0f);
                SetF(m, "_AlphaClip", 0f);
                SetF(m, "_ZWrite", 1f);
                m.DisableKeyword("_ALPHATEST_ON");
                m.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.SetOverrideTag("RenderType", "Opaque");
                m.renderQueue = (int)RenderQueue.Geometry;
            }
            return m;
        }

        static void SetF(Material m, string p, float v) { if (m.HasProperty(p)) m.SetFloat(p, v); }
    }
}
