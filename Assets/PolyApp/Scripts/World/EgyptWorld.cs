// [history] EgyptWorld ("preset": "egypt"): desert at golden hour. Flat sand where the cast stands, dunes rising behind,
// three pyramids far back in warm haze (linear fog), an obelisk, broken columns, stone blocks, two palms, the sun low on the
// right. A stone slab "table" at [0.9, -0.4] (top 0.72 m; a prop "at": "table" stands on it).
// Places: center, left, right, back, front, table. time: day (= golden hour), sunset, night (moonlit).
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PolyApp
{
    public class EgyptWorld : HistWorld
    {
        public static readonly Vector3 TableTop = new Vector3(0.9f, 0.72f, -0.4f);

        protected override void BuildSet()
        {
            Spot("table", 0.9f, -0.4f, 0);
            surfaces["table"] = TableTop;
            walk = new Rect(-6, -5, 12, 9);
            wideCam = new Vector3(0.8f, 1.7f, 6.5f); wideLook = new Vector3(0, 1.4f, -4f);
            useSky = true; fog = true; roomLike = false;
            BuildSand();
            BuildPyramids();
            BuildRuins();
            BuildPalms();
            BuildLights();
        }

        static float Dune(float x, float z)
        {
            // flat where the cast stands (|x| < 7, -7 < z < 8), dunes rising behind and to the sides
            float far = Mathf.Clamp01((Mathf.Max(-z - 7f, Mathf.Abs(x) - 9f, z - 10f)) / 25f);
            float d = (Mathf.PerlinNoise(x * 0.018f + 4, z * 0.024f + 1) - 0.35f) * 9f + (Mathf.PerlinNoise(x * 0.06f, z * 0.05f + 9) - 0.5f) * 2.4f;
            float rip = (Mathf.PerlinNoise(x * 0.7f, z * 0.45f) - 0.5f) * 0.035f;
            return Mathf.Max(-0.2f, d) * far * far + rip;
        }

        void BuildSand()
        {
            int nx = quality >= 1 ? 150 : 100, nz = quality >= 1 ? 150 : 100;
            float X = 380, Z0 = -390, Z1 = 60;
            var v = new Vector3[(nx + 1) * (nz + 1)]; var uv = new Vector2[v.Length];
            for (int j = 0; j <= nz; j++)
                for (int i = 0; i <= nx; i++)
                {
                    float s = i / (float)nx * 2 - 1; float x = Mathf.Sign(s) * Mathf.Pow(Mathf.Abs(s), 2.2f) * X;
                    float u = j / (float)nz;
                    float z = u < 0.85f ? Mathf.Lerp(Z0, 0, Mathf.Pow(u / 0.85f, 0.38f)) : Mathf.Lerp(0, Z1, Mathf.Pow((u - 0.85f) / 0.15f, 1.8f));
                    if (j == 0) z = Z0;
                    v[j * (nx + 1) + i] = new Vector3(x, Dune(x, z), z);
                    uv[j * (nx + 1) + i] = new Vector2(x, z) * 0.3f;
                }
            var t = new int[nx * nz * 6]; int k = 0;
            for (int j = 0; j < nz; j++) for (int i = 0; i < nx; i++)
                {
                    int a = j * (nx + 1) + i, b = a + 1, c = a + nx + 1, d = c + 1;
                    t[k++] = a; t[k++] = c; t[k++] = b; t[k++] = b; t[k++] = c; t[k++] = d;
                }
            var m = new UnityEngine.Mesh { name = "Desert", indexFormat = IndexFormat.UInt32 };
            m.vertices = v; m.uv = uv; m.triangles = t; m.RecalculateNormals(); m.RecalculateTangents(); m.RecalculateBounds(); owned.Add(m);
            var tex = WorldKit.Grain(new Color(0.74f, 0.56f, 0.36f), new Color(0.90f, 0.72f, 0.50f), 21, "desert");
            var go = WorldKit.Obj(R, "Desert", m, Mat(Color.white, 0.12f, 0, tex), false);
            go.GetComponent<MeshRenderer>().receiveShadows = true;
        }

        void BuildPyramids()
        {
            var stone = Mat(HistKit.Srgb(214, 172, 120), 0.08f, 0, WorldKit.Grain(new Color(.62f, .5f, .36f), new Color(.8f, .66f, .48f), 33, "pyr"));
            // (the render camera's far plane is 400 m: everything stays inside ~380 m)
            var pyr = new[] { (new Vector3(-80, -1.5f, -290), 128f, 82f, 8f), (new Vector3(40, -1.5f, -335), 122f, 78f, 20f), (new Vector3(128, -1.5f, -262), 60f, 38f, -6f) };
            foreach (var (p, b, h, yaw) in pyr)
                Mesh("Pyramid", HistKit.Pyramid(), p, Quaternion.Euler(0, yaw, 0), new Vector3(b, h, b), stone, false);
            Mesh("PyramidS1", HistKit.Pyramid(), new Vector3(170, -1, -240), Quaternion.Euler(0, 3, 0), new Vector3(18, 12, 18), stone, false);
            Mesh("PyramidS2", HistKit.Pyramid(), new Vector3(192, -1, -236), Quaternion.Euler(0, 3, 0), new Vector3(15, 10, 15), stone, false);
            var ridge = Mat(HistKit.Srgb(170, 120, 82), 0.05f);
            for (int i = 0; i < 6; i++)
            {
                float x = -330 + i * 130 + HistKit.Hash(i) * 30;
                Mesh("Ridge" + i, WorldKit.Rock(40 + i, 0.3f, 18), new Vector3(x, -6, -365 + HistKit.Hash(i + 9) * 15), Quaternion.Euler(0, i * 40, 0), new Vector3(100, 14 + HistKit.Hash(i + 3) * 12, 30), ridge, false);
            }
        }

        void BuildRuins()
        {
            var tex = WorldKit.Grain(new Color(.56f, .45f, .33f), new Color(.78f, .66f, .5f), 7, "egstone");
            var stone = Mat(HistKit.Srgb(222, 190, 148), 0.12f, 0, tex);
            var dark = Mat(HistKit.Srgb(170, 140, 108), 0.1f, 0, tex);
            // the stone table: slab on two blocks
            Box("TableSlab", new Vector3(1.15f, 0.12f, 0.68f), TableTop - Vector3.up * 0.06f, stone, 4, true, 0.015f);
            Box("TableLegL", new Vector3(0.26f, 0.6f, 0.5f), new Vector3(TableTop.x - 0.36f, 0.3f, TableTop.z), dark, 4, true, 0.02f);
            Box("TableLegR", new Vector3(0.26f, 0.6f, 0.5f), new Vector3(TableTop.x + 0.36f, 0.3f, TableTop.z), dark, 4, true, 0.02f);
            // obelisk back left
            var ob = new GameObject("Obelisk").transform; ob.SetParent(R, false); ob.localPosition = new Vector3(-3.4f, 0, -4.2f);
            Box("ObBase", new Vector3(1.3f, 0.5f, 1.3f), new Vector3(0, 0.25f, 0), dark, 0, true, 0.02f, ob);
            var shaft = MeshKit.Lathe(new[] { new Vector2(0.001f, 0), new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0.36f, 5.2f), new Vector2(0.36f, 5.2f), new Vector2(0.001f, 5.75f) }, 4); owned.Add(shaft);
            Mesh("ObShaft", shaft, new Vector3(0, 0.5f, 0), Quaternion.Euler(0, 45, 0), Vector3.one, stone, true, ob);
            // glyph bands on the obelisk (dark carved strips)
            for (int i = 0; i < 9; i++) Box("Glyph" + i, new Vector3(0.22f, 0.07f, 0.02f), new Vector3(0, 1.0f + i * 0.45f, 0.48f - i * 0.013f), dark, 0, false, 0, ob);
            // broken columns right
            void Column(Vector3 p, int drums, float tilt)
            {
                var c = new GameObject("Column").transform; c.SetParent(R, false); c.localPosition = p; c.localRotation = Quaternion.Euler(tilt, p.x * 20, 0);
                Box("Plinth", new Vector3(0.95f, 0.3f, 0.95f), new Vector3(0, 0.15f, 0), dark, 0, true, 0.02f, c);
                for (int i = 0; i < drums; i++) Cyl("Drum" + i, 0.36f - i * 0.004f, 0.52f, new Vector3(0, 0.3f + i * 0.54f, 0), stone, true, 16, c);
            }
            Column(new Vector3(3.0f, 0, -3.4f), 5, 0); Column(new Vector3(4.4f, 0, -2.4f), 2, 0); Column(new Vector3(-5.6f, 0, -1.5f), 3, 0);
            // fallen drums and blocks scattered
            var rnd = new System.Random(5);
            for (int i = 0; i < 14; i++)
            {
                float x = (float)rnd.NextDouble() * 16 - 8, z = -2.5f - (float)rnd.NextDouble() * 9;
                if (Mathf.Abs(x) < 2.2f && z > -3.2f) x += 3 * Mathf.Sign(x + 0.01f);
                float s = 0.35f + (float)rnd.NextDouble() * 0.6f;
                if (i % 3 == 0) Mesh("Drum", HistKit.Cyl(16), new Vector3(x, s * 0.36f, z), Quaternion.Euler(0, (float)rnd.NextDouble() * 180, 90), new Vector3(0.36f * s * 2, 0.5f, 0.36f * s * 2), stone);
                else Box("Block", new Vector3(s * 1.4f, s * 0.7f, s), new Vector3(x, s * 0.33f, z), i % 2 == 0 ? stone : dark, (float)rnd.NextDouble() * 60 - 30, true, 0.03f);
            }
            // a low ruined wall behind everything
            for (int i = 0; i < 9; i++)
            {
                float h = 0.6f + HistKit.Hash(i + 2) * 1.6f;
                Box("Wall" + i, new Vector3(1.6f, h, 0.7f), new Vector3(-7.5f + i * 1.65f, h * 0.5f - 0.05f, -9.5f - HistKit.Hash(i) * 0.5f), i % 2 == 0 ? stone : dark, HistKit.Hash(i + 4) * 8 - 4, true, 0.03f);
            }
            // a few rocks
            var rock = Mat(HistKit.Srgb(150, 110, 78), 0.15f, 0, tex);
            Mesh("Rock1", WorldKit.Rock(3, 0.4f, 16), new Vector3(-2.6f, -0.15f, -2.0f), Quaternion.identity, new Vector3(0.6f, 0.45f, 0.5f), rock);
            Mesh("Rock2", WorldKit.Rock(6, 0.4f, 16), new Vector3(6.5f, -0.2f, -6f), Quaternion.identity, new Vector3(1.4f, 1f, 1.2f), rock);
        }

        void BuildPalms()
        {
            var trunk = Mat(HistKit.Srgb(110, 82, 56), 0.15f);
            var leaf = Own(WorldKit.Lit(HistKit.Srgb(88, 112, 52), 0.2f)); leaf.SetFloat("_Cull", 0);
            void Palm(Vector3 p, float h, float lean)
            {
                var root = new GameObject("Palm").transform; root.SetParent(R, false); root.localPosition = p;
                Vector3 top = Vector3.zero; int n = 8;
                for (int i = 0; i < n; i++)
                {
                    float u = i / (float)n, u1 = (i + 1) / (float)n;
                    var a = new Vector3(lean * u * u * h, u * h, 0); var b = new Vector3(lean * u1 * u1 * h, u1 * h, 0);
                    var seg = Mesh("Trunk" + i, HistKit.Cyl(10), a, Quaternion.FromToRotation(Vector3.up, b - a), new Vector3(0.17f - u * 0.05f, (b - a).magnitude * 1.05f, 0.17f - u * 0.05f), trunk, true, root);
                    top = b;
                }
                for (int i = 0; i < 9; i++)
                {
                    float ay = i * 40 + HistKit.Hash(i + p.x) * 15;
                    var f = Mesh("Frond" + i, HistKit.Cube(), top, Quaternion.Euler(0, ay, 0) * Quaternion.Euler(0, 0, -25 - HistKit.Hash(i) * 25), new Vector3(2.4f, 0.03f, 0.42f), leaf, true, root);
                    f.transform.localPosition = top + f.transform.localRotation * new Vector3(1.1f, 0, 0);
                }
            }
            Palm(new Vector3(-7.5f, 0, -7.5f), 6.5f, 0.12f); Palm(new Vector3(-9.5f, 0, -5.5f), 5.2f, -0.18f); Palm(new Vector3(8.5f, 0, -9f), 7f, -0.1f);
        }

        void BuildLights()
        {
            Vector3 toSun; Color keyC; float keyK;
            sky = new SkyLook { haze = 1.3f, milky = 0 };
            if (time == "night")
            {
                toSun = new Vector3(-0.45f, 0.45f, -0.6f).normalized;
                sky.zenith = WorldKit.C(8, 14, 34); sky.horizon = WorldKit.C(40, 50, 80); sky.ground = WorldKit.C(10, 9, 9);
                sky.sunDir = toSun; sky.sunColor = Color.black; sky.stars = 1.2f; sky.milky = 0.7f;
                sky.moonDir = toSun; sky.moonRadius = 1.6f * Mathf.Deg2Rad; sky.moonLightFrom = toSun; sky.moonBright = 1.2f;
                sky.lightCol = new Color(0.55f, 0.65f, 0.9f) * 0.7f;
                keyC = new Color(0.6f, 0.7f, 1f); keyK = 1.0f;
                key = DirLight("Moon", new Vector3(0.5f, 0.55f, 0.6f), keyC, keyK, true);
                ambSky = new Color(0.20f, 0.25f, 0.42f); ambEq = new Color(0.16f, 0.18f, 0.28f); ambGround = new Color(0.08f, 0.07f, 0.07f);
                fogColor = new Color(0.08f, 0.10f, 0.17f);
            }
            else
            {
                bool ss = time == "sunset";
                toSun = (ss ? new Vector3(0.82f, 0.10f, -0.45f) : new Vector3(0.78f, 0.24f, -0.3f)).normalized;
                sky.zenith = ss ? WorldKit.C(60, 80, 140) : WorldKit.C(78, 120, 190);
                sky.horizon = ss ? WorldKit.C(255, 150, 90) : WorldKit.C(250, 196, 140);
                sky.ground = WorldKit.C(140, 100, 70);
                sky.sunDir = toSun; sky.sunCos = 0.99993f; sky.sunColor = ss ? new Color(2.2f, 1.0f, 0.42f) : new Color(2.0f, 1.45f, 0.85f);
                sky.lightCol = ss ? new Color(1.3f, 0.75f, 0.45f) : new Color(1.3f, 1.0f, 0.75f);
                keyC = ss ? new Color(1f, 0.62f, 0.36f) : new Color(1f, 0.80f, 0.56f); keyK = ss ? 2.0f : 2.4f;
                // the key comes from the low sun (right, slightly behind) — a front fill keeps faces readable
                key = DirLight("Sun", toSun, keyC, keyK, true);
                ambSky = ss ? new Color(0.42f, 0.38f, 0.48f) : new Color(0.50f, 0.52f, 0.62f);
                ambEq = ss ? new Color(0.55f, 0.36f, 0.25f) : new Color(0.62f, 0.48f, 0.34f);
                ambGround = new Color(0.36f, 0.26f, 0.17f);
                fogColor = ss ? new Color(0.85f, 0.55f, 0.36f) : new Color(0.86f, 0.70f, 0.52f);
            }
            DirLight("Fill", new Vector3(-0.3f, 0.35f, 1f), time == "night" ? new Color(0.35f, 0.45f, 0.75f) : new Color(1f, 0.78f, 0.6f), time == "night" ? 0.5f : 0.6f, false);
            fogStart = 30; fogEnd = 620;
        }
    }
}
