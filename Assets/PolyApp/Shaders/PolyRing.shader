// [props] Debris / dust ring (flat annulus mesh in XZ, uv.x = 0 inner .. 1 outer edge, uv.y = angle 0..1).
// _Form 0..1 = how far round the ring the dust has spread from _Start (a ring forming after the Moon breaks up).
Shader "PolyApp/Ring"
{
    Properties
    {
        _Color ("Dust", Color) = (0.72,0.68,0.62,1)
        _Alpha ("Alpha", Float) = 0.8
        _Form ("Formed 0..1", Float) = 1
        _Start ("Start angle 0..1", Float) = 0
        _Seed ("Seed", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "PolySky.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float4 _Color; float _Alpha, _Form, _Start, _Seed;
            CBUFFER_END
            float4 _PolyLightCol;
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float3 w : TEXCOORD1; };
            V vert(A i) { V o; o.pos = TransformObjectToHClip(i.pos.xyz); o.uv = i.uv; o.w = TransformObjectToWorld(i.pos.xyz); return o; }
            half4 frag(V i) : SV_Target
            {
                float r = i.uv.x;
                float a = frac(i.uv.y - _Start); a = min(a, 1 - a) * 2;                    // 0 at the start, 1 opposite
                float cover = 1 - smoothstep(_Form - 0.08, _Form + 0.02, a);
                float bands = PolyFbm(float3(r * 26 + _Seed, _Seed * 3.1, 0), 4);
                float grain = PolyFbm(float3(r * 90, i.uv.y * 400, _Seed), 2);
                float edge = smoothstep(0, 0.12, r) * smoothstep(1, 0.75, r);
                float dens = saturate(bands * 1.6 - 0.25) * edge * (0.75 + 0.5 * grain) * cover;
                float3 vd = normalize(GetCameraPositionWS() - i.w);
                float fwd = pow(saturate(dot(-vd, normalize(_PolySunDir.xyz))), 6) * 2.5;  // dust glows when backlit
                float3 col = _Color.rgb * (_PolyLightCol.rgb * (0.55 + fwd) + 0.04);
                return half4(col, saturate(dens * _Alpha));
            }
            ENDHLSL
        }
    }
}
