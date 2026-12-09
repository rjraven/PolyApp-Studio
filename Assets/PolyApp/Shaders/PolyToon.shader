// [extras] Cartoon NPC shading ("explainer video" style): flat colours with ONE soft light/shade band, scene light colour
// mixed in lightly (so the extras sit in the dorm / tavern / expo light without going muddy), small pickup of coloured
// point lights (neons), received shadows softened, + an inverted-hull outline pass (SRPDefaultUnlit, Cull Front) whose
// width is a world width (_Outline, metres) but never thinner than _OutlinePx pixels. Vertex colours multiply the albedo.
Shader "PolyApp/Toon"
{
    Properties
    {
        _BaseMap ("Base Map", 2D) = "white" {}
        _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        _ShadeK ("Shade brightness", Range(0, 1)) = 0.78
        _LightMix ("Scene light colour", Range(0, 1)) = 0.35
        _Exposure ("Exposure", Range(0, 2)) = 1
        _PointK ("Point light pickup", Range(0, 1)) = 0.18
        _Outline ("Outline width (m)", Float) = 0.008
        _OutlinePx ("Outline min pixels", Float) = 1.6
        _OutlineColor ("Outline colour", Color) = (0.07, 0.06, 0.07, 1)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half _ShadeK, _LightMix, _Exposure, _PointK;
            float _Outline, _OutlinePx;
            half4 _OutlineColor;
        CBUFFER_END

        // shared toon light term (also used by the face decal shader logic)
        half3 ToonLight(half3 albedo, float3 posWS, half3 N, float4 posCS)
        {
            float4 sc = TransformWorldToShadowCoord(posWS);
            InputData inputData = (InputData)0;
            inputData.positionWS = posWS; inputData.normalWS = N;
            inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(posCS);
            inputData.shadowCoord = sc;
            Light ml = GetMainLight(sc);
            half ndl = dot(N, ml.direction);
            half sh = lerp(1.0h, ml.shadowAttenuation, 0.55h);
            half band = smoothstep(-0.05h, 0.12h, ndl) * sh;
            half lum = lerp(_ShadeK, 1.0h, band);
            half3 amb = SampleSH(N);
            half mx = max(1e-3h, max(ml.color.r, max(ml.color.g, ml.color.b)));
            half3 lc = ml.color / mx;
            half ax = max(1e-3h, max(amb.r, max(amb.g, amb.b)));
            half3 ac = amb / ax;
            half3 tint = lerp(half3(1, 1, 1), lerp(lc, ac, 0.45h), _LightMix);
            half3 col = albedo * lum * tint;
            #if defined(_ADDITIONAL_LIGHTS)
            uint lightCount = GetAdditionalLightsCount();
            LIGHT_LOOP_BEGIN(lightCount)
                Light l = GetAdditionalLight(lightIndex, posWS, half4(1, 1, 1, 1));
                half d = saturate(dot(N, l.direction) * 0.5h + 0.5h);
                col += albedo * l.color * l.distanceAttenuation * d * _PointK;
            LIGHT_LOOP_END
            #endif
            return col * _Exposure;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile _ _FORWARD_PLUS _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fog

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; half4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 positionWS : TEXCOORD1; float3 normalWS : TEXCOORD2; half4 color : COLOR; float fogFactor : TEXCOORD3; };

            Varyings vert(Attributes i)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(i.positionOS.xyz);
                o.positionCS = p.positionCS; o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(i.normalOS);
                o.uv = TRANSFORM_TEX(i.uv, _BaseMap);
                o.color = i.color;
                o.fogFactor = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv) * _BaseColor * i.color;
                half3 col = ToonLight(tex.rgb, i.positionWS, normalize(i.normalWS), i.positionCS);
                col = MixFog(col, i.fogFactor);
                return half4(col, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Outline"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Cull Front
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float fogFactor : TEXCOORD0; };

            Varyings vert(Attributes i)
            {
                Varyings o;
                float3 pw = TransformObjectToWorld(i.positionOS.xyz);
                float3 nw = normalize(TransformObjectToWorldNormal(i.normalOS));
                float d = max(0.05, length(_WorldSpaceCameraPos - pw));
                // world size of one pixel at this distance (perspective)
                // ~1 pixel at 1080 lines with a 40 deg lens is d * 0.0007 m
                float px = d * 0.0007;
                float w = min(max(_Outline, _OutlinePx * px), 0.03);
                if (_Outline <= 0) w = 0;
                pw += nw * w;
                o.positionCS = TransformWorldToHClip(pw);
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                return o;
            }
            half4 frag(Varyings i) : SV_Target { return half4(MixFog(_OutlineColor.rgb, i.fogFactor), 1); }
            ENDHLSL
        }

        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
    Fallback Off
}
