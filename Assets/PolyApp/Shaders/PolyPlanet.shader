// [props] Planets / moons / rocks / the sun. Equirectangular maps sampled from the object-space direction (no UV seams: the
// derivatives come from whichever longitude branch is continuous). Lit by the global sun (_PolySunDir, _PolyLightCol) that the
// active world sets, so a moon prop is lit the same way in space, at the sea or in the dorm.
// _Kind: 0 = moon / rock (albedo + normal map), 1 = Earth (day map + aux: clouds, city lights, ocean mask), 2 = sun (emissive).
Shader "PolyApp/Planet"
{
    Properties
    {
        _MainTex ("Albedo / day", 2D) = "white" {}
        _AuxTex ("Earth aux (clouds, lights, ocean)", 2D) = "black" {}
        _NormTex ("Normal (tangent: east, north, up)", 2D) = "bump" {}
        _Kind ("Kind", Float) = 0
        _Tint ("Tint", Color) = (1,1,1,1)
        _Bump ("Bump", Float) = 1
        _CloudShift ("Cloud shift (u)", Float) = 0
        _NightLights ("Night lights", Float) = 2.2
        _Atmo ("Atmosphere", Float) = 1
        _Emission ("Emission", Float) = 8
        _Ambient ("Ambient", Float) = 0.012
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
        float4 _MainTex_ST; float4 _Tint; float _Kind, _Bump, _CloudShift, _NightLights, _Atmo, _Emission, _Ambient;
        CBUFFER_END
        ENDHLSL
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "PolySky.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            TEXTURE2D(_AuxTex); SAMPLER(sampler_AuxTex);
            TEXTURE2D(_NormTex); SAMPLER(sampler_NormTex);
            float4 _PolyLightCol;   // rgb = sun light on planets (global)
            struct A { float4 pos : POSITION; float3 nrm : NORMAL; };
            struct V { float4 pos : SV_POSITION; float3 obj : TEXCOORD0; float3 onrm : TEXCOORD1; float3 wpos : TEXCOORD2; };
            V vert(A i)
            {
                V o; o.pos = TransformObjectToHClip(i.pos.xyz); o.obj = i.pos.xyz; o.onrm = i.nrm; o.wpos = TransformObjectToWorld(i.pos.xyz); return o;
            }
            float4 SampleEq(TEXTURE2D_PARAM(tex, smp), float2 uv, float2 dx, float2 dy) { return SAMPLE_TEXTURE2D_GRAD(tex, smp, uv, dx, dy); }
            half4 frag(V i) : SV_Target
            {
                float3 n = normalize(i.obj);
                float2 uv = float2(atan2(-n.x, n.z) * (0.5 / PI) + 0.5, asin(clamp(n.y, -1, 1)) / PI + 0.5);
                float2 uv2 = float2(frac(uv.x + 0.5), uv.y);
                float2 dx = ddx(uv), dy = ddy(uv), dx2 = ddx(uv2), dy2 = ddy(uv2);
                if (abs(dx.x) + abs(dy.x) > abs(dx2.x) + abs(dy2.x)) { dx = dx2; dy = dy2; }
                float3 east = normalize(float3(-n.z, 0, n.x) + float3(0, 0, 1e-5));
                float3 north = cross(east, n);
                float3 baseN = normalize(i.onrm);
                float3 Vd = normalize(GetCameraPositionWS() - i.wpos);
                float3 L = normalize(_PolySunDir.xyz);
                float3 lc = _PolyLightCol.rgb;

                if (_Kind > 1.5) // sun
                {
                    float3 Nw = normalize(TransformObjectToWorldNormal(baseN));
                    float mu = saturate(dot(Nw, Vd));
                    float gran = PolyFbm(n * 40 + _PolyT * 0.05, 3);
                    float3 c = _Tint.rgb * _Emission * (0.55 + 0.45 * pow(mu, 0.5)) * (0.9 + 0.25 * gran);
                    return half4(c, 1);
                }
                if (_Kind > 0.5) // earth
                {
                    float3 Nw = normalize(TransformObjectToWorldNormal(baseN));
                    float3 day = SampleEq(TEXTURE2D_ARGS(_MainTex, sampler_MainTex), uv, dx, dy).rgb * _Tint.rgb;
                    float4 aux = SampleEq(TEXTURE2D_ARGS(_AuxTex, sampler_AuxTex), uv, dx, dy);
                    float cloud = SampleEq(TEXTURE2D_ARGS(_AuxTex, sampler_AuxTex), float2(uv.x + _CloudShift, uv.y), dx, dy).r;
                    cloud = saturate((cloud - 0.32) * 1.7) * 0.85;
                    float ocean = aux.b;
                    float ndl = dot(Nw, L);
                    float nv = saturate(dot(Nw, Vd));
                    float lit = saturate(ndl);
                    float soft = saturate(ndl * 1.15 + 0.06);                     // atmosphere wraps the light a little
                    float3 H = normalize(L + Vd);
                    float spec = (pow(saturate(dot(Nw, H)), 600) * 1.2 + pow(saturate(dot(Nw, H)), 60) * 0.04) * ocean * (1 - cloud) * saturate(ndl * 5);
                    float3 surf = day * soft * lc + spec * lc;
                    float3 cl = (0.92 + 0.08 * nv) * soft * lc;
                    // cloud shadow on the ground: darker where the cloud sits a little toward the sun
                    float3 col = lerp(surf * (1 - 0.35 * cloud), cl, saturate(cloud * 1.05));
                    float night = smoothstep(0.08, -0.18, ndl);
                    col += aux.g * (1 - cloud * 0.85) * night * float3(1.0, 0.62, 0.30) * _NightLights;
                    // atmosphere: blue limb on the day side, haze over the disc, warm band along the terminator
                    float f = pow(1 - nv, 3);
                    float3 atmo = float3(0.28, 0.52, 1.0);
                    col = lerp(col, atmo * soft * lc * 0.9, f * 0.55 * _Atmo);
                    col += atmo * f * saturate(ndl * 1.4 + 0.3) * 0.65 * lc * _Atmo;
                    col += float3(1.0, 0.42, 0.18) * exp(-ndl * ndl / 0.012) * (0.15 + f) * 0.25 * lc * _Atmo;
                    col += day * _Ambient;
                    return half4(col, 1);
                }
                // moon / rock
                float3 alb = SampleEq(TEXTURE2D_ARGS(_MainTex, sampler_MainTex), uv, dx, dy).rgb * _Tint.rgb;
                float3 tn = SampleEq(TEXTURE2D_ARGS(_NormTex, sampler_NormTex), uv, dx, dy).xyz * 2 - 1;
                tn.xy *= _Bump;
                // tangent frame around the mesh normal (asteroids are bumpy meshes)
                float3 e2 = normalize(east - baseN * dot(east, baseN));
                float3 n2 = cross(e2, baseN);
                float3 No = normalize(e2 * tn.x + n2 * tn.y + baseN * max(tn.z, 0.05));
                float3 Nw = normalize(TransformObjectToWorldNormal(No));
                float3 Gw = normalize(TransformObjectToWorldNormal(baseN));
                float ndl = saturate(dot(Nw, L));
                float ndv = saturate(dot(Nw, Vd));
                float ls = ndl / (ndl + ndv + 0.05) * 1.6;          // Lommel-Seeliger: the full moon looks flat-bright
                float diff = lerp(ndl, ls, 0.45) * saturate(dot(Gw, L) * 6 + 0.6);
                float3 col = alb * diff * lc + alb * _Ambient;
                return half4(col, 1);
            }
            ENDHLSL
        }
        Pass
        {
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 vert(float4 p : POSITION) : SV_POSITION { return TransformObjectToHClip(p.xyz); }
            half frag() : SV_Target { return 0; }
            ENDHLSL
        }
        Pass
        {
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            struct A { float4 pos : POSITION; float3 nrm : NORMAL; };
            struct V { float4 pos : SV_POSITION; float3 n : TEXCOORD0; };
            V vert(A i) { V o; o.pos = TransformObjectToHClip(i.pos.xyz); o.n = TransformObjectToWorldNormal(i.nrm); return o; }
            half4 frag(V i) : SV_Target { return half4(normalize(i.n), 0); }
            ENDHLSL
        }
    }
}
