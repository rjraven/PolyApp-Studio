// [line boil TEST 2026-11-22] The hand-drawn "boiling" pencil lines (squigglevision) of Scripts/Look/LineBoil.cs.
// OPT-IN: runs only while a script has "boil" at its top. One full-screen pass that only ADDS lines on top of the
// finished 3D picture (before the look / grain / VHS, so those lie over the lines like over everything else).
//  - lines: outer shape (silhouette), jumps in depth (an arm in front of the body), creases (surface direction changes),
//    and where two parts meet (hair / skin / clothes), all read from the off-screen texture of PolyBoilGBuffer.shader
//  - thickness swells and thins along a stroke (slow noise) and tapers to nothing where the stroke breaks
//  - wobble: slow noise pushes a line a few pixels off its edge + a finer tremor
//  - boil: the noise pattern is swapped every "rate" frames (of 24 a second; 3 = 8 changes a second), stepped, and
//    cycles through "variations" patterns. Pure function of _PolyTime: preview = export.
// Remove the effect completely: delete LineBoil.cs, PolyBoilGBuffer.shader, PolyBoilLines.shader (+ their .meta files).
Shader "Hidden/PolyApp/BoilLines"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZTest Always ZWrite Off Cull Off
        // result = line colour x line + picture x paper x (1 - line); the picture's own alpha is kept
        Blend One SrcAlpha, Zero One

        Pass
        {
            Name "PolyBoilLines"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            TEXTURE2D(_PolyBoilTex);
            float _PolyTime;
            float4 _BoilP1;     // x thickness (px at 1080p), y wobble, z tremor, w breaks
            float4 _BoilP2;     // x rate (frames of 24 fps per change; 0 = frozen), y variations, z paper, w pencil grain
            float4 _BoilP3;     // x hide lines behind scenery (0 / 1), y crease amount, z 2 * tan(fov / 2), w debug view
            float4 _BoilColor;  // line colour (linear), a = strength

            float PHash(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            float VN(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = PHash(i), b = PHash(i + float2(1, 0)), c = PHash(i + float2(0, 1)), d = PHash(i + float2(1, 1));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            float4 G(float2 uv) { return SAMPLE_TEXTURE2D_LOD(_PolyBoilTex, sampler_PointClamp, uv, 0); }
            float3 Nrm(float4 g) { return float3(g.xy, sqrt(saturate(1.0 - dot(g.xy, g.xy)))); }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                float2 res = _ScreenParams.xy;
                float px = res.y / 1080.0;                 // 1 at 1080p (the preview is smaller)
                float aspect = res.x / res.y;
                float2 q = float2(uv.x * aspect, uv.y);    // picture coords, same pattern at every size

                float thick = _BoilP1.x, wob = _BoilP1.y, trem = _BoilP1.z, brk = _BoilP1.w;

                // ---- boil: which of the N noise patterns is on screen now (stepped)
                float nvar = max(1.0, floor(_BoilP2.y + 0.5));
                float stepI = _BoilP2.x > 0.01 ? floor(_PolyTime * 24.0 / _BoilP2.x + 0.001) : 0.0;
                float v = stepI - nvar * floor(stepI / nvar);
                float2 so = float2(v * 37.17 + 5.3, v * 91.73 + 2.1);

                // ---- paper grain (does not boil): fine fibres + soft mottling, centred on 1 so the picture keeps its brightness
                float paper = 1.0;
                if (_BoilP2.z > 0.001)
                {
                    float2 pp = uv * res / max(px, 0.5);
                    float n = VN(pp / 2.5) * 0.45 + VN(pp / 9.0) * 0.3 + VN(pp * float2(0.06, 0.5) / 4.0) * 0.25;
                    paper = 1.0 + (n - 0.5) * 0.24 * _BoilP2.z;
                }

                // ---- wobble: where this pixel looks for its line (slow push + fine tremor), in pixels
                // (q2 / q3 = the picture turned by 37 / 71 degrees, so the noise layers do not line up into a grid)
                float2 q2 = float2(q.x * 0.7986 - q.y * 0.6018, q.x * 0.6018 + q.y * 0.7986);
                float2 q3 = float2(q.x * 0.3256 - q.y * 0.9455, q.x * 0.9455 + q.y * 0.3256);
                float2 w1 = float2(VN(q * 7.0 + so) + VN(q2 * 11.0 + so) * 0.5, VN(q * 7.0 + so + 19.7) + VN(q2 * 11.0 + so + 31.3) * 0.5) / 1.5 - 0.5;
                float2 w2 = float2(VN(q3 * 34.0 + so * 1.3 + 7.1), VN(q3 * 34.0 + so * 1.3 + 53.9)) - 0.5;
                float2 u = uv + (w1 * 7.0 * wob + w2 * 2.4 * trem) * px / res;

                // ---- pressure along the stroke: thick <-> thin, and gaps where it is thinnest
                float wn = VN(q2 * 11.0 + so.yx) * 0.6 + VN(q3 * 29.0 + so.yx * 1.7) * 0.4;
                float r = 0.5 * thick * px * lerp(0.4, 1.5, smoothstep(0.2, 0.8, wn));   // half width (px)
                float rr = max(r, 0.75);
                float thin = saturate(r / 0.4);   // (only the very thinnest strokes fade: the half-size preview keeps its lines)
                float press = brk > 0.001 ? smoothstep(brk * 0.55 - 0.12, brk * 0.55 + 0.2, wn) : 1.0;

                float4 c = G(u);
                bool cOn = c.a > 0.0001;
                float3 nc = Nrm(c);
                float cid = abs(c.b);
                float pixM = _BoilP3.z / res.y;            // metres per pixel at 1 m
                float crease = max(_BoilP3.y, 0.0);
                float nLo = lerp(0.9, 0.2, saturate(crease)), nHi = nLo + 0.35;

                static const float2 dirs[12] =
                {
                    float2(1, 0), float2(0.7071, 0.7071), float2(0, 1), float2(-0.7071, 0.7071),
                    float2(-1, 0), float2(-0.7071, -0.7071), float2(0, -1), float2(0.7071, -0.7071),
                    float2(0.46, 0.19), float2(-0.19, 0.46), float2(-0.46, -0.19), float2(0.19, -0.46)
                };

                float sum = 0.0;
                float dmin = cOn ? c.a : 1e9;
                for (int k = 0; k < 12; k++)
                {
                    float4 s = G(u + dirs[k] * rr / res);
                    bool sOn = s.a > 0.0001;
                    float e = 0.0;
                    if (sOn != cOn) e = 1.0;                                        // silhouette
                    else if (sOn)
                    {
                        float3 ns = Nrm(s);
                        if (abs(abs(s.b) - cid) > 0.5) e = 1.0;                     // two parts meet
                        else
                        {
                            // a jump in depth, more than the surface's own slope explains
                            float zmin = min(c.a, s.a), nz = max(min(nc.z, ns.z), 0.1);
                            float slope = rr * length(dirs[k]) * zmin * pixM * sqrt(saturate(1.0 - nz * nz)) / nz;
                            e = smoothstep(1.0, 1.6, abs(c.a - s.a) / (slope * 2.5 + 0.012));
                            // a crease (not on faces: part number < 0)
                            if (crease > 0.001 && c.b > 0.0 && s.b > 0.0)
                                e = max(e, smoothstep(nLo, nHi, 1.0 - dot(nc, ns)));
                        }
                    }
                    sum += e;
                    if (e > 0.0 && sOn) dmin = min(dmin, s.a);
                }
                float cov = saturate(sum / 12.0 * 3.0);

                // pencil grain inside the line
                float gr = VN(uv * res / max(px, 0.5) * 0.9 + so);
                float pencil = lerp(1.0, 0.55 + 0.8 * gr, saturate(_BoilP2.w));

                float L = saturate(cov * press * thin * pencil) * _BoilColor.a;

                // a line behind a table / wall / a held prop is not drawn.
                // [occlude v2 2026-11-25, owner: "boil visible even when hands are covered by the furniture"] the margin was
                // 6 cm + 3 % of the distance (9 cm at 1 m): a hand just under a counter top, fingers behind a held box or a body
                // 10 cm behind a container kept their lines. Now 1.8 cm + 0.8 % (2.6 cm at 1 m). The characters' own depth
                // matches the line buffer to ~2 mm (same skinning, sway and through-hair offset), so they never hide themselves.
                if (_BoilP3.x > 0.5 && L > 0.0 && dmin < 1e8)
                {
                    float sd = LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams);
                    // [occlude v3 2026-11-25, multi-angle check: a hand's outline showed through the floor of a tub held 1 cm
                    // above the palm] where THIS pixel is on a character in the line buffer, compare the scene with that
                    // character's own depth here (they match to ~2 mm): anything more than 4 mm in front of it covers it.
                    // Elsewhere (the outer side of a silhouette) the margin rule as before.
                    float4 cu = G(uv);
                    // The outer half of a silhouette stroke (no character at this pixel): nothing of a character is here, so a
                    // surface nearer than the stroke's own body by more than 8 mm (+0.4 %) is in front of it (was 1.8 cm + 0.8 %:
                    // the outer half of the hand's outline still showed through a tub floor 1.5 cm above the palm).
                    if (cu.a > 0.0001) { if (sd < cu.a - (0.004 + 0.002 * cu.a)) L = 0.0; }
                    else if (sd < dmin - (0.008 + 0.004 * dmin)) L = 0.0;
                }

                if (_BoilP3.w > 2.5) return half4(sum / 12.0, thin, press, 0.0);
                if (_BoilP3.w > 1.5) return half4(L, L, L, 0.0);   // debug: the lines alone, white on black
                if (_BoilP3.w > 0.5)   // debug: what the line finder sees
                    return half4(cOn ? float3(nc.xy * 0.5 + 0.5, frac(cid * 0.137)) * 0.5 : float3(0, 0, 0), 0.0);

                return half4(_BoilColor.rgb * L, paper * (1.0 - L));
            }
            ENDHLSL
        }
    }
    Fallback Off
}
