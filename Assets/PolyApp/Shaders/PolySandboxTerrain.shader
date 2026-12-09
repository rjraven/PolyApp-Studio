// [sandbox] The land: four ground layers blended per pixel. World-space texture mapping (metres), vertex colour = layer
// masks (r = layer 1 e.g. dirt road, g = layer 2 e.g. rock, b = layer 3 e.g. cobbles, a = baked shade); layer 0 (grass) is
// what is left. Edges between layers follow the layers' height maps + noise (stones poke through dirt, grass creeps in).
Shader "PolySandbox/Terrain"
{
    Properties
    {
        _Tex0 ("Layer 0 albedo", 2D) = "white" {} _Nrm0 ("Layer 0 normal", 2D) = "bump" {}
        _Tex1 ("Layer 1 albedo", 2D) = "white" {} _Nrm1 ("Layer 1 normal", 2D) = "bump" {}
        _Tex2 ("Layer 2 albedo", 2D) = "white" {} _Nrm2 ("Layer 2 normal", 2D) = "bump" {}
        _Tex3 ("Layer 3 albedo", 2D) = "white" {} _Nrm3 ("Layer 3 normal", 2D) = "bump" {}
        _Tile ("Metres per tile (4 layers)", Vector) = (3, 3, 4, 2.4)
        _Bump ("Normal strength (4 layers)", Vector) = (1, 1, 1, 1)
        _Tint0 ("Layer 0 tint", Color) = (1, 1, 1, 1)
        _Tint1 ("Layer 1 tint", Color) = (1, 1, 1, 1)
        _Tint2 ("Layer 2 tint", Color) = (1, 1, 1, 1)
        _Tint3 ("Layer 3 tint", Color) = (1, 1, 1, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        HLSLINCLUDE
        #include "PolySandbox.hlsl"
        TEXTURE2D(_Tex0); TEXTURE2D(_Tex1); TEXTURE2D(_Tex2); TEXTURE2D(_Tex3); SAMPLER(sampler_Tex0);
        TEXTURE2D(_Nrm0); TEXTURE2D(_Nrm1); TEXTURE2D(_Nrm2); TEXTURE2D(_Nrm3); SAMPLER(sampler_Nrm0);
        CBUFFER_START(UnityPerMaterial)
            float4 _Tile, _Bump;
            half4 _Tint0, _Tint1, _Tint2, _Tint3;
        CBUFFER_END
        struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; half4 color : COLOR; };
        struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD1; half3 normalWS : TEXCOORD2; half4 color : COLOR; float fog : TEXCOORD4; };
        Varyings vert(Attributes i)
        {
            Varyings o;
            VertexPositionInputs p = GetVertexPositionInputs(i.positionOS.xyz);
            o.positionCS = p.positionCS; o.positionWS = p.positionWS;
            o.normalWS = TransformObjectToWorldNormal(i.normalOS); o.color = i.color;
            o.fog = ComputeFogFactor(p.positionCS.z);
            return o;
        }
        // blend factor of a layer over what is below it: mask (0..1, .5 = the edge), the layer's height, noise
        half Edge(half mask, half hNew, half hOld, half nz, half sharp)
        {
            return saturate((mask - 0.5) * sharp + (hNew - hOld) * 0.9 + (nz - 0.5) * 0.9 + 0.5);
        }
        void Surface(Varyings i, out half3 albedo, out half smooth, out half occ, out half3 N)
        {
            float2 w = i.positionWS.xz;
            float2 u0 = w / _Tile.x, u1 = w / _Tile.y, u2 = w / _Tile.z, u3 = w / _Tile.w;
            // layer 0 (grass): two scales mixed by noise so the tile never shows
            half n0 = SbFbm(w * 0.37);
            half4 a0 = lerp(SAMPLE_TEXTURE2D(_Tex0, sampler_Tex0, u0), SAMPLE_TEXTURE2D(_Tex0, sampler_Tex0, u0.yx * 0.43 + 0.31), smoothstep(0.35, 0.65, n0));
            half4 t0 = lerp(SAMPLE_TEXTURE2D(_Nrm0, sampler_Nrm0, u0), SAMPLE_TEXTURE2D(_Nrm0, sampler_Nrm0, u0.yx * 0.43 + 0.31), smoothstep(0.35, 0.65, n0));
            a0.rgb = SbGrassTint(a0.rgb * _Tint0.rgb, w);
            half4 a1 = SAMPLE_TEXTURE2D(_Tex1, sampler_Tex0, u1); half4 t1 = SAMPLE_TEXTURE2D(_Nrm1, sampler_Nrm0, u1);
            half4 a2 = SAMPLE_TEXTURE2D(_Tex2, sampler_Tex0, u2); half4 t2 = SAMPLE_TEXTURE2D(_Nrm2, sampler_Nrm0, u2);
            half4 a3 = SAMPLE_TEXTURE2D(_Tex3, sampler_Tex0, u3); half4 t3 = SAMPLE_TEXTURE2D(_Nrm3, sampler_Nrm0, u3);
            a1.rgb *= _Tint1.rgb * lerp(0.8, 1.15, SbFbm(w * 0.11 + 5.0)); a2.rgb *= _Tint2.rgb; a3.rgb *= _Tint3.rgb;
            half nz = SbFbm(w * 1.7) * 0.6 + SbNoise(w * 7.3) * 0.4;
            half4 a = a0; half4 t = t0; half bump = _Bump.x;
            half k = Edge(i.color.r, t1.b, t.b, nz, 5); a = lerp(a, a1, k); t = lerp(t, t1, k); bump = lerp(bump, _Bump.y, k);
            k = Edge(i.color.g, t2.b, t.b, nz, 4); a = lerp(a, a2, k); t = lerp(t, t2, k); bump = lerp(bump, _Bump.z, k);
            k = Edge(i.color.b, t3.b, t.b, nz, 7); a = lerp(a, a3, k); t = lerp(t, t3, k); bump = lerp(bump, _Bump.w, k);
            albedo = a.rgb * lerp(0.55, 1.0, i.color.a); smooth = a.a; occ = t.a * lerp(0.6, 1.0, i.color.a);
            half3 tn = SbNormalTex(t, bump);
            half3 G = normalize(i.normalWS);
            N = normalize(half3(G.x + tn.x, G.y, G.z + tn.y));
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit" Tags { "LightMode" = "UniversalForward" }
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
                half3 albedo, N; half smooth, occ;
                Surface(i, albedo, smooth, occ, N);
                return half4(SbLit(albedo, smooth, 0, occ, half3(0, 0, 0), i.positionWS, N, i.positionCS, i.fog, 0), 1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster" Tags { "LightMode" = "ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0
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
            ZWrite On ColorMask R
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
            ZWrite On
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment nf
            half4 nf(Varyings i) : SV_Target { return half4(normalize(i.normalWS), 0); }
            ENDHLSL
        }
    }
}
