// [ashen] THE SHADOW - the ink-black smoke demon of The Ashen Village. Pure in t (scrub / export safe).
//   {"t": 1, "do": "shadow", "action": "rise", "at": "osric" | "square" | [x, y, z], "dur": 1.4}  ink pool, then it climbs out of the ground
//   "wrap" + "who": coils around that person (feet -> chest) and follows them      "release": back to its own column
//   "split": a sword cut - the halves pull apart and flow back together (~1 s)    "laugh" (+ "dur"): head pulses, faint red mouth
//   "flow" (alias "move") + "at"/"to": slides low along the ground to a new spot  "grow" + "size" (1 = 2.3 m tall, 3 = fills the shrine)
//   "sink": back into the ground   "crack": stops, cracks like dry mud, falls into grey ash ("ash": false = nothing left)
//   "hide" / "show": at once.   Optional "id" (default "shadow") for more than one shadow.
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public partial class Director
    {
        class ShadowEv { public float t0, dur, size, thick = 1f; public string action, who, at; public Vector3? pos; public bool ash; }
        class ShadowFx
        {
            public string id; public readonly List<ShadowEv> evs = new List<ShadowEv>();
            public GameObject root; public Transform[] core, smoke, horns, smile; public Renderer[] coreR, smokeR; public Transform pool, mouth, eyeL, eyeR;
        }
        readonly List<ShadowFx> shadows = new List<ShadowFx>();
        bool shadowsBuilt;
        static Material shMat, shSmoke, shMouth, shPool, shHorn, shEye;
        static readonly int ShadowTId = Shader.PropertyToID("_PolyShadowT");
        static Material SmokeMat(float density, float noise, float soft, float rim)
        {
            var sh = Shader.Find("PolyApp/ShadowSmoke");
            if (sh == null) return WorldKit.Lit(new Color(.012f, .012f, .016f), .3f, 0, null, null);
            var m = new Material(sh) { name = "ShadowSmoke" };
            m.SetColor("_BaseColor", new Color(.01f, .01f, .015f, density)); m.SetFloat("_Noise", noise); m.SetFloat("_Soft", soft); m.SetFloat("_Rim", rim);
            return m;
        }
        static MaterialPropertyBlock shMpbV; static MaterialPropertyBlock shMpb => shMpbV ??= new MaterialPropertyBlock(); // created lazily (not in a static initializer)
        const int ShCore = 72, ShSmoke = 40;

        static float ShDefDur(string a)
        {
            switch (a)
            {
                case "rise": return 1.4f; case "wrap": return 1.2f; case "release": return .8f; case "split": return 1f; case "laugh": return 1.6f;
                case "flow": case "move": return 2f; case "grow": return 2f; case "smile": return 1f; case "sink": return 1.2f; case "crack": return 3f; default: return 0f;
            }
        }

        void BuildShadows()
        {
            shadowsBuilt = true;
            foreach (var s in shadows) if (s.root) Object.Destroy(s.root);
            shadows.Clear();
            if (M == null) return;
            foreach (var e in M.events)
            {
                if (e.kind != "shadow" && e.kind != "demon") continue;
                string id = (e.S("id", "shadow") ?? "shadow").ToLowerInvariant();
                var fx = shadows.Find(x => x.id == id); if (fx == null) { fx = new ShadowFx { id = id }; shadows.Add(fx); }
                string a = (e.S("action", "rise") ?? "rise").ToLowerInvariant();
                var ev = new ShadowEv { t0 = e.T, action = a, who = e.who ?? e.S("who", null), dur = e.F("dur", ShDefDur(a)), size = e.F("size", 1f), thick = e.F("thick", 1f), ash = e.d.B("ash", true) };
                object at = e.d.Get("at") ?? e.d.Get("to");
                if (JsonExt.Vec(at) is Vector3 p) ev.pos = p; else ev.at = at as string;
                if (ev.at == null && ev.pos == null && a != "wrap" && ev.who != null) ev.at = ev.who;
                fx.evs.Add(ev);
            }
            foreach (var fx in shadows) fx.evs.Sort((x, y) => x.t0.CompareTo(y.t0));
        }

        Track ShTrack(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (var x in tracks) if (x.def.id == id && x.ch != null) return x;
            return null;
        }

        bool ShResolve(ShadowEv ev, out Vector3 p)
        {
            p = default;
            if (ev.pos is Vector3 v) { p = v; return true; }
            if (string.IsNullOrEmpty(ev.at)) return false;
            var tr = ShTrack(ev.at); if (tr != null) { p = tr.ch.transform.position; return true; }
            return World != null && World.TryGetLandmark(ev.at, out p, out _);
        }

        void ShEnsure(ShadowFx fx)
        {
            if (fx.root) return;
            if (shMat == null)
            {
                shMat = SmokeMat(1f, .15f, .55f, .7f);      // dense body puffs, soft edges, faint purple rim
                shSmoke = SmokeMat(.6f, .75f, 2.2f, .3f);   // floating smoke around it
                shHorn = WorldKit.Lit(new Color(.05f, .04f, .05f), .75f, 0, null, new Color(.012f, .004f, .016f)); // near-black glossy horn, a whisper of glow so it reads at night
                shEye = WorldKit.Lit(new Color(.3f, .02f, .02f), .2f, 0, null, new Color(3.5f, .2f, .06f));
                // drawn AFTER the see-through smoke (which writes no depth): horns + eyes stay crisp, never buried in the haze
                shHorn.renderQueue = 3400; shEye.renderQueue = 3500;
                shMouth = WorldKit.Lit(new Color(.12f, .01f, .01f), .2f, 0, null, new Color(.45f, .04f, .03f));
                shPool = WorldKit.Lit(new Color(.006f, .006f, .008f), .85f, 0, null, null);
            }
            fx.root = new GameObject("PolyShadow_" + fx.id);
            fx.core = new Transform[ShCore]; fx.coreR = new Renderer[ShCore];
            for (int i = 0; i < ShCore; i++)
            {
                var g = Prim(PrimitiveType.Sphere, fx.root.transform, Vector3.zero, Vector3.one * .4f, shMat);
                var r = g.GetComponent<Renderer>(); r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                fx.core[i] = g.transform; fx.coreR[i] = r;
            }
            fx.smoke = new Transform[ShSmoke]; fx.smokeR = new Renderer[ShSmoke];
            for (int i = 0; i < ShSmoke; i++) { var g = Prim(PrimitiveType.Sphere, fx.root.transform, Vector3.zero, Vector3.one * .4f, shSmoke); fx.smoke[i] = g.transform; fx.smokeR[i] = g.GetComponent<Renderer>(); }
            fx.pool = Prim(PrimitiveType.Cylinder, fx.root.transform, Vector3.zero, Vector3.one, shPool).transform;
            fx.mouth = Prim(PrimitiveType.Cube, fx.root.transform, Vector3.zero, Vector3.one * .1f, shMouth).transform;
            // horns: 2 x 5 tapering blocks; eyes: two red embers
            fx.horns = new Transform[10];
            for (int i = 0; i < 10; i++) { var g = Prim(PrimitiveType.Cube, fx.root.transform, Vector3.zero, Vector3.one * .1f, shHorn); g.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On; fx.horns[i] = g.transform; }
            fx.eyeL = Prim(PrimitiveType.Cube, fx.root.transform, Vector3.zero, Vector3.one * .05f, shEye).transform;
            fx.eyeR = Prim(PrimitiveType.Cube, fx.root.transform, Vector3.zero, Vector3.one * .05f, shEye).transform;
            // grin: a crescent of 9 glowing blocks (corners curled up), shown by the "smile" action
            fx.smile = new Transform[9];
            for (int i = 0; i < 9; i++) fx.smile[i] = Prim(PrimitiveType.Cube, fx.root.transform, Vector3.zero, Vector3.one * .03f, shEye).transform;
        }

        static float ShH(int i, int k) { float x = Mathf.Sin(i * 127.1f + k * 311.7f) * 43758.5453f; return x - Mathf.Floor(x); }

        void EvalShadows(float t)
        {
            if (!shadowsBuilt) BuildShadows();
            Shader.SetGlobalFloat(ShadowTId, t);
            foreach (var fx in shadows) EvalShadow(fx, t);
        }

        void EvalShadow(ShadowFx fx, float t)
        {
            // ---- state at t: walk the events in order, each one blends from the state the previous ones left
            bool vis = false, ash = true; Vector3 anchor = Vector3.zero; bool hasAnchor = false;
            float h = 0, wrap = 0, split = 0, laugh = 0, size = 1, crack = 0, low = 0, girth = 1, smile = 0; string wrapWho = null; ShadowEv faceEv = null;
            foreach (var ev in fx.evs)
            {
                if (ev.t0 > t) break;
                float lt = t - ev.t0, k = ev.dur <= 0 ? 1f : Mathf.Clamp01(lt / ev.dur); float ks = k * k * (3 - 2 * k);
                Vector3 p;
                switch (ev.action)
                {
                    case "rise": vis = true; crack = 0; if (ShResolve(ev, out p)) { anchor = p; hasAnchor = true; } h = Mathf.Lerp(h, 1, ks); break;
                    case "show": vis = true; crack = 0; if (ShResolve(ev, out p)) { anchor = p; hasAnchor = true; } h = 1; break;
                    case "wrap": vis = true; wrapWho = ev.who ?? ev.at; wrap = Mathf.Lerp(wrap, 1, ks); break;
                    case "release": wrap = Mathf.Lerp(wrap, 0, ks); break;
                    case "split": if (lt < ev.dur) { float env = lt < .15f ? lt / .15f : lt < .35f ? 1f : 1f - (lt - .35f) / Mathf.Max(.1f, ev.dur - .35f); split = Mathf.Max(split, Mathf.Clamp01(env)); } break;
                    case "laugh": if (lt < ev.dur) { float env = Mathf.Min(Mathf.Clamp01(lt / .2f), Mathf.Clamp01((ev.dur - lt) / .3f)); laugh = Mathf.Max(laugh, env); } break;
                    case "flow": case "move": if (ShResolve(ev, out p)) { if (!hasAnchor) anchor = p; anchor = Vector3.Lerp(anchor, p, ks); hasAnchor = true; } low = Mathf.Sin(Mathf.PI * k); if (k >= 1) wrap = 0; break;
                    case "grow": size = Mathf.Lerp(size, ev.size, ks); girth = Mathf.Lerp(girth, ev.thick, ks); break;   // "thick": extra girth (fatter column / coil of smoke) without getting taller
                    case "smile": smile = Mathf.Lerp(smile, ev.size, ks); break;                                           // a glowing crescent grin under the eyes ("size": 0 removes it)
                    case "face": faceEv = (ev.at != null || ev.pos != null) ? ev : null; break;                             // "at"/"who": the head + eyes turn to that person instead of the camera; no target = camera again
                    case "sink": h = Mathf.Lerp(h, 0, ks); if (k >= 1) { vis = false; wrap = 0; } break;
                    case "crack": crack = k; ash = ev.ash; break;
                    case "hide": vis = false; h = 0; wrap = 0; crack = 0; size = 1; break;
                }
            }
            if (!vis || !hasAnchor && wrapWho == null || (crack >= 1 && !ash && t > 0)) { if (fx.root) fx.root.SetActive(false); return; }
            ShEnsure(fx); fx.root.SetActive(true);

            var gw = GlbWorld.Of(World);
            var wt = ShTrack(wrapWho);
            Vector3 feet = wt != null ? wt.ch.transform.position : anchor;
            float hs = wt != null ? wt.ch.Height / 1.75f : 1f;
            if (wt != null) anchor = Vector3.Lerp(anchor, feet, wrap);
            if (!hasAnchor) anchor = feet;
            if (gw != null) anchor.y = Mathf.Max(anchor.y, gw.GroundOffset(anchor));

            var cam = Camera.main; Vector3 camRight = cam ? cam.transform.right : Vector3.right; camRight.y = 0; camRight = camRight.sqrMagnitude > 1e-4f ? camRight.normalized : Vector3.right;
            Vector3 toCam = cam ? (cam.transform.position - anchor) : Vector3.back; toCam.y = 0; toCam = toCam.sqrMagnitude > 1e-4f ? toCam.normalized : Vector3.back;
            if (faceEv != null && ShResolve(faceEv, out var facePos)) { var fd = facePos - anchor; fd.y = 0; if (fd.sqrMagnitude > 1e-4f) toCam = fd.normalized; }   // the face points at its target (named toCam: horns / eyes / mouth all use it)

            float H = 2.3f * (1f + .35f * (size - 1f)) * h * (1f - .75f * low), R = .55f * size * girth; // grows wide more than tall (fills a room)
            float crackFall = Mathf.Clamp01((crack - .25f) / .75f); crackFall *= crackFall;
            Color black = new Color(.012f, .012f, .016f), ashC = new Color(.36f, .35f, .34f);

            for (int i = 0; i < ShCore; i++)
            {
                float u = (i + .5f) / ShCore, ph = i * 2.39996f;
                // column (or a low ink slick while flowing)
                float ang = ph + t * (.8f + .3f * (i % 3));
                float rr = R * (1f - .55f * u) * (.55f + .45f * Mathf.PerlinNoise(i * .37f, t * .7f)) * (1f + 1.2f * low);
                if (u > .82f) rr *= .55f;
                var pc = anchor + new Vector3(Mathf.Cos(ang) * rr, H * Mathf.Pow(u, .9f) + .08f * Mathf.Sin(t * 2.3f + ph), Mathf.Sin(ang) * rr);
                float sc = size * Mathf.Lerp(1f, girth, .75f) * (.36f - .18f * u + .08f * Mathf.Sin(t * 3f + ph)) * (.35f + .65f * Mathf.Clamp01(h * 1.5f));
                if (u > .82f) sc *= 1.25f * (1f + .3f * laugh * Mathf.Abs(Mathf.Sin(t * 14f + i)));
                // coiled around a person (feet -> chest), following them
                if (wrap > 0 && wt != null)
                {
                    float wa = u * 12f + t * 2.5f + ph * .3f, wr = .3f * hs * (1f + .15f * Mathf.Sin(t * 4f + ph)) * size;
                    var pw = feet + new Vector3(Mathf.Cos(wa) * wr, u * 1.45f * hs, Mathf.Sin(wa) * wr);
                    pc = Vector3.Lerp(pc, pw, wrap); sc = Mathf.Lerp(sc, sc * .72f, wrap);
                }
                // a sword cut: the two halves pull apart, then flow back together
                if (split > 0) { float side = Vector3.Dot(pc - anchor, camRight) >= 0 ? 1f : -1f; pc += camRight * side * split * .6f * size + Vector3.up * split * .08f; }
                // crack: freeze, go grey, crumble down into an ash pile
                Color col = black; var scl = Vector3.one * sc;
                if (crack > 0)
                {
                    float jit = crack < .25f ? .02f * Mathf.Sin(t * 60f + i) : 0f; pc += new Vector3(jit, 0, -jit);
                    col = Color.Lerp(black, ashC * (.8f + .4f * ShH(i, 1)), Mathf.Clamp01(crack * 2.2f));
                    float ra = size * .95f * Mathf.Sqrt(ShH(i, 2)), aa = ShH(i, 3) * 6.283f;
                    var ap = anchor + new Vector3(Mathf.Cos(aa) * ra, .03f, Mathf.Sin(aa) * ra);
                    pc = Vector3.Lerp(pc, ap, crackFall);
                    float s2 = Mathf.Lerp(sc, .2f * size, crackFall); scl = new Vector3(s2, Mathf.Lerp(sc, s2 * .3f, crackFall), s2);
                    if (!ash) scl *= 1f - Mathf.Clamp01((crack - .8f) / .2f);
                }
                fx.core[i].position = pc; fx.core[i].localScale = scl;
                fx.coreR[i].GetPropertyBlock(shMpb); shMpb.SetColor("_BaseColor", col); fx.coreR[i].SetPropertyBlock(shMpb);
            }
            // smoke: a soft see-through haze all along the body (blurs the edges), drifting up and fading
            Vector3 bottom = wrap > 0 && wt != null ? Vector3.Lerp(anchor, feet, wrap) : anchor;
            float bodyH = wrap > 0 && wt != null ? Mathf.Lerp(H, 1.45f * hs, wrap) : H;
            for (int j = 0; j < ShSmoke; j++)
            {
                float cyc = Mathf.Repeat(t * .3f + j / (float)ShSmoke * 3f, 1f), a = j * 2.39996f + t * .6f, uu = ShH(j, 5);
                float rad = (wrap > 0 && wt != null ? Mathf.Lerp(R * (1f - .5f * uu), .38f * hs * size, wrap) : R * (1f - .5f * uu)) * (.8f + .5f * cyc);
                var p = bottom + new Vector3(Mathf.Cos(a) * rad, bodyH * uu + cyc * .7f * size, Mathf.Sin(a) * rad);
                bool on = crack < .2f && h > .2f;
                fx.smoke[j].gameObject.SetActive(on);
                if (!on) continue;
                fx.smoke[j].position = p; fx.smoke[j].localScale = Vector3.one * size * Mathf.Lerp(1f, girth, .75f) * (.45f + .55f * cyc);
                fx.smokeR[j].GetPropertyBlock(shMpb); shMpb.SetColor("_BaseColor", new Color(.015f, .015f, .02f, .55f * Mathf.Sin(cyc * Mathf.PI) * Mathf.Clamp01(h))); fx.smokeR[j].SetPropertyBlock(shMpb);
            }
            // ink pool on the ground (first thing seen when it rises)
            float pr = size * (.45f + .5f * Mathf.Clamp01(h * 3f)) * (1f + .6f * low) * (1f - crack);
            fx.pool.gameObject.SetActive(false); // user 2026-11-08: no round ink disc under the shadow (it rises as smoke only)
            fx.pool.position = anchor + Vector3.up * .015f; fx.pool.localScale = new Vector3(pr * 2f, .006f, pr * 2f);
            // head: horns curling out and up, two red ember eyes (faces the camera); on a wrapped person it rises over their head
            {
                var headC = anchor + Vector3.up * H * .9f;
                var headW = wt != null ? wt.ch.HeadWorld + Vector3.up * .18f * hs : headC;
                var head = Vector3.Lerp(headC, headW, wrap > 0 && wt != null ? wrap : 0f) + toCam * .05f * size;
                bool hornsOn = h > .45f && crack < .35f;
                float hk = Mathf.Clamp01((h - .45f) / .4f) * (1f - Mathf.Clamp01(crack / .35f)) * size;
                var rightV = Vector3.Cross(Vector3.up, toCam).normalized;
                for (int side = 0; side < 2; side++)
                {
                    float sg = side == 0 ? -1f : 1f;
                    Vector3 p = head + rightV * sg * .16f * size + Vector3.up * .2f * size, dir = (rightV * sg * .95f + Vector3.up * .3f).normalized;
                    for (int s = 0; s < 5; s++)
                    {
                        var tr = fx.horns[side * 5 + s]; tr.gameObject.SetActive(hornsOn);
                        if (!hornsOn) continue;
                        float segL = .13f * hk, w = (.12f - s * .022f) * hk;
                        // bull horn: out to the side first, then curving up and a little back
                        if (s > 0) { dir = Quaternion.AngleAxis(sg * 24f, toCam) * dir; dir = (dir - toCam * .08f).normalized; }
                        var mid = p + dir * segL * .5f;
                        tr.SetPositionAndRotation(mid, Quaternion.LookRotation(toCam, dir)); tr.localScale = new Vector3(w, segL * 1.15f, w);
                        p += dir * segL;
                    }
                }
                bool eyesOn = h > .35f && crack < .2f;
                fx.eyeL.gameObject.SetActive(eyesOn); fx.eyeR.gameObject.SetActive(eyesOn);
                if (eyesOn)
                {
                    float glow = (.7f + .3f * Mathf.Sin(t * 5f)) * (1f + laugh * .5f) * size;
                    var eyeBase = head - Vector3.up * .02f * size + toCam * .32f * size;
                    fx.eyeL.SetPositionAndRotation(eyeBase - rightV * .07f * size, Quaternion.LookRotation(-toCam)); fx.eyeR.SetPositionAndRotation(eyeBase + rightV * .07f * size, Quaternion.LookRotation(-toCam));
                    fx.eyeL.localScale = fx.eyeR.localScale = new Vector3(.09f, .035f, .02f) * glow;
                }
            }
            // the grin: a crescent under the eyes, wider while it laughs (follows the head, faces its target)
            {
                bool smileOn = smile > .03f && h > .5f && crack < .2f;
                for (int i = 0; i < 9; i++) fx.smile[i].gameObject.SetActive(smileOn);
                if (smileOn)
                {
                    var headS = (wrap > .5f && wt != null) ? feet + Vector3.up * 1.25f * hs : anchor + Vector3.up * H * .9f;
                    var rightS = Vector3.Cross(Vector3.up, toCam).normalized;
                    float wide = (.15f + .05f * laugh) * size * smile, drop = .15f * size, curl = (.065f + .025f * laugh) * size * smile;
                    var centre = headS - Vector3.up * (.02f * size + drop) + toCam * .33f * size;
                    for (int i = 0; i < 9; i++)
                    {
                        float u = (i - 4) / 4f;                                   // -1 .. 1 across the mouth
                        var pos = centre + rightS * u * wide + Vector3.up * (u * u * curl - curl * .5f);
                        float slope = Mathf.Atan2(2f * u * curl / 4f, wide / 4f) * Mathf.Rad2Deg;   // each block follows the curve
                        fx.smile[i].SetPositionAndRotation(pos, Quaternion.LookRotation(-toCam, Vector3.up) * Quaternion.Euler(0, 0, -slope));
                        float tip = 1f - .45f * Mathf.Abs(u);                      // thicker in the middle, tapering to the corners
                        fx.smile[i].localScale = new Vector3(.065f * size * smile, .026f * size * (.6f + .7f * tip) * Mathf.Clamp01(smile * 1.5f) * (1f + .6f * laugh), .02f);
                    }
                }
            }
            // a faint mouth when it laughs
            bool mouthOn = laugh > .05f && crack <= 0 && smile < .05f;
            fx.mouth.gameObject.SetActive(mouthOn);
            if (mouthOn)
            {
                var head = (wrap > .5f && wt != null) ? feet + Vector3.up * 1.25f * hs : anchor + Vector3.up * H * .88f;
                head += toCam * .32f * size;
                float open = .6f + .4f * Mathf.Abs(Mathf.Sin(t * 14f));
                fx.mouth.SetPositionAndRotation(head, Quaternion.LookRotation(-toCam, Vector3.up));
                fx.mouth.localScale = new Vector3(.38f * size * laugh, .05f * size * (1f + 1.6f * laugh * open), .02f);
            }
        }
    }
}
