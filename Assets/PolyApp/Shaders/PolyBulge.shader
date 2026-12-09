// [props] Tidal bulge: a see-through water shell around the Earth, stretched toward (and away from) the Moon:
// r = 1 + _Amount * P2(cos angle to the Moon) (the real tide shape, exaggerated so it can be seen).
Shader "PolyApp/Bulge"
{
    Properties
    {
        _Color ("Water", Color) = (0.25,0.65,1,1)
        _Amount ("Exaggeration", Float) = 0.12
        _Alpha ("Alpha", Float) = 0.55
        _BulgeDir ("Direction to the Moon (world)", Vector) = (0,0,1,0)
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off Cull Back
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float4 _Color; float _Amount, _Alpha; float4 _BulgeDir;
            CBUFFER_END
            float4 _PolySunDir, _PolyLightCol; float _PolyT;
            struct A { float4 pos : POSITION; };
            struct V { float4 pos : SV_POSITION; float3 n : TEXCOORD0; float3 w : TEXCOORD1; float c : TEXCOORD2; };
            V vert(A i)
            {
                float3 d = normalize(TransformWorldToObjectDir(normalize(_BulgeDir.xyz)));
                float3 n = normalize(i.pos.xyz);
                float c = dot(n, d);
                float r = 1 + _Amount * (1.5 * c * c - 0.5);
                float3 p = i.pos.xyz * r;
                // normal of the stretched shell (gradient of the radius along the surface)
                float dr = _Amount * 3 * c;
                float3 tn = normalize(n * r - (d - n * c) * dr);
                V o; o.pos = TransformObjectToHClip(p); o.n = TransformObjectToWorldNormal(tn); o.w = TransformObjectToWorld(p); o.c = c;
                return o;
            }
            half4 frag(V i) : SV_Target
            {
                float3 n = normalize(i.n), vd = normalize(GetCameraPositionWS() - i.w);
                float f = pow(1 - saturate(dot(n, vd)), 2.0);
                float lit = saturate(dot(n, normalize(_PolySunDir.xyz)) * 0.8 + 0.45);
                float3 h = normalize(normalize(_PolySunDir.xyz) + vd);
                float spec = pow(saturate(dot(n, h)), 80) * 1.5;
                float bands = 0.5 + 0.5 * sin(i.c * 40 - _PolyT * 2.0);          // soft contour lines show the shape
                float3 col = _Color.rgb * (0.35 + 0.65 * lit) * (_PolyLightCol.rgb * 0.6 + 0.4) + spec * _PolyLightCol.rgb + bands * 0.05;
                float rim = pow(1 - saturate(dot(n, vd)), 3.0);
                col += _Color.rgb * rim * 1.2;                                       // bright water rim shows the stretched outline
                float a = _Alpha * (0.06 + 0.94 * rim) * (0.85 + 0.15 * bands);
                return half4(col, saturate(a));
            }
            ENDHLSL
        }
    }
}
