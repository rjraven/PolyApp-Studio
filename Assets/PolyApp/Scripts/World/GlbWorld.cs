// [glb world] A world made in Blender and exported as a .glb (StreamingAssets/Worlds): the Vault 7 bunker and its burning city,
// both moved over from Pixel Studio. Same Blender naming rules as there:
//   LM_<name> = landmark (extras "seat", "seat_y" = seat), COL_ / COLC_ = invisible walk blockers, ANIM_<name> = moving part,
//   KHR_lights_punctual lamps (LP_ / LS_; extras "flicker").
// Stacked floors: positions keep their height, so a character is on the floor her y says (Director walks keep it). Walks go
// round the blockers (A* on a 20 cm grid per floor, see Route). Lamps: Blender has more of them than URP lights one object with,
// so the nearest lamps on the camera's floor are switched on each frame (PoolLamps).
// The loaded model is kept for the session (a 91 MB file takes a while) and handed to whichever world shows it.
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public class GlbWorld : HistWorld
    {
        // ---------------------------------------------------------------- presets
        public static string NormPreset(string p)
        {
            switch (p)
            {
                case "vault7": case "vault": case "vault_7": case "bunker": return "vault7";
                case "vault7_city": case "city": case "vault7_city3": case "ruined_city": return "vault7_city";
                case "ashen_village": case "ashen": case "village": case "medieval_village": return "ashen_village"; // [village]
                case "sandbox": case "sandbox_world": case "builder": case "blueprint": return "sandbox"; // [sandbox] built from a JSON blueprint (Scripts/Sandbox)
            }
            return null;
        }

        class Lamp { public Light l; public float baseI, flicker, seed; public Color baseC; }
        public class Node { public Transform t; public Vector3 pos; public Quaternion rot; public float spinDir = 1f; public readonly List<Move> moves = new List<Move>(); }
        public class Move { public float t0, dur; public Vector3 off0, off1, rot0, rot1; public string owner; public int ease; }
        /// <summary>One elevator (car + landing doors per floor).</summary>
        public class Lift { public string key; public Node car; public float restY; public int restFloor; public readonly Dictionary<int, Node[]> doors = new Dictionary<int, Node[]>(); public readonly Dictionary<int, Vector3> landings = new Dictionary<int, Vector3>(); }

        class Info
        {
            public GlbModel model; public float[] floors;
            public readonly Dictionary<string, (Vector3 p, float yaw)> marks = new Dictionary<string, (Vector3, float)>();
            public readonly Dictionary<string, (Vector3 hip, float yaw, Vector3 stand)> seats = new Dictionary<string, (Vector3, float, Vector3)>();
            public readonly List<Bounds> blocks = new List<Bounds>(); public int baseBlocks = -1; // [props] blocks past baseBlocks were added by moved props
            public readonly Dictionary<string, Node> nodes = new Dictionary<string, Node>();
            public readonly Dictionary<string, (float slide, Vector3 pos)> doors = new Dictionary<string, (float, Vector3)>(); // [doors]
            public readonly Dictionary<string, Vector3> doorAxis = new Dictionary<string, Vector3>();   // default Unity -z
            public readonly Dictionary<string, float> doorHinge = new Dictionary<string, float>();     // open yaw (deg) for hinged doors
            public readonly List<(Node n, string kind, float phase)> loops = new List<(Node, string, float)>();
            public readonly List<Lamp> lamps = new List<Lamp>();
            public readonly List<Lift> lifts = new List<Lift>();
            public readonly Dictionary<int, Nav> nav = new Dictionary<int, Nav>();
            // [outside] the hillside joined behind the vault (nodes with extras "surf"): what the camera can see + the ground height
            public readonly List<Renderer> surf = new List<Renderer>(), inner = new List<Renderer>();
            public readonly List<Material> day = new List<Material>(); // lit-looking from inside the tunnel, where the sun is off
            public float[] ground; public int gw, gh; public const float GX0 = -70, GZ0 = -80, GC = .5f;
            // [front walls] each room's front wall (FRONT_<space>) + what hangs on it (FRONTP_<space>_*): drawn only while the
            // camera is inside that room, otherwise shadows only (cutaway shots look as before)
            public readonly Dictionary<string, Bounds> frontBox = new Dictionary<string, Bounds>();
            public readonly Dictionary<string, List<Renderer>> front = new Dictionary<string, List<Renderer>>();
            public bool villageCols; // [village] ground colliders added
        }
        static readonly Dictionary<string, Info> cache = new Dictionary<string, Info>();

        Info I; string file; bool isVault, isVillage;
        readonly List<Node> moving = new List<Node>();
        float lightScale = 1f; int poolSize = 8;
        readonly List<(float d, Lamp l)> poolList = new List<(float, Lamp)>();

        public static GlbWorld Of(PolyWorld w) => w as GlbWorld ?? (w as SceneWorld)?.Current as GlbWorld;

        // [sandbox] hooks for SandboxWorld (Scripts/Sandbox): a model built in code takes the place of the loaded .glb
        protected virtual string SandboxKey() => null;
        protected virtual GlbModel SandboxBuild(string key) => null;
        protected virtual void WorldOff() { }
        /// <summary>[sandbox] Built models no world shows any more are destroyed (each blueprint change builds a new one).</summary>
        static void EvictSandbox(string keep)
        {
            var dead = new List<string>();
            foreach (var kv in cache)
                if (kv.Key.StartsWith("sandbox:") && kv.Key != keep && (kv.Value.model == null || kv.Value.model.root == null || kv.Value.model.root.transform.parent == null)) dead.Add(kv.Key);
            foreach (var k in dead) { SandboxWorld.Dispose(k, cache[k].model); cache.Remove(k); losBuilt.Remove(k); }
        }
        public float[] Floors => I.floors;
        public int FloorIndex(float y) { int b = 0; for (int i = 1; i < I.floors.Length; i++) if (Mathf.Abs(I.floors[i] - y) < Mathf.Abs(I.floors[b] - y)) b = i; return b; }
        public float FloorY(float y) => I.floors[FloorIndex(y)];

        // ---------------------------------------------------------------- build
        protected override void BuildSet()
        {
            isVillage = this is VillageGlbWorld;
            isVault = !(this is CityGlbWorld) && !isVillage;
            string sbKey = SandboxKey();   // [sandbox] not null = the model is BUILT from a blueprint (SandboxWorld), not loaded from a file
            file = sbKey ?? Options.S("file", isVillage ? "ashen_village.glb" : isVault ? "vault7.glb" : "vault7_city3.glb");
            string path = sbKey != null ? "" : System.IO.Path.Combine(PolyPaths.Content, "Worlds", file);
            if (!cache.TryGetValue(file, out I) || I.model == null || I.model.root == null)
            {
                if (sbKey != null) EvictSandbox(sbKey);
                I = cache[file] = LoadInfo(path, isVault, sbKey != null ? SandboxBuild(sbKey) : null);
            }
            walk = isVillage ? new Rect(-170, -125, 340, 250) : new Rect(-100, -115, 210, 175); // [village] includes the interior sets east of the village
            lightScale = Options.F("light_scale", 1.3f);
            poolSize = Mathf.Clamp(Options.I("max_lights", isVillage ? 12 : 8), 1, 16);
            foreach (var kv in I.marks) spots[kv.Key] = kv.Value;
            foreach (var kv in I.seats) { Seat(kv.Key, kv.Value.hip, kv.Value.yaw); spots[kv.Key] = (kv.Value.stand, kv.Value.yaw); }
            if (isVillage) { VillageGroundColliders(); VillageLight(((VillageGlbWorld)this).RawTime); }
            else if (isVault)
            {
                // no sun in a bunker: the same faint cold front light Pixel Studio used, cold ambient, the lamps do the rest
                ambSky = new Color(.34f, .36f, .42f); ambEq = new Color(.24f, .24f, .26f); ambGround = new Color(.13f, .12f, .12f);
                key = DirLight("KeyFront", new Vector3(0, 30, 60), new Color(.62f, .68f, .8f), .35f, true);
                sky = new SkyLook { zenith = new Color(.01f, .012f, .02f), horizon = new Color(.02f, .02f, .025f), ground = new Color(.01f, .01f, .01f), sunDir = new Vector3(0, 1, 0.2f).normalized, sunCos = 1f, sunColor = Color.black, lightCol = Color.white };
                useSky = true;
                wideCam = new Vector3(0, 15.1f, 6f); wideLook = new Vector3(0, 14.7f, -3f);
            }
            else
            {
                // burning city at night: dark sky, orange horizon, smoke haze
                ambSky = new Color(.2f, .21f, .28f); ambEq = new Color(.24f, .17f, .15f); ambGround = new Color(.1f, .08f, .07f);
                key = DirLight("Moon", new Vector3(-.3f, .8f, .45f), new Color(.5f, .58f, .75f), .6f, true);
                sky = new SkyLook { zenith = new Color(.012f, .014f, .03f), horizon = new Color(.2f, .075f, .03f), ground = new Color(.02f, .015f, .012f), sunDir = new Vector3(-.3f, .8f, .45f).normalized, sunCos = 1f, sunColor = Color.black, haze = .6f, lightCol = Color.white };
                useSky = true; fog = true; fogColor = new Color(.1f, .06f, .05f); fogStart = 18; fogEnd = 130;
                wideCam = new Vector3(0, 2.2f, 16f); wideLook = new Vector3(0, 1.4f, 0);
            }
            Attach();
            tickers.Add(Animate);
        }

        void Attach()
        {
            I.model.root.transform.SetParent(transform, false);
            I.model.root.SetActive(true);
        }

        protected override void OnDestroy()
        {
            // the model outlives the world (cache); only what the base class owns is destroyed
            OnDestroyCull();
            if (I != null && I.model != null && I.model.root != null && I.model.root.transform.parent == transform)
            {
                I.model.root.SetActive(false);
                I.model.root.transform.SetParent(null, false);
                DontDestroyOnLoad(I.model.root);
            }
            base.OnDestroy();
        }

        public override void Activate()
        {
            Attach(); ResetAnimRest(); base.Activate(); outK = -1;
            foreach (var L in I.lamps) L.l.intensity = L.baseI * lightScale;
            // the rooms need more than URP's default 4 lamps per object; put back when another world shows
            var a = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
            if (a != null && savedLimit < 0) { savedLimit = a.maxAdditionalLightsCount; a.maxAdditionalLightsCount = 8; }
        }
        int savedLimit = -1;
        void OnDisable()
        {
            WorldOff();   // [sandbox]
            var a = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
            if (a != null && savedLimit >= 0) { a.maxAdditionalLightsCount = savedLimit; savedLimit = -1; }
        }

        /// <summary>[z-fight] "<world>_zfix.json" next to the GLB: {"grow_mm": {"MESH_name": mm}} = each listed mesh grows by that
        /// many millimetres per side (scaled about its own centre), so two meshes never share a visible plane (walls / ceilings
        /// meeting in corners, trims where floors meet, paint bands on walls, rugs on floors). Higher mm = drawn on top; the
        /// list comes from a coplanar-triangle scan of the GLB (rock / terrain are never grown). Missing file = nothing changes.</summary>
        static void ApplyZFix(GlbModel m, string path)
        {
            string zp = System.IO.Path.ChangeExtension(path, null) + "_zfix.json";
            if (!System.IO.File.Exists(zp)) { Debug.Log($"[PolyApp] [z-fight] no {zp}"); return; }
            Dictionary<string, object> grow = null;
            try { grow = (Json.Parse(System.IO.File.ReadAllText(zp)) as Dictionary<string, object>)?.O("grow_mm"); }
            catch (System.Exception e) { Debug.LogWarning($"[PolyApp] [z-fight] {zp}: {e.Message}"); }
            if (grow == null) { Debug.LogWarning($"[PolyApp] [z-fight] {zp}: no grow_mm"); return; }
            int n = 0; var done = new HashSet<Transform>();
            foreach (var r in m.renderers)
            {
                if (r == null || !grow.TryGetValue(r.gameObject.name, out var v)) continue;
                var tr = r.transform; if (!done.Add(tr)) continue;
                var mf = r.GetComponent<MeshFilter>(); if (mf == null || mf.sharedMesh == null) continue;
                float mm = System.Convert.ToSingle(v, System.Globalization.CultureInfo.InvariantCulture) / 1000f;
                Vector3 ls = tr.lossyScale, sz = Vector3.Scale(mf.sharedMesh.bounds.size, new Vector3(Mathf.Abs(ls.x), Mathf.Abs(ls.y), Mathf.Abs(ls.z)));
                Vector3 c0 = r.bounds.center;
                var k = new Vector3(sz.x > 1e-4f ? 1 + 2 * mm / sz.x : 1, sz.y > 1e-4f ? 1 + 2 * mm / sz.y : 1, sz.z > 1e-4f ? 1 + 2 * mm / sz.z : 1);
                tr.localScale = Vector3.Scale(tr.localScale, k);
                tr.position += c0 - r.bounds.center;   // grow about the mesh's own centre
                n++;
            }
            Debug.Log($"[PolyApp] [z-fight] {System.IO.Path.GetFileName(zp)}: {n} meshes grown");
        }

        /// <summary>[console screen 2026-11-08] the control-room console's glass panel came with a baked "planet + charts" picture
        /// (material hologram_glass). It is now a PLAIN softly glowing glass and a named screen, `SCREEN_console`, so a script can
        /// put anything on it later: {"do":"video","file":"x.mp4","screens":"console"} or {"do":"monitors",...,"screens":"console"}.</summary>
        static void PlainConsoleScreens(GlbModel m)
        {
            Material plain = null; int k = 0;
            foreach (var r in m.renderers)
            {
                if (r == null) continue; var ms = r.sharedMaterials; bool hit = false;
                foreach (var mt in ms) if (mt != null && mt.name.StartsWith("hologram_glass")) { hit = true; break; }
                if (!hit) continue;
                if (plain == null)
                {
                    var sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
                    plain = new Material(sh) { name = "PolyConsolePlain" };
                    var c = new Color(.18f, .42f, .55f, .55f);
                    if (plain.HasProperty("_BaseColor")) plain.SetColor("_BaseColor", c); else plain.color = c;
                    plain.SetFloat("_Surface", 1); plain.SetFloat("_Blend", 0);
                    plain.SetOverrideTag("RenderType", "Transparent"); plain.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    plain.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha); plain.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                    plain.SetInt("_ZWrite", 0); plain.renderQueue = 3000;
                }
                var nm = new Material[ms.Length]; for (int i = 0; i < ms.Length; i++) nm[i] = plain;
                r.sharedMaterials = nm; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.gameObject.name = k++ == 0 ? "SCREEN_console" : "SCREEN_console_" + k;
            }
        }

        static Info LoadInfo(string path, bool vault, GlbModel built = null)
        {
            float t0 = Time.realtimeSinceStartup;
            // [L5 2026-11-07] Level 5 (pool, showers, baths, range, energy room) sits 4.5 m under Level 4
            var info = new Info { floors = vault ? new[] { -4.5f, 0f, 4.5f, 9f, 13.5f } : new[] { 0f } };
            var m = info.model = built ?? GlbLoader.LoadWorld(path, null, "GlbWorld_" + System.IO.Path.GetFileNameWithoutExtension(path));
            if (built == null) { ApplyZFix(m, path); PlainConsoleScreens(m); }   // [sandbox] a built model has neither
            foreach (var r in m.renderers)
            {
                string n = r.gameObject.name;
                if (n.StartsWith("COL") || n.StartsWith("WALK_") || n.StartsWith("CAM_"))
                {
                    r.enabled = false; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    if (n.StartsWith("COL")) info.blocks.Add(r.bounds);
                    continue;
                }
                if (m.extras.TryGetValue(n, out var rx) && rx.F("surf", 0) > 0)
                {
                    info.surf.Add(r);
                    if (n.StartsWith("SKY_dome"))
                    {
                        // 420 m out, past the camera's far plane: the overcast sky comes from the skybox (Zones)
                        info.surf.Remove(r); r.enabled = false; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    }
                    else if (!(n.StartsWith("TUNNEL") || n.StartsWith("FLOOR") || n.StartsWith("BLAST") || n.StartsWith("ANIM") || n.StartsWith("HAZ") || n.StartsWith("SIGN")))
                        foreach (var q in r.sharedMaterials) if (q != null && !q.IsKeywordEnabled("_EMISSION") && !info.day.Contains(q)) info.day.Add(q);
                }
                else if (!(n.Contains("outer_tunnel") || n.Contains("tunnel_entry") || n.StartsWith("VAULT_") || n.StartsWith("ANIM_vault"))) info.inner.Add(r); // the way back stays visible from outside
            }
            // [front walls] group FRONT_<space> walls and FRONTP_<space>_* props by space (longest matching space name)
            var fprops = new List<Renderer>();
            foreach (var r in m.renderers)
            {
                if (r == null) continue; string n = r.gameObject.name;
                if (n.StartsWith("FRONT_"))
                {
                    string k = n.Substring(6);
                    if (info.frontBox.TryGetValue(k, out var b)) { b.Encapsulate(r.bounds); info.frontBox[k] = b; } else info.frontBox[k] = r.bounds;
                    if (!info.front.TryGetValue(k, out var l)) info.front[k] = l = new List<Renderer>(); l.Add(r);
                }
                else if (n.StartsWith("FRONTP_")) fprops.Add(r);
            }
            foreach (var r in fprops)
            {
                string n = r.gameObject.name.Substring(7), best = null;
                foreach (var k in info.frontBox.Keys) if (n.StartsWith(k + "_") && (best == null || k.Length > best.Length)) best = k;
                if (best != null) info.front[best].Add(r);
            }
            // no shadows ever (the cold front key light still reaches the room exactly as in the cutaway shots); hidden = disabled
            foreach (var l in info.front.Values) foreach (var r in l) { r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.enabled = false; info.inner.Remove(r); }
            if (info.front.Count > 0) Debug.Log($"[PolyApp] [front walls] {info.front.Count} rooms, {fprops.Count} props");
            foreach (var q in info.day) { q.EnableKeyword("_EMISSION"); q.SetTexture("_EmissionMap", q.GetTexture("_BaseMap")); q.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None; }
            if (info.surf.Count > 0) BuildGround(info, m);
            for (int i = 0; i < m.nodes.Length; i++)
            {
                string n = m.nodeNames[i]; var tr = m.nodes[i];
                // [z-fight] the rock block's front face lies exactly on z = 0, like every floor slab's front edge: the two
                // flickered along each floor edge. 2 cm back = no shared plane (nothing else visible changes).
                if (n == "ROCK_mass" && tr != null) tr.position += Vector3.back * 0.02f;
                if (n.StartsWith("LM_")) AddMark(info, m, n, tr);
                else if (n.StartsWith("ANIM_"))
                {
                    string key = n.Substring(5).ToLowerInvariant();
                    info.nodes[key] = new Node { t = tr, pos = tr.localPosition, rot = tr.localRotation };
                    // [doors] sliding doors from the blend (collection DOORS, extras "slide" = metres along Blender +y = Unity -z)
                    m.extras.TryGetValue(n, out var dx);
                    if (key.StartsWith("door_") && tr != null)
                    {
                        info.doors[key] = (dx != null ? dx.F("slide", 1.8f) : 1.8f, tr.position);
                        // [doors 2026-11-07] back-wall doors slide along Blender +x (= Unity -x); hinged doors swing about the vertical
                        if (dx != null && dx.Get("slide_axis") is string ax && ax == "x") info.doorAxis[key] = new Vector3(-1, 0, 0);
                        if (dx != null && dx.F("hinge", 0) > 0) info.doorHinge[key] = -dx.F("swing_deg", -80f); // Blender yaw +a = Unity yaw -a
                    }
                    // [loops 2026-11-07] parts that move on their own forever (range dummies, generator flywheel)
                    if (dx != null && dx.Get("loop") is string lp && tr != null) { info.nodes[key].spinDir = dx.F("spin_dir", 1f) < 0 ? -1f : 1f; info.loops.Add((info.nodes[key], lp, dx.F("loop_phase", 0))); }
                }
            }
            foreach (var lp in m.lamps)
            {
                var go = new GameObject("Lamp"); go.transform.SetParent(lp.node, false); go.transform.localRotation = Quaternion.Euler(0, 180, 0); // glTF lamps shine along -Z
                var l = go.AddComponent<Light>();
                l.type = lp.type == "spot" ? LightType.Spot : LightType.Point;
                l.color = lp.color; l.shadows = LightShadows.None;
                if (l.type == LightType.Spot) { l.spotAngle = Mathf.Clamp(lp.outer * 2f, 10f, 170f); l.innerSpotAngle = Mathf.Clamp(lp.inner * 2f, 1f, l.spotAngle - 1f); }
                float flick = 0;
                if (m.extras.TryGetValue(lp.node.name, out var ex)) flick = ex.F("flicker", 0);
                l.intensity = Mathf.Clamp(lp.intensity * 6e-4f, 3.5f, 16f); // Blender watts -> URP (the small bedroom lamps get a floor)
                l.range = lp.range > 0 ? lp.range : Mathf.Clamp(Mathf.Sqrt(lp.intensity) * .08f, 9f, 16f);
                l.enabled = false;
                info.lamps.Add(new Lamp { l = l, baseI = l.intensity, flicker = flick, seed = info.lamps.Count * 1.37f, baseC = l.color });
            }
            AddLift(info, "1", "elev"); AddLift(info, "2", "elev2");
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < m.lamps.Count; i += Mathf.Max(1, m.lamps.Count / 14)) { var q = m.lamps[i]; sb.Append($" {q.node.name}:{q.type} i={q.intensity:0.#} c=({q.color.r:0.##},{q.color.g:0.##},{q.color.b:0.##}) r={q.range:0.#} ->{info.lamps[i].l.intensity:0.##}/{info.lamps[i].l.range:0.#};"); }
            Debug.Log("[PolyApp] [glb world] lamps" + sb);
            Debug.Log($"[PolyApp] [glb world] {System.IO.Path.GetFileName(path)}: {m.renderers.Count} renderers, {info.marks.Count} places, {info.seats.Count} seats, {info.blocks.Count} blockers, {info.nodes.Count} moving parts, {info.lamps.Count} lamps, {Time.realtimeSinceStartup - t0:0.0} s");
            return info;
        }

        static void AddMark(Info info, GlbModel m, string n, Transform tr)
        {
            string name = n.Substring(3).ToLowerInvariant();
            var p = tr.position; var f = tr.forward;
            float yaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
            m.extras.TryGetValue(n, out var ex);
            if (ex != null && ex.F("seat", 0) > 0)
            {
                float sy = ex.F("seat_y", .55f);
                bool bed = name.StartsWith("bed");
                // beds stand along x with the open side toward +z: sit on the edge, get up in front of it
                var hip = p + Vector3.up * sy + (bed ? new Vector3(0, -.03f, .28f) : Vector3.zero);
                var fwd = Quaternion.Euler(0, yaw, 0) * Vector3.forward;
                info.seats[name] = (hip, yaw, new Vector3(hip.x, p.y, hip.z) + fwd * (bed ? .62f : .5f));
                return;
            }
            info.marks[name] = (p, yaw);
        }

        static void AddLift(Info info, string key, string prefix)
        {
            if (!info.nodes.TryGetValue(prefix + "_car", out var car)) return;
            var L = new Lift { key = key, car = car, restY = car.pos.y };
            for (int f = 0; f < info.floors.Length; f++)
            {
                int level = info.floors.Length - f; // L1 is the top floor
                string a = prefix + "_door_l" + level + "_a", b = prefix + "_door_l" + level + "_b";
                if (info.nodes.TryGetValue(a, out var da) && info.nodes.TryGetValue(b, out var db)) L.doors[f] = new[] { da, db };
                string lm = (prefix == "elev" ? "elev" : "elev2") + "_l" + level;
                if (info.marks.TryGetValue(lm, out var mk)) L.landings[f] = mk.p;
            }
            for (int f = 0; f < info.floors.Length; f++) if (Mathf.Abs(info.floors[f] - L.restY) < .1f) L.restFloor = f;
            info.lifts.Add(L);
        }

        // ---------------------------------------------------------------- lamps
        /// <summary>Called every evaluated frame: the lamps nearest the camera on its floor are on.</summary>
        public void PoolLamps(Vector3 cam, float headY)
        {
            if (I == null) return;
            Zones(cam);
            poolList.Clear();
            float fy = FloorY(headY - 1.5f);
            foreach (var L in I.lamps)
            {
                var p = L.l.transform.position;
                bool sameFloor = !isVault || (p.y >= fy - .2f && p.y < fy + 4.3f);
                L.l.enabled = false;
                if (sameFloor) poolList.Add(((p - cam).sqrMagnitude, L));
            }
            poolList.Sort((a, b) => a.d.CompareTo(b.d));
            for (int i = 0; i < poolList.Count && i < poolSize; i++) poolList[i].l.l.enabled = true;
        }

        // ---------------------------------------------------------------- [outside] ground, visibility, daylight
        static void BuildGround(Info I, GlbModel m)
        {
            I.gw = Mathf.CeilToInt(200 / Info.GC); I.gh = Mathf.CeilToInt(56 / Info.GC); // x -70..130, z -80..-24
            I.ground = new float[I.gw * I.gh]; for (int i = 0; i < I.ground.Length; i++) I.ground[i] = float.MinValue;
            foreach (var name in new[] { "TERRAIN_ground", "WALK_road" })
            {
                var t = m.Find(name); var mf = t != null ? t.GetComponent<MeshFilter>() : null;
                if (mf == null) continue;
                var v = mf.sharedMesh.vertices; var tri = mf.sharedMesh.triangles; var W = t.localToWorldMatrix;
                for (int i = 0; i < v.Length; i++) v[i] = W.MultiplyPoint3x4(v[i]);
                for (int i = 0; i + 2 < tri.Length; i += 3)
                {
                    Vector3 a = v[tri[i]], b = v[tri[i + 1]], c = v[tri[i + 2]];
                    int x0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.x, b.x, c.x) - Info.GX0) / Info.GC)), x1 = Mathf.Min(I.gw - 1, Mathf.CeilToInt((Mathf.Max(a.x, b.x, c.x) - Info.GX0) / Info.GC));
                    int z0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.z, b.z, c.z) - Info.GZ0) / Info.GC)), z1 = Mathf.Min(I.gh - 1, Mathf.CeilToInt((Mathf.Max(a.z, b.z, c.z) - Info.GZ0) / Info.GC));
                    float d = (b.z - c.z) * (a.x - c.x) + (c.x - b.x) * (a.z - c.z);
                    if (Mathf.Abs(d) < 1e-7f) continue;
                    for (int gz = z0; gz <= z1; gz++)
                        for (int gx = x0; gx <= x1; gx++)
                        {
                            float px = Info.GX0 + gx * Info.GC, pz = Info.GZ0 + gz * Info.GC;
                            float u = ((b.z - c.z) * (px - c.x) + (c.x - b.x) * (pz - c.z)) / d, w = ((c.z - a.z) * (px - c.x) + (a.x - c.x) * (pz - c.z)) / d, s = 1 - u - w;
                            if (u < -.001f || w < -.001f || s < -.001f) continue;
                            int k = gz * I.gw + gx; float y = u * a.y + w * b.y + s * c.y;
                            if (y > I.ground[k]) I.ground[k] = y;
                        }
                }
            }
        }

        float GroundAt(float x, float z)
        {
            float fx = (x - Info.GX0) / Info.GC, fz = (z - Info.GZ0) / Info.GC;
            int ix = Mathf.FloorToInt(fx), iz = Mathf.FloorToInt(fz);
            if (ix < 0 || iz < 0 || ix >= I.gw - 1 || iz >= I.gh - 1) return 13.5f;
            float G(int a, int b) { float h = I.ground[b * I.gw + a]; return h == float.MinValue ? 13.5f : h; }
            float tx = fx - ix, tz = fz - iz;
            return Mathf.Lerp(Mathf.Lerp(G(ix, iz), G(ix + 1, iz), tx), Mathf.Lerp(G(ix, iz + 1), G(ix + 1, iz + 1), tx), tz);
        }

        const float PortalZ = -27.4f;
        bool surfOn = true, innerOn = true; float outK = -1;

        /// <summary>The camera decides what exists: the hillside only behind the vault's front, the vault only until she is out of the
        /// portal (the rock block would stick through the hill), and the light goes from bunker to overcast day inside the tunnel.</summary>
        public void Zones(Vector3 cam)
        {
            FrontWalls(cam);
            Cull(cam);
            if (I == null || !isVault || I.surf.Count == 0) return;
            bool s = cam.z < 0f, n = cam.z > PortalZ - .5f;
            if (s != surfOn) { surfOn = s; foreach (var r in I.surf) r.enabled = s; outK = -1; }
            WorldKit.SetSkyGlobals(s ? new SkyLook { zenith = new Color(.3f, .33f, .38f), horizon = new Color(.5f, .52f, .55f), ground = new Color(.2f, .19f, .17f), sunDir = new Vector3(.5f, .75f, .4f).normalized, sunCos = 1f, sunColor = Color.black, haze = .4f, lightCol = Color.white } : sky);
            if (n != innerOn) { innerOn = n; foreach (var r in I.inner) r.enabled = n; }
            float k = Mathf.Clamp01(Mathf.InverseLerp(PortalZ + 3f, PortalZ - 1f, cam.z));
            if (Mathf.Abs(k - outK) < .001f) return;
            outK = k;
            RenderSettings.ambientSkyColor = Color.Lerp(ambSky, new Color(.62f, .65f, .7f), k);
            RenderSettings.ambientEquatorColor = Color.Lerp(ambEq, new Color(.42f, .42f, .43f), k);
            RenderSettings.ambientGroundColor = Color.Lerp(ambGround, new Color(.2f, .17f, .14f), k);
            RenderSettings.fog = k > .01f;
            if (k > .01f) { RenderSettings.fogMode = FogMode.Linear; RenderSettings.fogColor = new Color(.34f, .36f, .4f); RenderSettings.fogStartDistance = 40; RenderSettings.fogEndDistance = 320; }
            // one shadowed light: it fades out as the bunker light and back in as the sun (the swap is hidden at zero)
            bool day = k > .5f;
            key.transform.rotation = Quaternion.LookRotation(-(day ? new Vector3(30, 45, 20) : new Vector3(0, 30, 60)).normalized);
            key.color = day ? new Color(.85f, .86f, .89f) : new Color(.62f, .68f, .8f);
            key.intensity = day ? (k - .5f) * 2f * 1.2f : (1 - k * 2f) * .35f;
            var glow = Color.white * (.5f * (1 - k));
            foreach (var q in I.day) q.SetColor("_EmissionColor", glow);
            DynamicGI.UpdateEnvironment();
        }

        // ---------------------------------------------------------------- [cull] performance (user 2026-11-06: "heavy and lag")
        List<(Renderer r, Bounds b)> cullList; string cullKey; int cullOff;
        /// <summary>While the camera is inside a room (the same test as the front walls: then the walls hide everything else
        /// anyway), only the meshes of that floor within ~26 m along x and in front of the rock (z > -9.5) are drawn and cast
        /// shadows; every other floor, far room, the hillside and the city side are skipped (Renderer.forceRenderingOff, so the
        /// enabled flags of front walls / outside / COL stay untouched). Outside the rooms (cutaways, tunnel, hillside) = all.
        /// Moving parts (ANIM_*, the elevator cars) are never culled. Re-evaluated only when the floor / 3 m x cell changes.</summary>
        public static bool CullEnabled = true;   // /perf?cull=0 for A/B measurements
        void Cull(Vector3 cam)
        {
            if (!isVault || I == null || I.model == null) return;
            if (!CullEnabled || FeedActive) { if (cullKey != "off") { cullKey = "off"; if (cullList != null) foreach (var c in cullList) c.r.forceRenderingOff = false; } return; }
            if (cullList == null)
            {
                cullList = new List<(Renderer, Bounds)>();
                foreach (var r in I.model.renderers)
                {
                    if (r == null) continue;
                    bool anim = false; for (var p = r.transform; p != null; p = p.parent) if (p.name.StartsWith("ANIM_")) { anim = true; break; }
                    if (!anim) cullList.Add((r, r.bounds));
                }
            }
            float fy = float.NaN;
            if (cam.z < -0.02f && cam.z > -7.3f)
                foreach (var b in I.frontBox.Values)
                    if (cam.x > b.min.x && cam.x < b.max.x && cam.y > b.min.y && cam.y < b.max.y) { fy = FloorY(b.min.y + .5f); break; }
            string key = float.IsNaN(fy) ? "all" : fy.ToString("0.0") + "|" + Mathf.RoundToInt(cam.x / 3f);
            if (key == cullKey) return;
            cullKey = key; cullOff = 0;
            if (float.IsNaN(fy)) { foreach (var c in cullList) c.r.forceRenderingOff = false; return; }
            float y0 = fy - .3f, y1 = fy + 4.8f;
            foreach (var c in cullList)
            {
                var b = c.b;
                bool keep = b.max.y > y0 && b.min.y < y1 && b.max.z > -40f && /* [L5 2026-11-07] rooms now go deep into the rock */ Mathf.Abs(b.center.x - cam.x) - b.extents.x < 26f;
                c.r.forceRenderingOff = !keep; if (!keep) cullOff++;
            }
        }
        public string CullInfo => cullKey == null ? "-" : cullKey + " off " + cullOff + "/" + (cullList?.Count ?? 0);
        void OnDestroyCull() { if (cullList != null) foreach (var c in cullList) if (c.r != null) c.r.forceRenderingOff = false; }

        readonly Dictionary<string, bool> frontShown = new Dictionary<string, bool>();
        /// <summary>[front walls] the front walls + their props of a floor are drawn only while the camera is inside a room of that
        /// floor (between side walls, floor and ceiling, behind the wall line z 0, in front of the back wall z -7); never cast shadows.</summary>
        public void FrontWalls(Vector3 cam)
        {
            if (I == null || I.front.Count == 0) return;
            if (isVillage)
            {
                // [village] interior sets are CLOSED rooms: front walls always drawn (+ shadows); the camera is kept inside the
                // room instead (ClampZones -> VillageRoomClamp), so no shot ever looks in through an open wall
                if (frontShown.Count == I.front.Count) return;
                foreach (var kv in I.front) { frontShown[kv.Key] = true; foreach (var r in kv.Value) if (r != null) { r.enabled = true; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On; } }
                return;
            }
            // inside ANY room -> every front wall on that floor shows (side doorways look into the neighbours, never into the void)
            float fy0 = float.NaN, fy1 = 0;
            if (cam.z < -0.02f && cam.z > -7.3f)
                foreach (var b in I.frontBox.Values)
                    if (cam.x > b.min.x && cam.x < b.max.x && cam.y > b.min.y && cam.y < b.max.y) { fy0 = b.min.y; fy1 = b.max.y; break; }
            foreach (var kv in I.frontBox)
            {
                var b = kv.Value;
                bool inside = !float.IsNaN(fy0) && b.center.y > fy0 && b.center.y < fy1;
                if (frontShown.TryGetValue(kv.Key, out var was) && was == inside) continue;
                frontShown[kv.Key] = inside;
                foreach (var r in I.front[kv.Key]) if (r != null) r.enabled = inside;
            }
        }

        // ---------------------------------------------------------------- moving parts (pure in t)
        static float Smooth(float x) { x = Mathf.Clamp01(x); return x * x * (3 - 2 * x); }

        public void ClearMoves(string owner)
        {
            if (I == null) return;
            foreach (var n in I.nodes.Values) n.moves.RemoveAll(m => owner == null || m.owner == owner);
            if (owner == null)
            {
                lightKeys.Clear(); ResetAnimRest(); feedKeys.Clear(); ResetGrow(); // [monitors] [grow]
                // [props] drop blockers added by moved props (the base blockers stay)
                if (I.baseBlocks >= 0 && I.blocks.Count > I.baseBlocks) { I.blocks.RemoveRange(I.baseBlocks, I.blocks.Count - I.baseBlocks); I.nav.Clear(); }
            }
        }

        // ---------------------------------------------------------------- [props 2026-11-08] move / kick / push any object (pure in t, no physics)
        /// <summary>Finds any object in the world by name ("waiting_seat_A18" also finds LM_waiting_seat_A18, PROP_x, ANIM_x),
        /// registers it as a moving part and returns its key, or null.</summary>
        public string PropKey(string name)
        {
            if (I == null || string.IsNullOrEmpty(name)) return null;
            string want = name.Trim().ToLowerInvariant();
            if (want.StartsWith("prop:")) want = want.Substring(5);
            string key = "prop:" + want;
            if (I.nodes.ContainsKey(key)) return key;
            if (I.nodes.ContainsKey(want)) return want; // already an ANIM_ part
            var m = I.model; Transform best = null; int rank = 9;
            for (int i = 0; i < m.nodes.Length; i++)
            {
                var tr = m.nodes[i]; if (tr == null) continue; string n = m.nodeNames[i].ToLowerInvariant();
                int r = n == "lm_" + want ? 0 : n == want ? 1 : n == "prop_" + want ? 2 : n == "anim_" + want ? 3 : 9;
                if (r < rank) { rank = r; best = tr; }
            }
            if (best == null) return null;
            I.nodes[key] = new Node { t = best, pos = best.localPosition, rot = best.localRotation };
            return key;
        }
        /// <summary>[reach] a visual copy of a prop at its rest pose, real size, centred on its box (the origin of the returned root) —
        /// for hand items "prop:NAME": the SAME cup the table has, in a hand.</summary>
        public GameObject CloneProp(string name)
        {
            string key = PropKey(name); if (key == null) return null;
            var n = I.nodes[key]; var b = PropBounds(key);
            var root = new GameObject("HandItem_prop_" + name);
            var inst = UnityEngine.Object.Instantiate(n.t.gameObject, n.t.parent, false);
            inst.transform.localPosition = n.pos; inst.transform.localRotation = n.rot;
            inst.transform.SetParent(root.transform, true);
            foreach (var c in inst.GetComponentsInChildren<Collider>(true)) Object.Destroy(c);
            foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
            {
                string nm = r.gameObject.name; if (nm.StartsWith("COL") || nm.StartsWith("WALK_") || nm.StartsWith("CAM_")) r.enabled = false;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            inst.transform.position -= b.center;
            return root;
        }
        /// <summary>World box of a prop's visible meshes at rest (blockers/helpers excluded).</summary>
        public Bounds PropBounds(string key)
        {
            var n = I.nodes[key]; bool any = false; var b = new Bounds(n.t.position, Vector3.zero);
            var lp = n.t.localPosition; var lr = n.t.localRotation; n.t.localPosition = n.pos; n.t.localRotation = n.rot;
            foreach (var r in n.t.GetComponentsInChildren<Renderer>(true))
            {
                string nm = r.gameObject.name; if (nm.StartsWith("COL") || nm.StartsWith("WALK_") || nm.StartsWith("CAM_")) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            n.t.localPosition = lp; n.t.localRotation = lr;
            return b;
        }
        public Vector3 PropRestPos(string key) => I.nodes[key].t.parent != null ? I.nodes[key].t.parent.TransformPoint(I.nodes[key].pos) : I.nodes[key].pos;
        /// <summary>Moves a prop by a WORLD offset + local rotation (degrees), both added to where it already is at t0.
        /// ease 0 = smooth, 1 = fast start (kick), 2 = slow start (heavy push).</summary>
        public void PropMove(string key, float t0, float dur, Vector3 worldOff, Vector3 rot, int ease, string owner)
        {
            if (!I.nodes.TryGetValue(key, out var n)) return;
            var off = n.t.parent != null ? n.t.parent.InverseTransformVector(worldOff) : worldOff;
            AddMove(n, t0, Mathf.Max(.05f, dur), off, rot, owner, true);
            foreach (var mv in n.moves) if (Mathf.Approximately(mv.t0, t0) && mv.off1 - mv.off0 == off) mv.ease = ease;
        }
        /// <summary>[reach prop exact 2026-11-25] where a script-moved node (move_prop) is at time t, worked out from its moves with
        /// the same curves as Animate. Characters are posed BEFORE the world animates the frame, so its transform still holds the
        /// last frame: a hand on a sliding bowl trailed it (and after a seek it was anywhere). False = the node has no moves.</summary>
        public bool MovedPose(Transform tr, float t, out Vector3 pos, out Quaternion rot)
        {
            pos = Vector3.zero; rot = Quaternion.identity;
            if (I == null || tr == null) return false;
            foreach (var n in I.nodes.Values)
            {
                if (n.t != tr || n.moves.Count == 0) continue;
                Move cur = null; foreach (var m in n.moves) if (m.t0 <= t) cur = m;
                Vector3 lp = n.pos; Quaternion lr = n.rot;
                if (cur != null)
                {
                    float x = cur.dur > 0 ? Mathf.Clamp01((t - cur.t0) / cur.dur) : 1;
                    float u = cur.ease == 1 ? 1 - (1 - x) * (1 - x) * (1 - x) : cur.ease == 2 ? x * x : Smooth(x);
                    lp = n.pos + Vector3.Lerp(cur.off0, cur.off1, u); lr = n.rot * Quaternion.Euler(Vector3.Lerp(cur.rot0, cur.rot1, u));
                }
                var par = n.t.parent;
                pos = par != null ? par.TransformPoint(lp) : lp; rot = par != null ? par.rotation * lr : lr;
                return true;
            }
            return false;
        }
        /// <summary>Extra walk blocker (a prop's new spot). Cleared with ClearMoves(null).</summary>
        public void AddBlocker(Bounds b)
        {
            if (I.baseBlocks < 0) I.baseBlocks = I.blocks.Count;
            I.blocks.Add(b); I.nav.Clear();
        }

        // ---------------------------------------------------------------- [lights 2026-11-08] on / off / dim / alert (pure in t)
        // {"do":"lights","state":"on"|"off"|"dim"|"alert"|"bright","dur":.6}: every lamp, the glowing fixtures and the ambient
        // fade to the new state; "alert" = red light pulsing every 1.2 s. No key = the world's normal light.
        class LightKey { public float t, dur; public string state; }
        readonly List<LightKey> lightKeys = new List<LightKey>();
        public void Lights(float t0, string state, float dur)
        {
            lightKeys.Add(new LightKey { t = t0, dur = Mathf.Max(0.01f, dur), state = (state ?? "on").ToLowerInvariant() });
            lightKeys.Sort((a, b) => a.t.CompareTo(b.t));
        }
        public bool HasScriptMoves(string key) => I != null && I.nodes.TryGetValue(key, out var n) && n.moves.Exists(m => m.owner != "auto");
        /// <summary>The door whose closed leaf is within r (x/z) of p on p's floor, or null.</summary>
        public string DoorAt(Vector3 p, float r)
        {
            string best = null; float bd = r * r;
            foreach (var kv in I.doors) { var q = kv.Value.pos; if (Mathf.Abs(q.y - p.y) > 1.6f) continue; float d = (new Vector2(q.x - p.x, q.z - p.z)).sqrMagnitude; if (d < bd) { bd = d; best = kv.Key; } }
            return best;
        }
        // [light colours 2026-11-08] L = brightness, R = how much of the tint C replaces the lamps' own colour.
        // power_save (blue-green), uv (farm grow light purple), amber / night (emergency strips), warm (sconces), monitor
        // (screen glow only), server (LED glow), cold (white-blue), alert (red pulse, 1.2 s).
        static void StateOf(string s, float t, out float L, out float R, out Color C)
        {
            C = new Color(1f, .12f, .07f);
            switch (s)
            {
                case "off": case "dark": case "blackout": L = .03f; R = 0; break;
                case "dim": L = .35f; R = 0; break;
                case "bright": case "harsh": case "white": L = 1.6f; R = 0; break;
                case "alert": case "red": case "alarm": case "emergency": L = .3f + .7f * (.5f + .5f * Mathf.Sin(t * Mathf.PI * 2f / 1.2f)); R = 1; break;
                case "power_save": case "powersave": case "blue_green": case "teal": L = .3f; R = .85f; C = new Color(.3f, .95f, .85f); break;
                case "uv": case "grow": case "purple": L = .55f; R = .85f; C = new Color(.8f, .3f, 1f); break;
                case "amber": case "night": case "night_mode": L = .22f; R = .9f; C = new Color(1f, .55f, .15f); break;
                case "warm": case "sconce": case "cozy": L = .7f; R = .6f; C = new Color(1f, .7f, .42f); break;
                case "monitor": case "screen": case "screens": L = .16f; R = .75f; C = new Color(.55f, .75f, 1f); break;
                case "server": case "servers": case "leds": L = .1f; R = .6f; C = new Color(.45f, .6f, 1f); break;
                case "cold": case "clinical": L = 1.3f; R = .25f; C = new Color(.8f, .92f, 1f); break;
                default: L = 1; R = 0; break;
            }
        }
        float lastL = 1, lastR = 0; Color lastC = Color.black; List<(Material m, Color c)> emissive;
        /// <summary>[char lights] how bright the scripted light state is (1 = normal) and its colour, for the character fill / rim.</summary>
        public bool LightsScripted => lightKeys.Count > 0;
        public float LightLevel => lastL;
        public Color LightTint => lastR > .01f ? Color.Lerp(Color.white, lastC, Mathf.Clamp01(lastR)) : Color.white;
        void ApplyLights(float t)
        {
            float L = 1, R = 0; var tint = new Color(1f, .12f, .07f);
            if (lightKeys.Count > 0 && t >= lightKeys[0].t)
            {
                int i = 0; while (i + 1 < lightKeys.Count && lightKeys[i + 1].t <= t) i++;
                var k = lightKeys[i]; StateOf(k.state, t, out L, out R, out tint);
                float u = Smooth((t - k.t) / k.dur);
                if (u < 1)
                {
                    float L0 = 1, R0 = 0; var C0 = tint; if (i > 0) StateOf(lightKeys[i - 1].state, t, out L0, out R0, out C0);
                    if (R0 < .01f) C0 = tint; if (R < .01f) tint = C0;
                    L = Mathf.Lerp(L0, L, u); R = Mathf.Lerp(R0, R, u); tint = Color.Lerp(C0, tint, u);
                }
            }
            var red = tint;
            foreach (var Lp in I.lamps) { Lp.l.intensity = Lp.baseI * lightScale * L; Lp.l.color = Color.Lerp(Lp.baseC, red, R); }
            if (Mathf.Abs(L - lastL) < .005f && Mathf.Abs(R - lastR) < .005f && ((Vector4)(tint - lastC)).sqrMagnitude < 1e-5f) return;
            lastL = L; lastR = R; lastC = tint;
            if (emissive == null)
            {
                emissive = new List<(Material, Color)>(); var seen = new HashSet<Material>();
                foreach (var r in I.model.renderers) if (r != null) foreach (var m in r.sharedMaterials)
                    {
                        if (m == null || !seen.Add(m) || I.day.Contains(m) || !m.HasProperty("_EmissionColor")) continue;
                        var c = m.GetColor("_EmissionColor"); if (c.maxColorComponent > .05f) emissive.Add((m, c));
                    }
            }
            foreach (var (m, c) in emissive) m.SetColor("_EmissionColor", Color.Lerp(c, red * c.maxColorComponent, R) * Mathf.Min(L, 1.2f));
            float a = .25f + .75f * Mathf.Min(L, 1.3f);
            RenderSettings.ambientSkyColor = Color.Lerp(ambSky * a, red * .32f * a, R);
            RenderSettings.ambientEquatorColor = Color.Lerp(ambEq * a, red * .25f * a, R);
            RenderSettings.ambientGroundColor = Color.Lerp(ambGround * a, red * .12f * a, R);
            if (key != null) key.intensity = .35f * Mathf.Min(L, 1.3f) * (1 - .6f * R);
        }

        void ResetAnimRest() { if (I != null) foreach (var n in I.nodes.Values) { n.t.localPosition = n.pos; n.t.localRotation = n.rot; } }

        // ---------------------------------------------------------------- [monitors 2026-11-08] live CCTV feed on the SCREEN_* quads
        // {"do":"monitors","on":true,"from":"cctv_hall_l1" | "pos":[x,y,z],"look":[x,y,z],"screens":"control"|"hidden"|"","fov":60}
        // A second low-res camera renders into a texture shown on every SCREEN_<screens>* quad (blue-grey CCTV tint). Pure in t.
        class FeedKey { public float t, fov; public bool on; public Vector3 pos, look; public string match; }
        readonly List<FeedKey> feedKeys = new List<FeedKey>();
        Camera feedCam; RenderTexture feedRT; Material feedMat; readonly Dictionary<Renderer, Material[]> feedOrig = new Dictionary<Renderer, Material[]>();
        /// <summary>[monitors 2026-11-08] while a live feed runs the room culling (26 m around the shot camera) is off, otherwise the
        /// far room the feed looks into is not drawn (black screens); FeedPos = where the feed camera stands (char fill lights use it).</summary>
        public bool FeedActive => feedCam != null && feedCam.enabled;
        string ProbeFeed()
        {
            if (feedRT == null) return "rt null";
            try
            {
                var prev = RenderTexture.active; RenderTexture.active = feedRT;
                var tx = new Texture2D(1, 1, TextureFormat.RGBA32, false); string s = "";
                foreach (var p in new[] { new Vector2(2, 2), new Vector2(192, 108), new Vector2(300, 150) })
                { tx.ReadPixels(new Rect(p.x, p.y, 1, 1), 0, 0); var c = tx.GetPixel(0, 0); s += "(" + c.r.ToString("0.00") + "," + c.g.ToString("0.00") + "," + c.b.ToString("0.00") + ") "; }
                RenderTexture.active = prev; Object.Destroy(tx);
                return "px " + s + "fmt=" + feedRT.format + " depth=" + feedRT.depth + " camEn=" + (feedCam ? feedCam.enabled.ToString() : "-") + " tt=" + (feedCam && feedCam.targetTexture == feedRT) + " mask=" + (feedCam ? feedCam.cullingMask.ToString() : "-") + " shader=" + (feedMat ? feedMat.shader.name : "-") + " tex=" + (feedMat && feedMat.mainTexture != null);
            }
            catch (System.Exception ex) { return "probe err " + ex.Message; }
        }
        public string FeedInfo()
        {
            if (FeedActive) RenderFeed();
            var sb = new System.Text.StringBuilder(ProbeFeed() + " | keys=" + feedKeys.Count + " active=" + FeedActive + " feedOrig=" + feedOrig.Count + " cam=" + (feedCam ? feedCam.transform.position.ToString("0.0") : "-") + " rt=" + (feedRT ? feedRT.IsCreated().ToString() : "-") + " :: ");
            foreach (var f in feedKeys) sb.Append("[t" + f.t.ToString("0.00") + " on=" + f.on + " m=" + f.match + "] ");
            Screens("");
            foreach (var r in screens) { var b = r.bounds; sb.Append(r.gameObject.name + " en=" + r.enabled + " off=" + r.forceRenderingOff + " c=" + b.center.ToString("0.0") + " s=" + b.size.ToString("0.0") + " mat=" + (r.sharedMaterial ? r.sharedMaterial.name : "null") + " | "); }
            return sb.ToString();
        }
        public void RenderFeed()
        {
            if (!FeedActive || feedRT == null) return;
            try { feedCam.Render(); } catch (System.Exception ex) { Debug.LogWarning("[monitors] feed render: " + ex.Message); }
        }
        public Vector3? FeedPos => FeedActive ? feedCam.transform.position : (Vector3?)null;
        public void Monitors(float t, bool on, Vector3 pos, Vector3 look, string match, float fov)
        {
            feedKeys.Add(new FeedKey { t = t, on = on, pos = pos, look = look, match = (match ?? "").ToLowerInvariant(), fov = fov });
            feedKeys.Sort((a, b) => a.t.CompareTo(b.t));
        }
        /// <summary>Screens get a 0..1 planar UV over their two largest local axes (the glb quads may come without UVs).</summary>
        static void ScreenUV(Renderer r)
        {
            var mf = r.GetComponent<MeshFilter>(); if (mf == null || mf.sharedMesh == null) return;
            var m = mf.sharedMesh; var v = m.vertices; if (v.Length == 0) return;
            var b = m.bounds; var s = b.size; int a0, a1;
            if (s.x <= s.y && s.x <= s.z) { a0 = 2; a1 = 1; } else if (s.y <= s.x && s.y <= s.z) { a0 = 0; a1 = 2; } else { a0 = 0; a1 = 1; }
            // [mirror fix 2026-11-08] u must run left -> right and v bottom -> top as seen from the screen's front (normal side)
            var tr = r.transform; var nrm = m.normals; Vector3 n = nrm != null && nrm.Length > 0 ? tr.TransformDirection(nrm[0]).normalized : -tr.forward;
            Vector3 ua = Vector3.zero, va = Vector3.zero; ua[a0] = 1; va[a1] = 1; ua = tr.TransformDirection(ua); va = tr.TransformDirection(va);
            if (Mathf.Abs(Vector3.Dot(ua.normalized, Vector3.up)) > Mathf.Abs(Vector3.Dot(va.normalized, Vector3.up))) { int sw = a0; a0 = a1; a1 = sw; var tv = ua; ua = va; va = tv; }
            Vector3 right = Vector3.Cross(Vector3.up, -n);
            bool flipU = Vector3.Dot(ua, right) < 0, flipV = Vector3.Dot(va, Vector3.up) < 0;
            // the console glass is a thin box: its first normal is the back face -> read from the room side it must flip
            if (r.gameObject.name.StartsWith("SCREEN_console")) flipU = !flipU;
            var uv = new Vector2[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                float u = Mathf.InverseLerp(b.min[a0], b.max[a0], v[i][a0]), w = Mathf.InverseLerp(b.min[a1], b.max[a1], v[i][a1]);
                uv[i] = new Vector2(flipU ? 1 - u : u, flipV ? 1 - w : w);
            }
            m.uv = uv;
        }
        /// <summary>[video] screens a video clip is playing on (the live feed leaves them alone; big screens show only while used).</summary>
        public readonly HashSet<Renderer> ScreenClaims = new HashSet<Renderer>();
        List<Renderer> screens;
        public List<Renderer> Screens(string match)
        {
            if (screens == null) { screens = new List<Renderer>(); foreach (var r in I.model.renderers) if (r != null && r.gameObject.name.ToLowerInvariant().StartsWith("screen_")) screens.Add(r); }
            match = (match ?? "").ToLowerInvariant(); var res = new List<Renderer>();
            foreach (var r in screens) { string n = r.gameObject.name.ToLowerInvariant(); if (match.Length == 0 ? !n.Contains("big") && !n.Contains("console") : n.Contains(match)) res.Add(r); }
            return res;
        }
        void ShowBigScreens()
        {
            Screens(""); foreach (var r in screens) if (r.gameObject.name.ToLowerInvariant().Contains("big")) { bool on = ScreenClaims.Contains(r) || feedOrig.ContainsKey(r); if (r.enabled != on) r.enabled = on; }
        }
        public static void MakeScreenUV(Renderer r) => ScreenUV(r);
        void RestoreScreens() { foreach (var kv in feedOrig) if (kv.Key) kv.Key.sharedMaterials = kv.Value; feedOrig.Clear(); }
        void ApplyMonitors(float t)
        {
            FeedKey k = null; foreach (var f in feedKeys) if (f.t <= t) k = f;
            if (k == null || !k.on) { if (feedCam) feedCam.enabled = false; if (feedOrig.Count > 0) RestoreScreens(); ShowBigScreens(); return; }
            if (feedCam == null)
            {
                feedRT = new RenderTexture(384, 216, 16) { name = "PolyFeedRT" };
                var go = new GameObject("PolyFeedCam"); feedCam = go.AddComponent<Camera>(); feedCam.targetTexture = feedRT; feedCam.nearClipPlane = .05f; feedCam.farClipPlane = 80f;
                var sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Texture");
                feedMat = new Material(sh) { name = "PolyFeedMat" }; feedMat.mainTexture = feedRT;
                if (feedMat.HasProperty("_BaseMap")) feedMat.SetTexture("_BaseMap", feedRT);
                if (feedMat.HasProperty("_BaseColor")) feedMat.SetColor("_BaseColor", new Color(.72f, .86f, 1f) * 2.6f); // [monitors] the feed is dim (dark vault, 384x216): gain so a screen reads as a lit monitor
            }
            feedCam.clearFlags = CameraClearFlags.SolidColor; feedCam.backgroundColor = new Color(.02f, .04f, .06f);
            feedCam.enabled = true; feedCam.fieldOfView = k.fov > 1 ? k.fov : 62f;
            feedCam.transform.position = k.pos; feedCam.transform.LookAt(k.look);
            Screens("");
            foreach (var r in screens)
            {
                if (r == null || ScreenClaims.Contains(r)) continue; string n = r.gameObject.name.ToLowerInvariant();
                // "small" = the 12 SCREEN_control_NN monitors only (the 6:1 big panel would stretch a 16:9 picture ~3x)
                bool want = k.match.Length == 0 ? !n.Contains("big") && !n.Contains("console") : k.match == "small" ? (n.Contains("control_") && !n.Contains("big")) : n.Contains(k.match);
                if (want && !feedOrig.ContainsKey(r)) { feedOrig[r] = r.sharedMaterials; r.sharedMaterial = feedMat; try { ScreenUV(r); } catch (System.Exception ex) { Debug.LogWarning("[feeddiag] ScreenUV " + r.name + ": " + ex.Message); } }
                else if (!want && feedOrig.TryGetValue(r, out var om)) { r.sharedMaterials = om; feedOrig.Remove(r); }
            }
            ShowBigScreens();
        }

        // ---------------------------------------------------------------- [grow 2026-11-08] plants sprout up from the soil (pure in t)
        // {"do":"grow","match":"plant","dur":4,"stagger":2,"from":0.03,"to":1}: every object whose name starts with / contains
        // match scales from "from" to "to" about its bottom centre, each starting at a random 0..stagger s delay. Before t = small.
        class GrowItem { public Transform t; public Vector3 pos, scale, pivot; public float delay; public Renderer[] rs; public Color[][] orig; }
        class GrowKey { public float t, dur, from, to; public List<GrowItem> items; public float[] delays; public Color cFrom; public bool hasColor; }
        readonly List<GrowKey> growKeys = new List<GrowKey>();
        readonly Dictionary<Transform, GrowItem> growRest = new Dictionary<Transform, GrowItem>();
        public int Grow(float t0, string match, float dur, float stagger, float from, float to)
        {
            if (I == null) return 0; match = (match ?? "plant").ToLowerInvariant();
            var items = new List<GrowItem>(); var m = I.model;
            for (int i = 0; i < m.nodes.Length; i++)
            {
                var tr = m.nodes[i]; if (tr == null) continue; string n = m.nodeNames[i].ToLowerInvariant();
                if (!(n.StartsWith(match) || n.StartsWith("plant") && match == "plant") || n.StartsWith("col")) continue;
                if (tr.parent != null && growRest.ContainsKey(tr.parent)) continue;
                if (!growRest.TryGetValue(tr, out var gi))
                {
                    var rs = tr.GetComponentsInChildren<Renderer>(true); if (rs.Length == 0) continue;
                    var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
                    var bot = new Vector3(b.center.x, b.min.y, b.center.z);
                    gi = new GrowItem { t = tr, pos = tr.localPosition, scale = tr.localScale,
                        pivot = tr.parent != null ? tr.parent.InverseTransformPoint(bot) : bot,
                        delay = Mathf.Abs(Mathf.Sin(i * 12.9898f) * 43758.5453f) % 1f };
                    growRest[tr] = gi;
                }
                items.Add(gi);
            }
            var k = new GrowKey { t = t0 , dur = Mathf.Max(.1f, dur), from = from, to = to, items = items };
            k.delays = new float[items.Count];
            for (int j = 0; j < items.Count; j++) k.delays[j] = (items[j].delay % 1f) * Mathf.Max(0, stagger);
            growKeys.Add(k); growKeys.Sort((a, b) => a.t.CompareTo(b.t));
            return items.Count;
        }
        /// <summary>Colour change while growing: "color_from":[r,g,b] = tint at the start (e.g. dry grey), fading to the
        /// object's own colour as it grows (fruit: green -> red). Set per key with GrowColor right after Grow.</summary>
        public void GrowColor(Color from)
        {
            if (growKeys.Count == 0) return; var k = growKeys[growKeys.Count - 1]; k.cFrom = from; k.hasColor = true;
            foreach (var it in k.items)
                if (it.rs == null)
                {
                    it.rs = it.t.GetComponentsInChildren<Renderer>(true); it.orig = new Color[it.rs.Length][];
                    for (int a = 0; a < it.rs.Length; a++)
                    {
                        var ms = it.rs[a].sharedMaterials; it.orig[a] = new Color[ms.Length];
                        for (int b = 0; b < ms.Length; b++)
                            it.orig[a][b] = ms[b] == null ? Color.white : ms[b].HasProperty("_BaseColor") ? ms[b].GetColor("_BaseColor") : ms[b].HasProperty("_Color") ? ms[b].color : Color.white;
                    }
                }
        }
        static MaterialPropertyBlock growMpb;
        void ApplyGrow(float t)
        {
            if (growKeys.Count == 0) return;
            if (growMpb == null) growMpb = new MaterialPropertyBlock();
            var seen = new HashSet<Transform>();
            // keys in time order: each item takes the latest key that has started; before its first key it sits at that key's start
            for (int ki = 0; ki < growKeys.Count; ki++)
            {
                var k = growKeys[ki];
                for (int j = 0; j < k.items.Count; j++)
                {
                    var it = k.items[j];
                    bool first = seen.Add(it.t);
                    if (k.t > t && !first) continue;
                    float x = Mathf.Clamp01((t - k.t - k.delays[j]) / k.dur);
                    float e = 1f - Mathf.Pow(1f - x, 3f); e += Mathf.Sin(x * Mathf.PI) * .06f * x; // ease out, tiny overshoot
                    float s = Mathf.LerpUnclamped(k.from, k.to, e);
                    it.t.localScale = it.scale * s;
                    it.t.localPosition = it.pivot + (it.pos - it.pivot) * s;
                    if (k.hasColor && it.rs != null)
                    {
                        float c = Mathf.Clamp01((t - k.t - k.delays[j] - k.dur * .25f) / (k.dur * 1.1f)); c = c * c * (3 - 2 * c);
                        for (int a = 0; a < it.rs.Length; a++)
                        {
                            var r = it.rs[a]; if (r == null) continue;
                            for (int b = 0; b < it.orig[a].Length; b++)
                            {
                                var col = Color.Lerp(k.cFrom, it.orig[a][b], c); col.a = it.orig[a][b].a;
                                r.GetPropertyBlock(growMpb, b); growMpb.SetColor("_BaseColor", col); growMpb.SetColor("_Color", col); r.SetPropertyBlock(growMpb, b);
                            }
                        }
                    }
                }
            }
        }
        void ResetGrow()
        {
            foreach (var g in growRest.Values) if (g.t)
                {
                    g.t.localScale = g.scale; g.t.localPosition = g.pos;
                    if (g.rs != null) foreach (var r in g.rs) if (r != null) { r.SetPropertyBlock(null); for (int b = 0; b < r.sharedMaterials.Length; b++) r.SetPropertyBlock(null, b); }
                }
            growKeys.Clear();
        }

        void Animate(float t)
        {
            ApplyMonitors(t); // [monitors]
            ApplyGrow(t);     // [grow]
            foreach (var n in I.nodes.Values)
            {
                if (n.moves.Count == 0) continue;
                Move cur = null; foreach (var m in n.moves) if (m.t0 <= t) cur = m;
                if (cur == null) { n.t.localPosition = n.pos; n.t.localRotation = n.rot; continue; }
                float x = cur.dur > 0 ? Mathf.Clamp01((t - cur.t0) / cur.dur) : 1;
                float u = cur.ease == 1 ? 1 - (1 - x) * (1 - x) * (1 - x) : cur.ease == 2 ? x * x : Smooth(x); // [props] kick = fast start
                n.t.localPosition = n.pos + Vector3.Lerp(cur.off0, cur.off1, u);
                n.t.localRotation = n.rot * Quaternion.Euler(Vector3.Lerp(cur.rot0, cur.rot1, u));
            }
            foreach (var lp in I.loops) if (lp.n.moves.Count == 0 && lp.n.t != null) Loop(lp.n, lp.kind, t + lp.phase);
            if (isVault && outK <= .01f) ApplyLights(t);
            if (!isVault) foreach (var L in I.lamps)
                    if (L.flicker > 0 && L.l.enabled) L.l.intensity = L.baseI * lightScale * (1f + L.flicker * .5f * (Mathf.Sin(t * 11f + L.seed) * .5f + Mathf.Sin(t * 23.3f + L.seed * 2f) * .3f + Mathf.Sin(t * 5.1f + L.seed * 3f) * .2f));
        }

        /// <summary>[loops 2026-11-07] Endless motion of a part, pure in t (Blender extras "loop"): spin (flywheel, about its own
        /// axis), popup (target falls flat, springs up, wobbles), sway (slides side to side), carrier (rides 18 m toward the
        /// shooter, turns, rides back), turn (edge-on / face-on).</summary>
        void Loop(Node n, string kind, float t)
        {
            Vector3 world = Vector3.zero; Quaternion r = Quaternion.identity;
            switch (kind)
            {
                // the wheel's own axis = its Blender local Z = glTF / Unity local Y (extras "spin_dir" +1 / -1)
                case "spin": r = Quaternion.Euler(0, n.spinDir * t * 360f / 2.5f, 0); break;
                case "popup":
                {
                    float u = Mathf.Repeat(t, 7.5f), a;
                    if (u < .8f) a = 80f; else if (u < 1.3f) a = 80f * (1 - Smooth((u - .8f) / .5f));
                    else if (u < 3.75f) a = 0f; else if (u < 4.5f) a = 10f * Mathf.Sin((u - 3.75f) / .75f * Mathf.PI * 3f) * (1 - (u - 3.75f) / .75f);
                    else if (u < 5.8f) a = 0f; else if (u < 6.5f) a = 80f * Smooth((u - 5.8f) / .7f); else a = 80f;
                    r = Quaternion.Euler(a, 0, 0); break;
                }
                case "sway": { float s = Mathf.Sin(t * Mathf.PI * 2f / 5f); world = new Vector3(.55f * s, 0, 0); r = Quaternion.Euler(0, 8f * s, 0); break; }
                case "carrier":
                {
                    float u = Mathf.Repeat(t, 10f), k;
                    if (u < 3.7f) k = Smooth(u / 3.7f); else if (u < 5.4f) k = 1; else if (u < 9.2f) k = 1 - Smooth((u - 5.4f) / 3.8f); else k = 0;
                    world = new Vector3(0, 0, 18f * k);
                    float yaw = u < 4.6f ? 0 : u < 5.2f ? 180f * Smooth((u - 4.6f) / .6f) : u < 9.2f ? 180f : 180f + 180f * Smooth((u - 9.2f) / .6f);
                    r = Quaternion.Euler(0, yaw, 0); break;
                }
                case "turn":
                {
                    float u = Mathf.Repeat(t, 4.6f), a = u < 1.7f ? 0 : u < 2.1f ? 90f * Smooth((u - 1.7f) / .4f) : u < 4.2f ? 90f : 90f * (1 - Smooth((u - 4.2f) / .4f));
                    r = Quaternion.Euler(0, a, 0); break;
                }
                default: return;
            }
            n.t.localPosition = n.pos + (n.t.parent != null ? n.t.parent.InverseTransformVector(world) : world);
            n.t.localRotation = n.rot * r;
        }

        public bool HasNode(string name) => I.nodes.ContainsKey(name.ToLowerInvariant());

        /// <summary>Add a move of a part from where it is at t0 (offset from its rest pose, rot = degrees, added in time order).</summary>
        public void AddMove(string name, float t0, float dur, Vector3 off, Vector3 rot, string owner, bool relative = false)
        {
            if (!I.nodes.TryGetValue(name.ToLowerInvariant(), out var n)) return;
            AddMove(n, t0, dur, off, rot, owner, relative);
        }
        static void AddMove(Node n, float t0, float dur, Vector3 off, Vector3 rot, string owner, bool relative)
        {
            Move prev = null; foreach (var m in n.moves) if (m.t0 <= t0 && (prev == null || m.t0 >= prev.t0)) prev = m;
            var o0 = prev != null ? prev.off1 : Vector3.zero; var r0 = prev != null ? prev.rot1 : Vector3.zero;
            n.moves.Add(new Move { t0 = t0, dur = dur, off0 = o0, off1 = relative ? o0 + off : off, rot0 = r0, rot1 = relative ? r0 + rot : rot, owner = owner });
            n.moves.Sort((a, b) => a.t0.CompareTo(b.t0));
        }

        // ---------------------------------------------------------------- [doors] sliding doors (2026-11-06)
        public IEnumerable<string> DoorNames => I.doors.Keys;
        /// <summary>"L2_xm2" | "door_L2_xm2" | "ANIM_door_L2_xm2" -> the node key, or null.</summary>
        public string DoorKey(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            string k = name.Trim().ToLowerInvariant(); if (k.StartsWith("anim_")) k = k.Substring(5); if (!k.StartsWith("door_")) k = "door_" + k;
            return I.doors.ContainsKey(k) ? k : null;
        }
        /// <summary>The door nearest a point on the same floor (within 4 m), or null.</summary>
        public string NearestDoor(Vector3 p)
        {
            string best = null; float bd = 16f;
            foreach (var kv in I.doors) { var q = kv.Value.pos; if (Mathf.Abs(q.y - p.y) > 1.6f) continue; float d = (new Vector2(q.x - p.x, q.z - p.z)).sqrMagnitude; if (d < bd) { bd = d; best = kv.Key; } }
            return best;
        }
        /// <summary>{"do":"door","name":"L2_xm2","open":true|false,"dur":1.2}: the steel door slides into its wall pocket (hidden
        /// inside the wall when open, checked in Blender for every door) or back. Closed is the rest state.</summary>
        public bool Door(float t0, string key, bool open, float dur, string owner)
        {
            if (key == null || !I.doors.TryGetValue(key, out var d) || !I.nodes.TryGetValue(key, out var n)) return false;
            if (I.doorHinge.TryGetValue(key, out var yaw)) { AddMove(n, t0, Mathf.Max(0.1f, dur), Vector3.zero, new Vector3(0, open ? yaw : 0, 0), owner, false); return true; }
            var world = (I.doorAxis.TryGetValue(key, out var ax) ? ax : new Vector3(0, 0, -1)) * d.slide;   // Blender +y = Unity -z, +x = Unity -x
            var off = n.t.parent != null ? n.t.parent.InverseTransformVector(world) : world;
            AddMove(n, t0, Mathf.Max(0.1f, dur), open ? off : Vector3.zero, Vector3.zero, owner, false);
            return true;
        }

        /// <summary>{"do":"vault_door","open":true|false}: wheel spins, the door pulls out and rolls along its track. Returns the length.</summary>
        public float VaultDoor(float t0, bool open, string owner)
        {
            if (!I.nodes.ContainsKey("vault_door")) return 0;
            float roll = 2.8f, pull = .75f; var side = new Vector3(-1, 0, 0); // Unity -x = the right side of the frame, along VAULT_track
            if (open)
            {
                AddMove("vault_wheel", t0, 1.8f, Vector3.zero, new Vector3(0, 0, 540), owner, true);
                AddMove("vault_door", t0 + 1.7f, 1.3f, new Vector3(0, 0, pull), Vector3.zero, owner, true);
                AddMove("vault_door", t0 + 3.1f, 2.6f, side * roll, new Vector3(0, 0, 200), owner, true);
                return 5.7f;
            }
            AddMove("vault_door", t0, 2.6f, -side * roll, new Vector3(0, 0, -200), owner, true);
            AddMove("vault_door", t0 + 2.7f, 1.3f, new Vector3(0, 0, -pull), Vector3.zero, owner, true);
            AddMove("vault_wheel", t0 + 4f, 1.8f, Vector3.zero, new Vector3(0, 0, -540), owner, true);
            return 5.8f;
        }

        // ---------------------------------------------------------------- elevators
        public Lift LiftNear(string pick, float x)
        {
            if (I.lifts.Count == 0) return null;
            if (pick != null) { pick = pick.Trim().ToLowerInvariant(); if (pick == "east") pick = "2"; if (pick == "west") pick = "1"; foreach (var l in I.lifts) if (l.key == pick) return l; }
            Lift b = null; float d = 1e9f;
            foreach (var l in I.lifts) { float q = Mathf.Abs(l.car.pos.x - x); if (q < d) { d = q; b = l; } }
            return b;
        }
        /// <summary>"l3" / "L3" / "3" (L1 is the top floor), or any place on that floor.</summary>
        public bool ResolveFloor(object to, out int floor)
        {
            floor = 0;
            if (to is double dv) to = "l" + (int)dv;
            if (!(to is string s)) return false;
            s = s.Trim().ToLowerInvariant();
            if (s.Length >= 1 && (s[0] == 'l' || char.IsDigit(s[0])) && int.TryParse(s.TrimStart('l'), out int lv) && lv >= 1 && lv <= I.floors.Length) { floor = I.floors.Length - lv; return true; }
            if (TryGetLandmark(s, out var p, out _)) { floor = FloorIndex(p.y); return true; }
            return false;
        }
        /// <summary>Stairs: the Blender path LM_sp_<lower level>_00..11 (with real heights), chained floor by floor, from floor a to floor b.</summary>
        public List<Vector3> StairPath(int a, int b)
        {
            var r = new List<Vector3>(); int step = b > a ? 1 : -1;
            for (int f = a; f != b; f += step)
            {
                int lower = Mathf.Min(f, f + step), level = I.floors.Length - lower; // L4 = floor 0
                for (int k = 0; k < 12; k++)
                {
                    int i = step > 0 ? k : 11 - k;
                    if (!I.marks.TryGetValue("sp_" + level + "_" + i.ToString("00"), out var m)) return null;
                    if (r.Count == 0 || (r[r.Count - 1] - m.p).sqrMagnitude > .0004f) r.Add(m.p);
                }
            }
            return r.Count >= 2 ? r : null;
        }

        public Vector3 Landing(Lift l, int f) => l.landings.TryGetValue(f, out var p) ? p : new Vector3(l.car.pos.x, I.floors[f], -1.1f);
        public Vector3 CarSpot(Lift l, int f) => new Vector3(l.car.pos.x, I.floors[f], l.car.pos.z + .25f);
        public float CarY(Lift l, float t)
        {
            float y = l.restY; foreach (var m in l.car.moves) if (m.t0 <= t) y = l.restY + m.off1.y;
            return y;
        }
        /// <summary>Car moves to floor f starting at t0 (Smooth over dur, the rider slides on the same curve).</summary>
        public void MoveCar(Lift l, float t0, float dur, int f, string owner) => AddMove(l.car, t0, dur, new Vector3(0, I.floors[f] - l.restY, 0), Vector3.zero, owner, false);
        public void Doors(Lift l, int f, float t0, bool open, string owner, float dur = 1f)
        {
            if (!l.doors.TryGetValue(f, out var d)) return;
            float s = Mathf.Sign(d[0].pos.x - d[1].pos.x);
            AddMove(d[0], t0, dur, new Vector3(open ? s * .7f : 0, 0, 0), Vector3.zero, owner, false);
            AddMove(d[1], t0, dur, new Vector3(open ? -s * .7f : 0, 0, 0), Vector3.zero, owner, false);
        }

        // ---------------------------------------------------------------- camera
        public override bool ClampCamera(ref Vector3 p, Vector3 subject)
        {
            if (I == null) return false;
            bool r = ClampZones(ref p, subject);
            if (LosPerFrame) LineOfSight(ref p, subject);   // old behaviour (default); off with "camera": {"los": "hold"|"off"}
            return r;
        }

        /// <summary>[cam exact 2026-11-09] The per-frame line-of-sight pull made the camera zoom in, snap and go back when a block
        /// crossed the line (and ClampToRoom widened the lens = a dolly zoom). Now off by default: CameraRig asks LosFraction once
        /// per shot (to plan a clear angle and to hold one pull-in for the whole shot). "camera": {"los": "live"} = old behaviour.</summary>
        public static bool LosPerFrame = true;   // old behaviour unless a script opts in with "camera": {"los": "hold"|"off"}
        public override bool HasCamBlockers => I != null;
        public override float LosFraction(Vector3 cam, Vector3 subject)
        {
            if (I == null) return 1f;
            float a = (cam - subject).magnitude; if (a < .3f) return 1f;
            var p = cam; LineOfSight(ref p, subject);
            return Mathf.Clamp01((p - subject).magnitude / a);
        }

        // [cam los] nothing solid between the subject and the camera: a sphere cast from the subject (her chest / face) to the
        // camera against the world's own visible meshes (tunnel walls, ribs, door frames, the vault door - its collider rides
        // on the animated part). A hit pulls the camera in front of it; ClampToRoom then widens the lens so the framing holds.
        // Colliders: children on layer CamLayer (the renderers keep their layer), built once per world file, lazily.
        public const int CamLayer = 28;
        static readonly HashSet<string> losBuilt = new HashSet<string>();
        void BuildCamColliders()
        {
            if (losBuilt.Contains(file)) return; losBuilt.Add(file);
            int n = 0; float t0 = Time.realtimeSinceStartup;
            foreach (var r in I.model.renderers)
            {
                if (!(r is MeshRenderer) || !r.enabled) continue;
                string nm = r.gameObject.name;
                if (nm.StartsWith("COL") || nm.StartsWith("WALK_") || nm.StartsWith("CAM_") || nm.StartsWith("LM_") || nm.StartsWith("SKY")) continue;
                // [fix 2026-11-09] a hinged door leaf swinging through the line of sight pulled the camera right up to it (a one-frame dark slab).
                // Hinged leaves never block a shot; sliding / vault doors keep their colliders.
                bool hingedLeaf = false;
                for (var pt = r.transform; pt != null && !hingedLeaf; pt = pt.parent)
                    if (pt.name.StartsWith("ANIM_") && I.doorHinge.ContainsKey(pt.name.Substring(5).ToLowerInvariant())) hingedLeaf = true;
                if (hingedLeaf) continue;
                var mf = r.GetComponent<MeshFilter>(); var mesh = mf ? mf.sharedMesh : null;
                if (mesh == null || !mesh.isReadable || mesh.vertexCount < 3) continue;
                var b = r.bounds.size; if (Mathf.Max(b.x, Mathf.Max(b.y, b.z)) < 0.35f) continue;   // cables, bolts, cans: never block a shot
                var go = new GameObject("CamCol"); go.layer = CamLayer; go.transform.SetParent(r.transform, false);
                try { go.AddComponent<MeshCollider>().sharedMesh = mesh; n++; } catch { Destroy(go); }
            }
            Physics.SyncTransforms();
            Debug.Log($"[PolyApp] [cam los] {file}: {n} camera blockers in {Time.realtimeSinceStartup - t0:0.00} s");
        }
        /// <summary>[pose check] READ-ONLY: is the straight line from a subject's eyes to the camera cut by world geometry
        /// (the camera blockers of LineOfSight)? Cast from the subject, so a camera INSIDE a building is caught too: the ray
        /// meets the wall's outer face first.</summary>
        public bool SightBlocked(Vector3 subject, Vector3 camPos, out string what, out float distFromSubject)
        {
            what = null; distFromSubject = 0f;
            BuildCamColliders();
            if (moving.Count > 0) Physics.SyncTransforms();
            Vector3 d = camPos - subject; float dist = d.magnitude;
            if (dist < 0.3f) return false;
            if (!Physics.Raycast(subject, d / dist, out var hit, dist - 0.05f, 1 << CamLayer, QueryTriggerInteraction.Ignore)) return false;
            var ht = hit.collider.transform;
            what = ht.parent != null ? ht.parent.name : ht.name; distFromSubject = hit.distance;
            return true;
        }

        /// <summary>[pose check] Floor height under a spot: the terrain / WALK_ surface in the village worlds (hills), else the
        /// stacked floor of height y.</summary>
        public float FloorUnder(Vector3 p) => isVillage ? Mathf.Max(FloorY(p.y), GroundOffset(p)) : FloorY(p.y);

        void LineOfSight(ref Vector3 p, Vector3 subject)
        {
            BuildCamColliders();
            if (moving.Count > 0) Physics.SyncTransforms();
            Vector3 d = p - subject; float dist = d.magnitude;
            if (dist < 0.3f) return;
            const float radius = 0.14f, margin = 0.08f, minDist = 0.55f;
            if (Physics.SphereCast(subject, radius, d / dist, out var hit, dist, 1 << CamLayer, QueryTriggerInteraction.Ignore))
                p = subject + d / dist * Mathf.Max(Mathf.Min(minDist, dist), hit.distance - margin);
        }

        /// <summary>Script "camera": {"inside": true} = while the subject is inside a vault room the camera never goes past the front
        /// cutaway wall (z ~ 0): no shots from out in the void in front of the room. Off by default (older scripts use the cutaway view).</summary>
        public static bool KeepCameraInside;

        /// <summary>[village] interior sets (ROOM_<name> shells: inn, council, miller, wren, garrick, memory) are closed rooms:
        /// while the subject stands inside one, the camera is clamped inside the same room (35 cm off the walls, under the
        /// ceiling). Any shot / angle then shows the room from within; the world option "cutaway": true turns this off.</summary>
        List<Bounds> villageRooms;
        bool VillageRoomClamp(ref Vector3 p, Vector3 subject)
        {
            if (Options.B("cutaway", false)) return false;
            if (villageRooms == null)
            {
                villageRooms = new List<Bounds>();
                foreach (var r in I.model.renderers) if (r != null && r.gameObject.name.StartsWith("ROOM_")) villageRooms.Add(r.bounds);
            }
            foreach (var b in villageRooms)
            {
                if (subject.x < b.min.x || subject.x > b.max.x || subject.z < b.min.z || subject.z > b.max.z) continue;
                const float m = .35f;
                p.x = Mathf.Clamp(p.x, b.min.x + m, b.max.x - m);
                p.z = Mathf.Clamp(p.z, b.min.z + m, b.max.z - m);
                p.y = Mathf.Clamp(p.y, b.min.y + .45f, b.max.y - .3f);
                return true;
            }
            return false;
        }
        bool ClampZones(ref Vector3 p, Vector3 subject)
        {
            if (isVillage) { if (VillageRoomClamp(ref p, subject)) return true; p.y = Mathf.Max(p.y, GroundOffset(p) + .3f); return true; } // [village] open world: only stay above the ground
            if (!isVault) { p.y = Mathf.Max(p.y, .25f); p.x = Mathf.Clamp(p.x, -8.4f, 8.4f); p.z = Mathf.Clamp(p.z, -37.5f, 43.5f); return true; }
            float fy = FloorY(subject.y - .9f);
            if (subject.z < -7f) { if (I.ground != null && p.z < PortalZ - .3f) p.y = Mathf.Max(p.y, GroundAt(p.x, p.z) + .3f); return true; } // tunnels + outside: the shot stands
            if (subject.y - .9f < fy - .3f || subject.y - .9f > fy + .9f) return true; // riding in the shaft
            if (KeepCameraInside && subject.z < -0.5f && p.z > -0.45f) p.z = -0.45f;
            if (p.z < -.1f)
            {
                float lo = -1e6f, hi = 1e6f;
                foreach (var b in I.blocks)
                {
                    if (b.max.y < fy + .5f || b.min.y > fy + 1.8f) continue;
                    if (b.size.z < 1.5f || b.size.x > .8f || b.max.z < -6f && b.min.z < -7.1f && b.size.z < 1) continue;
                    if (b.center.x < subject.x) lo = Mathf.Max(lo, b.max.x); else hi = Mathf.Min(hi, b.min.x);
                }
                p.x = Mathf.Clamp(p.x, lo + .25f, hi - .25f);
                p.z = Mathf.Max(p.z, -6.3f);
            }
            p.y = Mathf.Clamp(p.y, fy + .3f, fy + 3.3f); // never above the ceiling slab, also from out in front
            return true;
        }
        public override bool IsRoom => false;

        // ---------------------------------------------------------------- walking
        public class Nav
        {
            public float x0, z0; public int w, h; public bool[] block;
            public const float Cell = .2f, R = .27f;
            public int Idx(int x, int z) => z * w + x;
            public bool Free(int x, int z) => x >= 0 && z >= 0 && x < w && z < h && !block[Idx(x, z)];
            public void Cell2(Vector2 p, out int x, out int z) { x = Mathf.RoundToInt((p.x - x0) / Cell); z = Mathf.RoundToInt((p.y - z0) / Cell); }
            public Vector2 Pos(int x, int z) => new Vector2(x0 + x * Cell, z0 + z * Cell);
            public bool Clear(Vector2 a, Vector2 b)
            {
                float d = Vector2.Distance(a, b); int n = Mathf.Max(1, Mathf.CeilToInt(d / (Cell * .5f)));
                for (int i = 0; i <= n; i++) { Cell2(Vector2.Lerp(a, b, i / (float)n), out int x, out int z); if (!Free(x, z)) return false; }
                return true;
            }
        }

        Nav NavFor(int f)
        {
            if (I.nav.TryGetValue(f, out var n)) return n;
            float fy = I.floors[f], lo = fy + .15f, hi = fy + 1.6f;
            float x0 = 1e9f, x1 = -1e9f, z0 = 1e9f, z1 = -1e9f;
            var band = new List<Bounds>();
            foreach (var b in I.blocks)
            {
                if (b.max.y < lo || b.min.y > hi) continue;
                band.Add(b);
                x0 = Mathf.Min(x0, b.min.x); x1 = Mathf.Max(x1, b.max.x); z0 = Mathf.Min(z0, b.min.z); z1 = Mathf.Max(z1, b.max.z);
            }
            x0 -= 1; z0 -= 1; x1 += 1; z1 += 1;
            n = new Nav { x0 = x0, z0 = z0, w = Mathf.CeilToInt((x1 - x0) / Nav.Cell) + 1, h = Mathf.CeilToInt((z1 - z0) / Nav.Cell) + 1 };
            n.block = new bool[n.w * n.h];
            foreach (var b in band)
            {
                int ax = Mathf.Max(0, Mathf.FloorToInt((b.min.x - Nav.R - x0) / Nav.Cell)), bx = Mathf.Min(n.w - 1, Mathf.CeilToInt((b.max.x + Nav.R - x0) / Nav.Cell));
                int az = Mathf.Max(0, Mathf.FloorToInt((b.min.z - Nav.R - z0) / Nav.Cell)), bz = Mathf.Min(n.h - 1, Mathf.CeilToInt((b.max.z + Nav.R - z0) / Nav.Cell));
                for (int z = az; z <= bz; z++) for (int x = ax; x <= bx; x++) n.block[n.Idx(x, z)] = true;
            }
            I.nav[f] = n;
            return n;
        }

        bool Snap(Nav n, Vector2 p, out int cx, out int cz)
        {
            n.Cell2(p, out cx, out cz);
            if (n.Free(cx, cz)) return true;
            for (int r = 1; r < 25; r++)
                for (int dz = -r; dz <= r; dz++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz)) != r || !n.Free(cx + dx, cz + dz)) continue;
                        cx += dx; cz += dz; return true;
                    }
            return false;
        }

        /// <summary>A path round the blockers on one floor (first point = from, last = the free spot nearest to). Null = no way.</summary>
        public List<Vector3> Route(Vector3 from, Vector3 to)
        {
            int f = FloorIndex(from.y); float y = from.y;
            var n = NavFor(f);
            var a = new Vector2(from.x, from.z); var b = new Vector2(to.x, to.z);
            if (!Snap(n, a, out int ax, out int az) || !Snap(n, b, out int bx, out int bz)) return null;
            var goal = n.Pos(bx, bz);
            var start = n.Pos(ax, az);
            int N = n.w * n.h;
            var g = new float[N]; var came = new int[N];
            for (int i = 0; i < N; i++) { g[i] = float.MaxValue; came[i] = -1; }
            var open = new SortedSet<(float f, int i)>();
            int si = n.Idx(ax, az), ti = n.Idx(bx, bz);
            g[si] = 0; open.Add((0, si));
            bool found = false;
            while (open.Count > 0)
            {
                var top = open.Min; open.Remove(top);
                int c = top.i; if (c == ti) { found = true; break; }
                int cz = c / n.w, cx = c - cz * n.w;
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dz == 0) continue;
                        int qx = cx + dx, qz = cz + dz;
                        if (!n.Free(qx, qz)) continue;
                        if (dx != 0 && dz != 0 && (!n.Free(cx + dx, cz) || !n.Free(cx, cz + dz))) continue; // no corner cutting
                        float ng = g[c] + (dx != 0 && dz != 0 ? 1.414f : 1f);
                        int q = n.Idx(qx, qz);
                        if (ng >= g[q]) continue;
                        if (g[q] < float.MaxValue) open.Remove((g[q] + Heur(qx, qz, bx, bz), q));
                        g[q] = ng; came[q] = c;
                        open.Add((ng + Heur(qx, qz, bx, bz), q));
                    }
            }
            if (!found) return null;
            var cells = new List<Vector2>();
            for (int c = ti; c != -1; c = came[c]) { int cz = c / n.w, cx = c - cz * n.w; cells.Add(n.Pos(cx, cz)); }
            cells.Reverse();
            // string pull: keep only the corners
            var path = new List<Vector2> { cells[0] };
            int k = 0;
            while (k < cells.Count - 1)
            {
                int j = cells.Count - 1;
                while (j > k + 1 && !n.Clear(cells[k], cells[j])) j--;
                path.Add(cells[j]); k = j;
            }
            var r = new List<Vector3> { from };
            foreach (var p in path) { var v = new Vector3(p.x, y, p.y); if ((v - r[r.Count - 1]).sqrMagnitude > .01f) r.Add(v); }
            var end = new Vector3(to.x, y, to.z);
            if (Vector2.Distance(goal, b) < .21f) { if ((end - r[r.Count - 1]).sqrMagnitude > .01f) r.Add(end); else r[r.Count - 1] = end; }
            if (r.Count < 2) r.Add(end);
            return r;
        }
        static float Heur(int x, int z, int bx, int bz) { int dx = Mathf.Abs(x - bx), dz = Mathf.Abs(z - bz); return Mathf.Max(dx, dz) + .414f * Mathf.Min(dx, dz); }

        /// <summary>Lying on a bed: the middle of the body, on the mattress (edge = the sit-on-the-edge hips).</summary>
        public Vector3 LieHips(Vector3 edge) => new Vector3(edge.x, FloorY(edge.y) + .72f, edge.z - .28f);
        /// <summary>Default facing of a lying character: feet this way, head toward the pillow.</summary>
        public const float LieYaw = -90f;

        /// <summary>Height of the ground above y 0 at a spot (the city's sidewalks are 15 cm up, with a curb).</summary>
        public float GroundOffset(Vector3 p)
        {
            if (isVault) return I.ground != null && p.z < PortalZ - .4f ? GroundAt(p.x, p.z) - 13.5f : 0f;
            if (isVillage)
            {
                // [village] terrain / hill path / WALK_ surfaces (MeshColliders on layer 30, built once per model)
                if (Physics.Raycast(new Vector3(p.x, 400f, p.z), Vector3.down, out var hit, 800f, 1 << VillageLayer, QueryTriggerInteraction.Collide)) return Mathf.Max(0f, hit.point.y);
                return 0f;
            }
            return Mathf.SmoothStep(0f, .15f, Mathf.InverseLerp(5.35f, 5.55f, Mathf.Abs(p.x)));
        }

        // ---------------------------------------------------------------- [village] Ashen Village (ashen_village.glb)
        const int VillageLayer = 30;
        void VillageGroundColliders()
        {
            if (I.villageCols) return; I.villageCols = true;
            int n = 0;
            for (int i = 0; i < I.model.nodes.Length; i++)
            {
                string nm = I.model.nodeNames[i]; var tr = I.model.nodes[i];
                if (tr == null || !(nm == "GROUND_terrain" || nm == "PATH_hill" || nm == "SQUARE_bed" || nm.StartsWith("WALK_"))) continue;
                foreach (var mf in tr.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf.sharedMesh == null || mf.GetComponent<MeshCollider>() != null) continue;
                    var mc = mf.gameObject.AddComponent<MeshCollider>(); mc.sharedMesh = mf.sharedMesh; mf.gameObject.layer = VillageLayer; n++;
                }
            }
            Debug.Log($"[PolyApp] [village] {n} ground colliders");
        }

        /// <summary>[village] Sun / moon, sky, ambient and haze for the world's time: night (moon, lanterns), dawn / sunrise,
        /// day / afternoon, sunset. World option "time" (raw) wins, so "dawn" and "afternoon" are kept apart.</summary>
        void VillageLight(string t)
        {
            t = (Options.S("time", t) ?? "night").ToLowerInvariant();
            if (t == "sunrise" || t == "morning") t = "dawn"; if (t == "dusk" || t == "evening") t = "sunset"; if (t == "noon") t = "day"; if (t == "midnight") t = "night";
            useSky = true; fog = true;
            switch (t)
            {
                case "dawn":
                    ambSky = new Color(.36f, .34f, .42f); ambEq = new Color(.32f, .26f, .25f); ambGround = new Color(.12f, .1f, .08f);
                    key = DirLight("Sun", new Vector3(.85f, .16f, .25f), new Color(1f, .64f, .44f), .95f, true);
                    sky = new SkyLook { zenith = new Color(.16f, .2f, .34f), horizon = new Color(.85f, .52f, .36f), ground = new Color(.08f, .06f, .05f), sunDir = new Vector3(.85f, .16f, .25f).normalized, sunCos = .9999f, sunColor = new Color(5f, 3f, 1.8f), haze = .8f, lightCol = Color.white };
                    fogColor = new Color(.55f, .44f, .4f); fogStart = 35; fogEnd = 260; break;
                case "day": case "afternoon":
                    ambSky = new Color(.5f, .56f, .66f); ambEq = new Color(.4f, .4f, .38f); ambGround = new Color(.18f, .16f, .13f);
                    key = DirLight("Sun", new Vector3(-.35f, .72f, .3f), new Color(1f, .93f, .8f), 1.25f, true);
                    sky = new SkyLook { zenith = new Color(.18f, .33f, .6f), horizon = new Color(.62f, .7f, .78f), ground = new Color(.12f, .11f, .09f), sunDir = new Vector3(-.35f, .72f, .3f).normalized, sunCos = .99995f, sunColor = new Color(8f, 7f, 6f), haze = .5f, lightCol = Color.white };
                    fogColor = new Color(.6f, .66f, .72f); fogStart = 70; fogEnd = 420; break;
                case "sunset":
                    ambSky = new Color(.34f, .3f, .36f); ambEq = new Color(.36f, .24f, .18f); ambGround = new Color(.12f, .08f, .06f);
                    key = DirLight("Sun", new Vector3(-.85f, .13f, .22f), new Color(1f, .52f, .26f), 1.05f, true);
                    sky = new SkyLook { zenith = new Color(.14f, .14f, .3f), horizon = new Color(.95f, .42f, .18f), ground = new Color(.07f, .05f, .04f), sunDir = new Vector3(-.85f, .13f, .22f).normalized, sunCos = .9999f, sunColor = new Color(6f, 3f, 1.2f), haze = .9f, lightCol = Color.white };
                    fogColor = new Color(.5f, .32f, .24f); fogStart = 40; fogEnd = 280; break;
                default: // night: cold moon, deep blue ambient, the lanterns and windows do the rest
                    { float mb = Options.F("moon", 1f); // world option "moon": night brightness (1 = default, open hill / shrine readable)
                    ambSky = new Color(.16f, .19f, .29f) * mb; ambEq = new Color(.12f, .135f, .19f) * mb; ambGround = new Color(.05f, .05f, .065f) * mb;
                    key = DirLight("Moon", new Vector3(.4f, .7f, -.5f), new Color(.6f, .7f, .95f), .85f * mb, true); }
                    if (!Options.Has("light_scale")) lightScale = 2.4f; // lanterns / candles carry the night
                    sky = new SkyLook { zenith = new Color(.004f, .006f, .016f), horizon = new Color(.025f, .03f, .06f), ground = new Color(.01f, .01f, .012f), sunDir = new Vector3(.4f, .7f, -.5f).normalized, sunCos = 1f, sunColor = Color.black, stars = .8f, haze = .4f, lightCol = Color.white };
                    fogColor = new Color(.025f, .03f, .05f); fogStart = 25; fogEnd = 170; break;
            }
            wideCam = new Vector3(0f, 4.5f, 16f); wideLook = new Vector3(0f, 1.2f, 0f);
        }

        /// <summary>{"do":"blast_door","open":true|false}: the round door rolls 3.6 m into its side chamber.</summary>
        public float BlastDoor(float t0, bool open, string owner)
        {
            if (!I.nodes.ContainsKey("blast_door")) return 0;
            AddMove("blast_door", t0, 4f, new Vector3(open ? 3.6f : -3.6f, 0, 0), new Vector3(0, 0, open ? 225 : -225), owner, true);
            return 4f;
        }
    }

    /// <summary>The ruined city street (vault7_city3.glb).</summary>
    public class CityGlbWorld : GlbWorld { }

    /// <summary>[village] The Ashen Village (ashen_village.glb): square + well, inn, houses, graveyard, burned granary, gate and
    /// road, hill path, shrine; interior sets (inn, council, miller, wren, garrick) east of the village with FRONT_ cutaway walls.</summary>
    public partial class VillageGlbWorld : GlbWorld
    {
        public string RawTime = "night";
        public override void Build(string t, int q) { RawTime = (t ?? "night").ToLowerInvariant(); base.Build(t, q); }
        protected virtual bool HasLife => true;   // [sandbox] the animals are placed for ashen_village only
        public override void Tick(float t) { base.Tick(t); if (HasLife) TickLife(t); } // [village] animals (VillageLife.cs)
    }
}
