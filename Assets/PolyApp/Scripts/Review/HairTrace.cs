// [hair trace] 2026-11-23, user: "her hair still snaps, especially when she turns fast, like a spring - can you verify".
// READ-ONLY measurement for Claude: /hairtrace?who=<cast id>&from=&to=&fps=60&series=4[&collide=0 = without hair collisions]
// [&pushlog=<strand bone> = the largest push (cm) each hair capsule gave that strand's bones: which body part flicks it]
// Plays the script frame by frame (continuous spring simulation, like playback) and records every hair strand TIP in the
// HEAD's frame (so turning with the head does not count - only the hair's own swing). Per strand (longer than 8 cm):
//   peak_cms      fastest swing relative to the head (cm/s)
//   reversals     how many times the swing turns round (velocity flips) while it is moving > 12 cm/s = oscillation count
//   hz            reversals / 2 / seconds moving = how fast it oscillates (real long hair: ~0.7-1.5 Hz, a spring: 3+ Hz)
//   peak_acc      biggest acceleration relative to the head (m/s^2); a SNAP = a short spike far above the strand's median
//   snaps         frames whose acceleration is > 4 x the strand's median AND > 40 m/s^2 (times listed)
// Plus the head's turn speed per frame, and a few strands' swing (cm along their main axis) at 30 fps to read the shape.
// Restores the user's frame afterwards (the caller re-evaluates).
using System.Collections.Generic;
using UnityEngine;

namespace PolyApp.Review
{
    public static class HairTrace
    {
        public static object Run(Director director, ScriptModel model, Dictionary<string, string> q)
        {
            float F(string k, float d) => q.TryGetValue(k, out var s) && float.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : d;
            string who = q.TryGetValue("who", out var w0) ? w0 : null;
            var ch = string.IsNullOrEmpty(who) ? null : director.CharacterOf(who);
            if (ch == null) return new Dictionary<string, object> { { "error", "no character " + who } };
            float from = F("from", 0f), to = Mathf.Min(F("to", from + 2f), from + 8f), fps = Mathf.Clamp(F("fps", 60f), 20f, 120f), dt = 1f / fps;
            int series = Mathf.Clamp((int)F("series", 4f), 0, 8);
            var head = ch.Bone("Head"); if (head == null) return new Dictionary<string, object> { { "error", "no Head bone" } };
            // strand tips: Sec_ hair nodes without a Sec_ child
            var tips = new List<Transform>(); var lens = new List<float>();
            foreach (var t in ch.GetComponentsInChildren<Transform>(true))
            {
                if (!t.name.StartsWith("Sec_") || !t.name.Contains("Hair")) continue;
                bool hasSec = false; for (int i = 0; i < t.childCount; i++) if (t.GetChild(i).name.StartsWith("Sec_")) { hasSec = true; break; }
                if (hasSec) continue;
                tips.Add(t); lens.Add(0f);
            }
            int n = Mathf.FloorToInt((to - from) / dt) + 1, m = tips.Count;
            if (m == 0) return new Dictionary<string, object> { { "error", "no hair strands (Sec_ hair bones) on " + who } };
            var P = new Vector3[m, n]; var yaw = new float[n];
            bool noCol = q.TryGetValue("collide", out var cs) && cs == "0";   // diagnostics: run without hair collisions
            PolyApp.SecChains.DiagNoHairCollide = noCol;
            // diagnostics: &pushlog=<bone name> = the largest push (cm) each hair capsule gave that bone over the run
            // (0 head, 1 neck, 2 upper chest, 3 chest, 4 hips, 5-6 shoulders, 7-8 upper arms, 9-10 forearms, 11-12 hands, 13-14 thighs)
            string pushLog = q.TryGetValue("pushlog", out var pl) ? pl : null;
            if (!string.IsNullOrEmpty(pushLog))
            {
                var set = new HashSet<Transform>();
                foreach (var t in ch.GetComponentsInChildren<Transform>(true)) if (t.name == pushLog) for (var c = t; c != null && c.name.StartsWith("Sec_"); c = c.parent) set.Add(c);
                PolyApp.SecChains.DiagPushSet = set; PolyApp.SecChains.DiagPushLog = new float[24];
            }
            try {
            for (int i = 0; i < n; i++)
            {
                director.Evaluate(from + i * dt);
                Quaternion inv = Quaternion.Inverse(head.rotation); Vector3 hp = head.position;
                for (int s = 0; s < m; s++) P[s, i] = inv * (tips[s].position - hp);
                Vector3 f = head.forward; yaw[i] = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
                if (i == 0) for (int s = 0; s < m; s++) { float L = 0f; var c = tips[s]; while (c.parent != null && c.parent.name.StartsWith("Sec_")) { L += (c.position - c.parent.position).magnitude; c = c.parent; } lens[s] = L; }
            }
            } finally { PolyApp.SecChains.DiagNoHairCollide = false; }
            float[] pushOut = PolyApp.SecChains.DiagPushLog; PolyApp.SecChains.DiagPushLog = null; PolyApp.SecChains.DiagPushSet = null;
            // head turn speed
            float maxYawRate = 0f, maxYawT = from;
            for (int i = 1; i < n; i++) { float r = Mathf.Abs(Mathf.DeltaAngle(yaw[i - 1], yaw[i])) / dt; if (r > maxYawRate) { maxYawRate = r; maxYawT = from + i * dt; } }
            var rows = new List<(float len, Dictionary<string, object> d, int s)>();
            var allHz = new List<float>(); var allRev = new List<float>(); var allSnaps = new List<float>(); var allPeak = new List<float>(); var allAcc = new List<float>();
            for (int s = 0; s < m; s++)
            {
                if (lens[s] < 0.08f) continue;
                var v = new Vector3[n]; var a = new float[n];
                for (int i = 1; i < n; i++) v[i] = (P[s, i] - P[s, i - 1]) / dt;
                for (int i = 2; i < n; i++) a[i] = ((v[i] - v[i - 1]) / dt).magnitude;
                float peak = 0f, peakAcc = 0f; int rev = 0; float moving = 0f;
                for (int i = 1; i < n; i++) { float sp = v[i].magnitude; peak = Mathf.Max(peak, sp); if (sp > 0.12f) moving += dt; }
                for (int i = 2; i < n; i++)
                {
                    peakAcc = Mathf.Max(peakAcc, a[i]);
                    if (v[i].magnitude > 0.12f && v[i - 1].magnitude > 0.12f && Vector3.Dot(v[i], v[i - 1]) < 0f) rev++;
                }
                // reversals can also happen across a slow frame: count sign flips of the velocity along its main axis
                Vector3 ax = Vector3.zero; for (int i = 1; i < n; i++) { var vi = v[i]; if (Vector3.Dot(vi, ax) < 0) vi = -vi; ax += vi; }
                ax = ax.sqrMagnitude > 1e-8f ? ax.normalized : Vector3.right;
                int flips = 0; float lastSign = 0f;
                for (int i = 1; i < n; i++) { float c = Vector3.Dot(v[i], ax); if (Mathf.Abs(c) < 0.12f) continue; float sg = Mathf.Sign(c); if (lastSign != 0f && sg != lastSign) flips++; lastSign = sg; }
                rev = Mathf.Max(rev, flips);
                var acc = new List<float>(); for (int i = 2; i < n; i++) acc.Add(a[i]); acc.Sort(); float med = acc.Count > 0 ? acc[acc.Count / 2] : 0f;
                var snaps = new List<object>();
                for (int i = 2; i < n; i++) if (a[i] > 40f && a[i] > 4f * Mathf.Max(med, 1f)) { if (snaps.Count < 6) snaps.Add(Mathf.Round((from + i * dt) * 100f) / 100f); allSnaps.Add(1); }
                float hz = moving > 0.15f ? rev / 2f / moving : 0f;
                if (peak > 0.3f) { allHz.Add(hz); allRev.Add(rev); allPeak.Add(peak * 100f); allAcc.Add(peakAcc); }
                rows.Add((lens[s], new Dictionary<string, object> {
                    { "strand", tips[s].parent != null ? tips[s].parent.name : tips[s].name }, { "len_cm", Mathf.Round(lens[s] * 1000f) / 10f },
                    { "peak_cms", Mathf.Round(peak * 100f) }, { "reversals", rev }, { "hz", Mathf.Round(hz * 10f) / 10f },
                    { "peak_acc", Mathf.Round(peakAcc) }, { "median_acc", Mathf.Round(med * 10f) / 10f }, { "snaps_at", snaps } }, s));
            }
            rows.Sort((x, y) => y.len.CompareTo(x.len));
            float Med(List<float> l) { if (l.Count == 0) return 0f; l.Sort(); return l[l.Count / 2]; }
            var outRows = new List<object>(); foreach (var r in rows) if (outRows.Count < 14) outRows.Add(r.d);
            var ser = new List<object>();
            for (int k = 0; k < Mathf.Min(series, rows.Count); k++)
            {
                int s = rows[k * Mathf.Max(1, rows.Count / Mathf.Max(1, series))].s;
                Vector3 p0 = P[s, 0], ax = Vector3.zero;
                for (int i = 0; i < n; i++) { var d = P[s, i] - p0; if (Vector3.Dot(d, ax) < 0) d = -d; ax += d; }
                ax = ax.sqrMagnitude > 1e-8f ? ax.normalized : Vector3.right;
                var vals = new List<object>(); int stepK = Mathf.Max(1, Mathf.RoundToInt(fps / 30f));
                for (int i = 0; i < n; i += stepK) vals.Add(Mathf.Round(Vector3.Dot(P[s, i] - p0, ax) * 1000f) / 10f);
                ser.Add(new Dictionary<string, object> { { "strand", tips[s].parent != null ? tips[s].parent.name : tips[s].name }, { "cm_every_1_30s", vals } });
            }
            return new Dictionary<string, object> {
                { "who", who }, { "from", from }, { "to", to }, { "fps", fps }, { "strands", m }, { "long_strands", rows.Count },
                { "head_max_turn_deg_s", Mathf.Round(maxYawRate) }, { "head_max_turn_at", Mathf.Round(maxYawT * 100f) / 100f },
                { "median_hz", Mathf.Round(Med(allHz) * 10f) / 10f }, { "median_reversals", Med(allRev) }, { "median_peak_cms", Mathf.Round(Med(allPeak)) },
                { "median_peak_acc", Mathf.Round(Med(allAcc)) }, { "snap_frames", allSnaps.Count },
                { "longest", outRows }, { "series", ser }, { "push_cm_by_capsule", pushOut != null ? (object)System.Array.ConvertAll(pushOut, x => Mathf.Round(x * 10f) / 10f) : null },
                { "read_me", "Tips measured in the head's frame. Real long hair after a fast turn: one or two slow swings (~0.7-1.5 Hz), no spikes. A spring: 3+ Hz, many reversals, overshoot. A snap: acceleration spikes (snaps_at)." } };
        }
    }
}
