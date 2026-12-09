// [rbx mesh index] PolyApp > Roblox > Index Mesh Cache: lists the mesh files Roblox Studio keeps in its own cache
// (%LOCALAPPDATA%/Roblox/rbx-storage) into Claude outputs/_scratch/rbx_mesh_index.tsv. READ ONLY: nothing in the cache changes.
// One line per mesh: path <tab> size <tab> unix time <tab> version <tab> hex of the first payload bytes <tab> chunks (v6 / v7).
// tools/roblox-avatar-export/rbx_truerig.py reads the meshes themselves (real bones + weights).
using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace PolyApp.EditorTools
{
    public static class PolyAppRbxMeshIndex
    {
        static string Hex(byte[] b, int at, int n)
        {
            var sb = new StringBuilder();
            for (int i = at; i < at + n && i < b.Length; i++) sb.Append(b[i].ToString("x2"));
            return sb.ToString();
        }

        [MenuItem("PolyApp/Roblox/Index Mesh Cache")]
        public static void Index()
        {
            string cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "rbx-storage");
            string root = Path.GetDirectoryName(Application.dataPath);
            string outPath = Path.Combine(root, "Claude outputs", "_scratch", "rbx_mesh_index.tsv");
            var sb = new StringBuilder(); int n = 0, files = 0;
            try
            {
                var head = new byte[160]; var ch = new byte[56];
                foreach (var f in Directory.EnumerateFiles(cache, "*", SearchOption.AllDirectories))
                {
                    files++;
                    try
                    {
                        using (var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        {
                            int got = s.Read(head, 0, head.Length); int p = -1;
                            for (int i = 0; i + 13 <= got && i <= 80; i++)
                                if (head[i] == 'v' && head[i + 1] == 'e' && head[i + 2] == 'r' && head[i + 3] == 's' && head[i + 4] == 'i' && head[i + 5] == 'o' && head[i + 6] == 'n' && head[i + 7] == ' ') { p = i; break; }
                            if (p < 0) continue;
                            string ver = Encoding.ASCII.GetString(head, p + 8, 4);
                            var line = new StringBuilder();
                            line.Append(f.Substring(cache.Length + 1).Replace('\\', '/')).Append('\t').Append(s.Length).Append('\t')
                                .Append(new DateTimeOffset(File.GetLastWriteTimeUtc(f)).ToUnixTimeSeconds()).Append('\t').Append(ver).Append('\t').Append(Hex(head, p + 13, 48)).Append('\t');
                            if (ver[0] == '6' || ver[0] == '7')
                            {
                                long at = p + 13;
                                while (at + 16 <= s.Length)
                                {
                                    s.Position = at; int g = s.Read(ch, 0, ch.Length); if (g < 16) break;
                                    string typ = Encoding.ASCII.GetString(ch, 0, 8).TrimEnd('\0');
                                    uint cv = BitConverter.ToUInt32(ch, 8), size = BitConverter.ToUInt32(ch, 12);
                                    line.Append(typ).Append(':').Append(cv).Append(':').Append(size).Append(':').Append(Hex(ch, 16, g - 16)).Append(';');
                                    at += 16 + (long)size;
                                }
                            }
                            sb.Append(line).Append('\n'); n++;
                        }
                    }
                    catch (Exception) { }
                }
                Directory.CreateDirectory(Path.GetDirectoryName(outPath));
                File.WriteAllText(outPath, sb.ToString());
                Debug.Log("[rbx mesh index] " + n + " meshes of " + files + " cache files -> " + outPath);
            }
            catch (Exception ex) { File.WriteAllText(outPath, "error\t" + ex.Message + "\n"); Debug.LogError("[rbx mesh index] " + ex); }
        }
    }
}
