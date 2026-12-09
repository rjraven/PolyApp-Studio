// Full-screen look pass for the URP Full Screen Pass Renderer Feature (after post-processing).
// Two parts, both a pure function of the image + _PolyTime (deterministic, export = preview):
//  - VHS tape (_PolyVHS 0..1 master; 0 = off): wobble, colour bleed, scanlines, faded tape colour, tape grain, pixelation.
//  - Look textures (_PolyFx = 1 when any is > 0; Paint studio / review renders set it to 0): CRT curve + mask, glitch bursts,
//    RGB split, ink outlines, posterize, sepia, comic halftone (CMY dots), newspaper dots, paper, light leaks, lens dirt,
//    dust & scratches. All textures are procedural (hash / value noise), no texture files.
Shader "PolyApp/VHS"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZTest Always ZWrite Off Cull Off
        Blend Off

        Pass
        {
            Name "PolyVHS"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            float _PolyVHS;       // master strength 0..1
            float _PolyVHSPixel;  // pixelation 0..1
            float _PolyTime;
            float _PolyVGrain;    // multipliers, 1 = default tape look
            float _PolyVScan;
            float _PolyVChroma;
            float _PolyVWobble;
            float _PolyVFade;
            // look textures (0 = off)
            float _PolyFx;
            float _PolyLookOn;    // 1 only while the shot camera renders (set per camera from C#; 0 = UI / other cameras)
            float _PolyFxSepia, _PolyFxDust, _PolyFxPaper, _PolyFxHalf, _PolyFxNews, _PolyFxLeak, _PolyFxDirt;
            float _PolyFxCrt, _PolyFxRgb, _PolyFxGlitch, _PolyFxPoster, _PolyFxInk;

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

            half3 Src(float2 uv) { return SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv).rgb; }
            float Luma(float3 c) { return dot(c, float3(0.2126, 0.7152, 0.0722)); }

            // one halftone screen: dot coverage (0..1) of ink amount k on a grid rotated by ang (pixel coords p, cell size cs)
            float Dot(float2 p, float ang, float cs, float k)
            {
                float s = sin(ang), c = cos(ang);
                float2 q = float2(c * p.x - s * p.y, s * p.x + c * p.y) / cs;
                float d = length(frac(q) - 0.5);
                float r = sqrt(saturate(k)) * 0.62;
                float aa = 0.9 / cs + 0.02;
                return smoothstep(r + aa, r - aa, d);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;

                float s = saturate(_PolyVHS) * _PolyLookOn;
                bool fx = _PolyFx * _PolyLookOn > 0.0001;
                if (s <= 0.0001 && !fx)
                    return SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv);

                float t = _PolyTime;
                float tt = frac(t * 0.01) * 100.0; // keep hash inputs small
                float2 res = _ScreenParams.xy;
                float px = res.y / 1080.0;          // 1 at 1080p (preview is half resolution)
                float aspect = res.x / res.y;
                float crt = fx ? _PolyFxCrt : 0.0;

                // ---- CRT: barrel curvature (outside the tube = black)
                float edge = 1.0;
                if (crt > 0.001)
                {
                    float2 c2 = uv * 2.0 - 1.0;
                    float k = 0.10 * saturate(crt);
                    c2 *= 1.0 + k * float2(c2.y * c2.y, c2.x * c2.x) * float2(1.0, 1.25);
                    c2 *= 1.0 - 0.02 * saturate(crt);
                    uv = c2 * 0.5 + 0.5;
                    float2 e = smoothstep(0.0, 0.012, uv) * smoothstep(0.0, 0.012, 1.0 - uv);
                    edge = e.x * e.y;
                }

                // ---- glitch bursts (short windows; blocks of rows jump sideways)
                float burst = 0.0;
                if (fx && _PolyFxGlitch > 0.001)
                {
                    float win = floor(tt * 6.0);
                    burst = step(PHash(float2(win, 3.7)), 0.13 * saturate(_PolyFxGlitch)) * saturate(_PolyFxGlitch * 1.5);
                    if (burst > 0.0)
                    {
                        float band = floor(uv.y * 26.0);
                        float fr = floor(tt * 24.0);
                        float on = step(PHash(float2(band + 3.1, fr)), 0.35);
                        uv.x += (PHash(float2(band, fr)) - 0.5) * 0.05 * burst * on;
                    }
                }

                // optional mild pixelation (VHS)
                float pix = saturate(_PolyVHSPixel) * step(0.0001, s);
                if (pix > 0.001)
                {
                    float2 cells = res / lerp(1.0, 4.0, pix);
                    uv = (floor(uv * cells) + 0.5) / cells;
                }

                // horizontal wobble: per-line jitter + slow wave + a tracking band rolling upwards
                float band2 = 0.0;
                if (s > 0.0001)
                {
                    float ln = floor(uv.y * 270.0);
                    float jitter = (PHash(float2(ln, floor(tt * 12.0))) - 0.5) * 0.0016;
                    float wave = sin(uv.y * 14.0 + tt * 1.7) * 0.0009;
                    float bandY = frac(tt * 0.11);
                    band2 = smoothstep(0.045, 0.0, abs(uv.y - bandY));
                    float bandNoise = (PHash(float2(ln, floor(tt * 30.0))) - 0.5) * 0.012;
                    uv.x += (jitter + wave + band2 * bandNoise) * s * _PolyVWobble;
                }

                // chroma shift (VHS bleed) + RGB split (glitch look), radial so the centre stays sharp-ish
                float shift = 0.003 * s * _PolyVChroma * (1.0 + band2 * 2.0 * saturate(_PolyVWobble));
                float2 rgbOff = float2(shift, 0.0);
                if (fx && (_PolyFxRgb > 0.001 || burst > 0.0))
                {
                    float2 dir = (uv - 0.5) * float2(aspect, 1.0);
                    float rs = 0.0022 * _PolyFxRgb * (0.6 + length(dir)) + burst * 0.007;
                    rgbOff += float2(rs, rs * 0.25);
                }
                float3 col;
                float4 mid = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv);
                col.g = mid.g;
                if (dot(rgbOff, rgbOff) > 1e-10)
                {
                    col.r = Src(uv + rgbOff).r;
                    col.b = Src(uv - rgbOff).b;
                }
                else { col.r = mid.r; col.b = mid.b; }

                if (fx)
                {
                    float2 p = uv * res;   // pixel coords
                    // ---- ink outlines (luma edges)
                    if (_PolyFxInk > 0.001)
                    {
                        float2 o = max(1.0, px * 1.2) / res;
                        float lx = Luma(Src(uv + float2(o.x, 0))) - Luma(Src(uv - float2(o.x, 0)));
                        float ly = Luma(Src(uv + float2(0, o.y))) - Luma(Src(uv - float2(0, o.y)));
                        float l0 = Luma(col) + 0.05;
                        float e = saturate((sqrt(lx * lx + ly * ly) / l0 - 0.35) * 1.6);
                        col *= 1.0 - e * saturate(_PolyFxInk) * 0.85;
                    }
                    // ---- posterize (flat cel colours), in display gamma
                    if (_PolyFxPoster > 0.001)
                    {
                        float lv = lerp(24.0, 5.0, saturate(_PolyFxPoster));
                        float3 g = pow(max(col, 0.0), 1.0 / 2.2);
                        float3 q = floor(g * lv + 0.5) / lv;
                        col = lerp(col, pow(q, 2.2), saturate(_PolyFxPoster));
                    }
                    // ---- sepia (old photo tone)
                    if (_PolyFxSepia > 0.001)
                    {
                        float l = Luma(col);
                        float3 sep = float3(1.0, 0.70, 0.42) * l * 1.35 + float3(0.012, 0.006, 0.0);
                        col = lerp(col, sep, saturate(_PolyFxSepia));
                    }
                    // ---- comic halftone: CMY dot screens at three angles on white paper
                    if (_PolyFxHalf > 0.001)
                    {
                        // Ben-Day style: highlights stay clean flat colour, the shading becomes dark dots
                        float cs = max(4.0, 9.0 * px);
                        float l = pow(saturate(Luma(col)), 1.0 / 2.2);
                        float k = smoothstep(0.22, 0.95, 1.0 - l) * 0.9;
                        float d = Dot(p, 0.785, cs, k);
                        float3 flat = col * 1.3 + 0.02;
                        float3 ht = lerp(flat, col * 0.1, d);
                        col = lerp(col, ht, saturate(_PolyFxHalf));
                    }
                    // ---- newspaper: one black dot screen on grey paper
                    if (_PolyFxNews > 0.001)
                    {
                        float cs = max(4.0, 8.0 * px);
                        float l = saturate(pow(saturate(Luma(col)), 1.0 / 2.2) * 1.15 + 0.06);
                        float d = Dot(p, 0.785, cs, 1.0 - l);
                        float3 paperC = float3(0.86, 0.84, 0.78), ink = float3(0.01, 0.01, 0.014);
                        col = lerp(col, lerp(paperC, ink, d), saturate(_PolyFxNews));
                    }
                    // ---- paper texture (fibres + mottling), multiplies like printed ink
                    if (_PolyFxPaper > 0.001)
                    {
                        float2 pp = p / max(px, 0.5);
                        float n = VN(pp / 3.0) * 0.4 + VN(pp / 12.0) * 0.3 + VN(pp * float2(0.05, 0.4) / 5.0) * 0.3;
                        float blot = VN(uv * float2(aspect, 1.0) * 4.0) * 0.6 + VN(uv * float2(aspect, 1.0) * 11.0) * 0.4;
                        float tex = 0.72 + 0.3 * n - 0.1 * blot;
                        float3 paperC = float3(1.0, 0.93, 0.8);
                        float3 pc = col * tex * paperC + 0.035 * paperC * n;
                        col = lerp(col, pc, saturate(_PolyFxPaper));
                    }
                }

                // ---- VHS tape
                if (s > 0.0001)
                {
                    float scan = 0.5 + 0.5 * sin(uv.y * res.y * 3.14159265);
                    col *= 1.0 - saturate(0.14 * s * _PolyVScan) * (1.0 - scan);
                    float luma = Luma(col);
                    float fade = saturate(s * _PolyVFade);
                    col = lerp(col, luma.xxx, 0.22 * fade);
                    col = col * (1.0 - 0.05 * fade) + 0.05 * fade * float3(0.9, 0.95, 1.0);
                    float g = PHash(input.texcoord * res + tt * 61.0) - 0.5;
                    col += g * 0.09 * s * _PolyVGrain;
                    float2 d = (input.texcoord - 0.5) * float2(1.0, 0.9);
                    col *= 1.0 - smoothstep(0.35, 0.85, length(d)) * 0.4 * s;
                }

                if (fx)
                {
                    float2 a = (input.texcoord - 0.5) * float2(aspect, 1.0);
                    // ---- light leaks: warm blobs drifting in from the edges (screen blend)
                    if (_PolyFxLeak > 0.001)
                    {
                        float2 c1 = float2(-0.55 * aspect + 0.12 * sin(t * 0.23), 0.15 + 0.3 * sin(t * 0.17));
                        float2 c2 = float2(0.6 * aspect + 0.1 * sin(t * 0.19 + 1.0), -0.3 + 0.25 * sin(t * 0.29 + 2.0));
                        float g1 = exp(-dot(a - c1, a - c1) / 0.12);
                        float g2 = exp(-dot(a - c2, a - c2) / 0.08);
                        float streak = exp(-pow((a.x + a.y * 0.4 - 0.45 * aspect - 0.15 * sin(t * 0.11)) / 0.07, 2.0)) * 0.5;
                        float pulse = 0.65 + 0.35 * sin(t * 0.47);
                        float3 leak = (float3(1.0, 0.42, 0.12) * g1 + float3(1.0, 0.18, 0.28) * g2 + float3(1.0, 0.75, 0.35) * streak) * pulse;
                        leak = saturate(leak * 0.75 * _PolyFxLeak);
                        col = 1.0 - (1.0 - col) * (1.0 - leak);
                    }
                    // ---- lens dirt: smudges + specks that light up on bright parts of the picture
                    if (_PolyFxDirt > 0.001)
                    {
                        float2 du = input.texcoord * float2(aspect, 1.0);
                        float m = smoothstep(0.55, 0.85, VN(du * 4.0 + 7.3)) * 0.7 + smoothstep(0.6, 0.9, VN(du * 11.0 + 2.1)) * 0.4;
                        float2 cell = floor(du * 14.0);
                        float h = PHash(cell + 11.0);
                        float2 cp = (cell + 0.25 + 0.5 * float2(PHash(cell + 1.7), PHash(cell + 4.1))) / 14.0;
                        float spk = (h < 0.03) ? smoothstep(0.02, 0.004, length(du - cp)) : 0.0; // a few soft blotches, not "snow"
                        float br = saturate(Luma(col) * 1.3 + 0.05);
                        col += (m + spk * 0.5) * br * 0.3 * _PolyFxDirt * float3(1.0, 0.95, 0.85);
                    }
                    // ---- dust & scratches (change 18 times a second, like a film projector)
                    if (_PolyFxDust > 0.001)
                    {
                        float fi = floor(tt * 18.0);
                        float2 du = input.texcoord * float2(aspect, 1.0) * 70.0;
                        float2 cell = floor(du);
                        float h = PHash(cell + fi * 7.31);
                        float dust = 0.0, bright = 0.0;
                        if (h < 0.006 * _PolyFxDust)
                        {
                            float2 cp = cell + 0.5 + (float2(PHash(cell + fi), PHash(cell - fi)) - 0.5) * 0.5;
                            float r = 0.12 + 0.3 * PHash(cell + fi * 1.3);
                            float dd = smoothstep(r, r * 0.4, length(du - cp));
                            if (PHash(cell * 1.7 + fi) < 0.7) dust = dd; else bright = dd;
                        }
                        // hair / fibre: a short curved dark line now and then
                        for (int i = 0; i < 2; i++)
                        {
                            float on = step(PHash(float2(fi, 9.0 + i)), 0.45 * saturate(_PolyFxDust));
                            float x0 = PHash(float2(fi, 3.0 + i));
                            float wob = 0.004 * sin(input.texcoord.y * 9.0 + fi);
                            float sc = smoothstep(0.0011 / max(px, 0.5), 0.0, abs(input.texcoord.x - x0 - wob));
                            float seg = smoothstep(0.35, 0.6, VN(float2(input.texcoord.y * 6.0, fi + i * 13.0)));
                            if (i == 0) dust = max(dust, sc * seg * on * 0.8); else bright = max(bright, sc * seg * on * 0.7);
                        }
                        col *= 1.0 - dust * 0.7 * saturate(_PolyFxDust);
                        col += bright * 0.35 * saturate(_PolyFxDust);
                    }
                    // ---- CRT: phosphor mask + scanlines + darker tube edges
                    if (crt > 0.001)
                    {
                        float c = saturate(crt);
                        float colx = fmod(floor(input.texcoord.x * res.x / max(1.0, px * 1.5)), 3.0);
                        float3 mask = colx < 0.5 ? float3(1, 0.7, 0.7) : colx < 1.5 ? float3(0.7, 1, 0.7) : float3(0.7, 0.7, 1);
                        col *= lerp(1.0, mask * 1.2, c * 0.8);
                        float sl = 0.5 + 0.5 * cos(uv.y * 300.0 * 6.2831853);
                        col *= 1.0 - 0.32 * c * (1.0 - sl);
                        col *= 1.0 + 0.18 * c;
                        float2 cv = uv * 2.0 - 1.0;
                        col *= 1.0 - smoothstep(0.5, 1.5, dot(cv * cv, cv * cv)) * 0.6 * c;
                        col *= edge;
                    }
                }

                return half4(max(col, 0.0), mid.a);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
