// PolyApp flat anime (toon) character shading. OPT-IN: only materials whose glTF "extras" carry "polyappToon"
// (written by 0 - TEST FOLDER/PAINTED DOLL/generator/vroid_doll.py for VRoid models) use it. Every other
// character keeps PolyApp/CharacterSoft or URP Lit.
// - two flat tones like VRoid's MToon: the texture, or the texture x the material's own shade colour
//   (shading = N.L + shift, hard edge set by "toony"); no wrapped grey falloff, no received shadows, no rim
// - follows the scene's light colour / ambient / fog so she still sits in a night or sunset scene
// - cut-out (MASK) and see-through (BLEND) layers for the eye pieces (iris, highlight, eyeline, lash, brow)
// [anime look 2026-11-20] OPT-IN on top (_Anime = 1, set by DirectorAnime.cs from the script option "anime"; 0 = all of
// the above, unchanged): the light is the camera-side key light _PolyAnimeLight instead of the scene sun, the shade
// tone is deepened (x _AnimeShade) and reaches further (shift x _AnimeShiftK) with a harder edge, so the two tones
// actually read; plus an inverted-hull OUTLINE pass (same as PolyApp/CharacterSoft) for hair / clothes / body.
// [anime HQ] OPT-IN (_HQ = 1, set by PolyCharacter.cs for the Pinky Series dolls - profile "perform": true, or "toonHQ"):
// a Genshin / Wuthering Waves style character shader on the same materials (0 = everything above, unchanged):
//   * crisp anti-aliased cel edge on a half-lambert ramp (the model's own shade colour), a deeper second band in the core of
//     the shadow, warm saturated shadows on skin and cool ones on clothes / hair (the light colour of anime key art)
//   * the scene's real shadows on the body as a hard toon band (an arm shades the chest), never on the face (anime faces
//     are drawn clean - Genshin uses a face shadow map for the same reason)
//   * a lit-side rim light (thin, a lighter tint of the surface's own colour, blended - never added white) that separates
//     the figure from the background
//   * hair: an anisotropic "angel ring" highlight across the strands, a lighter tint of the hair colour
//   * cloth: a soft 10 % mid-tone on the lit side toward the cel edge (form on white clothes)
//   * a soft S-curve on the brightness only (contrast without bleaching the colours)
//   Pair it with the script look "flat_tone": 1 (no tone curve): the Neutral tone curve showed the picture-bright anime
//   skin and clothes ~17 % greyer (the "washed out, grey" judge note).
//   * the face: light swung toward the camera (profile "faceLight") with a wider, softer edge (no patchy nose / cheek shade)
// The shadow / depth / depth-normals passes are this shader's own: they cut the same alpha and move with the soft sway, so
// the depth the screen effects (SSAO, the look filters) read matches what is drawn (Lit's passes did not).
Shader "PolyApp/CharacterToon"
{
    Properties
    {
        _BaseMap ("Base Map", 2D) = "white" {}
        _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        _ShadeColor ("Shade Color", Color) = (0.85, 0.75, 0.8, 1)
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.5
        _Shift ("Shading Shift", Range(-1, 1)) = 0
        _Toony ("Shading Toony", Range(0, 1)) = 0.9
        _Ambient ("Ambient", Range(0, 2)) = 0.7
        _Cull ("Cull", Float) = 2
        _SrcBlend ("Src Blend", Float) = 1
        _DstBlend ("Dst Blend", Float) = 0
        _ZWrite ("ZWrite", Float) = 1
        _FaceLight ("Face lit from the camera side (0 = scene light)", Range(0, 1)) = 0
        _ThroughHair ("Drawn through hair this close in front (m, brows)", Float) = 0
        _Anime ("Anime look (0 off, 1 on)", Float) = 0
        _AnimeShade ("Anime shade tint (x shade colour)", Color) = (0.80, 0.72, 0.88, 1)
        _AnimeShiftK ("Anime: share of the shading shift kept", Range(0, 1)) = 0.35
        _Outline ("Outline width (m)", Float) = 0
        _OutlineMin ("Outline min (of picture height)", Float) = 0.0014
        _OutlineMax ("Outline max (of picture height)", Float) = 0.0036
        _OutlineColor ("Outline colour (x texture)", Color) = (0.30, 0.20, 0.26, 1)
        _HQ ("Anime HQ shading (0 classic, 1 on)", Float) = 0
        _HQFace ("HQ: face material", Float) = 0
        _HQHair ("HQ: hair material", Float) = 0
        _HQSkin ("HQ: skin material", Float) = 0
        _HQSoft ("HQ: cel edge softness", Range(0.002, 0.2)) = 0.015
        _HQDeep ("HQ: core shadow (x shade)", Range(0.5, 1)) = 0.86
        _HQDeepAt ("HQ: core shadow starts (N.L)", Range(-1, 0)) = -0.45
        _HQReceive ("HQ: scene shadows on the body", Range(0, 1)) = 0.8
        _HQRim ("HQ: rim light", Range(0, 1)) = 0.8
        _HQRimWidth ("HQ: rim width", Range(0.05, 0.6)) = 0.2
        _HQSpec ("HQ: hair highlight", Range(0, 1)) = 0.8
        _HQSpecWidth ("HQ: hair highlight width", Range(0.002, 0.15)) = 0.045
        _HQKey ("HQ: key light from the camera's upper left (0 = the scene light)", Range(0, 1)) = 0.65
        _Blush ("HQ face: blush (set by the app from the script's blush)", Range(0, 1)) = 0
        _BlushL ("HQ face: left cheek (world, w = radius)", Vector) = (0, 0, 0, 0.03)
        _BlushR ("HQ face: right cheek (world, w = radius)", Vector) = (0, 0, 0, 0.03)
        _BlushF ("HQ face: face forward (world)", Vector) = (0, 0, 1, 0)
        [HideInInspector] _SlvOn ("Sleeves: squash against the body (set by the app)", Float) = 0
        [HideInInspector] _SlvC0 ("", Vector) = (0, 0, 0, 0)
        [HideInInspector] _SlvC1 ("", Vector) = (0, 0, 0, 0)
        [HideInInspector] _SlvC2 ("", Vector) = (0, 0, 0, 0)
        [HideInInspector] _SlvC3 ("", Vector) = (0, 0, 0, 0)
        [HideInInspector] _SlvR0 ("", Vector) = (1, 0, 0, 0)
        [HideInInspector] _SlvR1 ("", Vector) = (1, 0, 0, 0)
        [HideInInspector] _SlvR2 ("", Vector) = (1, 0, 0, 0)
        [HideInInspector] _SlvR3 ("", Vector) = (1, 0, 0, 0)
        [HideInInspector] _SlvF0 ("", Vector) = (0, 0, 1, 0)
        [HideInInspector] _SlvF1 ("", Vector) = (0, 0, 1, 0)
        [HideInInspector] _SlvF2 ("", Vector) = (0, 0, 1, 0)
        [HideInInspector] _SlvF3 ("", Vector) = (0, 0, 1, 0)
        [HideInInspector] _SlvB ("", Vector) = (0, 0, 0, 0)
        // [soft sway] set per frame by SoftSway.cs (hair / skirt / ears); zero = off
        [HideInInspector] _SwayVec ("Sway offset (world m)", Vector) = (0, 0, 0, 0)
        [HideInInspector] _SwayAnchor ("Sway anchor (world)", Vector) = (0, 0, 0, 0)
        [HideInInspector] _SwayUp ("Sway up axis (world)", Vector) = (0, 1, 0, 0)
        [HideInInspector] _SwayRange ("Sway start, full, above", Vector) = (0, 0.3, 0, 0)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half4 _ShadeColor;
            half4 _AnimeShade;
            half4 _OutlineColor;
            half _Cutoff, _Shift, _Toony, _Ambient, _Cull, _SrcBlend, _DstBlend, _ZWrite;
            half _Anime, _AnimeShiftK, _FaceLight;
            float _ThroughHair;
            float _Outline, _OutlineMin, _OutlineMax;
            float4 _SwayVec, _SwayAnchor, _SwayUp, _SwayRange;
            half _HQ, _HQFace, _HQHair, _HQSkin, _HQSoft, _HQDeep, _HQDeepAt, _HQReceive, _HQRim, _HQRimWidth, _HQSpec, _HQSpecWidth, _HQKey;
            half _Blush; float4 _BlushL, _BlushR, _BlushF;
            half _SlvOn; float4 _SlvC0, _SlvC1, _SlvC2, _SlvC3, _SlvR0, _SlvR1, _SlvR2, _SlvR3, _SlvF0, _SlvF1, _SlvF2, _SlvF3, _SlvB;
        CBUFFER_END

        float4 _PolyAnimeLight;   // xyz = direction TO the anime key light (world), w = 1 when set (else the scene's main light)

        // [soft sway] follow-through without bones: a vertex moves by the group's spring lag, 0 near the bone it hangs
        // from, full at the tips (distance below the anchor along its up axis; "above" = 1 for ears that stand up)
        float3 SwayWS(float3 pw)
        {
            if (dot(_SwayVec.xyz, _SwayVec.xyz) < 1e-10) return pw;
            float h = dot(_SwayAnchor.xyz - pw, _SwayUp.xyz);
            if (_SwayRange.z > 0.5) h = -h;
            float w = smoothstep(_SwayRange.x, _SwayRange.y, h);
            return pw + _SwayVec.xyz * (w * w);
        }

        // where a vertex is drawn: soft sway, and the brows slid toward the camera ([brows over hair]) - the same in every pass
        float3 DrawnWS(float3 positionOS)
        {
            float3 pw = SwayWS(TransformObjectToWorld(positionOS));
            if (_ThroughHair > 0) pw += normalize(_WorldSpaceCameraPos - pw) * _ThroughHair;
            return pw;
        }

        // [sleeves] a wide sleeve SQUASHES against her body instead of passing into it (cloth on cloth): vertices the app marks
        // as sleeve (vertex colour alpha 1: cloth weighted to the forearm / hand) that are inside her body - four elliptical
        // bands of her measured cross-section (centre, right, forward, half-height; side / front / back radius), set every
        // frame by PolyCharacter.HQSleeves - are moved out to its surface. The same in every pass (shadow / depth match).
        // Judge round 6: clearing Pinky's 8 cm bell sleeves by swinging his arms out read as an A-pose.
        void SlvRow(float3 pw, float4 C, float4 R, float4 F, float rb, inout float3 best)
        {
            if (R.w <= 0.0) return;
            float3 l = pw - C.xyz; float3 U = cross(F.xyz, R.xyz);
            float wy = 1.0 - smoothstep(C.w * 0.5, C.w * 1.5, abs(dot(l, U)));
            if (wy <= 0.0) return;
            float x = dot(l, R.xyz), z = dot(l, F.xyz), rz = z >= 0.0 ? F.w : rb;
            float e = (x * x) / (R.w * R.w) + (z * z) / max(rz * rz, 1e-6);
            if (e >= 1.0) return;
            float3 push = (R.xyz * x + F.xyz * z) * ((rsqrt(max(e, 1e-4)) - 1.0) * wy);
            if (dot(push, push) > dot(best, best)) best = push;
        }
        float3 SleeveWS(float3 pw, half a)
        {
            if (_SlvOn < 0.5 || a < 0.5) return pw;
            float3 best = 0;
            SlvRow(pw, _SlvC0, _SlvR0, _SlvF0, _SlvB.x, best);
            SlvRow(pw, _SlvC1, _SlvR1, _SlvF1, _SlvB.y, best);
            SlvRow(pw, _SlvC2, _SlvR2, _SlvF2, _SlvB.z, best);
            SlvRow(pw, _SlvC3, _SlvR3, _SlvF3, _SlvB.w, best);
            return pw + best;
        }

        half CutAlpha(float2 uv)
        {
            half a = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv).a * _BaseColor.a;
            #if defined(_ALPHATEST_ON)
            clip(a - _Cutoff);
            #endif
            return a;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull [_Cull]
            Blend [_SrcBlend] [_DstBlend], One OneMinusSrcAlpha
            ZWrite [_ZWrite]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _FORWARD_PLUS _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog
            #pragma shader_feature_local_fragment _ALPHATEST_ON

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; float4 color : COLOR; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float fogFactor : TEXCOORD3;
            };

            Varyings vert(Attributes i)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(i.positionOS.xyz);
                o.positionWS = SleeveWS(SwayWS(p.positionWS), i.color.a);
                // [brows over hair] _ThroughHair > 0 (brows, profile "browsOverHair"): slid toward the camera along its own
                // view ray (same spot on screen, nearer in depth), so a fringe lying that close in front no longer hides it
                if (_ThroughHair > 0) o.positionWS += normalize(_WorldSpaceCameraPos - o.positionWS) * _ThroughHair;
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(i.normalOS);
                o.uv = TRANSFORM_TEX(i.uv, _BaseMap);
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i, bool frontFace : SV_IsFrontFace) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv) * _BaseColor;
                #if defined(_ALPHATEST_ON)
                clip(tex.a - _Cutoff);
                #endif
                half3 N = normalize(i.normalWS);

                InputData inputData = (InputData)0;
                inputData.positionWS = i.positionWS;
                inputData.normalWS = N;
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(i.positionWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);

                Light mainLight = GetMainLight();
                half3 flat;
                if (_HQ > 0.5h)
                {
                    // [anime HQ] see the header
                    float3 V = inputData.viewDirectionWS;
                    // the KEY light: anime lights every shot for itself - from the camera's upper left (the anime look's key, or
                    // computed here from the camera), blended with the scene's sun so outdoor / sunset light still has its say
                    float3 L = mainLight.direction;
                    {
                        float3 cf = -UNITY_MATRIX_V[2].xyz; cf.y = 0;
                        cf = dot(cf, cf) > 1e-4 ? normalize(cf) : float3(0, 0, 1);
                        float3 cr = cross(float3(0, 1, 0), cf);
                        float3 key = (_Anime > 0.5h && _PolyAnimeLight.w > 0.5) ? normalize(_PolyAnimeLight.xyz) : normalize(-cf * 0.38 - cr * 0.8 + float3(0, 0.55, 0));
                        // [overhead key 2026-11-25] a scene light straight above (a room's ceiling / night key) puts the cel edge
                        // right across the chest: every small fold of a sweater flips between the two tones (owner: "inconsistent
                        // shadows on his shirt"). The more overhead the scene light, the more the camera-side anime key decides.
                        half overhead = smoothstep(0.8h, 0.97h, (half)abs(L.y));
                        L = normalize(lerp(L, key, lerp(_HQKey, 0.95h, overhead)));
                    }
                    half3 Nf = frontFace ? N : -N;                                  // double-sided cloth / hair: the side that is seen
                    float3 Ls = normalize(lerp(L, V, _FaceLight));                  // the face: light swung toward the camera
                    half ndl = dot(Nf, Ls);
                    half hl = ndl * 0.5h + 0.5h;                                    // half lambert
                    half edge = 0.5h - _Shift * 0.5h;                               // the model's own shading shift (edge at N.L = -shift)
                    // (cloth 2026-11-25: 3x softer - a raised arm tilts the skinned sweater normals on the chest and a hard edge
                    // cut that into a dark diamond; skin and hair keep the crisp edge)
                    half soft = _HQSoft * (_HQFace > 0.5h ? 2.5h : (_HQSkin < 0.5h && _HQHair < 0.5h ? 3.0h : 1.0h));
                    half lit = smoothstep(edge - soft, edge + soft, hl);
                    // NEAR shadows as a hard toon band: what shades her within ~35 cm toward the light (an arm over the chest,
                    // the head on the neck, the other person close by). A shadow cast from further away (the room's ceiling and
                    // walls: indoors the sun's shadow covers everyone) is left out - tested by moving the point 35 cm toward
                    // the light: still in shadow there = a far occluder. Sampled 1.2 cm out along the normal (no acne); never
                    // on the face.
                    #if defined(_MAIN_LIGHT_SHADOWS) || defined(_MAIN_LIGHT_SHADOWS_CASCADE)
                    {
                        float3 ps = i.positionWS + Nf * 0.012;
                        half sa = MainLightRealtimeShadow(TransformWorldToShadowCoord(ps));
                        half sf = MainLightRealtimeShadow(TransformWorldToShadowCoord(ps + mainLight.direction * 0.35));
                        half nearShadow = (1.0h - smoothstep(0.3h, 0.7h, sa)) * smoothstep(0.3h, 0.7h, sf);
                        // [shadow facing 2026-11-25] a surface turned edge-on to the shadow light (the chest under the overhead night
                        // key of a room) only catches its own shadow-map acne: blocky streaks down a white sweater (owner: "weird
                        // shadow"). The band fades out there and stays on surfaces that face the light (an arm over the shoulder).
                        nearShadow *= smoothstep(0.5h, 0.8h, dot(Nf, mainLight.direction));
                        // and none at all from a light straight overhead (the head's blob on the chest from a room's ceiling key)
                        nearShadow *= 1.0h - smoothstep(0.8h, 0.97h, (half)abs(mainLight.direction.y));
                        lit *= 1.0h - nearShadow * _HQReceive * (1.0h - _HQFace) * (_HQSkin > 0.5h ? 0.4h : 1.0h);
                    }
                    #endif
                    // shadow colour: the model's shade x a warm (skin) / cool (cloth, hair) tint, a little more saturated, and a
                    // deeper core band where the surface turns fully away
                    // (skin: VRoid's skin shade is already pink - a deeper red tint + saturation made a hair shadow on her forearm
                    // read as a bruise; skin keeps a light warm peach, cloth / hair get the cool, more saturated shade)
                    // (judge round 5: VRoid's salmon skin shade still read as a wound on her throat under the chin: skin now takes
                    // its shade HUE from its own texture - the shade colour only sets how dark - with a light peach lean)
                    half3 tint = _HQSkin > 0.5h ? half3(1.0h, 0.95h, 0.93h) : half3(0.74h, 0.71h, 0.92h);
                    half3 sh = tex.rgb * _ShadeColor.rgb * tint;
                    if (_HQSkin > 0.5h)
                    {
                        half lt = max(dot(tex.rgb, half3(0.2126h, 0.7152h, 0.0722h)), 0.001h);
                        half3 peach = tex.rgb * (dot(sh, half3(0.2126h, 0.7152h, 0.0722h)) / lt) * half3(1.0h, 0.9h, 0.88h);
                        sh = lerp(sh, peach, 0.65h);
                    }
                    half shl = dot(sh, half3(0.2126h, 0.7152h, 0.0722h));
                    sh = max(0.0h, lerp(shl.xxx, sh, _HQSkin > 0.5h ? 0.9h : 1.22h));
                    sh *= lerp(_HQDeep, 1.0h, saturate(smoothstep(_HQDeepAt - 0.06h, _HQDeepAt + 0.06h, ndl) + _HQFace));
                    // the lit tone a little richer on cloth / hair (judge round 5: "grey, washed out next to Uma Musume")
                    half3 litC = tex.rgb;
                    if (_HQSkin < 0.5h && _HQFace < 0.5h) { half ll = dot(litC, half3(0.2126h, 0.7152h, 0.0722h)); litC = max(0.0h, lerp(ll.xxx, litC, 1.08h)); litC = min(litC, 0.86h); }   // (a white sweater was blown out)
                    // cloth: a soft mid-tone on the lit side toward the cel edge (judge round 10: the white top read as one flat blob
                    // with no form); 10 % at the edge, none where the cloth faces the light
                    if (_HQSkin < 0.5h && _HQFace < 0.5h && _HQHair < 0.5h) litC *= lerp(0.9h, 1.0h, smoothstep(edge + 0.04h, edge + 0.42h, hl));
                    flat = lerp(sh, litC, lit);
                    // [blush] the VRoid 3D face had no blush layer at all (the script's blush only reached flat picture faces): a soft
                    // pink oval on each cheek, measured in the face's own plane round two points the app sets from her head every frame
                    if (_HQFace > 0.5h && _Blush > 0.001h)
                    {
                        float3 bf = _BlushF.xyz;
                        float3 dl = i.positionWS - _BlushL.xyz, dr = i.positionWS - _BlushR.xyz;
                        float zl = dot(dl, bf), zr = dot(dr, bf);
                        float rl = length(dl - bf * zl), rr = length(dr - bf * zr);
                        float rn = rl < rr ? rl : rr, zn = rl < rr ? zl : zr;
                        half bw = (1.0h - smoothstep(0.25h, 1.0h, (half)(rn / max(_BlushL.w, 1e-4)))) * (1.0h - smoothstep(0.025h, 0.045h, (half)abs(zn)));
                        flat = lerp(flat, flat * half3(1.0h, 0.56h, 0.62h), saturate(bw * _Blush * 0.9h));
                    }
                    // rim light on the lit side (thin, the light's colour), a faint one on the shadow side
                    half ndv = saturate(dot(Nf, V));
                    half rim = smoothstep(1.0h - _HQRimWidth, 1.0h - _HQRimWidth + 0.03h, 1.0h - ndv);
                    half side = lerp(0.2h, 1.0h, saturate(dot(Nf, L) * 0.5h + 0.5h));
                    half3 lc = mainLight.color / max(max(mainLight.color.r, max(mainLight.color.g, mainLight.color.b)), 0.001h);
                    // (judge round 10: an added white rim turned black hair silver / chrome: the rim is now a lighter tint of the
                    // surface's own colour, blended toward and never past it - dark hair gets a faint lighter edge, not a white one)
                    half rimK = rim * side * _HQRim * (_HQFace > 0.5h ? 0.4h : (_HQHair > 0.5h ? 0.45h : 0.7h));
                    half3 rimC = min(tex.rgb * 1.3h + 0.1h, 1.0h) * lc;
                    flat = lerp(flat, max(flat, rimC), saturate(rimK));
                    // hair: the angel ring - an anisotropic highlight across the strands (strands run down the head)
                    if (_HQHair > 0.5h)
                    {
                        float3 T = float3(0, 1, 0) - Nf * dot(Nf, float3(0, 1, 0));
                        T = dot(T, T) > 1e-6 ? normalize(T) : float3(0, 1, 0);
                        float3 H = normalize(L + V);
                        half th = dot(T, H);
                        half kk = sqrt(saturate(1.0h - th * th));
                        half band = smoothstep(1.0h - _HQSpecWidth, 1.0h - _HQSpecWidth * 0.35h, kk) * saturate(dot(Nf, V) * 2.0h);
                        band *= lerp(1.0h, smoothstep(0.05h, 0.35h, dot(tex.rgb, half3(0.33h, 0.33h, 0.33h)) + 0.15h), 0.15h);   // a RING across the head, only a little broken by the strands (judge: "streaky")
                        // the ring is a lighter tint of the hair colour (black hair: a blue-grey ring), blended - not added white
                        half3 ringC = min(tex.rgb * 1.9h + 0.16h, 1.0h) * lc;
                        flat = lerp(flat, max(flat, ringC), saturate(band * lit * _HQSpec));
                    }
                }
                else if (_Anime > 0.5h)
                {
                    // [anime look] camera-side key light, deeper shade, harder edge
                    float3 L = _PolyAnimeLight.w > 0.5 ? normalize(_PolyAnimeLight.xyz) : mainLight.direction;
                    half3 Nf = frontFace ? N : -N;   // double-sided cloth / hair: shade the side that is seen
                    half toony = max(_Toony, 0.97h);
                    half lit = saturate((dot(Nf, L) + _Shift * _AnimeShiftK + 1.0h - toony) / max(2.0h * (1.0h - toony), 0.001h));
                    flat = lerp(tex.rgb * _ShadeColor.rgb * _AnimeShade.rgb, tex.rgb, lit);
                }
                else
                {
                    // MToon: shading = N.L + shift, cut to a hard edge by "toony"
                    // [face light] _FaceLight > 0 (face skin / mouth, profile "faceLight"): the light swings toward the camera, as in VRoid Studio
                    float3 Lf = normalize(lerp(mainLight.direction, inputData.viewDirectionWS, _FaceLight));
                    half lit = saturate((dot(N, Lf) + _Shift + 1.0h - _Toony) / max(2.0h * (1.0h - _Toony), 0.001h));
                    flat = lerp(tex.rgb * _ShadeColor.rgb, tex.rgb, lit);
                }

                // how bright the scene is (no direction: the two tones stay flat)
                half3 env = mainLight.color * mainLight.distanceAttenuation;
                #if defined(_ADDITIONAL_LIGHTS)
                uint lightCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(lightCount)
                    Light l = GetAdditionalLight(lightIndex, i.positionWS, half4(1, 1, 1, 1));
                    env += l.color * l.distanceAttenuation * 0.6h;
                LIGHT_LOOP_END
                #endif
                env += (SampleSH(half3(0, 1, 0)) + SampleSH(half3(0, -1, 0))) * 0.5h * _Ambient;

                // the model keeps its own colours: the scene only dims it (never brighter than the picture itself) and tints it a little
                half lum = max(dot(env, half3(0.2126h, 0.7152h, 0.0722h)), 0.001h);
                // (x 1.25: an overcast day scene measures ~0.83 here and showed the skin 17 % greyer than in VRoid Studio)
                half3 col = flat * min(lum * 1.25h, 1.0h) * lerp(half3(1, 1, 1), env / lum, 0.1h);
                // [anime HQ] a little more contrast (a soft S-curve, 30 %): judge rounds 5-7 "pale, low contrast next to Uma Musume"
                // (on the brightness only, so the colours keep their saturation: per channel it bleached the peach skin)
                if (_HQ > 0.5h) { half l0 = max(dot(col, half3(0.2126h, 0.7152h, 0.0722h)), 0.001h); half ls = saturate(l0); col *= lerp(l0, ls * ls * (3.0h - 2.0h * ls), 0.3h) / l0; }
                col = MixFog(col, i.fogFactor);
                return half4(col, tex.a);
            }
            ENDHLSL
        }

        // [anime look] inverted-hull outline. Nothing drawn unless _Anime = 1 and _Outline > 0; DirectorAnime.cs also
        // switches the whole pass off on materials that do not use it (ink shells, face, see-through eye layers).
        Pass
        {
            Name "Outline"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Cull Front
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma shader_feature_local_fragment _ALPHATEST_ON

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; float4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float fogFactor : TEXCOORD1; };

            Varyings vert(Attributes i)
            {
                Varyings o;
                o.uv = TRANSFORM_TEX(i.uv, _BaseMap);
                if (_Anime < 0.5h || _Outline <= 0)
                {
                    o.positionCS = float4(2, 2, 2, 1); o.fogFactor = 0;   // every corner on one point outside the picture = nothing drawn
                    return o;
                }
                float3 pw = SleeveWS(SwayWS(TransformObjectToWorld(i.positionOS.xyz)), i.color.a);
                float3 nw = normalize(TransformObjectToWorldNormal(i.normalOS));
                float d = max(0.05, length(_WorldSpaceCameraPos - pw));
                float vh = d * 2.0 / max(abs(UNITY_MATRIX_P[1][1]), 0.01);   // height of the picture (m) at this distance
                float w = clamp(_Outline, _OutlineMin * vh, _OutlineMax * vh);
                pw += nw * w;
                o.positionCS = TransformWorldToHClip(pw);
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv) * _BaseColor;
                #if defined(_ALPHATEST_ON)
                clip(tex.a - _Cutoff);
                #endif
                return half4(MixFog(tex.rgb * _OutlineColor.rgb, i.fogFactor), 1);
            }
            ENDHLSL
        }

        // this shader's own shadow / depth / depth-normals passes: the same alpha cut, sway and brow shift as the colour pass
        // (Lit's passes read this material's buffer with Lit's layout and ignored the sway: the depth the screen effects use
        // could differ from what is drawn)
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0 Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            float3 _LightDirection;
            float3 _LightPosition;
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; float4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };

            Varyings vert(Attributes i)
            {
                Varyings o;
                float3 pw = SleeveWS(SwayWS(TransformObjectToWorld(i.positionOS.xyz)), i.color.a);
                float3 nw = TransformObjectToWorldNormal(i.normalOS);
                #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                float3 ld = normalize(_LightPosition - pw);
                #else
                float3 ld = _LightDirection;
                #endif
                float4 pc = TransformWorldToHClip(ApplyShadowBias(pw, nw, ld));
                #if UNITY_REVERSED_Z
                pc.z = min(pc.z, UNITY_NEAR_CLIP_VALUE);
                #else
                pc.z = max(pc.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                o.positionCS = pc;
                o.uv = TRANSFORM_TEX(i.uv, _BaseMap);
                return o;
            }
            half4 frag(Varyings i) : SV_Target { CutAlpha(i.uv); return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask R Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature_local_fragment _ALPHATEST_ON

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings vert(Attributes i)
            {
                Varyings o;
                o.positionCS = TransformWorldToHClip(SleeveWS(DrawnWS(i.positionOS.xyz), i.color.a));
                o.uv = TRANSFORM_TEX(i.uv, _BaseMap);
                return o;
            }
            half4 frag(Varyings i) : SV_Target { CutAlpha(i.uv); return i.positionCS.z; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; float4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 normalWS : TEXCOORD1; };
            Varyings vert(Attributes i)
            {
                Varyings o;
                o.positionCS = TransformWorldToHClip(SleeveWS(DrawnWS(i.positionOS.xyz), i.color.a));
                o.normalWS = TransformObjectToWorldNormal(i.normalOS);
                o.uv = TRANSFORM_TEX(i.uv, _BaseMap);
                return o;
            }
            half4 frag(Varyings i, bool frontFace : SV_IsFrontFace) : SV_Target
            {
                CutAlpha(i.uv);
                float3 n = normalize(i.normalWS); n = frontFace ? n : -n;
                #if defined(_GBUFFER_NORMALS_OCT)
                float2 oct = saturate(PackNormalOctQuadEncode(n) * 0.5 + 0.5);
                return half4(PackFloat2To888(oct), 0.0);
                #else
                return half4(n, 0.0);
                #endif
            }
            ENDHLSL
        }
    }
    Fallback Off
}
