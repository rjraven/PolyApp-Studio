// [hit] A PUNCH / KICK THAT LANDS ON ITS REAL CONTACT FRAME (any body: block, Roblox, Noa).
//   {"t": 18, "do": "hit", "who": "corvin", "target": "garrick", "name": "jab",
//    "react": "rbx_hit", "part": "head", "sfx": "punch", "vol": 0.6, "shake": 0.6, "fx": false, "hold": false}
// The engine plays the attack ("name": any action / clip, default "jab"), then MEASURES on the real bones when the
// attacking hand (or foot, "limb": "foot") comes closest to the target part ("part": head | chest | hips | any bone,
// default head), and puts the reaction clip ("react", default the target's hit clip), the sound, the camera shake and the
// optional impact effect ("fx": true or a size) ON that frame. No hand-measured "+0.72 s" that breaks on another body or clip.
// "react": false = no reaction clip; "sfx": false = silent; "shake": 0 = no shake. "lead": seconds the reaction starts
// BEFORE contact (default 0.03: the head snaps the frame the fist arrives). Warns when the attack misses by > 25 cm.
// Measured once per load (Setup): the attacker is evaluated alone over the clip, the target in its pose at the attack start.
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public partial class Director
    {
        class HitPlan { public Ev src; public string who, target, part, limb; public float t0; public bool aimed; public List<Ev> onContact = new List<Ev>(); public Ev fx; }
        readonly List<HitPlan> hitPlans = new List<HitPlan>();

        /// <summary>Before the first build: every "hit" becomes an action + reaction / sfx / shake events (placeholder time).</summary>
        void ExpandHits(ScriptModel m, Dictionary<string, PolyCharacter> chars)
        {
            hitPlans.Clear();
            var add = new List<Ev>(); int order = 100000;
            foreach (var e in m.events)
            {
                if (e.kind != "hit") continue;
                string who = e.who, tgt = e.S("target", null) ?? e.S("at", null);
                if (who == null || tgt == null) { Warnings.Add($"{e.scriptT:0.0}s: hit needs \"who\" and \"target\""); continue; }
                var hp = new HitPlan { src = e, who = who, target = tgt, part = e.S("part", "head"), limb = e.S("limb", "hand"), t0 = e.scriptT };
                var act = new Dictionary<string, object> { { "t", e.scriptT }, { "do", "action" }, { "who", who }, { "name", e.S("name", "jab") } };
                if (e.d.Has("speed")) act["speed"] = e.d.Get("speed");
                add.Add(new Ev { scriptT = e.scriptT, kind = "action", who = who, d = act, order = order++ });
                float guess = e.scriptT + 0.45f;
                if (!(e.d.Get("react") is bool rb && !rb))
                {
                    var rc = e.S("react", null);
                    if (rc == null && chars.TryGetValue(tgt, out var tch) && tch != null) rc = tch.HasClip("rbx_hit") ? "rbx_hit" : "hit";
                    var rd = new Dictionary<string, object> { { "t", guess }, { "do", "play" }, { "who", tgt }, { "name", rc ?? "hit" } };
                    if (e.d.Has("hold")) rd["hold"] = e.d.Get("hold");
                    if (e.d.Has("react_speed")) rd["speed"] = e.d.Get("react_speed");
                    var rev = new Ev { scriptT = guess, kind = "play", who = tgt, d = rd, order = order++ }; add.Add(rev); hp.onContact.Add(rev);
                }
                if (!(e.d.Get("sfx") is bool sb && !sb))
                {
                    var sd = new Dictionary<string, object> { { "t", guess }, { "do", "sfx" }, { "name", e.S("sfx", "punch") }, { "vol", e.F("vol", 0.6f) } };
                    var sev = new Ev { scriptT = guess, kind = "sfx", d = sd, order = order++ }; add.Add(sev); hp.onContact.Add(sev);
                }
                float sh = e.F("shake", 0.5f);
                if (sh > 0f)
                {
                    var kd = new Dictionary<string, object> { { "t", guess }, { "do", "shake" }, { "dur", 0.3f }, { "amount", sh } };
                    var kev = new Ev { scriptT = guess, kind = "shake", d = kd, order = order++ }; add.Add(kev); hp.onContact.Add(kev);
                }
                var fxv = e.d.Get("fx");
                if (fxv is bool fb ? fb : fxv is double || fxv is float || fxv is long || fxv is int)
                {
                    float size = fxv is bool ? 1f : e.F("fx", 1f);
                    var fd = new Dictionary<string, object> { { "t", guess }, { "do", "hit_fx" }, { "who", tgt }, { "size", size } };
                    hp.fx = new Ev { scriptT = guess, kind = "hit_fx", who = tgt, d = fd, order = order++ }; add.Add(hp.fx); hp.onContact.Add(hp.fx);
                }
                e.kind = "hit_planned";   // read once; the generated events do the work
                hitPlans.Add(hp);
            }
            m.events.AddRange(add);
        }

        /// <summary>After the first build: find each attack's real contact frame on the bones, move the reaction events there.
        /// Returns true when something moved (the caller rebuilds).</summary>
        bool MeasureHits()
        {
            if (hitPlans.Count == 0) return false;
            bool moved = false;
            foreach (var hp in hitPlans)
            {
                if (!byId.TryGetValue(hp.who, out var A) || !byId.TryGetValue(hp.target, out var B)) { Warnings.Add($"hit: no cast member {hp.who} / {hp.target}"); continue; }
                float T0 = M.ToTime(hp.t0);
                EvalTrack(B, T0); B.ch.Apply(B.state, T0);
                var tp = PolyAppMain.PartPos(B.ch, hp.part);
                if (!tp.HasValue) { Warnings.Add($"hit: {hp.target} has no part \"{hp.part}\""); continue; }
                bool foot = hp.limb.StartsWith("f") || hp.limb.Contains("leg") || hp.limb.Contains("kick");
                string[] ends = foot ? new[] { "LeftFoot", "RightFoot" } : new[] { "lhand", "rhand" };
                // the head bone sits at the neck: aim at the face (head bone + up, a bit forward) - Roblox / block / Noa alike
                if (hp.part == "head") { var tf = B.ch.transform; tp = tp.Value + Vector3.up * hp.src.F("face_up", 0.12f) + tf.forward * 0.03f; }
                float best = float.MaxValue, bestT = T0 + 0.4f; Vector3 bestP = tp.Value; int bestSide = 1;
                for (float tt = T0; tt <= T0 + 1.6f; tt += 1f / 60f)
                {
                    EvalTrack(A, tt); A.ch.Apply(A.state, tt);
                    for (int ei = 0; ei < ends.Length; ei++)
                    {
                        var p = PolyAppMain.PartPos(A.ch, ends[ei]); if (!p.HasValue) continue;
                        float d = Vector3.Distance(p.Value, tp.Value);
                        if (d < best - 0.002f) { best = d; bestT = tt; bestP = p.Value; bestSide = ei; }
                    }
                }
                // [hit aim] the fist is steered onto the target part for the strike (the clip's arm height fits one body only):
                // a fist reach "to" the target, eased in over the last .14 s before contact and out .2 s after. "aim": false = off.
                if (!foot && !(hp.src.d.Get("aim") is bool aimB && !aimB) && best < 0.6f && !hp.aimed)
                {
                    hp.aimed = true;
                    float cT = M.ToScriptTime(bestT); string hand = bestSide == 0 ? "l" : "r";
                    var offL = new List<object> { 0.0, hp.part == "head" ? (double)hp.src.F("face_up", 0.12f) : 0.0, hp.part == "head" ? 0.03 : 0.0 };
                    foreach (var (dt, ww) in new[] { (-0.14f, 0f), (0f, 1f), (0.06f, 1f), (0.22f, 0f) })
                    {
                        var rd = new Dictionary<string, object> { { "t", cT + dt }, { "do", "reach" }, { "who", hp.who }, { "hand", hand }, { "to", hp.target },
                            { "part", hp.part }, { "off", offL }, { "grip", true }, { "gap", 0.06 }, { "curl", 1.0 }, { "w", (double)ww }, { "lean", 4.0 } };
                        M.events.Add(new Ev { scriptT = cT + dt, kind = "reach", who = hp.who, d = rd, order = 200000 + M.events.Count });
                    }
                    moved = true;
                }
                if (best > (hp.aimed ? 0.45f : 0.25f)) Warnings.Add($"{hp.t0:0.0}s: hit {hp.who} -> {hp.target}: the {(foot ? "foot" : "fist")} misses the {hp.part} by {best * 100f:0} cm (move them closer)");
                float lead = Mathf.Clamp(hp.src.F("lead", 0.03f), 0f, 0.3f);
                float sT = M.ToScriptTime(Mathf.Max(T0, bestT - lead)), sFx = M.ToScriptTime(bestT);
                foreach (var ev in hp.onContact)
                {
                    float nt = ev == hp.fx || ev.kind == "sfx" || ev.kind == "shake" ? sFx : sT;
                    if (Mathf.Abs(ev.scriptT - nt) > 1e-3f) { ev.scriptT = nt; ev.d["t"] = nt; moved = true; }
                }
                if (hp.fx != null) { hp.fx.d.Remove("who"); hp.fx.d["at"] = new List<object> { (double)tp.Value.x, (double)tp.Value.y, (double)tp.Value.z }; hp.fx.who = null; }
                hp.src.d["_contact"] = Mathf.Round(sFx * 100f) / 100f;   // shown by /debug-style reads of the script model
                HitLog.Add($"hit {hp.who} -> {hp.target} at {hp.t0:0.00}: contact {sFx:0.00} s (+{sFx - hp.t0:0.00}), closest {best * 100f:0} cm");
            }
            return moved;
        }
        public readonly List<string> HitLog = new List<string>();
    }
}
