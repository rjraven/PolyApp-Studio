// [scenes] Procedural skybox for the space / sea worlds (RenderSettings.skybox). Colours come from the PolySky.hlsl globals.
Shader "PolyApp/Sky"
{
    Properties { _Exposure ("Exposure", Float) = 1 }
    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" "RenderPipeline" = "UniversalPipeline" }
        Cull Off ZWrite Off
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "PolySky.hlsl"
            float _Exposure;
            struct A { float4 pos : POSITION; };
            struct V { float4 pos : SV_POSITION; float3 dir : TEXCOORD0; };
            V vert(A i)
            {
                V o; o.pos = TransformObjectToHClip(i.pos.xyz); o.dir = i.pos.xyz; return o;
            }
            half4 frag(V i) : SV_Target
            {
                return half4(PolySkyColor(i.dir, 1) * _Exposure, 1);
            }
            ENDHLSL
        }
    }
}
