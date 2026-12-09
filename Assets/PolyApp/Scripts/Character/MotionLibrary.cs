// Baked bone clips (motions*.json): per frame local rotations for a fixed bone list + a hips offset.
// Stored already converted to Unity space (rotation (x,y,z,w)->(x,-y,-z,w), hips (x,y,z)->(-x,y,z)).
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace PolyApp
{
    public class MotionClip
    {
        public string name;
        public float dur;
        public float fps = 30f;
        public bool loop;
        public int frames;
        public float stride;     // model metres per cycle (walks/runs), 0 if none
        public float[] q;        // frames * boneCount * 4
        public float[] hips;     // frames * 3 (may be null)
        public string source;    // where it came from (Mixamo file, UAL, MotionBricks...), may be null
        public string file;      // motions*.json it was loaded from
    }

    public class MotionLibrary
    {
        public string[] Bones { get; private set; }
        readonly Dictionary<string, MotionClip> clips = new Dictionary<string, MotionClip>(StringComparer.OrdinalIgnoreCase);
        public IEnumerable<string> Names => clips.Keys;
        public int Count => clips.Count;

        public MotionClip Get(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (clips.TryGetValue(name, out var c)) return c;
            // [clip alias] a motions file may carry "aliases": {"asked name": "real clip"} (Roblox avatars: the engine's and the
            // block characters' clip names -> the character's own rbx_* clips). A real clip of that name always wins.
            return alias.TryGetValue(name, out var real) && clips.TryGetValue(real, out c) ? c : null;
        }
        readonly Dictionary<string, string> alias = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, Dictionary<string, string>> cachedAlias = new Dictionary<string, Dictionary<string, string>>();
        Dictionary<string, string> parsedAlias;
        void AddAliases(Dictionary<string, string> a) { if (a != null) foreach (var kv in a) if (!alias.ContainsKey(kv.Key)) alias[kv.Key] = kv.Value; }
        /// <summary>[clip alias] the real clip a name plays (the name itself when it is a clip, null when unknown).</summary>
        public string Resolve(string name) => string.IsNullOrEmpty(name) ? null : clips.ContainsKey(name) ? name : alias.TryGetValue(name, out var r) && clips.ContainsKey(r) ? r : null;

        /// <summary>Loads every motions*.json in dir (motions.json first; its bone list is the master order).</summary>
        public static MotionLibrary LoadDir(string dir) => LoadDirs(dir);

        /// <summary>Loads every motions*.json of each folder in order (bundled folder first, then e.g. the user's
        /// Documents/PolyApp/Characters/&lt;key&gt; folder). A clip name that already exists keeps the earlier one.</summary>
        public static MotionLibrary LoadDirs(params string[] dirs)
        {
            var lib = new MotionLibrary();
            foreach (var dir in dirs)
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                var files = new List<string>(Directory.GetFiles(dir, "motions*.json"));
                files.Sort(StringComparer.Ordinal);
                int main = files.FindIndex(f => Path.GetFileName(f).Equals("motions.json", StringComparison.OrdinalIgnoreCase));
                if (main > 0) { var m = files[main]; files.RemoveAt(main); files.Insert(0, m); }
                foreach (var f in files)
                {
                    try { lib.LoadFile(f); }
                    catch (Exception e) { Debug.LogError("PolyCharacter: failed to load " + f + ": " + e.Message); }
                }
            }
            return lib;
        }

        // parsed files stay cached (big libraries take a moment to parse); key = path + write time + master bones
        static readonly Dictionary<string, List<MotionClip>> fileCache = new Dictionary<string, List<MotionClip>>();

        public void LoadFile(string path)
        {
            string key = null;
            try { key = Path.GetFullPath(path) + "|" + File.GetLastWriteTimeUtc(path).Ticks + "|" + (Bones != null ? string.Join(",", Bones) : ""); } catch { }
            if (key != null && fileCache.TryGetValue(key, out var cached))
            {
                if (Bones == null && cached.Count > 0 && cachedBones.TryGetValue(key, out var cb)) Bones = cb;
                if (Bones != null) { foreach (var c in cached) if (!clips.ContainsKey(c.name)) clips[c.name] = c; if (cachedAlias.TryGetValue(key, out var ca)) AddAliases(ca); return; }
            }
            var loaded = new List<MotionClip>();
            parsedAlias = null;
            LoadFileParse(path, loaded);
            var pa = parsedAlias; parsedAlias = null; AddAliases(pa);
            if (key != null && Bones != null && pa != null)
            {
                cachedAlias[key] = pa;
                cachedAlias[Path.GetFullPath(path) + "|" + File.GetLastWriteTimeUtc(path).Ticks + "|" + string.Join(",", Bones)] = pa;
            }
            if (key != null && Bones != null)
            {
                // re-key with the bone list now known (first file sets it)
                string k2 = Path.GetFullPath(path) + "|" + File.GetLastWriteTimeUtc(path).Ticks + "|" + string.Join(",", Bones);
                fileCache[k2] = loaded; cachedBones[k2] = Bones;
                if (k2 != key) { fileCache[key] = loaded; cachedBones[key] = Bones; }
            }
        }
        static readonly Dictionary<string, string[]> cachedBones = new Dictionary<string, string[]>();

        void LoadFileParse(string path, List<MotionClip> loaded)
        {
            var d = Json.Parse(File.ReadAllText(path)) as Dictionary<string, object>;
            if (d == null) return;
            float fps = d.F("fps", 30f);
            var bl = d.L("bones");
            if (bl == null) return;
            var fileBones = new string[bl.Count];
            for (int i = 0; i < bl.Count; i++) fileBones[i] = bl[i] as string;
            if (Bones == null) Bones = fileBones;
            int B = Bones.Length;
            // file bone index -> master index (-1 = drop)
            var map = new int[fileBones.Length];
            for (int i = 0; i < fileBones.Length; i++) map[i] = Array.IndexOf(Bones, fileBones[i]);

            if (d.O("aliases") is Dictionary<string, object> al)
            {
                parsedAlias = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in al) if (kv.Value is string av && av.Length > 0) parsedAlias[kv.Key] = av;
            }
            var cl = d.O("clips");
            if (cl == null) return;
            foreach (var kv in cl)
            {
                var c = kv.Value as Dictionary<string, object>;
                var ql = c?.L("q");
                if (ql == null || ql.Count == 0) continue;
                var clip = new MotionClip
                {
                    name = kv.Key,
                    fps = fps > 0 ? fps : 30f,
                    loop = c.B("loop"),
                    stride = c.F("stride", 0f),
                    source = c.S("source"),
                    file = Path.GetFileName(path),
                    frames = ql.Count,
                    q = new float[ql.Count * B * 4]
                };
                clip.dur = c.F("dur", (ql.Count - 1) / clip.fps);
                if (clip.dur <= 0) clip.dur = Mathf.Max(1, ql.Count - 1) / clip.fps;
                // identity default for bones missing from this file
                for (int f = 0; f < ql.Count; f++) for (int b = 0; b < B; b++) clip.q[(f * B + b) * 4 + 3] = 1f;
                for (int f = 0; f < ql.Count; f++)
                {
                    var fr = ql[f] as List<object>;
                    if (fr == null) continue;
                    for (int fb = 0; fb < fileBones.Length; fb++)
                    {
                        int mb = map[fb];
                        if (mb < 0 || fb * 4 + 3 >= fr.Count) continue;
                        var q = GlbLoader.ConvQuat(Num(fr[fb * 4]), Num(fr[fb * 4 + 1]), Num(fr[fb * 4 + 2]), Num(fr[fb * 4 + 3]));
                        int o = (f * B + mb) * 4;
                        clip.q[o] = q.x; clip.q[o + 1] = q.y; clip.q[o + 2] = q.z; clip.q[o + 3] = q.w;
                    }
                }
                var hl = c.L("hips");
                if (hl != null && hl.Count > 0)
                {
                    clip.hips = new float[ql.Count * 3];
                    for (int f = 0; f < ql.Count; f++)
                    {
                        var h = hl[Mathf.Min(f, hl.Count - 1)] as List<object>;
                        if (h == null || h.Count < 3) continue;
                        clip.hips[f * 3] = -Num(h[0]);
                        clip.hips[f * 3 + 1] = Num(h[1]);
                        clip.hips[f * 3 + 2] = Num(h[2]);
                    }
                }
                loaded.Add(clip);
                if (!clips.ContainsKey(kv.Key)) clips[kv.Key] = clip;
            }
        }

        static float Num(object o) => o is double x ? (float)x : 0f;

        static void FramePos(MotionClip c, float time, out int i0, out int i1, out float a)
        {
            int n = c.frames;
            float fpos;
            if (c.loop && c.dur > 0)
            {
                float tt = time % c.dur;
                if (tt < 0) tt += c.dur;
                fpos = tt * c.fps;
            }
            else fpos = Mathf.Clamp(time * c.fps, 0f, n - 1);
            i0 = Mathf.Clamp((int)fpos, 0, n - 1);
            a = Mathf.Clamp01(fpos - i0);
            i1 = i0 + 1;
            if (i1 >= n) i1 = c.loop ? 0 : n - 1;
        }

        /// <summary>Samples rotations (Bones order) and the hips offset (model metres, Unity space). No allocation.</summary>
        public void Sample(MotionClip c, float time, Quaternion[] rot, out Vector3 hips)
        {
            int B = Bones.Length;
            FramePos(c, time, out int i0, out int i1, out float a);
            var q = c.q;
            for (int b = 0; b < B && b < rot.Length; b++)
            {
                int o0 = (i0 * B + b) * 4, o1 = (i1 * B + b) * 4;
                var q0 = new Quaternion(q[o0], q[o0 + 1], q[o0 + 2], q[o0 + 3]);
                var q1 = new Quaternion(q[o1], q[o1 + 1], q[o1 + 2], q[o1 + 3]);
                rot[b] = a <= 0f ? q0 : Quaternion.Slerp(q0, q1, a);
            }
            hips = SampleHipsAt(c, i0, i1, a);
        }

        public Vector3 SampleHips(MotionClip c, float time)
        {
            FramePos(c, time, out int i0, out int i1, out float a);
            return SampleHipsAt(c, i0, i1, a);
        }

        static Vector3 SampleHipsAt(MotionClip c, int i0, int i1, float a)
        {
            var h = c.hips;
            if (h == null) return Vector3.zero;
            var h0 = new Vector3(h[i0 * 3], h[i0 * 3 + 1], h[i0 * 3 + 2]);
            var h1 = new Vector3(h[i1 * 3], h[i1 * 3 + 1], h[i1 * 3 + 2]);
            return Vector3.LerpUnclamped(h0, h1, a);
        }
    }
}
