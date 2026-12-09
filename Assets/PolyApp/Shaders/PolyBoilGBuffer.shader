// [line boil TEST 2026-11-22] Helper of the line boil effect (Scripts/Look/LineBoil.cs). OPT-IN: nothing uses this shader
// unless a script has "boil" at its top. It draws a character a second time into an OFF-SCREEN texture (never into the
// picture): rg = the surface direction seen from the camera, b = a number per part (hair / skin / clothes; negative = face,
// where creases are not drawn), a = distance from the camera in metres. PolyBoilLines.shader finds the lines in it.
// Remove the effect completely: delete LineBoil.cs, PolyBoilGBuffer.shader, PolyBoilLines.shader (+ their .meta files).
Shader "Hidden/PolyApp/BoilGBuffer"
{
    Properties
    {
        _BaseMap ("Base Map", 2D) = "white" {}
        _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        _Cutoff ("Alpha Cutoff", Float) = 0.5
        _Cull ("Cull", Float) = 2
        _BoilClip ("Cut-out (0 / 1)", Float) = 0
        _BoilId ("Part number", Float) = 1
        _ThroughHair ("Drawn through hair (m)", Float) = 0
        [HideInInspector] _SwayVec ("Sway offset (world m)", Vector) = (0, 0, 0, 0)
        [HideInInspector] _SwayAnchor ("Sway anchor (world)", Vector) = (0, 0, 0, 0)
        [HideInInspector] _SwayUp ("Sway up axis (world)", Vector) = (0, 1, 0, 0)
        [HideInInspector] _SwayRange ("Sway start, full, above", Vector) = (0, 0.3, 0, 0)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "BoilGBuffer"
            Cull [_Cull]
            ZWrite On
            ZTest LEqual
            Blend Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                float _Cutoff, _Cull, _BoilClip, _BoilId, _ThroughHair;
                float4 _SwayVec, _SwayAnchor, _SwayUp, _SwayRange;
            CBUFFER_END

            // same follow-through as PolyApp/CharacterToon, so the lines stay on swaying hair / skirts
            float3 SwayWS(float3 pw)
            {
                if (dot(_SwayVec.xyz, _SwayVec.xyz) < 1e-10) return pw;
                float h = dot(_SwayAnchor.xyz - pw, _SwayUp.xyz);
                if (_SwayRange.z > 0.5) h = -h;
                float w = smoothstep(_SwayRange.x, _SwayRange.y, h);
                return pw + _SwayVec.xyz * (w * w);
            }

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 normalVS : TEXCOORD1;
                float eyeDepth : TEXCOORD2;
            };

            Varyings vert(Attributes i)
            {
                Varyings o;
                float3 pw = SwayWS(TransformObjectToWorld(i.positionOS.xyz));
                if (_ThroughHair > 0) pw += normalize(_WorldSpaceCameraPos - pw) * _ThroughHair;
                o.positionCS = TransformWorldToHClip(pw);
                o.normalVS = mul((float3x3)UNITY_MATRIX_V, TransformObjectToWorldNormal(i.normalOS));
                o.eyeDepth = -mul(UNITY_MATRIX_V, float4(pw, 1.0)).z;
                o.uv = TRANSFORM_TEX(i.uv, _BaseMap);
                return o;
            }

            float4 frag(Varyings i, bool frontFace : SV_IsFrontFace) : SV_Target
            {
                if (_BoilClip > 0.5)
                {
                    half a = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).a * _BaseColor.a;
                    clip(a - _Cutoff);
                }
                float3 n = normalize(i.normalVS);
                if (!frontFace) n = -n;
                return float4(n.xy, _BoilId, max(i.eyeDepth, 0.001));
            }
            ENDHLSL
        }
    }
    Fallback Off
}
