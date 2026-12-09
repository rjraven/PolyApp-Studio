// [rooms] One cheap room per era for "Who made the first game?" (no scene shares a world). Each era room is a PLAIN room
// (EraRoom base: walls / floor / ceiling + one sign) with its own shape, materials and light colour, plus only the piece the
// scene needs; the era machine itself is a prop put "at" the machine place. mit_kludge keeps the full lab (LabWorld).
//   dumont_lab      1947 New Jersey workshop: small, low, red brick, plank floor, factory window (daylight) + tungsten lamps,
//                   one workbench with TV sets                                                                machine: crt
//   cne_hall        1950 Toronto fair at evening: tall red/cream striped canvas walls, dark boardwalk, navy ceiling,
//                   strings of warm bulbs                                                                     machine: bertie
//   festival_hall   1951 London pavilion: white walls, glowing glass roof, slim white columns, polished pale floor,
//                   cool daylight, the NIMROD cabinet (built in)                                             machine: nimrod
//   edsac_room      1952 Cambridge: long NARROW low room, glowing valve racks down both walls, dark wood floor, pipes,
//                   one desk with phone + small CRT at the back left, dim warm light                          machine: edsac
//   brookhaven_hall 1958 lab gymnasium: honey sports floor + court lines, buff block walls, green dado, high windows,
//                   bright neutral light, blue VISITORS' DAY banner                                          machine: tennis
//   mit_kludge      1962 MIT "kludge room": the classic lab look (tiles, fluorescent panels, tape drives)     machine: pdp1
// Every room has the base places (center, middle, left, right, back, front) + "<machine>" = where its machine stands (put the
// prop "at" it) + "<machine>_spot" = a standing place beside it, facing it (also "machine" / "machine_spot").
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public static class EraRooms
    {
        public static readonly string[] Names = { "dumont_lab", "cne_hall", "festival_hall", "edsac_room", "brookhaven_hall", "mit_kludge" };

        /// <summary>Preset aliases -> room name (null = not an era room).</summary>
        public static string Norm(string p)
        {
            switch (p)
            {
                case "dumont_lab": case "dumont": case "lab47": return "dumont_lab";
                case "cne_hall": case "cne": case "bertie_hall": return "cne_hall";
                case "festival_hall": case "festival": case "festival_of_britain": case "nimrod_hall": return "festival_hall";
                case "edsac_room": case "edsac": case "cambridge": case "math_lab": return "edsac_room";
                case "brookhaven_hall": case "brookhaven": case "visitors_day": return "brookhaven_hall";
                case "mit_kludge": case "kludge_room": case "mit": case "kludge": return "mit_kludge";
                case "hospital_room": case "hospital": case "ward": return "hospital_room";        // [flashback rooms]
                case "living_room": case "livingroom": case "apartment": return "living_room";
            }
            return null;
        }

        /// <summary>Which base the room is (ambience: hall murmur / machine hum).</summary>
        public static string Base(string p)
        {
            switch (p)
            {
                case "cne_hall": case "festival_hall": case "brookhaven_hall": return "expo";
                case "dumont_lab": case "edsac_room": case "mit_kludge": return "lab";
            }
            return p;
        }

        public static PolyWorld Add(GameObject go, string p)
        {
            switch (p)
            {
                case "dumont_lab": return go.AddComponent<DumontLabWorld>();
                case "cne_hall": return go.AddComponent<CneHallWorld>();
                case "festival_hall": return go.AddComponent<FestivalHallWorld>();
                case "edsac_room": return go.AddComponent<EdsacRoomWorld>();
                case "brookhaven_hall": return go.AddComponent<BrookhavenHallWorld>();
                case "mit_kludge": return go.AddComponent<MitKludgeWorld>();
                case "hospital_room": case "hospital": case "ward": return go.AddComponent<HospitalRoomWorld>();     // [flashback rooms]
                case "living_room": case "livingroom": case "apartment": return go.AddComponent<LivingRoomWorld>();
            }
            return null;
        }

        /// <summary>"name" = the machine's floor spot, "name_spot" = standing beside it (facing it). Same for "machine".</summary>
        public static void Machine(System.Action<string, float, float, float> spot, string name, float mx, float mz, float sx, float sz)
        {
            float yaw = Mathf.Atan2(mx - sx, mz - sz) * Mathf.Rad2Deg;
            spot(name, mx, mz, 0); spot("machine", mx, mz, 0);
            spot(name + "_spot", sx, sz, yaw); spot("machine_spot", sx, sz, yaw);
        }

        /// <summary>Emissive grid of small lamps (valves, light panels) redrawn by a pattern function of (x, y, step).</summary>
        public static Texture2D LampGrid(int w, int h, int cell, Color on, Color off, int step, System.Func<int, int, int, bool> lit, PixCanvas reuse = null)
        {
            var c = reuse ?? new PixCanvas(w, h, true) { additive = false };
            c.Clear(new Color(0.05f, 0.05f, 0.06f));
            for (int y = 1, j = 0; y + cell - 1 < h; y += cell, j++)
                for (int x = 1, i = 0; x + cell - 1 < w; x += cell, i++)
                    c.Rect(x, y, x + cell - 2, y + cell - 2, lit(i, j, step) ? on : off);
            c.Apply();
            return c.tex;
        }

        // ---------------------------------------------------------------- cached procedural textures (shared by every build)
        static readonly Dictionary<string, Texture2D> cache = new Dictionary<string, Texture2D>();
        static Texture2D Gen(string key, System.Func<int, int, Color> f)
        {
            if (cache.TryGetValue(key, out var t) && t != null) return t;
            t = new Texture2D(256, 256, TextureFormat.RGBA32, true, false) { name = key, wrapMode = TextureWrapMode.Repeat, anisoLevel = 4 };
            var px = new Color32[256 * 256];
            for (int y = 0; y < 256; y++) for (int x = 0; x < 256; x++) { var c = f(x, y); c.a = 1; px[y * 256 + x] = c; }
            t.SetPixels32(px); t.Apply(true, true); cache[key] = t; return t;
        }
        /// <summary>Running-bond brick: 4 bricks across, 8 courses up, mortar lines, per-brick tone.</summary>
        public static Texture2D Brick(string key, Color a, Color b, Color mortar) => Gen("brick|" + key, (x, y) =>
        {
            int row = y / 32; int xo = (x + (row & 1) * 32) & 255; int col = xo / 64;
            if (y % 32 < 3 || xo % 64 < 3) return mortar;
            float h = HistKit.Hash(col + row * 17, 5);
            var c = Color.Lerp(a, b, h); float k = (Mathf.PerlinNoise(x * 0.09f, y * 0.09f) - 0.5f) * 0.08f;
            return new Color(c.r + k, c.g + k, c.b + k);
        });
        /// <summary>Vertical stripes (n pairs across), slight canvas noise.</summary>
        public static Texture2D Stripes(string key, Color a, Color b, int n) => Gen("stripes|" + key, (x, y) =>
        {
            var c = ((x * n * 2 / 256) & 1) == 0 ? a : b; float k = (Mathf.PerlinNoise(x * 0.2f, y * 0.03f) - 0.5f) * 0.06f;
            return new Color(c.r + k, c.g + k, c.b + k);
        });
        /// <summary>Window panes: a frame grid (cols x rows) with bright panes (used as base + emission map).</summary>
        public static Texture2D Panes(string key, Color pane, Color frame, int cols, int rows) => Gen("panes|" + key, (x, y) =>
        {
            int cw = 256 / cols, rh = 256 / rows;
            if (x % cw < 6 || y % rh < 6 || x > 249 || y > 249) return frame;
            float k = (y % rh) / (float)rh * 0.12f; return new Color(pane.r - k, pane.g - k, pane.b - k * 0.5f);
        });
    }

    // ==================================================================== plain era room base
    public abstract class EraRoom : HistWorld
    {
        protected float x0, x1, z0, z1, H;
        /// <summary>The shell: floor / ceiling / 4 walls, walk area inside it, the wide shot from the front looking at the back.</summary>
        protected void Shell(float halfW, float back, float frontZ, float h, Material floor, Vector2 floorTile, Material wall, float wallTile, Material ceil)
        {
            x0 = -halfW; x1 = halfW; z0 = back; z1 = frontZ; H = h;
            useSky = false; fog = false;
            Room(x0, x1, z0, z1, H, floor, floorTile, wall, wallTile, ceil);
            walk = new Rect(x0 + 0.8f, z0 + 1.2f, (x1 - x0) - 1.6f, Mathf.Min(8f, (z1 - z0) - 2.6f));
            wideCam = new Vector3(0.5f, 1.7f, Mathf.Min(5.6f, z1 - 1.2f)); wideLook = new Vector3(0, 1.3f, -3f);
        }
        protected Material GlowTex(Color baseC, Texture tex, Color emission) { var m = Own(HistKit.Lit(baseC, 0.2f, 0, tex, emission, tex)); return m; }
        /// <summary>A text sign on the back wall (or at pos/yaw), letters scale with the text length.</summary>
        protected void WallSign(string text, Color bg, Color fg, Color? edge, Vector3 pos, float yaw = 0, float h = 0.42f, string text2 = null)
        {
            float len = Mathf.Max(text.Length, text2 != null ? text2.Length : 0);
            float w = Mathf.Max(1.6f, len * h * (text2 != null ? 0.22f : 0.36f));
            var tex = text2 != null ? SignTex.Make(Mathf.RoundToInt(64 * w / h), 128, bg, fg, 5, edge, text, text2)
                                    : SignTex.Make(Mathf.RoundToInt(48 * w / h), 48, bg, fg, 3, edge, text);
            owned.Add(tex);
            Panel("Sign", w, h, pos, yaw, Mat(Color.white, 0.2f, 0, tex));
        }
        protected void Amb(Color sky, Color eq, Color ground) { ambSky = sky; ambEq = eq; ambGround = ground; }
    }

    // ==================================================================== 1947 DuMont workshop (small, brick, daylight + tungsten)
    public class DumontLabWorld : EraRoom
    {
        protected override void BuildSet()
        {
            EraRooms.Machine(Spot, "crt", 2.4f, -0.7f, 1.45f, -0.35f);
            Spot("bench", -2.6f, -2.7f, 180);
            var floor = Mat(HistKit.Srgb(150, 110, 76), 0.35f, 0, HistKit.Wood("dumontfloor", HistKit.Srgb(156, 112, 74), HistKit.Srgb(92, 62, 38), 6, false));
            var wall = Mat(Color.white, 0.1f, 0, EraRooms.Brick("dumont", HistKit.Srgb(150, 62, 44), HistKit.Srgb(122, 48, 36), HistKit.Srgb(170, 160, 146)));
            var ceil = Mat(HistKit.Srgb(84, 70, 58), 0.1f, 0, HistKit.Wood("dumontceil", HistKit.Srgb(96, 78, 60), HistKit.Srgb(58, 44, 32), 8, true));
            Shell(4.8f, -4.0f, 7.0f, 3.0f, floor, new Vector2(1.5f, 1.5f), wall, 1.6f, ceil);
            // big factory windows: left wall + back right (bright panes = daylight)
            var win = GlowTex(Color.white, EraRooms.Panes("dumont", new Color(0.86f, 0.92f, 0.98f), new Color(0.12f, 0.13f, 0.12f), 4, 4), new Color(1.25f, 1.32f, 1.4f));
            Panel("Window", 3.2f, 1.9f, new Vector3(x0 + 0.01f, 1.65f, -1.0f), 90, win);
            Panel("Window", 2.2f, 1.9f, new Vector3(2.6f, 1.65f, z0 + 0.01f), 0, win);
            // one workbench against the back wall (left) with two TV sets + a work lamp
            var wood = Mat(HistKit.Srgb(110, 74, 46), 0.4f, 0, HistKit.Wood("dumontbench", HistKit.Srgb(124, 84, 52), HistKit.Srgb(70, 44, 26), 5, true));
            var metal = Mat(HistKit.Srgb(70, 76, 72), 0.4f, 0.3f);
            var veneer = Mat(HistKit.Srgb(92, 60, 36), 0.55f);
            var screen = Glow(new Color(0.55f, 0.85f, 0.65f), 1.2f);
            var b = new GameObject("Workbench").transform; b.SetParent(R, false); b.localPosition = new Vector3(-2.6f, 0, z0 + 0.45f);
            Box("BenchTop", new Vector3(2.6f, 0.06f, 0.8f), new Vector3(0, 0.78f, 0), wood, 0, true, 0.01f, b);
            Box("BenchBody", new Vector3(2.5f, 0.72f, 0.7f), new Vector3(0, 0.37f, -0.02f), metal, 0, true, 0.01f, b);
            for (int i = 0; i < 2; i++)
            {
                float x = -0.7f + i * 0.9f;
                Box("TVSet", new Vector3(0.52f, 0.44f, 0.46f), new Vector3(x, 1.03f, -0.05f), veneer, 0, true, 0.02f, b);
                Mesh("TVScreen", HistKit.Disc(28), new Vector3(x - 0.06f, 1.05f, 0.181f), Quaternion.Euler(0, 180, 0), new Vector3(0.16f, 0.13f, 1), screen, false, b);
            }
            var lampMat = Glow(new Color(1f, 0.72f, 0.4f), 3f);
            Cyl("Cord", 0.008f, 0.9f, new Vector3(-2.0f, H - 0.9f, z0 + 0.6f), metal, false, 6);
            var shade = MeshKit.Lathe(new[] { new Vector2(0.22f, 0), new Vector2(0.07f, 0.18f), new Vector2(0.001f, 0.2f) }, 16); owned.Add(shade);
            Mesh("Shade", shade, new Vector3(-2.0f, H - 1.1f, z0 + 0.6f), Quaternion.identity, Vector3.one, Mat(HistKit.Srgb(40, 60, 46), 0.5f, 0.3f), false);
            Mesh("Bulb", HistKit.Ball(10), new Vector3(-2.0f, H - 1.1f, z0 + 0.6f), Quaternion.identity, Vector3.one * 0.06f, lampMat, false);
            WallSign("DU MONT LABORATORIES", HistKit.Srgb(36, 58, 44), HistKit.Srgb(236, 222, 180), HistKit.Srgb(236, 222, 180), new Vector3(-0.6f, 2.5f, z0 + 0.02f), 0, 0.34f);
            // light: cool daylight through the windows (key, from the left) + warm tungsten work lamps
            key = DirLight("Key", new Vector3(-0.7f, 0.55f, 0.25f), new Color(0.88f, 0.94f, 1f), 1.1f, true);
            DirLight("Fill", new Vector3(0.3f, 0.3f, 1f), new Color(1f, 0.82f, 0.64f), 0.3f, false);
            PointLight("WorkLamp", new Vector3(-2.0f, H - 1.25f, z0 + 0.8f), new Color(1f, 0.66f, 0.36f), 2.4f, 4.5f);
            PointLight("Tungsten", new Vector3(1.5f, H - 0.4f, 0.5f), new Color(1f, 0.68f, 0.4f), 1.6f, 7f);
            Amb(new Color(0.46f, 0.42f, 0.4f), new Color(0.42f, 0.32f, 0.26f), new Color(0.26f, 0.18f, 0.13f));
        }
    }

    // ==================================================================== 1950 CNE fair (evening, striped canvas, string lights)
    public class CneHallWorld : EraRoom
    {
        protected override void BuildSet()
        {
            Spot("booth", 1.4f, -0.6f, -20);
            EraRooms.Machine(Spot, "bertie", 3.9f, -2.0f, 2.1f, -1.0f);
            var floor = Mat(HistKit.Srgb(170, 130, 92), 0.25f, 0, HistKit.Wood("cneboard2", HistKit.Srgb(178, 134, 92), HistKit.Srgb(96, 68, 44), 8, true));
            var wall = Mat(Color.white, 0.15f, 0, EraRooms.Stripes("cne", HistKit.Srgb(176, 30, 36), HistKit.Srgb(238, 228, 206), 4));
            var ceil = Mat(HistKit.Srgb(22, 26, 48), 0.1f);
            Shell(8.5f, -5.5f, 8.5f, 5.2f, floor, new Vector2(2f, 2f), wall, 2.4f, ceil);
            // strings of warm bulbs across the canopy (zig-zag, sagging)
            var bulb = Glow(new Color(1f, 0.78f, 0.42f), 4f);
            var ball = HistKit.Ball(8);
            void String(Vector3 a, Vector3 c, int n)
            {
                for (int i = 0; i < n; i++)
                {
                    float u = (i + 0.5f) / n; var p = Vector3.Lerp(a, c, u); p.y -= Mathf.Sin(u * Mathf.PI) * 0.7f;
                    Mesh("Bulb", ball, p, Quaternion.identity, Vector3.one * 0.06f, bulb, false);
                }
            }
            for (int s = 0; s < 4; s++) String(new Vector3(x0 + 0.1f, 4.7f, z0 + 0.8f + s * 3.0f), new Vector3(x1 - 0.1f, 4.7f, z0 + 2.2f + s * 3.0f), 24);
            WallSign("CANADIAN NATIONAL EXHIBITION", HistKit.Srgb(24, 30, 60), HistKit.Srgb(255, 214, 110), HistKit.Srgb(255, 214, 110), new Vector3(-1.4f, 4.0f, z0 + 0.02f), 0, 1.1f, "TORONTO 1950");
            // light: evening, warm bulbs over a deep blue dusk ambient
            key = DirLight("Key", new Vector3(0.35f, 0.8f, 0.45f), new Color(1f, 0.7f, 0.42f), 0.75f, true);
            DirLight("Fill", new Vector3(-0.4f, 0.3f, 1f), new Color(0.45f, 0.5f, 0.9f), 0.35f, false);
            PointLight("Bulbs1", new Vector3(-2.5f, 4.0f, 0.5f), new Color(1f, 0.72f, 0.4f), 2.2f, 10f);
            PointLight("Bulbs2", new Vector3(3.0f, 4.0f, -1.5f), new Color(1f, 0.72f, 0.4f), 2.4f, 10f);
            Amb(new Color(0.22f, 0.24f, 0.4f), new Color(0.3f, 0.24f, 0.24f), new Color(0.16f, 0.12f, 0.1f));
        }
    }

    // ==================================================================== 1951 Festival of Britain pavilion (white, glass roof)
    public class FestivalHallWorld : EraRoom
    {
        protected override void BuildSet()
        {
            Spot("booth", 1.4f, -0.6f, -20);
            EraRooms.Machine(Spot, "nimrod", 3.0f, -3.6f, 1.6f, -1.6f);
            var floor = Mat(HistKit.Srgb(214, 216, 214), 0.85f, 0, HistKit.Tiles("festfloor", HistKit.Srgb(222, 224, 222), HistKit.Srgb(200, 206, 212), HistKit.Srgb(170, 174, 178), 2, true, 0.02f));
            var wall = Mat(Color.white, 0.2f, 0, HistKit.Noise("festwall", HistKit.Srgb(240, 240, 236), HistKit.Srgb(226, 232, 238)));
            var roof = GlowTex(Color.white, EraRooms.Panes("festroof", new Color(0.9f, 0.95f, 1f), new Color(0.32f, 0.34f, 0.38f), 4, 4), new Color(0.9f, 0.95f, 1.05f));
            Shell(9f, -6f, 8.5f, 6.0f, floor, new Vector2(0.5f, 0.5f), wall, 3f, roof);
            roof.SetTextureScale("_BaseMap", new Vector2(4.5f, 3.6f));
            // slim white columns + a pale blue band along the back wall
            var col = Mat(HistKit.Srgb(246, 246, 244), 0.4f);
            foreach (var x in new[] { -6.5f, -2.0f, 6.5f }) Cyl("Column", 0.09f, H, new Vector3(x, 0, z0 + 1.6f), col, true, 14);
            Box("WainBand", new Vector3(x1 - x0, 0.9f, 0.04f), new Vector3(0, 0.45f, z0 + 0.03f), Mat(HistKit.Srgb(150, 186, 210), 0.3f), 0, false);
            WallSign("FESTIVAL OF BRITAIN", HistKit.Srgb(246, 246, 242), HistKit.Srgb(24, 40, 96), HistKit.Srgb(200, 30, 40), new Vector3(-3.4f, 4.0f, z0 + 0.02f), 0, 1.1f, "EXHIBITION OF SCIENCE 1951");
            // NIMROD: a long grey cabinet with the light panel (4 heaps of lamps) + a sloped control desk in front
            var n = new GameObject("Nimrod").transform; n.SetParent(R, false); n.localPosition = new Vector3(3.0f, 0, -3.6f); n.localRotation = Quaternion.Euler(0, -12, 0);
            var grey = Mat(HistKit.Srgb(150, 156, 160), 0.4f, 0.2f);
            var dark = Mat(HistKit.Srgb(40, 44, 50), 0.4f, 0.2f);
            Box("NimCabinet", new Vector3(3.6f, 2.5f, 0.8f), new Vector3(0, 1.25f, 0), grey, 0, true, 0.01f, n);
            Box("NimPanel", new Vector3(2.4f, 1.2f, 0.03f), new Vector3(0, 1.75f, 0.41f), dark, 0, false, 0, n);
            var tex = new PixCanvas(56, 32, true) { additive = false };
            System.Func<int, int, int, bool> heaps = (i, j, s) => { int heap = j; int count = 7 - ((s + heap * 3) % 6); return i < count && (j < 4); };
            EraRooms.LampGrid(56, 32, 8, new Color(1f, 0.7f, 0.3f), new Color(0.2f, 0.14f, 0.1f), 0, heaps, tex);
            var lamps = Own(WorldKit.Lit(new Color(0.1f, 0.1f, 0.1f), 0.3f, 0, tex.tex, Color.white)); lamps.SetTexture("_EmissionMap", tex.tex); lamps.SetColor("_EmissionColor", Color.white * 2.4f);
            var q = MeshKit.Quad(2.2f, 1.1f); owned.Add(q);
            var lg = WorldKit.Obj(n, "NimLamps", q, lamps, false); lg.transform.localPosition = new Vector3(0, 1.75f, 0.43f);
            var nameTex = SignTex.Make(256, 48, HistKit.Srgb(250, 240, 210), HistKit.Srgb(30, 34, 40), 4, HistKit.Srgb(30, 34, 40), "NIMROD");
            Panel("NimName", 1.6f, 0.3f, transform.InverseTransformPoint(n.TransformPoint(new Vector3(0, 2.33f, 0.47f))), -12, Mat(Color.white, 0.2f, 0, nameTex));
            Box("NimDesk", new Vector3(1.8f, 0.8f, 0.6f), new Vector3(0, 0.4f, 1.0f), grey, 0, true, 0.01f, n);
            Box("NimDeskSlope", new Vector3(1.7f, 0.04f, 0.5f), new Vector3(0, 0.86f, 1.0f), dark, 0, true, 0, n).transform.localRotation = Quaternion.Euler(-18, 0, 0);
            var sw = Mat(HistKit.Srgb(230, 200, 120), 0.4f);
            for (int r = 0; r < 4; r++) for (int c = 0; c < 7; c++) Box("NimSwitch", new Vector3(0.05f, 0.03f, 0.05f), new Vector3(-0.6f + c * 0.2f, 0.9f, 0.85f + r * 0.1f), sw, 0, false, 0, n);
            int last = -1;
            tickers.Add(t => { int st = Mathf.FloorToInt(t / 1.6f); if (st == last) return; last = st; EraRooms.LampGrid(56, 32, 8, new Color(1f, 0.7f, 0.3f), new Color(0.2f, 0.14f, 0.1f), st, heaps, tex); });
            // light: bright cool daylight from the glass roof
            key = DirLight("Key", new Vector3(0.2f, 0.95f, 0.25f), new Color(0.96f, 0.99f, 1f), 1.35f, true);
            DirLight("Fill", new Vector3(-0.3f, 0.4f, 1f), new Color(0.86f, 0.92f, 1f), 0.5f, false);
            PointLight("Sky", new Vector3(0, H - 0.5f, 0), new Color(0.9f, 0.96f, 1f), 1.4f, 14f);
            Amb(new Color(0.72f, 0.76f, 0.82f), new Color(0.6f, 0.62f, 0.66f), new Color(0.44f, 0.45f, 0.46f));
        }
    }

    // ==================================================================== 1952 Cambridge EDSAC room (long, narrow, valves)
    public class EdsacRoomWorld : EraRoom
    {
        protected override void BuildSet()
        {
            EraRooms.Machine(Spot, "edsac", 0.4f, -2.2f, 2.3f, -1.4f);
            Spot("desk", -2.2f, -3.0f, 180);
            var floor = Mat(HistKit.Srgb(80, 54, 36), 0.45f, 0, HistKit.Wood("edsacfloor", HistKit.Srgb(88, 58, 36), HistKit.Srgb(42, 26, 16), 7, false));
            var wall = Mat(Color.white, 0.15f, 0, HistKit.Noise("edsacwall", HistKit.Srgb(92, 100, 88), HistKit.Srgb(76, 84, 74)));
            var ceil = Mat(HistKit.Srgb(60, 58, 54), 0.1f);
            Shell(3.8f, -4.8f, 7.5f, 2.75f, floor, new Vector2(1.2f, 1.2f), wall, 2f, ceil);
            // floor-to-ceiling valve racks down both long walls (one shared glowing material)
            var tex = new PixCanvas(32, 96, true) { additive = false };
            EraRooms.LampGrid(32, 96, 4, new Color(1f, 0.55f, 0.2f), new Color(0.35f, 0.16f, 0.08f), 0, (i, j, s) => HistKit.Hash(i * 13 + j * 7) > 0.35f, tex);
            var valves = Own(WorldKit.Lit(new Color(0.12f, 0.1f, 0.08f), 0.3f, 0, tex.tex, Color.white)); valves.SetTexture("_EmissionMap", tex.tex); valves.SetColor("_EmissionColor", Color.white * 1.8f);
            var frame = Mat(HistKit.Srgb(46, 48, 46), 0.4f, 0.3f);
            var q = MeshKit.Quad(0.66f, 2.25f); owned.Add(q);
            for (int side = -1; side <= 1; side += 2)
                for (int i = 0; i < 9; i++)
                {
                    var r = new GameObject("ValveRack").transform; r.SetParent(R, false);
                    r.localPosition = new Vector3(side * (x1 - 0.24f), 0, z0 + 0.6f + i * 0.86f); r.localRotation = Quaternion.Euler(0, -side * 90, 0);
                    Box("RackFrame", new Vector3(0.8f, H - 0.05f, 0.45f), new Vector3(0, (H - 0.05f) / 2, 0), frame, 0, false, 0, r);
                    var g = WorldKit.Obj(r, "Valves", q, valves, false); g.transform.localPosition = new Vector3(0, 1.3f, 0.23f);
                }
            // pipes under the low ceiling
            var pipe = Mat(HistKit.Srgb(120, 100, 70), 0.5f, 0.7f);
            for (int k = 0; k < 2; k++) Mesh("Pipe", HistKit.Cyl(10), new Vector3(-0.6f + k * 1.3f, H - 0.12f, z0), Quaternion.Euler(90, 0, 0), new Vector3(0.05f, z1 - z0, 0.05f), pipe, false);
            // the desk with a telephone and a small CRT, at the far end (left)
            var desk = new GameObject("Desk").transform; desk.SetParent(R, false); desk.localPosition = new Vector3(-2.2f, 0, z0 + 1.3f);
            var wood = Mat(HistKit.Srgb(100, 66, 40), 0.45f, 0, HistKit.Wood("edsacdesk", HistKit.Srgb(112, 74, 44), HistKit.Srgb(64, 40, 22), 5, true));
            Box("DeskTop", new Vector3(1.2f, 0.05f, 0.65f), new Vector3(0, 0.76f, 0), wood, 0, true, 0.01f, desk);
            Box("DeskBody", new Vector3(0.42f, 0.72f, 0.58f), new Vector3(-0.36f, 0.37f, 0), wood, 0, true, 0.01f, desk);
            Box("DeskLeg", new Vector3(0.05f, 0.72f, 0.56f), new Vector3(0.55f, 0.37f, 0), wood, 0, true, 0, desk);
            var black = Mat(HistKit.Srgb(20, 20, 22), 0.75f);
            Box("Phone", new Vector3(0.2f, 0.09f, 0.2f), new Vector3(0.32f, 0.83f, 0.08f), black, 0, true, 0.02f, desk);
            Box("Handset", new Vector3(0.24f, 0.05f, 0.06f), new Vector3(0.32f, 0.9f, 0.04f), black, 0, true, 0.02f, desk);
            Mesh("Dial", HistKit.Disc(24), new Vector3(0.32f, 0.876f, 0.15f), Quaternion.Euler(90, 0, 0), Vector3.one * 0.06f, Mat(HistKit.Srgb(230, 226, 214), 0.4f), false, desk);
            Box("CRTBox", new Vector3(0.34f, 0.32f, 0.34f), new Vector3(-0.25f, 0.94f, -0.05f), Mat(HistKit.Srgb(80, 84, 80), 0.4f, 0.3f), 0, true, 0.01f, desk);
            Mesh("CRTFace", HistKit.Disc(24), new Vector3(-0.25f, 0.96f, 0.121f), Quaternion.Euler(0, 180, 0), Vector3.one * 0.1f, Glow(new Color(0.4f, 1f, 0.6f), 1.6f), false, desk);
            WallSign("MATHEMATICAL LABORATORY", HistKit.Srgb(30, 30, 28), HistKit.Srgb(230, 214, 170), null, new Vector3(0, 2.25f, z0 + 0.02f), 0, 0.28f);
            int last = -1;
            tickers.Add(t => { int st = Mathf.FloorToInt(t * 2f); if (st == last) return; last = st; EraRooms.LampGrid(32, 96, 4, new Color(1f, 0.55f, 0.2f), new Color(0.35f, 0.16f, 0.08f), st, (i, j, s) => HistKit.Hash(i * 13 + j * 7 + (((i + j + s) % 9 == 0) ? s * 3 : 0)) > 0.35f, tex); });
            // light: dim and warm (valve glow + one desk lamp)
            key = DirLight("Key", new Vector3(0.3f, 0.85f, 0.4f), new Color(1f, 0.78f, 0.56f), 0.55f, true);
            PointLight("ValvesL", new Vector3(x0 + 1.0f, 1.4f, -1.0f), new Color(1f, 0.55f, 0.24f), 1.6f, 5f);
            PointLight("ValvesR", new Vector3(x1 - 1.0f, 1.4f, 1.0f), new Color(1f, 0.55f, 0.24f), 1.6f, 5f);
            PointLight("DeskLamp", new Vector3(-2.0f, 1.6f, z0 + 1.7f), new Color(1f, 0.74f, 0.46f), 1.6f, 4f);
            PointLight("Room", new Vector3(0.5f, H - 0.3f, 2.5f), new Color(1f, 0.8f, 0.6f), 1.0f, 7f);
            Amb(new Color(0.26f, 0.22f, 0.2f), new Color(0.26f, 0.19f, 0.15f), new Color(0.14f, 0.1f, 0.08f));
        }
    }

    // ==================================================================== 1958 Brookhaven Visitors' Day (lab gymnasium)
    public class BrookhavenHallWorld : EraRoom
    {
        protected override void BuildSet()
        {
            Spot("booth", 1.4f, -0.6f, -20);
            EraRooms.Machine(Spot, "tennis", 2.5f, -0.8f, 1.4f, -0.25f);
            Spot("oscilloscope", 2.5f, -0.8f, 0);
            var floor = Mat(HistKit.Srgb(214, 168, 108), 0.7f, 0, HistKit.Wood("gymfloor", HistKit.Srgb(222, 176, 112), HistKit.Srgb(176, 126, 70), 16, false));
            var wall = Mat(Color.white, 0.15f, 0, HistKit.Tiles("gymwall", HistKit.Srgb(222, 212, 186), HistKit.Srgb(210, 200, 174), HistKit.Srgb(176, 168, 150), 4, false, 0.03f));
            var ceil = Mat(HistKit.Srgb(120, 118, 112), 0.1f);
            Shell(9.5f, -6f, 8.5f, 6.5f, floor, new Vector2(2f, 2f), wall, 1.4f, ceil);
            // court lines (flat, under the clearance height) + green dado + high windows on the side walls
            var line = Mat(HistKit.Srgb(246, 244, 236), 0.6f);
            Box("CourtLine", new Vector3(x1 - x0 - 1.4f, 0.004f, 0.06f), new Vector3(0, 0.003f, -4.2f), line, 0, false);
            Box("CourtLine", new Vector3(0.06f, 0.004f, 8.5f), new Vector3(x0 + 0.7f, 0.003f, 0.05f), line, 0, false);
            Box("CourtLine", new Vector3(0.06f, 0.004f, 8.5f), new Vector3(x1 - 0.7f, 0.003f, 0.05f), line, 0, false);
            Box("CourtLine", new Vector3(x1 - x0 - 1.4f, 0.004f, 0.06f), new Vector3(0, 0.003f, 4.3f), line, 0, false);
            var circle = MeshKit.Lathe(new[] { new Vector2(1.8f, 0), new Vector2(1.86f, 0) }, 48); owned.Add(circle);
            Mesh("CourtCircle", circle, new Vector3(0, 0.004f, 0.3f), Quaternion.Euler(180, 0, 0), Vector3.one, line, false);
            var green = Mat(HistKit.Srgb(70, 112, 84), 0.35f);
            Box("WainBack", new Vector3(x1 - x0, 1.4f, 0.04f), new Vector3(0, 0.7f, z0 + 0.03f), green, 0, false);
            Box("WainL", new Vector3(0.04f, 1.4f, z1 - z0), new Vector3(x0 + 0.03f, 0.7f, (z0 + z1) / 2), green, 0, false);
            Box("WainR", new Vector3(0.04f, 1.4f, z1 - z0), new Vector3(x1 - 0.03f, 0.7f, (z0 + z1) / 2), green, 0, false);
            var win = GlowTex(Color.white, EraRooms.Panes("gym", new Color(0.92f, 0.95f, 0.98f), new Color(0.2f, 0.22f, 0.22f), 3, 2), new Color(1.3f, 1.35f, 1.4f));
            for (int i = 0; i < 4; i++)
            {
                Panel("Window", 2.2f, 1.3f, new Vector3(x0 + 0.01f, 5.0f, z0 + 1.6f + i * 3.3f), 90, win);
                Panel("Window", 2.2f, 1.3f, new Vector3(x1 - 0.01f, 5.0f, z0 + 1.6f + i * 3.3f), -90, win);
            }
            WallSign("VISITORS' DAY", HistKit.Srgb(30, 52, 110), HistKit.Srgb(250, 236, 200), HistKit.Srgb(220, 170, 60), new Vector3(0, 4.3f, z0 + 0.02f), 0, 1.2f, "BROOKHAVEN NATIONAL LABORATORY");
            // light: bright neutral daylight from the high windows + overhead gym lamps
            key = DirLight("Key", new Vector3(0.55f, 0.75f, 0.35f), new Color(1f, 0.97f, 0.92f), 1.2f, true);
            DirLight("Fill", new Vector3(-0.4f, 0.4f, 1f), new Color(0.9f, 0.92f, 0.96f), 0.45f, false);
            PointLight("Gym1", new Vector3(-3f, H - 0.6f, 0), new Color(1f, 0.96f, 0.88f), 1.8f, 12f);
            PointLight("Gym2", new Vector3(3f, H - 0.6f, -2f), new Color(1f, 0.96f, 0.88f), 1.8f, 12f);
            Amb(new Color(0.6f, 0.6f, 0.58f), new Color(0.56f, 0.5f, 0.42f), new Color(0.4f, 0.32f, 0.22f));
        }
    }

    // ==================================================================== 1962 MIT kludge room (the classic lab)
    public class MitKludgeWorld : LabWorld
    {
        protected override void Theme()
        {
            sign = "KLUDGE ROOM";
            EraRooms.Machine(Spot, "pdp1", 0.6f, -1.5f, -0.6f, -0.8f);
        }
    }
}
