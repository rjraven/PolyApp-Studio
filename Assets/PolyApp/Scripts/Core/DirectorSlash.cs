// [ashen] ANIME SWORD SLASH - a glowing purple crescent slice that sweeps across the frame, then fades. Pure in t (scrub / export safe).
//   {"t": 17.4, "do": "slash", "at": "osric", "dur": 0.5, "size": 2.4, "angle": -35, "y": 1.3, "color": "#b266ff", "flip": false}
//   "at": cast id / place / [x, y, z] (centre of the cut, drawn a little in front of it, facing the camera)
//   "angle": tilt of the cut in degrees (0 = left -> right, -35 = high left to low right)   "flip": cut right -> left
//   "size": length in metres (default 2.4)   "y": height above the target's feet (default 1.3)   "color": "#RRGGBB" (default purple)
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public partial class Director
    {
        class SlashEv { public float t0, dur, size, angle, y, fit; public string at; public Vector3? pos; public Color col; public bool flip; }
        class SlashFx { public SlashEv ev; public GameObject root; public Transform[] outer, core, sparks, ink; public Material mOuter, mCore, mSpark, mInk; public Light flash; }
        readonly List<SlashFx> slashes = new List<SlashFx>();
        bool slashBuilt;
        const int SlN = 26, SlSp = 16, SlInk = 34;

        void BuildSlashes()
        {
            slashBuilt = true;
            foreach (var s in slashes) if (s.root) Object.Destroy(s.root);
            slashes.Clear();
            if (M == null) return;
            foreach (var e in M.events)
            {
                if (e.kind != "slash") continue;
                var ev = new SlashEv { t0 = e.T, dur = Mathf.Max(.15f, e.F("dur", .5f)), size = e.F("size", 2.4f), angle = e.F("angle", -35f), y = e.F("y", 1.3f), flip = e.d.B("flip", false), col = new Color(.7f, .35f, 1f), fit = Mathf.Max(0f, e.F("fit", 0f)) };
                // [slash fit 2026-11-09] opt-in "fit": <body radius m>: the cut is no longer than the body (2 x radius) and the
                // crescent is centred ON the target (the bow no longer pushes the arc off the body). 0 / absent = old drawing.
                if (ev.fit > 0f) ev.size = Mathf.Min(ev.size, ev.fit * 2f);
                var cs = e.S("color", null); if (!string.IsNullOrEmpty(cs) && ColorUtility.TryParseHtmlString(cs, out var cc)) ev.col = cc;
                object at = e.d.Get("at") ?? e.d.Get("to");
                if (JsonExt.Vec(at) is Vector3 p) ev.pos = p; else ev.at = at as string ?? e.who;
                slashes.Add(new SlashFx { ev = ev });
            }
        }

        void SlEnsure(SlashFx fx)
        {
            if (fx.root) return;
            var c = fx.ev.col;
            // keep the HDR low: high values tone-map to white and the purple is lost
            var pure = new Color(c.r * c.r * c.r, c.g * c.g * .8f, Mathf.Min(1f, c.b * 1.1f)); // deeper violet (less red = less pink)
            fx.mOuter = WorldKit.Lit(Color.black, .2f, 0, null, pure * 2.4f);
            fx.mCore = WorldKit.Lit(Color.black, .2f, 0, null, Color.Lerp(pure, new Color(.6f, .5f, 1f), .5f) * 2.2f);
            fx.mSpark = WorldKit.Lit(Color.black, .2f, 0, null, pure * 3f);
            fx.mOuter.renderQueue = fx.mCore.renderQueue = fx.mSpark.renderQueue = 3600;
            fx.root = new GameObject("PolySlash");
            fx.outer = new Transform[SlN]; fx.core = new Transform[SlN]; fx.sparks = new Transform[SlSp];
            for (int i = 0; i < SlN; i++)
            {
                fx.outer[i] = Prim(PrimitiveType.Cube, fx.root.transform, Vector3.zero, Vector3.one * .1f, fx.mOuter).transform;
                fx.core[i] = Prim(PrimitiveType.Cube, fx.root.transform, Vector3.zero, Vector3.one * .1f, fx.mCore).transform;
            }
            for (int i = 0; i < SlSp; i++) fx.sparks[i] = Prim(PrimitiveType.Cube, fx.root.transform, Vector3.zero, Vector3.one * .05f, fx.mSpark).transform;
            // the shadow is hurt: chunks of black ink burst off the cut (both halves fly apart) + a purple flash of light on the scene
            fx.mInk = WorldKit.Lit(new Color(.015f, .008f, .025f), .35f, 0, null, pure * .35f);
            fx.mInk.renderQueue = 3500;
            fx.ink = new Transform[SlInk];
            for (int i = 0; i < SlInk; i++) fx.ink[i] = Prim(PrimitiveType.Cube, fx.root.transform, Vector3.zero, Vector3.one * .08f, fx.mInk).transform;
            var lg = new GameObject("SlashFlash"); lg.transform.SetParent(fx.root.transform, false);
            fx.flash = lg.AddComponent<Light>(); fx.flash.type = LightType.Point; fx.flash.range = 7f; fx.flash.color = new Color(.62f, .35f, 1f); fx.flash.shadows = LightShadows.None; fx.flash.intensity = 0f;
        }

        /// <summary>Point u (0..1) of the crescent in the camera plane (x right, y up), metres from the slash centre.</summary>
        static Vector2 SlArc(SlashEv ev, float u)
        {
            float L = ev.size * .5f, ca = Mathf.Cos(ev.angle * Mathf.Deg2Rad), sa = Mathf.Sin(ev.angle * Mathf.Deg2Rad), sg = ev.flip ? -1f : 1f;
            float s = (u * 2f - 1f) * sg;
            float x = s * L, y = (1f - s * s) * ev.size * .16f; // crescent
            if (ev.fit > 0f) y -= ev.size * .16f * .5f;         // [slash fit] the bow straddles the target instead of sitting above it
            return new Vector2(x * ca - y * sa, x * sa + y * ca);
        }

        /// <summary>[slash fit] for measuring: every slash with its target, centre and 9 crescent points in world space at t
        /// (uses the camera of that frame, like the drawing). Read-only.</summary>
        public List<Dictionary<string, object>> SlashState(float t)
        {
            if (!slashBuilt) BuildSlashes();
            var l = new List<Dictionary<string, object>>();
            var cam = mainCam != null ? mainCam : Camera.main;
            foreach (var fx in slashes)
            {
                var ev = fx.ev; var d = new Dictionary<string, object> { { "t0", ev.t0 }, { "cut_t", ev.t0 + ev.dur * .15f }, { "size", ev.size }, { "fit", ev.fit } };
                Vector3 target = default; bool ok = true;
                if (ev.pos is Vector3 pv) target = pv;
                else { var tr = ShTrack(ev.at); if (tr != null) target = tr.ch.transform.position; else { ok = false; if (World != null && ev.at != null && World.TryGetLandmark(ev.at, out var lp, out _)) { ok = true; target = lp; } } }
                if (!ok || cam == null) { d["error"] = "target / camera not found"; l.Add(d); continue; }
                Vector3 cf = cam.transform.forward, cu = cam.transform.up, cr = cam.transform.right;
                Vector3 centre = target + Vector3.up * ev.y - cf * .5f;
                d["target"] = new List<object> { target.x, target.y, target.z };
                var pts = new List<object>(); float maxOff = 0f, minY = float.MaxValue, maxY = float.MinValue;
                for (int i = 0; i <= 8; i++)
                {
                    var a = SlArc(ev, i / 8f); var p = centre + cr * a.x + cu * a.y;
                    pts.Add(new List<object> { Mathf.Round(p.x * 1000) / 1000f, Mathf.Round(p.y * 1000) / 1000f, Mathf.Round(p.z * 1000) / 1000f });
                    // distance from the target's vertical axis, measured across the screen (what the viewer sees):
                    // the part of (p - axis point) that is NOT along the camera's view direction
                    var off = p - new Vector3(target.x, p.y, target.z); off -= Vector3.Project(off, cf);
                    maxOff = Mathf.Max(maxOff, off.magnitude); minY = Mathf.Min(minY, p.y); maxY = Mathf.Max(maxY, p.y);
                }
                d["points"] = pts; d["max_side_off_m"] = Mathf.Round(maxOff * 1000) / 1000f;
                d["y_range"] = new List<object> { Mathf.Round(minY * 1000) / 1000f, Mathf.Round(maxY * 1000) / 1000f };
                l.Add(d);
            }
            return l;
        }

        void EvalSlashes(float t)
        {
            if (!slashBuilt) BuildSlashes();
            foreach (var fx in slashes) EvalSlash(fx, t);
        }

        void EvalSlash(SlashFx fx, float t)
        {
            var ev = fx.ev; float lt = t - ev.t0;
            if (lt < 0 || lt > ev.dur + .5f) { if (fx.root) fx.root.SetActive(false); return; }
            var cam = mainCam != null ? mainCam : Camera.main; if (cam == null) { Warnings.Add("[slash] no camera"); return; }
            Vector3 target;
            if (ev.pos is Vector3 pv) target = pv;
            else
            {
                var tr = ShTrack(ev.at);
                if (tr != null) target = tr.ch.transform.position;
                else if (World == null || ev.at == null || !World.TryGetLandmark(ev.at, out target, out _)) { if (fx.root) fx.root.SetActive(false); return; }
            }
            SlEnsure(fx); fx.root.SetActive(true);
            Vector3 cf = cam.transform.forward, cu = cam.transform.up, cr = cam.transform.right;
            Vector3 centre = target + Vector3.up * ev.y - cf * .5f;
            float L = ev.size * .5f, ts = ev.dur * .3f, life = ev.dur - ts;
            float ca = Mathf.Cos(ev.angle * Mathf.Deg2Rad), sa = Mathf.Sin(ev.angle * Mathf.Deg2Rad), sg = ev.flip ? -1f : 1f;
            System.Func<float, Vector2> P = u => SlArc(ev, u);
            var baseRot = Quaternion.LookRotation(cf, cu);
            for (int i = 0; i < SlN; i++)
            {
                float u0 = i / (float)SlN, u1 = (i + 1) / (float)SlN, um = (u0 + u1) * .5f;
                float k = (lt - ts * um) / life;
                bool on = k >= 0f && k < 1f;
                fx.outer[i].gameObject.SetActive(on); fx.core[i].gameObject.SetActive(on);
                if (!on) continue;
                Vector2 a = P(u0), b = P(u1), m = P(um), d = b - a;
                float ang = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, len = d.magnitude * 1.35f;
                float taper = Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Clamp01(um)), .8f), fade = Mathf.Pow(1f - k, 1.4f);
                float wOut = .13f * ev.size * .5f * (.15f + taper) * fade * (1f + .6f * (1f - k) * (1f - k));
                Vector3 pos = centre + cr * m.x + cu * m.y;
                var rot = baseRot * Quaternion.Euler(0, 0, ang);
                fx.outer[i].SetPositionAndRotation(pos, rot); fx.outer[i].localScale = new Vector3(len, wOut, .01f);
                fx.core[i].SetPositionAndRotation(pos + cf * -.01f, rot); fx.core[i].localScale = new Vector3(len, wOut * .2f, .012f);
            }
            // sparks flying off the cut
            for (int j = 0; j < SlSp; j++)
            {
                float born = ts * (.3f + .6f * ShH(j, 7)), kk = (lt - born) / (ev.dur * .7f);
                bool on = kk >= 0f && kk < 1f;
                fx.sparks[j].gameObject.SetActive(on);
                if (!on) continue;
                Vector2 o = P(ShH(j, 8)); float da = (ShH(j, 9) * 2f - 1f) * 1.6f + (ev.angle + 90f) * Mathf.Deg2Rad * (ShH(j, 10) > .5f ? 1f : -1f), sp = (.6f + 1.4f * ShH(j, 11)) * ev.size * .5f;
                Vector3 pos = centre + cr * (o.x + Mathf.Cos(da) * sp * kk) + cu * (o.y + Mathf.Sin(da) * sp * kk - .3f * kk * kk);
                float s = .045f * (1f - kk) * (.6f + ShH(j, 12));
                fx.sparks[j].SetPositionAndRotation(pos, baseRot * Quaternion.Euler(0, 0, ShH(j, 13) * 90f)); fx.sparks[j].localScale = new Vector3(s * 2.2f, s, s);
            }
            // ink chunks: burst off the cut line, perpendicular to it, the two halves going opposite ways
            float cutT = ts * .5f, inkLife = ev.dur * .5f + .5f;
            for (int j = 0; j < SlInk; j++)
            {
                float born = cutT + .22f * ShH(j, 21), kk = (lt - born) / inkLife;
                bool on = kk >= 0f && kk < 1f;
                fx.ink[j].gameObject.SetActive(on);
                if (!on) continue;
                Vector2 o = P(.1f + .8f * ShH(j, 22)); float side = ShH(j, 23) > .5f ? 1f : -1f;
                float nx = -sa * sg, ny = ca * sg; // normal of the cut (screen space)
                float sp = (.5f + 1.6f * ShH(j, 24)) * ev.size * .45f;
                float e1 = 1f - (1f - kk) * (1f - kk); // ease-out travel
                Vector3 pos = centre + cr * (o.x + side * nx * sp * e1 + (ShH(j, 25) - .5f) * .6f * e1) + cu * (o.y + side * ny * sp * e1 - .9f * kk * kk) + cf * (-.15f + .5f * ShH(j, 26) * e1);
                float s = (.05f + .13f * ShH(j, 27)) * (1f - kk * kk);
                fx.ink[j].SetPositionAndRotation(pos, baseRot * Quaternion.Euler(ShH(j, 28) * 90f, ShH(j, 29) * 90f, ShH(j, 30) * 360f * kk)); fx.ink[j].localScale = new Vector3(s * 1.8f, s, s);
            }
            // flash of purple light at the moment of the cut
            float fl = lt < ts * .5f ? lt / (ts * .5f) * .3f : Mathf.Exp(-(lt - ts * .5f) * 7f);
            fx.flash.transform.position = centre + cf * -.4f; fx.flash.intensity = 14f * fl;
        }
    }
}
