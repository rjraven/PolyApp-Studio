// [rbx shape] Paint studio, Roblox characters ONLY (profile "type": "roblox"): tabs Body / Hair / Outfit / Paint.
//   Body   : proportion sliders (height, width, depth, torso, arms, legs, head)
//   Hair   : hair and head items (hat, face item): size, length, up / down, forward / back, left / right, tilt, hide
//   Outfit : pick a piece (or click it with the Fit brush): hide, loosen / tighten, tint, size / move for rigid items, and the
//            FIT BRUSH = click / drag on the outfit to move that area in ONE chosen direction (out, in, up, down, left, right,
//            front, back), "Drag" = the area follows the mouse, "Restore" = takes fit edits back where you rub. Mirror = both sides.
//   Paint  : the normal texture painter (PaintStudio.cs), on the shaped character.
// Everything previews live, every slider has ↺ (back to the original), Ctrl+Z / Ctrl+Y undo / redo, nothing is written until
// "Save body / hair / outfit" (Documents/PolyApp/Characters/<key>/shape.json; the model file is never changed).
// Engine: Character/RbxShape.cs. Other character types never reach this file (kit.rbx is null for them).
// MCP: GET /paint?tab=body|hair|outfit|paint · body=width:1.2,legLen:1.1 · piece=<id> · pset=hide:1,puff:2,size:1.2,len:1.3,
// up:2,fwd:1,side:0,tilt:5,tint:ff8080 · rbxinfo=1 (list every piece + joints) · fit=dir:out,size:70,strength:1,mirror:0,at:0.5:0.45[,to:0.6:0.45] (view fractions
// from the top left) · rbxundo=1 · rbxredo=1 · rbxreset=1 · rbxsave=1 ; the reply has "rbx" (pieces, values, joints).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace PolyApp
{
    public partial class PaintStudio
    {
        RbxShape rxs; string rxKey, rxSavedJson = ""; bool rxDirty, rxPending, rxStroke, rxSkinOpen;
        int rxTab;   // 0 Body, 1 Hair, 2 Outfit, 3 Paint
        int rxUndoHot; readonly List<string> rxUndo = new List<string>(), rxRedo = new List<string>();
        string rxPiece, rxHairOpen;
        bool fitOn; string fitDir = "out"; float fitSize = 70f, fitStrength = 1f; bool fitMirror;
        RbxRig.PieceInfo fitInfo; float fitR; Vector3 fitLast, fitHit; Plane fitPlane; readonly List<RbxShape.Nudge> fitGrab = new List<RbxShape.Nudge>();
        GUIStyle sSec;
        static readonly string[] RxTabs = { "Body", "Hair", "Outfit", "Paint" };
        static readonly string[] RxTabTips = { "Body proportions", "Hair and head items: size and placement", "Outfit pieces: hide, loosen, tint, Fit brush", "Clean up the texture" };

        bool RbxOn => kit != null && kit.rbx != null && rxs != null;
        bool RbxFit => RbxOn && rxTab == 2 && fitOn;

        // ---------------------------------------------------------------- open / apply / undo / save
        void RbxOpen(string k)
        {
            if (kit == null || kit.rbx == null) { RbxForget(); return; }
            if (!(rxs != null && rxKey == k && rxDirty))   // (a paint Save re-opens the same character: unsaved shape edits stay)
            {
                rxs = RbxShape.Load(k) ?? new RbxShape(); rxSavedJson = rxs.ToJson(); rxDirty = false; rxUndo.Clear(); rxRedo.Clear();
                if (rxKey != k) { rxPiece = null; rxTab = 0; }
            }
            rxKey = k; fitInfo = null; rxStroke = false; fitGrab.Clear();
            RbxApply(true);
        }
        void RbxForget() { rxs = null; rxKey = null; rxDirty = rxPending = rxStroke = false; rxUndo.Clear(); rxRedo.Clear(); fitGrab.Clear(); fitInfo = null; }
        string RbxOpenMsg(string k) => File.Exists(RbxShape.PathFor(k))
            ? "Roblox character " + k + ": your saved shape is loaded."
            : "Roblox character " + k + ": Body / Hair / Outfit change the shape, Paint cleans the texture.";

        /// <summary>Show the current shape. final = also refresh picking (slow): when a slider / stroke is released.</summary>
        void RbxApply(bool final)
        {
            if (!RbxOn) return;
            var rig = kit.rbx; rig.Compute(rxs);
            kit.Reshape(rig.pos, rig.nrm, final, rxs.B("height"), rig.minY - rig.minY0);
            foreach (var pi in rig.pieces)
            {
                var st = rxs.Get(pi.id);
                kit.SetPiece(pi.sub, st == null || !st.hide, st != null && pi.kind != "body" && pi.kind != "face" ? st.tint : Color.white);
            }
            rxPending = !final;
        }

        /// <summary>Call BEFORE a change: one undo step per slider drag / click.</summary>
        void RxBegin(bool force = false)
        {
            int hot = GUIUtility.hotControl;
            if (!force && hot != 0 && hot == rxUndoHot) return;
            rxUndoHot = hot; rxUndo.Add(rxs.ToJson()); if (rxUndo.Count > 80) rxUndo.RemoveAt(0); rxRedo.Clear();
        }
        /// <summary>Call AFTER a change. live = still dragging (cheap preview now, picking refreshed on release).</summary>
        void RxChanged(bool live = false)
        {
            rxDirty = rxs.ToJson() != rxSavedJson; confirmClose = confirmReset = false;
            RbxApply(!(live || GUIUtility.hotControl != 0));
        }
        void RbxUndo(bool redo)
        {
            if (!RbxOn) return;
            var from = redo ? rxRedo : rxUndo; var to = redo ? rxUndo : rxRedo; if (from.Count == 0) return;
            to.Add(rxs.ToJson()); string j = from[from.Count - 1]; from.RemoveAt(from.Count - 1);
            rxs = RbxShape.FromJson(j); rxDirty = rxs.ToJson() != rxSavedJson; fitGrab.Clear(); rxStroke = false;
            RbxApply(true); msg = redo ? "Redone." : "Undone.";
        }
        void RbxSave()
        {
            try
            {
                string p = rxs.Save(rxKey); rxSavedJson = rxs.ToJson(); rxDirty = false;
                host?.ReloadCharacters?.Invoke();
                msg = rxs.IsDefault ? "Saved: " + rxKey + " is back to its original shape." : "Shape saved into " + rxKey + " (" + p + "). The characters in your script use it now.";
                host?.Status?.Invoke("Shape saved: " + rxKey);
            }
            catch (Exception ex) { msg = "Could not save the shape: " + ex.Message; Debug.LogError("[Paint] rbx save: " + ex); }
        }

        // ---------------------------------------------------------------- panel
        void Sec(string t)
        {
            if (sSec == null) { sSec = new GUIStyle(sLbl) { fontStyle = FontStyle.Bold, fontSize = 12 }; sSec.normal.textColor = new Color(1f, 0.82f, 0.45f); }
            GUILayout.Space(5); GUILayout.Label(t, sSec);
        }
        static string RxFmt(float v, string unit)
        {
            switch (unit)
            {
                case "%": return Mathf.RoundToInt(v * 100f) + " %";
                case "cm": return (Mathf.Round(v * 10f) / 10f).ToString("0.0", CultureInfo.InvariantCulture) + " cm";
                case "°": return Mathf.RoundToInt(v) + "°";
                default: return Mathf.RoundToInt(v).ToString();
            }
        }
        /// <summary>Label · slider · value · ↺ (back to the original). Sticks to the original value when dragged close to it.</summary>
        float RxSlider(string label, float v, float min, float max, float def, string unit, string tip = null)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent(label, tip), sLbl, GUILayout.Width(96));
            float nv = GUILayout.HorizontalSlider(v, min, max);
            if (nv != v && Mathf.Abs(nv - def) < (max - min) * 0.015f) nv = def;
            GUILayout.Label(RxFmt(nv, unit), sSmall, GUILayout.Width(46));
            bool was = GUI.enabled; GUI.enabled = was && Mathf.Abs(v - def) > 1e-4f;
            if (GUILayout.Button(new GUIContent("↺", "Back to the original"), sBtn, GUILayout.Width(24))) nv = def;
            GUI.enabled = was;
            GUILayout.EndHorizontal();
            return nv;
        }

        /// <summary>The Roblox tabs. Returns true on the Paint tab (the normal paint tools are drawn below by PanelGUI).</summary>
        bool RbxPanelGUI()
        {
            if (GUIUtility.hotControl == 0) rxUndoHot = 0;
            GUILayout.BeginHorizontal();
            for (int i = 0; i < RxTabs.Length; i++)
                if (Btn(RxTabs[i], rxTab == i, 0, RxTabTips[i]) && rxTab != i) { rxTab = i; if (rxPending) RbxApply(true); confirmReset = false; }
            GUILayout.EndHorizontal();
            if (rxTab == 3)
            {
                if (rxDirty) GUILayout.Label("Unsaved body / hair / outfit changes: save them on one of those tabs.", sSmall);
                GUILayout.Space(2); return true;
            }
            var rig = kit.rbx;
            if (rxTab == 0) BodyTabGUI();
            else if (rxTab == 1) HairTabGUI(rig);
            else OutfitTabGUI(rig);
            RbxFooterGUI(rig);
            return false;
        }

        void BodyTabGUI()
        {
            string grp = null;
            foreach (var d in RbxShape.BodyDefs)
            {
                if (d.group != grp) { grp = d.group; Sec(grp); }
                float v = rxs.B(d.key), nv = RxSlider(d.label, v, d.min, d.max, d.def, "%", d.tip);
                if (nv != v) { RxBegin(); rxs.SetB(d.key, nv); RxChanged(); }
            }
        }

        void HideToggle(RbxRig.PieceInfo pi)
        {
            bool h = rxs.Get(pi.id)?.hide ?? false;
            bool nh = GUILayout.Toggle(h, new GUIContent(" Hide this piece", "Not shown and not rendered (the file keeps it)"));
            if (nh != h) { RxBegin(true); rxs.Edit(pi.id).hide = nh; RxChanged(); }
        }

        /// <summary>Size / length / move / tilt of a rigid piece (hair, hat, neck item ...).</summary>
        void PieceXformGUI(RbxRig.PieceInfo pi)
        {
            var st = rxs.Get(pi.id); float size = st?.size ?? 1f, len = st?.len ?? 1f, tilt = st?.tilt ?? 0f; Vector3 mv = st?.move ?? Vector3.zero; float v;
            v = RxSlider("Size", size, 0.5f, 2f, 1f, "%", pi.headItem ? "Grows / shrinks around the head" : "Grows / shrinks around its own middle");
            if (v != size) { RxBegin(); rxs.Edit(pi.id).size = v; RxChanged(); }
            if (pi.kind == "hair")
            {
                v = RxSlider("Length", len, 0.3f, 2.5f, 1f, "%", "Hair below the chin longer / shorter");
                if (v != len) { RxBegin(); rxs.Edit(pi.id).len = v; RxChanged(); }
            }
            v = RxSlider("Up / down", mv.y, -15f, 15f, 0f, "cm");
            if (v != mv.y) { RxBegin(); rxs.Edit(pi.id).move = new Vector3(mv.x, v, mv.z); RxChanged(); }
            v = RxSlider("Forward / back", mv.z, -15f, 15f, 0f, "cm");
            if (v != mv.z) { RxBegin(); rxs.Edit(pi.id).move = new Vector3(mv.x, mv.y, v); RxChanged(); }
            v = RxSlider("Left / right", -mv.x, -10f, 10f, 0f, "cm", "As seen from the front");
            if (v != -mv.x) { RxBegin(); rxs.Edit(pi.id).move = new Vector3(-v, mv.y, mv.z); RxChanged(); }
            v = RxSlider("Tilt", tilt, -45f, 45f, 0f, "°", "+ tips forward, − tips back");
            if (v != tilt) { RxBegin(); rxs.Edit(pi.id).tilt = v; RxChanged(); }
        }

        void HairTabGUI(RbxRig rig)
        {
            // hair first, then hats / face items; one piece open at a time keeps the panel short
            var list = new List<RbxRig.PieceInfo>();
            foreach (var pi in rig.pieces) if (pi.kind == "hair" && pi.rigidBone >= 0) list.Add(pi);
            foreach (var pi in rig.pieces) if (pi.kind == "head" && pi.rigidBone >= 0) list.Add(pi);
            int n = list.Count;
            if (n > 0 && list.Find(x => x.id == rxHairOpen) == null) rxHairOpen = list[0].id;
            GUILayout.Space(4);
            foreach (var pi in list)
            {
                var st = rxs.Get(pi.id); bool open = rxHairOpen == pi.id;
                string t = (open ? "▼ " : "▶ ") + pi.label + (st != null && st.hide ? "  (hidden)" : st != null && !st.IsDefault ? "  •" : "");
                if (Btn(t, open, 0, "• = changed") && !open) rxHairOpen = pi.id;
                if (!open) continue;
                PieceXformGUI(pi); HideToggle(pi); GUILayout.Space(4);
            }
            if (n == 0) GUILayout.Label("This character has no separate hair or head item.", sSmall);
            else GUILayout.Label("Hair, hats and face items also follow \"Head size\" on the Body tab.", sSmall);
        }

        void PieceGrid(RbxRig rig, bool body)
        {
            var list = new List<RbxRig.PieceInfo>();
            foreach (var pi in rig.pieces) if (pi.kind != "face" && (pi.kind == "body") == body) list.Add(pi);
            for (int i = 0; i < list.Count; i += 2)
            {
                GUILayout.BeginHorizontal();
                for (int j = i; j < Mathf.Min(i + 2, list.Count); j++)
                {
                    var pi = list[j]; var st = rxs.Get(pi.id);
                    string t = (body ? pi.label.Replace("Skin: ", "") : pi.label) + (st != null && st.hide ? " (hidden)" : st != null && !st.IsDefault || rxs.NudgeCount(pi.id) > 0 ? " •" : "");
                    if (Btn(t, rxPiece == pi.id, 0, "• = changed")) rxPiece = pi.id;
                }
                GUILayout.EndHorizontal();
            }
        }

        void OutfitTabGUI(RbxRig rig)
        {
            var sel = rig.ById(rxPiece);
            if (sel == null || sel.kind == "face") { sel = null; foreach (var pi in rig.pieces) if (pi.kind == "outfit") { sel = pi; break; } if (sel == null) foreach (var pi in rig.pieces) if (pi.kind != "face") { sel = pi; break; } rxPiece = sel?.id; }
            Sec("Pieces");
            PieceGrid(rig, false);
            if (Btn((rxSkinOpen ? "▼ " : "▶ ") + "Skin under the clothes", sel != null && sel.kind == "body", 0, "Body parts: hide or shrink one when skin pokes through an outfit")) rxSkinOpen = !rxSkinOpen;
            if (rxSkinOpen) PieceGrid(rig, true);
            if (sel == null) { GUILayout.Label("No pieces found.", sSmall); return; }

            Sec(sel.label);
            HideToggle(sel);
            var st = rxs.Get(sel.id); float puff = st?.puff ?? 0f;
            float v = RxSlider(sel.kind == "body" ? "Thicker / thinner" : "Loosen / tighten", puff, -4f, 8f, 0f, "cm", "The whole piece out (+) or in (−) along its surface");
            if (v != puff) { RxBegin(); rxs.Edit(sel.id).puff = v; RxChanged(); }
            if (sel.rigidBone >= 0 && sel.kind == "outfit") PieceXformGUI(sel);
            if (sel.kind != "body")
            {
                Color32 c = st != null ? (Color32)st.tint : new Color32(255, 255, 255, 255);
                GUILayout.BeginHorizontal();
                GUILayout.Label(new GUIContent("Tint", "Multiplies the texture: white = unchanged"), sLbl, GUILayout.Width(52));
                var sw = GUILayoutUtility.GetRect(36, 18, GUILayout.Width(36)); if (Event.current.type == EventType.Repaint) Fill(sw, new Color32(c.r, c.g, c.b, 255));
                GUILayout.FlexibleSpace();
                bool was = GUI.enabled; GUI.enabled = was && (c.r != 255 || c.g != 255 || c.b != 255);
                if (Btn("↺ no tint", false, 80)) { RxBegin(true); rxs.Edit(sel.id).tint = Color.white; RxChanged(); c = new Color32(255, 255, 255, 255); }
                GUI.enabled = was;
                GUILayout.EndHorizontal();
                byte r2 = (byte)Mathf.RoundToInt(Slider("R", c.r, 0, 255)), g2 = (byte)Mathf.RoundToInt(Slider("G", c.g, 0, 255)), b2 = (byte)Mathf.RoundToInt(Slider("B", c.b, 0, 255));
                if (r2 != c.r || g2 != c.g || b2 != c.b) { RxBegin(); rxs.Edit(sel.id).tint = new Color32(r2, g2, b2, 255); RxChanged(); }
            }

            // ---- Fit brush ----
            Sec("Fit brush");
            if (BigBtn(fitOn ? "✋ Fit brush is ON — click / drag on the outfit" : "✋ Turn the Fit brush on", "Moves the area you click in the chosen direction. Works on any piece you click.")) fitOn = !fitOn;
            if (!fitOn) { GUILayout.Label("Fits or expands one area of an outfit, in a direction you choose.", sSmall); return; }
            GUILayout.Label("Direction", sLbl);
            GUILayout.BeginHorizontal();
            DirBtn("out", "Out", "Away from the body"); DirBtn("in", "In", "Toward the body"); DirBtn("drag", "Drag", "The area follows the mouse"); DirBtn("restore", "Restore", "Takes fit edits back where you rub");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            DirBtn("up", "▲ Up", null); DirBtn("down", "▼ Down", null); DirBtn("left", "◀ Left", "As seen from the front"); DirBtn("right", "Right ▶", "As seen from the front");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            DirBtn("front", "Front", "Toward the character's front"); DirBtn("back", "Back", "Toward the character's back");
            GUILayout.EndHorizontal();
            fitSize = Slider("Size", fitSize, 12, 260);
            if (fitDir != "drag" && fitDir != "restore")
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(new GUIContent("Strength", "How far one click moves the middle of the area"), sLbl, GUILayout.Width(70));
                fitStrength = GUILayout.HorizontalSlider(fitStrength, 0.2f, 5f);
                GUILayout.Label(RxFmt(fitStrength, "cm"), sSmall, GUILayout.Width(46));
                GUILayout.EndHorizontal();
            }
            fitMirror = GUILayout.Toggle(fitMirror, new GUIContent(" Mirror: do the same on the other side", "Left and right change together"));
            int nn = rxs.NudgeCount(sel.id);
            GUILayout.BeginHorizontal();
            bool w2 = GUI.enabled; GUI.enabled = w2 && nn > 0;
            if (Btn("Clear fit: " + sel.label, false, 0, "Removes the Fit brush edits of this piece")) { RxBegin(true); rxs.nudges.RemoveAll(g => g.piece == sel.id); RxChanged(); }
            GUI.enabled = w2 && rxs.nudges.Count > 0;
            if (Btn("Clear all fit", false, 90, "Removes every Fit brush edit")) { RxBegin(true); rxs.nudges.Clear(); RxChanged(); }
            GUI.enabled = w2;
            GUILayout.EndHorizontal();
            GUILayout.Label("Click = one push · hold and drag = keep pushing along the path · right-drag turns the view · Ctrl+Z undoes a stroke.", sSmall);
        }
        void DirBtn(string id, string label, string tip) { if (Btn(label, fitDir == id, 0, tip)) fitDir = id; }

        void RbxFooterGUI(RbxRig rig)
        {
            GUILayout.Space(8);
            GUILayout.BeginHorizontal();
            bool was = GUI.enabled;
            GUI.enabled = was && rxUndo.Count > 0; if (Btn("↶ Undo", false, 0, "Ctrl+Z")) RbxUndo(false);
            GUI.enabled = was && rxRedo.Count > 0; if (Btn("↷ Redo", false, 0, "Ctrl+Y")) RbxUndo(true);
            GUI.enabled = was;
            if (Btn("Reset " + RxTabs[rxTab].ToLowerInvariant(), false, 0, "Everything on this tab back to the original (can be undone)")) { RxBegin(true); ResetTab(rig, rxTab); RxChanged(); msg = RxTabs[rxTab] + " reset."; }
            if (Btn(confirmReset ? "Sure?" : "Reset all", confirmReset, 0, "Body, hair and outfit back to the original (can be undone)"))
            { if (confirmReset) { RxBegin(true); rxs.body.Clear(); rxs.pieces.Clear(); rxs.nudges.Clear(); RxChanged(); msg = "Back to the original shape (not saved yet)."; } else confirmReset = true; }
            GUILayout.EndHorizontal();
            GUILayout.Space(4);
            GUI.enabled = was && rxDirty;
            if (GUILayout.Button(new GUIContent(rxDirty ? "💾 Save body / hair / outfit" : "✓ Saved", "Writes Documents/PolyApp/Characters/" + key + "/shape.json (the model file is not changed); older saves go to backup/"), sOn, GUILayout.Height(30))) RbxSave();
            GUI.enabled = was;
            if (Btn("Close")) Close(false);
            GUILayout.Space(6);
            GUILayout.Label("View", sLbl);
            GUILayout.BeginHorizontal();
            if (Btn("Front")) SetView(0, 0.08f); if (Btn("Back")) SetView(180, 0.08f); if (Btn("Left")) SetView(-90, 0.08f); if (Btn("Right")) SetView(90, 0.08f); if (Btn("Top")) SetView(yaw * Mathf.Rad2Deg, 1.45f);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (Btn("Fit")) FrameAll(yaw * Mathf.Rad2Deg);
            if (Btn("Turntable", turntable)) turntable = !turntable;
            if (Btn("Flat", !lit, 0, "Exact texture colours")) { lit = false; kit.SetLit(false); }
            if (Btn("Lit", lit, 0, "With light and shade")) { lit = true; kit.SetLit(true); }
            GUILayout.EndHorizontal();
            GUILayout.Label("Drag = turn · middle-drag / Ctrl+drag = move · wheel = zoom to the cursor", sSmall);
        }

        void ResetTab(RbxRig rig, int tab)
        {
            if (tab == 0) { rxs.body.Clear(); return; }
            foreach (var pi in rig.pieces)
            {
                var st = rxs.Get(pi.id); if (st == null) continue;
                bool hairTab = (pi.kind == "hair" || pi.kind == "head") && pi.rigidBone >= 0;
                if (tab == 1 && hairTab) { st.size = st.len = 1f; st.tilt = 0f; st.move = Vector3.zero; st.hide = false; }
                if (tab == 2) { st.puff = 0f; st.tint = Color.white; st.hide = false; if (!hairTab) { st.size = st.len = 1f; st.tilt = 0f; st.move = Vector3.zero; } }
            }
            if (tab == 2) rxs.nudges.Clear();
        }

        // ---------------------------------------------------------------- Fit brush
        float FitRadius(Vector3 hit)
        {
            float d = Vector3.Distance(cam.transform.position, hit), vh = view.height > 8f ? view.height : 800f;
            return Mathf.Max(0.004f, (fitSize * 0.5f) * 2f * d * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / vh / rxs.B("height"));   // rest-mesh metres
        }
        Vector3 RestPoint(PaintKit.Hit h)
        {
            var I = h.p.I; var rest = kit.rbx.rest;
            return rest[I[3 * h.tri]] * h.bary.x + rest[I[3 * h.tri + 1]] * h.bary.y + rest[I[3 * h.tri + 2]] * h.bary.z;
        }
        RbxShape.Nudge AddNudge(string piece, Vector3 c, float r, bool normal, Vector3 v)
        {
            var g = new RbxShape.Nudge { piece = piece, c = c, r = r, normal = normal, v = v }; rxs.nudges.Add(g); return g;
        }
        bool MirrorOk(RbxRig.PieceInfo pi, Vector3 c, float r) => fitMirror && (pi.mirrorId != null || Mathf.Abs(c.x) > r * 0.15f);   // (on the centre line the click already is its own mirror)
        static Vector3 FlipX(Vector3 v) => new Vector3(-v.x, v.y, v.z);

        void FitStamp(RbxRig.PieceInfo pi, Vector3 c, float r, float scale)
        {
            float a = fitStrength * kit.rbx.unit * scale; bool normal = false; Vector3 v;
            switch (fitDir)
            {
                case "in": normal = true; v = new Vector3(-a, 0, 0); break;
                case "up": v = Vector3.up * a; break;
                case "down": v = Vector3.down * a; break;
                case "left": v = Vector3.right * a; break;      // screen-left in the front view = +X
                case "right": v = Vector3.left * a; break;
                case "front": v = Vector3.forward * a; break;
                case "back": v = Vector3.back * a; break;
                default: normal = true; v = new Vector3(a, 0, 0); break;   // out
            }
            AddNudge(pi.id, c, r, normal, v);
            if (MirrorOk(pi, c, r)) AddNudge(pi.mirrorId ?? pi.id, FlipX(c), r, normal, normal ? v : FlipX(v));
        }
        void FitRestore(string piece, Vector3 c, float r)
        {
            for (int i = rxs.nudges.Count - 1; i >= 0; i--)
            {
                var g = rxs.nudges[i]; if (g.piece != piece || (g.c - c).magnitude > r + g.r * 0.5f) continue;
                g.v *= 0.5f; if ((g.normal ? Mathf.Abs(g.v.x) : g.v.magnitude) < 0.0005f) rxs.nudges.RemoveAt(i);
            }
        }
        void FitRestoreBoth(RbxRig.PieceInfo pi, Vector3 c, float r) { FitRestore(pi.id, c, r); if (fitMirror) FitRestore(pi.mirrorId ?? pi.id, FlipX(c), r); }

        bool FitDown(Ray ray)
        {
            if (!kit.Pick(ray, out var h) || h.p.sub < 0) return false;
            var pi = kit.rbx.BySub(h.p.sub); if (pi == null || pi.kind == "face") return false;
            Vector3 c = RestPoint(h); float r = FitRadius(h.pos);
            RxBegin(true);
            rxPiece = pi.id; fitInfo = pi; fitR = r; fitLast = c; fitHit = h.pos; fitPlane = new Plane(-cam.transform.forward, h.pos); fitGrab.Clear();
            if (pi.kind == "body") rxSkinOpen = true;
            if (fitDir == "restore") FitRestoreBoth(pi, c, r);
            else if (fitDir == "drag") { fitGrab.Add(AddNudge(pi.id, c, r, false, Vector3.zero)); if (MirrorOk(pi, c, r)) fitGrab.Add(AddNudge(pi.mirrorId ?? pi.id, FlipX(c), r, false, Vector3.zero)); }
            else FitStamp(pi, c, r, 1f);
            RxChanged(true); return true;
        }
        void FitMove(Ray ray)
        {
            if (fitInfo == null) return;
            if (fitDir == "drag")
            {
                if (fitGrab.Count == 0 || !fitPlane.Raycast(ray, out float d)) return;
                Vector3 delta = (ray.GetPoint(d) - fitHit) / rxs.B("height"); fitGrab[0].v = delta; if (fitGrab.Count > 1) fitGrab[1].v = FlipX(delta);
                RxChanged(true); return;
            }
            if (!kit.Pick(ray, out var h) || h.p.sub != fitInfo.sub) return;
            Vector3 c = RestPoint(h); if ((c - fitLast).magnitude < fitR * 0.5f) return;
            fitLast = c;
            if (fitDir == "restore") FitRestoreBoth(fitInfo, c, fitR); else FitStamp(fitInfo, c, fitR, 0.6f);
            RxChanged(true);
        }
        void FitUp()
        {
            rxStroke = false; fitInfo = null;
            foreach (var g in fitGrab) if (g.v.magnitude < 0.0005f) rxs.nudges.Remove(g);   // a click without a drag moves nothing
            fitGrab.Clear(); rxDirty = rxs.ToJson() != rxSavedJson;
            RbxApply(true);
        }

        void RbxMouseDown(Event e)
        {
            if (RbxFit && FitDown(RayAt(e.mousePosition))) { rxStroke = true; drag = Drag.Paint; return; }
            drag = Drag.Orbit; turntable = false;
        }
        void RbxMouseDrag(Event e) { FitMove(RayAt(e.mousePosition)); }
        void RbxMouseUp() { FitUp(); }

        void RbxOverlay()
        {
            if (!RbxFit) return;
            var m = Event.current.mousePosition;
            if (view.Contains(m)) DrawCircle(m, fitSize * 0.5f, fitDir == "restore" ? new Color(1f, 0.5f, 0.5f, 0.9f) : new Color(1f, 0.85f, 0.3f, 0.95f));
        }

        // ---------------------------------------------------------------- MCP (GET /paint ...)
        static IEnumerable<KeyValuePair<string, string>> Pairs(string s)
        {
            foreach (var part in (s ?? "").Split(','))
            {
                int i = part.IndexOf(':'); if (i <= 0) continue;
                yield return new KeyValuePair<string, string>(part.Substring(0, i).Trim(), part.Substring(i + 1).Trim());
            }
        }
        static bool Fl(string s, out float f) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out f);
        static bool ViewPt(string s, out Vector3 vp)
        {
            vp = default; var a = (s ?? "").Split(':');
            if (a.Length < 2 || !Fl(a[0], out var x) || !Fl(a[1], out var y)) return false;
            vp = new Vector3(x, 1f - y, 0f); return true;
        }

        void RbxLink(Dictionary<string, string> q, Dictionary<string, object> r)
        {
            if (!RbxOn)
            {
                if (q.ContainsKey("tab") || q.ContainsKey("body") || q.ContainsKey("pset") || q.ContainsKey("fit")) r["rbx"] = "not a Roblox character (open one first)";
                return;
            }
            var rig = kit.rbx;
            if (q.ContainsKey("rbxreset")) { RxBegin(true); rxs.body.Clear(); rxs.pieces.Clear(); rxs.nudges.Clear(); RxChanged(); RbxApply(true); }   // first: reset, then the new values
            if (q.ContainsKey("frame")) FrameAll(yaw * Mathf.Rad2Deg);   // frame=1: fit the whole character in the view
            if (q.TryGetValue("tab", out var tb)) { int i = Array.FindIndex(RxTabs, x => x.Equals(tb, StringComparison.OrdinalIgnoreCase)); if (i >= 0) rxTab = i; }
            if (q.TryGetValue("body", out var bd))
            {
                RxBegin(true);
                foreach (var kv in Pairs(bd)) { var d = RbxShape.FindDef(kv.Key); if (d != null && Fl(kv.Value, out var f)) rxs.SetB(kv.Key, Mathf.Clamp(f, d.Value.min, d.Value.max)); }
                RxChanged(); RbxApply(true);
            }
            if (q.TryGetValue("piece", out var pc) && rig.ById(pc) != null) rxPiece = pc;
            if (q.TryGetValue("pset", out var pv) && rig.ById(rxPiece) != null)
            {
                RxBegin(true); var st = rxs.Edit(rxPiece);
                foreach (var kv in Pairs(pv))
                {
                    if (kv.Key == "tint") { if (ColorUtility.TryParseHtmlString("#" + kv.Value.TrimStart('#'), out var tc)) st.tint = new Color(tc.r, tc.g, tc.b, 1f); continue; }
                    if (!Fl(kv.Value, out var f)) continue;
                    switch (kv.Key)
                    {
                        case "hide": st.hide = f != 0f; break; case "puff": st.puff = Mathf.Clamp(f, -4f, 8f); break;
                        case "size": st.size = Mathf.Clamp(f, 0.5f, 2f); break; case "len": st.len = Mathf.Clamp(f, 0.3f, 2.5f); break;
                        case "up": st.move.y = Mathf.Clamp(f, -15f, 15f); break; case "fwd": st.move.z = Mathf.Clamp(f, -15f, 15f); break;
                        case "side": st.move.x = -Mathf.Clamp(f, -10f, 10f); break; case "tilt": st.tilt = Mathf.Clamp(f, -45f, 45f); break;
                    }
                }
                RxChanged(); RbxApply(true);
            }
            if (q.TryGetValue("fit", out var ft))
            {
                Vector3 at = default, to = default; bool hasAt = false, hasTo = false;
                foreach (var kv in Pairs(ft))
                    switch (kv.Key)
                    {
                        case "dir": fitDir = kv.Value; break;
                        case "size": if (Fl(kv.Value, out var fs)) fitSize = Mathf.Clamp(fs, 12f, 260f); break;
                        case "strength": if (Fl(kv.Value, out var fst)) fitStrength = Mathf.Clamp(fst, 0.2f, 5f); break;
                        case "mirror": fitMirror = kv.Value == "1"; break;
                        case "at": hasAt = ViewPt(kv.Value, out at); break;
                        case "to": hasTo = ViewPt(kv.Value, out to); break;
                    }
                rxTab = 2; fitOn = true;
                if (hasAt)
                {
                    PlaceCamera(); int before = rxs.nudges.Count;
                    bool hit = FitDown(cam.ViewportPointToRay(at));
                    if (hit && hasTo) for (int i = 1; i <= 8; i++) FitMove(cam.ViewportPointToRay(Vector3.Lerp(at, to, i / 8f)));
                    string onPiece = rxPiece; if (hit) FitUp();
                    r["fit"] = new Dictionary<string, object> { { "hit", hit }, { "piece", hit ? onPiece : null }, { "nudges_added", rxs.nudges.Count - before } };
                }
            }
            if (q.ContainsKey("rbxundo")) RbxUndo(false);
            if (q.ContainsKey("rbxredo")) RbxUndo(true);
            if (q.TryGetValue("rbxsave", out var sv) && sv == "1") { RbxSave(); r["rbx_saved"] = msg; }

            var pl = new List<object>(); bool info = q.ContainsKey("rbxinfo");   // rbxinfo=1: every piece + joints (long); else only the changed pieces
            foreach (var pi in rig.pieces)
            {
                var st = rxs.Get(pi.id);
                if (!info && (st == null || st.IsDefault) && rxs.NudgeCount(pi.id) == 0) continue;
                pl.Add(pi.id + " | " + pi.label + " | " + pi.kind + (pi.rigidBone >= 0 ? " | rigid on " + rig.boneNames[pi.rigidBone] : "") + " | " + pi.verts.Length + " v"
                    + (st != null && st.hide ? " | HIDDEN" : "") + (st != null && !st.IsDefault ? " | changed" : "") + (rxs.NudgeCount(pi.id) > 0 ? " | fit " + rxs.NudgeCount(pi.id) : ""));
            }
            var bodyV = new Dictionary<string, object>(); foreach (var kv in rxs.body) bodyV[kv.Key] = (double)kv.Value;
            var joints = new Dictionary<string, object>();
            if (rig.newBone != null && info)
                foreach (var jn in new[] { "Hips", "Head", "LeftUpperArm", "LeftHand", "LeftUpperLeg", "LeftFoot" })
                { int b = Array.IndexOf(rig.boneNames, jn); if (b >= 0) joints[jn] = Math.Round(rig.bonePos[b].x, 3) + "," + Math.Round(rig.bonePos[b].y, 3) + " -> " + Math.Round(rig.newBone[b].x, 3) + "," + Math.Round(rig.newBone[b].y, 3); }
            r["rbx"] = new Dictionary<string, object>
            {
                { "tab", RxTabs[rxTab] }, { "dirty", rxDirty }, { "saved_file", File.Exists(RbxShape.PathFor(rxKey)) }, { "piece", rxPiece }, { "body", bodyV },
                { "nudges", rxs.nudges.Count }, { "undo", rxUndo.Count }, { "height_model_m", Math.Round(rig.maxY - rig.minY, 3) + " (was " + Math.Round(rig.maxY0 - rig.minY0, 3) + ")" },
                { "joints_xy", joints }, { "pieces", pl }, { "fit", fitOn ? fitDir + " size " + Mathf.RoundToInt(fitSize) + " strength " + fitStrength + (fitMirror ? " mirror" : "") : "off" },
            };
        }
    }
}
