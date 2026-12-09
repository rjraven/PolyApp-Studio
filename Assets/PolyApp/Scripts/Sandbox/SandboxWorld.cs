// [sandbox] A world BUILT FROM A BLUEPRINT (JSON) instead of loaded from a Blender file - made so Claude can build places
// by writing data: "world": {"preset": "sandbox", "file": "my_village.json", "time": "day"} (file in StreamingAssets/Worlds)
// or inline "world": {"preset": "sandbox", "build": { ...blueprint... }}.
// The blueprint lists the land (terrain features), ground areas, roads, buildings (whole houses or piece by piece), props,
// places, trees (single or scattered by rules), rocks and grass rules. Everything - meshes AND textures - is generated in
// code (Sb*.cs); nothing is imported unless a prop of type "glb" asks for it.
// It is a VillageGlbWorld: the built model has the same node names a Blender village has (LM_ places, COL_ blockers,
// ANIM_door_ doors, LP_ lamps, GROUND_terrain, WALK_ floors), so walking, routing, ground height, doors, lamps, day / night
// light and the camera rules work exactly as in ashen_village. Guide: CLAUDE INFO/17. Ask the app: /sandbox?help=1.
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace PolyApp
{
    public class SandboxWorld : VillageGlbWorld
    {
        // ---------------------------------------------------------------- blueprint
        public static string FilePath(string file)
        {
            if (string.IsNullOrEmpty(file)) return null;
            if (Path.IsPathRooted(file)) return file;
            if (!file.EndsWith(".json", System.StringComparison.OrdinalIgnoreCase)) file += ".json";
            return Path.Combine(PolyPaths.Content, "Worlds", file);
        }
        /// <summary>Changes whenever the blueprint file is saved: part of the world key, so a reload rebuilds the world.</summary>
        public static string Stamp(Dictionary<string, object> world)
        {
            try
            {
                var p = FilePath(world != null ? world.S("file", null) : null);
                if (p == null || !File.Exists(p)) return "@v" + SbTex.Version;
                long tk = File.GetLastWriteTimeUtc(p).Ticks;
                var mm = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(p), "\"extends\"\\s*:\\s*\"([^\"]+)\"");   // a variant: its base file counts too
                if (mm.Success) { var q = FilePath(mm.Groups[1].Value); if (q != null && File.Exists(q)) tk += File.GetLastWriteTimeUtc(q).Ticks / 7; }
                return "@" + tk + "v" + SbTex.Version;
            }
            catch { return "@"; }
        }
        /// <summary>[sandbox ambience] The sound bed a sandbox world asks for: blueprint "ambience": "sea" | "beach" | "storm" | "none"
        /// (its own, else its base's; default "sea" when it has water). null = no bed.</summary>
        public static string AmbienceOf(Dictionary<string, object> world)
        {
            try
            {
                var d = world != null ? world.O("build") : null;
                if (d == null) { var p = FilePath(world != null ? world.S("file", null) : null); if (p != null && File.Exists(p)) d = Json.Parse(File.ReadAllText(p)) as Dictionary<string, object>; }
                if (d == null) return null;
                string a = d.S("ambience", null); bool water = d.Has("water");
                if (d.Has("extends") && (a == null || !water))
                {
                    var q = FilePath(d.S("extends", null));
                    var b = q != null && File.Exists(q) ? Json.Parse(File.ReadAllText(q)) as Dictionary<string, object> : null;
                    if (b != null) { if (a == null) a = b.S("ambience", null); water |= b.Has("water"); }
                }
                a = (a ?? (water ? "sea" : "none")).ToLowerInvariant();
                return a == "sea" || a == "beach" || a == "storm" ? a : null;
            }
            catch { return null; }
        }
        Dictionary<string, object> bp; string bpName = "inline", bpError;
        void ReadBlueprint()
        {
            bp = Options != null ? Options.O("build") : null;
            string file = Options != null ? Options.S("file", null) : null;
            if (bp == null && file != null)
            {
                var p = FilePath(file); bpName = Path.GetFileNameWithoutExtension(p);
                try
                {
                    if (!File.Exists(p)) bpError = "blueprint not found: " + p;
                    else { bp = Json.Parse(File.ReadAllText(p)) as Dictionary<string, object>; if (bp == null) bpError = "blueprint is not a JSON object: " + p; }
                }
                catch (System.Exception e) { bpError = "blueprint " + file + ": " + e.Message; }
            }
            // [sandbox extends] a variant of another blueprint (the same place calm / in a storm / at dawn): "extends": "<file>" takes
            // everything from that file, then this file's top-level keys replace the base's (water, light, life, ...).
            if (bp != null && bp.Has("extends"))
            {
                try
                {
                    var bf = FilePath(bp.S("extends", null));
                    var bb = bf != null && File.Exists(bf) ? Json.Parse(File.ReadAllText(bf)) as Dictionary<string, object> : null;
                    if (bb == null) bpError = "extends: blueprint not found or not a JSON object: " + bf;
                    else { foreach (var kv in bp) if (kv.Key != "extends") bb[kv.Key] = kv.Value; bp = bb; }
                }
                catch (System.Exception e) { bpError = "extends: " + e.Message; }
            }
            if (bp == null) { if (bpError == null) bpError = "no blueprint: give \"file\" or \"build\" in the world object"; bp = new Dictionary<string, object>(); }
            if (bp.Has("name")) bpName = bp.S("name", bpName);
        }

        public string ModelKey()
        {
            if (bp == null) ReadBlueprint();
            string tm = (Options != null ? Options.S("time", RawTime) : RawTime) ?? "day";
            bool nt = IsNight(tm);
            return "sandbox:" + bpName + ":" + (nt ? "night" : "day") + ":q" + quality + ":" + Hash(Json.Write(bp, false)) + ":v" + SbTex.Version;
        }
        static string Hash(string s) { unchecked { ulong h = 1469598103934665603UL; foreach (char c in s) { h ^= c; h *= 1099511628211UL; } return h.ToString("x"); } }
        static bool IsNight(string t) { t = (t ?? "").ToLowerInvariant(); return t == "night" || t == "midnight"; }

        // ---------------------------------------------------------------- what was built (for /sandbox)
        public class Summary
        {
            public string name, error; public float seconds, sizeX, sizeZ, minY, maxY; public int tris, tufts, renderers, lamps, blockers;
            public List<Dictionary<string, object>> built; public List<(string name, Vector3 p, float yaw)> places; public List<string> warnings;
            public SbTerrain ter; public List<(Vector2 p, float r, string type)> trees; public Rect walk; public List<Mesh> meshes;
            public Dictionary<string, Vector3> tops;
            public Transform water, root;   // [sandbox water] the sea surface + the built model root (rocking)
        }
        static readonly Dictionary<string, Summary> summaries = new Dictionary<string, Summary>();
        public Summary Info { get; private set; }
        public Rect WalkRect => Info != null ? Info.walk : new Rect(-100, -80, 200, 160);

        /// <summary>Free the meshes of a built model that no world shows any more.</summary>
        public static void Dispose(string key, GlbModel m)
        {
            if (summaries.TryGetValue(key, out var s)) { if (s.meshes != null) foreach (var me in s.meshes) if (me != null) Destroy(me); summaries.Remove(key); }
            if (m != null && m.root != null) Destroy(m.root);
        }

        // ---------------------------------------------------------------- build
        static List<Vector2> Smooth(List<Vector2> p)
        {
            if (p.Count < 3) return p;
            var o = new List<Vector2>();
            for (int i = 0; i < p.Count - 1; i++)
            {
                Vector2 p0 = p[Mathf.Max(i - 1, 0)], p1 = p[i], p2 = p[i + 1], p3 = p[Mathf.Min(i + 2, p.Count - 1)];
                int n = Mathf.Max(2, Mathf.CeilToInt((p2 - p1).magnitude / 2f));
                for (int k = 0; k < n; k++)
                {
                    float t = k / (float)n, t2 = t * t, t3 = t2 * t;
                    o.Add(.5f * ((2 * p1) + (-p0 + p2) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t2 + (-p0 + 3 * p1 - 3 * p2 + p3) * t3));
                }
            }
            o.Add(p[p.Count - 1]);
            return o;
        }

        /// <summary>Called by GlbWorld.BuildSet when no built model with this key is cached.</summary>
        public GlbModel BuildModel(string key)
        {
            float t0 = Time.realtimeSinceStartup;
            if (bp == null) ReadBlueprint();
            var cx = new SbCtx { root = new GameObject("Sandbox_" + bpName), quality = quality };
            cx.Seed(bp.I("seed", 1));
            cx.time = (Options != null ? Options.S("time", RawTime) : RawTime) ?? "day"; cx.night = IsNight(cx.time);
            if (bpError != null) cx.Warn(bpError);
            SbMats.Unknown.Clear();
            var known = new HashSet<string> { "name", "seed", "size", "terrain", "ground", "areas", "paths", "buildings", "props", "places", "trees", "rocks", "grass", "wide", "shadows", "door_paths", "notes", "water", "life", "light", "ambience" };
            foreach (var kk in bp.Keys) if (!known.Contains(kk)) cx.Warn("unknown blueprint key \"" + kk + "\" (keys: " + string.Join(" ", known) + ")");

            // ---- the land
            Vector2 size = SbBuild.V2(bp.Get("size"), new Vector2(200, 160)); size.x = Mathf.Clamp(size.x, 40, 420); size.y = Mathf.Clamp(size.y, 40, 420);
            var ter = cx.ter = new SbTerrain();
            ter.Init(bp.O("terrain") ?? new Dictionary<string, object>(), size.x, size.y, cx.seed);
            // the engine's ground height never goes below 0: lift the whole land if it does
            float mn = float.MaxValue; foreach (var hv in ter.h) mn = Mathf.Min(mn, hv);
            if (mn < .12f) { float up = .12f - mn; for (int i = 0; i < ter.h.Length; i++) ter.h[i] += up; ter.Lift(up); }

            var al = bp.L("areas");
            if (al != null)
                foreach (var o in al)
                {
                    if (!(o is Dictionary<string, object> d)) continue;
                    string mat = SbMats.Kind(d.S("mat", "cobble").Split('#')[0]);
                    var sz = SbBuild.V2(d.Get("size"), new Vector2(10, 10));
                    var a = new SbTerrain.Area { name = d.S("name", null), mat = mat, at = SbBuild.V2(d.Get("at"), Vector2.zero), r = d.F("r", d.F("radius", 10)), circle = d.S("shape", d.Has("size") ? "rect" : "circle") != "rect",
                        hx = sz.x * .5f, hz = sz.y * .5f, yaw = d.F("yaw", 0), paved = mat == "cobble" || mat == "stone" || mat == "paving", flat = d.B("flat", true), blend = d.F("blend", 5), edge = d.F("edge", 1.6f) };
                    ter.ApplyArea(a);
                }
            var pathl = bp.L("paths");
            if (pathl != null)
                foreach (var o in pathl)
                {
                    if (!(o is Dictionary<string, object> d)) continue;
                    var pd = new SbTerrain.PathDef { name = d.S("name", null), mat = SbMats.Kind(d.S("mat", "dirt").Split('#')[0]), width = d.F("width", 3.5f), level = d.B("level", true) };
                    pd.paved = pd.mat == "cobble" || pd.mat == "stone" || pd.mat == "paving";
                    var pl = d.L("points"); if (pl == null || pl.Count < 2) { cx.Warn("a path needs \"points\": [[x, z], [x, z], ...]"); continue; }
                    foreach (var q in pl) pd.pts.Add(SbBuild.V2(q, Vector2.zero));
                    if (d.B("smooth", true)) pd.pts = Smooth(pd.pts);
                    ter.ApplyPath(pd);
                }

            // ---- buildings: level the ground first, then build
            var bl = bp.L("buildings"); var houses = new List<Dictionary<string, object>>();
            if (bl != null)
                foreach (var o in bl)
                {
                    if (!(o is Dictionary<string, object> d)) continue; houses.Add(d);
                    string type = d.S("type", "house").ToLowerInvariant();
                    if (type == "house" || type == "cottage" || type == "inn" || type == "barn" || type == "hut") ter.ApplyPad(SbBuild.HousePad(cx, d));
                    else if (type == "room")
                    {
                        var rs = SbBuild.V2(d.Get("size"), new Vector2(10, 8)); var at = SbBuild.V2(d.Get("at"), Vector2.zero);
                        ter.ApplyPad(new SbTerrain.Pad { at = at, hx = rs.x * .5f + .6f, hz = rs.y * .5f + .6f, yaw = d.F("yaw", 0), y = d.Has("y") ? d.F("y", 0) : ter.Height(at.x, at.y) });
                    }
                    else if (d.Has("pad"))
                    {
                        var ps = SbBuild.V2(d.Get("pad"), new Vector2(6, 6)); var at = SbBuild.V2(d.Get("at"), Vector2.zero);
                        // "pad_blend": metres over which the levelled ground meets the land (default 2.5; 0.31 = a sharp-edged pit / terrace, one grid cell of slope)
                        ter.ApplyPad(new SbTerrain.Pad { at = at, hx = ps.x * .5f, hz = ps.y * .5f, yaw = d.F("yaw", 0), y = d.Has("y") ? d.F("y", 0) : ter.Height(at.x, at.y), blend = Mathf.Max(.31f, d.F("pad_blend", 2.5f)) }, d.B("wear", true));
                    }
                }
            if (bp.B("door_paths", true))
                foreach (var d in houses)
                {
                    // a trodden footpath from each door to the nearest road or paved area
                    if (!SbBuild.DoorWorld(d, out var door, out var outDir)) continue;
                    Vector2 start = door + outDir * 1.2f, best = start; float bd = 34f;
                    foreach (var p in ter.paths) foreach (var q in p.pts) { float dd = (q - start).magnitude; if (dd < bd && Vector2.Dot(q - start, outDir) > -2f) { bd = dd; best = q; } }
                    foreach (var a in ter.areas)
                    {
                        Vector2 to = a.at - start; float rr = a.circle ? a.r : Mathf.Min(a.hx, a.hz); float dd = Mathf.Max(0, to.magnitude - rr);
                        if (dd < bd) { bd = dd; best = start + to.normalized * dd; }
                    }
                    if (bd >= 34f || bd < .8f) continue;
                    var fp = new SbTerrain.PathDef { name = "footpath", mat = "dirt", width = 1.25f, level = false };
                    Vector2 mid = (start + best) * .5f + outDir * Mathf.Min(2.5f, bd * .25f);
                    fp.pts = Smooth(new List<Vector2> { door + outDir * .3f, start, mid, best });
                    ter.ApplyPath(fp);
                }
            int hi = 0;
            foreach (var d in houses)
            {
                hi++; string type = d.S("type", "house").ToLowerInvariant();
                try
                {
                    if (type == "build" || type == "parts" || type == "custom" || type == "room") SbBuild.Parts(cx, d, hi);
                    else if (type == "house" || type == "cottage" || type == "inn" || type == "barn" || type == "hut") SbBuild.House(cx, d, hi);
                    else cx.Warn("unknown building type \"" + type + "\" (buildings: house, build, room)");
                }
                catch (System.Exception e) { cx.Warn("building " + hi + " (" + d.S("id", type) + ") failed: " + e.Message); Debug.LogException(e); }
            }
            var prl = bp.L("props"); int pi = 0;
            if (prl != null)
                foreach (var o in prl)
                {
                    if (!(o is Dictionary<string, object> d)) continue; pi++;
                    try { SbProps.Prop(cx, d, pi); }
                    catch (System.Exception e) { cx.Warn("prop " + pi + " (" + d.S("type", "?") + ") failed: " + e.Message); Debug.LogException(e); }
                }

            // ---- places: the named ground areas and the blueprint's own list
            foreach (var a in ter.areas) if (!string.IsNullOrEmpty(a.name)) cx.Mark(a.name, new Vector3(a.at.x + (a.circle ? Mathf.Min(3f, a.r * .4f) : 0), ter.Height(a.at.x, a.at.y), a.at.y + (a.circle ? Mathf.Min(3f, a.r * .4f) : 0)), 0);
            var plc = bp.L("places");
            if (plc != null)
                foreach (var o in plc)
                {
                    if (!(o is Dictionary<string, object> d)) continue;
                    var at = SbBuild.V2(d.Get("at"), Vector2.zero); string nm = d.S("name", null); if (nm == null) { cx.Warn("a place needs a \"name\""); continue; }
                    cx.Mark(nm, new Vector3(at.x, ter.Height(at.x, at.y), at.y), d.F("yaw", 0));
                }
            var placeGrid = new SbGrid(); foreach (var p in cx.places) placeGrid.Add(new Vector2(p.p.x, p.p.z), 0);

            // ---- trees, rocks, the ground itself, grass
            try { SbPlants.Trees(cx, bp.L("trees"), placeGrid); } catch (System.Exception e) { cx.Warn("trees failed: " + e.Message); Debug.LogException(e); }
            try { SbPlants.Rocks(cx, bp.O("rocks")); } catch (System.Exception e) { cx.Warn("rocks failed: " + e.Message); Debug.LogException(e); }
            var gr = bp.O("ground");
            string[] layers = { gr != null ? gr.S("base", "grass") : "grass", gr != null ? gr.S("road", "dirt") : "dirt", gr != null ? gr.S("steep", "rock") : "rock", gr != null ? gr.S("paved", "cobble") : "cobble" };
            var tints = new Color[4]; string[] tk = { "base_tint", "road_tint", "steep_tint", "paved_tint" };
            for (int i = 0; i < 4; i++) { int h = layers[i].IndexOf('#'); string tint = gr != null ? gr.S(tk[i], null) : null; if (h >= 0) { tint = layers[i].Substring(h); layers[i] = layers[i].Substring(0, h); } tints[i] = SbMats.Hex(tint, Color.white); }
            var terMat = SbMats.Terrain(layers, tints);
            var tm = ter.ToMesh(); cx.meshes.Add(tm); cx.tris += tm.triangles.Length / 3;
            var groundR = cx.Emit("GROUND_terrain", tm, terMat, null, true, true);
            var fm = ter.FarMesh(); cx.meshes.Add(fm);
            var far = cx.Emit("GROUND_far", fm, terMat, null, true, false);
            // [deep ground] "ground": {"depth": 0.07} = the surface that is DRAWN lies that far above the ground people walk on
            // (deep snow, loose sand): feet sink in. The walk ground keeps its shadow and its collider, only the cover is seen.
            float cover = gr != null ? Mathf.Clamp(gr.F("depth", 0f), 0f, .4f) : 0f;
            if (cover > 0)
            {
                var cov = cx.Emit("GROUND_cover", tm, terMat, null, false, false);
                if (cov != null) cov.transform.localPosition = new Vector3(0, cover, 0);
                if (groundR != null) groundR.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
                if (far != null) far.transform.localPosition = new Vector3(0, cover, 0);
            }
            try { SbPlants.Grass(cx, bp.O("grass"), placeGrid); } catch (System.Exception e) { cx.Warn("grass failed: " + e.Message); Debug.LogException(e); }
            Transform seaT = null;
            try { if (bp.O("water") != null) seaT = Water(cx, bp.O("water")); } catch (System.Exception e) { cx.Warn("water failed: " + e.Message); Debug.LogException(e); }

            // ---- [sandbox life] sky dome, rain, lightning, birds, motes, swaying props (SbLife.cs)
            try { if (bp.O("life") != null) SbLife.Build(cx, bp.O("life"), bp.O("water") != null ? bp.O("water").F("level", 2f) : ter.Height(0, 0)); } catch (System.Exception e) { cx.Warn("life failed: " + e.Message); Debug.LogException(e); }

            // ---- the walk area, fenced by blockers (they also make the route grid cover the whole land)
            float mg = 10f; var walk = new Rect(ter.x0 + mg, ter.z0 + mg, ter.sizeX - mg * 2, ter.sizeZ - mg * 2);
            cx.Blocker(new Vector3(walk.xMin - 1, 0, walk.yMin - 1), new Vector3(walk.xMax + 1, 0, walk.yMin - 1), .4f);
            cx.Blocker(new Vector3(walk.xMin - 1, 0, walk.yMax + 1), new Vector3(walk.xMax + 1, 0, walk.yMax + 1), .4f);
            cx.Blocker(new Vector3(walk.xMin - 1, 0, walk.yMin - 1), new Vector3(walk.xMin - 1, 0, walk.yMax + 1), .4f);
            cx.Blocker(new Vector3(walk.xMax + 1, 0, walk.yMin - 1), new Vector3(walk.xMax + 1, 0, walk.yMax + 1), .4f);

            foreach (var u in SbMats.Unknown) cx.Warn("unknown material \"" + u + "\" -> plaster (materials: " + string.Join(" ", SbTex.Kinds) + ")");

            // ---- hand it over as a loaded model
            var m = new GlbModel { root = cx.root, nodes = cx.nodes.ToArray(), nodeNames = cx.names.ToArray(), materials = new Material[0], materialNames = new string[0], materialAlphaModes = new string[0] };
            for (int i = 0; i < m.nodes.Length; i++) m.byName[m.nodeNames[i]] = m.nodes[i];
            m.renderers.AddRange(cx.renderers); m.lamps.AddRange(cx.lamps);
            foreach (var kv in cx.extras) m.extras[kv.Key] = kv.Value;
            float lo = float.MaxValue, hi2 = float.MinValue; foreach (var hv in ter.h) { lo = Mathf.Min(lo, hv); hi2 = Mathf.Max(hi2, hv); }
            int cols = 0; foreach (var r in cx.renderers) if (r != null && r.gameObject.name.StartsWith("COL")) cols++;
            var s = new Summary { name = bpName, error = bpError, seconds = Time.realtimeSinceStartup - t0, sizeX = ter.sizeX, sizeZ = ter.sizeZ, minY = lo, maxY = hi2, tris = cx.tris, tufts = cx.grassTufts,
                renderers = cx.renderers.Count, lamps = cx.lamps.Count, blockers = cols, built = cx.built, places = cx.places, warnings = cx.warnings, ter = ter, trees = cx.trees, walk = walk, meshes = cx.meshes, tops = cx.surfacesTop, water = seaT, root = cx.root.transform };
            summaries[key] = s;
            foreach (var w in cx.warnings) Debug.LogWarning("[PolyApp] [sandbox] " + w);
            Debug.Log($"[PolyApp] [sandbox] {bpName}: {cx.built.Count} things, {cx.places.Count} places, {cx.tris} triangles, {cx.grassTufts} grass tufts, {cx.lamps.Count} lamps, {s.seconds:0.0} s");
            return m;
        }

        // ---------------------------------------------------------------- [sandbox water] open sea / lagoon over the land
        // water: {level (world y of the still surface), at [x,z] (centre), size (m across, square), waves (ripples + small swells, 0..3),
        //         swell (long storm swell, 0..3), foam, clarity (m you see into it), floor (bed height past the height map), deep / shallow "#rrggbb"}
        // The land under it (terrain, sand, reef builds) shows through; the shore foam follows the land's own height map.
        static Transform Water(SbCtx cx, Dictionary<string, object> d)
        {
            var ter = cx.ter;
            float level = d.F("level", 2f);
            Vector2 at = SbBuild.V2(d.Get("at"), Vector2.zero);
            float half = Mathf.Clamp(d.F("size", 900f), 100f, 12000f) * .5f;   // [open sea] up to 12 km: the far haze (2.6 km) hides the edge
            // the bed height map: the land (and the far land past it) under the water
            float bx0 = ter.x0 - 60, bz0 = ter.z0 - 60, bw = ter.sizeX + 120, bd = ter.sizeZ + 120; int res = 512;
            var bed = new Texture2D(res, res, TextureFormat.RFloat, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "SandboxWaterBed" };
            var px = new Color[res * res]; float lo = float.MaxValue;
            // [open sea] past the land grid the bed is the water's own "floor" when given (the far hills there rose out of the
            // sea round the land and showed as a pale shore with foam in a rocking open sea)
            bool flatPast = d.Has("floor"); float flr = d.F("floor", 0f);
            for (int j = 0; j < res; j++)
                for (int i = 0; i < res; i++)
                {
                    float x = bx0 + (i + .5f) / res * bw, z = bz0 + (j + .5f) / res * bd;
                    bool past = x < ter.x0 || z < ter.z0 || x > ter.x0 + ter.sizeX || z > ter.z0 + ter.sizeZ;
                    float y = flatPast && past ? flr : ter.Height(x, z);
                    px[j * res + i] = new Color(y, 0, 0, 1); lo = Mathf.Min(lo, y);
                }
            bed.SetPixels(px); bed.Apply(false, true);
            var mat = new Material(WorldKit.Find("PolyApp/Water")) { name = "SandboxWater" };
            mat.SetFloat("_Open", 1); mat.SetTexture("_BedTex", bed); mat.SetVector("_BedRect", new Vector4(bx0, bz0, 1f / bw, 1f / bd));
            mat.SetFloat("_Floor", d.F("floor", Mathf.Min(lo, level - 40f)));
            mat.SetFloat("_Waves", d.F("waves", 1f)); mat.SetFloat("_Swell", d.F("swell", 0f));
            mat.SetFloat("_Foam", d.F("foam", 1f)); mat.SetFloat("_Clarity", d.F("clarity", 1.4f));
            Color deep = cx.night ? new Color(0.002f, 0.014f, 0.025f) : new Color(0.005f, 0.045f, 0.07f), shallow = cx.night ? new Color(0.03f, 0.14f, 0.16f) : new Color(0.05f, 0.32f, 0.33f);
            mat.SetColor("_Deep", SbMats.Hex(d.S("deep", null), deep)); mat.SetColor("_Shallow", SbMats.Hex(d.S("shallow", null), shallow));
            // a square grid, fine in the middle (where the cast is) and coarse at the edges
            int n = cx.quality >= 1 ? 260 : 160;
            var v = new Vector3[(n + 1) * (n + 1)];
            for (int j = 0; j <= n; j++)
                for (int i = 0; i <= n; i++)
                {
                    float sx = i / (float)n * 2 - 1, sz = j / (float)n * 2 - 1;
                    v[j * (n + 1) + i] = new Vector3(Mathf.Sign(sx) * sx * sx * half, 0, Mathf.Sign(sz) * sz * sz * half);
                }
            var t = new int[n * n * 6]; int k = 0;
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    int a = j * (n + 1) + i, b = a + 1, c = a + n + 1, e = c + 1;
                    t[k++] = a; t[k++] = c; t[k++] = b; t[k++] = b; t[k++] = c; t[k++] = e;
                }
            var m = new Mesh { name = "SandboxWater", indexFormat = IndexFormat.UInt32 };
            m.vertices = v; m.triangles = t;
            var nrm = new Vector3[v.Length]; for (int i = 0; i < nrm.Length; i++) nrm[i] = Vector3.up; m.normals = nrm;
            m.bounds = new Bounds(Vector3.zero, new Vector3(2 * half + 20, 30, 2 * half + 20));
            cx.meshes.Add(m);
            var go = new GameObject("WATER_sea");
            go.transform.SetParent(cx.root.transform, false); go.transform.position = new Vector3(at.x, level, at.y);
            go.AddComponent<MeshFilter>().sharedMesh = m;
            var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = mat; r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false;
            cx.built.Add(new Dictionary<string, object> { { "type", "water" }, { "level", (double)level }, { "size", (double)(half * 2) } });
            return go.transform;
        }

        // ---------------------------------------------------------------- [sandbox rock] the sea rocks, the ship stays still
        // water.rock: {roll (deg), pitch (deg), bob (m), period (s), with ["prop id", ...] (boats that ride the sea, e.g. a far boat)}
        // The ship and everyone on its deck never move (no feet sliding, no clipping); the sea, the horizon and the "with" boats tilt
        // and bob round the water's centre instead. On camera this reads as the ship rocking. Script time only (export = preview).
        Transform rockSea; Vector3 rockPivot, rockSeaPos; Quaternion rockSeaRot; float rkRoll, rkPitch, rkBob, rkPeriod = 7f; bool rockReady;
        readonly List<(Transform t, Vector3 p, Quaternion r)> rockWith = new List<(Transform, Vector3, Quaternion)>();
        void RockSetup()
        {
            rockReady = true; rockSea = null; rockWith.Clear(); rockMid.Clear(); propById.Clear(); wvReady = false;
            var s = Info; var w = bp != null ? bp.O("water") : null; var r = w != null ? w.O("rock") : null;
            if (s == null || s.water == null || r == null) return;
            rkRoll = r.F("roll", 1.2f); rkPitch = r.F("pitch", .6f); rkBob = r.F("bob", .08f); rkPeriod = Mathf.Max(1.5f, r.F("period", 7f));
            // the sea bed is never seen in a rocking open sea, and a tilted sea would uncover it far away: do not draw it
            if (r.B("hide_bed", true) && s.root != null)
                foreach (var nm in new[] { "GROUND_far", "GROUND_terrain" }) { var g = FindDeep(s.root, nm); var mr = g != null ? g.GetComponent<MeshRenderer>() : null; if (mr != null) mr.enabled = false; }
            var sr = JsonExt.Floats(r.Get("ship")); hasShip = sr != null && sr.Length >= 4;
            if (hasShip) shipRect = Rect.MinMaxRect(Mathf.Min(sr[0], sr[2]), Mathf.Min(sr[1], sr[3]), Mathf.Max(sr[0], sr[2]), Mathf.Max(sr[1], sr[3]));
            rockSea = s.water; rockSeaPos = rockSea.position; rockSeaRot = rockSea.rotation; rockPivot = rockSeaPos;
            // [rock far flat] only the sea near the ship tilts; the far sea stays level (PolyWater _RockFlat), no wedge at the horizon
            var smr = rockSea.GetComponent<MeshRenderer>();
            if (smr != null && smr.sharedMaterial != null) smr.sharedMaterial.SetVector("_RockFlat", new Vector4(rockSeaPos.x, rockSeaPos.y, rockSeaPos.z, 1));
            var wl = r.L("with");
            if (wl != null && s.root != null)
                foreach (var o in wl)
                {
                    if (!(o is string id)) continue;
                    var tr = FindDeep(s.root, "PROP_" + id.ToLowerInvariant());
                    if (tr != null)
                    {
                        rockWith.Add((tr, tr.position, tr.rotation));
                        // the float tilts round its own middle (a build's origin can sit far below its parts)
                        var rs = tr.GetComponentsInChildren<Renderer>(true);
                        if (rs.Length > 0) { var b = rs[0].bounds; for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds); rockMid[tr] = Quaternion.Inverse(tr.rotation) * (b.center - tr.position); }
                    }
                }
        }
        void RockAt(float t, out Quaternion q, out Vector3 up)
        {
            float k = 2 * Mathf.PI / rkPeriod;
            float roll = rkRoll * Mathf.Sin(k * t) + rkRoll * .25f * Mathf.Sin(k * 2.3f * t + 1.7f);
            float pitch = rkPitch * Mathf.Sin(k * .73f * t + 1.1f);
            float bob = rkBob * Mathf.Sin(k * 1.21f * t + .4f);
            q = Quaternion.Euler(pitch, 0, roll); up = Vector3.up * bob;
        }
        // water.rock.ship [x0,z0,x1,z1] = the ship's deck. A camera OUTSIDE it is off the ship: it rides the sea (same tilt and bob),
        // so the sea lies still in the picture and the SHIP is what rolls, pitches and bobs. A camera on the deck is left alone
        // (the horizon tilts, as it does for someone standing on a ship). Blended over 3 m at the rail.
        public static float CamT; Rect shipRect; bool hasShip;
        // [rock level 2026-11-13] the sea and the sky never tilt (a tilting sea under a still sky read as "the earth moves with
        // the waves"). The water only rises and falls; floating things bob and tilt round their own centre; a camera standing on
        // the deck sways with the ship (the whole picture - ship, sea and sky - leans together, as for someone aboard).
        public override void OnCamera(Camera cam)
        {
            if (cam == null || !rockReady || rockSea == null) return;
            Vector3 p = cam.transform.position;
            // [sea cam] a camera that follows swimmers' heads rode the swell down into the wave crests (shots from under the
            // surface, where the water is invisible). Near the surface it is held above the crests; a deliberate underwater
            // shot (more than 0.3 m under the mean level) is left alone.
            {
                // a camera in the water next to a float (a close-up on the swimmers holding it) rises and falls with that float,
                // like an operator treading water beside them: the faces stay framed while the sea moves around them
                // the float nearest to what the camera looks at (2 m ahead), not to the camera: a plank drifting past the lens
                // must not set the camera's rise while it frames the swimmers at the barrel
                var fw = cam.transform.forward; fw.y = 0; var aim = p + (fw.sqrMagnitude > 1e-6f ? fw.normalized : Vector3.forward) * 2f;
                float best = 3f * 3f; Vector3? anchor = null;
                foreach (var (tr, p0, r0) in rockWith)
                {
                    if (tr == null || !rockLast.TryGetValue(tr, out var st) || !st.has) continue;
                    var mid = st.basePos + (rockMid.TryGetValue(tr, out var mo) ? st.baseRot * mo : Vector3.zero);
                    float ddx = mid.x - aim.x, ddz = mid.z - aim.z, d2 = ddx * ddx + ddz * ddz;
                    if (d2 < best && p.y < rockSeaPos.y + 2.5f) { best = d2; anchor = mid; }
                }
                if (anchor.HasValue) { p.y += SurfaceRise(anchor.Value.x, anchor.Value.z, CamT); cam.transform.position = p; }
                float lvl = rockSeaPos.y, min = lvl + SurfaceRise(p.x, p.z, CamT) + .4f;
                if (p.y < min && p.y > lvl - .3f) { p.y = min; cam.transform.position = p; }
            }
            if (!hasShip) return;
            float dx = Mathf.Max(Mathf.Max(shipRect.xMin - p.x, p.x - shipRect.xMax), 0), dz = Mathf.Max(Mathf.Max(shipRect.yMin - p.z, p.z - shipRect.yMax), 0);
            float w = 1f - Mathf.Clamp01(Mathf.Sqrt(dx * dx + dz * dz) / 3f); if (w <= 0) return;
            RockAngles(CamT, 0f, out float pitch, out float roll, out _);
            cam.transform.rotation = cam.transform.rotation * Quaternion.Euler(-pitch * .35f * w, 0f, -roll * .45f * w);
        }
        void RockAngles(float t, float phase, out float pitch, out float roll, out float bob)
        {
            float k = 2 * Mathf.PI / rkPeriod; t += phase;
            roll = rkRoll * Mathf.Sin(k * t) + rkRoll * .25f * Mathf.Sin(k * 2.3f * t + 1.7f);
            pitch = rkPitch * Mathf.Sin(k * .73f * t + 1.1f);
            bob = rkBob * Mathf.Sin(k * 1.21f * t + .4f);
        }
        // a swell crest travels: things a few metres apart rise and tilt a little out of step (phase in seconds)
        float SwellPhase(Vector3 p) => (p.x * .11f + p.z * .07f) * rkPeriod / (2 * Mathf.PI);
        // [ride waves 2026-11-13] the height of the drawn water (PolyWater.shader vertex waves, deep water, near camera) at a
        // point: floats and swimmers sit ON the waves the camera sees (they went under every crest when only the bob moved them)
        float wvWaves = 1f, wvSwell; bool wvOpen = true, wvReady;
        void WaveSetup()
        {
            wvReady = true; var m = rockSea != null && rockSea.GetComponent<MeshRenderer>() is MeshRenderer mr ? mr.sharedMaterial : null;
            if (m == null) return;
            if (m.HasProperty("_Waves")) wvWaves = m.GetFloat("_Waves");
            if (m.HasProperty("_Swell")) wvSwell = m.GetFloat("_Swell");
            if (m.HasProperty("_Open")) wvOpen = m.GetFloat("_Open") > .5f;
        }
        static float GY(float dx, float dz, float lambda, float steep, float x, float z, float t, float atten)
        {
            float k = 2 * Mathf.PI / lambda, c = Mathf.Sqrt(9.8f / k), n = Mathf.Sqrt(dx * dx + dz * dz); dx /= n; dz /= n;
            return steep / k * atten * Mathf.Sin(k * (dx * x + dz * z - c * t));
        }
        public float WaveHeight(float x, float z, float t)
        {
            if (!wvReady) WaveSetup();
            float a = wvWaves, h = 0;
            if (wvOpen)
            {
                float g1 = .62f + .38f * Mathf.Sin(x * .017f + z * .011f + t * .07f) * Mathf.Sin(x * -.009f + z * .021f - t * .05f);
                float g2 = .62f + .38f * Mathf.Sin(x * -.013f + z * .019f + t * .06f + 1.7f) * Mathf.Sin(x * .023f + z * .007f + 2.9f);
                if (wvSwell > 0) { h += GY(.3f, 1, 58, .10f * wvSwell * g1, x, z, t + 5.3f, 1); h += GY(-.6f, .8f, 41, .075f * wvSwell * g2, x, z, t + 2.1f, 1); }
                h += GY(.12f, 1, 27, .07f * g1, x, z, t, a); h += GY(1, .3f, 17.5f, .06f * g2, x, z, t + 4.4f, a);
                h += GY(-.75f, .66f, 11.3f, .06f * g1, x, z, t + 3.1f, a); h += GY(.85f, -.5f, 7.4f, .055f * g2, x, z, t + 7.7f, a);
                h += GY(.55f, 1, 5.1f, .05f, x, z, t + 2.6f, a); h += GY(-.2f, -1, 3.6f, .045f * g1, x, z, t + 6.2f, a);
                h += GY(-.98f, -.2f, 2.6f, .04f * g2, x, z, t + 1.3f, a);
            }
            else
            {
                if (wvSwell > 0) h += GY(.3f, 1, 48, .11f * wvSwell, x, z, t + 5.3f, 1);
                h += GY(.12f, 1, 21, .075f, x, z, t, a); h += GY(-.35f, 1, 9.5f, .07f, x, z, t + 3.1f, a);
                h += GY(.55f, 1, 5.2f, .06f, x, z, t + 7.7f, a); h += GY(-.7f, .7f, 2.9f, .05f, x, z, t + 1.3f, a);
            }
            return h;
        }
        /// <summary>height of the drawn sea surface above its rest level at (x, z): the swell bob plus the waves</summary>
        public float SurfaceRise(float x, float z, float t) { RockAngles(t, 0f, out _, out _, out float b); return b + WaveHeight(x, z, t); }
        static Transform FindDeep(Transform t, string n) { if (t.name == n) return t; for (int i = 0; i < t.childCount; i++) { var f = FindDeep(t.GetChild(i), n); if (f != null) return f; } return null; }
        public override void Tick(float t)
        {
            base.Tick(t);
            if (!rockReady) RockSetup();
            if (lifeFor != Info) { lifeFor = Info; life = Info != null && Info.root != null ? Info.root.GetComponent<SbLife>() : null; movingColsOff = false; }
            // [cam los] things that ride the sea or sway move every frame: as camera blockers they pulled the camera right up to
            // them and let it go again (zoom in, snap back) whenever they crossed the line of sight. They never block a shot.
            if (!movingColsOff)
            {
                int n = 0;
                foreach (var (tr, p, r) in rockWith) n += CamColsOff(tr);
                if (life != null) foreach (var tr in life.Moving) n += CamColsOff(tr);
                if (n > 0 || (rockWith.Count == 0 && (life == null || !life.HasMoving))) movingColsOff = true;
            }
            if (rockSea == null) { LifeTick(t); return; }
            RockAngles(t, 0f, out _, out _, out float seaBob);
            rockSea.SetPositionAndRotation(rockSeaPos + Vector3.up * seaBob, rockSeaRot);   // level water: only the swell height (swimmers and floats rise with it)
            // [ride sea relative] the sea's motion is added on top of where the prop is now, so a scripted prop move (a barrel that
            // drifts off, a crate that sinks) still happens while it rides the swell
            for (int i = 0; i < rockWith.Count; i++)
            {
                var (tr, p0, r0) = rockWith[i]; if (tr == null) continue;
                rockLast.TryGetValue(tr, out var st);
                bool ours = st.has && (tr.position - st.expP).sqrMagnitude < 1e-8f;
                Vector3 basePos = ours ? st.basePos : tr.position; Quaternion baseRot = ours ? st.baseRot : tr.rotation;
                RidePose(tr, basePos, baseRot, t, out var np, out var nr);
                tr.SetPositionAndRotation(np, nr);
                rockLast[tr] = (basePos, baseRot, np, true);
            }
            LifeTick(t);
        }
        /// <summary>where a riding prop is at time t (pure in t): on the drawn waves under its middle, leaning with the slope there</summary>
        void RidePose(Transform tr, Vector3 basePos, Quaternion baseRot, float t, out Vector3 np, out Quaternion nr)
        {
            var mid = basePos + (rockMid.TryGetValue(tr, out var mo) ? baseRot * mo : Vector3.zero);
            // rides the drawn waves: rises with the surface under its middle and leans with the slope there
            float hc = SurfaceRise(mid.x, mid.z, t);
            float sx = (WaveHeight(mid.x + .7f, mid.z, t) - WaveHeight(mid.x - .7f, mid.z, t)) / 1.4f;
            float sz = (WaveHeight(mid.x, mid.z + .7f, t) - WaveHeight(mid.x, mid.z - .7f, t)) / 1.4f;
            var rl = Quaternion.Euler(Mathf.Atan(sz) * Mathf.Rad2Deg * .35f, 0, -Mathf.Atan(sx) * Mathf.Rad2Deg * .35f);   // a gentle lean: hands on it stay on it
            np = mid + rl * (basePos - mid) + Vector3.up * hc; nr = rl * baseRot;   // bobs and tilts round its middle
        }
        // [reach prop] a point given in a build's OWN frame (blueprint part coordinates) -> where it is in the world at time t.
        // Characters are posed BEFORE the world's Tick of the same frame, so a riding prop's pose is worked out here for t (the
        // transform still holds the last frame): a hand aimed at this point sits on the prop on every frame, also after a seek.
        readonly Dictionary<string, Transform> propById = new Dictionary<string, Transform>();
        public bool PropPoint(string id, Vector3 local, float t, out Vector3 world)
        {
            world = local; var s = Info; if (s == null || s.root == null || string.IsNullOrEmpty(id)) return false;
            if (!rockReady) RockSetup();
            if (!propById.TryGetValue(id, out var tr) || tr == null) { tr = FindDeep(s.root, "PROP_" + id.ToLowerInvariant()); propById[id] = tr; }
            if (tr == null) return false;
            Vector3 bp = tr.position; Quaternion br = tr.rotation;
            if (MovedPose(tr, t, out var mvP, out var mvR)) { bp = mvP; br = mvR; }   // [reach prop exact] a move_prop at time t, not last frame
            if (rockSea != null && rockMid.ContainsKey(tr))
            {
                if (rockLast.TryGetValue(tr, out var st) && st.has && (tr.position - st.expP).sqrMagnitude < 1e-8f) { bp = st.basePos; br = st.baseRot; }
                RidePose(tr, bp, br, t, out bp, out br);
            }
            world = bp + br * Vector3.Scale(local, tr.lossyScale);
            return true;
        }
        /// <summary>[swim] true where this world's sea rocks (water.rock) and p is not on the ship's deck</summary>
        public bool Rides(Vector3 p) { if (!rockReady) RockSetup(); return rockSea != null && !(hasShip && shipRect.Contains(new Vector2(p.x, p.z))); }
        /// <summary>[swim] true when a body's root is under this world's water surface (and not on a ship's deck): it is swimming</summary>
        public bool InWater(Vector3 p)
        {
            if (!rockReady) RockSetup(); var s = Info; if (s == null || s.water == null) return false;
            if (hasShip && shipRect.Contains(new Vector2(p.x, p.z))) return false;
            return p.y < s.water.position.y - .3f;
        }
        /// <summary>[swim depth] the REST level of this world's sea (never the water transform: it bobs and holds the last frame's bob);
        /// false without water or on a ship's deck</summary>
        public bool RestSea(Vector3 p, out float rest)
        {
            rest = 0f; if (!rockReady) RockSetup(); var s = Info; if (s == null || s.water == null) return false;
            if (hasShip && shipRect.Contains(new Vector2(p.x, p.z))) return false;
            rest = rockSea != null ? rockSeaPos.y : s.water.position.y; return true;
        }
        /// <summary>[swim] the same test for a root that already rides the swell at time t: measured against the surface at that moment</summary>
        public bool InWater(Vector3 p, float t)
        {
            if (!rockReady) RockSetup(); var s = Info; if (s == null || s.water == null) return false;
            if (hasShip && shipRect.Contains(new Vector2(p.x, p.z))) return false;
            if (rockSea == null) return p.y < s.water.position.y - .3f;
            return p.y - SurfaceRise(p.x, p.z, t) < rockSeaPos.y - .2f;
        }
        /// <summary>[reach prop] debug: a build's transform now (position, rotation, middle of its drawn parts)</summary>
        public bool PropInfo(string id, out Vector3 pos, out Vector3 euler, out Vector3 mid)
        {
            pos = euler = mid = Vector3.zero; var s = Info; if (s == null || s.root == null) return false;
            var tr = FindDeep(s.root, "PROP_" + (id ?? "").ToLowerInvariant()); if (tr == null) return false;
            pos = tr.position; euler = tr.rotation.eulerAngles; mid = pos;
            var rs = tr.GetComponentsInChildren<Renderer>(true);
            if (rs.Length > 0) { var b = rs[0].bounds; for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds); mid = b.center; }
            return true;
        }
        readonly Dictionary<Transform, Vector3> rockMid = new Dictionary<Transform, Vector3>();
        readonly Dictionary<Transform, (Vector3 basePos, Quaternion baseRot, Vector3 expP, bool has)> rockLast = new Dictionary<Transform, (Vector3, Quaternion, Vector3, bool)>();
        /// <summary>[ride sea] how far the rocking sea moves a point at time t (zero without water.rock). For swimmers ("ride_sea").</summary>
        public Vector3 SeaOffset(Vector3 p, float t)
        {
            if (!rockReady) RockSetup();
            if (rockSea == null) return Vector3.zero;
            if (hasShip && shipRect.Contains(new Vector2(p.x, p.z))) return Vector3.zero;   // on a ship's deck: the deck holds you, the sea doesn't
            // a swimmer holding on to a float rises and falls WITH it (the same wave under the float's middle), so the hands
            // stay on the wood; anyone else rides the wave under their own feet
            float best = 2.2f * 2.2f; Vector3? anchor = null;
            foreach (var (tr, p0, r0) in rockWith)
            {
                if (tr == null) continue;
                // the float's un-rocked pose: what the Tick stored, or (first frame after a load / seek, or a scripted move this frame) where it is now
                bool ours = rockLast.TryGetValue(tr, out var st) && st.has && (tr.position - st.expP).sqrMagnitude < 1e-8f;
                Vector3 fb = ours ? st.basePos : tr.position; Quaternion fr = ours ? st.baseRot : tr.rotation;
                var mid = fb + (rockMid.TryGetValue(tr, out var mo) ? fr * mo : Vector3.zero);
                float dx = mid.x - p.x, dz = mid.z - p.z, d2 = dx * dx + dz * dz;
                if (d2 < best) { best = d2; anchor = mid; }
            }
            var a = anchor ?? p;
            return Vector3.up * SurfaceRise(a.x, a.z, t);   // on the waves the camera sees
        }
        SbLife life; Summary lifeFor; Color skyZ, skyH, skyCl, skyCd; bool flashOn, movingColsOff;
        static int CamColsOff(Transform tr)
        {
            if (tr == null) return 0; int n = 0;
            foreach (var c in tr.GetComponentsInChildren<MeshCollider>(true)) if (c.gameObject.layer == CamLayer) { c.enabled = false; n++; }
            return n;
        }
        // lightning lights the clouds and the air, not only the things: sky + ambient follow the flash, then go back
        void LifeTick(float t)
        {
            if (life == null) return;
            life.Tick(t);
            float f = life.FlashNow;
            if (f > .003f || flashOn)
            {
                var c = new Color(.5f, .58f, .8f) * (f * life.FlashSky);
                sky.zenith = skyZ + c * .35f; sky.horizon = skyH + c * .6f; sky.cloudLit = skyCl + c * .9f; sky.cloudDark = skyCd + c * .25f; WorldKit.SetSkyGlobals(sky);
                RenderSettings.ambientSkyColor = ambSky + c * .5f; RenderSettings.ambientEquatorColor = ambEq + c * .35f;
                flashOn = f > .003f;
            }
        }

        // ---------------------------------------------------------------- the world
        string modelKey;
        protected override string SandboxKey() { modelKey = ModelKey(); return modelKey; }
        protected override GlbModel SandboxBuild(string key) => BuildModel(key);
        protected override bool HasLife => false;

        protected override void BuildSet()
        {
            base.BuildSet();
            summaries.TryGetValue(modelKey ?? "", out var s); Info = s; rockReady = false;
            if (s == null) return;
            walk = s.walk;
            // a clear sun: the village light x "sun" (world option, default 1.3) so sunlit and shaded sides read apart
            if (key != null && !IsNight(Options != null ? Options.S("time", RawTime) : RawTime)) key.intensity *= Options != null ? Options.F("sun", 1.3f) : 1.3f;
            // [sandbox light] the blueprint's own light: light {ambient x, ambient_color, key x, key_color, key_dir [x,y,z] (TO the light),
            // zenith, horizon, ground "#rrggbb", stars, haze, fog [start, end], fog_color}. Applied on top of the time of day.
            var lt = bp != null ? bp.O("light") : null;
            if (lt != null)
            {
                float amb = lt.F("ambient", 1f); ambSky *= amb; ambEq *= amb; ambGround *= amb;
                if (lt.Has("ambient_color")) { var c = SbMats.Hex(lt.S("ambient_color", null), ambSky) * amb; ambSky = c; ambEq = c * .8f; ambGround = c * .4f; }
                if (key != null)
                {
                    key.intensity *= lt.F("key", 1f);
                    if (lt.Has("key_color")) key.color = SbMats.Hex(lt.S("key_color", null), key.color);
                    if (lt.Has("key_dir")) { var kd = SbBuild.V3(lt.Get("key_dir"), Vector3.up); if (kd.sqrMagnitude > 1e-4f) { key.transform.rotation = Quaternion.LookRotation(-kd.normalized); sky.sunDir = kd.normalized; } }
                }
                if (lt.Has("zenith")) sky.zenith = SbMats.Hex(lt.S("zenith", null), sky.zenith);
                if (lt.Has("horizon")) sky.horizon = SbMats.Hex(lt.S("horizon", null), sky.horizon);
                if (lt.Has("ground")) sky.ground = SbMats.Hex(lt.S("ground", null), sky.ground);
                if (lt.Has("stars")) sky.stars = lt.F("stars", sky.stars);
                if (lt.Has("haze")) sky.haze = lt.F("haze", sky.haze);
                if (lt.Has("fog_color")) fogColor = SbMats.Hex(lt.S("fog_color", null), fogColor);
                // moving clouds: clouds {cover 0..1, speed, opacity, color, shade}; a sky moon: moon_size (degrees across; where the key light is)
                var cl = lt.O("clouds"); bool nightNow = IsNight(Options != null ? Options.S("time", RawTime) : RawTime);
                if (cl != null)
                {
                    sky.clouds = new Vector4(Mathf.Clamp01(cl.F("cover", .5f)), cl.F("speed", .012f), Mathf.Clamp01(cl.F("opacity", .9f)), 0);
                    sky.cloudLit = SbMats.Hex(cl.S("color", null), nightNow ? new Color(.13f, .16f, .24f) : Color.Lerp(sky.horizon, Color.white, .5f));
                    sky.cloudDark = SbMats.Hex(cl.S("shade", null), nightNow ? new Color(.02f, .028f, .045f) : Color.Lerp(sky.zenith, sky.horizon, .5f) * .65f);
                }
                if (lt.F("moon_size", 0) > 0)
                {
                    sky.moonDir = sky.sunDir; sky.moonRadius = lt.F("moon_size", 3f) * .5f * Mathf.Deg2Rad;
                    sky.moonLightFrom = Quaternion.Euler(0, -55, 0) * sky.sunDir; sky.moonBright = lt.F("moon_bright", 1.3f);
                }
                var fg = JsonExt.Floats(lt.Get("fog")); if (fg != null && fg.Length >= 2) { fog = true; fogStart = fg[0]; fogEnd = fg[1]; }
            }
            skyZ = sky.zenith; skyH = sky.horizon; skyCl = sky.cloudLit; skyCd = sky.cloudDark; flashOn = false;
            foreach (var kv in s.tops) surfaces[kv.Key] = kv.Value;
            // the opening wide shot: the blueprint's own, or looking at the first area / place from the south-east
            var wd = bp != null ? bp.O("wide") : null;
            Vector3 look = s.places.Count > 0 ? s.places[0].p + Vector3.up * 1.5f : new Vector3(0, s.ter.Height(0, 0) + 1.5f, 0);
            foreach (var a in s.ter.areas) { look = new Vector3(a.at.x, s.ter.Height(a.at.x, a.at.y) + 1.5f, a.at.y); break; }
            wideLook = wd != null ? SbBuild.V3(wd.Get("look"), look) : look;
            wideCam = wd != null ? SbBuild.V3(wd.Get("pos"), look + new Vector3(14, 5, 20)) : look + new Vector3(14, 5, 20);
            wideCam.y = Mathf.Max(wideCam.y, s.ter.Height(wideCam.x, wideCam.z) + 1.2f);
        }

        float savedShadow = -1; int savedCascades = -1;
        public override void Activate()
        {
            base.Activate();
            // houses, trees and hills must throw shadows across the whole view (the app default is 12 m, made for rooms)
            var a = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            var sh = bp != null ? bp.O("shadows") : null;
            if (a != null && savedShadow < 0)
            {
                savedShadow = a.shadowDistance; savedCascades = a.shadowCascadeCount;
                a.shadowDistance = sh != null ? sh.F("distance", 95) : 95; a.shadowCascadeCount = 4;
            }
            // [open sea] the app camera draws 400 m (made for rooms and villages): an open sea was cut off in a straight line
            // there. While a sandbox world with water is shown the cameras draw as far as the sea reaches (put back on WorldOff).
            var wd = bp != null ? bp.O("water") : null;
            if (wd != null && savedFar.Count == 0)
            {
                float far = Mathf.Clamp(wd.F("size", 900f) * .5f + 200f, 400f, 6200f);
                foreach (var c in Camera.allCameras)
                    if (c != null && c.farClipPlane >= 300f && c.farClipPlane < far) { savedFar.Add((c, c.farClipPlane)); c.farClipPlane = far; }
            }
        }
        readonly System.Collections.Generic.List<(Camera cam, float far)> savedFar = new System.Collections.Generic.List<(Camera, float)>();
        protected override void WorldOff()
        {
            var a = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (a != null && savedShadow >= 0) { a.shadowDistance = savedShadow; a.shadowCascadeCount = savedCascades; savedShadow = -1; }
            foreach (var (cam, far) in savedFar) if (cam != null) cam.farClipPlane = far;
            savedFar.Clear();
        }

        // ---------------------------------------------------------------- /sandbox (read-only questions about the built world)
        public static new SandboxWorld Of(PolyWorld w) => w as SandboxWorld ?? (w as SceneWorld)?.Current as SandboxWorld;

        public const string Help =
@"SANDBOX BLUEPRINT (world preset ""sandbox""). Script: ""world"": {""preset"": ""sandbox"", ""file"": ""<name>.json"", ""time"": ""dawn|day|afternoon|sunset|night"", ""sun"": 1.3}
The file lives in Assets/StreamingAssets/Worlds. Saving it + loading the script again rebuilds the world. Metres, Y up, [x, z] on the ground.
VARIANT: ""extends"": ""<file>"" = everything from that blueprint, then this file's top-level keys replace the base's (one place calm / storm / dawn: only water, light, life differ).
TOP KEYS: name, seed, size [x, z] (land in metres, centred on 0,0), terrain, ground, areas, paths, buildings, props, places, trees, rocks, grass, wide, shadows, door_paths, water.
terrain: {base, roll (m of gentle up/down), roll_size (m), rim (height of the far hills), rock_slope, features: [
   {type: hill|ridge|valley|pond|flat, at [x,z], to [x,z] (ridge), radius, height | depth, width (ridge), blend (flat)}]}
ground: {base ""grass"", road ""dirt"", steep ""rock"", paved ""cobble"", base_tint ""#rrggbb"", road_tint, steep_tint, paved_tint,
         depth (m: the drawn surface lies this far above the walk ground = deep snow / loose sand, feet sink in; 0.06-0.1)}   a snow land: base ""snow"", road ""snow""
areas:  [{name, shape circle|rect, at, r | size [w,d], yaw, mat cobble|paving|dirt|grass, flat true, blend, edge (m of wobble; 0.2 = straight city edge)}]   a named area is also a place
paths:  [{name, points [[x,z],...], width, mat dirt|cobble, smooth true, level true}]   roads cut level into slopes
buildings: [
   {type ""house"", id, at [x,z], yaw, size [w along the ridge, d], floors 1-3, style timber|stone|plank|plaster|brick, wall_h, plinth, jetty,
    roof ""thatch""|""shingles""|""roof_tile"" or {mat, pitch, overhang, tint, curve (hollow slope, Old China roofs)}, gable_overhang, places false (no automatic places),
    door {side front|back|left|right, pos 0..1, w, h} | false,
    windows {front n, back n, left n, right n} | n | false, shutters, chimney, chimney_side, lantern, lit (share of windows lit at night),
    walls / upper / frame / base / woodwork / floor = material}
       -> places <id> (4 m in front of the door), <id>_door, <id>_inside; door name <id> for {""do"":""door"",""name"":""<id>"",""open"":true}
   {type ""build"", id, at, yaw, y (absolute height; else on the ground), pad [w,d] (level the ground), place [x,y,z], parts: [ ...local x right, y up, z front... ]}
       -> every build / prop is PROP_<id>: move it {""do"":""prop"",""name"":""<id>"",""by"":[0,1,0]}, hold a copy ""item"":""prop:<id>"" (hand props: build them hidden, y -3)
   {type ""room"", id, at, yaw, size [w,d] INSIDE, h, walls, floor, ceiling, beams, dado + dado_h, roof true, door_mat,
    openings [{side, x | z (room coordinate of its middle), type door|window|gap, w, h, y}], parts: [...]}   a closed interior set: the camera stays inside it
       (use cam_opts ""inside"": true); light it with lantern / torch / candle parts (""lit"": true = always on)]
parts:  {part wall, from [x,z], to [x,z], y, h, t, mat, flip, frame, openings [{type door|window|gap, at (m along), w, h, y, shutters}]}
        {part box, at [x,y,z] | [x,z], size [w,h,d], rot [x,y,z], mat}     {part beam, from [x,y,z], to, w, h, mat, sag | bend [x,y,z]}
        {part pole|log|rope, from/to or points [[x,y,z],...], r, sag, taper, mat}   {part roof, kind gable|shed, rect [x0,z0,x1,z1], y, pitch, overhang, mat}
        {part floor, rect, y, t, mat}   {part stairs, from, to, w, steps, mat}   {part cloth, corners [4 x [x,y,z]], sag, mat ""cloth#a33a2a""}
        {part cylinder, at, r, r_top, h, mat}   {part railing, from, to, h, mat, solid}   {part place, name, at [x,y,z], yaw}   {part seat, name, at, yaw, seat_y (seat top + 0.07)}
        {part lantern, at, r, lit true|false|""night"", color, cord, watts, range}   {part torch, at, lit}   {part candle, at, h, lit, light}   {part lamp, at, color, watts, range, flicker, always}
        {part blocker, from [x,y,z], to [x,y,z], t (depth) | at [x,y,z], r}   invisible obstacle for walking: the walls and furniture of a glb model (a doorway = a gap between two)
        box / floor / stairs take ""walk"": true = feet stand on top of it (raised floors, platforms, stairs); box / cylinder / wall take ""solid"": true = people walk round it
props:  [{type, at [x,z], yaw, scale, id, ...}]  types: well barrel crate cart lantern_post bench table haystack gravestone stall log_pile rock sign campfire
        {type fence, kind post_rail|picket|stone, points [[x,z],...], h, closed}     {type glb, file ""x.glb"" (StreamingAssets/Worlds), at, yaw, scale}
places: [{name, at [x,z], yaw}]   (places must not be named like a cast id)
water:  {level (world y of the still surface; land below it is under water), at [x,z], size (m across, default 900), waves (0..3), swell (long storm swell 0..3),
         foam, clarity (m you see into it: 1.4 harbour, 6 clear reef), floor (bed height past the land), deep / shallow ""#rrggbb"",
         rock {roll deg, pitch deg, bob m, period s, with [prop ids], ship [x0,z0,x1,z1] (the deck: a camera outside it rides the sea, so the SHIP is seen rocking)}}   open sea, lagoon, flooded land. rock = the SEA tilts / bobs round the
         water centre (a ship there seems to rock; the people on it never move); ""with"" boats ride the sea
trees:  [{type fir|oak|dead|bush, at [x,z], height, snow true (firs: pads of snow on every bough)}   one tree
         {type [fir, oak], count N | density (per 100 m2), rect [x0,z0,x1,z1] | circle [x,z,r] | ring [x,z,r0,r1] | (whole land + beyond m),
          height [min,max], min_dist, keep_road, keep_house, keep_place (default 11: trees block shots), max_slope, clump 0..1, clump_size}]
rocks:  {count, r [min,max], tint}
grass:  {on, density (tufts per m2, default 1.5), height [min,max], flowers 0..1, clear_places (m), wind, tint, core (m radius of full density)}
        rules built in: no grass on roads / paving / rock / under houses; short + thin at road edges and places; tall weeds along walls and
        round props; sparse under trees; flowers, seeding grass and dry grass in patches.
wide:   {pos [x,y,z], look [x,y,z]}   shadows: {distance}
light:  {ambient (x), ambient_color, key (x the sun / moon), key_color, key_dir [x,y,z] (TO the light), zenith, horizon, ground ""#rrggbb"", stars 0..2, haze,
         fog [start, end], fog_color, clouds {cover 0..1, speed, opacity, color, shade} (moving clouds; cover 1 = a closed storm sky),
         moon_size (degrees: a moon in the sky where the key light is), moon_bright}   the world's own light on top of the time of day (a readable night, a storm sky without stars, a pink dawn)
ambience: ""sea"" (open water: slow swell + soft wind; the default when the world has water) | ""beach"" (surf) | ""storm"" (swell + rain + gusts + far thunder) | ""none""   the quiet sound bed, made in code
life:   things that move, all from the script time (same in preview, seek and export):
        sky {low, high ""#rrggbb"", radius, speed} (a slow cloud dome: hides the stars at night, greys the day)
        rain {amount 0..3, rect [x0,z0,x1,z1] (straight edges; default the whole land), height, floor, wind [x,z], speed, color, alpha}
        snow {amount 0..3, rect, height, floor, wind [x,z] (m/s drift), speed (m/s fall, 1.3), size, color, alpha, exclude [[x0,z0,x1,z1, top y], ...] (roofs: no flake falls through them)}
        fire {at [x,y,z] (world: where the logs lie), w, h, power, speed, sheets} or a list of them: procedural flames (hearth, campfire); add a flickering lamp part and rising motes for the sparks
        footprints {last (s until a print is filled in again, 16), size, color, lift (m above the walk ground: ground.depth + 0.012), max, skip [[x0,z0,x1,z1], ...] (no prints there)}
              every visible character leaves a print where a foot comes down on the land (not on floors 0.3 m+ above it); console: [sandbox] footprints: N pressed
        lightning {every s | times [s,...] (script times), power, sky (dome flash), bolts true}
        birds {count, at [x,z], r, height [lo,hi], speed, size, color}
        motes {count, rect | at + r, y [lo,hi] (absolute), color, size, rise, glow} or a list of them (reef glow, embers, fireflies, dust)
        sway [{id (a build / prop id), deg, period, axis x|y|z, bob}] (nets, flags, hanging things, boats on calm water; not for water.rock ""with"" props)
MATERIALS (""kind"" or ""kind#rrggbb"" or {mat, tint, tile, bump, smooth, glow}): plaster timber wood planks stone cobble brick paving thatch shingles roof_tile dirt grass sand snow rock bark
        iron gold lacquer (red unless tinted) paper cloth rope glass
ASK THE APP: /sandbox (summary + warnings), /sandbox?map=1 (top view in text), /sandbox?probe=x,z (height, what is there), /sandbox?places=1, /sandbox?tex=<kind> (texture as PNG)";

        static Dictionary<string, object> Err(string e) => new Dictionary<string, object> { { "error", e } };
        static double D(float f, int dec = 2) => System.Math.Round(f, dec);

        public static object Link(PolyWorld world, Dictionary<string, string> q)
        {
            if (q != null && q.ContainsKey("help")) return new Dictionary<string, object> { { "help", Help } };
            if (q != null && q.TryGetValue("tex", out var tex))
            {
                if (!SbTex.Has(tex)) return Err("unknown texture kind \"" + tex + "\" (kinds: " + string.Join(" ", SbTex.Kinds) + ")");
                string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Claude outputs", "_scratch")); Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, "sandbox_tex_" + tex + ".png");
                string err = SbTex.DumpPng(tex, file);
                return err != null ? Err(err) : new Dictionary<string, object> { { "saved", file } };
            }
            var w = Of(world);
            if (w == null || w.Info == null) return Err("the loaded world is not a sandbox world (world preset \"sandbox\"). /sandbox?help=1 lists the blueprint keys.");
            var s = w.Info; var ter = s.ter;
            if (q != null && q.TryGetValue("probe", out var pr))
            {
                var parts = pr.Split(','); if (parts.Length < 2 || !float.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float x) || !float.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float z)) return Err("probe=x,z");
                string on = ter.PadSd(x, z) < 0 ? "house" : ter.Paved(x, z) > .5f ? "paved" : ter.Path(x, z) > .5f ? "road" : ter.Rock(x, z) > .5f ? "rock" : "grass";
                string np = null; float nd = 1e9f; foreach (var p in s.places) { float dd = new Vector2(p.p.x - x, p.p.z - z).magnitude; if (dd < nd) { nd = dd; np = p.name; } }
                float td = 1e9f; foreach (var t in s.trees) td = Mathf.Min(td, (t.p - new Vector2(x, z)).magnitude);
                return new Dictionary<string, object> { { "x", D(x) }, { "z", D(z) }, { "y", D(ter.Height(x, z)) }, { "slope", D(ter.Slope(x, z)) }, { "on", on }, { "house_wall_m", D(ter.PadSd(x, z)) },
                    { "nearest_place", np }, { "place_m", D(nd) }, { "nearest_tree_m", D(td) }, { "inside_walk_area", s.walk.Contains(new Vector2(x, z)) } };
            }
            if (q != null && q.ContainsKey("map"))
            {
                int cols = 96; if (q.TryGetValue("cols", out var cs)) int.TryParse(cs, out cols); cols = Mathf.Clamp(cols, 30, 160);
                return new Dictionary<string, object> { { "map", Map(s, cols) } };
            }
            var places = new List<object>();
            foreach (var p in s.places) places.Add(p.name + " [" + D(p.p.x, 1) + ", " + D(p.p.z, 1) + "] y " + D(p.p.y, 1) + " yaw " + D(p.yaw, 0));
            if (q != null && q.ContainsKey("places")) return new Dictionary<string, object> { { "places", places } };
            var built = new List<object>(); var counts = new Dictionary<string, int>();
            foreach (var b in s.built)
            {
                string type = b.S("type", "?"); var at = JsonExt.Floats(b.Get("at")); var bs = JsonExt.Floats(b.Get("size"));
                string where = at != null && at.Length >= 2 ? " [" + D(at[0], 1) + ", " + D(at[1], 1) + "]" : "";
                // one line per thing (a long blueprint stays readable); hand props hidden under the land are only counted
                if (type == "house") built.Add("house " + b.S("id", "?") + where + " yaw " + D(b.F("yaw", 0), 0) + (bs != null && bs.Length >= 2 ? " " + D(bs[0], 1) + " x " + D(bs[1], 1) : "") + " floors " + b.I("floors", 1) + " ground y " + D(b.F("y", 0), 1) + " roof top y " + D(b.F("ridge_top", 0), 1));
                else if (type == "room") built.Add("room " + b.S("id", "?") + where + " (" + b.I("parts", 0) + " parts)");
                else if (type == "build" && b.F("y", 0) > -1f) built.Add("build " + b.S("id", "?") + where + " (" + b.I("parts", 0) + " parts)");
                else if (type == "well" || type == "stall") built.Add(type + " " + b.S("id", "?") + where);
                else if (type == "trees") built.Add(b.I("count", 0) + " trees " + b.S("kind", ""));
                else if (type == "rocks") built.Add(b.I("count", 0) + " scattered rocks");
                else if (type == "fence") built.Add("fence " + b.S("kind", "") + " " + b.S("id", ""));
                else counts[type == "build" ? "hidden build (hand prop)" : type] = counts.TryGetValue(type == "build" ? "hidden build (hand prop)" : type, out var c) ? c + 1 : 1;
            }
            var small = new List<object>(); foreach (var kv in counts) small.Add(kv.Value + " x " + kv.Key);
            return new Dictionary<string, object>
            {
                { "blueprint", s.name }, { "size", new List<object> { D(s.sizeX), D(s.sizeZ) } }, { "ground_y", new List<object> { D(s.minY), D(s.maxY) } },
                { "walk_area", new List<object> { D(s.walk.xMin), D(s.walk.yMin), D(s.walk.xMax), D(s.walk.yMax) } },
                { "built", built }, { "small_props", small }, { "places_count", s.places.Count }, { "places", s.places.Count <= 40 ? (object)places : "ask /sandbox?places=1" },
                { "triangles", s.tris }, { "grass_tufts", s.tufts }, { "lamps", s.lamps }, { "blockers", s.blockers }, { "build_seconds", D(s.seconds, 1) },
                { "warnings", new List<object>(s.warnings) }, { "more", "/sandbox?map=1  /sandbox?probe=x,z  /sandbox?places=1  /sandbox?help=1" }
            };
        }

        /// <summary>The land seen from above as text: # house, o paved, = road, T tree, t bush, ^ rock / steep, digits = height
        /// band, letters = buildings (legend under the map). North (+z) is up, east (+x) right.</summary>
        static string Map(Summary s, int cols)
        {
            var ter = s.ter; float step = s.sizeX / cols; int rows = Mathf.Max(8, Mathf.RoundToInt(s.sizeZ / (step * 2f)));
            var grid = new char[rows][]; float band = Mathf.Max(1f, (s.maxY - s.minY) / 9f);
            for (int j = 0; j < rows; j++)
            {
                grid[j] = new char[cols];
                for (int i = 0; i < cols; i++)
                {
                    float x = ter.x0 + (i + .5f) * step, z = ter.z0 + ter.sizeZ - (j + .5f) * (ter.sizeZ / rows); char c;
                    if (ter.PadSd(x, z) < 0) c = '#';
                    else if (ter.Paved(x, z) > .5f) c = 'o';
                    else if (ter.Path(x, z) > .5f) c = '=';
                    else if (ter.Rock(x, z) > .5f) c = '^';
                    else { int b = Mathf.Clamp(Mathf.FloorToInt((ter.Height(x, z) - s.minY) / band), 0, 9); c = b == 0 ? '.' : (char)('0' + b); }
                    grid[j][i] = c;
                }
            }
            void Put(float x, float z, char c, bool force)
            {
                int i = Mathf.FloorToInt((x - ter.x0) / step), j = Mathf.FloorToInt((ter.z0 + ter.sizeZ - z) / (ter.sizeZ / rows));
                if (i < 0 || j < 0 || i >= cols || j >= rows) return;
                if (force || grid[j][i] == '.' || char.IsDigit(grid[j][i])) grid[j][i] = c;
            }
            foreach (var t in s.trees) Put(t.p.x, t.p.y, t.type == "bush" ? 't' : 'T', false);
            var sb = new System.Text.StringBuilder(); var legend = new System.Text.StringBuilder(); int li = 0;
            foreach (var b in s.built)
            {
                string type = b.S("type", ""); if (type != "house" && type != "build" && type != "well" && type != "stall") continue;
                var at = JsonExt.Floats(b.Get("at")); if (at == null || li >= 26) continue;
                char c = (char)('A' + li++); Put(at[0], at[1], c, true);
                legend.Append(c).Append(" = ").Append(b.S("id", type)).Append(" [").Append(D(at[0], 0)).Append(", ").Append(D(at[1], 0)).Append("]  ");
            }
            sb.Append("x ").Append(D(ter.x0, 0)).Append(" .. ").Append(D(ter.x0 + ter.sizeX, 0)).Append(" (left to right), z ").Append(D(ter.z0 + ter.sizeZ, 0)).Append(" (top) .. ").Append(D(ter.z0, 0)).Append(" (bottom); one character = ")
              .Append(D(step, 1)).Append(" m wide, ").Append(D(ter.sizeZ / rows, 1)).Append(" m tall\n");
            for (int j = 0; j < rows; j++) sb.Append(grid[j]).Append('\n');
            sb.Append("# house  o paved  = road  T tree  t bush  ^ rock  . low ground  1-9 higher ground (").Append(D(band, 1)).Append(" m per step from y ").Append(D(s.minY, 1)).Append(")\n").Append(legend);
            return sb.ToString();
        }
    }
}
