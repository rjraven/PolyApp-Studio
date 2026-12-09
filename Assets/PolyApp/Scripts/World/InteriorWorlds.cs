// [history] Interior worlds for "Who made the first game?":
//   expo   = 1950s exhibition hall / lab open house (polished floor, booths, bunting, banners, warm spotlights)
//   lab    = early-1960s computer room "kludge room" (white tile, fluorescent ceiling panels, tape-drive racks, console)
//   tavern = 1972 bar (wood panelling, bar counter, stools, neon signs with made-up names, pinball machine, dim warm light)
// Closed boxes big enough that the camera never leaves them (IsRoom = false: no wall clamp needed). Lighting: one soft
// directional key (shadows), a few point/spot lights without shadows, trilight ambient. Animated bits (blinking lamps, reels,
// neon flicker) are pure functions of t (Tick).
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    static class SignTex
    {
        /// <summary>Text sign texture: bg colour, text lines centred (pixel font), optional border.</summary>
        public static Texture2D Make(int w, int h, Color bg, Color fg, int scale, Color? border, params string[] lines)
        {
            var c = new PixCanvas(w, h) { additive = false };
            c.Clear(bg);
            if (border.HasValue) { c.Rect(0, 0, w, 3, border.Value); c.Rect(0, h - 3, w, h, border.Value); c.Rect(0, 0, 3, h, border.Value); c.Rect(w - 3, 0, w, h, border.Value); }
            float lh = 9 * scale; float y0 = h * 0.5f + (lines.Length * lh) * 0.5f - lh + scale;
            for (int i = 0; i < lines.Length; i++)
            {
                int s = scale; while (PixCanvas.TextWidth(lines[i], s) > w - 8 && s > 1) s--;
                c.TextCentered(w * 0.5f, y0 - i * lh, lines[i], s, fg);
            }
            c.Apply();
            c.tex.filterMode = FilterMode.Bilinear;
            return c.tex;
        }
    }

    // ==================================================================== EXPO
    public class ExpoWorld : HistWorld
    {
        // [rooms] theme: the era halls (EraRooms.cs) override Theme() (banner, colours, booth signs, bunting, places) and Dress()
        // (their own pieces). The plain "expo" keeps a neutral banner (VISITORS' DAY is only in brookhaven_hall).
        protected string roomKey = "expo";
        protected string[] banner = { "SCIENCE ON PARADE", "OPEN HOUSE" };
        protected Color bannerBg = HistKit.Srgb(30, 52, 110), bannerFg = HistKit.Srgb(250, 236, 200), bannerEdge = HistKit.Srgb(220, 170, 60);
        protected string[][] boothNames = { new[] { "ATOMS", "FOR PEACE" }, new[] { "NUCLEAR", "REACTOR" }, new[] { "COSMIC", "RAYS" }, new[] { "ANALOG", "COMPUTER" }, new[] { "RADIO", "ASTRONOMY" }, new[] { "HIGH", "ENERGY" } };
        protected Color[] boothCols = { HistKit.Srgb(170, 40, 36), HistKit.Srgb(40, 90, 150), HistKit.Srgb(210, 160, 50), HistKit.Srgb(50, 120, 80), HistKit.Srgb(130, 60, 120), HistKit.Srgb(200, 100, 40) };
        protected Color[] flagCols = { HistKit.Srgb(200, 40, 40), HistKit.Srgb(240, 236, 220), HistKit.Srgb(40, 70, 160), HistKit.Srgb(230, 180, 40) };
        protected Color floorA = HistKit.Srgb(196, 178, 156), floorB = HistKit.Srgb(120, 40, 36), wallA = HistKit.Srgb(205, 192, 170), wallB = HistKit.Srgb(228, 218, 198);
        protected readonly HashSet<int> skipBooth = new HashSet<int>();
        protected bool ropes = true;
        protected virtual void Theme() { }
        protected virtual void Dress(float z0) { }

        protected override void BuildSet()
        {
            Spot("booth", 1.4f, -0.6f, -20);
            Theme();
            walk = new Rect(-6, -4, 12, 9);
            wideCam = new Vector3(0.6f, 1.7f, 6.4f); wideLook = new Vector3(0, 1.3f, -3f);
            useSky = false; fog = false;
            float x0 = -9, x1 = 9, z0 = -7, z1 = 9, H = 5.2f;
            var floor = Mat(HistKit.Srgb(190, 170, 150), 0.82f, 0, HistKit.Tiles(roomKey, floorA, floorB, HistKit.Srgb(90, 80, 72), 2, true, 0.03f));
            var wall = Mat(HistKit.Srgb(222, 210, 188), 0.15f, 0, HistKit.Noise(roomKey + "wall", wallA, wallB));
            var ceil = Mat(HistKit.Srgb(150, 145, 140), 0.1f);
            Room(x0, x1, z0, z1, H, floor, new Vector2(0.5f, 0.5f), wall, 3f, ceil);
            // wainscot strip along the walls
            var wood = Mat(HistKit.Srgb(120, 76, 44), 0.45f, 0, HistKit.Wood("expo", HistKit.Srgb(140, 90, 52), HistKit.Srgb(80, 48, 26), 6, true));
            Box("WainBack", new Vector3(x1 - x0, 1.0f, 0.05f), new Vector3(0, 0.5f, z0 + 0.03f), wood, 0, false);
            Box("WainL", new Vector3(0.05f, 1.0f, z1 - z0), new Vector3(x0 + 0.03f, 0.5f, (z0 + z1) / 2), wood, 0, false);
            Box("WainR", new Vector3(0.05f, 1.0f, z1 - z0), new Vector3(x1 - 0.03f, 0.5f, (z0 + z1) / 2), wood, 0, false);
            // the big banner over the back wall
            var bannerTex = SignTex.Make(512, 96, bannerBg, bannerFg, 5, bannerEdge, banner);
            Panel("Banner", 7.5f, 1.4f, new Vector3(0, 3.9f, z0 + 0.06f), 0, Mat(Color.white, 0.2f, 0, bannerTex));
            // booths along the back and sides
            var rnd = new System.Random(7);
            string[][] names = boothNames;
            Color[] cols = boothCols;
            void Booth(Vector3 p, float yaw, int k)
            {
                if (skipBooth.Contains(k)) return;
                var b = new GameObject("Booth" + k).transform; b.SetParent(R, false); b.localPosition = p; b.localRotation = Quaternion.Euler(0, yaw, 0);
                var panel = Mat(cols[k % cols.Length], 0.35f);
                var white = Mat(HistKit.Srgb(236, 230, 216), 0.3f);
                Box("Back", new Vector3(2.4f, 2.3f, 0.06f), new Vector3(0, 1.15f, -0.7f), white, 0, true, 0, b);
                Box("SideL", new Vector3(0.06f, 2.3f, 1.4f), new Vector3(-1.2f, 1.15f, 0), panel, 0, true, 0, b);
                Box("SideR", new Vector3(0.06f, 2.3f, 1.4f), new Vector3(1.2f, 1.15f, 0), panel, 0, true, 0, b);
                var sign = SignTex.Make(256, 64, cols[k % cols.Length], HistKit.Srgb(255, 248, 230), 3, null, names[k % names.Length]);
                var sg = new GameObject("Sign").transform; sg.SetParent(b, false); sg.localPosition = new Vector3(0, 2.55f, 0.66f);
                var q = MeshKit.Quad(2.46f, 0.6f); owned.Add(q);
                WorldKit.Obj(sg, "SignFace", q, Mat(Color.white, 0.2f, 0, sign), false);
                Box("SignBox", new Vector3(2.46f, 0.6f, 0.05f), new Vector3(0, 2.55f, 0.63f), panel, 0, true, 0, b);
                Box("Counter", new Vector3(2.0f, 0.95f, 0.55f), new Vector3(0, 0.475f, 0.35f), wood, 0, true, 0.01f, b);
                Box("CounterTop", new Vector3(2.08f, 0.04f, 0.62f), new Vector3(0, 0.97f, 0.35f), white, 0, true, 0, b);
                // equipment on the counter: boxy instruments with dials + lamps
                var grey = Mat(HistKit.Srgb(90, 96, 92), 0.4f, 0.3f);
                Box("Inst", new Vector3(0.6f, 0.38f, 0.36f), new Vector3(-0.45f, 1.18f, 0.3f), grey, 0, true, 0.01f, b);
                Box("Inst2", new Vector3(0.42f, 0.55f, 0.32f), new Vector3(0.5f, 1.27f, 0.25f), grey, 0, true, 0.01f, b);
                var dial = Mat(HistKit.Srgb(235, 228, 200), 0.3f);
                Mesh("Dial", HistKit.Disc(24), new Vector3(-0.45f, 1.2f, 0.481f), Quaternion.Euler(0, 180, 0), Vector3.one * 0.09f, dial, false, b);
                var lamp = Glow(new Color(1f, 0.5f, 0.2f), 3f);
                Mesh("Lamp", HistKit.Ball(10), new Vector3(0.5f, 1.45f, 0.42f), Quaternion.identity, Vector3.one * 0.03f, lamp, false, b);
                // a poster on the booth back
                var poster = SignTex.Make(128, 160, HistKit.Srgb(240, 232, 210), cols[(k + 2) % cols.Length], 2, cols[k % cols.Length], "HOW", "IT", "WORKS");
                var pq = MeshKit.Quad(0.8f, 1.0f); owned.Add(pq);
                var pg = WorldKit.Obj(b, "Poster", pq, Mat(Color.white, 0.2f, 0, poster), false); pg.transform.localPosition = new Vector3(0, 1.6f, -0.66f);
            }
            Booth(new Vector3(-3.2f, 0, -4.6f), 0, 0); Booth(new Vector3(0.1f, 0, -5.0f), 0, 1); Booth(new Vector3(3.4f, 0, -4.6f), 0, 3);
            Booth(new Vector3(-6.6f, 0, -1.4f), 70, 4); Booth(new Vector3(6.8f, 0, -1.2f), -70, 5);
            Booth(new Vector3(-7.4f, 0, 2.6f), 90, 2);
            // bunting: zig-zag strings of triangle flags under the ceiling
            Color[] fc = flagCols; var flagMats = new Material[fc.Length];
            for (int i = 0; i < fc.Length; i++) { flagMats[i] = Own(WorldKit.Lit(fc[i], 0.2f)); flagMats[i].SetFloat("_Cull", 0); }
            var tri = HistKit.Cached("hk_flag", () => HistKit.Faceted(new List<Vector3> { new Vector3(-0.12f, 0, 0), new Vector3(0.12f, 0, 0), new Vector3(0, -0.28f, 0) }, "flag"));
            var rope = Mat(HistKit.Srgb(60, 50, 40), 0.2f);
            void String(Vector3 a, Vector3 b, int n, int seed)
            {
                for (int i = 0; i < n; i++)
                {
                    float u = (i + 0.5f) / n; var p = Vector3.Lerp(a, b, u); p.y -= Mathf.Sin(u * Mathf.PI) * 0.6f;
                    var yaw = Quaternion.LookRotation(Vector3.Cross(b - a, Vector3.up).normalized);
                    Mesh("Flag", tri, p, yaw, Vector3.one, flagMats[(i + seed) % flagMats.Length], false);
                }
            }
            for (int s = 0; s < 4; s++) String(new Vector3(x0 + 0.2f, 4.5f, z0 + 2 + s * 3.5f), new Vector3(x1 - 0.2f, 4.5f, z0 + 3.5f + s * 3.5f), 26, s);
            String(new Vector3(-6, 4.6f, z0 + 0.3f), new Vector3(6, 4.6f, 6), 22, 1);
            // ceiling lamps (emissive) + a few stanchions with rope in the foreground left
            var lampMat = Glow(new Color(1f, 0.85f, 0.6f), 2.5f);
            var metal = Mat(HistKit.Srgb(170, 150, 110), 0.7f, 0.9f);
            for (int i = -1; i <= 1; i++) for (int j = 0; j < 3; j++)
                {
                    var p = new Vector3(i * 5f, H - 0.9f, z0 + 2.5f + j * 4.5f);
                    Cyl("Cord", 0.01f, 0.9f, p, rope, false, 6);
                    var shade = MeshKit.Lathe(new[] { new Vector2(0.45f, 0), new Vector2(0.12f, 0.3f), new Vector2(0.001f, 0.32f) }, 20); owned.Add(shade);
                    Mesh("Shade", shade, p - Vector3.up * 0.32f, Quaternion.identity, Vector3.one, metal, false);
                    Mesh("Bulb", HistKit.Ball(10), p - Vector3.up * 0.33f, Quaternion.identity, Vector3.one * 0.12f, lampMat, false);
                }
            var brass = Mat(HistKit.Srgb(190, 150, 70), 0.75f, 1f);
            var velvet = Mat(HistKit.Srgb(130, 20, 30), 0.3f);
            for (int i = 0; i < 3 && ropes; i++)
            {
                var p = new Vector3(-4.6f + i * 1.3f, 0, 1.6f - i * 0.25f);
                Cyl("Post", 0.035f, 0.95f, p, brass, true, 12); Cyl("PostBase", 0.17f, 0.04f, p, brass, true, 16);
                if (i < 2) { var q2 = new Vector3(-4.6f + (i + 1) * 1.3f, 0, 1.6f - (i + 1) * 0.25f); var mid = (p + q2) * 0.5f + Vector3.up * 0.75f; Mesh("Rope", HistKit.Cyl(8), p + Vector3.up * 0.85f, Quaternion.FromToRotation(Vector3.up, q2 - p), new Vector3(0.025f, (q2 - p).magnitude, 0.025f), velvet, false); }
            }
            // potted plants by the walls
            var pot = Mat(HistKit.Srgb(150, 80, 50), 0.3f); var leaf = Mat(HistKit.Srgb(50, 100, 50), 0.3f);
            foreach (var p in new[] { new Vector3(-8.2f, 0, -6.2f), new Vector3(8.2f, 0, -6.2f), new Vector3(-8.2f, 0, 5.5f) })
            {
                Cyl("Pot", 0.28f, 0.5f, p, pot); Mesh("Bush", WorldKit.Rock(11, 0.3f, 12), p + Vector3.up * 0.95f, Quaternion.identity, new Vector3(0.5f, 0.6f, 0.5f), leaf);
            }
            Dress(z0); // [rooms]
            // lighting: warm, a bit theatrical
            key = DirLight("Key", new Vector3(0.35f, 0.8f, 0.45f), new Color(1f, 0.86f, 0.68f), 1.25f, true);
            DirLight("Fill", new Vector3(-0.4f, 0.3f, 1f), new Color(0.8f, 0.82f, 0.9f), 0.35f, false);
            SpotLight("SpotBooth", new Vector3(1.5f, 4.6f, 1.5f), new Vector3(1.4f, 0.8f, -0.6f), new Color(1f, 0.8f, 0.55f), 6f, 9f, 45);
            SpotLight("SpotBack1", new Vector3(-3.2f, 4.8f, -1.5f), new Vector3(-3.2f, 1.2f, -4.6f), new Color(1f, 0.78f, 0.5f), 7f, 9f, 50);
            SpotLight("SpotBack2", new Vector3(3.4f, 4.8f, -1.5f), new Vector3(3.4f, 1.2f, -4.6f), new Color(1f, 0.78f, 0.5f), 7f, 9f, 50);
            SpotLight("SpotBanner", new Vector3(0, 4.9f, -2f), new Vector3(0, 3.6f, z0), new Color(1f, 0.85f, 0.6f), 6f, 9f, 60);
            PointLight("Room", new Vector3(0, 4f, 2f), new Color(1f, 0.82f, 0.62f), 1.6f, 14f);
            ambSky = new Color(0.42f, 0.38f, 0.34f); ambEq = new Color(0.38f, 0.32f, 0.26f); ambGround = new Color(0.24f, 0.18f, 0.14f);
            // blinking booth lamps
            var blink = Glow(new Color(1f, 0.5f, 0.2f), 3f);
            tickers.Add(t => blink.SetColor("_EmissionColor", new Color(1f, 0.5f, 0.2f) * (Mathf.Repeat(t * 1.3f, 1f) < 0.5f ? 4f : 0.3f)));
            foreach (var r in GetComponentsInChildren<MeshRenderer>()) if (r.name == "Lamp") r.sharedMaterial = blink;
        }
    }

    // ==================================================================== LAB
    public class LabWorld : HistWorld
    {
        // [rooms] theme: the era rooms (EraRooms.cs) override Theme() (sign, chalkboard, colours, which machines, places) and
        // Dress() (their own pieces). The plain "lab" says COMPUTER ROOM (KLUDGE ROOM is only in mit_kludge).
        protected string roomKey = "lab";
        protected string sign = "COMPUTER ROOM";
        protected string[] board = { "LOAD PROGRAM", "> READ TAPE", "> RUN", "IF HIT GOTO 40" };
        protected Color floorA = HistKit.Srgb(226, 226, 220), floorB = HistKit.Srgb(190, 196, 190), wallA = HistKit.Srgb(222, 226, 218), wallB = HistKit.Srgb(214, 218, 210);
        protected Color cabCol = HistKit.Srgb(160, 172, 178), accentCol = HistKit.Srgb(70, 110, 150);
        protected bool tapes = true, console = true, tubes = true; protected int frames = 3;
        protected float roomH = 3.3f;
        protected virtual void Theme() { }
        protected virtual void Dress(float z0, float H) { }

        protected override void BuildSet()
        {
            Theme();
            if (console) Spot("console", 1.2f, -0.7f, -25);
            walk = new Rect(-5, -3.5f, 10, 8);
            wideCam = new Vector3(0.5f, 1.7f, 5.6f); wideLook = new Vector3(0, 1.3f, -3f);
            float x0 = -7, x1 = 7, z0 = -5.2f, z1 = 8, H = roomH;
            var floor = Mat(HistKit.Srgb(220, 220, 214), 0.55f, 0, HistKit.Tiles(roomKey, floorA, floorB, HistKit.Srgb(160, 160, 155), 4, false, 0.03f));
            var wall = Mat(HistKit.Srgb(214, 218, 210), 0.2f, 0, HistKit.Tiles(roomKey + "wall", wallA, wallB, HistKit.Srgb(185, 188, 182), 8, false, 0.02f));
            var ceilTex = HistKit.Tiles("labceil", HistKit.Srgb(205, 205, 200), HistKit.Srgb(205, 205, 200), HistKit.Srgb(150, 150, 146), 2, false, 0.02f);
            var ceil = Own(WorldKit.Lit(HistKit.Srgb(200, 200, 196), 0.1f, 0, ceilTex, new Color(0.35f, 0.36f, 0.36f))); ceil.SetTexture("_EmissionMap", ceilTex);
            Room(x0, x1, z0, z1, H, floor, new Vector2(0.6f, 0.6f), wall, 1.2f, ceil);
            ceil.SetTextureScale("_BaseMap", new Vector2(0.8f, 0.8f));
            // fluorescent ceiling panels
            var tube = Glow(new Color(0.92f, 0.98f, 1f), 2.2f);
            for (int i = -2; i <= 2; i++) for (int j = 0; j < 5; j++)
                    Box("Tube", new Vector3(0.5f, 0.03f, 1.3f), new Vector3(i * 2.6f, H - 0.02f, z0 + 1.2f + j * 2.6f), tube, 0, false);
            // tape-drive racks along the back wall
            var cab = Mat(cabCol, 0.45f, 0.2f);
            var dark = Mat(HistKit.Srgb(40, 44, 48), 0.5f, 0.2f);
            var reelMat = Mat(HistKit.Srgb(170, 170, 175), 0.6f, 0.8f);
            var tapeMat = Mat(HistKit.Srgb(60, 40, 30), 0.4f);
            var glass = Own(WorldKit.Lit(new Color(0.6f, 0.7f, 0.75f, 1f), 0.95f, 0));
            var reels = new List<(Transform tf, float speed, float phase)>();
            for (int i = 0; i < 6 && tapes; i++)
            {
                var r = new GameObject("TapeDrive" + i).transform; r.SetParent(R, false); r.localPosition = new Vector3(-5.6f + i * 1.0f + (i >= 3 ? 4.2f : 0), 0, z0 + 0.45f);
                Box("Cab", new Vector3(0.82f, 1.95f, 0.7f), new Vector3(0, 0.975f, 0), cab, 0, true, 0.01f, r);
                Box("Window", new Vector3(0.66f, 0.82f, 0.02f), new Vector3(0, 1.42f, 0.355f), dark, 0, false, 0, r);
                for (int k = 0; k < 2; k++)
                {
                    var reel = new GameObject("Reel").transform; reel.SetParent(r, false); reel.localPosition = new Vector3(0, 1.62f - k * 0.42f, 0.37f);
                    Mesh("Flange", HistKit.Disc(28), Vector3.zero, Quaternion.Euler(0, 180, 0), Vector3.one * 0.16f, reelMat, false, reel);
                    Mesh("Tape", HistKit.Disc(28), new Vector3(0, 0, 0.003f), Quaternion.Euler(0, 180, 0), Vector3.one * (0.09f + 0.04f * HistKit.Hash(i * 3 + k)), tapeMat, false, reel);
                    for (int s = 0; s < 3; s++) Box("Spoke", new Vector3(0.012f, 0.13f, 0.005f), new Vector3(0, 0, 0.006f), reelMat, 0, false, 0, reel).transform.localRotation = Quaternion.Euler(0, 0, s * 60);
                    reels.Add((reel, (k == 0 ? 1 : -1) * (40 + 60 * HistKit.Hash(i + 10 * k)), HistKit.Hash(i * 7 + k) * 20));
                }
                Box("Panel", new Vector3(0.66f, 0.5f, 0.02f), new Vector3(0, 0.65f, 0.355f), Mat(HistKit.Srgb(130, 140, 145), 0.4f), 0, false, 0, r);
            }
            tickers.Add(t => { foreach (var (tf, sp, ph) in reels) { float a = (Mathf.Repeat(t + ph, 9f) < 6f ? (t + ph) * sp : (t + ph) * sp * 0.15f); tf.localRotation = Quaternion.Euler(0, 0, a); } });
            // mainframe cabinets with blinking lamp panels (left + right walls)
            var lampTex = new PixCanvas(32, 64, true) { additive = false };
            var lampMat = Own(WorldKit.Lit(new Color(0.15f, 0.15f, 0.15f), 0.3f, 0, null, Color.white)); lampMat.SetTexture("_EmissionMap", lampTex.tex); lampMat.SetTexture("_BaseMap", lampTex.tex);
            lampMat.SetColor("_EmissionColor", Color.white * 2.2f);
            int lastStep = -1;
            tickers.Add(t =>
            {
                int st = Mathf.FloorToInt(t * 6f); if (st == lastStep) return; lastStep = st;
                lampTex.Clear(new Color(0.06f, 0.06f, 0.07f));
                for (int y = 2; y < 62; y += 4) for (int x = 2; x < 30; x += 4)
                    {
                        bool on = HistKit.Hash(x * 31 + y * 7 + Mathf.FloorToInt(st / (1 + (x + y) % 4)) * 13) > 0.55f;
                        lampTex.Rect(x, y, x + 2, y + 2, on ? (y > 40 ? new Color(1f, 0.35f, 0.2f) : new Color(1f, 0.85f, 0.45f)) : new Color(0.15f, 0.12f, 0.1f));
                    }
                lampTex.Apply();
            });
            for (int side = -1; side <= 1; side += 2)
                for (int i = 0; i < frames; i++)
                {
                    var c = new GameObject("Mainframe").transform; c.SetParent(R, false);
                    c.localPosition = new Vector3(side * (x1 - 0.45f), 0, -3.4f + i * 1.25f); c.localRotation = Quaternion.Euler(0, -side * 90, 0);
                    Box("Body", new Vector3(1.15f, 1.9f, 0.8f), new Vector3(0, 0.95f, 0), i == 1 ? Mat(accentCol, 0.4f, 0.1f) : cab, 0, true, 0.01f, c);
                    var q = MeshKit.Quad(0.5f, 1.0f); owned.Add(q);
                    var lp = WorldKit.Obj(c, "Lamps", q, lampMat, false); lp.transform.localPosition = new Vector3(0, 1.25f, 0.405f);
                    Box("Stripe", new Vector3(1.15f, 0.08f, 0.02f), new Vector3(0, 1.82f, 0.405f), dark, 0, false, 0, c);
                }
            // the operator console (desk with buttons, typewriter, a small round scope) at [1.2, -0.7]
            if (console)
            {
                var con = new GameObject("Console").transform; con.SetParent(R, false); con.localPosition = new Vector3(2.6f, 0, -1.9f); con.localRotation = Quaternion.Euler(0, -20, 0);
                Box("Desk", new Vector3(1.8f, 0.74f, 0.8f), new Vector3(0, 0.37f, 0), cab, 0, true, 0.01f, con);
                Box("Slope", new Vector3(1.6f, 0.45f, 0.35f), new Vector3(0, 0.95f, -0.2f), dark, 0, true, 0.01f, con).transform.localRotation = Quaternion.Euler(-25, 0, 0);
                var btn = Mat(HistKit.Srgb(220, 60, 40), 0.4f); var btn2 = Mat(HistKit.Srgb(240, 220, 120), 0.4f);
                for (int i = 0; i < 12; i++) Box("Key", new Vector3(0.05f, 0.03f, 0.05f), new Vector3(-0.6f + i * 0.11f, 0.755f, 0.22f), i % 3 == 0 ? btn : btn2, 0, false, 0, con);
                Box("Typewriter", new Vector3(0.5f, 0.18f, 0.35f), new Vector3(0.45f, 0.83f, 0.12f), Mat(HistKit.Srgb(90, 100, 96), 0.4f), 0, true, 0.02f, con);
                // chair
                var seat = Mat(HistKit.Srgb(60, 70, 80), 0.3f);
                Box("ChairSeat", new Vector3(0.45f, 0.08f, 0.45f), new Vector3(2.4f, 0.48f, -1.1f), seat, -20, true, 0.02f);
                Cyl("ChairPost", 0.03f, 0.44f, new Vector3(2.4f, 0.02f, -1.1f), dark, true, 8);
                Box("Paper", new Vector3(0.35f, 0.12f, 0.28f), new Vector3(2.7f, 0.8f, -1.75f), Mat(HistKit.Srgb(240, 238, 230), 0.1f), -14, true);
            }
            // wall clock, chalkboard, the room's sign, cable trays
            var boardTex = SignTex.Make(256, 128, HistKit.Srgb(36, 52, 44), HistKit.Srgb(230, 236, 226), 2, HistKit.Srgb(120, 90, 60), board);
            Panel("Chalkboard", 2.4f, 1.2f, new Vector3(-1.2f, 1.75f, z0 + 0.02f), 0, Mat(Color.white, 0.15f, 0, boardTex));
            if (!string.IsNullOrEmpty(sign))
            {
                float sw = Mathf.Max(1.5f, sign.Length * 0.11f); // long names get a wider sign (same letter size)
                var signTex = SignTex.Make(Mathf.RoundToInt(256 * sw / 1.5f), 48, HistKit.Srgb(240, 236, 220), HistKit.Srgb(30, 30, 40), 3, HistKit.Srgb(30, 30, 40), sign);
                Panel("Sign", sw, 0.28f, new Vector3(-1.2f, 2.65f, z0 + 0.02f), 0, Mat(Color.white, 0.2f, 0, signTex));
            }
            var face = Mat(HistKit.Srgb(240, 236, 226), 0.3f);
            Mesh("Clock", HistKit.Disc(32), new Vector3(1.4f, 2.5f, z0 + 0.02f), Quaternion.Euler(0, 180, 0), Vector3.one * 0.2f, face, false);
            var hand = Box("Hand", new Vector3(0.012f, 0.15f, 0.005f), new Vector3(1.4f, 2.5f, z0 + 0.03f), dark, 0, false);
            var hand2 = Box("Hand2", new Vector3(0.015f, 0.1f, 0.005f), new Vector3(1.4f, 2.5f, z0 + 0.03f), dark, 0, false);
            tickers.Add(t => { hand.transform.localRotation = Quaternion.Euler(0, 0, -t * 6f); hand.transform.localPosition = new Vector3(1.4f, 2.5f, z0 + 0.03f) + hand.transform.localRotation * new Vector3(0, 0.07f, 0); hand2.transform.localRotation = Quaternion.Euler(0, 0, -120 - t * 0.5f); hand2.transform.localPosition = new Vector3(1.4f, 2.5f, z0 + 0.035f) + hand2.transform.localRotation * new Vector3(0, 0.045f, 0); });
            Box("CableTray", new Vector3(13.5f, 0.06f, 0.35f), new Vector3(0, H - 0.35f, z0 + 0.4f), dark, 0, false);
            // filing cabinet + paper stack + a cart with tape reels
            Box("Filing", new Vector3(0.5f, 1.3f, 0.6f), new Vector3(-6.5f, 0.65f, 1.6f), Mat(HistKit.Srgb(110, 120, 100), 0.35f, 0.3f), 90, true, 0.01f);
            Dress(z0, H); // [rooms]
            // lighting: cool fluorescent
            key = DirLight("Key", new Vector3(0.25f, 0.9f, 0.35f), new Color(0.95f, 0.98f, 1f), 1.0f, true);
            DirLight("Fill", new Vector3(-0.3f, 0.4f, 1f), new Color(0.9f, 0.95f, 1f), 0.35f, false);
            PointLight("Ceil1", new Vector3(-2.6f, H - 0.3f, 0), new Color(0.9f, 0.97f, 1f), 1.6f, 7f);
            PointLight("Ceil2", new Vector3(2.6f, H - 0.3f, 0), new Color(0.9f, 0.97f, 1f), 1.6f, 7f);
            PointLight("Ceil3", new Vector3(0, H - 0.3f, -3.5f), new Color(0.9f, 0.97f, 1f), 1.4f, 6f);
            ambSky = new Color(0.55f, 0.58f, 0.6f); ambEq = new Color(0.45f, 0.47f, 0.48f); ambGround = new Color(0.32f, 0.33f, 0.33f);
        }
    }

    // ==================================================================== TAVERN
    public class TavernWorld : HistWorld
    {
        protected override void BuildSet()
        {
            Spot("corner", 1.5f, -0.8f, -30);
            Spot("bar", -1.2f, -1.3f, 0);
            walk = new Rect(-5, -3.5f, 10, 8);
            wideCam = new Vector3(0.6f, 1.6f, 5.4f); wideLook = new Vector3(0, 1.2f, -3f);
            float x0 = -6.5f, x1 = 6.5f, z0 = -4.6f, z1 = 7, H = 3.1f;
            var floor = Mat(HistKit.Srgb(110, 80, 56), 0.35f, 0, HistKit.Wood("tavfloor", HistKit.Srgb(120, 84, 56), HistKit.Srgb(70, 46, 30), 6, true));
            var wall = Mat(HistKit.Srgb(150, 110, 76), 0.35f, 0, HistKit.Wood("tavwall", HistKit.Srgb(150, 104, 66), HistKit.Srgb(96, 62, 38), 8));
            var ceil = Mat(HistKit.Srgb(60, 44, 34), 0.1f);
            Room(x0, x1, z0, z1, H, floor, new Vector2(0.7f, 0.7f), wall, 1.6f, ceil);
            var darkWood = Mat(HistKit.Srgb(70, 40, 24), 0.55f, 0, HistKit.Wood("tavdark", HistKit.Srgb(80, 46, 26), HistKit.Srgb(40, 22, 12), 5, true));
            var brass = Mat(HistKit.Srgb(190, 150, 70), 0.75f, 1f);
            var leather = Mat(HistKit.Srgb(120, 30, 26), 0.45f);
            // ceiling beams
            for (int i = 0; i < 5; i++) Box("Beam", new Vector3(x1 - x0, 0.22f, 0.25f), new Vector3(0, H - 0.11f, z0 + 1 + i * 2.4f), darkWood, 0, false);
            // the bar along the back-left: counter, top, brass foot rail, stools; back bar shelves with bottles + mirror
            var bar = new GameObject("Bar").transform; bar.SetParent(R, false); bar.localPosition = new Vector3(-2.2f, 0, -2.6f);
            Box("Counter", new Vector3(5.2f, 1.05f, 0.65f), new Vector3(0, 0.525f, 0), darkWood, 0, true, 0.02f, bar);
            Box("Top", new Vector3(5.35f, 0.06f, 0.8f), new Vector3(0, 1.08f, 0.03f), Mat(HistKit.Srgb(90, 50, 28), 0.85f), 0, true, 0.02f, bar);
            Mesh("Rail", HistKit.Cyl(10), new Vector3(-2.55f, 0.18f, 0.42f), Quaternion.Euler(0, 0, -90), new Vector3(0.025f, 5.1f, 0.025f), brass, false, bar);
            for (int i = 0; i < 5; i++)
            {
                var p = new Vector3(-2f + i * 1.0f, 0, 0.75f);
                Cyl("StoolPost", 0.035f, 0.72f, p, brass, true, 10, bar); Cyl("StoolBase", 0.2f, 0.03f, p, brass, true, 16, bar);
                Cyl("StoolSeat", 0.2f, 0.1f, p + Vector3.up * 0.72f, leather, true, 18, bar);
                // [extras] seats "stool1".."stool5" (left -> right), facing into the room; stand-up spot in front of each
                var wp = bar.localPosition + p;
                Seat("stool" + (i + 1), new Vector3(wp.x, 0.88f, wp.z), 0f);
                Spot("stool" + (i + 1), wp.x, wp.z + 0.42f, 0f);
            }
            var backBar = new GameObject("BackBar").transform; backBar.SetParent(R, false); backBar.localPosition = new Vector3(-2.2f, 0, z0 + 0.25f);
            Box("Cabinet", new Vector3(5.2f, 0.95f, 0.45f), new Vector3(0, 0.475f, 0), darkWood, 0, true, 0.01f, backBar);
            var mirror = Mat(HistKit.Srgb(90, 80, 70), 0.95f, 1f);
            Box("Mirror", new Vector3(3.2f, 0.9f, 0.02f), new Vector3(0, 1.75f, -0.18f), mirror, 0, false, 0, backBar);
            var shelf = Mat(HistKit.Srgb(90, 56, 32), 0.4f);
            Color[] bc = { HistKit.Srgb(40, 90, 40), HistKit.Srgb(120, 60, 20), HistKit.Srgb(160, 120, 40), HistKit.Srgb(60, 30, 20), HistKit.Srgb(200, 200, 190) };
            var bottleMats = new Material[bc.Length]; for (int i = 0; i < bc.Length; i++) bottleMats[i] = Mat(bc[i], 0.9f, 0.1f);
            var bottle = HistKit.Cached("hk_bottle", () => MeshKit.Lathe(new[] { new Vector2(0.001f, 0), new Vector2(0.04f, 0), new Vector2(0.04f, 0.2f), new Vector2(0.015f, 0.26f), new Vector2(0.014f, 0.32f), new Vector2(0.001f, 0.32f) }, 12));
            for (int s = 0; s < 2; s++)
            {
                Box("Shelf", new Vector3(5.0f, 0.04f, 0.25f), new Vector3(0, 1.3f + s * 0.55f, -0.08f), shelf, 0, true, 0, backBar);
                for (int i = 0; i < 26; i++)
                {
                    float x = -2.4f + i * 0.19f + HistKit.Hash(i + s * 40) * 0.05f; if (Mathf.Abs(x) < 1.6f && s == 0) continue;
                    Mesh("Bottle", bottle, new Vector3(x, 1.32f + s * 0.55f, -0.08f), Quaternion.identity, Vector3.one * (0.9f + HistKit.Hash(i * 3 + s) * 0.35f), bottleMats[(i + s) % bc.Length], false, backBar);
                }
            }
            // glasses + a beer tap on the counter
            var glassMat = Mat(HistKit.Srgb(200, 210, 210), 0.95f);
            var glass = HistKit.Cached("hk_glass", () => MeshKit.Lathe(new[] { new Vector2(0.001f, 0), new Vector2(0.035f, 0), new Vector2(0.042f, 0.14f), new Vector2(0.04f, 0.14f), new Vector2(0.001f, 0.01f) }, 14));
            for (int i = 0; i < 4; i++) Mesh("Glass", glass, new Vector3(-1.6f + i * 0.9f + HistKit.Hash(i) * 0.3f, 1.11f, 0.1f), Quaternion.identity, Vector3.one, glassMat, false, bar);
            Cyl("Tap", 0.03f, 0.4f, new Vector3(0.6f, 1.11f, -0.15f), brass, true, 10, bar);
            // neon signs on the walls (made-up names), flickering a little
            var neons = new List<(Material m, Color c, float seed)>();
            void Neon(string text, Vector3 p, float yaw, float w, float h, Color c, float seed)
            {
                var cv = new PixCanvas(256, 64) { additive = true };
                cv.Clear(new Color(0, 0, 0, 0));
                int s = 4; while (PixCanvas.TextWidth(text, s) > 240 && s > 1) s--;
                float tx = 128 - PixCanvas.TextWidth(text, s) * 0.5f;
                cv.Text(tx, 32 - 3.5f * s, text, s, c * 0.35f, 1); // glow base
                // tube outline: every lit pixel gets a bright core and a halo
                var core = new PixCanvas(256, 64) { additive = true }; core.Clear(new Color(0, 0, 0, 0));
                core.Text(tx, 32 - 3.5f * s, text, s, Color.white, 1);
                for (int y = 0; y < 64; y++) for (int x = 0; x < 256; x++) if (core.Get(x, y).a > 0.5f) cv.Dot(x + 0.5f, y + 0.5f, 0.5f, c, 0.25f, 3f);
                cv.Apply();
                var m = Own(new Material(WorldKit.Find("PolyApp/Flat"))); m.SetTexture("_MainTex", cv.tex); m.SetColor("_Color", Color.white * 3f);
                var q = MeshKit.Quad(w, h); owned.Add(q);
                var g = WorldKit.Obj(R, "Neon_" + text, q, m, false); g.transform.localPosition = p; g.transform.localRotation = Quaternion.Euler(0, yaw, 0);
                neons.Add((m, c, seed));
                PointLight("NeonLight", p + Quaternion.Euler(0, yaw, 0) * Vector3.forward * 0.5f, c, 0.9f, 3.5f);
            }
            Neon("BREWSKI", new Vector3(-2.2f, 2.55f, z0 + 0.04f), 0, 2.0f, 0.5f, new Color(1f, 0.25f, 0.2f), 1);
            Neon("GOLD TAP", new Vector3(x0 + 0.04f, 2.1f, -1.4f), 90, 1.8f, 0.45f, new Color(1f, 0.75f, 0.2f), 2);
            Neon("SKIPPER'S", new Vector3(2.8f, 2.4f, z0 + 0.04f), 0, 2.2f, 0.5f, new Color(0.3f, 0.7f, 1f), 3);
            Neon("OPEN", new Vector3(x1 - 0.04f, 2.0f, 0.5f), -90, 1.1f, 0.4f, new Color(1f, 0.3f, 0.7f), 4);
            tickers.Add(t =>
            {
                foreach (var (m, c, seed) in neons)
                {
                    float f = 1f;
                    float n = HistKit.Hash(Mathf.Floor(t * 12f) + seed * 101f);
                    if (seed == 4 && n > 0.93f) f = 0.25f;
                    else f = 0.92f + 0.08f * Mathf.Sin(t * 50f + seed);
                    m.SetColor("_Color", Color.white * 3f * f);
                }
            });
            // pinball machine (right wall), with blinking backglass
            var pin = new GameObject("Pinball").transform; pin.SetParent(R, false); pin.localPosition = new Vector3(4.9f, 0, -2.6f); pin.localRotation = Quaternion.Euler(0, -60, 0);
            var pinBody = Mat(HistKit.Srgb(40, 50, 120), 0.5f);
            Box("Cabinet", new Vector3(0.7f, 0.35f, 1.3f), new Vector3(0, 0.85f, 0), pinBody, 0, true, 0.01f, pin).transform.localRotation = Quaternion.Euler(-6, 0, 0);
            for (int i = 0; i < 4; i++) Box("Leg", new Vector3(0.06f, 0.75f, 0.06f), new Vector3((i % 2 == 0 ? -0.3f : 0.3f), 0.37f, (i < 2 ? -0.58f : 0.58f)), Mat(HistKit.Srgb(180, 180, 185), 0.7f, 0.9f), 0, true, 0, pin);
            Box("Head", new Vector3(0.7f, 0.75f, 0.18f), new Vector3(0, 1.45f, -0.62f), pinBody, 0, true, 0.01f, pin);
            var glassTex = new PixCanvas(64, 64) { additive = false };
            var bgMat = Own(WorldKit.Lit(Color.white, 0.6f, 0, glassTex.tex, Color.white)); bgMat.SetTexture("_EmissionMap", glassTex.tex); bgMat.SetColor("_EmissionColor", Color.white * 1.6f);
            var bq = MeshKit.Quad(0.62f, 0.62f); owned.Add(bq);
            var bgo = WorldKit.Obj(pin, "Backglass", bq, bgMat, false); bgo.transform.localPosition = new Vector3(0, 1.48f, -0.52f);
            var playTex = SignTex.Make(64, 128, HistKit.Srgb(20, 20, 60), HistKit.Srgb(255, 200, 60), 1, null, "* * *", "BUMPER", "* * *");
            var playMat = Own(WorldKit.Lit(Color.white, 0.8f, 0, playTex, Color.white)); playMat.SetTexture("_EmissionMap", playTex); playMat.SetColor("_EmissionColor", Color.white * 0.6f);
            var pq = MeshKit.Quad(0.62f, 1.2f); owned.Add(pq);
            var pgo = WorldKit.Obj(pin, "Playfield", pq, playMat, false); pgo.transform.localPosition = new Vector3(0, 1.04f, 0); pgo.transform.localRotation = Quaternion.Euler(-96, 0, 0);
            int lastB = -1;
            tickers.Add(t =>
            {
                int st = Mathf.FloorToInt(t * 5f); if (st == lastB) return; lastB = st;
                glassTex.Clear(HistKit.Srgb(30, 10, 60));
                glassTex.TextCentered(32, 44, "SPACE", 2, HistKit.Srgb(255, 220, 80));
                glassTex.TextCentered(32, 30, "RACE", 2, HistKit.Srgb(255, 120, 200));
                for (int i = 0; i < 8; i++) { bool on = ((st + i) % 4) < 2; glassTex.Disc(6 + i * 7.4f, 10, 2.4f, on ? new Color(1f, 0.9f, 0.3f) : new Color(0.3f, 0.2f, 0.1f)); }
                glassTex.TextCentered(32, 52, (1200 + (st * 37 % 9000)).ToString(), 1, new Color(1, 0.4f, 0.2f));
                glassTex.Apply();
            });
            // booths / tables on the right with a candle lamp, a jukebox in the back right corner, framed pictures
            var table = Mat(HistKit.Srgb(80, 48, 28), 0.6f);
            for (int i = 0; i < 2; i++)
            {
                var p = new Vector3(3.6f + i * 1.6f, 0, 2.4f + i * 1.8f);
                Cyl("TablePost", 0.05f, 0.72f, p, darkWood, true, 10); Cyl("TableTop", 0.42f, 0.04f, p + Vector3.up * 0.72f, table, true, 24);
                var cand = Glow(new Color(1f, 0.55f, 0.2f), 3f);
                Cyl("Candle", 0.04f, 0.1f, p + Vector3.up * 0.76f, cand, false, 10);
                PointLight("Candle", p + Vector3.up * 0.95f, new Color(1f, 0.6f, 0.3f), 0.6f, 2.5f);
                for (int c = 0; c < 2; c++) { var cp = p + new Vector3(c == 0 ? -0.6f : 0.6f, 0, 0); Cyl("Chair", 0.2f, 0.06f, cp + Vector3.up * 0.45f, leather, true, 16); Cyl("ChairPost", 0.03f, 0.45f, cp, darkWood, true, 8); }
            }
            var juke = new GameObject("Jukebox").transform; juke.SetParent(R, false); juke.localPosition = new Vector3(5.6f, 0, -3.9f); juke.localRotation = Quaternion.Euler(0, -35, 0);
            Box("Body", new Vector3(0.9f, 1.4f, 0.6f), new Vector3(0, 0.7f, 0), Mat(HistKit.Srgb(150, 60, 30), 0.6f), 0, true, 0.04f, juke);
            var arch = Glow(new Color(1f, 0.6f, 0.2f), 2.2f);
            Mesh("Arch", HistKit.Disc(24), new Vector3(0, 1.4f, 0.305f), Quaternion.Euler(0, 180, 0), new Vector3(0.45f, 0.35f, 1), arch, false, juke);
            var jukeGlow = Glow(new Color(0.3f, 0.9f, 1f), 1.6f);
            Box("Tubes", new Vector3(0.06f, 1.2f, 0.02f), new Vector3(-0.38f, 0.7f, 0.31f), jukeGlow, 0, false, 0, juke); Box("Tubes2", new Vector3(0.06f, 1.2f, 0.02f), new Vector3(0.38f, 0.7f, 0.31f), jukeGlow, 0, false, 0, juke);
            tickers.Add(t => jukeGlow.SetColor("_EmissionColor", Color.Lerp(new Color(0.3f, 0.9f, 1f), new Color(1f, 0.3f, 0.8f), 0.5f + 0.5f * Mathf.Sin(t * 0.8f)) * 1.8f));
            // dart board + framed pictures
            Mesh("Dartboard", HistKit.Disc(32), new Vector3(x0 + 0.03f, 1.6f, 2.8f), Quaternion.Euler(0, -90, 0), Vector3.one * 0.25f, Mat(HistKit.Srgb(30, 30, 30), 0.2f), false);
            Mesh("DartRing", HistKit.Disc(32), new Vector3(x0 + 0.035f, 1.6f, 2.8f), Quaternion.Euler(0, -90, 0), Vector3.one * 0.16f, Mat(HistKit.Srgb(160, 40, 30), 0.2f), false);
            Mesh("DartBull", HistKit.Disc(16), new Vector3(x0 + 0.04f, 1.6f, 2.8f), Quaternion.Euler(0, -90, 0), Vector3.one * 0.03f, Mat(HistKit.Srgb(40, 120, 40), 0.2f), false);
            // lighting: dim, warm, pools of light (pendants over the bar)
            key = DirLight("Key", new Vector3(0.3f, 0.85f, 0.45f), new Color(1f, 0.74f, 0.5f), 0.8f, true);
            DirLight("Fill", new Vector3(-0.3f, 0.3f, 1f), new Color(0.95f, 0.78f, 0.62f), 0.45f, false);
            var lampMat = Glow(new Color(1f, 0.7f, 0.35f), 2.5f);
            var shade = MeshKit.Lathe(new[] { new Vector2(0.22f, 0), new Vector2(0.08f, 0.22f), new Vector2(0.001f, 0.23f) }, 18); owned.Add(shade);
            var shadeMat = Mat(HistKit.Srgb(40, 90, 50), 0.4f);
            for (int i = 0; i < 3; i++)
            {
                var p = new Vector3(-3.8f + i * 1.6f, H - 0.8f, -2.55f);
                Cyl("Cord", 0.008f, 0.8f, p, darkWood, false, 6);
                Mesh("Shade", shade, p - Vector3.up * 0.23f, Quaternion.identity, Vector3.one, shadeMat, false);
                Mesh("Bulb", HistKit.Ball(10), p - Vector3.up * 0.24f, Quaternion.identity, Vector3.one * 0.05f, lampMat, false);
                PointLight("Pendant", p - Vector3.up * 0.35f, new Color(1f, 0.7f, 0.4f), 1.5f, 3.5f);
            }
            PointLight("Room", new Vector3(0.5f, 2.6f, 1.8f), new Color(1f, 0.68f, 0.42f), 1.5f, 8f);
            SpotLight("CornerSpot", new Vector3(2.0f, 2.9f, 0.6f), new Vector3(1.5f, 0.8f, -0.8f), new Color(1f, 0.75f, 0.5f), 3.5f, 5f, 55);
            ambSky = new Color(0.36f, 0.27f, 0.22f); ambEq = new Color(0.34f, 0.24f, 0.17f); ambGround = new Color(0.17f, 0.11f, 0.08f);
        }
    }
}
