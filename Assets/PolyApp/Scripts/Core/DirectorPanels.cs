// [cut-in 2026-11-12] "panel" lines: the film cuts to a drawn 2D picture (made in Google Flow from a PolyApp screenshot)
// and back, with movie-style 2D effects. Drawn by UI/CutInLayer.cs under captions / titles / the fade.
//
//   {"t":12, "do":"panel", "file":"hug_001.png", "dur":3.5,
//    "in":"flash", "out":"fade",                 cut | fade | flash | zoom | wipe | slide        (in_dur / out_dur, default 0.3)
//    "move":"push",                               push | pull | pan_left | pan_right | rise | sink | none
//                                                 or {"from":{"zoom":1,"x":0,"y":0},"to":{"zoom":1.08,"x":0.1,"y":0}}
//    "fx":["hearts","glow","vignette"],           speed_lines focus_lines sparkles hearts petals dust rays glow vignette screentone
//    "fx_color":[1,0.55,0.75], "tint":[1,0.97,0.92],
//    "shake":0.5, "shake_dur":0.4,                a hit: shakes at the start and settles (amp 0..1)
//    "breathe":true, "comic":false, "letterbox":false}
//
// file: a full path, or a name / path found in <project>/FLOW INBOX (any sub-folder), Documents/PolyApp/Panels,
// StreamingAssets/Panels or relative to the project. Voice lines, captions and sfx keep running over a panel.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace PolyApp
{
    public partial class Director
    {
        readonly List<Ev> panels = new List<Ev>();
        static readonly Dictionary<string, Texture2D> panelTex = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        readonly CutInLayer.State cutState = new CutInLayer.State();

        void CollectPanel(Ev e) { panels.Add(e); }

        /// <summary>True while a 2D cut-in covers the frame at t (floating dialogue beside the hidden 3D heads is skipped then).</summary>
        public bool PanelActive(float t)
        {
            foreach (var e in panels) if (t >= e.T && t < e.T + Mathf.Max(0.1f, e.F("dur", 3f))) return true;
            return false;
        }

        public static string PanelPath(string file)
        {
            if (string.IsNullOrEmpty(file)) return null;
            try
            {
                if (Path.IsPathRooted(file)) return File.Exists(file) ? file : null;
                string project = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
                string inbox = Path.Combine(project, "FLOW INBOX");
                foreach (var p in new[] { Path.Combine(inbox, file), Path.Combine(PolyPaths.UserRoot, "Panels", file), Path.Combine(PolyPaths.Content, "Panels", file), Path.Combine(project, file) })
                    if (File.Exists(p)) return p;
                if (Directory.Exists(inbox))
                    foreach (var f in Directory.GetFiles(inbox, Path.GetFileName(file), SearchOption.AllDirectories)) return f;
            }
            catch { }
            return null;
        }

        static Texture2D PanelTexture(string file)
        {
            string p = PanelPath(file);
            if (p == null) return null;
            DateTime stamp; try { stamp = File.GetLastWriteTimeUtc(p); } catch { return null; }
            string key = p + "|" + stamp.Ticks;
            if (panelTex.TryGetValue(key, out var tex) && tex != null) return tex;
            try
            {
                tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, anisoLevel = 2, hideFlags = HideFlags.HideAndDontSave };
                if (!tex.LoadImage(File.ReadAllBytes(p), true)) { UnityEngine.Object.Destroy(tex); return null; }
                panelTex[key] = tex;
                return tex;
            }
            catch (Exception ex) { Debug.LogWarning("[PolyApp] panel " + file + ": " + ex.Message); return null; }
        }

        /// <summary>Read-only for /lint-style checks: every panel line and whether its picture was found.</summary>
        public List<object> PanelInfo()
        {
            var l = new List<object>();
            foreach (var e in panels)
            {
                string f = e.S("file", e.S("image", ""));
                l.Add(new Dictionary<string, object> { { "t", Math.Round(e.T, 2) }, { "dur", e.F("dur", 3f) }, { "file", f }, { "found", PanelPath(f) ?? "MISSING" } });
            }
            return l;
        }

        static Color PanelCol(Dictionary<string, object> d, string k, Color def)
        {
            var f = JsonExt.Floats(d.Get(k));
            if (f == null || f.Length < 3) return def;
            return new Color(f[0], f[1], f[2], f.Length > 3 ? f[3] : 1f);
        }

        static void MoveKeys(Ev e, out float z0, out float x0, out float y0, out float z1, out float x1, out float y1)
        {
            z0 = z1 = 1.04f; x0 = x1 = y0 = y1 = 0;
            if (e.d.O("move") is Dictionary<string, object> mo)
            {
                var a = mo.O("from"); var b = mo.O("to");
                z0 = a.F("zoom", 1f); x0 = a.F("x", 0); y0 = a.F("y", 0);
                z1 = b.F("zoom", z0); x1 = b.F("x", x0); y1 = b.F("y", y0);
                return;
            }
            switch ((e.S("move", "push") ?? "push").ToLowerInvariant())
            {
                case "push": z0 = 1.0f; z1 = 1.08f; break;
                case "pull": z0 = 1.08f; z1 = 1.0f; break;
                case "pan_left": z0 = z1 = 1.12f; x0 = 0.45f; x1 = -0.45f; break;
                case "pan_right": z0 = z1 = 1.12f; x0 = -0.45f; x1 = 0.45f; break;
                case "rise": z0 = z1 = 1.12f; y0 = -0.45f; y1 = 0.45f; break;
                case "sink": z0 = z1 = 1.12f; y0 = 0.45f; y1 = -0.45f; break;
                case "none": z0 = z1 = 1f; break;
            }
        }

        static float PanelEase(float x) { x = Mathf.Clamp01(x); return x * x * (3 - 2 * x); }
        static float PanelNoise(int frame, int k) { uint h = (uint)(frame * 2654435761u + (uint)k * 40503u); h ^= h >> 15; h *= 2246822519u; h ^= h >> 13; return (h & 0xFFFF) / 65535f * 2f - 1f; }

        void EvalPanels(float t)
        {
            if (Overlay == null) return;
            Ev cur = null;
            foreach (var e in panels) { float d = Mathf.Max(0.1f, e.F("dur", 3f)); if (t >= e.T && t < e.T + d) cur = e; }
            if (cur == null) { Overlay.SetCutIn(null); return; }

            var s = cutState;
            float dur = Mathf.Max(0.1f, cur.F("dur", 3f)), lt = t - cur.T, u = lt / dur;
            string inK = (cur.S("in", "cut") ?? "cut").ToLowerInvariant(), outK = (cur.S("out", "cut") ?? "cut").ToLowerInvariant();
            float inD = inK == "cut" ? 0 : Mathf.Clamp(cur.F("in_dur", inK == "flash" ? 0.35f : 0.3f), 0.01f, dur * 0.5f);
            float outD = outK == "cut" ? 0 : Mathf.Clamp(cur.F("out_dur", 0.3f), 0.01f, dur * 0.5f);
            float ui = inD > 0 ? PanelEase(lt / inD) : 1f, uo = outD > 0 ? PanelEase((dur - lt) / outD) : 1f;

            s.tex = PanelTexture(cur.S("file", cur.S("image", "")));
            s.lt = lt; s.seed = cur.order;
            s.alpha = 1; s.scale = 1; s.offset = Vector2.zero; s.wipe = 1; s.flash = 0;
            switch (inK)
            {
                case "fade": s.alpha = ui; break;
                case "flash": s.flash = 1 - ui; break;
                case "zoom": s.alpha = ui; s.scale = Mathf.Lerp(1.15f, 1f, ui); break;
                case "wipe": s.wipe = ui; break;
                case "slide": s.offset.x = 1 - ui; break;
            }
            switch (outK)
            {
                case "fade": s.alpha *= uo; break;
                case "flash": s.flash = Mathf.Max(s.flash, 1 - uo); break;
                case "zoom": s.alpha *= uo; s.scale *= Mathf.Lerp(1.12f, 1f, uo); break;
            }

            MoveKeys(cur, out var z0, out var x0, out var y0, out var z1, out var x1, out var y1);
            float m = PanelEase(u);
            s.zoom = Mathf.Lerp(z0, z1, m); s.x = Mathf.Lerp(x0, x1, m); s.y = Mathf.Lerp(y0, y1, m);
            if (cur.d.B("breathe", true)) s.scale *= 1f + 0.005f * Mathf.Sin(lt * 2f * Mathf.PI / 4.5f);

            float amp = Mathf.Clamp01(cur.F("shake", 0)), sd = cur.F("shake_dur", 0.45f);
            if (amp > 0 && lt < sd)
            {
                int fr = Mathf.FloorToInt(lt * 30f); float k = amp * 0.018f * (1 - lt / sd);
                s.offset += new Vector2(PanelNoise(fr, 1) * k * 0.6f, PanelNoise(fr, 2) * k);
                s.scale *= 1f + amp * 0.02f * (1 - lt / sd);
            }

            s.comic = cur.d.B("comic", false);
            s.letterbox = cur.d.B("letterbox", false) ? Mathf.Min(ui, uo) : 0;
            s.tint = PanelCol(cur.d, "tint", Color.white);
            s.fxColor = PanelCol(cur.d, "fx_color", new Color(1f, .55f, .75f));
            s.fxAlpha = Mathf.Min(ui, uo);
            s.fx.Clear();
            var fl = cur.d.L("fx");
            if (fl != null) foreach (var o in fl) { if (o is string fs) s.fx.Add(fs.Trim().ToLowerInvariant()); }
            else { var fs = cur.S("fx", null); if (!string.IsNullOrEmpty(fs)) foreach (var p in fs.Split(',', ' ')) if (p.Trim().Length > 0) s.fx.Add(p.Trim().ToLowerInvariant()); }
            Overlay.SetCutIn(s.tex != null ? s : null);
        }
    }
}
