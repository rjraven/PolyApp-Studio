// DormWorld.Lighting: sun / moon through the window, fake-bounce fills, ceiling light, desk-lamp spot, laptop glow,
// trilight ambient, one realtime reflection probe, sky backdrop texture and emissive materials per time of day.
// At most 3 shadow-casting lights are ever on at once:  day = sun   sunset = sun + lamp   night = moon + ceiling + lamp.
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace PolyApp
{
    public partial class DormWorld
    {
        Light sun, skyFill, bounce, ceilingLight, lampLight, laptopLight;
        ReflectionProbe probe;

        /// <summary>Direction the light TRAVELS (from the window into the room) for an azimuth/elevation.
        /// az 0 = straight in along +Z, positive az = the sun is to the +X side so light travels toward -X.</summary>
        static Vector3 DirFromAzEl(float azDeg, float elDeg)
        {
            float a = azDeg * Mathf.Deg2Rad, e = elDeg * Mathf.Deg2Rad;
            return new Vector3(-Mathf.Sin(a) * Mathf.Cos(e), -Mathf.Sin(e), Mathf.Cos(a) * Mathf.Cos(e));
        }

        /// <summary>HDR emission colour that is linear intensity 'k' of an sRGB tint, given colour props are gamma-converted on upload.</summary>
        static Color Hdr(Color tint, float k)
        {
            float g = Mathf.LinearToGammaSpace(Mathf.Max(0f, k));
            return new Color(tint.r * g, tint.g * g, tint.b * g, 1f);
        }

        Light MakeLight(string nm, LightType type)
        {
            var go = new GameObject(nm);
            go.transform.SetParent(rootLights, false);
            var l = go.AddComponent<Light>();
            l.type = type;
            l.shadows = LightShadows.None;
            l.renderMode = LightRenderMode.Auto;
            return l;
        }

        static void Shadows(Light l, bool on, float bias, float normalBias, float near, float strength = 1f)
        {
            if (!on) { l.shadows = LightShadows.None; return; }
            l.shadows = LightShadows.Soft;
            l.shadowStrength = strength;
            l.shadowBias = bias;
            l.shadowNormalBias = normalBias;
            l.shadowNearPlane = near;
            // use these bias values instead of the pipeline-wide ones
            var ald = l.GetUniversalAdditionalLightData();
            if (ald != null) ald.usePipelineSettings = false;
        }

        void BuildLights()
        {
            GraphicsSettings.lightsUseColorTemperature = true;

            sun = MakeLight("SunMoon", LightType.Directional);
            skyFill = MakeLight("SkyFill", LightType.Point);
            skyFill.transform.localPosition = new Vector3(WinCenter.x, 1.75f, -1.45f);
            skyFill.range = 4.8f;

            bounce = MakeLight("BounceFill", LightType.Point);
            bounce.range = 3.6f;

            ceilingLight = MakeLight("CeilingLight", LightType.Point);
            ceilingLight.transform.localPosition = new Vector3(0f, RH - 0.20f, -0.1f);
            ceilingLight.range = 6.5f;

            lampLight = MakeLight("DeskLamp", LightType.Spot);
            lampLight.transform.localPosition = lampLightPos;
            lampLight.transform.localRotation = Quaternion.LookRotation(lampLightDir);
            lampLight.range = 3.6f;
            lampLight.spotAngle = 82f;
            lampLight.innerSpotAngle = 48f;

            laptopLight = MakeLight("LaptopGlow", LightType.Point);
            laptopLight.transform.localPosition = laptopGlowPos;
            laptopLight.range = 1.9f;

            var pgo = new GameObject("RoomProbe");
            pgo.transform.SetParent(rootLights, false);
            pgo.transform.localPosition = new Vector3(0f, RH * 0.5f, 0.1f);
            probe = pgo.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Realtime;
            probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.NoTimeSlicing;
            probe.resolution = 128;
            probe.boxProjection = true;
            probe.size = new Vector3(2f * RX, RH, 2f * RZ);
            probe.center = new Vector3(0f, 0f, -0.1f);
            probe.hdr = true;
            probe.intensity = 1f;
            probe.importance = 1;
            probe.blendDistance = 0f;
            probe.nearClipPlane = 0.05f;
            probe.farClipPlane = 12f;
            probe.clearFlags = ReflectionProbeClearFlags.SolidColor;
            probe.backgroundColor = new Color(0.4f, 0.4f, 0.42f);
        }

        void RenderProbeNow()
        {
            if (probe != null && probe.isActiveAndEnabled) probe.RenderProbe();
        }

        /// <summary>Apply a time of day to lights, ambient, emissive materials and the sky backdrop (no geometry is rebuilt).</summary>
        void ApplyTime(string t)
        {
            if (sun == null) return;
            bool day = t == "day", sunset = t == "sunset", night = t == "night";
            bool softPoint = quality >= 1;

            // ---------------- main directional light (sun / moon) coming through the window
            float az, el;
            if (day) { az = 25f; el = 42f; }
            else if (sunset) { az = 24f; el = 9f; }
            else { az = 20f; el = 11f; }
            Vector3 travel = DirFromAzEl(az, el);
            sun.transform.localRotation = Quaternion.LookRotation(travel);
            if (day)
            {
                sun.useColorTemperature = true; sun.colorTemperature = 5300f; sun.color = Color.white; sun.intensity = 2.6f;
            }
            else if (sunset)
            {
                sun.useColorTemperature = true; sun.colorTemperature = 3300f; sun.color = new Color(1f, 0.86f, 0.74f); sun.intensity = 2.4f;
            }
            else
            {
                sun.useColorTemperature = false; sun.color = new Color(0.46f, 0.58f, 1.0f); sun.intensity = 0.42f;
            }
            Shadows(sun, true, 0.04f, 0.8f, 0.2f, 1f);

            // ---------------- ambient (trilight) matched to the room
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientIntensity = 1f;
            RenderSettings.reflectionIntensity = 1f;
            Color probeBg;
            if (day)
            {
                RenderSettings.ambientSkyColor = new Color(0.60f, 0.68f, 0.82f);
                RenderSettings.ambientEquatorColor = new Color(0.50f, 0.48f, 0.44f);
                RenderSettings.ambientGroundColor = new Color(0.30f, 0.25f, 0.20f);
                probeBg = new Color(0.55f, 0.55f, 0.55f);
            }
            else if (sunset)
            {
                RenderSettings.ambientSkyColor = new Color(0.46f, 0.40f, 0.54f);
                RenderSettings.ambientEquatorColor = new Color(0.42f, 0.31f, 0.26f);
                RenderSettings.ambientGroundColor = new Color(0.20f, 0.14f, 0.11f);
                probeBg = new Color(0.40f, 0.30f, 0.26f);
            }
            else
            {
                RenderSettings.ambientSkyColor = new Color(0.075f, 0.095f, 0.19f);
                RenderSettings.ambientEquatorColor = new Color(0.06f, 0.07f, 0.12f);
                RenderSettings.ambientGroundColor = new Color(0.035f, 0.035f, 0.05f);
                probeBg = new Color(0.07f, 0.08f, 0.13f);
            }
            if (probe != null) probe.backgroundColor = probeBg;

            // ---------------- window skylight fill (cool by day, warm at sunset, deep blue at night); no shadows
            skyFill.enabled = true;
            skyFill.useColorTemperature = false;
            if (day) { skyFill.color = new Color(0.62f, 0.78f, 1.0f); skyFill.intensity = 1.1f; }
            else if (sunset) { skyFill.color = new Color(0.92f, 0.58f, 0.55f); skyFill.intensity = 0.8f; }
            else { skyFill.color = new Color(0.35f, 0.50f, 1.0f); skyFill.intensity = 0.4f; }
            Shadows(skyFill, false, 0, 0, 0);

            // ---------------- bounce fill where the beam lands (warm), no shadows
            bounce.useColorTemperature = false;
            if (day)
            {
                float tt = (WinCenter.y - 0.3f) / Mathf.Max(0.05f, -travel.y);
                Vector3 p = WinCenter + travel * tt;
                p.x = Mathf.Clamp(p.x, -1.8f, 1.8f); p.z = Mathf.Clamp(p.z, -1.7f, 1.7f); p.y = 0.35f;
                bounce.transform.localPosition = p;
                bounce.color = new Color(1f, 0.78f, 0.52f); bounce.intensity = 0.9f; bounce.enabled = true;
            }
            else if (sunset)
            {
                float tt = (1.8f - WinCenter.z) / Mathf.Max(0.05f, travel.z);
                Vector3 p = WinCenter + travel * tt;
                p.x = Mathf.Clamp(p.x + 0.4f, -1.8f, 1.8f); p.z = 1.5f; p.y = Mathf.Clamp(p.y, 0.5f, 1.4f);
                bounce.transform.localPosition = p;
                bounce.color = new Color(1f, 0.62f, 0.32f); bounce.intensity = 0.9f; bounce.enabled = true;
            }
            else bounce.enabled = false;
            Shadows(bounce, false, 0, 0, 0);

            // ---------------- ceiling light (night only): warm point, soft shadows
            ceilingLight.enabled = night;
            ceilingLight.useColorTemperature = true;
            ceilingLight.colorTemperature = 2900f;
            ceilingLight.color = Color.white;
            ceilingLight.intensity = 2.4f;
            Shadows(ceilingLight, night && softPoint, 0.05f, 0.5f, 0.12f);

            // ---------------- desk lamp (sunset + night): warm 2700 K spot, soft shadows
            bool lampOn = sunset || night;
            lampLight.enabled = lampOn;
            lampLight.useColorTemperature = true;
            lampLight.colorTemperature = 2700f;
            lampLight.color = Color.white;
            lampLight.intensity = night ? 3.6f : 2.6f;
            Shadows(lampLight, lampOn && softPoint, 0.04f, 0.5f, 0.1f);

            // ---------------- laptop screen glow: small cool point, no shadows
            laptopLight.enabled = sunset || night;
            laptopLight.useColorTemperature = false;
            laptopLight.color = new Color(0.55f, 0.72f, 1.0f);
            laptopLight.intensity = night ? 0.9f : 0.25f;
            Shadows(laptopLight, false, 0, 0, 0);

            // ---------------- emissive materials
            SetEmission(mCeilGlass, night ? Hdr(new Color(1f, 0.82f, 0.56f), 1.4f) : Color.black);
            SetEmission(mLampShade, lampOn ? Hdr(new Color(1f, 0.68f, 0.34f), 0.55f) : Color.black);
            SetEmission(mBulb, lampOn ? Hdr(new Color(1f, 0.82f, 0.52f), 4f) : Color.black);
            float scr = night ? 1.5f : (sunset ? 1.1f : 0.8f);
            SetEmission(mScreen, Hdr(Color.white, scr), ProcTextures.ScreenTex());

            // ---------------- sky backdrop outside the window (emission > 1 so bloom picks it up)
            Vector2 disc = DiscUV(travel);
            if (mSky != null)
            {
                var tex = ProcTextures.Sky(t, disc);
                mSky.SetTexture("_BaseMap", tex);
                mSky.SetTexture("_MainTex", tex);
                float boost = day ? 2.4f : (sunset ? 2.0f : 2.2f);
                Color c = Hdr(Color.white, boost);
                mSky.SetColor("_BaseColor", c);
                mSky.SetColor("_Color", c);
            }
        }

        /// <summary>Where the sun / moon (opposite to the light's travel direction) appears on the sky quad, as a texture UV.</summary>
        Vector2 DiscUV(Vector3 travel)
        {
            Vector3 toDisc = -travel;
            if (toDisc.z > -0.05f) return new Vector2(0.5f, 0.9f);
            float s = (SkyZ - WinCenter.z) / toDisc.z;
            Vector3 p = WinCenter + toDisc * s;
            // the quad's u runs toward -X (so pictures are not mirrored seen from +Z)
            float u = ((WinCenter.x + SkyW * 0.5f) - p.x) / SkyW;
            float v = (p.y - (SkyCY - SkyH * 0.5f)) / SkyH;
            return new Vector2(u, v);
        }
    }
}
