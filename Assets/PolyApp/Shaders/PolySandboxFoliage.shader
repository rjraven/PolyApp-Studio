// [sandbox] Grass blades, flowers, leaves and needles: cut-out cards, both sides drawn, moved by the wind (pure in the
// timeline time), light shining through from behind. Vertex colour rgb = tint, a = how much the wind moves the vertex.
// _Ground 1 = take the land's large colour patches (grass matches the ground under it).
Shader "PolySandbox/Foliage"
{
    Properties
    {
        _BaseMap ("Albedo (A cut-out)", 2D) = "white" {}
        _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        _Cutoff ("Cut-out", Range(0, 1)) = 0.4
        _Wind ("Wind (m)", Float) = 0.08
        _WindSpeed ("Wind speed", Float) = 1
        _Trans ("Light through", Range(0, 2)) = 0.6
        _Ground ("Ground colour patches", Range(0, 1)) = 0
        _Smooth ("Smoothness", Range(0, 1)) = 0.12
    }
    SubShader
    {
        Tags { "RenderType" = "TransparentCutout" "RenderPipeline" = "UniversalPipeline" "Queue" = "AlphaTest" }
        HLSLINCLUDE
        #include "PolySandbox.hlsl"
        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST, _BaseMap_TexelSize;
            half4 _BaseColor;
            half _Cutoff, _Wind, _WindSpeed, _Trans, _Ground, _Smooth;
        CBUFFER_END
        struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; half4 color : COLOR; };
        struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 positionWS : TEXCOORD1; half3 normalWS : TEXCOORD2; half4 color : COLOR; float fog : TEXCOORD4; };
        float3 WindPos(float3 posOS, half k)
        {
            float3 w = TransformObjectToWorld(posOS);
            float t = _PolyT * _WindSpeed;
            float gust = sin(t * 0.9 + w.x * 0.11 + w.z * 0.07) * 0.5 + 0.5;
            float2 s = float2(sin(t * 1.7 + w.x * 0.45 + w.z * 0.31), sin(t * 1.3 + w.z * 0.52 - w.x * 0.2)) * 0.7
                     + float2(sin(t * 4.3 + w.x * 2.1 + w.y * 1.7), sin(t * 3.7 + w.z * 2.3 + w.y * 1.3)) * 0.3;
            w.xz += s * (_Wind * k * (0.35 + 0.65 * gust));
            return w;
        }
        Varyings vert(Attributes i)
        {
            Varyings o;
            float3 w = WindPos(i.positionOS.xyz, i.color.a);
            o.positionWS = w; o.positionCS = TransformWorldToHClip(w);
            o.normalWS = TransformObjectToWorldNormal(i.normalOS);
            o.uv = i.uv * _BaseMap_ST.xy + _BaseMap_ST.zw; o.color = i.color;
            o.fog = ComputeFogFactor(o.positionCS.z);
            return o;
        }
        half Cut(float2 uv, half a)
        {
            // keep thin blades visible far away (mips blur the cut-out), sharpen the edge for MSAA
            float2 dx = ddx(uv * _BaseMap_TexelSize.zw), dy = ddy(uv * _BaseMap_TexelSize.zw);
            float lod = max(0, 0.5 * log2(max(dot(dx, dx), dot(dy, dy))));
            a *= 1 + lod * 0.3;
            return saturate((a - _Cutoff) / max(fwidth(a), 0.0001) + 0.5);
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit" Tags { "LightMode" = "UniversalForward" }
            Cull Off AlphaToMask On
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _FORWARD_PLUS _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fog
            half4 frag(Varyings i) : SV_Target
            {
                half4 a = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv);
                half al = Cut(i.uv, a.a);
                clip(al - 0.05);
                half3 albedo = a.rgb * _BaseColor.rgb * i.color.rgb;
                albedo = lerp(albedo, SbGrassTint(albedo, i.positionWS.xz), _Ground);
                half3 c = SbLit(albedo, _Smooth, 0, 1, half3(0, 0, 0), i.positionWS, normalize(i.normalWS), i.positionCS, i.fog, _Trans);
                return half4(c, al);
            }
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster" Tags { "LightMode" = "ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0 Cull Off
            HLSLPROGRAM
            #pragma vertex sv
            #pragma fragment sf
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            struct SV { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            SV sv(Attributes i) { SV o; o.positionCS = SbShadowPos(WindPos(i.positionOS.xyz, i.color.a), TransformObjectToWorldNormal(i.normalOS)); o.uv = i.uv * _BaseMap_ST.xy + _BaseMap_ST.zw; return o; }
            half4 sf(SV i) : SV_Target { clip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).a - _Cutoff); return 0; }
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly" Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask R Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment df
            half4 df(Varyings i) : SV_Target { clip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).a - _Cutoff); return i.positionCS.z; }
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals" Tags { "LightMode" = "DepthNormals" }
            ZWrite On Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment nf
            half4 nf(Varyings i) : SV_Target { clip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).a - _Cutoff); return half4(normalize(i.normalWS), 0); }
            ENDHLSL
        }
    }
}
