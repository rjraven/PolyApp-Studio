// [anime look 2026-11-20] "3D that reads as 2D" (the Guilty Gear recipe) for characters shaded by PolyApp/CharacterSoft.
// OPT-IN. Script root:  "anime": true      or  "anime": { "outline": 1, "shade": [r, g, b], "threshold": 0.05, "light": "camera" | "scene" }
// Per cast member:      "anime": true / false / { ... }   (wins over the root). Without it nothing changes.
//   * two flat tones with a hard edge, no shadows received on the body (the ground shadow stays)
//   * inverted-hull outline ("outline" = width x, 0 = none)
//   * key light from the camera side (upper left of the picture) instead of the scene sun, so a face is never fully in
//     shade; "light": "scene" keeps the scene sun
// Held poses (anime "on twos") are the look slider that already exists: "filter": { "twos": 1 }  (1 = twos, 2 = threes).
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public partial class Director
    {
        bool animeAny, animeSceneLight;
        static readonly int AnimeLightId = Shader.PropertyToID("_PolyAnimeLight");

        static bool AnimeOpt(Dictionary<string, object> raw, ref bool on, ref Dictionary<string, object> opt)
        {
            if (raw == null || !raw.TryGetValue("anime", out var o) || o == null) return false;
            if (o is bool b) on = b;
            else if (o is Dictionary<string, object> d) { opt = d; on = d.B("on", true); }
            else if (o is double x) on = x > 0.5;
            return true;
        }

        /// <summary>Switch the anime look on / off on one cast member's materials (called for everyone at Setup, so a script without it resets them).</summary>
        void ApplyAnime(Track tr)
        {
            bool on = false; Dictionary<string, object> opt = null;
            AnimeOpt(M?.raw, ref on, ref opt);
            if (opt != null && opt.S("light", "camera") == "scene") animeSceneLight = true;
            AnimeOpt(tr.def.raw, ref on, ref opt);
            if (tr.ch == null || tr.ch.Renderers == null) return;
            float lineK = opt != null ? Mathf.Clamp(opt.F("outline", 1f), 0f, 4f) : 1f;
            float thr = opt != null ? opt.F("threshold", 0.05f) : 0.05f;
            var sc = opt != null ? JsonExt.Floats(opt.Get("shade")) : null;
            Color shade = sc != null && sc.Length >= 3 ? new Color(sc[0], sc[1], sc[2], 1f) : new Color(0.70f, 0.62f, 0.80f, 1f);
            foreach (var r in tr.ch.Renderers)
            {
                if (r == null) continue;
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null || m.shader == null) continue;
                    // VRoid dolls (PolyApp/CharacterToon): camera-side light + deeper shade + a shader outline on body / hair /
                    // clothes. Their own ink shells, the face and the see-through eye layers get no extra outline.
                    if (m.shader.name == "PolyApp/CharacterToon")
                    {
                        string mn = m.name ?? "";
                        bool ink = mn.IndexOf("Ink", System.StringComparison.Ordinal) >= 0;
                        bool vface = mn.IndexOf("Face", System.StringComparison.Ordinal) >= 0;
                        bool blend = m.renderQueue >= 3000;
                        m.SetFloat("_Anime", on ? 1f : 0f);
                        m.SetColor("_AnimeShade", ink || vface ? Color.white : (sc != null ? shade : new Color(0.80f, 0.72f, 0.88f, 1f)));
                        m.SetFloat("_AnimeShiftK", ink || vface ? 1f : 0.35f);
                        bool line = on && lineK > 0f && !ink && !vface && !blend;
                        m.SetFloat("_Outline", line ? 0.005f * lineK : 0f);
                        m.SetShaderPassEnabled("SRPDefaultUnlit", line);
                        // [anime soft 2026-11-26] OPT-IN keys of the "anime" object for the HQ dolls (owner: "anime shaders, not so
                        // bright, just minimal and smooth"): "soft" 0..1 widens the cel edge into a smooth gradient, "rim" / "spec" /
                        // "receive" / "deep" scale the rim light, the hair ring, the body shadows and the core shadow (1 = as
                        // modelled). Every key left out - or no anime at all - puts the model's own value back.
                        AnimeHQ(m, "_HQSoft", on && opt != null && opt.Has("soft") ? (float?)Mathf.Lerp(1f, 6f, Mathf.Clamp01(opt.F("soft", 0f))) : null);
                        AnimeHQ(m, "_HQRim", on && opt != null && opt.Has("rim") ? (float?)Mathf.Clamp01(opt.F("rim", 1f)) : null);
                        AnimeHQ(m, "_HQSpec", on && opt != null && opt.Has("spec") ? (float?)Mathf.Clamp01(opt.F("spec", 1f)) : null);
                        AnimeHQ(m, "_HQReceive", on && opt != null && opt.Has("receive") ? (float?)Mathf.Clamp01(opt.F("receive", 1f)) : null);
                        AnimeHQ(m, "_HQDeep", on && opt != null && opt.Has("deep") ? (float?)Mathf.Clamp01(opt.F("deep", 1f)) : null, true);
                        continue;
                    }
                    if (m.shader.name != "PolyApp/CharacterSoft") continue;
                    bool face = m.name != null && m.name.IndexOf("face", System.StringComparison.OrdinalIgnoreCase) >= 0;
                    m.SetFloat("_Anime", on ? 1f : 0f);
                    m.SetColor("_AnimeShade", shade);
                    m.SetFloat("_AnimeThresh", thr);
                    m.SetFloat("_AnimeShift", face ? 0.22f : 0f);          // a face keeps more light (no patchy nose / cheek shade)
                    m.SetFloat("_Outline", on ? (face ? 0.0035f : 0.006f) * lineK : 0f);
                    m.SetShaderPassEnabled("SRPDefaultUnlit", on && lineK > 0f);
                }
            }
            if (on) animeAny = true;
        }

        // [anime soft] each material's own value, remembered the first time a key touches it, so a script without the key resets it
        static readonly Dictionary<(Material, string), float> animeHQBase = new Dictionary<(Material, string), float>();
        /// <summary>k = null: the model's own value back. Otherwise the own value x k ("deep": k = how much of the core shadow's
        /// darkening is kept: own 0.86 with k 0.5 -> 0.93).</summary>
        static void AnimeHQ(Material m, string prop, float? k, bool towardOne = false)
        {
            if (!m.HasProperty(prop)) return;
            var key = (m, prop);
            if (!animeHQBase.TryGetValue(key, out float b)) { if (k == null) return; b = m.GetFloat(prop); animeHQBase[key] = b; }
            float v = k == null ? b : towardOne ? 1f - (1f - b) * k.Value : b * k.Value;
            m.SetFloat(prop, v);
        }

        /// <summary>The anime key light of this frame: from the camera side, upper left of the picture (pure in the camera pose).</summary>
        void EvalAnime()
        {
            Vector4 v = Vector4.zero;
            var cam = Rig != null && Rig.Cam != null ? Rig.Cam : mainCam;
            if (animeAny && !animeSceneLight && cam != null)
            {
                Vector3 f = cam.transform.forward; f.y = 0f;
                if (f.sqrMagnitude < 1e-4f) { f = cam.transform.up; f.y = 0f; }
                f.Normalize();
                Vector3 right = Vector3.Cross(Vector3.up, f);
                Vector3 L = (-f * 0.5f - right * 0.62f + Vector3.up * 0.6f).normalized;
                v = new Vector4(L.x, L.y, L.z, 1f);
            }
            Shader.SetGlobalVector(AnimeLightId, v);
        }
    }
}
