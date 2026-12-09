// [data cleaner 2026-11-09] User request: "a data cleaner ... safe to clean, currently being used, not used for [days] ...
// so that I can manage my space". The Storage tab of the app (PolyApp ▸ Data Cleaner menu opens it).
// SAFETY RULES (do not loosen):
//  * Nothing is deleted without the user's click + confirm. Claude's link route /storage is READ-ONLY.
//  * "Clean" sends to the Windows Recycle Bin (SHFileOperation, FOF_ALLOWUNDO). If that fails the items go to
//    Documents/PolyApp/_Cleaner Trash/<date>/ instead. Never a permanent delete.
//  * [trash folder 2026-11-12] "Gather into TRASH FOLDER" MOVES the picked items into <project>/TRASH FOLDER/<date>/ (same
//    sub-folders) where the user can look at them; "Put back" undoes the last gather (log: TRASH FOLDER/_cleaner_moves.jsonl);
//    "Empty" sends the dated folders to the Recycle Bin. Default age limit: 21 days (user: "projects 3 weeks old go there").
//  * Protected = the user's scripts, Ashen Village (finished film, user order: never touch), CLAUDE INFO, lesson/story
//    folders, project code/settings, the app's built-in content. Only selectable with the red "unlock" toggle,
//    and Assets code / ProjectSettings / Packages / Library never.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace PolyApp
{
    public static class DataCleaner
    {
        public enum St { Safe, InUse, Old, Review, Protected, UnityCache }
        static readonly string[] StName = { "SAFE TO CLEAN", "IN USE", "NOT USED", "YOUR CALL", "PROTECTED", "UNITY CACHE" };
        static readonly Color[] StCol = { new Color(.45f, .85f, .45f), new Color(.45f, .7f, 1f), new Color(1f, .8f, .35f), new Color(.85f, .85f, .85f), new Color(.6f, .6f, .6f), new Color(.75f, .55f, 1f) };

        public class Item
        {
            public string area, name, why, root; public St st; public long bytes; public int files; public DateTime last;
            public List<string> paths = new List<string>();   // what Clean removes (files or folders)
            public bool hardLock;                             // never selectable (code, settings, Library ...)
            public bool sel;
        }

        // ---------------- state ----------------
        static List<Item> items = new List<Item>();
        static volatile bool scanning; static string scanMsg = "";
        static DateTime scannedAt; static int days = -1;
        static int filter = 0;                 // 0 all, 1 safe, 2 in use, 3 not used, 4 your call, 5 protected
        static bool unlock, confirm; static string result = "";
        static Vector2 scroll;
        public static bool OpenRequested;      // set by the editor menu
        static readonly int[] DayChoices = { 7, 14, 21, 30, 60, 90, 180, 365 };
        static bool confirmEmpty, confirmBin;
        static readonly HashSet<string> collapsed = new HashSet<string>();
        static long trashBytes; static int trashFiles, trashBatches; static string lastBatch = "";

        public static int Days { get { if (days < 0) days = PlayerPrefs.GetInt("polyapp.cleaner.days2", 21); return days; } set { days = value; PlayerPrefs.SetInt("polyapp.cleaner.days2", value); } }
        static string ProjectRoot => Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        static string TrashRoot => Path.Combine(ProjectRoot, "TRASH FOLDER");
        static string TrashLog => Path.Combine(TrashRoot, "_cleaner_moves.jsonl");

        // ---------------- scan ----------------
        /// <summary>Start a scan. voiceKeep = full paths (no extension) of voice takes a script uses; openScript = the loaded script file.</summary>
        public static void Scan(HashSet<string> voiceKeep, string openScript)
        {
            if (scanning) return;
            scanning = true; scanMsg = "Scanning…"; confirm = false;
            string project = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string user = PolyPaths.UserRoot, content = PolyPaths.Content;
            int nDays = Days; bool editorOpen = Application.isEditor;
            var keep = voiceKeep ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            System.Threading.Tasks.Task.Run(() =>
            {
                var list = new List<Item>();
                try { DoScan(list, project, user, content, keep, openScript, nDays, editorOpen); scanMsg = ""; }
                catch (Exception e) { scanMsg = "Scan error: " + e.Message; }
                list.Sort((a, b) => b.bytes.CompareTo(a.bytes));
                MeasureTrash();
                items = list; scannedAt = DateTime.Now; scanning = false;
            });
        }

        static void DoScan(List<Item> list, string project, string user, string content, HashSet<string> voiceKeep, string openScript, int nDays, bool editorOpen)
        {
            var now = DateTime.Now;
            bool IsOld(DateTime d) => (now - d).TotalDays >= nDays;
            string refs = ReferenceText(project, user, content);
            bool Used(string token) => !string.IsNullOrEmpty(token) && refs.IndexOf(token.ToLowerInvariant(), StringComparison.Ordinal) >= 0;
            bool UsedKey(string key) => refs.Contains("\"" + key.ToLowerInvariant() + "\"");
            Item Add(string area, string name, string path, St st, string why, bool hardLock = false)
            {
                var it = new Item { area = area, name = name, st = st, why = why, hardLock = hardLock, root = path };
                Measure(path, it); it.paths.Add(path); list.Add(it); return it;
            }
            Item Aging(string area, string name, string path, string why)
            {
                var it = Add(area, name, path, St.Review, why);
                it.st = IsOld(it.last) ? St.Old : St.Review;
                if (it.st == St.Old) it.why = why + $" Not changed for {(int)(now - it.last).TotalDays} days.";
                return it;
            }

            // ======== 1. App data: Documents/PolyApp ========
            const string A = "App data (Documents/PolyApp)";
            if (Directory.Exists(user))
            {
                foreach (var d in Directory.GetDirectories(user))
                {
                    string n = Path.GetFileName(d);
                    switch (n.ToLowerInvariant())
                    {
                        case "voicecache": VoiceRows(list, d, voiceKeep, nDays, now); break;
                        case "scripts":
                            // each saved script (= a project) and each script folder ages on its own (user: projects unused 3 months can go)
                            foreach (var f in Directory.GetFiles(d))
                                Aging("Projects (saved scripts)", "Script: " + Path.GetFileName(f), f, "A saved script (project).");
                            foreach (var sd in Directory.GetDirectories(d))
                                Aging("Projects (saved scripts)", "Script folder: " + Path.GetFileName(sd), sd, "A folder of saved scripts.");
                            break;
                        case "exports":
                        {
                            // exports are named <title>_<yyyyMMdd_HHmmss>.mp4: every export makes a new file, so older versions pile up
                            var byTitle = new Dictionary<string, List<FileInfo>>(StringComparer.OrdinalIgnoreCase);
                            foreach (var f in new DirectoryInfo(d).GetFiles())
                            {
                                var m = System.Text.RegularExpressions.Regex.Match(Path.GetFileNameWithoutExtension(f.Name), @"^(.*)_\d{8}_\d{6}$");
                                string title = m.Success ? m.Groups[1].Value : Path.GetFileNameWithoutExtension(f.Name);
                                if (!byTitle.TryGetValue(title, out var l)) byTitle[title] = l = new List<FileInfo>(); l.Add(f);
                            }
                            foreach (var kv in byTitle)
                            {
                                var vs = kv.Value.OrderByDescending(f => f.LastWriteTime).ToList();
                                Aging("Exports (finished videos)", "Export: " + vs[0].Name, vs[0].FullName, "Newest export of \"" + kv.Key + "\". Keep it if you have not posted / backed it up.");
                                for (int i = 1; i < vs.Count; i++)
                                {
                                    var it = Add("Exports (finished videos)", "Older export: " + vs[i].Name, vs[i].FullName, St.Old, $"An older version: a newer export of \"{kv.Key}\" exists ({vs[0].LastWriteTime:yyyy-MM-dd HH:mm}).");
                                }
                            }
                        }
                            foreach (var sd in Directory.GetDirectories(d))
                                Aging(A, "Export folder: " + Path.GetFileName(sd), sd, "Exported files.");
                            break;
                        case "music": case "media":
                            foreach (var f in Directory.GetFiles(d))
                            {
                                if (Path.GetFileName(f).ToLowerInvariant() == "credits.json") { Add(A, n + ": credits.json", f, St.Protected, "Credits for your media."); continue; }
                                string stem = Path.GetFileNameWithoutExtension(f);
                                if (Used(Path.GetFileName(f)) || Used(stem)) Add(A, n + ": " + Path.GetFileName(f), f, St.InUse, "A script uses this file.");
                                else Aging(A, n + ": " + Path.GetFileName(f), f, "No script names this file.");
                            }
                            foreach (var sd in Directory.GetDirectories(d))
                            {
                                if (Path.GetFileName(sd) == ".frames") { Add(A, "Video frame cache (Media/.frames)", sd, St.Safe, "Frames the app unpacked from your videos. It unpacks them again when a script needs them."); continue; }
                                if (Used(Path.GetFileName(sd))) Add(A, n + ": " + Path.GetFileName(sd), sd, St.InUse, "A script uses this folder."); else Aging(A, n + ": " + Path.GetFileName(sd), sd, "No script names this folder."); }
                            break;
                        case "characters": Add(A, "Your character edits + clips (Characters)", d, St.Protected, "Painted models and per-character clips the app loads (PaintKit / ClipStore). Needed."); break;
                        case "animations": Add(A, "Your downloaded animations (Animations)", d, St.Protected, "Mixamo / MotionBricks clips the app loads. Needed."); break;
                        case "ffmpeg": Add(A, "ffmpeg (video encoder)", d, St.Protected, "Needed to export videos.", true); break;
                        case "_cleaner trash":
                            Add(A, "Cleaner trash (items the Recycle Bin refused)", d, St.Safe, "Things you already cleaned. Safe to clean for good."); break;
                        default: Aging(A, n, d, "App data folder."); break;
                    }
                }
                foreach (var f in Directory.GetFiles(user))
                    Add(A, Path.GetFileName(f), f, St.Protected, "App settings (voices, keys, preferences).");
            }

            // ======== 2. The project folder ========
            const string P = "Project (POLYAPP UNITY CONVERT)";
            foreach (var d in Directory.GetDirectories(project))
            {
                string n = Path.GetFileName(d), ln = n.ToLowerInvariant();
                if (ln == "assets") { AssetsRows(list, d, content, UsedKey, Add); continue; }
                if (ln == "library") { Add(P, "Library (Unity's cache)", d, St.UnityCache, editorOpen ? "Unity rebuilds it, but only delete it with Unity CLOSED (next open re-imports for a long time)." : "Unity rebuilds it on next open (slow first start).", true); continue; }
                if (ln == "temp") { Add(P, "Temp (Unity temp files)", d, St.UnityCache, "Unity clears it itself when it closes.", true); continue; }
                if (ln == "logs") { var it = Add(P, "Logs (Unity log files)", d, St.Safe, "Old Unity log files. Files Unity is writing right now are skipped."); continue; }
                if (ln == "projectsettings" || ln == "packages" || ln == "usersettings") { Add(P, n, d, St.Protected, "Unity project settings. Needed to open the project.", true); continue; }
                if (ln == "polyapplogs") { PolyLogRows(list, d, nDays, now, Add, Aging); continue; }
                if (ln.StartsWith("ashen village")) { AshenRows(list, d, Add); continue; }
                if (ln.StartsWith("claude info") || ln == "lesson studio")
                { Add(P, n, d, St.Protected, ln.StartsWith("claude info") ? "Claude's rule book for this project." : "The lesson films future Claude sessions learn from (CLAUDE INFO points to them)."); continue; }
                if (ln == "script project")
                {
                    foreach (var sd in Directory.GetDirectories(d)) Aging("Projects (SCRIPT PROJECT)", Path.GetFileName(sd), sd, "A story project folder.");
                    foreach (var f in Directory.GetFiles(d)) Aging("Projects (SCRIPT PROJECT)", Path.GetFileName(f), f, "A story file.");
                    continue;
                }
                if (ln == "tools") { Add(P, "tools", d, St.Protected, "Skin Studio, MotionBricks, the app's MCP link. Needed."); continue; }
                if (ln == "claude outputs")
                {
                    foreach (var sd in Directory.GetDirectories(d)) Aging("Claude outputs", Path.GetFileName(sd), sd, "Made by Claude (tests, renders, backups).");
                    foreach (var f in Directory.GetFiles(d)) Aging("Claude outputs", Path.GetFileName(f), f, "Made by Claude (tests, renders).");
                    continue;
                }
                if (ln.StartsWith(".")) continue;   // .git / .vs etc.
                if (ln == "trash folder") continue; // [trash folder] shown in its own panel
                if (Used(n)) Add(P, n, d, St.InUse, "A script names this folder.");
                else Aging(P, n, d, "Project folder.");
            }
            long loose = 0; int nl = 0; DateTime ll = DateTime.MinValue;
            var looseItem = new Item { area = P, name = "Notes and files at the project top", st = St.Protected, why = "Your notes (.md), project files." };
            foreach (var f in Directory.GetFiles(project)) { var fi = new FileInfo(f); loose += fi.Length; nl++; if (fi.LastWriteTime > ll) ll = fi.LastWriteTime; }
            looseItem.bytes = loose; looseItem.files = nl; looseItem.last = ll; looseItem.root = project; list.Add(looseItem);

            // open script = in use
            if (!string.IsNullOrEmpty(openScript))
                foreach (var it in list) foreach (var p in it.paths)
                        if (it.st != St.Protected && SameOrInside(openScript, p)) { it.st = St.InUse; it.why = "The script open in the app right now is here. " + it.why; }
        }

        static void VoiceRows(List<Item> list, string dir, HashSet<string> keep, int nDays, DateTime now)
        {
            const string A = "App data (Documents/PolyApp)";
            var used = new Item { area = A, name = "Voice takes your scripts use", st = St.InUse, why = "ElevenLabs takes a saved script plays. Cleaning them = paying to record again.", root = dir };
            var oldU = new Item { area = A, name = $"Unused voice takes (older than {nDays} days)", st = St.Safe, why = "No saved script plays these (old wording, old voice or old settings).", root = dir };
            var newU = new Item { area = A, name = "Unused voice takes (recent)", st = St.Review, why = "No saved script plays these yet. Maybe a script you have not saved. The app also removes unused takes after 7 days by itself.", root = dir };
            var groups = new Dictionary<string, List<FileInfo>>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in new DirectoryInfo(dir).GetFiles("*", SearchOption.AllDirectories))
            {
                string b = Path.Combine(f.DirectoryName, Path.GetFileNameWithoutExtension(f.Name));
                if (!groups.TryGetValue(b, out var l)) groups[b] = l = new List<FileInfo>(); l.Add(f);
            }
            foreach (var kv in groups)
            {
                DateTime newest = DateTime.MinValue; long sz = 0; foreach (var f in kv.Value) { sz += f.Length; if (f.LastWriteTime > newest) newest = f.LastWriteTime; }
                var it = keep.Contains(Path.GetFullPath(kv.Key)) ? used : (now - newest).TotalDays >= nDays ? oldU : newU;
                it.bytes += sz; it.files += kv.Value.Count; if (newest > it.last) it.last = newest;
                if (it != used) foreach (var f in kv.Value) it.paths.Add(f.FullName);
            }
            foreach (var it in new[] { used, oldU, newU }) if (it.files > 0) list.Add(it);
        }

        static void AssetsRows(List<Item> list, string assets, string content, Func<string, bool> usedKey, Func<string, string, string, St, string, bool, Item> add)
        {
            const string P = "Project (POLYAPP UNITY CONVERT)";
            foreach (var d in Directory.GetDirectories(assets))
            {
                string n = Path.GetFileName(d);
                if (Path.GetFullPath(d).TrimEnd('\\', '/').Equals(Path.GetFullPath(content).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)) continue;
                add(P, "Assets/" + n, d, St.Protected, "The app's code and Unity assets.", true);
            }
            const string C = "App content (StreamingAssets)";
            if (!Directory.Exists(content)) return;
            foreach (var d in Directory.GetDirectories(content))
            {
                string n = Path.GetFileName(d), ln = n.ToLowerInvariant();
                if (ln == "characters" || ln == "worlds")
                {
                    foreach (var sd in Directory.GetDirectories(d))
                    {
                        string key = Path.GetFileName(sd), what = ln == "characters" ? "character" : "world";
                        if (key.Equals("noa", StringComparison.OrdinalIgnoreCase)) { add(C, "Character noa (base rig + ALL animation clips)", sd, St.Protected, "Every character borrows Noa's skeleton and clips. Never remove.", true); continue; }
                        if (usedKey(key)) add(C, $"{(what == "character" ? "Character" : "World")} {key}", sd, St.InUse, $"A script uses this {what}.", false);
                        else add(C, $"{(what == "character" ? "Character" : "World")} {key}", sd, St.Review, $"No saved script uses this {what}. Cleaning removes it from the app.", false);
                    }
                    continue;
                }
                add(C, "Built-in " + n, d, St.Protected, "The app's own " + n.ToLowerInvariant() + " library.", false);
            }
        }

        static void PolyLogRows(List<Item> list, string d, int nDays, DateTime now, Func<string, string, string, St, string, bool, Item> add, Func<string, string, string, string, Item> aging)
        {
            const string L = "PolyAppLogs (app + Claude work files)";
            foreach (var sd in Directory.GetDirectories(d))
            {
                string n = Path.GetFileName(sd);
                if (n.ToLowerInvariant() == "backup")
                {
                    var oldB = new Item { area = L, name = $"Edit backups (.bak) older than {nDays} days", st = St.Safe, why = "Copies kept each time a file was edited. Old ones are not needed.", root = sd };
                    var newB = new Item { area = L, name = "Edit backups (recent)", st = St.Review, why = "Recent copies of edited files: your undo if a change went wrong.", root = sd };
                    foreach (var f in new DirectoryInfo(sd).GetFiles("*", SearchOption.AllDirectories))
                    { var it = (now - f.LastWriteTime).TotalDays >= nDays ? oldB : newB; it.bytes += f.Length; it.files++; if (f.LastWriteTime > it.last) it.last = f.LastWriteTime; it.paths.Add(f.FullName); }
                    if (oldB.files > 0) list.Add(oldB); if (newB.files > 0) list.Add(newB);
                    continue;
                }
                aging(L, n, sd, "Work folder of the app / Claude.");
            }
            var pics = new Item { area = L, name = "Check screenshots (.png / .jpg)", st = St.Safe, why = "Pictures Claude took to check work. Not used by anything.", root = d };
            var other = new Item { area = L, name = $"Other work files older than {nDays} days", st = St.Safe, why = "Old request / result files. The app makes new ones when needed.", root = d };
            foreach (var f in new DirectoryInfo(d).GetFiles())
            {
                string ln = f.Name.ToLowerInvariant(), ext = f.Extension.ToLowerInvariant();
                if (ln == "console.txt" || ln.EndsWith(".log")) { add(L, f.Name + " (live log)", f.FullName, St.InUse, "The log the app writes right now (Claude reads errors from it).", false); continue; }
                Item it = ext == ".png" || ext == ".jpg" || ext == ".jpeg" ? pics : (now - f.LastWriteTime).TotalDays >= nDays ? other : null;
                if (it == null) continue;   // recent request / result files: leave them, they may be in use
                it.bytes += f.Length; it.files++; if (f.LastWriteTime > it.last) it.last = f.LastWriteTime; it.paths.Add(f.FullName);
            }
            if (pics.files > 0) list.Add(pics); if (other.files > 0) list.Add(other);
        }

        static void AshenRows(List<Item> list, string d, Func<string, string, string, St, string, bool, Item> add)
        {
            const string AV = "Ashen Village (finished film)";
            var main = add(AV, Path.GetFileName(d), d, St.Protected, "Finished film. Never touched by Claude (your order).", false);
            // old "*BEFORE*" world copies are listed on their own so you can see them (still protected)
            string w = Path.Combine(d, "world");
            if (Directory.Exists(w))
                foreach (var f in Directory.GetFiles(w))
                    if (Path.GetFileName(f).IndexOf("BEFORE", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        var it = new Item { area = AV, name = "Old world copy: " + Path.GetFileName(f), st = St.Protected, why = "A backup made before a fix. Only you decide (unlock to pick it).", root = f };
                        var fi = new FileInfo(f); it.bytes = fi.Length; it.files = 1; it.last = fi.LastWriteTime; it.paths.Add(f); list.Add(it);
                        main.bytes -= fi.Length; main.files--;
                    }
        }

        /// <summary>All script text (lower case): saved scripts, built-in scripts, lesson / story folders.</summary>
        static string ReferenceText(string project, string user, string content)
        {
            var sb = new StringBuilder();
            void Eat(string dir, string pattern)
            {
                if (!Directory.Exists(dir)) return;
                foreach (var f in Directory.GetFiles(dir, pattern, SearchOption.AllDirectories))
                {
                    try { var fi = new FileInfo(f); if (fi.Length > 4_000_000) continue; sb.Append(File.ReadAllText(f).ToLowerInvariant()).Append('\n'); } catch { }
                }
            }
            Eat(Path.Combine(user, "Scripts"), "*.json");
            Eat(Path.Combine(content, "Scripts"), "*.json");
            foreach (var d in Directory.GetDirectories(project))
            {
                string ln = Path.GetFileName(d).ToLowerInvariant();
                if (ln == "lesson studio" || ln == "script project" || ln.StartsWith("ashen village")) Eat(d, "*.json");
            }
            return sb.ToString();
        }

        static void Measure(string path, Item it)
        {
            try
            {
                if (File.Exists(path)) { var fi = new FileInfo(path); it.bytes = fi.Length; it.files = 1; it.last = fi.LastWriteTime; return; }
                if (!Directory.Exists(path)) return;
                foreach (var fi in new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories))
                { try { it.bytes += fi.Length; it.files++; if (fi.LastWriteTime > it.last) it.last = fi.LastWriteTime; } catch { } }
            }
            catch { }
        }

        static bool SameOrInside(string file, string path)
        {
            try { string a = Path.GetFullPath(file), b = Path.GetFullPath(path).TrimEnd('\\', '/'); return a.Equals(b, StringComparison.OrdinalIgnoreCase) || a.StartsWith(b + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        public static bool Selectable(Item it) => !it.hardLock && it.st != St.UnityCache && (it.st == St.Safe || it.st == St.Old || it.st == St.Review || (unlock && (it.st == St.Protected || it.st == St.InUse)));

        // ---------------- clean (Recycle Bin) ----------------
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEOPSTRUCT { public IntPtr hwnd; public uint wFunc; public string pFrom; public string pTo; public ushort fFlags; public int fAnyOperationsAborted; public IntPtr hNameMappings; public string lpszProgressTitle; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

        static bool ToRecycleBin(string path)
        {
            try
            {
                if (Application.platform != RuntimePlatform.WindowsEditor && Application.platform != RuntimePlatform.WindowsPlayer) return false;
                var op = new SHFILEOPSTRUCT { wFunc = 3 /*FO_DELETE*/, pFrom = Path.GetFullPath(path) + "\0", fFlags = 0x40 | 0x10 | 0x4 | 0x400 /*ALLOWUNDO|NOCONFIRMATION|SILENT|NOERRORUI*/ };
                int r = SHFileOperation(ref op);
                return r == 0 && op.fAnyOperationsAborted == 0 && !File.Exists(path) && !Directory.Exists(path);
            }
            catch { return false; }
        }

        static bool ToCleanerTrash(string path)
        {
            try
            {
                string dst = Path.Combine(PolyPaths.UserRoot, "_Cleaner Trash", DateTime.Now.ToString("yyyy-MM-dd HHmm"));
                Directory.CreateDirectory(dst);
                string to = Path.Combine(dst, Path.GetFileName(path.TrimEnd('\\', '/')));
                for (int i = 2; File.Exists(to) || Directory.Exists(to); i++) to = Path.Combine(dst, i + "_" + Path.GetFileName(path.TrimEnd('\\', '/')));
                if (File.Exists(path)) File.Move(path, to); else if (Directory.Exists(path)) Directory.Move(path, to); else return false;
                return true;
            }
            catch { return false; }
        }

        static void CleanSelected(Action<HashSet<string>> rescanWith)
        {
            int ok = 0, trash = 0, fail = 0; long bytes = 0;
            foreach (var it in items)
            {
                if (!it.sel || !Selectable(it)) continue;
                long before = it.bytes; int okHere = 0;
                foreach (var p in it.paths)
                {
                    if (!File.Exists(p) && !Directory.Exists(p)) continue;
                    if (ToRecycleBin(p)) { ok++; okHere++; }
                    else if (ToCleanerTrash(p)) { trash++; okHere++; }
                    else fail++;
                }
                if (okHere > 0) bytes += before;
            }
            result = $"Cleaned {Size(bytes)}: {ok} to the Recycle Bin" + (trash > 0 ? $", {trash} to Documents/PolyApp/_Cleaner Trash" : "") + (fail > 0 ? $", {fail} could not be moved (in use?)" : "") +
                     ". Space comes back when you empty the Recycle Bin.";
            Debug.Log("[PolyApp] Data cleaner: " + result);
            confirm = false;
            rescanWith?.Invoke(null);
        }

        // ---------------- TRASH FOLDER (gather / put back / empty) ----------------
        static readonly HashSet<string> TrashTools = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "1 - MOVE FILES INTO TRASH.bat", "2 - UNDO (PUT FILES BACK).bat", "moved_log.txt", "READ ME - WHAT CAN BE DELETED.md", "trash_list.txt", "_cleaner_moves.jsonl" };

        static void MeasureTrash()
        {
            long b = 0; int n = 0, batches = 0;
            try
            {
                if (Directory.Exists(TrashRoot))
                    foreach (var d in Directory.GetDirectories(TrashRoot))
                    {
                        batches++;
                        foreach (var f in new DirectoryInfo(d).EnumerateFiles("*", SearchOption.AllDirectories)) { try { b += f.Length; n++; } catch { } }
                    }
                if (File.Exists(TrashLog)) { var lines = File.ReadAllLines(TrashLog); for (int i = lines.Length - 1; i >= 0; i--) { var m = System.Text.RegularExpressions.Regex.Match(lines[i], "\"batch\":\"([^\"]+)\""); if (m.Success) { lastBatch = m.Groups[1].Value; break; } } }
            }
            catch { }
            trashBytes = b; trashFiles = n; trashBatches = batches;
        }

        /// <summary>Where a path lands inside TRASH FOLDER/<batch>/: project files keep their project sub-folders, app data goes under "Documents PolyApp".</summary>
        static string TrashTarget(string path, string batchDir)
        {
            string full = Path.GetFullPath(path).TrimEnd('\\', '/'), proj = ProjectRoot.TrimEnd('\\', '/'), user = Path.GetFullPath(PolyPaths.UserRoot).TrimEnd('\\', '/');
            string rel;
            if (full.StartsWith(proj + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) rel = full.Substring(proj.Length + 1);
            else if (full.StartsWith(user + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) rel = Path.Combine("Documents PolyApp", full.Substring(user.Length + 1));
            else rel = Path.Combine("Other", Path.GetFileName(full));
            string to = Path.Combine(batchDir, rel);
            for (int i = 2; File.Exists(to) || Directory.Exists(to); i++) to = Path.Combine(batchDir, Path.GetDirectoryName(rel) ?? "", i + "_" + Path.GetFileName(rel));
            return to;
        }

        /// <summary>Move a file or folder. Folders on another drive (or with a locked file) go file by file; locked files stay. -> files moved.</summary>
        static int MoveTree(string src, string dst, List<string> skipped)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dst));
            if (File.Exists(src))
            {
                try { File.Move(src, dst); return 1; } catch (Exception e) { skipped.Add(Path.GetFileName(src) + " (" + e.Message + ")"); return 0; }
            }
            if (!Directory.Exists(src)) return 0;
            try { Directory.Move(src, dst); return Math.Max(1, CountFiles(dst)); } catch { }
            int n = 0;
            foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            {
                string to = Path.Combine(dst, f.Substring(src.TrimEnd('\\', '/').Length + 1));
                try { Directory.CreateDirectory(Path.GetDirectoryName(to)); File.Move(f, to); n++; }
                catch (Exception e) { skipped.Add(Path.GetFileName(f) + " (" + e.Message + ")"); }
            }
            RemoveEmptyDirs(src);
            return n;
        }

        static int CountFiles(string d) { try { return Directory.GetFiles(d, "*", SearchOption.AllDirectories).Length; } catch { return 0; } }
        static void RemoveEmptyDirs(string d)
        {
            try
            {
                foreach (var sd in Directory.GetDirectories(d)) RemoveEmptyDirs(sd);
                if (Directory.GetFileSystemEntries(d).Length == 0) Directory.Delete(d);   // only EMPTY folders (their files were moved)
            }
            catch { }
        }

        static string J(string x) => (x ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");

        static void GatherSelected(Action<HashSet<string>> rescanWith)
        {
            string batch = DateTime.Now.ToString("yyyy-MM-dd HHmm"), dir = Path.Combine(TrashRoot, batch);
            int moved = 0, items_ = 0; long bytes = 0; var skipped = new List<string>(); var log = new StringBuilder();
            foreach (var it in items)
            {
                if (!it.sel || !Selectable(it)) continue;
                int here = 0;
                foreach (var p in it.paths)
                {
                    if (!File.Exists(p) && !Directory.Exists(p)) continue;
                    if (SameOrInside(p, TrashRoot) || SameOrInside(TrashRoot, p)) continue;   // never the trash itself (or a folder holding it)
                    string to = TrashTarget(p, dir);
                    int n = MoveTree(p, to, skipped);
                    if (n > 0) { here += n; log.Append("{\"batch\":\"" + J(batch) + "\",\"when\":\"" + DateTime.Now.ToString("s") + "\",\"from\":\"" + J(Path.GetFullPath(p)) + "\",\"to\":\"" + J(to) + "\",\"what\":\"" + J(it.name) + "\"}\n"); }
                }
                if (here > 0) { moved += here; items_++; bytes += it.bytes; }
            }
            try { Directory.CreateDirectory(TrashRoot); if (log.Length > 0) File.AppendAllText(TrashLog, log.ToString()); } catch { }
            result = items_ == 0 ? "Nothing was moved." :
                $"Moved {items_} item(s), {Size(bytes)}, into TRASH FOLDER/{batch}. Look through it, then Empty it to free the space (or Put back)." +
                (skipped.Count > 0 ? $"  {skipped.Count} file(s) stayed (in use): {string.Join(", ", skipped.Take(3))}" : "");
            Debug.Log("[PolyApp] Data cleaner: " + result);
            confirm = false; confirmBin = false;
            rescanWith?.Invoke(null);
        }

        static void PutBackLast(Action<HashSet<string>> rescanWith)
        {
            int ok = 0, kept = 0; var skipped = new List<string>();
            try
            {
                if (string.IsNullOrEmpty(lastBatch) || !File.Exists(TrashLog)) { result = "Nothing to put back."; return; }
                var lines = File.ReadAllLines(TrashLog).ToList(); var keep = new List<string>();
                foreach (var l in lines)
                {
                    var b = System.Text.RegularExpressions.Regex.Match(l, "\"batch\":\"([^\"]+)\"");
                    if (!b.Success || b.Groups[1].Value != lastBatch) { keep.Add(l); continue; }
                    string from = Unj(System.Text.RegularExpressions.Regex.Match(l, "\"from\":\"((?:[^\"\\\\]|\\\\.)*)\"").Groups[1].Value);
                    string to = Unj(System.Text.RegularExpressions.Regex.Match(l, "\"to\":\"((?:[^\"\\\\]|\\\\.)*)\"").Groups[1].Value);
                    if (!File.Exists(to) && !Directory.Exists(to)) continue;
                    if (File.Exists(from) || Directory.Exists(from))
                    {
                        if (Directory.Exists(to) && Directory.Exists(from)) { MoveTree(to, from + "__restored_" + DateTime.Now.ToString("HHmmss"), skipped); ok++; continue; }
                        kept++; keep.Add(l); continue;
                    }
                    if (MoveTree(to, from, skipped) > 0) ok++; else keep.Add(l);
                }
                File.WriteAllLines(TrashLog, keep);
                string bd = Path.Combine(TrashRoot, lastBatch); if (Directory.Exists(bd)) RemoveEmptyDirs(bd);
            }
            catch (Exception e) { result = "Put back failed: " + e.Message; return; }
            result = $"Put back {ok} item(s) from {lastBatch}." + (kept > 0 ? $" {kept} stayed in the trash (something new is at that place)." : "");
            lastBatch = "";
            rescanWith?.Invoke(null);
        }

        static string Unj(string x) => x.Replace("\\\"", "\"").Replace("\\\\", "\\");

        static void EmptyTrash(Action<HashSet<string>> rescanWith)
        {
            int ok = 0, fail = 0; long before = trashBytes;
            try
            {
                if (Directory.Exists(TrashRoot))
                    foreach (var d in Directory.GetDirectories(TrashRoot)) { if (ToRecycleBin(d)) ok++; else fail++; }
                if (File.Exists(TrashLog)) File.WriteAllText(TrashLog, "");
            }
            catch (Exception e) { result = "Empty failed: " + e.Message; }
            result = $"Emptied TRASH FOLDER: {ok} folder(s), {Size(before)} sent to the Windows Recycle Bin" + (fail > 0 ? $", {fail} could not be moved" : "") + ". Empty the Recycle Bin to get the space back.";
            confirmEmpty = false; lastBatch = "";
            rescanWith?.Invoke(null);
        }

        // ---------------- GUI (Storage tab) ----------------
        public static string Size(long b) => b >= 1L << 30 ? (b / 1073741824.0).ToString("0.00") + " GB" : b >= 1L << 20 ? (b / 1048576.0).ToString("0.0") + " MB" : (b / 1024.0).ToString("0") + " KB";
        static string Ago(DateTime d) { if (d == DateTime.MinValue) return "—"; double x = (DateTime.Now - d).TotalDays; return x < 1 ? "today" : x < 2 ? "1 day ago" : $"{(int)x} days ago"; }

        /// <summary>rescan(null) = start a new scan with the app's current voice keep-set.</summary>
        public static void Draw(GUIStyle small, Action<HashSet<string>> rescan)
        {
            if (items.Count == 0 && !scanning && scannedAt == default) rescan(null);
            var bold = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, wordWrap = true };
            var big = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, fontSize = Mathf.Max(16, GUI.skin.label.fontSize + 5), alignment = TextAnchor.MiddleCenter };
            var cardLbl = new GUIStyle(small) { alignment = TextAnchor.MiddleCenter, wordWrap = true };
            var bigBtn = new GUIStyle(GUI.skin.button) { fontStyle = FontStyle.Bold };

            // ---- header ----
            GUILayout.BeginHorizontal();
            GUILayout.Label("Storage", bold);
            GUILayout.FlexibleSpace();
            GUI.enabled = !scanning;
            if (GUILayout.Button(scanning ? "Scanning…" : "↻ Scan", GUILayout.Width(90))) rescan(null);
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            DriveLine(small);
            if (!string.IsNullOrEmpty(scanMsg)) GUILayout.Label(scanMsg, small);

            GUILayout.BeginHorizontal();
            GUILayout.Label("Old after", GUILayout.Width(64));
            int di = Array.IndexOf(DayChoices, Days); if (di < 0) di = 2;
            int ndi = GUILayout.Toolbar(di, DayChoices.Select(x => x == 21 ? "3 wk" : x + "d").ToArray());
            GUILayout.EndHorizontal();
            if (ndi != di) { Days = DayChoices[ndi]; rescan(null); }

            // ---- three cards: what can go / what is old / what is waiting in the trash ----
            long safeB = 0, oldB = 0; int safeN = 0, oldN = 0;
            foreach (var it in items) { if (!Selectable(it)) continue; if (it.st == St.Safe) { safeB += it.bytes; safeN++; } else if (it.st == St.Old) { oldB += it.bytes; oldN++; } }
            GUILayout.Space(4);
            GUILayout.BeginHorizontal();
            Card(Size(safeB), $"safe to clean · {safeN}", StCol[(int)St.Safe], big, cardLbl);
            Card(Size(oldB), $"not used {Days}+ days · {oldN}", StCol[(int)St.Old], big, cardLbl);
            Card(Size(trashBytes), $"in TRASH FOLDER · {trashFiles} file(s)", new Color(1f, .55f, .5f), big, cardLbl);
            GUILayout.EndHorizontal();

            // ---- the one main action ----
            long selB = 0; int selN = 0; foreach (var it in items) if (it.sel && Selectable(it)) { selB += it.bytes; selN++; }
            GUILayout.Space(4);
            if (!confirm)
            {
                GUI.enabled = !scanning && (safeN + oldN) > 0;
                if (GUILayout.Button($"Gather safe + old into TRASH FOLDER  ({safeN + oldN} · {Size(safeB + oldB)})", bigBtn, GUILayout.Height(32)))
                { foreach (var it in items) it.sel = Selectable(it) && (it.st == St.Safe || it.st == St.Old); confirm = true; confirmBin = false; }
                GUI.enabled = true;
                GUILayout.BeginHorizontal();
                GUI.enabled = !scanning && selN > 0;
                if (GUILayout.Button($"Gather only the ticked ({selN} · {Size(selB)})")) { confirm = true; confirmBin = false; }
                GUI.enabled = true;
                if (GUILayout.Button("Tick none", GUILayout.Width(90))) foreach (var it in items) it.sel = false;
                GUILayout.EndHorizontal();
            }
            else
            {
                GUILayout.Label($"Move {selN} item(s), {Size(selB)}, into TRASH FOLDER? Nothing is deleted: you can look through it and put it back.", bold);
                GUILayout.BeginHorizontal();
                GUI.enabled = selN > 0;
                var oc0 = GUI.color; GUI.color = new Color(.55f, 1f, .6f);
                if (GUILayout.Button("Yes, move to TRASH FOLDER", bigBtn, GUILayout.Height(30))) GatherSelected(rescan);
                GUI.color = new Color(1f, .7f, .65f);
                if (!confirmBin) { if (GUILayout.Button("Recycle Bin instead…", GUILayout.Height(30), GUILayout.Width(150))) confirmBin = true; }
                else if (GUILayout.Button($"Yes, Recycle Bin", GUILayout.Height(30), GUILayout.Width(150))) CleanSelected(rescan);
                GUI.color = oc0; GUI.enabled = true;
                if (GUILayout.Button("Cancel", GUILayout.Width(70), GUILayout.Height(30))) { confirm = false; confirmBin = false; }
                GUILayout.EndHorizontal();
            }

            // ---- trash panel ----
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.BeginHorizontal();
            GUILayout.Label($"TRASH FOLDER  ·  {Size(trashBytes)}  ·  {trashBatches} batch(es)", bold);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Open", GUILayout.Width(60))) { Directory.CreateDirectory(TrashRoot); Reveal(TrashRoot); }
            GUI.enabled = !string.IsNullOrEmpty(lastBatch);
            if (GUILayout.Button("Put back last", GUILayout.Width(100))) PutBackLast(rescan);
            GUI.enabled = trashBatches > 0;
            if (!confirmEmpty) { if (GUILayout.Button("Empty…", GUILayout.Width(70))) confirmEmpty = true; }
            else
            {
                var oc1 = GUI.color; GUI.color = new Color(1f, .55f, .5f);
                if (GUILayout.Button($"Yes, empty {Size(trashBytes)}", GUILayout.Width(130))) EmptyTrash(rescan);
                GUI.color = oc1;
                GUI.enabled = true;
                if (GUILayout.Button("No", GUILayout.Width(40))) confirmEmpty = false;
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.Label("Gathered items wait here in dated folders. Open it to look, Put back to undo the last gather, Empty to send it all to the Windows Recycle Bin.", small);
            GUILayout.EndVertical();
            if (!string.IsNullOrEmpty(result)) GUILayout.Label(result, small);

            // ---- filter ----
            GUILayout.Space(4);
            var tot = new long[6]; foreach (var it in items) tot[(int)it.st] += it.bytes;
            var labels = new List<string> { "All" };
            for (int st = 0; st < 6; st++) labels.Add(StName[st] + " " + Size(tot[st]));
            filter = GUILayout.SelectionGrid(filter, labels.ToArray(), 4);
            if (scannedAt != default && !scanning) GUILayout.Label($"Scanned {scannedAt:HH:mm}. Click an area name to fold it.", small);

            // ---- rows, grouped by area (foldable) ----
            var areaSize = new Dictionary<string, long>(); var areaN = new Dictionary<string, int>();
            foreach (var it in items)
            {
                if (filter > 0 && (int)it.st != filter - 1) continue;
                areaSize.TryGetValue(it.area, out var s0); areaSize[it.area] = s0 + it.bytes;
                areaN.TryGetValue(it.area, out var n0); areaN[it.area] = n0 + 1;
            }
            string area = null;
            foreach (var it in items.Where(i => filter == 0 || (int)i.st == filter - 1).OrderByDescending(i => areaSize[i.area]).ThenBy(i => i.area).ThenByDescending(i => i.bytes))
            {
                if (it.area != area)
                {
                    area = it.area; GUILayout.Space(6);
                    bool open = !collapsed.Contains(area);
                    if (GUILayout.Button((open ? "▾ " : "▸ ") + area + $"   {Size(areaSize[area])} · {areaN[area]}", bold))
                    { if (open) collapsed.Add(area); else collapsed.Remove(area); }
                }
                if (collapsed.Contains(area)) continue;
                GUILayout.BeginHorizontal(GUI.skin.box);
                bool can = Selectable(it);
                GUI.enabled = can;
                bool ns = GUILayout.Toggle(it.sel && can, "", GUILayout.Width(18));
                if (can) it.sel = ns;
                GUI.enabled = true;
                var oc = GUI.color; GUI.color = StCol[(int)it.st];
                GUILayout.Label(StName[(int)it.st], small, GUILayout.Width(92));
                GUI.color = oc;
                GUILayout.BeginVertical();
                GUILayout.Label(it.name, bold);
                GUILayout.Label($"{it.why}  ·  {it.files} file(s) · {Ago(it.last)}" + (it.hardLock ? " · locked" : ""), small);
                GUILayout.EndVertical();
                GUILayout.Label(Size(it.bytes), GUILayout.Width(70));
                if (!string.IsNullOrEmpty(it.root) && GUILayout.Button("Show", GUILayout.Width(50))) Reveal(it.root);
                GUILayout.EndHorizontal();
            }

            // ---- advanced ----
            GUILayout.Space(8);
            bool nu = GUILayout.Toggle(unlock, " Advanced: unlock protected / in-use items (only if you know you don't need them)");
            if (nu != unlock) { unlock = nu; if (!unlock) foreach (var it in items) if (!Selectable(it)) it.sel = false; }
        }

        static void Card(string value, string label, Color col, GUIStyle big, GUIStyle lbl)
        {
            GUILayout.BeginVertical(GUI.skin.box, GUILayout.ExpandWidth(true));
            var oc = GUI.color; GUI.color = col;
            GUILayout.Label(value, big);
            GUI.color = oc;
            GUILayout.Label(label, lbl);
            GUILayout.EndVertical();
        }

        static void DriveLine(GUIStyle small)
        {
            try
            {
                var seen = new HashSet<string>(); var sb = new StringBuilder();
                foreach (var p in new[] { Application.dataPath, PolyPaths.UserRoot })
                {
                    string r = Path.GetPathRoot(Path.GetFullPath(p)); if (string.IsNullOrEmpty(r) || !seen.Add(r.ToUpperInvariant())) continue;
                    var di = new DriveInfo(r); if (!di.IsReady) continue;
                    sb.Append($"Disk {r.TrimEnd('\\')}  {Size(di.AvailableFreeSpace)} free of {Size(di.TotalSize)}    ");
                }
                if (sb.Length > 0) GUILayout.Label(sb.ToString(), small);
            }
            catch { }
        }

        static void Reveal(string path)
        {
            try
            {
                if (Application.platform == RuntimePlatform.WindowsEditor || Application.platform == RuntimePlatform.WindowsPlayer)
                    System.Diagnostics.Process.Start("explorer.exe", File.Exists(path) ? "/select,\"" + path + "\"" : "\"" + path + "\"");
                else Application.OpenURL("file://" + (File.Exists(path) ? Path.GetDirectoryName(path) : path));
            }
            catch (Exception e) { result = "Could not open the folder: " + e.Message; }
        }

        // ---------------- link (READ-ONLY, for Claude) ----------------
        public static Dictionary<string, object> Link(Dictionary<string, string> q, Action<HashSet<string>> rescan)
        {
            if (q.TryGetValue("selftest", out var stv) && stv == "1")
            {
                // only touches its OWN new file: checks the Recycle Bin route works on this PC
                string f = Path.Combine(PolyPaths.UserRoot, "_cleaner_selftest_" + DateTime.Now.Ticks + ".txt");
                File.WriteAllText(f, "PolyApp data cleaner self-test. Safe to delete.");
                bool rb = ToRecycleBin(f), tr = !rb && File.Exists(f) && ToCleanerTrash(f);
                return new Dictionary<string, object> { { "file", f }, { "recycle_bin", rb }, { "fallback_trash", tr }, { "still_there", File.Exists(f) } };
            }
            if (q.TryGetValue("scan", out var sv) && (sv == "1" || sv == "true")) { if (!scanning) rescan(null); }
            var tot = new Dictionary<string, object>(); var sums = new long[6]; foreach (var it in items) sums[(int)it.st] += it.bytes;
            for (int s = 0; s < 6; s++) tot[StName[s]] = Size(sums[s]);
            int max = q.TryGetValue("max", out var mv) && int.TryParse(mv, out var mi) ? mi : 40;
            var rows = new List<object>();
            foreach (var it in items.Take(max))
                rows.Add(new Dictionary<string, object> { { "area", it.area }, { "name", it.name }, { "status", StName[(int)it.st] }, { "size", Size(it.bytes) }, { "mb", Math.Round(it.bytes / 1048576.0, 1) }, { "files", it.files }, { "last_changed", Ago(it.last) }, { "why", it.why }, { "locked", !Selectable(it) } });
            return new Dictionary<string, object> { { "scanning", scanning }, { "scanned_at", scannedAt == default ? "never" : scannedAt.ToString("HH:mm:ss") }, { "days", Days }, { "totals", tot }, { "trash_folder", Size(trashBytes) }, { "trash_files", trashFiles }, { "last_gather", lastBatch }, { "rows", rows }, { "note", "read-only; gathering into TRASH FOLDER / emptying is only done by the user's click in the Storage tab" } };
        }
    }
}
