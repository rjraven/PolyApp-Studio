// FBX animation (binary FBX 7.x, any humanoid rig) -> PolyApp clip for a character whose rest rotations are identity
// (Noa). C# port of Polybox's source/tools/mixamo2clip.py + fbxread.py, so results match the Polybox clips:
// each source bone's world rotation change from ITS rest pose is applied to the target bone after a correction that turns
// the target's rest bone direction onto the source's rest direction (A-pose vs T-pose handled). Hips: bob/sway scaled by
// hip height; "stride" (metres per cycle) measured from the feet. Output = one clip in the motions*.json format
// (glTF space, like every Polybox clip; MotionLibrary converts to Unity space on load).
// Source bone names go through a name map (Mixamo mixamorig:*, Unity humanoid, Rigify DEF-*, Unreal), so Mixamo is only
// one source. Rest pose of the source = its bind values (PreRotation x Lcl Rotation default; Mixamo's is the T-pose).
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace PolyApp
{
    public static class FbxClipConverter
    {
        // ------------------------------------------------------------------ small double quaternion (glTF/FBX space)
        public struct DQ
        {
            public double x, y, z, w;
            public DQ(double x, double y, double z, double w) { this.x = x; this.y = y; this.z = z; this.w = w; }
            public static readonly DQ I = new DQ(0, 0, 0, 1);
            public static DQ operator *(DQ a, DQ b) => new DQ(
                a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y,
                a.w * b.y - a.x * b.z + a.y * b.w + a.z * b.x,
                a.w * b.z + a.x * b.y - a.y * b.x + a.z * b.w,
                a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z);
            public DQ Inv() => new DQ(-x, -y, -z, w);
            public D3 Rot(D3 v)
            {
                var u = new D3(x, y, z);
                var t = D3.Cross(u, v) * 2;
                return v + t * w + D3.Cross(u, t);
            }
            public static DQ Axis(D3 axis, double ang) { double s = Math.Sin(ang / 2); return new DQ(axis.x * s, axis.y * s, axis.z * s, Math.Cos(ang / 2)); }
            /// <summary>FBX Euler (degrees) with rotation order 0 = XYZ (R = Rz Ry Rx) .. 5 = ZYX.</summary>
            public static DQ Euler(D3 e, int order)
            {
                const double d2r = Math.PI / 180.0;
                var rx = Axis(new D3(1, 0, 0), e.x * d2r); var ry = Axis(new D3(0, 1, 0), e.y * d2r); var rz = Axis(new D3(0, 0, 1), e.z * d2r);
                switch (order)
                {
                    case 1: return ry * rz * rx;  // XZY
                    case 2: return rx * rz * ry;  // YZX
                    case 3: return rz * rx * ry;  // YXZ
                    case 4: return ry * rx * rz;  // ZXY
                    case 5: return rx * ry * rz;  // ZYX
                    default: return rz * ry * rx; // XYZ
                }
            }
            public static DQ FromTo(D3 from, D3 to)
            {
                from = from.Norm(); to = to.Norm();
                var ax = D3.Cross(from, to); double sn = ax.Len(), cs = D3.Dot(from, to);
                return sn > 1e-8 ? Axis(ax * (1.0 / sn), Math.Atan2(sn, cs)) : I;
            }
        }

        public struct D3
        {
            public double x, y, z;
            public D3(double x, double y, double z) { this.x = x; this.y = y; this.z = z; }
            public static D3 operator +(D3 a, D3 b) => new D3(a.x + b.x, a.y + b.y, a.z + b.z);
            public static D3 operator -(D3 a, D3 b) => new D3(a.x - b.x, a.y - b.y, a.z - b.z);
            public static D3 operator *(D3 a, double s) => new D3(a.x * s, a.y * s, a.z * s);
            public static D3 Cross(D3 a, D3 b) => new D3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
            public static double Dot(D3 a, D3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
            public double Len() => Math.Sqrt(x * x + y * y + z * z);
            public D3 Norm() { double l = Len(); return l > 1e-12 ? this * (1.0 / l) : this; }
        }

        // ------------------------------------------------------------------ binary FBX reader
        class Node
        {
            public string name; public List<object> props = new List<object>(); public List<Node> kids = new List<Node>();
            public Node Get(string n) { foreach (var k in kids) if (k.name == n) return k; return null; }
        }
        class Arr { public char t; public int count, enc; public byte[] raw; }

        static Node ReadFbx(byte[] data, out int ver)
        {
            if (data.Length < 27 || Encoding.ASCII.GetString(data, 0, 20) != "Kaydara FBX Binary  ")
                throw new Exception("not a binary FBX file (ASCII FBX is not supported: re-export as binary)");
            ver = BitConverter.ToInt32(data, 23);
            bool big = ver >= 7500;
            var root = new Node { name = "root" };
            long o = 27;
            while (o < data.Length - 160)
            {
                var n = ReadNode(data, ref o, big);
                if (n == null) break;
                root.kids.Add(n);
            }
            return root;
        }

        static Node ReadNode(byte[] d, ref long o, bool big)
        {
            long end, nprop;
            if (big) { end = BitConverter.ToInt64(d, (int)o); nprop = BitConverter.ToInt64(d, (int)o + 8); o += 24; }
            else { end = BitConverter.ToUInt32(d, (int)o); nprop = BitConverter.ToUInt32(d, (int)o + 4); o += 12; }
            int nl = d[o]; o += 1;
            if (end == 0) return null;
            var n = new Node { name = Encoding.ASCII.GetString(d, (int)o, nl) }; o += nl;
            for (long i = 0; i < nprop; i++) n.props.Add(ReadProp(d, ref o));
            while (o < end)
            {
                var k = ReadNode(d, ref o, big);
                if (k == null) break;
                n.kids.Add(k);
            }
            o = end;
            return n;
        }

        static object ReadProp(byte[] d, ref long o)
        {
            char t = (char)d[o]; o += 1; int p = (int)o;
            switch (t)
            {
                case 'Y': o += 2; return (long)BitConverter.ToInt16(d, p);
                case 'C': o += 1; return d[p] != 0;
                case 'I': o += 4; return (long)BitConverter.ToInt32(d, p);
                case 'F': o += 4; return (double)BitConverter.ToSingle(d, p);
                case 'D': o += 8; return BitConverter.ToDouble(d, p);
                case 'L': o += 8; return BitConverter.ToInt64(d, p);
                case 'S':
                case 'R':
                    {
                        int n = BitConverter.ToInt32(d, p); o += 4 + n;
                        if (t == 'S') return Encoding.UTF8.GetString(d, p + 4, n);
                        var b = new byte[n]; Buffer.BlockCopy(d, p + 4, b, 0, n); return b;
                    }
                case 'f': case 'd': case 'l': case 'i': case 'b':
                    {
                        int count = BitConverter.ToInt32(d, p), enc = BitConverter.ToInt32(d, p + 4), clen = BitConverter.ToInt32(d, p + 8);
                        var raw = new byte[clen]; Buffer.BlockCopy(d, p + 12, raw, 0, clen);
                        o += 12 + clen;
                        return new Arr { t = t, count = count, enc = enc, raw = raw };
                    }
            }
            throw new Exception("FBX: unknown property type '" + t + "' at " + (o - 1));
        }

        static byte[] Inflate(Arr a)
        {
            if (a.enc != 1) return a.raw;
            // zlib = 2-byte header + deflate stream (+ adler32)
            using (var ms = new MemoryStream(a.raw, 2, a.raw.Length - 2))
            using (var ds = new DeflateStream(ms, CompressionMode.Decompress))
            using (var outp = new MemoryStream())
            {
                ds.CopyTo(outp);
                return outp.ToArray();
            }
        }

        static double[] Doubles(object prop)
        {
            if (!(prop is Arr a)) return new double[0];
            var b = Inflate(a);
            var r = new double[a.count];
            for (int i = 0; i < a.count; i++)
                switch (a.t)
                {
                    case 'f': r[i] = BitConverter.ToSingle(b, i * 4); break;
                    case 'd': r[i] = BitConverter.ToDouble(b, i * 8); break;
                    case 'l': r[i] = BitConverter.ToInt64(b, i * 8); break;
                    case 'i': r[i] = BitConverter.ToInt32(b, i * 4); break;
                    default: r[i] = b[i]; break;
                }
            return r;
        }

        static Dictionary<string, List<object>> P70(Node n)
        {
            var o = new Dictionary<string, List<object>>();
            var pp = n.Get("Properties70");
            if (pp != null)
                foreach (var p in pp.kids)
                    if (p.props.Count > 0 && p.props[0] is string nm) o[nm] = p.props.Count > 4 ? p.props.GetRange(4, p.props.Count - 4) : new List<object>();
            return o;
        }

        static D3 Vec(Dictionary<string, List<object>> p, string k, D3 def)
        {
            if (!p.TryGetValue(k, out var l) || l.Count < 3) return def;
            return new D3(Num(l[0]), Num(l[1]), Num(l[2]));
        }
        static double Num(object o) => o is double d ? d : o is long L ? L : 0;

        static string ObjName(Node o)
        {
            string s = o.props.Count > 1 && o.props[1] is string str ? str : "";
            int z = s.IndexOf('\0'); if (z >= 0) s = s.Substring(0, z);
            return s;
        }

        /// <summary>Bone name without namespace / armature prefixes ("mixamorig:Hips" -> "Hips", "Armature|Hips" -> "Hips").</summary>
        public static string Clean(string n)
        {
            int c = Math.Max(n.LastIndexOf(':'), n.LastIndexOf('|'));
            return c >= 0 ? n.Substring(c + 1) : n;
        }

        // ------------------------------------------------------------------ bone name map (source -> target humanoid names)
        static readonly Dictionary<string, string> Alias = BuildAlias();
        static Dictionary<string, string> BuildAlias()
        {
            var m = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            void A(string target, params string[] names) { foreach (var n in names) m[n] = target; }
            A("Hips", "Hips", "pelvis", "DEF-spine", "root_hips", "J_Bip_C_Hips");
            A("Spine", "Spine", "spine_01", "DEF-spine.001", "J_Bip_C_Spine");
            A("Chest", "Chest", "Spine1", "spine_02", "DEF-spine.002", "J_Bip_C_Chest");
            A("UpperChest", "UpperChest", "Spine2", "spine_03", "DEF-spine.003", "J_Bip_C_UpperChest");
            A("Neck", "Neck", "neck_01", "DEF-spine.004", "J_Bip_C_Neck");
            A("Head", "Head", "head", "DEF-spine.006", "J_Bip_C_Head");
            foreach (var side in new[] { "Left", "Right" })
            {
                string l = side == "Left" ? "l" : "r", L = side == "Left" ? "L" : "R";
                A(side + "Shoulder", side + "Shoulder", "clavicle_" + l, "DEF-shoulder." + L, "J_Bip_" + L + "_Shoulder");
                A(side + "UpperArm", side + "UpperArm", side + "Arm", "upperarm_" + l, "DEF-upper_arm." + L, "J_Bip_" + L + "_UpperArm");
                A(side + "LowerArm", side + "LowerArm", side + "ForeArm", "lowerarm_" + l, "DEF-forearm." + L, "J_Bip_" + L + "_LowerArm");
                A(side + "Hand", side + "Hand", "hand_" + l, "DEF-hand." + L, "J_Bip_" + L + "_Hand");
                A(side + "MiddleProximal", side + "MiddleProximal", side + "HandMiddle1", "middle_01_" + l, "DEF-f_middle.01." + L, "J_Bip_" + L + "_Middle1");
                A(side + "UpperLeg", side + "UpperLeg", side + "UpLeg", "thigh_" + l, "DEF-thigh." + L, "J_Bip_" + L + "_UpperLeg");
                A(side + "LowerLeg", side + "LowerLeg", side + "Leg", "calf_" + l, "DEF-shin." + L, "J_Bip_" + L + "_LowerLeg");
                A(side + "Foot", side + "Foot", "foot_" + l, "DEF-foot." + L, "J_Bip_" + L + "_Foot");
                A(side + "Toes", side + "Toes", side + "ToeBase", "ball_" + l, "DEF-toe." + L, "J_Bip_" + L + "_ToeBase");
            }
            return m;
        }

        // target bone -> child used for its rest direction
        static readonly Dictionary<string, string> DirChild = BuildDirChild();
        static Dictionary<string, string> BuildDirChild()
        {
            var d = new Dictionary<string, string> { { "Spine", "Chest" }, { "Chest", "UpperChest" }, { "UpperChest", "Neck" }, { "Neck", "Head" } };
            foreach (var s in new[] { "Left", "Right" })
            {
                d[s + "Shoulder"] = s + "UpperArm"; d[s + "UpperArm"] = s + "LowerArm"; d[s + "LowerArm"] = s + "Hand";
                d[s + "Hand"] = s + "MiddleProximal"; d[s + "UpperLeg"] = s + "LowerLeg"; d[s + "LowerLeg"] = s + "Foot"; d[s + "Foot"] = s + "Toes";
            }
            return d;
        }

        // ------------------------------------------------------------------ target rig (character model.glb, rest = identity)
        public class TargetRig
        {
            public string[] bones;                         // clip bone order (motions.json "bones")
            public Dictionary<string, D3> worldPos = new Dictionary<string, D3>();   // rest world position (glb units)
            public Dictionary<string, string> parent = new Dictionary<string, string>();

            public static TargetRig FromCharacterDir(string dir)
            {
                var rig = new TargetRig();
                var mj = Json.Parse(File.ReadAllText(Path.Combine(dir, "motions.json"))) as Dictionary<string, object>;
                var bl = mj?.L("bones") ?? throw new Exception("motions.json has no bone list");
                rig.bones = new string[bl.Count];
                for (int i = 0; i < bl.Count; i++) rig.bones[i] = bl[i] as string;

                var b = File.ReadAllBytes(Path.Combine(dir, "model.glb"));
                int jl = BitConverter.ToInt32(b, 12);
                var j = Json.Parse(Encoding.UTF8.GetString(b, 20, jl)) as Dictionary<string, object>;
                var nodes = j.L("nodes");
                var par = new int[nodes.Count]; for (int i = 0; i < par.Length; i++) par[i] = -1;
                for (int i = 0; i < nodes.Count; i++)
                {
                    var ch = (nodes[i] as Dictionary<string, object>).L("children");
                    if (ch != null) foreach (var c in ch) par[(int)(double)c] = i;
                }
                for (int i = 0; i < nodes.Count; i++)
                {
                    var nd = nodes[i] as Dictionary<string, object>;
                    string name = nd.S("name");
                    if (name == null) continue;
                    var p = new D3(0, 0, 0);
                    for (int k = i; k >= 0; k = par[k])
                    {
                        var tr = JsonExt.Floats((nodes[k] as Dictionary<string, object>).Get("translation"));
                        if (tr != null && tr.Length >= 3) p = p + new D3(tr[0], tr[1], tr[2]);
                    }
                    rig.worldPos[name] = p;
                    rig.parent[name] = par[i] >= 0 ? (nodes[par[i]] as Dictionary<string, object>).S("name") : null;
                }
                return rig;
            }
        }

        // ------------------------------------------------------------------ source skeleton + curves
        class Bone
        {
            public string name, parent;
            public D3 pre, r0, t0; public int order;
            public double[][] kt = new double[6][], kv = new double[6][];   // 0..2 rotation xyz, 3..5 translation xyz
        }

        const double Tick = 46186158000.0;

        static double Interp(double t, double[] kt, double[] kv)
        {
            int n = Math.Min(kt.Length, kv.Length);
            if (n == 0) return 0;
            if (t <= kt[0]) return kv[0];
            if (t >= kt[n - 1]) return kv[n - 1];
            int lo = 0, hi = n - 1;
            while (hi - lo > 1) { int mid = (lo + hi) >> 1; if (kt[mid] <= t) lo = mid; else hi = mid; }
            double a = (t - kt[lo]) / Math.Max(1e-12, kt[hi] - kt[lo]);
            return kv[lo] + (kv[hi] - kv[lo]) * a;
        }

        /// <summary>Converts one FBX file. Returns the clip object (dur, loop, q, hips, stride, source) or throws.
        /// info = short human-readable summary (frames, mapped bones).</summary>
        public static Dictionary<string, object> Convert(string fbxPath, TargetRig rig, bool loop, out string info)
        {
            var root = ReadFbx(File.ReadAllBytes(fbxPath), out int ver);
            var objsNode = root.Get("Objects") ?? throw new Exception("FBX has no Objects");
            var conNode = root.Get("Connections") ?? throw new Exception("FBX has no Connections");
            var objs = new Dictionary<long, Node>();
            foreach (var o in objsNode.kids) if (o.props.Count > 0 && o.props[0] is long id) objs[id] = o;

            var bones = new Dictionary<long, Bone>();
            var byName = new Dictionary<string, Bone>();
            foreach (var kv in objs)
            {
                if (kv.Value.name != "Model") continue;
                var p = P70(kv.Value);
                var b = new Bone
                {
                    name = Clean(ObjName(kv.Value)),
                    pre = Vec(p, "PreRotation", new D3(0, 0, 0)),
                    r0 = Vec(p, "Lcl Rotation", new D3(0, 0, 0)),
                    t0 = Vec(p, "Lcl Translation", new D3(0, 0, 0)),
                    order = p.TryGetValue("RotationOrder", out var ro) && ro.Count > 0 ? (int)Num(ro[0]) : 0,
                };
                bones[kv.Key] = b;
                if (!byName.ContainsKey(b.name)) byName[b.name] = b;
            }
            var curveNodeOf = new Dictionary<long, (Bone b, int off)>();
            var curves = new List<(long curve, long cn, string axis)>();
            foreach (var c in conNode.kids)
            {
                if (c.props.Count < 3 || !(c.props[0] is string typ) || !(c.props[1] is long ch) || !(c.props[2] is long pa)) continue;
                string prop = c.props.Count > 3 ? c.props[3] as string : null;
                if (typ == "OO" && bones.TryGetValue(ch, out var cb) && bones.TryGetValue(pa, out var pb)) cb.parent = pb.name;
                if (typ == "OP" && objs.TryGetValue(ch, out var co) && co.name == "AnimationCurveNode" && bones.TryGetValue(pa, out var mb))
                {
                    if (prop == "Lcl Rotation") curveNodeOf[ch] = (mb, 0);
                    else if (prop == "Lcl Translation") curveNodeOf[ch] = (mb, 3);
                }
                if (typ == "OP" && objs.TryGetValue(ch, out var cv) && cv.name == "AnimationCurve") curves.Add((ch, pa, prop));
            }
            double end = 0;
            foreach (var (curve, cn, axis) in curves)
            {
                if (!curveNodeOf.TryGetValue(cn, out var tgt)) continue;
                int ax = axis == "d|X" ? 0 : axis == "d|Y" ? 1 : axis == "d|Z" ? 2 : -1;
                if (ax < 0) continue;
                var o = objs[curve];
                var ktn = o.Get("KeyTime"); var kvn = o.Get("KeyValueFloat");
                if (ktn == null || kvn == null || ktn.props.Count == 0 || kvn.props.Count == 0) continue;
                var kt = Doubles(ktn.props[0]); var kvals = Doubles(kvn.props[0]);
                for (int i = 0; i < kt.Length; i++) kt[i] /= Tick;
                tgt.b.kt[tgt.off + ax] = kt; tgt.b.kv[tgt.off + ax] = kvals;
                if (kt.Length > 0) end = Math.Max(end, kt[kt.Length - 1]);
            }
            if (end <= 0) end = 1;

            // map: target bone -> source bone
            var src = new Dictionary<string, Bone>();
            foreach (var b in byName.Values)
                if (Alias.TryGetValue(b.name, out var tn) && !src.ContainsKey(tn)) src[tn] = b;
            if (!src.ContainsKey("Hips")) throw new Exception("no hips bone found (bone names: " + string.Join(", ", Take(byName.Keys, 12)) + "...)");
            int mapped = 0; foreach (var tb in rig.bones) if (src.ContainsKey(tb)) mapped++;
            if (mapped < 10) throw new Exception("only " + mapped + " bones matched the humanoid map (bone names: " + string.Join(", ", Take(byName.Keys, 12)) + "...)");

            // FK order (parents first)
            var order = new List<Bone>(); var seen = new HashSet<Bone>();
            void Visit(Bone b)
            {
                if (seen.Contains(b)) return;
                seen.Add(b);
                if (b.parent != null && byName.TryGetValue(b.parent, out var pb)) Visit(pb);
                order.Add(b);
            }
            foreach (var b in byName.Values) Visit(b);

            var G = new Dictionary<Bone, DQ>(); var P = new Dictionary<Bone, D3>();
            var Gr = new Dictionary<Bone, DQ>(); var Pr = new Dictionary<Bone, D3>();
            void FK(double t, bool rest, Dictionary<Bone, DQ> g, Dictionary<Bone, D3> pos)
            {
                foreach (var b in order)
                {
                    var e = b.r0; var tr = b.t0;
                    if (!rest)
                    {
                        if (b.kt[0] != null) e.x = Interp(t, b.kt[0], b.kv[0]);
                        if (b.kt[1] != null) e.y = Interp(t, b.kt[1], b.kv[1]);
                        if (b.kt[2] != null) e.z = Interp(t, b.kt[2], b.kv[2]);
                        if (b.kt[3] != null) tr.x = Interp(t, b.kt[3], b.kv[3]);
                        if (b.kt[4] != null) tr.y = Interp(t, b.kt[4], b.kv[4]);
                        if (b.kt[5] != null) tr.z = Interp(t, b.kt[5], b.kv[5]);
                    }
                    var R = DQ.Euler(b.pre, 0) * DQ.Euler(e, b.order);
                    if (b.parent != null && byName.TryGetValue(b.parent, out var pb) && g.ContainsKey(pb))
                    { g[b] = g[pb] * R; pos[b] = pos[pb] + g[pb].Rot(tr); }
                    else { g[b] = R; pos[b] = tr; }
                }
            }
            FK(0, true, Gr, Pr);

            // per target bone correction: target rest direction -> source rest direction (world)
            var C = new Dictionary<string, DQ>();
            foreach (var tb in rig.bones)
            {
                C[tb] = DQ.I;
                if (!src.TryGetValue(tb, out var sb) || !DirChild.TryGetValue(tb, out var tc)) continue;
                // first descendant (along the chain) that exists in both skeletons
                string c = tc; Bone sc = null;
                for (int guard = 0; c != null && guard < 4; guard++)
                {
                    if (src.TryGetValue(c, out sc) && rig.worldPos.ContainsKey(c) && rig.worldPos.ContainsKey(tb)) break;
                    sc = null; DirChild.TryGetValue(c, out var nx); c = nx;
                }
                if (sc == null) continue;
                var ds = Pr[sc] - Pr[sb]; var dt = rig.worldPos[c] - rig.worldPos[tb];
                if (ds.Len() < 1e-9 || dt.Len() < 1e-9) continue;
                C[tb] = DQ.FromTo(dt, ds);
            }

            var hipsSrc = src["Hips"];
            double hipT = rig.worldPos.TryGetValue("Hips", out var hp) ? hp.y : 1.0;
            double hipS = Pr[hipsSrc].y; if (Math.Abs(hipS) < 1e-6) hipS = 1;
            double legS = hipT / hipS;    // source units -> target glb units

            const int fps = 30;
            int n = Math.Max(2, (int)Math.Round(end * fps));
            var Q = new List<object>(n); var H = new double[n][]; var sep = new double[n];
            var Gt = new Dictionary<string, DQ>();
            src.TryGetValue("LeftFoot", out var lf); src.TryGetValue("RightFoot", out var rf);
            for (int f = 0; f < n; f++)
            {
                double t = f / (double)fps;
                FK(t, false, G, P);
                Gt.Clear();
                var row = new List<object>(rig.bones.Length * 4);
                foreach (var tb in rig.bones)
                {
                    rig.parent.TryGetValue(tb, out var tp);
                    DQ w;
                    if (src.TryGetValue(tb, out var sb)) w = G[sb] * Gr[sb].Inv() * C[tb];
                    else w = tp != null && Gt.TryGetValue(tp, out var pw) ? pw : DQ.I;
                    Gt[tb] = w;
                    var pq = tp != null && Gt.TryGetValue(tp, out var pp) ? pp : DQ.I;
                    var l = pq.Inv() * w;
                    double len = Math.Sqrt(l.x * l.x + l.y * l.y + l.z * l.z + l.w * l.w);
                    row.Add(R5(l.x / len)); row.Add(R5(l.y / len)); row.Add(R5(l.z / len)); row.Add(R5(l.w / len));
                }
                Q.Add(row);
                var dh = (P[hipsSrc] - Pr[hipsSrc]) * legS;
                H[f] = new[] { dh.x, dh.y, dh.z };
                sep[f] = lf != null && rf != null ? (P[lf].z - P[rf].z) * legS : 0;
            }
            double mx = 0, mz = 0; for (int f = 0; f < n; f++) { mx += H[f][0]; mz += H[f][2]; }
            mx /= n; mz /= n;
            var hips = new List<object>(n);
            for (int f = 0; f < n; f++) hips.Add(new List<object> { R4(H[f][0] - mx), R4(H[f][1]), R4(H[f][2] - mz) });
            double smin = double.MaxValue, smax = double.MinValue; foreach (var s in sep) { smin = Math.Min(smin, s); smax = Math.Max(smax, s); }

            info = $"{n} frames, {n / (double)fps:0.00} s, {mapped}/{rig.bones.Length} bones mapped, FBX {ver}";
            return new Dictionary<string, object>
            {
                { "dur", Math.Round(n / (double)fps, 4) }, { "loop", loop }, { "q", Q }, { "hips", hips },
                { "stride", Math.Round(smax - smin, 3) }, { "source", Path.GetFileName(fbxPath) },
            };
        }

        static double R5(double v) => Math.Round(v, 5);
        static double R4(double v) => Math.Round(v, 4);
        static IEnumerable<string> Take(IEnumerable<string> e, int n) { foreach (var s in e) { if (n-- <= 0) yield break; yield return s; } }

        /// <summary>Guess whether a clip should loop from its name (idles, walks, runs, talking...).</summary>
        public static bool GuessLoop(string name)
        {
            string s = (name ?? "").ToLowerInvariant();
            return s.Contains("idle") || s.Contains("walk") || s.Contains("run") || s.Contains("jog") || s.Contains("talk") ||
                   s.Contains("dance") || s.Contains("breath") || s.Contains("loop") || s.Contains("sustained");
        }
    }
}
