// PolyApp character shading: real scene lights + shadows, but tuned for painted (Meshy / anime) textures.
// - wrapped diffuse (soft falloff, no muddy grey), softened received shadows
// - no specular / environment reflections and no screen-space AO on the character (those made the cloth look dirty)
// - warm tint near the light/shadow edge (reads like skin), gentle rim light, small self-glow like Polybox
// [anime look 2026-11-20] OPT-IN (_Anime = 1, set by DirectorAnime.cs from the script option "anime"; 0 = everything
// above, unchanged): two FLAT tones cut at a hard edge (texture, or texture x _AnimeShade), no received shadows, no rim /
// warm edge / glow; the light direction is the camera-side key light _PolyAnimeLight (global, w = 1) instead of the
// scene sun, so a face is never fully in shade; the scene only dims / tints the two tones. Plus an inverted-hull
// OUTLINE pass (SRPDefaultUnlit, Cull Front): width = _Outline metres, kept between _OutlineMin and _OutlineMax of the
// picture height (same look in the half-size preview and the export); line colour = the texture darkened (_OutlineColor).
Shader "PolyApp/CharacterSoft"
{
    Properties
    {
        _BaseMap ("Base Map", 2D) = "white" {}
        _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.5
        _Wrap ("Light Wrap", Range(0, 1)) = 0.3
        _ShadowSoft ("Received Shadow Strength", Range(0, 1)) = 0.75
        _Ambient ("Ambient", Range(0, 2)) = 0.7
        _Glow ("Self Glow", Range(0, 1)) = 0
        _Rim ("Rim Light", Range(0, 1)) = 0.22
        _Warm ("Terminator Warmth", Range(0, 1)) = 0.4
        _Cull ("Cull", Float) = 2
        _Anime ("Anime look (0 off, 1 on)", Float) = 0
        _AnimeShade ("Anime shade colour", Color) = (0.70, 0.62, 0.80, 1)
        _AnimeThresh ("Anime light threshold", Range(-1, 1)) = 0.05
        _AnimeShift ("Anime shading shift (+ = more lit)", Range(-1, 1)) = 0
        _Outline ("Outline width (m)", Float) = 0
        _OutlineMin ("Outline min (of picture height)", Float) = 0.0014
        _OutlineMax ("Outline max (of picture height)", Float) = 0.0036
        _OutlineColor ("Outline colour (x texture)", Color) = (0.22, 0.17, 0.22, 1)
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
            half4 _AnimeShade;
            half4 _OutlineColor;
            half _Cutoff, _Wrap, _ShadowSoft, _Ambient, _Glow, _Rim, _Warm, _Cull;
            half _Anime, _AnimeThresh, _AnimeShift;
            float _Outline, _OutlineMin, _OutlineMax;
        CBUFFER_END

        float4 _PolyAnimeLight;   // xyz = direction TO the anime key light (world), w = 1 when set (else the scene's main light)
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile _ _FORWARD_PLUS _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fog
            #pragma shader_feature_local_fragment _ALPHATEST_ON   // [block chars] cut-out layers (eyes, skin outer layer); off = unchanged

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float fogFactor : TEXCOORD3;
            };

            Varyings vert(Attributes i)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(i.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(i.normalOS);
                o.uv = TRANSFORM_TEX(i.uv, _BaseMap);
                o.fogFactor = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            half3 ShadeLight(half3 albedo, half3 N, Light l)
            {
                half ndl = dot(N, l.direction);
                half wrapped = saturate((ndl + _Wrap) / (1.0h + _Wrap));
                half atten = l.distanceAttenuation * lerp(1.0h, l.shadowAttenuation, _ShadowSoft);
                half edge = saturate(1.0h - abs(ndl) * 2.5h) * _Warm;            // near the light / shadow edge
                half3 warm = half3(1.0h, 0.55h, 0.45h) * edge * 0.22h;
                return albedo * l.color * (wrapped + warm) * atten;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv) * _BaseColor;
                #if defined(_ALPHATEST_ON)
                clip(tex.a - _Cutoff);
                #endif
                half3 albedo = tex.rgb;
                half3 N = normalize(i.normalWS);
                half3 V = GetWorldSpaceNormalizeViewDir(i.positionWS);

                InputData inputData = (InputData)0;
                inputData.positionWS = i.positionWS;
                inputData.normalWS = N;
                inputData.viewDirectionWS = V;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                inputData.shadowCoord = TransformWorldToShadowCoord(i.positionWS);

                // [anime look] two flat tones, hard edge, no received shadows; the scene only dims / tints them
                if (_Anime > 0.5h)
                {
                    Light ml = GetMainLight();
                    float3 L = _PolyAnimeLight.w > 0.5 ? normalize(_PolyAnimeLight.xyz) : ml.direction;
                    float ndl = dot(N, L) + _AnimeShift;
                    float aa = max(fwidth(ndl), 0.004);
                    half lit = smoothstep(_AnimeThresh - aa, _AnimeThresh + aa, ndl);
                    half3 flat = lerp(albedo * _AnimeShade.rgb, albedo, lit);

                    half3 env = ml.color * ml.distanceAttenuation;
                    #if defined(_ADDITIONAL_LIGHTS)
                    uint lightCountA = GetAdditionalLightsCount();
                    LIGHT_LOOP_BEGIN(lightCountA)
                        Light la = GetAdditionalLight(lightIndex, i.positionWS, half4(1, 1, 1, 1));
                        env += la.color * la.distanceAttenuation * 0.6h;
                    LIGHT_LOOP_END
                    #endif
                    env += (SampleSH(half3(0, 1, 0)) + SampleSH(half3(0, -1, 0))) * 0.5h * _Ambient;
                    half lum = max(dot(env, half3(0.2126h, 0.7152h, 0.0722h)), 0.001h);
                    half3 ac = flat * min(lum * 1.25h, 1.0h) * lerp(half3(1, 1, 1), env / lum, 0.18h);
                    return half4(MixFog(ac, i.fogFactor), 1.0h);
                }

                Light mainLight = GetMainLight(inputData.shadowCoord);
                half3 col = ShadeLight(albedo, N, mainLight);

                #if defined(_ADDITIONAL_LIGHTS)
                uint lightCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(lightCount)
                    Light l = GetAdditionalLight(lightIndex, i.positionWS, half4(1, 1, 1, 1));
                    col += ShadeLight(albedo, N, l);
                LIGHT_LOOP_END
                #endif

                half3 ambient = SampleSH(N) * _Ambient;
                col += albedo * ambient;

                half fres = pow(1.0h - saturate(dot(N, V)), 4.0h);
                col += fres * _Rim * (mainLight.color * 0.5h + ambient) * albedo;
                col += albedo * _Glow;

                col = MixFog(col, i.fogFactor);
                return half4(col, 1.0h);
            }
            ENDHLSL
        }

        // [anime look] inverted-hull outline. Off (nothing drawn) unless _Anime = 1 and _Outline > 0; DirectorAnime.cs also
        // switches the whole pass off on materials that do not use it.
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
            #pragma shader_feature_local_fragment _ALPHATEST_ON

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float fogFactor : TEXCOORD1; };

            Varyings vert(Attributes i)
            {
                Varyings o;
                o.uv = TRANSFORM_TEX(i.uv, _BaseMap);
                if (_Anime < 0.5h || _Outline <= 0)
                {
                    o.positionCS = float4(2, 2, 2, 1); o.fogFactor = 0;   // every corner on one point outside the picture = nothing drawn
                    return o;
                }
                float3 pw = TransformObjectToWorld(i.positionOS.xyz);
                float3 nw = normalize(TransformObjectToWorldNormal(i.normalOS));
                float d = max(0.05, length(_WorldSpaceCameraPos - pw));
                float vh = d * 2.0 / max(abs(UNITY_MATRIX_P[1][1]), 0.01);   // height of the picture (m) at this distance
                float w = clamp(_Outline, _OutlineMin * vh, _OutlineMax * vh);
                pw += nw * w;
                o.positionCS = TransformWorldToHClip(pw);
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv) * _BaseColor;
                #if defined(_ALPHATEST_ON)
                clip(tex.a - _Cutoff);
                #endif
                return half4(MixFog(tex.rgb * _OutlineColor.rgb, i.fogFactor), 1);
            }
            ENDHLSL
        }

        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
    Fallback Off
}
