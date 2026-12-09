// [pixel face] Live pixel-art face (Soft B kit and kits in the same format), drawn at run time from art data + settings
// instead of pre-rendered PNG frames, so the Face tuner (Edit/FaceTuner.cs) can move / size / tilt / recolour it live.
// faceframes.json "pixelface": {
//   "data":     the kit's art (canvas, moods {split, shadow, mouth, open[2], blink[2], closed[2]}, glance, talk, palette),
//   "settings": {anchorX, anchorY, cellW, cellH, eyeGap, eyeTilt, mouthDx, mouthDy, mouthW, mouthH, palette[9]},
//   "base":     PNG data URL, the face texture with NO art (skin; fringe gaps already hair coloured),
//   "area":     PNG data URL, alpha = where face art may show (the visible face; under the fringe / its gaps = 0) }
// Same drawing rules as alice_face_fitting.html and build_alice_face.py: cells of cellW x cellH texture px, eye gap,
// eye tilt (each eye turned round its own centre, nearest art pixel), mouth on its own grid (mouthW / mouthH).
// Frames come out in Unity row order (row 0 = bottom) for FaceFrames.
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace PolyApp
{
    public class PixelFace
    {
        public class Layer { public int x, y; public string[] rows; public int W; }
        class MoodArt { public int split; public Layer shadow, mouth; public Layer[] open, blink, closed; }

        const int PADC = 16;
        const string CH = ".0123456789abcdefghijklmnopqrstuvwxyz";
        public static readonly string[] Moods = { "neutral", "flat", "bored", "sleepy", "yandere", "sad" };

        public readonly int size;
        int cw0, ch0;                        // art canvas (90 x 90)
        readonly Dictionary<string, MoodArt> moods = new Dictionary<string, MoodArt>();
        readonly Dictionary<string, Layer[]> glance = new Dictionary<string, Layer[]>();
        readonly Layer[] talk = new Layer[4];
        public Color32[] basePx;             // Unity row order, size x size
        bool[] area;                         // Unity row order
        public Color32[] defaultPalette;

        // [image eyes] opt-in by data: "data.imageEyes" = drawn eye pictures (e.g. Google Flow edits of a reference) instead of
        // art cells, placed by the SAME settings (cellW / cellH = size, anchor = place, eyeGap, eyeTilt), so the Face tuner moves
        // and sizes them live. Kits without the block draw exactly as before.
        //   "imageEyes": { "rect": [[x,y,w,h],[x,y,w,h]]  (left / right eye in art units, canvas coords before PADC and gap),
        //                  "images": {id: PNG data URL}  (RGBA: rgb = colour relative to the skin, x 1.06; a = coverage),
        //                  "moods": {mood: {"open":[idL,idR], "blink":[..], "closed":[..]}}, "glance": {"x_y":[idL,idR]} }
        //   Pixels are multiplied onto the base skin (out = skin * lerp(1, rgb * 1.06 / 255, a)), so no edge ever shows.
        class ImgEye { public Color32[] px; public int w, h; }
        bool imgMode;
        readonly float[][] imgRect = new float[2][];
        readonly Dictionary<string, ImgEye[]> imgState = new Dictionary<string, ImgEye[]>();
        readonly List<string> imgGlance = new List<string>();
        public bool ImageEyes => imgMode;

        // ---- settings (the tuner edits these, then calls FaceFrames.PixelChanged)
        public float anchorX = 512, anchorY = 560, cellW = 12, cellH = 12, eyeTilt = 0, mouthW = 1, mouthH = 1;
        public int eyeGap = 2, mouthDx = 0, mouthDy = 0;
        public Color32[] palette;

        public IEnumerable<string> MoodNames => moods.Keys;

        public PixelFace(Dictionary<string, object> block, int size, Func<string, (Color32[] px, int w, int h)> decode)
        {
            this.size = size;
            var d = block.O("data") ?? throw new Exception("pixelface: no data");
            var cv = d.L("canvas"); cw0 = cv != null ? Convert.ToInt32(cv[0]) : 90; ch0 = cv != null ? Convert.ToInt32(cv[1]) : 90;
            var md = d.O("moods");
            foreach (var kv in md)
            {
                var m = kv.Value as Dictionary<string, object>; if (m == null) continue;
                moods[kv.Key] = new MoodArt { split = m.I("split", 40), shadow = L(m.Get("shadow")), mouth = L(m.Get("mouth")), open = Pair(m.Get("open")), blink = Pair(m.Get("blink")), closed = Pair(m.Get("closed")) };
            }
            var gl = d.O("glance"); if (gl != null) foreach (var kv in gl) glance[kv.Key] = Pair(kv.Value);
            var tl = d.L("talk"); if (tl != null) for (int i = 0; i < 4 && i < tl.Count; i++) talk[i] = L(tl[i]);
            defaultPalette = Pal(d.L("palette")) ?? new Color32[9];
            palette = (Color32[])defaultPalette.Clone();
            var b = decode(block.S("base"));
            basePx = b.px != null && b.w == size && b.h == size ? b.px : Fill(size, new Color32(246, 244, 242, 255));
            var a = decode(block.S("area"));
            area = new bool[size * size];
            if (a.px != null && a.w == size && a.h == size) for (int i = 0; i < area.Length; i++) area[i] = a.px[i].a > 127;
            else for (int i = 0; i < area.Length; i++) area[i] = true;
            Apply(block.O("settings"));
            if (d.O("imageEyes") is Dictionary<string, object> ie) InitImageEyes(ie, decode);   // [image eyes]
            if (imgMode && d.O("imageMouth") is Dictionary<string, object> im) InitImageMouth(im, decode);   // [image mouth]
        }

        static Color32[] Fill(int n, Color32 c) { var p = new Color32[n * n]; for (int i = 0; i < p.Length; i++) p[i] = c; return p; }
        static Layer L(object o)
        {
            if (!(o is Dictionary<string, object> m)) return null;
            var rl = m.L("rows"); if (rl == null) return null;
            var ly = new Layer { x = m.I("x"), y = m.I("y"), rows = new string[rl.Count] };
            for (int i = 0; i < rl.Count; i++) { ly.rows[i] = rl[i] as string ?? ""; ly.W = Math.Max(ly.W, ly.rows[i].Length); }
            return ly;
        }
        static Layer[] Pair(object o) { var l = o as List<object>; return l != null && l.Count >= 2 ? new[] { L(l[0]), L(l[1]) } : null; }
        static Color32[] Pal(List<object> l)
        {
            if (l == null) return null; var p = new Color32[l.Count];
            for (int i = 0; i < l.Count; i++) { var c = l[i] as List<object>; if (c == null || c.Count < 3) continue; p[i] = new Color32(B(c[0]), B(c[1]), B(c[2]), 255); }
            return p;
        }
        static byte B(object v) => (byte)Mathf.Clamp(Mathf.RoundToInt(Convert.ToSingle(v)), 0, 255);

        // ---------------- settings in / out ----------------
        public void Apply(Dictionary<string, object> s)
        {
            if (s == null) return;
            anchorX = s.F("anchorX", anchorX); anchorY = s.F("anchorY", anchorY); cellW = s.F("cellW", cellW); cellH = s.F("cellH", cellH);
            eyeGap = s.I("eyeGap", eyeGap); eyeTilt = s.F("eyeTilt", eyeTilt); mouthDx = s.I("mouthDx", mouthDx); mouthDy = s.I("mouthDy", mouthDy);
            mouthW = s.F("mouthW", mouthW); mouthH = s.F("mouthH", mouthH);
            var p = Pal(s.L("palette")); if (p != null && p.Length >= defaultPalette.Length) palette = p;
        }

        public Dictionary<string, object> Settings()
        {
            var pl = new List<object>();
            foreach (var c in palette) pl.Add(new List<object> { (double)c.r, (double)c.g, (double)c.b });
            return new Dictionary<string, object> {
                { "anchorX", (double)Mathf.Round(anchorX) }, { "anchorY", (double)Mathf.Round(anchorY) }, { "cellW", (double)R2(cellW) }, { "cellH", (double)R2(cellH) },
                { "eyeGap", (double)eyeGap }, { "eyeTilt", (double)R2(eyeTilt) }, { "mouthDx", (double)mouthDx }, { "mouthDy", (double)mouthDy },
                { "mouthW", (double)R2(mouthW) }, { "mouthH", (double)R2(mouthH) }, { "palette", pl } };
        }
        static float R2(float v) => Mathf.Round(v * 100f) / 100f;

        // ---------------- art composition ----------------
        int CW => cw0 + 2 * PADC;

        static void Put(short[] can, byte[] part, int W, int H, Layer l, int dx, int dy, byte tag, int xf = int.MinValue, int xt = int.MaxValue)
        {
            if (l == null) return;
            for (int r = 0; r < l.rows.Length; r++)
            {
                var row = l.rows[r];
                for (int c = 0; c < row.Length; c++)
                {
                    int v = CH.IndexOf(row[c]) - 1; if (v < 0) continue;
                    int sx = l.x + c; if (sx < xf || sx >= xt) continue;
                    int y = l.y + r + dy, x = sx + dx;
                    if (y >= 0 && y < H && x >= 0 && x < W) { can[y * W + x] = (short)(v + 1); part[y * W + x] = tag; }
                }
            }
        }

        /// <summary>Eye canvas (rows x CW): palette index + 1 per art pixel, 0 = empty. gl = glance (x, y) or null.</summary>
        public short[] Eyes(string mood, string eyes, Vector2Int? gl, out int W, out int H)
        {
            if (imgMode) return ImgMask(mood, eyes, gl, out W, out H);   // [image eyes] cells the pictures cover (for rects + checks)
            W = CW; H = ch0;
            var can = new short[W * H]; var part = new byte[W * H];
            if (!moods.TryGetValue(mood, out var M)) M = moods["neutral"];
            int g = eyeGap, gl0 = -FloorDiv(g, 2), gr = g - FloorDiv(g, 2);
            int sp = M.split;
            Put(can, part, W, H, M.shadow, PADC + gl0, 0, 1, int.MinValue, sp); Put(can, part, W, H, M.shadow, PADC + gr, 0, 1, sp, int.MaxValue);
            Layer[] LR = null;
            if (gl.HasValue && glance.TryGetValue(gl.Value.x + "_" + gl.Value.y, out var gg)) LR = gg;
            if (LR == null) LR = eyes == "blink" ? M.blink : eyes == "closed" ? M.closed : M.open;
            if (LR != null) { Put(can, part, W, H, LR[0], PADC + gl0, 0, 1); Put(can, part, W, H, LR[1], PADC + gr, 0, 1); }
            if (g > 0)
            {
                int a = PADC + sp - 1 + gl0, b = PADC + sp + gr;
                if (a >= 0 && b < W)
                    for (int y = 0; y < H; y++) { short va = can[y * W + a]; if (va != 0 && va == can[y * W + b]) for (int x = a + 1; x < b; x++) { can[y * W + x] = va; part[y * W + x] = 1; } }
            }
            Tilt(can, part, W, H, M, gl0, gr);
            return can;
        }
        static int FloorDiv(int a, int b) => (int)Math.Floor(a / (double)b);

        void Tilt(short[] can, byte[] part, int W, int H, MoodArt M, int gl0, int gr)
        {
            float a = eyeTilt * Mathf.Deg2Rad; if (Mathf.Abs(a) < 1e-4f || M.open == null) return;
            var src = (short[])can.Clone(); var sp = (byte[])part.Clone();
            int bx = PADC + M.split + FloorDiv(gl0 + gr, 2);
            for (int side = 0; side < 2; side++)
            {
                var L0 = M.open[side]; if (L0 == null) continue;
                float cx = L0.x + PADC + (side == 0 ? gl0 : gr) + L0.W / 2f, cy = L0.y + L0.rows.Length / 2f;
                float th = side == 0 ? a : -a, c = Mathf.Cos(th), sn = Mathf.Sin(th);
                int x0 = side == 0 ? 0 : bx, x1 = side == 0 ? bx : W;
                for (int y = 0; y < H; y++)
                    for (int x = x0; x < x1; x++)
                    {
                        int i = y * W + x; if (part[i] == 1) { can[i] = 0; part[i] = 0; }
                        float dx = x + .5f - cx, dy = y + .5f - cy;
                        int sx = Mathf.FloorToInt(cx + dx * c + dy * sn), sy = Mathf.FloorToInt(cy - dx * sn + dy * c);
                        if (sx < x0 || sx >= x1 || sy < 0 || sy >= H) continue;
                        int j = sy * W + sx; if (sp[j] == 1 && part[i] == 0) { can[i] = src[j]; part[i] = 1; }
                    }
            }
        }

        public struct Cell { public float x, y, w, h; public int v; }
        /// <summary>Mouth cells in art units (centre col 45, row 55.5 = the neutral mouth). talk = 0..3 or -1 = the mood's own mouth.</summary>
        public List<Cell> Mouth(string mood, int talkIdx)
        {
            if (imgMouth) return ImgMouthCells(MouthImg(mood, talkIdx));   // [image mouth] cells the picture covers (rects + checks)
            Layer l = talkIdx >= 0 ? talk[Mathf.Clamp(talkIdx, 0, 3)] : (moods.TryGetValue(mood, out var M) ? M.mouth : moods["neutral"].mouth);
            var o = new List<Cell>(); if (l == null) return o;
            float cx = 45 + mouthDx, cy = 55.5f + mouthDy;
            for (int r = 0; r < l.rows.Length; r++)
                for (int c = 0; c < l.rows[r].Length; c++)
                {
                    int v = CH.IndexOf(l.rows[r][c]) - 1; if (v < 0) continue;
                    o.Add(new Cell { x = cx + (l.x + c - 45) * mouthW, y = cy + (l.y + r - 55.5f) * mouthH, w = mouthW, h = mouthH, v = v + 1 });
                }
            return o;
        }

        static int JR(float v) => Mathf.FloorToInt(v + 0.5f);
        public RectInt EyeCellRect(int x, int y) => R(JR(anchorX + (x - PADC - 45) * cellW), JR(anchorY + (y - 47) * cellH), JR(anchorX + (x - PADC - 44) * cellW), JR(anchorY + (y - 46) * cellH));
        public RectInt MouthCellRect(Cell q)
        {
            int x0 = JR(anchorX + (q.x - 45) * cellW), y0 = JR(anchorY + (q.y - 47) * cellH);
            int x1 = Math.Max(x0 + 1, JR(anchorX + (q.x + q.w - 45) * cellW)), y1 = Math.Max(y0 + 1, JR(anchorY + (q.y + q.h - 47) * cellH));
            return R(x0, y0, x1, y1);
        }
        static RectInt R(int x0, int y0, int x1, int y1) => new RectInt(x0, y0, x1 - x0, y1 - y0);   // IMAGE coords (y down)

        // ---------------- rects (image coords) ----------------
        public void Rects(out RectInt rect, out RectInt mouthRect)
        {
            int ex0 = int.MaxValue, ey0 = int.MaxValue, ex1 = int.MinValue, ey1 = int.MinValue;
            void Grow(RectInt r, ref int a0, ref int b0, ref int a1, ref int b1) { a0 = Math.Min(a0, r.xMin); b0 = Math.Min(b0, r.yMin); a1 = Math.Max(a1, r.xMax); b1 = Math.Max(b1, r.yMax); }
            var states = new[] { "open", "blink", "closed" };
            foreach (var m in moods.Keys)
                foreach (var st in states)
                {
                    var can = Eyes(m, st, null, out int W, out int H);
                    for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) if (can[y * W + x] != 0) Grow(EyeCellRect(x, y), ref ex0, ref ey0, ref ex1, ref ey1);
                }
            if (imgMode) for (int s = 0; s < 2; s++) { var ir = ImgTexRect(s); if (ir.width > 0) Grow(ir, ref ex0, ref ey0, ref ex1, ref ey1); }   // [image eyes] tilt included
            foreach (var key in GlanceKeys)
            {
                var p = key.Split('_'); if (p.Length != 2) continue;
                var can = Eyes("neutral", "open", new Vector2Int(int.Parse(p[0]), int.Parse(p[1])), out int W, out int H);
                for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) if (can[y * W + x] != 0) Grow(EyeCellRect(x, y), ref ex0, ref ey0, ref ex1, ref ey1);
            }
            int mx0 = int.MaxValue, my0 = int.MaxValue, mx1 = int.MinValue, my1 = int.MinValue;
            foreach (var m in moods.Keys) foreach (var q in Mouth(m, -1)) Grow(MouthCellRect(q), ref mx0, ref my0, ref mx1, ref my1);
            for (int i = 0; i < 4; i++) foreach (var q in Mouth("neutral", i)) Grow(MouthCellRect(q), ref mx0, ref my0, ref mx1, ref my1);
            int pad = Mathf.CeilToInt(Mathf.Max(cellW, cellH));
            int x0 = Math.Min(ex0, mx0) - pad, y0 = Math.Min(ey0, my0) - pad, x1 = Math.Max(ex1, mx1) + pad, y1 = Math.Max(ey1, my1) + pad;
            x0 = Mathf.Clamp(x0, 0, size - 1); y0 = Mathf.Clamp(y0, 0, size - 1); x1 = Mathf.Clamp(x1, x0 + 1, size); y1 = Mathf.Clamp(y1, y0 + 1, size);
            rect = R(x0, y0, x1, y1);
            int mp = Math.Max(2, pad / 3);
            int a0 = Mathf.Clamp(mx0 - mp, x0, x1 - 1), b0 = Mathf.Clamp(my0 - mp, y0, y1 - 1), a1 = Mathf.Clamp(mx1 + mp, a0 + 1, x1), b1 = Mathf.Clamp(my1 + mp, b0 + 1, y1);
            mouthRect = R(a0, b0, a1, b1);
        }

        // ---------------- rendering (Unity row order) ----------------
        bool InArea(int ix, int iy) => ix >= 0 && iy >= 0 && ix < size && iy < size && area[(size - 1 - iy) * size + ix];

        void FillCell(Color32[] dst, RectInt img, RectInt cell, Color32 col, bool skinOnly = false)
        {
            int x0 = Math.Max(cell.xMin, img.xMin), x1 = Math.Min(cell.xMax, img.xMax), y0 = Math.Max(cell.yMin, img.yMin), y1 = Math.Min(cell.yMax, img.yMax);
            for (int iy = y0; iy < y1; iy++)
            {
                int row = (img.yMax - 1 - iy) * img.width;
                for (int ix = x0; ix < x1; ix++)
                {
                    if (!InArea(ix, iy)) continue;
                    dst[row + ix - img.xMin] = skinOnly ? basePx[(size - 1 - iy) * size + ix] : col;
                }
            }
        }

        /// <summary>Frame crop (rect, image coords): base skin + eyes + the mood's own mouth.</summary>
        public Color32[] RenderFrame(string mood, string eyes, Vector2Int? gl, RectInt img)
        {
            var dst = new Color32[img.width * img.height];
            for (int r = 0; r < img.height; r++)
            {
                int iy = img.yMin + r;                          // image row
                Array.Copy(basePx, (size - 1 - iy) * size + img.xMin, dst, (img.height - 1 - r) * img.width, img.width);
            }
            if (imgMode) DrawImgEyes(dst, img, ImgPair(mood, eyes, gl));   // [image eyes]
            else
            {
                var can = Eyes(mood, eyes, gl, out int W, out int H);
                for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) { int v = can[y * W + x]; if (v != 0) FillCell(dst, img, EyeCellRect(x, y), palette[Mathf.Clamp(v - 1, 0, palette.Length - 1)]); }
            }
            if (imgMouth) DrawImgMouth(dst, img, MouthImg(mood, -1));   // [image mouth]
            else foreach (var q in Mouth(mood, -1)) FillCell(dst, img, MouthCellRect(q), palette[Mathf.Clamp(q.v - 1, 0, palette.Length - 1)]);
            return dst;
        }

        /// <summary>Talk mouth crop (mouthRect): transparent, except skin over every mood's own mouth (so it is wiped) and the talk mouth.</summary>
        public Color32[] RenderMouth(int talkIdx, RectInt img)
        {
            var dst = new Color32[img.width * img.height];   // all alpha 0
            if (imgMouth)   // [image mouth] the whole mouth box becomes skin (wipes every mood's mouth), then the talk picture
            {
                for (int iy = img.yMin; iy < img.yMax; iy++) { int row = (img.yMax - 1 - iy) * img.width; for (int ix = img.xMin; ix < img.xMax; ix++) if (InArea(ix, iy)) dst[row + ix - img.xMin] = basePx[(size - 1 - iy) * size + ix]; }
                DrawImgMouth(dst, img, MouthImg("neutral", talkIdx));
                return dst;
            }
            foreach (var m in moods.Keys) foreach (var q in Mouth(m, -1)) FillCell(dst, img, MouthCellRect(q), default, true);
            foreach (var q in Mouth("neutral", talkIdx)) FillCell(dst, img, MouthCellRect(q), palette[Mathf.Clamp(q.v - 1, 0, palette.Length - 1)]);
            return dst;
        }

        /// <summary>Share (0..1) of eye / mouth cells (all moods, open + talking) that fall outside the visible face.</summary>
        public void Hidden(out float eyes, out float mouth)
        {
            int e = 0, eh = 0, m = 0, mh = 0;
            foreach (var md in moods.Keys)
            {
                var can = Eyes(md, "open", null, out int W, out int H);
                for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) { if (can[y * W + x] == 0) continue; var r = EyeCellRect(x, y); e++; if (!InArea(r.xMin + r.width / 2, r.yMin + r.height / 2)) eh++; }
                foreach (var q in Mouth(md, -1)) { var r = MouthCellRect(q); m++; if (!InArea(r.xMin + r.width / 2, r.yMin + r.height / 2)) mh++; }
            }
            for (int i = 0; i < 4; i++) foreach (var q in Mouth("neutral", i)) { var r = MouthCellRect(q); m++; if (!InArea(r.xMin + r.width / 2, r.yMin + r.height / 2)) mh++; }
            eyes = e > 0 ? eh / (float)e : 0; mouth = m > 0 ? mh / (float)m : 0;
        }

        /// <summary>Art rows between the lowest eye pixel (any mood / blink) and the top of any mouth (talking included).</summary>
        public int MouthGap()
        {
            int eb = -1;
            foreach (var md in moods.Keys) foreach (var st in new[] { "open", "blink", "closed" })
            {
                var can = Eyes(md, st, null, out int W, out int H);
                for (int y = H - 1; y >= 0; y--) { bool hit = false; for (int x = 0; x < W; x++) if (can[y * W + x] != 0) { hit = true; break; } if (hit) { eb = Math.Max(eb, y); break; } }
            }
            float mt = 99;
            foreach (var md in moods.Keys) foreach (var q in Mouth(md, -1)) mt = Mathf.Min(mt, q.y);
            for (int i = 0; i < 4; i++) foreach (var q in Mouth("neutral", i)) mt = Mathf.Min(mt, q.y);
            return Mathf.FloorToInt(mt - eb - 1);
        }

        public IEnumerable<string> GlanceKeys => imgMode ? (IEnumerable<string>)imgGlance : glance.Keys;

        // ---------------- [image eyes] ----------------
        void InitImageEyes(Dictionary<string, object> ie, Func<string, (Color32[] px, int w, int h)> decode)
        {
            var rl = ie.L("rect"); if (rl == null || rl.Count < 2) return;
            for (int s = 0; s < 2; s++)
            {
                var r = rl[s] as List<object>; if (r == null || r.Count < 4) return;
                imgRect[s] = new[] { Fl(r[0]), Fl(r[1]), Fl(r[2]), Fl(r[3]) };
                if (imgRect[s][2] <= 0 || imgRect[s][3] <= 0) return;
            }
            var ims = ie.O("images");
            var cache = new Dictionary<string, ImgEye>();
            ImgEye Get(object o)
            {
                var id = o as string; if (id == null) return null;
                if (cache.TryGetValue(id, out var e)) return e;
                e = null;
                if (ims != null && ims.Get(id) is string url) { var b = decode(url); if (b.px != null && b.w > 0 && b.h > 0) e = new ImgEye { px = b.px, w = b.w, h = b.h }; }
                cache[id] = e; return e;
            }
            ImgEye[] P(object o) { var l = o as List<object>; if (l == null || l.Count < 2) return null; var a = new[] { Get(l[0]), Get(l[1]) }; return a[0] != null || a[1] != null ? a : null; }
            var mo = ie.O("moods");
            if (mo != null)
                foreach (var kv in mo)
                {
                    if (!(kv.Value is Dictionary<string, object> m)) continue;
                    foreach (var st in new[] { "open", "blink", "closed", "boil1", "boil2", "boil3", "boil4" }) { var p = P(m.Get(st)); if (p != null) imgState[kv.Key + "|" + st] = p; }
                    // a picture mood the art data lacks borrows neutral's mouth (look moods etc.)
                    if (!moods.ContainsKey(kv.Key) && moods.TryGetValue("neutral", out var nm)) moods[kv.Key] = new MoodArt { split = nm.split, mouth = nm.mouth };
                }
            var gl = ie.O("glance");
            if (gl != null) foreach (var kv in gl) { var p = P(kv.Value); if (p != null) { imgState["g|" + kv.Key] = p; imgGlance.Add(kv.Key); } }
            imgMode = imgState.ContainsKey("neutral|open");
        }
        static float Fl(object v) => Convert.ToSingle(v, CultureInfo.InvariantCulture);

        ImgEye[] ImgPair(string mood, string eyes, Vector2Int? gl)
        {
            if (gl.HasValue && imgState.TryGetValue("g|" + gl.Value.x + "_" + gl.Value.y, out var g)) return g;
            if (imgState.TryGetValue(mood + "|" + eyes, out var p)) return p;
            if (eyes != "open" && imgState.TryGetValue("neutral|" + eyes, out p)) return p;
            if (imgState.TryGetValue(mood + "|open", out p)) return p;
            imgState.TryGetValue("neutral|open", out p); return p;
        }

        void Gap(out int gl0, out int gr) { gl0 = -FloorDiv(eyeGap, 2); gr = eyeGap - FloorDiv(eyeGap, 2); }

        /// <summary>Texture rect (image coords) one eye picture covers, tilt included.</summary>
        RectInt ImgTexRect(int s)
        {
            var r = imgRect[s]; if (r == null) return new RectInt(0, 0, 0, 0);
            Gap(out int gl0, out int gr); float sh = s == 0 ? gl0 : gr;
            float cx = r[0] + r[2] * .5f, cy = r[1] + r[3] * .5f, th = (s == 0 ? 1f : -1f) * eyeTilt * Mathf.Deg2Rad, c = Mathf.Cos(th), sn = Mathf.Sin(th);
            float ux0 = float.MaxValue, vy0 = float.MaxValue, ux1 = float.MinValue, vy1 = float.MinValue;
            for (int k = 0; k < 4; k++)
            {
                float a = (k & 1) == 0 ? -r[2] * .5f : r[2] * .5f, b = (k & 2) == 0 ? -r[3] * .5f : r[3] * .5f;
                float u = cx + c * a - sn * b, v = cy + sn * a + c * b;   // inverse of the sampling turn
                ux0 = Mathf.Min(ux0, u); ux1 = Mathf.Max(ux1, u); vy0 = Mathf.Min(vy0, v); vy1 = Mathf.Max(vy1, v);
            }
            int x0 = Mathf.FloorToInt(anchorX + (ux0 + sh - 45) * cellW) - 1, x1 = Mathf.CeilToInt(anchorX + (ux1 + sh - 45) * cellW) + 1;
            int y0 = Mathf.FloorToInt(anchorY + (vy0 - 47) * cellH) - 1, y1 = Mathf.CeilToInt(anchorY + (vy1 - 47) * cellH) + 1;
            return R(x0, y0, x1, y1);
        }

        static void Sample(ImgEye e, float fx, float fy, out float r, out float g, out float b, out float al)
        {
            int x0 = Mathf.FloorToInt(fx), y0 = Mathf.FloorToInt(fy); float tx = fx - x0, ty = fy - y0;
            r = g = b = al = 0f;
            for (int j = 0; j < 2; j++)
                for (int i = 0; i < 2; i++)
                {
                    int xx = x0 + i, yy = y0 + j; if (xx < 0 || yy < 0 || xx >= e.w || yy >= e.h) continue;
                    float w = (i == 0 ? 1 - tx : tx) * (j == 0 ? 1 - ty : ty);
                    var p = e.px[(e.h - 1 - yy) * e.w + xx];           // Unity row order (row 0 = bottom)
                    float pa = p.a / 255f * w; al += pa; r += p.r * pa; g += p.g * pa; b += p.b * pa;
                }
            if (al > 1e-5f) { r /= al; g /= al; b /= al; }
        }

        void DrawImgEyes(Color32[] dst, RectInt img, ImgEye[] pair)
        {
            if (pair == null) return;
            Gap(out int gl0, out int gr);
            for (int s = 0; s < 2; s++)
            {
                var e = pair[s]; var r = imgRect[s]; if (e == null || r == null) continue;
                float sh = s == 0 ? gl0 : gr, cx = r[0] + r[2] * .5f, cy = r[1] + r[3] * .5f;
                float th = (s == 0 ? 1f : -1f) * eyeTilt * Mathf.Deg2Rad, c = Mathf.Cos(th), sn = Mathf.Sin(th);
                var tr = ImgTexRect(s);
                int x0 = Math.Max(tr.xMin, img.xMin), x1 = Math.Min(tr.xMax, img.xMax), y0 = Math.Max(tr.yMin, img.yMin), y1 = Math.Min(tr.yMax, img.yMax);
                for (int iy = y0; iy < y1; iy++)
                {
                    int row = (img.yMax - 1 - iy) * img.width;
                    float v = (iy + .5f - anchorY) / cellH + 47f, dv = v - cy;
                    for (int ix = x0; ix < x1; ix++)
                    {
                        if (!InArea(ix, iy)) continue;
                        float u = (ix + .5f - anchorX) / cellW + 45f - sh, du = u - cx;
                        float su = cx + du * c + dv * sn, sv = cy - du * sn + dv * c;          // same turn as Tilt()
                        float fx = (su - r[0]) / r[2] * e.w - .5f, fy = (sv - r[1]) / r[3] * e.h - .5f;
                        if (fx < -1f || fy < -1f || fx > e.w || fy > e.h) continue;
                        Sample(e, fx, fy, out float pr, out float pg, out float pb, out float pa);
                        if (pa < 0.004f) continue;
                        int di = row + ix - img.xMin; var o = dst[di];
                        float kr = 1f + pa * (pr * 1.06f / 255f - 1f), kg = 1f + pa * (pg * 1.06f / 255f - 1f), kb = 1f + pa * (pb * 1.06f / 255f - 1f);
                        dst[di] = new Color32((byte)Mathf.Clamp(Mathf.RoundToInt(o.r * kr), 0, 255), (byte)Mathf.Clamp(Mathf.RoundToInt(o.g * kg), 0, 255), (byte)Mathf.Clamp(Mathf.RoundToInt(o.b * kb), 0, 255), o.a);
                    }
                }
            }
        }

        /// <summary>Eye canvas for the picture eyes: art cells whose centre a picture covers (alpha), tilt not applied.</summary>
        short[] ImgMask(string mood, string eyes, Vector2Int? gl, out int W, out int H)
        {
            W = CW; H = ch0; var can = new short[W * H];
            var pair = ImgPair(mood, eyes, gl); if (pair == null) return can;
            Gap(out int gl0, out int gr);
            for (int s = 0; s < 2; s++)
            {
                var e = pair[s]; var r = imgRect[s]; if (e == null || r == null) continue;
                int sh = PADC + (s == 0 ? gl0 : gr);
                for (int y = Mathf.FloorToInt(r[1]); y < Mathf.CeilToInt(r[1] + r[3]); y++)
                    for (int x = Mathf.FloorToInt(r[0]); x < Mathf.CeilToInt(r[0] + r[2]); x++)
                    {
                        int cx = x + sh; if (y < 0 || y >= H || cx < 0 || cx >= W) continue;
                        Sample(e, (x + .5f - r[0]) / r[2] * e.w - .5f, (y + .5f - r[1]) / r[3] * e.h - .5f, out _, out _, out _, out float a);
                        if (a > 0.1f) can[y * W + cx] = 2;   // value 2 = palette 1 (outline); only marks coverage, never drawn
                    }
            }
            return can;
        }

        // ---------------- [image eyes boil] ----------------
        // "moods": {mood: {..., "boil1": [idL,idR], "boil2": [..]}} = redrawn variants of the open eyes; FaceFrames plays them
        // in turn as "<mood>_boil_N" frames (boilFps), so a sketch line trembles. Kits without them are unchanged.
        public IEnumerable<string> BoilStates(string mood)
        {
            for (int i = 1; i <= 9 && imgMode; i++) { if (imgState.ContainsKey(mood + "|boil" + i)) yield return "boil" + i; else yield break; }
        }

        // ---------------- [image mouth] ----------------
        // opt-in by data (needs imageEyes): "data.imageMouth" = drawn mouth pictures on the mouth grid, so the tuner's mouth
        // sliders (mouthDx / mouthDy / mouthW / mouthH) move and size them like the pixel mouth.
        //   "imageMouth": { "rect": [x,y,w,h] (art units of the talk layers: centre col 45, row 55.5), "images": {id: PNG data URL},
        //                   "moods": {mood: id}, "talk": [id0, id1, id2, id3] }   (same multiply onto the skin as the eyes)
        bool imgMouth; float[] mRect;
        readonly Dictionary<string, ImgEye> mouthMood = new Dictionary<string, ImgEye>();
        readonly ImgEye[] mouthTalk = new ImgEye[4];
        void InitImageMouth(Dictionary<string, object> im, Func<string, (Color32[] px, int w, int h)> decode)
        {
            var r = im.L("rect"); if (r == null || r.Count < 4) return;
            mRect = new[] { Fl(r[0]), Fl(r[1]), Fl(r[2]), Fl(r[3]) }; if (mRect[2] <= 0 || mRect[3] <= 0) return;
            var ims = im.O("images"); var cache = new Dictionary<string, ImgEye>();
            ImgEye Get(object o)
            {
                var id = o as string; if (id == null) return null;
                if (cache.TryGetValue(id, out var e)) return e;
                e = null;
                if (ims != null && ims.Get(id) is string url) { var b = decode(url); if (b.px != null && b.w > 0 && b.h > 0) e = new ImgEye { px = b.px, w = b.w, h = b.h }; }
                cache[id] = e; return e;
            }
            var mo = im.O("moods"); if (mo != null) foreach (var kv in mo) { var e = Get(kv.Value); if (e != null) mouthMood[kv.Key] = e; }
            var tl = im.L("talk"); if (tl != null) for (int i = 0; i < 4 && i < tl.Count; i++) mouthTalk[i] = Get(tl[i]);
            imgMouth = mouthMood.ContainsKey("neutral") && mouthTalk[0] != null;
        }
        ImgEye MouthImg(string mood, int talkIdx)
        {
            if (talkIdx >= 0) return mouthTalk[Mathf.Clamp(talkIdx, 0, 3)] ?? mouthTalk[0];
            return mood != null && mouthMood.TryGetValue(mood, out var e) ? e : mouthMood["neutral"];
        }
        List<Cell> ImgMouthCells(ImgEye e)
        {
            var o = new List<Cell>(); if (e == null) return o;
            float cx = 45 + mouthDx, cy = 55.5f + mouthDy, step = .5f;
            for (float y = mRect[1]; y < mRect[1] + mRect[3]; y += step)
                for (float x = mRect[0]; x < mRect[0] + mRect[2]; x += step)
                {
                    Sample(e, (x + step * .5f - mRect[0]) / mRect[2] * e.w - .5f, (y + step * .5f - mRect[1]) / mRect[3] * e.h - .5f, out _, out _, out _, out float a);
                    if (a > 0.03f) o.Add(new Cell { x = cx + (x - 45) * mouthW, y = cy + (y - 55.5f) * mouthH, w = step * mouthW, h = step * mouthH, v = 2 });
                }
            return o;
        }
        void DrawImgMouth(Color32[] dst, RectInt img, ImgEye e)
        {
            if (e == null) return;
            float X(float x) => anchorX + (mouthDx + (x - 45) * mouthW) * cellW;
            float Y(float y) => anchorY + (55.5f + mouthDy + (y - 55.5f) * mouthH - 47) * cellH;
            float ax = X(mRect[0]), bx = X(mRect[0] + mRect[2]), ay = Y(mRect[1]), by = Y(mRect[1] + mRect[3]);
            int x0 = Math.Max(Mathf.FloorToInt(Mathf.Min(ax, bx)) - 1, img.xMin), x1 = Math.Min(Mathf.CeilToInt(Mathf.Max(ax, bx)) + 1, img.xMax);
            int y0 = Math.Max(Mathf.FloorToInt(Mathf.Min(ay, by)) - 1, img.yMin), y1 = Math.Min(Mathf.CeilToInt(Mathf.Max(ay, by)) + 1, img.yMax);
            float mw = Mathf.Abs(mouthW) < 1e-4f ? 1e-4f : mouthW, mh = Mathf.Abs(mouthH) < 1e-4f ? 1e-4f : mouthH;
            for (int iy = y0; iy < y1; iy++)
            {
                int row = (img.yMax - 1 - iy) * img.width;
                float y = 55.5f + ((iy + .5f - anchorY) / cellH + 47 - 55.5f - mouthDy) / mh;
                for (int ix = x0; ix < x1; ix++)
                {
                    if (!InArea(ix, iy)) continue;
                    float x = 45 + ((ix + .5f - anchorX) / cellW - mouthDx) / mw;
                    float fx = (x - mRect[0]) / mRect[2] * e.w - .5f, fy = (y - mRect[1]) / mRect[3] * e.h - .5f;
                    if (fx < -1f || fy < -1f || fx > e.w || fy > e.h) continue;
                    Sample(e, fx, fy, out float pr, out float pg, out float pb, out float pa);
                    if (pa < 0.004f) continue;
                    int di = row + ix - img.xMin; var o = dst[di];
                    float kr = 1f + pa * (pr * 1.06f / 255f - 1f), kg = 1f + pa * (pg * 1.06f / 255f - 1f), kb = 1f + pa * (pb * 1.06f / 255f - 1f);
                    dst[di] = new Color32((byte)Mathf.Clamp(Mathf.RoundToInt(o.r * kr), 0, 255), (byte)Mathf.Clamp(Mathf.RoundToInt(o.g * kg), 0, 255), (byte)Mathf.Clamp(Mathf.RoundToInt(o.b * kb), 0, 255), o.a);
                }
            }
        }
    }
}
