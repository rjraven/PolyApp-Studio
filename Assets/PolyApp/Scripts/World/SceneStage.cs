// [scenes] [props] SceneStage: everything about scenes, props, tide and transitions for one loaded script, owned by the Director.
//  - Prepare(m): adds helper events once per parsed script: a "scene" event for every Polybox scene "t", a camera cut at every
//    scene switch (unless the script has its own camera there), the scene's "filter", and a camera shake for every "explode".
//  - Build(): after the voice timing is known: scene switch times, which cast member is in which scene + where they spawn,
//    the props and their tracks, tide keys, flashes / fades.
//  - Apply(t): shows the world of the scene at t, moves the props, sets the tide, draws the transition overlay. Pure in t.
//  - Focus(t): the world the Director / camera query (landmarks, walk area, room clamp) = the scene at t.
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public class SceneStage
    {
        class Switch { public float T, dur = 0.6f; public int k; public string tr = "cut"; public Ev ev; }
        struct Flash { public float T, dur, peak; public Color c; }

        readonly Director dir;
        readonly ScriptModel M;
        readonly PolyWorld world;
        readonly SceneWorld sw;
        readonly Camera cam;
        public readonly List<SceneDef> defs;
        readonly List<Switch> switches = new List<Switch>();
        readonly Dictionary<string, HashSet<int>> castScenes = new Dictionary<string, HashSet<int>>();
        readonly List<(float t, float dur, float from, float to)> tides = new List<(float, float, float, float)>();
        readonly List<Flash> flashes = new List<Flash>();
        public PropSet Props { get; private set; }
        public readonly List<string> Warnings = new List<string>();

        static PropSet lastProps;              // the previous script's props (destroyed when a new stage builds)
        static GameObject overlay; static Material overlayMat;   // one flash quad on the render camera, shared by every stage

        public SceneStage(Director d, ScriptModel m, PolyWorld w, Camera c)
        {
            dir = d; M = m; world = w; sw = w as SceneWorld; cam = c;
            SceneWorld.RefreshDefs(w, m);   // [scenes] a kept world still gets the new script's scene entries (cast spots)
            defs = sw != null ? sw.defs : SceneDef.List(m);
        }

        public int SceneCount => defs.Count;
        /// <summary>[anticlip] The world of scene k (the single world without "scenes").</summary>
        public PolyWorld WorldOf(int k) => sw != null ? sw.worlds[Mathf.Clamp(k, 0, sw.worlds.Count - 1)] : world;
        public Director Dir => dir;

        /// <summary>[history] A place with a top surface (egypt "table"): props "at" it stand on top.</summary>
        public bool Surface(string name, int k, out Vector3 top)
        {
            top = default;
            PolyWorld w = sw != null ? sw.worlds[Mathf.Clamp(k, 0, sw.worlds.Count - 1)] : world;
            return w is HistWorld hw && hw.TrySurface(name, out top);
        }

        // ---------------------------------------------------------------- prepare (once per parsed script)
        public static void Prepare(ScriptModel m, PolyWorld w)
        {
            if (m == null) return;
            foreach (var e in m.events) if (e.d != null && e.d.ContainsKey("_stage")) return;
            SceneWorld.RefreshDefs(w, m);   // [scenes] see the constructor
            var defs = w is SceneWorld s ? s.defs : SceneDef.List(m);
            int order = 1000000;
            var add = new List<Ev>();
            Ev Make(string kind, float t, Dictionary<string, object> d) { d["_stage"] = true; return new Ev { scriptT = t, kind = kind, who = d.S("who", null), d = d, order = order++ }; }

            // Polybox: a scene's own "t" starts it
            for (int i = 1; i < defs.Count; i++)
                if (defs[i].scriptT > 0)
                    add.Add(Make("scene", defs[i].scriptT, new Dictionary<string, object> { { "to", defs[i].id }, { "transition", defs[i].transition ?? "cut" } }));

            var sceneEvs = new List<Ev>(add);
            foreach (var e in m.events) if (e.kind == "scene") sceneEvs.Add(e);
            bool anyFilter = false; foreach (var d in defs) if (d.filter != null) anyFilter = true;
            foreach (var e in sceneEvs)
            {
                string to = (e.S("to", null) ?? e.S("scene", null) ?? e.S("id", null) ?? "").Trim().ToLowerInvariant();
                int k = -1; for (int i = 0; i < defs.Count; i++) if (defs[i].id == to) k = i;
                if (k < 0) continue;
                // the look of the scene
                if (anyFilter) add.Add(Make("filter", e.scriptT, new Dictionary<string, object> { { "style", defs[k].filter ?? m.filter },
                    { "strength", (double)(defs[k].filterStrength >= 0 ? defs[k].filterStrength : m.filterStrength) } }));
                // a camera cut into the new scene, unless the script places its own camera there.
                // The script's camera is pulled onto the switch itself: a camera written a little after the switch
                // (e.g. scene at 47.93, camera at 48.18) used to show the NEW world from the OLD camera for those
                // frames, then cut again: "scene 2, scene 2" (measured on every scene change of moon_tides).
                string tr = (e.S("transition", "cut") ?? "cut").ToLowerInvariant();
                Ev own = null;
                foreach (var c in m.events)
                    if ((c.kind == "camera" || c.kind == "cam" || c.kind == "shot") && c.scriptT >= e.scriptT - 0.05f && c.scriptT <= e.scriptT + 0.6f
                        && (own == null || c.scriptT < own.scriptT)) own = c;
                if (own != null)
                {
                    // a whip scene change whips the camera across the switch (same as the automatic camera below)
                    if ((tr == "whip" || tr == "zoom") && own.d != null && string.IsNullOrEmpty(own.d.S("transition", null))) own.d = new Dictionary<string, object>(own.d) { ["transition"] = tr }; // a copy: the script text is not touched
                    float at = tr == "whip" ? e.scriptT - 0.16f : tr == "zoom" ? e.scriptT - 0.18f : e.scriptT;
                    if (own.scriptT > at) own.scriptT = at;
                    continue;
                }
                Dictionary<string, object> cd = null;
                var sc = defs[k].raw?.O("camera");
                if (sc != null) cd = new Dictionary<string, object>(sc);
                else
                {
                    string first = null;
                    foreach (var cast in m.cast) if (InScene(m, cast.id, defs, k)) { first = cast.id; break; }
                    if (first != null) cd = new Dictionary<string, object> { { "shot", "medium" }, { "target", first } };
                    else
                    {
                        PolyWorld cw = w is SceneWorld s2 ? s2.worlds[k] : w;
                        Vector3 cp = new Vector3(0, 1.6f, 4), lp = Vector3.up;
                        if (cw != null) cw.DefaultWide(out cp, out lp);
                        cd = new Dictionary<string, object> { { "pos", new List<object> { (double)cp.x, (double)cp.y, (double)cp.z } }, { "look", new List<object> { (double)lp.x, (double)lp.y, (double)lp.z } } };
                    }
                }
                float ct = e.scriptT;
                if (tr == "whip") { cd["transition"] = "whip"; ct -= 0.16f; }
                else if (tr == "zoom") { cd["transition"] = "zoom"; ct -= 0.18f; }
                add.Add(Make("camera", ct, cd));
            }
            // a moon breaking apart shakes the camera
            foreach (var e in m.events)
                if ((e.kind == "explode" || e.kind == "destroy" || e.kind == "shatter") && e.d.B("shake", !PropSet.IsHistId(m, e.S("item", null) ?? e.S("target", null))))
                    add.Add(Make("shake", e.scriptT + 0.05f, new Dictionary<string, object> { { "amount", (double)e.F("amount", 1.6f) }, { "dur", 1.2 } }));
            m.events.AddRange(add);
            m.events.Sort((a, b) => a.scriptT != b.scriptT ? a.scriptT.CompareTo(b.scriptT) : a.order.CompareTo(b.order));
        }

        /// <summary>Scenes a cast member is in: cast "scene": id | [ids] | "all"; missing = every scene.</summary>
        static HashSet<int> CastSet(ScriptModel m, string id, List<SceneDef> defs)
        {
            var cl = m.raw?.L("cast");
            if (cl == null) return null;
            foreach (var o in cl)
                if (o is Dictionary<string, object> c && (c.S("id", "noa") ?? "") == id) return SetOf(c.Get("scene"), defs, -1);
            return null;
        }
        static bool InScene(ScriptModel m, string id, List<SceneDef> defs, int k) { var s = CastSet(m, id, defs); return s == null || s.Contains(k); }

        static HashSet<int> SetOf(object v, List<SceneDef> defs, int dflt)
        {
            if (v == null) return dflt < 0 ? null : new HashSet<int> { dflt };
            var names = new List<string>();
            if (v is string s) { if (s.Trim().ToLowerInvariant() == "all") return null; names.Add(s); }
            else if (v is List<object> l) foreach (var x in l) if (x is string xs) names.Add(xs);
            var r = new HashSet<int>();
            foreach (var n in names)
                for (int i = 0; i < defs.Count; i++) if (defs[i].id == n.Trim().ToLowerInvariant()) r.Add(i);
            return r.Count > 0 ? r : (dflt < 0 ? null : new HashSet<int> { dflt });
        }

        /// <summary>Scene set for a prop's "scene" value (default: the scene where it was made).</summary>
        public HashSet<int> SceneSet(object v, int dflt) => defs.Count <= 1 ? null : SetOf(v, defs, Mathf.Max(0, dflt));

        // ---------------------------------------------------------------- build (after timing)
        public void Build()
        {
            Warnings.Clear();
            switches.Clear(); castScenes.Clear(); tides.Clear(); flashes.Clear();
            switches.Add(new Switch { T = float.NegativeInfinity, k = 0 });
            foreach (var e in M.events)
            {
                if (e.kind != "scene") continue;
                string to = (e.S("to", null) ?? e.S("scene", null) ?? e.S("id", null) ?? "").Trim().ToLowerInvariant();
                int k = -1; for (int i = 0; i < defs.Count; i++) if (defs[i].id == to) k = i;
                if (k < 0) { Warnings.Add($"{e.T:0.0}s scene: unknown scene '{to}' (scenes: {string.Join(", ", defs.ConvertAll(d => d.id))})"); continue; }
                var s = new Switch { T = e.T, k = k, ev = e, tr = (e.S("transition", "cut") ?? "cut").ToLowerInvariant(), dur = Mathf.Max(0.1f, e.F("dur", 0.7f)) };
                switches.Add(s);
                if (s.tr == "fade" || s.tr == "black" || s.tr == "dip") flashes.Add(new Flash { T = s.T, dur = s.dur, peak = 1, c = Color.black });
                else if (s.tr == "white" || s.tr == "fade_white") flashes.Add(new Flash { T = s.T, dur = s.dur, peak = 1, c = Color.white });
                else if (s.tr == "flash") flashes.Add(new Flash { T = s.T - 0.04f, dur = 0.55f, peak = 0.95f, c = new Color(1, 0.97f, 0.92f) });
            }
            switches.Sort((a, b) => a.T.CompareTo(b.T));
            foreach (var c in M.cast) castScenes[c.id] = CastSet(M, c.id, defs);
            BuildFloat();

            // props
            lastProps?.Destroy();
            Props = new PropSet(this, world != null ? world.transform : null);
            lastProps = Props;
            var made = new HashSet<string>();
            var pl = M.raw?.L("props");
            if (pl != null) foreach (var o in pl) if (o is Dictionary<string, object> pd) { var p = Props.Create(pd, float.NegativeInfinity, 0); if (p != null) made.Add(p.id); }
            foreach (var e in M.events) if (e.kind == "prop" || e.kind == "spawn" || e.kind == "add") { var id = (e.S("id", "") ?? "").ToLowerInvariant(); if (id != "") made.Add(id); }
            // the space world's own Earth and Moon (as props, so every verb works on them)
            var spaceScenes = new List<int>();
            for (int i = 0; i < defs.Count; i++) if (defs[i].preset == "space") spaceScenes.Add(i);
            if (spaceScenes.Count > 0)
            {
                var opt = defs[spaceScenes[0]].world;
                var ids = new List<object>(); foreach (var i in spaceScenes) ids.Add(defs[i].id);
                if (!made.Contains("earth") && (opt == null || opt.B("earth", true)))
                    Props.Create(new Dictionary<string, object> { { "id", "earth" }, { "type", "earth" }, { "size", (double)SpaceWorld.EarthSize }, { "at", V(SpaceWorld.EarthPos) }, { "scene", ids },
                        { "bulge", (double)(opt != null ? opt.F("bulge", 0) : 0) }, { "lon", (double)(opt != null ? opt.F("lon", -20) : -20) } }, float.NegativeInfinity, spaceScenes[0]);
                if (!made.Contains("moon") && (opt == null || opt.B("moon", true)))
                    Props.Create(new Dictionary<string, object> { { "id", "moon" }, { "type", "moon" }, { "size", (double)SpaceWorld.MoonSize }, { "at", V(SpaceWorld.MoonPos) }, { "scene", ids } }, float.NegativeInfinity, spaceScenes[0]);
            }
            // timeline verbs, in time order
            foreach (var e in M.events)
            {
                int k = IndexAt(e.T);
                switch (e.kind)
                {
                    case "prop": case "spawn": case "add":
                        // [no stray moon] a "prop" line that MOVES a world prop ({"do":"prop","name":..,"by" / "to" / "how"}) has no
                        // "type" and no "id": it used to fall through to the default type and put a Moon in the room. A prop is
                        // only created when the line names what to create.
                        if (e.kind == "prop" && !e.d.Has("type") && !e.d.Has("id")) break;
                        Props.Create(e.d, e.T, k); break;
                    case "move": case "slide": case "fly":
                        { var p = Item(e); if (p != null) Props.Move(p, e, k); break; }
                    case "orbit": case "circle":
                        { var p = Item(e); if (p != null) Props.Orbit(p, e, k); break; }
                    case "scale": case "grow": case "shrink": case "resize":
                        { var p = Item(e); if (p != null) Props.Scale(p, e); break; }
                    case "show": case "appear": case "hide": case "disappear":
                        { var p = Props.Get(e.S("item", null) ?? e.S("who", null) ?? e.S("target", null)); if (p != null) Props.Vis(p, e, e.kind == "show" || e.kind == "appear"); break; }
                    case "explode": case "destroy": case "shatter":
                        {
                            var p = Item(e); if (p == null) break;
                            Props.Explode(p, e, k);
                            if (e.d.B("flash", p.hist == null)) flashes.Add(new Flash { T = e.T, dur = 0.7f, peak = 0.85f, c = new Color(1, 0.93f, 0.82f) });
                            break;
                        }
                    case "fireball":   // [impact] opt-in "impact": a short warm screen flash on the hit frame (t + charge + fly)
                        {
                            float fik = e.F("impact", 0);
                            if (fik > 0) flashes.Add(new Flash { T = e.T + Mathf.Max(0f, e.F("charge", .6f)) + Mathf.Max(.1f, e.F("fly", .45f)), dur = 0.22f, peak = Mathf.Clamp(0.16f * fik, 0f, 0.4f), c = new Color(1f, 0.6f, 0.25f) });   // a warm tint, never a white-out
                            break;
                        }
                    case "spill":
                        { var p = Item(e); if (p != null) Props.HistBurst(p, e, true); break; }
                    case "highlight":
                        { var p = Item(e); if (p != null) Props.Highlight(p, e); break; }
                    case "bulge": case "tide_bulge": Props.Bulge(e); break;
                    case "tide":
                        {
                            float from = TideAt(e.T, k);
                            float to = e.d.Has("level") ? e.F("level") : e.d.Has("to") ? e.F("to") : (e.S("dir", "") == "out" || e.S("dir", "") == "low" ? -1 : 1);
                            tides.Add((e.T, Mathf.Max(0.01f, e.F("dur", 3f)), from, Mathf.Clamp(to, -1.5f, 1.5f)));
                            break;
                        }
                }
            }
            Warnings.AddRange(Props.warnings);
        }

        static List<object> V(Vector3 v) => new List<object> { (double)v.x, (double)v.y, (double)v.z };

        PropSet.Prop Item(Ev e)
        {
            var id = e.S("item", null) ?? e.S("target", null) ?? e.S("who", null) ?? e.S("id", null);
            var p = Props.Get(id);
            if (p == null && (e.d.Has("item") || !dir.HasCast(id))) Warnings.Add($"{e.T:0.0}s {e.kind}: unknown prop '{id}'");
            return p;
        }

        /// <summary>Events the Director must NOT treat as character verbs (show / hide of a prop).</summary>
        public bool IsPropEvent(Ev e)
        {
            if (e.kind != "show" && e.kind != "hide" && e.kind != "appear" && e.kind != "disappear") return false;
            var id = e.S("item", null) ?? (e.who != null && !dir.HasCast(e.who) ? e.who : null);
            return id != null && Props != null && Props.Get(id) != null;
        }

        // ---------------------------------------------------------------- queries
        /// <summary>[ambience] Which world is on screen when: (from, to, scene) in time order, switches merged.</summary>
        public List<(float t0, float t1, SceneDef def)> Segments(float duration)
        {
            var r = new List<(float, float, SceneDef)>();
            if (defs == null || defs.Count == 0) return r;
            float t0 = 0; int k = 0;
            foreach (var s in switches)
            {
                if (s.T <= 0) { k = s.k; continue; }
                if (s.k == k) continue;
                if (s.T > t0) r.Add((t0, Mathf.Min(s.T, duration), defs[k]));
                t0 = s.T; k = s.k;
            }
            if (duration > t0) r.Add((t0, duration, defs[k]));
            return r;
        }

        public int IndexAt(float t)
        {
            int k = 0;
            foreach (var s in switches) if (s.T <= t + 1e-5f) k = s.k; else break;
            return k;
        }

        public void Focus(float t) { if (sw != null) sw.Focus(IndexAt(t)); }

        public bool CastIn(string id, float t)
        {
            if (defs.Count <= 1 || id == null) return true;
            return !castScenes.TryGetValue(id, out var s) || s == null || s.Contains(IndexAt(t));
        }

        /// <summary>Where a cast member stands when scene event e starts a scene they are in: the scene's "cast": {id: {"at", "facing"}}
        /// (or [x, z]), the event's "place": {id: ...}, else the cast's own "at" / "facing". False = not in that scene (or no switch).</summary>
        public bool SpawnFor(CastDef c, Ev e, out Vector3 pos, out float yaw)
        {
            pos = c.at; yaw = c.facing;
            int k = -1; foreach (var s in switches) if (s.ev == e) k = s.k;
            if (k < 0) return false;
            if (castScenes.TryGetValue(c.id, out var set) && set != null && !set.Contains(k)) return false;
            object spec = e.d.O("place")?.Get(c.id) ?? defs[k].raw?.O("cast")?.Get(c.id);
            if (spec is Dictionary<string, object> sd)
            {
                var v = JsonExt.Vec(sd.Get("at")); if (v.HasValue) pos = v.Value;
                else if (sd.Get("at") is string ls && Landmark(ls, k, out var lp)) pos = lp;
                if (sd.Has("facing")) yaw = sd.F("facing");
            }
            else if (JsonExt.Vec(spec) is Vector3 v2) pos = v2;
            else if (spec is string ls2 && Landmark(ls2, k, out var lp2)) pos = lp2;
            return true;
        }

        public bool Landmark(string name, int k, out Vector3 p)
        {
            p = default;
            PolyWorld w = sw != null ? sw.worlds[Mathf.Clamp(k, 0, sw.worlds.Count - 1)] : world;
            if (w == null) return false;
            if (w.TryGetLandmark(name, out p, out _)) return true;
            if (w.TryGetSeat(name, out p, out _)) { p.y = 0; return true; }
            return false;
        }

        /// <summary>A prop as a target (look / walk / camera): its centre and radius at t.</summary>
        public bool TryProp(string id, float t, out Vector3 center, out float radius)
        {
            center = default; radius = 0;
            return Props != null && id != null && Props.TryBody(id, t, IndexAt(t), out center, out radius);
        }

        public float TideAt(float t, int k)
        {
            float v = 0;
            var opt = defs[Mathf.Clamp(k, 0, defs.Count - 1)].world;
            if (opt != null) v = opt.F("tide", 0);
            foreach (var x in tides) { if (t < x.t) break; float u = Mathf.Clamp01((t - x.t) / x.dur); v = Mathf.Lerp(x.from, x.to, u * u * (3 - 2 * u)); }
            return v;
        }

        // ---------------------------------------------------------------- zero-g (space: the cast floats by default)
        bool[] floatScene; readonly HashSet<string> noFloat = new HashSet<string>(); readonly HashSet<string> yesFloat = new HashSet<string>();
        readonly Dictionary<string, PoseData> floatPose = new Dictionary<string, PoseData>();

        void BuildFloat()
        {
            floatScene = new bool[defs.Count];
            for (int i = 0; i < defs.Count; i++)
            {
                var w = defs[i].world;
                floatScene[i] = w != null && w.Has("float") ? w.B("float") : defs[i].preset == "space";
            }
            noFloat.Clear(); yesFloat.Clear();
            var cl = M.raw?.L("cast");
            if (cl != null) foreach (var o in cl) if (o is Dictionary<string, object> c && c.Has("float")) (c.B("float") ? yesFloat : noFloat).Add(c.S("id", "noa"));
        }

        /// <summary>Is this cast member floating (zero-g) at t? Space scenes float by default; world / cast "float": false = stand.</summary>
        public bool FloatsAt(string id, float t)
        {
            if (floatScene == null || id == null) return false;
            if (noFloat.Contains(id)) return false;
            return floatScene[IndexAt(t)] || yesFloat.Contains(id);
        }

        static float Seed(string id) { float h = 0; foreach (char ch in id ?? "") h = h * 1.37f + ch * 0.61f; return Mathf.Repeat(h, 6.283f); }

        /// <summary>Height above the ground while floating: ~.5 m + a slow few-cm bob (pure in t).</summary>
        public float Lift(string id, float t)
        {
            if (!FloatsAt(id, t)) return 0;
            float s = Seed(id);
            return 0.5f + 0.045f * Mathf.Sin(t * 0.9f + s) + 0.02f * Mathf.Sin(t * 0.37f + 2.1f * s);
        }

        /// <summary>Zero-g body: slow pitch / roll / yaw drift and relaxed limbs (knees bent, legs loose, arms drifting out) as
        /// an additive pose layer. Seeded by the cast id, pure in t.</summary>
        public void FloatState(string id, float t, CharState st)
        {
            float s = Seed(id);
            float pitch = -7f + 6f * Mathf.Sin(t * 0.23f + s) + 2f * Mathf.Sin(t * 0.61f + 1.3f * s);
            float roll = 6f * Mathf.Sin(t * 0.17f + 2f * s) + 2f * Mathf.Sin(t * 0.47f + s);
            st.tilt = Quaternion.Euler(pitch, 0f, roll);
            st.yawDeg += 7f * Mathf.Sin(t * 0.11f + 3f * s);
            if (!floatPose.TryGetValue(id, out var pd)) { pd = new PoseData { add = true }; floatPose[id] = pd; }
            float a(float f, float ph, float amp) => amp * Mathf.Sin(t * f + ph + s);
            // legs (thigh +x = forward, knee +x = bend): thighs a little forward, knees bent, toes pointing down, each leg drifting on its own
            pd.Set(PoseJoints.LHip, PoseJoints.FromEuler(0.40f + a(0.41f, 0.0f, 0.12f), 0f, 0.06f + a(0.29f, 1f, 0.04f)));
            pd.Set(PoseJoints.RHip, PoseJoints.FromEuler(0.22f + a(0.37f, 2.0f, 0.12f), 0f, -0.05f + a(0.31f, 3f, 0.04f)));
            pd.Set(PoseJoints.LKnee, PoseJoints.FromEuler(0.70f + a(0.43f, 0.7f, 0.15f), 0f, 0f));
            pd.Set(PoseJoints.RKnee, PoseJoints.FromEuler(0.95f + a(0.39f, 2.6f, 0.15f), 0f, 0f));
            pd.Set(PoseJoints.LAnk, PoseJoints.FromEuler(0.35f + a(0.5f, 1.1f, 0.08f), 0f, 0f));
            pd.Set(PoseJoints.RAnk, PoseJoints.FromEuler(0.40f + a(0.53f, 0.2f, 0.08f), 0f, 0f));
            // arms float a little away from the body
            pd.Set(PoseJoints.LSh, PoseJoints.FromEuler(-0.10f + a(0.33f, 0.5f, 0.10f), 0f, 0.28f + a(0.27f, 1.7f, 0.10f)));
            pd.Set(PoseJoints.RSh, PoseJoints.FromEuler(-0.08f + a(0.31f, 2.9f, 0.10f), 0f, -0.30f + a(0.29f, 0.3f, 0.10f)));
            pd.Set(PoseJoints.Spine, PoseJoints.FromEuler(0.05f + a(0.21f, 0.9f, 0.04f), 0f, a(0.19f, 2.2f, 0.03f)));
            st.poses.Add(new PoseWeight(pd, 1f));
        }

        // ---------------------------------------------------------------- per frame
        public void Apply(float t)
        {
            WorldKit.SetTime(t);
            int k = IndexAt(t);
            if (sw != null) { sw.Focus(k); sw.Show(k); }
            PolyWorld shown = sw != null ? sw.worlds[k] : world;
            if (shown is SeaWorld sea) sea.SetTide(TideAt(t, k));
            Props?.Apply(t, k, cam);
            DrawOverlay(t);
        }

        /// <summary>Called by the Director right after the camera rig placed the camera.</summary>
        public void ApplyAfterCamera(float t)
        {
            AfterCamera(t);
            DrawFx(t);
        }

        void DrawOverlay(float t)
        {
            float a = 0; Color c = Color.white;
            foreach (var f in flashes)
            {
                float x;
                if (f.c == Color.black || f.dur > 0.6f && f.c == Color.white)
                {
                    float half = f.dur * 0.5f; x = 1 - Mathf.Abs(t - f.T) / half;   // dip: in before the switch, out after
                }
                else x = t < f.T ? 0 : (t - f.T < 0.05f ? (t - f.T) / 0.05f : Mathf.Exp(-(t - f.T - 0.05f) * 5f));
                x = Mathf.Clamp01(x) * f.peak;
                if (x > a) { a = x; c = f.c; }
            }
            if (cam == null) return;
            if (a <= 0.001f) { if (overlay != null && overlay.activeSelf) overlay.SetActive(false); return; }
            if (overlay == null || overlay.transform.parent != cam.transform)
            {
                if (overlay != null) Object.Destroy(overlay);
                overlayMat = new Material(WorldKit.Find("PolyApp/Flat")); overlayMat.SetFloat("_ZTest", 8); overlayMat.renderQueue = 4000;
                overlay = WorldKit.Obj(cam.transform, "SceneFlash", MeshKit.Quad(1, 1), overlayMat, false);
            }
            if (!overlay.activeSelf) overlay.SetActive(true);
            float d = cam.nearClipPlane * 3f;
            float h = 2 * d * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.5f;
            overlay.transform.localPosition = new Vector3(0, 0, d);
            overlay.transform.localRotation = Quaternion.identity;
            overlay.transform.localScale = new Vector3(h * Mathf.Max(cam.aspect, 0.3f) * 1.5f, h, 1);
            if (c != Color.black) c *= 3f;   // HDR so the tonemapper still ends at white
            c.a = a; overlayMat.SetColor("_Color", c);
        }

        public void Destroy()
        {
            if (overlay != null && overlay.activeSelf) overlay.SetActive(false);
            if (fxQuad != null && fxQuad.activeSelf) fxQuad.SetActive(false);
        }

        // ---------------------------------------------------------------- [history] more transitions
        // zoom   = crash zoom into the old scene, the new one lands from a tight lens (camera fov)
        // spin   = the camera rolls a half turn out of the old scene and in to the new one (+ a soft fade at the switch)
        // glitch = digital break-up: RGB-split blocks, scan tears and a camera jitter for ~.5 s around the switch
        // rewind = VHS rewind for time travel: tracking noise bands, a "<<" readout, a rolling picture and a jitter (~1 s)
        // slide  = a dark panel wipes across the frame (left to right) hiding the switch
        static GameObject fxQuad; static Material fxMat; static PixCanvas fxCanvas;
        static bool IsFx(string tr) => tr == "zoom" || tr == "spin" || tr == "glitch" || tr == "rewind" || tr == "vhs" || tr == "slide" || tr == "wipe";
        public static readonly string[] Transitions = { "cut", "fade", "white", "flash", "whip", "zoom", "spin", "glitch", "rewind", "slide" };

        Switch FxAt(float t, out float x)
        {
            x = 0;
            foreach (var s in switches)
            {
                if (s.ev == null || !IsFx(s.tr)) continue;
                float half = s.tr == "rewind" || s.tr == "vhs" ? 0.55f : s.tr == "glitch" ? 0.28f : s.tr == "slide" || s.tr == "wipe" ? 0.4f : 0.35f;
                if (t >= s.T - half && t <= s.T + half) { x = (t - s.T) / half; return s; }
            }
            return null;
        }

        /// <summary>After the camera is placed: camera-side part of the transitions (fov, roll, jitter). Pure in t.</summary>
        public void AfterCamera(float t)
        {
            if (cam == null) return;
            var s = FxAt(t, out float x);
            if (s == null) return;
            float a = 1 - Mathf.Abs(x); // 0 at the edges, 1 at the switch
            var tf = cam.transform;
            switch (s.tr)
            {
                case "zoom": break;   // done by the camera rig's own "zoom" transition (Prepare)
                case "spin":
                    {
                        // 0 -> 180 deg roll into the switch, -180 -> 0 out of it (continuous: 180 = -180)
                        float roll = x < 0 ? 180f * Mathf.SmoothStep(0, 1, 1 + x) : -180f * (1 - Mathf.SmoothStep(0, 1, x));
                        tf.rotation = tf.rotation * Quaternion.Euler(0, 0, roll);
                        cam.fieldOfView = Mathf.Clamp(cam.fieldOfView * (1 + 0.25f * a), 6, 110);
                        break;
                    }
                case "glitch":
                    {
                        int fr = Mathf.FloorToInt(t * 30);
                        float j = a * 0.06f;
                        tf.position += tf.right * (HistKit.Hash(fr * 1.3f) - 0.5f) * j + tf.up * (HistKit.Hash(fr * 2.7f) - 0.5f) * j * 0.5f;
                        tf.rotation = tf.rotation * Quaternion.Euler(0, 0, (HistKit.Hash(fr * 0.7f) - 0.5f) * 6f * a);
                        break;
                    }
                case "rewind": case "vhs":
                    {
                        int fr = Mathf.FloorToInt(t * 30);
                        tf.position += tf.up * (HistKit.Hash(fr * 3.1f) - 0.5f) * 0.03f * a;
                        cam.fieldOfView = Mathf.Clamp(cam.fieldOfView * (1 + 0.08f * a), 6, 110);
                        break;
                    }
            }
        }

        void DrawFx(float t)
        {
            var s = FxAt(t, out float x);
            bool on = s != null && (s.tr == "glitch" || s.tr == "rewind" || s.tr == "vhs" || s.tr == "slide" || s.tr == "wipe" || s.tr == "spin");
            if (!on || cam == null) { if (fxQuad != null && fxQuad.activeSelf) fxQuad.SetActive(false); return; }
            if (fxQuad == null || fxQuad.transform.parent != cam.transform)
            {
                if (fxQuad != null) Object.Destroy(fxQuad);
                fxCanvas = new PixCanvas(192, 108);
                fxMat = new Material(WorldKit.Find("PolyApp/Flat")); fxMat.SetFloat("_ZTest", 8); fxMat.renderQueue = 3999; fxMat.SetTexture("_MainTex", fxCanvas.tex);
                fxQuad = WorldKit.Obj(cam.transform, "SceneFx", MeshKit.Quad(1, 1), fxMat, false);
            }
            if (!fxQuad.activeSelf) fxQuad.SetActive(true);
            float d = cam.nearClipPlane * 3.2f;
            float h = 2 * d * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.02f;
            fxQuad.transform.localPosition = new Vector3(0, 0, d); fxQuad.transform.localRotation = Quaternion.identity;
            fxQuad.transform.localScale = new Vector3(h * Mathf.Max(cam.aspect, 0.3f) * 1.02f, h, 1);
            float a = 1 - Mathf.Abs(x);
            var c = fxCanvas; c.additive = false; c.Clear(new Color(0, 0, 0, 0));
            int fr = Mathf.FloorToInt(t * 30);
            switch (s.tr)
            {
                case "slide": case "wipe":
                    {
                        // panel edge sweeps from the left (x=-1) across to the right (x=+1); quad u runs toward -X: draw mirrored
                        float edgeL = (x + 1) * 0.5f * (c.w + 60) - 30; // trailing edge
                        float lead = edgeL + c.w * 0.9f;
                        float x0 = x < 0 ? -30 : edgeL - c.w, x1 = x < 0 ? (1 + x) * (c.w + 30) : c.w + 30;
                        if (x >= 0) { x0 = x * (c.w + 30); x1 = c.w + 30; }
                        c.Rect(c.w - x1, 0, c.w - x0, c.h, new Color(0.05f, 0.05f, 0.07f, 1));
                        c.Rect(c.w - x1 - 3, 0, c.w - x1, c.h, new Color(1f, 0.82f, 0.25f, 1));
                        c.Rect(c.w - x0, 0, c.w - x0 + 3, c.h, new Color(1f, 0.82f, 0.25f, 1));
                        break;
                    }
                case "spin":
                    {
                        float k = Mathf.Clamp01((a - 0.55f) / 0.45f);
                        c.Clear(new Color(1, 1, 1, k * 0.9f));
                        break;
                    }
                case "glitch":
                    {
                        for (int i = 0; i < 14; i++)
                        {
                            if (HistKit.Hash(fr * 5.1f + i) > 0.55f + 0.45f * (1 - a)) continue;
                            float y = HistKit.Hash(fr * 3.3f + i * 7) * c.h, hh = 2 + HistKit.Hash(fr + i * 11) * 12;
                            float xx = HistKit.Hash(fr * 1.9f + i * 3) * c.w, ww = 20 + HistKit.Hash(fr * 0.3f + i) * 120;
                            Color col = (i % 3) == 0 ? new Color(1, 0, 0.3f, 0.55f) : (i % 3) == 1 ? new Color(0, 1, 1, 0.5f) : new Color(1, 1, 1, 0.35f);
                            c.Rect(xx, y, xx + ww, y + hh, col);
                        }
                        if (a > 0.75f) c.Rect(0, 0, c.w, c.h, new Color(0, 0, 0, (a - 0.75f) * 2.4f));
                        break;
                    }
                default: // rewind
                    {
                        // tracking noise bands rolling up + speckle + "<< REWIND" readout + soft tint
                        c.Rect(0, 0, c.w, c.h, new Color(0.15f, 0.05f, 0.25f, 0.18f * a));
                        float roll = Mathf.Repeat(t * 160f, c.h + 30) - 15;
                        for (int b = 0; b < 3; b++)
                        {
                            float y0 = Mathf.Repeat(roll + b * 41, c.h + 30) - 15;
                            for (int y = Mathf.FloorToInt(y0); y < y0 + 6 + b * 2; y++)
                                for (int xx = 0; xx < c.w; xx++)
                                    if (HistKit.Hash(xx * 0.37f + y * 13.1f + fr * 0.71f) > 0.45f) c.SetRaw(xx, y, new Color(1, 1, 1, 0.75f * a));
                        }
                        for (int i = 0; i < 260; i++) { int xx = Mathf.FloorToInt(HistKit.Hash(fr * 7.7f + i) * c.w), y = Mathf.FloorToInt(HistKit.Hash(fr * 3.1f + i * 1.3f) * c.h); c.SetRaw(xx, y, new Color(1, 1, 1, 0.6f * a)); }
                        c.additive = true;
                        // the readout must read left-to-right on screen: quad u runs toward -X, so draw into a mirrored copy
                        var tmp = new PixCanvas(96, 16); tmp.additive = false; tmp.Clear(new Color(0, 0, 0, 0));
                        tmp.Text(2, 4, "<< REWIND", 1, Color.white);
                        for (int yy = 0; yy < 16; yy++) for (int xx = 0; xx < 96; xx++) { var v = tmp.Get(xx, yy); if (v.a > 0.5f) c.SetRaw(c.w - 1 - (8 + xx), c.h - 18 + yy, new Color(1, 1, 1, a)); }
                        Object.Destroy(tmp.tex);
                        break;
                    }
            }
            c.Apply();
            fxMat.SetColor("_Color", Color.white);
        }
    }
}
