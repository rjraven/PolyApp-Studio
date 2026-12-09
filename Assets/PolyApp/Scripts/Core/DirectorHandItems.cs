// [hand items] Small things held in a hand, following the hand bone exactly (first person shows them too):
//   {"t": 3, "do": "hold_item", "who": "sofia", "item": "glass" | "phone" | "cup" | "folder" | "photo" | "pen" | "clipboard" | "hose" | "book" | "flashlight", "hand": "r" | "l", "until": 9.5 (script time) | "dur": 4,
//   [ashen] + "greatsword" / "sword" / "knife" (blade follows the forearm), "shovel", "tankard", "purse", "coin", "candle", "bread";
//   worn on the body (same event, no hand): "greatsword_back" (hidden while a greatsword is held), "purse_belt".
//    "reach": 0.07 (along forearm->hand, x item scale), "lift": 0}   e.g. hand "l" + clip ual_idle_torch = offering a glass
// glass = clear water glass (water inside), cup = paper cup, phone = black phone with a lit screen (screen faces the holder's
// head, like a selfie / reading). Upright in the world (a glass never tips with the wrist), placed in the palm. Pure in t.
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public partial class Director
    {
        class HandItem { public string who, item; public bool left; public float t0, t1, reach, lift; public GameObject go; public Transform hand;
            // [drop] the SAME item leaves the hand at t1 and falls (gravity, one small bounce, settles) onto drop_to (a floor point)
            public bool drop; public Vector3 dropFrom, dropTo; public float dropEnd; public bool hasLast; public Vector3 lastPos;
            // [item size 2026-11-09] OPT-IN "size": multiplier on the drawn size (default 1 = unchanged). Small hand items are drawn
            // Height/1.6*1.5 but worn ones Height/1.75 -> the same purse is 1.64x bigger in the hand than on the belt; give the
            // belt one "size": 1.64 (or the hand one 0.61) so the SAME object keeps its size when it changes place.
            public float size = 1f;
            // [hold fit] ON by default (script "hold_fit": false, or event "fit": false = the old placement): the item's own grip
            // point goes into the measured fist (not under the wrist), flat items turn sideways on a hanging arm, long items tilt
            // forward instead of entering the floor.
            public bool fit; public bool reachGiven;
            public float wrist = 70f;   // [rbx carry] wrist bend (deg) of a Roblox hanging hand carrying an upright item ("wrist": 0 = off)
            public float armOut = 16f;  // [rbx carry] the arm swings out from the hip (deg, "arm_out") so the item clears the body
            // [prop aim] "prop:" items only: "tilt" (deg, pitch forward around the holder's right axis: 90 = the item's up axis
            // points straight ahead, 120 = ahead and down) and "turn" (deg, yaw vs the holder's facing). Without them the prop
            // stays world-upright (old behaviour). Build long props (spear) with their origin at the grip point.
            public bool aim; public float tilt, turn;
            // [aim keys 2026-11-25] OPT-IN, aimed "prop:" items only (old scripts unchanged): "roll" (deg, about the item's own
            // forward axis after the tilt) and "aim_to": [{"t", "dur", "tilt", "turn", "roll"}, ...] = during the hold the item
            // turns smoothly (ease in-out) to new values, one key after the other (a container turned round to read its label).
            public float roll; public List<float[]> aimKeys;
            // [prop finger 2026-11-25] OPT-IN, "prop:" items on finger dolls (VRoid after tools/vroid-fingers): "finger": "pinch" |
            // "grip" -> the fingers close in that shape and the prop sits IN them and turns WITH the hand (owner: the world-aimed
            // spoon floated in front of an open fist). "axis" [x,y,z] = the prop's own long axis pointing to its HANDLE end
            // (default [0,0,1]), "grip" = the held point (prop axes, from its origin), "spin" deg = a roll about the long axis.
            //   "pinch": between the thumb and finger tips, the handle back toward the web of the thumb (spoon / pen to eat, write)
            //   "grip":  across the palm, the far end out of the thumb side (a fist round a spoon / stick)
            //   "tray":  lying on the open palm, its bottom on the hand, "axis" along the fingers (a tub shown on the flat hand)
            // The prop's face (+y) stays as near world-up as the long axis allows (a spoon keeps its bite level).
            public string finger; public Vector3 axis = Vector3.forward; public float spin, aimYaw = 20f, aimPitch;   // "aim": [yaw, pitch] deg (pinch)
            // [pinch loose 2026-11-26] OPT-IN, "finger": "pinch" only: "loose" 0..1 opens the middle, ring and little fingers from
            // the pinch shape toward the flat hand (a tripod / pencil grip: thumb + index pinch, the rest relaxed and readable)
            // instead of curling them into a fist (judge r10-11: "a closed fist, no readable thumb and index"). 0 = unchanged.
            public float loose;
            // [prop grip] OPT-IN, aimed "prop:" items: "grip": [x, y, z] = the point of the prop held in the palm, metres from its box
            // centre in the prop's own axes (a letter held by its right edge: [0.1, 0, -0.08]). Default [0,0,0] = the old centred hold.
            public Vector3 grip;
            // [spear grip 2026-11-18] OPT-IN, aimed "prop:" items only (old scripts unchanged):
            //   "shaft": radius (m) of the shaft in the hand -> the shaft lies against the palm and the fingers close round it
            //            ("curl", default .9) instead of the cup grip;
            //   "grip_at": where on the prop the hand holds, metres along the prop's own up axis from its origin (+ = toward the
            //            tip; -0.5 = 50 cm nearer the butt, for a levelled spear so the butt does not go back into the body);
            //   "plant": true = an upright prop slides along its own axis until its lowest point rests on the floor (the spear's
            //            butt on the ground, the hand anywhere up the shaft).
            public float shaft = -1f, gripAt, curl = .9f; public bool plant;
            public string fingerKind;   // [finger hold] the grip used this frame ("grip" | "cup" | "hook"), null = old placement
            // [hold lock] the item's lock, corrected without code: StreamingAssets/Props/hold_locks.json per item, + the event's
            // "lock" [x, y, z] cm / "lock_turn" [x, y, z] deg (item axes). inHand = placed in a hand this frame.
            public Vector3 lockMove, lockTurn; public bool inHand; public GameObject lockMark;
            // [extension grip] the grip point a grasp worked out this frame (between the thumb pad and the finger pads)
            public bool hasPivot; public Vector3 pivot;
        }

        // ---------------- [hold lock] ----------------
        // The hand's lock = where the hand really closes (finger dolls: the model's grip point; others: the palm, ~6 cm along
        // the hand). Each item's lock = its built-in grip point, then corrected per item in StreamingAssets/Props/hold_locks.json
        // (read on every script load, no recompile):
        //   "<item>" or "prop:<name>": {"lock": [x, y, z] cm = where on the item the hand's lock sits, from the built-in lock, in
        //   the item's own axes (+y = toward its top / tip / blade); "turn": [x, y, z] deg = a turn of the item about the hand's
        //   lock (item axes); "grip": [x, y, z] m = prop: items only, the grip point from the box centre}.
        // Script top "show_locks": true draws the hand's lock as a small magenta dot (on top of everything) to check it on frames.
        static Dictionary<string, object> LoadLocks()
        {
            try
            {
                var p = System.IO.Path.Combine(PolyPaths.Content, "Props", "hold_locks.json");
                if (!System.IO.File.Exists(p)) return null;
                return Json.Parse(System.IO.File.ReadAllText(p)) as Dictionary<string, object>;
            }
            catch (System.Exception ex) { Debug.LogWarning("[PolyApp] [hold lock] hold_locks.json: " + ex.Message); return null; }
        }

        Vector3 HandLockPoint(HandItem h, Track tr, Transform hand)
        {
            if (h.hasPivot) return h.pivot;
            if (h.fingerKind != null && tr.ch.FingerHold(h.left, h.fingerKind, out var c, out _, out _, false)) return c;
            var along = hand.parent ? (hand.position - hand.parent.position) : -hand.up;
            along = along.sqrMagnitude > 1e-6f ? along.normalized : Vector3.down;
            return hand.position + along * (.06f * tr.ch.Height / 1.75f);
        }

        static Material lockMat;
        void ApplyLock(HandItem h, Track tr)
        {
            if (!h.go || !h.hand) return;
            var T = h.go.transform; Vector3 pivot = HandLockPoint(h, tr, h.hand);
            if (h.lockTurn.sqrMagnitude > 1e-6f)
            {
                var q = T.rotation * Quaternion.Euler(h.lockTurn) * Quaternion.Inverse(T.rotation);
                T.SetPositionAndRotation(pivot + q * (T.position - pivot), q * T.rotation);
            }
            if (h.lockMove.sqrMagnitude > 1e-10f) T.position -= T.rotation * h.lockMove;
            bool show = M != null && M.raw != null && M.raw.Get("show_locks") is bool sl && sl;
            if (show)
            {
                if (!h.lockMark)
                {
                    h.lockMark = GameObject.CreatePrimitive(PrimitiveType.Sphere); h.lockMark.name = "HandLock";
                    var col = h.lockMark.GetComponent<Collider>(); if (col) Object.Destroy(col);
                    if (lockMat == null)
                    {
                        var sh = Shader.Find("Hidden/Internal-Colored") ?? Shader.Find("Unlit/Color");
                        lockMat = new Material(sh) { renderQueue = 4000 };
                        lockMat.SetColor("_Color", new Color(1f, 0f, 1f, 1f));
                        if (lockMat.HasProperty("_ZTest")) lockMat.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
                    }
                    h.lockMark.GetComponent<Renderer>().sharedMaterial = lockMat;
                }
                h.lockMark.SetActive(true);
                h.lockMark.transform.SetPositionAndRotation(pivot, Quaternion.identity);
                h.lockMark.transform.localScale = Vector3.one * (.018f * tr.ch.Height / 1.75f);
            }
            else if (h.lockMark) h.lockMark.SetActive(false);
        }

        // ---------------- [finger hold 2026-11-20] characters with REAL finger bones and grip points ----------------
        // (VRoid dolls after tools/vroid-fingers/build.py.) The hand takes a grip shape that fits the item, like a real hand
        // (references: VROID STUDIO/01 VROID GUIDE), and the item goes where the fingers really close (the model's own grip point):
        //   "grip"  power grip: fingers wrap a thin shaft, thumb closed over them: sword, greatsword, knife, stick, staff,
        //           shovel, flashlight, candle, hose, tankard (by its handle). The shaft lies ACROSS the palm.
        //   "hook"  fingers 2-5 hooked, thumb resting: bag, purse, coat. The thing hangs from the fingers by gravity.
        //   "cup"   wide grip round a glass / cup / loaf.
        //   "carry" flat thing at the side (book, folder, clipboard, photo, phone): the [extension grip] below - fingers straight
        //           along one face, thumb round the edge onto the other face, hanging plumb from the grip.
        //   "tray"  the same things in a raised hand: lying on the palm.
        //   "pinch" pen / coin between thumb and finger tips.
        // A hanging arm swings out a little so the item clears the leg / skirt ("arm_out", capped); a sword / stick tip drops;
        // things that must stay upright (glass, cup, candle, tankard) lift the forearm by themselves ("wrist": 0 = don't).
        // Every other character and item: returns false = the old placement, unchanged.
        static bool FlatSize(string it, out float yBottom, out float yCentre, out float thick)
        {
            yBottom = yCentre = thick = 0f;
            switch (it)
            {
                case "folder": case "file": case "manila": yBottom = -.03f; yCentre = .12f; thick = .012f; return true;
                case "clipboard": yBottom = -.01f; yCentre = .15f; thick = .012f; return true;
                case "book": yBottom = -.005f; yCentre = .1f; thick = .035f; return true;
                case "photo": case "photos": case "picture": yBottom = 0f; yCentre = .07f; thick = .003f; return true;
                case "phone": yBottom = -.074f; yCentre = 0f; thick = .009f; return true;
            }
            return false;
        }
        bool PlaceFinger(HandItem h, Track tr, Transform hand)
        {
            var ch = tr.ch; string it = h.item;
            bool bag = it == "bag" || it == "handbag", pouch = it == "purse" || it == "coin_purse", coat = it == "coat" || it == "cloak";
            bool blade = it == "greatsword" || it == "sword" || it == "knife" || it == "stick";
            bool pole = it == "staff" || it == "shovel" || it == "spade";
            bool small = it == "flashlight" || it == "torch" || it == "candle" || it == "hose" || it == "nozzle";
            bool mug = it == "tankard" || it == "mug";
            bool cup = it == "glass" || it == "cup", loaf = it == "bread" || it == "loaf";
            bool flat = FlatSize(it, out float fBot, out float fCen, out float fThick);
            bool pinch = it == "pen" || it == "coin";
            bool needUp = cup || mug || it == "candle" || loaf;   // a loaf is carried on the upturned palm in front, not pressed to the skirt
            var lower = hand.parent; var upper = lower ? lower.parent : null;
            var along = lower ? (hand.position - lower.position).normalized : Vector3.down;
            // how much the arm hangs (0 = raised .. 1 = straight down): the carry corrections fade in, no pop when the arm swings
            float hangW = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.35f, .75f, -along.y)); bool hanging = hangW > .5f;
            string kind = bag || pouch || coat ? "hook" : blade || pole || small || mug ? "grip" : cup ? "cup"
                        : loaf ? "tray" : flat ? (hanging ? "carry" : "tray") : pinch ? "pinch" : null;
            if (kind == null || !ch.FingerHold(h.left, kind, out var c, out var ax, out var n, false)) return false;
            float rs = ch.Height / 1.75f * h.size, floorY = ch.transform.position.y;
            var yawQ = Quaternion.Euler(0, tr.state.yawDeg, 0); var right = yawQ * Vector3.right; var outward = h.left ? -right : right;
            // "ahead" = where her chest really faces this frame (shoulder line), not the walk direction
            var bodyR = right; { var shL = ch.Bone("LeftUpperArm"); var shR = ch.Bone("RightUpperArm");
                if (shL && shR) { var rr = Vector3.ProjectOnPlane(shR.position - shL.position, Vector3.up); if (rr.sqrMagnitude > 1e-6f) { rr.Normalize(); bodyR = Vector3.Dot(rr, right) < 0f ? -rr : rr; } } }
            var bodyF = Vector3.Cross(bodyR, Vector3.up);
            if (needUp && hangW > .001f && lower && h.wrist > .5f)
            {
                // nobody carries a full glass with a straight arm: the forearm comes up to level (pointing ahead, a little in and
                // up) and rolls until the thumb side is on top, so the glass stands upright in the closed hand
                var tgt = (bodyF * .95f + Vector3.up * .12f + (h.left ? -bodyR : bodyR) * .03f).normalized;   // in a turn the glass stays in front of the chest
                lower.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(along, tgt), hangW) * lower.rotation;
                along = (hand.position - lower.position).normalized;
                ch.FingerHold(h.left, kind, out c, out ax, out n, false);
                float roll = Vector3.SignedAngle(Vector3.ProjectOnPlane(ax, along), Vector3.ProjectOnPlane(Vector3.up, along), along);
                lower.rotation = Quaternion.AngleAxis(roll * hangW, along) * lower.rotation;
                hangW = 0f; hanging = false;
            }
            if (hangW > .001f && upper && h.armOut > .5f)
            {
                var abAx = Vector3.Cross(Vector3.down, outward);
                if (abAx.sqrMagnitude > 1e-6f) upper.rotation = Quaternion.AngleAxis(Mathf.Min(h.armOut, flat ? 12f : blade ? 14f : bag || coat ? 9f : 7f) * hangW, abAx.normalized) * upper.rotation;
                if (blade) upper.rotation = Quaternion.AngleAxis(10f * hangW, right) * upper.rotation;   // the sword hand sits a little behind the hip
            }
            along = lower ? (hand.position - lower.position).normalized : Vector3.down;
            float oblique = 0f;
            // a carried sword / stick keeps pointing ahead and DOWN (35 deg) while the upper arm hangs, whatever the forearm
            // does (walk swing, the flick of a quick turn): the wrist turns the hand toward that line, up to 45 deg, and the
            // shaft lies 10 deg slanted across the palm. Before: tip drop tied to the forearm, so the sword came up level
            // on every forward arm swing.
            float carryW = upper && lower ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.3f, .7f, -(lower.position - upper.position).normalized.y)) : hangW;
            if (carryW > .001f && blade)
            {
                ch.FingerHold(h.left, kind, out c, out ax, out n, false);
                var want = (bodyF * Mathf.Cos(35f * Mathf.Deg2Rad) + Vector3.down * Mathf.Sin(35f * Mathf.Deg2Rad)).normalized;
                var q = Quaternion.FromToRotation(ax, want); q.ToAngleAxis(out float qa, out var qx); if (qa > 180f) qa -= 360f;
                hand.rotation = Quaternion.AngleAxis(Mathf.Clamp(qa, -45f, 45f) * carryW, qx) * hand.rotation;
                oblique = 10f * carryW;
            }
            else if (hangW > .001f && (pole || small))
            {
                // the knuckle line of a hanging hand points ahead and UP: a small wrist drop (18 deg) carries a staff / torch level
                ch.FingerHold(h.left, kind, out c, out ax, out n, false);
                var tAx = Vector3.Cross(ax, along);
                if (tAx.sqrMagnitude > 1e-6f) hand.rotation = Quaternion.AngleAxis(18f * hangW, tAx.normalized) * hand.rotation;
            }
            else if (kind == "tray" && lower && h.wrist > .5f)
            {
                // a phone / book in a raised hand: the forearm rolls until the palm faces her own eyes (max 78 deg), so the thing
                // lies on the palm with its face toward her ("wrist": 0 = leave the hand as the pose has it)
                ch.FingerHold(h.left, kind, out c, out ax, out n, false);
                var want = Vector3.ProjectOnPlane(loaf ? Vector3.up : ch.HeadWorld + Vector3.up * .15f - c, along);
                float roll = Vector3.SignedAngle(Vector3.ProjectOnPlane(n, along), want, along);
                lower.rotation = Quaternion.AngleAxis(Mathf.Clamp(roll, -78f, 78f), along) * lower.rotation;   // a forearm turns about 80 deg each way
            }
            if (flat && kind == "carry")
            {
                // [extension grip] the hand hangs: the thing is held between the thumb and the finger pads (below)
                if (!ExtensionGrip(h, tr, hand, rs, hangW, out var pE, out var RE)) return false;
                h.fingerKind = "tray";   // hold check: the palm point
                h.go.transform.SetPositionAndRotation(pE + Vector3.up * h.lift * rs, RE);
                h.go.transform.localScale = Vector3.one * rs;
                return true;
            }
            ch.FingerHold(h.left, kind, out c, out ax, out n);   // fingers close; the grip point after the arm / wrist moves
            if ((cup || mug || it == "candle") && ax.y < .35f) return false;   // upright things need the thumb side up
            if (oblique > 0f) { var oAx = Vector3.Cross(ax, Vector3.down); if (oAx.sqrMagnitude > 1e-6f && ax.y > -.75f) ax = Quaternion.AngleAxis(oblique, oAx.normalized) * ax; }
            h.fingerKind = kind;
            // the hand's own long direction (wrist -> finger tips), square to the knuckle line and the palm normal
            var dW = Vector3.ProjectOnPlane(Vector3.ProjectOnPlane(c - hand.position, ax), n); dW = dW.sqrMagnitude > 1e-8f ? dW.normalized : along;
            Vector3 p; Quaternion R;
            if (bag)
            {
                // hangs straight down from the hooked fingers; the handle bar (item x, 0.8 cm under the origin) lies in the crook
                var bar = Vector3.ProjectOnPlane(ax, Vector3.up); if (bar.sqrMagnitude < 1e-4f) bar = yawQ * Vector3.forward; bar.Normalize();
                R = Quaternion.LookRotation(Vector3.Cross(bar, Vector3.up), Vector3.up);
                p = c + Vector3.up * (.008f * rs) + Vector3.up * h.lift * rs;
            }
            else if (pouch) { R = yawQ; p = c - Vector3.up * (.035f * rs) + Vector3.up * h.lift * rs; }                     // the tied neck in the fingers
            else if (coat) { R = Quaternion.LookRotation(outward, Vector3.up); p = c + Vector3.up * (.03f * rs) + Vector3.up * h.lift * rs; }   // by the collar, flat beside the leg
            else if (cup)
            {
                var upv = Vector3.RotateTowards(ax, Vector3.up, 20f * Mathf.Deg2Rad, 0f);   // stays upright unless the hand tips far
                var f0 = Vector3.ProjectOnPlane(yawQ * Vector3.forward, upv); if (f0.sqrMagnitude < 1e-4f) f0 = Vector3.ProjectOnPlane(right, upv);
                R = Quaternion.LookRotation(f0.normalized, upv);
                p = c - upv * (GripOf(it, true).y * rs) + Vector3.up * h.lift * rs;
            }
            else if (mug)
            {
                // the handle (item x = +6.5 cm, y = 7.5 cm) inside the fist, the body beyond the backs of the fingers
                var upv = Vector3.RotateTowards(ax, Vector3.up, 20f * Mathf.Deg2Rad, 0f);
                var xw = -Vector3.ProjectOnPlane(n, upv); xw = xw.sqrMagnitude > 1e-6f ? xw.normalized : right;
                R = Quaternion.LookRotation(Vector3.Cross(xw, upv), upv);
                p = c - R * (new Vector3(.065f, .075f, 0) * rs) + Vector3.up * h.lift * rs;
            }
            else if (loaf)
            {
                // lying on the upturned palm: its long side across the hand, its underside on the palm
                R = Quaternion.LookRotation(dW, n);
                p = c + dW * (.03f * rs) + n * (.015f * rs) + Vector3.up * h.lift * rs;
            }
            else if (flat)
            {
                // lying on the palm, its long side along the fingers, its face away from the palm
                R = Quaternion.LookRotation(n, dW);
                p = c + dW * (.06f * rs) + n * (fThick * .5f * rs) - R * (new Vector3(0, fCen, 0) * rs) + Vector3.up * h.lift * rs
                  + (h.reachGiven ? dW * h.reach * rs : Vector3.zero);
            }
            else if (pinch)
            {
                var back = ch.Bone((h.left ? "Left" : "Right") + "Hold_pinchback");
                var pa = back ? (back.position - c) : -dW; pa = pa.sqrMagnitude > 1e-8f ? pa.normalized : -dW;
                if (it == "coin") { R = Quaternion.LookRotation(ax, pa); p = c - R * (new Vector3(0, .03f, 0) * rs); }
                else { var z = Vector3.ProjectOnPlane(n, pa); R = Quaternion.LookRotation(z.sqrMagnitude > 1e-6f ? z.normalized : right, pa); p = c - pa * (.015f * rs); }
                p += Vector3.up * h.lift * rs;
            }
            else
            {
                // item +y runs along the grip toward the thumb side; the flat of a blade lies against the palm (its edge leads
                // where the knuckles point)
                // an upright staff / shovel stands straighter than the fist (up to 14 deg of play in a closed hand): its top stays
                // clear of her head
                if (pole && ax.y > .7f) ax = Vector3.RotateTowards(ax, Vector3.up, 14f * Mathf.Deg2Rad, 0f);
                var z = Vector3.ProjectOnPlane(n, ax); if (z.sqrMagnitude < 1e-6f) z = Vector3.ProjectOnPlane(yawQ * Vector3.forward, ax);
                R = Quaternion.LookRotation(z.normalized, ax);
                float at = it == "sword" || it == "greatsword" ? .095f : small ? .05f : 0f;   // sword: the hand just under the crossguard
                p = c - ax * (at * rs) + Vector3.up * h.lift * rs + (h.reachGiven ? ax * h.reach * rs : Vector3.zero);
            }
            h.go.transform.SetPositionAndRotation(p, R);
            h.go.transform.localScale = Vector3.one * rs;
            if (kind == "grip" && !mug && ax.y > .7f && (pole || h.plant))
            {
                // an upright staff / shovel slides in the fist until its foot rests on the floor (never floats, never sinks)
                float minY = float.MaxValue; foreach (var pr in h.go.GetComponentsInChildren<Renderer>()) minY = Mathf.Min(minY, pr.bounds.min.y);
                float sl = minY < float.MaxValue ? (floorY + .005f - minY) / ax.y : 0f;
                if (Mathf.Abs(sl) < .6f) h.go.transform.position += ax * sl;
            }
            return true;
        }
        // ---------------- [prop finger 2026-11-25] a world prop held IN real fingers (see HandItem.finger) ----------------
        bool PlacePropFinger(HandItem h, Track tr, Transform hand)
        {
            var ch = tr.ch;
            if (!ch.FingerHold(h.left, h.finger, out var c, out var ax, out var n)) return false;   // fingers close; false = no finger rig
            h.fingerKind = h.finger;
            if (h.finger == "pinch" && h.loose > 0.001f)   // [pinch loose] the three back fingers relax (middle least: it supports the handle)
            {
                ch.HandChain(h.left, "Middle", "pinch", "tray", h.loose * .45f);
                ch.HandChain(h.left, "Ring", "pinch", "tray", h.loose * .6f);
                ch.HandChain(h.left, "Little", "pinch", "tray", h.loose * .7f);
            }
            if (h.finger == "tray")
            {
                // lying on the open palm: the prop's bottom (-y) on the palm, its "axis" along the fingers; "grip" = the point
                // of its underside that rests on the palm point (a tub held up on the flat hand to show it is empty)
                // the hand's own frame from its bones (FingerHold's palmN runs mostly ALONG the hand: the tub stood on its end)
                string sd = h.left ? "Left" : "Right";
                var mid = ch.Bone(sd + "MiddleProximal"); var idx = ch.Bone(sd + "IndexProximal"); var lit = ch.Bone(sd + "LittleProximal");
                if (!mid || !idx || !lit) return false;
                // flat fingers under the thing; "curl" 0..1 bends them toward the "cup" shape, so finger tips past the thing's
                // front edge come up round its front wall (judge r3: a tipped tub on a flat hand would slide off)
                ch.HandChain(h.left, null, "open", "cup", Mathf.Clamp01(h.curl < .89f ? h.curl : 0f));
                ch.HandChain(h.left, "Thumb", "open", null, 0f);   // the thumb flat beside the palm (judge: a thumb / heel showed inside the tub)
                var along = mid.position - hand.position; if (along.sqrMagnitude < 1e-8f) return false; along.Normalize();
                var across = Vector3.ProjectOnPlane(idx.position - lit.position, along); if (across.sqrMagnitude < 1e-8f) return false; across.Normalize();
                var pn = Vector3.Cross(along, across); if (h.left) pn = -pn; pn.Normalize();   // out of the palm (right hand: along x thumb side)
                var pc = Vector3.Lerp(hand.position, mid.position, .55f) + pn * (.012f * ch.Height / 1.75f);   // the palm's middle, on the skin
                var fL = Vector3.ProjectOnPlane(h.axis, Vector3.up); if (fL.sqrMagnitude < 1e-4f) fL = Vector3.forward;
                var Rt = Quaternion.LookRotation(along, pn) * Quaternion.Inverse(Quaternion.LookRotation(fL.normalized, Vector3.up));
                if (Mathf.Abs(h.spin) > .01f) Rt = Quaternion.AngleAxis(h.spin, pn) * Rt;
                h.hasPivot = true; h.pivot = pc;   // the hold check / lock marker use this palm point
                h.go.transform.SetPositionAndRotation(pc + Vector3.up * h.lift - Rt * h.grip, Rt);
                h.go.transform.localScale = Vector3.one;
                return true;
            }
            Vector3 L;   // world direction of the prop's handle end
            if (h.finger == "pinch")
            {
                // the handle runs from the pinch back to the web between the thumb and the index knuckle (measured on the
                // bones: the model's Hold_pinchback node put the spoon's bowl back toward the wrist)
                // Measured on the hand's own bones: the spoon lies along the index side of the hand, its far end beyond the
                // finger tips turned "aim"[0] deg (default 20) toward the thumb side and "aim"[1] deg up out of the back of the
                // hand (+) / into the palm (-). (The model's Hold_pinchback node and the web point both gave a spoon across
                // the hand or back toward the wrist.)
                string sd = h.left ? "Left" : "Right";
                var mid = ch.Bone(sd + "MiddleProximal"); var ix = ch.Bone(sd + "IndexProximal"); var lt = ch.Bone(sd + "LittleProximal");
                if (!mid || !ix || !lt) return false;
                var along = (mid.position - hand.position).normalized;
                var across = Vector3.ProjectOnPlane(ix.position - lt.position, along).normalized;   // toward the thumb side
                var pn = Vector3.Cross(along, across); if (h.left) pn = -pn; pn.Normalize();           // out of the palm
                var far = Quaternion.AngleAxis(h.aimYaw, h.left ? -pn : pn) * along;                  // toward the thumb (axis along x across)
                far = Quaternion.AngleAxis(h.aimPitch, Vector3.Cross(pn, far).normalized) * far;      // up out of the back of the hand
                L = -far;
            }
            else L = -ax;   // grip: the far end leaves the thumb side, the handle end the little-finger side
            if (L.sqrMagnitude < 1e-8f) return false;
            L.Normalize();
            var upW = Vector3.ProjectOnPlane(Vector3.up, L); if (upW.sqrMagnitude < 1e-4f) upW = Vector3.ProjectOnPlane(n, L);
            upW.Normalize();
            var upL = Vector3.ProjectOnPlane(Vector3.up, h.axis); if (upL.sqrMagnitude < 1e-4f) upL = Vector3.ProjectOnPlane(Vector3.forward, h.axis);
            var R = Quaternion.LookRotation(L, upW) * Quaternion.Inverse(Quaternion.LookRotation(h.axis, upL.normalized));
            if (Mathf.Abs(h.spin) > .01f) R = Quaternion.AngleAxis(h.spin, L) * R;
            h.go.transform.SetPositionAndRotation(c + Vector3.up * h.lift - R * h.grip, R);
            h.go.transform.localScale = Vector3.one;
            return true;
        }

        // ---------------- [extension grip] ----------------
        // A flat thing (book, folder, clipboard, photo, phone) in a HANGING hand is held the way people hold one: GRASP taxonomy
        // grasp 18 "extension type" (VROID GUIDE ref [H8]) - the flat piece between the thumb and the pads of fingers 2-5.
        // Fingers straight along its inner face, its edge (a book's spine) in the web of the thumb, the thumb round that edge
        // with its pad on the outer face, the grip at least 62 % up the thing (higher on a tall one: its top stays below the
        // wrist) so it hangs from the hand, plumb (its own weight). Replaces
        // the old "carry" shelf (the thing stood on the bent fingers beside the forearm: owner "not properly held").
        // Everything is measured each frame on the doll's own bones; the thing's size comes from its own meshes.
        const float GripUp = .62f, ThumbBend = .8f, ThumbOut = .008f;   // grip at least 62 % up; thumb 80 % of the way to the pinch bend, middle joint 0.8 cm out past the edge
        static Bounds ItemBox(HandItem h)
        {
            var T = h.go.transform; bool any = false; var b = new Bounds();
            foreach (var mf in h.go.GetComponentsInChildren<MeshFilter>())
            {
                if (!mf.sharedMesh) continue; var mb = mf.sharedMesh.bounds;
                for (int c = 0; c < 8; c++)
                {
                    var lp = new Vector3((c & 1) == 0 ? mb.min.x : mb.max.x, (c & 2) == 0 ? mb.min.y : mb.max.y, (c & 4) == 0 ? mb.min.z : mb.max.z);
                    var q = T.InverseTransformPoint(mf.transform.TransformPoint(lp));
                    if (!any) { b = new Bounds(q, Vector3.zero); any = true; } else b.Encapsulate(q);
                }
            }
            return b;
        }
        bool ExtensionGrip(HandItem h, Track tr, Transform hand, float rs, float hangW, out Vector3 p, out Quaternion R)
        {
            p = default; R = Quaternion.identity; var ch = tr.ch; string sd = h.left ? "Left" : "Right";
            var thP = ch.Bone(sd + "ThumbProximal"); var thI = ch.Bone(sd + "ThumbIntermediate"); var thD = ch.Bone(sd + "ThumbDistal");
            var ix0 = ch.Bone(sd + "IndexProximal"); var ix1 = ch.Bone(sd + "IndexIntermediate"); var mid = ch.Bone(sd + "MiddleProximal");
            if (!thP || !thI || !thD || !ix0 || !ix1 || !mid || !ch.HandChain(h.left, null, "open", null, 0f)) return false;   // fingers straight
            // the arm is swung out ("arm_out") and the palm tips with it: the wrist turns the palm back to upright (max 35 deg),
            // so the thing flat against it can hang plumb
            if (ch.FingerHold(h.left, "tray", out _, out _, out var nPre, false))
            {
                var nH = Vector3.ProjectOnPlane(nPre, Vector3.up);
                var q0 = nH.sqrMagnitude > 1e-4f ? Quaternion.FromToRotation(nPre, nH.normalized) : Quaternion.identity;
                q0.ToAngleAxis(out float qa, out var qx); if (qa > 180f) qa -= 360f;
                if (qx.sqrMagnitude > 1e-8f) hand.rotation = Quaternion.AngleAxis(Mathf.Clamp(qa, -35f, 35f) * hangW, qx) * hand.rotation;
            }
            if (!ch.FingerHold(h.left, "tray", out var cT, out var ax, out var n, false)) return false;            // palm point / axes
            float k = ch.Height / 1.75f, ft = .008f * k, tt = .009f * k;
            var box = ItemBox(h); float thick = box.size.z * rs;
            // inner face: on the finger pad that stands out most toward the palm side
            float n0 = 0f;
            foreach (var f in new[] { "Index", "Middle", "Ring", "Little" })
            {
                var b1 = ch.Bone(sd + f + "Intermediate"); var b2 = ch.Bone(sd + f + "Distal"); if (!b1 || !b2) continue;
                var tip = b2.position + (b2.position - b1.position) * .8f;
                n0 = Mathf.Max(n0, Mathf.Max(Vector3.Dot(b1.position - cT, n), Mathf.Max(Vector3.Dot(b2.position - cT, n), Vector3.Dot(tip - cT, n))) + ft);
            }
            var O = cT + n * n0;
            // plumb in the plane of the palm; eH = across the palm toward the thumb side
            var up = Vector3.ProjectOnPlane(Vector3.up, n);
            if (up.sqrMagnitude < 1e-3f) up = Vector3.ProjectOnPlane(hand.position - ix0.position, n);
            up.Normalize();
            var eH = Vector3.Cross(n, up); if (Vector3.Dot(eH, ax) < 0f) eH = -eH;
            float eEdge = Vector3.Dot(ix0.position - O, eH) + ft;                      // the edge just past the index finger
            float uG = Vector3.Dot((ix0.position + ix1.position) * .5f - O, up);      // thumb pad opposite the index base
            var G = O + eH * eEdge + up * uG;                                          // grip: inner face x edge x grip height
            // a tall thing is held nearer its top: the part above the grip is at most 85 % of the way up to the wrist, so its top
            // stays below the heel of the hand and it hangs from the fingers (a book: 62 % up; a folder / clipboard: higher)
            float tall = box.size.y * rs, top = Mathf.Min((1f - GripUp) * tall, Mathf.Max(.02f * k, .85f * Vector3.Dot(hand.position - G, up)));
            float gripFrac = 1f - top / Mathf.Max(1e-4f, tall);
            // the heel of the hand / wrist / forearm stand proud of the finger pads: what still reaches above the grip leans out
            // from the grip line until its inner face clears them (max 20 deg) - never cuts the wrist
            float lean = 0f; var lower = hand.parent;
            for (int q = 0; q <= 4; q++)
            {
                if (q > 0 && !lower) break;
                var fp = q == 0 ? hand.position : Vector3.Lerp(hand.position, lower.position, q * .25f);
                float r = Mathf.Lerp(.016f, .028f, q * .25f) * k, s = Vector3.Dot(fp - G, up), d = Vector3.Dot(fp - G, n) + r;
                if (s > .01f && s - r < top && d > 0f) lean = Mathf.Max(lean, Mathf.Atan2(d, s));
            }
            lean = Mathf.Min(lean, 20f * Mathf.Deg2Rad);
            var upL = (up * Mathf.Cos(lean) + n * Mathf.Sin(lean)).normalized; var nL = (n * Mathf.Cos(lean) - up * Mathf.Sin(lean)).normalized;
            var fwd = Vector3.Dot(Vector3.Cross(upL, -nL), eH) > 0f ? -nL : nL;        // item +x (its far edge) toward the thumb
            R = Quaternion.LookRotation(fwd, upL);
            bool zToPalm = Vector3.Dot(fwd, nL) < 0f;
            var Lg = new Vector3(box.max.x, box.min.y + gripFrac * box.size.y, zToPalm ? box.max.z : box.min.z);
            p = G - R * (Lg * rs);
            // thumb ROUND the edge (never through it): its pad on the outer face 1.2 cm in from the edge at the grip height; its
            // middle joint just outside the edge, half way through the thing's thickness, toward the wrist by what the thumb's
            // own length needs. Shape half way between the open and the pinch thumb; the base swings the middle joint beside
            // the edge, the middle joint swings the tip onto the face (each max 75 deg).
            var Tg = G + nL * (thick + tt) - eH * (.012f * k);
            Vector3 Tip() => thD.TransformPoint(thD.localPosition * .8f);   // the end bone's own direction (finger bones have no rest turn)
            ch.HandChain(h.left, "Thumb", "open", "pinch", ThumbBend);
            float reach = Vector3.Distance(Tip(), thI.position), de = tt + ThumbOut * k + .012f * k, dn = thick + tt - thick * .55f;
            float du = Mathf.Sqrt(Mathf.Max(0f, reach * reach - de * de - dn * dn));
            var W1 = G + upL * du + eH * (tt + ThumbOut * k) + nL * (thick * .55f);
            float Swing(Transform j, Vector3 from, Vector3 to)
            {
                var q = Quaternion.FromToRotation(from - j.position, to - j.position); q.ToAngleAxis(out float a, out var x);
                if (a > 180f) a -= 360f; a = Mathf.Clamp(a, -75f, 75f);
                if (x.sqrMagnitude > 1e-8f) j.rotation = Quaternion.AngleAxis(a, x) * j.rotation;
                return a;
            }
            float s1 = Swing(thP, thI.position, W1), moved = 0f;
            // the end joint bends until the thumb's last part is exactly as long as the way from its middle joint to the spot
            // (open .. 2x the pinch bend), so the pad lands ON the face instead of pushing through it
            float FitEnd()
            {
                float want = Vector3.Distance(Tg, thI.position), lo = 0f, hi = 2f;
                for (int it = 0; it < 8; it++)
                {
                    float m = (lo + hi) * .5f; ch.HandChain(h.left, "ThumbDistal", "open", "pinch", m);
                    if (Vector3.Distance(Tip(), thI.position) > want) lo = m; else hi = m;
                }
                ch.HandChain(h.left, "ThumbDistal", "open", "pinch", (lo + hi) * .5f);
                return Swing(thI, Tip(), Tg);
            }
            float s2 = FitEnd();
            // the thumb's own length decides the rest: while a thumb joint still stands inside the edge, the thing moves in
            // (toward the little finger) until it clears, and the tip swings again onto the face (3 rounds, max 3 cm)
            for (int round = 0; round < 3; round++)
            {
                float shift = 0f;
                foreach (var qp in new[] { thI.position, Vector3.Lerp(thI.position, thD.position, .5f), thD.position })
                {
                    float qn = Vector3.Dot(qp - G, nL), qe = Vector3.Dot(qp - G, eH);
                    if (qn > -tt && qn < thick + tt * .5f) shift = Mathf.Max(shift, tt - qe);
                }
                shift = Mathf.Min(shift, .03f * k - moved); if (shift <= .001f) break;
                G -= eH * shift; p -= eH * shift; Tg -= eH * shift; moved += shift;
                s2 = FitEnd();
            }
            h.pivot = G + nL * (thick * .5f) - eH * (.012f * k); h.hasPivot = true;
            if (gripDebug && Time.realtimeSinceStartup - gripLogT > 1f)
            {
                gripLogT = Time.realtimeSinceStartup;
                // how deep the thumb (its surface) is inside the thing's box, at 4 points along it
                float deep = 0f; var Ri = Quaternion.Inverse(R); string dw = ""; int pi = 0; var nm = new[] { "joint", "mid", "end joint", "tip" };
                foreach (var qp in new[] { thI.position, Vector3.Lerp(thI.position, thD.position, .5f), thD.position, Tip() })
                {
                    var l = Ri * (qp - p) / rs; var bx = new Bounds(box.center, box.size + Vector3.one * (2f * tt / rs)); pi++;
                    if (!bx.Contains(l)) continue;
                    var dm = Vector3.Min(l - bx.min, bx.max - l); float dd = Mathf.Min(dm.x, Mathf.Min(dm.y, dm.z)) * rs;
                    if (dd > deep) { deep = dd; dw = nm[pi - 1]; }
                }
                Debug.Log($"[PolyApp] [extension grip] {h.who} {h.item}: palm tilt {Mathf.Asin(Mathf.Clamp(n.y, -1f, 1f)) * Mathf.Rad2Deg:F0} deg, pads {n0 * 100f:F1} cm off the palm, lean {lean * Mathf.Rad2Deg:F0} deg, thumb swings {s1:F0} / {s2:F0} deg, moved in {moved * 100f:F1} cm, joint {Vector3.Distance(thI.position, W1) * 100f:F1} cm / tip {Vector3.Distance(Tip(), Tg) * 100f:F1} cm from their spots, thumb {deep * 100f:F1} cm into the thing ({dw})");
            }
            return true;
        }
        // script top "show_locks": true also logs the grip's measures (console, once a second): palm tilt, lean, thumb, how far
        // the thing moved in for the thumb, how deep the thumb is in it
        bool gripDebug => M != null && M.raw != null && M.raw.Get("show_locks") is bool sl && sl; static float gripLogT;
        readonly List<HandItem> handItems = new List<HandItem>();
        bool handItemsBuilt;

        void BuildHandItems()
        {
            handItemsBuilt = true;
            foreach (var h in handItems) { if (h.go) Object.Destroy(h.go); if (h.lockMark) Object.Destroy(h.lockMark); }
            handItems.Clear();
            if (M == null) return;
            var locks = LoadLocks();   // [hold lock]
            // [hold lock] the fitted hold is the DEFAULT (owner: "a lock at the palm and a lock on the prop, no guessing"): every
            // built-in item's own grip point goes into the measured palm / fist with the grip that fits it; `"hold_fit": false`
            // at the script top (or "fit": false on the event) brings back the old placement.
            bool holdFit = !(M.raw != null && M.raw.Get("hold_fit") is bool hfb && !hfb);
            foreach (var e in M.events)
            {
                if (e.kind != "hold_item" && e.kind != "handheld" && e.kind != "hold_prop") continue;
                var h = new HandItem
                {
                    who = e.who, item = (e.S("item", "glass") ?? "glass").ToLowerInvariant(),
                    left = (e.S("hand", "r") ?? "r").ToLowerInvariant().StartsWith("l"), t0 = e.T, reach = e.F("reach", 0.07f), lift = e.F("lift", 0f),
                    size = Mathf.Max(0.05f, e.F("size", 1f)),
                    fit = e.d.Get("fit") is bool efb ? efb : holdFit, reachGiven = e.d.Has("reach"), wrist = Mathf.Clamp(e.F("wrist", 70f), 0f, 90f), armOut = Mathf.Clamp(e.F("arm_out", 16f), 0f, 45f),
                };
                h.aim = e.d.Has("tilt") || e.d.Has("turn"); h.tilt = e.F("tilt", 0f); h.turn = e.F("turn", 0f);   // [prop aim]
                h.roll = e.F("roll", 0f); if (e.d.Has("roll")) h.aim = true;                                       // [aim keys]
                if (e.d.Get("aim_to") is List<object> akl)
                {
                    h.aimKeys = new List<float[]>();
                    foreach (var ko in akl)
                        if (ko is Dictionary<string, object> kd)
                            h.aimKeys.Add(new[] { M.ToTime(kd.F("t", 0f)), Mathf.Max(.01f, kd.F("dur", .6f)),
                                kd.Has("tilt") ? kd.F("tilt") : float.NaN, kd.Has("turn") ? kd.F("turn") : float.NaN, kd.Has("roll") ? kd.F("roll") : float.NaN });
                    h.aimKeys.Sort((x, y) => x[0].CompareTo(y[0]));
                    if (h.aimKeys.Count > 0) h.aim = true; else h.aimKeys = null;
                }
                h.shaft = e.d.Has("shaft") ? Mathf.Clamp(e.F("shaft", .016f), .003f, .08f) : -1f;                   // [spear grip]
                h.grip = JsonExt.Vec(e.d.Get("grip")) ?? Vector3.zero;   // [prop grip] aimed prop: where the hand holds it, metres from its box centre in its own axes
                h.gripAt = Mathf.Clamp(e.F("grip_at", 0f), -3f, 3f); h.curl = Mathf.Clamp01(e.F("curl", .9f));
                h.plant = e.d.Get("plant") is bool plb && plb;
                h.finger = (e.S("finger", null) ?? "").ToLowerInvariant(); if (h.finger != "pinch" && h.finger != "grip" && h.finger != "tray") h.finger = null;   // [prop finger]
                h.loose = Mathf.Clamp01(e.F("loose", 0f));   // [pinch loose] opt-in, 0 = the old pinch shape
                if (JsonExt.Vec(e.d.Get("axis")) is Vector3 pax && pax.sqrMagnitude > 1e-6f) h.axis = pax.normalized;
                h.spin = e.F("spin", 0f);
                if (e.d.Get("aim") is List<object> aml && aml.Count >= 2) { h.aimYaw = System.Convert.ToSingle(aml[0]); h.aimPitch = System.Convert.ToSingle(aml[1]); }
                // [hold lock] the item's lock correction: the file's entry for this item, then the event's own on top
                if (locks != null && locks.TryGetValue(h.item, out var lv) && lv is Dictionary<string, object> ld)
                {
                    h.lockMove = (JsonExt.Vec(ld.Get("lock")) ?? Vector3.zero) * .01f;
                    h.lockTurn = JsonExt.Vec(ld.Get("turn")) ?? Vector3.zero;
                    if (!e.d.Has("grip") && JsonExt.Vec(ld.Get("grip")) is Vector3 lg) h.grip = lg;
                }
                h.lockMove += (JsonExt.Vec(e.d.Get("lock")) ?? Vector3.zero) * .01f;
                h.lockTurn += JsonExt.Vec(e.d.Get("lock_turn")) ?? Vector3.zero;
                if (e.d.Has("until")) h.t1 = M.ToTime(e.F("until")); else h.t1 = e.T + e.F("dur", 4f);
                if (JsonExt.Vec(e.d.Get("drop_from")) is Vector3 dfr && JsonExt.Vec(e.d.Get("drop_to")) is Vector3 dto)
                { h.drop = true; h.dropFrom = dfr; h.dropTo = dto; h.dropEnd = e.d.Has("drop_end") ? M.ToTime(e.F("drop_end")) : h.t1 + 60f; }
                handItems.Add(h);
            }
        }

        static Transform FindDeep(Transform root, string name)
        {
            if (root == null) return null;
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++) { var r = FindDeep(root.GetChild(i), name); if (r != null) return r; }
            return null;
        }

        static Material ItemMat(Color c, float smooth, float alpha = 1f, Color? emission = null)
        {
            var m = WorldKit.Lit(c, smooth, 0, null, emission);
            if (alpha < 1f)
            {
                m.SetFloat("_Surface", 1); m.SetFloat("_Blend", 0);
                m.SetOverrideTag("RenderType", "Transparent");
                m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha); m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                m.SetInt("_ZWrite", 0); m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); m.renderQueue = 3000;
                c.a = alpha; m.SetColor("_BaseColor", c);
            }
            return m;
        }

        static GameObject Prim(PrimitiveType p, Transform parent, Vector3 pos, Vector3 scale, Material m)
        {
            var g = GameObject.CreatePrimitive(p); Object.Destroy(g.GetComponent<Collider>());
            g.transform.SetParent(parent, false); g.transform.localPosition = pos; g.transform.localScale = scale;
            var r = g.GetComponent<MeshRenderer>(); r.sharedMaterial = m; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return g;
        }

        GameObject MakeItem(string item)
        {
            if (item.StartsWith("prop:"))   // [reach] a real copy of a world prop (e.g. "prop:wren_cup_1"), real size
            {
                var pc = GlbWorld.Of(World)?.CloneProp(item.Substring(5));
                if (pc != null) return pc;
            }
            var root = new GameObject("HandItem_" + item);
            switch (item)
            {
                case "phone":
                    {
                        // 7 x 14.5 x .8 cm; screen on +z
                        Prim(PrimitiveType.Cube, root.transform, Vector3.zero, new Vector3(0.072f, 0.148f, 0.009f), ItemMat(new Color(0.05f, 0.05f, 0.06f), 0.8f));
                        Prim(PrimitiveType.Quad, root.transform, new Vector3(0, 0, 0.0047f), new Vector3(0.064f, 0.136f, 1f),
                             ItemMat(new Color(0.3f, 0.6f, 0.95f), 0.9f, 1f, new Color(0.45f, 0.75f, 1.2f))).transform.localRotation = Quaternion.Euler(0, 180, 0);
                        break;
                    }
                case "cup":
                    Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, 0.05f, 0), new Vector3(0.075f, 0.05f, 0.075f), ItemMat(new Color(0.95f, 0.95f, 0.93f), 0.2f));
                    break;
                // [ep1 props 2026-11-08] folder, photo(s), pen, clipboard, hose, book, file (folder alias), flashlight
                case "folder": case "file": case "manila":
                    Prim(PrimitiveType.Cube, root.transform, new Vector3(0, 0.12f, 0), new Vector3(0.23f, 0.30f, 0.012f), ItemMat(new Color(0.82f, 0.66f, 0.38f), 0.15f));
                    Prim(PrimitiveType.Cube, root.transform, new Vector3(0.04f, 0.27f, 0), new Vector3(0.08f, 0.03f, 0.012f), ItemMat(new Color(0.78f, 0.62f, 0.34f), 0.15f));
                    Prim(PrimitiveType.Cube, root.transform, new Vector3(-0.03f, 0.2f, 0.0065f), new Vector3(0.1f, 0.025f, 0.001f), ItemMat(new Color(0.75f, 0.1f, 0.08f), 0.2f)); // red stamp
                    break;
                case "photo": case "photos": case "picture":
                    Prim(PrimitiveType.Cube, root.transform, new Vector3(0, 0.07f, 0), new Vector3(0.10f, 0.14f, 0.002f), ItemMat(new Color(0.96f, 0.96f, 0.94f), 0.4f));
                    Prim(PrimitiveType.Cube, root.transform, new Vector3(0, 0.08f, 0.0012f), new Vector3(0.085f, 0.1f, 0.001f), ItemMat(new Color(0.35f, 0.38f, 0.42f), 0.5f));
                    Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, 0.09f, 0.0022f), new Vector3(0.04f, 0.0005f, 0.04f), ItemMat(new Color(0.85f, 0.08f, 0.06f), 0.3f)).transform.localRotation = Quaternion.Euler(90, 0, 0); // red circle
                    break;
                case "pen":
                    Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, 0.05f, 0), new Vector3(0.009f, 0.07f, 0.009f), ItemMat(new Color(0.08f, 0.1f, 0.25f), 0.7f));
                    Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, 0.125f, 0), new Vector3(0.007f, 0.006f, 0.007f), ItemMat(new Color(0.75f, 0.75f, 0.78f), 0.9f));
                    break;
                case "clipboard":
                    Prim(PrimitiveType.Cube, root.transform, new Vector3(0, 0.15f, 0), new Vector3(0.23f, 0.32f, 0.008f), ItemMat(new Color(0.5f, 0.36f, 0.2f), 0.3f));
                    Prim(PrimitiveType.Cube, root.transform, new Vector3(0, 0.14f, 0.005f), new Vector3(0.21f, 0.28f, 0.001f), ItemMat(new Color(0.95f, 0.95f, 0.92f), 0.2f));
                    Prim(PrimitiveType.Cube, root.transform, new Vector3(0, 0.30f, 0.008f), new Vector3(0.08f, 0.025f, 0.012f), ItemMat(new Color(0.7f, 0.7f, 0.72f), 0.9f));
                    break;
                case "hose": case "nozzle":
                    Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, 0.06f, 0), new Vector3(0.035f, 0.07f, 0.035f), ItemMat(new Color(0.15f, 0.45f, 0.2f), 0.4f));
                    Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, 0.15f, 0), new Vector3(0.02f, 0.03f, 0.02f), ItemMat(new Color(0.7f, 0.6f, 0.2f), 0.8f));
                    Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, -0.15f, 0), new Vector3(0.025f, 0.15f, 0.025f), ItemMat(new Color(0.12f, 0.4f, 0.16f), 0.4f));
                    break;
                case "book":
                    Prim(PrimitiveType.Cube, root.transform, new Vector3(0, 0.1f, 0), new Vector3(0.15f, 0.21f, 0.035f), ItemMat(new Color(0.35f, 0.12f, 0.1f), 0.25f));
                    Prim(PrimitiveType.Cube, root.transform, new Vector3(0.005f, 0.1f, 0), new Vector3(0.14f, 0.2f, 0.03f), ItemMat(new Color(0.92f, 0.88f, 0.78f), 0.1f));
                    break;
                case "flashlight": case "torch":
                    Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, 0.06f, 0), new Vector3(0.03f, 0.08f, 0.03f), ItemMat(new Color(0.1f, 0.1f, 0.1f), 0.6f));
                    Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, 0.145f, 0), new Vector3(0.042f, 0.012f, 0.042f), ItemMat(new Color(1f, 0.95f, 0.8f), 0.9f, 1f, new Color(2f, 1.9f, 1.5f)));
                    break;
                // [ashen 2026-11-08] medieval items. Weapons are built along local +y from the grip (origin) and are real size.
                case "greatsword": case "sword": case "greatsword_back": case "sword_back":
                    {
                        var steel = ItemMat(new Color(.62f, .63f, .66f), .75f); steel.SetFloat("_Metallic", .9f);
                        var dark = ItemMat(new Color(.12f, .09f, .07f), .3f); var iron = ItemMat(new Color(.18f, .18f, .2f), .6f); iron.SetFloat("_Metallic", .8f);
                        Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, 0, 0), new Vector3(.035f, .15f, .035f), dark);          // grip (wrapped leather)
                        Prim(PrimitiveType.Sphere, root.transform, new Vector3(0, -.17f, 0), new Vector3(.055f, .055f, .055f), iron);        // pommel
                        Prim(PrimitiveType.Cube, root.transform, new Vector3(0, .165f, 0), new Vector3(.34f, .035f, .045f), iron);          // crossguard
                        Prim(PrimitiveType.Cube, root.transform, new Vector3(0, .73f, 0), new Vector3(.065f, 1.1f, .012f), steel);          // blade
                        Prim(PrimitiveType.Cube, root.transform, new Vector3(0, .73f, .0065f), new Vector3(.012f, 1.06f, .002f), iron);     // fuller
                        var tip = Prim(PrimitiveType.Cube, root.transform, new Vector3(0, 1.29f, 0), new Vector3(.046f, .046f, .012f), steel);
                        tip.transform.localRotation = Quaternion.Euler(0, 0, 45);
                        if (item.EndsWith("_back"))
                        {
                            // plain leather scabbard over the blade when it sits on the back
                            Prim(PrimitiveType.Cube, root.transform, new Vector3(0, .74f, 0), new Vector3(.085f, 1.13f, .03f), ItemMat(new Color(.16f, .11f, .08f), .25f));
                            Prim(PrimitiveType.Cube, root.transform, new Vector3(0, .25f, 0), new Vector3(.095f, .05f, .036f), iron);
                        }
                        break;
                    }
                case "knife":
                    Prim(PrimitiveType.Cylinder, root.transform, Vector3.zero, new Vector3(.025f, .055f, .025f), ItemMat(new Color(.2f, .13f, .08f), .3f));
                    Prim(PrimitiveType.Cube, root.transform, new Vector3(0, .17f, 0), new Vector3(.03f, .2f, .006f), ItemMat(new Color(.6f, .6f, .62f), .8f));
                    break;
                case "tankard": case "mug":
                    {
                        var w = ItemMat(new Color(.34f, .22f, .12f), .35f); var band = ItemMat(new Color(.2f, .2f, .22f), .6f);
                        Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, .075f, 0), new Vector3(.1f, .075f, .1f), w);
                        Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, .03f, 0), new Vector3(.104f, .008f, .104f), band);
                        Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, .12f, 0), new Vector3(.104f, .008f, .104f), band);
                        Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, .147f, 0), new Vector3(.09f, .003f, .09f), ItemMat(new Color(.85f, .75f, .5f), .2f)); // ale foam
                        Prim(PrimitiveType.Cube, root.transform, new Vector3(.065f, .075f, 0), new Vector3(.02f, .09f, .025f), w); // handle
                        break;
                    }
                case "shovel": case "spade":
                    {
                        var wood = ItemMat(new Color(.36f, .25f, .15f), .3f); var iron = ItemMat(new Color(.25f, .24f, .23f), .45f); iron.SetFloat("_Metallic", .7f);
                        // grip at origin (the fist ~ hip height): blade tip just above the ground, T handle at the chest
                        Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, -.12f, 0), new Vector3(.035f, .45f, .035f), wood);    // shaft
                        Prim(PrimitiveType.Cube, root.transform, new Vector3(0, .34f, 0), new Vector3(.14f, .03f, .03f), wood);          // T handle
                        Prim(PrimitiveType.Cube, root.transform, new Vector3(0, -.68f, 0), new Vector3(.2f, .24f, .015f), iron);         // blade
                        Prim(PrimitiveType.Cube, root.transform, new Vector3(0, -.55f, 0), new Vector3(.05f, .06f, .03f), iron);         // socket
                        break;
                    }
                // [vroid test 2026-11-20] stick (0.9 m), staff (1.5 m, walking staff) and a hand bag. Built along local +y from
                // the grip (origin) like the weapons; the bag hangs below its handle.
                case "stick":
                    Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, .25f, 0), new Vector3(.026f, .45f, .026f), ItemMat(new Color(.42f, .29f, .17f), .3f));
                    break;
                case "staff":
                    Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, -.2f, 0), new Vector3(.03f, .75f, .03f), ItemMat(new Color(.38f, .26f, .15f), .3f));
                    Prim(PrimitiveType.Sphere, root.transform, new Vector3(0, .56f, 0), new Vector3(.05f, .05f, .05f), ItemMat(new Color(.3f, .2f, .12f), .35f));
                    break;
                case "bag": case "handbag":
                    {
                        var body = ItemMat(new Color(.72f, .36f, .42f), .3f); var strap = ItemMat(new Color(.45f, .22f, .26f), .3f);
                        // (first version was measured far too big on screen: as wide as her skirt. Now a 20 x 14 x 7 cm hand bag.)
                        // [finger hold] a hand bag, not a box on two posts: a low rounded strap arch (its flat top, 9 cm, lies in the
                        // hooked fingers at the origin - 0.8 cm) over a 22 x 15 x 8 cm body with a flap and a clasp
                        body = ItemMat(new Color(.98f, .66f, .74f), .3f, 1f, new Color(.3f, .17f, .2f)); strap = ItemMat(new Color(.8f, .42f, .5f), .3f, 1f, new Color(.2f, .1f, .12f));   // a little own light: props read dark next to her lit skin
                        Prim(PrimitiveType.Cube, root.transform, new Vector3(0, -.17f, 0), new Vector3(.22f, .15f, .08f), body);
                        Prim(PrimitiveType.Cube, root.transform, new Vector3(0, -.118f, .003f), new Vector3(.226f, .055f, .084f), strap);  // flap
                        Prim(PrimitiveType.Cube, root.transform, new Vector3(0, -.15f, .045f), new Vector3(.03f, .025f, .008f), ItemMat(new Color(.9f, .78f, .4f), .8f));   // clasp
                        System.Action<Vector3, Vector3> Strap = (a, b) => { var sg = Prim(PrimitiveType.Cube, root.transform, (a + b) * .5f, new Vector3(.012f, (b - a).magnitude + .006f, .012f), strap); sg.transform.localRotation = Quaternion.FromToRotation(Vector3.up, (b - a).normalized); };
                        Strap(new Vector3(-.045f, -.008f, 0), new Vector3(.045f, -.008f, 0));                                               // top (in the hand)
                        for (int sg2 = -1; sg2 <= 1; sg2 += 2)
                        { Strap(new Vector3(sg2 * .045f, -.008f, 0), new Vector3(sg2 * .068f, -.04f, 0)); Strap(new Vector3(sg2 * .068f, -.04f, 0), new Vector3(sg2 * .078f, -.095f, 0)); }
                        break;
                    }
                case "purse": case "purse_belt": case "coin_purse":
                    Prim(PrimitiveType.Sphere, root.transform, new Vector3(0, -.05f, 0), new Vector3(.1f, .11f, .07f), ItemMat(new Color(.3f, .2f, .12f), .25f));
                    Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, .01f, 0), new Vector3(.04f, .015f, .04f), ItemMat(new Color(.25f, .17f, .1f), .25f));
                    Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, .03f, 0), new Vector3(.01f, .03f, .01f), ItemMat(new Color(.2f, .14f, .08f), .2f));
                    break;
                case "coin":
                    { var gold = ItemMat(new Color(.75f, .72f, .7f), .85f); gold.SetFloat("_Metallic", 1f);
                      Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, .03f, 0), new Vector3(.03f, .002f, .03f), gold).transform.localRotation = Quaternion.Euler(90, 0, 0); break; }
                case "candle":
                    Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, .07f, 0), new Vector3(.03f, .07f, .03f), ItemMat(new Color(.9f, .86f, .75f), .3f));
                    Prim(PrimitiveType.Sphere, root.transform, new Vector3(0, .16f, 0), new Vector3(.015f, .03f, .015f), ItemMat(new Color(1f, .7f, .3f), .5f, 1f, new Color(3f, 1.6f, .5f)));
                    break;
                case "mask_side": case "mask_face": // [mask 2026-11-11] oval smiling mask (front face toward +z): worn on the side of the hair or over the face
                    { Material wh = ItemMat(new Color(.93f, .91f, .80f), .25f), bk = ItemMat(new Color(.07f, .06f, .06f), .2f);
                      Prim(PrimitiveType.Sphere, root.transform, Vector3.zero, new Vector3(.17f, .225f, .035f), wh);
                      System.Action<Vector3, float, float> Seg = (p, len, deg) => { var sg = Prim(PrimitiveType.Cube, root.transform, p, new Vector3(len, .007f, .004f), bk); sg.transform.localRotation = Quaternion.Euler(0, 0, deg); };
                      for (int sdm = -1; sdm <= 1; sdm += 2)                                  // closed happy eyes: two short strokes each ( ^ )
                      { Seg(new Vector3(sdm * .036f - .009f, .034f, .0165f), .022f, 32f); Seg(new Vector3(sdm * .036f + .009f, .034f, .0165f), .022f, -32f); }
                      for (int k = -3; k <= 3; k++)                                           // smile: 7 strokes on an arc
                      { float a2 = k * 14f * Mathf.Deg2Rad; Seg(new Vector3(Mathf.Sin(a2) * .06f, -.085f + (1f - Mathf.Cos(a2)) * .06f, .0155f - Mathf.Abs(k) * .0012f), .017f, k * 14f); }
                      Prim(PrimitiveType.Sphere, root.transform, new Vector3(-.052f, -.012f, .0155f), new Vector3(.008f, .008f, .004f), bk);   // the small mole
                      break; }
                case "token_neck": // [ashen] Wren's carved wooden token (front face toward +z), cord loop up to the neck
                    { Material wood = ItemMat(new Color(.55f, .38f, .2f), .3f), cord = ItemMat(new Color(.18f, .13f, .09f), .1f);
                      Prim(PrimitiveType.Cylinder, root.transform, Vector3.zero, new Vector3(.09f, .012f, .09f), wood).transform.localRotation = Quaternion.Euler(90, 0, 0);
                      Prim(PrimitiveType.Cube, root.transform, new Vector3(0, 0, .013f), new Vector3(.045f, .012f, .006f), ItemMat(new Color(.3f, .2f, .1f), .2f));
                      System.Action<Vector3, Vector3> Cord = (a, b) => { var cg = Prim(PrimitiveType.Cube, root.transform, (a + b) * .5f, new Vector3(.008f, (b - a).magnitude, .008f), cord); cg.transform.localRotation = Quaternion.FromToRotation(Vector3.up, (b - a).normalized); }; // [fix 2026-11-09] the cord ran UP and CONVERGED above the token (apex at the nose); now it runs back and out to the neck sides, ends hidden in the collar
                      Cord(new Vector3(-.03f, .03f, -.005f), new Vector3(-.075f, .13f, -.15f));
                      Cord(new Vector3(.03f, .03f, -.005f), new Vector3(.075f, .13f, -.15f));
                      break; }
                case "coat": case "cloak": // [ashen] a coat carried by the collar: hangs from the fist (origin) down along -y, ~0.5 m, sleeves dangling
                    { Material cl = ItemMat(new Color(.50f, .37f, .22f), .15f), cd = ItemMat(new Color(.36f, .26f, .15f), .15f);
                      Prim(PrimitiveType.Cube, root.transform, new Vector3(0, -.03f, 0), new Vector3(.2f, .07f, .09f), cd);               // collar / shoulders gathered in the fist
                      Prim(PrimitiveType.Cube, root.transform, new Vector3(0, -.22f, 0), new Vector3(.26f, .36f, .06f), cl);             // body
                      Prim(PrimitiveType.Cube, root.transform, new Vector3(0, -.45f, 0), new Vector3(.32f, .12f, .07f), cd);             // skirt hem
                      Prim(PrimitiveType.Cube, root.transform, new Vector3(.15f, -.2f, .01f), new Vector3(.07f, .32f, .07f), cl);        // sleeve
                      Prim(PrimitiveType.Cube, root.transform, new Vector3(-.15f, -.2f, .01f), new Vector3(.07f, .32f, .07f), cl);       // sleeve
                      break; }
                case "bread": case "loaf": // [ashen] Kit's stolen loaf: round crust + a lighter torn end
                    Prim(PrimitiveType.Sphere, root.transform, new Vector3(0, .03f, 0), new Vector3(.16f, .09f, .1f), ItemMat(new Color(.62f, .38f, .17f), .2f));
                    Prim(PrimitiveType.Sphere, root.transform, new Vector3(.07f, .03f, 0), new Vector3(.04f, .075f, .085f), ItemMat(new Color(.92f, .84f, .66f), .1f));
                    break;
                default: // glass of water
                    Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, 0.055f, 0), new Vector3(0.07f, 0.055f, 0.07f), ItemMat(new Color(0.85f, 0.95f, 1f), 0.95f, 0.6f));
                    Prim(PrimitiveType.Cylinder, root.transform, new Vector3(0, 0.038f, 0), new Vector3(0.062f, 0.036f, 0.062f), ItemMat(new Color(0.35f, 0.65f, 0.95f), 0.95f, 0.8f));
                    break;
            }
            return root;
        }

        // ---------------- [hold fit] the real fist ----------------
        static readonly Dictionary<Transform, Bounds> fistCache = new Dictionary<Transform, Bounds>();
        static Mesh fistBake;
        /// <summary>The fist box in the HAND bone's local space: the skinned vertices mostly weighted to the hand bone
        /// (block characters are rigid boxes, so this is fixed per character). Fallback: a 10 x 9 x 9 cm box past the wrist.</summary>
        public static Bounds FistLocal(PolyCharacter ch, Transform hand)
        {
            var key = hand;
            if (fistCache.TryGetValue(key, out var fb)) return fb;
            bool any = false; Bounds b = default;
            foreach (var smr in ch.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (!smr.sharedMesh || smr.bones == null) continue;
                int hi = System.Array.IndexOf(smr.bones, hand); if (hi < 0) continue;
                var bw = smr.sharedMesh.boneWeights; if (bw == null || bw.Length == 0) continue;
                if (!fistBake) fistBake = new Mesh();
                smr.BakeMesh(fistBake, true);
                var vs = fistBake.vertices; if (vs.Length != bw.Length) continue;
                var M = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
                for (int i = 0; i < vs.Length; i++)
                {
                    var w = bw[i]; float wh = (w.boneIndex0 == hi ? w.weight0 : 0) + (w.boneIndex1 == hi ? w.weight1 : 0) + (w.boneIndex2 == hi ? w.weight2 : 0) + (w.boneIndex3 == hi ? w.weight3 : 0);
                    if (wh < .5f) continue;
                    var lp = hand.InverseTransformPoint(M.MultiplyPoint3x4(vs[i]));
                    if (!any) { b = new Bounds(lp, Vector3.zero); any = true; } else b.Encapsulate(lp);
                }
            }
            if (!any)
            {
                float rs = ch.Height / 1.75f; var along = hand.parent ? (hand.position - hand.parent.position).normalized : Vector3.down;
                var c = hand.InverseTransformPoint(hand.position + along * .05f * rs);
                b = new Bounds(c, hand.InverseTransformVector(new Vector3(.09f, .1f, .09f) * rs)); b.extents = new Vector3(Mathf.Abs(b.extents.x), Mathf.Abs(b.extents.y), Mathf.Abs(b.extents.z));
            }
            fistCache[key] = b; return b;
        }

        /// <summary>World point inside the fist: from its far (finger) end, 'inFrac' of the fist length back toward the wrist.</summary>
        public static Vector3 FistGrip(PolyCharacter ch, Transform hand, Vector3 alongW, float inFrac)
        {
            var fb = FistLocal(ch, hand);
            var la = hand.InverseTransformDirection(alongW).normalized;
            float half = Mathf.Abs(la.x) * fb.extents.x + Mathf.Abs(la.y) * fb.extents.y + Mathf.Abs(la.z) * fb.extents.z;
            var farW = hand.TransformPoint(fb.center + la * half); var nearW = hand.TransformPoint(fb.center - la * half);
            return Vector3.Lerp(farW, nearW, inFrac);
        }
        /// <summary>Half the fist's size (world metres) along any world direction.</summary>
        public static float FistHalf(PolyCharacter ch, Transform hand, Vector3 dirW)
        {
            var fb = FistLocal(ch, hand); var la = hand.InverseTransformDirection(dirW).normalized;
            float half = Mathf.Abs(la.x) * fb.extents.x + Mathf.Abs(la.y) * fb.extents.y + Mathf.Abs(la.z) * fb.extents.z;
            return hand.TransformVector(la * half).magnitude;
        }
        /// <summary>Fist length (world metres) along the forearm direction.</summary>
        public static float FistLength(PolyCharacter ch, Transform hand, Vector3 alongW)
        {
            var fb = FistLocal(ch, hand); var la = hand.InverseTransformDirection(alongW).normalized;
            float half = Mathf.Abs(la.x) * fb.extents.x + Mathf.Abs(la.y) * fb.extents.y + Mathf.Abs(la.z) * fb.extents.z;
            return (hand.TransformPoint(fb.center + la * half) - hand.TransformPoint(fb.center - la * half)).magnitude;
        }

        // item-local grip points (unit item, before scale): where the fist closes on it
        static Vector3 GripOf(string item, bool raised)
        {
            switch (item)
            {
                case "glass": return new Vector3(0, .05f, 0);
                case "cup": return new Vector3(0, .045f, 0);
                case "tankard": case "mug": return new Vector3(.072f, .075f, 0);         // the handle
                case "candle": return new Vector3(0, .045f, 0);
                case "flashlight": case "torch": return new Vector3(0, .05f, 0);
                case "pen": return new Vector3(0, .05f, 0);
                case "hose": case "nozzle": return new Vector3(0, .05f, 0);
                case "bread": case "loaf": return new Vector3(0, .03f, 0);
                case "purse": case "coin_purse": return new Vector3(0, .035f, 0);          // the tied neck, bag hangs below
                case "coin": return new Vector3(0, .012f, 0);                               // coin shows above the fist
                case "phone": return new Vector3(0, -.04f, 0);
                case "folder": case "file": case "manila": return raised ? new Vector3(0, .0f, 0) : new Vector3(0, .25f, 0);
                case "clipboard": return raised ? new Vector3(0, .02f, 0) : new Vector3(0, .28f, 0);
                case "book": return raised ? new Vector3(0, .02f, 0) : new Vector3(0, .18f, 0);
                case "photo": case "photos": case "picture": return raised ? new Vector3(0, .015f, 0) : new Vector3(0, .12f, 0);
                case "coat": case "cloak": return new Vector3(0, -.03f, 0);
                default: return new Vector3(0, .05f, 0);
            }
        }
        static bool IsFlat(string it) => it == "folder" || it == "file" || it == "manila" || it == "clipboard" || it == "book" || it == "photo" || it == "photos" || it == "picture";

        void PlaceFit(HandItem h, Track tr, Transform hand, float s)
        {
            var ch = tr.ch; float rs = ch.Height / 1.75f, floorY = ch.transform.position.y;
            // [rbx hold] Roblox characters ONLY: real-size items (the 1.5x of block props is far too big for their small hands:
            // a cup as long as the forearm) held against their own measured palm. Every other character: unchanged.
            bool rbxHold = ch.RbxPalmSurface(h.left, out var rbxPalm, out var rbxPalmN);   // [rbx palm surface] ON the palm, not inside the hand
            if (rbxHold) s = rs * h.size;
            var along = hand.parent ? (hand.position - hand.parent.position) : -hand.up; along = along.sqrMagnitude > 1e-6f ? along.normalized : Vector3.down;
            // grip point = 35 % of the fist length in from the fist's far (finger) end: the fist closes on the item and most
            // of the item shows past it (centred in the box, a block fist hid the top half of a cup)
            var C = FistGrip(ch, hand, along, .35f);
            var yaw = Quaternion.Euler(0, tr.state.yawDeg, 0); var fwd = yaw * Vector3.forward; var right = yaw * Vector3.right;
            var outward = h.left ? -right : right;
            bool hanging = along.y < -.5f;
            if (h.reachGiven) C += along * h.reach * rs;
            C += Vector3.up * h.lift * rs;
            string it = h.item;
            bool hangIt = it == "shovel" || it == "spade" || it == "staff" || it == "bag" || it == "handbag";   // [vroid test] staff / bag hang upright like the shovel
            if (it == "greatsword" || it == "sword" || it == "knife" || it == "stick" || hangIt)
            {
                bool blade = !hangIt;
                float L = (it == "knife" ? .28f : it == "stick" ? .72f : blade ? 1.32f : it == "staff" ? .96f : it == "bag" || it == "handbag" ? .36f : .82f) * rs;
                if (blade && rbxHold)
                {
                    // [rbx hold] Roblox characters ONLY: a hammer grip. The handle lies ACROSS the palm and the blade leaves the fist on
                    // the thumb side, not out of the knuckles along the forearm (that read as a claw growing from the hand).
                    // Raised arm: blade up and a little forward; hanging arm: blade forward and down.
                    var thumb = h.left ? Vector3.Cross(along, rbxPalmN) : Vector3.Cross(rbxPalmN, along);
                    var bd = (thumb.normalized + along * (hanging ? 1f : .3f)).normalized;
                    var gp = rbxPalm + rbxPalmN * (.016f * rs) + Vector3.up * h.lift * rs;   // handle radius in front of the palm
                    if (gp.y + bd.y * L < floorY + .05f)
                        for (float u = .02f; u <= 1.001f; u += .02f) { var d2 = Vector3.Slerp(bd, thumb.normalized, u).normalized; bd = d2; if (gp.y + d2.y * L >= floorY + .05f) break; }
                    var fc = rbxPalmN - bd * Vector3.Dot(rbxPalmN, bd); fc = fc.sqrMagnitude > 1e-6f ? fc.normalized : fwd;
                    h.go.transform.SetPositionAndRotation(gp, Quaternion.LookRotation(fc, bd));
                    h.go.transform.localScale = Vector3.one * rs;
                    return;
                }
                // blades continue the forearm; the shovel hangs straight down from the fist. If the far end would enter the
                // floor, tilt it FORWARD (toward where the character faces) just enough to clear it by 5 cm.
                var dir = blade ? along : Vector3.down;
                var fwdDown = (fwd - Vector3.up * .15f).normalized;
                if (C.y + dir.y * L < floorY + .05f)
                    for (float u = .02f; u <= 1.001f; u += .02f) { var d = Vector3.Slerp(dir, fwdDown, u).normalized; dir = d; if (C.y + d.y * L >= floorY + .05f) break; }
                var side = Vector3.Cross(dir, fwd); if (side.sqrMagnitude < 1e-4f) side = Vector3.Cross(dir, right);
                var face = Vector3.Cross(side.normalized, dir);
                if (blade) h.go.transform.SetPositionAndRotation(C, Quaternion.LookRotation(face, dir));
                else h.go.transform.SetPositionAndRotation(C, Quaternion.LookRotation(face, -dir));      // shovel is built blade-down (-y)
                h.go.transform.localScale = Vector3.one * rs;
                return;
            }
            float sc = (it == "coat" || it == "cloak") ? rs : s;
            Quaternion R;
            if (it == "phone" || IsFlat(it))
            {
                if (hanging) R = Quaternion.LookRotation(outward, Vector3.up);                    // flat side against the leg, content outward
                else { var d = ch.HeadWorld - C; d.y *= .4f; R = Quaternion.LookRotation(d.sqrMagnitude > 1e-4f ? d.normalized : fwd, Vector3.up); }
            }
            else if (it == "coat" || it == "cloak") R = Quaternion.LookRotation(outward, Vector3.up); // hangs flat beside the leg, not across it
            else if (it == "tankard" || it == "mug" || it == "bread" || it == "loaf") R = yaw * Quaternion.Euler(0, 90, 0); // handle / long side points back-forward: the body sits in front of the fist, not in the hip
            else R = yaw;
            if (rbxHold && !hanging && (it == "phone" || IsFlat(it)))
            {
                // [rbx palm surface] a phone / book / folder in a raised Roblox hand lies FLAT ON THE PALM (its thin axis along the
                // palm normal, its long side along the fingers), not edge-on through the fist
                var up2 = Vector3.ProjectOnPlane(along, rbxPalmN); if (up2.sqrMagnitude < 1e-6f) up2 = Vector3.up;
                R = Quaternion.LookRotation(rbxPalmN, up2.normalized);
                C = rbxPalm + rbxPalmN * ((it == "phone" ? .006f : .014f) * sc) + (h.reachGiven ? along * h.reach * rs : Vector3.zero) + Vector3.up * h.lift * rs;
            }
            if (!(it == "phone" || IsFlat(it) || it == "coat" || it == "cloak" || it == "purse" || it == "coin_purse"))
            {
                // upright items: the fist closes on the item's grip at the fist's MIDDLE. On a hanging arm the item is also
                // pushed forward so it sits IN FRONT of the fist (block hands have no fingers: centred under the sleeve it
                // reads as floating). Tankard / mug: held by the handle, the body already sits beside the fist.
                C = FistGrip(ch, hand, along, .5f) + (h.reachGiven ? along * h.reach * rs : Vector3.zero) + Vector3.up * h.lift * rs;
                if (rbxHold && hanging && it != "tankard" && it != "mug")
                {
                    // [rbx carry] a hanging arm carrying an upright cup / glass / bottle: the WRIST bends (~70 deg) so the hand points
                    // forward and its fingers wrap round the upright item, like carrying a coffee at your side. The fist's grip axis is
                    // then vertical = the item's axis (before: fingers pointing down, an upright cup pressed beside the hand).
                    // the arm swings OUT a little first (a Roblox arm hangs against the hip: the cup would be inside the body)
                    var upArm = hand.parent ? hand.parent.parent : null;
                    // [fingerless arms] a VRoid hand is one rigid piece: the 70 deg carry bend sheared its thumb (user close-up) -> no bend
                    if (ch.FingerlessHands) h.wrist = 0f;
                    if (upArm && h.wrist > 0.5f)
                    {
                        var abAx = Vector3.Cross(Vector3.down, outward);
                        if (abAx.sqrMagnitude > 1e-6f) upArm.rotation = Quaternion.AngleAxis(h.armOut, abAx.normalized) * upArm.rotation;
                        along = (hand.position - hand.parent.position).normalized;
                    }
                    var bendAx = Vector3.Cross(along, fwd);
                    if (bendAx.sqrMagnitude > 1e-6f && h.wrist > 0.5f)
                    {
                        hand.rotation = Quaternion.AngleAxis(h.wrist, bendAx.normalized) * hand.rotation;
                        ch.RbxPalmSurface(h.left, out rbxPalm, out rbxPalmN);
                    }
                    C = rbxPalm + rbxPalmN * (.03f * sc) + Vector3.up * h.lift * rs;
                }
                else if (rbxHold && !hanging) C = rbxPalm + rbxPalmN * (.03f * sc) + (h.reachGiven ? along * h.reach * rs : Vector3.zero) + Vector3.up * h.lift * rs;   // [rbx hold] raised arm: in the palm, fingers round it
                else if (hanging && it != "tankard" && it != "mug") C += fwd * FistHalf(ch, hand, fwd) * .9f;
            }
            if (it == "phone" && !hanging && !rbxHold)
            {
                // a phone at the ear must stay OUTSIDE the head: keep its centre beyond the head box's side face
                var hb = ch.Bone("Head");
                if (hb)
                {
                    // the head's real box (vertices skinned to the head bone); slide the phone sideways out of it, 0.5 cm steps
                    var hbox = FistLocal(ch, hb); var hc = hb.TransformPoint(hbox.center); var away = C - hc; away.y = 0;
                    if (away.sqrMagnitude > 1e-6f) away.Normalize(); else away = outward;
                    var gg = GripOf("phone", true) * sc; var half = new Vector3(.036f, .074f, .0045f) * sc;
                    for (int k = 0; k < 40; k++)
                    {
                        var ctr = C - R * gg; bool inside = false;
                        for (int cx = -1; cx <= 1 && !inside; cx += 2) for (int cy = -1; cy <= 1 && !inside; cy += 2) for (int cz = -1; cz <= 1 && !inside; cz += 2)
                                    if (hbox.Contains(hb.InverseTransformPoint(ctr + R * Vector3.Scale(half, new Vector3(cx, cy, cz))))) inside = true;
                        if (!inside) break;
                        C += away * .005f;
                    }
                }
            }
            var g = rbxHold && !hanging && (it == "phone" || IsFlat(it)) ? Vector3.zero : GripOf(it, !hanging);
            h.go.transform.SetPositionAndRotation(C - R * (g * sc), R);
            h.go.transform.localScale = Vector3.one * sc;
        }

        /// <summary>[holdcheck 2026-11-09] READ-ONLY numbers for every hand item shown at the current Evaluate (call after
        /// Evaluate(t)). Samples each part of the item (27 points per primitive box) and reports: gap from the fist centre
        /// (floating), lowest point vs the character's floor (into the ground), deepest point inside the torso / legs
        /// (through the body), long axis angle from vertical and the far end's height (blades / shovel / clipboard).</summary>
        public List<Dictionary<string, object>> HoldCheck()
        {
            var res = new List<Dictionary<string, object>>();
            foreach (var h in handItems)
            {
                if (!h.go || !h.go.activeInHierarchy) continue;
                Track tr = null; foreach (var x in tracks) if (x.def.id == h.who) { tr = x; break; }
                if (tr == null || tr.ch == null) continue;
                var ch = tr.ch; float rs = ch.Height / 1.75f;
                bool worn = h.item.EndsWith("_back") || h.item.EndsWith("_belt") || h.item.EndsWith("_neck") || h.item.StartsWith("mask_");
                Transform hand = worn ? null : (h.hand ? h.hand : ch.Bone(h.left ? "LeftHand" : "RightHand"));
                // sample points
                var pts = new List<Vector3>();
                foreach (var mf in h.go.GetComponentsInChildren<MeshFilter>())
                {
                    if (!mf.sharedMesh) continue; var b = mf.sharedMesh.bounds; var M = mf.transform.localToWorldMatrix;
                    // a grid every ~1.5 cm (2..12 per axis) so thin shafts / handles / edges are not missed
                    var ws = M.MultiplyVector(Vector3.right * b.size.x).magnitude; var hs = M.MultiplyVector(Vector3.up * b.size.y).magnitude; var ds = M.MultiplyVector(Vector3.forward * b.size.z).magnitude;
                    int nx = Mathf.Clamp(Mathf.CeilToInt(ws / .015f) + 1, 2, 12), ny = Mathf.Clamp(Mathf.CeilToInt(hs / .015f) + 1, 2, 12), nz = Mathf.Clamp(Mathf.CeilToInt(ds / .015f) + 1, 2, 12);
                    for (int i = 0; i < nx; i++) for (int j = 0; j < ny; j++) for (int k = 0; k < nz; k++)
                                pts.Add(M.MultiplyPoint3x4(b.min + Vector3.Scale(b.size, new Vector3(i / (nx - 1f), j / (ny - 1f), k / (nz - 1f)))));
                }
                if (pts.Count == 0) continue;
                float floorY = ch.transform.position.y, minY = float.MaxValue; foreach (var p in pts) minY = Mathf.Min(minY, p.y);
                // fist centre: a little along forearm -> hand
                // grip: the item must reach INTO the real fist box (measured hand vertices), not just be near the wrist
                float palmGap = -1; int inFist = 0; float depth = 0f, fistLen = 0f;
                if (hand)
                {
                    // grip depth: how far the item reaches into the fist, measured back from the fist's finger end
                    var alW = hand.parent ? (hand.position - hand.parent.position).normalized : Vector3.down;
                    var farW = FistGrip(ch, hand, alW, 0f); fistLen = FistLength(ch, hand, alW);
                    var fbl = FistLocal(ch, hand); var fbx2 = new Bounds(fbl.center, fbl.size + Vector3.one * .002f);
                    foreach (var p in pts) if (fbx2.Contains(hand.InverseTransformPoint(p))) depth = Mathf.Max(depth, Vector3.Dot(farW - p, alW));
                    var fb = FistLocal(ch, hand); var fbx = new Bounds(fb.center, fb.size + Vector3.one * .002f);
                    palmGap = float.MaxValue;
                    // extra dense samples on the item so a thin handle / edge is not missed
                    foreach (var p in pts)
                    {
                        var lp = hand.InverseTransformPoint(p);
                        if (fbx.Contains(lp)) { inFist++; palmGap = 0; continue; }
                        var cp = fbx.ClosestPoint(lp); palmGap = Mathf.Min(palmGap, hand.TransformVector(cp - lp).magnitude);
                    }
                    // [finger hold] real fingers: the item must pass through the model's own grip point (inside the closed fingers)
                    if (h.fingerKind != null && ch.FingerHold(h.left, h.fingerKind, out var fc, out var fax, out var fn, false))
                    {
                        // exact: the nearest point of every part's box to the grip point (the sample grid is too coarse for a long shaft)
                        float gmin = float.MaxValue; inFist = 0;
                        foreach (var mf in h.go.GetComponentsInChildren<MeshFilter>())
                        {
                            if (!mf.sharedMesh) continue; var lb = mf.sharedMesh.bounds;
                            var near = mf.transform.TransformPoint(lb.ClosestPoint(mf.transform.InverseTransformPoint(fc)));
                            float dd = Vector3.Distance(near, fc); gmin = Mathf.Min(gmin, dd); if (dd < .03f) inFist++;
                        }
                        float rad = h.fingerKind == "cup" ? .05f : h.fingerKind == "tray" || h.fingerKind == "carry" ? .03f : .02f;
                        palmGap = Mathf.Max(0f, gmin - rad); depth = fistLen;
                    }
                }
                // body: torso box (character frame) + leg capsules; the holding arm is not checked
                var hips = ch.Bone("Hips"); var chest = ch.Bone("UpperChest") ?? ch.Bone("Chest") ?? ch.Bone("Spine");
                float deepest = 0f; string where = "";
                if (hips && chest)
                {
                    var up = (chest.position - hips.position).normalized; var fwd = Vector3.ProjectOnPlane(Quaternion.Euler(0, tr.state.yawDeg, 0) * Vector3.forward, up).normalized; var right = Vector3.Cross(up, fwd);
                    float y0 = -.06f * rs, y1 = Vector3.Distance(chest.position, hips.position) + .14f * rs, hw = .21f * rs, hd = .12f * rs;
                    foreach (var p in pts)
                    {
                        var d = p - hips.position; float u = Vector3.Dot(d, up), x = Mathf.Abs(Vector3.Dot(d, right)), z = Mathf.Abs(Vector3.Dot(d, fwd));
                        if (u > y0 && u < y1 && x < hw && z < hd) { float pen = Mathf.Min(hw - x, hd - z); if (pen > deepest) { deepest = pen; where = "torso"; } }
                    }
                }
                // head: a box around the head bone (block heads are cubes ~ 0.27 m per side x height/1.75)
                var headB = ch.Bone("Head");
                if (headB)
                {
                    // the head's real box: vertices skinned to the head bone (head-local), depth = distance to the nearest face
                    var hbx = FistLocal(ch, headB);
                    foreach (var p in pts)
                    {
                        var lp = headB.InverseTransformPoint(p); if (!hbx.Contains(lp)) continue;
                        var dmin = Vector3.Min(lp - hbx.min, hbx.max - lp);
                        float pen = Mathf.Min(Mathf.Abs(headB.TransformVector(new Vector3(dmin.x, 0, 0)).magnitude), Mathf.Min(headB.TransformVector(new Vector3(0, dmin.y, 0)).magnitude, headB.TransformVector(new Vector3(0, 0, dmin.z)).magnitude));
                        if (pen > deepest) { deepest = pen; where = "head"; }
                    }
                }
                foreach (var side in new[] { "Left", "Right" })
                {
                    var a = ch.Bone(side + "UpperLeg"); var b = ch.Bone(side + "LowerLeg"); var f = ch.Bone(side + "Foot");
                    void Seg(Transform s0, Transform s1, float r)
                    {
                        if (!s0 || !s1) return;
                        foreach (var p in pts)
                        {
                            var ab = s1.position - s0.position; float u = Mathf.Clamp01(Vector3.Dot(p - s0.position, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
                            float pen = r - Vector3.Distance(p, s0.position + ab * u); if (pen > deepest) { deepest = pen; where = side.ToLower() + " leg"; }
                        }
                    }
                    Seg(a, b, .08f * rs); Seg(b, f, .07f * rs);
                }
                // long axis = item local +y (blades, shovel, flat items are built along +y)
                var axis = h.go.transform.up; float axisDeg = Vector3.Angle(axis, Vector3.up);
                float farY = float.MinValue; Vector3 o = h.go.transform.position; float best = -1;
                foreach (var p in pts) { float pr = Vector3.Dot(p - o, axis); if (pr > best) { best = pr; farY = p.y; } }
                var r = new Dictionary<string, object> {
                    { "who", h.who }, { "item", h.item }, { "hand", worn ? "worn" : h.left ? "l" : "r" },
                    { "palm_gap_cm", palmGap < 0 ? (object)null : Mathf.Round(palmGap * 1000f) / 10f }, { "points_in_fist", inFist }, { "fit", h.fit }, { "grip_depth_cm", Mathf.Round(depth * 1000f) / 10f }, { "fist_len_cm", Mathf.Round(fistLen * 1000f) / 10f },
                    { "lowest_above_floor_cm", Mathf.Round((minY - floorY) * 1000f) / 10f },
                    { "inside_body_cm", Mathf.Round(deepest * 1000f) / 10f }, { "inside_where", where },
                    { "axis_from_up_deg", Mathf.Round(axisDeg) }, { "far_end_above_floor_cm", Mathf.Round((farY - floorY) * 1000f) / 10f },
                    { "length_cm", Mathf.Round(Mathf.Max(0, best) * 1000f) / 10f },
                };
                var issues = new List<string>();
                if (!worn && palmGap > .005f) issues.Add("floating: nearest part " + Mathf.Round(palmGap * 1000f) / 10f + " cm outside the fist");
                else if (!worn && fistLen > 0 && depth < .2f * fistLen) issues.Add("barely held: only " + Mathf.Round(depth * 1000f) / 10f + " cm of the item inside the fist (fist " + Mathf.Round(fistLen * 100f) + " cm) - reads as hanging under the hand");
                if (minY < floorY - .01f) issues.Add("into the ground " + Mathf.Round((floorY - minY) * 100f) + " cm");
                if (deepest > .02f) issues.Add("through the " + where + " " + Mathf.Round(deepest * 100f) + " cm");
                r["issues"] = issues;
                res.Add(r);
            }
            return res;
        }

        /// <summary>Called every Evaluate after the characters are posed.</summary>
        void EvalHandItems(float t)
        {
            if (!handItemsBuilt) BuildHandItems();
            foreach (var h0 in handItems) h0.inHand = false;
            EvalHandItemsPlace(t);
            // [hold lock] every item placed in a hand this frame gets its lock correction (and the lock marker)
            foreach (var h in handItems)
            {
                if (!h.inHand) { if (h.lockMark) h.lockMark.SetActive(false); continue; }
                Track tr = null; foreach (var x in tracks) if (x.def.id == h.who) { tr = x; break; }
                if (tr != null && tr.ch != null) ApplyLock(h, tr);
                if (h.drop) { h.lastPos = h.go.transform.position; h.hasLast = true; }   // a drop starts where the locked item was
            }
        }

        void EvalHandItemsPlace(float t)
        {
            foreach (var h in handItems)
            {
                Track tr = null; foreach (var x in tracks) if (x.def.id == h.who) { tr = x; break; }
                if (h.drop && tr != null && tr.ch != null && t > h.t1 && t <= h.dropEnd)
                {
                    // [drop] free fall from the hand: accelerates, lands, one small bounce, settles tilted back to upright
                    if (!h.go) h.go = MakeItem(h.item);
                    float ds = tr.ch.Height / 1.6f * 1.5f * h.size, g = 9.8f, dtt = t - h.t1;
                    var from = h.hasLast ? h.lastPos : h.dropFrom;
                    float restY = h.dropTo.y + .105f * ds;
                    float hh = Mathf.Max(.05f, from.y - restY), tf = Mathf.Sqrt(2f * hh / g);
                    Vector3 dp; float tilt;
                    if (dtt < tf) { float u = dtt / tf; dp = new Vector3(Mathf.Lerp(from.x, h.dropTo.x, u), from.y - .5f * g * dtt * dtt, Mathf.Lerp(from.z, h.dropTo.z, u)); tilt = 28f * u * u; }
                    else
                    {
                        float b = dtt - tf, vb = .3f * g * tf, air = 2f * vb / g;
                        if (b < air) { dp = new Vector3(h.dropTo.x, restY + vb * b - .5f * g * b * b, h.dropTo.z); tilt = Mathf.Lerp(28f, -6f, b / air); }
                        else { dp = new Vector3(h.dropTo.x, restY, h.dropTo.z); tilt = Mathf.Lerp(-6f, 0f, Mathf.Clamp01((b - air) / .2f)); }
                    }
                    h.go.SetActive(true);
                    h.go.transform.SetPositionAndRotation(dp, Quaternion.Euler(tilt, tr.state.yawDeg, 0));
                    h.go.transform.localScale = Vector3.one * ds;
                    continue;
                }
                bool on = tr != null && tr.ch != null && tr.state.visible && t >= h.t0 && t <= h.t1;
                if (!on) { if (h.go) h.go.SetActive(false); continue; }
                if (!h.go) { h.go = MakeItem(h.item); }
                // [mask 2026-11-11] "mask_side" = on the side of the hair (character's left, tilted back), "mask_face" = over the face.
                // Two events one after the other move it (side until T, face from T). "reach" = further out (m), "lift" = up (m).
                if (h.item == "mask_side" || h.item == "mask_face")
                {
                    var hd = tr.ch.Bone("Head");
                    if (hd == null) { h.go.SetActive(false); continue; }
                    h.go.SetActive(true);
                    float ms = tr.ch.Height / 1.75f * h.size; var eye = tr.ch.HeadWorld;
                    Vector3 hf = hd.forward, hu = hd.up, hr = hd.right;
                    if (h.item == "mask_face")
                        h.go.transform.SetPositionAndRotation(eye + hf * (.035f + h.reach) * ms - hu * (.02f - h.lift) * ms, Quaternion.LookRotation(hf, hu));
                    else
                    {
                        var outw = (-hr * .82f + hf * .35f + hu * .45f).normalized;      // faces out to the side, a little forward and up
                        var mup = (hu - outw * Vector3.Dot(hu, outw)).normalized;
                        h.go.transform.SetPositionAndRotation(eye - hr * (.105f + h.reach) * ms + hu * (.10f + h.lift) * ms - hf * .075f * ms, Quaternion.LookRotation(outw, mup) * Quaternion.Euler(0, 0, -14f));
                    }
                    h.go.transform.localScale = Vector3.one * ms;
                    continue;
                }
                // [ashen] worn items (on the body, not in a hand): greatsword_back, sword_back, purse_belt
                bool worn = h.item.EndsWith("_back") || h.item.EndsWith("_belt") || h.item.EndsWith("_neck");
                if (worn)
                {
                    // a drawn sword hides the one on the back
                    if (h.item.EndsWith("_back")) { bool drawn = false; foreach (var o in handItems) if (o != h && o.who == h.who && (o.item == "greatsword" || o.item == "sword") && t >= o.t0 && t <= o.t1) { drawn = true; break; } if (drawn) { h.go.SetActive(false); continue; } }
                    var chest = tr.ch.Bone("UpperChest") ?? tr.ch.Bone("Chest") ?? tr.ch.Bone("Spine");
                    var hips = tr.ch.Bone("Hips");
                    if (chest == null || hips == null) { h.go.SetActive(false); continue; }
                    h.go.SetActive(true);
                    float rs = tr.ch.Height / 1.75f * h.size; // real size for a person of that height (x opt-in "size")
                    var up = (chest.position - hips.position); up = up.sqrMagnitude > 1e-6f ? up.normalized : Vector3.up;
                    var fwd = Vector3.ProjectOnPlane(Quaternion.Euler(0, tr.state.yawDeg, 0) * Vector3.forward, up).normalized;
                    var right = Vector3.Cross(up, fwd);
                    var frame = Quaternion.LookRotation(fwd, up);
                    if (h.item.EndsWith("_back"))
                    {
                        // grip over the right shoulder, blade down across the back to the left hip
                        var wpos = chest.position + up * (.2f + h.lift) * rs - fwd * (.19f + h.reach) * rs + right * .14f * rs;
                        // blade (item +y) points down and across to the left hip; set the axis explicitly (no euler guessing)
                        var bladeDir = (-up * Mathf.Cos(35f * Mathf.Deg2Rad) - right * Mathf.Sin(35f * Mathf.Deg2Rad)).normalized;
                        h.go.transform.SetPositionAndRotation(wpos, Quaternion.LookRotation(fwd, bladeDir));
                    }
                    else if (h.item.EndsWith("_neck"))
                    {
                        // [ashen] Wren's carved token on a cord: on the chest, in front of the body
                        var wpos = chest.position + up * (.02f + h.lift) * rs + fwd * (.17f + h.reach) * rs;
                        h.go.transform.SetPositionAndRotation(wpos, frame);
                    }
                    else
                    {
                        var wpos = hips.position + right * .2f * rs + fwd * .04f * rs - up * (.02f - h.lift) * rs;
                        h.go.transform.SetPositionAndRotation(wpos, frame);
                    }
                    h.go.transform.localScale = Vector3.one * rs;
                    continue;
                }
                if (!h.hand) h.hand = tr.ch.Bone(h.left ? "LeftHand" : "RightHand") ?? FindDeep(tr.ch.transform, h.left ? "LeftHand" : "RightHand");
                if (!h.hand) { h.go.SetActive(false); Debug.Log("[PolyApp] [hand items] no hand bone for " + h.who); continue; }
                h.go.SetActive(true);
                h.inHand = true;   // [hold lock]
                // palm: a little along the hand toward the fingers (hand bone +y), a touch to the palm side
                // block characters: chunky hands (~12 cm), items 1.5x real size so they read and stick out of the fist
                var hand = h.hand; float s = tr.ch.Height / 1.6f * 1.5f * h.size;
                h.fingerKind = null; h.hasPivot = false;
                if (!h.item.StartsWith("prop:") && PlaceFinger(h, tr, hand))   // [finger hold] real fingers close round the item
                {
                    if (h.drop) { h.lastPos = h.go.transform.position; h.hasLast = true; }
                    continue;
                }
                bool rbxHold0 = tr.ch.RbxPalmSurface(h.left, out var rbxPalm0, out var rbxPalmN0);   // [rbx hold] Roblox characters only; ON the palm surface
                if (rbxHold0) tr.ch.RbxGrip(h.left, h.item);                                    // fingers close round the item (the palm point does not move with them)
                if (rbxHold0) s = tr.ch.Height / 1.75f * h.size;                                // real size for their small hands
                if (h.fit && !h.item.StartsWith("prop:"))
                {
                    PlaceFit(h, tr, hand, s);
                    if (h.drop) { h.lastPos = h.go.transform.position; h.hasLast = true; }
                    continue;
                }
                // along forearm -> hand (works for both hands; the bone's local up flips between rigs/sides)
                var along = hand.parent ? (hand.position - hand.parent.position) : hand.up;
                along = along.sqrMagnitude > 1e-6f ? along.normalized : Vector3.down;
                var pos = hand.position + along * h.reach * s + Vector3.up * h.lift * s;
                if (h.item == "greatsword" || h.item == "sword" || h.item == "knife" || h.item == "stick")
                {
                    // [ashen] blades follow the arm: grip in the fist, blade continuing the forearm line (lowered when the arm hangs,
                    // up in a slash), flat side facing the way the character looks. Real size (not the 1.5x of small props).
                    float rs = tr.ch.Height / 1.75f;
                    var fwd = Quaternion.Euler(0, tr.state.yawDeg, 0) * Vector3.forward;
                    if (rbxHold0)   // [rbx hold] Roblox only: hammer grip, blade out of the thumb side of the fist (same rule as PlaceFit)
                    {
                        var thumb0 = h.left ? Vector3.Cross(along, rbxPalmN0) : Vector3.Cross(rbxPalmN0, along);
                        var bd0 = (thumb0.normalized + along * (along.y < -.5f ? 1f : .3f)).normalized;
                        var fc0 = rbxPalmN0 - bd0 * Vector3.Dot(rbxPalmN0, bd0); fc0 = fc0.sqrMagnitude > 1e-6f ? fc0.normalized : fwd;
                        h.go.transform.SetPositionAndRotation(rbxPalm0 + rbxPalmN0 * (.016f * rs), Quaternion.LookRotation(fc0, bd0));
                        h.go.transform.localScale = Vector3.one * rs;
                        continue;
                    }
                    var side = Vector3.Cross(along, fwd); if (side.sqrMagnitude < 1e-4f) side = Vector3.Cross(along, Vector3.up);
                    var face = Vector3.Cross(side.normalized, along);
                    h.go.transform.SetPositionAndRotation(hand.position + along * (h.reach + .02f) * rs, Quaternion.LookRotation(face, along));
                    h.go.transform.localScale = Vector3.one * rs;
                    continue;
                }
                if (h.item == "shovel" || h.item == "spade" || h.item == "staff" || h.item == "bag" || h.item == "handbag")
                {
                    // upright in the fist, blade down near the ground
                    float rs = tr.ch.Height / 1.75f;
                    h.go.transform.SetPositionAndRotation(hand.position + along * .03f * rs + Vector3.up * h.lift * rs, Quaternion.Euler(0, tr.state.yawDeg, 0));
                    h.go.transform.localScale = Vector3.one * rs;
                    continue;
                }
                if (h.item.StartsWith("prop:") && h.finger != null && PlacePropFinger(h, tr, hand)) continue;   // [prop finger] opt-in
                if (h.item.StartsWith("prop:") && h.aim)
                {
                    // [prop aim] origin of the build in the palm, turned with the holder (tilt / turn), real size
                    float aTilt = h.tilt, aTurn = h.turn, aRoll = h.roll;   // [aim keys] smooth turns during the hold (opt-in)
                    if (h.aimKeys != null)
                        foreach (var k in h.aimKeys)
                        {
                            if (t <= k[0]) break;
                            float u = Mathf.Clamp01((t - k[0]) / k[1]); u = u * u * (3f - 2f * u);
                            if (!float.IsNaN(k[2])) aTilt = Mathf.Lerp(aTilt, k[2], u);
                            if (!float.IsNaN(k[3])) aTurn = Mathf.Lerp(aTurn, k[3], u);
                            if (!float.IsNaN(k[4])) aRoll = Mathf.Lerp(aRoll, k[4], u);
                        }
                    var arot = Quaternion.Euler(0f, tr.state.yawDeg + aTurn, 0f) * Quaternion.Euler(aTilt, 0f, 0f) * (aRoll != 0f ? Quaternion.Euler(0f, 0f, aRoll) : Quaternion.identity);
                    if (h.shaft > 0f)
                    {
                        // [spear grip] the shaft's axis one radius in front of the palm (it lies IN the hand), fingers closed
                        // round it, the hand at "grip_at" along the shaft; "plant" rests the lowest point on the floor
                        var ax = arot * Vector3.up;
                        bool rp = tr.ch.RbxPalmSurface(h.left, out var spp, out var spn);
                        Vector3 sp = rp ? spp + spn * (h.shaft + .003f) : hand.position + along * h.reach;
                        if (rp) tr.ch.RbxGripAmount(h.left, h.curl);
                        sp += Vector3.up * h.lift - ax * h.gripAt;
                        h.go.transform.SetPositionAndRotation(sp, arot);
                        h.go.transform.localScale = Vector3.one;
                        if (h.plant && ax.y > .3f)
                        {
                            var prs = h.go.GetComponentsInChildren<Renderer>(); float minY = float.MaxValue;
                            foreach (var pr in prs) minY = Mathf.Min(minY, pr.bounds.min.y);
                            if (minY < float.MaxValue) h.go.transform.position += ax * ((tr.ch.transform.position.y + .005f - minY) / ax.y);
                        }
                        continue;
                    }
                    Vector3 ap = tr.ch.RbxPalmSurface(h.left, out var app, out var apn) ? app + apn * 0.015f : hand.position + along * h.reach;
                    h.go.transform.SetPositionAndRotation(ap + Vector3.up * h.lift - arot * h.grip, arot);
                    h.go.transform.localScale = Vector3.one;
                    continue;
                }
                if (h.item.StartsWith("prop:"))
                {
                    // real size, its own upright pose, its box centre at the palm (+ reach along the forearm, lift up, both in metres)
                    // [rbx hold] Roblox characters ONLY: the wrist + 9 cm rule is measured for block hands and left the cup floating
                    // past the small Roblox fist. Their cup sits against the measured palm: palm middle + the cup's own radius.
                    if (tr.ch.RbxPalmSurface(h.left, out var rpp, out var rpn))
                    {
                        float rad = 0.04f; var rrs = h.go.GetComponentsInChildren<Renderer>();
                        if (rrs.Length > 0) { var rb = rrs[0].bounds; for (int ri = 1; ri < rrs.Length; ri++) rb.Encapsulate(rrs[ri].bounds); rad = Mathf.Clamp(Mathf.Min(rb.extents.x, rb.extents.z), 0.02f, 0.09f); }
                        h.go.transform.SetPositionAndRotation(rpp + rpn * (rad * 0.8f) + Vector3.up * h.lift, Quaternion.identity);
                        h.go.transform.localScale = Vector3.one;
                        continue;
                    }
                    h.go.transform.SetPositionAndRotation(hand.position + along * h.reach + Vector3.up * h.lift, Quaternion.identity);
                    h.go.transform.localScale = Vector3.one;
                    continue;
                }
                if (h.item == "phone")
                {
                    var head = tr.ch.HeadWorld; var d = head - pos; d.y *= 0.4f;
                    h.go.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(d.sqrMagnitude > 1e-4f ? d.normalized : Vector3.forward, Vector3.up));
                }
                else if (rbxHold0) h.go.transform.SetPositionAndRotation(rbxPalm0 + rbxPalmN0 * (.03f * s) + Vector3.up * (h.lift - .04f) * s, Quaternion.Euler(0, tr.state.yawDeg, 0));   // [rbx hold] in the palm
                else h.go.transform.SetPositionAndRotation(pos - Vector3.up * 0.05f * s, Quaternion.Euler(0, tr.state.yawDeg, 0));
                if (h.drop) { h.lastPos = h.go.transform.position; h.hasLast = true; }
                h.go.transform.localScale = Vector3.one * s;
            }
        }
    }
}
