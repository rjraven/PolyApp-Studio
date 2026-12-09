// [sandbox life] A real-looking fire without textures: crossed sheets, each drawing a procedural flame - a body that is wide
// and white-hot at the logs, turbulence that rises through it, tongues that tear off at the top, a colour that goes from
// yellow-white through orange to deep red before it is gone. Additive and brighter than white, so the look's bloom makes
// it glow. Driven by the SCRIPT time (_PolySbTime, set by SbLife.Tick): preview, seek and export show the same flame.
Shader "PolyApp/Fire"
{
    Properties
    {
        _Power ("Power", Float) = 3.5
        _Speed ("Speed", Float) = 1.3
        _Core ("Core", Color) = (1.0, 0.86, 0.52, 1)
        _Mid ("Mid", Color) = (1.0, 0.40, 0.05, 1)
        _Edge ("Edge", Color) = (0.75, 0.08, 0.01, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+10" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float _Power, _Speed; float4 _Core, _Mid, _Edge;
            CBUFFER_END
            float _PolySbTime;
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; float4 col : COLOR; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float seed : TEXCOORD1; };
            float hash21(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }
            float vnoise(float2 p)
            {
                float2 i = floor(p), f = frac(p); f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(hash21(i), hash21(i + float2(1, 0)), f.x), lerp(hash21(i + float2(0, 1)), hash21(i + float2(1, 1)), f.x), f.y);
            }
            float fbm(float2 p) { float a = 0.5, s = 0.0; for (int k = 0; k < 4; k++) { s += a * vnoise(p); p = p * 2.03 + 17.1; a *= 0.5; } return s; }
            V vert(A i) { V o; o.pos = TransformObjectToHClip(i.pos.xyz); o.uv = i.uv; o.seed = i.col.r * 37.0; return o; }
            half4 frag(V i) : SV_Target
            {
                float t = _PolySbTime * _Speed, y = i.uv.y, x = (i.uv.x - 0.5) * 2.0;
                // the whole flame leans and wobbles, more the higher it is
                x += (fbm(float2(y * 2.2 + i.seed, t * 0.9 + i.seed)) - 0.47) * 0.9 * y;
                // turbulence that rises: a slow big one and a fast small one
                float n = fbm(float2(x * 2.6 + i.seed * 1.7, y * 2.4 - t * 2.1));
                float n2 = fbm(float2(x * 6.0 - i.seed, y * 5.0 - t * 3.4 + 9.0));
                // body: wide at the logs, narrow at the tip; tongues: the noise decides where it still burns higher up
                float width = lerp(0.8, 0.05, pow(saturate(y), 0.75));
                float body = 1.0 - smoothstep(width * 0.3, width, abs(x));
                float tongues = saturate(n * 1.4 + n2 * 0.5 - y * 1.3 + 0.16);
                float f = body * tongues * smoothstep(0.0, 0.07, y) * (1.0 - smoothstep(0.8, 1.0, y));
                f = saturate(f * 1.8);
                float3 c = lerp(_Edge.rgb, _Mid.rgb, smoothstep(0.06, 0.42, f));
                c = lerp(c, _Core.rgb, smoothstep(0.42, 0.92, f));
                return half4(c * f * (0.3 + 0.7 * f) * _Power, 1);
            }
            ENDHLSL
        }
    }
}
