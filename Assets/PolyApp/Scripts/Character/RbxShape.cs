// [rbx shape] Body / hair / outfit shaping for Roblox characters ONLY (profile "type": "roblox").
// Settings live in Documents/PolyApp/Characters/<key>/shape.json (the bundled model.glb is never changed); a character
// without that file loads exactly as before. The Paint studio's Body / Hair / Outfit tabs (Edit/PaintStudio.Rbx.cs) edit
// them, PolyCharacter.Init applies them at load (RbxRig.ApplyTo).
// How: the rest mesh is reshaped ONCE at load (vertices + joint positions + bind poses), bone rotations are never
// touched, so every clip plays as before on the new proportions (no bone scale = no shear when a limb bends).
//   body    : every bone gets a stretch (length along the bone, thickness across it); joints follow their parent's stretch
//   pieces  : each OBJ material group is a piece (hair, hat, shirt, pants ... and the bare body parts). Per piece: hide,
//             loosen / tighten (along the normals, cm), tint; rigid pieces (hair, hat, neck item: all on one bone) also
//             size / move / tilt; hair also length (below the chin only)
//   nudges  : the Fit brush: {piece, centre + radius in REST space, along the normal (out / in) or a fixed direction}
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace PolyApp
{
    public class RbxShape
    {
        public struct Def
        {
            public string key, label, group, tip; public float min, max, def;
            public Def(string k, string l, string g, float mn, float mx, string t) { key = k; label = l; group = g; min = mn; max = mx; def = 1f; tip = t; }
        }
        /// <summary>Body sliders (all multipliers, 1 = as exported).</summary>
        public static readonly Def[] BodyDefs =
        {
            new Def("height", "Height", "Size", 0.6f, 1.6f, "The whole character taller / shorter (1.5 = a 9 ft giantess)"),
            new Def("width", "Body width", "Size", 0.7f, 1.5f, "Torso wider / slimmer (arms and legs follow a little)"),
            new Def("depth", "Body depth", "Size", 0.7f, 1.5f, "Torso thicker / flatter, front to back"),
            new Def("torsoLen", "Torso length", "Torso", 0.8f, 1.3f, "Longer / shorter upper body"),
            new Def("shoulders", "Shoulders", "Torso", 0.75f, 1.4f, "Shoulder and chest width"),
            new Def("waist", "Waist", "Torso", 0.7f, 1.4f, "Waist width"),
            new Def("hips", "Hips", "Torso", 0.75f, 1.4f, "Hip width (the legs move with it)"),
            new Def("armLen", "Arm length", "Arms", 0.75f, 1.3f, "Longer / shorter arms"),
            new Def("armThick", "Arm thickness", "Arms", 0.6f, 1.6f, "Thicker / thinner arms"),
            new Def("handSize", "Hand size", "Arms", 0.6f, 1.6f, "Bigger / smaller hands"),
            new Def("legLen", "Leg length", "Legs", 0.75f, 1.35f, "Longer / shorter legs"),
            new Def("legThick", "Leg thickness", "Legs", 0.6f, 1.6f, "Thicker / thinner legs"),
            new Def("footSize", "Foot size", "Legs", 0.6f, 1.6f, "Bigger / smaller feet"),
            new Def("headSize", "Head size", "Head", 0.6f, 1.8f, "Bigger / smaller head (hair, hat and face follow)"),
            new Def("headWidth", "Head width", "Head", 0.8f, 1.3f, "Wider / narrower head"),
        };
        public static Def? FindDef(string key) { foreach (var d in BodyDefs) if (d.key == key) return d; return null; }

        public class Piece
        {
            public bool hide; public float puff, size = 1f, len = 1f, tilt; public Vector3 move; public Color tint = Color.white;
            public bool HasTransform => size != 1f || len != 1f || tilt != 0f || move != Vector3.zero;
            public bool HasTint => Mathf.Abs(tint.r - 1f) + Mathf.Abs(tint.g - 1f) + Mathf.Abs(tint.b - 1f) > 0.004f;
            public bool IsDefault => !hide && puff == 0f && !HasTransform && !HasTint;
        }
        public class Nudge { public string piece; public Vector3 c; public float r; public bool normal; public Vector3 v; }   // normal: v.x = metres along the normal

        public readonly Dictionary<string, float> body = new Dictionary<string, float>();
        public readonly Dictionary<string, Piece> pieces = new Dictionary<string, Piece>();
        public readonly List<Nudge> nudges = new List<Nudge>();

        public float B(string k) => body.TryGetValue(k, out var v) ? v : 1f;
        public void SetB(string k, float v) { if (Mathf.Abs(v - 1f) < 1e-4f) body.Remove(k); else body[k] = Mathf.Round(v * 1000f) / 1000f; }
        public Piece Get(string id) => id != null && pieces.TryGetValue(id, out var p) ? p : null;
        public Piece Edit(string id) { if (!pieces.TryGetValue(id, out var p)) pieces[id] = p = new Piece(); return p; }
        public int NudgeCount(string id) { int n = 0; foreach (var g in nudges) if (g.piece == id) n++; return n; }
        public bool IsDefault { get { if (body.Count > 0 || nudges.Count > 0) return false; foreach (var p in pieces.Values) if (!p.IsDefault) return false; return true; } }

        // ---------------------------------------------------------------- file
        public static string PathFor(string key) => Path.Combine(PolyPaths.UserRoot, "Characters", key ?? "", "shape.json");

        static readonly Dictionary<string, (long ticks, bool rbx)> typeCache = new Dictionary<string, (long, bool)>();
        /// <summary>profile.json "type": "roblox" (cached per file time).</summary>
        public static bool IsRoblox(string key)
        {
            try
            {
                if (string.IsNullOrEmpty(key)) return false;
                string pp = Path.Combine(PolyPaths.Character(key), "profile.json");
                if (!File.Exists(pp)) return false;
                long tk = File.GetLastWriteTimeUtc(pp).Ticks;
                if (typeCache.TryGetValue(key, out var c) && c.ticks == tk) return c.rbx;
                bool r = (Json.Parse(File.ReadAllText(pp)) as Dictionary<string, object>).S("type", "") == "roblox";
                typeCache[key] = (tk, r); return r;
            }
            catch { return false; }
        }

        /// <summary>The saved shape of a character, or null when there is none (= exactly as exported).</summary>
        public static RbxShape Load(string key)
        {
            try { string p = PathFor(key); return File.Exists(p) ? FromJson(File.ReadAllText(p)) : null; }
            catch (Exception e) { Debug.LogWarning("[PolyApp] [rbx shape] " + key + ": shape.json not read: " + e.Message); return null; }
        }

        /// <summary>Writes shape.json (the previous one goes to backup/). An all-default shape removes the file (kept in backup/).</summary>
        public string Save(string key)
        {
            string p = PathFor(key), dir = Path.GetDirectoryName(p);
            Directory.CreateDirectory(dir);
            if (File.Exists(p))
            {
                string bk = Path.Combine(dir, "backup"); Directory.CreateDirectory(bk);
                string dst = Path.Combine(bk, "shape." + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".json");
                if (IsDefault) File.Move(p, dst); else File.Copy(p, dst, true);
            }
            if (!IsDefault) File.WriteAllText(p, ToJson());
            return p;
        }

        static double R(float v) => Math.Round(v, 4);
        static List<object> V3(Vector3 v) => new List<object> { R(v.x), R(v.y), R(v.z) };
        static Vector3 V3(object o) { var f = JsonExt.Floats(o); return f != null && f.Length >= 3 ? new Vector3(f[0], f[1], f[2]) : Vector3.zero; }

        public string ToJson()
        {
            var d = new Dictionary<string, object> { { "v", 1.0 } };
            if (body.Count > 0) { var b = new Dictionary<string, object>(); foreach (var def in BodyDefs) if (body.TryGetValue(def.key, out var v)) b[def.key] = R(v); d["body"] = b; }
            var ps = new Dictionary<string, object>();
            var ids = new List<string>(pieces.Keys); ids.Sort(string.CompareOrdinal);
            foreach (var id in ids)
            {
                var p = pieces[id]; if (p.IsDefault) continue;
                var o = new Dictionary<string, object>();
                if (p.hide) o["hide"] = true;
                if (p.puff != 0f) o["puff"] = R(p.puff);
                if (p.size != 1f) o["size"] = R(p.size);
                if (p.len != 1f) o["len"] = R(p.len);
                if (p.tilt != 0f) o["tilt"] = R(p.tilt);
                if (p.move != Vector3.zero) o["move"] = V3(p.move);
                if (p.HasTint) o["tint"] = ColorUtility.ToHtmlStringRGB(p.tint);
                ps[id] = o;
            }
            if (ps.Count > 0) d["pieces"] = ps;
            if (nudges.Count > 0)
            {
                var l = new List<object>();
                foreach (var g in nudges)
                {
                    var o = new Dictionary<string, object> { { "p", g.piece }, { "c", V3(g.c) }, { "r", R(g.r) } };
                    if (g.normal) o["n"] = R(g.v.x); else o["v"] = V3(g.v);
                    l.Add(o);
                }
                d["nudges"] = l;
            }
            return Json.Write(d, true);
        }

        public static RbxShape FromJson(string json)
        {
            var s = new RbxShape();
            var d = Json.Parse(json) as Dictionary<string, object>; if (d == null) return s;
            if (d.O("body") is Dictionary<string, object> b)
                foreach (var def in BodyDefs) if (b.Has(def.key)) s.SetB(def.key, Mathf.Clamp(b.F(def.key, 1f), def.min, def.max));
            if (d.O("pieces") is Dictionary<string, object> ps)
                foreach (var kv in ps)
                {
                    if (!(kv.Value is Dictionary<string, object> o)) continue;
                    var p = new Piece { hide = o.B("hide"), puff = o.F("puff"), size = o.F("size", 1f), len = o.F("len", 1f), tilt = o.F("tilt") };
                    if (o.Has("move")) p.move = V3(o.Get("move"));
                    if (o.S("tint") is string ts && ColorUtility.TryParseHtmlString("#" + ts.TrimStart('#'), out var tc)) p.tint = new Color(tc.r, tc.g, tc.b, 1f);
                    if (p.size <= 0.01f) p.size = 1f; if (p.len <= 0.01f) p.len = 1f;
                    s.pieces[kv.Key] = p;
                }
            if (d.L("nudges") is List<object> nl)
                foreach (var no in nl)
                {
                    if (!(no is Dictionary<string, object> o) || o.S("p") == null) continue;
                    var g = new Nudge { piece = o.S("p"), c = V3(o.Get("c")), r = o.F("r") };
                    if (o.Has("n")) { g.normal = true; g.v = new Vector3(o.F("n"), 0, 0); } else g.v = V3(o.Get("v"));
                    if (g.r > 0f) s.nudges.Add(g);
                }
            return s;
        }
    }

    /// <summary>[rbx shape] The rest mesh of one Roblox character split into pieces + the maths that reshapes it.</summary>
    public class RbxRig
    {
        public class PieceInfo
        {
            public string id, label, kind;        // kind: hair | head (hat, face item) | outfit | body | face (the photographed face plate)
            public int sub, mat = -1, rigidBone = -1;
            public bool headItem;                 // rigid on the head: sized / moved around the head centre
            public Vector3 center; public int[] verts; public string mirrorId;
        }
        public Vector3[] rest, restN; public BoneWeight[] bw;
        public readonly List<PieceInfo> pieces = new List<PieceInfo>();
        public string[] boneNames; public int[] parent, order; public Vector3[] bonePos, axis;
        public int head = -1; public Vector3 headCenter; public float headY, unit = 0.01f, minY0, maxY0;   // unit = 1 cm on a 1.8 m character
        // result of Compute
        public Vector3[] pos, nrm, newBone; public float minY, maxY;
        Matrix4x4[] M, MI; Vector3[] nd;

        public PieceInfo ById(string id) { if (id != null) foreach (var p in pieces) if (p.id == id) return p; return null; }
        public PieceInfo BySub(int sub) { foreach (var p in pieces) if (p.sub == sub) return p; return null; }

        static readonly string[] PartSuffix = { "leftupperarm", "rightupperarm", "leftlowerarm", "rightlowerarm", "lefthand", "righthand", "leftupperleg", "rightupperleg",
            "leftlowerleg", "rightlowerleg", "leftfoot", "rightfoot", "uppertorso", "lowertorso", "humanoidrootpart", "torso", "head", "handle" };
        static string TypeOf(string mat)
        {
            string s = mat ?? ""; if (s.EndsWith("Mtl", StringComparison.Ordinal)) s = s.Substring(0, s.Length - 3);
            s = s.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
            int i = 3; while (i < s.Length && char.IsDigit(s[i])) i++;
            s = (i <= s.Length ? s.Substring(i) : "").Replace("_", "").ToLowerInvariant();
            foreach (var suf in PartSuffix) if (s.Length > suf.Length && s.EndsWith(suf, StringComparison.Ordinal)) { s = s.Substring(0, s.Length - suf.Length); break; }
            return s.Length > 0 ? s : "item";
        }
        static string Nice(string type)
        {
            switch (type)
            {
                case "dressskirt": return "Dress / skirt"; case "tshirt": return "T-shirt"; case "leftshoe": return "Left shoe"; case "rightshoe": return "Right shoe";
                case "face": return "Face item"; case "neck": return "Neck item"; case "front": return "Front item"; case "back": return "Back item";
                case "waist": return "Waist item"; case "shoulder": return "Shoulder item"; case "eyebrow": return "Eyebrows"; case "eyelash": return "Eyelashes";
            }
            return char.ToUpperInvariant(type[0]) + type.Substring(1);
        }
        static string Spaced(string bone)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < bone.Length; i++) { if (i > 0 && char.IsUpper(bone[i])) sb.Append(' '); sb.Append(i == 0 ? bone[i] : char.ToLowerInvariant(bone[i])); }
            return sb.ToString();
        }

        public static RbxRig Build(SkinnedMeshRenderer smr, GlbModel model)
        {
            var mesh = smr ? smr.sharedMesh : null; if (mesh == null) return null;
            var r = new RbxRig { rest = mesh.vertices, restN = mesh.normals, bw = mesh.boneWeights };
            int n = r.rest.Length; if (n == 0 || r.bw == null || r.bw.Length != n) return null;
            if (r.restN == null || r.restN.Length != n) { r.restN = new Vector3[n]; for (int i = 0; i < n; i++) r.restN[i] = Vector3.up; }
            var bones = smr.bones; var bp = mesh.bindposes; int nb = bones.Length; if (nb == 0 || bp.Length != nb) return null;
            r.boneNames = new string[nb]; r.parent = new int[nb]; r.bonePos = new Vector3[nb]; r.axis = new Vector3[nb];
            for (int b = 0; b < nb; b++)
            {
                r.boneNames[b] = bones[b] ? bones[b].name : "";
                r.bonePos[b] = bp[b].inverse.MultiplyPoint3x4(Vector3.zero);
                r.parent[b] = bones[b] && bones[b].parent ? Array.IndexOf(bones, bones[b].parent) : -1;
            }
            // parents before children
            var depth = new int[nb]; for (int b = 0; b < nb; b++) { int d = 0, p = r.parent[b]; while (p >= 0 && d < 64) { d++; p = r.parent[p]; } depth[b] = d; }
            r.order = new int[nb]; for (int b = 0; b < nb; b++) r.order[b] = b;
            Array.Sort(r.order, (a, b) => depth[a] != depth[b] ? depth[a].CompareTo(depth[b]) : a.CompareTo(b));
            for (int b = 0; b < nb; b++)
            {
                string nm = r.boneNames[b]; r.axis[b] = Vector3.down;
                if (!(nm.EndsWith("UpperArm") || nm.EndsWith("LowerArm") || nm.EndsWith("UpperLeg") || nm.EndsWith("LowerLeg"))) continue;
                for (int c = 0; c < nb; c++) if (r.parent[c] == b) { var a = r.bonePos[c] - r.bonePos[b]; if (a.sqrMagnitude > 1e-10f) r.axis[b] = a.normalized; break; }
            }
            r.head = Array.IndexOf(r.boneNames, "Head");
            r.minY0 = float.MaxValue; r.maxY0 = float.MinValue;
            for (int i = 0; i < n; i++) { float y = r.rest[i].y; if (y < r.minY0) r.minY0 = y; if (y > r.maxY0) r.maxY0 = y; }
            r.unit = Mathf.Max(1e-4f, (r.maxY0 - r.minY0) / 180f);

            // ---- pieces: one per sub-mesh (= one OBJ material group) ----
            var owner = new int[n]; for (int i = 0; i < n; i++) owner[i] = -1;
            var sm = smr.sharedMaterials; var usedId = new HashSet<string>(); var labelCount = new Dictionary<string, int>();
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                var tris = mesh.GetTriangles(s); var vl = new List<int>();
                foreach (int v in tris) if (owner[v] < 0) { owner[v] = s; vl.Add(v); }
                if (vl.Count == 0) continue;
                var pi = new PieceInfo { sub = s, verts = vl.ToArray() };
                var wsum = new float[nb]; Vector3 mn = r.rest[vl[0]], mx = mn;
                foreach (int v in vl)
                {
                    var w = r.bw[v]; wsum[w.boneIndex0] += w.weight0; wsum[w.boneIndex1] += w.weight1; wsum[w.boneIndex2] += w.weight2; wsum[w.boneIndex3] += w.weight3;
                    mn = Vector3.Min(mn, r.rest[v]); mx = Vector3.Max(mx, r.rest[v]);
                }
                pi.center = (mn + mx) * 0.5f;
                int top = 0; for (int b = 1; b < nb; b++) if (wsum[b] > wsum[top]) top = b;
                if (wsum[top] >= 0.995f * vl.Count) pi.rigidBone = top;
                pi.headItem = pi.rigidBone >= 0 && pi.rigidBone == r.head;
                pi.mat = s < sm.Length && sm[s] != null && model != null && model.materials != null ? Array.IndexOf(model.materials, sm[s]) : -1;
                string mat = pi.mat >= 0 && model.materialNames != null && pi.mat < model.materialNames.Length ? model.materialNames[pi.mat] ?? "" : "";
                if (mat == "RbxFace") { pi.kind = "face"; pi.id = "RbxFace"; pi.label = "Face"; }
                else if (mat.StartsWith("Acc", StringComparison.Ordinal))
                {
                    string type = TypeOf(mat);
                    pi.kind = type.Contains("hair") ? "hair" : pi.headItem ? "head" : "outfit";
                    pi.id = mat.EndsWith("Mtl", StringComparison.Ordinal) ? mat.Substring(0, mat.Length - 3) : mat; pi.label = Nice(type);
                }
                else { pi.kind = "body"; pi.id = "body_" + r.boneNames[top]; pi.label = "Skin: " + Spaced(r.boneNames[top]).ToLowerInvariant(); }
                string id0 = pi.id; int k = 2; while (!usedId.Add(pi.id)) pi.id = id0 + "_" + k++;
                labelCount.TryGetValue(pi.label, out int lc); labelCount[pi.label] = lc + 1; if (lc > 0) pi.label += " " + (lc + 1);
                r.pieces.Add(pi);
            }
            foreach (var pi in r.pieces)
            {
                string m = pi.id.Contains("Left") ? pi.id.Replace("Left", "Right") : pi.id.Contains("Right") ? pi.id.Replace("Right", "Left") : null;
                if (m != null && r.ById(m) != null) pi.mirrorId = m;
            }
            // head centre (hair / hats grow around it) + the chin line (hair length starts below it)
            r.headY = r.head >= 0 ? r.bonePos[r.head].y : r.maxY0 - 30f * r.unit;
            r.headCenter = new Vector3(0, r.headY + 13f * r.unit, 0); int best = 0;
            foreach (var pi in r.pieces) if (pi.kind == "body" && pi.headItem && pi.verts.Length > best) { best = pi.verts.Length; r.headCenter = pi.center; }
            return r;
        }

        static Matrix4x4 Diag(float x, float y, float z) { var m = Matrix4x4.identity; m.m00 = x; m.m11 = y; m.m22 = z; return m; }
        /// <summary>Stretch L along the unit axis a, T across it.</summary>
        static Matrix4x4 Axial(Vector3 a, float L, float T)
        {
            var m = Diag(T, T, T); float k = L - T;
            m.m00 += k * a.x * a.x; m.m01 += k * a.x * a.y; m.m02 += k * a.x * a.z;
            m.m10 += k * a.y * a.x; m.m11 += k * a.y * a.y; m.m12 += k * a.y * a.z;
            m.m20 += k * a.z * a.x; m.m21 += k * a.z * a.y; m.m22 += k * a.z * a.z;
            return m;
        }

        /// <summary>Reshape the rest mesh: fills pos / nrm (per vertex), newBone (joint positions, mesh space), minY / maxY (shown pieces).</summary>
        public void Compute(RbxShape s)
        {
            int nb = boneNames.Length, n = rest.Length;
            if (pos == null) { pos = (Vector3[])rest.Clone(); nrm = (Vector3[])restN.Clone(); newBone = new Vector3[nb]; M = new Matrix4x4[nb]; MI = new Matrix4x4[nb]; }
            float w = s.B("width"), d = s.B("depth"), lw = Mathf.Sqrt(w), tl = s.B("torsoLen"), sh = s.B("shoulders"), wa = s.B("waist"), hp = s.B("hips");
            float hs = s.B("headSize"), hw = s.B("headWidth"), al = s.B("armLen"), at = s.B("armThick") * lw, ll = s.B("legLen"), lt = s.B("legThick") * lw;
            float hand = s.B("handSize"), foot = s.B("footSize");
            for (int b = 0; b < nb; b++)
            {
                string nm = boneNames[b]; Matrix4x4 m;
                if (nm == "Hips") m = Diag(hp * w, 1f, d);
                else if (nm == "Spine") m = Diag(wa * w, tl, d);
                else if (nm == "Chest") m = Diag((wa + sh) * 0.5f * w, tl, d);
                else if (nm == "UpperChest") m = Diag(sh * w, tl, d);
                else if (nm == "Head") m = Diag(hs * hw, hs, hs);
                else if (nm.EndsWith("Shoulder")) m = Diag(sh * w, 1f, 1f);
                else if (nm.EndsWith("UpperArm") || nm.EndsWith("LowerArm")) m = Axial(axis[b], al, at);
                else if (nm.EndsWith("Hand")) m = Diag(hand, hand, hand);
                else if (nm.EndsWith("UpperLeg") || nm.EndsWith("LowerLeg")) m = Axial(axis[b], ll, lt);
                else if (nm.EndsWith("Foot") || nm.EndsWith("Toes")) m = Diag(foot, foot, foot);
                else m = Matrix4x4.identity;
                M[b] = m; MI[b] = m.inverse.transpose;
            }
            foreach (int b in order) { int p = parent[b]; newBone[b] = p < 0 ? bonePos[b] : newBone[p] + M[p].MultiplyVector(bonePos[b] - bonePos[p]); }

            bool anyN = s.nudges.Count > 0;
            if (anyN)
            {
                if (nd == null) nd = new Vector3[n]; else Array.Clear(nd, 0, n);
                foreach (var g in s.nudges)
                {
                    var pi = ById(g.piece); float r2 = g.r * g.r; if (pi == null || r2 <= 0f) continue;
                    foreach (int v in pi.verts)
                    {
                        float d2 = (rest[v] - g.c).sqrMagnitude; if (d2 >= r2) continue;
                        float t = 1f - d2 / r2, f = t * t;
                        nd[v] += g.normal ? restN[v] * (g.v.x * f) : g.v * f;
                    }
                }
            }

            minY = float.MaxValue; maxY = float.MinValue;
            foreach (var pi in pieces)
            {
                s.pieces.TryGetValue(pi.id, out var st);
                bool xf = st != null && pi.rigidBone >= 0 && st.HasTransform, shown = st == null || !st.hide;
                Vector3 pivot = pi.headItem ? headCenter : pi.center, mv = xf ? st.move * unit : Vector3.zero;
                Quaternion rot = xf ? Quaternion.Euler(st.tilt, 0f, 0f) : Quaternion.identity;
                float puff = st != null ? st.puff * unit : 0f, size = xf ? st.size : 1f, len = xf && pi.kind == "hair" ? st.len : 1f;
                foreach (int v in pi.verts)
                {
                    Vector3 p = rest[v], nn = restN[v];
                    if (xf)
                    {
                        Vector3 q = (p - pivot) * size;
                        if (len != 1f) { float y = pivot.y + q.y; if (y < headY) q.y = headY + (y - headY) * len - pivot.y; }
                        p = pivot + rot * q + mv; nn = rot * nn;
                    }
                    if (puff != 0f) p += nn * puff;
                    if (anyN) p += nd[v];
                    var bwv = bw[v]; Vector3 P = Vector3.zero, N = Vector3.zero; int bi; float wt;
                    bi = bwv.boneIndex0; wt = bwv.weight0; if (wt > 0f) { P += wt * (newBone[bi] + M[bi].MultiplyVector(p - bonePos[bi])); N += wt * MI[bi].MultiplyVector(nn); }
                    bi = bwv.boneIndex1; wt = bwv.weight1; if (wt > 0f) { P += wt * (newBone[bi] + M[bi].MultiplyVector(p - bonePos[bi])); N += wt * MI[bi].MultiplyVector(nn); }
                    bi = bwv.boneIndex2; wt = bwv.weight2; if (wt > 0f) { P += wt * (newBone[bi] + M[bi].MultiplyVector(p - bonePos[bi])); N += wt * MI[bi].MultiplyVector(nn); }
                    bi = bwv.boneIndex3; wt = bwv.weight3; if (wt > 0f) { P += wt * (newBone[bi] + M[bi].MultiplyVector(p - bonePos[bi])); N += wt * MI[bi].MultiplyVector(nn); }
                    pos[v] = P; nrm[v] = N.sqrMagnitude > 1e-12f ? N.normalized : nn;
                    if (shown) { if (P.y < minY) minY = P.y; if (P.y > maxY) maxY = P.y; }
                }
            }
            if (minY > maxY) { minY = minY0; maxY = maxY0; }
        }

        /// <summary>Character load: reshape a freshly loaded model (rest pose) in place. False = nothing changed.</summary>
        public static bool ApplyTo(GlbModel model, RbxShape s)
        {
            if (model == null || s == null || s.IsDefault || model.skinned.Count == 0) return false;
            var smr = model.skinned[0]; var rig = Build(smr, model); if (rig == null) return false;
            rig.Compute(s);
            var mesh = smr.sharedMesh; var bones = smr.bones; var bp = mesh.bindposes;
            mesh.vertices = rig.pos; mesh.normals = rig.nrm;
            foreach (var pi in rig.pieces)
            {
                var st = s.Get(pi.id); if (st == null) continue;
                if (st.hide) mesh.SetTriangles(new int[0], pi.sub, false);
                if (st.HasTint && pi.kind != "body" && pi.kind != "face" && pi.mat >= 0 && model.materials[pi.mat])
                {
                    var m = model.materials[pi.mat];
                    foreach (var prop in new[] { "_BaseColor", "_Color" }) if (m.HasProperty(prop)) { var c = m.GetColor(prop); m.SetColor(prop, new Color(c.r * st.tint.r, c.g * st.tint.g, c.b * st.tint.b, c.a)); }
                }
            }
            // joints to their new places (rotations untouched), bind poses rebuilt for them
            Matrix4x4 m2w = Matrix4x4.identity; bool have = false;
            for (int b = 0; b < bones.Length && !have; b++) if (bones[b]) { m2w = bones[b].localToWorldMatrix * bp[b]; have = true; }
            if (!have) return false;
            foreach (int b in rig.order) if (bones[b]) bones[b].position = m2w.MultiplyPoint3x4(rig.newBone[b]);
            for (int b = 0; b < bones.Length; b++) if (bones[b]) bp[b] = bones[b].worldToLocalMatrix * m2w;
            mesh.bindposes = bp; mesh.RecalculateBounds();
            model.minY = rig.minY; model.maxY = rig.maxY;
            return true;
        }
    }
}
