// [flashback rooms] Small rooms for memory flashbacks (Vault 7 Part 2), built in code like the era rooms:
//   hospital_room  bright day ward: one bed (seat "bed_edge" = sitting on its side), IV stand, heart monitor (beating line),
//                  window with daylight, curtain, side table with a water jug. Places: bed, nurse (standing at the bed, facing it)
//   living_room    small night living room: couch along the back wall (place "couch" = lying spot; seat "couch_seat"), coffee
//                  table with a pizza box, TV on a stand with flickering static + its blue light, floor lamp, rug, dark window.
using UnityEngine;

namespace PolyApp
{
    public class HospitalRoomWorld : EraRoom
    {
        protected override void BuildSet()
        {
            var floor = Mat(Color.white, 0.55f, 0, HistKit.Tiles("hospfloor", HistKit.Srgb(214, 222, 220), HistKit.Srgb(200, 210, 208), HistKit.Srgb(170, 180, 178), 2, true, 0.02f));
            var wall = Mat(Color.white, 0.15f, 0, HistKit.Noise("hospwall", HistKit.Srgb(226, 238, 232), HistKit.Srgb(214, 230, 224)));
            var ceil = Mat(HistKit.Srgb(240, 242, 242), 0.1f);
            Shell(3.2f, -3.2f, 4.2f, 2.8f, floor, new Vector2(0.6f, 0.6f), wall, 2f, ceil);
            walk = new Rect(-2.6f, -2.8f, 5.2f, 6f);
            // a mint dado band
            Box("Dado", new Vector3(x1 - x0, 0.9f, 0.02f), new Vector3(0, 0.45f, z0 + 0.012f), Mat(HistKit.Srgb(150, 196, 182), 0.3f), 0, false);
            // ---- bed: head against the back wall, long side facing +x
            var bed = new GameObject("Bed").transform; bed.SetParent(R, false); bed.localPosition = new Vector3(-1.45f, 0, -2.05f);
            var metal = Mat(HistKit.Srgb(200, 204, 208), 0.6f, 0.6f);
            var sheet = Mat(HistKit.Srgb(246, 248, 248), 0.15f);
            var blanket = Mat(HistKit.Srgb(150, 186, 214), 0.2f);
            Box("BedFrame", new Vector3(0.98f, 0.12f, 2.05f), new Vector3(0, 0.42f, 0), metal, 0, true, 0.01f, bed);
            Box("Mattress", new Vector3(0.92f, 0.16f, 1.98f), new Vector3(0, 0.56f, 0), sheet, 0, true, 0.04f, bed);
            Box("Blanket", new Vector3(0.96f, 0.05f, 1.15f), new Vector3(0, 0.655f, 0.38f), blanket, 0, true, 0.02f, bed);
            Box("Pillow", new Vector3(0.62f, 0.13f, 0.38f), new Vector3(0, 0.69f, -0.76f), sheet, 0, true, 0.05f, bed);
            Box("HeadBoard", new Vector3(1.0f, 0.75f, 0.05f), new Vector3(0, 0.75f, -1.02f), metal, 0, true, 0.01f, bed);
            Box("FootBoard", new Vector3(1.0f, 0.45f, 0.05f), new Vector3(0, 0.62f, 1.02f), metal, 0, true, 0.01f, bed);
            Box("Rail", new Vector3(0.03f, 0.18f, 0.9f), new Vector3(-0.5f, 0.74f, -0.2f), metal, 0, true, 0, bed);
            foreach (var (x, z) in new[] { (-0.42f, -0.9f), (0.42f, -0.9f), (-0.42f, 0.9f), (0.42f, 0.9f) })
            {
                Cyl("Leg", 0.025f, 0.36f, new Vector3(x, 0.06f, z), metal, true, 8, bed);
                Mesh("Wheel", HistKit.Cyl(12), new Vector3(x, 0.06f, z), Quaternion.Euler(0, 0, 90), new Vector3(0.06f, 0.03f, 0.06f), Mat(HistKit.Srgb(40, 40, 44), 0.4f), true, bed);
            }
            // the patient sits on the bed's side (+x edge), facing the room
            Seat("bed_edge", new Vector3(-1.45f + 0.36f, 0.62f, -1.75f), 90);
            Spot("bed", -1.45f + 0.75f, -1.75f, 90);
            Spot("nurse", 0.5f, -1.75f, -90);
            // ---- IV stand + bag
            var pole = Mat(HistKit.Srgb(190, 194, 198), 0.7f, 0.7f);
            Cyl("IVPole", 0.015f, 1.85f, new Vector3(-2.25f, 0, -1.2f), pole, true, 8);
            Cyl("IVBase", 0.22f, 0.03f, new Vector3(-2.25f, 0, -1.2f), pole, true, 10);
            Box("IVBag", new Vector3(0.14f, 0.22f, 0.04f), new Vector3(-2.25f, 1.7f, -1.15f), Own(HistKit.Lit(new Color(0.85f, 0.95f, 1f), 0.9f)), 0, false, 0.02f);
            // ---- heart monitor on an arm: beating green line
            Box("MonArm", new Vector3(0.05f, 0.05f, 0.5f), new Vector3(-2.3f, 1.7f, -2.8f), pole, 0, false);
            Box("MonBody", new Vector3(0.48f, 0.36f, 0.1f), new Vector3(-2.3f, 1.62f, -2.52f), Mat(HistKit.Srgb(44, 48, 54), 0.4f), 20, true, 0.02f);
            var ecg = new PixCanvas(128, 64, true) { additive = false };
            owned.Add(ecg.tex);
            var ecgMat = Own(HistKit.Unlit(new Color(1.2f, 1.2f, 1.2f), ecg.tex));
            var scr = Panel("MonScreen", 0.42f, 0.28f, new Vector3(-2.282f, 1.62f, -2.465f), 20, ecgMat);
            int lastStep = -1;
            void DrawEcg(int step)
            {
                ecg.Clear(new Color(0.02f, 0.05f, 0.04f));
                for (int x = 0; x < 128; x++)
                {
                    int p = (x + step) % 64; float y = 32;
                    if (p == 20) y = 40; else if (p == 22) y = 12; else if (p == 24) y = 52; else if (p == 26) y = 30; else if (p > 34 && p < 40) y = 36;
                    int yy = Mathf.Clamp(Mathf.RoundToInt(y), 1, 62);
                    ecg.Rect(x, yy, x, yy + 1, (x > 120 - (step % 8)) ? new Color(0.02f, 0.05f, 0.04f) : new Color(0.3f, 1f, 0.5f));
                }
                ecg.Apply();
            }
            tickers.Add(t => { int st = Mathf.FloorToInt(t * 24f); if (st == lastStep) return; lastStep = st; DrawEcg(st); });
            DrawEcg(0);
            // ---- window (bright day) on the back wall, right side + a light blue curtain
            var win = GlowTex(Color.white, EraRooms.Panes("hospwin", new Color(0.72f, 0.86f, 1f), new Color(0.9f, 0.92f, 0.94f), 2, 2), new Color(1.4f, 1.5f, 1.6f));
            Panel("Window", 1.7f, 1.3f, new Vector3(1.2f, 1.55f, z0 + 0.01f), 0, win);
            Box("Curtain", new Vector3(0.5f, 1.6f, 0.04f), new Vector3(2.35f, 1.45f, z0 + 0.06f), Mat(HistKit.Srgb(170, 204, 226), 0.1f), 0, false, 0.02f);
            Box("CurtainRail", new Vector3(2.4f, 0.03f, 0.03f), new Vector3(1.2f, 2.3f, z0 + 0.08f), pole, 0, false);
            // ---- side table + water jug + chart on the wall
            Box("SideTable", new Vector3(0.45f, 0.62f, 0.42f), new Vector3(-0.55f, 0.31f, -2.85f), Mat(HistKit.Srgb(210, 214, 212), 0.3f), 0, true, 0.02f);
            Cyl("Jug", 0.06f, 0.2f, new Vector3(-0.62f, 0.62f, -2.85f), Own(HistKit.Lit(new Color(0.8f, 0.92f, 1f), 0.9f)), true, 14);
            Panel("Chart", 0.32f, 0.44f, new Vector3(-0.55f, 1.3f, z0 + 0.015f), 0, Mat(HistKit.Srgb(248, 248, 244), 0.2f));
            WallSign("WARD 3", HistKit.Srgb(40, 110, 150), HistKit.Srgb(250, 252, 252), null, new Vector3(0.2f, 2.35f, z0 + 0.02f), 0, 0.24f);
            // ---- light: bright day through the window + cool fluorescent ceiling
            key = DirLight("Key", new Vector3(0.35f, 0.65f, -0.65f), new Color(1f, 0.98f, 0.95f), 1.35f, true);
            DirLight("Fill", new Vector3(-0.3f, 0.4f, 1f), new Color(0.88f, 0.94f, 1f), 0.55f, false);
            PointLight("Ceiling1", new Vector3(-0.8f, H - 0.2f, -1.4f), new Color(0.95f, 1f, 1f), 1.6f, 6f);
            PointLight("Ceiling2", new Vector3(1.0f, H - 0.2f, 0.5f), new Color(0.95f, 1f, 1f), 1.4f, 6f);
            Amb(new Color(0.72f, 0.78f, 0.82f), new Color(0.62f, 0.66f, 0.66f), new Color(0.42f, 0.44f, 0.44f));
            wideCam = new Vector3(1.6f, 1.6f, 2.4f); wideLook = new Vector3(-1.0f, 1.0f, -1.8f);
        }
    }

    public class LivingRoomWorld : EraRoom
    {
        protected override void BuildSet()
        {
            var floor = Mat(Color.white, 0.4f, 0, HistKit.Wood("livfloor", HistKit.Srgb(150, 108, 72), HistKit.Srgb(98, 66, 42), 8, false));
            var wall = Mat(Color.white, 0.12f, 0, HistKit.Noise("livwall", HistKit.Srgb(206, 190, 166), HistKit.Srgb(194, 178, 154)));
            var ceil = Mat(HistKit.Srgb(220, 214, 204), 0.1f);
            Shell(3.4f, -3.0f, 4.0f, 2.7f, floor, new Vector2(1.2f, 1.2f), wall, 2f, ceil);
            walk = new Rect(-2.8f, -2.6f, 5.6f, 5.6f);
            // rug
            Box("Rug", new Vector3(2.8f, 0.012f, 1.9f), new Vector3(0, 0.006f, -1.1f), Mat(HistKit.Srgb(120, 54, 48), 0.1f, 0, EraRooms.Stripes("livrug", HistKit.Srgb(126, 58, 50), HistKit.Srgb(160, 120, 80), 3)), 0, false);
            // ---- couch along the back wall (seat top y .44), facing +z
            var c = new GameObject("Couch").transform; c.SetParent(R, false); c.localPosition = new Vector3(0, 0, -2.3f);
            var fabric = Mat(HistKit.Srgb(70, 92, 110), 0.12f);
            var cush = Mat(HistKit.Srgb(84, 108, 128), 0.1f);
            Box("CouchBase", new Vector3(2.3f, 0.3f, 0.9f), new Vector3(0, 0.2f, 0), fabric, 0, true, 0.03f, c);
            Box("SeatCushion", new Vector3(2.0f, 0.12f, 0.72f), new Vector3(0, 0.41f, 0.06f), cush, 0, true, 0.05f, c);
            Box("BackRest", new Vector3(2.3f, 0.55f, 0.22f), new Vector3(0, 0.62f, -0.36f), fabric, 0, true, 0.05f, c);
            Box("ArmL", new Vector3(0.18f, 0.55f, 0.9f), new Vector3(-1.08f, 0.38f, 0), fabric, 0, true, 0.05f, c);
            Box("ArmR", new Vector3(0.18f, 0.55f, 0.9f), new Vector3(1.08f, 0.38f, 0), fabric, 0, true, 0.05f, c);
            Box("Pillow", new Vector3(0.4f, 0.14f, 0.36f), new Vector3(-0.8f, 0.53f, 0.02f), Mat(HistKit.Srgb(214, 190, 120), 0.1f), 0, true, 0.05f, c);
            Box("Blanket", new Vector3(0.9f, 0.04f, 0.74f), new Vector3(0.45f, 0.49f, 0.06f), Mat(HistKit.Srgb(150, 60, 56), 0.1f), 0, true, 0.02f, c);
            Spot("couch", 0.3f, -2.24f, 90);                      // lying: root here, head toward the pillow (-x)
            Seat("couch_seat", new Vector3(0, 0.45f, -2.2f), 0);
            // ---- coffee table + pizza box + can
            var wood = Mat(HistKit.Srgb(96, 64, 40), 0.4f);
            Box("CoffeeTable", new Vector3(1.1f, 0.05f, 0.55f), new Vector3(0, 0.4f, -1.2f), wood, 0, true, 0.01f);
            foreach (var (x, z) in new[] { (-0.5f, -1.42f), (0.5f, -1.42f), (-0.5f, -0.98f), (0.5f, -0.98f) }) Box("TableLeg", new Vector3(0.05f, 0.38f, 0.05f), new Vector3(x, 0.19f, z), wood, 0, true);
            Box("PizzaBox", new Vector3(0.4f, 0.05f, 0.4f), new Vector3(-0.2f, 0.45f, -1.2f), Mat(HistKit.Srgb(200, 170, 120), 0.2f), 15, true, 0.005f);
            Cyl("Can", 0.033f, 0.12f, new Vector3(0.3f, 0.425f, -1.12f), Mat(HistKit.Srgb(200, 40, 40), 0.6f, 0.5f), true, 12);
            // ---- TV on a stand against the right wall, facing the couch: flickering static
            var tvT = new GameObject("TV").transform; tvT.SetParent(R, false); tvT.localPosition = new Vector3(2.95f, 0, -0.9f); tvT.localRotation = Quaternion.Euler(0, -90, 0);
            Box("TVStand", new Vector3(1.2f, 0.45f, 0.4f), new Vector3(0, 0.225f, 0), wood, 0, true, 0.01f, tvT);
            Box("TVBody", new Vector3(1.1f, 0.66f, 0.06f), new Vector3(0, 0.82f, 0), Mat(HistKit.Srgb(18, 18, 20), 0.7f), 0, true, 0.01f, tvT);
            var stat = new PixCanvas(96, 56, true) { additive = false }; owned.Add(stat.tex);
            stat.tex.filterMode = FilterMode.Point;
            var statMat = Own(HistKit.Unlit(new Color(1.1f, 1.1f, 1.15f), stat.tex));
            var scr = Mesh("TVScreen", MeshKit.Quad(1.0f, 0.56f), new Vector3(0, 0.82f, 0.032f), Quaternion.identity, Vector3.one, statMat, false, tvT);
            Light tvLight = PointLight("TVGlow", new Vector3(2.4f, 0.9f, -0.9f), new Color(0.6f, 0.75f, 1f), 1.2f, 5.5f);
            int last = -1;
            void Static(int s)
            {
                for (int y = 0; y < 56; y++) for (int x = 0; x < 96; x++)
                    { float v = HistKit.Hash(x * 31 + y * 7 + s * 131, s); stat.Rect(x, y, x, y, new Color(v * 0.85f, v * 0.88f, v * 0.95f)); }
                stat.Apply();
            }
            tickers.Add(t => { int s = Mathf.FloorToInt(t * 20f); if (s == last) return; last = s; Static(s); tvLight.intensity = 0.9f + 0.6f * HistKit.Hash(s * 0.37f); });
            Static(0);
            // ---- floor lamp (warm), dark window, a poster
            var lampMat = Glow(new Color(1f, 0.74f, 0.42f), 2.2f);
            Cyl("LampPole", 0.015f, 1.5f, new Vector3(-1.55f, 0, -2.5f), Mat(HistKit.Srgb(40, 38, 36), 0.5f, 0.5f), true, 8);
            var shade = MeshKit.Lathe(new[] { new Vector2(0.2f, 0), new Vector2(0.13f, 0.26f), new Vector2(0.001f, 0.27f) }, 16); owned.Add(shade);
            Mesh("LampShade", shade, new Vector3(-1.55f, 1.45f, -2.5f), Quaternion.identity, Vector3.one, Mat(HistKit.Srgb(236, 220, 190), 0.2f), false);
            Mesh("LampBulb", HistKit.Ball(10), new Vector3(-1.55f, 1.52f, -2.5f), Quaternion.identity, Vector3.one * 0.07f, lampMat, false);
            var win = GlowTex(Color.white, EraRooms.Panes("livwin", new Color(0.08f, 0.12f, 0.25f), new Color(0.2f, 0.16f, 0.12f), 2, 2), new Color(0.12f, 0.16f, 0.32f));
            Panel("Window", 1.3f, 1.1f, new Vector3(x0 + 0.01f, 1.55f, -0.8f), 90, win);
            // ---- light: night, warm lamp + blue TV flicker
            key = DirLight("Key", new Vector3(-0.4f, 0.7f, 0.3f), new Color(1f, 0.78f, 0.55f), 0.5f, true);
            PointLight("Lamp", new Vector3(-1.55f, 1.4f, -2.2f), new Color(1f, 0.72f, 0.42f), 1.6f, 5f);
            PointLight("Room", new Vector3(0.5f, H - 0.3f, 0.8f), new Color(1f, 0.82f, 0.62f), 0.7f, 7f);
            Amb(new Color(0.24f, 0.24f, 0.3f), new Color(0.26f, 0.2f, 0.16f), new Color(0.12f, 0.09f, 0.07f));
            wideCam = new Vector3(0.6f, 1.5f, 1.8f); wideLook = new Vector3(0, 0.7f, -2.2f);
        }
    }
}
