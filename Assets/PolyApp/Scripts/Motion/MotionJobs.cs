// Runs the Animations panel's background work (Mixamo web requests, MotionBricks process output) and keeps the preview
// redrawing while a clip preview plays. Created on first use (Play mode only).
using System.Collections;
using UnityEngine;

namespace PolyApp
{
    public class MotionJobs : MonoBehaviour
    {
        static MotionJobs inst;
        PolyAppMain app;

        public static MotionJobs I
        {
            get
            {
                if (!inst)
                {
                    var go = new GameObject("PolyAppMotionJobs");
                    DontDestroyOnLoad(go);
                    inst = go.AddComponent<MotionJobs>();
                }
                return inst;
            }
        }

        public static Coroutine Run(IEnumerator e) => Application.isPlaying ? I.StartCoroutine(e) : null;

        /// <summary>Preview stops by itself after this long (so it can never end up in an export).</summary>
        public const float PreviewMaxSeconds = 60f;

        void Update()
        {
            MotionBricks.Pump();
            if (PolyCharacter.PreviewClip != null)
            {
                if (Time.realtimeSinceStartup - PolyCharacter.PreviewStart > PreviewMaxSeconds) PolyCharacter.StopPreview();
                if (!app) app = FindAnyObjectByType<PolyAppMain>();
                if (app) app.MarkDirty();
            }
        }
    }
}
