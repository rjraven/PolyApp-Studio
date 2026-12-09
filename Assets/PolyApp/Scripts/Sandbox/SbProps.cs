// [sandbox] Ready-made props built from the same kit (so they share the materials and the look): well, barrel, crate, cart,
// fence, lantern_post, bench, table, haystack, gravestone, stall, log_pile, rock, sign, campfire - and "glb" to bring in a
// model made elsewhere. {"type": "barrel", "at": [x, z], "yaw": 20}; "at" is on the ground, "y" lifts it.
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public static class SbProps
    {
        public static readonly string[] Types = { "well", "barrel", "crate", "cart", "fence", "lantern_post", "bench", "table", "haystack", "gravestone", "stall", "log_pile", "rock", "sign", "campfire", "glb" };

        static Material Mt(Dictionary<string, object> d, string key, string fallback) => SbMats.Get(d.Get(key), fallback);

        public static void Prop(SbCtx cx, Dictionary<string, object> d, int index)
        {
            string type = d.S("type", "barrel").ToLowerInvariant().Replace(' ', '_');
            if (type == "fence" || type == "wall_low") { Fence(cx, d, index); return; }
            Vector2 at = SbBuild.V2(d.Get("at"), Vector2.zero); float yaw = d.F("yaw", cx.R(0, 360)), scale = d.F("scale", 1);
            float y0 = cx.GroundY(at.x, at.y) + d.F("y", 0);
            string id = cx.Unique(d.S("id", d.S("name", type + index)).ToLowerInvariant().Replace(' ', '_'));
            var root = cx.Node("PROP_" + id, null, new Vector3(at.x, y0, at.y), yaw, true); root.localScale = Vector3.one * scale;   // PROP_<id>: movable / holdable by its id
            var k = new SbBuild.Kit(cx, root, id); int seed = cx.seed * 13 + index * 71;
            Material timber = SbMats.Get("timber"), planks = SbMats.Get("planks"), stone = SbMats.Get("stone"), iron = SbMats.Get("iron"), wood = SbMats.Get("wood");
            Vector3 W(Vector3 local) => root.TransformPoint(local);
            Vector3 OnGround(Vector3 local) { var p = W(local); p.y = cx.GroundY(p.x, p.z); return p; }
            float faceYaw = yaw;
            switch (type)
            {
                case "well":
                    {
                        var st = k.M(Mt(d, "mat", "stone"));
                        float ro = 1.0f, ri = .72f, h = .85f; int n = 22;
                        // the ring as wedge blocks: outside, top, inside
                        for (int i = 0; i < n; i++)
                        {
                            float a0 = i / (float)n * Mathf.PI * 2, a1 = (i + 1) / (float)n * Mathf.PI * 2;
                            Vector3 d0 = new Vector3(Mathf.Cos(a0), 0, Mathf.Sin(a0)), d1 = new Vector3(Mathf.Cos(a1), 0, Mathf.Sin(a1)), dm = (d0 + d1).normalized;
                            float u0 = a0 * ro, u1 = a1 * ro;
                            st.Quad(d0 * ro - Vector3.up * .5f, d0 * ro + Vector3.up * h, d1 * ro + Vector3.up * h, d1 * ro - Vector3.up * .5f, new Vector2(u0, -.5f), new Vector2(u0, h), new Vector2(u1, h), new Vector2(u1, -.5f), dm);
                            st.Quad(d0 * ri + Vector3.up * h, d0 * ro + Vector3.up * h, d1 * ro + Vector3.up * h, d1 * ri + Vector3.up * h, new Vector2(u0, 0), new Vector2(u0, ro - ri), new Vector2(u1, ro - ri), new Vector2(u1, 0), Vector3.up);
                            st.Quad(d0 * ri - Vector3.up * 1.5f, d0 * ri + Vector3.up * h, d1 * ri + Vector3.up * h, d1 * ri - Vector3.up * 1.5f, new Vector2(u0, -1.5f), new Vector2(u0, h), new Vector2(u1, h), new Vector2(u1, -1.5f), -dm);
                        }
                        var water = k.M(SbMats.Lit("glass", new Color(.05f, .07f, .08f)), "Glass_water");
                        water.Quad(new Vector3(-ri, -.4f, -ri), new Vector3(-ri, -.4f, ri), new Vector3(ri, -.4f, ri), new Vector3(ri, -.4f, -ri), Vector2.zero, Vector2.up, Vector2.one, Vector2.right, Vector3.up);
                        var tm = k.M(timber, "Frame");
                        for (int s = -1; s <= 1; s += 2) tm.Sweep(new[] { new Vector3(s * 1.08f, -.3f, 0), new Vector3(s * 1.08f, 2.35f, 0) }, .16f, .16f, Vector3.forward);
                        tm.Sweep(new[] { new Vector3(-1.3f, 2.3f, 0), new Vector3(1.3f, 2.3f, 0) }, .14f, .16f, Vector3.up);
                        for (int s = -1; s <= 1; s += 2) for (int q = -1; q <= 1; q += 2) tm.Sweep(new[] { new Vector3(s * 1.08f, 1.75f, 0), new Vector3(s * 1.08f, 2.3f, q * .6f) }, .09f, .09f, Vector3.right);
                        SbBuild.GableRoof(k, d.Get("roof") ?? "shingles", -1.25f, 1.25f, -.75f, .75f, 2.36f, 40, .25f, .2f, false, seed, timber);
                        // windlass, rope, bucket
                        var wd = k.M(wood);
                        wd.Tube(new[] { new Vector3(-1.0f, 1.45f, 0), new Vector3(1.0f, 1.45f, 0) }, new[] { .075f, .075f }, 10, true, 1, true);
                        var im = k.M(iron, "Latch_iron");
                        im.Sweep(new[] { new Vector3(1.0f, 1.45f, 0), new Vector3(1.32f, 1.45f, 0), new Vector3(1.32f, 1.2f, 0), new Vector3(1.5f, 1.2f, 0) }, .025f, .025f, Vector3.forward);
                        var rp = k.M(SbMats.Get("rope"), "rope", true);
                        rp.Tube(new[] { new Vector3(.1f, 1.45f, .075f), new Vector3(.12f, 1.0f, .08f), new Vector3(.12f, .95f, .08f) }, new[] { .014f, .014f, .014f }, 6, false, 1, true);
                        for (int i = 0; i < 5; i++) rp.Tube(new[] { new Vector3(-.2f + i * .035f, 1.45f + .08f, 0), new Vector3(-.2f + i * .035f, 1.45f, .08f), new Vector3(-.2f + i * .035f, 1.45f - .08f, 0), new Vector3(-.2f + i * .035f, 1.45f, -.08f), new Vector3(-.2f + i * .035f, 1.45f + .08f, 0) }, new[] { .014f }, 5, false, 1, true);
                        var pk = k.M(planks);
                        pk.Tube(new[] { new Vector3(.12f, .62f, .08f), new Vector3(.12f, .95f, .08f) }, new[] { .13f, .16f }, 12, true, 1, true);
                        im.Tube(new[] { new Vector3(.12f, .7f, .08f), new Vector3(.12f, .73f, .08f) }, new[] { .139f, .142f }, 12, false, 1, true);
                        cx.BlockCircle(W(Vector3.zero), 1.15f * scale);
                        cx.Mark(id, OnGround(new Vector3(0, 0, 2.2f)), yaw + 180);
                        break;
                    }
                case "barrel":
                    {
                        var pk = k.M(Mt(d, "mat", "planks")); float h = d.F("h", .95f), r = d.F("r", .3f);
                        var pts = new List<Vector3>(); var rr = new List<float>();
                        for (int i = 0; i <= 6; i++) { float t = i / 6f; pts.Add(new Vector3(0, h * t, 0)); rr.Add(r * (.86f + .14f * Mathf.Sin(t * Mathf.PI))); }
                        pk.Tube(pts, rr, 16, true, 1, true, 1.6f);
                        var im = k.M(iron, "Latch_iron");
                        foreach (float t in new[] { .12f, .36f, .64f, .88f }) { float rb = r * (.86f + .14f * Mathf.Sin(t * Mathf.PI)) + .006f; im.Tube(new[] { new Vector3(0, h * t - .02f, 0), new Vector3(0, h * t + .02f, 0) }, new[] { rb, rb }, 16, false, 1, true); }
                        cx.solids.Add((at, r * scale + .1f));
                        break;
                    }
                case "crate":
                    {
                        float s = d.F("size", .7f); var pk = k.M(Mt(d, "mat", "planks"));
                        pk.Box(new Vector3(0, s * .5f, 0), new Vector3(s, s, s), 0, false);
                        var tm = k.M(wood);
                        for (int i = 0; i < 4; i++)
                        {
                            float x = (i % 2 == 0 ? -1 : 1) * (s * .5f - .04f), z = (i < 2 ? -1 : 1) * (s * .5f + .012f);
                            tm.Box(new Vector3(x, s * .5f, z), new Vector3(.08f, s + .02f, .025f), 0, false);
                            tm.Box(new Vector3(z, s * .5f, x), new Vector3(.025f, s + .02f, .08f), 0, false);
                        }
                        cx.solids.Add((at, s * scale * .75f));
                        break;
                    }
                case "cart":
                    {
                        var pk = k.M(planks); var tm = k.M(wood); var im = k.M(iron, "Latch_iron");
                        pk.Box(new Vector3(0, .82f, 0), new Vector3(1.15f, .07f, 2.3f), 0, false);
                        for (int s = -1; s <= 1; s += 2) { pk.uvOff = new Vector2(s, .3f); pk.Box(new Vector3(s * .56f, 1.05f, 0), new Vector3(.045f, .42f, 2.3f), 0, false); }
                        pk.Box(new Vector3(0, 1.05f, -1.13f), new Vector3(1.15f, .42f, .045f), 0, false); pk.uvOff = Vector2.zero;
                        for (int s = -1; s <= 1; s += 2)
                        {
                            // wheel: rim, hub, spokes
                            Vector3 c = new Vector3(s * .72f, .6f, -.15f);
                            var ring = new List<Vector3>(); var rr = new List<float>();
                            for (int i = 0; i <= 20; i++) { float a = i / 20f * Mathf.PI * 2; ring.Add(c + new Vector3(0, Mathf.Cos(a), Mathf.Sin(a)) * .56f); rr.Add(.045f); }
                            tm.Tube(ring, rr, 6, false, 1, true);
                            tm.Tube(new[] { c - Vector3.right * .09f, c + Vector3.right * .09f }, new[] { .09f, .09f }, 10, true, 1, true);
                            for (int i = 0; i < 8; i++) { float a = i / 8f * Mathf.PI * 2; tm.Sweep(new[] { c, c + new Vector3(0, Mathf.Cos(a), Mathf.Sin(a)) * .54f }, .04f, .05f, Vector3.right); }
                        }
                        im.Tube(new[] { new Vector3(-.75f, .6f, -.15f), new Vector3(.75f, .6f, -.15f) }, new[] { .03f, .03f }, 8, true, 1, true);
                        for (int s = -1; s <= 1; s += 2) tm.Sweep(new[] { new Vector3(s * .42f, .78f, 1.1f), new Vector3(s * .42f, .7f, 2.2f), new Vector3(s * .42f, .16f, 3.1f) }, .07f, .07f, Vector3.up);
                        tm.Sweep(new[] { new Vector3(-.3f, .78f, .9f), new Vector3(-.3f, .02f, .95f) }, .07f, .07f, Vector3.forward);
                        cx.Blocker(W(new Vector3(0, 0, -1.2f)), W(new Vector3(0, 0, 1.2f)), 1.5f * scale);
                        cx.solids.Add((at, 1.6f * scale));
                        break;
                    }
                case "lantern_post": case "lantern": case "lamp_post":
                    {
                        var tm = k.M(timber, "Frame"); float h = d.F("h", 3.1f);
                        tm.Sweep(new[] { new Vector3(0, -.5f, 0), new Vector3(0, h, 0) }, .15f, .15f, Vector3.forward);
                        tm.Sweep(new[] { new Vector3(0, h - .12f, 0), new Vector3(0, h - .12f, .7f) }, .09f, .09f, Vector3.up);
                        tm.Sweep(new[] { new Vector3(0, h - .7f, 0), new Vector3(0, h - .16f, .5f) }, .07f, .07f, Vector3.right);
                        SbBuild.Lantern(k, id, new Vector3(0, h - .2f, .62f), Vector3.forward, iron, root);
                        cx.solids.Add((at, .3f));
                        break;
                    }
                case "bench":
                    {
                        var pk = k.M(planks); float L = d.F("w", 1.7f);
                        pk.Box(new Vector3(0, .46f, 0), new Vector3(L, .06f, .36f), 0, false);
                        var tm = k.M(wood);
                        for (int s = -1; s <= 1; s += 2) { tm.Box(new Vector3(s * (L * .5f - .18f), .21f, 0), new Vector3(.07f, .44f, .32f), 0, false); }
                        tm.Sweep(new[] { new Vector3(-L * .5f + .2f, .2f, 0), new Vector3(L * .5f - .2f, .2f, 0) }, .06f, .08f, Vector3.up);
                        if (d.B("back", false)) { pk.Box(new Vector3(0, .82f, -.19f), new Vector3(L, .22f, .04f), 0, false); for (int s = -1; s <= 1; s += 2) tm.Box(new Vector3(s * (L * .5f - .18f), .7f, -.17f), new Vector3(.06f, .5f, .06f), 0, false); }
                        cx.Seat(id, W(Vector3.zero), yaw, .56f);
                        if (L > 1.4f) { cx.Seat(id + "_l", W(new Vector3(-L * .27f, 0, 0)), yaw, .56f); cx.Seat(id + "_r", W(new Vector3(L * .27f, 0, 0)), yaw, .56f); }
                        cx.solids.Add((at, L * .5f));
                        break;
                    }
                case "table":
                    {
                        var pk = k.M(planks); float L = d.F("w", 1.6f), dp = d.F("d", .8f), h = d.F("h", .78f);
                        pk.Box(new Vector3(0, h - .03f, 0), new Vector3(L, .06f, dp), 0, false);
                        var tm = k.M(wood);
                        for (int i = 0; i < 4; i++) tm.Box(new Vector3((i % 2 == 0 ? -1 : 1) * (L * .5f - .1f), (h - .06f) * .5f, (i < 2 ? -1 : 1) * (dp * .5f - .1f)), new Vector3(.08f, h - .06f, .08f), 0, false);
                        cx.surfacesTop[id] = W(new Vector3(0, h, 0));
                        cx.solids.Add((at, L * .55f));
                        break;
                    }
                case "haystack": case "hay":
                    {
                        var th = k.M(Mt(d, "mat", "thatch")); float r = d.F("r", 1.3f), h = d.F("h", 2.1f);
                        var pts = new List<Vector3>(); var rr = new List<float>();
                        float[] hy = { -.2f, .25f, .6f, .85f, .97f, 1f }, hr = { 1f, 1.06f, .9f, .55f, .22f, .02f };
                        for (int i = 0; i < hy.Length; i++) { pts.Add(new Vector3(0, hy[i] * h, 0)); rr.Add(hr[i] * r); }
                        th.Tube(pts, rr, 18, false, Mathf.Max(1, Mathf.Round(2 * Mathf.PI * r / 2.2f)), false, 2.2f);
                        cx.BlockCircle(W(Vector3.zero), r * scale);
                        break;
                    }
                case "gravestone": case "grave":
                    {
                        var st = k.M(Mt(d, "mat", "stone")); float h = d.F("h", .95f); var tilt = Quaternion.Euler(cx.R(-7, 7), 0, cx.R(-6, 6));
                        if (d.S("kind", (index % 3 == 0) ? "cross" : "slab") == "cross")
                        {
                            st.Box(tilt * new Vector3(0, h * .5f - .2f, 0), new Vector3(.16f, h + .4f, .13f), tilt, true);
                            st.Box(tilt * new Vector3(0, h * .68f, 0), new Vector3(.62f, .15f, .12f), tilt, true);
                        }
                        else
                        {
                            st.Box(tilt * new Vector3(0, h * .5f - .25f, 0), new Vector3(.56f, h + .5f, .14f), tilt, true);
                            st.Tube(new[] { tilt * new Vector3(0, h, -.07f), tilt * new Vector3(0, h, .07f) }, new[] { .28f, .28f }, 14, true, 1, false);
                        }
                        st.ShadeByHeight(0, .35f, new Color32(140, 160, 120, 210));
                        cx.solids.Add((at, .45f));
                        break;
                    }
                case "stall": case "market_stall":
                    {
                        var tm = k.M(wood); var pk = k.M(planks); float L = d.F("w", 2.6f), dp = 1.5f;
                        for (int i = 0; i < 4; i++)
                        {
                            float x = (i % 2 == 0 ? -1 : 1) * L * .5f, z = (i < 2 ? -1 : 1) * dp * .5f, h = i < 2 ? 2.45f : 2.05f;
                            tm.Sweep(new[] { new Vector3(x, -.3f, z), new Vector3(x, h, z) }, .09f, .09f, Vector3.forward);
                        }
                        pk.Box(new Vector3(0, .9f, .25f), new Vector3(L + .1f, .05f, .9f), 0, false);
                        tm.Sweep(new[] { new Vector3(-L * .5f, .84f, .65f), new Vector3(L * .5f, .84f, .65f) }, .06f, .08f, Vector3.up);
                        var cloth = SbMats.Lit("cloth", SbMats.Hex(d.S("tint", index % 2 == 0 ? "#9c3b2e" : "#c9b88a"), Color.white), 0, 1, 1, 0, default, true);
                        k.M(cloth, "cloth", true).Sheet(new Vector3(-L * .5f - .15f, 2.5f, -dp * .5f - .1f), new Vector3(L * .5f + .15f, 2.5f, -dp * .5f - .1f), new Vector3(L * .5f + .15f, 2.0f, dp * .5f + .35f), new Vector3(-L * .5f - .15f, 2.0f, dp * .5f + .35f), d.F("sag", .22f), 10);
                        cx.Blocker(W(new Vector3(-L * .5f, 0, .25f)), W(new Vector3(L * .5f, 0, .25f)), 1.0f);
                        cx.Mark(id, OnGround(new Vector3(0, 0, 1.9f)), yaw + 180);
                        cx.Mark(id + "_keeper", OnGround(new Vector3(0, 0, -.55f)), yaw);
                        cx.solids.Add((at, L * .6f));
                        break;
                    }
                case "log_pile": case "logs":
                    {
                        var bk = k.M(SbMats.Get("bark")); float L = d.F("w", 1.3f), r = .13f; int row = 4, n = 0;
                        for (int j = 0; j < row; j++)
                            for (int i = 0; i < row - j; i++)
                            {
                                float z = (i - (row - j - 1) * .5f) * r * 2.05f, y = r + j * r * 1.78f, jit = (SbNoise.H(n++, 3, seed) - .5f) * .12f;
                                bk.Tube(new[] { new Vector3(-L * .5f + jit, y, z), new Vector3(L * .5f + jit, y, z) }, new[] { r * (.9f + SbNoise.H(n, 5, seed) * .2f) }, 9, true, 1, false);
                            }
                        cx.solids.Add((at, L * .6f));
                        break;
                    }
                case "rock": case "boulder":
                    {
                        float r = d.F("r", .7f);
                        Rock(k.M(Mt(d, "mat", "rock")), Vector3.up * r * .25f, r, seed);
                        if (r > .5f) cx.BlockCircle(W(Vector3.zero), r * .8f * scale); else cx.solids.Add((at, r));
                        break;
                    }
                case "sign":
                    {
                        var tm = k.M(timber, "Frame"); var pk = k.M(planks);
                        tm.Sweep(new[] { new Vector3(0, -.4f, 0), new Vector3(0, 2.7f, 0) }, .13f, .13f, Vector3.forward);
                        tm.Sweep(new[] { new Vector3(0, 2.5f, 0), new Vector3(1.0f, 2.5f, 0) }, .09f, .09f, Vector3.up);
                        pk.Box(new Vector3(.58f, 2.0f, 0), new Vector3(.7f, .5f, .04f), 0, false);
                        var im = k.M(iron, "Latch_iron");
                        for (int s = -1; s <= 1; s += 2) im.Sweep(new[] { new Vector3(.58f + s * .25f, 2.46f, 0), new Vector3(.58f + s * .25f, 2.25f, 0) }, .012f, .012f, Vector3.forward);
                        cx.solids.Add((at, .3f));
                        break;
                    }
                case "campfire": case "fire":
                    {
                        var rk = k.M(SbMats.Get("rock"));
                        for (int i = 0; i < 9; i++) { float a = i / 9f * Mathf.PI * 2; Rock(rk, new Vector3(Mathf.Cos(a) * .55f, .05f, Mathf.Sin(a) * .55f), .14f + SbNoise.H(i, 1, seed) * .07f, seed + i); }
                        var bk = k.M(SbMats.Get("bark"));
                        for (int i = 0; i < 4; i++) { float a = i * 1.7f; bk.Tube(new[] { new Vector3(Mathf.Cos(a) * .4f, .06f, Mathf.Sin(a) * .4f), new Vector3(-Mathf.Cos(a) * .15f, .28f, -Mathf.Sin(a) * .15f) }, new[] { .06f, .05f }, 7, true, 1, false); }
                        bool lit = d.B("lit", cx.night);
                        if (lit)
                        {
                            var em = k.M(SbMats.Lit("rock", new Color(1f, .45f, .12f), 0, 1, 1, 0, new Color(1f, .38f, .08f) * 3f), "Glass_embers");
                            Rock(em, new Vector3(0, .06f, 0), .2f, seed + 99);
                            cx.Lamp(id, root, new Vector3(0, .6f, 0), new Color(1f, .5f, .2f), 12000, 14, .55f, true);
                        }
                        cx.BlockCircle(W(Vector3.zero), .7f);
                        cx.Mark(id, OnGround(new Vector3(0, 0, 1.6f)), yaw + 180);
                        break;
                    }
                case "glb": case "model": case "import":
                    {
                        string file = d.S("file", null);
                        if (string.IsNullOrEmpty(file)) { cx.Warn("glb prop needs \"file\" (a .glb in StreamingAssets/Worlds)"); break; }
                        string path = System.IO.Path.IsPathRooted(file) ? file : System.IO.Path.Combine(PolyPaths.Content, "Worlds", file);
                        if (!System.IO.File.Exists(path)) { cx.Warn("glb prop: file not found: " + path); break; }
                        try
                        {
                            var gm = GlbLoader.LoadWorld(path, root, "Glb_" + id);
                            foreach (var r in gm.renderers) if (r != null) cx.renderers.Add(r);
                            cx.solids.Add((at, d.F("radius", 1f)));
                            // [baked light] "<model>.lm.png" beside the glb (rgb = lamp light / 4, a = sky light, square-root coded; made
                            // in Blender): every opaque piece that has a second uv set is drawn with PolyApp/BakedLit.
                            // "baked": false = off; "lamp_scale" / "sky_scale" / "sun_scale" tune it without a new bake.
                            string lmPath = System.IO.Path.ChangeExtension(path, ".lm.png");
                            var bsh = Shader.Find("PolyApp/BakedLit");
                            if (d.B("baked", true) && bsh != null && System.IO.File.Exists(lmPath))
                            {
                                var lmTex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true) { name = "SbLightmap", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                                if (lmTex.LoadImage(System.IO.File.ReadAllBytes(lmPath), true))
                                {
                                    var made = new Dictionary<Material, Material>(); int nb = 0;
                                    float lampK = d.F("lamp_scale", 1f), skyK = d.F("sky_scale", 1f), sunK = d.F("sun_scale", 1f);
                                    foreach (var r in gm.renderers)
                                    {
                                        var mf = r != null ? r.GetComponent<MeshFilter>() : null;
                                        if (mf == null || mf.sharedMesh == null || !mf.sharedMesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord1)) continue;
                                        var mats = r.sharedMaterials; bool changed = false;
                                        for (int i = 0; i < mats.Length; i++)
                                        {
                                            var m0 = mats[i]; if (m0 == null || !m0.HasProperty("_BaseMap")) continue;
                                            if (m0.HasProperty("_Surface") && m0.GetFloat("_Surface") > .5f) continue;   // glass stays as it is
                                            if (!made.TryGetValue(m0, out var m1))
                                            {
                                                m1 = new Material(bsh) { name = m0.name + "_baked" };
                                                m1.SetTexture("_BaseMap", m0.GetTexture("_BaseMap")); m1.SetTextureScale("_BaseMap", m0.GetTextureScale("_BaseMap")); m1.SetTextureOffset("_BaseMap", m0.GetTextureOffset("_BaseMap"));
                                                m1.SetColor("_BaseColor", m0.HasProperty("_BaseColor") ? m0.GetColor("_BaseColor") : Color.white);
                                                if (m0.HasProperty("_EmissionColor") && m0.GetColor("_EmissionColor").maxColorComponent > .01f) m1.SetColor("_EmissionColor", m0.GetColor("_EmissionColor"));
                                                m1.SetTexture("_LightMap", lmTex); m1.SetFloat("_LampScale", lampK); m1.SetFloat("_SkyScale", skyK); m1.SetFloat("_SunScale", sunK); m1.SetFloat("_Fill", d.F("fill", .06f));
                                                made[m0] = m1;
                                            }
                                            mats[i] = m1; changed = true;
                                        }
                                        if (changed) { r.sharedMaterials = mats; nb++; }
                                    }
                                    Debug.Log("[PolyApp] [sandbox] baked light on " + nb + " pieces of " + file + " (" + lmTex.width + " px)");
                                }
                            }
                        }
                        catch (System.Exception e) { cx.Warn("glb prop " + file + ": " + e.Message); }
                        break;
                    }
                default:
                    cx.Warn("unknown prop type \"" + type + "\" (props: " + string.Join(" ", Types) + ")");
                    break;
            }
            k.Flush();
            cx.built.Add(new Dictionary<string, object> { { "type", type }, { "id", id }, { "at", new List<object> { (double)at.x, (double)at.y } } });
        }

        /// <summary>A lumpy rock (radius r) sitting at c. Flat-ish underside, UVs in metres.</summary>
        public static void Rock(SbMesh mb, Vector3 c, float r, int seed)
        {
            int nl = 14, nt = 9; int baseI = mb.Count;
            for (int j = 0; j <= nt; j++)
                for (int i = 0; i <= nl; i++)
                {
                    float lon = i / (float)nl, lat = j / (float)nt; float a = lon * Mathf.PI * 2, b = (lat - .5f) * Mathf.PI;
                    Vector3 dir = new Vector3(Mathf.Cos(a) * Mathf.Cos(b), Mathf.Sin(b), Mathf.Sin(a) * Mathf.Cos(b));
                    float n = SbNoise.Fbm(lon * 4, lat * 3, 4, 0, seed, 3) * .7f + SbNoise.Fbm(lon * 9, lat * 7, 9, 0, seed + 5, 2) * .3f;
                    float pole = Mathf.Cos(b); n = Mathf.Lerp(.5f, n, pole);   // the poles stay closed
                    float s = r * (.72f + n * .6f);
                    Vector3 p = new Vector3(dir.x * s * 1.1f, Mathf.Max(dir.y * s * .78f, -r * .3f), dir.z * s * .95f);
                    mb.Add(c + p, dir, new Vector2(lon * 2 * Mathf.PI * r, lat * Mathf.PI * r));
                }
            int row = nl + 1;
            for (int j = 0; j < nt; j++)
                for (int i = 0; i < nl; i++)
                {
                    int q = baseI + j * row + i;
                    mb.tri.Add(q); mb.tri.Add(q + row); mb.tri.Add(q + 1); mb.tri.Add(q + 1); mb.tri.Add(q + row); mb.tri.Add(q + row + 1);
                }
            mb.recalcNormals = true;
        }

        /// <summary>{"type": "fence", "points": [[x, z], ...], "kind": "post_rail" | "stone" | "picket", "h": 1.1, "closed": false}.
        /// Follows the ground from point to point.</summary>
        public static void Fence(SbCtx cx, Dictionary<string, object> d, int index)
        {
            var pl = d.L("points"); if (pl == null || pl.Count < 2) { cx.Warn("fence needs \"points\": [[x, z], [x, z], ...]"); return; }
            string kind = d.S("kind", d.S("type", "fence") == "wall_low" ? "stone" : "post_rail").ToLowerInvariant(); float h = d.F("h", kind == "stone" ? .95f : 1.15f);
            string id = cx.Unique(d.S("id", "fence" + index)); int seed = cx.seed * 7 + index * 53;
            var pts = new List<Vector2>(); foreach (var o in pl) pts.Add(SbBuild.V2(o, Vector2.zero));
            if (d.B("closed", false)) pts.Add(pts[0]);
            var root = cx.Node("Fence_" + id, null, Vector3.zero, 0, false); var k = new SbBuild.Kit(cx, root, id);
            Vector3 G(Vector2 p) => new Vector3(p.x, cx.GroundY(p.x, p.y), p.y);
            for (int s = 0; s < pts.Count - 1; s++)
            {
                Vector2 a = pts[s], b = pts[s + 1]; float L = (b - a).magnitude; if (L < .2f) continue;
                if (kind == "stone" || kind == "wall")
                {
                    var st = k.M(SbMats.Get(d.Get("mat"), "stone")); int n = Mathf.Max(1, Mathf.CeilToInt(L / 1.6f));
                    float run = s * 3.3f;
                    for (int i = 0; i < n; i++)
                    {
                        // a length of wall whose top follows the ground (no steps), a little uneven
                        Vector3 p0 = G(Vector2.Lerp(a, b, i / (float)n)), p1 = G(Vector2.Lerp(a, b, (i + 1) / (float)n));
                        float h0 = h * (.95f + SbNoise.H(i, s, seed) * .1f), h1 = h * (.95f + SbNoise.H(i + 1, s, seed) * .1f);
                        Vector3 u = new Vector3(p1.x - p0.x, 0, p1.z - p0.z); float sl = u.magnitude; u /= sl; Vector3 sd = Vector3.Cross(Vector3.up, u) * .25f;
                        Vector3 b0 = p0 - Vector3.up * .5f, b1 = p1 - Vector3.up * .5f, t0 = p0 + Vector3.up * h0, t1 = p1 + Vector3.up * h1;
                        for (int q = -1; q <= 1; q += 2)
                            st.Quad(b0 + sd * q, t0 + sd * q, t1 + sd * q, b1 + sd * q, new Vector2(run, b0.y), new Vector2(run, t0.y), new Vector2(run + sl, t1.y), new Vector2(run + sl, b1.y), sd * q);
                        st.Quad(t0 - sd, t0 + sd, t1 + sd, t1 - sd, new Vector2(run, 0), new Vector2(run, .5f), new Vector2(run + sl, .5f), new Vector2(run + sl, 0), Vector3.up);
                        if (i == 0) st.Quad(b0 - sd, t0 - sd, t0 + sd, b0 + sd, new Vector2(0, b0.y), new Vector2(0, t0.y), new Vector2(.5f, t0.y), new Vector2(.5f, b0.y), -u);
                        if (i == n - 1) st.Quad(b1 - sd, t1 - sd, t1 + sd, b1 + sd, new Vector2(0, b1.y), new Vector2(0, t1.y), new Vector2(.5f, t1.y), new Vector2(.5f, b1.y), u);
                        run += sl;
                    }
                    st.uvOff = Vector2.zero;
                    cx.Blocker(G(a), G(b), .6f);
                }
                else
                {
                    var tm = k.M(SbMats.Get(d.Get("mat"), "wood")); int n = Mathf.Max(1, Mathf.RoundToInt(L / (kind == "picket" ? 1.8f : 2.2f)));
                    for (int i = 0; i <= n; i++)
                    {
                        if (i == 0 && s > 0) continue;
                        Vector3 p = G(Vector2.Lerp(a, b, i / (float)n)); Vector3 lean = new Vector3((SbNoise.H(i, s, seed) - .5f) * .1f, 0, (SbNoise.H(i, s, seed + 1) - .5f) * .1f);
                        tm.uvOff = new Vector2(i * .7f, s * .3f);
                        tm.Tube(new[] { p - Vector3.up * .4f, p + Vector3.up * (h + .08f) + lean }, new[] { .065f, .055f }, 8, true, 1, true);
                    }
                    for (int i = 0; i < n; i++)
                    {
                        Vector3 p0 = G(Vector2.Lerp(a, b, i / (float)n)), p1 = G(Vector2.Lerp(a, b, (i + 1) / (float)n));
                        Vector3 side = Vector3.Cross(Vector3.up, (p1 - p0).normalized) * .07f;
                        if (kind == "picket")
                        {
                            foreach (float ry in new[] { .3f, h - .2f }) tm.Sweep(new[] { p0 + Vector3.up * ry + side, p1 + Vector3.up * ry + side }, .07f, .035f, Vector3.up);
                            int np = Mathf.Max(2, Mathf.RoundToInt((p1 - p0).magnitude / .16f));
                            for (int q = 0; q < np; q++)
                            {
                                Vector3 c = Vector3.Lerp(p0, p1, (q + .5f) / np) + side * 1.6f; float ph = h * (.93f + SbNoise.H(q, i, seed + s) * .1f);
                                tm.uvOff = new Vector2(q * .37f, i * .1f);
                                tm.Sweep(new[] { c + Vector3.up * .05f, c + Vector3.up * ph }, .085f, .02f, side.normalized);
                            }
                        }
                        else
                        {
                            foreach (float ry in new[] { h * .42f, h * .85f })
                            {
                                tm.uvOff = new Vector2(i * 1.3f + ry, s * .2f);
                                tm.Sweep(new[] { p0 + Vector3.up * (ry + (SbNoise.H(i, s, seed + 9) - .5f) * .05f) + side, p1 + Vector3.up * (ry + (SbNoise.H(i + 1, s, seed + 9) - .5f) * .05f) + side }, .1f, .045f, Vector3.up);
                            }
                        }
                    }
                    tm.uvOff = Vector2.zero;
                    cx.Blocker(G(a), G(b), .3f);
                }
            }
            k.Flush();
            cx.built.Add(new Dictionary<string, object> { { "type", "fence" }, { "id", id }, { "kind", kind }, { "points", (double)pts.Count } });
        }
    }
}
