// [sandbox] Shared code of the sandbox shaders (PolySandbox/Lit, /Terrain, /Foliage): URP PBR lighting with the scene's sun,
// shadows, lanterns (Forward+), SSAO and fog. Sandbox normal textures: RG = normal xy, B = height, A = cavity AO.
#ifndef POLY_SANDBOX_INCLUDED
#define POLY_SANDBOX_INCLUDED
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

float _PolyT;   // timeline seconds (global, set by the app each frame: export = preview)

float SbHash(float2 p) { p = frac(p * float2(0.1031, 0.1030)); p += dot(p, p.yx + 33.33); return frac((p.x + p.y) * p.y); }
float SbNoise(float2 p)
{
    float2 i = floor(p), f = frac(p); f = f * f * (3 - 2 * f);
    return lerp(lerp(SbHash(i), SbHash(i + float2(1, 0)), f.x), lerp(SbHash(i + float2(0, 1)), SbHash(i + float2(1, 1)), f.x), f.y);
}
float SbFbm(float2 p) { return SbNoise(p) * 0.5 + SbNoise(p * 2.13 + 7.7) * 0.3 + SbNoise(p * 4.7 + 3.1) * 0.2; }
// large patches of colour over the land (metres): x = light / dark, y = dry (yellow) / lush
float2 SbMacro(float2 xz) { return float2(SbFbm(xz * 0.021 + 3.7), SbFbm(xz * 0.047 + 19.3)); }
half3 SbGrassTint(half3 c, float2 xz)
{
    float2 m = SbMacro(xz);
    c *= lerp(0.74, 1.12, m.x);
    c = lerp(c, c * half3(1.2, 1.06, 0.7), saturate((m.y - 0.5) * 2.2));
    return c;
}
half3 SbNormalTex(half4 t, half scale) { half3 n; n.xy = (t.xy * 2 - 1) * scale; n.z = sqrt(saturate(1 - dot(n.xy, n.xy))); return n; }

half3 SbLit(half3 albedo, half smooth, half metal, half occ, half3 emission, float3 posWS, half3 nWS, float4 posCS, float fog, half trans)
{
    InputData d = (InputData)0;
    d.positionWS = posWS; d.normalWS = nWS;
    d.viewDirectionWS = GetWorldSpaceNormalizeViewDir(posWS);
    d.shadowCoord = TransformWorldToShadowCoord(posWS);
    d.fogCoord = fog;
    d.bakedGI = SampleSH(nWS);
    d.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(posCS);
    d.shadowMask = half4(1, 1, 1, 1);
    SurfaceData s = (SurfaceData)0;
    s.albedo = albedo; s.metallic = metal; s.specular = half3(0, 0, 0); s.smoothness = smooth; s.occlusion = occ;
    s.emission = emission; s.alpha = 1; s.normalTS = half3(0, 0, 1);
    half3 c = UniversalFragmentPBR(d, s).rgb;
    if (trans > 0.001)
    {
        // thin leaves / blades: light coming through from behind
        Light ml = GetMainLight(d.shadowCoord);
        half back = saturate(dot(d.viewDirectionWS, -ml.direction));
        half wrap = saturate(dot(nWS, ml.direction) * 0.5 + 0.5);
        c += albedo * ml.color * (ml.shadowAttenuation * ml.distanceAttenuation) * trans * (0.25 * wrap + 0.75 * back * back * back);
    }
    return MixFog(c, fog);
}

// ---- shadow caster helper
float3 _LightDirection; float3 _LightPosition;
float4 SbShadowPos(float3 posWS, float3 nWS)
{
#if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
    float3 ld = normalize(_LightPosition - posWS);
#else
    float3 ld = _LightDirection;
#endif
    float4 cs = TransformWorldToHClip(ApplyShadowBias(posWS, nWS, ld));
#if UNITY_REVERSED_Z
    cs.z = min(cs.z, UNITY_NEAR_CLIP_VALUE);
#else
    cs.z = max(cs.z, UNITY_NEAR_CLIP_VALUE);
#endif
    return cs;
}
#endif
