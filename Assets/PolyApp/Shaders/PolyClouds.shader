// [clouds] Drifting fair-weather clouds over the procedural sky (SeaWorld "clouds": 0..1). Drawn on a big inverted sphere
// round the camera: the cloud layer is projected from the view direction (a flat layer high up), FBM value noise, lit from
// the sun side, fading to the horizon. Time = _CloudT (script time from SeaWorld.Tick) = pure in t (preview = export).
Shader "PolyApp/Clouds"
{
    Properties
    {
        _Cover ("Cover", Range(0, 1)) = 0.5
        _CloudT ("Time", Float) = 0
        _Speed ("Speed", Float) = 0.012
        _SunDir ("Sun dir", Vector) = (0.3, 0.6, -0.6, 0)
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-200" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Front
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float _Cover, _CloudT, _Speed; float4 _SunDir;
            CBUFFER_END
            struct A { float4 pos : POSITION; };
            struct V { float4 pos : SV_POSITION; float3 w : TEXCOORD0; };
            V vert(A i)
            {
                V o; o.w = TransformObjectToWorld(i.pos.xyz); o.pos = TransformWorldToHClip(o.w);
                // pin the dome to the far plane: never cut by the camera's far clip (that left a hole = a pale disc in the sky),
                // and anything in the scene (sand, rocks, headlands) still draws in front of it
                #if UNITY_REVERSED_Z
                o.pos.z = o.pos.w * 1e-6;
                #else
                o.pos.z = o.pos.w * (1.0 - 1e-6);
                #endif
                return o;
            }
            float h21(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }
            float vnoise(float2 p)
            {
                float2 i = floor(p), f = frac(p); float2 u = f * f * (3 - 2 * f);
                return lerp(lerp(h21(i), h21(i + float2(1, 0)), u.x), lerp(h21(i + float2(0, 1)), h21(i + float2(1, 1)), u.x), u.y);
            }
            float fbm(float2 p) { float s = 0, a = 0.5; for (int k = 0; k < 6; k++) { s += a * vnoise(p); p = p * 2.03 + 17.1; a *= 0.5; } return s; }
            half4 frag(V i) : SV_Target
            {
                float3 d = normalize(i.w - GetCameraPositionWS());
                if (d.y <= 0.005) discard;
                float2 uv = d.xz / (d.y + 0.12) * 1.6;                     // flat layer, perspective toward the horizon
                float2 wind = float2(1.0, 0.35) * _CloudT * _Speed * 60.0;
                float n = fbm(uv + wind);
                float n2 = fbm(uv * 2.3 - wind * 1.7 + 9.0);
                float dens = saturate((n * 0.75 + n2 * 0.35) - (1.0 - _Cover) * 0.85);
                dens = smoothstep(0.0, 0.35, dens);
                float shade = saturate(0.55 + 0.6 * (fbm(uv + wind + normalize(_SunDir.xz) * 0.05) - n) * -4.0 + 0.35);
                float3 sun = normalize(_SunDir.xyz);
                float glow = pow(saturate(dot(d, sun)), 8.0);
                float3 col = lerp(float3(0.62, 0.68, 0.78), float3(1.0, 1.0, 1.0), shade) + glow * float3(0.35, 0.3, 0.2);
                float horizon = smoothstep(0.0, 0.18, d.y);
                return half4(col, dens * horizon * 0.95);
            }
            ENDHLSL
        }
    }
}
