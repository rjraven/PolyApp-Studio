// [video 2026-11-08] Real video clips inside the scene.
//   On the vault screens:  {"t":5,"do":"video","file":"city_burning.mp4","screens":"control_big","until":20,"start":0,"loop":true}
//      screens: "control_big" (one big screen over the office monitor wall, only visible while used) | "control" (the 12
//      small ones) | "hidden" (hidden study) | any part of a SCREEN_* name.
//   Floating panel (hologram / big screen in the air):
//      {"t":5,"do":"video","file":"labs.mp4","pos":[x,y,z],"facing":180,"w":3.2,"h":1.8,"holo":true,"until":20}
//   Files: Documents/PolyApp/Videos/<file>, StreamingAssets/Videos/<file> or a full path. mp4 (H.264) / webm.
//   "tint":[r,g,b] colours the picture (default CCTV blue-white on screens, cyan for holo). The clip's own sound is not used
//   (add music / sfx lines instead). Time-locked: the frame shown = start + (t - t0), so scrubbing and export follow.
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Video;

namespace PolyApp
{
    public partial class Director
    {
        class VidItem
        {
            public Ev e; public float t0, t1, start; public string file, screens; public bool loop, floating, holo;
            public Vector3 pos; public float yaw, w, h; public Color tint;
            public VideoPlayer vp; public RenderTexture rt; public Material mat; public GameObject panel; public GameObject host;
            public readonly Dictionary<Renderer, Material[]> orig = new Dictionary<Renderer, Material[]>();
            public float lastT = -1; public bool active; public double want; public Texture2D img;
        }
        readonly List<VidItem> vids = new List<VidItem>();
        bool videosBuilt;

        static string VideoPath(string f)
        {
            if (string.IsNullOrEmpty(f)) return null;
            if (Path.IsPathRooted(f) && File.Exists(f)) return f;
            var docs = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), "PolyApp", "Videos", f);
            if (File.Exists(docs)) return docs;
            var sa = Path.Combine(Application.streamingAssetsPath, "Videos", f);
            return File.Exists(sa) ? sa : null;
        }

        void ReleaseVideo(VidItem v)
        {
            foreach (var kv in v.orig) if (kv.Key) kv.Key.sharedMaterials = kv.Value;
            var g = GlbWorld.Of(World); if (g != null) foreach (var kv in v.orig) g.ScreenClaims.Remove(kv.Key);
            v.orig.Clear();
            if (v.host) Object.Destroy(v.host); if (v.panel) Object.Destroy(v.panel); if (v.rt) { v.rt.Release(); Object.Destroy(v.rt); } if (v.img) Object.Destroy(v.img); v.img = null;
            v.host = null; v.panel = null; v.rt = null; v.vp = null;
        }

        void BuildVideos()
        {
            videosBuilt = true;
            foreach (var v in vids) ReleaseVideo(v);
            vids.Clear();
            if (M == null) return;
            foreach (var e in M.events)
            {
                if (e.kind != "video" && e.kind != "clip_video" && e.kind != "screen_video" && e.kind != "image" && e.kind != "screen_image") continue;
                string path = VideoPath(e.S("file", null) ?? e.S("name", null));
                if (path == null) { Warnings.Add($"{e.T:0.0}s video: file not found '{e.S("file", "")}' (put it in Documents/PolyApp/Videos)"); continue; }
                var v = new VidItem { e = e, file = path, t0 = e.T, start = e.F("start", 0f), loop = e.d.B("loop", true), screens = e.S("screens", null), holo = e.d.B("holo", false) };
                v.t1 = e.d.Has("until") ? M.ToTime(e.F("until")) : e.T + e.F("dur", 10f);
                if (JsonExt.Vec(e.d.Get("pos")) is Vector3 p) { v.floating = true; v.pos = p; v.yaw = e.F("facing", 0f); v.w = e.F("w", 3.2f); v.h = e.F("h", v.w * 9f / 16f); }
                else if (string.IsNullOrEmpty(v.screens)) v.screens = "control_big";
                var tc = JsonExt.Floats(e.d.Get("tint"));
                v.tint = tc != null && tc.Length >= 3 ? new Color(tc[0], tc[1], tc[2]) : v.holo ? new Color(.55f, .95f, 1f) : v.floating ? Color.white : new Color(.85f, .93f, 1f);
                vids.Add(v);
            }
            // [smooth 2026-11-08] prepare every clip at load (not when it starts): no black gap / delay at a cut or after a jump
            foreach (var v in vids) EnsureVideo(v);
        }

        void EnsureVideo(VidItem v)
        {
            if (v.vp != null || v.img != null) return;
            // [images 2026-11-08] a still picture (png / jpg) on the same screens / floating panels
            string ext = Path.GetExtension(v.file).ToLowerInvariant();
            if (ext == ".png" || ext == ".jpg" || ext == ".jpeg")
            {
                v.img = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = "PolyScreenImage" };
                try { v.img.LoadImage(File.ReadAllBytes(v.file)); } catch { }
                v.img.filterMode = v.img.width <= 256 ? FilterMode.Point : FilterMode.Bilinear; // pixel art stays crisp
                v.rt = null;
            }
            else
            v.rt = new RenderTexture(960, 540, 0) { name = "PolyVideoRT" };
            if (v.img != null) { MakeVideoMaterial(v, v.img); return; }
            v.host = new GameObject("PolyVideo"); v.vp = v.host.AddComponent<VideoPlayer>();
            v.vp.source = VideoSource.Url; v.vp.url = "file://" + v.file.Replace('\\', '/');
            v.vp.renderMode = VideoRenderMode.RenderTexture; v.vp.targetTexture = v.rt; v.vp.audioOutputMode = VideoAudioOutputMode.None;
            // [audio fix 2026-11-08] the clip's own sound must never play (it bypassed Master / pause); sound = sfx lines
            v.vp.controlledAudioTrackCount = 0;
            for (ushort a = 0; a < 8; a++) { v.vp.EnableAudioTrack(a, false); v.vp.SetDirectAudioMute(a, true); v.vp.SetDirectAudioVolume(a, 0f); }
            v.vp.isLooping = v.loop; v.vp.playOnAwake = false; v.vp.skipOnDrop = true; v.vp.waitForFirstFrame = true;
            var vv = v; v.vp.prepareCompleted += p => { p.time = vv.start; p.StepForward(); }; // decode the first frame into the texture now
            v.vp.Prepare();
            MakeVideoMaterial(v, v.rt);
        }

        void MakeVideoMaterial(VidItem v, Texture tex)
        {
            var sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Texture");
            v.mat = new Material(sh) { name = "PolyVideoMat" }; v.mat.mainTexture = tex;
            if (v.mat.HasProperty("_BaseMap")) v.mat.SetTexture("_BaseMap", tex);
            var tint = v.tint; if (v.holo) tint.a = .82f;
            if (v.mat.HasProperty("_BaseColor")) v.mat.SetColor("_BaseColor", tint);
            if (v.holo)
            {
                v.mat.SetFloat("_Surface", 1); v.mat.SetFloat("_Blend", 2); // additive glow
                v.mat.SetOverrideTag("RenderType", "Transparent"); v.mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                v.mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha); v.mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
                v.mat.SetInt("_ZWrite", 0); v.mat.renderQueue = 3000;
            }
            if (v.floating)
            {
                v.panel = GameObject.CreatePrimitive(PrimitiveType.Quad); v.panel.name = "PolyVideoPanel";
                Object.Destroy(v.panel.GetComponent<Collider>());
                v.panel.transform.position = v.pos; v.panel.transform.rotation = Quaternion.Euler(0, v.yaw + 180f, 0); // the picture faces "facing"
                v.panel.transform.localScale = new Vector3(v.w, v.h, 1);
                var r = v.panel.GetComponent<MeshRenderer>(); r.sharedMaterial = v.mat; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (!v.holo)
                {
                    var frame = GameObject.CreatePrimitive(PrimitiveType.Cube); frame.name = "PolyVideoFrame"; Object.Destroy(frame.GetComponent<Collider>());
                    frame.transform.SetParent(v.panel.transform, false); frame.transform.localPosition = new Vector3(0, 0, .03f); frame.transform.localScale = new Vector3(1.04f, 1.07f, .04f);
                    frame.GetComponent<MeshRenderer>().sharedMaterial = WorldKit.Lit(new Color(.06f, .06f, .07f), .5f, 0, null, null);
                }
            }
        }

        /// <summary>[pause fix 2026-11-08] the preview skips Evaluate while paused, so stop every running clip here.</summary>
        /// <summary>Set every frame by PolyAppMain: true while the live preview plays (not exporting, not paused).</summary>
        public static bool PreviewPlaying;
        /// <summary>[smooth] true while a clip on screen is still loading / seeking: the paused preview keeps redrawing until
        /// the right frame is there (before, it drew 2 frames after a jump and stopped -> black or stale screen).</summary>
        public bool VideosBusy
        {
            get
            {
                foreach (var v in vids)
                {
                    if (!v.active || v.vp == null) continue;
                    if (!v.vp.isPrepared || v.vp.frame < 0) return true;
                    if (!v.floating && v.orig.Count == 0) return true;
                    double fr = v.vp.frameRate > 1 ? 1.0 / v.vp.frameRate : .04;
                    if (System.Math.Abs(v.vp.time - v.want) > fr * 1.5) return true;
                }
                return false;
            }
        }
        public void PauseVideos()
        {
            foreach (var v in vids) if (v.vp != null && v.vp.isPlaying) { v.vp.Pause(); v.lastT = -1; }
        }

        void EvalVideos(float t)
        {
            if (!videosBuilt) BuildVideos();
            var g = GlbWorld.Of(World);
            // [jump fix 2026-11-08] release the clips that are OFF first: before, a later clip in the list (e.g. clip 3 after a
            // jump back from 18 s to 9 s) restored the screen's old material AFTER clip 2 had taken it -> black screen.
            foreach (var v in vids)
            {
                bool on = t >= v.t0 && t < v.t1; v.active = on;
                if (on) continue;
                if (v.orig.Count > 0) { foreach (var kv in v.orig) { if (kv.Key) kv.Key.sharedMaterials = kv.Value; g?.ScreenClaims.Remove(kv.Key); } v.orig.Clear(); }
                if (v.panel) v.panel.SetActive(false);
                if (v.vp != null && v.vp.isPlaying) v.vp.Pause();
                v.lastT = -1;
            }
            foreach (var v in vids)
            {
                if (!v.active) continue;
                // a screen still held by another clip's saved material list: take it over cleanly
                if (!v.floating && g != null && v.orig.Count > 0)
                    foreach (var kv in v.orig) if (kv.Key && kv.Key.sharedMaterial != v.mat) { v.orig.Clear(); break; }
                EnsureVideo(v);
                // [smooth] show the clip only once a frame is decoded (an empty texture = the black flash)
                bool hasFrame = v.img != null || (v.vp != null && v.vp.isPrepared && v.vp.frame >= 0);
                if (v.panel) v.panel.SetActive(hasFrame);
                if (hasFrame && !v.floating && g != null && v.orig.Count == 0)
                    foreach (var r in g.Screens(v.screens)) { v.orig[r] = r.sharedMaterials; r.sharedMaterial = v.mat; g.ScreenClaims.Add(r); GlbWorld.MakeScreenUV(r); }
                if (v.img != null) continue; // still picture: nothing to time
                if (!v.vp.isPrepared) { v.lastT = t; continue; }
                double want = v.start + (t - v.t0); double len = v.vp.length;
                if (len > .1) want = v.loop ? want % len : System.Math.Min(want, len - .05);
                v.want = want;
                float dt = v.lastT < 0 ? -1 : t - v.lastT; v.lastT = t;
                // [freeze fix 2026-11-08] the old frame-time guess flipped to "seek every frame" on any hitch -> frozen / black screen.
                // Now: preview playing = let the clip run, resync only on a big drift; export / scrubbing = exact frames.
                bool realtime = PreviewPlaying && dt > 0;
                if (realtime) { if (!v.vp.isPlaying) v.vp.Play(); if (System.Math.Abs(v.vp.time - want) > .5) v.vp.time = want; }
                else
                {
                    if (v.vp.isPlaying) v.vp.Pause();
                    // scrub / export: seek only when the wanted frame changed by more than a frame (seeking every frame = black flicker)
                    double fr = v.vp.frameRate > 1 ? 1.0 / v.vp.frameRate : .04;
                    if (System.Math.Abs(v.vp.time - want) > fr * 1.5) { v.vp.time = want; v.vp.StepForward(); }
                }
            }
        }
    }
}
