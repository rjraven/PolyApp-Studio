// [scenes] Several worlds in one script. "scenes": [{"id": "dorm", "world": {"preset": "dorm"}}, {"id": "space", "world":
// {"preset": "space"}}] builds every world once (all at the origin); SceneWorld is the PolyWorld the Director sees and answers
// with the FOCUSED scene (SceneStage focuses the scene of the time being evaluated / compiled); only the SHOWN scene is active
// (its lights, sky, ambient). Without "scenes" the script's single "world" is built directly (no SceneWorld).
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    /// <summary>One entry of the script's "scenes" list (or the single "world").</summary>
    public class SceneDef
    {
        public string id, preset = "dorm", time = "day";
        public Dictionary<string, object> world;     // the scene's "world" object (options for the world)
        public Dictionary<string, object> raw;       // the whole scene entry
        public float scriptT = -1;                   // Polybox: "t" on the scene entry = when it starts (-1 = only by a "scene" event)
        public string filter;                        // Polybox: the look for this scene ("filter": "noir" or {"style", "strength"})
        public float filterStrength = -1;            // -1 = the script's strength
        public string transition;                    // transition into this scene when started by its "t"

        public static string NormPreset(string p)
        {
            p = (p ?? "dorm").Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');
            var era = EraRooms.Norm(p); if (era != null) return era; // [rooms]
            var glb = GlbWorld.NormPreset(p); if (glb != null) return glb; // [glb world]
            switch (p)
            {
                case "space": case "orbit": case "earth_orbit": case "moon_orbit": case "cosmos": case "stars": return "space";
                case "sea": case "beach": case "ocean": case "shore": case "coast": return "sea";
                case "egypt": case "desert": case "pyramids": case "ancient_egypt": return "egypt";
                case "expo": case "exhibition": case "open_house": case "fair": return "expo";
                case "lab": case "computer_room": return "lab";
                case "tavern": case "bar": case "pub": return "tavern";
                default: return "dorm";
            }
        }

        /// <summary>The script's scenes ("scenes" list), or one scene made from "world".</summary>
        public static List<SceneDef> List(ScriptModel m)
        {
            var r = new List<SceneDef>();
            var sl = m?.raw?.L("scenes");
            if (sl != null)
                foreach (var o in sl)
                {
                    if (!(o is Dictionary<string, object> s)) continue;
                    var w = s.O("world");
                    var d = new SceneDef { raw = s, world = w };
                    d.preset = NormPreset(w != null ? w.S("preset", "dorm") : s.S("preset", s.Get("world") as string ?? "dorm"));
                    d.time = (w != null ? w.S("time", null) : null) ?? s.S("time", m.worldTime ?? "day");
                    d.id = (s.S("id", null) ?? s.S("name", null) ?? ("scene" + (r.Count + 1))).Trim().ToLowerInvariant();
                    if (s.Has("t")) d.scriptT = s.F("t", 0);
                    if (r.Count == 0) d.scriptT = 0;
                    var sf = s.Get("filter");
                    if (sf is string sfs) d.filter = sfs;
                    else if (sf is Dictionary<string, object> sfo) { d.filter = sfo.S("style", m.filter); if (sfo.Has("strength")) d.filterStrength = sfo.F("strength", 1); }
                    d.transition = s.S("transition", null);
                    r.Add(d);
                }
            if (r.Count == 0)
            {
                var w = m?.raw?.O("world");
                r.Add(new SceneDef { id = "main", preset = NormPreset(m != null ? m.worldPreset : "dorm"), time = m != null ? m.worldTime : "day", world = w, scriptT = 0 });
            }
            return r;
        }
    }

    public class SceneWorld : PolyWorld
    {
        public readonly List<PolyWorld> worlds = new List<PolyWorld>();
        public readonly List<SceneDef> defs = new List<SceneDef>();
        public int Focused { get; private set; }
        public int Shown { get; private set; } = -1;
        public PolyWorld Current => worlds.Count > 0 ? worlds[Mathf.Clamp(Focused, 0, worlds.Count - 1)] : null;

        static Material defaultSkybox; static bool skySaved;

        // ---------------------------------------------------------------- factory
        public static string KeyFor(ScriptModel m)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var d in SceneDef.List(m)) sb.Append(d.id).Append(':').Append(d.preset).Append('|').Append(d.time).Append('|').Append(d.world != null ? Json.Write(d.world, false) : "").Append(d.preset == "sandbox" ? SandboxWorld.Stamp(d.world) : "").Append(';');   // [sandbox] + the blueprint file's save time
            return sb.ToString();
        }

        /// <summary>[scenes] The worlds are kept while KeyFor is unchanged, but a scene's "cast" spots, "t", filter and
        /// transition can change between two loads of the same script: take the scene entries from the new script.</summary>
        public static void RefreshDefs(PolyWorld w, ScriptModel m)
        {
            if (!(w is SceneWorld sw) || m == null) return;
            var fresh = SceneDef.List(m);
            if (fresh.Count != sw.defs.Count) return;
            for (int i = 0; i < fresh.Count; i++) sw.defs[i] = fresh[i];
        }

        public static PolyWorld CreateFor(ScriptModel m, int quality, Transform parent)
        {
            if (!skySaved) { defaultSkybox = RenderSettings.skybox; skySaved = true; }
            var defs = SceneDef.List(m);
            if (defs.Count == 1 && m?.raw?.L("scenes") == null)
            {
                var w = Make(defs[0], quality, parent);
                ActivateWorld(w, defs[0].time);
                return w;
            }
            var go = new GameObject("World_scenes");
            go.transform.SetParent(parent, false);
            var sw = go.AddComponent<SceneWorld>();
            foreach (var d in defs) { sw.defs.Add(d); sw.worlds.Add(Make(d, quality, go.transform)); }
            sw.Show(0);
            return sw;
        }

        public static PolyWorld Make(SceneDef d, int quality, Transform parent)
        {
            var go = new GameObject("World_" + d.preset + (d.id != null ? "_" + d.id : ""));
            go.transform.SetParent(parent, false);
            PolyWorld w;
            switch (d.preset)
            {
                case "space": w = go.AddComponent<SpaceWorld>(); break;
                case "sea": w = go.AddComponent<SeaWorld>(); break;
                case "egypt": w = go.AddComponent<EgyptWorld>(); break;
                case "expo": w = go.AddComponent<ExpoWorld>(); break;
                case "lab": w = go.AddComponent<LabWorld>(); break;
                case "tavern": w = go.AddComponent<TavernWorld>(); break;
                case "vault7": w = go.AddComponent<GlbWorld>(); break;        // [glb world]
                case "vault7_city": w = go.AddComponent<CityGlbWorld>(); break;
                case "ashen_village": w = go.AddComponent<VillageGlbWorld>(); break; // [village]
                case "sandbox": w = go.AddComponent<SandboxWorld>(); break; // [sandbox]
                default: w = EraRooms.Add(go, d.preset) ?? go.AddComponent<DormWorld>(); break; // [rooms]
            }
            w.Options = d.world;
            w.Build(d.time ?? "day", quality);
            return w;
        }

        /// <summary>Make a world the visible one: its sky, ambient and the planet light globals.</summary>
        public static void ActivateWorld(PolyWorld w, string time)
        {
            if (w == null) return;
            if (w is SpaceWorld || w is SeaWorld) { w.Activate(); return; }
            if (w is HistWorld) { if (skySaved) RenderSettings.skybox = defaultSkybox; w.Activate(); return; }
            if (skySaved) RenderSettings.skybox = defaultSkybox;
            RenderSettings.fog = false; // the egypt haze must not leak into the dorm
            w.SetTime(time ?? "day");          // the dorm re-applies its ambient + reflection probe
            w.Activate();
            WorldKit.LightGlobalsFrom(w);
        }

        // ---------------------------------------------------------------- focus / show
        public void Focus(int k) { Focused = Mathf.Clamp(k, 0, Mathf.Max(0, worlds.Count - 1)); }

        public void Show(int k)
        {
            k = Mathf.Clamp(k, 0, Mathf.Max(0, worlds.Count - 1));
            if (k == Shown) return;
            for (int i = 0; i < worlds.Count; i++) if (worlds[i] != null) worlds[i].gameObject.SetActive(i == k);
            Shown = k;
            ActivateWorld(worlds[k], defs[k].time);
        }

        public int IndexOf(string id)
        {
            if (id == null) return -1;
            id = id.Trim().ToLowerInvariant();
            for (int i = 0; i < defs.Count; i++) if (defs[i].id == id) return i;
            return -1;
        }

        // ---------------------------------------------------------------- PolyWorld (answers for the focused scene)
        public override void Build(string time, int quality) { }
        public override bool IsRoom => Current != null && Current.IsRoom;
        public override bool ClampCamera(ref Vector3 p, Vector3 subject) => Current != null && Current.ClampCamera(ref p, subject);
        public override float LosFraction(Vector3 cam, Vector3 subject) => Current != null ? Current.LosFraction(cam, subject) : 1f;
        public override bool HasCamBlockers => Current != null && Current.HasCamBlockers;
        // "scene:name" (e.g. "hospital:bed_edge") asks that scene's world, whatever scene is focused
        PolyWorld Pick(ref string name)
        {
            int c = name != null ? name.IndexOf(':') : -1;
            if (c > 0) { int k = IndexOf(name.Substring(0, c)); if (k >= 0 && k < worlds.Count) { name = name.Substring(c + 1); return worlds[k]; } }
            return Current;
        }
        public override bool TryGetLandmark(string name, out Vector3 p, out float yaw) { p = default; yaw = 0; var w = Pick(ref name); return w != null && w.TryGetLandmark(name, out p, out yaw); }
        public override bool TryGetSeat(string name, out Vector3 p, out float yaw) { p = default; yaw = 0; var w = Pick(ref name); return w != null && w.TryGetSeat(name, out p, out yaw); }
        public override IEnumerable<string> Names
        {
            get
            {
                var all = new List<string>();
                for (int i = 0; i < worlds.Count; i++) foreach (var n in worlds[i].Names) all.Add(defs[i].id + ":" + n);
                return all;
            }
        }
        public override Rect WalkArea => Current != null ? Current.WalkArea : new Rect(-2, -2, 4, 4);
        public override void DefaultWide(out Vector3 c, out Vector3 l) { if (Current != null) Current.DefaultWide(out c, out l); else { c = new Vector3(0, 1.6f, 3); l = Vector3.up; } }
        public override void SetTime(string time) { }
        public override void Tick(float t) { if (Shown >= 0 && Shown < worlds.Count) worlds[Shown].Tick(t); }
        public override void OnCamera(Camera cam) { if (Shown >= 0 && Shown < worlds.Count) worlds[Shown].OnCamera(cam); }
    }
}
