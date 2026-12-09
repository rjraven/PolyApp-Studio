// [history] Props for "Who made the first game?" (PropSet partial). Built in prop-local metres (size 1 = real size), facing +Z,
// y = 0 on the floor. Everything animated is a pure function of t (u = t - the time the prop appeared):
//   screen (holo | crt; show tennis|radar|spacewar|pong|oxo|senet|bertie|patent|tape|text), photo (real photo, credit line;
//   floating card / easel / "hold": cast id; the YouTube comment card), video (real clip, frames decoded with ffmpeg = frame
//   exact in preview and export), senet_board, ur_board, dice, radar_crt, bertie, edsac, oscilloscope, pdp1, pong_cabinet,
//   quarters (explode / spill = coins burst, fall, bounce, settle), paper_tape, patent_doc, crowd.
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public class HistData
    {
        public float radius = 0.5f; public Vector3 centerOff = new Vector3(0, 0.5f, 0);
        public readonly List<Object> owned = new List<Object>();
        public class Scr { public PixCanvas c; public string show, text; public Color ph, bg; public int lastKey = int.MinValue; public bool round; public float rate = 30, freezeAt = -1; public bool patentPaper; }
        public readonly List<Scr> screens = new List<Scr>();
        // hold in front of a cast member
        public string holdWho; public Vector3 holdOff; public float holdTilt = -8;
        // comment card highlight
        public readonly List<(float t, int line)> hl = new List<(float, int)>(); public Transform[] hlBars; public Material[] hlMats;
        // video
        public VideoFrames video; public float from; public int lastFrame = -1; public Material videoMat;
        // coins
        public Transform[] coins; public Vector3[] home; public Quaternion[] rot0; public float burstT = float.PositiveInfinity; public bool spill;
        public Vector3[] vel; public Vector3[] spinAx; public float[] yawEnd; public bool[] flip;
        // crowd
        public Transform[] people; public float[] phase;
        public bool floating; public bool faceCam;
        // [hinged door 2026-11-09] door prop with "open_at": wooden leaf on a hinge pivot, swings open at open_at over open_dur
        public Transform leaf; public float swingDur = 1.2f, swingDeg = 95f; public readonly List<(float t, float to)> swings = new List<(float, float)>();
    }

    public partial class PropSet
    {
        public static readonly string[] HistTypes = { "screen", "photo", "video", "senet_board", "ur_board", "dice", "radar_crt", "bertie", "edsac", "oscilloscope", "pdp1", "pong_cabinet", "quarters", "paper_tape", "patent_doc", "crowd", "door" };
        static readonly HashSet<string> histSet = new HashSet<string>(HistTypes);
        public static bool IsHist(string t) => t != null && histSet.Contains(t);
        static string HistType(string t)
        {
            switch (t)
            {
                case "tv": case "monitor": case "holo": case "hologram": case "display": return "screen";
                case "image": case "picture": case "photograph": case "comment": case "comment_card": return "photo";
                case "clip": case "movie": case "film": return "video";
                case "senet": return "senet_board";
                case "ur": case "royal_game_of_ur": case "game_of_ur": return "ur_board";
                case "knucklebones": case "die": return "dice";
                case "radar": case "crt": case "cathode_ray_tube": case "crt_game": return "radar_crt";
                case "bertie_the_brain": return "bertie";
                case "valves": case "valve_racks": return "edsac";
                case "tennis_for_two": case "scope": return "oscilloscope";
                case "pdp_1": case "spacewar": return "pdp1";
                case "pong": case "pong_prototype": return "pong_cabinet";
                case "coins": case "coin_pile": case "quarter": return "quarters";
                case "punched_tape": case "tape_roll": return "paper_tape";
                case "patent": case "document": return "patent_doc";
                case "people": case "queue": case "audience": return "crowd";
                case "metal_door": case "steel_door": case "doorway": return "door";
            }
            return histSet.Contains(t) ? t : null;
        }
        /// <summary>Is the prop with this id (top-level "props" or a "prop" event) one of the history types? (no flash / shake on explode)</summary>
        public static bool IsHistId(ScriptModel m, string id)
        {
            if (m == null || id == null) return false; id = id.Trim().ToLowerInvariant();
            var pl = m.raw?.L("props");
            if (pl != null) foreach (var o in pl) if (o is Dictionary<string, object> d && (d.S("id", "") ?? "").ToLowerInvariant() == id) return HistTypeOf(d);
            foreach (var e in m.events) if ((e.kind == "prop" || e.kind == "spawn" || e.kind == "add") && (e.S("id", "") ?? "").ToLowerInvariant() == id) return HistTypeOf(e.d);
            return false;
        }
        static bool HistTypeOf(Dictionary<string, object> d) { var t = (d.S("type", "") ?? "").Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_'); return HistType(t) != null; }

        // ---------------------------------------------------------------- build helpers
        Material HM(Prop p, Color c, float smooth = 0.3f, float metal = 0, Color? emission = null, Texture tex = null)
        { var m = WorldKit.Lit(tex != null ? Color.Lerp(c, Color.white, 0.75f) : c, smooth, metal, tex, emission); p.hist.owned.Add(m); return m; }  // textures carry their own colour
        Material HUnlit(Prop p, Color c, Texture tex = null) { var m = HistKit.Unlit(c, tex); p.hist.owned.Add(m); return m; }
        GameObject HB(Prop p, string n, Vector3 size, Vector3 c, Material m, Transform parent = null, float yaw = 0, float pitch = 0, bool cast = true, float bevel = 0)
        {
            var g = WorldKit.Obj(parent ?? p.tf, n, HistWorld.BoxMesh(size, bevel), m, cast);
            g.transform.localPosition = c; g.transform.localRotation = Quaternion.Euler(pitch, yaw, 0); return g;
        }
        GameObject HMesh(Prop p, string n, Mesh mesh, Vector3 pos, Quaternion rot, Vector3 scale, Material m, Transform parent = null, bool cast = true)
        {
            var g = WorldKit.Obj(parent ?? p.tf, n, mesh, m, cast);
            g.transform.localPosition = pos; g.transform.localRotation = rot; g.transform.localScale = scale; return g;
        }
        GameObject HCyl(Prop p, string n, float r, float h, Vector3 basePos, Material m, Transform parent = null, int seg = 20, bool cast = true)
            => HMesh(p, n, HistKit.Cyl(seg), basePos, Quaternion.identity, new Vector3(r, h, r), m, parent, cast);
        GameObject HQuad(Prop p, string n, float w, float h, Vector3 c, Material m, Transform parent = null, float yaw = 0, float pitch = 0)
        {
            var q = MeshKit.Quad(w, h); p.hist.owned.Add(q);
            var g = WorldKit.Obj(parent ?? p.tf, n, q, m, false); g.transform.localPosition = c; g.transform.localRotation = Quaternion.Euler(pitch, yaw, 0); return g;
        }

        /// <summary>An animated display (PixCanvas) on a quad or a round disc, facing +Z of its parent.</summary>
        HistData.Scr Screen(Prop p, Transform parent, Vector3 center, float w, float h, string show, Color ph, Color bg, bool round, int resW, int resH, bool holo = false, float glow = 1.3f, float pitch = 0)
        {
            var s = new HistData.Scr { c = new PixCanvas(resW, resH), show = show, ph = ph, bg = bg, round = round, text = p.def.S("text", null) };
            p.hist.owned.Add(s.c.tex);
            Material m;
            if (holo) { m = new Material(WorldKit.Find("PolyApp/Flat")); m.SetTexture("_MainTex", s.c.tex); m.SetColor("_Color", new Color(glow, glow, glow, 1)); }
            else { m = HistKit.Unlit(new Color(glow, glow, glow, 1), s.c.tex); }
            p.hist.owned.Add(m);
            GameObject g;
            if (round) g = HMesh(p, "Screen", HistKit.Disc(48), center, Quaternion.Euler(pitch, 0, 0), new Vector3(w * 0.5f, h * 0.5f, 1), m, parent, false);
            else g = HQuad(p, "Screen", w, h, center, m, parent, 0, pitch);
            p.hist.screens.Add(s);
            return s;
        }

        static Color Phosphor(string show)
        {
            switch (show)
            {
                case "pong": return new Color(0.95f, 0.97f, 1f);
                case "spacewar": return new Color(0.65f, 0.85f, 1f);
                case "bertie": return new Color(1f, 0.85f, 0.45f);
                case "senet": return new Color(1f, 0.82f, 0.45f);
                case "oxo": return new Color(0.75f, 1f, 0.8f);
                default: return new Color(0.35f, 1f, 0.5f);
            }
        }

        // ---------------------------------------------------------------- build
        void BuildHist(Prop p)
        {
            p.hist = new HistData();
            var d = p.def; var h = p.hist;
            switch (p.type)
            {
                case "screen": BuildScreen(p); break;
                case "photo": BuildPhoto(p); break;
                case "video": BuildVideo(p); break;
                case "senet_board": BuildSenet(p); break;
                case "ur_board": BuildUr(p); break;
                case "dice": BuildDice(p); break;
                case "radar_crt": BuildRadar(p); break;
                case "bertie": BuildBertie(p); break;
                case "edsac": BuildEdsac(p); break;
                case "oscilloscope": BuildScope(p); break;
                case "pdp1": BuildPdp1(p); break;
                case "pong_cabinet": BuildPong(p); break;
                case "quarters": BuildQuarters(p); break;
                case "paper_tape": BuildTape(p); break;
                case "patent_doc": BuildPatent(p); break;
                case "crowd": BuildCrowd(p); break;
                case "door": BuildDoor(p); break;
            }
            // hold up in front of a cast member (photo / screen / patent / tape): "hold": "noa"
            var hw = d.S("hold", null);
            if (!string.IsNullOrEmpty(hw) && hw != "false" && stage.Dir != null && stage.Dir.HasCast(hw.Trim().ToLowerInvariant()))
            {
                h.holdWho = hw.Trim().ToLowerInvariant();
                h.holdOff = JsonExt.Vec(d.Get("hold_offset")) ?? Vector3.zero;
                h.holdTilt = d.F("tilt", -8f);
            }
            else if (!string.IsNullOrEmpty(hw) && hw != "false") warnings.Add($"prop '{p.id}': hold: no cast member '{hw}'");
            // comment highlight keys (prop "highlight": n at its start)
            if (d.Has("highlight")) h.hl.Add((float.NegativeInfinity, d.I("highlight", 0)));
        }

        /// <summary>{"do": "highlight", "item": id, "line": 1..3 | 0 (none)} — the comment card glows / underlines a question line.</summary>
        public void Highlight(Prop p, Ev e)
        {
            if (p.hist == null || p.hist.hlBars == null) { warnings.Add($"{e.T:0.0}s highlight: '{p.id}' is not a comment card"); return; }
            int line = e.d.Has("line") ? e.d.I("line", 0) : e.d.I("highlight", e.d.I("n", 0));
            p.hist.hl.Add((e.T, line));
        }

        // ---------- screen
        void BuildScreen(Prop p)
        {
            var d = p.def; var h = p.hist;
            string show = (d.S("show", "text") ?? "text").ToLowerInvariant();
            if (System.Array.IndexOf(GameDraw.Shows, show) < 0) { warnings.Add($"prop '{p.id}': unknown show '{show}' ({string.Join(", ", GameDraw.Shows)})"); show = "text"; }
            string style = (d.S("style", "holo") ?? "holo").ToLowerInvariant();
            float W = d.F("width", 1.6f), H = W * 9f / 16f;
            h.floating = true; h.radius = W * 0.55f; h.centerOff = Vector3.zero;
            var ph = ParseColor(d.Get("color"), style == "crt" ? Phosphor(show) : new Color(0.45f, 0.95f, 1f));
            if (style == "crt")
            {
                var body = HM(p, HistKit.Srgb(70, 58, 46), 0.4f, 0, null, HistKit.Wood("tvcase", HistKit.Srgb(110, 74, 44), HistKit.Srgb(70, 44, 24), 4, true));
                var bezel = HM(p, HistKit.Srgb(30, 30, 32), 0.5f);
                HB(p, "Case", new Vector3(W + 0.24f, H + 0.22f, 0.5f), new Vector3(0, 0, -0.26f), body, null, 0, 0, true, 0.03f);
                HB(p, "Bezel", new Vector3(W + 0.06f, H + 0.06f, 0.03f), new Vector3(0, 0, -0.005f), bezel);
                var s = Screen(p, p.tf, new Vector3(0, 0, 0.012f), W, H, show, ph, new Color(0.02f, 0.03f, 0.025f, 1), false, 320, 180, false, 1.25f);
            }
            else
            {
                var frame = HM(p, Color.black, 0.3f, 0, ph * 2.2f);
                float t = 0.012f;
                HB(p, "FrameT", new Vector3(W + t * 2, t, t), new Vector3(0, H / 2 + t / 2, 0), frame, null, 0, 0, false);
                HB(p, "FrameB", new Vector3(W + t * 2, t, t), new Vector3(0, -H / 2 - t / 2, 0), frame, null, 0, 0, false);
                HB(p, "FrameL", new Vector3(t, H, t), new Vector3(-W / 2 - t / 2, 0, 0), frame, null, 0, 0, false);
                HB(p, "FrameR", new Vector3(t, H, t), new Vector3(W / 2 + t / 2, 0, 0), frame, null, 0, 0, false);
                Screen(p, p.tf, Vector3.zero, W, H, show, ph, new Color(0.02f, 0.08f, 0.12f, 0.72f), false, 320, 180, true, 1.5f);
            }
        }

        // ---------- photo (+ comment card)
        void BuildPhoto(Prop p)
        {
            var d = p.def; var h = p.hist;
            string src = d.S("src", d.S("file", "")) ?? "";
            bool hold = d.Has("hold") && d.S("hold") != "false";
            if (src.ToLowerInvariant().StartsWith("comment_jdbored") || p.def.S("type", "").ToLowerInvariant().StartsWith("comment")) { BuildComment(p, hold); return; }
            var tex = MediaLib.Image(src);
            float aspect = tex != null ? tex.width / (float)Mathf.Max(1, tex.height) : 4f / 3f;
            float W = d.F("width", hold ? 0.45f : 1.0f);
            float Hh = W / aspect;
            if (Hh > W * 1.3f) { Hh = W * 1.3f; W = Hh * aspect; }
            if (tex == null) warnings.Add($"prop '{p.id}': photo '{src}' not found in Documents/PolyApp/Media");
            bool onFloor = !hold && p.at0.y < 0.05f && !d.B("float", false) && d.B("stand", true);
            h.floating = !onFloor;
            float cy = onFloor ? 1.45f : 0f;
            var root = new GameObject("Photo").transform; root.SetParent(p.tf, false); root.localPosition = new Vector3(0, cy, 0);
            var wood = HM(p, HistKit.Srgb(46, 32, 24), 0.45f);
            float fb = Mathf.Max(0.02f, W * 0.035f);
            HB(p, "Back", new Vector3(W + fb * 2, Hh + fb * 2, 0.025f), new Vector3(0, 0, -0.013f), wood, root, 0, 0, true, 0.004f);
            var pic = HM(p, Color.white, 0.15f, 0, new Color(0.28f, 0.28f, 0.28f), tex != null ? tex : Texture2D.grayTexture);
            if (tex != null) pic.SetTexture("_EmissionMap", tex);
            HQuad(p, "Picture", W, Hh, new Vector3(0, 0, 0.0015f), pic, root);
            // credit line under the frame
            string credit = d.Get("credit") is bool cb && !cb ? null : (d.S("credit", null) ?? MediaLib.CreditLine(src));
            if (!string.IsNullOrEmpty(credit))
            {
                var plate = HM(p, HistKit.Srgb(20, 20, 22), 0.3f);
                float ch = Mathf.Max(0.018f, W * 0.024f);
                HB(p, "CreditPlate", new Vector3(W + fb * 2, ch * 1.9f, 0.02f), new Vector3(0, -Hh / 2 - fb - ch * 0.95f, -0.01f), plate, root, 0, 0, false);
                HistKit.Text3D(root, credit, new Vector3(0, -Hh / 2 - fb - ch * 0.95f, 0.002f), ch, new Color(0.85f, 0.85f, 0.85f));
            }
            if (onFloor)
            {
                // easel BEHIND the picture: two uprights + a back leg leaning in, a ledge under the frame
                var legM = HM(p, HistKit.Srgb(120, 84, 56), 0.35f);
                float top = cy + Hh / 2 - 0.05f;
                foreach (var x in new[] { -W * 0.32f, W * 0.32f })
                    HB(p, "EaselLeg", new Vector3(0.035f, top, 0.03f), new Vector3(x, top / 2, -0.05f), legM);
                var back = HB(p, "EaselBack", new Vector3(0.035f, top * 1.02f, 0.03f), new Vector3(0, top / 2, -0.3f), legM);
                back.transform.localRotation = Quaternion.Euler(Mathf.Atan2(0.25f, top) * Mathf.Rad2Deg, 0, 0);
                HB(p, "Ledge", new Vector3(W * 0.85f, 0.03f, 0.09f), new Vector3(0, cy - Hh / 2 - fb - 0.015f, 0.0f), legM);
                h.centerOff = new Vector3(0, cy, 0); h.radius = Mathf.Max(W, Hh) * 0.6f;
            }
            else { h.centerOff = Vector3.zero; h.radius = Mathf.Max(W, Hh) * 0.6f; }
        }

        void BuildComment(Prop p, bool hold)
        {
            var d = p.def; var h = p.hist;
            float W = d.F("width", hold ? 0.5f : 1.0f);
            float k = W;              // layout below in units of the card width (1.0)
            h.floating = true; h.centerOff = Vector3.zero;
            var root = new GameObject("Comment").transform; root.SetParent(p.tf, false); root.localScale = Vector3.one * k;
            float Hc = 0.8f;
            h.radius = 0.6f * k;
            var bg = HUnlit(p, HistKit.Srgb(15, 15, 15));
            HB(p, "Card", new Vector3(1.0f, Hc, 0.01f), new Vector3(0, 0, -0.006f), bg, root, 0, 0, false);
            var edge = HUnlit(p, HistKit.Srgb(48, 48, 48));
            HB(p, "Edge", new Vector3(1.012f, Hc + 0.012f, 0.008f), new Vector3(0, 0, -0.011f), edge, root, 0, 0, false);
            float top = Hc / 2;
            // layout x is "screen x" (+ = right as seen by the camera); the card faces +Z, where screen-right is local -X
            float L = -0.5f + 0.13f;     // text left edge
            Color white = new Color(0.95f, 0.95f, 0.95f), grey = new Color(0.67f, 0.67f, 0.67f);
            Vector3 P(float x, float yy, float z) => new Vector3(-x, yy, z);
            TextMesh T(string s, float x, float y, float size, Color c)
            {
                return HistKit.Text3D(root, s, P(x, y, 0.001f), size, c, TextAnchor.UpperLeft, TextAlignment.Left);
            }
            // avatar
            HMesh(p, "Avatar", HistKit.Disc(32), P(-0.5f + 0.065f, top - 0.07f, 0.0005f), Quaternion.identity, Vector3.one * 0.035f, HUnlit(p, HistKit.Srgb(230, 120, 40)), root, false);
            HistKit.Text3D(root, "J", P(-0.5f + 0.065f, top - 0.065f, 0.001f), 0.03f, Color.white);
            float y = top - 0.04f, sz = 0.026f, lh = 0.042f;
            T("<b>@JDBored</b>  <color=#aaaaaa>2 days ago (edited)</color>", L, y, sz, white); y -= lh * 1.25f;
            T("GREETINGS!", L, y, sz, white); y -= lh * 1.5f;
            T("I see you're very fresh starting this channel soo", L, y, sz, white); y -= lh;
            T("here's a question", L, y, sz, white); y -= lh * 1.5f;
            string[] q = { "Who created the first game?", "What was their intentions when creating that game?", "And how did people find out about it?" };
            h.hlBars = new Transform[3]; h.hlMats = new Material[3];
            for (int i = 0; i < 3; i++)
            {
                var m = new Material(WorldKit.Find("PolyApp/Flat")); m.SetColor("_Color", new Color(1f, 0.85f, 0.2f, 0)); h.owned.Add(m); h.hlMats[i] = m;
                float wq = q[i].Length * sz * 0.6f;
                var bar = HQuad(p, "Highlight" + i, wq + 0.03f, lh * 0.95f, P(L + wq * 0.5f, y - lh * 0.42f, 0.0003f), m, root);
                h.hlBars[i] = bar.transform;
                var ul = HQuad(p, "Underline" + i, wq, 0.004f, P(L + wq * 0.5f, y - lh * 0.9f, 0.0012f), m, root);
                ul.transform.SetParent(bar.transform, true);
                T(q[i], L, y, sz, white); y -= lh;
            }
            y -= lh * 0.4f;
            T("<b>Show less</b>", L, y, sz * 0.95f, grey); y -= lh * 1.3f;
            // like / dislike / reply row (simple drawn thumbs)
            var icon = new PixCanvas(64, 32, true) { additive = false }; icon.Clear(new Color(0, 0, 0, 0));
            string[] thumb = { "..XX....", "..XX....", ".XXX....", "XXXXXXX.", "XXXXXXXX", "XXXXXXXX", "XXXXXXX.", "XXXXXX.." };
            for (int r = 0; r < 8; r++) for (int c = 0; c < 8; c++) if (thumb[r][c] == 'X')
                    {
                        icon.Rect(4 + c * 2, 28 - r * 2 - 2, 6 + c * 2, 28 - r * 2, Color.white);              // up
                        icon.Rect(38 + c * 2, 4 + r * 2, 40 + c * 2, 6 + r * 2, Color.white);                  // down (flipped)
                    }
            icon.Apply(); h.owned.Add(icon.tex);
            var im = new Material(WorldKit.Find("PolyApp/Flat")); im.SetTexture("_MainTex", icon.tex); im.SetColor("_Color", grey); h.owned.Add(im);
            HMesh(p, "Thumbs", HistKit.QuadUV(0.05f, 0.025f, new Rect(0, 0, 0.5f, 1)), P(L + 0.025f, y - 0.012f, 0.001f), Quaternion.identity, Vector3.one, im, root, false);
            HMesh(p, "ThumbsD", HistKit.QuadUV(0.05f, 0.025f, new Rect(0.5f, 0, 0.5f, 1)), P(L + 0.11f, y - 0.012f, 0.001f), Quaternion.identity, Vector3.one, im, root, false);
            T("<b>Reply</b>", L + 0.19f, y + 0.002f, sz * 0.9f, white); y -= lh * 1.5f;
            // the reply
            float L2 = L + 0.09f;
            HMesh(p, "Avatar2", HistKit.Disc(32), P(L2 - 0.045f, y - 0.02f, 0.0005f), Quaternion.identity, Vector3.one * 0.022f, HUnlit(p, HistKit.Srgb(230, 110, 170)), root, false);
            HistKit.Text3D(root, "N", P(L2 - 0.045f, y - 0.016f, 0.001f), 0.02f, Color.white);
            T("<b>@NoaExplains</b>  <color=#aaaaaa>1 day ago</color>", L2, y, sz * 0.9f, white); y -= lh;
            T("Thank you for the question! I'll make sure to research", L2, y, sz * 0.9f, white); y -= lh * 0.9f;
            T("it and make a video.", L2, y, sz * 0.9f, white);
        }

        // ---------- video
        void BuildVideo(Prop p)
        {
            var d = p.def; var h = p.hist;
            string src = d.S("src", d.S("file", "")) ?? "";
            h.video = MediaLib.Video(src, out string err);
            if (h.video == null) warnings.Add($"prop '{p.id}': video '{src}': {err}");
            h.from = d.F("from", 0);
            float aspect = h.video != null && h.video.height > 0 ? h.video.width / (float)h.video.height : 16f / 9f;
            float W = d.F("width", 1.6f), Hh = W / aspect;
            h.floating = true; h.centerOff = Vector3.zero; h.radius = W * 0.55f;
            var bezel = HM(p, HistKit.Srgb(22, 22, 24), 0.5f, 0.2f);
            HB(p, "Bezel", new Vector3(W + 0.06f, Hh + 0.06f, 0.05f), new Vector3(0, 0, -0.027f), bezel, null, 0, 0, true, 0.01f);
            h.videoMat = HUnlit(p, new Color(1.05f, 1.05f, 1.05f), h.video != null ? h.video.tex : Texture2D.blackTexture);
            HQuad(p, "Video", W, Hh, new Vector3(0, 0, 0.0015f), h.videoMat);
            string credit = d.Get("credit") is bool cb && !cb ? null : (d.S("credit", null) ?? MediaLib.CreditLine(src));
            if (!string.IsNullOrEmpty(credit))
            {
                float ch = Mathf.Max(0.02f, W * 0.018f);
                HB(p, "CreditPlate", new Vector3(W + 0.06f, ch * 1.9f, 0.03f), new Vector3(0, -Hh / 2 - 0.03f - ch * 0.95f, -0.02f), bezel, null, 0, 0, false);
                HistKit.Text3D(p.tf, credit, new Vector3(0, -Hh / 2 - 0.03f - ch * 0.95f, 0.002f), ch, new Color(0.85f, 0.85f, 0.85f));
            }
        }

        // ---------- senet / ur / dice
        Transform Stand(Prop p, float height, float w, float dz)
        {
            var wood = HM(p, HistKit.Srgb(96, 64, 40), 0.35f, 0, null, HistKit.Wood("stand", HistKit.Srgb(120, 80, 50), HistKit.Srgb(70, 44, 26), 3));
            HB(p, "StandTop", new Vector3(w, 0.04f, dz), new Vector3(0, height - 0.02f, 0), wood);
            for (int i = 0; i < 4; i++) HB(p, "Leg", new Vector3(0.05f, height - 0.04f, 0.05f), new Vector3((i % 2 == 0 ? -1 : 1) * (w / 2 - 0.05f), (height - 0.04f) / 2, (i < 2 ? -1 : 1) * (dz / 2 - 0.05f)), wood);
            var top = new GameObject("OnStand").transform; top.SetParent(p.tf, false); top.localPosition = new Vector3(0, height, 0);
            return top;
        }
        bool WantStand(Prop p) => p.def.B("stand", p.at0.y < 0.05f);

        void BuildSenet(Prop p)
        {
            var h = p.hist; bool st = WantStand(p);
            var on = st ? Stand(p, 0.55f, 0.75f, 0.36f) : p.tf;
            // board texture: 3 x 10 squares, a few marked ones
            var c = new PixCanvas(400, 120) { additive = false };
            c.Clear(HistKit.Srgb(170, 120, 70));
            for (int r = 0; r < 3; r++) for (int col = 0; col < 10; col++)
                {
                    float x = 4 + col * 39.2f, y = 4 + r * 37.5f;
                    c.Rect(x + 1, y + 1, x + 38, y + 36, HistKit.Srgb(228, 196, 140));
                    int sq = r == 1 ? 10 + (9 - col) : r == 0 ? 20 + col : col;  // top row (r = 2) = squares 1-10 seen from the front
                }
            void Mark(int sq, string s) { var cc = GameDraw.SenetCell(sq); float x = 4 + cc.x * 39.2f + 19.6f, y = 4 + (2 - cc.y) * 37.5f + 10; c.TextCentered(x, y, s, 2, HistKit.Srgb(60, 40, 90)); }
            Mark(14, "+"); Mark(25, "*"); Mark(26, "~"); Mark(27, "3"); Mark(28, "2"); Mark(29, "1");
            c.Apply(); h.owned.Add(c.tex);
            var boardM = HM(p, Color.white, 0.35f, 0, null, c.tex);
            var box = HM(p, HistKit.Srgb(120, 78, 44), 0.4f);
            HB(p, "Box", new Vector3(0.56f, 0.075f, 0.18f), new Vector3(0, 0.0375f, 0), box, on, 0, 0, true, 0.005f);
            HQuad(p, "Board", 0.54f, 0.165f, new Vector3(0, 0.0755f, 0), boardM, on, 0, -90);
            HB(p, "Drawer", new Vector3(0.2f, 0.04f, 0.01f), new Vector3(0.16f, 0.035f, 0.093f), HM(p, HistKit.Srgb(90, 56, 30), 0.4f), on);
            // pieces: cones (light) and spools (dark) on the first squares
            var light = HM(p, HistKit.Srgb(230, 220, 200), 0.5f); var dark = HM(p, HistKit.Srgb(40, 50, 70), 0.5f);
            var cone = HistKit.Cached("hk_cone", () => MeshKit.Lathe(new[] { new Vector2(0.001f, 0), new Vector2(0.012f, 0), new Vector2(0.009f, 0.02f), new Vector2(0.004f, 0.034f), new Vector2(0.001f, 0.036f) }, 14));
            var spool = HistKit.Cached("hk_spool", () => MeshKit.Lathe(new[] { new Vector2(0.001f, 0), new Vector2(0.012f, 0), new Vector2(0.012f, 0.006f), new Vector2(0.007f, 0.012f), new Vector2(0.007f, 0.02f), new Vector2(0.012f, 0.026f), new Vector2(0.012f, 0.03f), new Vector2(0.001f, 0.03f) }, 14));
            int[] sqs = { 0, 1, 2, 3, 4, 5, 6, 7, 11, 14 };
            for (int i = 0; i < 10; i++)
            {
                var cc = GameDraw.SenetCell(sqs[i]);
                float x = -0.27f + (cc.x + 0.5f) * 0.054f, z = -0.0825f + (2 - cc.y + 0.5f) * 0.055f;
                HMesh(p, "Piece", (i & 1) == 0 ? cone : spool, new Vector3(-x, 0.0755f, z - 0.0f), Quaternion.identity, Vector3.one, (i & 1) == 0 ? light : dark, on, false);
            }
            h.centerOff = new Vector3(0, (st ? 0.55f : 0) + 0.05f, 0); h.radius = 0.4f;
        }

        void BuildUr(Prop p)
        {
            var h = p.hist; bool st = WantStand(p);
            var on = st ? Stand(p, 0.55f, 0.7f, 0.34f) : p.tf;
            // 3 rows x 8 columns, columns 4-5 only in the middle row: 20 squares
            float cs = 0.06f; var wood = HM(p, HistKit.Srgb(80, 50, 30), 0.4f);
            var shell = HM(p, HistKit.Srgb(232, 222, 200), 0.5f); var lapis = HM(p, HistKit.Srgb(30, 60, 150), 0.5f); var red = HM(p, HistKit.Srgb(170, 50, 40), 0.4f);
            int[] cols = { 0, 1, 2, 3, 6, 7 };
            for (int r = 0; r < 3; r++)
                for (int col = 0; col < 8; col++)
                {
                    bool present = r == 1 || System.Array.IndexOf(cols, col) >= 0;
                    if (!present) continue;
                    float x = (col - 3.5f) * cs, z = (r - 1) * cs;
                    HB(p, "Base", new Vector3(cs, 0.03f, cs), new Vector3(x, 0.015f, z), wood, on, 0, 0, true);
                    bool rosette = (r != 1 && (col == 0 || col == 6)) || (r == 1 && col == 3);
                    HB(p, "Tile", new Vector3(cs * 0.88f, 0.006f, cs * 0.88f), new Vector3(x, 0.033f, z), shell, on, 0, 0, false);
                    if (rosette)
                    {
                        HMesh(p, "Rosette", HistKit.Disc(16), new Vector3(x, 0.0365f, z), Quaternion.Euler(-90, 0, 0), Vector3.one * cs * 0.33f, red, on, false);
                        for (int k = 0; k < 8; k++) { float a = k * Mathf.PI / 4; HMesh(p, "Petal", HistKit.Disc(10), new Vector3(x + Mathf.Cos(a) * cs * 0.26f, 0.0363f, z + Mathf.Sin(a) * cs * 0.26f), Quaternion.Euler(-90, 0, 0), Vector3.one * cs * 0.1f, lapis, on, false); }
                    }
                    else
                    {
                        // five-dot pattern
                        for (int k = 0; k < 5; k++) { var o = k == 4 ? Vector2.zero : new Vector2((k & 1) == 0 ? -1 : 1, k < 2 ? -1 : 1) * cs * 0.22f; HMesh(p, "Dot", HistKit.Disc(10), new Vector3(x + o.x, 0.0362f, z + o.y), Quaternion.Euler(-90, 0, 0), Vector3.one * cs * 0.07f, lapis, on, false); }
                    }
                }
            // a few counters
            var black = HM(p, HistKit.Srgb(30, 30, 34), 0.5f);
            for (int i = 0; i < 4; i++) HCyl(p, "Counter", 0.018f, 0.008f, new Vector3((i - 1.5f) * cs * 1.6f, 0.0365f, i % 2 == 0 ? -cs : cs), i % 2 == 0 ? shell : black, on, 16);
            h.centerOff = new Vector3(0, (st ? 0.55f : 0) + 0.05f, 0); h.radius = 0.35f;
        }

        void BuildDice(Prop p)
        {
            var h = p.hist; bool st = WantStand(p);
            var on = st ? Stand(p, 0.55f, 0.5f, 0.35f) : p.tf;
            var bone = HM(p, HistKit.Srgb(226, 214, 186), 0.35f); var tip = HM(p, HistKit.Srgb(60, 40, 30), 0.4f);
            var rnd = new System.Random(p.id.GetHashCode());
            for (int i = 0; i < 4; i++)
            {
                float x = -0.12f + i * 0.07f, z = ((float)rnd.NextDouble() - 0.5f) * 0.12f;
                var g = HMesh(p, "D4", HistKit.Tetra(), new Vector3(x, 0, z), Quaternion.Euler(0, (float)rnd.NextDouble() * 120, 0), Vector3.one * 0.045f, bone, on);
                HMesh(p, "Tip", HistKit.Ball(8), new Vector3(x, 0.033f, z), Quaternion.identity, Vector3.one * 0.005f, tip, on, false);
            }
            for (int i = 0; i < 3; i++)
            {
                float x = -0.08f + i * 0.08f, z = 0.09f + ((float)rnd.NextDouble() - 0.5f) * 0.04f;
                HMesh(p, "Knucklebone", WorldKit.Rock(60 + i, 0.25f, 12), new Vector3(x, 0.012f, z), Quaternion.Euler(0, i * 50, 90), new Vector3(0.022f, 0.012f, 0.014f), bone, on);
            }
            h.centerOff = new Vector3(0, (st ? 0.55f : 0) + 0.03f, 0); h.radius = 0.25f;
        }

        // ---------- machines with displays
        void Knob(Prop p, Transform parent, Vector3 c, float r, Material m)
            => HMesh(p, "Knob", HistKit.Cyl(14), c, Quaternion.Euler(90, 0, 0), new Vector3(r, 0.025f, r), m, parent, false);

        void BuildRadar(Prop p)
        {
            var h = p.hist; var d = p.def;
            var metal = HM(p, HistKit.Srgb(92, 98, 90), 0.45f, 0.3f); var dark = HM(p, HistKit.Srgb(30, 32, 30), 0.5f, 0.2f);
            var knob = HM(p, HistKit.Srgb(20, 20, 20), 0.6f);
            HB(p, "Cabinet", new Vector3(0.62f, 1.15f, 0.56f), new Vector3(0, 0.575f, 0), metal, null, 0, 0, true, 0.01f);
            HB(p, "Hood", new Vector3(0.5f, 0.42f, 0.12f), new Vector3(0, 0.92f, 0.32f), dark, null, 0, 0, true, 0.01f);
            HB(p, "Overlay", new Vector3(0.36f, 0.36f, 0.005f), new Vector3(0, 0.92f, 0.383f), HM(p, new Color(0.7f, 0.75f, 0.7f, 1), 0.9f), null, 0, 0, false);
            Screen(p, p.tf, new Vector3(0, 0.92f, 0.389f), 0.3f, 0.3f, d.S("show", "radar"), new Color(0.35f, 1f, 0.5f), new Color(0.01f, 0.04f, 0.02f, 1), true, 160, 160, false, 1.4f);
            Knob(p, p.tf, new Vector3(-0.18f, 0.48f, 0.29f), 0.04f, knob); Knob(p, p.tf, new Vector3(0.18f, 0.48f, 0.29f), 0.04f, knob);
            HB(p, "Button", new Vector3(0.06f, 0.03f, 0.03f), new Vector3(0, 0.48f, 0.295f), HM(p, HistKit.Srgb(170, 30, 30), 0.4f));
            for (int i = 0; i < 6; i++) HB(p, "Vent", new Vector3(0.4f, 0.012f, 0.005f), new Vector3(0, 0.15f + i * 0.04f, 0.282f), dark, null, 0, 0, false);
            h.centerOff = new Vector3(0, 0.75f, 0); h.radius = 0.7f;
        }

        void BuildBertie(Prop p)
        {
            var h = p.hist; var d = p.def;
            var body = HM(p, HistKit.Srgb(200, 196, 182), 0.35f, 0.1f); var trim = HM(p, HistKit.Srgb(40, 60, 110), 0.4f);
            var dark = HM(p, HistKit.Srgb(25, 25, 28), 0.4f);
            HB(p, "Base", new Vector3(3.0f, 0.5f, 0.9f), new Vector3(0, 0.25f, 0), trim, null, 0, 0, true, 0.02f);
            HB(p, "Tower", new Vector3(2.6f, 3.2f, 0.7f), new Vector3(0, 2.1f, -0.05f), body, null, 0, 0, true, 0.03f);
            HB(p, "Crown", new Vector3(2.9f, 0.3f, 0.85f), new Vector3(0, 3.85f, -0.05f), trim, null, 0, 0, true, 0.02f);
            // sign
            var sign = SignTexPublic(512, 80, HistKit.Srgb(30, 40, 80), HistKit.Srgb(255, 230, 140), 4, HistKit.Srgb(220, 180, 60), "ELECTRONIC BRAIN", "vs HUMAN BRAIN");
            h.owned.Add(sign);
            var sm = HM(p, Color.white, 0.3f, 0, new Color(0.6f, 0.6f, 0.6f), sign); sm.SetTexture("_EmissionMap", sign);
            HQuad(p, "Sign", 2.4f, 0.4f, new Vector3(0, 3.42f, 0.305f), sm);
            // the 3x3 lit grid (canvas)
            HB(p, "GridPanel", new Vector3(1.6f, 1.6f, 0.04f), new Vector3(0, 2.25f, 0.3f), dark, null, 0, 0, false);
            var s = Screen(p, p.tf, new Vector3(0, 2.25f, 0.322f), 1.5f, 1.5f, "bertie", new Color(1f, 0.85f, 0.45f), new Color(0.03f, 0.03f, 0.04f, 1), false, 180, 180, false, 1.6f);
            if ((d.S("anim", "") ?? "").ToLowerInvariant() != "play") s.freezeAt = 3.4f;
            // player keypad pedestal in front
            HB(p, "Pedestal", new Vector3(0.5f, 1.0f, 0.4f), new Vector3(0.9f, 0.5f, 0.9f), body, null, 0, 0, true, 0.02f);
            HB(p, "Keypad", new Vector3(0.36f, 0.04f, 0.3f), new Vector3(0.9f, 1.02f, 0.9f), dark, null, 0, -12, true);
            var key = HM(p, HistKit.Srgb(230, 220, 190), 0.4f);
            for (int i = 0; i < 9; i++) HB(p, "Key", new Vector3(0.06f, 0.025f, 0.06f), new Vector3(0.9f + (i % 3 - 1) * 0.09f, 1.05f + (i / 3) * 0.018f, 0.9f + (1 - i / 3) * 0.085f), key, null, 0, -12, false);
            h.centerOff = new Vector3(0, 2.0f, 0); h.radius = 2.1f;
        }

        void BuildEdsac(Prop p)
        {
            var h = p.hist; var d = p.def;
            var frame = HM(p, HistKit.Srgb(80, 84, 88), 0.4f, 0.6f); var chassis = HM(p, HistKit.Srgb(150, 150, 140), 0.35f, 0.5f);
            var glass = HM(p, HistKit.Srgb(60, 50, 40), 0.9f, 0, new Color(1.6f, 0.55f, 0.15f));
            var tube = HistKit.Cached("hk_valve", () => MeshKit.Lathe(new[] { new Vector2(0.001f, 0), new Vector2(0.012f, 0), new Vector2(0.013f, 0.04f), new Vector2(0.011f, 0.06f), new Vector2(0.001f, 0.065f) }, 10));
            int racks = Mathf.Clamp(d.I("racks", 4), 1, 8);
            float rw = 0.62f;
            var meshes = new List<Mesh>(); var xf = new List<Matrix4x4>();
            for (int r = 0; r < racks; r++)
            {
                float x = (r - (racks - 1) * 0.5f) * (rw + 0.08f);
                HB(p, "RackL", new Vector3(0.04f, 2.2f, 0.4f), new Vector3(x - rw / 2, 1.1f, 0), frame);
                HB(p, "RackR", new Vector3(0.04f, 2.2f, 0.4f), new Vector3(x + rw / 2, 1.1f, 0), frame);
                HB(p, "RackTop", new Vector3(rw + 0.04f, 0.06f, 0.4f), new Vector3(x, 2.2f, 0), frame);
                for (int s = 0; s < 6; s++)
                {
                    float y = 0.25f + s * 0.32f;
                    HB(p, "Chassis", new Vector3(rw - 0.02f, 0.02f, 0.34f), new Vector3(x, y, 0), chassis, null, 0, 0, false);
                    HB(p, "Face", new Vector3(rw - 0.02f, 0.06f, 0.01f), new Vector3(x, y - 0.03f, 0.17f), chassis, null, 0, 0, false);
                    for (int k = 0; k < 9; k++)
                    {
                        meshes.Add(tube);
                        xf.Add(Matrix4x4.TRS(new Vector3(x - rw / 2 + 0.05f + k * (rw - 0.1f) / 8f, y + 0.01f, 0.08f - (k % 2) * 0.09f), Quaternion.identity, Vector3.one));
                    }
                }
            }
            var all = MeshKit.Combine(meshes, xf, "Valves"); h.owned.Add(all);
            WorldKit.Obj(p.tf, "Valves", all, glass, false);
            // the small round display unit in front-right (noughts and crosses)
            var unit = new GameObject("Display").transform; unit.SetParent(p.tf, false);
            unit.localPosition = new Vector3((racks * (rw + 0.08f)) * 0.5f + 0.35f, 0, 0.35f); unit.localRotation = Quaternion.Euler(0, -15, 0);
            HB(p, "UnitBody", new Vector3(0.4f, 1.25f, 0.4f), new Vector3(0, 0.625f, 0), HM(p, HistKit.Srgb(60, 66, 70), 0.4f, 0.3f), unit, 0, 0, true, 0.01f);
            HMesh(p, "Bezel", HistKit.Disc(40), new Vector3(0, 1.0f, 0.202f), Quaternion.identity, Vector3.one * 0.12f, HM(p, HistKit.Srgb(20, 20, 20), 0.5f), unit, false);
            Screen(p, unit, new Vector3(0, 1.0f, 0.205f), 0.18f, 0.18f, d.S("show", "oxo"), new Color(0.75f, 1f, 0.8f), new Color(0.01f, 0.03f, 0.02f, 1), true, 120, 120, false, 1.5f);
            HB(p, "Dial", new Vector3(0.12f, 0.12f, 0.03f), new Vector3(0, 0.7f, 0.21f), HM(p, HistKit.Srgb(220, 214, 196), 0.3f), unit);
            h.centerOff = new Vector3(0, 1.1f, 0); h.radius = Mathf.Max(1.2f, racks * 0.4f);
        }

        void BuildScope(Prop p)
        {
            var h = p.hist; var d = p.def;
            var wood = HM(p, HistKit.Srgb(110, 76, 48), 0.35f, 0, null, HistKit.Wood("scopetable", HistKit.Srgb(130, 90, 56), HistKit.Srgb(80, 50, 28), 4, true));
            HB(p, "Table", new Vector3(1.5f, 0.05f, 0.75f), new Vector3(0, 0.75f, 0), wood);
            for (int i = 0; i < 4; i++) HB(p, "Leg", new Vector3(0.05f, 0.73f, 0.05f), new Vector3((i % 2 == 0 ? -1 : 1) * 0.68f, 0.365f, (i < 2 ? -1 : 1) * 0.31f), wood);
            var grey = HM(p, HistKit.Srgb(110, 118, 116), 0.45f, 0.3f); var black = HM(p, HistKit.Srgb(25, 25, 25), 0.5f);
            // analog computer box with dials + patch cords
            HB(p, "Computer", new Vector3(0.6f, 0.42f, 0.42f), new Vector3(-0.38f, 0.985f, -0.1f), grey, null, 0, 0, true, 0.01f);
            for (int i = 0; i < 6; i++) Knob(p, p.tf, new Vector3(-0.6f + i * 0.09f, 1.08f, 0.115f), 0.022f, black);
            var cord = HM(p, HistKit.Srgb(180, 40, 30), 0.4f);
            for (int i = 0; i < 4; i++) HB(p, "Cord", new Vector3(0.008f, 0.12f, 0.008f), new Vector3(-0.58f + i * 0.12f, 0.9f, 0.115f), cord, null, 0, 0, false).transform.localRotation = Quaternion.Euler(0, 0, 20 - i * 12);
            // oscilloscope (DuMont-style): box with a small round screen
            HB(p, "Scope", new Vector3(0.36f, 0.36f, 0.48f), new Vector3(0.3f, 0.955f, -0.12f), HM(p, HistKit.Srgb(50, 54, 58), 0.45f, 0.3f), null, 0, 0, true, 0.01f);
            HMesh(p, "Bezel", HistKit.Disc(40), new Vector3(0.3f, 0.99f, 0.122f), Quaternion.identity, Vector3.one * 0.115f, black, null, false);
            Screen(p, p.tf, new Vector3(0.3f, 0.99f, 0.125f), 0.19f, 0.19f, d.S("show", "tennis"), new Color(0.35f, 1f, 0.5f), new Color(0.01f, 0.04f, 0.02f, 1), true, 128, 128, false, 1.5f);
            Knob(p, p.tf, new Vector3(0.21f, 0.83f, 0.123f), 0.016f, black); Knob(p, p.tf, new Vector3(0.39f, 0.83f, 0.123f), 0.016f, black);
            // two controller boxes (knob + button)
            for (int i = 0; i < 2; i++)
            {
                var c = new Vector3(i == 0 ? -0.15f : 0.62f, 0.81f, 0.22f);
                HB(p, "Controller", new Vector3(0.12f, 0.07f, 0.09f), c, grey, null, i == 0 ? 15 : -15, 0, true, 0.005f);
                HMesh(p, "CtrlKnob", HistKit.Cyl(12), c + new Vector3(-0.02f, 0.035f, 0), Quaternion.identity, new Vector3(0.018f, 0.02f, 0.018f), black, null, false);
                HB(p, "CtrlButton", new Vector3(0.02f, 0.012f, 0.02f), c + new Vector3(0.035f, 0.04f, 0), HM(p, HistKit.Srgb(200, 40, 30), 0.4f), null, 0, 0, false);
            }
            h.centerOff = new Vector3(0, 0.95f, 0); h.radius = 0.85f;
        }

        void BuildPdp1(Prop p)
        {
            var h = p.hist; var d = p.def;
            var blue = HM(p, HistKit.Srgb(70, 100, 140), 0.4f, 0.2f); var grey = HM(p, HistKit.Srgb(190, 192, 186), 0.4f, 0.2f); var dark = HM(p, HistKit.Srgb(30, 32, 36), 0.5f);
            // a bank of 3 cabinets
            for (int i = 0; i < 3; i++)
            {
                float x = -1.1f + i * 0.72f;
                HB(p, "Cabinet", new Vector3(0.7f, 1.75f, 0.6f), new Vector3(x, 0.875f, -0.4f), i == 1 ? blue : grey, null, 0, 0, true, 0.01f);
                HB(p, "Trim", new Vector3(0.7f, 0.12f, 0.02f), new Vector3(x, 1.62f, -0.095f), blue, null, 0, 0, false);
            }
            // console: sloped panel with toggle switches and lamps on the middle cabinet
            var lampsTex = new PixCanvas(96, 24, true) { additive = false }; lampsTex.Clear(new Color(0.08f, 0.08f, 0.09f, 1));
            for (int r = 0; r < 3; r++) for (int c = 0; c < 18; c++) lampsTex.Rect(3 + c * 5, 3 + r * 7, 6 + c * 5, 6 + r * 7, HistKit.Hash(c, r) > 0.5f ? new Color(1f, 0.85f, 0.5f) : new Color(0.25f, 0.2f, 0.12f));
            lampsTex.Apply(); h.owned.Add(lampsTex.tex);
            var lm = HUnlit(p, new Color(1.3f, 1.3f, 1.3f), lampsTex.tex);
            HQuad(p, "Lamps", 0.6f, 0.15f, new Vector3(-0.38f, 1.25f, -0.098f), lm);
            HB(p, "Desk", new Vector3(0.7f, 0.06f, 0.35f), new Vector3(-0.38f, 0.78f, 0.05f), grey, null, 0, 0, true, 0.01f);
            var sw = HM(p, HistKit.Srgb(230, 230, 220), 0.5f, 0.5f);
            for (int i = 0; i < 18; i++) HB(p, "Switch", new Vector3(0.012f, 0.012f, 0.04f), new Vector3(-0.66f + i * 0.033f, 0.82f, 0.08f), sw, null, 0, -20, false);
            // the Type 30 round display on its own pedestal (Spacewar!)
            var disp = new GameObject("Type30").transform; disp.SetParent(p.tf, false); disp.localPosition = new Vector3(0.75f, 0, 0.25f); disp.localRotation = Quaternion.Euler(0, -12, 0);
            HB(p, "DispBody", new Vector3(0.6f, 1.3f, 0.6f), new Vector3(0, 0.65f, 0), blue, disp, 0, 0, true, 0.02f);
            HB(p, "DispHead", new Vector3(0.62f, 0.55f, 0.62f), new Vector3(0, 1.3f, 0.02f), grey, disp, 0, 0, true, 0.03f);
            HMesh(p, "Bezel", HistKit.Disc(48), new Vector3(0, 1.3f, 0.332f), Quaternion.identity, Vector3.one * 0.23f, dark, disp, false);
            Screen(p, disp, new Vector3(0, 1.3f, 0.336f), 0.4f, 0.4f, d.S("show", "spacewar"), new Color(0.65f, 0.85f, 1f), new Color(0.01f, 0.02f, 0.035f, 1), true, 200, 200, false, 1.5f);
            // two control boxes on the desk (the first gamepads)
            for (int i = 0; i < 2; i++)
            {
                var c = new Vector3(-0.55f + i * 0.34f, 0.83f, 0.17f);
                HB(p, "ControlBox", new Vector3(0.16f, 0.05f, 0.1f), c, HM(p, HistKit.Srgb(120, 90, 60), 0.4f), null, 0, 0, true, 0.005f);
                for (int k = 0; k < 4; k++) HB(p, "Lever", new Vector3(0.008f, 0.03f, 0.008f), c + new Vector3(-0.05f + k * 0.033f, 0.035f, 0), sw, null, 0, 10, false);
            }
            h.centerOff = new Vector3(0, 1.0f, 0); h.radius = 1.3f;
        }

        void BuildPong(Prop p)
        {
            var h = p.hist; var d = p.def;
            var wood = HM(p, HistKit.Srgb(150, 100, 60), 0.4f, 0, null, HistKit.Wood("pongbox", HistKit.Srgb(170, 112, 66), HistKit.Srgb(110, 70, 40), 3, true));
            var barrelWood = HM(p, HistKit.Srgb(120, 78, 44), 0.3f, 0, null, HistKit.Wood("barrel", HistKit.Srgb(130, 84, 48), HistKit.Srgb(80, 50, 26), 10));
            var hoop = HM(p, HistKit.Srgb(60, 60, 64), 0.5f, 0.8f);
            var barrel = HistKit.Cached("hk_barrel", () => MeshKit.Lathe(new[] { new Vector2(0.001f, 0), new Vector2(0.27f, 0), new Vector2(0.31f, 0.2f), new Vector2(0.33f, 0.4f), new Vector2(0.31f, 0.6f), new Vector2(0.27f, 0.8f), new Vector2(0.001f, 0.8f) }, 24));
            HMesh(p, "Barrel", barrel, Vector3.zero, Quaternion.identity, Vector3.one, barrelWood);
            foreach (var y in new[] { 0.12f, 0.68f }) HMesh(p, "Hoop", HistKit.Cyl(24), new Vector3(0, y, 0), Quaternion.identity, new Vector3(y < 0.4f ? 0.3f : 0.3f, 0.025f, 0.3f), hoop, null, false);
            HMesh(p, "Hoop", HistKit.Cyl(24), new Vector3(0, 0.39f, 0), Quaternion.identity, new Vector3(0.335f, 0.025f, 0.335f), hoop, null, false);
            // the box with the TV
            HB(p, "Box", new Vector3(0.62f, 0.55f, 0.55f), new Vector3(0, 0.8f + 0.275f, 0), wood, null, 0, 0, true, 0.008f);
            HB(p, "Bezel", new Vector3(0.44f, 0.34f, 0.01f), new Vector3(0, 1.11f, 0.276f), HM(p, HistKit.Srgb(15, 15, 15), 0.5f), null, 0, 0, false);
            Screen(p, p.tf, new Vector3(0, 1.11f, 0.283f), 0.38f, 0.285f, d.S("show", "pong"), new Color(0.95f, 0.97f, 1f), new Color(0.02f, 0.02f, 0.025f, 1), false, 160, 120, false, 1.35f);
            var knob = HM(p, HistKit.Srgb(30, 30, 30), 0.5f);
            Knob(p, p.tf, new Vector3(-0.2f, 0.88f, 0.28f), 0.025f, knob); Knob(p, p.tf, new Vector3(0.2f, 0.88f, 0.28f), 0.025f, knob);
            var label = SignTexPublic(128, 32, HistKit.Srgb(240, 236, 220), HistKit.Srgb(20, 20, 20), 2, null, "PONG"); h.owned.Add(label);
            HQuad(p, "Label", 0.2f, 0.05f, new Vector3(0, 0.88f, 0.277f), HM(p, Color.white, 0.2f, 0, null, label));
            // coin box on the side
            var metal = HM(p, HistKit.Srgb(150, 150, 154), 0.6f, 0.9f);
            HB(p, "CoinBox", new Vector3(0.1f, 0.2f, 0.2f), new Vector3(0.36f, 1.0f, 0.05f), metal, null, 0, 0, true, 0.005f);
            HB(p, "Slot", new Vector3(0.006f, 0.04f, 0.004f), new Vector3(0.412f, 1.05f, 0.05f), HM(p, HistKit.Srgb(10, 10, 10), 0.3f), null, 90, 0, false);
            h.centerOff = new Vector3(0, 0.85f, 0); h.radius = 0.6f;
        }

        // ---------- door (Vault 7 story 2026-11-06): a closed steel door in a frame, lever handle both sides (at ~1 m), two
        // inset panels, optional name plate "text" (5x7 font). Faces +Z (prop "facing"). "width" 1.0, "height" 2.1, "color".
        // Put it in an open doorway of a GLB world (e.g. the vault7 mess hall exit) so a character can try the handle.
        void BuildDoor(Prop p)
        {
            var h = p.hist; var d = p.def;
            float W = d.F("width", 1.0f), H = d.F("height", 2.1f), fr = 0.08f, depth = d.F("depth", 0.22f);
            var steel = HM(p, ParseColor(d.Get("color"), HistKit.Srgb(92, 100, 96)), 0.35f, 0.55f);
            var frame = HM(p, HistKit.Srgb(52, 54, 56), 0.4f, 0.7f);
            var dark = HM(p, HistKit.Srgb(70, 76, 73), 0.3f, 0.5f);
            var brass = HM(p, HistKit.Srgb(190, 182, 160), 0.75f, 0.9f);
            if (d.Has("open_at") || d.Has("swings"))
            {
                // wooden inn door that swings open about its hinge (left edge) at open_at; "swing_deg" (+ = away from the +Z face), "open_dur"
                var wood = HM(p, Color.white, 0.55f, 0, null, HistKit.Wood("innDoor", HistKit.Srgb(98, 64, 36), HistKit.Srgb(58, 36, 20), 6, true));
                var fw = HM(p, HistKit.Srgb(44, 30, 20), 0.5f, 0.1f);
                HB(p, "FrameL", new Vector3(fr, H + fr, depth), new Vector3(-W / 2 - fr / 2, (H + fr) / 2, 0), fw);
                HB(p, "FrameR", new Vector3(fr, H + fr, depth), new Vector3(W / 2 + fr / 2, (H + fr) / 2, 0), fw);
                HB(p, "FrameT", new Vector3(W + 2 * fr, fr, depth), new Vector3(0, H + fr / 2, 0), fw);
                // optional "daylight": "#rrggbb" (+ "daylight_glow": brightness, default 1) tints what is seen through the open door; default = the old warm glow
                var dlC = ParseColor(d.Get("daylight"), new Color(1.05f, 0.82f, 0.5f)); float dlG = d.F("daylight_glow", 1f);
                var day = d.Has("daylight") ? HM(p, dlC, 0.1f, 0, dlC * dlG) : HM(p, new Color(1f, 0.82f, 0.55f), 0.1f, 0, new Color(1.05f, 0.82f, 0.5f));
                HQuad(p, "Daylight", W, H, new Vector3(0, H / 2, -0.06f), day);
                var lp = new GameObject("LeafPivot").transform; lp.SetParent(p.tf, false); lp.localPosition = new Vector3(-W / 2, 0, 0);
                HB(p, "Leaf", new Vector3(W, H, 0.06f), new Vector3(W / 2, H / 2, 0), wood, lp, 0, 0, false, 0.006f);
                HB(p, "BraceT", new Vector3(W * 0.92f, 0.12f, 0.03f), new Vector3(W / 2, H * 0.78f, 0.04f), fw, lp, 0, 0, false, 0.004f);
                HB(p, "BraceB", new Vector3(W * 0.92f, 0.12f, 0.03f), new Vector3(W / 2, H * 0.22f, 0.04f), fw, lp, 0, 0, false, 0.004f);
                HB(p, "Handle", new Vector3(0.035f, 0.18f, 0.045f), new Vector3(W * 0.86f, 1.0f, 0.055f), brass, lp, 0, 0, false, 0.006f);
                h.leaf = lp; h.swingDur = d.F("open_dur", 1.2f); h.swingDeg = d.F("swing_deg", 95f);
                // "swings": [[t, 1 (open) | 0 (closed)], ...]; "open_at": t = one opening
                if (d.Has("open_at")) h.swings.Add((d.F("open_at", 0f), 1f));
                if (d.Get("swings") is List<object> swl)
                    foreach (var o in swl) if (o is List<object> pr && pr.Count >= 2) h.swings.Add((System.Convert.ToSingle(pr[0]), System.Convert.ToSingle(pr[1])));
                h.swings.Sort((a, b) => a.t.CompareTo(b.t));
                h.centerOff = new Vector3(0, H / 2, 0); h.radius = W * 0.6f;
                return;
            }
            HB(p, "FrameL", new Vector3(fr, H + fr, depth), new Vector3(-W / 2 - fr / 2, (H + fr) / 2, 0), frame);
            HB(p, "FrameR", new Vector3(fr, H + fr, depth), new Vector3(W / 2 + fr / 2, (H + fr) / 2, 0), frame);
            HB(p, "FrameT", new Vector3(W + 2 * fr, fr, depth), new Vector3(0, H + fr / 2, 0), frame);
            HB(p, "Leaf", new Vector3(W, H, 0.06f), new Vector3(0, H / 2, 0), steel, null, 0, 0, true, 0.006f);
            foreach (float s in new[] { 1f, -1f })
            {
                HB(p, "PanelT", new Vector3(W * 0.68f, H * 0.3f, 0.012f), new Vector3(0, H * 0.73f, s * 0.033f), dark, null, 0, 0, false, 0.004f);
                HB(p, "PanelB", new Vector3(W * 0.68f, H * 0.3f, 0.012f), new Vector3(0, H * 0.27f, s * 0.033f), dark, null, 0, 0, false, 0.004f);
                HB(p, "Rose", new Vector3(0.06f, 0.14f, 0.02f), new Vector3(W * 0.37f, 1.0f, s * 0.04f), brass, null, 0, 0, false, 0.004f);
                HB(p, "Lever", new Vector3(0.16f, 0.028f, 0.03f), new Vector3(W * 0.37f - 0.06f, 1.03f, s * 0.068f), brass, null, 0, 0, false, 0.006f);
            }
            string text = d.S("text", null);
            if (!string.IsNullOrEmpty(text))
            {
                var tex = SignTexPublic(128, 32, HistKit.Srgb(232, 228, 212), HistKit.Srgb(25, 25, 25), 2, HistKit.Srgb(60, 60, 60), text.ToUpperInvariant()); h.owned.Add(tex);
                HQuad(p, "Plate", 0.44f, 0.11f, new Vector3(0, 1.62f, 0.042f), HM(p, Color.white, 0.25f, 0, null, tex));
            }
            h.centerOff = new Vector3(0, H / 2, 0); h.radius = W * 0.6f;
        }

        static Texture2D SignTexPublic(int w, int hgt, Color bg, Color fg, int scale, Color? border, params string[] lines) => SignTex.Make(w, hgt, bg, fg, scale, border, lines);

        // ---------- quarters
        void BuildQuarters(Prop p)
        {
            var h = p.hist; var d = p.def;
            int n = Mathf.Clamp(d.I("count", 60), 4, 200);
            var silver = HM(p, HistKit.Srgb(205, 205, 210), 0.6f, 0.45f, new Color(0.06f, 0.06f, 0.065f));  // reads as silver in dim rooms too
            var coin = HistKit.Cached("hk_coin", () => MeshKit.Cylinder(0.012f, 0.00175f, 18, 0.0004f, 1));
            h.coins = new Transform[n]; h.home = new Vector3[n]; h.rot0 = new Quaternion[n];
            h.vel = new Vector3[n]; h.spinAx = new Vector3[n]; h.yawEnd = new float[n]; h.flip = new bool[n];
            var rnd = new System.Random(p.id.GetHashCode() ^ 77);
            for (int i = 0; i < n; i++)
            {
                float f = i / (float)n;
                float rr = 0.075f * Mathf.Sqrt((float)rnd.NextDouble()) * (1 - f * 0.55f);
                float a = (float)rnd.NextDouble() * Mathf.PI * 2;
                float y = 0.001f + f * 0.05f * (1 - rr / 0.08f) + (float)rnd.NextDouble() * 0.004f;
                h.home[i] = new Vector3(Mathf.Cos(a) * rr, y, Mathf.Sin(a) * rr);
                h.rot0[i] = Quaternion.Euler(((float)rnd.NextDouble() - 0.5f) * 40f * Mathf.Clamp01(rr / 0.04f), (float)rnd.NextDouble() * 360, ((float)rnd.NextDouble() - 0.5f) * 40f);
                h.coins[i] = HMesh(p, "Coin", coin, h.home[i], h.rot0[i], Vector3.one, silver, null, false).transform;
                float out0 = 0.5f + (float)rnd.NextDouble() * 1.2f, up = 1.8f + (float)rnd.NextDouble() * 1.8f;
                float b = (float)rnd.NextDouble() * Mathf.PI * 2;
                h.vel[i] = new Vector3(Mathf.Cos(b) * out0, up, Mathf.Sin(b) * out0 * 0.6f + 0.25f);
                h.spinAx[i] = new Vector3((float)rnd.NextDouble() * 900 - 450, (float)rnd.NextDouble() * 400 - 200, (float)rnd.NextDouble() * 900 - 450);
                h.yawEnd[i] = (float)rnd.NextDouble() * 360; h.flip[i] = rnd.NextDouble() > 0.5;
            }
            h.centerOff = new Vector3(0, 0.03f, 0); h.radius = 0.15f;
        }

        /// <summary>explode / spill on a quarters pile: coins burst out (spill = gentle slide out).</summary>
        public void HistBurst(Prop p, Ev e, bool spill)
        {
            if (p.type != "quarters" || p.hist == null) { warnings.Add($"{e.T:0.0}s {(spill ? "spill" : "explode")}: '{p.id}' can't burst (only quarters)"); return; }
            if (e.T < p.hist.burstT) { p.hist.burstT = e.T; p.hist.spill = spill; }
            if (spill) for (int i = 0; i < p.hist.vel.Length; i++) { var v = p.hist.vel[i]; p.hist.vel[i] = new Vector3(v.x * 0.45f, v.y * 0.18f, v.z * 0.45f + 0.15f); p.hist.spinAx[i] *= 0.3f; }
        }

        static Vector3 CoinAt(Vector3 p0, Vector3 v, float tt, out bool landed)
        {
            const float g = 9.81f;
            landed = false; var p = p0;
            for (int b = 0; b < 4; b++)
            {
                float disc = v.y * v.y + 2 * g * Mathf.Max(0, p.y);
                float tHit = (v.y + Mathf.Sqrt(disc)) / g;
                if (tt < tHit) return new Vector3(p.x + v.x * tt, p.y + v.y * tt - 0.5f * g * tt * tt, p.z + v.z * tt);
                p = new Vector3(p.x + v.x * tHit, 0.0009f, p.z + v.z * tHit); tt -= tHit; landed = true;
                float vy = -(v.y - g * tHit) * 0.32f;
                v = new Vector3(v.x * 0.55f, vy, v.z * 0.55f);
                if (vy < 0.35f) break;
            }
            // slide and stop
            var hv = new Vector2(v.x, v.z); float sp = hv.magnitude; const float dec = 2.5f;
            float tStop = sp / dec; float s = Mathf.Min(tt, tStop); float dist = sp * s - 0.5f * dec * s * s;
            if (sp > 1e-4f) { hv /= sp; p.x += hv.x * dist; p.z += hv.y * dist; }
            return p;
        }

        // ---------- paper tape / patent
        void BuildTape(Prop p)
        {
            var h = p.hist; var d = p.def; bool st = WantStand(p);
            var on = st ? Stand(p, 0.75f, 0.6f, 0.4f) : p.tf;
            var paper = HM(p, HistKit.Srgb(236, 222, 170), 0.2f);
            var hub = HM(p, HistKit.Srgb(60, 60, 64), 0.5f, 0.6f);
            HMesh(p, "Roll", HistKit.Cyl(32), new Vector3(-0.1f, 0.09f, -0.0125f), Quaternion.Euler(90, 0, 0), new Vector3(0.09f, 0.025f, 0.09f), paper, on);
            HMesh(p, "Hub", HistKit.Cyl(16), new Vector3(-0.1f, 0.09f, -0.014f), Quaternion.Euler(90, 0, 0), new Vector3(0.025f, 0.03f, 0.025f), hub, on, false);
            // a strip running out across the stand with punched holes
            var c = new PixCanvas(512, 32) { additive = false }; c.Clear(HistKit.Srgb(236, 222, 170));
            for (int k = 0; k < 64; k++) for (int t = 0; t < 8; t++)
                {
                    float x = 4 + k * 8, y = 3 + t * 3.4f + (t >= 3 ? 1.4f : 0);
                    if (HistKit.Hash(k * 8.3f + t * 1.7f) > 0.55f) c.Disc(x, y, 1.3f, HistKit.Srgb(40, 34, 28));
                }
            for (int k = 0; k < 64; k++) c.Disc(4 + k * 8, 3 + 3 * 3.4f + 0.7f, 0.6f, HistKit.Srgb(60, 50, 40));
            c.Apply(); h.owned.Add(c.tex);
            var stripM = HM(p, Color.white, 0.2f, 0, null, c.tex); stripM.SetFloat("_Cull", 0);
            HQuad(p, "Strip", 0.5f, 0.025f, new Vector3(0.15f, 0.002f, 0.06f), stripM, on, 8, -90);
            h.centerOff = new Vector3(0, (st ? 0.75f : 0) + 0.08f, 0); h.radius = 0.35f;
        }

        void BuildPatent(Prop p)
        {
            var h = p.hist; var d = p.def;
            bool hold = d.Has("hold") && d.S("hold") != "false";
            bool onFloor = !hold && p.at0.y < 0.05f && !d.B("float", false);
            float W = d.F("width", hold ? 0.45f : 0.85f), Hh = W * 1.3f;
            var c = new PixCanvas(340, 442) { additive = false };
            var paperC = new Color(0.95f, 0.93f, 0.86f, 1); var ink = new Color(0.08f, 0.08f, 0.1f, 1);
            c.Clear(paperC); c.additive = true;
            // reuse the blueprint drawing in ink on paper: draw on a scratch canvas then copy as dark lines
            var sc = new PixCanvas(340, 442); GameDraw.Draw(sc, "patent", 10f, null, Color.white, Color.black);
            for (int y = 0; y < 442; y++) for (int x = 0; x < 340; x++) { var v = sc.Get(x, y); float k = Mathf.Clamp01(v.r + v.g - 0.4f); if (k > 0.05f) c.SetRaw(x, y, Color.Lerp(paperC, ink, Mathf.Clamp01(k * 1.4f))); }
            c.Apply(); h.owned.Add(c.tex); h.owned.Add(sc.tex);
            var m = HM(p, Color.white, 0.1f, 0, new Color(0.25f, 0.25f, 0.25f), c.tex); m.SetTexture("_EmissionMap", c.tex); m.SetFloat("_Cull", 0);
            float cy = onFloor ? 1.35f : 0;
            HQuad(p, "Paper", W, Hh, new Vector3(0, cy, 0.006f), m, null, 0, 0).transform.localRotation = Quaternion.Euler(-4, 0, 0);
            HB(p, "Board", new Vector3(W + 0.04f, Hh + 0.04f, 0.012f), new Vector3(0, cy, -0.002f), HM(p, HistKit.Srgb(120, 90, 60), 0.3f), null, 0, -4);
            if (onFloor)
            {
                var legM = HM(p, HistKit.Srgb(90, 62, 40), 0.35f);
                foreach (var (x, z, tilt) in new[] { (-0.28f, 0.1f, 8f), (0.28f, 0.1f, -8f) })
                { var leg = HB(p, "EaselLeg", new Vector3(0.035f, 1.75f, 0.03f), new Vector3(x, 0.86f, z * 0.3f), legM); leg.transform.localRotation = Quaternion.Euler(6, 0, tilt); }
                var back = HB(p, "EaselBack", new Vector3(0.035f, 1.7f, 0.03f), new Vector3(0, 0.82f, -0.25f), legM); back.transform.localRotation = Quaternion.Euler(-14, 0, 0);
                HB(p, "Ledge", new Vector3(W * 0.9f, 0.03f, 0.07f), new Vector3(0, cy - Hh / 2 - 0.03f, 0.03f), legM);
            }
            h.floating = !onFloor; h.centerOff = new Vector3(0, cy, 0); h.radius = Hh * 0.6f;
        }

        // ---------- crowd
        void BuildCrowd(Prop p)
        {
            var h = p.hist; var d = p.def;
            int n = Mathf.Clamp(d.I("count", 8), 1, 40);
            float dir = d.F("dir", 0) * Mathf.Deg2Rad;
            var rnd = new System.Random(p.id.GetHashCode() ^ 0x1234);
            var skin = HM(p, HistKit.Srgb(196, 186, 172), 0.4f);
            Color[] shirts = { HistKit.Srgb(60, 80, 130), HistKit.Srgb(140, 60, 50), HistKit.Srgb(90, 110, 80), HistKit.Srgb(170, 150, 110), HistKit.Srgb(70, 70, 76), HistKit.Srgb(120, 100, 140), HistKit.Srgb(190, 170, 140) };
            Color[] pants = { HistKit.Srgb(40, 40, 46), HistKit.Srgb(70, 60, 50), HistKit.Srgb(50, 60, 80), HistKit.Srgb(110, 100, 90) };
            var shirtM = new Material[shirts.Length]; for (int i = 0; i < shirts.Length; i++) shirtM[i] = HM(p, shirts[i], 0.3f);
            var pantM = new Material[pants.Length]; for (int i = 0; i < pants.Length; i++) pantM[i] = HM(p, pants[i], 0.3f);
            var torso = HistKit.Cached("hk_torso", () => MeshKit.Lathe(new[] { new Vector2(0.001f, 0), new Vector2(0.15f, 0), new Vector2(0.16f, 0.25f), new Vector2(0.19f, 0.5f), new Vector2(0.12f, 0.6f), new Vector2(0.05f, 0.63f), new Vector2(0.001f, 0.63f) }, 16));
            h.people = new Transform[n]; h.phase = new float[n];
            var along = new Vector3(Mathf.Sin(dir), 0, -Mathf.Cos(dir));   // dir 0 = the line runs away from the camera (-Z)
            for (int i = 0; i < n; i++)
            {
                float hgt = 1.6f + (float)rnd.NextDouble() * 0.28f, k = hgt / 1.75f;
                var root = new GameObject("Person" + i).transform; root.SetParent(p.tf, false);
                var side = new Vector3(along.z, 0, -along.x);
                root.localPosition = along * (i * 0.62f) + side * (((float)rnd.NextDouble() - 0.5f) * 0.18f);
                float face = Mathf.Atan2(-along.x, -along.z) * Mathf.Rad2Deg + ((float)rnd.NextDouble() - 0.5f) * 30f;  // they face the front of the line
                root.localRotation = Quaternion.Euler(0, face, 0);
                var body = new GameObject("Body").transform; body.SetParent(root, false);
                var pm = pantM[rnd.Next(pantM.Length)]; var sm = shirtM[rnd.Next(shirtM.Length)];
                HMesh(p, "LegL", HistKit.Cyl(10), new Vector3(-0.08f * k, 0, 0), Quaternion.identity, new Vector3(0.065f * k, 0.86f * k, 0.065f * k), pm, body);
                HMesh(p, "LegR", HistKit.Cyl(10), new Vector3(0.08f * k, 0, 0), Quaternion.identity, new Vector3(0.065f * k, 0.86f * k, 0.065f * k), pm, body);
                HMesh(p, "Torso", torso, new Vector3(0, 0.84f * k, 0), Quaternion.identity, new Vector3(k, k * 1.0f, k * 0.72f), sm, body);
                HMesh(p, "ArmL", HistKit.Cyl(8), new Vector3(-0.2f * k, 1.43f * k, 0), Quaternion.Euler(0, 0, 176), new Vector3(0.045f * k, 0.66f * k, 0.045f * k), sm, body);
                HMesh(p, "ArmR", HistKit.Cyl(8), new Vector3(0.2f * k, 1.43f * k, 0), Quaternion.Euler(0, 0, 184), new Vector3(0.045f * k, 0.66f * k, 0.045f * k), sm, body);
                HMesh(p, "Neck", HistKit.Cyl(8), new Vector3(0, 1.45f * k, 0), Quaternion.identity, new Vector3(0.045f * k, 0.08f * k, 0.045f * k), skin, body);
                HMesh(p, "Head", HistKit.Ball(14), new Vector3(0, 1.62f * k, 0), Quaternion.identity, new Vector3(0.095f, 0.12f, 0.105f) * k, skin, body);
                if (rnd.NextDouble() > 0.5) HMesh(p, "Hat", HistKit.Cyl(14), new Vector3(0, 1.7f * k, 0), Quaternion.identity, new Vector3(0.13f * k, 0.035f * k, 0.13f * k), pantM[0], body);
                h.people[i] = body; h.phase[i] = (float)rnd.NextDouble() * 6.28f;
            }
            h.centerOff = along * (n * 0.31f) + Vector3.up * 1.0f; h.radius = Mathf.Max(1f, n * 0.33f);
        }

        // ---------------------------------------------------------------- per frame
        Vector3 HistCenter(Prop p, float t)
        {
            var h = p.hist;
            if (h.holdWho != null && HoldPose(p, t, out var hp, out var hr)) return hp;
            var pos = PosAt(p, t); float s = p.size * ScaleAt(p, t);
            return pos + Quaternion.Euler(0, p.def.F("facing", 0), 0) * Vector3.Scale(h.centerOff, Vector3.one * s) + (h.floating && pos.y < 0.05f ? Vector3.up * FloatHeight(p) : Vector3.zero);
        }
        float FloatHeight(Prop p) => p.def.F("height", p.type == "photo" || p.type == "patent_doc" ? 1.5f : 1.65f);

        bool HoldPose(Prop p, float t, out Vector3 pos, out Quaternion rot)
        {
            pos = default; rot = Quaternion.identity;
            var dir = stage.Dir; if (dir == null) return false;
            if (!dir.BodyAt(p.hist.holdWho, t, out var feet, out var hips, out var eye, out var yaw, out var hgt)) return false;
            var q = Quaternion.Euler(0, yaw, 0);
            var off = p.hist.holdOff;
            pos = hips + Vector3.up * (0.22f + off.y) + q * new Vector3(off.x, 0, 0.36f + off.z);
            rot = q * Quaternion.Euler(p.hist.holdTilt, 0, 0);
            return true;
        }

        void ApplyHist(Prop p, float t, Vector3 pos, float s, float pop, Camera cam)
        {
            var h = p.hist;
            float u = t - (float.IsNegativeInfinity(p.created) ? 0 : p.created);
            if (h.holdWho != null && HoldPose(p, t, out var hp, out var hr)) { p.tf.position = hp; p.tf.rotation = hr; }
            else
            {
                if (h.floating && pos.y < 0.05f) pos.y = FloatHeight(p);
                p.tf.position = pos;
                p.tf.rotation = Quaternion.Euler(0, p.def.F("facing", 0), 0);
            }
            p.tf.localScale = Vector3.one * p.size * s * pop;
            // displays
            foreach (var sc in h.screens)
            {
                float uu = sc.freezeAt >= 0 ? sc.freezeAt : u;
                int key = Mathf.FloorToInt(uu * sc.rate);
                if (key == sc.lastKey) continue;
                sc.lastKey = key;
                GameDraw.Draw(sc.c, sc.show, key / sc.rate, sc.text, sc.ph, sc.bg);
                if (sc.round) sc.c.CircleMask(sc.c.w * 0.5f - 1, new Color(0.01f, 0.012f, 0.012f, 1));
                if (!sc.round && sc.bg.a > 0.9f) sc.c.Scanlines(0.18f);
                sc.c.Apply();
            }
            // hinged door
            if (h.leaf != null)
            {
                float lvl = 0, prevLvl = 0;
                foreach (var sw in h.swings)
                {
                    if (t < sw.t) break;
                    lvl = Mathf.Lerp(prevLvl, sw.to, Mathf.SmoothStep(0, 1, (t - sw.t) / Mathf.Max(0.05f, h.swingDur)));
                    prevLvl = sw.to;
                }
                h.leaf.localRotation = Quaternion.Euler(0, h.swingDeg * lvl, 0);
            }
            // comment highlight
            if (h.hlBars != null)
            {
                int line = 0; float since = 99;
                foreach (var k in h.hl) if (k.t <= t) { line = k.line; since = float.IsNegativeInfinity(k.t) ? 99 : t - k.t; }
                for (int i = 0; i < 3; i++)
                {
                    float a = line == i + 1 ? Mathf.Clamp01(since / 0.25f) : 0;
                    float pulse = 0.85f + 0.15f * Mathf.Sin(t * 5f);
                    h.hlMats[i].SetColor("_Color", new Color(1f, 0.82f, 0.18f, 0.32f * a * pulse));
                    h.hlBars[i].localScale = new Vector3(Mathf.Lerp(0.6f, 1f, Mathf.SmoothStep(0, 1, since / 0.3f)), 1, 1);
                }
            }
            // video frame
            if (h.video != null)
            {
                int f = Mathf.FloorToInt((h.from + Mathf.Max(0, u)) * h.video.fps + 1e-3f);
                if (f != h.lastFrame) { h.lastFrame = f; h.video.Show(f); }
            }
            // coins
            if (h.coins != null)
            {
                float tt = t - h.burstT;
                for (int i = 0; i < h.coins.Length; i++)
                {
                    if (tt < 0) { h.coins[i].localPosition = h.home[i]; h.coins[i].localRotation = h.rot0[i]; continue; }
                    float delay = h.spill ? i * 0.012f : (1 - h.home[i].y / 0.06f) * 0.05f;
                    float ti = Mathf.Max(0, tt - delay);
                    var cp = CoinAt(h.home[i], h.vel[i], ti, out bool landed);
                    h.coins[i].localPosition = cp;
                    var flat = Quaternion.Euler(h.flip[i] ? 180 : 0, h.yawEnd[i], 0);
                    var tumble = h.rot0[i] * Quaternion.Euler(h.spinAx[i] * Mathf.Min(ti, 1.2f));
                    float settle = landed ? Mathf.Clamp01(ti - 0.15f) : 0;
                    h.coins[i].localRotation = Quaternion.Slerp(tumble, flat, Mathf.SmoothStep(0, 1, settle * 2.5f));
                }
            }
            // crowd idle sway
            if (h.people != null)
                for (int i = 0; i < h.people.Length; i++)
                {
                    float ph = h.phase[i];
                    h.people[i].localRotation = Quaternion.Euler(1.2f * Mathf.Sin(t * 0.9f + ph), 4f * Mathf.Sin(t * 0.31f + ph * 2), 1.6f * Mathf.Sin(t * 0.6f + ph));
                    h.people[i].localPosition = new Vector3(0.02f * Mathf.Sin(t * 0.6f + ph), 0, 0);
                }
        }
    }
}
