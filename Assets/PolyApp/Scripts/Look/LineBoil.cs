// [line boil TEST 2026-11-22] Hand-drawn pencil lines that "boil" (squigglevision) on characters. OPT-IN and self-contained:
// this file + Shaders/PolyBoilGBuffer.shader + Shaders/PolyBoilLines.shader. No other file of the app was changed; a
// script without "boil" renders exactly as before (the pass is not even added to the camera) - EXCEPT a cast with a performer
// doll (profile "perform": true, the Pinky Series): there it is ON by default at "medium" (owner); "boil": false turns it off.
//
// Script top:   "boil": true            (= "medium")      |  "boil": "subtle" | "medium" | "strong"
//               "boil": { "on": true, "preset": "medium",
//                         "thickness": 3,      line width in pixels of a 1080p picture (subtle 2, medium 3, strong 4.2)
//                         "wobble": 1,         how far the slow noise pushes a line off its edge (1 = up to ~3 px), 0 = none
//                         "tremor": 0.6,       the finer shake on top (0 = none)
//                         "rate": 3,           boil rate: frames (of 24 a second) each pattern is held; 3 = 8 changes a second; 0 = frozen
//                         "variations": 3,     how many noise patterns the boil cycles through
//                         "breaks": 0.3,       gaps where a stroke gets thin (0 = unbroken lines)
//                         "paper": 0.25,       paper grain over the picture (0 = none)
//                         "pencil": 0.5,       graphite grain inside the line (0 = solid)
//                         "creases": 0.5,      inner lines at folds / hard edges (0 = only outer shape, depth jumps and part borders)
//                         "color": "#2b2b2e",  line colour (dark grey)
//                         "ink": false,        true = keep a VRoid doll's own fixed ink outline as well
//                         "occlude": true }    false = lines also show through scenery in front of the character
// Per cast member:  "boil": false  = no lines on this one.   With no "boil" at the top:  "boil": true on a cast member = only that one.
// Off: remove "boil" from the script (or "boil": false / "on": false).
// Remove completely: delete this file and the two shaders (+ .meta files). Nothing else refers to them.
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace PolyApp
{
    public struct BoilDraw { public Renderer r; public int sub; public Material mat; }

    public class BoilSettings
    {
        public bool on, keepInk, occlude = true;
        public float thickness = 3f, wobble = 1f, tremor = 0.6f, breaks = 0.3f, rate = 3f, paper = 0.25f, pencil = 0.5f, creases = 0.5f, debug;
        public int variations = 3;
        public Color color = new Color(0.17f, 0.17f, 0.18f, 1f);

        public void Preset(string name)
        {
            switch ((name ?? "medium").Trim().ToLowerInvariant())
            {
                case "subtle": case "light": case "soft":
                    thickness = 2.0f; wobble = 0.5f; tremor = 0.3f; breaks = 0.15f; paper = 0f; pencil = 0.35f; break;
                case "strong": case "heavy": case "wild":
                    thickness = 4.2f; wobble = 2.0f; tremor = 1.1f; breaks = 0.45f; paper = 0.5f; pencil = 0.65f; break;
                default:
                    thickness = 3.0f; wobble = 1.0f; tremor = 0.6f; breaks = 0.3f; paper = 0.25f; pencil = 0.5f; break;
            }
            rate = 3f; variations = 3; creases = 0.5f;
            color = new Color(0.17f, 0.17f, 0.18f, 1f); keepInk = false; occlude = true; debug = 0f;
        }

        /// <summary>Reads a "boil" value (bool / number / preset name / object). False when the key is absent.</summary>
        public bool Read(object o)
        {
            if (o == null) return false;
            Preset("medium");
            if (o is bool b) { on = b; return true; }
            if (o is double x) { on = x > 0.5; return true; }
            if (o is string s) { on = s != "off" && s != "false" && s != "none"; Preset(s); return true; }
            if (!(o is Dictionary<string, object> d)) return false;
            Preset(d.S("preset", "medium"));
            on = d.B("on", true);
            thickness = Mathf.Clamp(d.F("thickness", thickness), 0f, 12f);
            wobble = Mathf.Clamp(d.F("wobble", wobble), 0f, 6f);
            tremor = Mathf.Clamp(d.F("tremor", tremor), 0f, 6f);
            breaks = Mathf.Clamp01(d.F("breaks", breaks));
            rate = Mathf.Clamp(d.F("rate", rate), 0f, 240f);
            variations = Mathf.Clamp(d.I("variations", variations), 1, 64);
            paper = Mathf.Clamp(d.F("paper", paper), 0f, 2f);
            pencil = Mathf.Clamp01(d.F("pencil", pencil));
            creases = Mathf.Clamp(d.F("creases", creases), 0f, 1f);
            keepInk = d.B("ink", false);
            occlude = d.B("occlude", true);
            debug = d.F("debug", 0f);
            var co = d.Get("color");
            if (co is string cs && ColorUtility.TryParseHtmlString(cs, out var pc)) color = pc;
            else { var cf = JsonExt.Floats(co); if (cf != null && cf.Length >= 3) color = new Color(cf[0], cf[1], cf[2], 1f); }
            return true;
        }
    }

    // ---- the part that knows the script and the cast (same class as Director.cs, own file)
    public partial class Director
    {
        readonly BoilSettings boilSet = new BoilSettings();
        readonly Dictionary<Material, Material> boilMats = new Dictionary<Material, Material>();   // character material -> its off-screen twin
        readonly HashSet<Material> boilHiddenInk = new HashSet<Material>();
        readonly HashSet<Material> boilSway = new HashSet<Material>();
        int boilNextId = 1;
        static readonly int BoilSwayVec = Shader.PropertyToID("_SwayVec"), BoilSwayAnchor = Shader.PropertyToID("_SwayAnchor"),
            BoilSwayUp = Shader.PropertyToID("_SwayUp"), BoilSwayRange = Shader.PropertyToID("_SwayRange");

        void BoilRestoreInk()
        {
            if (boilHiddenInk.Count == 0) return;
            foreach (var m in boilHiddenInk) if (m != null) m.SetShaderPassEnabled("UniversalForward", true);
            boilHiddenInk.Clear();
        }

        /// <summary>The line boil settings of the loaded script and what to draw for it. Null = off (and everything it hid is shown again).</summary>
        public BoilSettings BoilCollect(List<BoilDraw> draws, Shader gShader)
        {
            draws.Clear();
            var s = boilSet;
            bool root = s.Read(M?.raw?.Get("boil"));
            // [performer boil] owner: line boil ON by default, medium, for a cast with a performer doll (the Pinky Series); a script
            // that writes "boil" (false / a preset / an object) keeps its own choice; every other cast is unchanged (opt-in)
            if (!root && AnyPerformCast) { s.Preset("medium"); s.on = true; root = true; }
            if (!root) { s.Preset("medium"); s.on = false; }
            bool any = false;
            if (M != null && gShader != null && (!root || s.on))
            {
                if (boilMats.Count > 600) { foreach (var kv in boilMats) if (kv.Value != null) Object.Destroy(kv.Value); boilMats.Clear(); boilSway.Clear(); }
                for (int ti = 0; ti < tracks.Count; ti++)
                {
                    var tr = tracks[ti];
                    if (tr.ch == null || tr.ch.Renderers == null || !tr.state.visible) continue;
                    object co = tr.def?.raw?.Get("boil");
                    bool mine = root && s.on;
                    if (co is bool cb) mine = cb; else if (co is double cx) mine = cx > 0.5;
                    if (!mine) continue;
                    foreach (var r in tr.ch.Renderers)
                    {
                        if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                        var sm = r.sharedMaterials;
                        for (int i = 0; i < sm.Length; i++)
                        {
                            var src = sm[i];
                            if (src == null || src.shader == null) continue;
                            string n = src.name ?? "";
                            if (n.IndexOf("Ink", System.StringComparison.Ordinal) >= 0 && src.shader.name == "PolyApp/CharacterToon")
                            {
                                // a VRoid doll's own fixed outline shell: not a surface; hidden while the boiling lines replace it
                                if (!s.keepInk && boilHiddenInk.Add(src)) src.SetShaderPassEnabled("UniversalForward", false);
                                continue;
                            }
                            if (src.renderQueue >= 3000) continue;   // see-through layers (eye shine, lashes, blush): no lines
                            if (!boilMats.TryGetValue(src, out var gm) || gm == null)
                            {
                                gm = new Material(gShader) { hideFlags = HideFlags.HideAndDontSave, name = "Boil_" + n };
                                string u = n.ToUpperInvariant();
                                bool face = u.Contains("FACE") || u.Contains("EYE") || u.Contains("MOUTH") || u.Contains("BROW") || u.Contains("LASH") || u.Contains("TEETH") || u.Contains("TONGUE");
                                bool skin = face || u.Contains("SKIN") || u.Contains("BODY");
                                bool hair = !skin && u.Contains("HAIR");
                                // skin and face share a number (no line where the neck meets the head); negative = no creases
                                // (face: stays clean; hair: its outline and overlapping locks, not every strand)
                                float id = skin ? (face ? -1f : 1f) * (1000 + ti) : (hair ? -1f : 1f) * boilNextId++;
                                if (boilNextId > 900) boilNextId = 1;
                                gm.SetFloat("_BoilId", id);
                                Texture tex = src.HasProperty("_BaseMap") ? src.GetTexture("_BaseMap") : src.mainTexture;
                                bool clip = src.IsKeywordEnabled("_ALPHATEST_ON") || (src.renderQueue >= 2450 && src.renderQueue < 3000);
                                if (tex != null)
                                {
                                    gm.SetTexture("_BaseMap", tex);
                                    if (src.HasProperty("_BaseMap")) { gm.SetTextureScale("_BaseMap", src.GetTextureScale("_BaseMap")); gm.SetTextureOffset("_BaseMap", src.GetTextureOffset("_BaseMap")); }
                                }
                                gm.SetFloat("_BoilClip", clip && tex != null ? 1f : 0f);
                                gm.SetFloat("_Cutoff", src.HasProperty("_Cutoff") ? src.GetFloat("_Cutoff") : 0.5f);
                                gm.SetFloat("_Cull", src.HasProperty("_Cull") ? src.GetFloat("_Cull") : 2f);
                                if (src.HasProperty("_BaseColor")) gm.SetColor("_BaseColor", src.GetColor("_BaseColor"));
                                if (src.HasProperty("_ThroughHair")) gm.SetFloat("_ThroughHair", src.GetFloat("_ThroughHair"));
                                if (src.HasProperty(BoilSwayVec)) boilSway.Add(src);
                                boilMats[src] = gm;
                                Debug.Log("[PolyApp] [line boil] " + tr.def.id + ": '" + n + "' (" + src.shader.name + ", queue " + src.renderQueue + (clip ? ", cut-out" : "") + ") -> part " + id);
                            }
                            if (boilSway.Contains(src))
                            {
                                gm.SetVector(BoilSwayVec, src.GetVector(BoilSwayVec)); gm.SetVector(BoilSwayAnchor, src.GetVector(BoilSwayAnchor));
                                gm.SetVector(BoilSwayUp, src.GetVector(BoilSwayUp)); gm.SetVector(BoilSwayRange, src.GetVector(BoilSwayRange));
                            }
                            draws.Add(new BoilDraw { r = r, sub = i, mat = gm });
                            any = true;
                        }
                    }
                }
            }
            if (!any) { BoilRestoreInk(); return null; }
            if (s.keepInk) BoilRestoreInk();
            s.on = true;
            return s;
        }
    }

    // ---- the part that draws: added to the shot camera per frame, only while a script asks for it
    public static class LineBoil
    {
        static PolyAppMain main; static FieldInfo dirField;
        static Shader gShader, lShader; static Material lines; static BoilPass pass;
        static readonly List<BoilDraw> draws = new List<BoilDraw>();
        /// <summary>For checks: lines drawn in the last frame of the shot camera (0 = off) and the settings used.</summary>
        public static int LastDraws; public static BoilSettings Last;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Init()
        {
            RenderPipelineManager.beginCameraRendering -= OnBegin;
            RenderPipelineManager.beginCameraRendering += OnBegin;
        }

        static void OnBegin(ScriptableRenderContext ctx, Camera cam)
        {
            if (cam == null || cam.name != "PolyCam") return;   // the shot camera (preview, screenshots, export) only
            LastDraws = 0; Last = null;
            if (main == null)
            {
                main = Object.FindAnyObjectByType<PolyAppMain>();
                if (dirField == null) dirField = typeof(PolyAppMain).GetField("director", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            }
            var dir = main != null && dirField != null ? dirField.GetValue(main) as Director : null;
            if (dir == null) return;
            if (gShader == null) gShader = Shader.Find("Hidden/PolyApp/BoilGBuffer");
            if (lShader == null) lShader = Shader.Find("Hidden/PolyApp/BoilLines");
            var s = dir.BoilCollect(draws, gShader);
            if (s == null || lShader == null || draws.Count == 0) return;
            if (lines == null) lines = new Material(lShader) { hideFlags = HideFlags.HideAndDontSave };
            lines.SetVector("_BoilP1", new Vector4(s.thickness, s.wobble, s.tremor, s.breaks));
            lines.SetVector("_BoilP2", new Vector4(s.rate, s.variations, s.paper, s.pencil));
            lines.SetVector("_BoilP3", new Vector4(s.occlude ? 1f : 0f, s.creases, 2f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad), s.debug));
            Color lc = s.color.linear; lc.a = 1f;
            lines.SetColor("_BoilColor", lc);
            if (pass == null) pass = new BoilPass();
            pass.draws = draws; pass.lines = lines;
            var data = cam.GetUniversalAdditionalCameraData();
            if (data == null || data.scriptableRenderer == null) return;
            data.scriptableRenderer.EnqueuePass(pass);
            LastDraws = draws.Count; Last = s;
        }

        class BoilPass : ScriptableRenderPass
        {
            public List<BoilDraw> draws; public Material lines;
            readonly MaterialPropertyBlock mpb = new MaterialPropertyBlock();
            static readonly int TexId = Shader.PropertyToID("_PolyBoilTex"), ScaleBiasId = Shader.PropertyToID("_BlitScaleBias");

            class GData { public List<BoilDraw> draws; }
            class LData { public Material mat; public MaterialPropertyBlock mpb; public TextureHandle g; }

            public BoilPass()
            {
                renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
                profilingSampler = new ProfilingSampler("PolyLineBoil");
                requiresIntermediateTexture = true;
                ConfigureInput(ScriptableRenderPassInput.Depth);
            }

            public override void RecordRenderGraph(RenderGraph rg, ContextContainer frameData)
            {
                if (lines == null || draws == null || draws.Count == 0) return;
                var res = frameData.Get<UniversalResourceData>();
                if (!res.activeColorTexture.IsValid()) return;

                var gd = rg.GetTextureDesc(res.activeColorTexture);
                gd.name = "_PolyBoilG"; gd.format = GraphicsFormat.R16G16B16A16_SFloat; gd.msaaSamples = MSAASamples.None; gd.bindTextureMS = false;
                gd.clearBuffer = true; gd.clearColor = Color.clear; gd.useMipMap = false;
                var zd = gd; zd.name = "_PolyBoilZ"; zd.depthBufferBits = DepthBits.Depth32;
                TextureHandle g = rg.CreateTexture(gd), z = rg.CreateTexture(zd);

                using (var b = rg.AddRasterRenderPass<GData>("PolyBoil characters", out var d, profilingSampler))
                {
                    d.draws = draws;
                    b.SetRenderAttachment(g, 0, AccessFlags.Write);
                    b.SetRenderAttachmentDepth(z, AccessFlags.Write);
                    b.AllowPassCulling(false);
                    b.SetRenderFunc(static (GData data, RasterGraphContext c) =>
                    {
                        var l = data.draws;
                        for (int i = 0; i < l.Count; i++)
                        {
                            var x = l[i];
                            if (x.r != null && x.mat != null) c.cmd.DrawRenderer(x.r, x.mat, x.sub, 0);
                        }
                    });
                }

                using (var b = rg.AddRasterRenderPass<LData>("PolyBoil lines", out var d, profilingSampler))
                {
                    d.mat = lines; d.mpb = mpb; d.g = g;
                    b.UseTexture(g, AccessFlags.Read);
                    if (res.cameraDepthTexture.IsValid()) b.UseTexture(res.cameraDepthTexture, AccessFlags.Read);
                    b.SetRenderAttachment(res.activeColorTexture, 0, AccessFlags.Write);
                    b.SetRenderFunc(static (LData data, RasterGraphContext c) =>
                    {
                        RTHandle h = data.g;
                        data.mpb.Clear();
                        data.mpb.SetTexture(TexId, h);
                        data.mpb.SetVector(ScaleBiasId, new Vector4(1f, 1f, 0f, 0f));
                        c.cmd.DrawProcedural(Matrix4x4.identity, data.mat, 0, MeshTopology.Triangles, 3, 1, data.mpb);
                    });
                }
            }
        }
    }
}
