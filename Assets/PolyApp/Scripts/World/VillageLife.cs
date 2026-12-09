// [village] Life in the Ashen Village, built in code from blocks (matches the block cast), animated purely from the timeline t:
//   chickens pecking and wandering in the square (dawn / day / afternoon / sunset; asleep = gone at night),
//   crows on the graveyard (hop + head bob, any time), a flock of birds circling high over the village (not at night),
//   a dog lying by the inn door (tail wag by day, asleep at night).
// Kept 2.5 m away from every named place (so they never stand where the cast stands). World option "animals": false = none.
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp
{
    public partial class VillageGlbWorld
    {
        class Critter { public string kind; public Transform root, head, a, b; public Vector3 home; public float seed, r; }
        List<Critter> life;
        bool lifeTried;

        static Material LMat(Color c, float s = .15f) => WorldKit.Lit(c, s, 0, null, null);
        static Transform Box(Transform p, Vector3 pos, Vector3 size, Material m)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube); Object.Destroy(g.GetComponent<Collider>());
            g.transform.SetParent(p, false); g.transform.localPosition = pos; g.transform.localScale = size; g.GetComponent<Renderer>().sharedMaterial = m;
            return g.transform;
        }

        Vector3 AwayFromPlaces(Vector3 p, List<Vector3> places)
        {
            for (int it = 0; it < 6; it++)
                foreach (var q in places) { var d = p - q; d.y = 0; if (d.sqrMagnitude < 2.5f * 2.5f) { if (d.sqrMagnitude < 1e-4f) d = Vector3.right; p = q + d.normalized * 2.6f; } }
            return p;
        }

        void BuildLife()
        {
            lifeTried = true; life = new List<Critter>();
            if (Options != null && !Options.B("animals", true)) return;
            var places = new List<Vector3>();
            foreach (var nm in Names) if (TryGetLandmark(nm, out var lp, out _)) places.Add(lp);
            string tm = RawTime; bool night = tm == "night" || tm == "midnight";
            var holder = new GameObject("VillageLife").transform; holder.SetParent(transform, false);
            Material white = LMat(new Color(.86f, .84f, .78f)), red = LMat(new Color(.7f, .1f, .08f)), beak = LMat(new Color(.85f, .6f, .15f)), brown = LMat(new Color(.45f, .3f, .17f));
            Material crowM = LMat(new Color(.04f, .04f, .05f), .35f), dogM = LMat(new Color(.42f, .3f, .2f)), dogD = LMat(new Color(.25f, .17f, .11f)), eye = LMat(new Color(.02f, .02f, .02f), .6f);
            var rnd = new System.Random(7);
            float R() => (float)rnd.NextDouble();
            if (!night)
            {
                // chickens: east half of the square, wandering slowly around their own spot
                for (int i = 0; i < 6; i++)
                {
                    var c = new Critter { kind = "chicken", seed = i * 1.7f, r = .6f + R() * .9f };
                    c.home = AwayFromPlaces(new Vector3(4.5f + R() * 6f, 0, -8f + R() * 16f), places);
                    c.root = new GameObject("chicken").transform; c.root.SetParent(holder, false);
                    var body = (i % 3 == 2) ? brown : white;
                    Box(c.root, new Vector3(0, .2f, 0), new Vector3(.22f, .2f, .3f), body);
                    Box(c.root, new Vector3(0, .25f, -.17f), new Vector3(.14f, .16f, .06f), body); // tail
                    c.head = Box(c.root, new Vector3(0, .36f, .15f), new Vector3(.13f, .15f, .12f), body);
                    Box(c.head, new Vector3(0, -.05f, .65f), new Vector3(.5f, .3f, .5f), beak);
                    Box(c.head, new Vector3(0, .62f, .1f), new Vector3(.25f, .3f, .5f), red);
                    Box(c.head, new Vector3(.52f, .15f, .3f), new Vector3(.08f, .2f, .2f), eye); Box(c.head, new Vector3(-.52f, .15f, .3f), new Vector3(.08f, .2f, .2f), eye);
                    c.a = Box(c.root, new Vector3(.05f, .05f, 0), new Vector3(.03f, .1f, .03f), beak); c.b = Box(c.root, new Vector3(-.05f, .05f, 0), new Vector3(.03f, .1f, .03f), beak);
                    life.Add(c);
                }
                // a flock circling high over the village
                for (int i = 0; i < 9; i++)
                {
                    var c = new Critter { kind = "bird", seed = i * 0.7f, r = 38f + R() * 14f, home = new Vector3(R() * 20f - 10f, 26f + R() * 10f, R() * 20f - 10f) };
                    c.root = new GameObject("bird").transform; c.root.SetParent(holder, false);
                    Box(c.root, Vector3.zero, new Vector3(.18f, .12f, .45f), crowM);
                    c.a = Box(c.root, new Vector3(.32f, 0, 0), new Vector3(.5f, .03f, .22f), crowM); c.b = Box(c.root, new Vector3(-.32f, 0, 0), new Vector3(.5f, .03f, .22f), crowM);
                    life.Add(c);
                }
            }
            // crows on the graveyard
            if (TryGetLandmark("graveyard", out var gy, out _))
                for (int i = 0; i < 3; i++)
                {
                    float an = i * 2.1f + .5f, rr = 3.2f + i * 1.3f;
                    var c = new Critter { kind = "crow", seed = i * 2.3f, home = AwayFromPlaces(gy + new Vector3(Mathf.Cos(an) * rr, 0, Mathf.Sin(an) * rr), places) };
                    c.root = new GameObject("crow").transform; c.root.SetParent(holder, false);
                    Box(c.root, new Vector3(0, .17f, 0), new Vector3(.16f, .16f, .3f), crowM);
                    Box(c.root, new Vector3(0, .15f, -.2f), new Vector3(.12f, .04f, .16f), crowM);
                    c.head = Box(c.root, new Vector3(0, .3f, .14f), new Vector3(.12f, .12f, .12f), crowM);
                    Box(c.head, new Vector3(0, -.1f, .7f), new Vector3(.35f, .25f, .6f), LMat(new Color(.12f, .12f, .12f), .4f));
                    life.Add(c);
                }
            // a dog lying by the inn door
            if (TryGetLandmark("inn_front", out var inn, out _))
            {
                var c = new Critter { kind = "dog", seed = 3f, home = AwayFromPlaces(inn + new Vector3(2.8f, 0, .8f), places) };
                c.root = new GameObject("dog").transform; c.root.SetParent(holder, false);
                Box(c.root, new Vector3(0, .17f, 0), new Vector3(.34f, .26f, .7f), dogM);
                c.head = Box(c.root, new Vector3(0, .22f, .45f), new Vector3(.26f, .24f, .26f), dogM);
                Box(c.head, new Vector3(0, -.2f, .65f), new Vector3(.6f, .5f, .5f), dogD);
                Box(c.head, new Vector3(.38f, .55f, -.1f), new Vector3(.25f, .4f, .3f), dogD); Box(c.head, new Vector3(-.38f, .55f, -.1f), new Vector3(.25f, .4f, .3f), dogD);
                c.a = Box(c.root, new Vector3(0, .22f, -.42f), new Vector3(.07f, .07f, .3f), dogD); // tail
                Box(c.root, new Vector3(.14f, .05f, .38f), new Vector3(.09f, .08f, .28f), dogM); Box(c.root, new Vector3(-.14f, .05f, .38f), new Vector3(.09f, .08f, .28f), dogM);
                life.Add(c);
            }
            foreach (var c in life) foreach (var r in c.root.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = c.kind == "bird" ? UnityEngine.Rendering.ShadowCastingMode.Off : UnityEngine.Rendering.ShadowCastingMode.On;
        }

        void TickLife(float t)
        {
            if (!lifeTried) BuildLife();
            if (life == null) return;
            bool night = RawTime == "night" || RawTime == "midnight";
            foreach (var c in life)
            {
                switch (c.kind)
                {
                    case "chicken":
                        {
                            // slow loop around home, stopping to peck (pure in t)
                            float s = c.seed, walk = Mathf.Max(0, Mathf.Sin(t * .45f + s)); float ph = t * .25f * (.6f + .4f * walk) + s * 3f;
                            var p = c.home + new Vector3(Mathf.Cos(ph) * c.r, 0, Mathf.Sin(ph * 1.3f) * c.r * .7f);
                            var nx = c.home + new Vector3(Mathf.Cos(ph + .05f) * c.r, 0, Mathf.Sin((ph + .05f) * 1.3f) * c.r * .7f);
                            p.y = GroundOffset(p); var d = nx - p; d.y = 0;
                            c.root.SetPositionAndRotation(p, d.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(d) : Quaternion.identity);
                            float peck = walk < .2f ? Mathf.Max(0, Mathf.Sin(t * 9f + s * 5f)) : 0;
                            c.head.localPosition = new Vector3(0, .36f - .2f * peck, .15f + .08f * peck); c.head.localRotation = Quaternion.Euler(60f * peck, 0, 0);
                            float st = Mathf.Sin(t * 14f + s) * .05f * walk; c.a.localPosition = new Vector3(.05f, .05f, st); c.b.localPosition = new Vector3(-.05f, .05f, -st);
                            break;
                        }
                    case "bird":
                        {
                            float w = .12f + .02f * (c.seed % 1f), ph = t * w + c.seed;
                            var p = c.home + new Vector3(Mathf.Cos(ph) * c.r, Mathf.Sin(t * .3f + c.seed) * 1.5f, Mathf.Sin(ph) * c.r);
                            var tan = new Vector3(-Mathf.Sin(ph), 0, Mathf.Cos(ph));
                            c.root.SetPositionAndRotation(p, Quaternion.LookRotation(tan) * Quaternion.Euler(0, 0, 18f));
                            float flap = Mathf.Sin(t * 9f + c.seed * 4f) * 35f * (Mathf.Sin(t * .7f + c.seed) > -.2f ? 1f : .15f);
                            c.a.localRotation = Quaternion.Euler(0, 0, flap); c.b.localRotation = Quaternion.Euler(0, 0, -flap);
                            c.a.localPosition = new Vector3(.3f, Mathf.Sin(flap * Mathf.Deg2Rad) * .15f, 0); c.b.localPosition = new Vector3(-.3f, Mathf.Sin(flap * Mathf.Deg2Rad) * .15f, 0);
                            break;
                        }
                    case "crow":
                        {
                            // short hops now and then, head bobbing, turning
                            float cyc = t * .3f + c.seed, k = cyc - Mathf.Floor(cyc), hop = k < .12f ? Mathf.Sin(k / .12f * Mathf.PI) : 0;
                            float yaw = Mathf.Floor(cyc) * 97f + c.seed * 40f;
                            var p = c.home + Quaternion.Euler(0, yaw, 0) * Vector3.forward * (.25f * Mathf.Floor(cyc) % 1.2f);
                            p.y = GroundOffset(p) + hop * .18f;
                            c.root.SetPositionAndRotation(p, Quaternion.Euler(0, yaw, 0));
                            float bob = Mathf.Max(0, Mathf.Sin(t * 3.3f + c.seed * 2f)); c.head.localRotation = Quaternion.Euler(45f * bob * bob, 0, 0);
                            break;
                        }
                    case "dog":
                        {
                            var p = c.home; p.y = GroundOffset(p);
                            c.root.SetPositionAndRotation(p, Quaternion.Euler(0, 200f, 0));
                            float wag = night ? 0 : Mathf.Sin(t * 10f) * 35f * (Mathf.Sin(t * .4f) > 0 ? 1f : .2f);
                            c.a.localRotation = Quaternion.Euler(-20f, wag, 0);
                            c.head.localRotation = night ? Quaternion.Euler(18f, 0, 0) : Quaternion.Euler(0, 20f * Mathf.Sin(t * .25f), 0);
                            c.head.localPosition = night ? new Vector3(0, .16f, .45f) : new Vector3(0, .22f, .45f);
                            break;
                        }
                }
            }
        }
    }
}
