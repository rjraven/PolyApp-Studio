// [hitfx] ANIME IMPACT - on a hit: thin dark speed lines at the frame edges that point at the hit, a thin dusty shock ring
// with soft jagged puffs, short warm rays at the contact point, small orange embers, a warm flash of light.
// Alpha-blended, unlit, sized relative to the FRAME (a close-up and a wide shot get the same look). Pure in t.
//   {"t": 12.4, "do": "hit_fx", "at": [x, y, z], "size": 1.0, "dur": 0.42, "color": "#ff9a3c", "lines": true}
//   "at": world point of the contact, or "who": cast id + "y": height above the feet (default 1.45)
//   "size": 1 = a punch, 1.3 = a kick, 2 = a knockout   "lines": false = no speed lines
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public partial class Director
    {
        class HitEv { public float t0, dur, size, y; public Vector3? pos; public string who; public Color col; public bool lines; }
        class HitFx { public HitEv ev; public GameObject root; public Transform[] ring, puffs, rays, sparks, lines; public Material mRing, mPuff, mRay, mSpark, mDark, mLight; public Light flash; }
        readonly List<HitFx> hitFx = new List<HitFx>();
        bool hitFxBuilt;
        const int HfRing = 48, HfPuff = 30, HfRay = 10, HfSpark = 34, HfLine = 64;

        void BuildHitFx()
        {
            hitFxBuilt = true;
            foreach (var s in hitFx) if (s.root) Object.Destroy(s.root);
            hitFx.Clear();
            if (M == null) return;
            foreach (var e in M.events)
            {
                if (e.kind != "hit_fx") continue;
                var ev = new HitEv { t0 = e.T, dur = Mathf.Max(.2f, e.F("dur", .42f)), size = Mathf.Max(.2f, e.F("size", 1f)), y = e.F("y", 1.45f), lines = e.d.B("lines", true), col = new Color(1f, .6f, .24f) };
                var cs = e.S("color", null); if (!string.IsNullOrEmpty(cs) && ColorUtility.TryParseHtmlString(cs, out var cc)) ev.col = cc;
                if (JsonExt.Vec(e.d.Get("at")) is Vector3 p) ev.pos = p; else ev.who = e.who ?? (e.d.Get("at") as string);
                hitFx.Add(new HitFx { ev = ev });
            }
        }

        static Material HfMat(int queue)
        {
            var sh = Shader.Find("Sprites/Default"); if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
            var m = new Material(sh) { color = Color.white, renderQueue = queue };
            return m;
        }

        static Transform HfCube(Transform parent, Material m)
        {
            var go = Prim(PrimitiveType.Cube, parent, Vector3.zero, Vector3.one * .05f, m);
            var r = go.GetComponent<Renderer>(); if (r) { r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false; }
            var c = go.GetComponent<Collider>(); if (c) Object.Destroy(c);
            return go.transform;
        }

        void HfEnsure(HitFx fx)
        {
            if (fx.root) return;
            fx.mRing = HfMat(3200); fx.mPuff = HfMat(3190); fx.mRay = HfMat(3210); fx.mSpark = HfMat(3220); fx.mDark = HfMat(3300); fx.mLight = HfMat(3301);
            fx.root = new GameObject("PolyHitFx");
            var rt = fx.root.transform;
            fx.ring = new Transform[HfRing]; fx.puffs = new Transform[HfPuff]; fx.rays = new Transform[HfRay]; fx.sparks = new Transform[HfSpark]; fx.lines = new Transform[HfLine];
            for (int i = 0; i < HfRing; i++) fx.ring[i] = HfCube(rt, fx.mRing);
            for (int i = 0; i < HfPuff; i++) fx.puffs[i] = HfCube(rt, fx.mPuff);
            for (int i = 0; i < HfRay; i++) fx.rays[i] = HfCube(rt, fx.mRay);
            for (int i = 0; i < HfSpark; i++) fx.sparks[i] = HfCube(rt, fx.mSpark);
            for (int i = 0; i < HfLine; i++) fx.lines[i] = HfCube(rt, i % 5 < 2 ? fx.mLight : fx.mDark);
            var lg = new GameObject("HitFlash"); lg.transform.SetParent(rt, false);
            fx.flash = lg.AddComponent<Light>(); fx.flash.type = LightType.Point; fx.flash.range = 5f; fx.flash.color = new Color(1f, .72f, .4f); fx.flash.shadows = LightShadows.None; fx.flash.intensity = 0f;
        }

        void EvalHitFx(float t)
        {
            if (!hitFxBuilt) BuildHitFx();
            foreach (var fx in hitFx) EvalHit(fx, t);
        }

        void EvalHit(HitFx fx, float t)
        {
            var ev = fx.ev; float lt = t - ev.t0;
            if (lt < 0 || lt > ev.dur + .5f) { if (fx.root) fx.root.SetActive(false); return; }
            var cam = mainCam != null ? mainCam : Camera.main; if (cam == null) return;
            Vector3 centre;
            if (ev.pos is Vector3 pv) centre = pv;
            else { var tr = ShTrack(ev.who); if (tr == null) { if (fx.root) fx.root.SetActive(false); return; } centre = tr.ch.transform.position + Vector3.up * ev.y; }
            Vector3 cf = cam.transform.forward, cu = cam.transform.up, cr = cam.transform.right, cp = cam.transform.position;
            float dfw = Vector3.Dot(centre - cp, cf);
            if (dfw < .3f) { if (fx.root) fx.root.SetActive(false); return; }
            HfEnsure(fx); fx.root.SetActive(true);
            var baseRot = Quaternion.LookRotation(cf, cu);
            float tanH = Mathf.Tan(cam.fieldOfView * .5f * Mathf.Deg2Rad);
            Vector3 c0 = centre - cf * Mathf.Min(.3f, dfw * .2f);                 // a little toward the camera so bodies do not hide it
            float d0 = Vector3.Dot(c0 - cp, cf);
            float U = 2f * d0 * tanH * .2f * ev.size;                             // 1 unit = a fifth of the frame height (x size)
            float k = lt / ev.dur, kc = Mathf.Clamp01(k), tau = Mathf.PI * 2f;

            // 1. thin shock ring: bursts open fast, then thins and fades
            float R = U * (.22f + .95f * (1f - Mathf.Pow(1f - kc, 3f)));
            float w = U * (.012f + .03f * (1f - kc));
            bool ringOn = k < 1f;
            fx.mRing.color = new Color(.86f, .82f, .76f, .8f * Mathf.Pow(1f - kc, .8f));
            for (int i = 0; i < HfRing; i++)
            {
                fx.ring[i].gameObject.SetActive(ringOn); if (!ringOn) continue;
                float a = i / (float)HfRing * tau, rr = R * (1f + .035f * (ShH(i, 41) - .5f));
                fx.ring[i].SetPositionAndRotation(c0 + cr * (Mathf.Cos(a) * rr) + cu * (Mathf.Sin(a) * rr), baseRot * Quaternion.Euler(0, 0, a * Mathf.Rad2Deg + 90f));
                fx.ring[i].localScale = new Vector3(tau * R / HfRing * 1.15f, w * (.6f + .8f * ShH(i, 42)), .002f);
            }
            // 2. dusty puffs: soft jagged streaks thrown outward from the ring
            fx.mPuff.color = new Color(.78f, .74f, .69f, .5f * (1f - kc));
            for (int j = 0; j < HfPuff; j++)
            {
                fx.puffs[j].gameObject.SetActive(ringOn); if (!ringOn) continue;
                float a = (j + ShH(j, 43)) / HfPuff * tau, len = U * (.16f + .42f * ShH(j, 44)) * (.35f + .65f * kc), rr = R + len * .45f;
                fx.puffs[j].SetPositionAndRotation(c0 + cf * .01f + cr * (Mathf.Cos(a) * rr) + cu * (Mathf.Sin(a) * rr), baseRot * Quaternion.Euler(0, 0, a * Mathf.Rad2Deg));
                fx.puffs[j].localScale = new Vector3(len, U * .05f * (.4f + ShH(j, 45)), .002f);
            }
            // 3. short warm rays at the contact point (first 0.12 s)
            float kr = lt / .12f; bool rayOn = kr < 1f;
            fx.mRay.color = new Color(1f, .86f, .58f, .9f * (1f - kr));
            for (int j = 0; j < HfRay; j++)
            {
                fx.rays[j].gameObject.SetActive(rayOn); if (!rayOn) continue;
                float a = (j + .7f * ShH(j, 46)) / HfRay * tau, len = U * (.2f + .32f * ShH(j, 47)) * (.5f + kr), rr = U * .05f + len * .5f;
                fx.rays[j].SetPositionAndRotation(c0 - cf * .01f + cr * (Mathf.Cos(a) * rr) + cu * (Mathf.Sin(a) * rr), baseRot * Quaternion.Euler(0, 0, a * Mathf.Rad2Deg));
                fx.rays[j].localScale = new Vector3(len, U * .028f * (1f - kr) + U * .004f, .002f);
            }
            // 4. embers: small orange streaks, flying out and falling
            var sc = ev.col; fx.mSpark.color = new Color(sc.r, sc.g, sc.b, 1f);
            for (int j = 0; j < HfSpark; j++)
            {
                float life = ev.dur * (.9f + 1.1f * ShH(j, 48)), kk = lt / life; bool on = kk < 1f;
                fx.sparks[j].gameObject.SetActive(on); if (!on) continue;
                float a = ShH(j, 49) * tau, sp = U * (.9f + 2.4f * ShH(j, 50)), e1 = 1f - (1f - kk) * (1f - kk);
                Vector3 pos = c0 + cr * (Mathf.Cos(a) * sp * e1) + cu * (Mathf.Sin(a) * sp * e1 - U * .5f * kk * kk);
                float s = U * .014f * (1f - kk) * (.5f + ShH(j, 52));
                fx.sparks[j].SetPositionAndRotation(pos, baseRot * Quaternion.Euler(0, 0, a * Mathf.Rad2Deg));
                fx.sparks[j].localScale = new Vector3(s * 4f, s, .002f);
            }
            // 5. speed lines: a thin plane close to the lens, thin dark streaks from the frame edge toward the hit; redrawn 20x a second
            float lineLife = .36f; bool lineOn = ev.lines && lt < lineLife;
            if (lineOn)
            {
                const float D = .8f;
                Vector3 c2 = cp + (centre - cp) / dfw * D;      // the hit, on a plane 0.8 m in front of the lens
                float hh = D * tanH, hw = hh * cam.aspect, rmax = Mathf.Sqrt(hh * hh + hw * hw) * 1.2f + (c2 - (cp + cf * D)).magnitude;
                int tick = (int)(lt * 20f); float fade = 1f - lt / lineLife;
                fx.mDark.color = new Color(.02f, .018f, .025f, .8f * fade); fx.mLight.color = new Color(.93f, .9f, .84f, .5f * fade);
                for (int j = 0; j < HfLine; j++)
                {
                    int sd = j + tick * 97;
                    float a = (j + ShH(sd, 53)) / HfLine * tau, rin = rmax * (.36f + .36f * ShH(sd, 54)), len = rmax - rin, rr = rin + len * .5f;
                    float wd = hh * (.003f + .013f * ShH(sd, 55));
                    fx.lines[j].gameObject.SetActive(true);
                    fx.lines[j].SetPositionAndRotation(c2 + cr * (Mathf.Cos(a) * rr) + cu * (Mathf.Sin(a) * rr), baseRot * Quaternion.Euler(0, 0, a * Mathf.Rad2Deg));
                    fx.lines[j].localScale = new Vector3(len, wd, .0004f);
                }
            }
            else for (int j = 0; j < HfLine; j++) fx.lines[j].gameObject.SetActive(false);
            // 6. warm flash of light on the fighters
            fx.flash.transform.position = c0 - cf * .25f; fx.flash.intensity = 4.5f * ev.size * Mathf.Exp(-lt * 13f);
        }
    }
}
