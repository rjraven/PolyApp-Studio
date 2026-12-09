// [sandbox] What a sandbox build writes into: the model's node tree (the same shape a Blender .glb world has after loading,
// so the village engine code - places, seats, blockers, doors, lamps, ground - works on it unchanged) + notes for /sandbox.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PolyApp
{
    public class SbCtx
    {
        public GameObject root; public SbTerrain ter; public bool night; public int quality, seed; public string time = "day";
        public readonly List<Transform> nodes = new List<Transform>();
        public readonly List<string> names = new List<string>();
        public readonly List<Renderer> renderers = new List<Renderer>();
        public readonly Dictionary<string, Dictionary<string, object>> extras = new Dictionary<string, Dictionary<string, object>>();
        public readonly List<GlbLamp> lamps = new List<GlbLamp>();
        public readonly List<string> warnings = new List<string>();
        public readonly List<Dictionary<string, object>> built = new List<Dictionary<string, object>>();
        public readonly List<(string name, Vector3 p, float yaw)> places = new List<(string, Vector3, float)>();
        public readonly List<(Vector2 p, float r)> solids = new List<(Vector2, float)>();   // things grass / trees keep off (wells, carts, trunks)
        public readonly List<(Vector2 p, float r, string type)> trees = new List<(Vector2, float, string)>();
        public readonly List<Mesh> meshes = new List<Mesh>();
        public readonly Dictionary<string, Vector3> surfacesTop = new Dictionary<string, Vector3>();   // table tops: a prop "at" that name stands on it
        public int tris, grassTufts;
        readonly HashSet<string> used = new HashSet<string>(), usedPlaces = new HashSet<string>();
        string UniquePlace(string n) { string b = n; int i = 2; while (!usedPlaces.Add(n)) n = b + "_" + i++; return n; }
        System.Random rnd;

        public void Seed(int s) { seed = s; rnd = new System.Random(s); }
        public float R() => (float)rnd.NextDouble();
        public float R(float a, float b) => a + (float)rnd.NextDouble() * (b - a);
        public int RI(int a, int b) => rnd.Next(a, b);
        public void Warn(string w) { if (warnings.Count < 60 && !warnings.Contains(w)) warnings.Add(w); }

        public string Unique(string n) { string b = n; int i = 2; while (!used.Add(n)) n = b + "_" + i++; return n; }

        /// <summary>A named empty node the engine reads (LM_ place, ANIM_ moving part, LP_ lamp) or a group.</summary>
        public Transform Node(string name, Transform parent, Vector3 localPos, float yaw = 0, bool register = true)
        {
            var go = new GameObject(name); go.transform.SetParent(parent != null ? parent : root.transform, false);
            go.transform.localPosition = localPos; go.transform.localRotation = Quaternion.Euler(0, yaw, 0);
            if (register) { nodes.Add(go.transform); names.Add(name); }
            return go.transform;
        }

        /// <summary>Turn a mesh builder into an object. solid = part of the world the camera and the pose check treat as real
        /// (walls, trunks); false = soft things (grass, leaves, cloth).</summary>
        public MeshRenderer Emit(string name, SbMesh mb, Material mat, Transform parent, bool solid = true, bool shadows = true, bool tangents = true)
        {
            if (mb == null || mb.Count == 0) return null;
            var mesh = mb.ToMesh(name, tangents, solid); meshes.Add(mesh); tris += mb.tri.Count / 3;
            return Emit(name, mesh, mat, parent, solid, shadows);
        }
        public MeshRenderer Emit(string name, Mesh mesh, Material mat, Transform parent, bool solid = true, bool shadows = true)
        {
            var go = new GameObject(name); go.transform.SetParent(parent != null ? parent : root.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = mat;
            r.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off; r.receiveShadows = true;
            r.lightProbeUsage = LightProbeUsage.Off; r.reflectionProbeUsage = ReflectionProbeUsage.BlendProbesAndSkybox;
            if (solid) { renderers.Add(r); nodes.Add(go.transform); names.Add(name); }
            return r;
        }

        /// <summary>A place the cast can stand at / walk to (script: "at": "name").</summary>
        public void Mark(string name, Vector3 world, float yaw)
        {
            name = UniquePlace(name.ToLowerInvariant().Replace(' ', '_')); yaw = Mathf.DeltaAngle(0, yaw);
            Node("LM_" + name, null, root.transform.InverseTransformPoint(world), yaw);
            places.Add((name, world, yaw));
        }
        /// <summary>A seat (script: "sit" "on": "name"). world = on the ground under the seat, seatY = seat top + 0.07.</summary>
        public void Seat(string name, Vector3 world, float yaw, float seatY)
        {
            name = UniquePlace(name.ToLowerInvariant().Replace(' ', '_')); yaw = Mathf.DeltaAngle(0, yaw);
            Node("LM_" + name, null, root.transform.InverseTransformPoint(world), yaw);
            extras["LM_" + name] = new Dictionary<string, object> { { "seat", 1.0 }, { "seat_y", (double)seatY } };
            places.Add((name, world, yaw));
        }

        static Mesh cube;
        /// <summary>Invisible walk blocker (a wall, a well): people route round it. Turned boxes are cut into short pieces
        /// because the walk grid uses each piece's upright bounding box.</summary>
        public void Blocker(Vector3 a, Vector3 b, float thick)
        {
            if (cube == null) { cube = MeshKit.Box(Vector3.one); cube.name = "SbCol"; }
            float L = (b - a).magnitude; if (L < .05f) return;
            Vector3 u = (b - a) / L; bool axis = Mathf.Abs(u.x) > .995f || Mathf.Abs(u.z) > .995f;
            int n = axis ? 1 : Mathf.Max(1, Mathf.CeilToInt(L / .7f));
            for (int i = 0; i < n; i++)
            {
                Vector3 p0 = a + u * (L * i / n), p1 = a + u * (L * (i + 1) / n), c = (p0 + p1) * .5f;
                var go = new GameObject("COL_sb"); go.transform.SetParent(root.transform, false);
                go.transform.position = new Vector3(c.x, 40, c.z); go.transform.rotation = Quaternion.LookRotation(u, Vector3.up);
                go.transform.localScale = new Vector3(thick, 400, (p1 - p0).magnitude);
                go.AddComponent<MeshFilter>().sharedMesh = cube; var r = go.AddComponent<MeshRenderer>(); r.enabled = false;
                renderers.Add(r);
            }
        }
        public void BlockCircle(Vector3 c, float r) { Blocker(c - new Vector3(r, 0, 0), c + new Vector3(r, 0, 0), r * 2); solids.Add((new Vector2(c.x, c.z), r)); }

        /// <summary>A lamp (lantern, candle, fire). Night only unless always = true. watts like a Blender point lamp (8000 = a lantern).</summary>
        public void Lamp(string name, Transform parent, Vector3 localPos, Color c, float watts, float range, float flicker = .25f, bool always = false)
        {
            if (!night && !always) return;
            name = Unique("LP_" + name);
            var t = Node(name, parent, localPos);
            lamps.Add(new GlbLamp { node = t, type = "point", color = c, intensity = watts, range = range });
            if (flicker > 0) extras[name] = new Dictionary<string, object> { { "flicker", (double)flicker } };
        }

        public float GroundY(float x, float z) => ter.Height(x, z);
    }
}
