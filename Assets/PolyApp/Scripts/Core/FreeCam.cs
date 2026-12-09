// [free cam] Preview-only free camera (like the Unity scene view). Toggle "Free cam" in the top bar or F; Esc / "Back to
// shot" returns to the script camera. It only moves the PREVIEW: polyapp_screenshot, reviews, /camtrace and exports always
// re-evaluate the script camera before they render (PolyAppMain applies the free cam in LateUpdate, after every script
// evaluation of the frame, and never while busy / reviewing). Nothing of it is written into the script.
//   right-drag = orbit around the pivot · middle-drag or Shift+right-drag = pan · wheel = dolly (zoom)
//   right mouse held + W A S D / Q E = fly (Shift = faster) · double-click a character = focus / frame her chest
//   "Copy shot" = the current view as a script camera event {"do":"camera","t","pos","look","fov"} on the clipboard.
// Mouse input only starts inside the drawn preview picture (the right-hand panel never moves the camera).
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace PolyApp
{
    public class FreeCam
    {
        public static FreeCam Instance { get; private set; }
        public FreeCam() { Instance = this; }

        public bool On { get; private set; }
        /// <summary>Right mouse is held in free cam (WASD / QE fly; other hotkeys must not react to those keys).</summary>
        public static bool Flying => Instance != null && Instance.On && Instance.drag == Drag.Orbit;
        public static bool IsFlyKey(KeyCode k) => k == KeyCode.W || k == KeyCode.A || k == KeyCode.S || k == KeyCode.D || k == KeyCode.Q || k == KeyCode.E;

        enum Drag { None, Orbit, Pan }
        Drag drag;
        // current (damped) and target view: camera = pivot - rot(pitch, yaw) * forward * dist
        Vector3 pivot, tPivot; float yaw, pitch, dist, roll, tYaw, tPitch, tDist; public float Fov = 40f;
        readonly HashSet<KeyCode> keys = new HashSet<KeyCode>();
        bool shiftHeld;
        public bool Moving { get; private set; }
        public string FocusId { get; private set; }

        public Vector3 Position => pivot - Quaternion.Euler(pitch, yaw, 0f) * Vector3.forward * dist;
        public Vector3 Pivot => pivot;
        public float Distance => dist;
        public float Yaw => yaw;
        public float Pitch => pitch;

        // ---------------- on / off ----------------
        /// <summary>Starts from exactly what the script camera shows (no jump); the pivot is put on the view line at the
        /// depth of the focused character's chest (pose-editor pick, else the character nearest the picture centre).</summary>
        public void Enable(Camera cam, IEnumerable<PolyCharacter> chars, PolyCharacter prefer)
        {
            var tf = cam.transform; Vector3 p = tf.position, f = tf.forward;
            float depth = -1; FocusId = null;
            PolyCharacter best = Visible(prefer) && Vector3.Dot(Chest(prefer) - p, f) > 0.4f ? prefer : null;
            float bestD = float.MaxValue;
            if (best == null) foreach (var c in chars)
            {
                if (!Visible(c)) continue;
                Vector3 ch = Chest(c), v = ch - p;
                float along = Vector3.Dot(v, f); if (along < 0.2f) continue;
                float off = (v - f * along).magnitude / along;   // angular distance from the picture centre
                if (off < bestD) { bestD = off; best = c; }
            }
            if (best != null) { depth = Vector3.Dot(Chest(best) - p, f); FocusId = best.Key; }
            if (depth < 0.4f) depth = 3f;
            pivot = tPivot = p + f * depth;
            dist = tDist = depth;
            yaw = tYaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
            pitch = tPitch = -Mathf.Asin(Mathf.Clamp(f.y, -1f, 1f)) * Mathf.Rad2Deg;
            roll = Vector3.SignedAngle(Vector3.ProjectOnPlane(Vector3.up, f), tf.up, f);   // the shot's dutch eases out
            Fov = cam.fieldOfView;
            drag = Drag.None; keys.Clear();
            On = true; Moving = true;
        }

        public void Disable() { On = false; drag = Drag.None; keys.Clear(); Moving = false; }

        static bool Visible(PolyCharacter c)
        {
            if (c == null || !c.gameObject.activeInHierarchy) return false;
            foreach (var r in c.Renderers) if (r && r.enabled) return true;
            return false;
        }

        static Vector3 Chest(PolyCharacter c)
        {
            if (c.Hips && c.Head) return Vector3.Lerp(c.Hips.position, c.Head.position, 0.55f);
            return c.transform.position + Vector3.up * (c.Height * 0.7f);
        }

        // ---------------- per frame ----------------
        public void Tick(float dt)
        {
            if (!On) return;
            dt = Mathf.Clamp(dt, 0f, 0.1f);
            // lost mouse-up (released outside the Game view)
            if (drag != Drag.None && !MouseHeld(drag == Drag.Orbit ? 1 : -1)) { drag = Drag.None; keys.Clear(); }
            bool fly = false;
            if (drag == Drag.Orbit && keys.Count > 0)
            {
                var rot = Quaternion.Euler(tPitch, tYaw, 0f);
                Vector3 mv = Vector3.zero;
                if (keys.Contains(KeyCode.W)) mv += Vector3.forward; if (keys.Contains(KeyCode.S)) mv += Vector3.back;
                if (keys.Contains(KeyCode.D)) mv += Vector3.right; if (keys.Contains(KeyCode.A)) mv += Vector3.left;
                Vector3 up = Vector3.zero;
                if (keys.Contains(KeyCode.E)) up += Vector3.up; if (keys.Contains(KeyCode.Q)) up += Vector3.down;
                float speed = (shiftHeld || ShiftDown()) ? 5f : 1.6f;
                Vector3 step = (rot * mv + up) * speed * dt;
                if (step.sqrMagnitude > 0) { tPivot += step; fly = true; }
            }
            float k = 1f - Mathf.Exp(-dt * 14f);   // light damping
            pivot = Vector3.Lerp(pivot, tPivot, k);
            yaw += Mathf.DeltaAngle(yaw, tYaw) * k;
            pitch += (tPitch - pitch) * k;
            dist += (tDist - dist) * k;
            roll += (0f - roll) * k;
            Moving = fly || (pivot - tPivot).sqrMagnitude > 1e-8f || Mathf.Abs(Mathf.DeltaAngle(yaw, tYaw)) > 0.01f || Mathf.Abs(tPitch - pitch) > 0.01f
                     || Mathf.Abs(tDist - dist) > 1e-4f || Mathf.Abs(roll) > 0.01f;
            if (!Moving) { pivot = tPivot; yaw = tYaw; pitch = tPitch; dist = tDist; roll = 0f; }
        }

        public void ApplyTo(Camera cam)
        {
            var rot = Quaternion.Euler(pitch, yaw, roll);
            cam.transform.SetPositionAndRotation(Position, rot);
            cam.fieldOfView = Mathf.Clamp(Fov, 6f, 110f);
        }

        /// <summary>Snap the damped view onto its target (link / tests).</summary>
        public void Settle() { pivot = tPivot; yaw = tYaw; pitch = tPitch; dist = tDist; roll = 0f; Moving = true; }

        // ---------------- moves (mouse + link share them) ----------------
        public void Orbit(float dx, float dy) { tYaw += dx * 0.25f; tPitch = Mathf.Clamp(tPitch + dy * 0.25f, -89f, 89f); Moving = true; }

        public void Pan(float dx, float dy, float viewHeightPx)
        {
            var rot = Quaternion.Euler(tPitch, tYaw, 0f);
            float s = tDist * 2f * Mathf.Tan(Fov * 0.5f * Mathf.Deg2Rad) / Mathf.Max(50f, viewHeightPx);
            tPivot += (rot * Vector3.left * dx + rot * Vector3.up * dy) * s;
            Moving = true;
        }

        /// <summary>steps &gt; 0 = zoom out (wheel down), &lt; 0 = in. Close to the pivot the pivot itself is pushed forward.</summary>
        public void Zoom(float steps)
        {
            float nd = tDist * Mathf.Pow(1.13f, steps);
            const float minD = 0.25f;
            if (nd < minD)
            {
                var fwd = Quaternion.Euler(tPitch, tYaw, 0f) * Vector3.forward;
                tPivot += fwd * Mathf.Max(0.05f, (minD - nd) + 0.05f * -steps);
                nd = minD;
            }
            tDist = Mathf.Min(nd, 250f);
            Moving = true;
        }

        public void Fly(Vector3 local)
        {
            tPivot += Quaternion.Euler(tPitch, tYaw, 0f) * local; Moving = true;
        }

        /// <summary>Frame a character: pivot on her chest, distance so roughly knees-to-head fills the picture height.</summary>
        public void Focus(PolyCharacter c)
        {
            if (c == null) return;
            tPivot = Chest(c);
            tDist = Mathf.Clamp(c.Height * 0.48f / Mathf.Tan(Fov * 0.5f * Mathf.Deg2Rad), 0.6f, 30f);
            FocusId = c.Key; Moving = true;
        }

        // ---------------- IMGUI input ----------------
        /// <summary>Mouse / key events for the preview picture `fit` (GUI coordinates). Returns true when it used the event.</summary>
        public bool HandleEvent(Event e, Rect fit, Camera cam, IEnumerable<PolyCharacter> chars)
        {
            if (!On) return false;
            var type = e.rawType;
            shiftHeld = e.shift;
            switch (type)
            {
                case EventType.MouseDown:
                    if (!fit.Contains(e.mousePosition) || e.type == EventType.Used) return false;
                    if (e.button == 1) { drag = e.shift ? Drag.Pan : Drag.Orbit; GUIUtility.keyboardControl = 0; e.Use(); return true; }
                    if (e.button == 2) { drag = Drag.Pan; GUIUtility.keyboardControl = 0; e.Use(); return true; }
                    if (e.button == 0 && e.clickCount == 2)
                    {
                        var c = Pick(e.mousePosition, fit, cam, chars);
                        if (c != null) { Focus(c); e.Use(); return true; }
                    }
                    return false;
                case EventType.MouseDrag:
                    if (drag == Drag.None) return false;
                    if (drag == Drag.Orbit) Orbit(e.delta.x, e.delta.y); else Pan(e.delta.x, e.delta.y, fit.height);
                    e.Use(); return true;
                case EventType.MouseUp:
                    if (drag == Drag.None) return false;
                    if ((drag == Drag.Orbit && e.button == 1) || (drag == Drag.Pan && (e.button == 1 || e.button == 2))) { drag = Drag.None; keys.Clear(); }
                    e.Use(); return true;
                case EventType.ScrollWheel:
                    if (!fit.Contains(e.mousePosition)) return false;
                    Zoom(Mathf.Clamp(e.delta.y, -6f, 6f) / 3f);
                    e.Use(); return true;
                case EventType.KeyDown:
                    if (drag == Drag.Orbit && IsFlyKey(e.keyCode)) { keys.Add(e.keyCode); e.Use(); return true; }
                    return false;
                case EventType.KeyUp:
                    if (IsFlyKey(e.keyCode) && keys.Remove(e.keyCode)) { e.Use(); return true; }
                    return false;
            }
            return false;
        }

        static PolyCharacter Pick(Vector2 m, Rect fit, Camera cam, IEnumerable<PolyCharacter> chars)
        {
            if (fit.width < 2 || fit.height < 2) return null;
            var ray = cam.ViewportPointToRay(new Vector3((m.x - fit.x) / fit.width, 1f - (m.y - fit.y) / fit.height, 0f));
            PolyCharacter best = null; float bd = float.MaxValue;
            foreach (var c in chars)
            {
                if (!Visible(c)) continue;
                Vector3 a = c.transform.position + Vector3.up * 0.1f, b = c.Head ? c.Head.position + Vector3.up * 0.1f : c.transform.position + Vector3.up * c.Height;
                float d = RaySeg(ray, a, b, out float along);
                if (d < 0.28f * (c.Height / 1.86f) && along < bd) { bd = along; best = c; }
            }
            return best;
        }

        static float RaySeg(Ray r, Vector3 a, Vector3 b, out float along)
        {
            Vector3 u = r.direction, v = b - a, w0 = r.origin - a;
            float bb = Vector3.Dot(u, v), c = Vector3.Dot(v, v), dd = Vector3.Dot(u, w0), ee = Vector3.Dot(v, w0);
            float den = c - bb * bb;
            float tc = Mathf.Clamp01(den < 1e-6f ? ee / Mathf.Max(c, 1e-6f) : (ee - bb * dd) / den);
            Vector3 q = a + v * tc;
            along = Mathf.Max(0, Vector3.Dot(q - r.origin, u));
            return (r.origin + u * along - q).magnitude;
        }

        static bool MouseHeld(int button)
        {
            try { return button < 0 ? (Input.GetMouseButton(1) || Input.GetMouseButton(2)) : Input.GetMouseButton(button); }
            catch (System.InvalidOperationException) { return true; }   // new Input System only: trust the IMGUI events
        }
        static bool ShiftDown()
        {
            try { return Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift); }
            catch (System.InvalidOperationException) { return false; }
        }

        // ---------------- "Copy shot" ----------------
        public string ShotJson(float scriptT)
        {
            var p = Position; var l = pivot;
            string F(float v) => System.Math.Round(v, 2).ToString(CultureInfo.InvariantCulture);
            return "{\"do\": \"camera\", \"t\": " + F(scriptT) + ", \"pos\": [" + F(p.x) + ", " + F(p.y) + ", " + F(p.z) + "], \"look\": [" +
                   F(l.x) + ", " + F(l.y) + ", " + F(l.z) + "], \"fov\": " + System.Math.Round(Fov, 1).ToString(CultureInfo.InvariantCulture) + "}";
        }
    }
}
