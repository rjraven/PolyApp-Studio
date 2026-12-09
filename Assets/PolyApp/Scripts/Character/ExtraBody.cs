// [extras] Visual body of a cartoon "extra" (cast type "extra"): a hidden copy of Noa's humanoid skeleton drives it, so
// every clip / action / walk / sit / look of Noa plays. Drawn on top of the bones each frame:
//   big round white toon head (sphere + outline) with a face of 2D marks (atlas patches: eyes, thick brows, mouth, sweat,
//   anger vein, hair, mustache, beard), small bean torso in a flat-colour outfit texture, rubber-hose limbs (one dynamic
//   mesh: Bezier tubes shoulder->elbow->hand and hip->knee->ankle + mitten hands + shoes), hats, ties / bow ties, glasses,
//   skirt / lab-coat hem, steam puffs when angry.
// Soft physics = pure function of t: the Director sends two spring responses of the body motion (CharState.softLag /
// softLag2, convolution over the last .9 s of SAMPLED hips motion) -> head lag + tilt, hat / tie / hem jiggle, squash &
// stretch on landings / jumps; breathing, idle sway, talk nod and laugh bob are sines of t.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PolyApp
{
    public class ExtraBody
    {
        public static bool IsExtraType(string type)
        {
            var n = (type ?? "").Trim().ToLowerInvariant();
            return n == "extra" || n == "extras" || n == "npc" || n == "cartoon" || n == "toon";
        }
        static readonly HashSet<string> SigSkip = new HashSet<string> { "id", "at", "facing", "mood", "hidden", "voice", "name", "narrator", "gait", "run_gait" };
        /// <summary>Everything that changes the build of an extra (outfit, seed, colours, hat ...); null for other types.</summary>
        public static string Signature(CastDef c)
        {
            if (c == null || !IsExtraType(c.type)) return null;
            var d = new SortedDictionary<string, object>();
            if (c.raw != null) foreach (var kv in c.raw) if (!SigSkip.Contains(kv.Key)) d[kv.Key] = kv.Value;
            var sb = new System.Text.StringBuilder();
            foreach (var kv in d) sb.Append(kv.Key).Append('=').Append(Json.Write(kv.Value, false)).Append(';');
            return sb.ToString();
        }

        public readonly ExtraLook L;
        readonly PolyCharacter pc;
        readonly Transform ch;
        public readonly List<Renderer> Renderers = new List<Renderer>();
        Transform vis, headPivot, torsoFrame, bean, hat, neckItem, skirtPivot, glasses;
        Quaternion hatBase = Quaternion.identity, neckBase = Quaternion.identity;
        readonly List<Renderer> puffs = new List<Renderer>();
        MeshRenderer headR;
        Mesh faceMesh, limbMesh;
        Transform hips, neck, head, chest;
        readonly Transform[] upA = new Transform[2], lowA = new Transform[2], handT = new Transform[2], midT = new Transform[2], thumbA = new Transform[2], thumbB = new Transform[2];
        readonly Transform[] upL = new Transform[2], lowL = new Transform[2], footT = new Transform[2];
        float Ht, D, Rb, Lt, kb, ankleH, K;
        bool built;
        public float EyeAboveHips { get; private set; }
        public Vector3 FaceWorld => headPivot ? headPivot.TransformPoint(new Vector3(0f, 0.08f, 0.95f)) : ch.position + Vector3.up * Ht * 0.8f;

        public ExtraBody(PolyCharacter pc, ExtraLook look) { this.pc = pc; ch = pc.transform; L = look; }

        // ------------------------------------------------------------------ build
        Vector3 Local(Transform t) => ch.InverseTransformPoint(t.position);

        public void Build()
        {
            hips = pc.Bone("Hips"); neck = pc.Bone("Neck"); head = pc.Bone("Head");
            chest = pc.Bone("UpperChest") ?? pc.Bone("Chest") ?? pc.Bone("Spine");
            string[] sn = { "Left", "Right" };
            for (int s = 0; s < 2; s++)
            {
                upA[s] = pc.Bone(sn[s] + "UpperArm"); lowA[s] = pc.Bone(sn[s] + "LowerArm"); handT[s] = pc.Bone(sn[s] + "Hand");
                midT[s] = pc.Bone(sn[s] + "MiddleProximal"); thumbA[s] = pc.Bone(sn[s] + "ThumbProximal"); thumbB[s] = pc.Bone(sn[s] + "ThumbIntermediate") ?? pc.Bone(sn[s] + "ThumbDistal");
                upL[s] = pc.Bone(sn[s] + "UpperLeg"); lowL[s] = pc.Bone(sn[s] + "LowerLeg"); footT[s] = pc.Bone(sn[s] + "Foot");
            }
            if (!hips || !neck || !head || !chest || !upA[0] || !upA[1] || !lowA[0] || !lowA[1] || !handT[0] || !handT[1] || !upL[0] || !upL[1] || !lowL[0] || !lowL[1] || !footT[0] || !footT[1])
            { Debug.LogWarning("[PolyApp] [extras] skeleton bones missing"); return; }

            Ht = pc.Height; K = Ht / 1.6f; D = Ht * L.headK; Rb = 0.29f * D; kb = 0.085f * Ht;
            float hy = Local(head).y, hipY = Local(hips).y;
            Lt = (hy + 0.03f * Ht) - (hipY - kb);
            EyeAboveHips = hy + 0.46f * D - hipY;
            ankleH = Mathf.Max(0.02f, Local(footT[0]).y);

            vis = new GameObject("ExtraVis").transform; vis.SetParent(ch, false);
            // head
            headPivot = new GameObject("Head").transform; headPivot.SetParent(vis, false);
            headR = Obj(headPivot, "Ball", ExtraKit.Sphere(48, 32), ExtraKit.Toon, L.skin, 0.0068f * K);
            faceMesh = new Mesh { name = "ExtraFace" }; faceMesh.MarkDynamic();
            var fr = Obj(headPivot, "Face", faceMesh, ExtraKit.Decal, Color.white, 0f); fr.shadowCastingMode = ShadowCastingMode.Off; fr.receiveShadows = false;
            // torso
            torsoFrame = new GameObject("Torso").transform; torsoFrame.SetParent(vis, false);
            var br = Obj(torsoFrame, "Bean", ExtraKit.Bean(), ExtraKit.TorsoMat(L), Color.white, 0.0055f * K); bean = br.transform;
            // limbs
            limbMesh = new Mesh { name = "ExtraLimbs" }; limbMesh.MarkDynamic();
            Obj(vis, "Limbs", limbMesh, ExtraKit.Limbs, Color.white, 0f);
            BuildHat(); BuildNeck(); BuildSkirt(); BuildGlasses();
            for (int i = 0; i < 4; i++)
            {
                var p = Obj(headPivot, "Steam", ExtraKit.Sphere(16, 12), ExtraKit.Toon, new Color(0.97f, 0.97f, 0.98f), 0.004f * K);
                p.shadowCastingMode = ShadowCastingMode.Off; p.enabled = false; puffs.Add(p);
            }
            built = true;
        }

        MeshRenderer Obj(Transform parent, string name, Mesh mesh, Material mat, Color col, float outline)
        {
            var go = new GameObject(name); go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.On; r.receiveShadows = true;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            SetCol(r, col, outline);
            Renderers.Add(r);
            return r;
        }
        static MaterialPropertyBlock mpb;
        static void SetCol(Renderer r, Color c, float outline)
        {
            if (mpb == null) mpb = new MaterialPropertyBlock();
            mpb.Clear(); mpb.SetColor("_BaseColor", c); mpb.SetFloat("_Outline", outline);
            r.SetPropertyBlock(mpb);
        }

        void BuildHat()
        {
            string k = L.hat ?? "none";
            if (k == "none" || k == "" || k == "no" || k == "false") return;
            hat = new GameObject("Hat").transform; hat.SetParent(headPivot, false);
            float o = 0.0055f * K; Color c = L.hatColor;
            float yb = 0.44f, tilt = 6f, z = 0f, extraS = 1f;
            switch (k)
            {
                case "flat_cap":
                    Obj(hat, "Crown", ExtraKit.Hat("cap_crown"), L.hatStripes ? ExtraKit.Stripes : ExtraKit.Toon, c, o);
                    var visor = Obj(hat, "Visor", ExtraKit.Sphere(), ExtraKit.Toon, Mul(c, 0.8f), o);
                    visor.transform.localPosition = new Vector3(0, 0.05f, 0.86f); visor.transform.localScale = new Vector3(0.72f, 0.07f, 0.44f);
                    visor.transform.localRotation = Quaternion.Euler(8f, 0, 0);
                    yb = 0.45f; tilt = 9f; z = 0.04f; break;
                case "bowler": Obj(hat, "Bowler", ExtraKit.Hat("bowler"), ExtraKit.Toon, c, o); Band(o, 0.08f, 0.24f, 1.025f); yb = 0.54f; tilt = -4f; break;
                case "top_hat": Obj(hat, "TopHat", ExtraKit.Hat("top_hat"), ExtraKit.Toon, c, o); Band(o, 0.11f, 0.32f, 1.0f); yb = 0.56f; tilt = -2f; extraS = 0.95f; break;
                case "fedora": Obj(hat, "Fedora", ExtraKit.Hat("fedora"), ExtraKit.Toon, c, o); Band(o, 0.11f, 0.27f, 1.02f); yb = 0.54f; tilt = -4f; break;
                case "pillbox": Obj(hat, "Pillbox", ExtraKit.Hat("pillbox"), ExtraKit.Toon, c, o); yb = 0.74f; tilt = -14f; z = -0.1f; extraS = 0.85f; break;
                case "pith_helmet": Obj(hat, "Pith", ExtraKit.Hat("pith_helmet"), ExtraKit.Toon, c, o); Band(o, 0.1f, 0.22f, 1.03f); yb = 0.36f; tilt = 4f; break;
                case "headdress":
                    {
                        var gold = new Color(0.95f, 0.76f, 0.26f);
                        Obj(hat, "Nemes", ExtraKit.Hat("nemes_top"), ExtraKit.Stripes, gold, o);
                        Band(o, 0.0f, 0.12f, 1.04f, new Color(0.2f, 0.36f, 0.8f));
                        yb = 0.3f; tilt = 2f;
                        // lappets beside the face + the back flap (on the head, below the hat)
                        for (int s = -1; s <= 1; s += 2)
                        {
                            var lp = Obj(headPivot, "Lappet", ExtraKit.Sphere(), ExtraKit.Stripes, gold, o);
                            lp.transform.localPosition = new Vector3(s * 0.9f, -0.42f, 0.12f); lp.transform.localScale = new Vector3(0.2f, 0.78f, 0.36f);
                            lp.transform.localRotation = Quaternion.Euler(0, 0, s * 8f);
                        }
                        var back = Obj(headPivot, "Back", ExtraKit.Sphere(), ExtraKit.Stripes, gold, o);
                        back.transform.localPosition = new Vector3(0, -0.2f, -0.55f); back.transform.localScale = new Vector3(0.9f, 0.85f, 0.55f);
                        break;
                    }
                default: Obj(hat, "Bowler", ExtraKit.Hat("bowler"), ExtraKit.Toon, c, o); yb = 0.42f; break;
            }
            float sc = Mathf.Sqrt(1f - yb * yb) * 1.05f * extraS;
            hat.localPosition = new Vector3(0, yb, z); hat.localScale = Vector3.one * sc;
            hatBase = Quaternion.Euler(tilt, 0, 0); hat.localRotation = hatBase;
        }
        void Band(float o, float y0, float y1, float r, Color? col = null)
        {
            var m = ExtraKit.Lathe(new[] { new Vector2(0, y0), new Vector2(r, y0), new Vector2(r * 1.01f, y0 + 0.02f), new Vector2(r * 1.01f, y1 - 0.02f), new Vector2(r, y1), new Vector2(0, y1) }, 36);
            owned.Add(m);
            Obj(hat, "Band", m, ExtraKit.Toon, col ?? (L.hat == "pith_helmet" ? L.hatBand : Mul(L.hatColor, 0.45f)), o);
        }

        float FrontZ(float v) => ExtraKit.BeanR(v) * 2f * Rb * 0.86f;

        void BuildNeck()
        {
            if (L.neck != "tie" && L.neck != "bow") return;
            float o = 0.004f * K; var c = L.neckColor;
            float v = L.neck == "bow" ? 0.84f : 0.8f;
            neckItem = new GameObject("Neck").transform; neckItem.SetParent(torsoFrame, false);
            neckItem.localPosition = new Vector3(0, v * Lt, FrontZ(v) - 0.004f * K);
            if (L.neck == "tie")
            {
                float slope = Mathf.Atan2(FrontZ(0.58f) - FrontZ(0.8f), 0.22f * Lt) * Mathf.Rad2Deg;
                neckBase = Quaternion.Euler(-slope, 0, 0);
                var knot = Obj(neckItem, "Knot", ExtraKit.Sphere(16, 12), ExtraKit.Toon, c, o); knot.transform.localScale = new Vector3(0.03f, 0.024f, 0.02f) * K;
                var blade = Obj(neckItem, "Blade", ExtraKit.Sphere(16, 12), ExtraKit.Toon, c, o);
                blade.transform.localPosition = new Vector3(0, -0.085f, 0.006f) * K; blade.transform.localScale = new Vector3(0.026f, 0.085f, 0.009f) * K;
            }
            else
            {
                neckBase = Quaternion.identity;
                for (int s = -1; s <= 1; s += 2)
                {
                    var w = Obj(neckItem, "Wing", ExtraKit.Sphere(16, 12), ExtraKit.Toon, c, o);
                    w.transform.localPosition = new Vector3(s * 0.028f, 0, 0.008f) * K; w.transform.localScale = new Vector3(0.03f, 0.019f, 0.012f) * K;
                    w.transform.localRotation = Quaternion.Euler(0, 0, s * 14f);
                }
                var kn = Obj(neckItem, "Knot", ExtraKit.Sphere(16, 12), ExtraKit.Toon, Mul(c, 0.8f), o);
                kn.transform.localPosition = new Vector3(0, 0, 0.014f) * K; kn.transform.localScale = new Vector3(0.012f, 0.013f, 0.01f) * K;
            }
            neckItem.localRotation = neckBase;
        }

        void BuildSkirt()
        {
            if (!L.skirt) return;
            float v = 0.27f;
            skirtPivot = new GameObject("Hem").transform; skirtPivot.SetParent(torsoFrame, false);
            skirtPivot.localPosition = new Vector3(0, v * Lt, 0);
            var r = Obj(skirtPivot, "Skirt", ExtraKit.Skirt(), ExtraKit.Toon, L.skirtColor, 0.005f * K);
            float rt = ExtraKit.BeanR(v) * 2f * Rb * 1.02f;
            r.transform.localScale = new Vector3(rt, L.skirtLen * Ht, rt * 0.88f);
        }

        static Vector3 Dir(float sx, float sy)
        {
            float a = sx * Mathf.Deg2Rad, b = sy * Mathf.Deg2Rad;
            return new Vector3(-Mathf.Sin(a) * Mathf.Cos(b), Mathf.Sin(b), Mathf.Cos(a) * Mathf.Cos(b));
        }

        void BuildGlasses()
        {
            if (!L.glasses) return;
            glasses = new GameObject("Glasses").transform; glasses.SetParent(headPivot, false);
            var ink = new Color(0.08f, 0.07f, 0.08f);
            for (int s = -1; s <= 1; s += 2)
            {
                var d = Dir(s * 16f, 3f);
                var ring = Obj(glasses, "Ring", ExtraKit.Torus(0.14f), ExtraKit.Limbs, ink, 0f);
                ring.transform.localPosition = d * 1.035f; ring.transform.localRotation = Quaternion.LookRotation(d, Vector3.up); ring.transform.localScale = Vector3.one * 0.135f;

            }
            var bridge = Obj(glasses, "Bridge", ExtraKit.Sphere(10, 8), ExtraKit.Limbs, ink, 0f);
            bridge.transform.localPosition = Dir(0, 5f) * 1.04f; bridge.transform.localScale = new Vector3(0.07f, 0.016f, 0.016f);
        }

        static Color Mul(Color c, float k) => new Color(c.r * k, c.g * k, c.b * k, 1f);

        readonly List<Mesh> owned = new List<Mesh>();
        // [extras] perf: average Update cost over all extras (logged every 2000 updates)
        static double perfMs; static int perfN;
        public void Dispose()
        {
            foreach (var m in owned) if (m) UnityEngine.Object.Destroy(m);
            if (faceMesh) UnityEngine.Object.Destroy(faceMesh);
            if (limbMesh) UnityEngine.Object.Destroy(limbMesh);
        }

        // ------------------------------------------------------------------ expressions
        struct Ex
        {
            public int eye, brow, mouth; public bool mirrorEye;
            public float tilt, raise, raiseL, raiseR, eyeDX, eyeDY, tint;
            public bool sweat, vein, steam, shiver, bob, tear;
            public Color tintCol;
        }

        public static string NormMood(string m)
        {
            m = (m ?? "neutral").Trim().ToLowerInvariant();
            switch (m)
            {
                case "joy": case "laughing": case "giggle": return "laugh";
                case "grin": case "smile": case "excited": case "love": case "warm": case "cheerful": case "proud_happy": return "happy";
                case "cry": case "crying": case "upset": case "lament": return "sad";
                case "shy": case "embarrassed": case "nervous": case "awkward": case "blush": return "worried";
                case "sleepy": case "tired": case "deadpan": case "calm": return "bored";
                case "teasing": case "wink": case "confident": case "proud": case "cool": return "smug";
                case "annoyed": case "mad": case "furious": case "pout": case "rage": return "angry";
                case "shocked": case "amazed": case "dizzy": case "shock": return "surprised";
                case "panicked": case "terrified": case "afraid": case "fear": case "panic": return "scared";
                case "confused": case "curious": case "think": return "thinking";
            }
            return m;
        }

        static Ex Expr(string mood)
        {
            var e = new Ex { eye = ExtraKit.E_DOT, brow = ExtraKit.BROW, mouth = ExtraKit.M_LINE, tintCol = new Color(1f, 0.52f, 0.5f) };
            switch (NormMood(mood))
            {
                case "happy": e.eye = ExtraKit.E_HAPPY; e.brow = ExtraKit.BROW_ARCH; e.tilt = -4; e.raise = 3; e.mouth = ExtraKit.M_SMILE; break;
                case "laugh": e.eye = ExtraKit.E_HAPPY; e.brow = ExtraKit.BROW_ARCH; e.tilt = -8; e.raise = 4; e.mouth = ExtraKit.M_LAUGH; e.bob = true; break;
                case "smug": e.eye = ExtraKit.E_HALF; e.tilt = 7; e.raiseL = 4.5f; e.raiseR = -1.5f; e.mouth = ExtraKit.M_SMIRK; break;
                case "angry": e.eye = ExtraKit.E_ANGRY; e.mirrorEye = true; e.tilt = 26; e.raise = -3; e.mouth = ExtraKit.M_TEETH; e.vein = true; e.steam = true; e.tint = 0.85f; break;
                case "surprised": e.eye = ExtraKit.E_WIDE; e.brow = ExtraKit.BROW_ARCH; e.raise = 8; e.mouth = ExtraKit.M_O; break;
                case "sad": e.eyeDY = -2f; e.tilt = -22; e.raise = 1; e.mouth = ExtraKit.M_FROWN; e.tear = true; break;
                case "worried": e.tilt = -20; e.raise = 3.5f; e.mouth = ExtraKit.M_WAVY; e.sweat = true; break;
                case "bored": e.eye = ExtraKit.E_HALF; e.raise = -2.5f; e.mouth = ExtraKit.M_FLAT; break;
                case "scared": e.eye = ExtraKit.E_TINY; e.tilt = -24; e.raise = 8; e.mouth = ExtraKit.M_SCREAM; e.sweat = true; e.shiver = true; e.tint = 0.35f; e.tintCol = new Color(0.82f, 0.9f, 1f); break;
                case "thinking": e.eyeDX = 3.5f; e.eyeDY = 3f; e.tilt = 5; e.raiseL = 5f; e.raiseR = -1f; e.mouth = ExtraKit.M_FLAT; break;
            }
            return e;
        }

        // ------------------------------------------------------------------ per frame
        readonly List<Vector3> fv = new List<Vector3>(), fn = new List<Vector3>(); readonly List<Vector2> fuv = new List<Vector2>(); readonly List<Color> fc = new List<Color>(); readonly List<int> ft = new List<int>();
        string lastTintKey;

        public void Update(CharState s, float t)
        {
            if (!built || s == null) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            UpdateInner(s, t);
            perfMs += sw.Elapsed.TotalMilliseconds; perfN++;
            if (perfN >= 2000) { Debug.Log($"[PolyApp] [extras] update {perfMs / perfN:0.000} ms per extra (avg of {perfN})"); perfMs = 0; perfN = 0; }
        }

        void UpdateInner(CharState s, float t)
        {
            uint seed = pc.Seed; float ph = (seed % 1000u) / 1000f * 6.283f;
            var ex = Expr(s.mood);
            float talk = Mathf.Clamp01(s.talk);

            // ---- torso frame (hips -> neck), soft lean from the spring lag
            Vector3 H = hips.position, N = neck.position;
            Vector3 up = N - H; up = up.sqrMagnitude > 1e-8f ? up.normalized : ch.up;
            Vector3 fw = Vector3.ProjectOnPlane(chest.rotation * Vector3.forward, up);
            if (fw.sqrMagnitude < 1e-6f) fw = Vector3.ProjectOnPlane(ch.forward, up);
            fw.Normalize();
            Vector3 lag = Vector3.ClampMagnitude(s.softLag, 0.09f), lag2 = Vector3.ClampMagnitude(s.softLag2, 0.09f);
            float br = Mathf.Sin(6.283f * t / 3.6f + ph);
            float sq = Mathf.Clamp(-Vector3.Dot(lag2, up) * 2.2f, -0.12f, 0.22f);
            if (ex.bob) sq += 0.03f * Mathf.Abs(Mathf.Sin(t * 10f));
            float sitW = Mathf.Clamp01(s.armSit);
            Vector3 bottom = H - up * Mathf.Lerp(kb, 0.035f * Ht, sitW);
            Vector3 lagH2 = Vector3.ProjectOnPlane(lag2, up);
            Quaternion lean = Quaternion.FromToRotation(up, (up + lagH2 * 1.8f).normalized);
            torsoFrame.SetPositionAndRotation(bottom, lean * Quaternion.LookRotation(fw, up));
            float sy = (1f + 0.013f * br) * (1f - sq), sxz = 1f + 0.55f * sq - 0.004f * br;
            bean.localScale = new Vector3(2f * Rb * sxz, Lt * sy, 2f * Rb * 0.86f * sxz);

            // ---- head: follows the head bone (looks, nods, clips) + lag, squash drop, breathing, sway, talk nod, laugh bob
            Quaternion hr = head.rotation;
            Vector3 hc = head.position + hr * new Vector3(0, 0.42f * D, 0.02f * D);
            hc -= up * (Lt * sq * 0.85f);
            Vector3 lagH = Vector3.ProjectOnPlane(lag, up);
            hc += lagH * 0.55f + up * (Vector3.Dot(lag, up) * 0.25f) + up * (0.004f * K * br);
            if (ex.bob) hc += up * (0.012f * K * Mathf.Abs(Mathf.Sin(t * 10f)));
            if (ex.shiver) hc += Vector3.Cross(up, fw) * (0.004f * K * Mathf.Sin(t * 47f));
            float rollDeg = Mathf.Sin(t * 1.7f + ph * 1.3f) * 2.2f + Mathf.Sin(t * 0.63f + ph) * 1.5f;
            float nodDeg = talk * 6f + (ex.bob ? 4f * Mathf.Abs(Mathf.Sin(t * 10f)) : 0f);
            Quaternion headLean = Quaternion.FromToRotation(up, (up + lagH * 1.5f).normalized);
            Quaternion hq = headLean * hr * Quaternion.Euler(nodDeg, 0, rollDeg);
            headPivot.SetPositionAndRotation(hc, hq);
            float hsq = sq * 0.45f, tsq = talk * 0.025f;
            headPivot.localScale = new Vector3(1f + 0.5f * hsq - 0.5f * tsq, 1f - hsq + tsq, 1f + 0.5f * hsq - 0.5f * tsq) * (D * 0.5f);

            // ---- hat jiggle (head-local lag of the faster spring)
            if (hat)
            {
                Vector3 ll = Quaternion.Inverse(hq) * lag2;
                float talkWob = talk * 2.5f * Mathf.Sin(t * 13f + ph);
                hat.localRotation = Quaternion.Euler(Mathf.Clamp(ll.z * 320f, -15f, 15f) + talkWob, 0, Mathf.Clamp(-ll.x * 320f, -15f, 15f)) * hatBase;
            }
            if (neckItem)
            {
                Vector3 lt = Quaternion.Inverse(torsoFrame.rotation) * lag2;
                float swing = Mathf.Sin(t * 2.3f + ph) * 2f;
                neckItem.localRotation = neckBase * Quaternion.Euler(Mathf.Clamp(-lt.z * 300f, -28f, 3f), 0, Mathf.Clamp(lt.x * 300f, -20f, 20f) + swing);
            }
            if (skirtPivot)
            {
                Vector3 lt = Quaternion.Inverse(torsoFrame.rotation) * lag2;
                skirtPivot.localRotation = Quaternion.Euler(Mathf.Clamp(-lt.z * 120f, -8f, 8f), 0, Mathf.Clamp(lt.x * 120f, -8f, 8f));
            }

            // ---- tint (angry red, scared pale) + steam
            Color skin = Color.Lerp(L.skin, new Color(L.skin.r * ex.tintCol.r, L.skin.g * ex.tintCol.g, L.skin.b * ex.tintCol.b), ex.tint);
            string tk = ColorUtility.ToHtmlStringRGB(skin);
            if (tk != lastTintKey) { lastTintKey = tk; SetCol(headR, skin, 0.0068f * K); }
            for (int i = 0; i < puffs.Count; i++)
            {
                var p = puffs[i];
                if (!ex.steam) { p.enabled = false; continue; }
                float sd = (i & 1) == 0 ? -1f : 1f;
                float u = Mathf.Repeat(t * 0.95f + i * 0.27f + ph, 1f);
                p.enabled = true;
                p.transform.localPosition = new Vector3(sd * (0.95f + 0.45f * u), 0.8f + 0.85f * u, -0.1f);
                p.transform.localScale = new Vector3(1.25f, 1f, 1f) * (0.16f * Mathf.Sin(Mathf.PI * u) + 0.01f);
            }

            BuildFace(s, t, ex, talk, hq, hc, seed);
            BuildLimbs(s, up);
        }

        // ------------------------------------------------------------------ face patches
        const int G = 6;
        void Patch(int cell, float cx, float cy, float w, float h, float roll, bool mirror, Color col, float r = 1.006f)
        {
            var uv = ExtraKit.CellUV(cell); float inset = 0.5f / ExtraKit.CellPx / ExtraKit.AtlasCells;
            int b0 = fv.Count; float cr = Mathf.Cos(roll * Mathf.Deg2Rad), sr = Mathf.Sin(roll * Mathf.Deg2Rad);
            for (int j = 0; j <= G; j++)
                for (int i = 0; i <= G; i++)
                {
                    float a = (float)i / G - 0.5f, b = (float)j / G - 0.5f;
                    float px = a * w, py = b * h;
                    var d = Dir(cx + px * cr - py * sr, cy + px * sr + py * cr);
                    fv.Add(d * r); fn.Add(d); fc.Add(col);
                    float uu = mirror ? 1f - (a + 0.5f) : a + 0.5f;
                    fuv.Add(new Vector2(uv.x + inset + uu * (uv.width - 2 * inset), uv.y + inset + (b + 0.5f) * (uv.height - 2 * inset)));
                }
            for (int j = 0; j < G; j++)
                for (int i = 0; i < G; i++)
                {
                    int a0 = b0 + j * (G + 1) + i, a1 = a0 + 1, c0 = a0 + G + 1, c1 = c0 + 1;
                    ft.Add(a0); ft.Add(c0); ft.Add(a1); ft.Add(a1); ft.Add(c0); ft.Add(c1);
                }
        }

        static float Hash01(int k, uint seed)
        {
            uint h = unchecked((uint)k * 0x9E3779B1u) ^ seed; h ^= h >> 15; h = unchecked(h * 0x2C1B3C6Du); h ^= h >> 12; h = unchecked(h * 0x297A2D39u); h ^= h >> 15;
            return (h & 0xFFFFFF) / 16777216f;
        }

        void BuildFace(CharState s, float t, Ex ex, float talk, Quaternion hq, Vector3 hc, uint seed)
        {
            fv.Clear(); fn.Clear(); fuv.Clear(); fc.Clear(); ft.Clear();
            var white = Color.white; var hairC = L.hairColor;
            var faceHair = hairC.grayscale > 0.55f ? Mul(hairC, 0.72f) : hairC; // light beards / mustaches darker, so they read on the white head
            // hair first (under everything)
            string hair = L.hair ?? "none";
            if (hair == "side" || hair == "tuft" || hair == "bob" || hair == "full")
            {
                bool bob = hair == "bob";
                float sy = bob ? 4f : 14f, sh = bob ? 96f : 64f, sw = bob ? 66f : 48f, sx = bob ? 80f : 86f;
                // back cap lowest, side "C" pieces above it, all raised off the head so they read as hair, not a sticker
                Patch(ExtraKit.HAIR, 180f, sy, 170f, sh, 0, false, hairC, 1.02f);
                Patch(ExtraKit.HAIR, -sx, sy, sw, sh, 0, false, hairC, 1.03f);
                Patch(ExtraKit.HAIR, sx, sy, sw, sh, 0, true, hairC, 1.03f);
                if (bob || hair == "full") Patch(ExtraKit.HAIR, 0f, 60f, 104f, 46f, 0, false, hairC, 1.035f);
                if (hair == "tuft") Patch(ExtraKit.TUFT, 4f, 52f, 34f, 28f, 0, false, hairC, 1.03f);
            }
            else if (hair == "tuft_only") Patch(ExtraKit.TUFT, 4f, 52f, 34f, 28f, 0, false, hairC, 1.03f);
            if (L.sideburns) { Patch(ExtraKit.SIDEBURN, -63f, -4f, 11f, 28f, 0, false, hairC); Patch(ExtraKit.SIDEBURN, 63f, -4f, 11f, 28f, 0, true, hairC); }
            if (L.beard) Patch(ExtraKit.BEARD, 0f, -32f, 70f, 50f, 0, false, faceHair);

            // eyes: look target + idle glances (pure in t)
            float gx = 0, gy = 0;
            if (s.lookAt.HasValue)
            {
                var lv = Quaternion.Inverse(hq) * (s.lookAt.Value - hc);
                if (lv.sqrMagnitude > 1e-4f)
                {
                    float yaw = Mathf.Atan2(-lv.x, lv.z) * Mathf.Rad2Deg, pit = Mathf.Atan2(lv.y, new Vector2(lv.x, lv.z).magnitude) * Mathf.Rad2Deg;
                    gx = Mathf.Clamp(yaw * 0.15f, -3.5f, 3.5f); gy = Mathf.Clamp(pit * 0.15f, -2.5f, 2.5f);
                }
            }
            else
            {
                const float block = 2.7f; int g = Mathf.FloorToInt(t / block);
                if (Hash01(g, seed ^ 0x61A9u) < 0.4f) { float st = g * block + 0.3f + Hash01(g, seed ^ 0x1234u) * 0.8f; if (t > st && t < st + 1.1f) { gx = (Hash01(g, seed ^ 0x77u) - 0.5f) * 6f; gy = (Hash01(g, seed ^ 0x99u) - 0.5f) * 3f; } }
            }
            int eye = ex.eye;
            bool blinkable = eye == ExtraKit.E_DOT || eye == ExtraKit.E_WIDE || eye == ExtraKit.E_TINY || eye == ExtraKit.E_ANGRY || eye == ExtraKit.E_HALF;
            if (blinkable && FaceFrames.IsBlinking(t, seed)) eye = ExtraKit.E_CLOSED;
            float ex0 = ex.eyeDX + gx, ey0 = 1.5f + ex.eyeDY + gy;
            float esz = eye == ExtraKit.E_WIDE || eye == ExtraKit.E_TINY ? 19f : 16f;
            bool mir = ex.mirrorEye || eye == ExtraKit.E_SQUINT;
            Patch(eye, -15f + ex0, ey0, esz, esz, 0, false, white);
            Patch(eye, 15f + ex0, ey0, esz, esz, 0, mir, white);
            if (ex.tear) Patch(ExtraKit.TEAR, 20f + ex0, -7f - Mathf.Repeat(t * 0.6f, 1f) * 6f, 7f, 9f, 0, false, white);
            // brows
            float raise = ex.raise + talk * 2.5f;
            if (hat) raise = Mathf.Min(raise, 5f - Mathf.Max(ex.raiseL, ex.raiseR)); // stay below the brim (readable brows)
            Patch(ex.brow, -16f + ex0 * 0.3f, 14f + raise + ex.raiseL, 21f, 12f, -ex.tilt, false, white);
            Patch(ex.brow, 16f + ex0 * 0.3f, 14f + raise + ex.raiseR, 21f, 12f, ex.tilt, true, white);
            // mustache, then mouth (talking opens it; flaps with the voice loudness)
            if (L.mustache) Patch(ExtraKit.MUSTACHE, 0f, -9f, 30f, 12f, 0, false, faceHair, 1.008f);
            int mouth = ex.mouth; float mw = 30f, mh = 21f;
            if (talk > 0.07f)
            {
                bool big = talk > 0.42f; string nm = NormMood(s.mood);
                switch (nm)
                {
                    case "laugh": mouth = ExtraKit.M_LAUGH; break;
                    case "angry": mouth = big ? ExtraKit.M_SHOUT : ExtraKit.M_TEETH; break;
                    case "happy": mouth = big ? ExtraKit.M_LAUGH : ExtraKit.M_GRIN; break;
                    case "scared": mouth = ExtraKit.M_SCREAM; break;
                    case "surprised": mouth = ExtraKit.M_O; break;
                    default: mouth = big ? ExtraKit.M_TALK2 : ExtraKit.M_TALK1; break;
                }
            }
            if (mouth == ExtraKit.M_LAUGH || mouth == ExtraKit.M_SCREAM || mouth == ExtraKit.M_SHOUT) { mw = 34f; mh = 26f; }
            Patch(mouth, 0f, L.mustache ? -21f : -19f, mw, mh, 0, false, white, 1.009f);
            if (ex.sweat) Patch(ExtraKit.SWEAT, 38f, 22f - Mathf.Repeat(t * 0.7f + 0.3f, 1f) * 10f, 11f, 15f, -18f, false, white, 1.01f);
            if (ex.vein) { float p = 1f + 0.12f * Mathf.Abs(Mathf.Sin(t * 7f)); Patch(ExtraKit.VEIN, -30f, 36f, 14f * p, 14f * p, 0, false, white, 1.01f); }

            faceMesh.Clear();
            faceMesh.SetVertices(fv); faceMesh.SetNormals(fn); faceMesh.SetUVs(0, fuv); faceMesh.SetColors(fc); faceMesh.SetTriangles(ft, 0, false);
            faceMesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2.4f);
        }

        // ------------------------------------------------------------------ limbs (one dynamic mesh)
        readonly List<Vector3> lv = new List<Vector3>(), ln = new List<Vector3>(); readonly List<Color> lc = new List<Color>(); readonly List<int> lt = new List<int>();
        static Vector3[] unitSph; static int[] unitTri; const int SLon = 12, SLat = 8;
        Matrix4x4 w2l;

        static void EnsureUnitSphere()
        {
            if (unitSph != null) return;
            var v = new List<Vector3>(); var t = new List<int>();
            for (int j = 0; j <= SLat; j++) { float b = Mathf.PI * j / SLat - Mathf.PI / 2; for (int i = 0; i <= SLon; i++) { float a = 2 * Mathf.PI * i / SLon; v.Add(new Vector3(Mathf.Sin(a) * Mathf.Cos(b), Mathf.Sin(b), Mathf.Cos(a) * Mathf.Cos(b))); } }
            for (int j = 0; j < SLat; j++) for (int i = 0; i < SLon; i++) { int a0 = j * (SLon + 1) + i, a1 = a0 + 1, b0 = a0 + SLon + 1, b1 = b0 + 1; t.Add(a0); t.Add(a1); t.Add(b0); t.Add(a1); t.Add(b1); t.Add(b0); }
            unitSph = v.ToArray(); unitTri = t.ToArray();
        }

        void Blob(Vector3 c, Quaternion rot, Vector3 semi, Color col)
        {
            EnsureUnitSphere();
            int b = lv.Count;
            for (int i = 0; i < unitSph.Length; i++)
            {
                var u = unitSph[i];
                Vector3 p = c + rot * Vector3.Scale(u, semi);
                Vector3 n = rot * new Vector3(u.x / semi.x, u.y / semi.y, u.z / semi.z);
                lv.Add(w2l.MultiplyPoint3x4(p)); ln.Add(w2l.MultiplyVector(n).normalized); lc.Add(col);
            }
            for (int i = 0; i < unitTri.Length; i++) lt.Add(b + unitTri[i]);
        }

        const int TSeg = 14, TSide = 8;
        void Tube(Vector3 a, Vector3 c, Vector3 b, float r, float flare, Color col)
        {
            int b0 = lv.Count;
            Vector3 prevT = Vector3.zero, nrm = Vector3.zero;
            for (int k = 0; k <= TSeg; k++)
            {
                float u = (float)k / TSeg, iu = 1f - u;
                Vector3 p = iu * iu * a + 2f * iu * u * c + u * u * b;
                Vector3 tg = (2f * iu * (c - a) + 2f * u * (b - c)); if (tg.sqrMagnitude < 1e-10f) tg = b - a; tg.Normalize();
                if (k == 0) { nrm = Vector3.Cross(tg, Mathf.Abs(tg.y) < 0.9f ? Vector3.up : Vector3.right).normalized; }
                else { nrm = Vector3.ProjectOnPlane(nrm, tg); if (nrm.sqrMagnitude < 1e-10f) nrm = Vector3.Cross(tg, Vector3.up); nrm.Normalize(); }
                Vector3 bi = Vector3.Cross(tg, nrm);
                float rr = r * (1f + flare * 1.6f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.62f, 1f, u)));
                for (int sd = 0; sd < TSide; sd++)
                {
                    float ang = 2f * Mathf.PI * sd / TSide;
                    Vector3 dir = nrm * Mathf.Cos(ang) + bi * Mathf.Sin(ang);
                    lv.Add(w2l.MultiplyPoint3x4(p + dir * rr)); ln.Add(w2l.MultiplyVector(dir)); lc.Add(col);
                }
            }
            for (int k = 0; k < TSeg; k++)
                for (int sd = 0; sd < TSide; sd++)
                {
                    int i0 = b0 + k * TSide + sd, i1 = b0 + k * TSide + (sd + 1) % TSide, j0 = i0 + TSide, j1 = i1 + TSide;
                    lt.Add(i0); lt.Add(i1); lt.Add(j0); lt.Add(i1); lt.Add(j1); lt.Add(j0);
                }
        }

        void BuildLimbs(CharState s, Vector3 up)
        {
            lv.Clear(); ln.Clear(); lc.Clear(); lt.Clear();
            w2l = vis.worldToLocalMatrix;
            Vector3 bottom = torsoFrame.position, tUp = torsoFrame.up;
            float ra = 0.013f * K, rl = 0.0145f * K;
            for (int sd = 0; sd < 2; sd++)
            {
                // ---- arm: the root moves out to the bean surface (Noa's shoulders sit inside the bean)
                Vector3 S = upA[sd].position, E = lowA[sd].position, W = handT[sd].position;
                float vS = Mathf.Clamp01(Vector3.Dot(S - bottom, tUp) / Lt);
                Vector3 P = bottom + tUp * Vector3.Dot(S - bottom, tUp);
                Vector3 lat = Vector3.ProjectOnPlane(S - P, tUp); float d0 = lat.magnitude;
                Vector3 side = d0 > 1e-4f ? lat / d0 : (sd == 0 ? -torsoFrame.right : torsoFrame.right);
                float delta = Mathf.Max(0f, ExtraKit.BeanR(vS) * 2f * Rb * 0.93f - d0);
                Vector3 S2 = S + side * delta, E2 = E + side * delta * 0.55f;
                // raised hands (wave, cheer): push the hand out + forward so the big head does not hide it
                Vector3 Wr = W; Vector3 hOff = Vector3.zero;
                {
                    float rise = Vector3.Dot(W - S, tUp) / Mathf.Max(1e-4f, 0.34f * K);
                    float rf = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.35f, 1.1f, rise));
                    if (rf > 0.001f) { hOff = (side * 0.1f + torsoFrame.forward * 0.1f) * K * rf; Wr = W + hOff; E2 += hOff * 0.5f; }
                }
                Vector3 C = Vector3.Lerp((S2 + Wr) * 0.5f, 2f * E2 - (S2 + Wr) * 0.5f, 0.8f);
                Tube(S2, C, Wr, ra, 0f, L.handColor);
                W = Wr;
                // mitten + thumb
                Vector3 mid = (midT[sd] ? midT[sd].position : W + (W - E).normalized * 0.04f * K) + hOff;
                Vector3 hd = mid - W; if (hd.sqrMagnitude < 1e-8f) hd = W - E; hd.Normalize();
                Quaternion hq = Quaternion.LookRotation(hd, Mathf.Abs(Vector3.Dot(hd, handT[sd].up)) < 0.95f ? handT[sd].up : handT[sd].forward);
                Blob(W + hd * 0.024f * K, hq, new Vector3(0.019f, 0.016f, 0.027f) * K, L.handColor);
                if (thumbA[sd] && thumbB[sd]) Blob((thumbA[sd].position + thumbB[sd].position) * 0.5f + hOff, hq, Vector3.one * 0.0095f * K, L.handColor);

                // ---- leg + shoe
                Vector3 A = upL[sd].position, Kn = lowL[sd].position, F = footT[sd].position;
                Vector3 Cl = Vector3.Lerp((A + F) * 0.5f, 2f * Kn - (A + F) * 0.5f, 0.8f);
                Tube(A, Cl, F, rl, L.legFlare, L.legsColor);
                var fr = footT[sd].rotation;
                Vector3 fUp = fr * Vector3.up, fFw = fr * Vector3.forward;
                float hs = 0.024f * K;
                Vector3 sc = F - fUp * (ankleH - hs) + fFw * 0.03f * K;
                Blob(sc, fr, new Vector3(0.032f, hs, 0.062f) * K, L.shoeColor);
            }
            limbMesh.Clear();
            limbMesh.SetVertices(lv); limbMesh.SetNormals(ln); limbMesh.SetColors(lc); limbMesh.SetTriangles(lt, 0, false);
            limbMesh.bounds = new Bounds(new Vector3(0, Ht * 0.5f, 0), Vector3.one * Ht * 2.5f);
        }
    }
}
