// [pinky mask 2026-11-22] One-off editor tool (menu PolyApp/Test) for the doll "pinky_mask": moves the smile mask from the
// side of the hair onto the face. It only changes the mask's own vertex positions / normals (material
// VRX06_Accessory_SmileMask_01_CLOTH and its ink shell VRInk06) inside model.glb; nothing else in the file is touched.
// The model as it was is kept at TRASH FOLDER/0 - TEST FOLDER/PAINTED DOLL/dolls/pinky_mask/model (before mask on face 2026-11-22).glb
// and every run starts from that copy. "Pinky Mask Restore" puts the old model back.
// Optional numbers: PolyAppLogs/pinky_mask.json  {"y": 1.645, "rimZ": 0.06, "centerZ": 0.108, "pitch": 0, "scale": 1}
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace PolyApp.EditorTools
{
    public static class PinkyMaskTool
    {
        public const string Doll = "0 - TEST FOLDER/PAINTED DOLL/dolls/pinky_mask";
        const int MaskPrim = 20, InkPrim = 21;
        public static string Root => Path.GetDirectoryName(Application.dataPath);
        static string ModelPath => Path.Combine(Root, Doll, "model.glb");
        static string BackupPath => Path.Combine(Root, "TRASH FOLDER", Doll, "model (before mask on face 2026-11-22).glb");

        [MenuItem("PolyApp/Test/Pinky Mask Restore")]
        public static void Restore()
        {
            if (File.Exists(BackupPath)) { File.Copy(BackupPath, ModelPath, true); Log("restored the old model"); }
            else Log("no backup found, nothing done");
        }

        static void Log(string s)
        {
            Debug.Log("[PolyApp] [pinky mask] " + s);
            File.AppendAllText(Path.Combine(Root, "PolyAppLogs", "pinky_mask_log.txt"), DateTime.Now.ToString("HH:mm:ss") + " " + s + "\n");
        }

        struct Acc { public int off, stride, count; }

        [MenuItem("PolyApp/Test/Pinky Mask To Face")]
        public static void ToFace()
        {
            try
            {
                if (!File.Exists(BackupPath)) { Directory.CreateDirectory(Path.GetDirectoryName(BackupPath)); File.Copy(ModelPath, BackupPath, false); }
                var b = File.ReadAllBytes(BackupPath);
                int jl = BitConverter.ToInt32(b, 12);
                var j = Json.Parse(Encoding.UTF8.GetString(b, 20, jl)) as Dictionary<string, object>;
                int binStart = 20 + jl + 8;
                var accs = j.L("accessors"); var views = j.L("bufferViews");
                var prims = (j.L("meshes")[0] as Dictionary<string, object>).L("primitives");
                var mats = j.L("materials");
                Func<int, string, Acc> acc = (prim, key) =>
                {
                    var pr = prims[prim] as Dictionary<string, object>;
                    var a = accs[pr.O("attributes").I(key)] as Dictionary<string, object>;
                    var v = views[a.I("bufferView")] as Dictionary<string, object>;
                    return new Acc { off = binStart + v.I("byteOffset") + a.I("byteOffset"), stride = v.I("byteStride", 0) > 0 ? v.I("byteStride") : 12, count = a.I("count") };
                };
                string mn = (mats[(prims[MaskPrim] as Dictionary<string, object>).I("material")] as Dictionary<string, object>).S("name");
                if (mn == null || mn.IndexOf("SmileMask", StringComparison.Ordinal) < 0) { Log("prim " + MaskPrim + " is '" + mn + "', not the mask: nothing done"); return; }

                float cy = 1.645f, rimZ = 0.06f, centerZ = 0.108f, pitch = 0f, scale = 1f;
                string cfgPath = Path.Combine(Root, "PolyAppLogs", "pinky_mask.json");
                if (File.Exists(cfgPath) && Json.Parse(File.ReadAllText(cfgPath)) is Dictionary<string, object> cfg)
                { cy = cfg.F("y", cy); rimZ = cfg.F("rimZ", rimZ); centerZ = cfg.F("centerZ", centerZ); pitch = cfg.F("pitch", pitch); scale = cfg.F("scale", scale); }

                Acc mp = acc(MaskPrim, "POSITION"), mnr = acc(MaskPrim, "NORMAL"), ip = acc(InkPrim, "POSITION"), inr = acc(InkPrim, "NORMAL");
                var P = Read(b, mp);
                Vector3 c = Vector3.zero; foreach (var p in P) c += p; c /= P.Length;

                // the mask's own axes: thinnest direction = the way it faces
                double[,] m = new double[3, 3];
                foreach (var p in P) { var d = p - c; double[] v = { d.x, d.y, d.z }; for (int r = 0; r < 3; r++) for (int k = 0; k < 3; k++) m[r, k] += v[r] * v[k]; }
                Jacobi(m, out var ev, out var evec);
                int lo = ev[0] < ev[1] ? (ev[0] < ev[2] ? 0 : 2) : (ev[1] < ev[2] ? 1 : 2);
                Vector3 n = new Vector3((float)evec[0, lo], (float)evec[1, lo], (float)evec[2, lo]).normalized;
                if (Vector3.Dot(n, c - new Vector3(0f, 1.66f, 0f)) < 0) n = -n;
                Quaternion q = Quaternion.FromToRotation(n, Vector3.forward);

                // level it: its long / short axes onto up / across (a turn of 45 degrees at most)
                double sxx = 0, syy = 0, sxy = 0;
                foreach (var p in P) { var d = q * (p - c); sxx += d.x * d.x; syy += d.y * d.y; sxy += d.x * d.y; }
                float ang = 0.5f * Mathf.Atan2((float)(2 * sxy), (float)(sxx - syy)) * Mathf.Rad2Deg;   // major axis from +X
                float roll = 0f;
                double big = Math.Max(sxx, syy), small = Math.Min(sxx, syy);
                if (Math.Sqrt((sxx + syy + Math.Sqrt((sxx - syy) * (sxx - syy) + 4 * sxy * sxy)) / Math.Max(1e-12, sxx + syy - Math.Sqrt((sxx - syy) * (sxx - syy) + 4 * sxy * sxy))) > 1.06)
                {
                    float toX = -ang, toY = 90f - ang; if (toY > 90f) toY -= 180f;
                    roll = Mathf.Abs(toX) < Mathf.Abs(toY) ? toX : toY;
                }
                q = Quaternion.Euler(pitch, 0f, 0f) * Quaternion.AngleAxis(roll, Vector3.forward) * q;

                // where it goes: centred on the face, rim near the cheeks, the middle clear of the nose and the fringe
                float minAll = float.MaxValue, minMid = float.MaxValue;
                foreach (var p in P)
                {
                    var d = q * (p - c) * scale;
                    minAll = Mathf.Min(minAll, d.z);
                    if (d.x * d.x + d.y * d.y < 0.03f * 0.03f) minMid = Mathf.Min(minMid, d.z);
                }
                if (minMid == float.MaxValue) minMid = minAll;
                Vector3 t = new Vector3(0f, cy, Mathf.Max(rimZ - minAll, centerZ - minMid));

                Vector3 mnn = Vector3.one * 9, mxx = Vector3.one * -9;
                foreach (var a in new[] { mp, ip })
                    for (int i = 0; i < a.count; i++)
                    {
                        int o = a.off + i * a.stride;
                        var p = q * (Get(b, o) - c) * scale + t; Put(b, o, p);
                        mnn = Vector3.Min(mnn, p); mxx = Vector3.Max(mxx, p);
                    }
                foreach (var a in new[] { mnr, inr })
                    for (int i = 0; i < a.count; i++) { int o = a.off + i * a.stride; Put(b, o, (q * Get(b, o)).normalized); }

                File.WriteAllBytes(ModelPath, b);
                Log("mask moved: was centred " + c.ToString("F3") + " facing " + n.ToString("F2") + "; roll " + roll.ToString("F1") + " deg (major axis " + ang.ToString("F1") + ", spread " + Math.Sqrt(big / P.Length).ToString("F3") + " / " + Math.Sqrt(small / P.Length).ToString("F3") + "); now min " + mnn.ToString("F3") + " max " + mxx.ToString("F3") + " (y " + cy + ", rimZ " + rimZ + ", centerZ " + centerZ + ", pitch " + pitch + ", scale " + scale + ")");
            }
            catch (Exception ex) { Log("ERROR " + ex); }
        }

        static Vector3 Get(byte[] b, int o) => new Vector3(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8));
        static void Put(byte[] b, int o, Vector3 v)
        {
            Buffer.BlockCopy(BitConverter.GetBytes(v.x), 0, b, o, 4); Buffer.BlockCopy(BitConverter.GetBytes(v.y), 0, b, o + 4, 4); Buffer.BlockCopy(BitConverter.GetBytes(v.z), 0, b, o + 8, 4);
        }
        static Vector3[] Read(byte[] b, Acc a) { var r = new Vector3[a.count]; for (int i = 0; i < a.count; i++) r[i] = Get(b, a.off + i * a.stride); return r; }

        // eigenvalues / eigenvectors (columns) of a symmetric 3x3 matrix
        static void Jacobi(double[,] a, out double[] ev, out double[,] v)
        {
            v = new double[3, 3]; for (int i = 0; i < 3; i++) v[i, i] = 1;
            for (int it = 0; it < 60; it++)
            {
                int p = 0, q = 1; double mx = Math.Abs(a[0, 1]);
                if (Math.Abs(a[0, 2]) > mx) { mx = Math.Abs(a[0, 2]); p = 0; q = 2; }
                if (Math.Abs(a[1, 2]) > mx) { mx = Math.Abs(a[1, 2]); p = 1; q = 2; }
                if (mx < 1e-14) break;
                double th = 0.5 * Math.Atan2(2 * a[p, q], a[q, q] - a[p, p]), cs = Math.Cos(th), sn = Math.Sin(th);
                for (int k = 0; k < 3; k++) { double akp = a[k, p], akq = a[k, q]; a[k, p] = cs * akp - sn * akq; a[k, q] = sn * akp + cs * akq; }
                for (int k = 0; k < 3; k++) { double apk = a[p, k], aqk = a[q, k]; a[p, k] = cs * apk - sn * aqk; a[q, k] = sn * apk + cs * aqk; }
                for (int k = 0; k < 3; k++) { double vkp = v[k, p], vkq = v[k, q]; v[k, p] = cs * vkp - sn * vkq; v[k, q] = sn * vkp + cs * vkq; }
            }
            ev = new[] { a[0, 0], a[1, 1], a[2, 2] };
        }
    }
}
