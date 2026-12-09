// [trash folder] PolyApp > Tools > Trash Folder: moves the project files listed in "TRASH FOLDER/trash_list.txt" (one path per
// line, relative to the project) INTO "TRASH FOLDER" (same sub-folders), or puts them back. Nothing is ever deleted.
// Only paths inside this project move. Result: TRASH FOLDER/moved_log.txt
using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace PolyApp.EditorTools
{
    public static class PolyAppTrashFolder
    {
        const string Trash = "TRASH FOLDER";

        [MenuItem("PolyApp/Tools/Trash Folder: move listed files in")]
        public static void MoveIn() { Go(true); }

        [MenuItem("PolyApp/Tools/Trash Folder: put listed files back")]
        public static void PutBack() { Go(false); }

        // moves everything inside src into dst (which exists); files are never overwritten and never deleted, only the emptied folder is removed
        static int Merge(string src, string dst)
        {
            int n = 0;
            foreach (var e in Directory.GetFileSystemEntries(src))
            {
                string t = Path.Combine(dst, Path.GetFileName(e));
                if (Directory.Exists(e))
                {
                    if (Directory.Exists(t)) n += Merge(e, t); else { Directory.Move(e, t); n++; }
                    continue;
                }
                int k = 2; while (File.Exists(t) || Directory.Exists(t)) t = Path.Combine(dst, Path.GetFileNameWithoutExtension(e) + " (" + k++ + ")" + Path.GetExtension(e));
                File.Move(e, t); n++;
            }
            if (Directory.GetFileSystemEntries(src).Length == 0) Directory.Delete(src);
            return n;
        }

        static void Go(bool into)
        {
            string root = Path.GetFullPath(Path.GetDirectoryName(Application.dataPath)) + Path.DirectorySeparatorChar;
            string trash = Path.Combine(root, Trash) + Path.DirectorySeparatorChar;
            var log = new StringBuilder(); log.AppendLine((into ? "MOVE IN  " : "PUT BACK  ") + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            int ok = 0, skipped = 0;
            try
            {
                foreach (var raw in File.ReadAllLines(Path.Combine(trash, "trash_list.txt")))
                {
                    string rel = raw.Trim(); if (rel.Length == 0 || rel.StartsWith("#")) continue;
                    string home = Path.GetFullPath(Path.Combine(root, rel)), away = Path.GetFullPath(Path.Combine(trash, rel));
                    // "SCRIPTS\<file or folder>" = a script in Documents/PolyApp/Scripts (outside the project): it goes to
                    // TRASH FOLDER\Documents Scripts\ and can be put back the same way
                    bool docs = rel.StartsWith("SCRIPTS\\", StringComparison.OrdinalIgnoreCase) || rel.StartsWith("SCRIPTS/", StringComparison.OrdinalIgnoreCase);
                    if (docs)
                    {
                        string sroot = Path.GetFullPath(PolyApp.PolyPaths.Scripts) + Path.DirectorySeparatorChar;
                        home = Path.GetFullPath(Path.Combine(sroot, rel.Substring(8))); away = Path.GetFullPath(Path.Combine(trash, "Documents Scripts", rel.Substring(8)));
                        if (!home.StartsWith(sroot, StringComparison.OrdinalIgnoreCase)) { log.AppendLine("  refused (outside the Scripts folder): " + rel); skipped++; continue; }
                    }
                    else
                    if (!home.StartsWith(root, StringComparison.OrdinalIgnoreCase) || home.StartsWith(trash, StringComparison.OrdinalIgnoreCase) || !away.StartsWith(trash, StringComparison.OrdinalIgnoreCase))
                    { log.AppendLine("  refused (outside the project): " + rel); skipped++; continue; }
                    string src = into ? home : away, dst = into ? away : home;
                    bool dir = Directory.Exists(src);
                    if (!dir && !File.Exists(src)) { log.AppendLine("  not found: " + rel); skipped++; continue; }
                    if (into && dir && Directory.Exists(dst))
                    {   // [merge] the trash already holds a folder of this name (an earlier move): the contents go in beside it, a file whose name is taken gets " (2)"
                        try { int n = Merge(src, dst); log.AppendLine("  moved into the folder already in the trash (" + n + " items): " + rel); ok++; }
                        catch (Exception ex) { log.AppendLine("  FAILED: " + rel + "  (" + ex.Message + ")"); skipped++; }
                        continue;
                    }
                    if (into && !dir && File.Exists(dst))
                    {   // [merge] a file of this name is already in the trash: this one goes in beside it as "<name> (2)"
                        int k = 2; string d2 = dst; while (File.Exists(d2) || Directory.Exists(d2)) d2 = Path.Combine(Path.GetDirectoryName(dst), Path.GetFileNameWithoutExtension(dst) + " (" + k++ + ")" + Path.GetExtension(dst));
                        dst = d2;
                    }
                    if (Directory.Exists(dst) || File.Exists(dst)) { log.AppendLine("  kept (something is already at the target): " + rel); skipped++; continue; }
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(dst));
                        if (dir) Directory.Move(src, dst); else File.Move(src, dst);
                        log.AppendLine("  moved: " + rel); ok++;
                    }
                    catch (Exception ex) { log.AppendLine("  FAILED: " + rel + "  (" + ex.Message + ")"); skipped++; }
                }
            }
            catch (Exception ex) { log.AppendLine("  error: " + ex.Message); }
            log.AppendLine("  total: " + ok + " moved, " + skipped + " not moved");
            try { File.AppendAllText(Path.Combine(trash, "moved_log.txt"), log.ToString()); } catch (Exception) { }
            Debug.Log("[trash folder] " + ok + " moved, " + skipped + " not moved");
            AssetDatabase.Refresh();
        }
    }
}
