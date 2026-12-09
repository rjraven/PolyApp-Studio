// [tears] A tear on a character's cheek (PolyCharacter.BuildTears, cast "hologram" {"tears": 1}): a LineRenderer strip from the
// lower eyelid down the cheek. Additive: a faint wet trail + one bright drop sliding down it, repeating every 1 / _Speed s.
// uv.x = 0 at the eye .. 1 at the end of the trail (textureMode Stretch), uv.y = across. Time = _PolyHoloT (script time).
Shader "PolyApp/Tear"
{
    Properties
    {
        [HDR] _Color ("Color", Color) = (0.8, 0.95, 1.2, 1)
        _Trail ("Wet trail", Range(0, 1)) = 0.35
        _Drop ("Drop brightness", Range(0, 4)) = 1.8
        _Speed ("Drops per second", Float) = 0.35
        _Phase ("Phase", Float) = 0
        _Fade ("Visibility", Range(0, 1)) = 1
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+20" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            ZTest LEqual
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float4 _Color; float _Trail, _Drop, _Speed, _Phase, _Fade;
            CBUFFER_END
            float _PolyHoloT;
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            V vert(A i) { V o; o.pos = TransformObjectToHClip(i.pos.xyz); o.uv = i.uv; return o; }
            half4 frag(V i) : SV_Target
            {
                float u = i.uv.x;
                float across = 1.0 - abs(i.uv.y * 2.0 - 1.0);
                float core = smoothstep(0.0, 0.8, across);
                float trail = _Trail * smoothstep(0.0, 0.1, u) * (1.0 - smoothstep(0.55, 1.0, u));
                float d = frac(_PolyHoloT * _Speed + _Phase);
                d = d * d * 1.15;                                   // starts slow at the eye, speeds up down the cheek
                float drop = _Drop * exp(-pow((u - d) / 0.07, 2.0)) * (1.0 - smoothstep(0.85, 1.0, u));
                float g = (trail + drop) * core * _Fade;
                return half4(_Color.rgb * g, 0);
            }
            ENDHLSL
        }
    }
}
