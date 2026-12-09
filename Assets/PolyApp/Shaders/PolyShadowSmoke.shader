// [ashen] Shadow-demon smoke: see-through black puff with soft edges (fresnel fade), boiling noise that drifts upward,
// and a faint cold rim. Used on every blob of THE SHADOW (Core/DirectorShadow.cs). Time = script t (_PolyShadowT): pure in t.
// Per-blob colour / alpha via MaterialPropertyBlock "_BaseColor" (a = density), "_Rim" (rim colour strength).
Shader "PolyApp/ShadowSmoke"
{
    Properties
    {
        _BaseColor ("Color (a = density)", Color) = (0.01, 0.01, 0.015, 0.9)
        _RimColor ("Rim colour", Color) = (0.22, 0.08, 0.32, 1)
        _Rim ("Rim strength", Float) = 0.6
        _Soft ("Edge softness", Float) = 1.6
        _Noise ("Noise amount", Float) = 0.55
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off Cull Back
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float4 _BaseColor; float4 _RimColor; float _Rim; float _Soft; float _Noise;
            CBUFFER_END
            float _PolyShadowT;
            struct A { float4 pos : POSITION; float3 n : NORMAL; };
            struct V { float4 pos : SV_POSITION; float3 wp : TEXCOORD0; float3 wn : TEXCOORD1; };
            V vert(A i)
            {
                V o; float3 wp = TransformObjectToWorld(i.pos.xyz);
                float3 wn = TransformObjectToWorldNormal(i.n);
                // boil: push the surface in and out a little (puffy, never a clean sphere)
                float b = sin(wp.x * 5.1 + _PolyShadowT * 2.3) * sin(wp.y * 4.3 - _PolyShadowT * 3.1) * sin(wp.z * 4.7 + _PolyShadowT * 1.7);
                wp += wn * b * 0.06;
                o.wp = wp; o.wn = wn; o.pos = TransformWorldToHClip(wp); return o;
            }
            float h31(float3 p) { p = frac(p * 0.3183099 + 0.1); p *= 17.0; return frac(p.x * p.y * p.z * (p.x + p.y + p.z)); }
            float vnoise(float3 x)
            {
                float3 i = floor(x), f = frac(x); f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(lerp(h31(i), h31(i + float3(1,0,0)), f.x), lerp(h31(i + float3(0,1,0)), h31(i + float3(1,1,0)), f.x), f.y),
                            lerp(lerp(h31(i + float3(0,0,1)), h31(i + float3(1,0,1)), f.x), lerp(h31(i + float3(0,1,1)), h31(i + float3(1,1,1)), f.x), f.y), f.z);
            }
            half4 frag(V i) : SV_Target
            {
                float3 v = normalize(GetWorldSpaceViewDir(i.wp));
                float nv = saturate(dot(normalize(i.wn), v));
                float edge = pow(nv, _Soft);                                  // soft, smoky edge
                float3 q = i.wp * 2.2 + float3(0, -_PolyShadowT * 0.9, 0);   // smoke drifts upward
                float n = vnoise(q) * 0.6 + vnoise(q * 2.3 + 7.1) * 0.4;
                float a = _BaseColor.a * edge * lerp(1.0, smoothstep(0.15, 0.75, n), _Noise);
                float rim = pow(1.0 - nv, 3.0) * _Rim;
                float3 c = _BaseColor.rgb + _RimColor.rgb * rim * 0.6;
                return half4(c, saturate(a + rim * 0.15 * _BaseColor.a));
            }
            ENDHLSL
        }
    }
}
