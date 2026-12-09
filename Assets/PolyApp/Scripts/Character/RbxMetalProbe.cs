// [rbx metal] A Roblox character with metal armour (materials using _METALLICSPECGLOSSMAP, written only by the Roblox rig tool)
// gets its own small reflection capture: a realtime probe a little above the head that photographs the real surroundings
// (sky, ground, walls), so the armour reflects the scene and reads as silver. Characters keep the default grey reflection
// otherwise, which makes metal look flat grey. Added by PolyCharacter only when such a material exists: other characters
// and worlds are untouched (the probe box covers this character only).
using UnityEngine;
using UnityEngine.Rendering;

namespace PolyApp
{
    public class RbxMetalProbe : MonoBehaviour
    {
        public float height = 1.8f;        // character height (m)
        ReflectionProbe probe;
        Vector3 lastPos; float lastTime = -999f;
        const float MoveRefresh = 1.0f;    // re-capture after moving this far (m)
        const float TimeRefresh = 3.0f;    // ... or after this long (s, light changes)

        void Start()
        {
            var go = new GameObject("RbxMetalProbe");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, height + 0.6f, 0f);   // above the head: never photographs the inside of the armour
            probe = go.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Realtime;
            probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.NoTimeSlicing;
            probe.resolution = 64;
            probe.hdr = true;
            probe.importance = 50;                                               // wins over any world probe for this character
            probe.size = new Vector3(1.6f, height + 0.6f, 1.6f);
            probe.center = new Vector3(0f, -(height + 0.6f) * 0.5f, 0f);       // box = the character's own body
            probe.boxProjection = false;
            probe.blendDistance = 0f;
            probe.nearClipPlane = 0.3f;
            probe.farClipPlane = 200f;
            probe.clearFlags = ReflectionProbeClearFlags.Skybox;
            probe.intensity = 1.3f;                                              // with the polish kept (PolyCharacter [rbx metal]) this reads as grey steel like Roblox Studio
            Capture();
            Debug.Log($"[PolyApp] [rbx metal] reflection probe for {name} (height {height:0.00} m)");
        }

        void Capture()
        {
            if (probe == null) return;
            probe.RenderProbe();
            lastPos = transform.position; lastTime = Time.realtimeSinceStartup;
        }

        void LateUpdate()
        {
            if (probe == null) return;
            if ((transform.position - lastPos).sqrMagnitude > MoveRefresh * MoveRefresh || Time.realtimeSinceStartup - lastTime > TimeRefresh) Capture();
        }

        // true when one of the renderers uses a Roblox metal map (GlbLoader [rbx metal])
        public static bool Needed(Renderer[] rs)
        {
            if (rs == null) return false;
            foreach (var r in rs)
                if (r != null) foreach (var m in r.sharedMaterials) if (m != null && m.IsKeywordEnabled("_METALLICSPECGLOSSMAP")) return true;
            return false;
        }
    }
}
