// [extras] Face marks drawn ON the toon head (eyes, brows, mouth, hair patches, mustache, sweat drop): alpha-blended
// patches from one shared atlas (ExtraKit.FaceAtlas), lit with the same single toon band as PolyApp/Toon so whites
// (wide eyes, teeth) match the head. Vertex colour tints the white fills (hair / mustache colour), black lines stay black.
Shader "PolyApp/ToonDecal"
{
    Properties
    {
        _BaseMap ("Atlas", 2D) = "white" {}
        _BaseColor ("Color", Color) = (1, 1, 1, 1)
        _ShadeK ("Shade brightness", Range(0, 1)) = 0.78
        _LightMix ("Scene light colour", Range(0, 1)) = 0.35
        _Exposure ("Exposure", Range(0, 2)) = 1
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-50" }
        Pass
        {
            Name "Decal"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Back
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST; half4 _BaseColor; half _ShadeK, _LightMix, _Exposure;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; half4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 positionWS : TEXCOORD1; float3 normalWS : TEXCOORD2; half4 color : COLOR; float fogFactor : TEXCOORD3; };
            Varyings vert(Attributes i)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(i.positionOS.xyz);
                o.positionCS = p.positionCS; o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(i.normalOS);
                o.uv = i.uv; o.color = i.color;
                o.fogFactor = ComputeFogFactor(p.positionCS.z);
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv);
                // fills are white in the atlas -> tinted by the vertex colour; dark lines stay dark
                half3 albedo = tex.rgb * lerp(half3(1, 1, 1), i.color.rgb, saturate(tex.rgb * 1.2h)) * _BaseColor.rgb;
                half3 N = normalize(i.normalWS);
                Light ml = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half band = smoothstep(-0.05h, 0.12h, dot(N, ml.direction)) * lerp(1.0h, ml.shadowAttenuation, 0.55h);
                half lum = lerp(_ShadeK, 1.0h, band);
                half3 amb = SampleSH(N);
                half mx = max(1e-3h, max(ml.color.r, max(ml.color.g, ml.color.b)));
                half ax = max(1e-3h, max(amb.r, max(amb.g, amb.b)));
                half3 tint = lerp(half3(1, 1, 1), lerp(ml.color / mx, amb / ax, 0.45h), _LightMix);
                half3 col = albedo * lum * tint * _Exposure;
                col = MixFog(col, i.fogFactor);
                return half4(col, tex.a * i.color.a);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
