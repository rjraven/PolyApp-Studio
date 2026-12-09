// DormWorld.Furniture: bed + bedding, desk + laptop + lamp + mug, desk chair.
using UnityEngine;
using UnityEngine.Rendering;

namespace PolyApp
{
    public partial class DormWorld
    {
        // set here, used by the lighting code
        Vector3 lampLightPos = new Vector3(1.78f, 1.14f, -1.62f);
        Vector3 lampLightDir = new Vector3(-0.35f, -0.9f, 0.1f);
        Vector3 laptopGlowPos = new Vector3(1.25f, 0.95f, -1.45f);

        // ------------------------------------------------------------ bed (head at the left wall, in the back-left corner)
        void BuildBed()
        {
            Transform S = rootStatic;
            Quaternion id = Quaternion.identity;
            float z0 = -1.525f;

            Bx(S, "BedHeadboard", new Vector3(-2.265f, 0.5f, z0), new Vector3(0.07f, 1.0f, 0.95f), 0.012f, mBedWood, TWood);
            Bx(S, "BedFootboard", new Vector3(-0.335f, 0.275f, z0), new Vector3(0.06f, 0.55f, 0.95f), 0.012f, mBedWood, TWood);
            Bx(S, "BedRailBack", new Vector3(-1.3f, 0.24f, -1.97f), new Vector3(1.94f, 0.2f, 0.05f), 0.008f, mBedWood, TWood);
            Bx(S, "BedRailFront", new Vector3(-1.3f, 0.24f, -1.075f), new Vector3(1.94f, 0.2f, 0.05f), 0.008f, mBedWood, TWood);
            Bx(S, "BedDeck", new Vector3(-1.3f, 0.30f, z0), new Vector3(1.94f, 0.03f, 0.86f), 0f, mBedWood, TWood);
            Vector3[] legs =
            {
                new Vector3(-2.25f, 0.07f, -1.97f), new Vector3(-2.25f, 0.07f, -1.075f),
                new Vector3(-0.35f, 0.07f, -1.97f), new Vector3(-0.35f, 0.07f, -1.075f)
            };
            for (int i = 0; i < legs.Length; i++)
                Bx(S, "BedLeg" + i, legs[i], new Vector3(0.06f, 0.14f, 0.06f), 0.006f, mBedWood, TWood);

            Soft(S, "Mattress", new Vector3(-1.28f, 0.415f, z0), new Vector3(1.9f, 0.2f, 0.87f), 0.05f, 0.012f, 0f, 0.002f, mMattress, id, 1);
            Soft(S, "Duvet", new Vector3(-1.25f, 0.538f, z0), new Vector3(1.36f, 0.07f, 0.92f), 0.03f, 0.012f, 0f, 0.008f, mDuvet, id, 2);
            Soft(S, "Pillow", new Vector3(-2.03f, 0.575f, z0), new Vector3(0.36f, 0.13f, 0.56f), 0.05f, 0.04f, 0.01f, 0.01f, mPillow, Quaternion.Euler(0f, 4f, 0f), 3);
            Soft(S, "BlanketLow", new Vector3(-0.70f, 0.605f, z0), new Vector3(0.46f, 0.065f, 0.86f), 0.025f, 0.01f, 0f, 0.004f, mBlanket, id, 4);
            Soft(S, "BlanketHigh", new Vector3(-0.70f, 0.658f, z0 + 0.005f), new Vector3(0.42f, 0.05f, 0.80f), 0.022f, 0.008f, 0f, 0.004f, mBlanket, Quaternion.Euler(0f, 3f, 0f), 5);
            if (quality >= 1)
                Soft(S, "DecoCushion", new Vector3(-1.75f, 0.62f, -1.78f), new Vector3(0.32f, 0.1f, 0.32f), 0.035f, 0.03f, 0.01f, 0.006f, mCushionRust, Quaternion.Euler(0f, 28f, 0f), 6);
        }

        // ------------------------------------------------------------ desk (back wall, right side, under the window's right half)
        void BuildDesk()
        {
            Transform S = rootStatic;
            Quaternion id = Quaternion.identity;
            const float top = 0.75f;

            Bx(S, "DeskTop", new Vector3(1.5f, top - 0.0175f, -1.675f), new Vector3(1.5f, 0.035f, 0.65f), 0.008f, mDeskWood, TWood);
            Bx(S, "DeskPanelL", new Vector3(0.775f, 0.357f, -1.675f), new Vector3(0.03f, 0.715f, 0.62f), 0.004f, mDeskWood, TWood);
            Bx(S, "DeskDrawers", new Vector3(2.02f, 0.357f, -1.675f), new Vector3(0.44f, 0.715f, 0.62f), 0.006f, mDeskWood, TWood);
            Bx(S, "DeskModesty", new Vector3(1.29f, 0.50f, -1.972f), new Vector3(1.02f, 0.40f, 0.016f), 0.003f, mDeskWood, TWood);
            float[] dy = { 0.125f, 0.36f, 0.595f };
            for (int i = 0; i < 3; i++)
            {
                Bx(S, "DrawerFront" + i, new Vector3(2.02f, dy[i], -1.359f), new Vector3(0.40f, 0.215f, 0.014f), 0.004f, mDeskWood, TWood);
                Bx(S, "DrawerHandle" + i, new Vector3(2.02f, dy[i] + 0.045f, -1.346f), new Vector3(0.11f, 0.012f, 0.014f), 0.004f, mChrome, 1f, ShadowCastingMode.Off);
            }

            BuildLaptop(top);
            BuildLamp(top);
            BuildMug(top);

            if (quality >= 1)
            {
                // notebook + pen
                BxR(S, "Notebook", new Vector3(0.98f, top + 0.009f, -1.52f), new Vector3(0.21f, 0.018f, 0.15f), 0.003f, mNotebook, TFab, Quaternion.Euler(0f, 12f, 0f));
                Rod(S, "Pen", new Vector3(0.90f, top + 0.0225f, -1.47f), new Vector3(1.04f, top + 0.0225f, -1.53f), 0.0045f, mMetalDark, ShadowCastingMode.Off);
                // two stacked books
                var b1 = MeshKit.BoxCell(new Vector3(0.23f, 0.035f, 0.17f), 0.003f, 1, ProcTextures.BookCell(2), "DeskBook1");
                var b2 = MeshKit.BoxCell(new Vector3(0.20f, 0.03f, 0.15f), 0.003f, 1, ProcTextures.BookCell(9), "DeskBook2");
                Mk(S, "DeskBook1", b1, mBooks, new Vector3(0.96f, top + 0.0175f, -1.86f), Quaternion.Euler(0f, 6f, 0f), ShadowCastingMode.Off);
                Mk(S, "DeskBook2", b2, mBooks, new Vector3(0.97f, top + 0.05f, -1.86f), Quaternion.Euler(0f, -14f, 0f), ShadowCastingMode.Off);
            }
        }

        void BuildLaptop(float top)
        {
            Transform S = rootStatic;
            Vector3 lp = new Vector3(1.25f, top + 0.008f, -1.58f);
            Bx(S, "LaptopBase", lp, new Vector3(0.32f, 0.016f, 0.22f), 0.004f, mLaptop, 1f);
            var kb = MeshKit.Quad(0.29f, 0.145f, 1f, 1f, "KeyboardQuad");
            Mk(S, "LaptopKeys", kb, mKeyboard, new Vector3(1.25f, top + 0.0165f, -1.59f), Quaternion.Euler(-90f, 0f, 0f), ShadowCastingMode.Off, true);

            Vector3 hingePos = new Vector3(1.25f, top + 0.016f, -1.69f);
            Quaternion hr = Quaternion.Euler(-14f, 0f, 0f);   // lid leaned back ~104 degrees open
            var hinge = new GameObject("LaptopHinge");
            hinge.transform.SetParent(S, false);
            hinge.transform.localPosition = hingePos;
            hinge.transform.localRotation = hr;
            Bx(hinge.transform, "LaptopLid", new Vector3(0f, 0.1085f, 0f), new Vector3(0.32f, 0.215f, 0.008f), 0.003f, mLaptop, 1f);
            var scr = MeshKit.Quad(0.30f, 0.19f, 1f, 1f, "ScreenQuad");
            Mk(hinge.transform, "LaptopScreen", scr, mScreen, new Vector3(0f, 0.111f, 0.0042f), Quaternion.identity, ShadowCastingMode.Off, false);

            Vector3 centre = hingePos + hr * new Vector3(0f, 0.111f, 0.0042f);
            laptopGlowPos = centre + (hr * Vector3.forward) * 0.22f;
        }

        void BuildLamp(float top)
        {
            Transform S = rootStatic;
            Quaternion id = Quaternion.identity;
            Vector3 b0 = new Vector3(2.0f, top, -1.80f);
            Cyl(S, "LampBase", b0, 0.075f, 0.02f, 0.007f, mLampBody, id);
            Vector3 j0 = b0 + new Vector3(0f, 0.02f, 0f);
            Vector3 j1 = new Vector3(1.97f, 1.06f, -1.74f);
            Vector3 j2 = new Vector3(1.80f, 1.22f, -1.62f);
            Rod(S, "LampArm1", j0, j1, 0.008f, mLampBody, ShadowCastingMode.Off);
            Rod(S, "LampArm2", j1, j2, 0.008f, mLampBody, ShadowCastingMode.Off);
            var ball = MeshKit.Sphere(0.016f, 12, 8, 4f, "LampJoint");
            Mk(S, "LampJoint1", ball, mLampBody, j1, id, ShadowCastingMode.Off);
            Mk(S, "LampJoint2", ball, mLampBody, j2, id, ShadowCastingMode.Off);

            Vector3 target = new Vector3(1.42f, top, -1.55f);
            Vector3 d = (target - j2).normalized;
            Quaternion rot = Quaternion.FromToRotation(Vector3.down, d);
            var outer = MeshKit.Lathe(new Vector2[] { new Vector2(0.085f, -0.12f), new Vector2(0.025f, 0f), new Vector2(0f, 0f) }, RadSeg, 4f, "ShadeOuter");
            var inner = MeshKit.Lathe(new Vector2[] { new Vector2(0f, -0.004f), new Vector2(0.022f, -0.004f), new Vector2(0.082f, -0.118f) }, RadSeg, 4f, "ShadeInner");
            var shade = MeshKit.Combine(new Mesh[] { outer, inner }, new Matrix4x4[] { Matrix4x4.identity, Matrix4x4.identity }, "LampShade");
            KillObj(outer); KillObj(inner);
            Mk(S, "LampShade", shade, mLampShade, j2, rot, ShadowCastingMode.On);
            var bulb = MeshKit.Sphere(0.02f, 12, 8, 4f, "Bulb");
            Mk(S, "LampBulb", bulb, mBulb, j2 + d * 0.075f, id, ShadowCastingMode.Off, false);

            lampLightPos = j2 + d * 0.09f;
            lampLightDir = d;
        }

        void BuildMug(float top)
        {
            Transform S = rootStatic;
            Quaternion id = Quaternion.identity;
            Vector3 m = new Vector3(1.70f, top, -1.50f);
            var prof = new Vector2[]
            {
                new Vector2(0f, 0f), new Vector2(0.038f, 0f), new Vector2(0.040f, 0.003f), new Vector2(0.040f, 0.003f), new Vector2(0.041f, 0.09f), new Vector2(0.041f, 0.09f),
                new Vector2(0.037f, 0.09f), new Vector2(0.037f, 0.09f), new Vector2(0.037f, 0.008f), new Vector2(0.037f, 0.008f), new Vector2(0f, 0.008f)
            };
            var mesh = MeshKit.Lathe(prof, RadSeg, 4f, "Mug");
            Mk(S, "Mug", mesh, mMug, m, id, ShadowCastingMode.On);
            Cyl(S, "Coffee", m + new Vector3(0f, 0.068f, 0f), 0.036f, 0.002f, 0f, mCoffee, id, ShadowCastingMode.Off);
            Vector3[] hp =
            {
                new Vector3(0.040f, 0.078f, 0f), new Vector3(0.064f, 0.072f, 0f), new Vector3(0.070f, 0.047f, 0f),
                new Vector3(0.060f, 0.022f, 0f), new Vector3(0.040f, 0.016f, 0f)
            };
            for (int i = 0; i < hp.Length - 1; i++)
                Rod(S, "MugHandle" + i, m + hp[i], m + hp[i + 1], 0.0055f, mMug, ShadowCastingMode.Off);
        }

        // ------------------------------------------------------------ desk chair (seat 0.47 m), faces -Z (toward the desk)
        void BuildChair()
        {
            var rootGo = new GameObject("DeskChair");
            rootGo.transform.SetParent(rootStatic, false);
            rootGo.transform.localPosition = new Vector3(1.29f, 0f, -0.95f);
            rootGo.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            Transform C = rootGo.transform;
            Quaternion id = Quaternion.identity;

            Soft(C, "Seat", new Vector3(0f, 0.435f, 0.02f), new Vector3(0.46f, 0.07f, 0.44f), 0.028f, 0.012f, 0f, 0.002f, mChairFabric, id, 11);
            Bx(C, "SeatPlate", new Vector3(0f, 0.391f, 0f), new Vector3(0.24f, 0.022f, 0.24f), 0.004f, mPlasticBlack, 1f);
            Cyl(C, "GasLift", new Vector3(0f, 0.09f, 0f), 0.026f, 0.30f, 0.004f, mChrome, id);
            Cyl(C, "Hub", new Vector3(0f, 0.055f, 0f), 0.05f, 0.04f, 0.008f, mPlasticBlack, id);
            Soft(C, "Backrest", new Vector3(0f, 0.77f, -0.215f), new Vector3(0.42f, 0.38f, 0.065f), 0.03f, 0.014f, 0f, 0.002f, mChairFabric, Quaternion.Euler(-7f, 0f, 0f), 12);
            BxR(C, "BackPost", new Vector3(0f, 0.54f, -0.205f), new Vector3(0.04f, 0.26f, 0.03f), 0.006f, mPlasticBlack, 1f, Quaternion.Euler(-7f, 0f, 0f));
            for (int k = 0; k < 5; k++)
            {
                float a = k * 72f * Mathf.Deg2Rad;
                Vector3 dir = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                BxR(C, "StarArm" + k, new Vector3(dir.x * 0.15f, 0.07f, dir.z * 0.15f), new Vector3(0.045f, 0.028f, 0.30f), 0.008f, mPlasticBlack, 1f, Quaternion.LookRotation(dir));
                Cyl(C, "Caster" + k, new Vector3(dir.x * 0.285f, 0.0f, dir.z * 0.285f), 0.022f, 0.056f, 0.006f, mPlasticBlack, id, ShadowCastingMode.Off);
            }
        }
    }
}
