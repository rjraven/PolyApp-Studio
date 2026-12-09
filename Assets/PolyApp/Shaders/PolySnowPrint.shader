// [sandbox life] A footprint pressed into snow: darkens what is under it (multiply), so it takes the light of the snow
// around it. _MainTex rgb = shade inside the print, a = its shape; _Fade 1 -> 0 while falling snow fills it in.
// Fades out with distance (prints far away are not seen, and never dot the fog).
Shader "PolyApp/SnowPrint"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (0.5, 0.57, 0.72, 1)
        _Fade ("Fade", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Geometry+20" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Blend DstColor Zero
            ZWrite Off ZTest LEqual Cull Off
            Offset -1, -1
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
            float4 _MainTex_ST; float4 _Color; float _Fade;
            CBUFFER_END
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float d : TEXCOORD1; };
            V vert(A i)
            {
                V o; float3 w = TransformObjectToWorld(i.pos.xyz);
                o.pos = TransformWorldToHClip(w); o.uv = i.uv; o.d = distance(w, _WorldSpaceCameraPos);
                return o;
            }
            half4 frag(V i) : SV_Target
            {
                half4 t = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                half k = t.a * saturate(_Fade) * saturate(1 - (i.d - 30) / 30);
                return half4(lerp(half3(1, 1, 1), _Color.rgb * t.rgb, k), 1);
            }
            ENDHLSL
        }
    }
}
