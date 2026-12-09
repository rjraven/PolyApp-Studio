// [char lights 2026-11-08] Film-style lighting for dark scenes: the room stays dark, the people stay readable.
// When the vault lights are low (off / dim / night / monitor / server / power_save / uv / emergency ...), every character
// near the camera gets
//   * a soft FILL from the camera side (faces + hands read), tinted toward the room colour (red in an emergency, purple
//     in the farm), and
//   * a RIM light from behind (a thin edge on hair and shoulders, separates a dark body from a dark wall), cool tint.
// Strength follows how dark it is (none at normal light). No shadows, max 4 characters (8 lights) = cheap.
// Script: "char_light": false (off) | 0..2 (strength, default 1). Per moment: {"do":"char_light","value":0.5}.
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public partial class Director
    {
        class CharRig { public Light fill, rim; }
        readonly Dictionary<Track, CharRig> charRigs = new Dictionary<Track, CharRig>();
        Camera mainCam;

        float CharLightStrength(float t)
        {
            float k = 1f;
            if (M?.raw != null && M.raw.TryGetValue("char_light", out var o)) { if (o is bool b) k = b ? 1f : 0f; else if (o is double d) k = (float)d; }
            if (M != null) foreach (var e in M.events) if (e.kind == "char_light" && e.T <= t) k = e.F("value", e.d.B("on", true) ? 1f : 0f);
            return Mathf.Clamp(k, 0f, 2f);
        }

        static Light MakeRigLight(string n)
        {
            var go = new GameObject(n); var l = go.AddComponent<Light>();
            l.type = LightType.Point; l.shadows = LightShadows.None; l.renderMode = LightRenderMode.ForcePixel; l.enabled = false;
            return l;
        }

        void EvalCharLights(float t)
        {
            var g = GlbWorld.Of(World); var cam = mainCam != null ? mainCam : Camera.main;
            float dark = 0f; Color tint = Color.white;
            if (g != null && g.LightsScripted) { dark = Mathf.Clamp01((1.05f - g.LightLevel) / .9f); tint = g.LightTint; }
            // [char_fill 2026-11-09] script option "char_fill": 0..1 = minimum darkness, so the fill/rim lights also work in worlds whose lights are not scripted (night villages)
            float cfv = -1f;
            if (M?.raw != null && M.raw.TryGetValue("char_fill", out var cfo) && cfo is double cfd) cfv = (float)cfd;
            // [full film] {"do":"char_fill","value":0.8} changes it from that moment on (0 = back to the world's own darkness)
            if (M != null) foreach (var e in M.events) if (e.kind == "char_fill" && e.T <= t) cfv = e.F("value", 0f);
            if (cfv >= 0f) dark = Mathf.Max(dark, Mathf.Clamp01(cfv));
            float k = dark * CharLightStrength(t);
            // nearest 4 visible characters get the rig
            var near = new List<(Track tr, float d, Vector3 cp)>();
            Vector3? fpos = g != null ? g.FeedPos : null;   // [monitors] the live feed camera needs lit characters too
            if (k > .01f && cam != null)
                foreach (var tr in tracks)
                {
                    if (tr.ch == null || !tr.state.visible) continue;
                    float d = Vector3.Distance(cam.transform.position, tr.ch.transform.position); Vector3 cp = cam.transform.position;
                    if (fpos.HasValue) { float d2 = Vector3.Distance(fpos.Value, tr.ch.transform.position); if (d2 < d) { d = d2; cp = fpos.Value; } }
                    if (d < 14f) near.Add((tr, d, cp));
                }
            near.Sort((a, b) => a.d.CompareTo(b.d)); int maxN = fpos.HasValue ? 7 : 4; if (near.Count > maxN) near.RemoveRange(maxN, near.Count - maxN);
            var lit = new HashSet<Track>(); foreach (var n in near) lit.Add(n.tr);
            foreach (var kv in charRigs) if (!lit.Contains(kv.Key)) { kv.Value.fill.enabled = false; kv.Value.rim.enabled = false; }
            foreach (var (tr, _, cpos) in near)
            {
                if (!charRigs.TryGetValue(tr, out var rig)) charRigs[tr] = rig = new CharRig { fill = MakeRigLight("CharFill_" + tr.def.id), rim = MakeRigLight("CharRim_" + tr.def.id) };
                var head = tr.ch.transform.position + Vector3.up * 1.45f;
                var toCam = cpos - head; toCam.y = 0; if (toCam.sqrMagnitude < 1e-4f) toCam = tr.ch.transform.forward; toCam.Normalize();
                var side = Vector3.Cross(Vector3.up, toCam);
                // fill: in front, a little to the side and above, soft
                rig.fill.enabled = true; rig.fill.transform.position = head + toCam * 1.1f + side * .45f + Vector3.up * .35f;
                rig.fill.range = 2.8f; rig.fill.intensity = 1.1f * k;
                rig.fill.color = Color.Lerp(new Color(1f, .93f, .85f), tint, .55f);
                // rim: behind and above, cooler, a bit stronger (thin edge)
                rig.rim.enabled = true; rig.rim.transform.position = head - toCam * .9f - side * .35f + Vector3.up * .55f;
                rig.rim.range = 2.2f; rig.rim.intensity = 1.6f * k;
                rig.rim.color = Color.Lerp(new Color(.7f, .85f, 1f), tint, .35f);
            }
        }
    }
}
