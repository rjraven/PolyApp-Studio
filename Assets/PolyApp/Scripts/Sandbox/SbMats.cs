// [sandbox] Materials of the sandbox builder. A material is named by its kind, optionally with a tint:
//   "stone"   "plaster#d9c9a8"   {"mat": "planks", "tint": "#7a5a3a", "tile": 1.4, "bump": 1.2, "seed": 2}
// Kinds: SbTex.Kinds (plaster timber wood planks stone cobble thatch shingles dirt grass rock bark iron cloth rope glass).
// Meshes made by the builder carry their UVs in METRES; the material's tile (metres per repeat) scales them.
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public static class SbMats
    {
        static readonly Dictionary<string, Material> cache = new Dictionary<string, Material>();
        static readonly Dictionary<string, string> alias = new Dictionary<string, string>
        {
            { "wall", "plaster" }, { "daub", "plaster" }, { "lime", "plaster" }, { "stone_wall", "stone" }, { "rubble", "stone" }, { "masonry", "stone" },
            { "cobblestone", "cobble" }, { "cobbles", "cobble" }, { "oak", "timber" }, { "beam", "timber" }, { "beams", "timber" },
            { "boards", "planks" }, { "plank", "planks" }, { "straw", "thatch" }, { "hay", "thatch" }, { "reed", "thatch" }, { "shakes", "shingles" },
            { "shingle", "shingles" }, { "earth", "dirt" }, { "mud", "dirt" }, { "soil", "dirt" }, { "path", "dirt" }, { "metal", "iron" }, { "steel", "iron" },
            { "canvas", "cloth" }, { "fabric", "cloth" }, { "linen", "cloth" }, { "cliff", "rock" }, { "log", "bark" },
            { "bricks", "brick" }, { "grey_brick", "brick" }, { "tiles", "roof_tile" }, { "tile", "roof_tile" }, { "roof_tiles", "roof_tile" }, { "flagstone", "paving" }, { "slabs", "paving" },
            { "street_stone", "paving" }, { "red_lacquer", "lacquer" }, { "lacquered", "lacquer" }, { "gilt", "gold" }, { "brass", "gold" }, { "lantern_paper", "paper" },
        };
        public static readonly List<string> Unknown = new List<string>();

        public static string Kind(string k)
        {
            k = (k ?? "plaster").Trim().ToLowerInvariant();
            if (alias.TryGetValue(k, out var a)) k = a;
            if (!SbTex.Has(k)) { if (!Unknown.Contains(k)) Unknown.Add(k); k = "plaster"; }
            return k;
        }
        public static Color Hex(string hex, Color def)
        {
            if (string.IsNullOrEmpty(hex)) return def;
            var v = SbTex.C(hex); return new Color(v.x, v.y, v.z, 1);
        }

        /// <summary>Material from a blueprint value (string or object).</summary>
        public static Material Get(object spec, string fallback = "plaster")
        {
            string kind = fallback, tint = null; float tile = 0, bump = 1, smooth = 1; int seed = 0; Color emis = Color.black;
            if (spec is string s)
            {
                int h = s.IndexOf('#'); if (h >= 0) { tint = s.Substring(h); s = s.Substring(0, h); }
                if (s.Length > 0) kind = s;
            }
            else if (spec is Dictionary<string, object> o)
            {
                kind = o.S("mat", o.S("kind", fallback)); tint = o.S("tint", o.S("color", null)); tile = o.F("tile", 0); bump = o.F("bump", 1); smooth = o.F("smooth", 1); seed = o.I("seed", 0);
                if (o.Has("glow")) emis = Hex(o.S("glow", null), Color.black) * o.F("glow_k", 1.5f);
            }
            // kinds that are pale in the texture take a colour of their own when none is given
            string kk = Kind(kind); Color def = kk == "lacquer" ? new Color(.5f, .1f, .08f) : kk == "paper" ? new Color(.95f, .9f, .78f) : Color.white;
            return Lit(kind, Hex(tint, def), tile, bump, smooth, seed, emis);
        }

        public static Material Lit(string kind, Color tint, float tile = 0, float bump = 1, float smooth = 1, int seed = 0, Color emission = default, bool twoSided = false)
        {
            kind = Kind(kind);
            string key = kind + "|" + ColorUtility.ToHtmlStringRGB(tint) + "|" + tile.ToString("0.##") + "|" + bump.ToString("0.##") + "|" + smooth.ToString("0.##") + "|" + seed + "|" + ColorUtility.ToHtmlStringRGB(emission) + emission.maxColorComponent.ToString("0.##") + (twoSided ? "|2" : "");
            if (cache.TryGetValue(key, out var m) && m != null) return m;
            var set = SbTex.Get(kind, seed);
            m = new Material(WorldKit.Find("PolySandbox/Lit", "Universal Render Pipeline/Lit")) { name = "Sb_" + kind };
            m.SetTexture("_BaseMap", set.albedo); if (set.normal != null) m.SetTexture("_BumpMap", set.normal);
            float tl = tile > 0 ? tile : set.tile;
            m.SetTextureScale("_BaseMap", new Vector2(1f / tl, 1f / tl));
            m.SetColor("_BaseColor", tint); m.SetFloat("_BumpScale", bump); m.SetFloat("_Smoothness", smooth);
            m.SetFloat("_Metallic", kind == "iron" ? .75f : kind == "gold" ? .9f : 0f);
            m.SetFloat("_Macro", kind == "glass" || kind == "iron" || kind == "rope" || kind == "gold" ? 0f : kind == "plaster" || kind == "cloth" || kind == "lacquer" || kind == "paper" ? .2f : .35f);
            m.SetColor("_EmissionColor", emission);
            m.SetFloat("_Cull", twoSided ? 0f : 2f);
            cache[key] = m;
            return m;
        }

        /// <summary>Window glass: dark and glossy by day, glowing warm at night.</summary>
        public static Material Window(bool lit, float k = 1f)
        {
            return Lit("glass", lit ? new Color(.95f, .8f, .5f) : new Color(.16f, .19f, .2f), 0, 1, 1, 0, lit ? new Color(1f, .62f, .25f) * (1.6f * k) : Color.black);
        }

        public static Material Foliage(string cards, Color tint, float wind, float trans, float ground, float cutoff = .4f, int seed = 0)
        {
            string key = "fol|" + cards + "|" + ColorUtility.ToHtmlStringRGB(tint) + "|" + wind.ToString("0.###") + "|" + trans.ToString("0.##") + "|" + ground.ToString("0.#") + "|" + cutoff.ToString("0.##") + "|" + seed;
            if (cache.TryGetValue(key, out var m) && m != null) return m;
            var set = SbTex.Get(cards, seed);
            m = new Material(WorldKit.Find("PolySandbox/Foliage", "Universal Render Pipeline/Unlit")) { name = "Sb_" + cards };
            m.SetTexture("_BaseMap", set.albedo); m.SetColor("_BaseColor", tint);
            m.SetFloat("_Wind", wind); m.SetFloat("_Trans", trans); m.SetFloat("_Ground", ground); m.SetFloat("_Cutoff", cutoff);
            m.renderQueue = 2450;
            cache[key] = m;
            return m;
        }

        /// <summary>The land: layers = 4 kinds (base, path, steep, paved), tints = 4 colours.</summary>
        public static Material Terrain(string[] layers, Color[] tints, int seed = 0)
        {
            string key = "ter|" + string.Join(",", layers) + "|" + seed; foreach (var c in tints) key += ColorUtility.ToHtmlStringRGB(c);
            if (cache.TryGetValue(key, out var m) && m != null) return m;
            m = new Material(WorldKit.Find("PolySandbox/Terrain", "Universal Render Pipeline/Lit")) { name = "Sb_terrain" };
            var tile = new Vector4(3, 3, 4, 2.4f);
            for (int i = 0; i < 4; i++)
            {
                var set = SbTex.Get(Kind(layers[i]), seed);
                m.SetTexture("_Tex" + i, set.albedo); m.SetTexture("_Nrm" + i, set.normal); m.SetColor("_Tint" + i, tints[i]);
                tile[i] = set.tile;
            }
            m.SetVector("_Tile", tile); m.SetVector("_Bump", new Vector4(1f, 1f, 1.2f, 1.1f));
            cache[key] = m;
            return m;
        }
    }
}
