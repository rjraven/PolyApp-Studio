// Burned-in overlay (captions, title card, label, fade, watermark). ScreenSpaceCamera canvas on the render camera
// so it ends up in the exported video. Legacy uGUI Text + builtin font; no allocations when text is unchanged.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace PolyApp
{
    public class OverlayUI : MonoBehaviour, ICaptionCanvas
    {
        Canvas canvas;
        Text caption, title, sub, label, watermark;
        CanvasGroup titleGroup, labelGroup, fadeGroup;
        GameObject captionGo, titleGo, labelGo, fadeGo, watermarkGo;

        string lastCaption = "", lastTitle = "", lastSub = "", lastLabel = "", lastWatermark = "";
        float lastTitleAlpha = -1f, lastLabelAlpha = -1f, lastFade = -1f;

        public static OverlayUI Create(Camera cam)
        {
            var go = new GameObject("OverlayUI");
            var ui = go.AddComponent<OverlayUI>();
            ui.Build(cam);
            return ui;
        }

        void Build(Camera cam)
        {
            canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            // just past the near clip plane: a wall closer than the canvas would poke through the fade / captions
            canvas.planeDistance = Mathf.Max(0.04f, cam.nearClipPlane + 0.012f);
            canvas.sortingOrder = 100;
            canvas.pixelPerfect = false;

            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080f, 1920f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            capFont = font;
            // [captions] UI material with a correct alpha channel for the caption texture (see PolyUIOverlay.shader)
            var ush = Shader.Find("PolyApp/UIOverlay");
            if (ush != null) uiMat = new Material(ush) { hideFlags = HideFlags.HideAndDontSave };

            // [captions] word-by-word caption layer: highlight bars behind, word glyphs on top (pooled, see Captions.cs)
            capLayer = new GameObject("CaptionLayer", typeof(RectTransform));
            capLayer.transform.SetParent(transform, false);
            Stretch((RectTransform)capLayer.transform);
            barRoot = new GameObject("Bars", typeof(RectTransform)).transform; barRoot.SetParent(capLayer.transform, false); Stretch((RectTransform)barRoot);
            glyphRoot = new GameObject("Words", typeof(RectTransform)).transform; glyphRoot.SetParent(capLayer.transform, false); Stretch((RectTransform)glyphRoot);

            // caption: centre at ~22% from the bottom, 85% wide
            captionGo = MakeText("Caption", out caption, font, 64, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white,
                new Vector2(0.075f, 0.22f), new Vector2(0.925f, 0.22f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(0f, 420f));
            AddOutline(captionGo, 3.5f);

            // title card (big) + subtitle, grouped for a shared alpha
            titleGo = new GameObject("TitleCard", typeof(RectTransform), typeof(CanvasGroup));
            titleGo.transform.SetParent(transform, false);
            Stretch(titleGo.GetComponent<RectTransform>());
            titleGroup = titleGo.GetComponent<CanvasGroup>();
            titleGroup.interactable = false; titleGroup.blocksRaycasts = false;
            var t1 = MakeText("Title", out title, font, 120, FontStyle.Bold, TextAnchor.LowerCenter, Color.white,
                new Vector2(0.08f, 0.5f), new Vector2(0.92f, 0.5f), new Vector2(0.5f, 0f), new Vector2(0f, 12f), new Vector2(0f, 420f));
            t1.transform.SetParent(titleGo.transform, false);
            AddOutline(t1, 4f);
            var t2 = MakeText("Subtitle", out sub, font, 56, FontStyle.Normal, TextAnchor.UpperCenter, new Color(1f, 1f, 1f, 0.92f),
                new Vector2(0.08f, 0.5f), new Vector2(0.92f, 0.5f), new Vector2(0.5f, 1f), new Vector2(0f, -12f), new Vector2(0f, 300f));
            t2.transform.SetParent(titleGo.transform, false);
            AddOutline(t2, 3f);

            // label at the top centre
            labelGo = new GameObject("LabelGroup", typeof(RectTransform), typeof(CanvasGroup));
            labelGo.transform.SetParent(transform, false);
            Stretch(labelGo.GetComponent<RectTransform>());
            labelGroup = labelGo.GetComponent<CanvasGroup>();
            labelGroup.interactable = false; labelGroup.blocksRaycasts = false;
            var l = MakeText("Label", out label, font, 46, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white,
                new Vector2(0.1f, 0.93f), new Vector2(0.9f, 0.93f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(0f, 120f));
            l.transform.SetParent(labelGo.transform, false);
            AddOutline(l, 3f);

            // watermark top-left
            watermarkGo = MakeText("Watermark", out watermark, font, 34, FontStyle.Bold, TextAnchor.UpperLeft, new Color(1f, 1f, 1f, 0.45f),
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(40f, -40f), new Vector2(700f, 70f));
            watermark.horizontalOverflow = HorizontalWrapMode.Overflow;

            // fade: full-screen black, always last (on top)
            fadeGo = new GameObject("Fade", typeof(RectTransform), typeof(CanvasGroup), typeof(Image));
            fadeGo.transform.SetParent(transform, false);
            Stretch(fadeGo.GetComponent<RectTransform>());
            var img = fadeGo.GetComponent<Image>();
            img.color = Color.black;
            img.raycastTarget = false;
            fadeGroup = fadeGo.GetComponent<CanvasGroup>();
            fadeGroup.interactable = false; fadeGroup.blocksRaycasts = false;
            fadeGroup.alpha = 0f;
            titleGo.transform.SetAsLastSibling(); // title / credit card is drawn over the black fade (end credits)

            if (uiMat != null) foreach (var g in GetComponentsInChildren<Graphic>(true)) g.material = uiMat;

            captionGo.SetActive(false);
            titleGo.SetActive(false);
            labelGo.SetActive(false);
            watermarkGo.SetActive(false);
            fadeGo.SetActive(false);
        }

        // ------------------------------------------------------------------ builders

        GameObject MakeText(string name, out Text text, Font font, int size, FontStyle style, TextAnchor align, Color color,
            Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 anchoredPos, Vector2 sizeDelta)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            go.transform.SetParent(transform, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = anchorMin; rt.anchorMax = anchorMax; rt.pivot = pivot;
            rt.anchoredPosition = anchoredPos; rt.sizeDelta = sizeDelta;
            text = go.GetComponent<Text>();
            text.font = font;
            text.fontSize = size;
            text.fontStyle = style;
            text.alignment = align;
            text.color = color;
            text.supportRichText = true;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            text.lineSpacing = 1.0f;
            text.text = "";
            return go;
        }

        static void AddOutline(GameObject go, float dist)
        {
            var o = go.AddComponent<Outline>();
            o.effectColor = new Color(0f, 0f, 0f, 0.95f);
            o.effectDistance = new Vector2(dist, -dist);
            o.useGraphicAlpha = true;
            var s = go.AddComponent<Shadow>();
            s.effectColor = new Color(0f, 0f, 0f, 0.6f);
            s.effectDistance = new Vector2(dist * 0.6f, -dist * 1.6f);
            s.useGraphicAlpha = true;
        }

        static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
        }

        // ------------------------------------------------------------------ public API

        /// <summary>Caption text with uGUI rich text (e.g. &lt;color=#FFD84A&gt;). Empty/null hides it.</summary>
        public void SetCaption(string richText)
        {
            if (caption == null) return;
            if (richText == null) richText = "";
            if (richText == lastCaption) return;
            lastCaption = richText;
            bool show = richText.Length > 0;
            if (show) caption.text = richText;
            if (captionGo.activeSelf != show) captionGo.SetActive(show);
        }

        public void SetTitle(string titleText, string subText, float alpha)
        {
            if (title == null) return;
            if (titleText == null) titleText = "";
            if (subText == null) subText = "";
            bool show = alpha > 0.001f && (titleText.Length > 0 || subText.Length > 0);
            if (titleText != lastTitle) { lastTitle = titleText; title.text = titleText; }
            if (subText != lastSub) { lastSub = subText; sub.text = subText; }
            if (title.gameObject.activeSelf != (titleText.Length > 0)) title.gameObject.SetActive(titleText.Length > 0);
            if (sub.gameObject.activeSelf != (subText.Length > 0)) sub.gameObject.SetActive(subText.Length > 0);
            float a = show ? Mathf.Clamp01(alpha) : 0f;
            if (a != lastTitleAlpha) { lastTitleAlpha = a; titleGroup.alpha = a; }
            if (titleGo.activeSelf != show) titleGo.SetActive(show);
        }

        public void SetLabel(string text, float alpha)
        {
            if (label == null) return;
            if (text == null) text = "";
            bool show = alpha > 0.001f && text.Length > 0;
            if (text != lastLabel) { lastLabel = text; label.text = text; }
            float a = show ? Mathf.Clamp01(alpha) : 0f;
            if (a != lastLabelAlpha) { lastLabelAlpha = a; labelGroup.alpha = a; }
            if (labelGo.activeSelf != show) labelGo.SetActive(show);
        }

        // ------------------------------------------------------------------ [credit] corner credits (text + optional logo)
        public class CreditDraw { public string text, corner, logo; public float size, alpha; public int slot; }
        class CreditObj { public GameObject go; public CanvasGroup grp; public Text text; public RawImage img; public RectTransform trt, irt; public string lastKey; }
        readonly List<CreditObj> credObjs = new List<CreditObj>();
        static readonly Dictionary<string, Texture2D> logoTex = new Dictionary<string, Texture2D>();

        static Texture2D LoadLogo(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (logoTex.TryGetValue(name, out var cached) && cached != null) return cached;
            Texture2D tex = null;
            try
            {
                string[] paths =
                {
                    System.IO.Path.Combine(Application.dataPath, "..", "ASHEN VILLAGE ANIME", "assets", name + "_logo.png"),
                    System.IO.Path.Combine(Application.dataPath, "StreamingAssets", name + "_logo.png"),
                };
                foreach (var p in paths)
                    if (System.IO.File.Exists(p))
                    {
                        tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                        tex.LoadImage(System.IO.File.ReadAllBytes(p));
                        tex.filterMode = FilterMode.Trilinear; tex.wrapMode = TextureWrapMode.Clamp;
                        break;
                    }
                if (tex == null) tex = Resources.Load<Texture2D>(name + "_logo");
            }
            catch (System.Exception e) { Debug.LogWarning("[credit] logo load failed: " + e.Message); }
            logoTex[name] = tex;
            return tex;
        }

        CreditObj MakeCredit()
        {
            var o = new CreditObj();
            o.go = new GameObject("Credit", typeof(RectTransform), typeof(CanvasGroup));
            o.go.transform.SetParent(transform, false);
            Stretch((RectTransform)o.go.transform);
            o.grp = o.go.GetComponent<CanvasGroup>(); o.grp.interactable = false; o.grp.blocksRaycasts = false;
            var tgo = MakeText("CreditText", out o.text, capFont != null ? capFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"), 42, FontStyle.Bold,
                TextAnchor.MiddleLeft, Color.white, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero, new Vector2(1400f, 120f));
            tgo.transform.SetParent(o.go.transform, false);
            o.text.horizontalOverflow = HorizontalWrapMode.Overflow;
            AddOutline(tgo, 2.5f);
            if (uiMat != null) o.text.material = uiMat;
            o.trt = (RectTransform)tgo.transform;
            var igo = new GameObject("CreditLogo", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
            igo.transform.SetParent(o.go.transform, false);
            o.img = igo.GetComponent<RawImage>(); o.img.raycastTarget = false; o.img.color = Color.white;
            o.irt = (RectTransform)igo.transform;
            // just under the black fade (the fade stays on top)
            if (fadeGo != null) o.go.transform.SetSiblingIndex(fadeGo.transform.GetSiblingIndex());
            o.go.SetActive(false);
            return o;
        }

        public void SetCredits(List<CreditDraw> list)
        {
            int n = list != null ? list.Count : 0;
            for (int i = 0; i < Mathf.Max(n, credObjs.Count); i++)
            {
                if (i >= n) { if (credObjs[i].go.activeSelf) credObjs[i].go.SetActive(false); continue; }
                while (credObjs.Count <= i) credObjs.Add(MakeCredit());
                var o = credObjs[i]; var c = list[i];
                bool show = c.alpha > 0.001f;
                if (o.go.activeSelf != show) o.go.SetActive(show);
                if (!show) continue;
                string key = c.text + "|" + c.corner + "|" + c.size + "|" + c.logo;
                if (key != o.lastKey) { o.lastKey = key; LayoutCredit(o, c); }
                o.grp.alpha = Mathf.Clamp01(c.alpha);
            }
        }

        void LayoutCredit(CreditObj o, CreditDraw c)
        {
            string cn = (c.corner ?? "tl").ToLowerInvariant();
            bool right = cn.Contains("r"), top = cn.StartsWith("t");
            var anchor = new Vector2(right ? 1f : 0f, top ? 1f : 0f);
            float mx = 90f, my = 70f, size = Mathf.Max(10f, c.size);
            var tex = LoadLogo(c.logo);
            float ls = tex != null ? size * 2.6f : 0f;
            float sx = right ? -1f : 1f, sy = top ? -1f : 1f;
            o.text.text = c.text ?? "";
            o.text.fontSize = Mathf.RoundToInt(size);
            o.text.alignment = right ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft;
            o.img.gameObject.SetActive(tex != null);
            float rowH = Mathf.Max(ls, size * 1.6f);
            o.trt.anchorMin = o.trt.anchorMax = anchor;
            o.trt.pivot = new Vector2(right ? 1f : 0f, 0.5f);
            o.trt.sizeDelta = new Vector2(1400f, size * 1.6f);
            float tx = mx + (tex != null ? ls + size * 0.6f : 0f);
            o.trt.anchoredPosition = new Vector2(sx * tx, sy * (my + rowH * 0.5f));
            if (tex != null)
            {
                o.img.texture = tex;
                o.irt.anchorMin = o.irt.anchorMax = anchor;
                o.irt.pivot = new Vector2(right ? 1f : 0f, 0.5f);
                o.irt.sizeDelta = new Vector2(ls, ls);
                o.irt.anchoredPosition = new Vector2(sx * mx, sy * (my + rowH * 0.5f));
            }
        }

        /// <summary>0 = clear, 1 = fully black.</summary>
        // [cut-in] full-frame 2D picture layer (CutInLayer.cs), made on first use, always the first child (under everything)
        CutInLayer cutIn;
        public void SetCutIn(CutInLayer.State s)
        {
            if (s == null) { if (cutIn != null) cutIn.Hide(); return; }
            if (cutIn == null) cutIn = CutInLayer.Create(transform, uiMat, gameObject.layer);
            cutIn.Draw(s);
        }

        public void SetFade(float alpha)
        {
            if (fadeGroup == null) return;
            float a = Mathf.Clamp01(alpha);
            if (a <= 0.001f) a = 0f;
            if (a != lastFade) { lastFade = a; fadeGroup.alpha = a; }
            bool show = a > 0f;
            if (fadeGo.activeSelf != show) fadeGo.SetActive(show);
        }

        // ------------------------------------------------------------------ [captions] word glyphs

        Font capFont; Material uiMat;
        GameObject capLayer; Transform barRoot, glyphRoot;
        class GlyphObj
        {
            public GameObject go; public RectTransform rt; public Text text; public Outline outline, glow; public Shadow shadow;
            public string s; public int size = -1; public FontStyle style; public bool left; public Color color, oc, gc; public float od = -1, gd = -1;
        }
        class BarObj { public GameObject go; public RectTransform rt; public Image img; }
        readonly List<GlyphObj> glyphPool = new List<GlyphObj>();
        readonly List<BarObj> barPool = new List<BarObj>();
        Vector2 refCanvas = new Vector2(1080, 1920);

        /// <summary>[bubbles] canvas units (glyph positions) per font unit (glyph sizes): text is sized by the CanvasScaler,
        /// positions are fractions of the reference canvas, so a width from Measure() * TextToCanvas is in position units.</summary>
        public float TextToCanvas(Vector2 canvasSize)
        {
            if (canvas == null) return 1f;
            var pr = canvas.pixelRect; if (pr.width < 1) return 1f;
            return canvas.scaleFactor * canvasSize.x / pr.width;
        }

        public float Measure(string s, int size, FontStyle style)
        {
            if (capFont == null || string.IsNullOrEmpty(s)) return 0;
            capFont.RequestCharactersInTexture(s, size, style);
            float w = 0;
            foreach (char ch in s) if (capFont.GetCharacterInfo(ch, out var ci, size, style)) w += ci.advance;
            return w;
        }

        /// <summary>Draw the caption words (canvas units of the reference canvas `canvasSize`, origin bottom-left).</summary>
        public void SetCaptionGlyphs(List<CapGlyph> glyphs, List<CapBar> bars, Vector2 canvasSize)
        {
            if (capLayer == null) return;
            refCanvas = canvasSize;
            int layer = gameObject.layer;
            for (int i = 0; i < glyphs.Count; i++)
            {
                if (i >= glyphPool.Count) glyphPool.Add(MakeGlyph(layer));
                var o = glyphPool[i]; var g = glyphs[i];
                if (!o.go.activeSelf) o.go.SetActive(true);
                if (o.s != g.text) { o.s = g.text; o.text.text = g.text; }
                if (o.size != g.size) { o.size = g.size; o.text.fontSize = g.size; o.rt.sizeDelta = new Vector2(g.size * 30f, g.size * 2f); }
                if (o.style != g.style) { o.style = g.style; o.text.fontStyle = g.style; }
                if (o.left != g.pivotLeft || o.rt.pivot.x != (g.pivotLeft ? 0f : .5f))
                {
                    o.left = g.pivotLeft; o.rt.pivot = new Vector2(g.pivotLeft ? 0f : .5f, .5f);
                    o.text.alignment = g.pivotLeft ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter;
                }
                if (o.color != g.color) { o.color = g.color; o.text.color = g.color; }
                if (o.oc != g.outline || o.od != g.outlineDist)
                {
                    o.oc = g.outline; o.od = g.outlineDist;
                    o.outline.effectColor = g.outline; o.outline.effectDistance = new Vector2(g.outlineDist, -g.outlineDist);
                    o.shadow.effectColor = new Color(0, 0, 0, .6f * g.outline.a);
                    o.shadow.effectDistance = new Vector2(g.outlineDist * .6f, -g.outlineDist * 1.6f);
                }
                bool glowOn = g.glowDist > 0 && g.glow.a > 0;
                if (o.glow.enabled != glowOn) o.glow.enabled = glowOn;
                if (glowOn && (o.gc != g.glow || o.gd != g.glowDist)) { o.gc = g.glow; o.gd = g.glowDist; o.glow.effectColor = g.glow; o.glow.effectDistance = new Vector2(g.glowDist, -g.glowDist); }
                var a = new Vector2(g.pos.x / refCanvas.x, g.pos.y / refCanvas.y);
                if (o.rt.anchorMin != a) { o.rt.anchorMin = a; o.rt.anchorMax = a; }
                o.rt.anchoredPosition = Vector2.zero;
                o.rt.localRotation = Quaternion.Euler(0, 0, g.rot);
                o.rt.localScale = new Vector3(g.scale.x, g.scale.y, 1);
            }
            for (int i = glyphs.Count; i < glyphPool.Count; i++) if (glyphPool[i].go.activeSelf) glyphPool[i].go.SetActive(false);

            for (int i = 0; i < bars.Count; i++)
            {
                if (i >= barPool.Count) barPool.Add(MakeBar(layer));
                var o = barPool[i]; var b = bars[i];
                if (!o.go.activeSelf) o.go.SetActive(true);
                var a = new Vector2(b.pos.x / refCanvas.x, b.pos.y / refCanvas.y);
                o.rt.anchorMin = a; o.rt.anchorMax = a; o.rt.pivot = new Vector2(b.pivotX, .5f);
                o.rt.anchoredPosition = Vector2.zero; o.rt.sizeDelta = b.size;
                o.rt.localRotation = Quaternion.Euler(0, 0, b.rot);
                if (o.img.color != b.color) o.img.color = b.color;
            }
            for (int i = bars.Count; i < barPool.Count; i++) if (barPool[i].go.activeSelf) barPool[i].go.SetActive(false);
        }

        GlyphObj MakeGlyph(int layer)
        {
            var go = new GameObject("Word", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            go.layer = layer;
            go.transform.SetParent(glyphRoot, false);
            var o = new GlyphObj { go = go, rt = (RectTransform)go.transform, text = go.GetComponent<Text>() };
            o.rt.pivot = new Vector2(.5f, .5f);
            var t = o.text;
            t.font = capFont; t.supportRichText = false; t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Overflow; t.verticalOverflow = VerticalWrapMode.Overflow;
            t.alignment = TextAnchor.MiddleCenter; t.lineSpacing = 1f;
            if (uiMat != null) t.material = uiMat;
            o.outline = go.AddComponent<Outline>(); o.outline.useGraphicAlpha = true;
            o.glow = go.AddComponent<Outline>(); o.glow.useGraphicAlpha = true; o.glow.enabled = false;
            o.shadow = go.AddComponent<Shadow>(); o.shadow.useGraphicAlpha = true;
            return o;
        }

        BarObj MakeBar(int layer)
        {
            var go = new GameObject("Bar", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.layer = layer;
            go.transform.SetParent(barRoot, false);
            var o = new BarObj { go = go, rt = (RectTransform)go.transform, img = go.GetComponent<Image>() };
            o.img.raycastTarget = false;
            if (uiMat != null) o.img.material = uiMat;
            return o;
        }

        public void SetWatermark(string text)
        {
            if (watermark == null) return;
            if (text == null) text = "";
            if (text == lastWatermark) return;
            lastWatermark = text;
            bool show = text.Length > 0;
            if (show) watermark.text = text;
            if (watermarkGo.activeSelf != show) watermarkGo.SetActive(show);
        }
    }
}
