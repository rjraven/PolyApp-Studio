// Claude review (for Claude only): measuring helpers.
//  - DirSpy: reads the Director's per-character tracks (spans, actions, the evaluated CharState) by reflection, so the review
//    needs no change in Director.cs.
//  - Solids: furniture as oriented boxes (each world MeshRenderer's mesh bounds in its own space, like Polybox pose_check),
//    plus the room box (walk area grown back to the walls).
//  - Body: real bone positions of a PolyCharacter (found by name in its hierarchy), bind-pose rotations from the skin's
//    bindposes, body probe points, swing / twist / hinge angles.
//  - SkinProbe: CPU-baked skin triangle areas vs rest (candy-wrapper / stretched skin), grouped by the owning bone.
//  - ClipProbe: CPU-baked REAL mesh test - forearm / hand / finger vertices inside her torso, thighs or head (skin AND clothes).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace PolyApp.Review
{
    // ------------------------------------------------------------------ Director (reflection)
    public class SpanView { public string kind, clip; public float t0, t1; public Vector3 p0, p1; }
    public class ActView { public string clip; public float t0, t1; }
    public class TrackView
    {
        public string id; public PolyCharacter ch; public CharState state;
        public readonly List<SpanView> spans = new List<SpanView>();
        public readonly List<ActView> acts = new List<ActView>();
        public SpanView SpanAt(float t)
        {
            SpanView s = spans.Count > 0 ? spans[0] : null;
            foreach (var x in spans) if (x.t0 <= t) s = x; else break;
            return s;
        }
        public SpanView NextSpan(SpanView s) { int i = spans.IndexOf(s); return i >= 0 && i + 1 < spans.Count ? spans[i + 1] : null; }
    }

    public static class DirSpy
    {
        const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        static T Get<T>(object o, string name)
        {
            if (o == null) return default;
            var f = o.GetType().GetField(name, F);
            if (f == null) return default;
            var v = f.GetValue(o);
            return v is T t ? t : default;
        }

        public static List<TrackView> Tracks(Director d)
        {
            var r = new List<TrackView>();
            try
            {
                var list = Get<IList>(d, "tracks");
                if (list == null) return r;
                foreach (var tr in list)
                {
                    var def = Get<CastDef>(tr, "def");
                    var tv = new TrackView { id = def != null ? def.id : "?", ch = Get<PolyCharacter>(tr, "ch"), state = Get<CharState>(tr, "state") };
                    var spans = Get<IList>(tr, "spans");
                    if (spans != null)
                        foreach (var s in spans)
                        {
                            var kf = s.GetType().GetField("kind", F);
                            tv.spans.Add(new SpanView
                            {
                                kind = kf != null ? kf.GetValue(s).ToString() : "Stand",
                                clip = Get<string>(s, "clip"),
                                t0 = GetF(s, "t0"), t1 = GetF(s, "t1"),
                                p0 = GetV(s, "p0"), p1 = GetV(s, "p1"),
                            });
                        }
                    var acts = Get<IList>(tr, "acts");
                    if (acts != null) foreach (var a in acts) tv.acts.Add(new ActView { clip = Get<string>(a, "clip"), t0 = GetF(a, "t0"), t1 = GetF(a, "t1") });
                    if (tv.ch != null) r.Add(tv);
                }
            }
            catch (Exception e) { Debug.LogWarning("ClaudeReview: could not read the director tracks: " + e.Message); }
            return r;
        }
        static float GetF(object o, string n) { var f = o.GetType().GetField(n, F); return f != null && f.GetValue(o) is float v ? v : 0f; }
        static Vector3 GetV(object o, string n) { var f = o.GetType().GetField(n, F); return f != null && f.GetValue(o) is Vector3 v ? v : Vector3.zero; }
    }

    // ------------------------------------------------------------------ furniture / room
    public class Solid
    {
        public Transform tr; public Bounds b; public string name; public float scale; public bool soft;
        public bool Inside(Vector3 p, out float depth)
        {
            var L = tr.InverseTransformPoint(p); depth = 0;
            if (!b.Contains(L)) return false;
            depth = Mathf.Min(Mathf.Min(L.x - b.min.x, b.max.x - L.x), Mathf.Min(Mathf.Min(L.y - b.min.y, b.max.y - L.y), Mathf.Min(L.z - b.min.z, b.max.z - L.z))) * scale;
            return true;
        }
        /// <summary>Ray (world units) vs the oriented box; returns the entry distance.</summary>
        public bool Ray(Vector3 o, Vector3 dir, float max, out float dist)
        {
            dist = 0;
            var lo = tr.InverseTransformPoint(o); var ld = tr.InverseTransformVector(dir);
            float t0 = 0, t1 = max;
            for (int a = 0; a < 3; a++)
            {
                float oo = lo[a], dd = ld[a], mn = b.min[a], mx = b.max[a];
                if (Mathf.Abs(dd) < 1e-9f) { if (oo < mn || oo > mx) return false; continue; }
                float u0 = (mn - oo) / dd, u1 = (mx - oo) / dd;
                if (u0 > u1) { var x = u0; u0 = u1; u1 = x; }
                t0 = Mathf.Max(t0, u0); t1 = Mathf.Min(t1, u1);
                if (t0 > t1) return false;
            }
            dist = t0; return true;
        }
        /// <summary>World-space top (max y) of the box at its corners.</summary>
        public float TopY { get { var c = b.center; var e = b.extents; float m = float.MinValue; for (int i = 0; i < 8; i++) { var p = tr.TransformPoint(c + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z)); m = Mathf.Max(m, p.y); } return m; } }
    }

    public class Solids
    {
        public readonly List<Solid> list = new List<Solid>();
        public Bounds room;   // interior (floor .. ceiling)
        public bool hasRoom;
        static readonly string[] Skip = { "Floor", "Ceiling", "Ceil", "Wall", "Skirt", "Rug", "Poster", "Sky", "Frame", "Mullion", "Transom", "Sill", "Latch",
            "Switch", "Socket", "Casing", "Handle", "Door", "Leaf", "Coffee", "LampBulb", "LaptopKeys", "Curtain", "Window", "Glass", "Light", "Dust" };
        static readonly string[] Plants = { "PROP_grass", "PROP_fern", "PROP_flower", "PROP_weed", "PROP_reed" };
        static readonly string[] Soft = { "Mattress", "Duvet", "Pillow", "Blanket", "Cushion", "Seat", "Backrest" };
        public static readonly string[] Hide = { "Wall", "Ceil", "Skirt", "Casing", "Door", "Frame", "Mullion", "Transom", "Sill", "Latch", "Switch", "Socket", "Poster", "Sky", "HandleRose", "HandleLever", "Curtain", "Window", "Glass" };

        public static bool Starts(string n, string[] a) { foreach (var s in a) if (n.StartsWith(s, StringComparison.OrdinalIgnoreCase)) return true; return false; }

        static Transform worldSpace;
        /// <summary>An identity transform at the origin (boxes already in world space).</summary>
        static Transform WorldSpace
        {
            get
            {
                if (worldSpace == null)
                {
                    var go = new GameObject("ReviewWorldSpace") { hideFlags = HideFlags.HideAndDontSave };
                    worldSpace = go.transform;
                }
                return worldSpace;
            }
        }

        public static Solids Build(PolyWorld w)
        {
            var S = new Solids();
            if (w == null) return S;
            foreach (var mr in w.GetComponentsInChildren<MeshRenderer>(true))
            {
                var n = mr.gameObject.name;
                if (Starts(n, Skip) || Starts(n, Plants)) continue;   // [plants] grass / ferns are walked through, not furniture
                var owner = mr.GetComponentInParent<PolyWorld>(true); if (owner != null && !owner.gameObject.activeInHierarchy) continue; // [scenes] other scenes' worlds
                bool isProp = false; for (var tp = mr.transform.parent; tp != null; tp = tp.parent) if (tp.name == "Props") { isProp = true; break; }
                if (isProp) continue; // [props] script props (planets...) are not furniture
                var mf = mr.GetComponent<MeshFilter>(); if (mf == null || mf.sharedMesh == null) continue;
                var b = mf.sharedMesh.bounds; var ls = mr.transform.lossyScale; var sz = Vector3.Scale(b.size, ls);
                var tr = mr.transform;
                if (mr.isPartOfStaticBatch || mf.sharedMesh.name.StartsWith("Combined Mesh"))
                {
                    // static batching swaps the mesh for the whole combined batch: use this renderer's own world box instead
                    b = mr.bounds; ls = Vector3.one; sz = b.size; tr = WorldSpace;
                }
                float mn = Mathf.Min(sz.x, Mathf.Min(sz.y, sz.z)), mx = Mathf.Max(sz.x, Mathf.Max(sz.y, sz.z));
                if (mn < 0.012f || mx < 0.06f || mx > 6f) continue;
                S.list.Add(new Solid { tr = tr, b = b, name = n, scale = (Mathf.Abs(ls.x) + Mathf.Abs(ls.y) + Mathf.Abs(ls.z)) / 3f, soft = Starts(n, Soft) });
            }
            var wa = w.WalkArea;
            float ceil = 2.7f;
            foreach (var mr in w.GetComponentsInChildren<MeshRenderer>(true)) if (mr.gameObject.name == "Ceiling") ceil = mr.bounds.min.y;
            S.room = new Bounds(new Vector3(wa.center.x, ceil * 0.5f, wa.center.y), new Vector3(wa.width + 0.7f, ceil, wa.height + 0.7f));
            S.hasRoom = w.IsRoom; // [scenes] space / sea have no walls
            return S;
        }

        public Solid InsideAny(Vector3 p, out float depth, Solid except = null)
        {
            Solid best = null; depth = 0;
            foreach (var s in list) { if (s == except) continue; if (s.Inside(p, out var d) && d > depth) { depth = d; best = s; } }
            return best;
        }

        public Solid Ray(Vector3 o, Vector3 dir, float max, out float dist, Func<Solid, bool> skip = null)
        {
            Solid best = null; dist = max;
            foreach (var s in list) { if (skip != null && skip(s)) continue; if (s.Ray(o, dir, dist, out var d) && d < dist) { dist = d; best = s; } }
            return best;
        }

        /// <summary>How far outside the room a point is (0 = inside), and which side.</summary>
        public float OutsideRoom(Vector3 p, out string side, bool allowFront)
        {
            side = null; if (!hasRoom) return 0;
            float o = 0; string sd = null; var mn = room.min; var mx = room.max;
            void Chk(float v, string s) { if (v > o) { o = v; sd = s; } }
            Chk(mn.x - p.x, "left wall"); Chk(p.x - mx.x, "right wall"); Chk(mn.z - p.z, "back wall");
            if (!allowFront) Chk(p.z - mx.z, "front wall");
            Chk(mn.y - p.y, "floor"); Chk(p.y - mx.y, "ceiling");
            side = sd;
            return o;
        }
    }

    // ------------------------------------------------------------------ body
    public class Body
    {
        public PolyCharacter ch;
        public readonly Dictionary<string, Transform> B = new Dictionary<string, Transform>();
        readonly Dictionary<Transform, Quaternion> bindW = new Dictionary<Transform, Quaternion>();   // bind rotation in the skin's space
        readonly Dictionary<Transform, Vector3> bindP = new Dictionary<Transform, Vector3>();
        Vector3 fwdBindSkin = Vector3.forward;
        public static readonly string[] Names = { "Hips", "Spine", "Chest", "UpperChest", "Neck", "Head",
            "LeftShoulder", "LeftUpperArm", "LeftLowerArm", "LeftHand", "LeftMiddleProximal", "RightShoulder", "RightUpperArm", "RightLowerArm", "RightHand", "RightMiddleProximal",
            "LeftUpperLeg", "LeftLowerLeg", "LeftFoot", "LeftToes", "RightUpperLeg", "RightLowerLeg", "RightFoot", "RightToes" };
        // [max twist, max bend] vs bind (Polybox PC_LIM)
        public static readonly Dictionary<string, Vector2> Lim = new Dictionary<string, Vector2>
        {
            { "UpperArm", new Vector2(80, 175) }, { "LowerArm", new Vector2(75, 155) }, { "Hand", new Vector2(55, 85) }, { "Shoulder", new Vector2(30, 45) },
            { "UpperLeg", new Vector2(45, 125) }, { "LowerLeg", new Vector2(30, 160) }, { "Foot", new Vector2(35, 60) }, { "Spine", new Vector2(40, 45) },
            { "Chest", new Vector2(35, 40) }, { "UpperChest", new Vector2(35, 40) }, { "Neck", new Vector2(60, 50) }, { "Head", new Vector2(80, 60) },
        };

        public Body(PolyCharacter c)
        {
            ch = c;
            var want = new HashSet<string>(Names);
            foreach (var t in c.GetComponentsInChildren<Transform>(true)) if (want.Contains(t.name) && !B.ContainsKey(t.name)) B[t.name] = t;
            foreach (var smr in c.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.sharedMesh == null) continue;
                var bp = smr.sharedMesh.bindposes; var bones = smr.bones;
                for (int i = 0; i < bones.Length && i < bp.Length; i++)
                {
                    if (bones[i] == null || bindW.ContainsKey(bones[i])) continue;
                    var m = bp[i].inverse;
                    bindW[bones[i]] = m.rotation; bindP[bones[i]] = m.MultiplyPoint3x4(Vector3.zero);
                }
            }
            BuildSoles(c);
            Vector3 f = Vector3.zero;
            foreach (var s in new[] { "Left", "Right" })
                if (B.TryGetValue(s + "Foot", out var ft) && B.TryGetValue(s + "Toes", out var to) && bindP.ContainsKey(ft) && bindP.ContainsKey(to)) f += bindP[to] - bindP[ft];
            f.y = 0; if (f.sqrMagnitude > 1e-8f) fwdBindSkin = f.normalized;
        }

        public Transform T(string n) => B.TryGetValue(n, out var t) ? t : null;
        public Vector3 P(string n) { var t = T(n); return t ? t.position : ch.transform.position; }
        public bool Has(string n) => B.ContainsKey(n);

        /// <summary>Body scale: thigh length / .39 m (Polybox rule), so probe offsets fit any character.</summary>
        public float K
        {
            get
            {
                var a = T("LeftUpperLeg"); var b = T("LeftLowerLeg");
                return a && b ? Vector3.Distance(a.position, b.position) / 0.39f : ch.Height / 1.7f;
            }
        }
        public Vector3 Fw => ch.transform.forward;
        public Vector3 Rt => ch.transform.right;

        public Vector3 HeadCenter { get { var h = T("Head"); float k = K; return h ? h.position + h.up * 0.085f * k + h.forward * 0.015f * k : ch.HeadWorld; } }
        public Vector3 HeadTop { get { var h = T("Head"); float k = K; return h ? h.position + h.up * 0.2f * k : ch.HeadWorld + Vector3.up * 0.12f; } }
        public Vector3 HeadFwd { get { var h = T("Head"); return h ? h.forward : Fw; } }
        public Vector3 ChestFwd { get { var c = T("UpperChest") ?? T("Chest") ?? T("Spine"); return c ? c.forward : Fw; } }
        public Vector3 ChestP => P(Has("UpperChest") ? "UpperChest" : Has("Chest") ? "Chest" : "Spine");

        // sole points measured on the character's own mesh: the lowest skinned vertices of each foot / toe (bind pose),
        // kept in their bone's space, so the sole follows the foot exactly (heel, ball, toe tip) whatever the pose
        readonly Dictionary<string, List<(Transform bone, Vector3 local)>> soles = new Dictionary<string, List<(Transform, Vector3)>>();

        void BuildSoles(PolyCharacter c)
        {
            foreach (var side in new[] { "Left", "Right" })
            {
                var cand = new List<(float y, Transform bone, Vector3 local)>();
                foreach (var smr in c.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    var mesh = smr.sharedMesh; if (mesh == null || !mesh.isReadable) continue;
                    var bones = smr.bones; var bp = mesh.bindposes; var bw = mesh.boneWeights;
                    if (bones == null || bw == null || bw.Length == 0) continue;
                    var want = new bool[bones.Length];
                    for (int i = 0; i < bones.Length; i++) want[i] = bones[i] && (bones[i].name == side + "Foot" || bones[i].name == side + "Toes" || bones[i].name.StartsWith(side + "Toe"));
                    var v = new List<Vector3>(); mesh.GetVertices(v);
                    for (int i = 0; i < v.Count && i < bw.Length; i++)
                    {
                        var w = bw[i]; int bi = w.boneIndex0;
                        if (bi < 0 || bi >= bones.Length || bi >= bp.Length || !want[bi] || w.weight0 < 0.85f) continue;   // near-rigid foot vertices only (blended ones would overshoot)
                        cand.Add((v[i].y, bones[bi], bp[bi].MultiplyPoint3x4(v[i])));
                    }
                }
                if (cand.Count == 0) continue;
                cand.Sort((a, b) => a.y.CompareTo(b.y));
                // the bottom band of the foot (sole, heel and toe tip; the toe tip is the lowest point when on tiptoe)
                float y0 = cand[0].y, y1 = cand[cand.Count - 1].y, band = y0 + (y1 - y0) * 0.12f;
                var l = new List<(Transform, Vector3)>();
                for (int i = 0; i < cand.Count; i += cand.Count > 4000 ? 2 : 1) if (cand[i].y <= band) l.Add((cand[i].bone, cand[i].local));
                soles[side] = l;
            }
        }

        public bool MeshSoles => soles.Count == 2;

        /// <summary>Sole height above y=0 for a foot: the lowest of the foot's own sole vertices (measured from the mesh);
        /// without mesh data, the ankle minus .075k (Polybox) / toe minus .03k guess.</summary>
        public float Sole(string side, out Vector3 at)
        {
            if (soles.TryGetValue(side, out var sl) && sl.Count > 0)
            {
                float best = float.MaxValue; at = ch.transform.position;
                foreach (var (bone, local) in sl)
                {
                    if (!bone) continue;
                    var w = bone.localToWorldMatrix.MultiplyPoint3x4(local);
                    if (w.y < best) { best = w.y; at = w; }
                }
                if (best < float.MaxValue) return best;
            }
            float k = K; var f = T(side + "Foot"); var t = T(side + "Toes");
            at = f ? f.position : ch.transform.position;
            float y = f ? f.position.y - 0.075f * k : float.MaxValue;
            if (t) { float ty = t.position.y - 0.03f * k; if (ty < y) { y = ty; at = t.position; } }
            at.y = y;
            return y;
        }

        /// <summary>Polybox body probe points (surface-ish points around the bones).</summary>
        public Dictionary<string, Vector3> Probes()
        {
            var P0 = new Dictionary<string, Vector3>(); float k = K; var up = Vector3.up; var fw = Fw;
            if (Has("Hips")) P0["butt"] = P("Hips") - up * (ch.SeatUnder > 0f ? ch.SeatUnder - 0.02f : 0.07f * k) - fw * 0.06f * k;   // [rbx seat] thick bodies: the real underside
            if (Has("UpperChest") || Has("Chest")) P0["back"] = ChestP - fw * 0.11f * k;
            if (Has("Head")) P0["head"] = HeadCenter;
            foreach (var s in new[] { "Left", "Right" })
            {
                string x = s == "Left" ? "l" : "r";
                if (Has(s + "UpperLeg") && Has(s + "LowerLeg")) P0[x + "Thigh"] = Vector3.Lerp(P(s + "UpperLeg"), P(s + "LowerLeg"), 0.5f) - up * 0.055f * k;
                if (Has(s + "LowerLeg")) P0[x + "Knee"] = P(s + "LowerLeg");
                if (Has(s + "LowerLeg") && Has(s + "Foot")) P0[x + "Shin"] = Vector3.Lerp(P(s + "LowerLeg"), P(s + "Foot"), 0.5f) + fw * 0.05f * k;
                if (Has(s + "Foot")) P0[x + "Foot"] = P(s + "Foot");
                if (Has(s + "Hand")) P0[x + "Hand"] = Has(s + "MiddleProximal") ? Vector3.Lerp(P(s + "Hand"), P(s + "MiddleProximal"), 0.6f) : P(s + "Hand");
                if (Has(s + "LowerArm")) P0[x + "Elbow"] = P(s + "LowerArm");
            }
            return P0;
        }

        Quaternion BindLocal(Transform b)
        {
            if (b == null || b.parent == null) return Quaternion.identity;
            if (bindW.TryGetValue(b, out var w) && bindW.TryGetValue(b.parent, out var pw)) return Quaternion.Inverse(pw) * w;
            return Quaternion.identity;
        }

        static Vector3 ChildAxis(Transform b)
        {
            Transform kid = null;
            for (int i = 0; i < b.childCount; i++)
            {
                var c = b.GetChild(i); var n = c.name;
                if (n.Contains("Spring") || n.Contains("Thumb") || n.Contains("Index") || n.Contains("Ring") || n.Contains("Little") || n.Contains("Toe")) continue;
                if (c.localPosition.sqrMagnitude > 1e-10f) { kid = c; break; }
            }
            if (kid == null) for (int i = 0; i < b.childCount; i++) { var c = b.GetChild(i); if (!c.name.Contains("Spring") && c.localPosition.sqrMagnitude > 1e-10f) { kid = c; break; } }
            if (kid != null) return kid.localPosition.normalized;
            return Vector3.up;
        }

        /// <summary>Twist (roll around the bone) and bend (swing) vs the bind pose, degrees.</summary>
        public void SwingTwist(string n, out float twist, out float bend)
        {
            twist = bend = 0; var b = T(n); if (!b) return;
            var bq = BindLocal(b);
            var dq = Quaternion.Inverse(bq) * b.localRotation; if (dq.w < 0) dq = new Quaternion(-dq.x, -dq.y, -dq.z, -dq.w);
            var ax = ChildAxis(b);
            float p = dq.x * ax.x + dq.y * ax.y + dq.z * ax.z;
            var tw = new Quaternion(ax.x * p, ax.y * p, ax.z * p, dq.w);
            float m = Mathf.Sqrt(tw.x * tw.x + tw.y * tw.y + tw.z * tw.z + tw.w * tw.w);
            tw = m < 1e-6f ? Quaternion.identity : new Quaternion(tw.x / m, tw.y / m, tw.z / m, tw.w / m);
            if (tw.w < 0) tw = new Quaternion(-tw.x, -tw.y, -tw.z, -tw.w);
            var sw = dq * Quaternion.Inverse(tw); if (sw.w < 0) sw = new Quaternion(-sw.x, -sw.y, -sw.z, -sw.w);
            twist = 2f * Mathf.Acos(Mathf.Clamp(tw.w, -1f, 1f)) * Mathf.Rad2Deg;
            bend = 2f * Mathf.Acos(Mathf.Clamp(sw.w, -1f, 1f)) * Mathf.Rad2Deg;
        }

        /// <summary>Hinge angle of a knee (LowerLeg) or elbow (LowerArm) in its parent's frame: + = the natural bend direction,
        /// - = hyperextension (bending the wrong way); side = sideways deviation. Degrees.</summary>
        public bool Hinge(string n, bool knee, out float bendDeg, out float sideDeg)
        {
            bendDeg = sideDeg = 0; var b = T(n); if (!b || !b.parent) return false;
            var bq = BindLocal(b); var ax = ChildAxis(b);
            var r = (bq * ax).normalized;
            // the natural bend direction at bind, in the parent's bind frame: knees bend backward, elbows forward
            Vector3 nSkin = knee ? -fwdBindSkin : fwdBindSkin;
            if (!bindW.TryGetValue(b.parent, out var pw)) return false;
            var nn = Quaternion.Inverse(pw) * nSkin;
            nn -= r * Vector3.Dot(nn, r); if (nn.sqrMagnitude < 1e-6f) return false; nn.Normalize();
            var s = Vector3.Cross(r, nn);
            var d = (b.localRotation * ax).normalized;
            bendDeg = Mathf.Atan2(Vector3.Dot(d, nn), Vector3.Dot(d, r)) * Mathf.Rad2Deg;
            sideDeg = Mathf.Asin(Mathf.Clamp(Vector3.Dot(d, s), -1f, 1f)) * Mathf.Rad2Deg;
            return true;
        }

        /// <summary>Lean of the spine (hips -> neck) from vertical: back (+) / forward (-) and sideways, degrees.</summary>
        public void Lean(out float total, out float back, out float side)
        {
            total = back = side = 0;
            if (!Has("Hips") || !(Has("Neck") || Has("Head"))) return;
            var v = (P(Has("Neck") ? "Neck" : "Head") - P("Hips")).normalized;
            total = Vector3.Angle(v, Vector3.up);
            back = -Mathf.Asin(Mathf.Clamp(Vector3.Dot(v, Fw), -1, 1)) * Mathf.Rad2Deg;
            side = Mathf.Asin(Mathf.Clamp(Vector3.Dot(v, Rt), -1, 1)) * Mathf.Rad2Deg;
        }

        public static readonly string[][] Skeleton =
        {
            new[] { "Hips", "Spine", "Chest", "UpperChest", "Neck", "Head" },
            new[] { "UpperChest", "LeftShoulder", "LeftUpperArm", "LeftLowerArm", "LeftHand", "LeftMiddleProximal" },
            new[] { "UpperChest", "RightShoulder", "RightUpperArm", "RightLowerArm", "RightHand", "RightMiddleProximal" },
            new[] { "Hips", "LeftUpperLeg", "LeftLowerLeg", "LeftFoot", "LeftToes" },
            new[] { "Hips", "RightUpperLeg", "RightLowerLeg", "RightFoot", "RightToes" },
        };
    }

    // ------------------------------------------------------------------ skin stretch (Polybox pcStretch)
    public class SkinProbe
    {
        class M { public SkinnedMeshRenderer smr; public int[] tri; public float[] area0, lo, hi; public int[] dom; public bool[] use; public Dictionary<int, int> boneTot = new Dictionary<int, int>(); public Mesh baked; }
        readonly List<M> meshes = new List<M>();
        readonly List<Vector3> verts = new List<Vector3>();
        readonly Transform root;

        public SkinProbe(PolyCharacter ch)
        {
            root = ch ? ch.transform : null;
            foreach (var smr in ch.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = smr.sharedMesh; if (mesh == null || smr.bones == null || smr.bones.Length == 0 || !mesh.isReadable) continue;
                var v = new List<Vector3>(); mesh.GetVertices(v);
                var tri = mesh.triangles; int nT = tri.Length / 3; if (nT == 0) continue;
                var bw = mesh.boneWeights;
                var m = new M { smr = smr, tri = tri, area0 = new float[nT], lo = new float[nT], hi = new float[nT], dom = new int[nT], use = new bool[nT], baked = new Mesh() };
                for (int t = 0; t < nT; t++) { m.lo[t] = 1; m.hi[t] = 1; }
                m.baked.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                var sorted = new List<float>(nT);
                for (int t = 0; t < nT; t++)
                {
                    var a = v[tri[t * 3]]; var b = v[tri[t * 3 + 1]]; var c = v[tri[t * 3 + 2]];
                    m.area0[t] = Vector3.Cross(b - a, c - a).magnitude * 0.5f;
                    if (m.area0[t] > 0) sorted.Add(m.area0[t]);
                    if (bw != null && bw.Length > tri[t * 3]) m.dom[t] = bw[tri[t * 3]].boneIndex0; // weights are sorted: boneIndex0 is the heaviest
                }
                sorted.Sort(); float aMin = sorted.Count > 0 ? sorted[sorted.Count / 5] : 0;
                for (int t = 0; t < nT; t++)
                {
                    if (m.area0[t] <= aMin) continue;
                    var a = v[tri[t * 3]]; var b = v[tri[t * 3 + 1]]; var c = v[tri[t * 3 + 2]];
                    float mx = Mathf.Max((a - b).sqrMagnitude, Mathf.Max((b - c).sqrMagnitude, (c - a).sqrMagnitude));
                    if (m.area0[t] / Mathf.Max(1e-12f, mx) < 0.1f) continue;   // slivers swing wildly without visible damage
                    m.use[t] = true; m.boneTot.TryGetValue(m.dom[t], out var n); m.boneTot[m.dom[t]] = n + 1;
                }
                meshes.Add(m);
            }
        }

        public int MeshCount => meshes.Count;
        public int References { get; private set; }

        /// <summary>Per-triangle area ratios (vs bind, overall scale removed) of the skin as it is posed now.</summary>
        float[] Ratios(M m)
        {
            m.smr.BakeMesh(m.baked, true);
            verts.Clear(); m.baked.GetVertices(verts);
            int nT = m.area0.Length; if (verts.Count == 0) return null;
            var r = new float[nT]; var smp = new List<float>(nT / 37 + 1);
            for (int t = 0; t < nT; t++)
            {
                if (m.area0[t] < 1e-12f) { r[t] = 1; continue; }
                var a = verts[m.tri[t * 3]]; var b = verts[m.tri[t * 3 + 1]]; var c = verts[m.tri[t * 3 + 2]];
                r[t] = Vector3.Cross(b - a, c - a).magnitude * 0.5f / m.area0[t];
                if (t % 37 == 0) smp.Add(r[t]);
            }
            smp.Sort(); float med = smp.Count > 0 ? Mathf.Max(1e-6f, smp[smp.Count / 2]) : 1;   // removes the overall scale
            for (int t = 0; t < nT; t++) r[t] /= med;
            return r;
        }

        /// <summary>Calibration: the pose the character has now is a known-good pose (standing idle, talking idle, sitting
        /// idle). Each triangle's normal range grows to include it, so only deformation beyond every good pose (a real
        /// candy-wrapper) is reported, not the squash a Meshy skin always has at the armpits / hips.</summary>
        public void AddReference()
        {
            foreach (var m in meshes)
            {
                if (!m.smr) continue;
                var r = Ratios(m); if (r == null) continue;
                for (int t = 0; t < r.Length; t++) { m.lo[t] = Mathf.Min(m.lo[t], r[t]); m.hi[t] = Mathf.Max(m.hi[t], r[t]); }
            }
            References++;
        }

        /// <summary>Bones with >= 2.5 % of their skin squashed (< .3x) or stretched (> 3x). Returns (bone, squash, stretch, pct, min,
        /// max, where): `where` names the meshes the bad triangles are on (a body skin hidden under clothes reads very differently
        /// from a visible one) and their middle in the character's frame (cm: x = her right, y = up from her feet, z = forward).</summary>
        public List<(string bone, int squash, int stretch, float pct, float min, float max, string where)> Check()
        {
            var res = new Dictionary<string, (int sq, int st, float mn, float mx, int tot)>();
            var meshHits = new Dictionary<string, Dictionary<string, int>>(); var ctr = new Dictionary<string, Vector3>();
            foreach (var m in meshes)
            {
                if (!m.smr || !m.smr.enabled) continue;
                var r = Ratios(m); if (r == null) continue;
                int nT = r.Length;
                var bones = m.smr.bones;
                for (int t = 0; t < nT; t++)
                {
                    if (!m.use[t]) continue;
                    // ratio beyond the triangle's normal range (bind + the calibration poses)
                    float q = r[t] < m.lo[t] ? r[t] / Mathf.Max(1e-6f, m.lo[t]) : r[t] > m.hi[t] ? r[t] / m.hi[t] : 1f;
                    bool sq = q < 0.3f, st = q > 3f;
                    if (!sq && !st) continue;
                    int bi = m.dom[t]; string bn = bi >= 0 && bi < bones.Length && bones[bi] ? bones[bi].name : "?";
                    if (bn.StartsWith("Spring")) continue;   // jiggle bones are soft by design
                    res.TryGetValue(bn, out var e);
                    if (e.tot == 0) { e.mn = 9; m.boneTot.TryGetValue(bi, out e.tot); }
                    if (sq) e.sq++; else e.st++;
                    e.mn = Mathf.Min(e.mn, q); e.mx = Mathf.Max(e.mx, q);
                    res[bn] = e;
                    string mn = m.smr.name; if (!meshHits.TryGetValue(bn, out var mh)) meshHits[bn] = mh = new Dictionary<string, int>();
                    mh.TryGetValue(mn, out var c0); mh[mn] = c0 + 1;
                    var wc = m.smr.transform.position + m.smr.transform.rotation * ((verts[m.tri[t * 3]] + verts[m.tri[t * 3 + 1]] + verts[m.tri[t * 3 + 2]]) / 3f);   // baked with the scale
                    ctr.TryGetValue(bn, out var cs); ctr[bn] = cs + wc;
                }
            }
            var outL = new List<(string, int, int, float, float, float, string)>();
            foreach (var kv in res)
            {
                int n = kv.Value.sq + kv.Value.st; float pct = kv.Value.tot > 0 ? 100f * n / kv.Value.tot : 100f;
                if (n < 8 || pct < 2.5f) continue;
                var parts = new List<string>(); if (meshHits.TryGetValue(kv.Key, out var mh)) foreach (var x in mh) parts.Add(x.Key + " " + x.Value);
                Vector3 c = ctr.TryGetValue(kv.Key, out var cs) ? cs / n : Vector3.zero;
                if (root) c = root.InverseTransformPoint(c) * 100f;
                string where = string.Join(", ", parts) + $"; middle at x {c.x:0} y {c.y:0} z {c.z:0} cm";
                outL.Add((kv.Key, kv.Value.sq, kv.Value.st, pct, kv.Value.mn, kv.Value.mx, where));
            }
            return outL;
        }

        public void Dispose() { foreach (var m in meshes) if (m.baked) UnityEngine.Object.Destroy(m.baked); meshes.Clear(); }
    }

    // ------------------------------------------------------------------ [clip probe] arms / hands inside the body (real mesh)
    /// <summary>[clip probe] owner: "it is still clipping - add a proper tool or colour so you can see it, you seem blind and do
    /// not check the other sides". Measured on the character's OWN posed meshes, not on the torso slices the arm solver uses:
    /// every forearm / hand / finger vertex (skin and sleeves) is tested against the torso, upper-leg and head surfaces of every
    /// skin / clothes mesh (signed distance to the nearest triangle of each mesh; the sign from the interpolated normal there; a
    /// nearest point on an open edge of a mesh - a hem, a neck hole - does not count). Deeper than Tol behind a surface = INSIDE.
    /// Any skinned character with humanoid bone names (every Pinky Series doll, future ones too).</summary>
    public class ClipProbe
    {
        public const float Tol = .004f;   // a hand resting ON her (palm gap ~1.4 cm, soft skin) stays inside this
        public const byte None = 0, Torso = 1, Thigh = 2, Head = 3, ArmL = 4, ArmR = 5;
        static readonly string[] SurfName = { "-", "torso", "thigh", "head" };
        static readonly string[] PartName = { "forearm", "hand", "fingers" };
        /// <summary>One skinned renderer baked once per check, shared by its parts.</summary>
        class BakeBuf { public SkinnedMeshRenderer smr; public Mesh baked; public readonly List<Vector3> v = new List<Vector3>(), n = new List<Vector3>(); public int stamp = -1, mode = -1; public int[] dom; }
        int stamp;
        /// <summary>One PART (sub-mesh) of a renderer: body skin, shirt, pants ... each its own layer (an arm through the shirt
        /// but not the skin is still a clip). Outline shells (inverted hulls), hair, eyes, mouth are left out.</summary>
        class Src
        {
            public SkinnedMeshRenderer smr; public BakeBuf bb; public string label; public int[] tri; public byte[] vcls, vpart; public bool[] vEdge;
            public readonly List<int> surf = new List<int>(); public readonly List<int> test = new List<int>();
            public readonly HashSet<long> edge = new HashSet<long>();   // open edges of the surface part (one triangle only)
            public readonly Dictionary<long, List<int>> grid = new Dictionary<long, List<int>>();
            public List<Vector3> v, n;   // = bb.v / bb.n (shared, never changed here)
            public Vector3 mn, mx;   // the surface part's box (world, this bake)
            public bool flip;        // its baked normals pointed inward (mirrored import) and were turned round
        }
        public struct Hit { public int side; public float depth; public int count; public string part, surf, mesh; public Vector3 at, deepest; }
        readonly List<Src> src = new List<Src>();
        readonly Transform root;
        const float Cell = .04f;
        public int Meshes => src.Count;
        /// <summary>What the probe tests (mesh, surface triangles, arm test vertices, box size in cm after the last bake).</summary>
        public List<object> Info()
        {
            var l = new List<object>();
            foreach (var s in src) l.Add(s.smr ? s.label + ": surface " + s.surf.Count + " tris, arm " + s.test.Count + " verts, box " + ((s.mx - s.mn) * 100f).ToString("F0") + (s.flip ? ", normals turned out" : "") + ", bake space " + s.bb.mode : "?");
            return l;
        }
        /// <summary>After Check(collect: true): the inside vertices (world, with depth m) and every 3rd arm vertex (the x-ray).</summary>
        public readonly List<(Vector3 p, float d, int side)> Inside = new List<(Vector3, float, int)>();
        public readonly List<(Vector3 p, int side)> Xray = new List<(Vector3, int)>();

        /// <summary>A body-skin part (not clothes).</summary>
        static bool IsSkin(string n) { n = n.ToLowerInvariant(); return n.Contains("body") || n.Contains("skin"); }
        static bool Skip(string n)
        {
            n = n.ToLowerInvariant();
            foreach (var k in new[] { "ink", "hair", "eye", "iris", "highlight", "mouth", "brow", "lash", "teeth", "tongue", "shoe", "mask" }) if (n.Contains(k)) return true;
            return false;
        }

        /// <summary>Class of a bone (walks up to the first humanoid bone): forearm / hand / fingers = the arm; upper arm and
        /// collarbone = none (they meet the torso at the armpit by design); hair / skirt chains = none; bust = torso.</summary>
        static byte BoneClass(Transform b, out byte part)
        {
            part = 0;
            for (var t = b; t != null; t = t.parent)
            {
                string n = t.name;
                if (n.Contains("Bust")) return Torso;
                if (n.StartsWith("Sec_") || n.StartsWith("J_Sec") || n.StartsWith("Spring") || n.Contains("Hair") || n.Contains("Skirt")) return None;
                switch (n)
                {
                    case "LeftHand": part = (byte)(t == b ? 1 : 2); return ArmL;
                    case "RightHand": part = (byte)(t == b ? 1 : 2); return ArmR;
                    case "LeftLowerArm": return ArmL;
                    case "RightLowerArm": return ArmR;
                    case "LeftUpperArm": case "RightUpperArm": case "LeftShoulder": case "RightShoulder": return None;
                    case "Hips": case "Spine": case "Chest": case "UpperChest": case "Neck": return Torso;
                    case "Head": return Head;
                    case "LeftUpperLeg": case "RightUpperLeg": return Thigh;
                    case "LeftLowerLeg": case "RightLowerLeg": case "LeftFoot": case "RightFoot": case "LeftToes": case "RightToes": return None;
                }
            }
            return None;
        }

        static long EKey(int a, int b) => a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
        static long CKey(int x, int y, int z) => ((long)(x & 0x1FFFFF) << 42) | ((long)(y & 0x1FFFFF) << 21) | (long)(z & 0x1FFFFF);

        public ClipProbe(PolyCharacter ch)
        {
            root = ch ? ch.transform : null;
            if (!ch) return;
            foreach (var smr in ch.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = smr.sharedMesh; if (mesh == null || !mesh.isReadable || smr.bones == null || smr.bones.Length == 0 || Skip(smr.name)) continue;
                var bw = mesh.boneWeights; int nv = mesh.vertexCount; if (bw == null || bw.Length != nv) continue;
                var bones = smr.bones; var bc = new byte[bones.Length]; var bp = new byte[bones.Length];
                for (int i = 0; i < bones.Length; i++) bc[i] = bones[i] ? BoneClass(bones[i], out bp[i]) : None;
                var vcls = new byte[nv]; var vpart = new byte[nv]; var armOk = new bool[nv];
                var cw = new float[6];
                for (int i = 0; i < nv; i++)
                {
                    var w = bw[i]; System.Array.Clear(cw, 0, 6);
                    void Add(int bi, float wt) { if (bi >= 0 && bi < bc.Length && wt > 0f) cw[bc[bi]] += wt; }
                    Add(w.boneIndex0, w.weight0); Add(w.boneIndex1, w.weight1); Add(w.boneIndex2, w.weight2); Add(w.boneIndex3, w.weight3);
                    int best = 0; for (int c = 1; c < 6; c++) if (cw[c] > cw[best]) best = c;
                    vcls[i] = (byte)best;
                    if (best >= ArmL) { int bi = w.boneIndex0; vpart[i] = bi >= 0 && bi < bp.Length ? bp[bi] : (byte)0; armOk[i] = cw[best] >= .6f; }
                }
                var bb = new BakeBuf { smr = smr, baked = new Mesh(), dom = new int[nv] }; bb.baked.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                for (int i = 0; i < nv; i++) bb.dom[i] = bw[i].boneIndex0;
                var mats = smr.sharedMaterials; var tested = new HashSet<int>();
                // a forearm in a SLEEVE: the sleeve is what shows, the skin under it is hidden (testing it flagged Pinky's arms
                // inside his sweater the whole time). Which arms have a clothes part on the forearm:
                var sleeve = new bool[2];
                for (int sub = 0; sub < mesh.subMeshCount; sub++)
                {
                    string mn0 = sub < mats.Length && mats[sub] ? mats[sub].name : "";
                    if (Skip(mn0) || IsSkin(mn0)) continue;
                    foreach (int vi in mesh.GetTriangles(sub)) if (armOk[vi] && vpart[vi] == 0) sleeve[vcls[vi] == ArmL ? 0 : 1] = true;
                }
                for (int sub = 0; sub < mesh.subMeshCount; sub++)
                {
                    string mn = sub < mats.Length && mats[sub] ? mats[sub].name : "";
                    if (Skip(mn)) continue;   // VRInk* outline shells (normals inward), hair, face insides
                    var s = new Src { smr = smr, bb = bb, label = mn.Length > 0 ? mn : smr.name, tri = mesh.GetTriangles(sub), vcls = vcls, vpart = vpart, vEdge = new bool[nv], v = bb.v, n = bb.n };
                    var ecount = new Dictionary<long, int>();
                    for (int t = 0; t + 2 < s.tri.Length; t += 3)
                    {
                        for (int e = 0; e < 3; e++)
                        {
                            int vi = s.tri[t + e]; if (!armOk[vi]) continue;
                            if (IsSkin(mn) && vpart[vi] == 0 && sleeve[vcls[vi] == ArmL ? 0 : 1]) continue;   // skin under a sleeve
                            if (tested.Add(vi)) s.test.Add(vi);
                        }
                        byte a = vcls[s.tri[t]], b = vcls[s.tri[t + 1]], c = vcls[s.tri[t + 2]];
                        if (a >= ArmL || b >= ArmL || c >= ArmL) continue;
                        if (a == None && b == None && c == None) continue;
                        s.surf.Add(t);
                        for (int e = 0; e < 3; e++) { long k = EKey(s.tri[t + e], s.tri[t + (e + 1) % 3]); ecount.TryGetValue(k, out var n0); ecount[k] = n0 + 1; }
                    }
                    foreach (var kv in ecount) if (kv.Value == 1) { s.edge.Add(kv.Key); s.vEdge[(int)(kv.Key >> 32)] = true; s.vEdge[(int)(kv.Key & 0xFFFFFFFF)] = true; }
                    if (s.surf.Count > 0 || s.test.Count > 0) src.Add(s);
                }
            }
        }

        static byte TriClass(Src s, int t)
        {
            byte a = s.vcls[s.tri[t]], b = s.vcls[s.tri[t + 1]], c = s.vcls[s.tri[t + 2]];
            if (a == b || a == c) return a != None ? a : (b != None ? b : c);
            if (b == c && b != None) return b;
            return a != None ? a : b != None ? b : c;
        }

        /// <summary>Closest point on triangle abc to p (Ericson): barycentric (u, v, w) and the feature (0 face, 1..3 vertex a/b/c,
        /// 4 edge ab, 5 edge bc, 6 edge ca).</summary>
        static Vector3 Closest(Vector3 p, Vector3 a, Vector3 b, Vector3 c, out Vector3 bary, out int feat)
        {
            Vector3 ab = b - a, ac = c - a, ap = p - a;
            float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0f && d2 <= 0f) { bary = new Vector3(1, 0, 0); feat = 1; return a; }
            Vector3 bp = p - b; float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0f && d4 <= d3) { bary = new Vector3(0, 1, 0); feat = 2; return b; }
            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f) { float v = d1 / (d1 - d3); bary = new Vector3(1 - v, v, 0); feat = 4; return a + ab * v; }
            Vector3 cp = p - c; float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0f && d5 <= d6) { bary = new Vector3(0, 0, 1); feat = 3; return c; }
            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f) { float w = d2 / (d2 - d6); bary = new Vector3(1 - w, 0, w); feat = 6; return a + ac * w; }
            float va = d3 * d6 - d5 * d4;
            if (va <= 0f && (d4 - d3) >= 0f && (d5 - d6) >= 0f) { float w = (d4 - d3) / ((d4 - d3) + (d5 - d6)); bary = new Vector3(0, 1 - w, w); feat = 5; return b + (c - b) * w; }
            float den = 1f / (va + vb + vc), vv = vb * den, ww = vc * den;
            bary = new Vector3(1 - vv - ww, vv, ww); feat = 0; return a + ab * vv + ac * ww;
        }

        void Bake(Src s)
        {
            var bb = s.bb;
            if (bb.stamp != stamp)
            {
                bb.stamp = stamp;
                // which space the bake is in depends on the renderer's scale (a scaled doll - Pinky - came out shrunk toward his
                // middle: every forearm read as inside his chest). The first bake tries the 4 ways and keeps the one whose
                // vertices sit round their own bones; any doll works without a setting.
                if (bb.mode < 0) bb.mode = PickMode(bb);
                bb.smr.BakeMesh(bb.baked, (bb.mode & 1) != 0);
                bb.v.Clear(); bb.n.Clear(); bb.baked.GetVertices(bb.v); bb.baked.GetNormals(bb.n);
                Matrix4x4 M = SpaceOf(bb.smr.transform, bb.mode), NM = M.inverse.transpose;
                for (int i = 0; i < bb.v.Count; i++) { bb.v[i] = M.MultiplyPoint3x4(bb.v[i]); if (i < bb.n.Count) bb.n[i] = NM.MultiplyVector(bb.n[i]).normalized; }
            }
            // the normals must point OUT of her: a mirrored import (negative scale) bakes them inward, and then every point near
            // her read as "inside" (first run: both forearms 11-13 cm "deep" the whole time). Measured each bake on the surface
            // part itself: outward normals point away from its middle on average.
            if (s.n.Count == s.v.Count && s.surf.Count > 0)
            {
                Vector3 ctr = Vector3.zero; int cn = 0;
                for (int i = 0; i < s.surf.Count; i += 7) { ctr += s.v[s.tri[s.surf[i]]]; cn++; }
                ctr /= Mathf.Max(1, cn); float sum = 0f;
                for (int i = 0; i < s.surf.Count; i += 7) { int vi = s.tri[s.surf[i]]; sum += Vector3.Dot(s.n[vi], (s.v[vi] - ctr).normalized); }
                s.flip = sum < 0f;   // applied in Depth (the normals are shared by the renderer's parts)
            }
            s.grid.Clear(); s.mn = Vector3.one * 1e9f; s.mx = -Vector3.one * 1e9f;
            foreach (int t in s.surf)
            {
                Vector3 a = s.v[s.tri[t]], b = s.v[s.tri[t + 1]], c = s.v[s.tri[t + 2]];
                Vector3 mn = Vector3.Min(a, Vector3.Min(b, c)), mx = Vector3.Max(a, Vector3.Max(b, c));
                if ((mx - mn).sqrMagnitude > .09f) continue;   // a broken / stretched triangle (> 30 cm) is not a surface to test against
                s.mn = Vector3.Min(s.mn, mn); s.mx = Vector3.Max(s.mx, mx);
                int x0 = Mathf.FloorToInt(mn.x / Cell), y0 = Mathf.FloorToInt(mn.y / Cell), z0 = Mathf.FloorToInt(mn.z / Cell);
                int x1 = Mathf.FloorToInt(mx.x / Cell), y1 = Mathf.FloorToInt(mx.y / Cell), z1 = Mathf.FloorToInt(mx.z / Cell);
                for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++) for (int z = z0; z <= z1; z++)
                {
                    long k = CKey(x, y, z); if (!s.grid.TryGetValue(k, out var l)) s.grid[k] = l = new List<int>(8); l.Add(t);
                }
            }
        }

        /// <summary>mode bit 0: bake with the renderer's scale; bit 1: the full matrix (else position + rotation only).</summary>
        static Matrix4x4 SpaceOf(Transform t, int mode) => (mode & 2) != 0 ? t.localToWorldMatrix : Matrix4x4.TRS(t.position, t.rotation, Vector3.one);

        /// <summary>The bake space whose vertices sit closest to their own (dominant) bones: the mean of each of the 6 most used
        /// bones' vertices vs that bone's position.</summary>
        static int PickMode(BakeBuf bb)
        {
            var bones = bb.smr.bones; var cnt = new Dictionary<int, int>();
            foreach (int b in bb.dom) { cnt.TryGetValue(b, out var c); cnt[b] = c + 1; }
            var top = new List<KeyValuePair<int, int>>(cnt); top.Sort((x, y) => y.Value.CompareTo(x.Value));
            int best = 2; float bestE = float.MaxValue; var vv = new List<Vector3>(); var tmp = new Mesh();
            for (int mode = 0; mode < 4; mode++)
            {
                bb.smr.BakeMesh(tmp, (mode & 1) != 0); vv.Clear(); tmp.GetVertices(vv);
                var M = SpaceOf(bb.smr.transform, mode); float e = 0f; int ne = 0;
                for (int k = 0; k < Mathf.Min(6, top.Count); k++)
                {
                    int bi = top[k].Key; if (bi < 0 || bi >= bones.Length || !bones[bi]) continue;
                    Vector3 sum = Vector3.zero; int n = 0;
                    for (int i = 0; i < vv.Count && i < bb.dom.Length; i++) if (bb.dom[i] == bi) { sum += M.MultiplyPoint3x4(vv[i]); n++; }
                    if (n == 0) continue; e += Vector3.Distance(sum / n, bones[bi].position); ne++;
                }
                if (ne > 0 && e / ne < bestE) { bestE = e / ne; best = mode; }
            }
            UnityEngine.Object.Destroy(tmp);
            return best;
        }

        /// <summary>Depth (m, + = inside) of p behind the surface of mesh s, NaN = no surface near / beyond an open edge.</summary>
        float Depth(Src s, Vector3 p, out int triOut)
        {
            triOut = -1;
            // outside the surface's box: it cannot be behind that surface (most arm points; keeps the check fast)
            if (p.x < s.mn.x - Tol || p.y < s.mn.y - Tol || p.z < s.mn.z - Tol || p.x > s.mx.x + Tol || p.y > s.mx.y + Tol || p.z > s.mx.z + Tol) return float.NaN;
            int cx = Mathf.FloorToInt(p.x / Cell), cy = Mathf.FloorToInt(p.y / Cell), cz = Mathf.FloorToInt(p.z / Cell);
            float best = float.MaxValue; Vector3 bq = default, bb = default; int bt = -1, bf = 0;
            // a wider ring only for a point well inside the box (it may be deep in her: up to ~8 cm is found)
            bool deepBox = p.x > s.mn.x + Cell && p.y > s.mn.y + Cell && p.z > s.mn.z + Cell && p.x < s.mx.x - Cell && p.y < s.mx.y - Cell && p.z < s.mx.z - Cell;
            foreach (int ring in deepBox ? new[] { 1, 2 } : new[] { 1 })
            {
                for (int x = cx - ring; x <= cx + ring; x++) for (int y = cy - ring; y <= cy + ring; y++) for (int z = cz - ring; z <= cz + ring; z++)
                {
                    if (ring == 2 && Mathf.Abs(x - cx) <= 1 && Mathf.Abs(y - cy) <= 1 && Mathf.Abs(z - cz) <= 1) continue;
                    if (!s.grid.TryGetValue(CKey(x, y, z), out var l)) continue;
                    foreach (int t in l)
                    {
                        var q = Closest(p, s.v[s.tri[t]], s.v[s.tri[t + 1]], s.v[s.tri[t + 2]], out var br, out int f);
                        float d = (p - q).sqrMagnitude; if (d < best) { best = d; bq = q; bb = br; bt = t; bf = f; }
                    }
                }
                if (bt >= 0 && best <= Cell * Cell * ring * ring) break;
            }
            if (bt < 0) return float.NaN;
            // double-sided clothes / skin (the same face stored twice, facing in and out): a point just OUTSIDE found the
            // inward copy as "nearest" half the time and read as inside (first x-ray: whole forearms red in front of her).
            // Every triangle as near as the nearest (+3 mm) votes; any one that says "outside" wins.
            {
                float lim = Mathf.Sqrt(best) + .003f, lim2 = lim * lim; int r2 = Mathf.CeilToInt(lim / Cell);
                for (int x = cx - r2; x <= cx + r2; x++) for (int y = cy - r2; y <= cy + r2; y++) for (int z = cz - r2; z <= cz + r2; z++)
                {
                    if (!s.grid.TryGetValue(CKey(x, y, z), out var l)) continue;
                    foreach (int t in l)
                    {
                        if (t == bt) continue;
                        var q = Closest(p, s.v[s.tri[t]], s.v[s.tri[t + 1]], s.v[s.tri[t + 2]], out var br, out int f);
                        if ((p - q).sqrMagnitude > lim2) continue;
                        int ja = s.tri[t], jb = s.tri[t + 1], jc = s.tri[t + 2];
                        Vector3 nn = s.n.Count == s.v.Count ? (s.n[ja] * br.x + s.n[jb] * br.y + s.n[jc] * br.z) : Vector3.Cross(s.v[jb] - s.v[ja], s.v[jc] - s.v[ja]);
                        if (nn.sqrMagnitude < 1e-12f) continue;
                        if (s.flip) nn = -nn;
                        if (Vector3.Dot(p - q, nn) > 0f) return float.NaN;   // this copy says she is outside
                    }
                }
            }
            int ia = s.tri[bt], ib = s.tri[bt + 1], ic = s.tri[bt + 2];
            // nearest point on an OPEN edge (a hem, the neck hole, where the arm part was cut out): not a surface to be behind
            if ((bf == 4 && s.edge.Contains(EKey(ia, ib))) || (bf == 5 && s.edge.Contains(EKey(ib, ic))) || (bf == 6 && s.edge.Contains(EKey(ic, ia)))
                || (bf == 1 && s.vEdge[ia]) || (bf == 2 && s.vEdge[ib]) || (bf == 3 && s.vEdge[ic])) return float.NaN;
            Vector3 nrm = s.n.Count == s.v.Count ? (s.n[ia] * bb.x + s.n[ib] * bb.y + s.n[ic] * bb.z) : Vector3.Cross(s.v[ib] - s.v[ia], s.v[ic] - s.v[ia]);
            if (nrm.sqrMagnitude < 1e-12f) return float.NaN;
            if (s.flip) nrm = -nrm;
            triOut = bt;
            return -Vector3.Dot(p - bq, nrm.normalized);
        }

        /// <summary>The worst clip of each arm now (empty = clean). collect: also fills Inside / Xray for drawing.</summary>
        public List<Hit> Check(bool collect, int every = 1)
        {
            Inside.Clear(); Xray.Clear();
            var res = new List<Hit>();
            stamp++;
            foreach (var s in src) if (s.smr && s.smr.enabled && s.smr.gameObject.activeInHierarchy) Bake(s);
            var hits = new Hit[2]; var sum = new Vector3[2];
            for (int sd = 0; sd < 2; sd++) hits[sd] = new Hit { side = sd, depth = 0f };
            var surfHits = new Dictionary<string, int>[] { new Dictionary<string, int>(), new Dictionary<string, int>() };
            foreach (var a in src)
            {
                if (!a.smr || !a.smr.enabled || !a.smr.gameObject.activeInHierarchy) continue;
                for (int ti = 0; ti < a.test.Count; ti += Mathf.Max(1, every))
                {
                    int vi = a.test[ti]; if (vi >= a.v.Count) continue;
                    Vector3 p = a.v[vi]; int sd = a.vcls[vi] == ArmL ? 0 : 1;
                    if (collect && (ti / Mathf.Max(1, every)) % 3 == 0) Xray.Add((p, sd));
                    float deep = 0f; Src ds = null; int dt = -1;
                    foreach (var b in src)
                    {
                        if (b.surf.Count == 0 || !b.smr || !b.smr.enabled || !b.smr.gameObject.activeInHierarchy) continue;
                        float d = Depth(b, p, out int t); if (float.IsNaN(d)) continue;
                        // a sleeve inside its OWN garment's body (a baggy sweater's sleeve bunched against its side) is cloth on cloth:
                        // only past 2 cm does it read as an arm going into her
                        if (b == a && !IsSkin(a.label)) d -= .02f - Tol;
                        if (d <= deep) continue;
                        deep = d; ds = b; dt = t;
                    }
                    if (deep <= Tol || ds == null) continue;
                    var h = hits[sd]; h.count++; sum[sd] += p;
                    string sn = SurfName[TriClass(ds, dt)] + " (" + ds.label + ")";
                    surfHits[sd].TryGetValue(sn, out var c0); surfHits[sd][sn] = c0 + 1;
                    if (deep > h.depth) { h.depth = deep; h.part = PartName[Mathf.Min(2, (int)a.vpart[vi])]; h.mesh = a.label; h.deepest = p; }
                    hits[sd] = h;
                    if (collect) Inside.Add((p, deep, sd));
                }
            }
            for (int sd = 0; sd < 2; sd++)
            {
                var h = hits[sd]; if (h.count == 0) continue;
                string top = null; int tn = 0; foreach (var kv in surfHits[sd]) if (kv.Value > tn) { tn = kv.Value; top = kv.Key; }
                h.surf = top; h.at = sum[sd] / h.count; res.Add(h);
            }
            return res;
        }

        /// <summary>A point in the character's frame, cm (x = her right, y = up from her feet, z = forward).</summary>
        public Vector3 Local(Vector3 w) => root ? root.InverseTransformPoint(w) * 100f : w * 100f;

        public void Dispose() { foreach (var s in src) if (s.bb != null && s.bb.baked) UnityEngine.Object.Destroy(s.bb.baked); src.Clear(); }
    }

    /// <summary>[clip probe] READ-ONLY: /clipcheck?who=&lt;id or all&gt;&amp;from=&amp;to=&amp;step=0.1 - plays the script and reports every
    /// window in which a forearm / hand / finger is inside the body (real mesh), worst first: when, which arm and part, how
    /// deep, into what (torso / thigh / head of which mesh), where (her frame, cm). Restores nothing itself (the caller does).</summary>
    public static class ClipTrace
    {
        static readonly Dictionary<PolyCharacter, ClipProbe> cache = new Dictionary<PolyCharacter, ClipProbe>();
        public static ClipProbe For(PolyCharacter ch)
        {
            if (!ch) return null;
            if (!cache.TryGetValue(ch, out var p) || p == null) cache[ch] = p = new ClipProbe(ch);
            return p;
        }

        public static object Run(Director director, Dictionary<string, string> q)
        {
            float F(string k, float d) => q.TryGetValue(k, out var s) && float.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : d;
            string who = q.TryGetValue("who", out var w0) && !string.IsNullOrEmpty(w0) ? w0 : "all";
            float from = Mathf.Max(0f, F("from", 0f)), to = Mathf.Min(F("to", director.Duration), director.Duration), step = Mathf.Clamp(F("step", .1f), .02f, 1f);
            float minCm = F("min_cm", .6f);
            var chars = new List<(string id, PolyCharacter ch)>();
            foreach (var tv in DirSpy.Tracks(director)) if (tv.ch && tv.ch.gameObject.activeInHierarchy && (who == "all" || tv.id == who)) chars.Add((tv.id, tv.ch));
            if (chars.Count == 0) return new Dictionary<string, object> { { "error", "no character " + who } };
            var windows = new List<Dictionary<string, object>>();
            var open = new Dictionary<string, Dictionary<string, object>>();
            int samples = 0, clipSamples = 0; float worst = 0f;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            float budget = Mathf.Clamp(F("budget_s", 20f), 2f, 25f), stoppedAt = -1f;   // the app link answers within its timeout
            int every = Mathf.Clamp((int)F("every", 2f), 1, 8);
            for (float t = from; t <= to + 1e-4f; t += step)
            {
                if (sw.Elapsed.TotalSeconds > budget) { stoppedAt = t; break; }
                director.Evaluate(t); samples++;
                foreach (var (id, ch) in chars)
                {
                    var pr = For(ch); if (pr == null || pr.Meshes == 0) continue;
                    var hs = pr.Check(false, every);
                    var seen = new HashSet<string>();
                    foreach (var h in hs)
                    {
                        float cm = h.depth * 100f; if (cm < minCm) continue;
                        string key = id + (h.side == 0 ? " L" : " R"); seen.Add(key); clipSamples++; worst = Mathf.Max(worst, cm);
                        var loc = pr.Local(h.deepest);
                        if (!open.TryGetValue(key, out var wd))
                        {
                            open[key] = wd = new Dictionary<string, object> { { "who", id }, { "arm", h.side == 0 ? "left" : "right" }, { "from", R2(t) }, { "max_cm", 0f } };
                            windows.Add(wd);
                        }
                        wd["to"] = R2(t);
                        if (cm > (float)wd["max_cm"])
                        {
                            wd["max_cm"] = Mathf.Round(cm * 10f) / 10f; wd["at"] = R2(t); wd["part"] = h.part; wd["into"] = h.surf; wd["vertices"] = h.count;
                            wd["where_cm"] = $"x {loc.x:0} y {loc.y:0} z {loc.z:0}";
                            // what the solid-body blocker's own body model says at that point (inside > 0): "outside" here while the
                            // real mesh says inside = the blocker cannot see this clip (its slices are too small there)
                            float bd = ch.BlockerDepth(h.deepest);
                            wd["blocker_sees_cm"] = bd <= -1f ? null : (object)(Mathf.Round(bd * 1000f) / 10f);
                        }
                    }
                    foreach (var k in new List<string>(open.Keys)) if (k.StartsWith(id + " ") && !seen.Contains(k)) open.Remove(k);
                }
            }
            windows.Sort((a, b) => ((float)b["max_cm"]).CompareTo((float)a["max_cm"]));
            var outW = new List<object>(); foreach (var w in windows) outW.Add(w);
            return new Dictionary<string, object>
            {
                { "from", R2(from) }, { "to", R2(to) }, { "step", step }, { "samples", samples }, { "clip_samples", clipSamples },
                { "worst_cm", Mathf.Round(worst * 10f) / 10f }, { "windows", outW }, { "ms", (int)sw.ElapsedMilliseconds },
                { "stopped_at", stoppedAt >= 0f ? (object)R2(stoppedAt) : null }, { "every", every }, { "meshes", MeshInfo(chars) },
                { "verdict", windows.Count == 0 ? "CLEAN: no forearm / hand / finger inside the body (real mesh, deeper than " + minCm + " cm)" : windows.Count + " clip window(s): fix the worst first, then look at it with polyapp_review clip=1 (red = inside)" },
                { "read_me", "Real posed meshes (skin + clothes), not the solver's torso slices. A window = consecutive samples with that arm inside by >= min_cm. into = torso / thigh / head (mesh). where_cm = her frame: x her right, y up from her feet, z forward. blocker_sees_cm = the solid-body blocker's own body model at that point (> 0 inside, < 0 outside): much lower than max_cm = the blocker's body is too small there." }
            };
        }
        static float R2(float v) => Mathf.Round(v * 100f) / 100f;
        static Dictionary<string, object> MeshInfo(List<(string id, PolyCharacter ch)> chars)
        {
            var d = new Dictionary<string, object>(); foreach (var (id, ch) in chars) { var pr = For(ch); if (pr != null) d[id] = pr.Info(); }
            return d;
        }
    }
}
