// Looks = named designs of every filter value (colour grade, glow, lens, textures, VHS, camera) + ONE master strength.
// strength 0 = neutral (clean, ungraded image), 1 = the look's full design, up to 1.5 = stronger. Every value scales from
// its neutral value to the design value (LookParams.Scale), two looks blend value by value (LookParams.Blend), so
// timeline filter changes with "dur" cross-fade smoothly. URP Volume components do the grade / bloom / grain / vignette;
// the full-screen pass (Shaders/PolyVHS.shader) does VHS + the procedural textures (dust, paper, halftone, leaks, ...).
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace PolyApp
{
    public class LookInfo
    {
        public string name, label, desc; public Color a, b;
    }

    public static class Looks
    {
        /// <summary>The look grid (order = UI order). "vhs" and "soft" are kept for older scripts.</summary>
        public static readonly LookInfo[] Catalog =
        {
            L("cinematic", "Cinematic", "Soft film contrast, warm, light grain", "#3a4a5a", "#d9a46a"),
            L("clean", "Clean", "Neutral, true colours, no grain", "#e8eef4", "#9fb6c8"),
            L("soft", "Soft focus", "Shallow focus on the face, motion blur, glow", "#c9b8a8", "#f2e6da"),
            L("dreamy", "Dreamy", "Lifted pastel shadows, big soft glow", "#e9c9e0", "#fff1e6"),
            L("noir", "Noir", "Hard black & white, deep vignette", "#111111", "#d8d8d8"),
            L("film_35mm", "35 mm film", "Kodak-like grade, fine grain, halation", "#20343a", "#e7b06b"),
            L("teal_orange", "Teal & orange", "Blockbuster: teal shadows, orange skin", "#0f5a66", "#f08a3c"),
            L("golden_hour", "Golden hour", "Warm low sun, glow, soft light leaks", "#b5652a", "#ffd27a"),
            L("cold_night", "Cold night", "Blue moonlight, darker, desaturated", "#0b1a33", "#7aa0d8"),
            L("dark_scene", "Dark scene", "Dark rooms that still read: lifted teal shadows, bright highlights", "#0d1f24", "#9fd6d0"),
            L("pastel", "Pastel", "Soft low-contrast candy colours", "#f6c6d8", "#bfe6e0"),
            L("anime_pop", "Anime pop", "Saturated, soft bloom, ink lines", "#ff4f8b", "#4fd4ff"),
            L("retro_70s", "Retro 70s", "Warm faded film, grain, light leaks", "#a4552c", "#e8c37a"),
            L("vhs_home", "VHS home video", "Camcorder tape: bleed, wobble, scanlines", "#3b2e5a", "#c97b9a"),
            L("vhs", "VHS (strong)", "Full tape effect, pixelated", "#2a2a40", "#8a6a9a"),
            L("crt_tv", "CRT TV", "Curved tube, phosphor mask, glow", "#0c2a1c", "#7de0a6"),
            L("sepia_old", "Sepia 1900s", "Old photo: sepia, dust & scratches", "#3b2a18", "#d9b98a"),
            L("newspaper", "Newspaper", "Black & white print dots on paper", "#2a2a2a", "#cfc9bb"),
            L("comic_halftone", "Comic halftone", "Print dots, ink lines, flat colour", "#ffd23c", "#e8384f"),
            L("paper_texture", "Storybook paper", "Paper grain, soft ink, warm", "#d6c7a6", "#f7efdc"),
            L("dream_glow", "Dream glow", "Huge bloom, lens dirt, lavender", "#8c7ac8", "#ffe9ff"),
            L("glitch_light", "Glitch (light)", "RGB split + short glitch bursts", "#ff2a6d", "#05d9e8"),
        };

        static LookInfo L(string n, string label, string desc, string a, string b)
        {
            ColorUtility.TryParseHtmlString(a, out var ca); ColorUtility.TryParseHtmlString(b, out var cb);
            return new LookInfo { name = n, label = label, desc = desc, a = ca, b = cb };
        }

        public static readonly string[] Names = MakeNames();
        static string[] MakeNames() { var r = new string[Catalog.Length]; for (int i = 0; i < r.Length; i++) r[i] = Catalog[i].name; return r; }

        public static LookInfo Info(string name) { name = Normalize(name); foreach (var c in Catalog) if (c.name == name) return c; return Catalog[0]; }

        static readonly Dictionary<string, string> Aliases = new Dictionary<string, string>
        {
            {"film", "film_35mm"}, {"35mm", "film_35mm"}, {"kodak", "film_35mm"}, {"crt", "crt_tv"}, {"tv", "crt_tv"},
            {"70s", "retro_70s"}, {"retro", "retro_70s"}, {"sepia", "sepia_old"}, {"old", "sepia_old"}, {"1900s", "sepia_old"},
            {"anime", "anime_pop"}, {"teal", "teal_orange"}, {"blockbuster", "teal_orange"}, {"night", "cold_night"}, {"cold", "cold_night"},
            {"golden", "golden_hour"}, {"sunset", "golden_hour"}, {"comic", "comic_halftone"}, {"halftone", "comic_halftone"},
            {"paper", "paper_texture"}, {"storybook", "paper_texture"}, {"news", "newspaper"}, {"glow", "dream_glow"},
            {"glitch", "glitch_light"}, {"camcorder", "vhs_home"}, {"home_video", "vhs_home"}, {"neutral", "clean"}, {"none", "clean"},
        };

        public static string Normalize(string name)
        {
            if (string.IsNullOrEmpty(name)) return "cinematic";
            var n = name.Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');
            foreach (var c in Catalog) if (c.name == n) return n;
            if (Aliases.TryGetValue(n, out var a)) return a;
            return "cinematic";
        }

        public static bool Known(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            var n = name.Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');
            foreach (var c in Catalog) if (c.name == n) return true;
            return Aliases.ContainsKey(n);
        }

        // ---- the full-screen pass runs on EVERY URP camera with this renderer, and URP draws IMGUI (the app panel) into the
        // screen camera's backbuffer before that pass: so it is switched on per camera, in the camera's own command stream
        // (_PolyLookOn = 1 only for the preview / export camera). Fixes the look being drawn over the control panel.
        static Camera s_Target; static bool s_Hooked; static CommandBuffer s_Cmd; static int s_OnId = -1;
        public static void SetTarget(Camera cam)
        {
            s_Target = cam;
            if (s_Hooked) return;
            s_Hooked = true; s_OnId = Shader.PropertyToID("_PolyLookOn");
            RenderPipelineManager.beginCameraRendering += (ctx, c) =>
            {
                if (s_Cmd == null) s_Cmd = new CommandBuffer { name = "PolyLookOn" };
                s_Cmd.Clear();
                s_Cmd.SetGlobalFloat(s_OnId, c != null && c == s_Target ? 1f : 0f);
                ctx.ExecuteCommandBuffer(s_Cmd);
                s_Cmd.Clear();
            };
        }

        static int s_TimeId = -1;
        /// <summary>Sets the deterministic time used by the look shader (grain / wobble / dust / leaks).</summary>
        public static void SetTime(float t)
        {
            if (s_TimeId == -1) s_TimeId = Shader.PropertyToID("_PolyTime");
            Shader.SetGlobalFloat(s_TimeId, t);
        }

        // ------------------------------------------------------------------ designs (100 %)

        /// <summary>The full design (100 %) of a look.</summary>
        public static LookParams Defaults(string name)
        {
            var p = LookParams.Neutral();
            switch (Normalize(name))
            {
                case "clean":
                    p.Set("tonemap", 0); p.Set("bloom", 0.15f); p.Set("bloom_threshold", 1.1f); break;
                case "soft":
                    p.SetMany(("exposure", .05f), ("contrast", -4), ("saturation", 2), ("bloom", .7f), ("vignette", .2f), ("grain", .2f), ("warmth", 6), ("dof", .6f), ("mblur", .5f)); break;
                case "vhs":
                    p.SetMany(("contrast", 6), ("saturation", -6), ("bloom", .45f), ("bloom_threshold", .9f), ("vignette", .25f), ("grain", .2f), ("warmth", 4), ("tint", 4), ("vhs", 1), ("pixel", .25f)); break;
                case "dreamy":
                    p.SetMany(("exposure", .25f), ("contrast", -12), ("saturation", -6), ("bloom", 1.1f), ("bloom_threshold", .6f), ("vignette", .15f), ("vignette_soft", .5f), ("warmth", 14), ("tint", 6),
                        ("lift_offset", .12f), ("gamma_offset", .06f));
                    p.SetColor("bloom_tint", new Color(1f, .93f, .96f)); p.SetColor("filter", new Color(1f, .95f, .92f)); p.SetColor("lift", new Color(1f, .96f, 1f)); break;
                case "noir":
                    p.SetMany(("contrast", 38), ("saturation", -100), ("bloom", .25f), ("bloom_threshold", 1.1f), ("vignette", .42f), ("vignette_soft", .35f), ("grain", .28f)); break;
                case "film_35mm":
                    p.SetMany(("contrast", 14), ("saturation", 4), ("warmth", 5), ("bloom", .55f), ("bloom_threshold", .85f), ("vignette", .22f), ("grain", .38f), ("grain_size", 1), ("dust", .25f),
                        ("lift_offset", .02f), ("split_balance", -15));
                    p.SetColor("bloom_tint", new Color(1f, .55f, .4f)); p.SetColor("split_shadows", new Color(.42f, .55f, .56f)); p.SetColor("split_highlights", new Color(.62f, .52f, .4f)); break;
                case "teal_orange":
                    p.SetMany(("contrast", 16), ("saturation", 12), ("warmth", 4), ("bloom", .4f), ("vignette", .22f), ("grain", .1f), ("split_balance", -10));
                    p.SetColor("split_shadows", new Color(.2f, .62f, .68f)); p.SetColor("split_highlights", new Color(.85f, .55f, .28f)); break;
                case "golden_hour":
                    p.SetMany(("exposure", .12f), ("contrast", 6), ("saturation", 14), ("warmth", 32), ("tint", 4), ("bloom", .8f), ("bloom_threshold", .8f), ("vignette", .2f), ("grain", .1f), ("leaks", .4f));
                    p.SetColor("bloom_tint", new Color(1f, .78f, .5f)); p.SetColor("filter", new Color(1f, .92f, .8f)); break;
                case "dark_scene": // [2026-11-08] dark rooms that still read: lifted coloured shadows, contrast in the lights, no crushed black
                    p.SetMany(("exposure", .08f), ("contrast", 10), ("saturation", -6), ("warmth", -10), ("tint", -3), ("bloom", .55f), ("bloom_threshold", .85f), ("vignette", .3f), ("grain", .12f),
                        ("lift_offset", .035f));
                    break;
                case "cold_night":
                    p.SetMany(("exposure", -.3f), ("contrast", 12), ("saturation", -24), ("warmth", -26), ("tint", -4), ("bloom", .5f), ("bloom_threshold", .85f), ("vignette", .36f), ("grain", .16f),
                        ("lift_offset", .015f));
                    p.SetColor("split_shadows", new Color(.3f, .4f, .7f)); p.SetColor("lift", new Color(.9f, .95f, 1.1f)); p.SetColor("bloom_tint", new Color(.7f, .8f, 1f)); break;
                case "pastel":
                    p.SetMany(("exposure", .22f), ("contrast", -20), ("saturation", -22), ("warmth", 4), ("tint", 8), ("bloom", .5f), ("bloom_threshold", .8f), ("lift_offset", .1f), ("vignette", .06f));
                    p.SetColor("lift", new Color(1f, .95f, 1f)); p.SetColor("split_highlights", new Color(.55f, .62f, .6f)); break;
                case "anime_pop":
                    p.SetMany(("exposure", .1f), ("contrast", 12), ("saturation", 46), ("warmth", 2), ("bloom", .75f), ("bloom_threshold", .8f), ("vignette", .06f), ("ink", 1.1f), ("poster", .3f)); break;
                case "retro_70s":
                    p.SetMany(("exposure", .05f), ("contrast", -10), ("saturation", -16), ("warmth", 24), ("tint", 6), ("bloom", .45f), ("vignette", .32f), ("grain", .42f), ("grain_size", 1),
                        ("leaks", .85f), ("dust", .2f), ("lift_offset", .07f));
                    p.SetColor("lift", new Color(1f, .9f, .78f)); p.SetColor("filter", new Color(1f, .94f, .84f)); p.SetColor("split_shadows", new Color(.6f, .45f, .32f)); break;
                case "vhs_home":
                    p.SetMany(("contrast", 4), ("saturation", -10), ("warmth", 8), ("tint", 5), ("bloom", .45f), ("bloom_threshold", .85f), ("vignette", .22f), ("grain", .1f),
                        ("vhs", .75f), ("pixel", .12f), ("faded", 1.3f), ("scanlines", .9f), ("chromatic", 1.4f), ("warp", .8f), ("vhs_grain", 1.1f)); break;
                case "crt_tv":
                    p.SetMany(("exposure", .1f), ("contrast", 12), ("saturation", -6), ("bloom", .9f), ("bloom_threshold", .75f), ("vignette", .1f), ("grain", .08f), ("crt", 1), ("rgb", .35f));
                    p.SetColor("bloom_tint", new Color(.9f, 1f, .95f)); break;
                case "sepia_old":
                    p.SetMany(("exposure", -.05f), ("contrast", 14), ("bloom", .2f), ("vignette", .48f), ("vignette_soft", .55f), ("grain", .5f), ("grain_size", 1), ("sepia", 1), ("dust", 1),
                        ("lift_offset", .04f)); break;
                case "newspaper":
                    p.SetMany(("contrast", 26), ("saturation", -100), ("vignette", .1f), ("newsprint", 1), ("paper", .55f)); break;
                case "comic_halftone":
                    p.SetMany(("contrast", 14), ("saturation", 28), ("exposure", .2f), ("halftone", .75f), ("ink", 1f), ("poster", .45f), ("paper", .25f)); break;
                case "paper_texture":
                    p.SetMany(("contrast", -6), ("saturation", -14), ("warmth", 9), ("exposure", .06f), ("paper", 1), ("ink", .35f), ("poster", .15f), ("vignette", .14f), ("lift_offset", .03f)); break;
                case "dream_glow":
                    p.SetMany(("exposure", .18f), ("contrast", -10), ("saturation", -4), ("warmth", 6), ("tint", 10), ("bloom", 1.7f), ("bloom_threshold", .55f), ("vignette", .2f), ("dirt", .7f),
                        ("lift_offset", .08f));
                    p.SetColor("bloom_tint", new Color(.92f, .82f, 1f)); p.SetColor("lift", new Color(.98f, .95f, 1.05f)); break;
                case "glitch_light":
                    p.SetMany(("contrast", 8), ("saturation", 6), ("bloom", .4f), ("vignette", .2f), ("grain", .1f), ("rgb", 1), ("glitch", .6f)); break;
                default: // cinematic
                    p.SetMany(("contrast", 8), ("saturation", 4), ("bloom", .35f), ("vignette", .22f), ("grain", .12f), ("warmth", 6)); break;
            }
            return p;
        }

        /// <summary>The look at a strength: neutral -> design (+ the script's own values merged onto the design).</summary>
        public static LookParams Effective(string name, float strength, Dictionary<string, object> scriptValues = null)
        {
            var d = Defaults(name); d.Merge(scriptValues);
            return LookParams.Scale(d, strength);
        }

        // ------------------------------------------------------------------ apply

        static VolumeProfile s_P;
        static Tonemapping s_Tone; static Bloom s_Bloom; static ColorAdjustments s_CA; static WhiteBalance s_WB; static Vignette s_Vig;
        static FilmGrain s_Grain; static LiftGammaGain s_LGG; static SplitToning s_Split;
        static float s_Focus = 2f; static DepthOfField s_Dof; static MotionBlur s_MBlur; static float s_MBlurWant; static bool s_MotionLive;
        static readonly Dictionary<string, int> s_Ids = new Dictionary<string, int>();
        static int Id(string n) { if (!s_Ids.TryGetValue(n, out var i)) s_Ids[n] = i = Shader.PropertyToID(n); return i; }

        static void BuildProfile()
        {
            if (s_P != null) return;
            s_P = ScriptableObject.CreateInstance<VolumeProfile>();
            s_P.name = "PolyLook"; s_P.hideFlags = HideFlags.HideAndDontSave;
            s_Tone = s_P.Add<Tonemapping>(true);
            s_Bloom = s_P.Add<Bloom>(true); s_Bloom.scatter.Override(0.7f); s_Bloom.highQualityFiltering.Override(false);
            s_CA = s_P.Add<ColorAdjustments>(true); s_CA.hueShift.Override(0);
            s_WB = s_P.Add<WhiteBalance>(true);
            s_Split = s_P.Add<SplitToning>(true);
            s_LGG = s_P.Add<LiftGammaGain>(true);
            s_Vig = s_P.Add<Vignette>(true); s_Vig.color.Override(Color.black); s_Vig.center.Override(new Vector2(.5f, .5f)); s_Vig.rounded.Override(false);
            s_Grain = s_P.Add<FilmGrain>(true); s_Grain.response.Override(0.8f);
            s_Dof = s_P.Add<DepthOfField>(true);
            s_MBlur = s_P.Add<MotionBlur>(true); s_MBlur.mode.Override(MotionBlurMode.CameraAndObjects); s_MBlur.quality.Override(MotionBlurQuality.High); s_MBlur.clamp.Override(0.06f);
        }

        /// <summary>Focus distance (m) for the shallow-focus look: the Director sets it to the subject's eyes every frame.</summary>
        public static void SetFocus(float metres)
        {
            s_Focus = Mathf.Clamp(metres, 0.2f, 50f);
            if (s_Dof != null && s_Dof.active) s_Dof.focusDistance.Override(s_Focus);
        }

        /// <summary>Motion blur only while the timeline moves frame to frame (playing / export).</summary>
        public static void SetMotionLive(bool live)
        {
            s_MotionLive = live;
            if (s_MBlur != null) s_MBlur.active = live && s_MBlurWant > 0.001f;
        }

        /// <summary>Old entry point: look by name at a strength.</summary>
        public static void Apply(string name, Volume volume, float strength = 1f) => Apply(Effective(name, strength), volume);

        public static void Apply(string name, Volume volume, LookParams v) => Apply(v ?? Defaults(name), volume);

        /// <summary>Push already-scaled values onto the volume + the full-screen pass.</summary>
        public static void Apply(LookParams v, Volume volume)
        {
            BuildProfile();
            float G(string k) => v.Get(k);
            // [flat tone] script filter "flat_tone": 1 = no tone curve at all (near-white anime skin stays as painted: the Neutral
            // curve showed it 17 % greyer). Opt-in per script, default 0 = unchanged.
            s_Tone.mode.Override(G("flat_tone") >= 0.5f ? TonemappingMode.None : G("tonemap") >= 0.5f ? TonemappingMode.ACES : TonemappingMode.Neutral);
            float bl = Mathf.Max(0, G("bloom"));
            s_Bloom.intensity.Override(bl); s_Bloom.threshold.Override(Mathf.Max(0.05f, G("bloom_threshold"))); s_Bloom.tint.Override(v.GetColor("bloom_tint")); s_Bloom.active = bl > 0.001f;
            s_CA.postExposure.Override(Mathf.Clamp(G("exposure"), -3, 3)); s_CA.contrast.Override(Mathf.Clamp(G("contrast"), -100, 100));
            s_CA.saturation.Override(Mathf.Clamp(G("saturation"), -100, 100)); s_CA.colorFilter.Override(v.GetColor("filter"));
            s_WB.temperature.Override(Mathf.Clamp(G("warmth"), -100, 100)); s_WB.tint.Override(Mathf.Clamp(G("tint"), -100, 100));
            var sh = v.GetColor("split_shadows"); var hi = v.GetColor("split_highlights");
            s_Split.shadows.Override(sh); s_Split.highlights.Override(hi); s_Split.balance.Override(Mathf.Clamp(G("split_balance"), -100, 100));
            s_Split.active = !Grey(sh) || !Grey(hi);
            var li = v.GetColor("lift");
            s_LGG.lift.Override(new Vector4(li.r, li.g, li.b, Mathf.Clamp(G("lift_offset"), -1, 1)));
            s_LGG.gamma.Override(new Vector4(1, 1, 1, Mathf.Clamp(G("gamma_offset"), -1, 1)));
            s_LGG.gain.Override(new Vector4(1, 1, 1, Mathf.Clamp(G("gain_offset"), -1, 1)));
            s_LGG.active = Mathf.Abs(G("lift_offset")) > 1e-4f || Mathf.Abs(G("gamma_offset")) > 1e-4f || Mathf.Abs(G("gain_offset")) > 1e-4f || li != Color.white;
            float vg = Mathf.Clamp(G("vignette"), 0, 1);
            s_Vig.intensity.Override(vg); s_Vig.smoothness.Override(Mathf.Clamp(G("vignette_soft"), 0.05f, 1f)); s_Vig.active = vg > 0.001f;
            float gr = Mathf.Clamp01(G("grain"));
            s_Grain.intensity.Override(gr); s_Grain.type.Override(G("grain_size") >= 0.5f ? FilmGrainLookup.Medium3 : FilmGrainLookup.Thin1); s_Grain.active = gr > 0.001f;
            float dof = Mathf.Clamp01(G("dof"));
            s_Dof.mode.Override(dof > 0.001f ? DepthOfFieldMode.Bokeh : DepthOfFieldMode.Off);
            s_Dof.focalLength.Override(Mathf.Lerp(35f, 85f, dof)); s_Dof.aperture.Override(Mathf.Lerp(8f, 1.4f, dof));
            s_Dof.focusDistance.Override(s_Focus); s_Dof.active = dof > 0.001f;
            s_MBlur.intensity.Override(Mathf.Clamp01(G("mblur"))); s_MBlurWant = G("mblur"); s_MBlur.active = s_MBlurWant > 0.001f && s_MotionLive;
            if (volume != null)
            {
                if (!volume.isGlobal) volume.isGlobal = true;
                if (volume.sharedProfile != s_P) volume.sharedProfile = s_P;
                volume.weight = 1f;
            }
            // full-screen pass: VHS
            Shader.SetGlobalFloat(Id("_PolyVHS"), Mathf.Clamp01(G("vhs")));
            Shader.SetGlobalFloat(Id("_PolyVHSPixel"), Mathf.Clamp01(G("pixel")));
            Shader.SetGlobalFloat(Id("_PolyVGrain"), G("vhs_grain")); Shader.SetGlobalFloat(Id("_PolyVScan"), G("scanlines"));
            Shader.SetGlobalFloat(Id("_PolyVChroma"), G("chromatic")); Shader.SetGlobalFloat(Id("_PolyVWobble"), G("warp")); Shader.SetGlobalFloat(Id("_PolyVFade"), G("faded"));
            // full-screen pass: textures
            float any = 0;
            foreach (var (key, prop) in FxProps) { float x = Mathf.Max(0, G(key)); Shader.SetGlobalFloat(Id(prop), x); any += x; }
            Shader.SetGlobalFloat(Id("_PolyFx"), any > 0.001f ? 1f : 0f);
        }

        static bool Grey(Color c) => Mathf.Abs(c.r - .5f) < .002f && Mathf.Abs(c.g - .5f) < .002f && Mathf.Abs(c.b - .5f) < .002f;

        static readonly (string key, string prop)[] FxProps =
        {
            ("sepia", "_PolyFxSepia"), ("dust", "_PolyFxDust"), ("paper", "_PolyFxPaper"), ("halftone", "_PolyFxHalf"), ("newsprint", "_PolyFxNews"),
            ("leaks", "_PolyFxLeak"), ("dirt", "_PolyFxDirt"), ("crt", "_PolyFxCrt"), ("rgb", "_PolyFxRgb"), ("glitch", "_PolyFxGlitch"),
            ("poster", "_PolyFxPoster"), ("ink", "_PolyFxInk"),
        };
    }
}

// Every value of a look. Scripts can set any slider key in "filter": {"style": "dreamy", "strength": 0.6, "grain": 0.3, ...}
// (values there are the 100 % design; "strength" scales them all).
namespace PolyApp
{
    public class LookParams
    {
        // kind: 0 = scales from neutral to the design with the strength, 1 = kept (a multiplier / shape, not an amount),
        // 2 = switch (takes the design from 50 % on)
        struct Def { public string key, label, group; public float min, max, neutral; public int kind; public bool slider; }
        static readonly List<Def> Defs = new List<Def>();
        static readonly Dictionary<string, int> Index = new Dictionary<string, int>();

        static void D(string key, string label, string group, float min, float max, float neutral = 0, int kind = 0, bool slider = true)
        { Index[key] = Defs.Count; Defs.Add(new Def { key = key, label = label, group = group, min = min, max = max, neutral = neutral, kind = kind, slider = slider }); }
        static void C(string key, float n)
        { D(key + "_r", key, "", 0, 2, n, 0, false); D(key + "_g", key, "", 0, 2, n, 0, false); D(key + "_b", key, "", 0, 2, n, 0, false); }

        static LookParams()
        {
            D("exposure", "Exposure", "Colour", -2f, 2f); D("contrast", "Contrast", "Colour", -60f, 60f); D("saturation", "Saturation", "Colour", -100f, 80f);
            D("warmth", "Warmth", "Colour", -60f, 60f); D("tint", "Tint (green - magenta)", "Colour", -40f, 40f);
            D("split_balance", "Split-tone balance", "Colour", -100, 100, 0, 0, false);
            D("lift_offset", "Lifted blacks", "Colour", -0.3f, 0.3f); D("gamma_offset", "Midtones", "Colour", -0.3f, 0.3f, 0, 0, false); D("gain_offset", "Highlights", "Colour", -0.3f, 0.3f, 0, 0, false);
            D("bloom", "Bloom (glow)", "Glow & lens", 0f, 3f); D("bloom_threshold", "Glow threshold", "Glow & lens", 0.3f, 1.5f, 1f, 1);
            D("vignette", "Vignette", "Glow & lens", 0f, 0.7f); D("vignette_soft", "Vignette softness", "Glow & lens", 0.05f, 1f, 0.4f, 1, false);
            D("dirt", "Lens dirt", "Glow & lens", 0f, 1.5f); D("leaks", "Light leaks", "Glow & lens", 0f, 1.5f);
            D("grain", "Film grain", "Texture", 0f, 1f); D("grain_size", "Coarse grain (0 fine, 1 coarse)", "Texture", 0f, 1f, 0, 1);
            D("dust", "Dust & scratches", "Texture", 0f, 1.5f); D("paper", "Paper texture", "Texture", 0f, 1.5f);
            D("halftone", "Comic halftone dots", "Texture", 0f, 1f); D("newsprint", "Newspaper print (b/w dots)", "Texture", 0f, 1f);
            D("sepia", "Sepia (old photo)", "Texture", 0f, 1f); D("ink", "Ink outlines", "Texture", 0f, 1.5f); D("poster", "Posterize (flat colours)", "Texture", 0f, 1f);
            D("crt", "CRT TV (curve, mask, lines)", "Screen", 0f, 1.5f); D("rgb", "RGB split", "Screen", 0f, 2f); D("glitch", "Glitch bursts", "Screen", 0f, 1.5f);
            D("vhs", "VHS strength", "VHS tape", 0f, 1f); D("vhs_grain", "VHS grain", "VHS tape", 0f, 3f, 1, 1); D("scanlines", "Scanlines", "VHS tape", 0f, 4f, 1, 1);
            D("chromatic", "Colour bleed", "VHS tape", 0f, 4f, 1, 1); D("warp", "Wobble / tracking", "VHS tape", 0f, 4f, 1, 1); D("pixel", "Pixelate", "VHS tape", 0f, 1f);
            D("faded", "Faded tape colour", "VHS tape", 0f, 3f, 1, 1);
            D("dof", "Shallow focus (blur all but her face)", "Camera", 0f, 1f); D("mblur", "Motion blur", "Camera", 0f, 1f);
            D("twos", "Anime stepping (0 off, 1 twos, 2 threes)", "Camera", 0f, 2f, 0, 2);
            D("tonemap", "Filmic tone curve (ACES)", "Colour", 0f, 1f, 1, 2, false); D("flat_tone", "No tone curve (flat anime colours)", "Colour", 0f, 1f, 0, 2, false);
            C("bloom_tint", 1); C("filter", 1); C("split_shadows", 0.5f); C("split_highlights", 0.5f); C("lift", 1);
            var sl = new List<(string, string, float, float)>(); var gr = new List<string>();
            foreach (var d in Defs) if (d.slider) { sl.Add((d.key, d.label, d.min, d.max)); gr.Add(d.group); }
            Sliders = sl.ToArray(); SliderGroups = gr.ToArray();
        }

        /// <summary>Slider key, label, min, max (UI order; Advanced foldout). SliderGroups[i] = its group heading.</summary>
        public static readonly (string key, string label, float min, float max)[] Sliders;
        public static readonly string[] SliderGroups;

        readonly float[] v = new float[Defs.Count];

        public static LookParams Neutral() { var p = new LookParams(); for (int i = 0; i < Defs.Count; i++) p.v[i] = Defs[i].neutral; return p; }
        public LookParams Clone() { var p = new LookParams(); System.Array.Copy(v, p.v, v.Length); return p; }

        public float Get(string k) => Index.TryGetValue(k, out var i) ? v[i] : 0;
        public void Set(string k, float x) { if (Index.TryGetValue(k, out var i)) v[i] = k == "twos" ? Mathf.Round(x) : x; }
        public void SetMany(params (string k, float x)[] kv) { foreach (var (k, x) in kv) Set(k, x); }
        public Color GetColor(string k) => new Color(Mathf.Max(0, Get(k + "_r")), Mathf.Max(0, Get(k + "_g")), Mathf.Max(0, Get(k + "_b")), 1);
        public void SetColor(string k, Color c) { Set(k + "_r", c.r); Set(k + "_g", c.g); Set(k + "_b", c.b); }

        // properties the rest of the app reads
        public float grain => Get("grain");
        public float vhs => Get("vhs");
        public float twos => Get("twos");

        /// <summary>Design values -> values at a strength (0 = neutral, 1 = design, >1 = stronger).</summary>
        public static LookParams Scale(LookParams design, float s)
        {
            var r = new LookParams();
            for (int i = 0; i < Defs.Count; i++)
            {
                var d = Defs[i]; float x = design.v[i];
                r.v[i] = d.kind == 1 ? x : d.kind == 2 ? (s >= 0.5f ? x : d.neutral) : d.neutral + (x - d.neutral) * s;
                if (d.kind == 0 && s > 1f) r.v[i] = Mathf.Clamp(r.v[i], Mathf.Min(d.min, d.neutral, x), Mathf.Max(d.max, d.neutral, x));
            }
            return r;
        }

        /// <summary>Value-by-value blend a -> b (u 0..1) for cross-fades between looks.</summary>
        public static LookParams Blend(LookParams a, LookParams b, float u)
        {
            if (u <= 0) return a.Clone(); if (u >= 1) return b.Clone();
            var r = new LookParams();
            for (int i = 0; i < Defs.Count; i++) r.v[i] = Defs[i].kind == 2 ? (u >= 0.5f ? b.v[i] : a.v[i]) : Mathf.Lerp(a.v[i], b.v[i], u);
            return r;
        }

        /// <summary>Copy the numeric keys found in a script's filter object onto these values.</summary>
        public void Merge(Dictionary<string, object> d)
        {
            if (d == null) return;
            foreach (var kv in d)
            {
                if (kv.Key == "strength" || !Index.ContainsKey(kv.Key)) continue;
                if (kv.Value is double x) Set(kv.Key, (float)x);
                else if (kv.Value is long l) Set(kv.Key, l);
                else if (kv.Value is int n) Set(kv.Key, n);
            }
        }

        public string Signature()
        {
            var sb = new System.Text.StringBuilder(v.Length * 6);
            foreach (var x in v) sb.Append(x.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)).Append(',');
            return sb.ToString();
        }

        public bool SameAs(LookParams o)
        {
            if (o == null) return false;
            for (int i = 0; i < v.Length; i++) if (Mathf.Abs(v[i] - o.v[i]) > 1e-5f) return false;
            return true;
        }
    }
}
