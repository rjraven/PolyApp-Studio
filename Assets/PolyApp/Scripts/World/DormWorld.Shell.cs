// DormWorld.Shell: floor, walls (with window + door openings), ceiling, trims, window frame, door, ceiling fixture, sky backdrop.
using UnityEngine;
using UnityEngine.Rendering;

namespace PolyApp
{
    public partial class DormWorld
    {
        Renderer skyRenderer;

        void BuildShell()
        {
            Transform S = rootStatic;
            Quaternion id = Quaternion.identity;

            // floor + ceiling (thick slabs so they close the room for shadows)
            Bx(S, "Floor", new Vector3(0f, -0.05f, 0f), new Vector3(5.2f, 0.1f, 4.6f), 0f, mFloor, TFloor);
            Bx(S, "Ceiling", new Vector3(0f, RH + 0.05f, 0f), new Vector3(5.2f, 0.1f, 4.6f), 0f, mCeiling, TWall);

            // left wall (headboard side) and back wall around the window opening
            Bx(S, "WallLeft", new Vector3(-RX - 0.1f, RH * 0.5f, 0f), new Vector3(0.2f, RH, 4.4f), 0f, mWall, TWall);
            float bz = -RZ - 0.1f;
            Bx(S, "WallBackL", new Vector3((-RX + WinX0) * 0.5f, RH * 0.5f, bz), new Vector3(WinX0 + RX, RH, 0.2f), 0f, mWall, TWall);
            Bx(S, "WallBackR", new Vector3((WinX1 + RX) * 0.5f, RH * 0.5f, bz), new Vector3(RX - WinX1, RH, 0.2f), 0f, mWall, TWall);
            Bx(S, "WallBackLow", new Vector3((WinX0 + WinX1) * 0.5f, WinY0 * 0.5f, bz), new Vector3(WinX1 - WinX0, WinY0, 0.2f), 0f, mWall, TWall);
            Bx(S, "WallBackHigh", new Vector3((WinX0 + WinX1) * 0.5f, (WinY1 + RH) * 0.5f, bz), new Vector3(WinX1 - WinX0, RH - WinY1, 0.2f), 0f, mWall, TWall);

            // right wall with the door opening (z 0.55 .. 1.45, height 2.05)
            Bx(S, "WallRightBack", new Vector3(RX + 0.1f, RH * 0.5f, (-2.2f + 0.55f) * 0.5f), new Vector3(0.2f, RH, 0.55f + 2.2f), 0f, mWall, TWall);
            Bx(S, "WallRightFront", new Vector3(RX + 0.1f, RH * 0.5f, (1.45f + 2.2f) * 0.5f), new Vector3(0.2f, RH, 2.2f - 1.45f), 0f, mWall, TWall);
            Bx(S, "WallRightHead", new Vector3(RX + 0.1f, (2.05f + RH) * 0.5f, 1.0f), new Vector3(0.2f, RH - 2.05f, 0.9f), 0f, mWall, TWall);

            // front wall: invisible to the camera, still blocks light (shadows only)
            var fw = Bx(S, "WallFront", new Vector3(0f, RH * 0.5f, RZ + 0.1f), new Vector3(5.0f, RH, 0.2f), 0f, mWallFront, TWall, ShadowCastingMode.ShadowsOnly);
            fw.GetComponent<MeshRenderer>().receiveShadows = false;

            BuildWindowFrame();
            BuildDoor();
            BuildTrims();
            BuildCeilingFixture();
        }

        void BuildWindowFrame()
        {
            Transform S = rootStatic;
            float cx = (WinX0 + WinX1) * 0.5f, w = WinX1 - WinX0, h = WinY1 - WinY0, cy = (WinY0 + WinY1) * 0.5f;
            float fz = -RZ - 0.1f;      // frame sits in the middle of the wall thickness
            float t = 0.05f;
            Bx(S, "FrameTop", new Vector3(cx, WinY1 - t * 0.5f, fz), new Vector3(w, t, 0.07f), 0.004f, mTrim, 1f);
            Bx(S, "FrameBottom", new Vector3(cx, WinY0 + t * 0.5f, fz), new Vector3(w, t, 0.07f), 0.004f, mTrim, 1f);
            Bx(S, "FrameLeft", new Vector3(WinX0 + t * 0.5f, cy, fz), new Vector3(t, h, 0.07f), 0.004f, mTrim, 1f);
            Bx(S, "FrameRight", new Vector3(WinX1 - t * 0.5f, cy, fz), new Vector3(t, h, 0.07f), 0.004f, mTrim, 1f);
            Bx(S, "Mullion", new Vector3(cx, cy, fz), new Vector3(0.04f, h - 2f * t, 0.05f), 0.003f, mTrim, 1f);
            Bx(S, "Transom", new Vector3(cx, cy + 0.12f, fz), new Vector3(w - 2f * t, 0.035f, 0.05f), 0.003f, mTrim, 1f);
            // sill board protruding into the room
            Bx(S, "Sill", new Vector3(cx, WinY0 - 0.012f, -RZ + 0.06f), new Vector3(w + 0.14f, 0.04f, 0.17f), 0.008f, mTrim, 1f);
            // window latch
            if (quality >= 1)
                Bx(S, "Latch", new Vector3(cx + 0.04f, cy + 0.12f, fz + 0.04f), new Vector3(0.03f, 0.02f, 0.02f), 0.004f, mChrome, 1f, ShadowCastingMode.Off);
        }

        void BuildDoor()
        {
            Transform S = rootStatic;
            float zc = 1.0f;
            Bx(S, "Door", new Vector3(RX + 0.03f, 1.025f, zc), new Vector3(0.04f, 2.05f, 0.89f), 0.004f, mDoorWood, TWood);
            Bx(S, "DoorPanelHi", new Vector3(RX + 0.004f, 1.55f, zc), new Vector3(0.012f, 0.72f, 0.60f), 0.004f, mDoorWood, TWood);
            Bx(S, "DoorPanelLo", new Vector3(RX + 0.004f, 0.62f, zc), new Vector3(0.012f, 0.72f, 0.60f), 0.004f, mDoorWood, TWood);
            // casing (architrave) on the room side
            Bx(S, "CasingA", new Vector3(RX - 0.0075f, 1.07f, 0.55f - 0.04f), new Vector3(0.015f, 2.14f, 0.08f), 0.003f, mTrim, 1f);
            Bx(S, "CasingB", new Vector3(RX - 0.0075f, 1.07f, 1.45f + 0.04f), new Vector3(0.015f, 2.14f, 0.08f), 0.003f, mTrim, 1f);
            Bx(S, "CasingHead", new Vector3(RX - 0.0075f, 2.09f, zc), new Vector3(0.015f, 0.08f, 1.06f), 0.003f, mTrim, 1f);
            // lever handle
            Quaternion toRoom = Quaternion.Euler(0f, 0f, 90f); // cylinder axis -> -X (into the room)
            Cyl(S, "HandleRose", new Vector3(RX + 0.01f, 1.0f, 0.66f), 0.026f, 0.014f, 0.003f, mChrome, toRoom, ShadowCastingMode.Off);
            Bx(S, "HandleLever", new Vector3(RX - 0.012f, 0.995f, 0.72f), new Vector3(0.018f, 0.018f, 0.13f), 0.006f, mChrome, 1f, ShadowCastingMode.Off);
        }

        void BuildTrims()
        {
            Transform S = rootStatic;
            float th = 0.016f, hh = 0.09f;
            Bx(S, "SkirtBack", new Vector3(0f, hh * 0.5f, -RZ + th * 0.5f), new Vector3(2f * RX, hh, th), 0.003f, mTrim, 1f);
            Bx(S, "SkirtLeft", new Vector3(-RX + th * 0.5f, hh * 0.5f, 0f), new Vector3(th, hh, 2f * RZ), 0.003f, mTrim, 1f);
            // right wall: skirting stops at the door casing
            float zA0 = -RZ, zA1 = 0.47f, zB0 = 1.53f, zB1 = RZ;
            Bx(S, "SkirtRightA", new Vector3(RX - th * 0.5f, hh * 0.5f, (zA0 + zA1) * 0.5f), new Vector3(th, hh, zA1 - zA0), 0.003f, mTrim, 1f);
            Bx(S, "SkirtRightB", new Vector3(RX - th * 0.5f, hh * 0.5f, (zB0 + zB1) * 0.5f), new Vector3(th, hh, zB1 - zB0), 0.003f, mTrim, 1f);

            if (quality >= 1)
            {
                // light switch by the door + a wall socket by the desk
                Bx(S, "Switch", new Vector3(RX - 0.006f, 1.25f, 0.30f), new Vector3(0.012f, 0.12f, 0.08f), 0.004f, mSwitch, 1f, ShadowCastingMode.Off);
                Bx(S, "SwitchRocker", new Vector3(RX - 0.0135f, 1.25f, 0.30f), new Vector3(0.006f, 0.05f, 0.03f), 0.002f, mSwitch, 1f, ShadowCastingMode.Off);
                Bx(S, "Socket", new Vector3(1.75f, 0.92f, -RZ + 0.006f), new Vector3(0.08f, 0.08f, 0.012f), 0.004f, mSwitch, 1f, ShadowCastingMode.Off);
            }
        }

        void BuildCeilingFixture()
        {
            Transform S = rootStatic;
            Vector3 p = new Vector3(0f, RH - 0.02f, -0.1f);
            Cyl(S, "CeilBase", p, 0.235f, 0.02f, 0.004f, mTrim, Quaternion.identity, ShadowCastingMode.Off);
            var prof = new Vector2[]
            {
                new Vector2(0f, -0.105f), new Vector2(0.07f, -0.103f), new Vector2(0.14f, -0.085f),
                new Vector2(0.19f, -0.05f), new Vector2(0.225f, 0f)
            };
            var dome = MeshKit.Lathe(prof, RadSeg, 4f, "CeilDome");
            // light passes through the glass: it must not cast shadows (also keeps it from blocking its own light)
            Mk(S, "CeilDome", dome, mCeilGlass, p, Quaternion.identity, ShadowCastingMode.Off, false);
        }

        void BuildSky()
        {
            var mesh = MeshKit.Quad(SkyW, SkyH, 1f, 1f, "SkyQuad");
            var go = Mk(rootDyn, "Sky", mesh, mSky, new Vector3(WinCenter.x, SkyCY, SkyZ), Quaternion.identity, ShadowCastingMode.Off, false);
            skyRenderer = go.GetComponent<Renderer>();
        }
    }
}
