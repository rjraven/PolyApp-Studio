// [block eyes] A block character's eye pack (<key>.eyes.json: palette {char: "#hex"} + states {name: 16 rows of 16 chars,
// '.' = nothing drawn}) edited inside the Paint studio's block mode, and turned into faceframes.json exactly like
// tools/tall-skin-rig/tools/build_block_character.py does (planes A / B by the hat layer, 512 x 256 strip, mood names from the
// profile "eyeMoods", <mood>_blink, neutral_g* glances). Save writes both files (old ones in backup/), so a later rebake keeps
// the user's frames. The face behind the grid is the character's live skin (skin edits show at once).
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace PolyApp
{
    public class EyePack
    {
        public readonly string key, dir, path;
        public Dictionary<string, object> raw;                 // the whole json (other keys kept)
        public readonly List<string> names = new List<string>();
        public readonly Dictionary<string, char[,]> states = new Dictionary<string, char[,]>();   // [y, x], 16 x 16
        public readonly Dictionary<char, Color32> palette = new Dictionary<char, Color32>();
        public readonly List<char> palOrder = new List<char>();
        Dictionary<string, char[,]> opened;
        // undo entries hold one or more frames (auto-fix changes a whole family in one step)
        readonly List<(string frame, Dictionary<string, char[,]> grids, Dictionary<char, Color32> pal)> undo = new List<(string, Dictionary<string, char[,]>, Dictionary<char, Color32>)>(), redo = new List<(string, Dictionary<string, char[,]>, Dictionary<char, Color32>)>();
        public bool Edited { get; private set; }
        /// <summary>[auto-fix] frames the user fixed by hand: "Update siblings" never overwrites them (saved as "locked").</summary>
        public readonly HashSet<string> locked = new HashSet<string>();
        /// <summary>[auto-fix] palette chars that are pupil / iris, and the eye-white char (learned from the X / X_blank pairs,
        /// or saved as "autofix" in the pack).</summary>
        public readonly HashSet<char> pupil = new HashSet<char>(); public char white = 'w';

        public static string PathFor(string key)
        {
            var d = PolyPaths.Character(key); var p = Path.Combine(d, key + ".eyes.json");
            if (File.Exists(p)) return p;
            if (Directory.Exists(d)) foreach (var f in Directory.GetFiles(d, "*.eyes.json")) return f;
            return p;
        }

        public EyePack(string key)
        {
            this.key = key; dir = PolyPaths.Character(key); path = PathFor(key);
            if (!File.Exists(path)) throw new Exception("no eye pack (" + Path.GetFileName(path) + ")");
            raw = Json.Parse(File.ReadAllText(path)) as Dictionary<string, object>;
            var pal = raw.O("palette"); if (pal != null) foreach (var kv in pal) if (kv.Key.Length == 1 && kv.Value is string hx && ColorUtility.TryParseHtmlString(hx, out var c)) { palette[kv.Key[0]] = c; palOrder.Add(kv.Key[0]); }
            var st = raw.O("states");
            if (st != null) foreach (var kv in st)
                {
                    var g = new char[16, 16];
                    var rows = kv.Value as List<object>;
                    for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++) { string r = rows != null && y < rows.Count ? rows[y] as string : null; g[y, x] = r != null && x < r.Length ? r[x] : '.'; }
                    states[kv.Key] = g; names.Add(kv.Key);
                }
            opened = Clone(states);
            if (raw.Get("locked") is List<object> lk) foreach (var o in lk) if (o is string s2) locked.Add(s2);
            LearnPupils();
        }

        // ---------------------------------------------------------------- [tidy] families + versions
        public static readonly string[] Variants = { "front", "left", "right", "up", "down", "blink" };
        /// <summary>"angry_left_blank" -> family angry, version left, no pupils; "look_up" -> normal, up; "wide" -> wide, front.</summary>
        public static void Split(string n, out string fam, out string ver, out bool blank)
        {
            blank = n.EndsWith("_blank", StringComparison.Ordinal); if (blank) n = n.Substring(0, n.Length - 6);
            if (n.StartsWith("look_", StringComparison.Ordinal)) { fam = "normal"; ver = n.Substring(5); return; }
            foreach (var v in new[] { "left", "right", "up", "down", "blink" })
                if (n.EndsWith("_" + v, StringComparison.Ordinal)) { fam = n.Substring(0, n.Length - v.Length - 1); ver = v; return; }
            fam = n; ver = "front";
        }
        public static string Join(string fam, string ver, bool blank)
        {
            string n = ver == "front" ? fam : fam == "normal" && ver != "blink" ? "look_" + ver : fam + "_" + ver;
            return blank ? n + "_blank" : n;
        }
        public List<string> Families() { var l = new List<string>(); foreach (var n in names) { Split(n, out var f, out _, out _); if (!l.Contains(f)) l.Add(f); } return l; }
        public List<string> VersionsOf(string fam) { var l = new List<string>(); foreach (var v in Variants) if (states.ContainsKey(Join(fam, v, false)) || states.ContainsKey(Join(fam, v, true))) l.Add(v); return l; }

        // ---------------------------------------------------------------- [auto-fix] rebuild a family's other versions from one frame
        void LearnPupils()
        {
            pupil.Clear();
            if (raw.O("autofix") is Dictionary<string, object> af)
            {
                if (af.S("pupil", null) is string ps) foreach (var ch in ps) pupil.Add(ch);
                if (af.S("white", null) is string ws && ws.Length > 0) white = ws[0];
                if (pupil.Count > 0) return;
            }
            // A pupil colour: turns into the eye white in X_blank (mostly), and never appears in any _blank frame.
            // (Lashes / lids redrawn in only one of the two frames must NOT count.)
            var pair = new Dictionary<(char, char), int>(); var wc = new Dictionary<char, int>(); var inBlank = new HashSet<char>();
            foreach (var n in names)
            {
                if (n.EndsWith("_blank", StringComparison.Ordinal)) { var g = states[n]; for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++) inBlank.Add(g[y, x]); continue; }
                if (!states.TryGetValue(n + "_blank", out var b)) continue;
                var a = states[n];
                for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++)
                    {
                        char ca = a[y, x], cb = b[y, x]; if (ca == cb || ca == '.' || cb == '.') continue;
                        pair[(ca, cb)] = pair.TryGetValue((ca, cb), out int i) ? i + 1 : 1; wc[cb] = wc.TryGetValue(cb, out int j) ? j + 1 : 1;
                    }
            }
            int best = -1; foreach (var kv in wc) if (kv.Value > best) { best = kv.Value; white = kv.Key; }
            var toW = new Dictionary<char, int>(); var all = new Dictionary<char, int>();
            foreach (var kv in pair)
            {
                char ca = kv.Key.Item1; all[ca] = (all.TryGetValue(ca, out int t) ? t : 0) + kv.Value;
                if (kv.Key.Item2 == white) toW[ca] = (toW.TryGetValue(ca, out int u) ? u : 0) + kv.Value;
            }
            foreach (var kv in toW) if (kv.Key != white && kv.Value >= 2 && kv.Value * 2 > all[kv.Key] && !inBlank.Contains(kv.Key)) pupil.Add(kv.Key);
        }
        public void SetPupilColours(IEnumerable<char> p, char w)
        {
            pupil.Clear(); foreach (var c in p) pupil.Add(c); white = w;
            raw["autofix"] = new Dictionary<string, object> { { "pupil", new string(new List<char>(pupil).ToArray()) }, { "white", white.ToString() } };
            Edited = true;
        }

        static int DirX(string v) => v == "left" ? -1 : v == "right" ? 1 : 0;
        static int DirY(string v) => v == "up" ? -1 : v == "down" ? 1 : 0;
        bool HasPupils(char[,] g) { for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++) if (pupil.Contains(g[y, x])) return true; return false; }
        char[,] Blank(char[,] g) { var r = (char[,])g.Clone(); for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++) if (pupil.Contains(r[y, x])) r[y, x] = white; return r; }

        /// <summary>One eye (x0..x0+7) of base moved toward a direction: left / right = the pupil slides to the edge of the eye
        /// opening (if it cannot move and the base looks the other way, the iris pattern is mirrored inside the opening);
        /// up / down = |dy| cells, pupil cells that would leave the opening go under the lid.</summary>
        void MoveEye(char[,] src, char[,] dst, int x0, int dx, int dy, bool mirrorIfStuck)
        {
            bool InO(int x, int y) => x >= x0 && x < x0 + 8 && y >= 0 && y < 16 && (pupil.Contains(src[y, x]) || src[y, x] == white);
            var pc = new List<Vector2Int>();
            for (int y = 0; y < 16; y++) for (int x = x0; x < x0 + 8; x++) if (pupil.Contains(src[y, x])) pc.Add(new Vector2Int(x, y));
            if (pc.Count == 0) return;
            if (dx != 0)
            {
                int k = 0;
                for (int t = 1; t < 8; t++) { bool ok = true; foreach (var p in pc) if (!InO(p.x + dx * t, p.y)) { ok = false; break; } if (!ok) break; k = t; }
                if (k == 0 && mirrorIfStuck)
                {
                    for (int y = 0; y < 16; y++)
                    {
                        int a = -1, b = -1; for (int x = x0; x < x0 + 8; x++) if (InO(x, y)) { if (a < 0) a = x; b = x; }
                        if (a < 0) continue;
                        bool contiguous = true; for (int x = a; x <= b; x++) if (!InO(x, y)) contiguous = false;
                        if (!contiguous) continue;
                        for (int x = a; x <= b; x++) dst[y, x] = src[y, a + b - x];
                    }
                    return;
                }
                if (k == 0)
                {   // the whole pupil cannot slide (under a lash row): slide each row as far as that row allows
                    for (int y = 0; y < 16; y++)
                    {
                        var row = pc.FindAll(p => p.y == y); if (row.Count == 0) continue;
                        int kr = 0;
                        for (int t = 1; t < 8; t++) { bool ok = true; foreach (var p in row) if (!InO(p.x + dx * t, y)) { ok = false; break; } if (!ok) break; kr = t; }
                        if (kr == 0) continue;
                        foreach (var p in row) dst[y, p.x] = white;
                        foreach (var p in row) dst[y, p.x + dx * kr] = src[y, p.x];
                    }
                    return;
                }
                foreach (var p in pc) dst[p.y, p.x] = white;
                foreach (var p in pc) dst[p.y, p.x + dx * k] = src[p.y, p.x];
                return;
            }
            if (dy != 0)
            {
                foreach (var p in pc) dst[p.y, p.x] = white;
                foreach (var p in pc) if (InO(p.x, p.y + dy)) dst[p.y + dy, p.x] = src[p.y, p.x];   // off the opening = under the lid
            }
        }

        /// <summary>The other versions of source's family rebuilt from source (and their no-pupil versions). Skips the family's
        /// front (it is the base), blink frames (lids close: draw by hand) and locked frames. Nothing is applied here.</summary>
        public Dictionary<string, char[,]> Siblings(string source, List<string> notes)
        {
            var outp = new Dictionary<string, char[,]>();
            Split(source, out var fam, out var sv, out bool sb);
            if (sb) { source = Join(fam, sv, false); if (!states.ContainsKey(source)) { notes.Add("no version with pupils to start from"); return outp; } }
            if (sv == "blink") { notes.Add("blink frames close the lids: draw them by hand"); return outp; }
            if (pupil.Count == 0) { notes.Add("pupil colours unknown: set them below"); return outp; }
            var src = states[source];
            if (!HasPupils(src)) { notes.Add(source + " has no pupil pixels to move"); return outp; }
            string front = Join(fam, "front", false);
            var frontG = states.TryGetValue(front, out var fg) && HasPupils(fg) ? fg : null;
            void Add(string n, char[,] g) { if (!states.ContainsKey(n)) return; if (locked.Contains(n)) { notes.Add("🔒 " + n.Replace('_', ' ') + " kept (locked)"); return; } outp[n] = g; }
            foreach (var v in VersionsOf(fam))
            {
                if (v == "blink" || v == sv) continue;
                if (v == "front") continue;   // the front is the family's base: never overwritten by its versions
                char[,] g = null;
                if (DirX(v) != 0 && (sv == "front" || DirX(sv) != 0))
                {
                    g = (char[,])src.Clone(); bool opposite = DirX(sv) == -DirX(v);
                    MoveEye(src, g, 0, DirX(v), 0, opposite); MoveEye(src, g, 8, DirX(v), 0, opposite);
                }
                else if (DirY(v) != 0)
                {
                    var b = sv == "front" || DirY(sv) != 0 ? src : frontG;
                    string bv = b == src ? sv : "front";
                    if (b == null) { notes.Add(Join(fam, v, false).Replace('_', ' ') + " needs a front frame with pupils (skipped)"); continue; }
                    int dy = DirY(v) - DirY(bv);
                    g = (char[,])b.Clone(); MoveEye(b, g, 0, 0, dy, false); MoveEye(b, g, 8, 0, dy, false);
                }
                else if (DirX(v) != 0 && frontG != null)
                {
                    g = (char[,])frontG.Clone(); MoveEye(frontG, g, 0, DirX(v), 0, false); MoveEye(frontG, g, 8, DirX(v), 0, false);
                }
                if (g == null) continue;
                Add(Join(fam, v, false), g);
            }
            // no-pupil versions: of the source and of everything rebuilt
            Add(Join(fam, sv, true), Blank(src));
            foreach (var kv in new List<KeyValuePair<string, char[,]>>(outp)) { Split(kv.Key, out var f2, out var v2, out bool b2); if (!b2) Add(Join(f2, v2, true), Blank(kv.Value)); }
            // drop the ones that would not change anything
            foreach (var n in new List<string>(outp.Keys)) if (Same(outp[n], states[n])) outp.Remove(n);
            return outp;
        }
        /// <summary>Quick fix: rebuild ONE version (left / right / up / down) of the family from its front, plus the no-pupil
        /// versions of both. Locks are ignored (the user asked for it). Returns null + a note if it cannot.</summary>
        public Dictionary<string, char[,]> FixOne(string fam, string v, out string note)
        {
            note = null; var outp = new Dictionary<string, char[,]>();
            string front = Join(fam, "front", false), target = Join(fam, v, false);
            if (!states.TryGetValue(front, out var src)) { note = "no front frame"; return null; }
            if (pupil.Count == 0 || !HasPupils(src)) { note = "Could not find the pupils in the front frame"; return null; }
            var g = (char[,])src.Clone();
            MoveEye(src, g, 0, DirX(v), DirY(v), false); MoveEye(src, g, 8, DirX(v), DirY(v), false);
            outp[target] = g;
            if (states.ContainsKey(target + "_blank") || states.ContainsKey(front + "_blank")) outp[target + "_blank"] = Blank(g);
            if (states.ContainsKey(Join(fam, "front", true))) outp[Join(fam, "front", true)] = Blank(src);
            return outp;
        }
        public void ApplyQuick(string source, Dictionary<string, char[,]> grids)
        {
            BeginMany(source, grids.Keys);
            foreach (var kv in grids) { states[kv.Key] = (char[,])kv.Value.Clone(); locked.Remove(kv.Key); if (!names.Contains(kv.Key)) names.Add(kv.Key); }
            Edited = true;
        }
        static bool Same(char[,] a, char[,] b) { for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++) if (a[y, x] != b[y, x]) return false; return true; }
        /// <summary>Apply an auto-fix result (one undo step).</summary>
        public void Apply(string source, Dictionary<string, char[,]> grids)
        {
            BeginMany(source, grids.Keys);
            foreach (var kv in grids) states[kv.Key] = (char[,])kv.Value.Clone();
            Edited = true;
        }

        static Dictionary<string, char[,]> Clone(Dictionary<string, char[,]> s) { var d = new Dictionary<string, char[,]>(); foreach (var kv in s) d[kv.Key] = (char[,])kv.Value.Clone(); return d; }

        // ---------------------------------------------------------------- edits
        public void Begin(string frame) => BeginMany(frame, new[] { frame });
        public void BeginMany(string frame, IEnumerable<string> frames)
        {
            var d = new Dictionary<string, char[,]>(); foreach (var f in frames) if (states.TryGetValue(f, out var g)) d[f] = (char[,])g.Clone();
            if (!d.ContainsKey(frame) && states.TryGetValue(frame, out var g0)) d[frame] = (char[,])g0.Clone();
            undo.Add((frame, d, new Dictionary<char, Color32>(palette))); if (undo.Count > 80) undo.RemoveAt(0); redo.Clear();
        }
        public void Set(string frame, int x, int y, char ch, bool mirror)
        {
            if (x < 0 || y < 0 || x > 15 || y > 15) return;
            var g = states[frame]; g[y, x] = ch; if (mirror) g[y, 15 - x] = ch; Edited = true;
            Split(frame, out _, out var ver, out _); if (ver != "front") locked.Add(frame);   // a hand-fixed version: auto-fix leaves it alone
        }
        (string, Dictionary<string, char[,]>, Dictionary<char, Color32>) Snapshot(string frame, Dictionary<string, char[,]> like)
        { var d = new Dictionary<string, char[,]>(); foreach (var k in like.Keys) d[k] = (char[,])states[k].Clone(); return (frame, d, new Dictionary<char, Color32>(palette)); }
        public string Undo() { if (undo.Count == 0) return null; var u = undo[undo.Count - 1]; undo.RemoveAt(undo.Count - 1); redo.Add(Snapshot(u.frame, u.grids)); foreach (var kv in u.grids) states[kv.Key] = kv.Value; Restore(u.pal); Edited = true; return u.frame; }
        public string Redo() { if (redo.Count == 0) return null; var u = redo[redo.Count - 1]; redo.RemoveAt(redo.Count - 1); undo.Add(Snapshot(u.frame, u.grids)); foreach (var kv in u.grids) states[kv.Key] = kv.Value; Restore(u.pal); Edited = true; return u.frame; }
        void Restore(Dictionary<char, Color32> p) { palette.Clear(); foreach (var kv in p) palette[kv.Key] = kv.Value; }
        public bool CanUndo => undo.Count > 0; public bool CanRedo => redo.Count > 0;
        public void ResetFrame(string frame) { if (!opened.TryGetValue(frame, out var g)) return; Begin(frame); states[frame] = (char[,])g.Clone(); Edited = true; }
        /// <summary>Recolour a palette entry: every frame that uses it changes.</summary>
        public void SetPalette(string frame, char ch, Color32 c) { Begin(frame); palette[ch] = c; Edited = true; }
        public char AddColour(Color32 c)
        {
            foreach (var kv in palette) if (kv.Value.r == c.r && kv.Value.g == c.g && kv.Value.b == c.b) return kv.Key;
            foreach (char ch in "abefijlnopqrtuvxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789") if (!palette.ContainsKey(ch)) { palette[ch] = c; palOrder.Add(ch); Edited = true; return ch; }
            return palOrder.Count > 0 ? palOrder[0] : 'k';
        }

        // ---------------------------------------------------------------- face behind the grid (live skin)
        public struct Face { public Color32[] comp; public bool[] hatOp, bangs, outer; }
        /// <summary>skinPx(x, y) = the skin colour at a 64-space pixel (0 = top).</summary>
        public static Face ReadFace(Func<int, int, Color32> skinPx)
        {
            var f = new Face { comp = new Color32[64], hatOp = new bool[64], bangs = new bool[64], outer = new bool[64] };
            var hair = new List<Color32>();
            for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++) { hair.Add(skinPx(8 + x, y)); var h = skinPx(40 + x, y); if (h.a > 127) hair.Add(h); }
            bool IsHair(Color32 c) { foreach (var h in hair) { float d = Mathf.Sqrt((h.r - c.r) * (h.r - c.r) + (h.g - c.g) * (h.g - c.g) + (h.b - c.b) * (h.b - c.b)); if (d < 24) return true; } return false; }
            for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++)
                {
                    int i = y * 8 + x; var b = skinPx(8 + x, 8 + y); var h = skinPx(40 + x, 8 + y);
                    if (h.a > 127) { f.comp[i] = h; f.hatOp[i] = true; } else f.comp[i] = b;
                    bool hairy = IsHair(f.comp[i]);
                    f.bangs[i] = f.hatOp[i] && hairy; f.outer[i] = f.hatOp[i] && !hairy;
                }
            return f;
        }

        // ---------------------------------------------------------------- frames (same as the bake)
        /// <summary>One state as the 512 x 256 strip (Unity rows: index 0 = bottom). Plane A = left half, plane B = right half.</summary>
        public Color32[] Strip(string state, Face f)
        {
            var px = new Color32[512 * 256];
            if (!states.TryGetValue(state, out var g)) return px;
            for (int sy = 0; sy < 16; sy++) for (int sx = 0; sx < 16; sx++)
                {
                    char ch = g[sy, sx]; if (ch == '.' || ch == ' ' || !palette.TryGetValue(ch, out var c)) continue;
                    int ox = f.outer[(sy >> 1) * 8 + (sx >> 1)] ? 256 : 0;
                    for (int yy = 0; yy < 16; yy++) for (int xx = 0; xx < 16; xx++) px[(255 - (sy * 16 + yy)) * 512 + ox + sx * 16 + xx] = new Color32(c.r, c.g, c.b, 255);
                }
            return px;
        }

        static readonly string[] Open = { "normal", "wide", "suspicious", "sleepy", "angry", "sad" };
        string BlinkOf(string pose)
        {
            if (Array.IndexOf(Open, pose) < 0) return pose;
            if (states.ContainsKey(pose + "_blink")) return pose + "_blink";
            if ((pose == "suspicious" || pose == "sleepy" || pose == "angry" || pose == "sad") && states.ContainsKey("closed")) return "closed";
            return states.ContainsKey("blink") ? "blink" : pose;
        }

        /// <summary>Writes <key>.eyes.json + faceframes.json (old ones in backup/).</summary>
        public void Save(Face f)
        {
            string bk = Path.Combine(dir, "backup"); Directory.CreateDirectory(bk); string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            // eye pack
            var pal = new Dictionary<string, object>(); foreach (var ch in palOrder) if (palette.TryGetValue(ch, out var c)) pal[ch.ToString()] = "#" + ColorUtility.ToHtmlStringRGB(c).ToLowerInvariant();
            var st = new Dictionary<string, object>();
            foreach (var n in names) { var g = states[n]; var rows = new List<object>(); for (int y = 0; y < 16; y++) { var cs = new char[16]; for (int x = 0; x < 16; x++) cs[x] = g[y, x]; rows.Add(new string(cs)); } st[n] = rows; }
            raw["palette"] = pal; raw["states"] = st;
            var lk = new List<object>(); foreach (var n in locked) if (states.ContainsKey(n)) lk.Add(n); raw["locked"] = lk;
            if (File.Exists(path)) File.Copy(path, Path.Combine(bk, Path.GetFileNameWithoutExtension(path) + "." + stamp + ".json"), true);
            File.WriteAllText(path, Json.Write(raw, false));
            // faceframes.json
            var moods = new Dictionary<string, string>();
            try
            {
                var pp = Path.Combine(dir, "profile.json");
                if (File.Exists(pp) && (Json.Parse(File.ReadAllText(pp)) as Dictionary<string, object>)?.O("eyeMoods") is Dictionary<string, object> em)
                    foreach (var kv in em) if (kv.Value is string s) moods[kv.Key] = s;
            }
            catch { }
            if (moods.Count == 0) moods["neutral"] = "normal";
            var tex = new Texture2D(512, 256, TextureFormat.RGBA32, false, false); var cache = new Dictionary<string, string>();
            string Url(string state)
            {
                if (cache.TryGetValue(state, out var u)) return u;
                tex.SetPixels32(Strip(state, f)); tex.Apply(false);
                return cache[state] = "data:image/png;base64," + Convert.ToBase64String(tex.EncodeToPNG());
            }
            var frames = new Dictionary<string, object>();
            foreach (var kv in moods)
            {
                string pose = states.ContainsKey(kv.Value) ? kv.Value : "normal";
                frames[kv.Key] = Url(pose); frames[kv.Key + "_blink"] = Url(BlinkOf(pose));
            }
            for (int gx = -2; gx <= 2; gx++) foreach (int gy in new[] { -1, 0, 1 })
                {
                    if (gx == 0 && gy == 0) continue;
                    string dirn = gx != 0 ? (gx < 0 ? "left" : "right") : (gy > 0 ? "up" : "down");
                    if (states.ContainsKey("look_" + dirn)) frames["neutral_g" + gx + "_" + gy] = Url("look_" + dirn);
                }
            var baseTex = new Texture2D(512, 512, TextureFormat.RGBA32, false, false); baseTex.SetPixels32(new Color32[512 * 512]); baseTex.Apply(false);
            var ff = new Dictionary<string, object>
            {
                { "material", "Face_Eyes" }, { "size", 512 }, { "rect", new List<object> { 0, 0, 512, 256 } },
                { "base", "data:image/png;base64," + Convert.ToBase64String(baseTex.EncodeToPNG()) }, { "frames", frames },
                { "notes", "Block character eye pack (eyes only, no mouth). Left half = face plane A (base), right half = plane B (hat layer). Written by the Paint studio." },
            };
            UnityEngine.Object.Destroy(tex); UnityEngine.Object.Destroy(baseTex);
            var ffp = Path.Combine(dir, "faceframes.json");
            if (File.Exists(ffp)) File.Copy(ffp, Path.Combine(bk, "faceframes." + stamp + ".json"), true);
            File.WriteAllText(ffp, Json.Write(ff, false));
            opened = Clone(states); Edited = false;
        }
    }
}
