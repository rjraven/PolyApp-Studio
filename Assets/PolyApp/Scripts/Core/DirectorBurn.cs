// [ashen] ARM BURN - flames, embers, smoke and an orange glow that follow a character's forearm. Pure in t (scrub / export safe).
//   {"t": 40, "do": "burn", "at": "corvin_b", "dur": 4, "size": 1, "ramp": 0.25, "bone": "RightLowerArm", "to": "RightHand"}
//   "at": cast id   "bone" + "to": the two bones the fire runs between (default: right forearm = elbow -> hand)
//   "dur": seconds the fire burns (it dies out over the next 0.8 s)   "size": 1 = a forearm   "ramp": seconds to flare up
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public partial class Director
    {
        class BurnEv { public float t0, dur, size, ramp; public string at, bone, to; }
        class BurnFx { public BurnEv ev; public GameObject root; public Transform[] flame, ember, smoke; public Renderer[] flameR; public Material[] mFlame; public Material mEmber, mSmoke; public Light glow; }
        readonly List<BurnFx> burns = new List<BurnFx>();
        bool burnBuilt;
        const int BuF = 46, BuE = 30, BuS = 16;

        void BuildBurns()
        {
            burnBuilt = true;
            foreach (var b in burns) if (b.root) Object.Destroy(b.root);
            burns.Clear();
            if (M == null) return;
            foreach (var e in M.events)
            {
                if (e.kind != "burn") continue;
                var ev = new BurnEv { t0 = e.T, dur = Mathf.Max(.3f, e.F("dur", 3f)), size = e.F("size", 1f), ramp = Mathf.Max(.05f, e.F("ramp", .25f)), at = e.S("at", null) ?? e.who, bone = e.S("bone", "RightLowerArm"), to = e.S("to", "RightHand") };
                burns.Add(new BurnFx { ev = ev });
            }
        }

        void BuEnsure(BurnFx fx)
        {
            if (fx.root) return;
            fx.mFlame = new[] {
                WorldKit.Lit(Color.black, .2f, 0, null, new Color(1f, .85f, .35f) * 2.4f),   // hot core
                WorldKit.Lit(Color.black, .2f, 0, null, new Color(1f, .42f, .08f) * 2.1f),   // orange body
                WorldKit.Lit(Color.black, .2f, 0, null, new Color(.75f, .12f, .03f) * 1.6f) }; // red tip
            fx.mEmber = WorldKit.Lit(Color.black, .2f, 0, null, new Color(1f, .7f, .2f) * 2.6f);
            fx.mSmoke = WorldKit.Lit(new Color(.045f, .04f, .04f), .1f, 0, null, new Color(.02f, .012f, .01f));
            foreach (var m in fx.mFlame) m.renderQueue = 3600; fx.mEmber.renderQueue = 3600;
            fx.root = new GameObject("PolyBurn");
            fx.flame = new Transform[BuF]; fx.flameR = new Renderer[BuF]; fx.ember = new Transform[BuE]; fx.smoke = new Transform[BuS];
            for (int i = 0; i < BuF; i++) { var g = Prim(PrimitiveType.Cube, fx.root.transform, Vector3.zero, Vector3.one * .08f, fx.mFlame[1]); fx.flame[i] = g.transform; fx.flameR[i] = g.GetComponent<Renderer>(); }
            for (int i = 0; i < BuE; i++) fx.ember[i] = Prim(PrimitiveType.Cube, fx.root.transform, Vector3.zero, Vector3.one * .03f, fx.mEmber).transform;
            for (int i = 0; i < BuS; i++) fx.smoke[i] = Prim(PrimitiveType.Cube, fx.root.transform, Vector3.zero, Vector3.one * .1f, fx.mSmoke).transform;
            var lg = new GameObject("BurnGlow"); lg.transform.SetParent(fx.root.transform, false);
            fx.glow = lg.AddComponent<Light>(); fx.glow.type = LightType.Point; fx.glow.color = new Color(1f, .46f, .14f); fx.glow.shadows = LightShadows.None; fx.glow.range = 3.5f; fx.glow.intensity = 0f;
        }

        void EvalBurns(float t)
        {
            if (!burnBuilt) BuildBurns();
            foreach (var fx in burns) EvalBurn(fx, t);
        }

        void EvalBurn(BurnFx fx, float t)
        {
            var ev = fx.ev; float lt = t - ev.t0;
            if (lt < 0 || lt > ev.dur + .9f) { if (fx.root) fx.root.SetActive(false); return; }
            var tr = ShTrack(ev.at);
            if (tr == null || tr.ch == null || !tr.state.visible) { if (fx.root) fx.root.SetActive(false); return; }
            Transform a = tr.ch.Bone(ev.bone) ?? FindDeep(tr.ch.transform, ev.bone), b = tr.ch.Bone(ev.to) ?? FindDeep(tr.ch.transform, ev.to);
            if (a == null || b == null) { Warnings.Add("[burn] bones not found: " + ev.bone + " / " + ev.to); if (fx.root) fx.root.SetActive(false); return; }
            BuEnsure(fx); fx.root.SetActive(true);
            float env = Mathf.Clamp01(lt / ev.ramp) * Mathf.Clamp01((ev.dur + .9f - lt) / .9f);
            float flare = Mathf.Exp(-lt * 4f);                          // the first instant is much brighter
            Vector3 pa = a.position, pb = b.position; float sz = ev.size;
            Vector3 arm = pb - pa; float armLen = Mathf.Max(.15f, arm.magnitude);
            sz *= armLen / .3f * .9f;
            var cam = mainCam != null ? mainCam : Camera.main; Quaternion face = cam != null ? Quaternion.LookRotation(cam.transform.forward, Vector3.up) : Quaternion.identity;
            // flames: lick up off the whole forearm, hot at the root, red at the tip
            for (int j = 0; j < BuF; j++)
            {
                float period = .45f + .5f * ShH(j, 1), ph = Mathf.Repeat(lt / period + ShH(j, 2), 1f);
                float u = ShH(j, 3);
                Vector3 side = new Vector3(ShH(j, 4) - .5f, 0, ShH(j, 5) - .5f) * .14f * sz;
                float rise = ph * (.3f + .32f * ShH(j, 6)) * sz;
                Vector3 pos = Vector3.Lerp(pa, pb, u) + side + Vector3.up * (.02f + rise) + new Vector3(Mathf.Sin(lt * 9f + j) * .03f, 0, Mathf.Cos(lt * 7f + j * 1.7f) * .03f) * sz * ph;
                float s = (.07f + .08f * ShH(j, 7)) * sz * Mathf.Pow(1f - ph, .8f) * env * (1f + .6f * flare);
                fx.flame[j].gameObject.SetActive(s > .004f);
                fx.flameR[j].sharedMaterial = fx.mFlame[ph < .28f ? 0 : ph < .62f ? 1 : 2];
                fx.flame[j].SetPositionAndRotation(pos, face * Quaternion.Euler(0, 0, ShH(j, 8) * 90f + lt * 40f * (ShH(j, 9) - .5f)));
                fx.flame[j].localScale = new Vector3(s * .8f, s * 1.5f, s * .8f);
            }
            // embers: tiny sparks thrown up and sideways
            for (int j = 0; j < BuE; j++)
            {
                float life = .8f + 1.1f * ShH(j, 11), ph = Mathf.Repeat(lt / life + ShH(j, 12), 1f);
                Vector3 drift = new Vector3(ShH(j, 13) - .5f, 0, ShH(j, 14) - .5f) * .9f * sz;
                Vector3 pos = Vector3.Lerp(pa, pb, ShH(j, 15)) + Vector3.up * (ph * (.5f + .9f * ShH(j, 16)) * sz) + drift * ph + new Vector3(Mathf.Sin(lt * 6f + j * 2f) * .04f, 0, 0) * ph;
                float s = .03f * sz * (1f - ph) * env * (.6f + ShH(j, 17));
                fx.ember[j].gameObject.SetActive(s > .003f);
                fx.ember[j].SetPositionAndRotation(pos, face * Quaternion.Euler(0, 0, ShH(j, 18) * 90f)); fx.ember[j].localScale = new Vector3(s * 1.6f, s, s);
            }
            // smoke: dark puffs drifting up, growing
            for (int j = 0; j < BuS; j++)
            {
                float life = 1.4f + 1.2f * ShH(j, 21), ph = Mathf.Repeat(lt / life + ShH(j, 22), 1f);
                Vector3 pos = Vector3.Lerp(pa, pb, ShH(j, 23)) + Vector3.up * (.12f + ph * (.7f + .5f * ShH(j, 24)) * sz) + new Vector3(Mathf.Sin(lt * 1.7f + j) * .1f, 0, Mathf.Cos(lt * 1.3f + j * 2f) * .1f) * ph * sz;
                float s = (.07f + .18f * ph) * sz * (1f - ph * ph) * env;
                fx.smoke[j].gameObject.SetActive(s > .01f);
                fx.smoke[j].SetPositionAndRotation(pos, Quaternion.Euler(ShH(j, 25) * 90f, ShH(j, 26) * 90f + lt * 30f, ShH(j, 27) * 90f)); fx.smoke[j].localScale = Vector3.one * s;
            }
            // glow on the walls / face
            fx.glow.transform.position = (pa + pb) * .5f + Vector3.up * .12f;
            fx.glow.range = 3.8f * Mathf.Max(.6f, ev.size);
            fx.glow.intensity = env * (3.2f + 1.0f * Mathf.Sin(lt * 23f) + .8f * Mathf.Sin(lt * 37f + 1f) + 9f * flare);
        }
    }
}
