// [scenes] Sea surface for the "sea" world: 4 Gerstner swells moving toward the beach (+Z) on a graded grid, per-pixel
// ripple normals, sky reflection with PolySkyColor (the same sky that is drawn, sun / moon glitter path), clear shallow
// water over the sand (depth = surface - SandH, the same formula as SeaWorld.SandH), shore + crest foam, horizon haze.
// Everything moves with the global _PolyT (script time), never _Time, so export = preview.
Shader "PolyApp/Water"
{
    Properties
    {
        _Deep ("Deep", Color) = (0.005,0.045,0.07,1)
        _Shallow ("Shallow", Color) = (0.05,0.32,0.33,1)
        _Waves ("Wave scale", Float) = 1
        _Foam ("Foam", Float) = 1
        _Clarity ("Clarity (m)", Float) = 1.4
        _Open ("Open water (sandbox): bed from _BedTex, not the beach formula", Float) = 0
        _Floor ("Open water: bed height outside _BedRect (world y)", Float) = -40
        _Swell ("Long storm swell (0 = none)", Float) = 0
        _BedTex ("Open water: bed height map (R = world y)", 2D) = "black" {}
        _BedRect ("Bed map rect: x0, z0, 1/width, 1/depth", Vector) = (0, 0, 0, 0)
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-50" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite Off Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "PolySky.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float4 _Deep, _Shallow; float _Waves, _Foam, _Clarity, _Open, _Floor, _Swell; float4 _BedRect;
            float4 _RockFlat;   // [rock far flat] xyz = the still sea's origin, w = 1 when the sea rocks (far sea blends back to level)
            CBUFFER_END
            float4 _PolyLightCol;
            TEXTURE2D(_BedTex); SAMPLER(sampler_BedTex);

            float SandH(float2 p)   // keep in sync with SeaWorld.SandH
            {
                float z = p.y;
                return z < 0 ? 0.07 * z - 0.0015 * z * z : 0.035 * z;
            }
            // [sandbox water] the ground under the water: the sea world's beach formula, or (open water) the sandbox land's height map
            float Bed(float2 p)
            {
                if (_Open < 0.5) return SandH(p);
                float2 uv = (p - _BedRect.xy) * _BedRect.zw;
                if (uv.x < 0 || uv.y < 0 || uv.x > 1 || uv.y > 1) return _Floor;
                return SAMPLE_TEXTURE2D_LOD(_BedTex, sampler_BedTex, uv, 0).r;
            }

            // one Gerstner wave: adds displacement + the surface derivatives
            void Gerstner(float2 dir, float lambda, float steep, float speedK, float2 xz, float t, float atten,
                          inout float3 disp, inout float3 tang, inout float3 bin)
            {
                float k = 2 * PI / lambda;
                float c = sqrt(9.8 / k) * speedK;
                float2 d = normalize(dir);
                float f = k * (dot(d, xz) - c * t);
                float a = steep / k * atten;
                float s = sin(f), co = cos(f);
                disp += float3(d.x * a * co, a * s, d.y * a * co);
                float wa = k * a;
                tang += float3(-d.x * d.x * steep * atten * s, d.x * wa * co, -d.x * d.y * steep * atten * s);
                bin += float3(-d.x * d.y * steep * atten * s, d.y * wa * co, -d.y * d.y * steep * atten * s);
            }

            struct A { float4 pos : POSITION; };
            struct V { float4 pos : SV_POSITION; float3 w : TEXCOORD0; float3 n : TEXCOORD1; float h : TEXCOORD2; float2 base : TEXCOORD3; float y0 : TEXCOORD4; };

            V vert(A i)
            {
                float3 w = TransformObjectToWorld(i.pos.xyz);
                if (_RockFlat.w > 0.5)
                {
                    // a rocking sea tilts round the ship; tilted out to 6 km its far edge rose above the horizon (a wedge in high shots).
                    // Near the ship (< 70 m) it tilts as before, past ~450 m it lies level: the horizon stays a level, soft line.
                    float3 flat = _RockFlat.xyz + i.pos.xyz;
                    w = lerp(w, flat, smoothstep(70, 450, length(i.pos.xz)));
                }
                // depth from the LEVEL sea: the rocking tilt lowered the near sea 6 m below the bed 100 m out (dry, see-through patch)
                float y0 = _RockFlat.w > 0.5 ? _RockFlat.y + i.pos.y : w.y;
                float depth = y0 - Bed(w.xz);
                float ad = saturate(depth / 1.6) * 0.75 + 0.25;
                float atten = ad * _Waves;
                float t = _PolyT;
                float3 disp = 0, tang = float3(1, 0, 0), bin = float3(0, 0, 1);
                if (_Open > 0.5)
                {
                    // [open sea 2026-11-12] a confused open sea: 9 waves from many directions, each wave train's height drifting
                    // slowly over the surface (groups), short waves faded with camera distance (no shimmer on the coarse far grid).
                    float cd = length(GetCameraPositionWS().xz - w.xz);
                    float nearK = saturate(1 - cd / 260), midK = saturate(1 - cd / 900);
                    float g1 = 0.62 + 0.38 * sin(w.x * 0.017 + w.z * 0.011 + t * 0.07) * sin(w.x * -0.009 + w.z * 0.021 - t * 0.05);
                    float g2 = 0.62 + 0.38 * sin(w.x * -0.013 + w.z * 0.019 + t * 0.06 + 1.7) * sin(w.x * 0.023 + w.z * 0.007 + 2.9);
                    if (_Swell > 0)
                    {
                        Gerstner(float2(0.3, 1), 58, 0.10 * _Swell * g1, 1, w.xz, t + 5.3, ad, disp, tang, bin);
                        Gerstner(float2(-0.6, 0.8), 41, 0.075 * _Swell * g2, 1, w.xz, t + 2.1, ad, disp, tang, bin);
                    }
                    Gerstner(float2(0.12, 1), 27, 0.07 * g1, 1, w.xz, t, atten, disp, tang, bin);
                    Gerstner(float2(1, 0.3), 17.5, 0.06 * g2, 1, w.xz, t + 4.4, atten, disp, tang, bin);
                    Gerstner(float2(-0.75, 0.66), 11.3, 0.06 * g1, 1, w.xz, t + 3.1, atten * midK, disp, tang, bin);
                    Gerstner(float2(0.85, -0.5), 7.4, 0.055 * g2, 1, w.xz, t + 7.7, atten * midK, disp, tang, bin);
                    Gerstner(float2(0.55, 1), 5.1, 0.05, 1, w.xz, t + 2.6, atten * nearK, disp, tang, bin);
                    Gerstner(float2(-0.2, -1), 3.6, 0.045 * g1, 1, w.xz, t + 6.2, atten * nearK, disp, tang, bin);
                    Gerstner(float2(-0.98, -0.2), 2.6, 0.04 * g2, 1, w.xz, t + 1.3, atten * nearK, disp, tang, bin);
                }
                else
                {
                if (_Swell > 0) Gerstner(float2(0.3, 1), 48, 0.11 * _Swell, 1, w.xz, t + 5.3, ad, disp, tang, bin);
                Gerstner(float2(0.12, 1), 21, 0.075, 1, w.xz, t, atten, disp, tang, bin);
                Gerstner(float2(-0.35, 1), 9.5, 0.07, 1, w.xz, t + 3.1, atten, disp, tang, bin);
                Gerstner(float2(0.55, 1), 5.2, 0.06, 1, w.xz, t + 7.7, atten, disp, tang, bin);
                Gerstner(float2(-0.7, 0.7), 2.9, 0.05, 1, w.xz, t + 1.3, atten, disp, tang, bin);
                }
                V o;
                o.base = w.xz; o.y0 = y0;
                w += disp;
                o.w = w; o.h = disp.y; o.n = normalize(cross(bin, tang));
                // the tilted (rocking) near sea gets tilted normals too, else its sky reflection flipped in a pale oval
                float3 nTilt = normalize(mul((float3x3)GetObjectToWorldMatrix(), o.n));
                float kFlat = _RockFlat.w > 0.5 ? smoothstep(70, 450, length(i.pos.xz)) : 0;
                o.n = normalize(lerp(nTilt, o.n, kFlat));
                o.pos = TransformWorldToHClip(w);
                return o;
            }

            static const float2 D[6] = { float2(0.8, 0.6), float2(-0.5, 0.86), float2(0.2, -0.98), float2(-0.95, -0.3), float2(0.6, -0.8), float2(-0.2, 0.98) };
            static const float K[6] = { 3.1, 4.7, 6.3, 8.9, 12.7, 17.3 };
            float3 Ripples(float2 p, float t, float fade)
            {
                // six small directional waves, analytic slope (no textures, no aliasing past ~60 m: fade)
                float2 g = 0;
                [unroll] for (int j = 0; j < 6; j++)
                {
                    float k = K[j], c = sqrt(9.8 / k);
                    float a = 0.010 / (1 + j * 0.7);
                    g += D[j] * (k * a * cos(k * dot(D[j], p) - c * k * t * 0.25 + j * 1.7));
                }
                return float3(-g.x * fade, 1, -g.y * fade);
            }

            half4 frag(V i, bool front : SV_IsFrontFace) : SV_Target
            {
                float3 cam = GetCameraPositionWS();
                float3 toCam = cam - i.w; float dist = length(toCam); float3 vd = toCam / dist;
                float fade = saturate(1 - dist / 70);
                // [open sea far ripples] sandbox seas only: ripples fade out over ~450 m instead of 70 m, so the far sea is not a flat
                // mirror band ending in a straight line (user: "looks like a small river"). Other worlds keep the old 70 m fade.
                // smooth fall-off (no ring where the detail stops): 1 near, 0.5 at ~90 m, still 0.1 at ~800 m
                float rfade = _Open > 0.5 ? 1 / (1 + dist / 90) : fade;
                float3 rip = Ripples(i.w.xz, _PolyT, rfade * _Waves);
                float3 n = normalize(i.n + float3(rip.x, 0, rip.z));
                if (_Open > 0.5)
                {
                    // large slow patches of rougher / calmer water (cat's paws): the surface never repeats, near or far
                    float2 q = i.w.xz * 0.028 + float2(_PolyT * 0.011, -_PolyT * 0.007);
                    float h0 = PolyFbm(float3(q, _PolyT * 0.015), 3), hx = PolyFbm(float3(q + float2(0.35, 0), _PolyT * 0.015), 3), hz2 = PolyFbm(float3(q + float2(0, 0.35), _PolyT * 0.015), 3);
                    n = normalize(n + float3(h0 - hx, 0, h0 - hz2) * 0.3 * _Waves);
                }
                if (!front) n = -n;
                float ndv = saturate(dot(n, vd));
                float F = 0.02 + 0.98 * pow(1 - ndv, 5);
                float3 r = reflect(-vd, n); r.y = abs(r.y) + 0.01;
                float3 sky = PolySkySimple(r);
                float3 sun = normalize(_PolySunDir.xyz);
                float3 moon = normalize(_PolyMoonDir.xyz);
                // glitter paths: the sun / moon disc smeared by the waves
                float gs = pow(saturate(dot(r, sun)), 900) * 50 + pow(saturate(dot(r, sun)), 90) * 0.6;
                sky += gs * _PolySunColor.rgb * saturate(sun.y * 20 + 0.2) * 0.06;
                float gm = pow(saturate(dot(r, moon)), 700) * 14 + pow(saturate(dot(r, moon)), 60) * 0.25;
                sky += gm * _PolyMoonLight.w * float3(0.8, 0.86, 1.0) * step(0.0001, _PolyMoonDir.w);

                float depth = i.y0 + i.h - Bed(i.base);
                float absorb = saturate(1 - exp(-max(depth, 0) / _Clarity));
                float3 lightc = _PolyLightCol.rgb;
                float ndl = saturate(dot(n, sun));
                float3 body = lerp(_Shallow.rgb, _Deep.rgb, saturate(depth / 6)) * (lightc * (0.25 + 0.35 * ndl) + _PolySkyZenith.rgb * 0.6);
                // light through the top of a swell (subsurface glow)
                body += _Shallow.rgb * saturate(i.h * 4) * pow(saturate(dot(-vd, sun) + 0.3), 2) * lightc * 0.35;

                // foam: a breaking line at the shore + white caps on the highest crests
                float fn = PolyFbm(float3(i.w.xz * float2(1.6, 2.6) + float2(0, -_PolyT * 0.35), _PolyT * 0.12), 3);
                float shore = (1 - smoothstep(0.0, 0.10 + 0.22 * fn, depth)) * smoothstep(-0.02, 0.02, depth + 0.02);
                float crest = smoothstep(0.10, 0.22, i.h + fn * 0.08) * (_Open > 0.5 ? 1 : saturate(1 - depth / 8)) * 0.6;
                float ffade = _Open > 0.5 ? 1 / (1 + (dist / 110) * (dist / 110)) : fade;   // open sea: foam thins out smoothly, no ring
                float foam = saturate((shore * (0.6 + 0.6 * fn) + crest * fn) * _Foam) * ffade;
                float3 foamc = (lightc * (0.55 + 0.45 * ndl) + _PolySkyZenith.rgb * 0.8) * 0.85;

                float wet = smoothstep(0.0, 0.05, depth);             // the very edge fades into the wet sand
                float a = saturate(absorb * (1 - F) + F) * wet;
                float3 col = body * absorb * (1 - F) + sky * F;
                col = col * wet;
                col = lerp(col, foamc * wet, foam);
                a = saturate(max(a, foam * wet));
                // far away: haze into the horizon
                float hz = saturate((dist - 60) / 260);
                float3 hcol = lerp(_PolySkyHorizon.rgb, _PolySkyZenith.rgb, 0.05);
                if (_Open > 0.5)
                {
                    // open sea: a long haze that reaches the sky's own horizon colour before the sea ends (the edge is never seen)
                    // the far sea takes the colour the sky itself has at the horizon in this direction: no line where they meet
                    float3 hdir = normalize(float3(-vd.x, 0.004, -vd.z));
                    float3 skyH = PolySkySimple(hdir);
                    float oh = smoothstep(150, 2400, dist);
                    a = lerp(a, 1, oh);
                    col = lerp(col, skyH, oh);
                }
                else col = lerp(col, hcol * a, hz * 0.7);
                return half4(col, a);
            }
            ENDHLSL
        }
    }
}
