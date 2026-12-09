// [scenes] Shared sky function: the skybox (PolyApp/Sky) and the sea's reflections (PolyApp/Water) call PolySkyColor so the
// water always mirrors exactly the sky that is drawn. Every value is a global set by the active world (SpaceWorld / SeaWorld
// .Activate via WorldKit.SetSkyGlobals). Pure function of the view direction and _PolyT (no _Time: export = preview).
#ifndef POLY_SKY_INCLUDED
#define POLY_SKY_INCLUDED

float4 _PolySkyZenith, _PolySkyHorizon, _PolySkyGround;   // linear colours (a unused)
float4 _PolySunDir;      // xyz = direction TO the sun (world), w = disc size (cos of the angular radius, e.g. .9997)
float4 _PolySunColor;    // rgb = colour * intensity of the disc / glow
float4 _PolyMoonDir;     // xyz = direction to the sky moon, w = angular radius (radians), 0 = no moon in the sky
float4 _PolyMoonLight;   // xyz = direction the light comes FROM on the sky moon (phase), w = brightness
float _PolyStars, _PolySpace, _PolyMilky, _PolyT, _PolyHaze;
float4 _PolyClouds;      // x = cover 0..1 (0 = no clouds), y = drift speed, z = opacity
float4 _PolyCloudLit, _PolyCloudDark;   // lit edges / thick cores (linear)
TEXTURE2D(_PolyMoonTex); SAMPLER(sampler_PolyMoonTex);

float PolyHash13(float3 p)
{
    p = frac(p * 0.1031);
    p += dot(p, p.zyx + 31.32);
    return frac((p.x + p.y) * p.z);
}
float3 PolyHash33(float3 p)
{
    p = frac(p * float3(0.1031, 0.1030, 0.0973));
    p += dot(p, p.yxz + 33.33);
    return frac((p.xxy + p.yxx) * p.zyx);
}
float PolyVNoise(float3 p)
{
    float3 i = floor(p), f = frac(p); f = f * f * (3 - 2 * f);
    float a = PolyHash13(i), b = PolyHash13(i + float3(1, 0, 0)), c = PolyHash13(i + float3(0, 1, 0)), d = PolyHash13(i + float3(1, 1, 0));
    float e = PolyHash13(i + float3(0, 0, 1)), g = PolyHash13(i + float3(1, 0, 1)), h = PolyHash13(i + float3(0, 1, 1)), k = PolyHash13(i + float3(1, 1, 1));
    return lerp(lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y), lerp(lerp(e, g, f.x), lerp(h, k, f.x), f.y), f.z);
}
float PolyFbm(float3 p, int oct)
{
    float s = 0, a = .5;
    [unroll(6)] for (int i = 0; i < oct; i++) { s += a * PolyVNoise(p); p = p * 2.03 + 17.1; a *= .5; }
    return s;
}

// one layer of point stars: cells on a cube of size `scale`, one star per cell (some cells empty)
float3 PolyStarLayer(float3 d, float scale, float density, float seed)
{
    float3 p = d * scale;
    float px = max(fwidth(p.x) + fwidth(p.y) + fwidth(p.z), 1e-4) * 0.42;   // ~1 pixel, whatever the resolution
    float3 cell = floor(p);
    float3 h = PolyHash33(cell + seed);
    if (h.x > density) return 0;
    float3 sp = cell + 0.2 + 0.6 * PolyHash33(cell + seed + 7.7);
    float3 dv = p - sp; dv -= d * dot(dv, d);             // distance across the view (not along it)
    float r = max(px, 0.035);
    float k = exp(-dot(dv, dv) / (r * r));
    float mag = pow(h.y, 14.0) * 1.6 + 0.012 * h.z;          // few bright stars, many faint ones
    mag *= saturate(px / r * 1.6 + 0.35);                 // keep the energy when the point is blurred to a pixel
    float tcol = h.z;
    float3 col = lerp(float3(1.0, 0.72, 0.48), float3(0.68, 0.80, 1.0), tcol);
    col = lerp(col, 1, 0.55);
    float tw = 1.0;
    return col * k * mag * tw;
}

float3 PolyMilkyWay(float3 d)
{
    // the galactic plane: a tilted great circle
    float3 n = normalize(float3(0.35, 0.82, -0.45));
    float b = dot(d, n);
    float band = exp(-b * b / 0.018);
    float core = exp(-b * b / 0.004) * pow(saturate(dot(d, normalize(float3(-0.55, 0.15, -0.82))) * 0.5 + 0.5), 4);
    float cloud = PolyFbm(d * 7.0 + 3.1, 5);
    float dust = smoothstep(0.48, 0.70, PolyFbm(d * 11.0 + 9.4, 5)) * exp(-b * b / 0.003);
    float v = band * (0.25 + 0.95 * cloud) * (1 - dust * 0.85) + core * 0.9 * (1 - dust);
    return v * float3(0.62, 0.66, 0.82) + core * float3(0.35, 0.22, 0.10);
}

float3 PolySkyMoonDisc(float3 d, out float cover)
{
    cover = 0;
    float rad = _PolyMoonDir.w;
    // a moon whose direction is under the horizon is not in the sky: without this it showed through the sea (seen from above,
    // or wherever the sky is drawn below the horizon line)
    if (rad <= 0 || _PolyMoonDir.y <= 0.02 || d.y < -0.02) return 0;
    float3 m = normalize(_PolyMoonDir.xyz);
    float3 ex = normalize(cross(float3(0, 1, 0), m) + float3(1e-4, 0, 0));
    float3 ey = cross(m, ex);
    float2 q = float2(dot(d, ex), dot(d, ey)) / max(sin(rad), 1e-4);
    float r2 = dot(q, q);
    float px = max(fwidth(q.x), 1e-4) * 1.5;
    float3 glow = exp(-sqrt(r2) * 1.4) * 0.06 * _PolyMoonLight.w * float3(0.75, 0.82, 1.0);   // soft halo
    if (dot(d, m) <= 0 || r2 >= 1.0) return glow * step(0, dot(d, m));
    cover = saturate((1 - sqrt(r2)) / max(px, 1e-3));
    float3 nrm = q.x * ex + q.y * ey - sqrt(1 - r2) * m;        // sphere normal (facing us)
    float lit = saturate(dot(nrm, -normalize(_PolyMoonLight.xyz)) * 1.3 + 0.05);
    float2 uv = float2(0.5 + q.x * 0.25, 0.5 + q.y * 0.5);      // near side of the moon texture
    float alb = SAMPLE_TEXTURE2D_LOD(_PolyMoonTex, sampler_PolyMoonTex, uv, 0).r;
    float3 c = alb * lit * _PolyMoonLight.w * float3(1.0, 0.97, 0.92) + 0.004;
    return c * cover + glow * (1 - cover);
}

float3 PolySkyColor(float3 d, float withDiscs)
{
    d = normalize(d);
    float3 col;
    float3 sunD = normalize(_PolySunDir.xyz);
    float cs = dot(d, sunD);
    float cloudDens = 0;
    if (_PolySpace > 0.5)
    {
        col = 0;
        col += PolyMilkyWay(d) * _PolyMilky * 0.08;
        col += (PolyStarLayer(d, 140, 0.16, 0) + PolyStarLayer(d, 300, 0.07, 11) * 0.7) * _PolyStars;
        col += PolyStarLayer(d, 520, 0.18, 23) * _PolyStars * 0.35 * saturate(exp(-dot(d, normalize(float3(0.35, 0.82, -0.45))) * dot(d, normalize(float3(0.35, 0.82, -0.45))) / 0.02) * 2);
        // the sun from space: tiny white-hot disc + glare
        float disc = smoothstep(_PolySunDir.w - 0.00004, _PolySunDir.w + 0.00004, cs);
        col += withDiscs * (disc * 60.0 + pow(saturate(cs), 900) * 3.0 + pow(saturate(cs), 60) * 0.25 + pow(saturate(cs), 6) * 0.02) * _PolySunColor.rgb;
    }
    else
    {
        float h = d.y;
        float up = saturate(h);
        float3 skyc = lerp(_PolySkyHorizon.rgb, _PolySkyZenith.rgb, pow(up, 0.45));
        float3 ground = lerp(_PolySkyHorizon.rgb * 0.8, _PolySkyGround.rgb, saturate(-h * 6));
        col = h >= 0 ? skyc : ground;
        // haze glow around the sun (mie) + horizon brightening toward it
        float mie = pow(saturate(cs), 8) * 0.35 + pow(saturate(cs), 64) * 0.9;
        col += _PolySunColor.rgb * mie * 0.18 * (0.4 + 0.6 * exp(-max(h, 0) * 3));
        col += _PolySkyHorizon.rgb * exp(-abs(h) * 14) * 0.15 * _PolyHaze;
        // stars at night
        {
            // a real night sky seen through air: few stars, most of them faint, none near the horizon (no branch: the star
            // layers use screen derivatives)
            float air = saturate(h * 1.8); air *= air;
            float vis = _PolyStars * air;
            col += (PolyStarLayer(d, 170, 0.10, 0) * 0.8 + PolyStarLayer(d, 360, 0.07, 11) * 0.4) * vis;
            col += PolyMilkyWay(d) * _PolyMilky * 0.05 * vis;
        }
        // moving clouds: a flat deck seen from below, drifting and slowly changing with the script time; they hide the stars
        {
            float hc = max(h, 0.0);
            float2 cuv = d.xz / (hc + 0.14) * 0.5;
            float drift = _PolyT * _PolyClouds.y;
            cuv += float2(drift, drift * 0.35);
            float n = PolyFbm(float3(cuv, drift * 0.3), 5) * 1.25 + PolyFbm(float3(cuv * 2.9 + 5.3, drift * 0.5 + 1.7), 3) * 0.2;
            float lo = lerp(0.82, 0.3, saturate(_PolyClouds.x));
            float dens = smoothstep(lo, lo + 0.3, n) * saturate(h * 7.0) * step(0.001, _PolyClouds.x);
            float side = saturate(cs * 0.5 + 0.5); side *= side;
            float3 ccol = lerp(_PolyCloudDark.rgb, _PolyCloudLit.rgb, saturate(1.15 - dens * 0.8) * (0.7 + 0.3 * side));
            ccol += _PolySunColor.rgb * pow(saturate(cs), 12) * 0.2 * (1 - dens * 0.6);
            cloudDens = dens * saturate(_PolyClouds.z);
            col = lerp(col, ccol, cloudDens);
        }
        float disc = smoothstep(_PolySunDir.w - 0.00006, _PolySunDir.w + 0.00006, cs);
        col += withDiscs * disc * 40.0 * _PolySunColor.rgb * saturate(h * 30 + 0.5);
    }
    float cover;
    float3 moon = PolySkyMoonDisc(d, cover);
    float thru = 1 - cloudDens * 0.85;   // clouds pass in front of the moon
    col = col * (1 - cover * withDiscs * thru) + moon * withDiscs * thru;
    return col;
}

// cheap sky for reflections (water): gradient + sun haze + the moon disc, no stars / Milky Way
float3 PolySkySimple(float3 d)
{
    d = normalize(d);
    float h = saturate(d.y);
    float3 col = lerp(_PolySkyHorizon.rgb, _PolySkyZenith.rgb, pow(h, 0.45));
    float cs = dot(d, normalize(_PolySunDir.xyz));
    col += _PolySunColor.rgb * (pow(saturate(cs), 8) * 0.35 + pow(saturate(cs), 64) * 0.9) * 0.18;
    float cover;
    float3 moon = PolySkyMoonDisc(d, cover);
    return col * (1 - cover) + moon;
}
#endif
