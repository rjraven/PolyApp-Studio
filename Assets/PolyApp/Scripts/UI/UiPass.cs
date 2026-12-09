// Captions / titles / fade are drawn by their own camera into a transparent texture and then laid on top of the shot
// camera's FINISHED frame (after shallow focus, motion blur, bloom and the VHS pass), so the text is never blurred.
// Automatic preview renders are composited in endCameraRendering; hand renders call UiPass.After(cam) after cam.Render().
using UnityEngine;
using UnityEngine.Rendering;

namespace PolyApp
{
    public static class UiPass
    {
        public static Camera Cam;   // caption camera (renders only the UI layer)
        public static Camera Main;  // the shot camera it belongs to
        static RenderTexture rt;
        static Material mat;
        static bool hooked;

        public static void Init(Camera ui, Camera main)
        {
            Cam = ui; Main = main;
            if (mat == null) { var sh = Shader.Find("Hidden/PolyApp/UICompose"); if (sh != null) mat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave }; }
            if (!hooked) { RenderPipelineManager.endCameraRendering += OnEnd; hooked = true; }
        }

        public static bool Ready => Cam != null && Main != null && mat != null;

        /// <summary>Point the caption camera at a transparent texture the size of the shot camera's target.</summary>
        public static void Sync()
        {
            if (!Ready) return;
            var t = Main.targetTexture;
            if (t == null) return;
            if (rt == null || rt.width != t.width || rt.height != t.height)
            {
                if (rt != null) { rt.Release(); Object.Destroy(rt); }
                rt = new RenderTexture(t.width, t.height, 16, RenderTextureFormat.ARGB32) { name = "PolyCaptions" };
                rt.Create();
            }
            if (Cam.targetTexture != rt) Cam.targetTexture = rt;
        }

        /// <summary>After a hand-made render of the shot camera: draw the captions and lay them on top.</summary>
        public static void After(Camera main)
        {
            if (!Ready || main != Main || main.targetTexture == null) return;
            Sync();
            Cam.Render(); // composited in OnEnd
        }

        static void OnEnd(ScriptableRenderContext ctx, Camera cam)
        {
            if (cam != Cam || !Ready || rt == null || Main.targetTexture == null) return;
            var cmd = CommandBufferPool.Get("PolyCaptions");
            cmd.Blit(rt, Main.targetTexture, mat);
            ctx.ExecuteCommandBuffer(cmd);
            CommandBufferPool.Release(cmd);
            ctx.Submit();
        }
    }
}
