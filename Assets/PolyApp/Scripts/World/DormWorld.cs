// DormWorld: a realistic little student dorm room, 100% procedural, lit realistically and cheap to render.
// Split across partial files: DormWorld.cs (API, helpers, materials), DormWorld.Shell.cs (walls, window, door, sky),
// DormWorld.Furniture.cs / DormWorld.Furniture2.cs (props), DormWorld.Lighting.cs (lights, probe, time of day).
//
// Coordinates: metres, Y up, floor y = 0. Room interior x -2.3..2.3, z -2.0..2.0, ceiling 2.7. Default camera looks from +Z to -Z.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PolyApp
{
    public partial class DormWorld : PolyWorld
    {
        // ------------------------------------------------------------ room constants
        const float RX = 2.3f;   // half width
        const float RZ = 2.0f;   // half depth
        const float RH = 2.7f;   // ceiling height

        // window in the back wall (z = -2.0)
        const float WinX0 = -0.1f, WinX1 = 1.4f, WinY0 = 1.05f, WinY1 = 2.15f;
        static readonly Vector3 WinCenter = new Vector3(0.65f, 1.6f, -2.0f);

        // sky quad outside the window
        const float SkyZ = -5f, SkyW = 8f, SkyH = 4f, SkyCY = 2f;

        // texture tile sizes (metres) -> uvTile argument of the box helpers
        const float TFloor = ProcTextures.FloorTileMetres;
        const float TWall = ProcTextures.WallTileMetres;
        const float TWood = ProcTextures.WoodTileMetres;
        const float TFab = ProcTextures.FabricTileMetres;

        string time = "day";
        int quality = 1;

        Transform rootStatic, rootDyn, rootLights;
        Shader litShader, unlitShader;
        readonly List<Object> owned = new List<Object>();

        struct Spot { public Vector3 pos; public float yaw; public Spot(Vector3 p, float y) { pos = p; yaw = y; } }
        readonly Dictionary<string, Spot> landmarks = new Dictionary<string, Spot>();
        readonly Dictionary<string, Spot> seats = new Dictionary<string, Spot>();
        readonly List<string> nameList = new List<string>();

        int BevSeg { get { return quality >= 2 ? 3 : (quality == 1 ? 2 : 1); } }
        int RadSeg { get { return quality >= 2 ? 32 : (quality == 1 ? 24 : 14); } }

        // ------------------------------------------------------------ PolyWorld API
        static string Norm(string n)
        {
            return (n ?? "").Trim().ToLowerInvariant().Replace(' ', '_');
        }

        static string LandmarkAlias(string n)
        {
            switch (n)
            {
                case "middle": case "centre": case "room": return "center";
                case "shelf": case "bookcase": case "books": return "bookshelf";
                case "closet": case "cupboard": return "wardrobe";
                case "table": case "workspace": return "desk";
                case "bedside": return "bed";
                default: return n;
            }
        }

        public override bool TryGetLandmark(string name, out Vector3 position, out float yawDeg)
        {
            string n = LandmarkAlias(Norm(name));
            Spot s;
            if (landmarks.TryGetValue(n, out s)) { position = s.pos; yawDeg = s.yaw; return true; }
            if (seats.TryGetValue(n, out s)) // allow walking "to" a seat: stand in front of it
            {
                position = new Vector3(s.pos.x, 0f, s.pos.z); yawDeg = s.yaw; return true;
            }
            position = new Vector3(0f, 0f, 0.6f); yawDeg = 0f;
            return false;
        }

        public override bool TryGetSeat(string name, out Vector3 hipPosition, out float yawDeg)
        {
            string n = Norm(name);
            if (n == "chair" || n == "desk" || n == "office_chair") n = "desk_chair";
            if (n == "bed_edge" || n == "bedside") n = "bed";
            Spot s;
            if (seats.TryGetValue(n, out s)) { hipPosition = s.pos; yawDeg = s.yaw; return true; }
            hipPosition = new Vector3(0f, 0.5f, 0f); yawDeg = 0f;
            return false;
        }

        public override IEnumerable<string> Names { get { return nameList; } }

        public override Rect WalkArea
        {
            get { return new Rect(-RX + 0.35f, -RZ + 0.35f, 2f * RX - 0.7f, 2f * RZ - 0.7f); }
        }

        public override void DefaultWide(out Vector3 cameraPos, out Vector3 lookAt)
        {
            cameraPos = new Vector3(0f, 1.55f, 1.9f);
            lookAt = new Vector3(0f, 1.0f, -0.6f);
        }

        void RegisterSpots()
        {
            landmarks.Clear(); seats.Clear(); nameList.Clear();
            landmarks["center"] = new Spot(new Vector3(0f, 0f, 0.6f), 0f);
            landmarks["front"] = new Spot(new Vector3(0f, 0f, 1.4f), 0f);
            landmarks["bed"] = new Spot(new Vector3(-1.2f, 0f, -0.65f), 180f);          // beside the bed, facing it
            landmarks["desk"] = new Spot(new Vector3(0.85f, 0f, -0.98f), 180f);          // left of the chair, facing the desk
            landmarks["window"] = new Spot(new Vector3(0.3f, 0f, -1.25f), 180f);         // in front of the window, facing it
            landmarks["door"] = new Spot(new Vector3(1.75f, 0f, 1.0f), 90f);             // inside the door, facing it
            landmarks["wardrobe"] = new Spot(new Vector3(-1.3f, 0f, 0.85f), 270f);       // facing the wardrobe (left wall)
            landmarks["bookshelf"] = new Spot(new Vector3(1.55f, 0f, -0.35f), 90f);      // facing the bookshelf (right wall)
            seats["desk_chair"] = new Spot(new Vector3(1.29f, 0.58f, -0.95f), 180f);    // hips, facing the desk
            seats["bed"] = new Spot(new Vector3(-1.15f, 0.65f, -1.28f), 0f);            // hips, on the bed edge facing into the room
            string[] order = { "center", "front", "bed", "desk", "window", "door", "wardrobe", "bookshelf" };
            foreach (var o in order) nameList.Add(o);
            nameList.Add("desk_chair");
            nameList.Add("chair");
        }

        // ------------------------------------------------------------ build
        public override void Build(string timeOfDay, int q)
        {
            time = NormTime(timeOfDay);
            quality = Mathf.Clamp(q, 0, 2);
            ClearAll();
            ProcTextures.Quality = quality;

            litShader = FindShader("Universal Render Pipeline/Lit", "Universal Render Pipeline/Simple Lit", "Standard");
            unlitShader = FindShader("Universal Render Pipeline/Unlit", "Unlit/Texture", "Sprites/Default");

            rootStatic = NewChild("Static");
            rootDyn = NewChild("Dynamic");
            rootLights = NewChild("Lights");

            RegisterSpots();
            BuildMaterials();
            BuildShell();
            BuildBed();
            BuildDesk();
            BuildChair();
            BuildShelf();
            BuildWardrobe();
            BuildDecor();
            BuildCurtains();
            BuildSky();
            BuildLights();
            ApplyTime(time);

            if (quality >= 1)
            {
                try { StaticBatchingUtility.Combine(rootStatic.gameObject); }
                catch (System.Exception e) { Debug.LogWarning("DormWorld: static batching skipped: " + e.Message); }
            }
            RenderProbeNow();
        }

        public override void SetTime(string timeOfDay)
        {
            string t = NormTime(timeOfDay);
            if (rootLights == null) { time = t; return; }
            time = t;
            ApplyTime(time);
            RenderProbeNow();
        }

        static string NormTime(string t)
        {
            t = Norm(t);
            if (t == "sunset" || t == "dusk" || t == "evening" || t == "golden") return "sunset";
            if (t == "night" || t == "midnight") return "night";
            return "day";
        }

        void ClearAll()
        {
            if (rootStatic != null) KillObj(rootStatic.gameObject);
            if (rootDyn != null) KillObj(rootDyn.gameObject);
            if (rootLights != null) KillObj(rootLights.gameObject);
            rootStatic = rootDyn = rootLights = null;
            for (int i = 0; i < owned.Count; i++) if (owned[i] != null) KillObj(owned[i]);
            owned.Clear();
            curtains.Clear();
            sun = null; skyFill = null; bounce = null; ceilingLight = null; lampLight = null; laptopLight = null; probe = null;
        }

        static void KillObj(Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Destroy(o); else DestroyImmediate(o);
        }

        void OnDestroy()
        {
            for (int i = 0; i < owned.Count; i++) if (owned[i] != null) Destroy(owned[i]);
            owned.Clear();
        }

        Transform NewChild(string n)
        {
            var go = new GameObject(n);
            go.transform.SetParent(transform, false);
            return go.transform;
        }

        static Shader FindShader(params string[] names)
        {
            for (int i = 0; i < names.Length; i++)
            {
                var s = Shader.Find(names[i]);
                if (s != null) return s;
            }
            return Shader.Find("Hidden/InternalErrorShader");
        }

        // ------------------------------------------------------------ geometry helpers
        GameObject Mk(Transform parent, string nm, Mesh mesh, Material mat, Vector3 pos, Quaternion rot,
            ShadowCastingMode cast = ShadowCastingMode.On, bool receive = true)
        {
            var go = new GameObject(nm);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = cast;
            mr.receiveShadows = receive;
            mr.lightProbeUsage = LightProbeUsage.Off;
            owned.Add(mesh);
            return go;
        }

        /// <summary>Bevelled box at a centre (parent space).</summary>
        GameObject Bx(Transform parent, string nm, Vector3 c, Vector3 size, float bevel, Material mat, float uvTile,
            ShadowCastingMode cast = ShadowCastingMode.On)
        {
            return BxR(parent, nm, c, size, bevel, mat, uvTile, Quaternion.identity, cast);
        }

        GameObject BxR(Transform parent, string nm, Vector3 c, Vector3 size, float bevel, Material mat, float uvTile, Quaternion rot,
            ShadowCastingMode cast = ShadowCastingMode.On)
        {
            var mesh = MeshKit.Box(size, bevel, BevSeg, 1f / Mathf.Max(0.01f, uvTile), c, nm);
            return Mk(parent, nm, mesh, mat, c, rot, cast, true);
        }

        GameObject Soft(Transform parent, string nm, Vector3 c, Vector3 size, float bevel, float domeTop, float domeBottom, float wobble,
            Material mat, Quaternion rot, int seed = 1, ShadowCastingMode cast = ShadowCastingMode.On)
        {
            var mesh = MeshKit.Cushion(size, bevel, domeTop, domeBottom, wobble, quality >= 2 ? 6 : (quality == 1 ? 5 : 3), 1f / TFab, Vector3.zero, seed, nm);
            return Mk(parent, nm, mesh, mat, c, rot, cast, true);
        }

        /// <summary>Cylinder whose base centre is at 'basePos'.</summary>
        GameObject Cyl(Transform parent, string nm, Vector3 basePos, float radius, float height, float bevel, Material mat,
            Quaternion rot, ShadowCastingMode cast = ShadowCastingMode.On)
        {
            var mesh = MeshKit.Cylinder(radius, height, RadSeg, bevel, 2, 4f, true, true, nm);
            return Mk(parent, nm, mesh, mat, basePos, rot, cast, true);
        }

        /// <summary>Thin rod between two points.</summary>
        GameObject Rod(Transform parent, string nm, Vector3 a, Vector3 b, float radius, Material mat, ShadowCastingMode cast = ShadowCastingMode.On)
        {
            Vector3 d = b - a;
            float len = d.magnitude;
            var rot = Quaternion.FromToRotation(Vector3.up, d / Mathf.Max(1e-5f, len));
            return Cyl(parent, nm, a, radius, len, 0f, mat, rot, cast);
        }

        // ------------------------------------------------------------ materials
        Material Lit(string nm, Color color, float smooth, float metal = 0f, Texture2D alb = null, Texture2D nrm = null, float bump = 1f)
        {
            var m = new Material(litShader);
            m.name = "Dorm_" + nm;
            m.SetColor("_BaseColor", color);
            m.SetColor("_Color", color);
            m.SetFloat("_Smoothness", smooth);
            m.SetFloat("_Glossiness", smooth);
            m.SetFloat("_Metallic", metal);
            if (alb != null) { m.SetTexture("_BaseMap", alb); m.SetTexture("_MainTex", alb); }
            if (nrm != null)
            {
                m.SetTexture("_BumpMap", nrm);
                m.SetFloat("_BumpScale", bump);
                m.EnableKeyword("_NORMALMAP");
            }
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            owned.Add(m);
            return m;
        }

        static void SetEmission(Material m, Color hdr, Texture2D map = null)
        {
            if (m == null) return;
            m.SetColor("_EmissionColor", hdr);
            if (map != null) m.SetTexture("_EmissionMap", map);
            if (hdr.maxColorComponent > 0.001f) m.EnableKeyword("_EMISSION"); else m.DisableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }

        static Color Srgb(float r, float g, float b) { return new Color(r, g, b, 1f); }

        Material mFloor, mWall, mWallFront, mCeiling, mTrim, mDeskWood, mBedWood, mWardrobe, mShelfWood, mDoorWood;
        Material mMetalDark, mChrome, mPlasticBlack, mChairFabric, mMattress, mDuvet, mPillow, mBlanket, mCushionRust, mCurtain;
        Material mRug, mRugEdge, mLaptop, mKeyboard, mScreen, mLampBody, mLampShade, mCeilGlass, mBulb, mMug, mCoffee;
        Material mLeaf, mPot, mSoil, mBooks, mPosterA, mPosterB, mPosterFrame, mNotebook, mSky, mSwitch, mRodMetal;

        void BuildMaterials()
        {
            Texture2D fa, fn, wa, wn, da, dn, ba, bn, ra, rn;
            ProcTextures.Floor(out fa, out fn);
            ProcTextures.Wall(out wa, out wn);
            ProcTextures.Wood(out da, out dn);
            ProcTextures.Fabric(out ba, out bn);
            ProcTextures.Rug(out ra, out rn);

            mFloor = Lit("Floor", Color.white, 0.46f, 0f, fa, fn, 1f);
            Color wallC = Srgb(0.95f, 0.91f, 0.82f);
            mWall = Lit("Wall", wallC, 0.07f, 0f, wa, wn, 0.55f);
            mWallFront = Lit("WallFront", wallC, 0.07f, 0f, wa, wn, 0.55f);
            mCeiling = Lit("Ceiling", Srgb(0.97f, 0.96f, 0.94f), 0.05f, 0f, wa, wn, 0.4f);
            mTrim = Lit("Trim", Srgb(0.93f, 0.92f, 0.89f), 0.38f);
            mDeskWood = Lit("DeskWood", Srgb(0.96f, 0.80f, 0.60f), 0.34f, 0f, da, dn, 0.8f);
            mBedWood = Lit("BedWood", Srgb(0.78f, 0.52f, 0.32f), 0.36f, 0f, da, dn, 0.8f);
            mWardrobe = Lit("Wardrobe", Srgb(0.93f, 0.90f, 0.84f), 0.32f, 0f, da, dn, 0.5f);
            mShelfWood = Lit("ShelfWood", Srgb(0.88f, 0.68f, 0.46f), 0.32f, 0f, da, dn, 0.8f);
            mDoorWood = Lit("DoorWood", Srgb(0.80f, 0.60f, 0.40f), 0.34f, 0f, da, dn, 0.8f);
            mMetalDark = Lit("MetalDark", Srgb(0.18f, 0.18f, 0.20f), 0.55f, 0.9f);
            mChrome = Lit("Chrome", Srgb(0.80f, 0.80f, 0.82f), 0.8f, 1f);
            mPlasticBlack = Lit("PlasticBlack", Srgb(0.05f, 0.05f, 0.06f), 0.42f);
            mChairFabric = Lit("ChairFabric", Srgb(0.17f, 0.20f, 0.26f), 0.12f, 0f, ba, bn, 1f);
            mMattress = Lit("Mattress", Srgb(0.84f, 0.85f, 0.90f), 0.08f, 0f, ba, bn, 0.8f);
            mDuvet = Lit("Duvet", Srgb(0.88f, 0.83f, 0.72f), 0.08f, 0f, ba, bn, 1f);
            mPillow = Lit("Pillow", Srgb(0.93f, 0.93f, 0.95f), 0.08f, 0f, ba, bn, 0.9f);
            mBlanket = Lit("Blanket", Srgb(0.17f, 0.46f, 0.50f), 0.06f, 0f, ba, bn, 1.2f);
            mCushionRust = Lit("CushionRust", Srgb(0.75f, 0.35f, 0.22f), 0.08f, 0f, ba, bn, 1f);
            mCurtain = Lit("Curtain", Srgb(0.66f, 0.73f, 0.60f), 0.05f, 0f, ba, bn, 0.8f);
            mRug = Lit("Rug", Color.white, 0.04f, 0f, ra, rn, 1f);
            mRugEdge = Lit("RugEdge", Srgb(0.45f, 0.21f, 0.15f), 0.03f);
            mLaptop = Lit("Laptop", Srgb(0.74f, 0.75f, 0.78f), 0.55f, 0.9f);
            mKeyboard = Lit("Keyboard", Color.white, 0.3f, 0f, ProcTextures.KeyboardTex());
            mScreen = Lit("Screen", Srgb(0.02f, 0.02f, 0.025f), 0.85f);
            SetEmission(mScreen, Color.black, ProcTextures.ScreenTex());
            mLampBody = Lit("LampBody", Srgb(0.90f, 0.90f, 0.87f), 0.5f, 0.3f);
            mLampShade = Lit("LampShade", Srgb(0.92f, 0.90f, 0.85f), 0.35f);
            mCeilGlass = Lit("CeilingGlass", Srgb(0.95f, 0.94f, 0.90f), 0.65f);
            mBulb = Lit("Bulb", Srgb(1f, 0.95f, 0.85f), 0.5f);
            mMug = Lit("Mug", Srgb(0.84f, 0.26f, 0.20f), 0.75f);
            mCoffee = Lit("Coffee", Srgb(0.12f, 0.06f, 0.03f), 0.85f);
            mLeaf = Lit("Leaf", Srgb(0.20f, 0.46f, 0.18f), 0.38f);
            mPot = Lit("Pot", Srgb(0.72f, 0.36f, 0.24f), 0.18f);
            mSoil = Lit("Soil", Srgb(0.13f, 0.09f, 0.07f), 0.05f);
            mBooks = Lit("Books", Color.white, 0.28f, 0f, ProcTextures.BookAtlas());
            mPosterA = Lit("PosterA", Color.white, 0.18f, 0f, ProcTextures.Poster(0));
            mPosterB = Lit("PosterB", Color.white, 0.18f, 0f, ProcTextures.Poster(1));
            mPosterFrame = Lit("PosterFrame", Srgb(0.94f, 0.93f, 0.90f), 0.3f);
            mNotebook = Lit("Notebook", Srgb(0.16f, 0.42f, 0.46f), 0.25f, 0f, ba, bn, 0.6f);
            mSwitch = Lit("Switch", Srgb(0.94f, 0.94f, 0.92f), 0.4f);
            mRodMetal = Lit("RodMetal", Srgb(0.25f, 0.22f, 0.20f), 0.5f, 0.8f);

            // sky: unlit so it is a clean bright backdrop (HDR tint > 1 for bloom)
            mSky = new Material(unlitShader);
            mSky.name = "Dorm_Sky";
            owned.Add(mSky);
        }
    }
}
