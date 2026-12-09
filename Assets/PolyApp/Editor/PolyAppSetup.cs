// One-time project setup: Linear color space, URP asset + renderer (SSAO + VHS full screen pass),
// Graphics/Quality assignment, and the PolyApp scene. Idempotent: running it again repairs missing pieces.
using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace PolyApp
{
    [InitializeOnLoad]
    public static class PolyAppSetup
    {
        const string SettingsDir = "Assets/PolyApp/Settings";
        const string RendererPath = SettingsDir + "/PolyApp_Renderer.asset";
        const string UrpPath = SettingsDir + "/PolyApp_URP.asset";
        const string VhsMatPath = SettingsDir + "/PolyApp_VHS.mat";
        const string ShaderPath = "Assets/PolyApp/Shaders/PolyVHS.shader";
        const string ScenePath = "Assets/PolyApp/PolyApp.unity";
        const string SsaoTypeName = "UnityEngine.Rendering.Universal.ScreenSpaceAmbientOcclusion";

        static string DonePrefKey { get { return "PolyApp.SetupDone.v1." + Application.dataPath; } }

        static bool s_Running;

        static PolyAppSetup()
        {
            EditorApplication.delayCall += AutoRun;
        }

        // ------------------------------------------------------------------ entry points

        const string UiRendererPath = SettingsDir + "/PolyApp_UIRenderer.asset";

        /// <summary>Second renderer (index 1) for the caption overlay camera: plain, no VHS pass, no post-processing, so the
        /// captions are drawn on top of the finished image. Added to the URP asset's renderer list if missing.</summary>
        static void EnsureUiRenderer()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            var urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(UrpPath);
            if (urp == null) return;
            var ui = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(UiRendererPath);
            if (ui == null)
            {
                ui = ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(ui, UiRendererPath);
            }
            {
                // same rendering path as the main renderer (overlay cameras in a stack must match the base camera's path)
                // the caption camera draws straight onto the finished frame: plain Forward, and NO intermediate texture
                // (with one, URP renders into a fresh buffer and the frame underneath is lost)
                var rso = new SerializedObject(ui);
                bool ch = false;
                var rm = rso.FindProperty("m_RenderingMode"); if (rm != null && rm.intValue != 0) { rm.intValue = 0; ch = true; }
                var im = rso.FindProperty("m_IntermediateTextureMode"); if (im != null && im.intValue != 0) { im.intValue = 0; ch = true; }
                if (ch) { rso.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(ui); AssetDatabase.SaveAssets(); Debug.Log("[PolyApp] UI renderer: Forward, intermediate texture Auto"); }
            }
            var so = new SerializedObject(urp);
            var list = so.FindProperty("m_RendererDataList");
            if (list == null) { Debug.LogWarning("[PolyApp] m_RendererDataList not found"); return; }
            for (int i = 0; i < list.arraySize; i++) if (list.GetArrayElementAtIndex(i).objectReferenceValue == ui) return;
            int idx = list.arraySize;
            list.InsertArrayElementAtIndex(idx);
            list.GetArrayElementAtIndex(idx).objectReferenceValue = ui;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(urp); AssetDatabase.SaveAssets();
            Debug.Log("[PolyApp] UI renderer added at index " + idx);
        }

        static void AutoRun()
        {
            try { EnsureUiRenderer(); } catch (Exception e) { Debug.LogWarning("[PolyApp] UI renderer: " + e.Message); }
            try
            {
                if (EditorPrefs.GetBool(DonePrefKey, false))
                {
                    var rdChk = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
                    if (rdChk == null || rdChk.postProcessData != null) return;   // repair below if post-processing data is missing
                }
                // Already set up by hand (assets exist): just remember it.
                if (File.Exists(UrpPath) && File.Exists(ScenePath))
                {
                    var rd0 = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
                    if (rd0 == null || rd0.postProcessData != null) { EditorPrefs.SetBool(DonePrefKey, true); return; }
                }
                if (!CanRunNow()) { EditorApplication.delayCall += AutoRun; return; }
                Run(false);
            }
            catch (Exception e) { Debug.LogError("[PolyApp] Auto setup failed: " + e); }
        }

        [MenuItem("PolyApp/Setup Project")]
        public static void SetupMenu()
        {
            if (!CanRunNow()) { Debug.LogWarning("[PolyApp] Setup skipped: editor is playing, compiling or updating assets."); return; }
            Run(true);
            EnsureUiRenderer();
        }

        // Export codec (also reachable from Claude through the editor link's /menu)
        [MenuItem("PolyApp/Export codec/AV1")] public static void CodecAv1() => SetCodec("av1");
        [MenuItem("PolyApp/Export codec/H.264")] public static void CodecH264() => SetCodec("h264");
        static void SetCodec(string c)
        {
            var app = UnityEngine.Object.FindFirstObjectByType<PolyApp.PolyAppMain>();
            if (app != null) app.SetExportCodec(c);
            else { PlayerPrefs.SetString("polyapp.export.codec", c); PlayerPrefs.Save(); }
            Debug.Log("[PolyApp] Export codec: " + c);
        }

        [MenuItem("PolyApp/Open App Scene")]
        public static void OpenSceneMenu()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (!File.Exists(ScenePath)) { if (CanRunNow()) Run(true); return; }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        static bool CanRunNow()
        {
            return !EditorApplication.isPlayingOrWillChangePlaymode && !EditorApplication.isCompiling && !EditorApplication.isUpdating;
        }

        // ------------------------------------------------------------------ main

        static void Run(bool interactive)
        {
            if (s_Running) return;
            s_Running = true;
            bool ok = true;
            try
            {
                if (PlayerSettings.colorSpace != ColorSpace.Linear) PlayerSettings.colorSpace = ColorSpace.Linear;

                EnsureFolder("Assets/PolyApp");
                EnsureFolder(SettingsDir);

                var rd = EnsureRenderer(ref ok);
                var urp = EnsureUrpAsset(rd);
                AssignPipeline(urp);
                ok &= EnsureScene(interactive);

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                if (ok) EditorPrefs.SetBool(DonePrefKey, true);
                Debug.Log(ok ? "[PolyApp] Project setup complete (URP, Linear, scene)." : "[PolyApp] Project setup finished with warnings; see log. Use PolyApp > Setup Project to retry.");
            }
            catch (Exception e)
            {
                Debug.LogError("[PolyApp] Setup failed: " + e);
            }
            finally { s_Running = false; }
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            string leaf = Path.GetFileName(path);
            if (!AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }

        // ------------------------------------------------------------------ renderer

        static UniversalRendererData EnsureRenderer(ref bool ok)
        {
            var rd = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
            if (rd == null)
            {
                rd = ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(rd, RendererPath);
                // Forward+ (RenderingMode.ForwardPlus == 2). Done through the serialized field so it compiles on any 17.x.
                var so = new SerializedObject(rd);
                var p = so.FindProperty("m_RenderingMode");
                if (p != null) { p.intValue = 2; so.ApplyModifiedPropertiesWithoutUndo(); }
                else Debug.LogWarning("[PolyApp] m_RenderingMode not found on UniversalRendererData; leaving default rendering mode.");
                EditorUtility.SetDirty(rd);
                AssetDatabase.SaveAssets();
            }

            // Post-processing resources: without them URP silently skips every Volume effect (tonemapping, bloom, grading...)
            if (rd.postProcessData == null)
            {
                var ppd = AssetDatabase.LoadAssetAtPath<PostProcessData>("Packages/com.unity.render-pipelines.universal/Runtime/Data/PostProcessData.asset");
                if (ppd == null)
                    foreach (var g in AssetDatabase.FindAssets("t:PostProcessData"))
                    {
                        ppd = AssetDatabase.LoadAssetAtPath<PostProcessData>(AssetDatabase.GUIDToAssetPath(g));
                        if (ppd != null) break;
                    }
                if (ppd != null) { rd.postProcessData = ppd; EditorUtility.SetDirty(rd); Debug.Log("[PolyApp] Post-processing data linked: " + AssetDatabase.GetAssetPath(ppd)); }
                else { ok = false; Debug.LogWarning("[PolyApp] PostProcessData asset not found; looks other than VHS will not show."); }
            }

            // SSAO (type may be internal -> reflection)
            if (!HasFeature(rd, SsaoTypeName))
            {
                var ssaoType = typeof(UniversalRendererData).Assembly.GetType(SsaoTypeName);
                if (ssaoType == null) Debug.LogWarning("[PolyApp] ScreenSpaceAmbientOcclusion type not found; skipping SSAO.");
                else
                {
                    var f = ScriptableObject.CreateInstance(ssaoType) as ScriptableRendererFeature;
                    if (f != null)
                    {
                        f.name = "ScreenSpaceAmbientOcclusion";
                        ConfigureSsao(f);
                        AddFeature(rd, f);
                    }
                }
            }

            // VHS full screen pass
            if (!HasFeature(rd, typeof(FullScreenPassRendererFeature).FullName))
            {
                var mat = EnsureVhsMaterial();
                if (mat == null) { ok = false; Debug.LogWarning("[PolyApp] Shader 'PolyApp/VHS' not available yet; VHS pass not added. Run PolyApp > Setup Project again."); }
                else
                {
                    var fs = ScriptableObject.CreateInstance<FullScreenPassRendererFeature>();
                    fs.name = "PolyVHS";
                    fs.passMaterial = mat;
                    fs.passIndex = 0;
                    fs.injectionPoint = FullScreenPassRendererFeature.InjectionPoint.AfterRenderingPostProcessing;
                    fs.fetchColorBuffer = true;
                    fs.requirements = ScriptableRenderPassInput.Color;
                    AddFeature(rd, fs);
                }
            }

            EditorUtility.SetDirty(rd);
            AssetDatabase.SaveAssets();
            return rd;
        }

        static bool HasFeature(UniversalRendererData rd, string typeFullName)
        {
            foreach (var f in rd.rendererFeatures)
                if (f != null && f.GetType().FullName == typeFullName) return true;
            return false;
        }

        static void ConfigureSsao(ScriptableRendererFeature f)
        {
            var so = new SerializedObject(f);
            var settings = so.FindProperty("m_Settings");
            if (settings == null) { Debug.LogWarning("[PolyApp] SSAO m_Settings not found; default SSAO settings used."); return; }
            SetRel(settings, "Intensity", 0.8f);
            SetRel(settings, "Radius", 0.3f);
            SetRel(settings, "Downsample", true);
            SetRel(settings, "AfterOpaque", false);
            SetRel(settings, "Source", 1);   // DepthNormals
            SetRel(settings, "Samples", 1);  // Medium
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static void SetRel(SerializedProperty parent, string name, object value)
        {
            var p = parent.FindPropertyRelative(name);
            if (p == null) return;
            SetProp(p, value);
        }

        static void SetProp(SerializedProperty p, object value)
        {
            switch (p.propertyType)
            {
                case SerializedPropertyType.Boolean: p.boolValue = Convert.ToBoolean(value); break;
                case SerializedPropertyType.Float: p.floatValue = Convert.ToSingle(value); break;
                case SerializedPropertyType.Integer:
                case SerializedPropertyType.Enum:
                case SerializedPropertyType.LayerMask: p.intValue = Convert.ToInt32(value); break;
            }
        }

        static void AddFeature(UniversalRendererData rd, ScriptableRendererFeature f)
        {
            AssetDatabase.AddObjectToAsset(f, rd);
            rd.rendererFeatures.Add(f);

            string guid; long localId;
            if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(f, out guid, out localId))
            {
                var so = new SerializedObject(rd);
                var map = so.FindProperty("m_RendererFeatureMap");
                if (map != null)
                {
                    map.arraySize++;
                    map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
                else Debug.LogWarning("[PolyApp] m_RendererFeatureMap not found; renderer feature map not updated.");
            }
            else Debug.LogWarning("[PolyApp] Could not get local file id for " + f.name);

            EditorUtility.SetDirty(f);
            EditorUtility.SetDirty(rd);
            AssetDatabase.SaveAssets();
        }

        static Material EnsureVhsMaterial()
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(VhsMatPath);
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            if (shader == null) { AssetDatabase.ImportAsset(ShaderPath); shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath); }
            if (shader == null) shader = Shader.Find("PolyApp/VHS");
            if (shader == null) return mat; // may be null
            if (mat == null)
            {
                mat = new Material(shader) { name = "PolyApp_VHS" };
                AssetDatabase.CreateAsset(mat, VhsMatPath);
            }
            else if (mat.shader != shader) mat.shader = shader;
            return mat;
        }

        // ------------------------------------------------------------------ URP asset

        static UniversalRenderPipelineAsset EnsureUrpAsset(UniversalRendererData rd)
        {
            var urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(UrpPath);
            if (urp == null)
            {
                urp = UniversalRenderPipelineAsset.Create(rd);
                AssetDatabase.CreateAsset(urp, UrpPath);
            }

            urp.supportsHDR = true;
            urp.msaaSampleCount = 4;
            urp.renderScale = 1f;
            urp.shadowDistance = 12f;
            urp.shadowCascadeCount = 2;

            var so = new SerializedObject(urp);
            SetInt(so, 2048, "m_MainLightShadowmapResolution");
            SetInt(so, 2048, "m_AdditionalLightsShadowmapResolution", "m_AdditionalLightShadowmapResolution");
            SetInt(so, 1, "m_AdditionalLightsRenderingMode");   // PerPixel
            SetInt(so, 1, "m_AdditionalLightShadowsSupported");
            SetInt(so, 1, "m_SoftShadowsSupported");
            SetInt(so, 1, "m_RequireDepthTexture", "m_SupportsCameraDepthTexture");
            SetInt(so, 0, "m_RequireOpaqueTexture", "m_SupportsCameraOpaqueTexture");
            SetInt(so, 1, "m_ColorGradingMode");                 // HDR
            so.ApplyModifiedPropertiesWithoutUndo();

            EditorUtility.SetDirty(urp);
            AssetDatabase.SaveAssets();
            return urp;
        }

        static void SetInt(SerializedObject so, int value, params string[] names)
        {
            foreach (var n in names)
            {
                var p = so.FindProperty(n);
                if (p == null) continue;
                if (p.propertyType == SerializedPropertyType.Boolean) p.boolValue = value != 0;
                else SetProp(p, value);
                return;
            }
        }

        static void AssignPipeline(UniversalRenderPipelineAsset urp)
        {
            if (urp == null) return;
            GraphicsSettings.defaultRenderPipeline = urp;
            int current = QualitySettings.GetQualityLevel();
            int count = QualitySettings.names.Length;
            for (int i = 0; i < count; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                QualitySettings.renderPipeline = urp;
            }
            QualitySettings.SetQualityLevel(Mathf.Clamp(current, 0, count - 1), false);
        }

        // ------------------------------------------------------------------ scene

        static bool EnsureScene(bool interactive)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return false;
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return false;

            Scene scene;
            if (File.Exists(ScenePath)) scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            else scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            bool ok = true;
            var go = GameObject.Find("PolyApp");
            if (go == null) go = new GameObject("PolyApp");

            var type = FindMainType();
            if (type == null)
            {
                Debug.LogWarning("[PolyApp] Type PolyApp.PolyAppMain not found (compile errors?). Scene saved without it; run PolyApp > Setup Project again once the scripts compile.");
                ok = false;
            }
            else if (go.GetComponent(type) == null) go.AddComponent(type);

            if (!EditorSceneManager.SaveScene(scene, ScenePath)) { Debug.LogWarning("[PolyApp] Could not save " + ScenePath); ok = false; }
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            return ok;
        }

        static Type FindMainType()
        {
            var t = Type.GetType("PolyApp.PolyAppMain, Assembly-CSharp");
            if (t != null) return t;
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                try { t = a.GetType("PolyApp.PolyAppMain"); } catch { t = null; }
                if (t != null) return t;
            }
            return null;
        }
    }
}
