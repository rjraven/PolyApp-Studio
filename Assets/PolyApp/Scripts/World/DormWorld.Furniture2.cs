// DormWorld.Furniture2: bookshelf + books, wardrobe, rug, posters, plant, curtains (animated) and Tick().
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PolyApp
{
    public partial class DormWorld
    {
        sealed class CurtainState
        {
            public Mesh mesh;
            public Vector3[] baseV;
            public Vector3[] work;
            public float height;
            public float phase;
        }
        readonly List<CurtainState> curtains = new List<CurtainState>();
        float lastTickT = -999f;

        // ------------------------------------------------------------ bookshelf on the right wall (open side faces -X)
        void BuildShelf()
        {
            Transform S = rootStatic;
            Quaternion id = Quaternion.identity;
            float xc = 2.15f, zc = -0.55f, zw = 1.1f;
            Bx(S, "ShelfSideA", new Vector3(xc, 0.9f, -1.085f), new Vector3(0.30f, 1.8f, 0.03f), 0.004f, mShelfWood, TWood);
            Bx(S, "ShelfSideB", new Vector3(xc, 0.9f, -0.015f), new Vector3(0.30f, 1.8f, 0.03f), 0.004f, mShelfWood, TWood);
            Bx(S, "ShelfBack", new Vector3(2.294f, 0.9f, zc), new Vector3(0.012f, 1.8f, zw), 0f, mShelfWood, TWood);
            float[] ys = { 0.06f, 0.44f, 0.82f, 1.20f, 1.58f, 1.79f };
            for (int i = 0; i < ys.Length; i++)
                Bx(S, "ShelfBoard" + i, new Vector3(xc - 0.006f, ys[i], zc), new Vector3(0.288f, 0.025f, zw - 0.06f), 0.003f, mShelfWood, TWood);

            // books: one combined mesh per bay, deterministic layout
            var rng = new System.Random(4242);
            for (int bay = 0; bay < 4; bay++)
            {
                float bottom = ys[bay] + 0.0125f;
                float maxH = 0.30f;
                float z = -1.058f;
                float zEnd = (bay == 1 || bay == 3) ? -0.30f - (float)rng.NextDouble() * 0.2f : -0.045f;
                var meshes = new List<Mesh>();
                var xf = new List<Matrix4x4>();
                while (z < zEnd)
                {
                    if (rng.NextDouble() < 0.10) { z += 0.01f + (float)rng.NextDouble() * 0.03f; continue; }
                    float w = 0.022f + (float)rng.NextDouble() * 0.026f;
                    float h = 0.17f + (float)rng.NextDouble() * (maxH - 0.17f);
                    float d = 0.16f + (float)rng.NextDouble() * 0.08f;
                    if (z + w > zEnd + 0.02f) break;
                    int strip = rng.Next(ProcTextures.BookStrips);
                    var m = MeshKit.BoxCell(new Vector3(d, h, w), quality >= 1 ? 0.003f : 0f, 1, ProcTextures.BookCell(strip), "Book");
                    float xFront = 2.03f + (float)rng.NextDouble() * 0.015f;
                    meshes.Add(m);
                    xf.Add(Matrix4x4.TRS(new Vector3(xFront + d * 0.5f, bottom + h * 0.5f, z + w * 0.5f), id, Vector3.one));
                    z += w + 0.001f;
                }
                // a book leaning on the row at the end of bays 1 and 3
                if (bay == 1 || bay == 3)
                {
                    float w = 0.034f, h = 0.26f, d = 0.2f, lean = -13f * Mathf.Deg2Rad;
                    var m = MeshKit.BoxCell(new Vector3(d, h, w), 0.003f, 1, ProcTextures.BookCell(rng.Next(ProcTextures.BookStrips)), "BookLean");
                    float zb = z + 0.05f;
                    Vector3 c = new Vector3(2.12f, bottom + h * 0.5f * Mathf.Cos(lean) + w * 0.5f * Mathf.Abs(Mathf.Sin(lean)), zb + h * 0.5f * Mathf.Sin(lean));
                    meshes.Add(m);
                    xf.Add(Matrix4x4.TRS(c, Quaternion.Euler(lean * Mathf.Rad2Deg, 0f, 0f), Vector3.one));
                }
                if (meshes.Count > 0)
                {
                    var combined = MeshKit.Combine(meshes, xf, "Books" + bay);
                    for (int i = 0; i < meshes.Count; i++) KillObj(meshes[i]);
                    Mk(S, "Books" + bay, combined, mBooks, Vector3.zero, id, ShadowCastingMode.Off);
                }
            }

            // top bay: a flat stack of books and a little storage box
            float topB = ys[4] + 0.0125f;
            float[] stackW = { 0.30f, 0.26f, 0.22f };
            float[] stackH = { 0.045f, 0.035f, 0.03f };
            float yy = topB;
            for (int i = 0; i < 3; i++)
            {
                var m = MeshKit.BoxCell(new Vector3(0.21f, stackH[i], stackW[i]), 0.003f, 1, ProcTextures.BookCell(3 + i * 4), "StackBook" + i);
                Mk(S, "StackBook" + i, m, mBooks, new Vector3(2.15f, yy + stackH[i] * 0.5f, -0.85f + i * 0.01f), Quaternion.Euler(0f, 4f * i - 3f, 0f), ShadowCastingMode.Off);
                yy += stackH[i];
            }
            Bx(S, "StorageBox", new Vector3(2.14f, topB + 0.07f, -0.28f), new Vector3(0.22f, 0.14f, 0.30f), 0.01f, mCushionRust, TFab);
        }

        // ------------------------------------------------------------ wardrobe on the left wall
        void BuildWardrobe()
        {
            Transform S = rootStatic;
            Bx(S, "WardrobeBody", new Vector3(-2.02f, 1.05f, 0.85f), new Vector3(0.56f, 2.0f, 1.0f), 0.01f, mWardrobe, TWood);
            Bx(S, "WardrobePlinth", new Vector3(-2.03f, 0.025f, 0.85f), new Vector3(0.52f, 0.05f, 0.96f), 0f, mTrim, 1f);
            Bx(S, "WardrobeCrown", new Vector3(-2.015f, 2.062f, 0.85f), new Vector3(0.58f, 0.025f, 1.03f), 0.006f, mWardrobe, TWood);
            Bx(S, "WardrobeDoorA", new Vector3(-1.731f, 1.05f, 0.602f), new Vector3(0.018f, 1.94f, 0.488f), 0.005f, mWardrobe, TWood);
            Bx(S, "WardrobeDoorB", new Vector3(-1.731f, 1.05f, 1.098f), new Vector3(0.018f, 1.94f, 0.488f), 0.005f, mWardrobe, TWood);
            Bx(S, "WardrobeHandleA", new Vector3(-1.711f, 1.05f, 0.82f), new Vector3(0.014f, 0.22f, 0.014f), 0.005f, mChrome, 1f, ShadowCastingMode.Off);
            Bx(S, "WardrobeHandleB", new Vector3(-1.711f, 1.05f, 0.88f), new Vector3(0.014f, 0.22f, 0.014f), 0.005f, mChrome, 1f, ShadowCastingMode.Off);
        }

        // ------------------------------------------------------------ rug, posters, plant
        void BuildDecor()
        {
            Transform S = rootStatic;
            Quaternion id = Quaternion.identity;

            // rug (thin slab for an edge + the patterned quad on top)
            Bx(S, "RugEdge", new Vector3(0f, 0.0025f, 0.45f), new Vector3(2.02f, 0.005f, 1.42f), 0.0015f, mRugEdge, 1f, ShadowCastingMode.Off);
            var rugQ = MeshKit.Quad(2.0f, 1.4f, 1f, 1f, "RugQuad");
            Mk(S, "Rug", rugQ, mRug, new Vector3(0f, 0.0075f, 0.45f), Quaternion.Euler(-90f, 0f, 0f), ShadowCastingMode.Off, true);

            // posters: above the bed on the back wall, between the headboard and the wardrobe on the left wall
            Bx(S, "PosterFrameA", new Vector3(-1.3f, 1.65f, -RZ + 0.008f), new Vector3(0.54f, 0.747f, 0.016f), 0.002f, mPosterFrame, 1f, ShadowCastingMode.Off);
            var qa = MeshKit.Quad(0.5f, 0.707f, 1f, 1f, "PosterA");
            Mk(S, "PosterA", qa, mPosterA, new Vector3(-1.3f, 1.65f, -RZ + 0.0165f), id, ShadowCastingMode.Off, true);

            Bx(S, "PosterFrameB", new Vector3(-RX + 0.008f, 1.55f, -0.35f), new Vector3(0.016f, 0.747f, 0.54f), 0.002f, mPosterFrame, 1f, ShadowCastingMode.Off);
            var qb = MeshKit.Quad(0.5f, 0.707f, 1f, 1f, "PosterB");
            Mk(S, "PosterB", qb, mPosterB, new Vector3(-RX + 0.0165f, 1.55f, -0.35f), Quaternion.Euler(0f, 90f, 0f), ShadowCastingMode.Off, true);

            // plant on the window sill
            Vector3 pot = new Vector3(1.05f, WinY0 + 0.008f, -RZ + 0.07f);
            Cyl(S, "PlantPot", pot, 0.05f, 0.09f, 0.006f, mPot, id, ShadowCastingMode.Off);
            Cyl(S, "PlantSoil", pot + new Vector3(0f, 0.082f, 0f), 0.044f, 0.004f, 0f, mSoil, id, ShadowCastingMode.Off);
            var leaf = MeshKit.Sphere(1f, 10, 7, 1f, "Leaf");
            int nLeaves = quality >= 1 ? 10 : 6;
            var rng = new System.Random(77);
            Vector3 c0 = pot + new Vector3(0f, 0.09f, 0f);
            for (int i = 0; i < nLeaves; i++)
            {
                float th = (i * 360f / nLeaves + (float)rng.NextDouble() * 20f) * Mathf.Deg2Rad;
                float el = (35f + (float)rng.NextDouble() * 35f) * Mathf.Deg2Rad;
                Vector3 dir = new Vector3(Mathf.Cos(th) * Mathf.Cos(el), Mathf.Sin(el), Mathf.Sin(th) * Mathf.Cos(el));
                float len = 0.06f + (float)rng.NextDouble() * 0.035f;
                var go = Mk(S, "Leaf" + i, leaf, mLeaf, c0 + dir * len * 0.95f, Quaternion.LookRotation(dir, Vector3.up), ShadowCastingMode.Off);
                go.transform.localScale = new Vector3(0.026f, 0.004f, len);
            }
        }

        // ------------------------------------------------------------ curtains (animated -> not statically batched)
        void BuildCurtains()
        {
            Transform D = rootDyn;
            Quaternion id = Quaternion.identity;
            float rodY = 2.30f, z = -RZ + 0.10f;
            Rod(D, "CurtainRod", new Vector3(-0.50f, rodY, z), new Vector3(1.90f, rodY, z), 0.012f, mRodMetal, ShadowCastingMode.Off);
            var fin = MeshKit.Sphere(0.024f, 12, 8, 4f, "Finial");
            Mk(D, "FinialL", fin, mRodMetal, new Vector3(-0.51f, rodY, z), id, ShadowCastingMode.Off);
            Mk(D, "FinialR", fin, mRodMetal, new Vector3(1.91f, rodY, z), id, ShadowCastingMode.Off);

            int segX = quality >= 2 ? 40 : (quality == 1 ? 28 : 16);
            AddCurtain(D, "CurtainL", new Vector3(-0.22f, 1.08f, z + 0.012f), 0.50f, 1.22f, segX, 0.3f);
            AddCurtain(D, "CurtainR", new Vector3(1.62f, 1.08f, z + 0.012f), 0.50f, 1.22f, segX, 2.1f);
        }

        void AddCurtain(Transform parent, string nm, Vector3 pos, float w, float h, int segX, float phase)
        {
            var mesh = MeshKit.Cloth(w, h, 0.035f, 4f, segX, 6, 0.012f, 2f, 2.4f, nm);
            var go = Mk(parent, nm, mesh, mCurtain, pos, Quaternion.identity, ShadowCastingMode.On, true);
            var cs = new CurtainState();
            cs.mesh = mesh;
            cs.baseV = mesh.vertices;
            cs.work = new Vector3[cs.baseV.Length];
            System.Array.Copy(cs.baseV, cs.work, cs.baseV.Length);
            cs.height = h;
            cs.phase = phase;
            curtains.Add(cs);
        }

        /// <summary>Gentle curtain sway, a pure function of t (deterministic, allocation free).</summary>
        public override void Tick(float t)
        {
            if (curtains.Count == 0) return;
            if (Mathf.Abs(t - lastTickT) < 1e-4f) return;
            lastTickT = t;
            const float amp = 0.011f;
            for (int c = 0; c < curtains.Count; c++)
            {
                var cs = curtains[c];
                if (cs.mesh == null) continue;
                var bv = cs.baseV; var wv = cs.work;
                for (int i = 0; i < bv.Length; i++)
                {
                    Vector3 v = bv[i];
                    float s = 1f - Mathf.Clamp01(v.y / cs.height);
                    s *= s;
                    float wave = Mathf.Sin(t * 0.8f + cs.phase + v.x * 3f) * 0.6f + Mathf.Sin(t * 1.9f + cs.phase * 1.7f + v.x * 5f) * 0.4f;
                    v.z += amp * s * wave;
                    wv[i] = v;
                }
                cs.mesh.SetVertices(wv);
            }
        }
    }
}
