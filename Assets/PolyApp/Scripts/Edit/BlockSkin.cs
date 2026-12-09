// [block skin] Paint studio mode for BLOCK characters (Minecraft-skin characters, profile "type": "mcskin", e.g. Nina).
// Opens automatically in the Paint studio for them (Noa / the bot / Corona keep the normal texture painter, unchanged).
// Edits the character's real skin pixel by pixel: one click = one skin pixel (64 x 64 skin space, HD skins paint the whole
// block of texels), on the 3D view or on the flat skin canvas. Tools: brush (1-3 px), eraser (back to the skin as opened),
// pick, fill (connected, similar colour) and recolour (every similar pixel in the whole skin = recolour an outfit part).
// Save writes <character folder>/skin.png (old one in backup/), the character loads skin.png at start (PolyCharacter
// ApplyBlockSkin, no rebake), and exact colour swaps made on the face are also applied to faceframes.json so the drawn
// eyes' lid skin keeps matching the face. Eye colours themselves stay in the Skin Studio page's eye editor.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace PolyApp
{
    public class BlockSkin
    {
        public static bool IsBlock(string key)
        {
            try
            {
                var pp = Path.Combine(PolyPaths.Character(key), "profile.json");
                return File.Exists(pp) && Json.Parse(File.ReadAllText(pp)) is Dictionary<string, object> p && p.S("type", "") == "mcskin";
            }
            catch { return false; }
        }

        public readonly PaintKit.PTex T;
        public readonly string key, dir;
        public readonly int k;                  // texels per skin pixel (1 for 64 x 64 skins)
        Color32[] opened;                        // the skin as opened / last saved (eraser + face colour swaps)
        readonly List<Color32[]> undo = new List<Color32[]>(), redo = new List<Color32[]>();
        public bool Edited { get; private set; }
        public int brush = 1;                    // skin pixels
        public float tolerance = 18;
        public bool loadedFile;

        public BlockSkin(PaintKit kit, string key)
        {
            this.key = key; dir = PolyPaths.Character(key);
            // the skin = image 0 of the bake (Block_Skin); NOT simply the biggest texture: extra parts (a 3D mask...) carry
            // their own, bigger pictures. Fallback for other models: the biggest square texture.
            if (kit.texByImage.TryGetValue(0, out var t0) && t0.w == t0.h && t0.w >= 64 && t0.w % 64 == 0) T = t0;
            else foreach (var t in kit.texByImage.Values) if (T == null || t.w * t.h > T.w * T.h) T = t;
            if (T == null) throw new Exception("no skin texture in " + key + "'s model");
            k = Mathf.Max(1, T.w / 64);
            // the character's skin.png wins over the copy baked into model.glb
            var sp = Path.Combine(dir, "skin.png");
            if (File.Exists(sp))
            {
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
                if (tex.LoadImage(File.ReadAllBytes(sp), false) && tex.width == T.w && tex.height == T.h) { T.data = tex.GetPixels32(); loadedFile = true; }
                UnityEngine.Object.Destroy(tex);
            }
            T.orig = (Color32[])T.data.Clone(); T.dirty = true;
            opened = (Color32[])T.data.Clone();
            foreach (var t in kit.texByImage.Values) if (t.gpu) { t.gpu.filterMode = FilterMode.Point; t.gpu.anisoLevel = 0; }   // crisp pixels, never smoothed
        }

        // ---------------------------------------------------------------- coordinates
        /// <summary>Texture texel (Unity rows, 0 = bottom) -> skin pixel (64 space, 0 = top).</summary>
        public Vector2Int SkinPx(int tx, int ty) => new Vector2Int(tx / k, (T.h - 1 - ty) / k);
        Color32 GetS(int sx, int sy) => T.data[(T.h - 1 - sy * k) * T.w + sx * k];
        void SetS(int sx, int sy, Color32 c)
        {
            if (sx < 0 || sy < 0 || sx >= T.w / k || sy >= T.h / k) return;
            for (int y = 0; y < k; y++) for (int x = 0; x < k; x++) T.data[(T.h - 1 - (sy * k + y)) * T.w + sx * k + x] = c;
        }
        static bool Near(Color32 a, Color32 b, float tol) => a.a > 127 == b.a > 127 && Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b) <= tol * 3;

        // ---------------------------------------------------------------- edits (each one undoable)
        public void Begin() { undo.Add((Color32[])T.data.Clone()); if (undo.Count > 60) undo.RemoveAt(0); redo.Clear(); }
        void Changed() { T.dirty = true; Edited = true; }

        /// <summary>Brush / eraser at a skin pixel (call Begin once per stroke).</summary>
        public void Paint(Vector2Int s, Color32 c, bool erase)
        {
            int r = brush - 1, n = T.w / k;
            for (int dy = -r; dy <= r; dy++) for (int dx = -r; dx <= r; dx++)
            {
                int x = s.x + dx, y = s.y + dy; if (x < 0 || y < 0 || x >= n || y >= n) continue;
                if (erase) SetS(x, y, opened[(T.h - 1 - y * k) * T.w + x * k]);
                else { var o = GetS(x, y); SetS(x, y, new Color32(c.r, c.g, c.b, o.a)); }   // 3D brush keeps see-through outer-layer pixels see-through
            }
            Changed();
        }
        /// <summary>Canvas brush: also paints transparent outer-layer pixels (adds clothes / hair pixels).</summary>
        public void PaintSolid(Vector2Int s, Color32 c)
        {
            int r = brush - 1;
            for (int dy = -r; dy <= r; dy++) for (int dx = -r; dx <= r; dx++) SetS(s.x + dx, s.y + dy, new Color32(c.r, c.g, c.b, 255));
            Changed();
        }
        public Color32 Pick(Vector2Int s) => GetS(s.x, s.y);

        /// <summary>Flood fill over connected similar pixels of the same face of the skin layout (4-neighbours in skin space).</summary>
        public int Fill(Vector2Int s, Color32 c)
        {
            int n = T.w / k; var seed = GetS(s.x, s.y); var seen = new bool[n * n]; var st = new Stack<Vector2Int>(); st.Push(s); int cnt = 0;
            Begin();
            while (st.Count > 0)
            {
                var p = st.Pop(); if (p.x < 0 || p.y < 0 || p.x >= n || p.y >= n || seen[p.y * n + p.x]) continue;
                seen[p.y * n + p.x] = true; var o = GetS(p.x, p.y); if (!Near(o, seed, tolerance)) continue;
                SetS(p.x, p.y, new Color32(c.r, c.g, c.b, o.a)); cnt++;
                st.Push(new Vector2Int(p.x + 1, p.y)); st.Push(new Vector2Int(p.x - 1, p.y)); st.Push(new Vector2Int(p.x, p.y + 1)); st.Push(new Vector2Int(p.x, p.y - 1));
            }
            Changed(); return cnt;
        }

        /// <summary>Recolour: every pixel similar to the clicked one, anywhere on the skin (e.g. the whole jacket). Shading kept:
        /// each pixel keeps its brightness difference from the clicked colour.</summary>
        public int Recolour(Vector2Int s, Color32 c)
        {
            int n = T.w / k; var seed = GetS(s.x, s.y); int cnt = 0;
            Begin();
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
            {
                var o = GetS(x, y); if (o.a < 128 || !Near(o, seed, tolerance)) continue;
                int d = (o.r + o.g + o.b - seed.r - seed.g - seed.b) / 3;
                SetS(x, y, new Color32((byte)Mathf.Clamp(c.r + d, 0, 255), (byte)Mathf.Clamp(c.g + d, 0, 255), (byte)Mathf.Clamp(c.b + d, 0, 255), o.a)); cnt++;
            }
            Changed(); return cnt;
        }

        public bool CanUndo => undo.Count > 0; public bool CanRedo => redo.Count > 0;
        public void Undo() { if (undo.Count == 0) return; redo.Add((Color32[])T.data.Clone()); T.data = undo[undo.Count - 1]; undo.RemoveAt(undo.Count - 1); T.dirty = true; Edited = !Same(T.data, opened); }
        public void Redo() { if (redo.Count == 0) return; undo.Add((Color32[])T.data.Clone()); T.data = redo[redo.Count - 1]; redo.RemoveAt(redo.Count - 1); T.dirty = true; Edited = !Same(T.data, opened); }
        public void ResetAll() { Begin(); T.data = (Color32[])opened.Clone(); T.dirty = true; Edited = false; }
        static bool Same(Color32[] a, Color32[] b) { for (int i = 0; i < a.Length; i++) if (a[i].r != b[i].r || a[i].g != b[i].g || a[i].b != b[i].b || a[i].a != b[i].a) return false; return true; }

        // ---------------------------------------------------------------- save
        /// <summary>Writes skin.png (backup of the old one), applies the face's exact colour swaps to faceframes.json. Returns a note.</summary>
        /// <summary>Exact colour swaps made on the face (base 8..15 x 8..15, hat 40..47 x 8..15) since opening: old RGB -> new.</summary>
        public Dictionary<int, Color32> FaceColourMap()
        {
            var map = new Dictionary<int, Color32>(); var bad = new HashSet<int>();
            foreach (int x0 in new[] { 8, 40 })
                for (int sy = 8; sy < 16; sy++) for (int sx = x0; sx < x0 + 8; sx++)
                    {
                        int i = (T.h - 1 - sy * k) * T.w + sx * k; var a = opened[i]; var b = T.data[i];
                        if (a.a < 128 || (a.r == b.r && a.g == b.g && a.b == b.b)) continue;
                        int kk = a.r << 16 | a.g << 8 | a.b;
                        if (map.TryGetValue(kk, out var have) && (have.r != b.r || have.g != b.g || have.b != b.b)) bad.Add(kk); else map[kk] = b;
                    }
            // only a FULL recolour counts (every face pixel of that colour changed) — painting a few face pixels must not
            // drag the eye pack's lashes / pupils along with it
            foreach (int x0 in new[] { 8, 40 })
                for (int sy = 8; sy < 16; sy++) for (int sx = x0; sx < x0 + 8; sx++)
                    {
                        int i = (T.h - 1 - sy * k) * T.w + sx * k; var b = T.data[i]; if (b.a < 128) continue;
                        bad.Add(b.r << 16 | b.g << 8 | b.b);   // old colour still on the face = partial paint
                    }
            foreach (var kb in bad) map.Remove(kb);
            return map;
        }
        public Color32 SkinAt(int sx, int sy) => GetS(sx, sy);

        /// <summary>Writes skin.png only (the eye pack / faceframes are saved by EyePack).</summary>
        public void SaveSkinOnly()
        {
            string sp = Path.Combine(dir, "skin.png"), bk = Path.Combine(dir, "backup"); Directory.CreateDirectory(bk);
            if (File.Exists(sp)) File.Copy(sp, Path.Combine(bk, "skin." + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png"), true);
            var tex = new Texture2D(T.w, T.h, TextureFormat.RGBA32, false, false); tex.SetPixels32(T.data); tex.Apply(false);
            File.WriteAllBytes(sp, tex.EncodeToPNG()); UnityEngine.Object.Destroy(tex);
            opened = (Color32[])T.data.Clone(); T.orig = (Color32[])T.data.Clone(); Edited = false;
        }

        public string Save()
        {
            string sp = Path.Combine(dir, "skin.png"), bk = Path.Combine(dir, "backup");
            Directory.CreateDirectory(bk);
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            if (File.Exists(sp)) File.Copy(sp, Path.Combine(bk, "skin." + stamp + ".png"), true);
            var tex = new Texture2D(T.w, T.h, TextureFormat.RGBA32, false, false); tex.SetPixels32(T.data); tex.Apply(false);
            File.WriteAllBytes(sp, tex.EncodeToPNG()); UnityEngine.Object.Destroy(tex);
            string note = "skin.png saved";
            try { int f = FaceSwaps(bk, stamp); if (f > 0) note += ", eye frames recoloured to match the face (" + f + " colour" + (f > 1 ? "s" : "") + ")"; }
            catch (Exception e) { note += " (eye frames not updated: " + e.Message + ")"; Debug.LogWarning("[block skin] faceframes: " + e); }
            opened = (Color32[])T.data.Clone(); T.orig = (Color32[])T.data.Clone(); Edited = false;
            return note;
        }

        // face region (base face 8..15 x 8..15, hat layer 40..47 x 8..15): old -> new colours that changed the same way everywhere
        int FaceSwaps(string bk, string stamp)
        {
            var map = new Dictionary<int, Color32>(); var bad = new HashSet<int>();
            foreach (int x0 in new[] { 8, 40 })
                for (int sy = 8; sy < 16; sy++) for (int sx = x0; sx < x0 + 8; sx++)
                {
                    int i = (T.h - 1 - sy * k) * T.w + sx * k; var a = opened[i]; var b = T.data[i];
                    if (a.a < 128 || (a.r == b.r && a.g == b.g && a.b == b.b)) continue;
                    int key = a.r << 16 | a.g << 8 | a.b;
                    if (map.TryGetValue(key, out var have) && (have.r != b.r || have.g != b.g || have.b != b.b)) bad.Add(key); else map[key] = b;
                }
            foreach (var kb in bad) map.Remove(kb);
            if (map.Count == 0) return 0;
            var ffp = Path.Combine(dir, "faceframes.json"); if (!File.Exists(ffp)) return 0;
            var d = Json.Parse(File.ReadAllText(ffp)) as Dictionary<string, object>; var fr = d?.O("frames"); if (fr == null) return 0;
            File.Copy(ffp, Path.Combine(bk, "faceframes." + stamp + ".json"), true);
            var dec = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            foreach (var name in new List<string>(fr.Keys))
            {
                if (!(fr[name] is string url)) continue;
                int c = url.IndexOf(','); if (!dec.LoadImage(Convert.FromBase64String(url.Substring(c + 1)), false)) continue;
                var px = dec.GetPixels32(); bool any = false;
                for (int i = 0; i < px.Length; i++)
                {
                    var p = px[i]; if (p.a == 0) continue;
                    if (map.TryGetValue(p.r << 16 | p.g << 8 | p.b, out var nc)) { px[i] = new Color32(nc.r, nc.g, nc.b, p.a); any = true; }
                }
                if (!any) continue;
                dec.SetPixels32(px); dec.Apply(false);
                fr[name] = "data:image/png;base64," + Convert.ToBase64String(dec.EncodeToPNG());
            }
            UnityEngine.Object.Destroy(dec);
            File.WriteAllText(ffp, Json.Write(d, false));
            return map.Count;
        }
    }
}
