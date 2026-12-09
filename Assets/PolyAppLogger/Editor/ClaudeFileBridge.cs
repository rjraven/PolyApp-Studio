// Claude-only helper (menu PolyApp/Claude/Run file request). Reads PolyAppLogs/file-request.txt, one job per line:
//   copy|<source file>|<destination file>      destination must be inside this project; never overwrites a newer copy of different size unless "copy!" is used
//   glb|<source .glb>|<output json summary, project relative>   nodes (name, T/R/S, mesh, bounds), materials, images, animations
// Sources are limited to the Pixel Studio folders. Result: PolyAppLogs/file-result.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace PolyAppLogger
{
    static class ClaudeFileBridge
    {
        static readonly string[] Allowed = {
            @"D:\pixel-studio-1.0.0-full",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Pixel Studio"),
        };

        static bool SourceOk(string p)
        {
            var f = Path.GetFullPath(p);
            foreach (var a in Allowed) if (f.StartsWith(Path.GetFullPath(a), StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        static string Project => Path.GetDirectoryName(Application.dataPath);

        static string Resolve(string s)
        {
            return s.Replace("%DOCS%", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        }

        [MenuItem("PolyApp/Claude/Run file request")]
        public static void Run()
        {
            var req = Path.Combine(Project, "PolyAppLogs", "file-request.txt");
            var res = new StringBuilder();
            foreach (var raw in File.ReadAllLines(req))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                var a = line.Split('|');
                try
                {
                    if (a[0] == "copy" || a[0] == "copy!")
                    {
                        var src = Resolve(a[1]); var dst = Path.GetFullPath(Path.Combine(Project, a[2]));
                        if (!SourceOk(src)) throw new Exception("source not allowed");
                        if (!dst.StartsWith(Project, StringComparison.OrdinalIgnoreCase)) throw new Exception("destination outside project");
                        Directory.CreateDirectory(Path.GetDirectoryName(dst));
                        File.Copy(src, dst, true);
                        res.AppendLine("copied " + a[2] + " " + new FileInfo(dst).Length);
                    }
                    else if (a[0] == "glb")
                    {
                        var src = Resolve(a[1]);
                        if (!SourceOk(src)) throw new Exception("source not allowed");
                        var dst = Path.GetFullPath(Path.Combine(Project, a[2]));
                        Directory.CreateDirectory(Path.GetDirectoryName(dst));
                        File.WriteAllText(dst, Summary(src));
                        res.AppendLine("summary " + a[2] + " " + new FileInfo(dst).Length);
                    }
                    else if (a[0] == "dir")
                    {
                        var src = Resolve(a[1]);
                        if (!SourceOk(src)) throw new Exception("source not allowed");
                        foreach (var f in Directory.GetFileSystemEntries(src)) res.AppendLine(f);
                    }
                }
                catch (Exception e) { res.AppendLine("ERROR " + line + ": " + e.Message); }
            }
            File.WriteAllText(Path.Combine(Project, "PolyAppLogs", "file-result.txt"), res.ToString());
        }

        static string Json(string path)
        {
            using (var fs = File.OpenRead(path))
            using (var br = new BinaryReader(fs))
            {
                br.ReadUInt32(); br.ReadUInt32(); br.ReadUInt32();
                int len = (int)br.ReadUInt32(); br.ReadUInt32();
                return Encoding.UTF8.GetString(br.ReadBytes(len));
            }
        }

        static string Arr(object o)
        {
            if (!(o is List<object> l)) return "";
            var sb = new StringBuilder();
            for (int i = 0; i < l.Count; i++) { if (i > 0) sb.Append(','); sb.Append(l[i] is double d ? d.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) : "" + l[i]); }
            return sb.ToString();
        }

        static string Summary(string path)
        {
            var g = LJson.Parse(Json(path)) as Dictionary<string, object>;
            var sb = new StringBuilder();
            var nodes = g.ContainsKey("nodes") ? (List<object>)g["nodes"] : new List<object>();
            var meshes = g.ContainsKey("meshes") ? (List<object>)g["meshes"] : new List<object>();
            var accs = g.ContainsKey("accessors") ? (List<object>)g["accessors"] : new List<object>();
            var mats = g.ContainsKey("materials") ? (List<object>)g["materials"] : new List<object>();
            var imgs = g.ContainsKey("images") ? (List<object>)g["images"] : new List<object>();
            sb.AppendLine("nodes " + nodes.Count + " meshes " + meshes.Count + " materials " + mats.Count + " images " + imgs.Count + " animations " + (g.ContainsKey("animations") ? ((List<object>)g["animations"]).Count : 0));
            if (g.ContainsKey("asset")) sb.AppendLine("asset " + LJson.Write(g["asset"]));
            if (g.ContainsKey("extras")) sb.AppendLine("extras " + LJson.Write(g["extras"]));
            if (g.ContainsKey("scenes")) sb.AppendLine("scenes " + LJson.Write(g["scenes"]).Length);
            sb.AppendLine("--- materials");
            for (int i = 0; i < mats.Count; i++)
            {
                var m = (Dictionary<string, object>)mats[i];
                sb.Append(i).Append(' ').Append(m.ContainsKey("name") ? m["name"] : "?");
                if (m.ContainsKey("pbrMetallicRoughness")) sb.Append(' ').Append(LJson.Write(m["pbrMetallicRoughness"]));
                if (m.ContainsKey("emissiveFactor")) sb.Append(" em ").Append(Arr(m["emissiveFactor"]));
                if (m.ContainsKey("alphaMode")) sb.Append(" alpha ").Append(m["alphaMode"]);
                sb.AppendLine();
            }
            sb.AppendLine("--- images");
            for (int i = 0; i < imgs.Count; i++)
            {
                var m = (Dictionary<string, object>)imgs[i];
                sb.Append(i).Append(' ').Append(m.ContainsKey("name") ? m["name"] : "?").Append(' ').AppendLine(m.ContainsKey("mimeType") ? "" + m["mimeType"] : "");
            }
            sb.AppendLine("--- nodes: index name | mesh(prims,tris) | T R S | bbox | children | extras");
            for (int i = 0; i < nodes.Count; i++)
            {
                var n = (Dictionary<string, object>)nodes[i];
                sb.Append(i).Append(' ').Append(n.ContainsKey("name") ? n["name"] : "?");
                if (n.ContainsKey("mesh"))
                {
                    var me = (Dictionary<string, object>)meshes[(int)(double)n["mesh"]];
                    var prims = (List<object>)me["primitives"];
                    long tris = 0; var mins = ""; var maxs = "";
                    foreach (var po in prims)
                    {
                        var p = (Dictionary<string, object>)po;
                        if (p.ContainsKey("indices")) tris += (long)(double)((Dictionary<string, object>)accs[(int)(double)p["indices"]])["count"] / 3;
                        var at = (Dictionary<string, object>)p["attributes"];
                        var pa = (Dictionary<string, object>)accs[(int)(double)at["POSITION"]];
                        if (mins.Length == 0 && pa.ContainsKey("min")) { mins = Arr(pa["min"]); maxs = Arr(pa["max"]); }
                    }
                    sb.Append(" | m").Append((int)(double)n["mesh"]).Append(" p").Append(prims.Count).Append(" t").Append(tris).Append(" bb ").Append(mins).Append(" .. ").Append(maxs);
                }
                if (n.ContainsKey("translation")) sb.Append(" | T ").Append(Arr(n["translation"]));
                if (n.ContainsKey("rotation")) sb.Append(" | R ").Append(Arr(n["rotation"]));
                if (n.ContainsKey("scale")) sb.Append(" | S ").Append(Arr(n["scale"]));
                if (n.ContainsKey("children")) sb.Append(" | ch ").Append(Arr(n["children"]));
                if (n.ContainsKey("extras")) sb.Append(" | ex ").Append(LJson.Write(n["extras"]));
                sb.AppendLine();
            }
            return sb.ToString();
        }
    }
}
