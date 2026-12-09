// Shot codes, ported from Polybox Studio (07b_shotcodes.js): the writer's panel camera grammar as real cameras.
// {"do": "shot", "code": "D1-OTS - L1", "who": ["noa", "mia"]}  (who order = foreground first)
// BASES  S SS SSSL SSSR SQL SQR (+1-4) · D1 D1-OTS D1-F D1-B (+2-4, -R) · G (+3-4) · X1-HAND X1-CROWN X1-BODY X1-OBJECT X1-FLY
//        C1 (-HAND -EYES -FACE -FEET -CHEST) · C2 · W1 W2 W3 · POV
// MODS   H1-H3 L1-L3 · LEFT RIGHT CENTER · DUTCH LEVEL · FLIP · TIGHT LOOSE
//        moves: PUSH PULL ORBITL ORBITR CRANEUP CRANEDOWN TRACKL TRACKR ZOOMIN ZOOMOUT HANDHELD · SLOW FAST
// The camera is solved every frame: facing code -> camera direction, H/L -> elevation, size 1-4 -> crop, rule-of-thirds
// screen anchors fixed by a small least-squares solve for the camera position. Moves and a small dutch ride on top.
// Body landmarks come from the Director's analytic skeleton estimate (feet, hips, eyes), so it works sitting too.
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

namespace PolyApp
{
    public static class CameraCodes
    {
        public class Code
        {
            public string raw, baseK = "S", face = "S", variant = "", part = "", elev, posMod;
            public int size = 3; public bool rev; public float speed = 1;
            public readonly HashSet<string> mods = new HashSet<string>();
            public readonly List<string> moves = new List<string>();
            public readonly List<string> warn = new List<string>();
        }

        public static readonly Dictionary<string, float> FACE = new Dictionary<string, float> { { "S", 0 }, { "SS", 180 }, { "SSSL", 90 }, { "SSSR", -90 }, { "SQL", 35 }, { "SQR", -35 } };
        public static readonly Dictionary<string, float> ELEV = new Dictionary<string, float> { { "H1", 14 }, { "H2", 32 }, { "H3", 76 }, { "L1", -10 }, { "L2", -24 }, { "L3", -34 } };
        public static readonly float[] FOV_S = { 0, 24, 28, 32, 38 }, FOV_D1 = { 0, 30, 32, 36, 40 }, FOV_G = { 0, 38, 38, 42, 46 }, FOV_W = { 0, 44, 50, 52 };
        public const float FOV_X1 = 74, FOV_C = 26, FOV_POV = 62;
        static readonly HashSet<string> MOVES = new HashSet<string> { "PUSH", "PULL", "ORBITL", "ORBITR", "CRANEUP", "CRANEDOWN", "TRACKL", "TRACKR", "ZOOMIN", "ZOOMOUT", "HANDHELD" };
        static readonly Regex IGNORE = new Regex(@"^(E1|E2|NPC[123]|F[123]|N1|O|T|TL|TR|R1|IB|V|K|SILHOUETTE|TOUCHING|STEP|STEPS|PACES|FAR|FULL|FILLING|DOMINANT|B[1-9]|>.*)$");
        static readonly Regex RS = new Regex(@"^(SSSL|SSSR|SQL|SQR|SS|S)([1-4])?$"), RD = new Regex(@"^D1(?:-(OTS|F|B))?(?:-?([2-4]))?(-R)?$"),
            RG = new Regex(@"^G([3-9])?$"), RX = new Regex(@"^X1-(HAND|CROWN|BODY|OBJECT|FLY)$"), RC = new Regex(@"^C1(?:-(HAND|HANDL|HANDR|EYES|FACE|FEET|CHEST))?$"),
            RW = new Regex(@"^W([1-3])?$"), RMOD = new Regex(@"^(DUTCH|LEVEL|FLIP|TIGHT|LOOSE|DOF0|DOF\+|LOWER|UPPER)$"), RSPLIT = new Regex(@"\s+-\s+|\s*·\s*");

        public static Code Parse(string rawIn)
        {
            string s = Regex.Replace(rawIn ?? "", @"[\[\]`]", "").Trim().ToUpperInvariant();
            var R = new Code { raw = s };
            var parts = new List<string>();
            foreach (var p in RSPLIT.Split(s)) { var q = p.Trim(); if (q.Length > 0) parts.Add(q); }
            string b = parts.Count > 0 ? parts[0] : "S"; if (parts.Count > 0) parts.RemoveAt(0);
            var bw = b.Split((char[])null, System.StringSplitOptions.RemoveEmptyEntries); b = bw.Length > 0 ? bw[0] : "S";
            for (int i = 1; i < bw.Length; i++) parts.Add(bw[i]);
            Match m;
            if ((m = RS.Match(b)).Success) { R.baseK = "S"; R.face = m.Groups[1].Value; R.size = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 3; }
            else if ((m = RD.Match(b)).Success) { R.baseK = "D1"; R.variant = m.Groups[1].Success ? m.Groups[1].Value : ""; R.size = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 3; R.rev = m.Groups[3].Success; }
            else if ((m = RG.Match(b)).Success) { R.baseK = "G"; R.size = m.Groups[1].Success ? Mathf.Min(4, int.Parse(m.Groups[1].Value)) : 3; }
            else if ((m = RX.Match(b)).Success) { R.baseK = "X1"; R.variant = m.Groups[1].Value; }
            else if ((m = RC.Match(b)).Success) { R.baseK = "C1"; R.part = m.Groups[1].Success ? m.Groups[1].Value : "HAND"; }
            else if (b == "C2") R.baseK = "C2";
            else if ((m = RW.Match(b)).Success) { R.baseK = "W"; R.size = m.Groups[1].Success ? int.Parse(m.Groups[1].Value) : 2; }
            else if (b == "POV") R.baseK = "POV";
            else R.warn.Add($"unknown shot code \"{b}\", using S3");
            foreach (var p in parts)
                foreach (var w in p.Split((char[])null, System.StringSplitOptions.RemoveEmptyEntries))
                {
                    if (ELEV.ContainsKey(w)) R.elev = w;
                    else if (w == "LEFT" || w == "RIGHT" || w == "CENTER" || w == "CENTRE") R.posMod = w == "CENTRE" ? "CENTER" : w;
                    else if (MOVES.Contains(w)) R.moves.Add(w);
                    else if (w == "SLOW") R.speed = .55f; else if (w == "FAST") R.speed = 1.7f;
                    else if (RMOD.IsMatch(w)) R.mods.Add(w);
                    else if (!IGNORE.IsMatch(w)) R.warn.Add($"shot code part \"{w}\" is not used for video");
                }
            return R;
        }
    }

    public partial class CameraRig
    {
        struct Body { public string id; public float H, f; public Vector3 head, eye, top, chest, waist, feet; }

        Body BodyOf(string id, float t)
        {
            dir.BodyAt(id, t, out var feet, out var hips, out var eye, out var yaw, out var H);
            var back = new Vector3(Mathf.Sin(yaw * DEG), 0, Mathf.Cos(yaw * DEG)) * (-.05f * H);
            return new Body
            {
                id = id, H = H, f = yaw * DEG, eye = eye, head = eye - Vector3.up * .09f * H, top = eye + Vector3.up * .11f * H + back, // crown of the hair (Noa: eyes + .2 m, a bit behind the face)
                chest = hips + Vector3.up * .18f * H, waist = hips + Vector3.up * .03f * H, feet = new Vector3(hips.x, feet.y, hips.z),
            };
        }

        static Vector3 ScCrop(Body B, int size) => size >= 4 ? B.feet : size == 3 ? B.waist : size == 2 ? B.chest : B.head;
        static readonly float[] SC_TOPY = { 0, 1.0f, .84f, .8f, .82f }, SC_CROPY = { 0, -.75f, -1, -1, -.92f };

        struct Anchor { public Vector3 p; public float? x, y; public float w; public float? wx, wy; }

        // basis exactly as Polybox (three.js): r = f x up, u = r x f. Same world geometry; the screen is mirrored in Unity,
        // so LEFT / RIGHT / TRACK / ORBIT are flipped below to keep their on-screen meaning.
        static void Basis(Vector3 fwd, out Vector3 f, out Vector3 r, out Vector3 u)
        {
            f = fwd.normalized; r = Vector3.Cross(f, Vector3.up); if (r.sqrMagnitude < 1e-6f) r = Vector3.right; r.Normalize(); u = Vector3.Cross(r, f).normalized;
        }

        Vector3 ScSolve(Vector3 fwd, float fovV, List<Anchor> anchors)
        {
            Basis(fwd, out var f, out var r, out var u);
            float tv = Mathf.Tan(fovV * DEG / 2), th = tv * aspect;
            double[,] M = { { 1e-4, 0, 0 }, { 0, 1e-4, 0 }, { 0, 0, 1e-4 } }; double[] b = { 0, 0, 0 };
            void Add(Vector3 a, Vector3 P, float w)
            {
                double rhs = Vector3.Dot(a, P); double[] A = { a.x, a.y, a.z };
                for (int i = 0; i < 3; i++) { for (int j = 0; j < 3; j++) M[i, j] += w * A[i] * A[j]; b[i] += w * A[i] * rhs; }
            }
            foreach (var q in anchors)
            {
                if (q.x.HasValue) Add(r - f * (q.x.Value * th), q.p, q.wx ?? q.w);
                if (q.y.HasValue) Add(u - f * (q.y.Value * tv), q.p, q.wy ?? q.w);
            }
            double Det(double[,] m) => m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1]) - m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0]) + m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);
            double D = Det(M); if (System.Math.Abs(D) < 1e-12) D = 1e-9;
            double[,] Col(int k) { var c = (double[,])M.Clone(); for (int i = 0; i < 3; i++) c[i, k] = b[i]; return c; }
            return new Vector3((float)(Det(Col(0)) / D), (float)(Det(Col(1)) / D), (float)(Det(Col(2)) / D));
        }

        Vector3 ScProject(Vector3 C, Vector3 fwd, float fovV, Vector3 P)
        {
            Basis(fwd, out var f, out var r, out var u); var d = P - C; float z = Vector3.Dot(d, f); if (Mathf.Abs(z) < 1e-3f) z = 1e-3f; float tv = Mathf.Tan(fovV * DEG / 2);
            return new Vector3(Vector3.Dot(d, r) / z / (tv * aspect), Vector3.Dot(d, u) / z / tv, z);
        }

        static Vector3 ScDir(float yaw, float elev) { float p = elev * DEG; return new Vector3(-Mathf.Sin(yaw) * Mathf.Cos(p), -Mathf.Sin(p), -Mathf.Cos(yaw) * Mathf.Cos(p)); }

        List<string> ScWho(CamShot c, float t)
        {
            var ids = new List<string>();
            if (c.targets != null && c.targets.Count > 0) { foreach (var id in c.targets) if (dir.HasCast(id)) ids.Add(id); return ids; }
            if (c.target != null && dir.HasCast(c.target)) { ids.Add(c.target); return ids; }
            string sp = null;
            foreach (var l in model.lines) if (c.T >= l.start - .05f && c.T <= l.end && dir.HasCast(l.who) && dir.VisibleAt(l.who, t)) sp = l.who;
            if (sp == null) foreach (var cd in model.cast) if (cd.narrator && dir.HasCast(cd.id)) { sp = cd.id; break; }
            if (sp == null) sp = dir.FirstCastId;
            if (sp != null) ids.Add(sp);
            return ids;
        }

        struct Line180 { public float ux, uz, nx, nz, dist; }
        static Line180 ScLine(Vector3 A, Vector3 B, bool flip)
        {
            float ax = B.x - A.x, az = B.z - A.z, L = Mathf.Sqrt(ax * ax + az * az); if (L < 1e-6f) L = 1;
            float nx = -az / L, nz = ax / L; if (nz < 0 || (Mathf.Abs(nz) < 1e-3f && nx < 0)) { nx = -nx; nz = -nz; } if (flip) { nx = -nx; nz = -nz; }
            return new Line180 { ux = ax / L, uz = az / L, nx = nx, nz = nz, dist = L };
        }

        bool ScClear(CamShot c, string subj, float yaw, float elev, float span, float fov, List<string> exclude)
        {
            float t0 = c.T + .3f; var b = BodyOf(subj, t0); var E = new Vector3(b.feet.x, b.feet.y + .8f * b.H, b.feet.z); var fwd = ScDir(yaw, elev);
            float d = (span * b.H / 2) / Mathf.Tan(fov * DEG / 2); var C = E - fwd * d;
            foreach (var o in dir.CastIds)
            {
                if (o == subj || exclude.Contains(o) || !dir.VisibleAt(o, t0)) continue;
                dir.BodyAt(o, t0, out var p, out _, out _, out _, out var oh); float r = .18f * oh / 1.6f * 1.4f + .05f;
                float ax = E.x - C.x, az = E.z - C.z, L2 = ax * ax + az * az; if (L2 < 1e-6f) L2 = 1; float u = ((p.x - C.x) * ax + (p.z - C.z) * az) / L2;
                if (u < .02f || u > .97f) continue;
                if (new Vector2(C.x + ax * u - p.x, C.z + az * u - p.z).magnitude < r) return false;
            }
            return true;
        }

        float ScYawOff(CamShot c, string subj, float yaw, float elev, float span, float fov, List<string> who)
        {
            if (c.yoDone) return c.yo; c.yoDone = true; c.yo = 0;
            foreach (var o in new[] { 0, .3f, -.3f, .6f, -.6f, .9f, -.9f, 1.25f, -1.25f }) if (ScClear(c, subj, yaw + o, elev, span, fov, who)) { c.yo = o; break; }
            return c.yo;
        }

        float LockF(string id, CamShot c) { dir.BodyAt(id, c.T + .3f, out _, out _, out _, out var y, out _); return y * DEG; }

        CamPose? CodePose(CamShot c, float t)
        {
            var K = c.code; bool flip = K.mods.Contains("FLIP"); float fov = c.fov;
            Vector3 fwd = Vector3.zero; bool hasFwd = false; var anchors = new List<Anchor>(); var focus = new List<Body>();
            var whoIds = ScWho(c, t); var Bs = new List<Body>(); foreach (var id in whoIds) Bs.Add(BodyOf(id, t));
            float? elev = K.elev != null ? CameraCodes.ELEV[K.elev] : (float?)null;
            float tight = K.mods.Contains("TIGHT") ? .85f : K.mods.Contains("LOOSE") ? 1.18f : 1;
            // on-screen LEFT / RIGHT (Unity's screen is mirrored relative to the three.js basis, so the sign flips)
            float? sxPos = K.posMod == "LEFT" ? .36f : K.posMod == "RIGHT" ? -.36f : K.posMod == "CENTER" ? 0 : (float?)null;
            if (Bs.Count == 0 && K.baseK != "W" && K.baseK != "C2") return null;
            var A = Bs.Count > 0 ? Bs[0] : default;

            if (K.baseK == "S")
            {
                if (fov <= 0) fov = CameraCodes.FOV_S[K.size] * tight * (elev.HasValue && elev.Value < 0 && K.size >= 3 ? 1.45f : 1);
                float yaw = LockF(A.id, c) + CameraCodes.FACE[K.face] * DEG;
                float[] spans = { 0, .16f, .34f, .56f, 1.1f };
                yaw += ScYawOff(c, A.id, yaw, elev ?? 0, spans[K.size], fov, whoIds);
                fwd = ScDir(yaw, elev ?? (K.size >= 4 ? 3 : 0)); hasFwd = true;
                float sx = sxPos ?? (K.face == "SSSL" ? .3f : K.face == "SSSR" ? -.3f : K.face == "SQL" ? .16f : K.face == "SQR" ? -.16f : 0);
                anchors.Add(new Anchor { p = A.top, y = SC_TOPY[K.size], w = 1 });
                anchors.Add(new Anchor { p = ScCrop(A, K.size), y = SC_CROPY[K.size], w = 1 });
                anchors.Add(new Anchor { p = A.eye, x = sx, w = 1 });
                focus.Add(A);
            }
            else if (K.baseK == "D1")
            {
                if (Bs.Count < 2) { var c2 = c.Clone(); c2.code = CameraCodes.Parse("S" + K.size); return CodePose(c2, t); }
                var P0 = Bs[0]; var P1 = Bs[1]; if (K.rev) { var x = P0; P0 = P1; P1 = x; }
                var ln = ScLine(P0.head, P1.head, flip); int size = K.variant == "OTS" ? 3 : K.size;
                if (fov <= 0) fov = (K.variant == "OTS" ? 30 : CameraCodes.FOV_D1[size]) * tight;
                float fA = LockF(P0.id, c), fB = LockF(P1.id, c);
                bool faceEach = Mathf.Cos(fA - Mathf.Atan2(P1.head.x - P0.head.x, P1.head.z - P0.head.z)) > .6f && Mathf.Cos(fB - Mathf.Atan2(P0.head.x - P1.head.x, P0.head.z - P1.head.z)) > .6f;
                float away = Mathf.Atan2(-ln.ux, -ln.uz), side = Mathf.Atan2(ln.nx, ln.nz), yaw;
                if (K.variant == "OTS") yaw = away + WrapA(side - away) * .2f;
                else if (K.variant == "F") { yaw = fA; yaw += WrapA(side - yaw) * .2f; }
                else if (K.variant == "B") { yaw = fA + Mathf.PI; yaw += WrapA(side - yaw) * .2f; }
                else yaw = faceEach ? side : away + WrapA(side - away) * .62f;
                float natural = Mathf.Atan2(P0.eye.y - P1.eye.y, Mathf.Max(.5f, ln.dist)) / DEG * .5f;
                fwd = ScDir(yaw, elev ?? Mathf.Clamp(natural, -12, 12)); hasFwd = true;
                var C0 = P0.eye - fwd * 2.2f * P0.H; var g0 = ScProject(C0, fwd, fov, P0.eye); var g1 = ScProject(C0, fwd, fov, P1.eye); float s = g0.x <= g1.x ? -1 : 1;
                if (K.variant == "OTS")
                {
                    float H0 = P0.H; var C = P0.head + new Vector3(-ln.ux * .3f * H0 + ln.nx * .13f * H0, 0, -ln.uz * .3f * H0 + ln.nz * .13f * H0); C.y = P0.eye.y + .03f * H0;
                    float dist = Vector3.Distance(C, P1.eye), f0 = 2 * Mathf.Atan((P1.H * .7f / 2) / dist) / DEG; fov = c.fov > 0 ? c.fov : Mathf.Clamp(f0 * tight, 18, 48);
                    var look = P1.eye - Vector3.up * .06f * P1.H; var fw = (look - C).normalized; Basis(fw, out _, out var r, out _);
                    var g = ScProject(C, fw, fov, P0.head); float sgn = g.x >= 0 ? 1 : -1;
                    look += r * (sgn * dist * Mathf.Tan(fov * DEG / 2) * aspect * .22f);
                    return ScFinish(c, t, C, (look - C).normalized, fov, new List<Body> { P1 }, P1.eye);
                }
                else if (faceEach && K.variant == "")
                {
                    anchors.Add(new Anchor { p = P0.eye, x = s * .38f, y = .3f, w = 1, wx = 3, wy = .7f });
                    anchors.Add(new Anchor { p = P1.eye, x = -s * .38f, w = 3 });
                    anchors.Add(new Anchor { p = ScCrop(P0, size), y = SC_CROPY[size], w = .3f });
                }
                else
                {
                    anchors.Add(new Anchor { p = P0.eye, x = s * .36f, y = size == 2 ? .2f : .32f, w = 1, wx = 3, wy = .7f });
                    anchors.Add(new Anchor { p = ScCrop(P0, size), y = SC_CROPY[size], w = .4f });
                    anchors.Add(new Anchor { p = P1.eye, x = -s * .32f, w = 3 });
                }
                focus.Add(P0); focus.Add(P1);
            }
            else if (K.baseK == "G")
            {
                if (Bs.Count < 2) { var c2 = c.Clone(); c2.code = CameraCodes.Parse("S" + K.size); return CodePose(c2, t); }
                var B1 = Bs[0]; float cx = 0, cz = 0; for (int i = 1; i < Bs.Count; i++) { cx += Bs[i].head.x; cz += Bs[i].head.z; }
                cx /= Bs.Count - 1; cz /= Bs.Count - 1; var far = Bs[Bs.Count - 1];
                var ln = ScLine(B1.head, new Vector3(cx, 0, cz), flip); float away = Mathf.Atan2(-ln.ux, -ln.uz), side = Mathf.Atan2(ln.nx, ln.nz);
                if (fov <= 0) fov = CameraCodes.FOV_G[K.size] * tight; fwd = ScDir(away + WrapA(side - away) * .45f, elev ?? 6); hasFwd = true;
                var C0 = B1.eye - fwd * 2.5f * B1.H; float s = ScProject(C0, fwd, fov, B1.eye).x <= ScProject(C0, fwd, fov, far.eye).x ? -1 : 1;
                anchors.Add(new Anchor { p = B1.eye, x = s * .4f, y = .3f, w = 1, wx = 3, wy = .7f });
                anchors.Add(new Anchor { p = ScCrop(B1, K.size), y = SC_CROPY[K.size], w = .3f });
                anchors.Add(new Anchor { p = far.eye, x = -s * .36f, w = 3 });
                for (int i = 1; i < Bs.Count - 1; i++) anchors.Add(new Anchor { p = Bs[i].eye, x = 0, w = .6f });
                focus.AddRange(Bs);
            }
            else if (K.baseK == "X1")
            {
                if (fov <= 0) fov = CameraCodes.FOV_X1; float S = A.H; var F = new Vector3(Mathf.Sin(A.f), 0, Mathf.Cos(A.f));
                if (K.variant == "CROWN")
                {
                    float hx = -Mathf.Sin(LockF(A.id, c)), hz = -Mathf.Cos(LockF(A.id, c));
                    bool hasP = Bs.Count > 1; Body P = hasP ? Bs[1] : default;
                    if (hasP) { var ln = ScLine(A.head, P.head, flip); hx = ln.nx * .8f - ln.ux * .6f; hz = ln.nz * .8f - ln.uz * .6f; float L = Mathf.Sqrt(hx * hx + hz * hz); if (L < 1e-6f) L = 1; hx /= L; hz /= L; }
                    float hgt = elev.HasValue ? Mathf.Clamp(Mathf.Tan(elev.Value * DEG) * .45f, .3f, 1.6f) : 1;
                    var C = A.top + new Vector3(hx * .11f * S, .11f * S * hgt, hz * .11f * S); var look = hasP ? Vector3.Lerp(A.top, P.eye, .55f) : A.chest;
                    return ScFinish(c, t, C, (look - C).normalized, fov, Bs, null);
                }
                if (K.variant == "BODY")
                {
                    var C = A.feet + F * .42f * S; C.y = Mathf.Max(.12f, .06f * S);
                    return ScFinish(c, t, C, (A.eye - C).normalized, fov, new List<Body> { A }, null);
                }
                { // HAND / OBJECT / FLY: no hand tracking here -> a reaching-hand point in front of the chest
                    var hand = A.chest + F * .3f * S; var C = hand + F * (K.variant == "FLY" ? .6f : .11f) * S + Vector3.up * .03f * S;
                    var look = Vector3.Lerp(A.eye, hand, .5f); return ScFinish(c, t, C, (look - C).normalized, fov, new List<Body> { A }, null);
                }
            }
            else if (K.baseK == "C1")
            {
                if (fov <= 0) fov = CameraCodes.FOV_C; float S = A.H; var F = new Vector3(Mathf.Sin(A.f), 0, Mathf.Cos(A.f));
                var part = K.part == "EYES" || K.part == "FACE" ? A.eye : K.part == "FEET" ? A.feet + Vector3.up * .05f * S : K.part == "CHEST" ? A.chest : A.chest + F * .2f * S - Vector3.up * .1f * S;
                float span = K.part == "EYES" ? .06f * S : K.part == "FACE" ? .12f * S : .1f * S;
                float yaw = LockF(A.id, c) + (CameraCodes.FACE.TryGetValue(K.face, out var fd) && fd != 0 ? fd : 30) * DEG;
                var fw = ScDir(yaw, elev ?? (K.part == "FEET" ? 20 : 8)); float d = span / Mathf.Tan(fov * DEG / 2);
                return ScFinish(c, t, part - fw * d, fw, fov, new List<Body> { A }, part);
            }
            else if (K.baseK == "C2")
            {
                var tg = NameTgt(c.target, t); if (!tg.ok) return null; var P = tg.p + Vector3.up * (tg.isChar ? tg.h * .5f : .5f);
                if (fov <= 0) fov = CameraCodes.FOV_C; var fw = ScDir((c.yaw ?? 25) * DEG, elev ?? 24); float d = Mathf.Max(.35f, .55f) / Mathf.Tan(fov * DEG / 2);
                return ScFinish(c, t, P - fw * d, fw, fov, new List<Body>(), P);
            }
            else if (K.baseK == "W")
            {
                var tg = c.targetPoint.HasValue ? new Tgt { ok = true, p = c.targetPoint.Value } : NameTgt(c.target, t);
                var P = (tg.ok ? new Vector3(tg.p.x, tg.p.y, tg.p.z) : Vector3.zero) + Vector3.up * 1.2f; if (fov <= 0) fov = CameraCodes.FOV_W[K.size];
                float[] dists = { 0, 7, 16, 38 }, els = { 0, 6, 12, 18 };
                var fw = ScDir((c.yaw ?? 15) * DEG, elev ?? els[K.size]); var C = P - fw * dists[K.size]; C.y = Mathf.Max(C.y, .6f);
                return ScFinish(c, t, C, (P - C).normalized, fov, new List<Body>(), P);
            }
            else if (K.baseK == "POV")
            {
                Vector3? L = null;
                if (Bs.Count > 1) L = Bs[1].eye; else if (c.target != null && c.target != A.id) { var tg = NameTgt(c.target, t); if (tg.ok) L = tg.p + Vector3.up * tg.h * .8f; }
                var F = new Vector3(Mathf.Sin(A.f), 0, Mathf.Cos(A.f)); var C = A.eye + F * .1f * A.H; var look = L ?? C + F * 3 - Vector3.up * .3f;
                if (fov <= 0) fov = CameraCodes.FOV_POV; var rest = new List<Body>(); for (int i = 1; i < Bs.Count; i++) rest.Add(Bs[i]);
                return ScFinish(c, t, C, (look - C).normalized, fov, rest, null);
            }
            if (!hasFwd) return null;
            var Cs = ScSolve(fwd, fov, anchors);
            if (K.baseK == "S" && elev.HasValue && elev.Value < 0)
            {
                float minY = K.elev == "L3" ? .15f : .35f, e = elev.Value, yaw0 = Mathf.Atan2(-fwd.x, -fwd.z);
                while (Cs.y < minY && e < -2) { e += 3; fwd = ScDir(yaw0, e); Cs = ScSolve(fwd, fov, anchors); }
            }
            if (focus.Count > 1)
                for (int i = 0; i < 6; i++) // everyone in the shot must be inside the frame (9:16 is narrow): widen until they are
                {
                    bool bad = false;
                    foreach (var B in focus) { var q = ScProject(Cs, fwd, fov, B.eye); if (q.z < .3f || Mathf.Abs(q.x) > .82f || Mathf.Abs(q.y) > .9f) { bad = true; break; } }
                    if (!bad) break; fov = Mathf.Min(80, fov * 1.2f); Cs = ScSolve(fwd, fov, anchors);
                }
            return ScFinish(c, t, Cs, fwd, fov, focus, null);
        }

        CamPose ScFinish(CamShot c, float t, Vector3 C, Vector3 fwd, float fov, List<Body> focus, Vector3? focusPt)
        {
            var K = c.code; float minY = K.elev != null && K.elev.StartsWith("L") ? (K.elev == "L3" ? .15f : .35f) : .12f; if (C.y < minY) C.y = minY;
            var look = C + fwd * 4;
            float k = EaseIO((t - c.T) / Mathf.Max(.3f, c.codeDur)) * K.speed;
            var tgt = focusPt ?? (focus.Count > 0 ? focus[0].eye : look);
            foreach (var mv in K.moves)
            {
                float d = Vector3.Distance(C, tgt); if (d < 1e-4f) d = 1;
                if (mv == "PUSH" || mv == "PULL") C += fwd * ((mv == "PUSH" ? .22f : -.22f) * d * k);
                else if (mv == "ORBITL" || mv == "ORBITR")
                {
                    float a = (mv == "ORBITL" ? 1 : -1) * 28 * k; var q = Quaternion.AngleAxis(a, Vector3.up); // +angle moves the camera toward screen-left in Unity
                    C = tgt + q * (C - tgt); look = tgt + q * (look - tgt);
                }
                else if (mv == "CRANEUP" || mv == "CRANEDOWN") C.y += (mv == "CRANEUP" ? .35f : -.25f) * d * k;
                else if (mv == "TRACKL" || mv == "TRACKR")
                {
                    var r = Vector3.Cross(Vector3.up, fwd).normalized * ((mv == "TRACKR" ? .25f : -.25f) * d * k); C += r; look += r; // screen right in Unity
                }
                else if (mv == "ZOOMIN") fov *= 1 - .22f * k; else if (mv == "ZOOMOUT") fov *= 1 + .22f * k;
            }
            if (K.moves.Contains("CRANEUP") || K.moves.Contains("CRANEDOWN") || K.moves.Contains("ORBITL") || K.moves.Contains("ORBITR")) look = tgt;
            if (K.moves.Contains("HANDHELD")) { C.x += Noise1(t * 1.7f) * .03f; C.y += Noise1(t * 1.3f + 4) * .025f; look.x += Noise1(t * 1.1f + 9) * .04f; }
            float dd = codeDutch; float roll = K.mods.Contains("LEVEL") ? 0 : K.mods.Contains("DUTCH") ? 11 : dd; float sgn = c.idx % 2 == 1 ? -1 : 1;
            return new CamPose { pos = C, look = look, fov = Mathf.Clamp(fov, 8, 110), roll = c.roll != 0 ? c.roll : roll * sgn, subject = tgt };
        }
    }
}
