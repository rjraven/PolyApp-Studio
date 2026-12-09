// [props] Additive glow shell: planet atmospheres (a slightly bigger sphere drawn from the inside) and the sun's halo.
// Bright toward the planet's limb, zero at the shell's own silhouette; _Lit = 1 fades it on the night side.
Shader "PolyApp/Glow"
{
    Properties
    {
        [HDR] _Color ("Color", Color) = (0.3,0.55,1,1)
        _Edge ("Limb (|N.V| at the planet edge)", Float) = 0.3
        _Power ("Falloff", Float) = 2.5
        _Lit ("Sun side only", Float) = 1
        _Alpha ("Strength", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-10" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off Cull Front
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float4 _Color; float _Edge, _Power, _Lit, _Alpha;
            CBUFFER_END
            float4 _PolySunDir;
            struct A { float4 pos : POSITION; float3 nrm : NORMAL; };
            struct V { float4 pos : SV_POSITION; float3 n : TEXCOORD0; float3 w : TEXCOORD1; };
            V vert(A i) { V o; o.pos = TransformObjectToHClip(i.pos.xyz); o.n = TransformObjectToWorldNormal(i.nrm); o.w = TransformObjectToWorld(i.pos.xyz); return o; }
            half4 frag(V i) : SV_Target
            {
                float3 n = normalize(i.n), vd = normalize(GetCameraPositionWS() - i.w);
                float t = abs(dot(n, vd));
                float g = pow(saturate(t / max(_Edge, 1e-3)), _Power) * saturate((1.0 - t) * 4.0);
                float lit = lerp(1, saturate(dot(n, normalize(_PolySunDir.xyz)) * 1.2 + 0.35), _Lit);
                return half4(_Color.rgb * g * lit * _Alpha, 0);
            }
            ENDHLSL
        }
    }
}
