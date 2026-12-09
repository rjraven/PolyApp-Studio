// Pose editor: IMGUI overlay on the preview (toolbar, joint dots, ground gizmo, guide arrows, timeline strip, keys).
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PolyApp
{
    public partial class PoseEditor
    {
        enum DragKind { None, Handle, Move, AxisX, AxisZ, Ring, Body, Strip, SpanStart, SpanEnd, SpanBody }
        DragKind drag;
        Vector2 dragStart; bool dragMoved;
        int dragHandle = -1, dragSpan = -1;
        Vector3 dragP0, dragHit0; float dragYaw0, dragAng0, dragT0, dragT1, dragNew0 = float.NaN, dragNew1 = float.NaN;
        string arrowHeld; float arrowNext; bool arrowShift, arrowCtrl;
        int hover = -1; int selSpan = -1;
        Rect toolbarRect, stripRect, helpRect;
        string fromBuf = "", toBuf = "";
        readonly List<(Vector2 p, string dir)> arrows = new List<(Vector2, string)>();

        GUIStyle sBtn, sOn, sLbl, sDot, sTiny; bool stylesOk;
        static readonly Color Cyan = new Color(0.35f, 0.82f, 1f, 0.9f), Orange = new Color(1f, 0.66f, 0.24f, 0.97f), Yellow = new Color(1f, 0.85f, 0.3f, 0.97f),
            Dark = new Color(0.05f, 0.06f, 0.1f, 0.78f), RedA = new Color(1f, 0.33f, 0.3f, 0.95f), BlueA = new Color(0.3f, 0.55f, 1f, 0.95f);

        void Styles()
        {
            if (stylesOk) return;
            sBtn = new GUIStyle(GUI.skin.button) { fontSize = 11, padding = new RectOffset(5, 5, 2, 2), margin = new RectOffset(0, 0, 0, 0) };
            sOn = new GUIStyle(sBtn); sOn.normal.textColor = sOn.hover.textColor = new Color(1f, 0.85f, 0.35f); sOn.fontStyle = FontStyle.Bold;
            sLbl = new GUIStyle(GUI.skin.label) { fontSize = 11, wordWrap = false }; sLbl.normal.textColor = new Color(0.9f, 0.95f, 1f);
            sTiny = new GUIStyle(sLbl) { fontSize = 9 };
            sDot = new GUIStyle(GUI.skin.label) { fontSize = 9, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter }; sDot.normal.textColor = new Color(0.04f, 0.05f, 0.1f);
            stylesOk = true;
        }

        // ---------------- panel layout ----------------
        // The edit controls are NOT drawn over the picture. PolyAppMain hands the whole preview area to
        // LayoutPreview(); the editor takes a side panel (when the picture leaves room beside it, e.g. 9:16) or a band
        // above it (16:9), plus a band below for the help line and the pose timeline, and returns the smaller rect the
        // picture is drawn into.
        Rect panel, full; bool sidePanel;
        const float SideW = 330f;
        // The pose strip has one row per cast member that HAS pose spans (+ the picked one), at most StripMaxRows: a script
        // with a big cast (first_game: many extras) used to get a row for everyone, the strip grew taller than the preview
        // area and the picture was squeezed to nothing (only a dark strip left at the top).
        const int StripMaxRows = 5;
        int stripRowsFrame = -1;
        List<string> StripRows()
        {
            if (stripRowsFrame == Time.frameCount && stripIds.Count > 0) return stripIds;
            stripRowsFrame = Time.frameCount;
            stripIds.Clear();
            if (D == null) return stripIds;
            if (who != null) stripIds.Add(who);
            foreach (var p in D.PoseSpans()) if (stripIds.Count < StripMaxRows && !stripIds.Contains(p.who)) stripIds.Add(p.who);
            if (stripIds.Count == 0) foreach (var id in D.CastIds) { stripIds.Add(id); break; }
            return stripIds;
        }
        float StripH() => 18 + 13 * Mathf.Max(1, StripRows().Count) + 4;

        public Rect LayoutPreview(Rect area)
        {
            full = area;
            if (!On || host == null || D == null || D.M == null) return area;
            Styles();
            var tex = host.PreviewTexture?.Invoke();
            float aspect = tex != null && tex.height > 0 ? tex.width / (float)tex.height : 9f / 16f;
            float bottom = StripH() + 22;
            float imgH = area.height - bottom, imgW = imgH * aspect;
            sidePanel = area.width - imgW >= SideW + 8;
            if (sidePanel)
            {
                panel = new Rect(area.x, area.y, SideW, area.height);
                return new Rect(panel.xMax + 8, area.y, area.width - SideW - 8, area.height - bottom);
            }
            panel = new Rect(area.x, area.y, area.width, 400);
            float h = Toolbar(false) - area.y + 4;
            panel.height = h;
            return new Rect(area.x, area.y + h + 4, area.width, area.height - h - 4 - bottom);
        }

        // ---------------- main ----------------
        public static Rect EditButtonRect; // [paint] the "🎨 Paint" button sits right of it
        void OnGUI()
        {
            if (host == null || D == null || D.M == null) return;
            if (PaintStudio.IsOpen) { EditButtonRect = default; return; } // [paint] the paint studio owns the preview area
            GUI.depth = -50;
            Styles();
            fit = FitRect();
            var e = Event.current;
            Keys(e);
            if (!On)
            {
                // the toggle sits in the grey margin when there is one, otherwise just above the picture's corner
                var pr = host.PreviewRect();
                var br = fit.x - pr.x >= 100 ? new Rect(pr.x + 2, pr.y + 2, 92, 22) : fit.y - pr.y >= 24 ? new Rect(fit.x, fit.y - 24, 92, 22) : new Rect(fit.x + 4, fit.y + 4, 92, 22);
                EditButtonRect = br;
                if (GUI.Button(br, "✎ Edit (E)", sBtn)) Toggle();
                return;
            }
            if (full.width <= 0) full = host.PreviewRect();
            float tbBottom = Toolbar(false);
            toolbarRect = new Rect(panel.x, panel.y, panel.width, (sidePanel ? panel.height : tbBottom - panel.y + 2));
            float sh = StripH();
            stripRect = new Rect(full.x, full.yMax - sh, full.width, sh);
            helpRect = new Rect(full.x, stripRect.y - 20, full.width, 20);

            bool live = Live;
            if (e.isMouse || e.type == EventType.ScrollWheel) Mouse(e, live);
            if (e.type == EventType.Repaint)
            {
                if (live && who != null && Ch != null) DrawGizmos(e.mousePosition);
                DrawStripGraphics();
            }
            StripButtons();
            Fill(toolbarRect, new Color(0.09f, 0.1f, 0.14f, 0.97f));
            Toolbar(true);
            // help line
            string help = msg;
            if (!live) help = host.Busy() ? "Busy (export / voices)…" : "Paused editing while playing — pause (Space) to edit.";
            else if (who == null) help = "Click a character to pose / move her. " + (string.IsNullOrEmpty(msg) ? "" : msg);
            else if (drag == DragKind.Handle && dragHandle >= 0) help = Handles[dragHandle].help;
            else if (hover >= 0) help = Handles[hover].help + "   (Shift = finer, Ctrl = coarser)";
            if (!string.IsNullOrEmpty(help))
            {
                Fill(helpRect, Dark);
                GUI.Label(new Rect(helpRect.x + 6, helpRect.y + 2, helpRect.width - 12, 18), help, sLbl);
            }
        }

        public void Toggle()
        {
            On = !On;
            if (On) { host.Pause?.Invoke(); Say("Edit mode: click a character. Drag dots to pose, the floor ring to move / turn. Esc = deselect."); }
            else { EndSession(); selHandle = -1; }
            Dirty();
        }

        // ---------------- keys ----------------
        void Keys(Event e)
        {
            if (e.type != EventType.KeyDown || GUIUtility.keyboardControl != 0) return;
            if (FreeCam.Flying && FreeCam.IsFlyKey(e.keyCode)) return;   // [free cam] right mouse held: W A S D Q E fly the camera
            if (e.keyCode == KeyCode.E && !e.control && !e.alt) { Toggle(); e.Use(); return; }
            if (!On) return;
            bool cmd = e.control || e.command;
            // Ctrl+Z / Ctrl+Y: unsaved drags undo here; everything else goes through the app-wide history (PolyAppMain)
            if (cmd && e.keyCode == KeyCode.Z && !e.shift && HasUnsavedDraft) { Undo(); e.Use(); return; }
            if (cmd && e.keyCode == KeyCode.S) { SaveFile(); e.Use(); return; }
            if (!Live) return;
            switch (e.keyCode)
            {
                case KeyCode.Escape:
                    if (selHandle >= 0) selHandle = -1; else if (selSpan >= 0) selSpan = -1; else if (who != null) { EndSession(); who = null; Say("Released."); }
                    else return;
                    e.Use(); Dirty(); return;
                case KeyCode.Delete: case KeyCode.Backspace:
                    if (selSpan >= 0) { if (!DeleteEvent(selSpan, out var err)) Say(err); selSpan = -1; }
                    else if (selHandle >= 0) { ResetPart(Handles[selHandle].joint); AutoCommit(); }
                    e.Use(); return;
                case KeyCode.Return: case KeyCode.KeypadEnter: ApplyNow(); e.Use(); return;
                case KeyCode.I: ik = !ik; SavePrefs(); Say(ik ? "IK on: hands and feet reach." : "IK off: hands / feet bend the elbow / knee only."); e.Use(); return;
                case KeyCode.M: if (selHandle >= 0) { if (MirrorPart(Handles[selHandle].joint)) AutoCommit(); } e.Use(); return;
            }
            if (selHandle >= 0)
            {
                string dir = e.keyCode == KeyCode.UpArrow ? "U" : e.keyCode == KeyCode.DownArrow ? "D" : e.keyCode == KeyCode.LeftArrow ? "L" : e.keyCode == KeyCode.RightArrow ? "R" :
                    e.keyCode == KeyCode.PageUp ? "F" : e.keyCode == KeyCode.PageDown ? "N" : null;
                if (dir != null) { if (!keyNudging) PushDraftUndo(); keyNudging = true; Nudge(selHandle, dir, e.shift, cmd); e.Use(); }
            }
        }
        bool keyNudging;

        void ApplyNow()
        {
            if (Commit(out var err)) { } else Say(err);
            host?.FreeCamOff?.Invoke();   // [free cam] an explicit Apply shows the script camera again (the free cam is never saved)
        }

        void AutoCommit()
        {
            if (!autoApply || !draftDirty) return;
            if (!Commit(out var err)) Say(err);
        }

        void ArrowRepeat()
        {
            if (keyNudging && !Input.anyKey) { keyNudging = false; AutoCommit(); }
            if (arrowHeld == null || selHandle < 0) return;
            if (Time.realtimeSinceStartup >= arrowNext) { Nudge(selHandle, arrowHeld, arrowShift, arrowCtrl); arrowNext = Time.realtimeSinceStartup + 0.07f; }
        }

        // ---------------- mouse ----------------
        void Mouse(Event e, bool live)
        {
            var m = e.mousePosition;
            var type = e.rawType;
            if (type == EventType.MouseUp)
            {
                if (arrowHeld != null) { arrowHeld = null; AutoCommit(); e.Use(); return; }
                if (drag != DragKind.None) { EndDrag(m); e.Use(); }
                return;
            }
            if (type == EventType.MouseDrag && drag != DragKind.None) { DoDrag(e, m); e.Use(); return; }
            if (type == EventType.ScrollWheel && live && selHandle >= 0 && Handles[selHandle].kind != HKind.Swing && fit.Contains(m) && !toolbarRect.Contains(m))
            { PushDraftUndo(); Nudge(selHandle, e.delta.y < 0 ? "F" : "N", e.shift, e.control); AutoCommitLater(); e.Use(); return; }
            if (type != EventType.MouseDown || e.button != 0) return;
            if (live && stripRect.Contains(m)) { dragStart = m; dragMoved = false; StripDown(m); e.Use(); return; }
            if (!fit.Contains(m) || toolbarRect.Contains(m)) return;
            if (!live) return;
            dragStart = m; dragMoved = false;
            if (helpRect.Contains(m)) return;

            if (who != null && Ch != null && draft != null)
            {
                // guide arrows of the selected dot
                foreach (var a in arrows)
                    if ((a.p - m).sqrMagnitude < 11 * 11)
                    { PushDraftUndo(); arrowHeld = a.dir; arrowShift = e.shift; arrowCtrl = e.control; Nudge(selHandle, a.dir, e.shift, e.control); arrowNext = Time.realtimeSinceStartup + 0.35f; e.Use(); return; }
                // joint dots
                int h = HitHandle(m);
                if (h >= 0) { selHandle = h; dragHandle = h; drag = DragKind.Handle; ikTargetSet = false; tipLocal.Clear(); PushDraftUndo(); e.Use(); return; }
                // ground gizmo
                var k = HitGround(m);
                if (k != DragKind.None)
                {
                    PushDraftUndo(); drag = k; dragP0 = RootPos; dragYaw0 = RootYaw;
                    FloorHit(m, RootPos.y, out dragHit0);
                    dragAng0 = Mathf.Atan2(dragHit0.x - dragP0.x, dragHit0.z - dragP0.z) * Mathf.Rad2Deg;
                    e.Use(); return;
                }
            }
            // characters
            string hitId = PickCharacter(m);
            if (hitId != null)
            {
                if (hitId != who) { EndSession(); who = hitId; selHandle = -1; Say($"{hitId} picked. Drag the dots to pose, the floor ring to move / turn."); }
                else { PushDraftUndo(); drag = DragKind.Body; dragP0 = RootPos; FloorHit(m, RootPos.y, out dragHit0); }
                e.Use(); Dirty(); return;
            }
            // empty space
            if (selHandle >= 0) selHandle = -1;
            else if (who != null) { EndSession(); who = null; Say("Released. Click a character to edit."); }
            e.Use(); Dirty();
        }

        float commitLaterAt = -1;
        void AutoCommitLater() { commitLaterAt = Time.realtimeSinceStartup + 0.5f; }
        void LateUpdate() { if (commitLaterAt > 0 && Time.realtimeSinceStartup >= commitLaterAt) { commitLaterAt = -1; AutoCommit(); } }

        void DoDrag(Event e, Vector2 m)
        {
            if (!dragMoved && (m - dragStart).sqrMagnitude < 9) return;
            dragMoved = true;
            float k = sens * Mod(e.shift, e.control);
            switch (drag)
            {
                case DragKind.Handle: DragHandle(dragHandle, e.delta, e.alt, e.shift, e.control); break;
                case DragKind.Move: case DragKind.Body: case DragKind.AxisX: case DragKind.AxisZ:
                    {
                        if (!FloorHit(m, dragP0.y, out var hit)) break;
                        var dv = (hit - dragHit0) * Mathf.Min(1f, k * 1.6f);
                        if (drag == DragKind.AxisX) dv.z = 0; else if (drag == DragKind.AxisZ) dv.x = 0;
                        SetPlace(dragP0 + dv, !e.alt);
                        break;
                    }
                case DragKind.Ring:
                    {
                        if (!FloorHit(m, dragP0.y, out var hit)) break;
                        float ang = Mathf.Atan2(hit.x - dragP0.x, hit.z - dragP0.z) * Mathf.Rad2Deg;
                        SetYaw(dragYaw0 + Mathf.DeltaAngle(dragAng0, ang) * Mathf.Clamp(k * 2.5f, 0.05f, 1f), !e.alt);
                        break;
                    }
                case DragKind.Strip: host.SetT(TimeAtX(m.x)); break;
                case DragKind.SpanStart: dragNew0 = Mathf.Min(TimeAtX(m.x), dragT1 - 0.1f); break;
                case DragKind.SpanEnd: dragNew1 = Mathf.Max(TimeAtX(m.x), dragT0 + 0.1f); break;
                case DragKind.SpanBody: dragNew0 = Mathf.Max(0, dragT0 + TimeAtX(m.x) - TimeAtX(dragStart.x)); break;
            }
            Dirty();
        }

        void EndDrag(Vector2 m)
        {
            var k = drag; drag = DragKind.None;
            switch (k)
            {
                case DragKind.Handle: case DragKind.Move: case DragKind.AxisX: case DragKind.AxisZ: case DragKind.Ring: case DragKind.Body:
                    guides.Clear();
                    if (dragMoved) AutoCommit();
                    else if (k == DragKind.Body) selHandle = -1;
                    break;
                case DragKind.SpanStart: case DragKind.SpanEnd: case DragKind.SpanBody:
                    if (dragMoved)
                    {
                        if (!Retime(dragSpan, k == DragKind.SpanEnd ? float.NaN : dragNew0, k == DragKind.SpanEnd ? dragNew1 : float.NaN, out var err)) Say(err);
                    }
                    else SelectSpan(dragSpan);
                    dragNew0 = dragNew1 = float.NaN;
                    break;
            }
            Dirty();
        }

        int HitHandle(Vector2 m)
        {
            int best = -1; float bd = 12 * 12;
            for (int i = 0; i < Handles.Length; i++)
            {
                if (!ToGui(HandlePos(i), out var g)) continue;
                float d = (g - m).sqrMagnitude;
                if (d < bd) { bd = d; best = i; }
            }
            return best;
        }

        float RingR => 0.5f * Scale;

        DragKind HitGround(Vector2 m)
        {
            var c = RootPos; float yaw = RootYaw * Mathf.Deg2Rad;
            // facing handle
            if (ToGui(c + new Vector3(Mathf.Sin(yaw), 0, Mathf.Cos(yaw)) * RingR, out var fh) && (fh - m).sqrMagnitude < 11 * 11) return DragKind.Ring;
            // axis arrows
            if (SegHit(c + Vector3.right * (RingR + 0.05f), c + Vector3.right * (RingR + 0.32f), m) || SegHit(c - Vector3.right * (RingR + 0.05f), c - Vector3.right * (RingR + 0.32f), m)) return DragKind.AxisX;
            if (SegHit(c + Vector3.forward * (RingR + 0.05f), c + Vector3.forward * (RingR + 0.32f), m) || SegHit(c - Vector3.forward * (RingR + 0.05f), c - Vector3.forward * (RingR + 0.32f), m)) return DragKind.AxisZ;
            // ring
            Vector2 prev = default; bool has = false;
            for (int i = 0; i <= 36; i++)
            {
                float a = i / 36f * Mathf.PI * 2;
                if (!ToGui(c + new Vector3(Mathf.Sin(a), 0, Mathf.Cos(a)) * RingR, out var g)) { has = false; continue; }
                if (has && DistSeg(m, prev, g) < 6) return DragKind.Ring;
                prev = g; has = true;
            }
            // shadow disc
            if (FloorHit(m, c.y, out var hp) && Vector2.Distance(new Vector2(hp.x, hp.z), new Vector2(c.x, c.z)) < RingR * 0.75f) return DragKind.Move;
            return DragKind.None;
        }

        bool SegHit(Vector3 a, Vector3 b, Vector2 m) => ToGui(a, out var ga) && ToGui(b, out var gb) && DistSeg(m, ga, gb) < 8;

        static float DistSeg(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a; float L = ab.sqrMagnitude; if (L < 1e-6f) return (p - a).magnitude;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / L);
            return (p - (a + ab * t)).magnitude;
        }

        string PickCharacter(Vector2 m)
        {
            var d = D; if (d == null || !Cam) return null;
            var ray = GuiRay(m);
            string best = null; float bd = float.MaxValue;
            foreach (var id in d.CastIds)
            {
                var c = d.CharacterOf(id); if (c == null || !c.gameObject.activeInHierarchy) continue;
                bool vis = false; foreach (var r in c.Renderers) if (r && r.enabled) { vis = true; break; }
                if (!vis) continue;
                Vector3 a = c.transform.position + Vector3.up * 0.1f, b = c.Head ? c.Head.position + Vector3.up * 0.1f : c.transform.position + Vector3.up * c.Height;
                if (c.Hips) a = Vector3.Lerp(a, c.Hips.position, 0.0f);
                float dist = RaySegDist(ray, a, b, out float along);
                if (dist < 0.24f * (c.Height / 1.86f) && along < bd) { bd = along; best = id; }
            }
            return best;
        }

        static float RaySegDist(Ray r, Vector3 a, Vector3 b, out float along)
        {
            Vector3 u = r.direction, v = b - a, w0 = r.origin - a;
            float bb = Vector3.Dot(u, v), c = Vector3.Dot(v, v), dd = Vector3.Dot(u, w0), ee = Vector3.Dot(v, w0);
            float den = c - bb * bb, tc;
            tc = den < 1e-6f ? ee / Mathf.Max(c, 1e-6f) : (ee - bb * dd) / den;
            tc = Mathf.Clamp01(tc);
            Vector3 q = a + v * tc;
            along = Mathf.Max(0, Vector3.Dot(q - r.origin, u));
            return (r.origin + u * along - q).magnitude;
        }

        // ---------------- gizmo drawing ----------------
        static Material lineMat;

        static void GLBegin()
        {
            if (!lineMat)
            {
                var sh = Shader.Find("Hidden/Internal-Colored");
                lineMat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
                lineMat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha); lineMat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                lineMat.SetInt("_Cull", (int)CullMode.Off); lineMat.SetInt("_ZWrite", 0); lineMat.SetInt("_ZTest", (int)CompareFunction.Always);
            }
            lineMat.SetPass(0);
            GL.PushMatrix(); GL.LoadPixelMatrix(0, Screen.width, Screen.height, 0);
        }
        static void GLEnd() { GL.PopMatrix(); }

        static void GLine(Vector2 a, Vector2 b, float w, Color c)
        {
            var d = b - a; float L = d.magnitude; if (L < 1e-3f) return;
            var n = new Vector2(-d.y, d.x) / L * (w * 0.5f);
            GL.Begin(GL.QUADS); GL.Color(c);
            GL.Vertex3(a.x + n.x, a.y + n.y, 0); GL.Vertex3(b.x + n.x, b.y + n.y, 0); GL.Vertex3(b.x - n.x, b.y - n.y, 0); GL.Vertex3(a.x - n.x, a.y - n.y, 0);
            GL.End();
        }
        static void GDash(Vector2 a, Vector2 b, float w, Color c)
        {
            float L = (b - a).magnitude; int n = Mathf.Max(1, (int)(L / 8));
            for (int i = 0; i < n; i += 2) GLine(Vector2.Lerp(a, b, i / (float)n), Vector2.Lerp(a, b, Mathf.Min(1, (i + 1) / (float)n)), w, c);
        }
        static void GDisc(Vector2 c, float r, Color col)
        {
            GL.Begin(GL.TRIANGLES); GL.Color(col);
            for (int i = 0; i < 20; i++)
            {
                float a0 = i / 20f * Mathf.PI * 2, a1 = (i + 1) / 20f * Mathf.PI * 2;
                GL.Vertex3(c.x, c.y, 0); GL.Vertex3(c.x + Mathf.Cos(a0) * r, c.y + Mathf.Sin(a0) * r, 0); GL.Vertex3(c.x + Mathf.Cos(a1) * r, c.y + Mathf.Sin(a1) * r, 0);
            }
            GL.End();
        }
        static void GCircle(Vector2 c, float r, float w, Color col)
        {
            for (int i = 0; i < 24; i++)
            {
                float a0 = i / 24f * Mathf.PI * 2, a1 = (i + 1) / 24f * Mathf.PI * 2;
                GLine(c + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * r, c + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * r, w, col);
            }
        }
        static void GArrow(Vector2 a, Vector2 b, float w, Color c, float head = 9)
        {
            var d = b - a; float L = d.magnitude; if (L < 2) return; d /= L;
            var n = new Vector2(-d.y, d.x);
            GLine(a, b - d * head * 0.7f, w, c);
            GL.Begin(GL.TRIANGLES); GL.Color(c);
            GL.Vertex3(b.x, b.y, 0); var p1 = b - d * head + n * head * 0.55f; var p2 = b - d * head - n * head * 0.55f;
            GL.Vertex3(p1.x, p1.y, 0); GL.Vertex3(p2.x, p2.y, 0);
            GL.End();
        }

        void World3Line(Vector3 a, Vector3 b, float w, Color c, bool dashed = false)
        {
            if (ToGui(a, out var ga) && ToGui(b, out var gb)) { if (dashed) GDash(ga, gb, w, c); else GLine(ga, gb, w, c); }
        }

        static readonly int[][] Bonelines =
        {
            new[] { PoseJoints.Hips, PoseJoints.Spine }, new[] { PoseJoints.Spine, PoseJoints.Chest }, new[] { PoseJoints.Chest, PoseJoints.Neck }, new[] { PoseJoints.Neck, PoseJoints.Head },
            new[] { PoseJoints.LCl, PoseJoints.LSh }, new[] { PoseJoints.RCl, PoseJoints.RSh },
            new[] { PoseJoints.LSh, PoseJoints.LEl }, new[] { PoseJoints.LEl, PoseJoints.LWr }, new[] { PoseJoints.RSh, PoseJoints.REl }, new[] { PoseJoints.REl, PoseJoints.RWr },
            new[] { PoseJoints.LHip, PoseJoints.LKnee }, new[] { PoseJoints.LKnee, PoseJoints.LAnk }, new[] { PoseJoints.RHip, PoseJoints.RKnee }, new[] { PoseJoints.RKnee, PoseJoints.RAnk },
        };

        void DrawGizmos(Vector2 mouse)
        {
            var ch = Ch;
            hover = drag == DragKind.None ? HitHandle(mouse) : -1;
            var labels = new List<(Vector2, string, int)>();
            arrows.Clear();
            GLBegin();
            try
            {
                var c = RootPos; float yaw = RootYaw * Mathf.Deg2Rad; float R = RingR;
                bool moving = drag == DragKind.Move || drag == DragKind.Body || drag == DragKind.AxisX || drag == DragKind.AxisZ;
                // selection brackets
                var pts = new List<Vector2>();
                for (int i = 0; i < Handles.Length; i++) if (ToGui(HandlePos(i), out var g)) pts.Add(g);
                if (ToGui(c, out var gf)) pts.Add(gf);
                if (pts.Count > 1)
                {
                    float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
                    foreach (var p in pts) { x0 = Mathf.Min(x0, p.x); y0 = Mathf.Min(y0, p.y); x1 = Mathf.Max(x1, p.x); y1 = Mathf.Max(y1, p.y); }
                    x0 -= 14; y0 -= 14; x1 += 14; y1 += 8; float L = Mathf.Min(16, (x1 - x0) * 0.3f);
                    var col = new Color(1f, 0.85f, 0.3f, 0.7f);
                    GLine(new Vector2(x0, y0), new Vector2(x0 + L, y0), 2, col); GLine(new Vector2(x0, y0), new Vector2(x0, y0 + L), 2, col);
                    GLine(new Vector2(x1, y0), new Vector2(x1 - L, y0), 2, col); GLine(new Vector2(x1, y0), new Vector2(x1, y0 + L), 2, col);
                    GLine(new Vector2(x0, y1), new Vector2(x0 + L, y1), 2, col); GLine(new Vector2(x0, y1), new Vector2(x0, y1 - L), 2, col);
                    GLine(new Vector2(x1, y1), new Vector2(x1 - L, y1), 2, col); GLine(new Vector2(x1, y1), new Vector2(x1, y1 - L), 2, col);
                }
                // ground: shadow disc, ring, facing handle, X / Z arrows
                if (ToGui(c, out var gc))
                {
                    GL.Begin(GL.TRIANGLES); GL.Color(new Color(0, 0, 0, moving ? 0.42f : 0.28f));
                    Vector2 prev = default; bool has = false;
                    for (int i = 0; i <= 28; i++)
                    {
                        float a = i / 28f * Mathf.PI * 2;
                        if (!ToGui(c + new Vector3(Mathf.Sin(a), 0, Mathf.Cos(a)) * R * 0.72f, out var g)) { has = false; continue; }
                        if (has) { GL.Vertex3(gc.x, gc.y, 0); GL.Vertex3(prev.x, prev.y, 0); GL.Vertex3(g.x, g.y, 0); }
                        prev = g; has = true;
                    }
                    GL.End();
                    var ringCol = drag == DragKind.Ring ? Yellow : new Color(1, 1, 1, 0.75f);
                    for (int i = 0; i < 48; i++)
                    {
                        float a0 = i / 48f * Mathf.PI * 2, a1 = (i + 1) / 48f * Mathf.PI * 2;
                        World3Line(c + new Vector3(Mathf.Sin(a0), 0, Mathf.Cos(a0)) * R, c + new Vector3(Mathf.Sin(a1), 0, Mathf.Cos(a1)) * R, 2, ringCol);
                    }
                    var fdir = new Vector3(Mathf.Sin(yaw), 0, Mathf.Cos(yaw));
                    if (ToGui(c + fdir * R * 0.3f, out var fa) && ToGui(c + fdir * R, out var fb)) { GArrow(fa, fb, 2.5f, Yellow); GDisc(fb, 6, Yellow); }
                    Color xc = drag == DragKind.AxisX ? Yellow : RedA, zc = drag == DragKind.AxisZ ? Yellow : BlueA;
                    foreach (var s in new[] { 1f, -1f })
                    {
                        if (ToGui(c + Vector3.right * s * (R + 0.05f), out var a1) && ToGui(c + Vector3.right * s * (R + 0.32f), out var b1)) GArrow(a1, b1, 3, xc);
                        if (ToGui(c + Vector3.forward * s * (R + 0.05f), out var a2) && ToGui(c + Vector3.forward * s * (R + 0.32f), out var b2)) GArrow(a2, b2, 3, zc);
                    }
                    if (moving)
                    {
                        World3Line(dragP0, c, 1.5f, new Color(1, 1, 1, 0.8f), true);
                        if (ToGui(dragP0, out var g0)) GCircle(g0, 5, 1.5f, new Color(1, 1, 1, 0.7f));
                        foreach (var gd in guides) { World3Line(gd.a, gd.b, 2, gd.c, true); if (ToGui(gd.b, out var gl)) labels.Add((gl + new Vector2(6, -16), gd.label, -2)); }
                        labels.Add((gc + new Vector2(10, 4), $"x {c.x:0.00}  z {c.z:0.00}", -2));
                    }
                    if (drag == DragKind.Ring) labels.Add((gc + new Vector2(10, 4), $"{Mathf.Repeat(RootYaw + 180, 360) - 180:0}°", -2));
                }
                // bones
                foreach (var bl in Bonelines)
                {
                    var a = B(bl[0]); var b = B(bl[1]);
                    if (a && b) World3Line(a.position, b.position, 1.6f, new Color(0.35f, 0.82f, 1f, 0.45f));
                }
                // dots
                bool focus = selHandle >= 0 || drag == DragKind.Handle;
                for (int i = 0; i < Handles.Length; i++)
                {
                    if (!ToGui(HandlePos(i), out var g)) continue;
                    bool act = drag == DragKind.Handle && dragHandle == i, sel = selHandle == i, hov = hover == i;
                    bool posed = draft != null && draft.has[Handles[i].joint];
                    if (focus && !act && !sel && !hov) { GDisc(g, 3.5f, new Color(0.35f, 0.82f, 1f, posed ? 0.7f : 0.4f)); continue; }
                    float r = (Handles[i].label.Length > 1 ? 8 : 8.5f) + (act ? 2 : hov ? 1 : 0);
                    GDisc(g, r + 1.5f, Color.white);
                    bool shoulder = Handles[i].joint == PoseJoints.LCl || Handles[i].joint == PoseJoints.RCl;   // [shoulders] own colour
                    GDisc(g, r, act ? Yellow : sel ? Orange : posed ? new Color(0.55f, 1f, 0.75f, 0.95f) : shoulder ? new Color(1f, 0.55f, 0.9f, 0.95f) : Cyan);
                    labels.Add((g, Handles[i].label, i));
                }
                // IK target
                if (drag == DragKind.Handle && dragHandle >= 0 && Handles[dragHandle].kind != HKind.Swing && ik && ikTargetSet && ToGui(ikTarget, out var tg) && ToGui(HandlePos(dragHandle), out var hg))
                {
                    GDash(hg, tg, 1.5f, Yellow); GCircle(tg, 7, 1.5f, Yellow); GLine(tg - new Vector2(11, 0), tg + new Vector2(11, 0), 1.5f, Yellow); GLine(tg - new Vector2(0, 11), tg + new Vector2(0, 11), 1.5f, Yellow);
                }
                // guide arrows around the selected dot
                if (selHandle >= 0 && drag == DragKind.None && ToGui(HandlePos(selHandle), out var sg))
                {
                    bool deep = Handles[selHandle].kind != HKind.Swing;
                    foreach (var kv in new[] { ("U", new Vector2(0, -1)), ("D", new Vector2(0, 1)), ("L", new Vector2(-1, 0)), ("R", new Vector2(1, 0)), ("F", new Vector2(0.78f, -0.78f)), ("N", new Vector2(-0.78f, 0.78f)) })
                    {
                        if (!deep && (kv.Item1 == "F" || kv.Item1 == "N")) continue;
                        var p = sg + kv.Item2 * 28;
                        arrows.Add((p, kv.Item1));
                        bool held = arrowHeld == kv.Item1;
                        GDisc(p, 9, held ? Yellow : new Color(0.05f, 0.06f, 0.12f, 0.8f)); GCircle(p, 9, 1.5f, Cyan);
                        if (kv.Item1 == "F" || kv.Item1 == "N") labels.Add((p, kv.Item1 == "F" ? "+" : "−", -3));
                        else
                        {
                            var d2 = kv.Item2; var n2 = new Vector2(-d2.y, d2.x);
                            GL.Begin(GL.TRIANGLES); GL.Color(held ? Dark : new Color(0.75f, 0.94f, 1f));
                            var t1 = p + d2 * 5; var t2 = p - d2 * 3 + n2 * 4.5f; var t3 = p - d2 * 3 - n2 * 4.5f;
                            GL.Vertex3(t1.x, t1.y, 0); GL.Vertex3(t2.x, t2.y, 0); GL.Vertex3(t3.x, t3.y, 0); GL.End();
                        }
                    }
                }
            }
            finally { GLEnd(); }
            foreach (var l in labels)
            {
                if (l.Item3 >= 0) GUI.Label(new Rect(l.Item1.x - 12, l.Item1.y - 8, 24, 16), l.Item2, sDot);
                else if (l.Item3 == -3) { var st = new GUIStyle(sDot); st.normal.textColor = Color.white; st.fontSize = 12; GUI.Label(new Rect(l.Item1.x - 10, l.Item1.y - 9, 20, 18), l.Item2, st); }
                else { var sz = sLbl.CalcSize(new GUIContent(l.Item2)); Fill(new Rect(l.Item1.x - 3, l.Item1.y, sz.x + 6, 16), Dark); GUI.Label(new Rect(l.Item1.x, l.Item1.y - 1, sz.x + 4, 18), l.Item2, sLbl); }
            }
        }

        static void Fill(Rect r, Color c) { var o = GUI.color; GUI.color = c; GUI.DrawTexture(r, Texture2D.whiteTexture); GUI.color = o; }

        // ---------------- toolbar ----------------
        float tx, ty; bool tdraw;
        bool Btn(string text, bool on = false, float minW = 0, string tip = null)
        {
            var gc = new GUIContent(text, tip);
            float w = Mathf.Max(minW, sBtn.CalcSize(gc).x + 2);
            if (tx + w > panel.xMax - 4 && tx > panel.x + 6) { tx = panel.x + 4; ty += 23; }
            var r = new Rect(tx, ty, w, 21); tx += w + 3;
            return tdraw && GUI.Button(r, gc, on ? sOn : sBtn);
        }
        void Lbl(string text, float w = 0)
        {
            float ww = w > 0 ? w : sLbl.CalcSize(new GUIContent(text)).x + 2;
            if (tx + ww > panel.xMax - 4 && tx > panel.x + 6) { tx = panel.x + 4; ty += 23; }
            if (tdraw) GUI.Label(new Rect(tx, ty + 2, ww, 18), text, sLbl);
            tx += ww + 3;
        }
        void Gap(float w = 6) { tx += w; }
        void Row() { tx = panel.x + 4; ty += 23; }

        float Toolbar(bool draw)
        {
            tdraw = draw; tx = panel.x + 4; ty = panel.y + 4;
            bool live = Live;
            if (Btn("✎ Edit ✓  (E)", true)) Toggle();
            string nm = who ?? "pick ▸";
            if (Btn(nm + " ▸", false, 0, "Next character")) NextCast();
            if (!live) { return ty + 23; }
            Gap();
            if (Btn("Add on top", addLayer, 0, "The pose is added on top of the playing animation (breathing / idle keep living)")) SetLayer(true);
            if (Btn("Hold exactly", !addLayer, 0, "The joints hold exactly this pose (replace)")) SetLayer(false);
            Gap();
            if (Btn("IK", ik, 0, "Hands / feet reach (the elbow / knee bends by itself). I")) { ik = !ik; SavePrefs(); }
            if (Btn("Undo", false, 0, "Ctrl+Z")) Undo();
            if (Btn("Redo", false, 0, "Ctrl+Y")) Redo();
            if (Btn("✓ Apply", draftDirty, 0, "Write the pose into the script (Enter)")) ApplyNow();
            if (Btn("Save", false, 0, "Write the script file (Ctrl+S)")) SaveFile();
            Row();
            Lbl("Applies to:");
            for (int i = 0; i < SpanLabels.Length; i++)
                if (Btn(SpanLabels[i], (int)span == i)) SetSpan((SpanMode)i);
            if (span == SpanMode.Custom)
            {
                Row();
                Lbl("from");
                if (tdraw) { var nf = GUI.TextField(new Rect(tx, ty, 48, 21), fromBuf); if (nf != fromBuf) { fromBuf = nf; if (TryF(nf, out var v)) customFrom = v; } }
                tx += 51;
                if (Btn("now")) { customFrom = host.GetT(); fromBuf = customFrom.ToString("0.00"); }
                Lbl("to");
                if (tdraw) { var nt = GUI.TextField(new Rect(tx, ty, 48, 21), toBuf); if (nt != toBuf) { toBuf = nt; if (TryF(nt, out var v)) customTo = v; } }
                tx += 51;
                if (Btn("now")) { customTo = host.GetT(); toBuf = customTo.ToString("0.00"); }
                if (tdraw && GUIUtility.keyboardControl == 0) { fromBuf = customFrom.ToString("0.00"); toBuf = customTo.ToString("0.00"); }
            }
            Row();
            Lbl("Blend");
            if (Btn("−")) SetBlend(blend - 0.05f);
            Lbl(blend.ToString("0.00") + " s", 40);
            if (Btn("+")) SetBlend(blend + 0.05f);
            Gap();
            Lbl("Drag speed");
            if (tx + 80 > panel.xMax - 4) Row();
            if (tdraw)
            {
                float ns = GUI.HorizontalSlider(new Rect(tx, ty + 5, 76, 14), sens, 0.05f, 1.5f);
                if (Mathf.Abs(ns - sens) > 1e-4f) { sens = Mathf.Round(ns * 100) / 100; SavePrefs(); }
            }
            tx += 80; Lbl(sens.ToString("0.00"), 30);
            if (Btn("Auto-apply", autoApply, 0, "Write into the script when you let go of a drag")) { autoApply = !autoApply; SavePrefs(); }
            if (who != null)
            {
                Gap();
                int sj = selHandle >= 0 ? Handles[selHandle].joint : -1;
                if (Btn("Mirror", false, 0, "Copy the selected arm / leg to the other side (M)") && sj >= 0) { if (MirrorPart(sj)) AutoCommit(); }
                if (Btn("Reset part", false, 0, "Selected part back to the animation (Del)") && sj >= 0) { ResetPart(sj); AutoCommit(); }
                if (Btn("Reset pose", false, 0, "Whole pose back to the animation")) { ResetAll(); AutoCommit(); }
                // [save to pose] these offsets -> the character's reusable profile pose (PoseEditor.SaveToPose)
                Row();
                if (poseNameFor != who) { poseNameFor = who; poseNameBuf = DefaultPoseName(); }
                Lbl("Pose");
                if (tdraw) { var nb = GUI.TextField(new Rect(tx, ty, 70, 21), poseNameBuf ?? ""); if (nb != poseNameBuf) poseNameBuf = nb; }
                tx += 73;
                string chName = Ch != null ? Ch.Key : who;
                if (Btn($"Save to pose ▸ {chName} {poseNameBuf}", false, 0, "Write the joint offsets you see here into this character's profile pose (profile.json stand.poses.<pose>.joints, backup kept). Reuse it in any script with cast \"stand\": \"<pose>\". Remove this script's manual pose afterwards, or it adds twice."))
                    SaveToPose(poseNameBuf, out _);
                ShoulderBox();
            }
            return ty + 23;
        }

        // ---------------- [shoulders] settings box: raise / lower + forward / back per side (collarbones lCl / rCl) ----------------
        bool shoulderLink = true, shoulderPending; float shoulderUndoAt = -10f;
        void ShoulderBox()
        {
            if (Ch == null || draft == null) return;
            Row();
            Lbl("Shoulders");
            if (Btn("Link L+R", shoulderLink, 0, "Move both shoulders together")) shoulderLink = !shoulderLink;
            if (Btn("Reset", false, 0, "Both shoulders back to the animation"))
            {
                PushDraftUndo(); draft.Clear(PoseJoints.LCl); draft.Clear(PoseJoints.RCl); draftDirty = true; Dirty(); AutoCommit();
            }
            for (int sd = 0; sd < 2; sd++)
            {
                ShoulderGet(sd, out var ra, out var fw);
                Row();
                Lbl(sd == 0 ? "L  raise/lower" : "R  raise/lower", 92);
                float nra = ra, nfw = fw;
                if (tdraw) nra = GUI.HorizontalSlider(new Rect(tx, ty + 5, 90, 14), ra, -30f, 30f);
                tx += 94; Lbl($"{ra:+0;-0;0}°", 34);
                Lbl("fwd/back", 56);
                if (tdraw) nfw = GUI.HorizontalSlider(new Rect(tx, ty + 5, 90, 14), fw, -30f, 30f);
                tx += 94; Lbl($"{fw:+0;-0;0}°", 34);
                if (Mathf.Abs(nra - ra) > 0.05f || Mathf.Abs(nfw - fw) > 0.05f)
                {
                    nra = Mathf.Round(nra); nfw = Mathf.Round(nfw);
                    if (Time.realtimeSinceStartup - shoulderUndoAt > 0.6f) PushDraftUndo();
                    shoulderUndoAt = Time.realtimeSinceStartup;
                    ShoulderSet(sd, nra, nfw);
                    if (shoulderLink) ShoulderSet(1 - sd, nra, nfw);
                    shoulderPending = true;
                }
            }
            // write into the script when the slider is let go (like a drag with Auto-apply)
            if (tdraw && shoulderPending && GUIUtility.hotControl == 0) { shoulderPending = false; AutoCommit(); }
        }

        static bool TryF(string s, out float v) => float.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v);

        void SetLayer(bool add) { if (addLayer == add) return; addLayer = add; SavePrefs(); if (sessionOrder >= 0 || draftDirty) AutoCommitAlways(); }
        void SetSpan(SpanMode m)
        {
            span = m; SavePrefs();
            if (m == SpanMode.Custom && customTo <= customFrom) { customFrom = host.GetT(); customTo = customFrom + 2; }
            if (sessionOrder >= 0) AutoCommitAlways();
        }
        void SetBlend(float b) { blend = Mathf.Clamp(Mathf.Round(b * 100) / 100, 0.02f, 2f); SavePrefs(); if (sessionOrder >= 0) AutoCommitAlways(); }
        void AutoCommitAlways() { if (!autoApply || draft == null) return; draftDirty = true; if (!Commit(out var err)) Say(err); }

        void NextCast()
        {
            var ids = new List<string>(D.CastIds); if (ids.Count == 0) return;
            int i = who != null ? ids.IndexOf(who) : -1;
            EndSession(); who = ids[(i + 1) % ids.Count]; selHandle = -1; Dirty();
        }

        // ---------------- timeline strip ----------------
        float TimeAtX(float x) { float dur = Mathf.Max(0.01f, D.Duration); return Mathf.Clamp((x - stripRect.x - 6) / Mathf.Max(1, stripRect.width - 12), 0, 1) * dur; }
        float XAt(float t) { float dur = Mathf.Max(0.01f, D.Duration); return stripRect.x + 6 + (stripRect.width - 12) * Mathf.Clamp01(t / dur); }

        List<Director.PoseSpanInfo> stripSpans = new List<Director.PoseSpanInfo>();
        List<string> stripIds = new List<string>();

        Rect SpanRect(Director.PoseSpanInfo p, out float x0, out float x1)
        {
            int row = Mathf.Max(0, stripIds.IndexOf(p.who));
            float t0 = p.t0, t1 = float.IsInfinity(p.t1) ? D.Duration : p.t1;
            if (p.order == dragSpan && (drag == DragKind.SpanStart || drag == DragKind.SpanBody) && !float.IsNaN(dragNew0)) { float sh = dragNew0 - t0; t0 = dragNew0; if (drag == DragKind.SpanBody) t1 += sh; }
            if (p.order == dragSpan && drag == DragKind.SpanEnd && !float.IsNaN(dragNew1)) t1 = dragNew1;
            x0 = XAt(t0); x1 = Mathf.Max(x0 + 4, XAt(t1));
            return new Rect(x0, stripRect.y + 17 + row * 13, x1 - x0, 11);
        }

        void RefreshStrip()
        {
            stripRowsFrame = -1; StripRows();
            stripSpans = D.PoseSpans();
            stripSpans.RemoveAll(p => !stripIds.Contains(p.who));   // spans of characters without a row are not drawn
        }

        void DrawStripGraphics()
        {
            RefreshStrip();
            Fill(stripRect, new Color(0.04f, 0.05f, 0.09f, 0.82f));
            // lines
            var cur = D.LineFor(host.GetT());
            foreach (var l in D.M.lines)
            {
                float x0 = XAt(l.start), x1 = XAt(l.end);
                Fill(new Rect(x0, stripRect.y + 4, Mathf.Max(2, x1 - x0 - 1), 8), l == cur ? new Color(0.85f, 0.85f, 0.95f, 0.75f) : new Color(0.6f, 0.6f, 0.7f, 0.4f));
            }
            for (int i = 0; i < stripIds.Count; i++)
                GUI.Label(new Rect(stripRect.x + 2, stripRect.y + 14 + i * 13, 60, 14), stripIds[i], sTiny);
            foreach (var p in stripSpans)
            {
                var r = SpanRect(p, out float x0, out float x1);
                Color c = !p.hasJoints && p.hasAt ? new Color(0.7f, 0.5f, 1f, 0.85f) : p.add ? new Color(0.25f, 0.78f, 0.85f, 0.85f) : new Color(1f, 0.6f, 0.28f, 0.85f);
                // blend ramps
                float bx = Mathf.Max(2, XAt(p.blend) - XAt(0));
                Fill(new Rect(x0 - bx, r.y + 3, bx, r.height - 6), new Color(c.r, c.g, c.b, 0.4f));
                Fill(r, c);
                if (p.order == selSpan) { Fill(new Rect(r.x - 1, r.y - 1, r.width + 2, 1), Yellow); Fill(new Rect(r.x - 1, r.yMax, r.width + 2, 1), Yellow); Fill(new Rect(r.x - 1, r.y, 1, r.height), Yellow); Fill(new Rect(r.xMax, r.y, 1, r.height), Yellow); }
                string tag = p.until == "line" ? "line" : p.until == "moment" ? "•" : p.until == "next_action" ? "→act" : p.hold ? "∞" : p.until == "change" ? "→chg" : "t";
                if (r.width > 18) GUI.Label(new Rect(r.x + 2, r.y - 2, r.width - 2, 14), (p.add ? "+" : "=") + tag, sTiny);
            }
            float px = XAt(host.GetT());
            Fill(new Rect(px - 1, stripRect.y + 1, 2, stripRect.height - 2), Color.white);
        }

        void StripButtons()
        {
            if (selSpan < 0 || !Live) return;
            foreach (var p in stripSpans)
                if (p.order == selSpan)
                {
                    var r = SpanRect(p, out _, out float x1);
                    if (GUI.Button(new Rect(Mathf.Min(x1 + 2, stripRect.xMax - 18), r.y - 2, 16, 14), "✕", sTiny)) { if (!DeleteEvent(p.order, out var err)) Say(err); selSpan = -1; }
                }
        }

        void StripDown(Vector2 m)
        {
            RefreshStrip();
            foreach (var p in stripSpans)
            {
                var r = SpanRect(p, out float x0, out float x1);
                if (m.y < r.y - 2 || m.y > r.yMax + 2) continue;
                if (Mathf.Abs(m.x - x0) < 5) { BeginSpanDrag(p, DragKind.SpanStart); return; }
                if (!float.IsInfinity(p.t1) && Mathf.Abs(m.x - x1) < 5) { BeginSpanDrag(p, DragKind.SpanEnd); return; }
                if (m.x > x0 && m.x < x1) { BeginSpanDrag(p, DragKind.SpanBody); return; }
            }
            drag = DragKind.Strip; selSpan = -1; host.SetT(TimeAtX(m.x));
        }

        void BeginSpanDrag(Director.PoseSpanInfo p, DragKind k)
        {
            drag = k; dragSpan = p.order; dragT0 = p.t0; dragT1 = float.IsInfinity(p.t1) ? D.Duration : p.t1; dragNew0 = dragNew1 = float.NaN;
        }

        void SelectSpan(int order)
        {
            selSpan = order;
            foreach (var p in D.PoseSpans())
                if (p.order == order)
                {
                    float et = D.M.ToTime(p.d.F("t", 0));
                    if (who != p.who) { EndSession(); who = p.who; }
                    host.SetT(et);
                    Say($"Pose {p.who} {p.t0:0.00} → {(float.IsInfinity(p.t1) ? "end" : p.t1.ToString("0.00"))} s ({(p.until ?? (p.hold ? "until changed" : "time"))}). Drag its ends to retime, Del / ✕ removes it.");
                }
        }
    }
}
