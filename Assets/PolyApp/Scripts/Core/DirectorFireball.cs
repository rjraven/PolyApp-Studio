// [fireball] FIREBALL - a ball of fire charges in a hand, flies to a target and bursts. Pure in t (scrub / export safe).
//   {"t": 5, "do": "fireball", "who": "corvin", "hand": "r", "at": "garrick" | "square" | [x, y, z], "charge": 0.6, "fly": 0.45,
//    "size": 1, "y": 1.2, "color": "#ff7a1a"}
//   t .. t+charge: the ball grows in the palm (follows the hand)      t+charge: released, flies "fly" seconds (straight, a little arc)
//   t+charge+fly: hits = burst of flame + embers + a flash of light (0.9 s)
//   "at": cast id (hits the chest), place, or a world point [x, y, z] (exact)   "y": height above a place's ground (default 1.2)
//   "arc": metres of lift in the middle of the flight (default 0.15)   "miss": [x, y, z] extra offset of the end point (a deliberate miss)
//   Times for a script: the ball LEAVES the hand at t + charge and HITS at t + charge + fly - put the throw clip's release frame and the
//   target's reaction ("hit" clip, shadow "split") on those two times.
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public partial class Director
    {
        // [impact] OPT-IN "impact": 0..3 (default 0 = the fireball as before). 1 = a hit you feel: sparks are pulled into the palm
        // while it charges (anticipation), the burst reaches ~2.6x further and lasts longer, a flat deep-orange ring runs out
        // along the ground (shockwave), the flash lights the place 2.2x brighter, the screen gets a warm tint for 0.22 s
        // (SceneStage, peak 0.16 per impact step) and the camera shakes + kicks on the hit frame (CameraRig). All on t + charge + fly.
        class FireballEv { public float t0, charge, fly, size, y, arc, impact; public string who, at; public bool left; public Vector3? pos; public Vector3 miss; public Color col; }
        class FireballFx { public FireballEv ev; public GameObject root; public Transform[] core, flame, trail, burst, ember, ring; public Renderer[] flameR; public Material[] mFlame, mRing; public Material mCore, mEmber; public Light glow; }
        readonly List<FireballFx> fireballs = new List<FireballFx>();
        bool fireballBuilt;
        const int FbCore = 3, FbFlame = 22, FbTrail = 14, FbBurst = 36, FbEmber = 26, FbRing = 30;

        void BuildFireballs()
        {
            fireballBuilt = true;
            foreach (var f in fireballs) if (f.root) Object.Destroy(f.root);
            fireballs.Clear();
            if (M == null) return;
            foreach (var e in M.events)
            {
                if (e.kind != "fireball") continue;
                var ev = new FireballEv { t0 = e.T, who = e.who, left = (e.S("hand", "r") ?? "r").ToLowerInvariant().StartsWith("l"),
                    charge = Mathf.Max(0f, e.F("charge", .6f)), fly = Mathf.Max(.1f, e.F("fly", .45f)), size = Mathf.Max(.2f, e.F("size", 1f)),
                    y = e.F("y", 1.2f), arc = e.F("arc", .15f), impact = Mathf.Clamp(e.F("impact", 0f), 0f, 3f), col = new Color(1f, .48f, .1f), miss = JsonExt.Vec(e.d.Get("miss")) ?? Vector3.zero };
                var cs = e.S("color", null); if (!string.IsNullOrEmpty(cs) && ColorUtility.TryParseHtmlString(cs, out var cc)) ev.col = cc;
                object at = e.d.Get("at") ?? e.d.Get("to");
                if (JsonExt.Vec(at) is Vector3 p) ev.pos = p; else ev.at = at as string;
                fireballs.Add(new FireballFx { ev = ev });
            }
        }

        void FbEnsure(FireballFx fx)
        {
            if (fx.root) return;
            var c = fx.ev.col;
            fx.mCore = WorldKit.Lit(Color.black, .2f, 0, null, Color.Lerp(c, new Color(1f, .95f, .7f), .65f) * 3f);
            fx.mFlame = new[] {
                WorldKit.Lit(Color.black, .2f, 0, null, Color.Lerp(c, new Color(1f, .9f, .4f), .5f) * 2.4f),
                WorldKit.Lit(Color.black, .2f, 0, null, c * 2.1f),
                WorldKit.Lit(Color.black, .2f, 0, null, new Color(c.r * .75f, c.g * .25f, c.b * .3f) * 1.6f) };
            fx.mEmber = WorldKit.Lit(Color.black, .2f, 0, null, Color.Lerp(c, Color.white, .3f) * 2.6f);
            fx.mCore.renderQueue = 3600; foreach (var m in fx.mFlame) m.renderQueue = 3600; fx.mEmber.renderQueue = 3600;
            fx.root = new GameObject("PolyFireball");
            fx.core = new Transform[FbCore]; fx.flame = new Transform[FbFlame]; fx.flameR = new Renderer[FbFlame];
            fx.trail = new Transform[FbTrail]; fx.burst = new Transform[FbBurst]; fx.ember = new Transform[FbEmber];
            for (int i = 0; i < FbCore; i++) fx.core[i] = Prim(PrimitiveType.Sphere, fx.root.transform, Vector3.zero, Vector3.one * .1f, fx.mCore).transform;
            for (int i = 0; i < FbFlame; i++) { var g = Prim(PrimitiveType.Cube, fx.root.transform, Vector3.zero, Vector3.one * .06f, fx.mFlame[1]); fx.flame[i] = g.transform; fx.flameR[i] = g.GetComponent<Renderer>(); }
            for (int i = 0; i < FbTrail; i++) fx.trail[i] = Prim(PrimitiveType.Cube, fx.root.transform, Vector3.zero, Vector3.one * .05f, fx.mFlame[i % 3]).transform;
            // [impact] a bigger burst keeps only 1 pale cube in 4 (orange + ember red carry it), so it does not read as white blocks
            for (int i = 0; i < FbBurst; i++) fx.burst[i] = Prim(PrimitiveType.Cube, fx.root.transform, Vector3.zero, Vector3.one * .08f, fx.ev.impact > 0f ? fx.mFlame[i % 4 == 0 ? 0 : 1 + i % 2] : fx.mFlame[i % 3]).transform;
            for (int i = 0; i < FbEmber; i++) fx.ember[i] = Prim(PrimitiveType.Cube, fx.root.transform, Vector3.zero, Vector3.one * .03f, fx.mEmber).transform;
            if (fx.ev.impact > 0f)
            {
                // the ground ring is deep orange / ember red with a low glow, so bloom does not turn it pale
                fx.mRing = new[] {
                    WorldKit.Lit(Color.black, .2f, 0, null, new Color(1f, .36f, .05f) * 1.5f),
                    WorldKit.Lit(Color.black, .2f, 0, null, new Color(.9f, .2f, .04f) * 1.25f) };
                foreach (var m in fx.mRing) m.renderQueue = 3600;
                fx.ring = new Transform[FbRing];
                for (int i = 0; i < FbRing; i++) fx.ring[i] = Prim(PrimitiveType.Cube, fx.root.transform, Vector3.zero, Vector3.one * .1f, fx.mRing[i % 2]).transform;
            }
            var lg = new GameObject("FireballGlow"); lg.transform.SetParent(fx.root.transform, false);
            fx.glow = lg.AddComponent<Light>(); fx.glow.type = LightType.Point; fx.glow.color = new Color(1f, .5f, .18f); fx.glow.shadows = LightShadows.None; fx.glow.range = 4f; fx.glow.intensity = 0f;
        }

        void EvalFireballs(float t)
        {
            if (!fireballBuilt) BuildFireballs();
            foreach (var fx in fireballs) EvalFireball(fx, t);
        }

        /// <summary>Palm of the caster (hand bone pushed 6 cm along the forearm, like /touch rhand on block characters).</summary>
        static bool FbPalm(PolyCharacter ch, bool left, out Vector3 p)
        {
            p = default;
            var hand = ch.Bone(left ? "LeftHand" : "RightHand"); if (hand == null) return false;
            var along = hand.parent ? hand.position - hand.parent.position : Vector3.zero;
            p = hand.position + (along.sqrMagnitude > 1e-6f ? along.normalized * .07f * ch.Height / 1.75f : Vector3.zero);
            return true;
        }

        /// <summary>Where the ball ends (world): a point as given, a cast member's chest, or a place + "y". Public for /fireball checks.</summary>
        bool FbTarget(FireballEv ev, out Vector3 p)
        {
            p = default;
            if (ev.pos is Vector3 v) { p = v + ev.miss; return true; }
            var tr = ShTrack(ev.at);
            if (tr != null) { var ch = tr.ch.Bone("UpperChest") ?? tr.ch.Bone("Chest"); p = (ch != null ? ch.position : tr.ch.transform.position + Vector3.up * ev.y) + ev.miss; return true; }
            if (World != null && ev.at != null && World.TryGetLandmark(ev.at, out p, out _)) { p += Vector3.up * ev.y + ev.miss; return true; }
            return false;
        }

        /// <summary>[fireball] for measuring: the ball centre at t (null = no ball in the air / in a hand) and the burst point.</summary>
        public List<Dictionary<string, object>> FireballState(float t)
        {
            if (!fireballBuilt) BuildFireballs();
            var l = new List<Dictionary<string, object>>();
            foreach (var fx in fireballs)
            {
                var ev = fx.ev; var d = new Dictionary<string, object> { { "who", ev.who }, { "t0", ev.t0 }, { "release", ev.t0 + ev.charge }, { "hit", ev.t0 + ev.charge + ev.fly } };
                if (FbTarget(ev, out var tp)) d["target"] = new List<object> { tp.x, tp.y, tp.z };
                if (FbBall(ev, t, out var bp, out var phase)) { d["ball"] = new List<object> { bp.x, bp.y, bp.z }; d["phase"] = phase; } else d["phase"] = "off";
                l.Add(d);
            }
            return l;
        }

        bool FbBall(FireballEv ev, float t, out Vector3 ball, out string phase)
        {
            ball = default; phase = "off";
            float lt = t - ev.t0; if (lt < 0) return false;
            var tr = ShTrack(ev.who); if (tr == null || tr.ch == null || !FbPalm(tr.ch, ev.left, out var palm)) return false;
            if (lt < ev.charge) { ball = palm; phase = "charge"; return true; }
            float k = (lt - ev.charge) / ev.fly; if (k >= 1f) { if (FbTarget(ev, out ball)) { phase = "burst"; return lt < ev.charge + ev.fly + .9f * (1f + .7f * ev.impact); } return false; }
            if (!FbTarget(ev, out var tp)) return false;
            // start = the palm where the hand IS now, so the ball leaves the hand and does not jump; it is weighted to the target fast
            ball = Vector3.Lerp(palm, tp, k) + Vector3.up * ev.arc * 4f * k * (1f - k); phase = "fly"; return true;
        }

        void EvalFireball(FireballFx fx, float t)
        {
            var ev = fx.ev; float lt = t - ev.t0;
            if (!FbBall(ev, t, out var ball, out var phase)) { if (fx.root) fx.root.SetActive(false); return; }
            FbEnsure(fx); fx.root.SetActive(true);
            float sz = ev.size;
            var cam = mainCam != null ? mainCam : Camera.main; Quaternion face = cam != null ? Quaternion.LookRotation(cam.transform.forward, Vector3.up) : Quaternion.identity;
            bool air = phase == "charge" || phase == "fly", burst = phase == "burst";
            float grow = phase == "charge" ? Mathf.SmoothStep(.15f, 1f, Mathf.Clamp01(lt / Mathf.Max(.05f, ev.charge))) : 1f;
            float r = .11f * sz * grow;   // ball radius (m)
            // core: three nested glowing spheres, flickering
            for (int i = 0; i < FbCore; i++)
            {
                fx.core[i].gameObject.SetActive(air);
                if (!air) continue;
                float s = r * (1.6f - .35f * i) * (1f + .08f * Mathf.Sin(lt * 31f + i * 2f));
                fx.core[i].position = ball; fx.core[i].localScale = Vector3.one * s;
            }
            // flames licking off the ball (world up, like the arm burn)
            for (int j = 0; j < FbFlame; j++)
            {
                float period = .25f + .3f * ShH(j, 31), ph = Mathf.Repeat(lt / period + ShH(j, 32), 1f);
                var dir = new Vector3(ShH(j, 33) - .5f, ShH(j, 34) * .6f, ShH(j, 35) - .5f).normalized;
                Vector3 pos = ball + dir * r * .8f + Vector3.up * ph * .22f * sz * grow;
                float s = (.06f + .06f * ShH(j, 36)) * sz * grow * Mathf.Pow(1f - ph, .8f);
                bool on = air && s > .004f;
                fx.flame[j].gameObject.SetActive(on); if (!on) continue;
                fx.flameR[j].sharedMaterial = fx.mFlame[ph < .3f ? 0 : ph < .65f ? 1 : 2];
                fx.flame[j].SetPositionAndRotation(pos, face * Quaternion.Euler(0, 0, ShH(j, 37) * 90f + lt * 60f));
                fx.flame[j].localScale = new Vector3(s * .8f, s * 1.5f, s * .8f);
            }
            // trail: only in flight, along the line back toward the palm
            bool flying = phase == "fly";
            var trc = ShTrack(ev.who); Vector3 palmNow = ball; if (trc != null) FbPalm(trc.ch, ev.left, out palmNow);
            Vector3 back = (palmNow - ball); float bl = back.magnitude; back = bl > 1e-4f ? back / bl : Vector3.zero;
            for (int j = 0; j < FbTrail; j++)
            {
                float u = (j + 1f) / FbTrail; bool on = flying;
                if (ev.impact > 0f && phase == "charge")   // [impact] anticipation: sparks pulled into the palm, faster as it fills
                {
                    float per = Mathf.Lerp(.5f, .22f, grow), cph = Mathf.Repeat(lt / per + ShH(j, 44), 1f);
                    var cdir = new Vector3(ShH(j, 45) - .5f, ShH(j, 46) - .3f, ShH(j, 47) - .5f).normalized;
                    float cs = .035f * sz * (.4f + cph) * Mathf.Min(1f, ev.impact);
                    fx.trail[j].gameObject.SetActive(true);
                    fx.trail[j].SetPositionAndRotation(ball + cdir * (1f - cph) * (.55f + .25f * ev.impact) * sz, face * Quaternion.Euler(0, 0, j * 37f + lt * 200f));
                    fx.trail[j].localScale = new Vector3(cs, cs * 2.2f, cs);
                    continue;
                }
                fx.trail[j].gameObject.SetActive(on); if (!on) continue;
                float s = .09f * sz * (1f - u) * (.7f + .3f * Mathf.Sin(lt * 40f + j));
                fx.trail[j].SetPositionAndRotation(ball + back * Mathf.Min(bl, .9f * sz) * u + new Vector3(ShH(j, 41) - .5f, ShH(j, 42) - .5f, ShH(j, 43) - .5f) * .05f * sz, face * Quaternion.Euler(0, 0, j * 37f));
                fx.trail[j].localScale = Vector3.one * s;
            }
            // burst at the target
            float bt = lt - ev.charge - ev.fly; // >= 0 in the burst
            float ik = ev.impact, iReach = 1f + 1.6f * ik, iLong = 1f + .6f * ik;   // [impact] 0 = as before
            for (int j = 0; j < FbBurst; j++)
            {
                float kk = bt / ((.45f + .35f * ShH(j, 51)) * iLong); bool on = burst && kk >= 0f && kk < 1f;
                fx.burst[j].gameObject.SetActive(on); if (!on) continue;
                var dir = new Vector3(ShH(j, 52) - .5f, ShH(j, 53) - .35f, ShH(j, 54) - .5f).normalized;
                float e1 = 1f - (1f - kk) * (1f - kk);
                Vector3 pos = ball + dir * e1 * (.35f + .45f * ShH(j, 55)) * sz * iReach + Vector3.up * kk * .25f * sz * iReach;
                float s = (.09f + .1f * ShH(j, 56)) * sz * (1f - kk) * (1f + .5f * ik);
                fx.burst[j].SetPositionAndRotation(pos, face * Quaternion.Euler(0, 0, ShH(j, 57) * 90f)); fx.burst[j].localScale = new Vector3(s, s * 1.3f, s);
            }
            for (int j = 0; j < FbEmber; j++)
            {
                float kk = bt / ((.7f + .4f * ShH(j, 61)) * iLong); bool on = burst && kk >= 0f && kk < 1f;
                fx.ember[j].gameObject.SetActive(on); if (!on) continue;
                var dir = new Vector3(ShH(j, 62) - .5f, ShH(j, 63) * .8f, ShH(j, 64) - .5f).normalized;
                Vector3 pos = ball + dir * kk * (.6f + .8f * ShH(j, 65)) * sz * (1f + 1.2f * ik) - Vector3.up * .6f * kk * kk * iLong;
                float s = .03f * sz * (1f - kk) * (1f + .6f * ik);
                fx.ember[j].SetPositionAndRotation(pos, face); fx.ember[j].localScale = new Vector3(s * 1.6f, s, s);
            }
            // light: warm glow on the hand while charging, follows the ball, a bright flash at the hit
            // [impact] shockwave: a ring of fire that runs out along the ground from under the hit and dies
            if (fx.ring != null)
            {
                float rk = bt / (.55f * iLong); bool ron = burst && rk >= 0f && rk < 1f;
                float gy = ball.y - 1.15f; var gtr = ShTrack(ev.at); if (gtr != null && gtr.ch != null) gy = gtr.ch.transform.position.y; else if (ev.pos == null) gy = ball.y - ev.y;
                float re = 1f - (1f - rk) * (1f - rk) * (1f - rk), rad = (.3f + 2.6f * ik * re) * Mathf.Max(.6f, sz);
                for (int j = 0; j < FbRing; j++)
                {
                    fx.ring[j].gameObject.SetActive(ron); if (!ron) continue;
                    float ang = (j + ShH(j, 71) * .6f) / FbRing * Mathf.PI * 2f, rr = rad * (.92f + .16f * ShH(j, 72));
                    // flat slabs lying on the ground (3-9 cm high, wider than tall), not standing blocks
                    float hgt = (.025f + .045f * ShH(j, 73)) * sz * (1f - rk) * (1f + .3f * ik);
                    fx.ring[j].SetPositionAndRotation(new Vector3(ball.x + Mathf.Sin(ang) * rr, gy + hgt * .5f + .02f, ball.z + Mathf.Cos(ang) * rr), Quaternion.Euler(0, ang * Mathf.Rad2Deg, 0));
                    fx.ring[j].localScale = new Vector3(.36f * sz * (1f - rk * .5f), hgt, .18f * sz * (1f - rk * .5f));
                }
            }
            // light: warm glow on the hand while charging, follows the ball, a bright flash at the hit
            fx.glow.transform.position = ball;
            float flash = burst ? Mathf.Exp(-bt * (ik > 0f ? 3.5f : 5f)) : 0f;
            fx.glow.range = (burst ? 6f * (1f + .7f * ik) : 3.5f) * Mathf.Max(.6f, sz);
            fx.glow.intensity = air ? (2.2f + .6f * Mathf.Sin(lt * 23f)) * grow * 1.6f : 16f * (1f + 1.2f * ik) * flash;
        }
    }
}
