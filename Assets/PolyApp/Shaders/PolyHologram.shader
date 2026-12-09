// [hologram] A character drawn as a floating hologram (VERA): unlit, see-through, tinted by the texture's brightness,
// glowing fresnel rim, scanlines + a slow travelling band in world height, slight flicker. Time = _PolyHoloT (script time,
// set by PolyCharacter.Apply), so scrubbing / paused preview / export give the same frame. Same look as the block
// characters' PolyApp Preview page (tools/tall-skin-rig, settings look.hologram). Swapped in for a character's own
// materials when its profile has "hologram" (PolyCharacter.ApplyHologram): _BaseMap / _BaseColor / _Cutoff carry over.
Shader "PolyApp/Hologram"
{
    Properties
    {
        _BaseMap ("Base Map", 2D) = "white" {}
        _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.5
        _HoloColor ("Hologram Colour", Color) = (0.35, 0.85, 1, 1)
        _HoloAlpha ("See-through (alpha)", Range(0, 1)) = 0.55
        _HoloRim ("Rim glow", Range(0, 3)) = 1
        _HoloScan ("Scanlines", Range(0, 1)) = 0.35
        _HoloFlicker ("Flicker", Range(0, 0.5)) = 0.06
        _HoloKeep ("Keep red (eyes glow in their own colour)", Range(0, 1)) = 0
        _HoloOwn ("Own colours (cast hologram: true)", Range(0, 1)) = 0
        _HoloTint ("Own colours: hologram tint", Range(0, 1)) = 0.3
        _Cull ("Cull", Float) = 2
        _HoloRevealY ("Reveal line (world y, cut above)", Float) = 100000
        _HoloWater ("Water body (moving caustics, drips, no scanlines)", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        // [holo depth 2026-11-13] depth first (SRPDefaultUnlit runs before UniversalForward): only the FRONT surface of the
        // see-through body is drawn. Without it the inside of the head (mouth, the far cheek, the back of the skull) showed
        // through the face in random triangle order - Nerevia's chin and cheeks looked misshapen.
        Pass
        {
            Name "HoloDepth"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            ZWrite On ColorMask 0
            Cull [_Cull]
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST; float4 _BaseColor; float _Cutoff; float4 _HoloColor; float _HoloAlpha, _HoloRim, _HoloScan, _HoloFlicker, _HoloKeep, _Cull, _HoloOwn, _HoloTint, _HoloRevealY, _HoloWater;
            CBUFFER_END
            struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float wy : TEXCOORD1; };
            V vert(A i) { V o; float3 w = TransformObjectToWorld(i.pos.xyz); o.pos = TransformWorldToHClip(w); o.wy = w.y; o.uv = TRANSFORM_TEX(i.uv, _BaseMap); return o; }
            half4 frag(V i) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv) * _BaseColor;
                clip(tex.a - _Cutoff); clip(_HoloRevealY - i.wy);
                return 0;
            }
            ENDHLSL
        }
        Pass
        {
            Name "Hologram"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite On
            Cull [_Cull]
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST; float4 _BaseColor; float _Cutoff; float4 _HoloColor; float _HoloAlpha, _HoloRim, _HoloScan, _HoloFlicker, _HoloKeep, _Cull, _HoloOwn, _HoloTint, _HoloRevealY, _HoloWater;
            CBUFFER_END
            float _PolyHoloT;
            struct A { float4 pos : POSITION; float3 nrm : NORMAL; float2 uv : TEXCOORD0; };
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float3 n : TEXCOORD1; float3 w : TEXCOORD2; };
            V vert(A i)
            {
                V o; o.w = TransformObjectToWorld(i.pos.xyz); o.pos = TransformWorldToHClip(o.w);
                o.n = TransformObjectToWorldNormal(i.nrm); o.uv = TRANSFORM_TEX(i.uv, _BaseMap); return o;
            }
            half4 frag(V i, bool front : SV_IsFrontFace) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv) * _BaseColor;
                clip(tex.a - _Cutoff);
                float t = _PolyHoloT;
                float lum = dot(tex.rgb, float3(0.299, 0.587, 0.114));
                float3 n = normalize(front ? i.n : -i.n), vd = normalize(GetCameraPositionWS() - i.w);
                float fres = pow(1.0 - saturate(abs(dot(n, vd))), 2.0);
                float wat = _HoloWater;
                float scan = lerp(0.5 + 0.5 * sin(i.w.y * 260.0 - t * 5.0), 1.0, wat);
                float band = smoothstep(0.92, 1.0, frac(i.w.y * 0.9 - t * 0.45)) * (1.0 - wat);
                float3 col = _HoloColor.rgb * (0.35 + 1.25 * lum) + _HoloColor.rgb * (fres * _HoloRim * 1.3 + band * 0.6);
                col *= 1.0 - _HoloScan * 0.55 * (1.0 - scan);
                col *= 0.55 + 0.45 * smoothstep(0.18, 0.6, lum);              // dark details (eyes, lines) stay dark and solid
                // [cast hologram] own colours: the texture's real colours, lifted (dark cloth stays readable), a light tint,
                // then the same rim / band / scanlines in the hologram colour on top
                float3 own = lerp(tex.rgb, tex.rgb * _HoloColor.rgb * 1.5, _HoloTint) * 1.1 + 0.06 * _HoloColor.rgb
                           + _HoloColor.rgb * (fres * _HoloRim * 0.9 + band * 0.4);
                own *= 1.0 - _HoloScan * 0.45 * (1.0 - scan);
                col = lerp(col, own, _HoloOwn);
                // [holo water] a body of moonlit seawater (Nerevia): thin moving caustic lines, light running DOWN the body in
                // streaks, a few sparkles, a strong silver-blue rim; no scanlines / band / flicker. World space, pure in t.
                float c1 = abs(sin(i.w.x * 27.0 + sin(i.w.y * 17.0 + t * 1.1) * 2.2 + t * 0.9) + sin(i.w.z * 25.0 + sin(i.w.y * 15.0 - t * 0.8) * 2.0 - t * 0.7)
                             + 0.6 * sin((i.w.x - i.w.z) * 31.0 + i.w.y * 9.0 + t * 1.6));
                float caus = pow(saturate(1.0 - c1 * 0.5), 9.0);
                float drip = smoothstep(0.86, 1.0, frac(i.w.y * 1.7 + t * 0.55 + 0.45 * sin(i.w.x * 23.0) * sin(i.w.z * 19.0 + 1.3)));
                float spark = pow(saturate(sin(i.w.x * 97.0 + t * 2.1) * sin(i.w.y * 83.0 - t * 1.7) * sin(i.w.z * 91.0 + t * 1.3)), 12.0);
                float bright = smoothstep(0.7, 1.0, lum);
                float wk = saturate(_HoloTint + bright * 0.35);   // white hair / foam: pushed into the sea colour
                float3 water = lerp(tex.rgb, _HoloColor.rgb * (0.45 + 0.55 * lum), wk) * (0.92 - 0.38 * bright)
                             + _HoloColor.rgb * (fres * _HoloRim * 1.3 + caus * (0.5 + 0.4 * bright) + drip * (0.3 + 0.5 * bright)) + spark * 1.2;
                col = lerp(col, water, wat);
                float fl = lerp(1.0 - _HoloFlicker * (0.5 + 0.5 * sin(t * 37.0) * sin(t * 13.0)), 1.0, wat);
                float a = saturate(_HoloAlpha * (0.8 + 0.2 * scan) + (1.0 - lum) * 0.45 * (1.0 - _HoloOwn * 0.6) + fres * 0.35 + band * 0.2);
                a = lerp(a, saturate(_HoloAlpha + fres * 0.3 + caus * 0.15), wat);
                float red = _HoloKeep * saturate((tex.r - max(tex.g, tex.b)) * 3.0);   // profile keepRed: red pixels (eyes) glow in their own colour
                col = lerp(col, tex.rgb * 1.8, red); a = lerp(a, 1.0, red);
                // [holo reveal] build-up line: nothing above it, a bright scan band just under it
                float dy = _HoloRevealY - i.w.y;
                clip(dy);
                float edge = 1.0 - saturate(dy / 0.07);
                col += _HoloColor.rgb * edge * 2.2; a = saturate(a + edge * 0.6);
                return half4(col * fl, a * fl);
            }
            ENDHLSL
        }
    }
}
