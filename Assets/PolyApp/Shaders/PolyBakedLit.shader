// [baked light] A world model whose light was baked in Blender (Cycles): the soft light of its own lamps and fire with their
// shadows and bounces, and how much of the sky each spot sees (corners, under beams, deep in a room: little; at a window:
// a lot). _LightMap uses the mesh's SECOND uv set: rgb = lamp light / 4, a = sky light, both square-root coded.
// Colour = albedo x (lamps + sky share x the world's ambient of the moment + the sun or moon with its real-time shadow),
// so one bake serves day, dusk and night, and the cast still throw sun shadows on it. The scene's own lamps do NOT light
// these pieces a second time (they still light the cast). Lamp light breathes a little with the script time.
Shader "PolyApp/BakedLit"
{
    Properties
    {
        _BaseMap ("Base Map", 2D) = "white" {}
        _BaseColor ("Base Color", Color) = (1,1,1,1)
        _LightMap ("Baked light (rgb lamps, a sky)", 2D) = "black" {}
        _LampScale ("Lamp scale", Float) = 1
        _SkyScale ("Sky scale", Float) = 1
        _SunScale ("Sun scale", Float) = 1
        _Fill ("Ambient fill", Float) = 0.06
        [HDR] _EmissionColor ("Emission", Color) = (0,0,0,1)
        _Cutoff ("Alpha Cutoff", Range(0,1)) = 0.5
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_LightMap); SAMPLER(sampler_LightMap);
            CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST; float4 _BaseColor; float4 _EmissionColor; float _LampScale, _SkyScale, _SunScale, _Fill, _Cutoff;
            CBUFFER_END
            float _PolySbTime;
            struct A { float4 pos : POSITION; float3 n : NORMAL; float2 uv : TEXCOORD0; float2 uv2 : TEXCOORD1; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float2 uv2 : TEXCOORD1; float3 wp : TEXCOORD2; float3 wn : TEXCOORD3; float fog : TEXCOORD4; };
            V vert(A i)
            {
                V o; o.wp = TransformObjectToWorld(i.pos.xyz); o.pos = TransformWorldToHClip(o.wp); o.wn = TransformObjectToWorldNormal(i.n);
                o.uv = TRANSFORM_TEX(i.uv, _BaseMap); o.uv2 = i.uv2; o.fog = ComputeFogFactor(o.pos.z);
                return o;
            }
            half4 frag(V i) : SV_Target
            {
                half4 b = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv) * _BaseColor;
                half4 lm = SAMPLE_TEXTURE2D(_LightMap, sampler_LightMap, i.uv2);
                float3 n = normalize(i.wn);
                float3 lamps = lm.rgb * lm.rgb * (4.0 * _LampScale);
                lamps *= 1.0 + 0.035 * sin(_PolySbTime * 11.0) + 0.025 * sin(_PolySbTime * 17.3 + 1.3);
                // _Fill: a little of the ambient everywhere (the eye's exposure in a dim room), so nothing is pitch black
                float3 amb = max(SampleSH(n), 0.0) * (lm.a * lm.a * _SkyScale + _Fill);
                Light ml = GetMainLight(TransformWorldToShadowCoord(i.wp));
                float3 sun = ml.color * (ml.shadowAttenuation * saturate(dot(n, ml.direction)) * _SunScale);
                float3 c = b.rgb * (lamps + amb + sun) + _EmissionColor.rgb;
                c = MixFog(c, i.fog);
                return half4(c, 1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/SHADOWCASTER"
        UsePass "Universal Render Pipeline/Lit/DEPTHONLY"
        UsePass "Universal Render Pipeline/Lit/DEPTHNORMALS"
    }
}
