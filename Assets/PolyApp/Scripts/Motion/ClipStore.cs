// The user's own clips: Documents/PolyApp/Characters/<key>/motions-user.json (Mixamo downloads, imported FBX files,
// MotionBricks generations). Loaded after the bundled clips (Assets/StreamingAssets/Characters/<key>/motions*.json).
// Source animation files: Documents/PolyApp/Animations (any subfolder; Mixamo downloads go to Animations/Mixamo).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace PolyApp
{
    public static class ClipStore
    {
        public const string UserFileName = "motions-user.json";

        public static string UserDir(string key) => Path.Combine(PolyPaths.UserRoot, "Characters", string.IsNullOrEmpty(key) ? "noa" : key);
        public static string UserFile(string key) => Path.Combine(UserDir(key), UserFileName);
        public static string AnimationsDir { get { var p = Path.Combine(PolyPaths.UserRoot, "Animations"); Directory.CreateDirectory(p); return p; } }
        public static string MixamoDir { get { var p = Path.Combine(AnimationsDir, "Mixamo"); Directory.CreateDirectory(p); return p; } }

        /// <summary>Raised after clips were added / removed (the app re-compiles the script so new names resolve).</summary>
        public static event Action LibraryChanged;

        /// <summary>Character keys that have bundled clips.</summary>
        public static List<string> CharacterKeys()
        {
            var l = new List<string>();
            try
            {
                var root = Path.Combine(PolyPaths.Content, "Characters");
                if (Directory.Exists(root))
                    foreach (var d in Directory.GetDirectories(root))
                        if (File.Exists(Path.Combine(d, "motions.json"))) l.Add(Path.GetFileName(d));
            }
            catch { }
            if (l.Count == 0) l.Add("noa");
            return l;
        }

        /// <summary>The clip library of a character (from a loaded character if there is one, else read from disk; cached).</summary>
        public static MotionLibrary Library(string key)
        {
            var ch = FindCharacter(key);
            if (ch != null && ch.Library != null) return ch.Library;
            if (diskLib == null || diskLibKey != key || Time.realtimeSinceStartup - diskLibAt > 2f)
            {
                diskLib = MotionLibrary.LoadDirs(PolyPaths.Character(key), UserDir(key));
                diskLibKey = key; diskLibAt = Time.realtimeSinceStartup;
            }
            return diskLib;
        }
        static MotionLibrary diskLib; static string diskLibKey; static float diskLibAt;

        public static PolyCharacter FindCharacter(string key)
        {
            foreach (var c in UnityEngine.Object.FindObjectsByType<PolyCharacter>())
                if (c && c.Key == key) return c;
            return null;
        }

        /// <summary>Re-read clips on every loaded character with this key and tell the app.</summary>
        public static void Reload(string key)
        {
            diskLib = null;
            foreach (var c in UnityEngine.Object.FindObjectsByType<PolyCharacter>())
                if (c && (key == null || c.Key == key)) c.ReloadClips();
            try { LibraryChanged?.Invoke(); } catch (Exception e) { Debug.LogWarning("[PolyApp] LibraryChanged: " + e.Message); }
        }

        public static string Slug(string s)
        {
            var sb = new StringBuilder();
            foreach (char ch in (s ?? "").ToLowerInvariant())
            {
                if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9')) sb.Append(ch);
                else if (sb.Length > 0 && sb[sb.Length - 1] != '_') sb.Append('_');
            }
            var r = sb.ToString().Trim('_');
            if (r.Length > 40) r = r.Substring(0, 40).Trim('_');
            return r.Length == 0 ? "clip" : r;
        }

        /// <summary>want, or want_2, want_3... so a new clip never hides an existing one.</summary>
        public static string UniqueName(string key, string want, bool replaceUserClip = false)
        {
            want = Slug(want);
            var lib = Library(key);
            var user = ReadUser(key, out _);
            bool Taken(string n) => (lib.Get(n) != null || user.ContainsKey(n)) && !(replaceUserClip && user.ContainsKey(n));
            if (!Taken(want)) return want;
            for (int i = 2; i < 999; i++) if (!Taken(want + "_" + i)) return want + "_" + i;
            return want + "_" + DateTime.Now.Ticks;
        }

        static readonly Dictionary<string, FbxClipConverter.TargetRig> rigs = new Dictionary<string, FbxClipConverter.TargetRig>();
        public static FbxClipConverter.TargetRig Rig(string key)
        {
            if (!rigs.TryGetValue(key, out var r)) rigs[key] = r = FbxClipConverter.TargetRig.FromCharacterDir(PolyPaths.Character(key));
            return r;
        }

        /// <summary>Clips in the user's file (name -> clip object).</summary>
        public static Dictionary<string, object> ReadUser(string key, out Dictionary<string, object> doc)
        {
            doc = null;
            var f = UserFile(key);
            try { if (File.Exists(f)) doc = Json.Parse(File.ReadAllText(f)) as Dictionary<string, object>; }
            catch (Exception e) { Debug.LogWarning("[PolyApp] could not read " + f + ": " + e.Message); }
            if (doc == null) doc = new Dictionary<string, object> { { "fps", 30.0 }, { "bones", new List<object>(Rig(key).bones) }, { "clips", new Dictionary<string, object>() } };
            if (!(doc.Get("clips") is Dictionary<string, object> clips)) doc["clips"] = clips = new Dictionary<string, object>();
            return clips;
        }

        static void WriteUser(string key, Dictionary<string, object> doc)
        {
            doc["notes"] = "The user's own clips for PolyApp (Animations panel): Mixamo downloads, imported FBX files, NVIDIA MotionBricks moves. Same format as the bundled motions*.json (glTF space, local rotations vs the identity rest, hips offset in model metres).";
            Directory.CreateDirectory(UserDir(key));
            var f = UserFile(key);
            var tmp = f + ".tmp";
            File.WriteAllText(tmp, Json.Write(doc, false));
            if (File.Exists(f)) File.Replace(tmp, f, null); else File.Move(tmp, f);
        }

        /// <summary>Adds (or replaces, if the name is already one of the user's clips) clips in the user's file.
        /// Every clip must use the character's bone order.</summary>
        public static void AddClips(string key, Dictionary<string, Dictionary<string, object>> add, bool reload = true)
        {
            var clips = ReadUser(key, out var doc);
            foreach (var kv in add) clips[kv.Key] = kv.Value;
            WriteUser(key, doc);
            if (reload) Reload(key);
        }

        public static bool RemoveUserClip(string key, string name)
        {
            var clips = ReadUser(key, out var doc);
            if (!clips.Remove(name)) return false;
            WriteUser(key, doc);
            Reload(key);
            return true;
        }

        /// <summary>Converts an FBX file (any humanoid rig) and adds it as a clip. Returns the clip name.</summary>
        public static string ImportFbx(string key, string fbxPath, string name, bool? loop, string sourceNote, out string info)
        {
            var rig = Rig(key);
            string clipName = UniqueName(key, string.IsNullOrEmpty(name) ? Path.GetFileNameWithoutExtension(fbxPath) : name);
            var clip = FbxClipConverter.Convert(fbxPath, rig, loop ?? FbxClipConverter.GuessLoop(clipName), out info);
            clip["source"] = (string.IsNullOrEmpty(sourceNote) ? "Imported" : sourceNote) + " (" + Path.GetFileName(fbxPath) + ")";
            AddClips(key, new Dictionary<string, Dictionary<string, object>> { { clipName, clip } });
            return clipName;
        }

        /// <summary>Adds every clip of a motions-format file (e.g. a MotionBricks result) to the user's clips.</summary>
        public static List<string> AddClipsFromFile(string key, string path)
        {
            var d = Json.Parse(File.ReadAllText(path)) as Dictionary<string, object>;
            var bones = d?.L("bones"); var rig = Rig(key);
            if (bones == null || bones.Count != rig.bones.Length) throw new Exception("clip file has a different bone list");
            for (int i = 0; i < bones.Count; i++) if ((bones[i] as string) != rig.bones[i]) throw new Exception("clip file has a different bone order");
            var add = new Dictionary<string, Dictionary<string, object>>(); var names = new List<string>();
            foreach (var kv in d.O("clips") ?? new Dictionary<string, object>())
                if (kv.Value is Dictionary<string, object> c) { var n = UniqueName(key, kv.Key, true); add[n] = c; names.Add(n); }
            AddClips(key, add);
            return names;
        }

        /// <summary>FBX files under Documents/PolyApp/Animations whose clip is not in the user's file yet.</summary>
        public static List<string> NewAnimationFiles(string key)
        {
            var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in ReadUser(key, out _)) if (kv.Value is Dictionary<string, object> c && c.S("source") is string s) have.Add(s);
            var l = new List<string>();
            foreach (var f in Directory.GetFiles(AnimationsDir, "*.fbx", SearchOption.AllDirectories))
            {
                bool seen = false;
                foreach (var h in have) if (h.IndexOf(Path.GetFileName(f), StringComparison.OrdinalIgnoreCase) >= 0) { seen = true; break; }
                if (!seen) l.Add(f);
            }
            return l;
        }
    }
}
