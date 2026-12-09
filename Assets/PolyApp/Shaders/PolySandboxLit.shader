// [sandbox] Building parts and props made by the sandbox builder: albedo (A = smoothness) + normal/height/AO texture, vertex
// colour (rgb = dirt / tint baked by the builder, a = baked occlusion), a little world-space variation so tiles do not repeat.
Shader "PolySandbox/Lit"
{
    Properties
    {
        _BaseMap ("Albedo (A smoothness)", 2D) = "white" {}
        _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        _BumpMap ("Normal RG, height B, AO A", 2D) = "bump" {}
        _BumpScale ("Normal strength", Float) = 1
        _Smoothness ("Smoothness x", Range(0, 2)) = 1
        _Metallic ("Metallic", Range(0, 1)) = 0
        [HDR] _EmissionColor ("Emission", Color) = (0, 0, 0, 0)
        _Macro ("World variation", Range(0, 1)) = 0.35
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        HLSLINCLUDE
        #include "PolySandbox.hlsl"
        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor, _EmissionColor;
            half _BumpScale, _Smoothness, _Metallic, _Macro, _Cull;
        CBUFFER_END
        struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 tangentOS : TANGENT; float2 uv : TEXCOORD0; half4 color : COLOR; };
        struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 positionWS : TEXCOORD1; half3 normalWS : TEXCOORD2; half4 tangentWS : TEXCOORD3; half4 color : COLOR; float fog : TEXCOORD4; };
        Varyings vert(Attributes i)
        {
            Varyings o;
            VertexPositionInputs p = GetVertexPositionInputs(i.positionOS.xyz);
            VertexNormalInputs n = GetVertexNormalInputs(i.normalOS, i.tangentOS);
            o.positionCS = p.positionCS; o.positionWS = p.positionWS;
            o.normalWS = n.normalWS; o.tangentWS = half4(n.tangentWS, i.tangentOS.w * GetOddNegativeScale());
            o.uv = i.uv * _BaseMap_ST.xy + _BaseMap_ST.zw; o.color = i.color;
            o.fog = ComputeFogFactor(p.positionCS.z);
            return o;
        }
        half3 PixelNormal(Varyings i, half4 nt, bool front)
        {
            half3 tn = SbNormalTex(nt, _BumpScale);
            half3 N = normalize(i.normalWS); half3 T = normalize(i.tangentWS.xyz); half3 B = cross(N, T) * i.tangentWS.w;
            half3 n = normalize(tn.x * T + tn.y * B + tn.z * N);
            return front ? n : -n;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit" Tags { "LightMode" = "UniversalForward" }
            Cull [_Cull]
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _FORWARD_PLUS _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fog
            half4 frag(Varyings i, bool front : SV_IsFrontFace) : SV_Target
            {
                half4 a = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv);
                half4 nt = SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, i.uv);
                half3 albedo = a.rgb * _BaseColor.rgb * i.color.rgb;
                float3 w = i.positionWS;
                half mv = SbFbm(w.xz * 0.23 + w.y * 0.31) * 0.6 + SbFbm(w.xz * 1.9 + w.y * 1.3) * 0.4;
                albedo *= lerp(1.0, 0.72 + mv * 0.56, _Macro);
                half3 N = PixelNormal(i, nt, front);
                half occ = saturate(nt.a * i.color.a);
                half3 c = SbLit(albedo, saturate(a.a * _Smoothness), _Metallic, occ, _EmissionColor.rgb, i.positionWS, N, i.positionCS, i.fog, 0);
                return half4(c, 1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster" Tags { "LightMode" = "ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0 Cull [_Cull]
            HLSLPROGRAM
            #pragma vertex sv
            #pragma fragment sf
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            float4 sv(Attributes i) : SV_POSITION { return SbShadowPos(TransformObjectToWorld(i.positionOS.xyz), TransformObjectToWorldNormal(i.normalOS)); }
            half4 sf() : SV_Target { return 0; }
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly" Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask R Cull [_Cull]
            HLSLPROGRAM
            #pragma vertex dv
            #pragma fragment df
            float4 dv(Attributes i) : SV_POSITION { return TransformObjectToHClip(i.positionOS.xyz); }
            half4 df(float4 p : SV_POSITION) : SV_Target { return p.z; }
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals" Tags { "LightMode" = "DepthNormals" }
            ZWrite On Cull [_Cull]
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment nf
            half4 nf(Varyings i, bool front : SV_IsFrontFace) : SV_Target
            {
                half4 nt = SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, i.uv);
                return half4(PixelNormal(i, nt, front), 0);
            }
            ENDHLSL
        }
    }
}
