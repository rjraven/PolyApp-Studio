// [scenes] Shared kit for the space / sea worlds and the script props: shaders, cached textures and meshes (built once per
// session, re-used by every script load), sky globals (PolySky.hlsl) and the sun globals planets are lit with.
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace PolyApp
{
    /// <summary>Values for the PolySky.hlsl globals (skybox + water reflections) and the planet light.</summary>
    public struct SkyLook
    {
        public bool space;
        public Color zenith, horizon, ground;  // linear
        public Vector3 sunDir;                  // direction TO the sun
        public float sunCos;                    // cos of the disc radius (.99995 = small)
        public Color sunColor;                  // disc / glow (HDR)
        public Vector3 moonDir; public float moonRadius; // sky moon (radians); 0 = none
        public Vector3 moonLightFrom; public float moonBright;
        public float stars, milky, haze;
        public Vector4 clouds;                  // x cover 0..1 (0 = none), y drift speed, z opacity, w unused: moving clouds in the sky (PolySky.hlsl)
        public Color cloudLit, cloudDark;       // the lit edges and the thick cores of the clouds (linear)
        public Color lightCol;                  // light on planet props
    }

    public static class WorldKit
    {
        // ---------------------------------------------------------------- shaders / materials
        static readonly Dictionary<string, Shader> shaders = new Dictionary<string, Shader>();
        public static Shader Find(string name, string fallback = "Universal Render Pipeline/Unlit")
        {
            if (shaders.TryGetValue(name, out var s) && s != null) return s;
            s = Shader.Find(name);
            if (s == null) { Debug.LogWarning("PolyApp: shader " + name + " not found, using " + fallback); s = Shader.Find(fallback); }
            shaders[name] = s;
            return s;
        }

        public static Material Lit(Color c, float smooth = 0.3f, float metal = 0f, Texture tex = null, Color? emission = null)
        {
            var m = new Material(Find("Universal Render Pipeline/Lit", "Standard"));
            m.SetColor("_BaseColor", c);
            if (tex != null) m.SetTexture("_BaseMap", tex);
            m.SetFloat("_Smoothness", smooth);
            m.SetFloat("_Metallic", metal);
            if (emission.HasValue)
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", emission.Value);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            return m;
        }

        public static GameObject Obj(Transform parent, string name, Mesh mesh, Material mat, bool shadows = true)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            r.receiveShadows = shadows;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.BlendProbesAndSkybox;
            return go;
        }

        // ---------------------------------------------------------------- textures (StreamingAssets/Worlds, made by tools/worldtex)
        static readonly Dictionary<string, Texture2D> texCache = new Dictionary<string, Texture2D>();
        public static Texture2D WorldTex(string file, bool linear)
        {
            string key = file + (linear ? "|L" : "");
            if (texCache.TryGetValue(key, out var t) && t != null) return t;
            t = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear) { name = file };
            try
            {
                var p = Path.Combine(PolyPaths.Content, "Worlds", file);
                if (File.Exists(p)) t.LoadImage(File.ReadAllBytes(p), false);
                else Debug.LogWarning("PolyApp: missing " + p);
            }
            catch (System.Exception e) { Debug.LogWarning("PolyApp: texture " + file + ": " + e.Message); }
            t.wrapModeU = TextureWrapMode.Repeat; t.wrapModeV = TextureWrapMode.Clamp;
            t.filterMode = FilterMode.Trilinear; t.anisoLevel = 4;
            t.Apply(true, true); // GPU only (no CPU copy kept)
            texCache[key] = t;
            return t;
        }

        /// <summary>Small tileable grain texture (sand, metal).</summary>
        public static Texture2D Grain(Color a, Color b, int seed, string key)
        {
            if (texCache.TryGetValue("grain|" + key, out var t) && t != null) return t;
            const int N = 256;
            t = new Texture2D(N, N, TextureFormat.RGBA32, true, false) { name = "Grain_" + key, wrapMode = TextureWrapMode.Repeat, anisoLevel = 4 };
            var px = new Color32[N * N];
            var rnd = new System.Random(seed);
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float u = x / (float)N, v = y / (float)N;
                    float n = Mathf.PerlinNoise(u * 8 + seed, v * 8) * 0.5f + Mathf.PerlinNoise(u * 32 + seed * 2, v * 32) * 0.3f;
                    // tileable: blend with the wrapped copy
                    float n2 = Mathf.PerlinNoise((u + 1) * 8 + seed, v * 8) * 0.5f + Mathf.PerlinNoise((u + 1) * 32 + seed * 2, v * 32) * 0.3f;
                    n = Mathf.Lerp(n, n2, Mathf.SmoothStep(0, 1, u)) ;
                    float g = (float)rnd.NextDouble();
                    float k = Mathf.Clamp01(n * 0.9f + (g - 0.5f) * 0.35f);
                    px[y * N + x] = Color.Lerp(a, b, k);
                }
            t.SetPixels32(px); t.Apply(true, true);
            texCache["grain|" + key] = t;
            return t;
        }

        // ---------------------------------------------------------------- meshes
        static readonly Dictionary<string, Mesh> meshCache = new Dictionary<string, Mesh>();
        static Mesh Cached(string key, System.Func<Mesh> make)
        {
            if (meshCache.TryGetValue(key, out var m) && m != null) return m;
            m = make(); m.name = key; meshCache[key] = m; return m;
        }

        /// <summary>Unit sphere (radius 1), fine enough for a planet filling the frame.</summary>
        public static Mesh Sphere(int q = 2) => Cached("sphere" + q, () => MeshKit.Sphere(1f, q >= 2 ? 128 : q == 1 ? 72 : 32, q >= 2 ? 80 : q == 1 ? 44 : 20));

        /// <summary>Lumpy rock (radius ~1): sphere pushed by noise, flat-ish facets. seed picks the shape.</summary>
        public static Mesh Rock(int seed, float lump = 0.35f, int res = 18)
        {
            return Cached("rock" + seed + "_" + lump + "_" + res, () =>
            {
                var src = MeshKit.Sphere(1f, res, Mathf.Max(6, res * 2 / 3));
                var v = src.vertices;
                float ox = seed * 3.7f, oy = seed * 1.3f;
                for (int i = 0; i < v.Length; i++)
                {
                    var d = v[i].normalized;
                    float n = Noise3(d * 1.3f + new Vector3(ox, oy, 0)) * 0.6f + Noise3(d * 3.1f + new Vector3(oy, ox, 2)) * 0.3f + Noise3(d * 7f + Vector3.one * ox) * 0.1f;
                    float s = 1 + (n - 0.5f) * 2f * lump;
                    v[i] = Vector3.Scale(d * s, new Vector3(1.05f, 0.8f + 0.06f * (seed % 4), 0.95f));
                }
                var m = new Mesh();
                m.vertices = v; m.triangles = src.triangles;
                m.RecalculateNormals(); m.RecalculateBounds();
                Object.Destroy(src);
                return m;
            });
        }

        public static float Noise3(Vector3 p)
        {
            float a = Mathf.PerlinNoise(p.x, p.y), b = Mathf.PerlinNoise(p.y + 31.7f, p.z), c = Mathf.PerlinNoise(p.z + 7.3f, p.x + 13.1f);
            return (a + b + c) / 3f;
        }

        /// <summary>Flat annulus in XZ (radius 1 = outer): uv.x 0 inner .. 1 outer, uv.y = angle 0..1.</summary>
        public static Mesh Ring(float inner, int seg = 160) => Cached("ring" + inner, () =>
        {
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var n = new List<Vector3>(); var t = new List<int>();
            const int R = 6;
            for (int i = 0; i <= seg; i++)
            {
                float a = i / (float)seg * Mathf.PI * 2;
                for (int j = 0; j <= R; j++)
                {
                    float r = Mathf.Lerp(inner, 1, j / (float)R);
                    v.Add(new Vector3(Mathf.Cos(a) * r, 0, Mathf.Sin(a) * r)); n.Add(Vector3.up); uv.Add(new Vector2(j / (float)R, i / (float)seg));
                }
            }
            for (int i = 0; i < seg; i++)
                for (int j = 0; j < R; j++)
                {
                    int a = i * (R + 1) + j, b = a + 1, c = a + R + 1, d = c + 1;
                    t.Add(a); t.Add(c); t.Add(b); t.Add(b); t.Add(c); t.Add(d);
                }
            var m = new Mesh(); m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetTriangles(t, 0); m.RecalculateBounds();
            return m;
        });

        /// <summary>Arrow along +Z from 0 to 1 (shaft radius .03, head .09 wide / .22 long), for scale-by-length.</summary>
        public static Mesh Arrow() => Cached("arrow", () =>
        {
            var shaft = MeshKit.Cylinder(0.035f, 0.78f, 18);
            var head = MeshKit.Lathe(new[] { new Vector2(0.001f, 0.22f), new Vector2(0.095f, 0f), new Vector2(0.001f, 0f) }, 22);
            var rot = Quaternion.Euler(90, 0, 0);
            var m = MeshKit.Combine(new[] { shaft, head }, new[] { Matrix4x4.TRS(Vector3.zero, rot, Vector3.one), Matrix4x4.TRS(new Vector3(0, 0, 0.78f), rot, Vector3.one) }, "arrow");
            Object.Destroy(shaft); Object.Destroy(head);
            return m;
        });

        /// <summary>Graded water grid: dense near the origin, coarse far away (x -L..L, z -L..zMax).</summary>
        public static Mesh WaterGrid(float L, float zMax, int nx, int nz) => Cached("water" + L + "_" + zMax + "_" + nx + "_" + nz, () =>
        {
            var v = new Vector3[(nx + 1) * (nz + 1)];
            for (int j = 0; j <= nz; j++)
            {
                float u = j / (float)nz;                       // 0 = far (-L) .. 1 = beach (zMax)
                float z = zMax - (zMax + L) * Mathf.Pow(1 - u, 2.2f);
                for (int i = 0; i <= nx; i++)
                {
                    float s = i / (float)nx * 2 - 1;
                    float x = Mathf.Sign(s) * Mathf.Pow(Mathf.Abs(s), 2.0f) * L;
                    v[j * (nx + 1) + i] = new Vector3(x, 0, z);
                }
            }
            var t = new int[nx * nz * 6]; int k = 0;
            for (int j = 0; j < nz; j++)
                for (int i = 0; i < nx; i++)
                {
                    int a = j * (nx + 1) + i, b = a + 1, c = a + nx + 1, d = c + 1;
                    t[k++] = a; t[k++] = c; t[k++] = b; t[k++] = b; t[k++] = c; t[k++] = d;
                }
            var m = new Mesh { indexFormat = IndexFormat.UInt32 };
            m.vertices = v; m.triangles = t;
            var nrm = new Vector3[v.Length]; for (int i = 0; i < nrm.Length; i++) nrm[i] = Vector3.up; m.normals = nrm;
            m.bounds = new Bounds(new Vector3(0, 0, (zMax - L) * 0.5f), new Vector3(2 * L + 10, 6, zMax + L + 10));
            return m;
        });

        // ---------------------------------------------------------------- globals
        static readonly int idZen = Shader.PropertyToID("_PolySkyZenith"), idHor = Shader.PropertyToID("_PolySkyHorizon"),
            idGnd = Shader.PropertyToID("_PolySkyGround"), idSun = Shader.PropertyToID("_PolySunDir"), idSunC = Shader.PropertyToID("_PolySunColor"),
            idMoon = Shader.PropertyToID("_PolyMoonDir"), idMoonL = Shader.PropertyToID("_PolyMoonLight"), idStars = Shader.PropertyToID("_PolyStars"),
            idSpace = Shader.PropertyToID("_PolySpace"), idMilky = Shader.PropertyToID("_PolyMilky"), idHaze = Shader.PropertyToID("_PolyHaze"),
            idLight = Shader.PropertyToID("_PolyLightCol"), idMoonTex = Shader.PropertyToID("_PolyMoonTex"), idT = Shader.PropertyToID("_PolyT");

        public static void SetSkyGlobals(SkyLook s)
        {
            Shader.SetGlobalVector(idZen, s.zenith); Shader.SetGlobalVector(idHor, s.horizon); Shader.SetGlobalVector(idGnd, s.ground);
            var sd = s.sunDir.normalized;
            Shader.SetGlobalVector(idSun, new Vector4(sd.x, sd.y, sd.z, s.sunCos > 0 ? s.sunCos : 0.99996f));
            Shader.SetGlobalVector(idSunC, s.sunColor);
            var md = s.moonDir.sqrMagnitude > 1e-6f ? s.moonDir.normalized : Vector3.forward;
            Shader.SetGlobalVector(idMoon, new Vector4(md.x, md.y, md.z, s.moonRadius));
            var ml = s.moonLightFrom.sqrMagnitude > 1e-6f ? s.moonLightFrom.normalized : md;
            Shader.SetGlobalVector(idMoonL, new Vector4(ml.x, ml.y, ml.z, s.moonBright));
            Shader.SetGlobalFloat(idStars, s.stars); Shader.SetGlobalFloat(idSpace, s.space ? 1 : 0); Shader.SetGlobalFloat(idMilky, s.milky);
            Shader.SetGlobalFloat(idHaze, s.haze);
            Shader.SetGlobalVector("_PolyClouds", s.clouds); Shader.SetGlobalVector("_PolyCloudLit", s.cloudLit); Shader.SetGlobalVector("_PolyCloudDark", s.cloudDark);
            Shader.SetGlobalVector(idLight, s.lightCol);
            Shader.SetGlobalTexture(idMoonTex, WorldTex("moon_albedo.jpg", false));
        }

        /// <summary>Planet light for worlds that do not set the sky globals themselves (the dorm): the brightest directional light.</summary>
        public static void LightGlobalsFrom(Component world)
        {
            Light best = null;
            if (world != null)
                foreach (var l in world.GetComponentsInChildren<Light>())
                    if (l.type == LightType.Directional && l.enabled && (best == null || l.intensity > best.intensity)) best = l;
            Vector3 dir = best != null ? -best.transform.forward : new Vector3(0.5f, 0.6f, 0.6f).normalized;
            Color c = best != null ? best.color * Mathf.Min(best.intensity, 2.5f) : Color.white;
            if (best != null && best.useColorTemperature) c *= Mathf.CorrelatedColorTemperatureToRGB(best.colorTemperature);
            Shader.SetGlobalVector(idSun, new Vector4(dir.x, dir.y, dir.z, 0.99996f));
            Shader.SetGlobalVector(idLight, c.linear);
            Shader.SetGlobalTexture(idMoonTex, WorldTex("moon_albedo.jpg", false));
        }

        public static void SetTime(float t) => Shader.SetGlobalFloat(idT, t);

        static Material skyMat;
        public static Material SkyMaterial => skyMat != null ? skyMat : (skyMat = new Material(Find("PolyApp/Sky", "Skybox/Procedural")) { name = "PolySky" });

        /// <summary>Linear colour from sRGB 0..255.</summary>
        public static Color C(float r, float g, float b, float k = 1) => new Color(r / 255f, g / 255f, b / 255f).linear * k;
    }
}
