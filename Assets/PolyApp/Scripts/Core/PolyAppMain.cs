// PolyApp main: the app window (runs in the Unity Editor's Play mode).
// Left: live preview. Right: script, playback, voices, look, export.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace PolyApp
{
    public class PolyAppMain : MonoBehaviour
    {
        // scene objects
        Camera renderCam, screenCam;
        Volume volume;
        OverlayUI overlay;
        PreviewAudio previewAudio;
        Transform worldRoot, castRoot;
        RenderTexture previewRT;

        // state
        ScriptModel model;
        PolyWorld world; string worldKey;
        readonly Dictionary<string, PolyCharacter> chars = new Dictionary<string, PolyCharacter>();
        readonly Director director = new Director();
        AudioClip musicClip; string musicPath;
        float t; bool playing;
        float lastEvalT = -1; int dirtyFrames = 4;
        public void MarkDirty() { dirtyFrames = 4; }
        string scriptText = "", scriptPath = "", status = "", error = "";
        bool hqPreview;
        Vector2 scrollPanel, scrollScript;
        string[] scriptFiles = new string[0];
        List<(string id, string name)> voices;
        string lookOverride = "";
        bool voicesLoading;

        // jobs
        bool busy; string busyMsg = ""; float busyFrac;
        ExportJob exportJob;

        // Claude link: a script written to Documents/PolyApp/Scripts/_live.json is loaded automatically
        string livePath; DateTime liveStamp; float livePoll;

        const string PrefScript = "polyapp.lastScript";

        // ---------------- setup ----------------
        void Start()
        {
            LoadExportPrefs();
            Application.targetFrameRate = 60;
            Application.runInBackground = true;
            link = new PolyLink { Handler = HandleLink };
            link.Start();
            FlowDropbox.EnsureRunning();   // [flow] Google Flow drop-box (tools/flow-dropbox), started once in the background
            QualitySettings.vSyncCount = 0;

            var camGo = new GameObject("PolyCam");
            camGo.transform.SetParent(transform, false);
            renderCam = camGo.AddComponent<Camera>();
            renderCam.nearClipPlane = 0.03f; renderCam.farClipPlane = 400f;
            renderCam.allowHDR = true; renderCam.allowMSAA = true;
            renderCam.clearFlags = CameraClearFlags.Skybox;
            var data = renderCam.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
            data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            data.antialiasingQuality = AntialiasingQuality.Medium;
            data.renderShadows = true;
            camGo.AddComponent<AudioListener>();
            Looks.SetTarget(renderCam); // the look's full-screen pass only on the shot camera (never over the UI)

            var scrGo = new GameObject("ScreenCam");
            scrGo.transform.SetParent(transform, false);
            screenCam = scrGo.AddComponent<Camera>();
            screenCam.clearFlags = CameraClearFlags.SolidColor;
            screenCam.backgroundColor = new Color(0.08f, 0.08f, 0.1f);
            screenCam.cullingMask = 0; screenCam.depth = -10;
            var sd = screenCam.GetUniversalAdditionalCameraData(); sd.renderPostProcessing = false; sd.renderShadows = false;

            var volGo = new GameObject("Look");
            volGo.transform.SetParent(transform, false);
            volume = volGo.AddComponent<Volume>(); volume.isGlobal = true; volume.priority = 0;

            // Captions / titles / fade: drawn by an overlay camera stacked on the shot camera, AFTER its post-processing, so
            // shallow focus, motion blur, bloom and the VHS pass never blur or smear the text. The overlay camera uses the
            // plain "UI" renderer (index 1, no VHS feature; created by PolyAppSetup). Falls back to the old way if missing.
            overlay = OverlayUI.Create(SetupUiCamera() ?? renderCam);
            previewAudio = new GameObject("PreviewAudio").AddComponent<PreviewAudio>();
            previewAudio.transform.SetParent(transform, false);

            worldRoot = new GameObject("World").transform; worldRoot.SetParent(transform, false);
            castRoot = new GameObject("Cast").transform; castRoot.SetParent(transform, false);

            director.Overlay = overlay; director.Volume = volume;
            SetupReview();
            SetupPoseEditor();
            SetupPaintStudio();
            SetupFaceTuner();   // [face tuner]

            livePath = Path.Combine(PolyPaths.Scripts, "_live.json");
            LoadVoiceListFromDisk();
            RefreshVoices();
            RefreshScriptList();
            StartCoroutine(CleanVoiceCacheLater()); // [voice cache] unused takes older than 7 days go

            // open the last script, else the bundled sample
            string last = PlayerPrefs.GetString(PrefScript, "");
            if (!string.IsNullOrEmpty(last) && File.Exists(last)) OpenScript(last);
            else
            {
                var sample = Path.Combine(PolyPaths.Content, "Scripts", "hello_there.json");
                if (File.Exists(sample)) OpenScript(sample);
            }
        }

        void EnsureRT()
        {
            bool portrait = model == null || model.portrait;
            int w = portrait ? (hqPreview ? 1080 : 540) : (hqPreview ? 1920 : 960);
            int h = portrait ? (hqPreview ? 1920 : 960) : (hqPreview ? 1080 : 540);
            if (previewRT != null && previewRT.width == w && previewRT.height == h) return;
            if (previewRT != null) { renderCam.targetTexture = null; previewRT.Release(); Destroy(previewRT); }
            previewRT = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { name = "PolyPreview", antiAliasing = 1 };
            previewRT.Create();
            renderCam.targetTexture = previewRT;
            renderCam.ResetAspect();
        }

        // ---------------- scripts ----------------
        void RefreshScriptList()
        {
            var l = new List<string>();
            scriptFilesVersion++;   // [perf] the Script tab's list cache rebuilds
            try { l.AddRange(Directory.GetFiles(PolyPaths.Scripts, "*.json", SearchOption.AllDirectories)); } catch { }   // subfolders = their own groups in the Script tab
            try { l.AddRange(Directory.GetFiles(Path.Combine(PolyPaths.Content, "Scripts"), "*.json")); } catch { }
            scriptFiles = l.ToArray();
        }

        // [script list] files added / removed outside the app (Claude commits, Explorer) show up by themselves: a cheap re-scan
        // every 2 s while the Script tab is shown; the list cache only rebuilds when the set of files really changed
        float nextListScan;
        void AutoRefreshScriptList()
        {
            if (Time.unscaledTime < nextListScan) return;
            nextListScan = Time.unscaledTime + 2f;
            var l = new List<string>();
            try { l.AddRange(Directory.GetFiles(PolyPaths.Scripts, "*.json", SearchOption.AllDirectories)); } catch { }
            try { l.AddRange(Directory.GetFiles(Path.Combine(PolyPaths.Content, "Scripts"), "*.json")); } catch { }
            if (scriptFiles != null && l.Count == scriptFiles.Length)
            {
                bool same = true;
                for (int i = 0; i < l.Count; i++) if (l[i] != scriptFiles[i]) { same = false; break; }
                if (same) return;
            }
            scriptFiles = l.ToArray(); scriptFilesVersion++;
        }

        void OpenScript(string path)
        {
            if (scriptFiles == null || System.Array.IndexOf(scriptFiles, path) < 0) RefreshScriptList();   // opened from outside (/open): list it
            try
            {
                FreeCamOff();   // [free cam] a (re)loaded script starts on its own shots
                scriptPath = path;
                scriptText = File.ReadAllText(path);
                PlayerPrefs.SetString(PrefScript, path);
                ClearHistory(); // a different file: its own undo history
                ApplyScript();
            }
            catch (Exception e) { error = "Could not open " + path + ": " + e.Message; Debug.LogException(e); }
        }

        void ApplyScript()
        {
            error = "";
            var m = ScriptModel.Parse(scriptText, out var err);
            if (m == null) { error = err; return; }
            RecordHistory();
            model = m;
            EnsureRT();

            // world (rebuilt only when it changes)
            string key = Worlds.KeyFor(m); // [scenes] every scene's world
            if (world == null || worldKey != key)
            {
                if (world != null) Destroy(world.gameObject);
                world = Worlds.CreateFor(m, hqPreview ? 2 : 1, worldRoot);
                worldKey = key;
            }

            // characters (one instance per cast id; every type is Noa for now)
            var keep = new HashSet<string>();
            foreach (var c in m.cast)
            {
                keep.Add(c.id);
                var castHolo = PolyCharacter.CastHologram(c);   // [cast hologram] cast "hologram": true = own-colour hologram
                string holoSig = castHolo == null ? null : Json.Write(castHolo, false);
                if (chars.TryGetValue(c.id, out var existing) && existing != null && existing.Key == CharKey(c.type) && existing.ExtraSig == ExtraBody.Signature(c) && existing.HoloSig == holoSig) continue;
                if (existing != null) Destroy(existing.gameObject);
                var ch = CharKey(c.type) == "extra" ? PolyCharacter.LoadExtra(c, castRoot) : PolyCharacter.Load(CharKey(c.type), castRoot, castHolo); // [extras]
                if (ch == null) { error = "Could not load character '" + c.type + "'"; continue; }
                ch.gameObject.name = "Cast_" + c.id;
                chars[c.id] = ch;
            }
            var drop = new List<string>();
            foreach (var kv in chars) if (!keep.Contains(kv.Key)) { if (kv.Value != null) Destroy(kv.Value.gameObject); drop.Add(kv.Key); }
            foreach (var k in drop) chars.Remove(k);

            // cached voices (free, instant): the whole-script take first, single-line takes only for lines it lacks
            RestoreVoices(m);

            foreach (var c in m.cast) if (chars.TryGetValue(c.id, out var tch) && tch != null) { tch.SetTint(c.color, c.tint); tch.SetSeed(tch.IsExtra ? c.id + "|" + (c.seed ?? "") : c.seed); } // [tint] [rig debug]
            ApplyCharShading();
            director.LookOverride = string.IsNullOrEmpty(lookOverride) ? null : lookOverride;
            director.Setup(m, world, chars, renderCam);
            // [lint] a cast type that does not exist plays as Noa: say so
            foreach (var lintC in m.cast) if (!CharTypeKnown(lintC.type)) director.Warnings.Add($"cast \"{lintC.id}\": no character type \"{lintC.type}\" - plays as Noa (types: /inventory)");
            t = Mathf.Min(t, director.Duration);
            status = $"Loaded \"{m.title}\" · {director.Duration:0.0} s · {m.lines.Count} lines" + (director.Warnings.Count > 0 ? " · " + director.Warnings.Count + " warnings" : "");
            StartCoroutine(LoadMusicThenCues());
            MarkDirty();
        }

        static string CharKey(string type)
        {
            // [robot] a character folder name (StreamingAssets/Characters/<key>) or one of the "aliases" in its profile.json;
            // unknown types play as Noa
            if (string.IsNullOrEmpty(type)) return "noa";
            if (ExtraBody.IsExtraType(type)) return "extra"; // [extras] procedural cartoon NPC on Noa's skeleton
            if (charAliases == null)
            {
                charAliases = new Dictionary<string, string>();
                try
                {
                    foreach (var dir in Directory.GetDirectories(Path.Combine(PolyPaths.Content, "Characters")))
                    {
                        string key = Path.GetFileName(dir);
                        if (!File.Exists(Path.Combine(dir, "model.glb"))) continue;
                        charAliases[NormKey(key)] = key;
                        var pp = Path.Combine(dir, "profile.json");
                        var pj = File.Exists(pp) ? Json.Parse(File.ReadAllText(pp)) as Dictionary<string, object> : null;
                        var al = pj?.L("aliases");
                        if (al != null) foreach (var a in al) if (a is string s && !charAliases.ContainsKey(NormKey(s))) charAliases[NormKey(s)] = key;
                        // [voice gender] profile "gender", else the block preset (block_male = m, block_girl = f)
                        string pg = (pj?.S("gender", null) ?? "").ToLowerInvariant(), pre = (pj?.S("preset", null) ?? "").ToLowerInvariant();
                        if (pg.StartsWith("m")) charGender[key] = "m"; else if (pg.StartsWith("f")) charGender[key] = "f";
                        else if (pre.Contains("male") && !pre.Contains("female")) charGender[key] = "m"; else if (pre.Contains("girl")) charGender[key] = "f";
                    }
                }
                catch (Exception e) { Debug.LogWarning("PolyApp: character aliases: " + e.Message); }
            }
            if (charAliases.TryGetValue(NormKey(type), out var k)) return k;
            return Directory.Exists(PolyPaths.Character(type)) ? type : "noa";
        }
        /// <summary>[lint] false = CharKey falls back to Noa for this type (misspelled / not installed).</summary>
        static bool CharTypeKnown(string type)
        {
            if (string.IsNullOrEmpty(type) || ExtraBody.IsExtraType(type)) return true;
            CharKey(type);   // fills charAliases
            return (charAliases != null && charAliases.ContainsKey(NormKey(type))) || Directory.Exists(PolyPaths.Character(type));
        }
        static Dictionary<string, string> charAliases;   // [robot] normalized type/alias -> character key
        static readonly Dictionary<string, string> charGender = new Dictionary<string, string>(); // [voice gender] character key -> "m" | "f"
        static string NormKey(string s)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char ch in s.ToLowerInvariant()) if (char.IsLetterOrDigit(ch)) sb.Append(ch);
            return sb.ToString();
        }

        string VoiceFor(string castId) => VoiceFor(model, castId);
        string VoiceFor(ScriptModel m, string castId) => ResolveVoice(m, castId).id;

        // ---- voice rules (user 2026-11-03): Noa / narrator LOCKED to MALACHA; the robot girl defaults to NIVA_ALT; every
        // other cast member without an explicit voice gets a stable RANDOM voice (seeded by cast id + re-roll count),
        // distinct within the script, never MALACHA / NIVA_ALT. There is no global "default voice" any more (it leaked
        // Noa's voice onto everyone).
        public const string NoaVoiceId = "RnwRnwzjXGYYSMxYYRU8", BotVoiceId = "7XkPwpJHQnhTfgSQefPH";
        // (user 2026-11-06) a HIDDEN narrator (voice only, cast "narrator": true + "hidden": true) is NOT locked: MALACHA by
        // default, but the Voices tab / script "voice" can change it. Only the visible Noa stays locked.
        static bool IsVoiceOnlyNarrator(CastDef c) => c != null && c.narrator && c.hidden;
        static bool IsNoaVoice(CastDef c) => c == null || (!IsVoiceOnlyNarrator(c) && (c.type == "noa" || c.id == "noa" || (c.narrator && CharKey(c.type) == "noa")));

        /// <summary>(voice id, source): source = locked | script | picked | type | default | auto.</summary>
        (string id, string src) ResolveVoice(ScriptModel m, string castId)
        {
            var c = m?.Cast(castId);
            if (IsNoaVoice(c)) return (NoaVoiceId, "locked");
            if (!string.IsNullOrEmpty(c.voice)) return (c.voice, "script");
            var v = PlayerPrefs.GetString("polyapp.voice." + c.id, "");
            if (IsVoiceOnlyNarrator(c)) return !string.IsNullOrEmpty(v) ? (v, "picked") : (NoaVoiceId, "default");
            if (!string.IsNullOrEmpty(v) && v != NoaVoiceId) return (v, "picked");
            string key = CharKey(c.type);
            if (key != "extra")
            {
                v = PlayerPrefs.GetString("polyapp.voice.type." + c.type, "");
                if (!string.IsNullOrEmpty(v) && v != NoaVoiceId) return (v, "type");
                if (key == "girlbot") return (BotVoiceId, "default");
            }
            return (AutoVoice(m, c), "auto");
        }

        static HashSet<string> SpeakingIds(ScriptModel m)
        {
            var s = new HashSet<string>();
            if (m != null) foreach (var l in m.lines) if (!string.IsNullOrWhiteSpace(l.spoken) && l.who != null) s.Add(l.who);
            return s;
        }

        // ElevenLabs premade voices with a known voice type (the user's own custom voices are characters of their own,
        // so auto picks only use these; if the account has none of them, every voice except Noa's / the bot's is used)
        static readonly string[] MaleVoices = { "Roger", "Charlie", "George", "Callum", "Harry", "Liam", "Will", "Eric", "Chris", "Brian", "Daniel", "Adam", "Bill" };
        static readonly string[] FemaleVoices = { "Sarah", "Laura", "Alice", "Matilda", "Jessica", "Bella", "Lily" };
        static readonly string[] KidVoices = { "Jessica", "Laura", "Liam", "Lily" };

        /// <summary>"m" | "f" | "kid" from the cast entry ("gender" / "voice_type" win; extras: dress = f, kid variant = kid).</summary>
        static string VoiceGender(CastDef c)
        {
            string g = (c.raw?.S("gender", null) ?? c.raw?.S("voice_type", null) ?? "").ToLowerInvariant();
            if (g.StartsWith("f") || g == "woman" || g == "girl") return "f";
            if (g.StartsWith("m") || g == "man" || g == "boy") return "m";
            if (g == "kid" || g == "child") return "kid";
            string key = CharKey(c.type);
            if (key == "corona" || key == "girlbot") return "f";
            if (charGender.TryGetValue(key, out var cg)) return cg;   // [voice gender] block_male characters get male voices
            if (key == "extra")
            {
                try
                {
                    var look = ExtraKit.Resolve(c.raw ?? new Dictionary<string, object>(), c.id);
                    if (look.style == "dress") return "f";
                    if (look.variant == "kid") return "kid";
                }
                catch { }
                return "m";
            }
            return "f";
        }

        ScriptModel autoFor; string autoSig; readonly Dictionary<string, string> autoVoice = new Dictionary<string, string>();

        string AutoVoice(ScriptModel m, CastDef c)
        {
            if (voices == null || voices.Count == 0) return "";
            string sig = voices.Count + "|" + PlayerPrefs.GetInt("polyapp.voice.rollsig", 0);
            if (autoFor != m || autoSig != sig) BuildAutoVoices(m, sig);
            return autoVoice.TryGetValue(c.id, out var v) ? v : "";
        }

        void BuildAutoVoices(ScriptModel m, string sig)
        {
            autoFor = m; autoSig = sig; autoVoice.Clear();
            var used = new HashSet<string> { NoaVoiceId, BotVoiceId };
            var autos = new List<CastDef>();
            foreach (var c in m.cast)
            {
                if (IsNoaVoice(c) || IsVoiceOnlyNarrator(c)) continue;
                // explicit / remembered voices first (temporarily resolve without auto)
                string v = c.voice;
                if (string.IsNullOrEmpty(v)) { v = PlayerPrefs.GetString("polyapp.voice." + c.id, ""); if (v == NoaVoiceId) v = ""; }
                if (string.IsNullOrEmpty(v) && CharKey(c.type) != "extra")
                {
                    v = PlayerPrefs.GetString("polyapp.voice.type." + c.type, ""); if (v == NoaVoiceId) v = "";
                    if (string.IsNullOrEmpty(v) && CharKey(c.type) == "girlbot") v = BotVoiceId;
                }
                if (!string.IsNullOrEmpty(v)) used.Add(v); else autos.Add(c);
            }
            // speakers pick first (they get their own first choice), then everyone else
            var speak = SpeakingIds(m);
            var ordered = new List<CastDef>(); // stable: speakers in cast order, then the rest in cast order
            foreach (var c in autos) if (speak.Contains(c.id)) ordered.Add(c);
            foreach (var c in autos) if (!speak.Contains(c.id)) ordered.Add(c);
            var sceneUsed = new Dictionary<string, HashSet<string>>();
            string SceneOf(CastDef c) { var sl = c.raw?.Get("scene"); return sl is List<object> l && l.Count > 0 ? l[0] as string ?? "" : sl as string ?? ""; }
            foreach (var c in ordered)
            {
                string g = VoiceGender(c);
                var names = g == "f" ? FemaleVoices : g == "kid" ? KidVoices : MaleVoices;
                var pool = new List<string>();
                foreach (var n in names) foreach (var v in voices) if (v.id != NoaVoiceId && v.id != BotVoiceId && FirstName(v.name) == n) { pool.Add(v.id); break; }
                if (pool.Count == 0) foreach (var v in voices) if (v.id != NoaVoiceId && v.id != BotVoiceId) pool.Add(v.id);
                if (pool.Count == 0) continue;
                int roll = PlayerPrefs.GetInt("polyapp.voice.roll." + c.id, 0);
                int start = (int)(ExtraKit.Hash("voice|" + c.id + "|" + roll) % (uint)pool.Count);
                string scn = SceneOf(c);
                if (!sceneUsed.TryGetValue(scn, out var su)) sceneUsed[scn] = su = new HashSet<string>();
                string pick = null;
                // 1) a voice nobody in the script uses yet, 2) else one nobody in the same scene uses, 3) else the seeded pick
                for (int i = 0; i < pool.Count && pick == null; i++) { var cand = pool[(start + i) % pool.Count]; if (!used.Contains(cand)) pick = cand; }
                for (int i = 0; i < pool.Count && pick == null; i++) { var cand = pool[(start + i) % pool.Count]; if (!su.Contains(cand) && cand != NoaVoiceId && cand != BotVoiceId) pick = cand; }
                if (pick == null) pick = pool[start];
                used.Add(pick); su.Add(pick); autoVoice[c.id] = pick;
            }
        }

        static string FirstName(string n)
        {
            n = (n ?? "").Trim(); int i = n.IndexOf(" - ", StringComparison.Ordinal);
            return i > 0 ? n.Substring(0, i).Trim() : n;
        }

        /// <summary>New random voice for one cast member ("all" = every auto voice of the script).</summary>
        void RerollVoice(string who)
        {
            if (model == null) return;
            foreach (var c in model.cast)
            {
                if (IsNoaVoice(c)) continue;
                if (who != "all" && c.id != who) continue;
                if (who == "all" && ResolveVoice(model, c.id).src != "auto") continue;
                if (who != "all") ClearVoicePick(c);
                PlayerPrefs.SetInt("polyapp.voice.roll." + c.id, PlayerPrefs.GetInt("polyapp.voice.roll." + c.id, 0) + 1);
            }
            PlayerPrefs.SetInt("polyapp.voice.rollsig", PlayerPrefs.GetInt("polyapp.voice.rollsig", 0) + 1);
            PlayerPrefs.Save();
            ReapplyCachedVoices();
        }

        /// <summary>Drop a remembered dropdown pick so the cast member goes back to its automatic voice.</summary>
        void ClearVoicePick(CastDef c)
        {
            PlayerPrefs.DeleteKey("polyapp.voice." + c.id);
            if (CharKey(c.type) != "extra") PlayerPrefs.DeleteKey("polyapp.voice.type." + c.type);
            PlayerPrefs.SetInt("polyapp.voice.rollsig", PlayerPrefs.GetInt("polyapp.voice.rollsig", 0) + 1);
            PlayerPrefs.Save();
        }

        /// <summary>Voice cache housekeeping: keeps every take a saved script (or the open one) uses, deletes the rest once
        /// they are older than maxAgeDays (7 at start-up, 0 = "Clean now"). User request 2026-11-01: old takes must not pile up.</summary>
        (int takes, long bytes) CleanVoiceCache(double maxAgeDays)
        {
            var r = Voice.CleanCache(VoiceKeepSet(), maxAgeDays);
            if (r.takes > 0) Debug.Log($"[PolyApp] Voice cache: removed {r.takes} unused take(s), {r.bytes / 1048576f:0.0} MB");
            return r;
        }

        /// <summary>[data cleaner] Full paths (no extension) of every voice take the open script or a saved script plays.</summary>
        HashSet<string> VoiceKeepSet()
        {
            var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Add(ScriptModel m)
            {
                if (m == null) return;
                var items = new List<(string, string)>(); var sp = new List<Line>();
                foreach (var l in m.lines) { if (string.IsNullOrWhiteSpace(l.spoken)) continue; string v = VoiceFor(m, l.who); if (!string.IsNullOrEmpty(v)) { items.Add((l.spoken, v)); sp.Add(l); } }
                keep.UnionWith(Voice.KeepBases(items));
                keep.UnionWith(Voice.KeepBases(items, m.VoiceParts(sp))); // [voice parts] each part's own take(s)
            }
            Add(model);
            try
            {
                // every saved script, subfolders too (project folders): their takes must be kept as well
                foreach (var f in Directory.GetFiles(PolyPaths.Scripts, "*.json", SearchOption.AllDirectories))
                {
                    try { ScriptModel.ParseOnly = true; var m = ScriptModel.Parse(File.ReadAllText(f), out var perr); Add(m); if (m == null) Debug.LogWarning("[PolyApp] voice cache scan: could not read " + f + " (" + perr + ") - its takes are not protected"); }
                    catch (Exception e) { Debug.LogWarning("[PolyApp] voice cache scan: " + f + ": " + e.Message); }
                    finally { ScriptModel.ParseOnly = false; } // [music bind fix] reading other scripts must not steal the music
                }
            }
            catch (Exception e) { Debug.LogWarning("[PolyApp] voice cache scan: " + e.Message); }
            return keep;
        }

        void StorageScan(HashSet<string> _) { if (!busy) DataCleaner.Scan(VoiceKeepSet(), scriptPath); }

        IEnumerator CleanVoiceCacheLater()
        {
            yield return new WaitForSecondsRealtime(8f); // after the last script has loaded
            while (busy) yield return new WaitForSecondsRealtime(5f);
            CleanVoiceCache(7);
        }

        IEnumerator LoadMusicThenCues()
        {
            string want = null;
            if (model != null && !string.IsNullOrEmpty(model.musicFile))
            {
                foreach (var dir in new[] { PolyPaths.Music, Path.Combine(PolyPaths.Content, "Music") })
                {
                    var p = Path.Combine(dir, model.musicFile);
                    if (File.Exists(p)) { want = p; break; }
                }
                if (want == null && File.Exists(model.musicFile)) want = model.musicFile;
                if (want == null) error = "Music file not found: " + model.musicFile + " (put it in Documents/PolyApp/Music)";
            }
            if (want != musicPath)
            {
                musicClip = null; musicPath = want;
                if (want != null)
                {
                    string err = null;
                    yield return AudioMix.LoadClip(want, (c, e) => { musicClip = c; err = e; });
                    if (err != null) error = "Music: " + err;
                }
            }
            // [sfx] load the sound effects this script uses
            if (model != null)
            {
                var names = new List<string>();
                foreach (var e in model.events) if (e.kind == "sfx" || e.kind == "sound") names.Add(e.S("name", e.S("sfx", "")));
                names.AddRange(new[] { "footstep", "door_slide", "light_on", "light_off", "alarm", "cam_glitch", "prop_kick", "prop_scrape", "prop_fall", "whirr", "static" }); // [auto sfx]
                if (names.Count > 0) yield return Sfx.Preload(names);
            }
            RebuildCues();
        }

        List<AudioCue> BuildCues()
        {
            var cues = new List<AudioCue>();
            if (model == null) return cues;
            foreach (var l in model.lines)
                if (l.voice != null && l.voice.samples != null)
                    cues.Add(new AudioCue { mono = l.voice.samples, rate = l.voice.sampleRate, start = l.start, volume = 1, isVoice = true, bus = AudioMix.BusVoice });
            if (musicClip != null) cues.Add(new AudioCue { clip = musicClip, start = model.musicStart, volume = model.musicVol, isVoice = false, bus = AudioMix.BusMusic });
            // [buses] {"do":"video", ..., "sound":"newsaud1", "vol":0.85}: the clip's own sound (a wav in Sfx), on the Video clips level
            foreach (var e in model.events)
            {
                if (e.kind != "video") continue;
                string sn = e.S("sound", null); if (string.IsNullOrEmpty(sn)) continue;
                var vs = Sfx.Get(sn, e.T); if (vs == null) continue;
                cues.Add(new AudioCue { mono = vs, rate = Sfx.Rate, start = e.T, volume = Mathf.Clamp(e.F("vol", 0.85f), 0f, 2f) * 0.7f, isVoice = false, noDuck = true, bus = AudioMix.BusVideo });
            }
            // [ambience] beach waves / space hum per scene (ducked under the voice like the music); "ambience": false = off
            {
                var amb = model.raw?.Get("ambience");
                float av = amb is bool ab ? (ab ? 0.5f : 0f) : amb is Dictionary<string, object> ad ? Mathf.Clamp01(ad.F("vol", 0.5f)) : amb is double adv ? Mathf.Clamp01((float)adv) : 0.5f;
                if (av > 0 && director?.Stage != null)
                {
                    int seg = 0;
                    foreach (var sg in director.Stage.Segments(director.Duration))
                    {
                        string apre = sg.def.preset;   // [sandbox] the blueprint names its own bed
                        if ((apre ?? "").ToLowerInvariant() == "sandbox") { var ak = SandboxWorld.AmbienceOf(sg.def.world); apre = ak != null ? "sb_" + ak : null; }
                        var snd = Ambience.Make(apre, sg.def.time, sg.t1 - sg.t0, 1000 + seg++);
                        if ((sg.def.preset ?? "").ToLowerInvariant() == "sandbox") Debug.Log($"[PolyApp] [ambience] sandbox bed {apre ?? "none"} {sg.t0:0.0}-{sg.t1:0.0} s vol {av:0.00} {(snd != null ? "ok" : "no sound")}");
                        if (snd != null) cues.Add(new AudioCue { mono = snd, rate = Ambience.Rate, start = sg.t0, volume = av * 0.85f, isVoice = false, noDuck = true }); // steady bed, not pumped by the voice
                    }
                }
            }
            // [sfx] a soft whoosh on every scene change (user: "minimal, not too loud"); "transition_sfx": false = off
            if (director?.Stage != null && !(model.raw?.Get("transition_sfx") is bool tsb && !tsb))
            {
                bool first = true;
                foreach (var sg in director.Stage.Segments(director.Duration))
                {
                    if (first) { first = false; continue; }
                    var w = Sfx.Get("whoosh", sg.t0);
                    // [ears 2026-11-08] 0.3 -> 0.22 with the softer, normalised whoosh (peak .32 x .22 = ~-23 dBFS)
                    if (w != null) cues.Add(new AudioCue { mono = w, rate = Sfx.Rate, start = sg.t0 - 0.25f, volume = 0.22f, isVoice = false, noDuck = true });
                }
            }
            // [sfx] {"do": "sfx", "name": "thud", "vol": 0.8} — not ducked under the voice
            foreach (var e in model.events)
            {
                if (e.kind != "sfx" && e.kind != "sound") continue;
                var snd = Sfx.Get(e.S("name", e.S("sfx", "")), e.T);
                if (snd == null) continue;
                float sv = Mathf.Clamp(e.F("vol", 0.8f), 0f, 2f) * 0.7f;
                string sname = e.S("name", e.S("sfx", ""));
                int sbus = e.S("bus", "") == "video" || sname.StartsWith("newsaud") ? AudioMix.BusVideo : e.S("bus", "") == "music" ? AudioMix.BusMusic : AudioMix.BusSfx;
                // [sfx loop 2026-11-08] "until": t (or "dur") repeats the sound back to back (hum, siren, beeps), "every": s = gap
                float until = e.d.Get("until") is double ud ? model.ToTime((float)ud) : e.F("dur", 0) > 0 ? e.T + e.F("dur", 0) : 0f;
                if (until > e.T)
                {
                    float len = snd.Length / (float)Sfx.Rate, step = Mathf.Max(.05f, e.F("every", len - .02f));
                    int k = 0;
                    for (float st = e.T; st < until - .05f && k < 400; st += step, k++)
                    {
                        var s2 = k == 0 ? snd : (Sfx.Get(e.S("name", e.S("sfx", "")), st) ?? snd);
                        cues.Add(new AudioCue { mono = s2, rate = Sfx.Rate, start = st, volume = sv, isVoice = false, noDuck = true, bus = sbus });
                    }
                }
                else cues.Add(new AudioCue { mono = snd, rate = Sfx.Rate, start = e.T, volume = sv, isVoice = false, noDuck = true, bus = sbus });
            }
            // [auto sfx] footsteps, doors, lights, alarm (Director.AutoSfx)
            if (director != null)
                foreach (var a in director.AutoSfx)
                {
                    var snd = Sfx.Get(a.name, a.t);
                    if (snd != null) cues.Add(new AudioCue { mono = snd, rate = Sfx.Rate, start = a.t, volume = a.vol * 0.7f, isVoice = false, noDuck = true });
                }
            return cues;
        }

        void RebuildCues() => previewAudio.SetCues(BuildCues());

        // "Generate voiceover" asks first when the script already has voices: reuse the saved takes (free) or record new ones.
        bool askVoices;
        bool AnyVoiced() { if (model == null) return false; foreach (var l in model.lines) if (l.voice != null) return true; return false; }

        /// <param name="part">0 = every part; 1..N = only that voice part ("voice_parts"), the others keep their voices.
        /// fresh = record NEW takes for what is generated (with a part: only that part; the others are not touched).</param>
        IEnumerator GenerateVoices(bool fresh = false, int part = 0)
        {
            if (string.IsNullOrEmpty(Voice.ApiKey)) { error = "Add your ElevenLabs API key first (Settings)."; yield break; }
            busy = true; askVoices = false; error = "";
            Voice.Fresh = fresh;
            try { var e = GenerateVoicesRun(fresh, part); while (e.MoveNext()) yield return e.Current; }
            finally { Voice.Fresh = false; busy = false; }
        }

        /// <summary>[voice parts] Spoken lines + voice ids + part groups of the open script (error text when a voice is missing).</summary>
        string SpokenItems(out List<Line> spoken, out List<(string, string)> items, out List<List<int>> parts)
        {
            spoken = new List<Line>(); items = new List<(string, string)>(); parts = null;
            foreach (var l in model.lines)
            {
                if (string.IsNullOrWhiteSpace(l.spoken)) continue;
                string vid = VoiceFor(l.who);
                if (string.IsNullOrEmpty(vid)) return "Pick a voice for '" + l.who + "' (Settings).";
                spoken.Add(l); items.Add((l.spoken, vid));
            }
            parts = model.VoiceParts(spoken);
            return null;
        }

        IEnumerator GenerateVoicesRun(bool fresh, int part)
        {
            // Like Polybox ("Full tone", its default): ElevenLabs Text to Dialogue with every voice in order, then cut back
            // into lines (Voice.GenerateDialogue). [voice parts] With "voice_parts": N the script is N separate takes (own
            // cache entries), so one part can be redone alone. Same voice settings as Polybox (Eleven v4, .45 / .8).
            string verr = SpokenItems(out var spoken, out var items, out var parts);
            if (verr != null) { error = verr; busy = false; yield break; }
            var todo = new List<int>(); // indexes into parts
            if (part > 0) { if (part > parts.Count) { error = $"Voice: part {part} does not exist (script has {parts.Count})."; busy = false; yield break; } todo.Add(part - 1); }
            else for (int p = 0; p < parts.Count; p++) todo.Add(p);
            for (int pi = 0; pi < todo.Count; pi++)
            {
                var grp = parts[todo[pi]];
                // reuse: a part whose lines all have a voice already (e.g. restored from a take recorded before
                // "voice_parts" was set, whose cache key differs) is left alone instead of paying for a new take
                if (!fresh) { bool all = true; foreach (int k in grp) if (spoken[k].voice == null) { all = false; break; } if (all) continue; }
                var sub = new List<(string, string)>(); foreach (int k in grp) sub.Add(items[k]);
                busyMsg = (fresh ? "Recording NEW take" : "Voicing") + (parts.Count > 1 ? $" — part {todo[pi] + 1}/{parts.Count}" : " — the whole script in one take") + $" ({sub.Count} lines)…";
                busyFrac = 0.1f + 0.85f * pi / todo.Count;
                List<VoiceLine> got = null; string err = null;
                yield return Voice.GenerateDialogue(sub, (v, e) => { got = v; err = e; });
                if (err != null || got == null) { error = "Voice" + (parts.Count > 1 ? $" (part {todo[pi] + 1})" : "") + ": " + err; break; }
                for (int k = 0; k < grp.Count; k++) spoken[grp[k]].voice = got[k];
            }
            busy = false;
            director.Rebuild();
            RebuildCues();
            MarkDirty();
            if (string.IsNullOrEmpty(error)) status = (fresh ? "New voices recorded" : "Voices ready") + (part > 0 ? $" (part {part})" : "") + $" · {director.Duration:0.0} s";
        }

        /// <summary>[voice parts] Read-only overview of the voice parts (no API call, no generation).</summary>
        object VoicePartsInfo(int previewParts = 0)
        {
            if (model == null) return Err("no script loaded");
            string verr = SpokenItems(out var spoken, out var items, out var parts);
            if (previewParts > 0) parts = model.VoiceParts(spoken, previewParts); // ?n=4: preview a split without changing the script
            var list = new List<object>();
            if (parts != null)
                for (int p = 0; p < parts.Count; p++)
                {
                    var g = parts[p]; int chars = 0, voiced = 0; foreach (int k in g) { chars += items[k].Item1.Length; if (spoken[k].voice != null) voiced++; }
                    var a = spoken[g[0]]; var b = spoken[g[g.Count - 1]];
                    list.Add(new Dictionary<string, object> {
                        { "part", p + 1 }, { "lines", $"{model.lines.IndexOf(a) + 1}-{model.lines.IndexOf(b) + 1}" }, { "count", g.Count },
                        { "start", Math.Round(a.start, 1) }, { "end", Math.Round(b.end, 1) }, { "seconds", Math.Round(b.end - a.start, 1) },
                        { "chars", chars }, { "voiced", voiced }, { "first", a.text } });
                }
            var r = new Dictionary<string, object> { { "voice_parts", parts?.Count ?? 0 }, { "parts", list }, { "busy", busy }, { "busyMsg", busyMsg } };
            if (verr != null) r["error"] = verr;
            return r;
        }

        IEnumerator Export()
        {
            if (model == null) yield break;
            playing = false; previewAudio.Sync(t, false);
            busy = true; busyMsg = "Mixing audio…"; busyFrac = 0;
            const int rate = 48000;
            PolyCharacter.StopPreview();
            busyMsg = "Preparing the music…";
            yield return MusicSystem.WaitReady();
            busyMsg = "Mixing audio…";
            float[] mix = AudioMix.MixStereo(BuildCues(), director.Duration, rate);
            var job = new ExportJob
            {
                path = VideoExporter.DefaultPath(model.title),
                width = model.portrait ? 1080 : 1920,
                height = model.portrait ? 1920 : 1080,
                fps = exportFps,
                duration = director.Duration,
                camera = renderCam,
                audioStereo = mix,
                audioRate = rate,
                codec = exportCodec,
                quality = exportQuality,
            };
            director.Evaluate(director.Duration * 0.5f);
            var lp = director.CurrentLook;
            job.grainy = lp != null && (lp.grain > 0.06f || lp.vhs > 0.05f);
            job.renderAt = tt => { director.Evaluate(tt); };
            job.progress = (f, msg) => { busyFrac = f; busyMsg = msg; };
            exportJob = job;
            busyMsg = "Preparing faces…";
            yield return null;
            foreach (var c in chars.Values) { c.PrewarmFace(); c.ResetPhysics(); }
            yield return VideoExporter.Run(job);
            busy = false; exportJob = null;
            renderCam.targetTexture = previewRT; renderCam.ResetAspect();
            if (!string.IsNullOrEmpty(job.error)) error = "Export: " + job.error;
            else if (job.cancel) status = "Export cancelled.";
            else { status = "Saved " + job.path + (string.IsNullOrEmpty(job.info) ? "" : " · " + job.info); lastExport = job.path; lastExportInfo = job.info; }
            director.Evaluate(t); MarkDirty();
        }
        int exportFps = 60; string lastExport, lastExportInfo;
        // like Polybox: codec H.264 / AV1, quality normal / high / max (remembered)
        string exportCodec = "h264", exportQuality = "high";
        const string PrefCodec = "polyapp.export.codec", PrefQuality = "polyapp.export.quality", PrefFps = "polyapp.export.fps";
        void LoadExportPrefs()
        {
            exportCodec = PlayerPrefs.GetString(PrefCodec, "h264");
            exportQuality = PlayerPrefs.GetString(PrefQuality, "high");
            exportFps = PlayerPrefs.GetInt(PrefFps, 60);
            if (exportFps != 30 && exportFps != 60 && exportFps != 120) exportFps = 60;
        }
        public void SetExportCodec(string c) { exportCodec = c == "av1" ? "av1" : "h264"; SaveExportPrefs(); }
        void SaveExportPrefs()
        {
            PlayerPrefs.SetString(PrefCodec, exportCodec); PlayerPrefs.SetString(PrefQuality, exportQuality); PlayerPrefs.SetInt(PrefFps, exportFps);
        }

        // ---------------- Claude link (MCP) ----------------
        PolyLink link;

        // [brief 2026-11-09] token saver for Claude: brief status replies (no places list / export settings / per-line timing).
        // Per call: ?brief=1 (or brief=0 = full). Default for every call: /brief?on=1 (remembered in PlayerPrefs). Default OFF.
        const string PrefBrief = "polyapp.link.brief";
        bool linkBrief;

        object HandleLink(string method, string path, Dictionary<string, string> q, string body)
        {
            linkBrief = PlayerPrefs.GetInt(PrefBrief, 0) == 1;
            if (q != null && q.TryGetValue("brief", out var bq)) linkBrief = bq == "1" || bq == "true";
            switch (path)
            {
                case "/brief":
                    {
                        if (q != null && q.TryGetValue("on", out var bon)) PlayerPrefs.SetInt(PrefBrief, bon == "1" || bon == "true" ? 1 : 0);
                        return new Dictionary<string, object> { { "brief_default", PlayerPrefs.GetInt(PrefBrief, 0) == 1 } };
                    }
                case "":
                case "/status": return StatusObj();
                case "/landmark":   // read-only: ?name=a,b,c -> world position + yaw of places / seats (for writing scripts)
                    {
                        if (director == null || director.World == null) return Err("no world loaded");
                        var lres = new List<object>();
                        string lnames = q.TryGetValue("name", out var lnq) ? lnq : "";
                        foreach (var lnm in lnames.Split(','))
                        {
                            var ln1 = lnm.Trim(); if (ln1.Length == 0) continue;
                            if (director.World.TryGetLandmark(ln1, out var lpos, out var lyaw) || director.World.TryGetSeat(ln1, out lpos, out lyaw))
                                lres.Add(new Dictionary<string, object> { { "name", ln1 }, { "x", lpos.x }, { "y", lpos.y }, { "z", lpos.z }, { "yaw", lyaw } });
                            else lres.Add(new Dictionary<string, object> { { "name", ln1 }, { "found", false } });
                        }
                        return lres;
                    }
                case "/script":
                    if (method == "GET") return new Dictionary<string, object> { { "text", scriptText }, { "path", scriptPath } };
                    {
                        if (busy) return Err("busy: " + busyMsg);
                        FreeCamOff();   // [free cam] a (re)loaded script starts on its own shots
                        // ?from=<full path of a .json on this PC> loads the script text from that file (instead of the POST body)
                        string sfq1 = q.TryGetValue("from", out var sfq0) ? sfq0 : null;
                        scriptText = !string.IsNullOrEmpty(sfq1) && File.Exists(sfq1) ? File.ReadAllText(sfq1) : (body ?? "");
                        string save = q.TryGetValue("save", out var sv) ? sv : null;
                        if (!string.IsNullOrEmpty(save))
                        {
                            // subfolders allowed: "Vault 7 Anime/Part 1" -> Scripts/Vault 7 Anime/Part 1.json (each segment sanitized)
                            var segs = save.Replace('\\', '/').Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                            for (int si = 0; si < segs.Length; si++) segs[si] = Sanitize(segs[si]);
                            var p = Path.Combine(PolyPaths.Scripts, string.Join(Path.DirectorySeparatorChar.ToString(), segs) + ".json");
                            Directory.CreateDirectory(Path.GetDirectoryName(p));
                            File.WriteAllText(p, scriptText); scriptPath = p; PlayerPrefs.SetString(PrefScript, p); RefreshScriptList();
                        }
                        playing = false; t = 0;
                        ApplyScript();
                        foreach (var c in chars.Values) c.ResetPhysics();
                        return StatusObj();
                    }
                case "/open":
                    {
                        if (!q.TryGetValue("path", out var op) || !File.Exists(op)) return Err("file not found");
                        OpenScript(op); t = 0; return StatusObj();
                    }
                case "/play": if (!playing) TogglePlay(); return StatusObj();
                case "/pause": playing = false; return StatusObj();
                case "/seek":
                    {
                        if (q.TryGetValue("t", out var ts) && float.TryParse(ts, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var nt))
                        { t = Mathf.Clamp(nt, 0, director.Duration); playing = false; MarkDirty(); }
                        return StatusObj();
                    }
                case "/screenshot":
                    if (q.ContainsKey("review") || File.Exists(ReviewRequestPath)) return ReviewLink(q, true);
                    return Screenshot(q);
                case "/review": return ReviewLink(q, false);
                case "/posecheck": return PoseCheckLink(q);
                case "/debug":   // ?who=<id> -> that cast member only (the full list is long)
                    {
                        if (model == null) return Err("no script loaded");
                        var dbgAll = director.DebugInfo(t);
                        if (q.TryGetValue("who", out var dbgWho) && !string.IsNullOrEmpty(dbgWho))
                        {
                            var dbgOne = new List<object>();
                            foreach (var o in dbgAll) if (o is Dictionary<string, object> dd && dd.TryGetValue("id", out var did) && (did as string) == dbgWho) dbgOne.Add(o);
                            if (dbgOne.Count > 0) return dbgOne;
                        }
                        return dbgAll;
                    }
                case "/coach": return model != null ? (object)director.Coach(q.TryGetValue("brief", out var cb1) && cb1 != "0") : Err("no script loaded");   // [coach] read-only PASS / FAIL checklist + fixes
                case "/words":
                    {
                        // [words 2026-11-08] every caption word with its real (voice-timed) time AND the script time to write
                        // as "t" so an event lands on that word (cuts inside a voiced line drift with the linear warp).
                        if (model == null) return Err("no script loaded");
                        // ?find=walked,folded -> only words that contain one of these (cheap: one short line per hit, "word script_t (video t)");
                        // ?from=&to= (video seconds) limits the range. Without find: the full list as before.
                        var wl = new List<object>();
                        string[] wFind = q.TryGetValue("find", out var wf0) && !string.IsNullOrEmpty(wf0) ? wf0.ToLowerInvariant().Split(',') : null;
                        float wFrom = QFloat(q, "from", -1f), wTo = QFloat(q, "to", float.MaxValue);
                        foreach (var w in model.AllWords())
                        {
                            if (w.start < wFrom || w.start > wTo) continue;
                            if (wFind != null)
                            {
                                string lw = (w.word ?? "").ToLowerInvariant(); bool hit = false;
                                foreach (var f in wFind) if (f.Trim().Length > 0 && lw.Contains(f.Trim())) { hit = true; break; }
                                if (hit) wl.Add($"{w.word} script_t {Math.Round(model.ToScriptTime(w.start), 2)} (video {Math.Round(w.start, 2)})");
                                continue;
                            }
                            wl.Add(new Dictionary<string, object> { { "w", w.word }, { "t", Math.Round(w.start, 2) }, { "end", Math.Round(w.end, 2) }, { "script_t", Math.Round(model.ToScriptTime(w.start), 2) } });
                        }
                        return wl;
                    }
                case "/camtrace": return model != null ? CamTrace(q) : Err("no script loaded");
                case "/freecam": return FreeCamLink(q);   // [free cam] state / on=1|0, orbit=dx,dy, pan=dx,dy, zoom=n, fly=x,y,z, focus=id, settle, copy
                case "/handtrace": return model != null ? HandTrace(q) : Err("no script loaded");
                case "/touch": return model != null ? TouchTrace(q) : Err("no script loaded");     // [touch] read-only: do two body parts meet?
                case "/holdcheck":   // [holdcheck] read-only: every hand item vs fist / floor / body at t, or worst over from..to (restores the frame)
                    {
                        if (model == null) return Err("no script loaded");
                        float f0 = QFloat(q, "from", QFloat(q, "t", t)), f1 = QFloat(q, "to", f0), stp = Mathf.Max(.05f, QFloat(q, "step", .25f));
                        var rows = new List<object>(); int bad = 0;
                        for (float ht = f0; ht <= f1 + 1e-4f; ht += stp)
                        {
                            director.Evaluate(ht);
                            foreach (var r in director.HoldCheck())
                            {
                                if (q.TryGetValue("who", out var hw) && (string)r["who"] != hw) continue;
                                var iss = (List<string>)r["issues"]; if (iss.Count > 0) bad++;
                                if (f1 > f0 && q.TryGetValue("only", out var ov) && ov == "issues" && iss.Count == 0) continue;
                                r["t"] = Mathf.Round(ht * 100f) / 100f;
                                if (q.TryGetValue("compact", out var cv) && cv == "1")   // one line per sample: t item hand | gap fist floor body | issues
                                    rows.Add($"{r["t"]} {r["item"]}/{r["hand"]} gap {r["palm_gap_cm"]} inFist {r["points_in_fist"]} low {r["lowest_above_floor_cm"]} body {r["inside_body_cm"]}{r["inside_where"]} axis {r["axis_from_up_deg"]}" + (iss.Count > 0 ? " !! " + string.Join("; ", iss) : ""));
                                else rows.Add(r);
                            }
                        }
                        director.Evaluate(t); MarkDirty();
                        return new Dictionary<string, object> { { "samples_with_issues", bad }, { "rows", rows } };
                    }
                case "/panels": return model != null ? (object)director.PanelInfo() : Err("no script loaded");   // [cut-in] read-only: panel lines + whether each picture was found
                case "/storage": return DataCleaner.Link(q, StorageScan);   // [data cleaner] READ-ONLY sizes / statuses (scan=1 rescans); never cleans
                case "/inventory": return Inventory(q);    // [inventory] read-only: which characters / worlds / places exist
                case "/sfx/generate": case "/sfx/jobs": return SfxGen.Link(this, path, q, body);   // [sfx gen] ElevenLabs sound effects -> StreamingAssets/Sfx (costs credits)
                case "/storycheck": return StoryCheck(q);  // [storycheck] read-only: mechanical consistency pre-pass of a story file
                case "/slash":   // [slash fit] read-only: every slash's crescent points + how far it reaches from the target axis (at t)
                    {
                        if (model == null) return Err("no script loaded");
                        float st2 = QFloat(q, "t", t); director.Evaluate(st2); var sls = director.SlashState(st2); director.Evaluate(t); MarkDirty();
                        return new Dictionary<string, object> { { "t", st2 }, { "slashes", sls } };
                    }
                case "/fireball":   // [fireball] read-only: ball position / phase / target of every fireball at t (restores the frame)
                    {
                        if (model == null) return Err("no script loaded");
                        float ft = QFloat(q, "t", t); director.Evaluate(ft); var fbs = director.FireballState(ft); director.Evaluate(t); MarkDirty();
                        return new Dictionary<string, object> { { "t", ft }, { "fireballs", fbs } };
                    }
                case "/motion": return model != null ? MotionTrace(q) : Err("no script loaded");   // [motion] read-only: move / hold / drift (floaty)
                case "/pops": return model != null ? PopTrace(q) : Err("no script loaded");       // [pops] read-only: one-frame body jumps (hips / head / hands / feet / root)
                case "/lint": return model != null ? (object)director.DirectorNotes(QFloat(q, "statue", 6f), QFloat(q, "loop", 12f), QFloat(q, "shot", 5f)) : Err("no script loaded");   // [lint] read-only director's checklist
                case "/rigdiff": return model != null ? RigDiff(q) : Err("no script loaded");
                case "/bonedump": return model != null ? BoneDump(q) : Err("no script loaded");
                case "/hairtrace":   // [hair trace] read-only: hair strand swing in the head's frame (springiness / snaps), restores the frame
                    {
                        if (model == null) return Err("no script loaded");
                        if (busy) return Err("busy: " + busyMsg);
                        var hr = PolyApp.Review.HairTrace.Run(director, model, q); director.Evaluate(t); MarkDirty(); return hr;
                    }
#if UNITY_EDITOR
                case "/editor":   // [editor fallback] the editor link (47811) is asleep but this app link answers: ?do=status | stop | refresh
                    {
                        string dd = q.TryGetValue("do", out var dv) && !string.IsNullOrEmpty(dv) ? dv : "status";
                        if (dd == "stop") UnityEditor.EditorApplication.isPlaying = false;
                        else if (dd == "refresh") { UnityEditor.AssetDatabase.Refresh(); UnityEditor.Compilation.CompilationPipeline.RequestScriptCompilation(); }
                        return new Dictionary<string, object> { { "do", dd }, { "playing", UnityEditor.EditorApplication.isPlaying }, { "compiling", UnityEditor.EditorApplication.isCompiling }, { "note", "stop then use polyapp_recompile / polyapp_play_mode (the editor link wakes itself now)" } };
                    }
#endif
                case "/clipcheck":   // [clip probe] read-only: forearm / hand / finger vertices inside the body (real posed mesh, skin + clothes), restores the frame
                    {
                        if (model == null) return Err("no script loaded");
                        if (busy) return Err("busy: " + busyMsg);
                        var cr = PolyApp.Review.ClipTrace.Run(director, q); director.Evaluate(t); MarkDirty(); return cr;
                    }
                case "/propinfo":   // [reach prop] read-only: ?id=<build id>&t= -> where the build is DRAWN now vs where PropPoint says its origin is at t (+ who=<cast id>: that root)
                    {
                        if (model == null) return Err("no script loaded");
                        float pt = QFloat(q, "t", t); director.Evaluate(pt);
                        var pr = new Dictionary<string, object> { { "t", pt } };
                        if (GlbWorld.Of(director.World) is SandboxWorld psw && q.TryGetValue("id", out var pid))
                        {
                            if (psw.PropInfo(pid, out var dp, out var de, out var dm)) { pr["drawn"] = $"{dp.x:F3} {dp.y:F3} {dp.z:F3}"; pr["euler"] = $"{de.x:F1} {de.y:F1} {de.z:F1}"; }
                            if (psw.PropPoint(pid, Vector3.zero, pt, out var pw)) pr["point"] = $"{pw.x:F3} {pw.y:F3} {pw.z:F3}";
                            pr["sea_rise_at_point"] = psw.SurfaceRise(pw.x, pw.z, pt);
                        }
                        if (q.TryGetValue("who", out var pwho) && director.CharacterOf(pwho) is PolyCharacter pch) pr["root"] = $"{pch.transform.position.x:F3} {pch.transform.position.y:F3} {pch.transform.position.z:F3}";
                        director.Evaluate(t); MarkDirty();
                        return pr;
                    }
                case "/rigfollow": return model != null ? RigFollow(q) : Err("no script loaded");
                case "/paint": return PaintStudio.Instance != null ? PaintStudio.Instance.Link(q) : Err("paint studio not ready");
                case "/face": return FaceTuner.Instance != null ? FaceTuner.Instance.Link(q) : Err("face tuner not ready");   // [face tuner] live pixel-face settings
                case "/voices/clean":
                    {
                        if (busy) return Err("busy: " + busyMsg);
                        var r = CleanVoiceCache(QFloat(q, "days", 7));
                        return new Dictionary<string, object> { { "removed_takes", r.takes }, { "freed_mb", Math.Round(r.bytes / 1048576.0, 1) } };
                    }
                // [voice parts] GET /voices and /voices/parts are READ-ONLY (a helper once started a paid take just by reading
                // /voices). Generation only via /voices/generate (any method) or the legacy POST /voices used by older MCP servers.
                case "/voices/keep_lines":   // [keep lines] free, no API call: every voiced line of the open script -> per-line cache
                    {
                        if (model == null) return Err("no script loaded");
                        if (busy) return Err("busy: " + busyMsg);
                        int kept = 0; var keptText = new List<object>();
                        foreach (var l in model.lines) if (l.voice != null) { Voice.KeepLine(l.voice); kept++; keptText.Add(l.text); }
                        return new Dictionary<string, object> { { "kept", kept }, { "lines", keptText } };
                    }
                case "/voices/parts": return VoicePartsInfo(q.TryGetValue("n", out var pvn) && int.TryParse(pvn, out var pvi) ? pvi : 0);
                case "/voices":
                case "/voices/generate":
                    {
                        if (path == "/voices" && method != "POST") return VoicePartsInfo();
                        if (busy) return Err("busy: " + busyMsg);
                        if (model == null) return Err("no script loaded");
                        bool fresh = q.TryGetValue("fresh", out var fr) && (fr == "1" || fr == "true");
                        int part = q.TryGetValue("part", out var ps) && int.TryParse(ps, out var pn) ? pn : 0;
                        StartCoroutine(GenerateVoices(fresh, part));
                        var st = StatusObj(); st.Remove("timing"); st["voiceJob"] = (fresh ? "fresh " : "reuse ") + (part > 0 ? "part " + part : "all parts"); return st;
                    }
                case "/export":
                    if (busy) return Err("busy: " + busyMsg);
                    if (model == null) return Err("no script loaded");
                    if (q.TryGetValue("fps", out var fs) && int.TryParse(fs, out var fps)) exportFps = fps <= 30 ? 30 : fps >= 120 ? 120 : 60;
                    if (q.TryGetValue("codec", out var cs)) exportCodec = cs == "av1" ? "av1" : "h264";
                    if (q.TryGetValue("quality", out var qs) && (qs == "normal" || qs == "high" || qs == "max")) exportQuality = qs;
                    SaveExportPrefs();
                    StartCoroutine(Export());
                    return StatusObj();
                case "/export/cancel":
                    if (exportJob != null) exportJob.cancel = true;
                    return StatusObj();
                case "/look":
                    {
                        // ?name=<look>|"" (script) &strength=0..1.5 | "script"
                        if (q.TryGetValue("name", out var ln)) SetLook(ln);
                        if (q.TryGetValue("strength", out var lsv)) SetLookStrength(lsv);
                        return LookInfoObj();
                    }
                case "/looks":
                    {
                        var l = new List<object>();
                        foreach (var c in Looks.Catalog) l.Add(new Dictionary<string, object> { { "name", c.name }, { "label", c.label }, { "desc", c.desc } });
                        return l;
                    }
                case "/look/params":
                    {
                        // ?reset=1, ?strength=0..1.5, or any slider key (100 % design values), e.g. ?vhs=0.6&grain=0.3
                        if (q.TryGetValue("reset", out var rs) && rs == "1") director.LookCustom = null;
                        if (q.TryGetValue("strength", out var lsv)) SetLookStrength(lsv);
                        var cur = director.LookCustom ?? director.CurrentDesign ?? Looks.Defaults(model?.filter);
                        bool changed = false; var nl = cur.Clone();
                        foreach (var sl in LookParams.Sliders)
                            if (q.TryGetValue(sl.key, out var vs) && float.TryParse(vs, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var fv))
                            { nl.Set(sl.key, Mathf.Clamp(fv, sl.min, sl.max)); changed = true; }
                        if (changed) director.LookCustom = nl;
                        if (q.TryGetValue("save", out var sv2) && sv2 == "1") SaveLookIntoScript();
                        MarkDirty();
                        var res = LookInfoObj();
                        var vals = director.LookCustom ?? director.CurrentDesign ?? cur;
                        var dv = new Dictionary<string, object>();
                        foreach (var sl in LookParams.Sliders) dv[sl.key] = Math.Round(vals.Get(sl.key), 3);
                        res["design_100pct"] = dv;
                        return res;
                    }
                case "/ui/tab":
                    {
                        // Claude: switch the panel tab (0..5 or Script/Voices/Look/Music/Moves/Export) before a /paint?ui= window shot
                        string[] tabs = { "script", "voices", "look", "music", "moves", "export", "storage" };
                        if (q.TryGetValue("tab", out var tv)) { int ti = Array.IndexOf(tabs, tv.ToLowerInvariant()); if (ti < 0) int.TryParse(tv, out ti); tab = Mathf.Clamp(ti, 0, 6); }
                        if (q.TryGetValue("advanced", out var av)) lookAdvanced = av == "1" || av == "true";
                        if (q.TryGetValue("nonspeaking", out var nsv)) showNonSpeaking = nsv == "1" || nsv == "true";
                        if (q.TryGetValue("scroll", out var scv) && float.TryParse(scv, out var scf)) scrollPanel.y = scf;
                        return new Dictionary<string, object> { { "tab", tabs[tab] }, { "advanced", lookAdvanced }, { "nonspeaking", showNonSpeaking } };
                    }
                case "/voices/cast":
                    {
                        // READ-ONLY list of the resolved voice per cast member (?reroll=<id>|all re-rolls auto voices, ?auto=<id> drops a pick)
                        if (model == null) return Err("no script loaded");
                        if (q.TryGetValue("reroll", out var rr)) RerollVoice(rr);
                        if (q.TryGetValue("auto", out var au)) { var c = model.Cast(au); if (c != null) ClearVoicePick(c); }
                        var speak = SpeakingIds(model);
                        var l = new List<object>();
                        foreach (var c in model.cast)
                        {
                            var (vid, src) = ResolveVoice(model, c.id);
                            l.Add(new Dictionary<string, object> { { "id", c.id }, { "type", c.type }, { "speaks", speak.Contains(c.id) }, { "voice", vid }, { "voiceName", NameOf(vid) }, { "source", src } });
                        }
                        return l;
                    }
                case "/voices/list":
                    {
                        if (voices != null) { var l = new List<object>(); foreach (var v in voices) l.Add(new Dictionary<string, object> { { "id", v.id }, { "name", v.name } }); return l; }
                        if (string.IsNullOrEmpty(Voice.ApiKey)) return Err("No ElevenLabs key saved in the app (Voices tab).");
                        if (!voicesLoading) { voicesLoading = true; StartCoroutine(Voice.ListVoices((list, e) => { voices = list; voicesLoading = false; if (e != null) error = e; })); }
                        return Err("loading voices, ask again in a few seconds");
                    }
                case "/voices/set":
                    {
                        if (!q.TryGetValue("id", out var vid) || string.IsNullOrEmpty(vid)) return Err("id required");
                        string cast = q.TryGetValue("cast", out var cv) && !string.IsNullOrEmpty(cv) ? cv : (model != null && model.cast.Count > 0 ? model.cast[0].id : "noa");
                        var cd = model?.Cast(cast);
                        if (cd == null || IsNoaVoice(cd)) return Err("Noa is locked to MALACHA");
                        SetVoice(cd, vid);
                        return new Dictionary<string, object> { { "voiceSet", cast + " = " + NameOf(vid) } };
                    }
                case "/voices/settings":
                    {
                        float f;
                        var ci = System.Globalization.CultureInfo.InvariantCulture; var ns = System.Globalization.NumberStyles.Float;
                        if (q.TryGetValue("stability", out var a) && float.TryParse(a, ns, ci, out f)) Voice.Stability = f;
                        if (q.TryGetValue("similarity", out var b) && float.TryParse(b, ns, ci, out f)) Voice.Similarity = f;
                        if (q.TryGetValue("trim", out var c)) Silence.On = c == "1" || c == "true";
                        if (q.TryGetValue("keep", out var k) && float.TryParse(k, ns, ci, out f)) Silence.Keep = f;
                        if (q.TryGetValue("db", out var d) && float.TryParse(d, ns, ci, out f)) Silence.Db = f;
                        if (q.TryGetValue("min_pause", out var m) && float.TryParse(m, ns, ci, out f)) Silence.MinSil = f;
                        if (q.TryGetValue("cut_dead_air", out var cd)) Silence.CutDeadAir = cd == "1" || cd == "true";
                        if (q.TryGetValue("defaults", out var df) && (df == "1" || df == "true")) Voice.ResetDefaults();
                        ReapplyCachedVoices();
                        return new Dictionary<string, object> { { "model", Voice.Model }, { "stability", Voice.Stability }, { "similarity", Voice.Similarity },
                            { "trim", Silence.On }, { "keep", Silence.Keep }, { "db", Silence.Db }, { "min_pause", Silence.MinSil }, { "cut_dead_air", Silence.CutDeadAir },
                            { "voices", StatusObj() } };
                    }
                case "/perf":   // [perf] ?cull=0|1 toggles the vault culling (A/B), ?play=1 starts playback
                    {
                        if (q.TryGetValue("cull", out var cv)) GlbWorld.CullEnabled = cv != "0";
                        if (q.TryGetValue("play", out var pv) && pv == "1" && !playing) TogglePlay();
                        var gw = GlbWorld.Of(director?.World);
                        return new Dictionary<string, object> { { "fps", Mathf.Round(1f / Mathf.Max(1e-4f, perfAvg)) }, { "ms", Mathf.Round(perfAvg * 10000f) / 10f },
                            { "worst_ms", Mathf.Round(perfWorst * 10000f) / 10f }, { "frames", perfFrames }, { "eval_ms", Mathf.Round(perfEval * 10f) / 10f }, { "playing", playing }, { "t", t },
                            { "cull", GlbWorld.CullEnabled }, { "parts", PerfPartsObj() }, { "cullInfo", gw != null ? gw.CullInfo : "-" }, { "chars", chars.Count }, { "feed", gw != null ? gw.FeedInfo() : "-" } };
                    }
                case "/sandbox": return SandboxWorld.Link(director != null ? director.World : null, q);   // [sandbox] read-only: summary / ?map=1 / ?probe=x,z / ?places=1 / ?help=1 / ?tex=kind
                case "/scripts":
                    RefreshScriptList();
                    return new List<object>(scriptFiles);
            }
            return Err("unknown path " + path);
        }

        static Dictionary<string, object> Err(string m) => new Dictionary<string, object> { { "error", m } };

        Dictionary<string, object> StatusObj()
        {
            if (linkBrief)   // [brief] the same facts in ~10 % of the tokens; ask /status?brief=0 or /landmark for the rest
            {
                var b = new Dictionary<string, object> { { "title", model?.title }, { "t", t }, { "duration", model != null ? director.Duration : 0 },
                    { "playing", playing }, { "busy", busy }, { "status", status }, { "error", error }, { "scriptPath", scriptPath },
                    { "warnings", new List<object>(director.Warnings) } };
                if (busy) { b["busyMsg"] = busyMsg; b["busyFrac"] = busyFrac; }
                if (model != null) { int bv = 0; foreach (var l in model.lines) if (l.voice != null) bv++; b["lines"] = model.lines.Count; b["voiced"] = bv; }
                if (world != null) b["places_count"] = new List<object>(world.Names).Count;
                if (exportJob != null) b["export"] = new Dictionary<string, object> { { "path", exportJob.path }, { "frac", busyFrac } };
                if (!string.IsNullOrEmpty(lastExport)) b["lastExport"] = lastExport;
                return b;
            }
            var d = new Dictionary<string, object>
            {
                { "app", "PolyApp (Unity)" }, { "title", model?.title }, { "t", t }, { "duration", model != null ? director.Duration : 0 },
                { "playing", playing }, { "busy", busy }, { "busyMsg", busyMsg }, { "busyFrac", busyFrac },
                { "status", status }, { "error", error }, { "scriptPath", scriptPath }, { "look", string.IsNullOrEmpty(lookOverride) ? model?.filter : lookOverride },
                { "warnings", new List<object>(director.Warnings) }, { "lastExport", lastExport }, { "lastExportInfo", lastExportInfo },
                { "exportSettings", new Dictionary<string, object> { { "codec", exportCodec }, { "quality", exportQuality }, { "fps", exportFps },
                    { "ffmpeg", Ffmpeg.Exe ?? "" }, { "av1Encoder", Ffmpeg.Exe == null ? "" : Ffmpeg.Known ? (Ffmpeg.Av1Encoder ?? "") : "checking" } } },
            };
            if (model != null)
            {
                int voiced = 0; foreach (var l in model.lines) if (l.voice != null) voiced++;
                d["lines"] = model.lines.Count; d["voiced"] = voiced;
                var lines = new List<object>();
                foreach (var l in model.lines) lines.Add(new Dictionary<string, object> { { "start", l.start }, { "end", l.end }, { "text", l.text }, { "voiced", l.voice != null } });
                d["timing"] = lines;
            }
            if (world != null) d["places"] = new List<object>(world.Names);
            if (exportJob != null) d["export"] = new Dictionary<string, object> { { "path", exportJob.path }, { "frac", busyFrac } };
            return d;
        }

        // ---------------- Claude review (CHANGE > PREVIEW > FIX > LOOP; Claude only, see Scripts/Review) ----------------
        PolyApp.Review.ClaudeReview review;
        static string ReviewRequestPath => Path.Combine(Application.dataPath, "..", "PolyAppLogs", "review-request.json");
        static string ReviewResultPath => Path.Combine(Application.dataPath, "..", "PolyAppLogs", "review-result.json");

        void SetupReview()
        {
            review = gameObject.AddComponent<PolyApp.Review.ClaudeReview>();
            review.director = director; review.shotCam = renderCam; review.world = () => world; review.userTime = () => t;
            review.restore = tt =>
            {
                for (int i = 0; i < 6; i++) director.Evaluate(Mathf.Max(0, tt - 0.1f + i * 0.02f));
                director.Evaluate(tt); lastEvalT = -1; MarkDirty();
            };
        }

        static float QF(Dictionary<string, string> q, string k, float def) =>
            q.TryGetValue(k, out var s) && float.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : def;
        static bool QB(Dictionary<string, string> q, string k, bool def) => q.TryGetValue(k, out var s) ? !(s == "0" || s == "false" || s == "no") : def;

        object PoseCheckLink(Dictionary<string, string> q)
        {
            if (busy) return Err("busy: " + busyMsg);
            if (model == null) return Err("no script loaded");
            if (review.Running) return Err("a review is already running");
            var pending = new PolyLink.Pending();
            StartCoroutine(review.PoseCheck(QF(q, "from", 0), QF(q, "to", 0), QF(q, "step", 0.2f), q.TryGetValue("who", out var w) ? w : null, QB(q, "skin", true), r =>
            {
                r["summary"] = PolyApp.Review.ClaudeReview.Summary(r, 8);
                if (QB(q, "brief", false))   // brief=1: the summary lines + each person's deepest sink only (saves tokens on long films)
                {
                    var b = new Dictionary<string, object> { { "summary", PolyApp.Review.ClaudeReview.Summary(r, 14) } };
                    if (r.TryGetValue("stats", out var so) && so is Dictionary<string, object> sd)
                    {
                        var sk = new Dictionary<string, object>();
                        foreach (var kv in sd) if (kv.Value is Dictionary<string, object> pd && pd.TryGetValue("body_sink_max_cm", out var bs)) sk[kv.Key] = bs;
                        b["body_sink_max_cm"] = sk;
                    }
                    pending.Result = b; pending.Done = true; return;
                }
                pending.Result = r; pending.Done = true;
            }));
            return pending;
        }

        /// <summary>/review (or /screenshot?review=1, or /screenshot while PolyAppLogs/review-request.json exists: the alias the
        /// screenshot tool reaches). The alias answers like a screenshot (first sheet) and writes the rest to review-result.json.</summary>
        object ReviewLink(Dictionary<string, string> q, bool asScreenshot)
        {
            if (busy) return Err("busy: " + busyMsg);
            if (model == null) return Err("no script loaded");
            if (review.Running) return Err("a review is already running");
            q = new Dictionary<string, string>(q);
            if (asScreenshot && File.Exists(ReviewRequestPath))
            {
                try
                {
                    if (Json.Parse(File.ReadAllText(ReviewRequestPath)) is Dictionary<string, object> d)
                        foreach (var kv in d)
                            q[kv.Key] = kv.Value is List<object> l ? string.Join(",", l.ConvertAll(o => Convert.ToString(o, System.Globalization.CultureInfo.InvariantCulture)))
                                : Convert.ToString(kv.Value, System.Globalization.CultureInfo.InvariantCulture);
                }
                catch (Exception e) { Debug.LogWarning("review request: " + e.Message); }
                try { File.Delete(ReviewRequestPath); } catch { }
            }
            var a = new PolyApp.Review.ClaudeReview.ReviewArgs();
            if (q.TryGetValue("times", out var ts) && !string.IsNullOrEmpty(ts) && ts != "auto")
            {
                a.times = new List<float>();
                foreach (var p in ts.Split(','))
                    if (float.TryParse(p.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var tv)) a.times.Add(tv);
            }
            if (q.TryGetValue("views", out var vs) && !string.IsNullOrEmpty(vs)) a.views = vs.Split(',');
            a.width = Mathf.Clamp((int)QF(q, "w", QF(q, "width", 1500)), 400, 1600);
            a.maxH = Mathf.Clamp((int)QF(q, "maxh", 1500), 400, 2400);
            a.max = Mathf.Clamp((int)QF(q, "max", 12), 1, 24);
            a.step = QF(q, "step", 0.2f);
            a.who = q.TryGetValue("who", out var who) && !string.IsNullOrEmpty(who) ? who : null;
            a.check = QB(q, "check", true); a.skin = QB(q, "skin", true); a.skeleton = QB(q, "skeleton", true);
            a.ghosts = Mathf.Clamp((int)QF(q, "ghosts", 0), 0, 16); a.span = Mathf.Clamp(QF(q, "span", 0.5f), 0.05f, 3f);   // [onion skin] opt-in
            a.clip = QB(q, "clip", false);   // [clip probe] opt-in x-ray: arm vertices + red = inside her body (real mesh)
            bool img = QB(q, "img", true);
            var pending = new PolyLink.Pending();
            StartCoroutine(review.Review(a, model.portrait, r =>
            {
                if (r.TryGetValue("check", out var ck) && ck is Dictionary<string, object> cd) r["summary"] = PolyApp.Review.ClaudeReview.Summary(cd, 10);
                var images = r["images"] as List<object>;
                if (asScreenshot)
                {
                    var noImg = new Dictionary<string, object>(r); noImg.Remove("images"); noImg["pages"] = images != null ? images.Count : 0;
                    try { File.WriteAllText(ReviewResultPath, Json.Write(noImg, true)); } catch (Exception e) { Debug.LogWarning("review result: " + e.Message); }
                    var first = images != null && images.Count > 0 ? images[0] as Dictionary<string, object> : null;
                    pending.Result = first == null ? (object)Err("no image") : new Dictionary<string, object> { { "mime", first["mime"] }, { "data", first["data"] }, { "t", t }, { "width", first["width"] }, { "height", first["height"] } };
                }
                else
                {
                    // [review save] opt-in: ?save=<folder> also writes each sheet as review_<n>.jpg there (e.g. to show it on a panel)
                    if (q.TryGetValue("save", out var sdir) && !string.IsNullOrEmpty(sdir) && images != null)
                    {
                        try
                        {
                            Directory.CreateDirectory(sdir); var saved = new List<object>();
                            string pre = q.TryGetValue("name", out var sn) && !string.IsNullOrEmpty(sn) ? sn : "review";
                            for (int i = 0; i < images.Count; i++)
                                if (images[i] is Dictionary<string, object> im && im["data"] is string b64)
                                { string fp = Path.Combine(sdir, pre + (images.Count > 1 ? "_" + (i + 1) : "") + ".jpg"); File.WriteAllBytes(fp, Convert.FromBase64String(b64)); saved.Add(fp); }
                            r["saved"] = saved;
                        }
                        catch (Exception ex) { r["save_error"] = ex.Message; }
                    }
                    if (!img) r.Remove("images"); pending.Result = r;
                }
                pending.Done = true;
            }));
            return pending;
        }

        object Screenshot(Dictionary<string, string> q)
        {
            if (busy) return Err("busy: " + busyMsg);
            if (model == null) return Err("no script loaded");
            if (q.TryGetValue("t", out var ts) && float.TryParse(ts, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var nt))
            {
                t = Mathf.Clamp(nt, 0, director.Duration); playing = false;
            }
            int w = 540;
            if (q.TryGetValue("w", out var ws) && int.TryParse(ws, out var wv)) w = Mathf.Clamp(wv, 160, 1920);
            var pending = new PolyLink.Pending();
            // Claude: while PolyAppLogs/ui-shot.txt exists ("panel" | "window"), a screenshot returns the APP WINDOW (UI check)
            string uiReq = Path.Combine(Application.dataPath, "..", "PolyAppLogs", "ui-shot.txt");
            if (File.Exists(uiReq))
            {
                string mode = ""; try { mode = File.ReadAllText(uiReq).Trim().ToLowerInvariant(); } catch { }
                if (mode == "panel" || mode == "window") { StartCoroutine(WindowShot(mode == "panel", pending)); return pending; } // anything else = normal frame
            }
            // [flow] save=<name>: also write a full-size PNG into <project>/FLOW OUTBOX/<name>.png for Google Flow (w = 1920 unless
            // given); noui=1 leaves captions / bubbles / cut-in panels out (a clean reference picture of the 3D shot)
            string save = q.TryGetValue("save", out var sv0) ? System.Text.RegularExpressions.Regex.Replace(sv0 ?? "", @"[^A-Za-z0-9_\- ]", "").Trim() : null;
            bool noUi = q.TryGetValue("noui", out var nu0) && (nu0 == "1" || nu0 == "true");
            if (!string.IsNullOrEmpty(save) && !q.ContainsKey("w")) w = 1920;
            StartCoroutine(ScreenshotLater(w, pending, save, noUi));
            return pending;
        }

        IEnumerator WindowShot(bool panelOnly, PolyLink.Pending pending)
        {
            MarkDirty();
            yield return null;
            yield return new WaitForEndOfFrame();
            int x0 = 0, w = Screen.width, h = Screen.height;
            if (panelOnly) { float us = UiScale; float pw = Mathf.Clamp(Screen.width / us * 0.38f, 440f, 760f) * us; x0 = Mathf.Max(0, Screen.width - Mathf.RoundToInt(pw)); w = Screen.width - x0; }
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(x0, 0, w, h), 0, 0); tex.Apply(false);
            var jpg = tex.EncodeToJPG(88); Destroy(tex);
            pending.Result = new Dictionary<string, object> { { "mime", "image/jpeg" }, { "data", Convert.ToBase64String(jpg) }, { "t", t }, { "width", w }, { "height", h } };
            pending.Done = true;
        }

        /// <summary>Pose now, capture one engine frame later: Unity skins characters once per frame (after Update),
        /// so rendering in the same frame would show the previous pose.</summary>
        IEnumerator ScreenshotLater(int w, PolyLink.Pending pending, string save = null, bool noUi = false)
        {
            int h = model.portrait ? w * 16 / 9 : w * 9 / 16;
            w &= ~1; h &= ~1;
            for (int i = 0; i < 6; i++) director.Evaluate(Mathf.Max(0, t - 0.1f + i * 0.02f)); // let springs settle
            director.Evaluate(t);
            lastEvalT = t;
            yield return null;
            director.Evaluate(t);
            var rt = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32);
            var prev = renderCam.targetTexture;
            renderCam.targetTexture = rt; renderCam.ResetAspect();
            renderCam.Render();
            if (!noUi) UiPass.After(renderCam);
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            var active = RenderTexture.active; RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply(false);
            RenderTexture.active = active;
            renderCam.targetTexture = prev; renderCam.ResetAspect();
            RenderTexture.ReleaseTemporary(rt);
            string saved = null;
            if (!string.IsNullOrEmpty(save))
            {
                try
                {
                    string outbox = Path.Combine(Application.dataPath, "..", "FLOW OUTBOX"); Directory.CreateDirectory(outbox);
                    saved = Path.GetFullPath(Path.Combine(outbox, save + ".png"));
                    File.WriteAllBytes(saved, tex.EncodeToPNG());
                }
                catch (Exception e) { saved = "error: " + e.Message; }
            }
            var jpg = tex.EncodeToJPG(85);
            Destroy(tex);
            MarkDirty();
            pending.Result = new Dictionary<string, object> { { "mime", "image/jpeg" }, { "data", Convert.ToBase64String(jpg) }, { "t", t }, { "width", w }, { "height", h } };
            if (saved != null) ((Dictionary<string, object>)pending.Result)["saved"] = saved;
            pending.Done = true;
        }

        // ---------------- loop ----------------
        // [perf] frame time meter for /perf (exponential average over ~1 s + worst frame of the last second)
        float perfAvg = 1f / 60f, perfWorst, perfWorstT, perfEval; int perfFrames;
        Dictionary<string, object> PerfPartsObj()
        {
            var d = new Dictionary<string, object>();
            if (director != null) foreach (var kv in director.PerfParts) d[kv.Key] = Mathf.Round(kv.Value * 100f) / 100f;
            return d;
        }
#if UNITY_EDITOR
        // [editor link keep-alive] the editor link (PolyAppLogger.PolyAppBridge, port 47811) answers from EditorApplication.update,
        // which the editor stops calling while Unity sits in the background in Play mode: the link then timed out for minutes
        // while this app link still answered. The app pumps the editor link's queue too (4 x a second, same main thread).
        float bridgeNext;
        void PumpEditorLink()
        {
            if (Time.unscaledTime < bridgeNext) return;
            bridgeNext = Time.unscaledTime + .25f;
            // the editor link hands this domain's pump over itself (a reflection search over the loaded assemblies could find a
            // stale copy from before a recompile and pump a dead queue: the link stayed asleep)
            var pump = System.AppDomain.CurrentDomain.GetData("PolyAppBridge.Pump") as System.Action;
            try { pump?.Invoke(); } catch (System.Exception) { }
        }
#endif
        void Update()
        {
#if UNITY_EDITOR
            PumpEditorLink();
#endif
            float pdt = Time.unscaledDeltaTime; perfFrames++;
            perfAvg = Mathf.Lerp(perfAvg, pdt, 0.05f);
            if (pdt > perfWorst || Time.unscaledTime - perfWorstT > 1f) { perfWorst = pdt; perfWorstT = Time.unscaledTime; }
            link?.Pump();
            UndoKeys();
            // [perf 2026-11-08] full speed only while something moves (playing, exporting, loading, reviewing);
            // paused / idle = 20 fps: the UI stays responsive, the laptop stops running flat out for a still frame
            {
                bool active = playing || exportJob != null || busy || (review != null && review.Running) || dirtyFrames > 0;
                int want = active ? 60 : 20;
                if (Application.targetFrameRate != want) Application.targetFrameRate = want;
            }
            Looks.SetMotionLive(playing || exportJob != null);
            // Claude link: auto-load _live.json when it changes
            livePoll -= Time.unscaledDeltaTime;
            if (livePoll <= 0 && !busy)
            {
                livePoll = 1f;
                try
                {
                    if (File.Exists(livePath))
                    {
                        var stamp = File.GetLastWriteTimeUtc(livePath);
                        if (stamp != liveStamp) { liveStamp = stamp; OpenScript(livePath); t = 0; }
                    }
                }
                catch { }
            }

            if (busy || model == null || (review != null && review.Running)) { renderCam.enabled = false; return; }
            if (playing)
            {
                t += Time.deltaTime;
                if (t >= director.Duration) { t = director.Duration; playing = false; }
            }
            // optimisation: while paused and nothing changed, keep the last frame instead of re-rendering
            if (!playing && t != lastEvalT) dirtyFrames = Mathf.Max(dirtyFrames, 2);
            if (playing || t != lastEvalT) videoWait = 0;
            if (!playing && director != null && videoWait < 120 && director.VideosBusy) { videoWait++; dirtyFrames = Mathf.Max(dirtyFrames, 2); } // [smooth] keep drawing until the clip frame arrives (max ~2 s)
            Director.PreviewPlaying = playing && exportJob == null; // [freeze fix] video clips run in real time only in the live preview
            if (playing || dirtyFrames > 0)
            {
                var psw = System.Diagnostics.Stopwatch.StartNew();
                director.Evaluate(t);
                perfEval = Mathf.Lerp(perfEval, (float)psw.Elapsed.TotalMilliseconds, 0.1f);
                lastEvalT = t;
                renderCam.enabled = true;
                if (!playing) dirtyFrames--;
            }
            else renderCam.enabled = false;
            if (uiCam != null) { UiPass.Sync(); uiCam.enabled = renderCam.enabled; }
            if (!playing) director.PauseVideos(); // [pause fix] video clips stop with the preview
            float lv = Mathf.Min(1f, AudioMix.Master); if (!Mathf.Approximately(AudioListener.volume, lv)) AudioListener.volume = lv; // [master] every sound in the preview
            previewAudio.Sync(t, playing);
        }

        // ---------------- UI ----------------
        GUIStyle head, small, wrap; bool stylesReady;
        string apiKeyField;
        int tab;

        void Styles()
        {
            if (stylesReady) return;
            head = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, fontSize = 15, wordWrap = true };
            small = new GUIStyle(GUI.skin.label) { fontSize = 12, wordWrap = true };
            wrap = new GUIStyle(GUI.skin.textArea) { wordWrap = true, fontSize = 13 };
            apiKeyField = Voice.ApiKey ?? "";
            stylesReady = true;
        }

        void OnGUI()
        {
            Styles();
            float us = UiScale;
            // logical panel width: at least 440, and it takes ~38 % of the window so wide Game views are used
            float panelW = Mathf.Clamp(Screen.width / us * 0.38f, 440f, 760f);

            // keys: Space = play / pause, F = free cam, Shift+F = full preview, Esc = back to the shot / leave full preview
            var ev = Event.current;
            if (ev.type == EventType.KeyDown && GUIUtility.keyboardControl == 0 && (ev.control || ev.command) && (ev.keyCode == KeyCode.Z || ev.keyCode == KeyCode.Y))
            {
                if (ev.keyCode == KeyCode.Y || ev.shift) RedoApp(); else UndoApp();
                ev.Use();
            }
            if (ev.type == EventType.KeyDown && GUIUtility.keyboardControl == 0 && !PaintStudio.IsOpen)
            {
                if (ev.keyCode == KeyCode.Space) { TogglePlay(); ev.Use(); }
                else if (ev.keyCode == KeyCode.F && !ev.shift && !ev.control && !ev.alt && !ev.command) { ToggleFreeCam(); ev.Use(); }   // [free cam]
                else if (ev.keyCode == KeyCode.F && ev.shift) { SetFullPreview(!fullPreview); ev.Use(); }
                else if (ev.keyCode == KeyCode.Escape && freeCam.On) { FreeCamOff(); ev.Use(); }
                else if (ev.keyCode == KeyCode.Escape && fullPreview) { SetFullPreview(false); ev.Use(); }
            }

            if (fullPreview) { FullPreviewGUI(); return; }

            var area = new Rect(0, 0, Screen.width - panelW * us, Screen.height);
            previewRect = new Rect(area.x + 8, area.y + 8, area.width - 16, area.height - 16);
            paintArea = previewRect;
            // edit mode: the pose editor takes its own panel beside / above the picture (never over it)
            if (!PaintStudio.IsOpen)
            {
                if (FaceTuner.IsOpen) previewRect = FaceTuner.Instance.LayoutPreview(previewRect);   // [face tuner] panel on the left
                if (PoseEditor.Instance != null) previewRect = PoseEditor.Instance.LayoutPreview(previewRect);
                if (previewRT != null) GUI.DrawTexture(previewRect, previewRT, ScaleMode.ScaleToFit, false);
                FreeCamGUI();
            }

            // the control panel is drawn scaled (UiScale) so it stays readable on big / downscaled Game views
            var prevMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(new Vector3(Screen.width - panelW * us, 0, 0), Quaternion.identity, new Vector3(us, us, 1));
            GUILayout.BeginArea(new Rect(0, 0, panelW, Screen.height / us), GUI.skin.box);
            scrollPanel = GUILayout.BeginScrollView(scrollPanel, GUIStyle.none, GUI.skin.verticalScrollbar); // no sideways scrolling
            GUILayout.BeginHorizontal();
            GUILayout.Label("PolyApp · " + (model != null ? model.title : "no script"), head);
            GUI.enabled = undoStack.Count > 0 || (PoseEditor.Instance != null && PoseEditor.Instance.HasUnsavedDraft);
            if (GUILayout.Button(new GUIContent("↶", "Undo (Ctrl+Z)"), GUILayout.Width(30))) UndoApp();
            GUI.enabled = redoStack.Count > 0;
            if (GUILayout.Button(new GUIContent("↷", "Redo (Ctrl+Y)"), GUILayout.Width(30))) RedoApp();
            GUI.enabled = true;
            if (GUILayout.Button("A−", GUILayout.Width(30))) SetUiSize(uiUser - 0.1f);
            if (GUILayout.Button("A+", GUILayout.Width(30))) SetUiSize(uiUser + 0.1f);
            if (GUILayout.Button("⛶ Full", GUILayout.Width(64))) SetFullPreview(true);
            GUILayout.EndHorizontal();

            // transport
            GUILayout.BeginHorizontal();
            GUI.enabled = !busy && model != null;
            if (GUILayout.Button(playing ? "❚❚ Pause" : "▶ Play", GUILayout.Height(28))) TogglePlay();
            if (GUILayout.Button("⏮", GUILayout.Width(40), GUILayout.Height(28))) { t = 0; foreach (var c in chars.Values) c.ResetPhysics(); }
            // [free cam] preview-only camera (never in screenshots / exports / the script)
            if (GUILayout.Button(new GUIContent(freeCam.On ? "● Free cam" : "Free cam", "Move the preview camera freely (F). Right-drag orbit, middle / Shift+right pan, wheel zoom, right + WASD/QE fly, double-click a character to frame her. Esc = back to the shot."), GUILayout.Width(84), GUILayout.Height(28))) ToggleFreeCam();
            if (freeCam.On)
            {
                if (GUILayout.Button(new GUIContent("Back to shot", "Return to the script camera (Esc)"), GUILayout.Width(96), GUILayout.Height(28))) FreeCamOff();
                if (GUILayout.Button(new GUIContent("Copy shot", "Copy this view as a script camera event (JSON) to paste into the timeline"), GUILayout.Width(80), GUILayout.Height(28))) CopyShot();
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            float dur = model != null ? director.Duration : 1;
            float nt = GUILayout.HorizontalSlider(t, 0, dur);
            if (Mathf.Abs(nt - t) > 1e-4f && !busy) { t = nt; playing = false; }
            GUILayout.Label($"{t:0.00} / {dur:0.00} s", small);

            if (DataCleaner.OpenRequested || PlayerPrefs.GetInt("polyapp.open.storage", 0) == 1)
            { DataCleaner.OpenRequested = false; PlayerPrefs.SetInt("polyapp.open.storage", 0); tab = 6; }
            tab = GUILayout.Toolbar(tab, new[] { "Script", "Voices", "Look", "Music", "Moves", "Export", "Storage" });
            GUILayout.Space(4);
            switch (tab)
            {
                case 0: ScriptTab(); break;
                case 1: VoiceTab(); break;
                case 2: LookTab(); break;
                case 3: MusicTab(); break;
                case 4: AnimationsPanel.Draw(() => { director.Rebuild(); MarkDirty(); }); break;
                case 5: ExportTab(); break;
                case 6: DataCleaner.Draw(small, StorageScan); break;   // [data cleaner]
            }

            if (busy)
            {
                GUILayout.Space(6);
                GUILayout.Label(busyMsg, small);
                var r = GUILayoutUtility.GetRect(10, 10, GUILayout.ExpandWidth(true));
                GUI.Box(r, ""); GUI.Box(new Rect(r.x, r.y, r.width * busyFrac, r.height), "");
            }
            if (!string.IsNullOrEmpty(status)) GUILayout.Label(status, small);
            if (!string.IsNullOrEmpty(error)) { var c = GUI.color; GUI.color = new Color(1, .55f, .5f); GUILayout.Label(error, small); GUI.color = c; }
            if (director.Warnings.Count > 0)
                foreach (var w in director.Warnings) GUILayout.Label("• " + w, small);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
            GUI.matrix = prevMatrix;
        }

        Camera uiCam;
        const int UiLayer = 5;
        Camera SetupUiCamera()
        {
            try
            {
                var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
                if (urp == null) return null;
                int count = 0; try { count = urp.rendererDataList.Length; } catch { count = 0; }
                if (count < 2) { Debug.LogWarning("[PolyApp] UI renderer missing (run PolyApp > Setup Project); captions stay in the shot camera."); return null; }
                // a separate BASE camera that renders only the UI layer on top of the finished frame (no clear, no
                // post-processing, plain renderer 1); auto-renders after the shot camera (higher depth) and is called
                // by hand after every manual shot render (UiPass.After)
                var go = new GameObject("UICam");
                go.transform.SetParent(transform, false);
                go.transform.position = new Vector3(0, -500, 0); // far from the set: it only sees the canvas
                uiCam = go.AddComponent<Camera>();
                uiCam.cullingMask = 1 << UiLayer; uiCam.nearClipPlane = 0.01f; uiCam.farClipPlane = 10f;
                uiCam.clearFlags = CameraClearFlags.SolidColor; uiCam.backgroundColor = new Color(0, 0, 0, 0);
                uiCam.allowHDR = false; uiCam.allowMSAA = false;
                uiCam.depth = renderCam.depth + 1;
                var d = uiCam.GetUniversalAdditionalCameraData();
                d.renderType = CameraRenderType.Base; d.renderPostProcessing = false; d.renderShadows = false;
                d.requiresDepthTexture = false; d.requiresColorTexture = false; d.antialiasing = AntialiasingMode.None;
                d.SetRenderer(1);
                renderCam.cullingMask &= ~(1 << UiLayer);
                UiPass.Init(uiCam, renderCam);
                if (!UiPass.Ready) { Destroy(go); uiCam = null; renderCam.cullingMask |= 1 << UiLayer; return null; }
                return uiCam;
            }
            catch (Exception e) { Debug.LogWarning("[PolyApp] UI camera: " + e.Message); return null; }
        }

        void LateUpdate()
        {
            // everything under the overlay canvas lives on the UI layer (captions are created on the fly)
            if (uiCam != null && overlay != null) SetLayer(overlay.transform, UiLayer);
            FreeCamLate();
        }

        // ---------------- [free cam] preview-only free camera (Core/FreeCam.cs) ----------------
        // Applied in LateUpdate = after every script evaluation of the frame (Update, link calls, screenshot coroutines
        // render before this), so screenshots / reviews / camtrace / exports keep the script camera. Never saved.
        readonly FreeCam freeCam = new FreeCam();

        IEnumerable<PolyCharacter> CastChars()
        {
            foreach (var id in director.CastIds) { var c = director.CharacterOf(id); if (c != null) yield return c; }
        }

        void ToggleFreeCam() { if (freeCam.On) FreeCamOff(); else FreeCamOn(); }

        void FreeCamOn()
        {
            if (model == null || busy || freeCam.On) return;
            var pe = PoseEditor.Instance;
            freeCam.Enable(renderCam, CastChars(), pe != null && pe.Who != null ? director.CharacterOf(pe.Who) : null);
            status = "Free cam: right-drag orbit · middle / Shift+right-drag pan · wheel zoom · hold right + WASD/QE fly · double-click a character to frame her · Esc = back to the shot. Preview only.";
            MarkDirty();
        }

        int fcScene = int.MinValue;   // scene index when free cam was switched on
        void FreeCamOff()
        {
            fcScene = int.MinValue;
            if (!freeCam.On) return;
            freeCam.Disable();
            status = "Back to the script camera.";
            MarkDirty();   // re-evaluates the script camera
        }

        void CopyShot()
        {
            if (!freeCam.On || model == null) return;
            string js = freeCam.ShotJson(model.ToScriptTime(t));
            GUIUtility.systemCopyBuffer = js;
            status = "Copied (paste it into the timeline): " + js;
        }

        void FreeCamLate()
        {
            if (!freeCam.On || busy || model == null || (review != null && review.Running) || PaintStudio.IsOpen) return;
            // [free cam] a scene change under t (scrub / play into another world) goes back to the script's shot
            int sc = world is SceneWorld swf ? swf.Focused : 0;
            if (fcScene == int.MinValue) fcScene = sc;
            else if (sc != fcScene) { fcScene = int.MinValue; FreeCamOff(); status = "Free cam off: the scene changed (back to the script camera)."; return; }
            freeCam.Tick(Time.unscaledDeltaTime);
            if (freeCam.Moving)
            {
                renderCam.enabled = true;
                if (uiCam != null) { UiPass.Sync(); uiCam.enabled = true; }
            }
            freeCam.ApplyTo(renderCam);
            director.Rig?.FrontWallsFor(renderCam.transform.position); GlbWorld.Of(director.World)?.Zones(renderCam.transform.position);
            Looks.SetFocus(freeCam.Distance);
        }

        /// <summary>The preview picture inside previewRect (ScaleToFit), GUI coordinates.</summary>
        Rect PreviewFit()
        {
            float a = previewRT != null && previewRT.height > 0 ? previewRT.width / (float)previewRT.height : 9f / 16f;
            var r = previewRect; float w = r.width, h = w / a;
            if (h > r.height) { h = r.height; w = h * a; }
            return new Rect(r.x + (r.width - w) * 0.5f, r.y + (r.height - h) * 0.5f, w, h);
        }

        GUIStyle fcStyle;
        void FreeCamGUI()
        {
            if (!freeCam.On || model == null) return;
            var fit = PreviewFit();
            // badge (drawn by the app on top of the picture: never part of a render)
            if (fcStyle == null) { fcStyle = new GUIStyle(GUI.skin.label) { fontSize = 11, wordWrap = false }; fcStyle.normal.textColor = new Color(1f, 0.86f, 0.35f); }
            // top badge: it is a preview view, never saved
            var top = new Rect(fit.x + 6, fit.y + 6, Mathf.Min(fit.width - 12, 420), 22);
            var oc0 = GUI.color; GUI.color = new Color(0.55f, 0.1f, 0.1f, 0.85f); GUI.DrawTexture(top, Texture2D.whiteTexture); GUI.color = oc0;
            var tst = new GUIStyle(fcStyle) { fontStyle = FontStyle.Bold }; tst.normal.textColor = Color.white;
            GUI.Label(new Rect(top.x + 6, top.y + 3, top.width - 8, 18), "FREE CAM — preview only, not saved · Esc = back to shot", tst);
            var bar = new Rect(fit.x + 6, fit.yMax - 30, Mathf.Min(fit.width - 12, 300), 24);
            var oc = GUI.color; GUI.color = new Color(0.05f, 0.06f, 0.1f, 0.78f); GUI.DrawTexture(bar, Texture2D.whiteTexture); GUI.color = oc;
            GUI.Label(new Rect(bar.x + 6, bar.y + 4, 76, 18), "FREE CAM", fcStyle);
            if (GUI.Button(new Rect(bar.x + 74, bar.y + 2, 120, 20), "Back to shot (Esc)")) FreeCamOff();
            if (GUI.Button(new Rect(bar.x + 198, bar.y + 2, Mathf.Max(40, bar.width - 202), 20), "Copy shot")) CopyShot();
            freeCam.HandleEvent(Event.current, fit, renderCam, CastChars());
        }

        object FreeCamLink(Dictionary<string, string> q)
        {
            if (model == null) return Err("no script loaded");
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            float[] V(string s) { var p = s.Split(','); var r = new float[p.Length]; for (int i = 0; i < p.Length; i++) float.TryParse(p[i], System.Globalization.NumberStyles.Float, inv, out r[i]); return r; }
            var res = new Dictionary<string, object>();
            if (q.TryGetValue("on", out var on)) { if (on == "1" || on == "true") FreeCamOn(); else FreeCamOff(); }
            if (freeCam.On)
            {
                if (q.TryGetValue("orbit", out var o)) { var v = V(o); if (v.Length >= 2) freeCam.Orbit(v[0], v[1]); }
                if (q.TryGetValue("pan", out var p)) { var v = V(p); if (v.Length >= 2) freeCam.Pan(v[0], v[1], PreviewFit().height); }
                if (q.TryGetValue("zoom", out var z)) { var v = V(z); if (v.Length >= 1) freeCam.Zoom(v[0]); }
                if (q.TryGetValue("fly", out var f)) { var v = V(f); if (v.Length >= 3) freeCam.Fly(new Vector3(v[0], v[1], v[2])); }
                if (q.TryGetValue("focus", out var fo)) { var c = director.CharacterOf(fo); if (c != null) freeCam.Focus(c); else res["error"] = "no cast member " + fo; }
                if (q.ContainsKey("settle")) freeCam.Settle();
                if (q.ContainsKey("copy")) { CopyShot(); res["copied"] = GUIUtility.systemCopyBuffer; }
            }
            MarkDirty();
            Vector3 R3(Vector3 x) => new Vector3((float)Math.Round(x.x, 3), (float)Math.Round(x.y, 3), (float)Math.Round(x.z, 3));
            List<object> L(Vector3 x) { x = R3(x); return new List<object> { (double)x.x, (double)x.y, (double)x.z }; }
            res["on"] = freeCam.On;
            if (freeCam.On)
            {
                res["pos"] = L(freeCam.Position); res["pivot"] = L(freeCam.Pivot); res["dist"] = Math.Round(freeCam.Distance, 3);
                res["yaw"] = Math.Round(freeCam.Yaw, 2); res["pitch"] = Math.Round(freeCam.Pitch, 2); res["fov"] = Math.Round(freeCam.Fov, 2);
                res["focus"] = freeCam.FocusId; res["shot_json"] = freeCam.ShotJson(model.ToScriptTime(t));
            }
            // what the preview camera object holds right now (last frame) and where the script camera is at t
            res["preview_cam"] = new Dictionary<string, object> { { "pos", L(renderCam.transform.position) }, { "euler", L(renderCam.transform.eulerAngles) }, { "fov", Math.Round(renderCam.fieldOfView, 2) } };
            if (director.Rig != null) res["script_cam_pos"] = L(director.Rig.PositionAt(t));
            res["t"] = Math.Round(t, 3);
            return res;
        }
        static void SetLayer(Transform t, int layer)
        {
            if (t.gameObject.layer != layer) t.gameObject.layer = layer;
            for (int i = 0; i < t.childCount; i++) SetLayer(t.GetChild(i), layer);
        }

        // ---------------- Undo / Redo (whole app) ----------------
        // Every change that reaches the script (typing + Apply, pose edits, position drags, music / filter written into the
        // script, Claude's edits) is one step. Ctrl+Z / Ctrl+Y / Ctrl+Shift+Z or the ↶ ↷ buttons. An unsaved drag in Edit
        // mode is undone by the pose editor first. Unity's editor can swallow Ctrl+Z, so keys are read twice (IMGUI + Input).
        readonly List<string> undoStack = new List<string>(), redoStack = new List<string>();
        string appliedText; bool historyMuted; int lastUndoFrame = -1;
        const int HistoryMax = 100;

        void ClearHistory() { undoStack.Clear(); redoStack.Clear(); appliedText = null; }

        void RecordHistory()
        {
            if (historyMuted) { appliedText = scriptText; return; }
            if (appliedText != null && appliedText != scriptText)
            {
                undoStack.Add(appliedText);
                if (undoStack.Count > HistoryMax) undoStack.RemoveAt(0);
                redoStack.Clear();
            }
            appliedText = scriptText;
        }

        void UndoApp()
        {
            if (Time.frameCount == lastUndoFrame) return; lastUndoFrame = Time.frameCount;
            if (PaintStudio.IsOpen) { PaintStudio.Instance.UndoKey(false); return; }
            var pe = PoseEditor.Instance;
            if (pe != null && pe.On && pe.HasUnsavedDraft) { pe.Undo(); return; }
            if (undoStack.Count == 0) { status = "Nothing to undo"; return; }
            redoStack.Add(scriptText);
            string s = undoStack[undoStack.Count - 1]; undoStack.RemoveAt(undoStack.Count - 1);
            RestoreText(s, "Undo");
        }

        void RedoApp()
        {
            if (Time.frameCount == lastUndoFrame) return; lastUndoFrame = Time.frameCount;
            if (PaintStudio.IsOpen) { PaintStudio.Instance.UndoKey(true); return; }
            if (redoStack.Count == 0) { status = "Nothing to redo"; return; }
            undoStack.Add(scriptText);
            string s = redoStack[redoStack.Count - 1]; redoStack.RemoveAt(redoStack.Count - 1);
            RestoreText(s, "Redo");
        }

        void RestoreText(string s, string what)
        {
            float keepT = t;
            scriptText = s;
            historyMuted = true; try { ApplyScript(); } finally { historyMuted = false; }
            t = Mathf.Clamp(keepT, 0, director.Duration); playing = false; MarkDirty();
            status = $"{what} ({undoStack.Count} back / {redoStack.Count} forward) — press Save to keep it in the file.";
        }

        /// <summary>Ctrl/Cmd + Z, Y, Shift+Z from the old Input Manager (reaches the app even when the editor eats the IMGUI event).</summary>
        void UndoKeys()
        {
            try
            {
                bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) || Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand);
                if (!ctrl || GUIUtility.keyboardControl != 0) return;
                bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                if (Input.GetKeyDown(KeyCode.Z)) { if (shift) RedoApp(); else UndoApp(); }
                else if (Input.GetKeyDown(KeyCode.Y)) RedoApp();
            }
            catch (InvalidOperationException) { } // new Input System only: the IMGUI path still works
        }

        // ---------------- UI size ----------------
        // auto: grows with the Game view height (a 1080 p Game view shown at 0.6x stays readable); A− / A+ adjust (remembered)
        float uiUser = -1;
        const string PrefUi = "polyapp.ui.size";
        float UiScale
        {
            get
            {
                if (uiUser < 0) uiUser = Mathf.Clamp(PlayerPrefs.GetFloat(PrefUi, 1.15f), 0.6f, 2.5f);
                return Mathf.Clamp(Mathf.Max(1f, Screen.height / 720f) * uiUser, 0.6f, 4f);
            }
        }
        void SetUiSize(float v) { uiUser = Mathf.Clamp(Mathf.Round(v * 20f) / 20f, 0.6f, 2.5f); PlayerPrefs.SetFloat(PrefUi, uiUser); status = $"Interface size {uiUser * 100:0}%"; }

        bool fullPreview;
        bool gameViewWasMaximized;

        /// <summary>Full preview takes over the whole Unity window: the Game view is maximized (all other panels hidden)
        /// and the preview renders at full resolution. Esc / Shift+F / Exit restores the layout.</summary>
        void SetFullPreview(bool on)
        {
            if (on == fullPreview) return;
            fullPreview = on;
            if (on && !hqPreview) { hqPreview = true; EnsureRT(); }
#if UNITY_EDITOR
            try
            {
                var gvType = System.Type.GetType("UnityEditor.GameView,UnityEditor");
                if (gvType != null)
                {
                    var gv = UnityEditor.EditorWindow.GetWindow(gvType, false, null, false);
                    if (gv != null)
                    {
                        if (on) { gameViewWasMaximized = gv.maximized; gv.maximized = true; gv.Focus(); }
                        else if (!gameViewWasMaximized) gv.maximized = false;
                    }
                }
            }
            catch (Exception e) { Debug.LogWarning("[PolyApp] Could not maximize the Game view: " + e.Message); }
#endif
            MarkDirty();
        }

        /// <summary>Full-window preview with a small transport bar (Shift+F / Esc toggles).</summary>
        void FullPreviewGUI()
        {
            GUI.color = Color.black; GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture); GUI.color = Color.white;
            const float barH = 56;
            previewRect = new Rect(0, 4, Screen.width, Screen.height - barH - 8);
            paintArea = previewRect;
            if (!PaintStudio.IsOpen)
            {
                if (FaceTuner.IsOpen) previewRect = FaceTuner.Instance.LayoutPreview(previewRect);   // [face tuner]
                if (PoseEditor.Instance != null) previewRect = PoseEditor.Instance.LayoutPreview(previewRect);
                if (previewRT != null) GUI.DrawTexture(previewRect, previewRT, ScaleMode.ScaleToFit, false);
                FreeCamGUI();
            }

            // transport bar (explicit rects so it is always visible on the black background)
            var bar = new Rect(0, Screen.height - barH, Screen.width, barH);
            GUI.color = new Color(0.16f, 0.16f, 0.19f); GUI.DrawTexture(bar, Texture2D.whiteTexture); GUI.color = Color.white;
            float y = bar.y + 12, x = 12;
            GUI.enabled = !busy && model != null;
            if (GUI.Button(new Rect(x, y, 56, 32), playing ? "❚❚" : "▶")) TogglePlay(); x += 62;
            if (GUI.Button(new Rect(x, y, 44, 32), "⏮")) { t = 0; foreach (var c in chars.Values) c.ResetPhysics(); } x += 56;
            GUI.enabled = true;
            float dur = model != null ? director.Duration : 1;
            float right = Screen.width - 12 - 80 - 8 - 56 - 8 - 96 - 12;
            var track = new Rect(x, y + 6, Mathf.Max(60, right - x), 20);
            GUI.color = new Color(0.32f, 0.32f, 0.38f); GUI.DrawTexture(new Rect(track.x, track.y + 8, track.width, 4), Texture2D.whiteTexture);
            GUI.color = new Color(1f, 0.85f, 0.3f); GUI.DrawTexture(new Rect(track.x, track.y + 8, track.width * Mathf.Clamp01(t / Mathf.Max(0.01f, dur)), 4), Texture2D.whiteTexture);
            GUI.color = Color.white;
            float nt = GUI.HorizontalSlider(track, t, 0, dur);
            if (Mathf.Abs(nt - t) > 1e-4f && !busy) { t = nt; playing = false; }
            x = track.xMax + 12;
            GUI.Label(new Rect(x, y + 6, 96, 22), $"{t:0.0} / {dur:0.0} s", small); x += 104;
            bool hq = GUI.Toggle(new Rect(x, y, 56, 32), hqPreview, "HQ", "Button"); x += 64;
            if (hq != hqPreview) { hqPreview = hq; EnsureRT(); MarkDirty(); }
            if (GUI.Button(new Rect(x, y, 80, 32), "✕ Exit (Esc)")) SetFullPreview(false);
        }

        int RestoreVoices(ScriptModel m)
        {
            var spoken = new List<Line>(); var items = new List<(string, string)>();
            foreach (var l in m.lines)
            {
                l.voice = null;
                if (string.IsNullOrWhiteSpace(l.spoken)) continue;
                string vid = VoiceFor(l.who); if (string.IsNullOrEmpty(vid)) continue;
                spoken.Add(l); items.Add((l.spoken, vid));
            }
            var takes = Voice.TryLoadDialogue(items, m.VoiceParts(spoken)); int n = 0;
            // [voice parts] lines whose part has no take yet: a take recorded before "voice_parts" was set (whole-script
            // chunking) still fits them, free
            bool missing = false; foreach (var tk in takes) if (tk == null) { missing = true; break; }
            if (missing) { var old = Voice.TryLoadDialogue(items); for (int k = 0; k < takes.Length; k++) if (takes[k] == null) takes[k] = old[k]; }
            for (int k = 0; k < spoken.Count; k++)
            {
                if (takes[k] != null) spoken[k].voice = takes[k];
                else if (Voice.TryGetCached(spoken[k].spoken, items[k].Item2, out var vl)) spoken[k].voice = vl;
                if (spoken[k].voice != null) n++;
            }
            return n;
        }

        /// <summary>Re-read every line from the voice cache (free) so new auto-cut settings apply, then retime.</summary>
        void ReapplyCachedVoices()
        {
            if (model == null) return;
            int n = RestoreVoices(model);
            director.Rebuild(); RebuildCues(); MarkDirty();
            status = $"Auto cut applied to {n} cached line(s) · {director.Duration:0.0} s";
        }

        void TogglePlay()
        {
            if (model == null || busy) return;
            if (!playing && t >= director.Duration - 0.01f) { t = 0; foreach (var c in chars.Values) c.ResetPhysics(); }
            playing = !playing;
            if (playing) FreeCamOff();   // [free cam] Play always shows the script's own shots
        }

        bool editJson; GUIStyle jsonStyle;   // [perf] script JSON editor folded by default
        bool showPlaces; string placesText; PolyWorld placesWorld;
        void ScriptTab()
        {
            GUILayout.Label("Scripts (Documents/PolyApp/Scripts + samples)", small);
            ScriptListGUI();
            if (GUILayout.Button("↻ Refresh list")) RefreshScriptList();
            GUILayout.Space(6);
            // [perf] (user 2026-11-06 "heavy and lag"): an IMGUI TextArea lays out the WHOLE script on every GUI event; a 30 kB
            // story script cost ~35 ms per frame (app at 20 fps even while paused). Folded by default; open = no word wrap.
            GUILayout.BeginHorizontal();
            GUILayout.Label($"Script JSON · {(scriptText?.Length ?? 0) / 1024f:0.#} kB", small);
            if (GUILayout.Button(editJson ? "▲ Close editor" : "✎ Edit JSON", GUILayout.Width(150))) editJson = !editJson;
            GUILayout.EndHorizontal();
            if (editJson)
            {
                FindReplaceBar();
                if (jsonStyle == null) { jsonStyle = new GUIStyle(GUI.skin.textArea) { wordWrap = false }; jsonStyle.font = wrap != null ? wrap.font : jsonStyle.font; jsonStyle.fontSize = wrap != null ? wrap.fontSize : jsonStyle.fontSize; }
                scrollScript = GUILayout.BeginScrollView(scrollScript, GUILayout.Height(320));
                GUI.SetNextControlName("scriptArea");
                scriptText = GUILayout.TextArea(scriptText, jsonStyle, GUILayout.ExpandHeight(true));
                SelectPendingMatch();
                GUILayout.EndScrollView();
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Apply")) { FreeCamOff(); ApplyScript(); }
            if (GUILayout.Button("Paste")) { FreeCamOff(); scriptText = GUIUtility.systemCopyBuffer; ApplyScript(); }
            if (GUILayout.Button("Save")) SaveScriptFile();
            GUILayout.EndHorizontal();
            if (world != null)   // [perf] a 170-name wrapped label is laid out on every GUI event: folded by default
            {
                if (GUILayout.Button((showPlaces ? "▾ " : "▸ ") + "Places in this world", small)) { showPlaces = !showPlaces; placesText = null; }
                if (showPlaces) { if (placesText == null || placesWorld != world) { placesText = string.Join(", ", world.Names); placesWorld = world; } GUILayout.Label(placesText, small); }
            }
        }

        // ---------------- [script list] grouped, filterable list of scripts (no file is moved or renamed) ----------------
        // Groups by name rules: Stories (real videos), Corona tests, Tests, Backups, Samples (bundled), + one group per
        // subfolder of Documents/PolyApp/Scripts. ★ pins favourites on top. Collapsed groups / pins live in PlayerPrefs.
        string scriptFilter = "";
        const string PrefCollapsed = "polyapp.scriptGroups.collapsed", PrefPins = "polyapp.scriptGroups.pins";
        HashSet<string> collapsedGroups, pinnedScripts;
        static readonly string[] GroupOrder = { "★ Pinned", "Stories", "Corona tests", "Tests", "Backups", "Samples" };

        HashSet<string> PrefSet(string key, string def)
        {
            var s = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var x in PlayerPrefs.GetString(key, def).Split('|')) if (x.Length > 0) s.Add(x);
            return s;
        }
        void SavePrefSet(string key, HashSet<string> s) { PlayerPrefs.SetString(key, string.Join("|", s)); PlayerPrefs.Save(); }

        string ScriptGroup(string f)
        {
            if (f.Contains("StreamingAssets")) return "Samples";
            string rel = f.StartsWith(PolyPaths.Scripts) ? f.Substring(PolyPaths.Scripts.Length).TrimStart('/', '\\') : Path.GetFileName(f);
            string sub = Path.GetDirectoryName(rel);
            if (!string.IsNullOrEmpty(sub)) return "Folder: " + sub.Replace('\\', '/');
            string n = Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
            if (n.Contains("_before_") || n.Contains("backup") || n.StartsWith("pre_") || n.Contains("_pre_") || n.Contains(".bak")) return "Backups";
            if (n.StartsWith("corona") || n.Contains("noa_corona")) return "Corona tests";
            if (n.Contains("test") || n.Contains("debug") || n.Contains("demo_pose")) return "Tests";
            return "Stories";
        }

        static bool SamePath(string a, string b)
        {
            if (a == null || b == null) return false;
            if (a == b) return true;
            try { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); } catch { return false; }
        }

        string listCacheKey; int scriptFilesVersion;
        readonly List<(string g, List<(string f, string name, bool cur)> rows)> listCache = new List<(string, List<(string, string, bool)>)>();
        void ScriptListGUI()
        {
            if (collapsedGroups == null) collapsedGroups = PrefSet(PrefCollapsed, "Corona tests|Tests|Backups|Samples");
            if (pinnedScripts == null) pinnedScripts = PrefSet(PrefPins, "");
            GUILayout.BeginHorizontal();
            GUILayout.Label("Search", small, GUILayout.Width(44));
            scriptFilter = GUILayout.TextField(scriptFilter ?? "");
            if (scriptFilter.Length > 0 && GUILayout.Button("✕", GUILayout.Width(24))) scriptFilter = "";
            GUILayout.EndHorizontal();
            string flt = (scriptFilter ?? "").Trim().ToLowerInvariant();
            if (Event.current.type == EventType.Layout) AutoRefreshScriptList();   // new / removed files appear without "Refresh list"
            // [perf] grouping / sorting / path compares only when something changed (was every GUI event: several per frame)
            string ck = scriptFiles.Length + "|" + flt + "|" + string.Join("|", pinnedScripts) + "|" + scriptPath + "|" + scriptFilesVersion;
            if (ck != listCacheKey)
            {
                listCacheKey = ck;
                var groups = new Dictionary<string, List<string>>();
                foreach (var f in scriptFiles)
                {
                    if (Path.GetFileName(f) == "_live.json") continue;
                    if (flt.Length > 0 && !Path.GetFileNameWithoutExtension(f).ToLowerInvariant().Contains(flt)) continue;
                    string g = pinnedScripts.Contains(f) ? "★ Pinned" : ScriptGroup(f);
                    if (!groups.TryGetValue(g, out var l)) groups[g] = l = new List<string>();
                    l.Add(f);
                }
                var order = new List<string>(GroupOrder);
                var extra = new List<string>(); foreach (var k in groups.Keys) if (!order.Contains(k)) extra.Add(k);
                extra.Sort(StringComparer.OrdinalIgnoreCase); order.InsertRange(order.Count - 1, extra);
                listCache.Clear();
                foreach (var g in order)
                {
                    if (!groups.TryGetValue(g, out var list)) continue;
                    list.Sort((a, b) => string.Compare(Path.GetFileNameWithoutExtension(a), Path.GetFileNameWithoutExtension(b), StringComparison.OrdinalIgnoreCase));
                    var rows = new List<(string f, string name, bool cur)>();
                    foreach (var f in list) rows.Add((f, Path.GetFileNameWithoutExtension(f), SamePath(f, scriptPath)));
                    listCache.Add((g, rows));
                }
            }
            foreach (var (g, rows) in listCache)
            {
                bool open = flt.Length > 0 || !collapsedGroups.Contains(g);
                bool hasCur = false; foreach (var r in rows) if (r.cur) hasCur = true;
                var list = rows;
                if (GUILayout.Button((open ? "▾ " : "▸ ") + g + "  (" + list.Count + ")" + (hasCur && !open ? "  • open" : ""), small))
                {
                    if (collapsedGroups.Contains(g)) collapsedGroups.Remove(g); else collapsedGroups.Add(g);
                    SavePrefSet(PrefCollapsed, collapsedGroups);
                }
                if (!open) continue;
                foreach (var row in list)
                {
                    string f = row.f; bool cur = row.cur;
                    GUILayout.BeginHorizontal();
                    GUILayout.Space(10);
                    var oc = GUI.backgroundColor;
                    if (cur) GUI.backgroundColor = new Color(1f, 0.82f, 0.3f);
                    string name = row.name + (cur ? "   ◀ open" : "");
                    if (GUILayout.Button(name)) { OpenScript(f); t = 0; }
                    GUI.backgroundColor = oc;
                    bool pin = pinnedScripts.Contains(f);
                    if (GUILayout.Button(pin ? "★" : "☆", GUILayout.Width(26)))
                    {
                        if (pin) pinnedScripts.Remove(f); else pinnedScripts.Add(f);
                        SavePrefSet(PrefPins, pinnedScripts);
                    }
                    GUILayout.EndHorizontal();
                }
            }
        }

        // ---------------- Find / Replace in the script text ----------------
        string findText = "", replText = ""; bool findCase; int findPos = -1, pendingSel = -1, pendingLen;
        StringComparison FindCmp => findCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

        int CountMatches()
        {
            if (string.IsNullOrEmpty(findText) || string.IsNullOrEmpty(scriptText)) return 0;
            int n = 0, i = 0;
            while ((i = scriptText.IndexOf(findText, i, FindCmp)) >= 0) { n++; i += findText.Length; }
            return n;
        }

        void FindReplaceBar()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("Find", small, GUILayout.Width(48));
            string nf = GUILayout.TextField(findText);
            if (nf != findText) { findText = nf; findPos = -1; }
            findCase = GUILayout.Toggle(findCase, "Aa", "Button", GUILayout.Width(34));
            if (GUILayout.Button("Next", GUILayout.Width(52))) FindNext();
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label("Replace", small, GUILayout.Width(48));
            replText = GUILayout.TextField(replText);
            if (GUILayout.Button("Replace", GUILayout.Width(66))) ReplaceOne();
            if (GUILayout.Button("All", GUILayout.Width(40))) ReplaceAll();
            GUILayout.EndHorizontal();
            if (!string.IsNullOrEmpty(findText)) GUILayout.Label(CountMatches() + " match(es)", small);
        }

        void FindNext()
        {
            if (string.IsNullOrEmpty(findText)) return;
            int i = scriptText.IndexOf(findText, Mathf.Clamp(findPos + 1, 0, scriptText.Length), FindCmp);
            if (i < 0) i = scriptText.IndexOf(findText, 0, FindCmp); // wrap around
            if (i < 0) { status = "Not found: " + findText; findPos = -1; return; }
            findPos = i; pendingSel = i; pendingLen = findText.Length;
            GUI.FocusControl("scriptArea");
            // scroll near the line (approximate: lines before the match x line height)
            int line = 0; for (int k = 0; k < i; k++) if (scriptText[k] == '\n') line++;
            scrollScript.y = Mathf.Max(0, line * wrap.lineHeight - 60);
        }

        void SelectPendingMatch()
        {
            if (pendingSel < 0 || GUI.GetNameOfFocusedControl() != "scriptArea") return;
            if (Event.current.type != EventType.Repaint && Event.current.type != EventType.Layout) return;
            var te = (TextEditor)GUIUtility.GetStateObject(typeof(TextEditor), GUIUtility.keyboardControl);
            if (te == null) return;
            te.text = scriptText;
            te.selectIndex = Mathf.Clamp(pendingSel, 0, scriptText.Length);
            te.cursorIndex = Mathf.Clamp(pendingSel + pendingLen, 0, scriptText.Length);
            pendingSel = -1;
        }

        void ReplaceOne()
        {
            if (string.IsNullOrEmpty(findText)) return;
            bool atMatch = findPos >= 0 && findPos + findText.Length <= scriptText.Length && string.Compare(scriptText, findPos, findText, 0, findText.Length, FindCmp) == 0;
            if (!atMatch) { FindNext(); return; } // first press finds, next press replaces
            scriptText = scriptText.Substring(0, findPos) + replText + scriptText.Substring(findPos + findText.Length);
            findPos += replText.Length - 1;
            ApplyScript(); // one undo step
            status = "Replaced 1 (" + CountMatches() + " left). Press Save to keep it in the file.";
            FindNext();
        }

        void ReplaceAll()
        {
            if (string.IsNullOrEmpty(findText)) return;
            int n = CountMatches(); if (n == 0) { status = "Not found: " + findText; return; }
            var sb = new System.Text.StringBuilder(); int i = 0, j;
            while ((j = scriptText.IndexOf(findText, i, FindCmp)) >= 0) { sb.Append(scriptText, i, j - i).Append(replText); i = j + findText.Length; }
            sb.Append(scriptText, i, scriptText.Length - i);
            scriptText = sb.ToString(); findPos = -1;
            ApplyScript(); // one undo step (Ctrl+Z undoes all of them)
            status = "Replaced " + n + ". Press Save to keep it in the file.";
        }

        void VoiceTab()
        {
            // ---- voices for the cast (remembered per character; list is cached on disk, refreshed by itself) ----
            if (model != null)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("Voices", head);
                if (GUILayout.Button(new GUIContent("🎲 Re-roll all auto", "New random voices for every cast member marked (auto)"), GUILayout.Width(150))) RerollVoice("all");
                GUILayout.EndHorizontal();
                GUILayout.Label("Noa is locked to MALACHA. A hidden narrator starts on MALACHA and can be changed. Others without a pick get a random voice (auto) that stays the same.", small);
                var speak = SpeakingIds(model);
                int nonSpeaking = 0;
                foreach (var c in model.cast) if (!speak.Contains(c.id)) nonSpeaking++;
                for (int pass = 0; pass < 2; pass++)
                {
                    if (pass == 1)
                    {
                        if (nonSpeaking == 0) break;
                        GUILayout.Space(4);
                        if (GUILayout.Button((showNonSpeaking ? "▼ " : "▶ ") + $"Non-speaking ({nonSpeaking})", small)) showNonSpeaking = !showNonSpeaking;
                        if (!showNonSpeaking) break;
                    }
                foreach (var c in model.cast)
                {
                    if (speak.Contains(c.id) != (pass == 0)) continue;
                    var (cur, src) = ResolveVoice(model, c.id);
                    bool locked = src == "locked";
                    bool narr = IsVoiceOnlyNarrator(c);
                    string tag = locked ? "  (locked)" : src == "auto" ? "  (auto)" : src == "default" ? (narr ? "  (narrator default)" : "  (robot default)") : src == "type" ? "  (remembered)" : src == "script" ? "  (script)" : "";
                    GUILayout.BeginHorizontal();
                    GUILayout.Label(c.name, GUILayout.Width(90));
                    bool open = voicePickFor == c.id;
                    GUI.enabled = !locked;
                    if (GUILayout.Button((string.IsNullOrEmpty(cur) ? "pick a voice" : NameOf(cur).Trim()) + tag + (locked ? "" : open ? "  ▲" : "  ▼"))) voicePickFor = open ? null : c.id;
                    if (!locked && !narr && GUILayout.Button(new GUIContent("🎲", "Re-roll: another random voice"), GUILayout.Width(30))) { RerollVoice(c.id); voicePickFor = null; }
                    GUI.enabled = true;
                    GUILayout.EndHorizontal();
                    if (voicePickFor == c.id && !locked)
                    {
                        if (voices == null || voices.Count == 0) GUILayout.Label(string.IsNullOrEmpty(Voice.ApiKey) ? "Save your ElevenLabs key below first." : "Loading your voices…", small);
                        else
                        {
                            voiceScroll = GUILayout.BeginScrollView(voiceScroll, GUILayout.Height(Mathf.Min(220, 24 * voices.Count + 6)));
                            foreach (var v in voices)
                                if (GUILayout.Button((v.id == cur ? "● " : "   ") + v.name)) { SetVoice(c, v.id); voicePickFor = null; }
                            GUILayout.EndScrollView();
                        }
                        GUILayout.BeginHorizontal();
                        GUILayout.Label("or paste ID", small, GUILayout.Width(70));
                        voiceIdField = GUILayout.TextField(voiceIdField ?? "");
                        if (GUILayout.Button("Set", GUILayout.Width(40)) && !string.IsNullOrWhiteSpace(voiceIdField)) { SetVoice(c, voiceIdField.Trim()); voiceIdField = ""; voicePickFor = null; }
                        if (src != "auto" && src != "script" && GUILayout.Button(new GUIContent("Auto", "Forget the pick: back to the automatic voice"), GUILayout.Width(48))) { ClearVoicePick(c); ReapplyCachedVoices(); voicePickFor = null; }
                        GUILayout.EndHorizontal();
                    }
                }
                }
                GUILayout.Space(4);
                GUI.enabled = !busy;
                if (GUILayout.Button(new GUIContent("Clean voice cache", "Deletes old ElevenLabs takes no saved script uses (takes your scripts use are kept)"), GUILayout.Height(22)))
                { var r = CleanVoiceCache(0); status = $"Voice cache: removed {r.takes} unused take(s), {r.bytes / 1048576f:0.0} MB freed"; }
                if (!askVoices)
                {
                    if (GUILayout.Button("Generate voiceover", GUILayout.Height(30)))
                    { if (AnyVoiced()) askVoices = true; else StartCoroutine(GenerateVoices()); }
                }
                else
                {
                    GUILayout.Label("This script already has voices. Keep them or record new takes?", small);
                    GUILayout.BeginHorizontal();
                    if (GUILayout.Button(new GUIContent("Reuse saved voices", "Free: uses the takes already recorded (only changed lines are voiced)"), GUILayout.Height(30))) StartCoroutine(GenerateVoices(false));
                    if (GUILayout.Button(new GUIContent("Make new takes", "Records the whole script again and replaces the old voices (uses ElevenLabs credits)"), GUILayout.Height(30))) StartCoroutine(GenerateVoices(true));
                    if (GUILayout.Button("Cancel", GUILayout.Width(64), GUILayout.Height(30))) askVoices = false;
                    GUILayout.EndHorizontal();
                }
                GUI.enabled = true;
                int vdone = 0; foreach (var l in model.lines) if (l.voice != null) vdone++;
                GUILayout.Label($"{vdone} of {model.lines.Count} lines voiced (cached lines are free)", small);
            }

            GUILayout.Space(6);
            if (!string.IsNullOrEmpty(Voice.ApiKey) && !editKey)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("ElevenLabs key saved ✓", small);
                if (GUILayout.Button("Change", GUILayout.Width(70))) editKey = true;
                if (GUILayout.Button("↻ Voices", GUILayout.Width(80))) RefreshVoices();
                GUILayout.EndHorizontal();
            }
            else
            {
                GUILayout.Label("ElevenLabs API key", small);
                apiKeyField = GUILayout.PasswordField(apiKeyField ?? "", '•');
                if (GUILayout.Button("Save key")) { Voice.ApiKey = apiKeyField; PlayerPrefs.Save(); editKey = false; status = "Key saved on this computer."; RefreshVoices(); }
            }
            GUILayout.Space(4);
            GUILayout.Label("Voice model: Eleven v4", head);
            GUILayout.Label($"Stability {Voice.Stability:0.00}", small);
            float st = GUILayout.HorizontalSlider(Voice.Stability, 0, 1);
            GUILayout.Label($"Similarity {Voice.Similarity:0.00}", small);
            float sm = GUILayout.HorizontalSlider(Voice.Similarity, 0, 1);
            if (Mathf.Abs(st - Voice.Stability) > 0.004f) Voice.Stability = Mathf.Round(st * 100) / 100;
            if (Mathf.Abs(sm - Voice.Similarity) > 0.004f) Voice.Similarity = Mathf.Round(sm * 100) / 100;

            GUILayout.Space(6);
            GUILayout.Label("Auto cut", head);
            bool on = GUILayout.Toggle(Silence.On, " Remove silence inside lines");
            if (on != Silence.On) Silence.On = on;
            GUILayout.Label($"Keep silence {Silence.Keep:0.00} s (pauses become at most {2 * Silence.Keep:0.00} s)", small);
            float kp = GUILayout.HorizontalSlider(Silence.Keep, 0, 0.4f);
            if (Mathf.Abs(kp - Silence.Keep) > 0.004f) Silence.Keep = Mathf.Round(kp * 100) / 100;
            GUILayout.Label($"Threshold {Silence.Db:0} dB", small);
            float db = GUILayout.HorizontalSlider(Silence.Db, -70, -20);
            if (Mathf.Abs(db - Silence.Db) > 0.5f) Silence.Db = Mathf.Round(db);
            GUILayout.Label($"Min pause {Silence.MinSil:0.00} s", small);
            float ms = GUILayout.HorizontalSlider(Silence.MinSil, 0.02f, 1f);
            if (Mathf.Abs(ms - Silence.MinSil) > 0.004f) Silence.MinSil = Mathf.Round(ms * 100) / 100;
            bool tight = GUILayout.Toggle(Silence.CutDeadAir, " Cut dead air between lines (keeps beats > 0.9 s)");
            if (tight != Silence.CutDeadAir) Silence.CutDeadAir = tight;
            GUILayout.BeginHorizontal();
            GUI.enabled = !busy && model != null;
            if (GUILayout.Button("Apply to voices (free)")) ReapplyCachedVoices();
            GUI.enabled = true;
            if (GUILayout.Button("Use Polybox defaults")) { Voice.ResetDefaults(); ReapplyCachedVoices(); }
            GUILayout.EndHorizontal();

        }

        string voicePickFor, voiceIdField; bool editKey; Vector2 voiceScroll; bool showNonSpeaking, lookAdvanced;

        void SetVoice(CastDef c, string id)
        {
            if (IsNoaVoice(c)) return; // locked to MALACHA
            PlayerPrefs.SetString("polyapp.voice." + c.id, id);
            // the same character keeps its voice in every script (not for cartoon extras: they all share the type "extra")
            if (CharKey(c.type) != "extra" && !IsVoiceOnlyNarrator(c)) PlayerPrefs.SetString("polyapp.voice.type." + c.type, id);
            PlayerPrefs.DeleteKey("polyapp.voice.default"); // the old global default leaked Noa's voice onto everyone
            PlayerPrefs.SetInt("polyapp.voice.rollsig", PlayerPrefs.GetInt("polyapp.voice.rollsig", 0) + 1);
            PlayerPrefs.Save();
            ReapplyCachedVoices();
            status = $"{c.name} now uses {NameOf(id)} (saved).";
        }

        string VoicesFile => Path.Combine(PolyPaths.UserRoot, "voices.json");

        void LoadVoiceListFromDisk()
        {
            try
            {
                if (!File.Exists(VoicesFile)) return;
                if (!(Json.Parse(File.ReadAllText(VoicesFile)) is List<object> l)) return;
                var list = new List<(string id, string name)>();
                foreach (var o in l) if (o is Dictionary<string, object> d) list.Add((d.S("id", ""), d.S("name", "")));
                if (list.Count > 0) voices = list;
            }
            catch { }
        }

        /// <summary>Fetch the voice list in the background and remember it on disk (no button needed).</summary>
        void RefreshVoices()
        {
            if (string.IsNullOrEmpty(Voice.ApiKey) || voicesLoading) return;
            voicesLoading = true;
            StartCoroutine(Voice.ListVoices((list, e) =>
            {
                voicesLoading = false;
                if (e != null) { error = e; return; }
                voices = list;
                try
                {
                    var l = new List<object>();
                    foreach (var v in list) l.Add(new Dictionary<string, object> { { "id", v.id }, { "name", v.name } });
                    File.WriteAllText(VoicesFile, Json.Write(l));
                }
                catch { }
            }));
        }

        string NameOf(string id)
        {
            if (voices != null) foreach (var v in voices) if (v.id == id) return v.name;
            return id;
        }

        static readonly string[] captionStyles = { "phrase", "word", "line", "off" };

        void LookTab()
        {
            // ---- master strength ----
            string shown = director.CurrentLookName ?? model?.filter ?? "cinematic";
            var info = Looks.Info(shown);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Look: " + info.label + (string.IsNullOrEmpty(lookOverride) ? "  (from the script)" : "") + (director.LookCustom != null ? "  (custom)" : ""), head);
            GUILayout.EndHorizontal();
            float s0 = director.CurrentStrength;
            GUILayout.BeginHorizontal();
            GUILayout.Label($"Effect strength  {Mathf.RoundToInt(s0 * 100)} %" + (director.LookStrengthOverride.HasValue ? "" : "  (script)"), small, GUILayout.Width(190));
            if (GUILayout.Button("0", GUILayout.Width(34))) SetLookStrength("0");
            if (GUILayout.Button("50", GUILayout.Width(34))) SetLookStrength("0.5");
            if (GUILayout.Button("100", GUILayout.Width(40))) SetLookStrength("1");
            GUI.enabled = director.LookStrengthOverride.HasValue;
            if (GUILayout.Button(new GUIContent("script", "Use the strength written in the script"), GUILayout.Width(52))) SetLookStrength("script");
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            float s1 = GUILayout.HorizontalSlider(s0, 0f, 1.5f, GUILayout.Height(18));
            if (Mathf.Abs(s1 - s0) > 0.004f) SetLookStrength((Mathf.Round(s1 * 100) / 100).ToString(System.Globalization.CultureInfo.InvariantCulture));
            GUILayout.Label("0 % = clean picture, 100 % = the look as designed, up to 150 % = stronger. Scales every setting below.", small);

            // ---- look grid ----
            GUILayout.Space(4);
            bool fromScript = string.IsNullOrEmpty(lookOverride) && !director.LookStrengthOverride.HasValue && director.LookCustom == null;
            if (GUILayout.Toggle(fromScript, "Use the script's look" + (fromScript ? " ✓" : ""), "Button", GUILayout.Height(24)) && !fromScript) { SetLook(""); director.LookCustom = null; }
            if (lookBtn == null)
            {
                lookBtn = new GUIStyle(GUI.skin.button) { alignment = TextAnchor.MiddleLeft, wordWrap = true, fontSize = 11, richText = true };
                lookBtn.padding = new RectOffset(34, 4, 3, 3);
            }
            const int cols = 2;
            for (int i = 0; i < Looks.Catalog.Length; i += cols)
            {
                GUILayout.BeginHorizontal();
                for (int j = i; j < Mathf.Min(i + cols, Looks.Catalog.Length); j++)
                {
                    var li = Looks.Catalog[j];
                    bool on = shown == li.name && !string.IsNullOrEmpty(lookOverride) || (string.IsNullOrEmpty(lookOverride) && shown == li.name);
                    var lbl = (on ? "● " : "") + "<b>" + li.label + "</b>\n" + li.desc;
                    if (GUILayout.Button(lbl, lookBtn, GUILayout.Height(40), GUILayout.MinWidth(100))) SetLook(li.name);
                    var r = GUILayoutUtility.GetLastRect();
                    if (Event.current.type == EventType.Repaint) GUI.DrawTexture(new Rect(r.x + 5, r.y + 6, 24, r.height - 12), Swatch(li), ScaleMode.StretchToFill);
                }
                GUILayout.EndHorizontal();
            }

            // ---- save ----
            GUI.enabled = model != null && !busy && (!string.IsNullOrEmpty(lookOverride) || director.LookStrengthOverride.HasValue || director.LookCustom != null);
            if (GUILayout.Button("Save this look + strength into the script", GUILayout.Height(26))) SaveLookIntoScript();
            GUI.enabled = true;

            // ---- advanced (the individual values = the look at 100 %) ----
            GUILayout.Space(4);
            if (GUILayout.Button((lookAdvanced ? "▼ " : "▶ ") + "Advanced (every value of the look)", GUILayout.Height(22))) lookAdvanced = !lookAdvanced;
            var cur = director.LookCustom ?? director.CurrentDesign;
            if (lookAdvanced && cur != null)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("Values at 100 % (the master strength scales them)", small);
                if (GUILayout.Button("Reset", GUILayout.Width(60))) { director.LookCustom = null; MarkDirty(); }
                GUILayout.EndHorizontal();
                string grp = null;
                for (int i = 0; i < LookParams.Sliders.Length; i++)
                {
                    var sl = LookParams.Sliders[i];
                    if (LookParams.SliderGroups[i] != grp) { grp = LookParams.SliderGroups[i]; GUILayout.Label(grp, head); }
                    float v = cur.Get(sl.key);
                    GUILayout.Label($"{sl.label}  {v:0.00}", small);
                    float nv = GUILayout.HorizontalSlider(v, sl.min, sl.max);
                    if (Mathf.Abs(nv - v) > (sl.max - sl.min) * 0.002f)
                    {
                        if (director.LookCustom == null) director.LookCustom = cur.Clone();
                        director.LookCustom.Set(sl.key, Mathf.Round(nv * 100) / 100);
                        cur = director.LookCustom; MarkDirty();
                    }
                }
            }

            // ---- character shading (PolyApp/CharacterSoft) ----
            GUILayout.Space(6);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Character shading", head);
            if (GUILayout.Button("Reset", GUILayout.Width(60))) { foreach (var k in CharShadeKeys) PlayerPrefs.DeleteKey("polyapp.shade." + k.prop); ApplyCharShading(); MarkDirty(); }
            GUILayout.EndHorizontal();
            foreach (var k in CharShadeKeys)
            {
                float v = PlayerPrefs.GetFloat("polyapp.shade." + k.prop, k.def);
                GUILayout.Label($"{k.label}  {v:0.00}", small);
                float nv = GUILayout.HorizontalSlider(v, k.min, k.max);
                if (Mathf.Abs(nv - v) > 0.004f) { PlayerPrefs.SetFloat("polyapp.shade." + k.prop, Mathf.Round(nv * 100) / 100); ApplyCharShading(); MarkDirty(); }
            }

            if (model != null)
            {
                GUILayout.Label("Captions", small);
                GUILayout.BeginHorizontal();
                foreach (var s in captionStyles) if (GUILayout.Toggle(model.captionStyle == s, s, "Button") && model.captionStyle != s) { model.captionStyle = s; MarkDirty(); }
                GUILayout.EndHorizontal();
            }
            GUILayout.Space(6);
            bool hq = GUILayout.Toggle(hqPreview, " Full-resolution preview (slower)");
            if (hq != hqPreview) { hqPreview = hq; EnsureRT(); MarkDirty(); }
            GUILayout.Label("Preview renders at half resolution to stay fast. Exports are always full resolution.", small);
        }

        static readonly (string prop, string label, float def, float min, float max)[] CharShadeKeys =
        {
            ("_Glow", "Self glow (clean whites)", 0f, 0f, 0.6f), ("_Wrap", "Soft light wrap", 0.3f, 0f, 1f),
            ("_ShadowSoft", "Shadow strength on her", 0.75f, 0f, 1f), ("_Rim", "Rim light", 0.22f, 0f, 1f),
            ("_Warm", "Warm skin edge", 0.4f, 0f, 1f), ("_Ambient", "Room light on her", 0.7f, 0f, 2f),
        };

        /// <summary>Push the saved character-shading values onto every character material (face keeps a little extra glow).</summary>
        void ApplyCharShading()
        {
            foreach (var ch in chars.Values)
            {
                if (ch == null) continue;
                foreach (var r in ch.Renderers)
                {
                    if (r == null) continue;
                    foreach (var m in r.sharedMaterials)
                    {
                        if (m == null || m.shader == null || m.shader.name != "PolyApp/CharacterSoft") continue;
                        bool face = m.name.IndexOf("face", StringComparison.OrdinalIgnoreCase) >= 0;
                        foreach (var k in CharShadeKeys)
                        {
                            float v = PlayerPrefs.GetFloat("polyapp.shade." + k.prop, k.def);
                            if (face && k.prop == "_Glow") v += 0.04f;
                            if (face && k.prop == "_Rim") v *= 0.5f;
                            m.SetFloat(k.prop, v);
                        }
                    }
                }
            }
        }

        void SetLook(string n)
        {
            n = string.IsNullOrEmpty(n) ? "" : Looks.Normalize(n);
            if (string.IsNullOrEmpty(n)) director.LookStrengthOverride = null; // "script" = the script's look AND strength
            if (lookOverride == n) { MarkDirty(); return; }
            lookOverride = n; director.LookOverride = string.IsNullOrEmpty(n) ? null : n; director.LookCustom = null; MarkDirty();
        }

        /// <summary>Master "Effect strength": "0".."1.5", or "script" / "" = the script's strength.</summary>
        void SetLookStrength(string s)
        {
            if (string.IsNullOrEmpty(s) || s == "script") director.LookStrengthOverride = null;
            else if (float.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var f))
                director.LookStrengthOverride = Mathf.Clamp(f > 1.5f && f <= 150f ? f / 100f : f, 0f, 1.5f); // 50 = 50 %
            MarkDirty();
        }

        Dictionary<string, object> LookInfoObj()
        {
            string name = !string.IsNullOrEmpty(lookOverride) ? lookOverride : (director.CurrentLookName ?? model?.filter);
            float st = director.LookStrengthOverride ?? (string.IsNullOrEmpty(lookOverride) ? director.CurrentStrength : 1f);
            return new Dictionary<string, object> {
                { "look", name }, { "strength", Math.Round(st, 3) }, { "from_script", string.IsNullOrEmpty(lookOverride) },
                { "strength_from_script", !director.LookStrengthOverride.HasValue }, { "custom", director.LookCustom != null },
                { "script_filter", model?.raw?.Get("filter") } };
        }

        GUIStyle lookBtn; readonly Dictionary<string, Texture2D> swatches = new Dictionary<string, Texture2D>();
        Texture2D Swatch(LookInfo li)
        {
            if (swatches.TryGetValue(li.name, out var tx) && tx != null) return tx;
            tx = new Texture2D(1, 8, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            for (int y = 0; y < 8; y++) tx.SetPixel(0, y, Color.Lerp(li.a, li.b, y / 7f));
            tx.Apply(); swatches[li.name] = tx; return tx;
        }

        /// <summary>Write the current look into the script's "filter" object: {"style", "strength"} (+ Advanced values) (then reload).</summary>
        void SaveLookIntoScript()
        {
            if (model == null) return;
            string style = director.CurrentLookName ?? model.filter;
            var f = new Dictionary<string, object> { { "style", style }, { "strength", Math.Round(director.CurrentStrength, 2) } };
            if (director.LookCustom != null)
            {
                var def = Looks.Defaults(style);
                foreach (var sl in LookParams.Sliders) { float x = director.LookCustom.Get(sl.key); if (Mathf.Abs(x - def.Get(sl.key)) > 1e-4f) f[sl.key] = Math.Round(x, 3); }
            }
            else if (Looks.Normalize(style) == Looks.Normalize(model.filter) && model.filterParams != null)
                foreach (var kv in model.filterParams) if (kv.Key != "style" && kv.Key != "strength") f[kv.Key] = kv.Value; // keep the script's own values
            model.raw["filter"] = f;
            scriptText = Json.Write(model.raw);
            director.LookCustom = null; lookOverride = ""; director.LookOverride = null; director.LookStrengthOverride = null;
            ApplyScript();
            status = "Look saved into the script (press Save to keep the file).";
        }

        // ---------------- /handtrace?who=&from=&to=&fps=60: per-frame hand motion (find pops / snaps) ----------------
        /// <summary>Samples the character's hands every 1/fps s (hand position relative to the character root, so walking is
        /// not counted), reports the max per-frame jump and every frame whose jump is > 3x the mean of its neighbours and
        /// > 1.5 cm (a pop, not a fast move). Restores the user's frame afterwards.</summary>
        static float[] V3cm(Vector3 v) => new[] { Mathf.Round(v.x * 1000f) / 10f, Mathf.Round(v.y * 1000f) / 10f, Mathf.Round(v.z * 1000f) / 10f };
        object HandTrace(Dictionary<string, string> q)
        {
            if (busy) return Err("busy: " + busyMsg);
            string who = q.TryGetValue("who", out var w0) ? w0 : null;
            var ch = director.CharacterOf(who); if (ch == null) return Err("no character " + who);
            float from = QFloat(q, "from", 0), to = Mathf.Min(QFloat(q, "to", director.Duration), director.Duration), fps = QFloat(q, "fps", 60);
            float dt = 1f / Mathf.Max(10, fps);
            if ((to - from) / dt > 2400) return Err("range too long: max 2400 samples per call (e.g. 40 s at 60 fps); split it");
            var P = new List<Vector3>[2] { new List<Vector3>(), new List<Vector3>() }; var T = new List<float>();
            // dbg=1: per sample, what the solid-body loop saw (depths in cm per pass) - read-only, at most 120 samples
            bool dbg = q.TryGetValue("dbg", out var dbg0) && (dbg0 == "1" || dbg0 == "true"); var dbgOut = new List<object>();
            string[] bonesQ = q.TryGetValue("bones", out var bq0) && !string.IsNullOrEmpty(bq0) ? bq0.Split(',') : null;
            ch.perfDbgOn = dbg;
            try
            {
                for (float tt = from; tt <= to + 1e-4f; tt += dt)
                {
                    director.Evaluate(tt);
                    for (int s = 0; s < 2; s++) { var h = ch.HandWorld(s); P[s].Add(h.HasValue ? ch.transform.InverseTransformPoint(h.Value) : Vector3.zero); }
                    T.Add(tt);
                    if (dbg && dbgOut.Count < 120) dbgOut.Add(new Dictionary<string, object> { { "t", Mathf.Round(tt * 1000) / 1000f }, { "L", ch.perfDbg[0] }, { "R", ch.perfDbg[1] }, { "Lpos_cm", V3cm(P[0][P[0].Count - 1]) }, { "Rpos_cm", V3cm(P[1][P[1].Count - 1]) } });
                    // bones=Hips,Head: WORLD positions (cm) of those bones and of the root per sample (walk stops, bounces)
                    if (bonesQ != null && dbgOut.Count < 240)
                    {
                        var row = new Dictionary<string, object> { { "t", Mathf.Round(tt * 1000) / 1000f }, { "root", V3cm(ch.transform.position) } };
                        foreach (var bn in bonesQ) { var bt = ch.Bone(bn); if (bt) row[bn] = V3cm(bt.position); }
                        dbgOut.Add(row);
                    }
                }
            }
            finally { ch.perfDbgOn = false; }
            director.Evaluate(t); MarkDirty();
            var pops = new List<object>(); float max = 0; float maxT = 0; string maxSide = "";
            for (int s = 0; s < 2; s++)
            {
                var p = P[s]; int n = p.Count;
                var j = new float[n]; for (int i = 1; i < n; i++) j[i] = (p[i] - p[i - 1]).magnitude;
                for (int i = 1; i < n; i++)
                {
                    if (j[i] > max) { max = j[i]; maxT = T[i]; maxSide = s == 0 ? "L" : "R"; }
                    float nb = 0; int c = 0; for (int o = -3; o <= 3; o++) { int x = i + o; if (o == 0 || x < 1 || x >= n) continue; nb += j[x]; c++; }
                    nb = c > 0 ? nb / c : 0;
                    if (j[i] > 0.015f && j[i] > 3f * nb && pops.Count < 60)
                        pops.Add(new Dictionary<string, object> { { "t", Mathf.Round(T[i] * 1000) / 1000f }, { "hand", s == 0 ? "L" : "R" }, { "jump_cm", Mathf.Round(j[i] * 1000) / 10f }, { "neighbours_cm", Mathf.Round(nb * 1000) / 10f } });
                }
            }
            return new Dictionary<string, object> { { "who", who }, { "from", from }, { "to", to }, { "samples", T.Count }, { "max_jump_cm", Mathf.Round(max * 1000) / 10f }, { "max_at", maxT }, { "max_hand", maxSide }, { "pops", pops }, { "dbg", dbg || bonesQ != null ? dbgOut : null } };
        }

        // ---------------- [touch 2026-11-09] /touch?a=&ap=&b=&bp=  (or at=x,y,z) &from=&to=&step=&cm= ----------------
        /// <summary>READ-ONLY measuring tool (changes nothing in any script / render). Distance per sample between a body part of
        /// character a and a body part of character b (or a world point "at=x,y,z"), so "do the hands touch / does the hand hold
        /// the arm" is a NUMBER, not a guess. Parts: rhand / lhand (palm centre: hand bone -> middle-finger base), rwrist / lwrist,
        /// rforearm / lforearm, rupperarm / lupperarm, head, chest, hips, or any bone name. Returns min / mean (cm), the time ranges
        /// closer than "cm" (default 6 = touching) and samples every ~0.25 s. Restores the user's frame afterwards.</summary>
        object TouchTrace(Dictionary<string, string> q)
        {
            if (busy) return Err("busy: " + busyMsg);
            string a = q.TryGetValue("a", out var a0) ? a0 : null, b = q.TryGetValue("b", out var b0) ? b0 : null;
            var ca = director.CharacterOf(a); if (ca == null) return Err("no character " + a);
            PolyCharacter cb = null; Vector3? at = null;
            if (q.TryGetValue("at", out var ats))
            {
                var sp = ats.Split(',');
                if (sp.Length < 3) return Err("at=x,y,z");
                var ci = System.Globalization.CultureInfo.InvariantCulture; var ns = System.Globalization.NumberStyles.Float;
                if (!float.TryParse(sp[0], ns, ci, out var ax) || !float.TryParse(sp[1], ns, ci, out var ay) || !float.TryParse(sp[2], ns, ci, out var az)) return Err("at=x,y,z");
                at = new Vector3(ax, ay, az);
            }
            else { cb = director.CharacterOf(b); if (cb == null) return Err("no character " + b + " (or give at=x,y,z)"); }
            string ap = q.TryGetValue("ap", out var ap0) ? ap0 : "rhand", bp = q.TryGetValue("bp", out var bp0) ? bp0 : "lhand";
            float from = QFloat(q, "from", 0), to = Mathf.Min(QFloat(q, "to", director.Duration), director.Duration);
            float step = Mathf.Max(0.01f, QFloat(q, "step", 0.05f)), lim = QFloat(q, "cm", 6f) / 100f;
            bool flat = q.TryGetValue("flat", out var fl0) && (fl0 == "1" || fl0 == "true");
            Vector2? colY = null;   // col=y0,y1 (with at= and ap=rsword/lsword): the target is a vertical column
            if (q.TryGetValue("col", out var cy0))
            {
                var cs = cy0.Split(','); var ci2 = System.Globalization.CultureInfo.InvariantCulture;
                if (cs.Length == 2 && float.TryParse(cs[0], System.Globalization.NumberStyles.Float, ci2, out var cya) && float.TryParse(cs[1], System.Globalization.NumberStyles.Float, ci2, out var cyb)) colY = new Vector2(cya, cyb);
            }
            if ((to - from) / step > 2400) { return Err("range too long: max 2400 samples per call"); }
            var samples = new List<object>(); var ranges = new List<object>();
            float min = float.MaxValue, minT = from, sum = 0, r0 = -1, prevT = from, nextS = from; int n = 0; string miss = null;
            Vector3 minA = Vector3.zero, minB = Vector3.zero;
            for (float tt = from; tt <= to + 1e-4f; tt += step)
            {
                director.Evaluate(tt);
                var pb = at ?? (cb != null ? PartPos(cb, bp) : null);
                // [reach prop] prop=<build id> + at=x,y,z in that build's own frame: the live point on the prop at this sample
                if (q.TryGetValue("prop", out var tpId) && at.HasValue)
                    pb = GlbWorld.Of(director.World) is SandboxWorld tsw && tsw.PropPoint(tpId, at.Value, tt, out var tpw) ? tpw : (Vector3?)null;
                if (!pb.HasValue) { miss = b + " part " + bp; break; }
                // [touch blade] ap=rsword / lsword: the closest point of a held sword's blade (grip guard -> tip, same axis and real
                // size as DirectorHandItems draws it) to b; flat=1: horizontal distance only (b = a vertical axis, e.g. a monster column)
                Vector3? pa;
                string apl = (ap ?? "").ToLowerInvariant();
                if (apl == "rsword" || apl == "lsword")
                {
                    if (!SwordSeg(ca, apl[0] == 'l', out var s0, out var s1)) { miss = a + " part " + ap; break; }
                    if (colY.HasValue)
                    {
                        // col=y0,y1: b is a VERTICAL segment (a monster / body column) at at.x, at.z between heights y0..y1:
                        // the blade point nearest to it in 3D (20 samples along the blade); pb becomes the nearest axis point
                        float bestD = float.MaxValue; Vector3 bestA = s0, bestB = pb.Value;
                        for (int si = 0; si <= 20; si++)
                        {
                            var blp = Vector3.Lerp(s0, s1, si / 20f);
                            var axp = new Vector3(pb.Value.x, Mathf.Clamp(blp.y, colY.Value.x, colY.Value.y), pb.Value.z);
                            float dd = Vector3.Distance(blp, axp); if (dd < bestD) { bestD = dd; bestA = blp; bestB = axp; }
                        }
                        pa = bestA; pb = bestB;
                    }
                    else
                    {
                        Vector3 q0 = s0, q1 = s1, qb = pb.Value; if (flat) { q0.y = q1.y = qb.y = 0f; }
                        var sd = q1 - q0; float u = sd.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector3.Dot(qb - q0, sd) / sd.sqrMagnitude) : 0f;
                        pa = Vector3.Lerp(s0, s1, u);
                    }
                }
                else pa = PartPos(ca, ap);
                if (!pa.HasValue) { miss = a + " part " + ap; break; }
                Vector3 da = pa.Value, db = pb.Value; if (flat) { da.y = 0f; db.y = 0f; }
                float d = Vector3.Distance(da, db);
                if (d < min) { min = d; minT = tt; minA = pa.Value; minB = pb.Value; }
                sum += d; n++;
                bool on = d <= lim;
                if (on && r0 < 0) r0 = tt;
                if (!on && r0 >= 0) { ranges.Add(new List<object> { R3(r0), R3(prevT) }); r0 = -1; }
                if (tt >= nextS - 1e-4f) { samples.Add(new Dictionary<string, object> { { "t", R3(tt) }, { "cm", R1(d * 100f) } }); nextS = tt + 0.25f; }
                prevT = tt;
            }
            if (r0 >= 0) ranges.Add(new List<object> { R3(r0), R3(prevT) });
            director.Evaluate(t); MarkDirty();
            if (miss != null) return Err("not found: " + miss + " (parts: rhand lhand rwrist lwrist rforearm lforearm rupperarm lupperarm head chest hips, or a bone name)");
            return new Dictionary<string, object> { { "a", a + "." + ap }, { "b", at.HasValue ? "point" : b + "." + bp }, { "from", from }, { "to", to },
                { "min_cm", R1(min * 100f) }, { "min_at", R3(minT) }, { "mean_cm", n > 0 ? R1(sum / n * 100f) : 0f }, { "touch_cm", R1(lim * 100f) },
                // world positions (m) of both parts at the closest sample + the move that would close the gap (b - a): aim with these
                { "a_pos", new List<object> { R3(minA.x), R3(minA.y), R3(minA.z) } }, { "b_pos", new List<object> { R3(minB.x), R3(minB.y), R3(minB.z) } },
                { "gap_b_minus_a", new List<object> { R3(minB.x - minA.x), R3(minB.y - minA.y), R3(minB.z - minA.z) } },
                { "palm_estimated", ca.Bone("RightMiddleProximal") == null || (cb != null && cb.Bone("RightMiddleProximal") == null) },
                { "touching", ranges }, { "samples", samples } };
        }

        // ---------------- [inventory 2026-11-09] /inventory?names=a,b&places=x,y (READ-ONLY) ----------------
        /// <summary>What exists already: every character folder (key, preset, aliases) and every world preset; with names= /
        /// places= it says which story characters / places are FOUND or MISSING (places = in the loaded world).</summary>
        object Inventory(Dictionary<string, string> q)
        {
            CharKey("noa");   // builds the alias table
            var chars = new List<object>();
            try
            {
                foreach (var dir in Directory.GetDirectories(Path.Combine(PolyPaths.Content, "Characters")))
                {
                    if (!File.Exists(Path.Combine(dir, "model.glb"))) continue;
                    string key = Path.GetFileName(dir), preset = "", name = "";
                    var sp = Path.Combine(dir, "settings.json");
                    if (File.Exists(sp)) { var sj = Json.Parse(File.ReadAllText(sp)) as Dictionary<string, object>; preset = sj?.S("preset", "") ?? ""; name = sj?.O("character")?.S("name", "") ?? ""; }
                    chars.Add(key + (preset.Length > 0 ? " [" + preset + "]" : "") + (name.Length > 0 ? " \"" + name + "\"" : ""));
                }
            }
            catch (Exception e) { return Err("characters: " + e.Message); }
            var worlds = new List<object>(Worlds.Presets);
            worlds.Add("vault7"); worlds.Add("vault7_city"); worlds.Add("ashen_village");
            try { foreach (var bf in Directory.GetFiles(Path.Combine(PolyPaths.Content, "Worlds"), "*.json")) if (!bf.EndsWith("_zfix.json")) worlds.Add("sandbox file " + Path.GetFileName(bf)); } catch { }   // [sandbox] blueprints
            var d = new Dictionary<string, object> { { "characters", chars }, { "worlds", worlds }, { "loaded_world_places", world != null ? new List<object>(world.Names).Count : 0 } };
            if (q.TryGetValue("names", out var nq))
            {
                var found = new List<object>(); var missing = new List<object>();
                foreach (var n0 in nq.Split(',')) { var n = n0.Trim(); if (n.Length == 0) continue; if (charAliases.TryGetValue(NormKey(n), out var k)) found.Add(n + " -> " + k); else missing.Add(n); }
                d["names_found"] = found; d["names_missing"] = missing;
            }
            if (q.TryGetValue("places", out var pq))
            {
                var found = new List<object>(); var missing = new List<object>();
                foreach (var p0 in pq.Split(',')) { var p = p0.Trim(); if (p.Length == 0) continue; if (director?.World != null && (director.World.TryGetLandmark(p, out _, out _) || director.World.TryGetSeat(p, out _, out _))) found.Add(p); else missing.Add(p); }
                d["places_found"] = found; d["places_missing"] = missing; d["places_note"] = "checked in the LOADED world only";
            }
            return d;
        }

        // ---------------- [storycheck 2026-11-09] /storycheck?path=<file> (READ-ONLY) ----------------
        /// <summary>Mechanical pre-pass for a story / script text file (Claude still reads the WHOLE story itself): exact
        /// duplicate lines, repeated sentence openings, near-identical name spellings (Garrick / Garick), where each name
        /// first / last appears, and every line with numbers or time words (for the timeline check). path = absolute or
        /// relative to the project root.</summary>
        object StoryCheck(Dictionary<string, string> q)
        {
            if (!q.TryGetValue("path", out var sp) || string.IsNullOrEmpty(sp)) return Err("path=<story file>");
            string full = Path.IsPathRooted(sp) ? sp : Path.GetFullPath(Path.Combine(Application.dataPath, "..", sp));
            if (!File.Exists(full)) return Err("file not found: " + full);
            var lines = File.ReadAllLines(full);
            int words = 0;
            var seen = new Dictionary<string, int>(); var dups = new List<object>();
            var openings = new Dictionary<string, List<int>>();
            var caps = new Dictionary<string, List<int>>();
            var numLines = new List<object>();
            var timeRx = new System.Text.RegularExpressions.Regex(@"\d|\b(morning|noon|night|midnight|dawn|dusk|yesterday|tomorrow|today|week|month|year|years|hours?|minutes?|days?|o'clock|monday|tuesday|wednesday|thursday|friday|saturday|sunday)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var wordRx = new System.Text.RegularExpressions.Regex(@"[A-Za-z][A-Za-z'\-]+");
            var common = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "The", "A", "An", "And", "But", "He", "She", "They", "We", "I", "It", "His", "Her", "Their", "Then", "When", "In", "On", "At", "Of", "To", "No", "Yes", "What", "Why", "How", "Who", "This", "That", "There", "You", "Your", "My", "Not", "Is", "Was", "For", "With", "As", "If", "So", "Or", "All", "One", "Now", "Just", "Do", "Don't", "Oh", "Okay", "Ok", "INT", "EXT", "Scene", "Narrator", "CUT", "Part" };
            for (int i = 0; i < lines.Length; i++)
            {
                string L = lines[i].Trim(); if (L.Length == 0) continue;
                var wm = wordRx.Matches(L); words += wm.Count;
                string norm = System.Text.RegularExpressions.Regex.Replace(L.ToLowerInvariant(), @"[^a-z0-9 ]", "").Trim();
                if (norm.Length > 20) { if (seen.TryGetValue(norm, out var first)) dups.Add(new Dictionary<string, object> { { "line", i + 1 }, { "same_as", first }, { "text", L.Length > 90 ? L.Substring(0, 90) + "…" : L } }); else seen[norm] = i + 1; }
                foreach (var sent in System.Text.RegularExpressions.Regex.Split(L, @"(?<=[.!?])\s+"))
                {
                    var sw = wordRx.Matches(sent); if (sw.Count < 5) continue;
                    string op = (sw[0].Value + " " + sw[1].Value + " " + sw[2].Value).ToLowerInvariant();
                    if (!openings.TryGetValue(op, out var ol)) openings[op] = ol = new List<int>(); if (!ol.Contains(i + 1)) ol.Add(i + 1);
                }
                foreach (System.Text.RegularExpressions.Match m in wm)
                {
                    string w = m.Value; if (w.Length < 3 || !char.IsUpper(w[0]) || common.Contains(w)) continue;
                    // a capital at a sentence start says nothing (Same / Some); keep mid-sentence capitals and ALL-CAPS speaker tags
                    bool allCaps = w.ToUpperInvariant() == w;
                    int pi = m.Index - 1; while (pi >= 0 && (L[pi] == ' ' || L[pi] == '*' || L[pi] == '"' || L[pi] == '\'' || L[pi] == '(' || L[pi] == '_')) pi--;
                    bool sentenceStart = pi < 0 || ".!?:#-|>…".IndexOf(L[pi]) >= 0;
                    if (sentenceStart && !allCaps) continue;
                    if (w.ToUpperInvariant() == w && w.Length > 1) w = w.Substring(0, 1) + w.Substring(1).ToLowerInvariant();   // SPEAKER tags
                    if (w.EndsWith("'s")) w = w.Substring(0, w.Length - 2);
                    if (!caps.TryGetValue(w, out var cl)) caps[w] = cl = new List<int>(); cl.Add(i + 1);
                }
                if (timeRx.IsMatch(L) && numLines.Count < 60) numLines.Add((i + 1) + ": " + (L.Length > 100 ? L.Substring(0, 100) + "…" : L));
            }
            var rep = new List<object>();
            foreach (var kv in openings) if (kv.Value.Count >= 2) rep.Add("\"" + kv.Key + "…\" lines " + string.Join(", ", kv.Value));
            var names = new List<object>(); var keys = new List<string>();
            foreach (var kv in caps) if (kv.Value.Count >= 2) { keys.Add(kv.Key); }
            keys.Sort((a, b) => caps[b].Count.CompareTo(caps[a].Count));
            for (int i = 0; i < keys.Count && i < 40; i++) names.Add(keys[i] + " x" + caps[keys[i]].Count + " (lines " + caps[keys[i]][0] + "–" + caps[keys[i]][caps[keys[i]].Count - 1] + ")");
            var variants = new List<object>(); var all = new List<string>(caps.Keys);
            for (int a = 0; a < all.Count; a++) for (int b = a + 1; b < all.Count; b++)
                {
                    string x = all[a], y = all[b]; if (Math.Abs(x.Length - y.Length) > 2 || x.Length < 4) continue;
                    int dist = Lev(x.ToLowerInvariant(), y.ToLowerInvariant()); int lim = Math.Min(x.Length, y.Length) >= 7 ? 2 : 1;
                    if (dist > 0 && dist <= lim && !(x + "s" == y || y + "s" == x)) variants.Add(x + " (x" + caps[x].Count + ", line " + caps[x][0] + ") ~ " + y + " (x" + caps[y].Count + ", line " + caps[y][0] + ")");
                }
            return new Dictionary<string, object> { { "file", full }, { "lines", lines.Length }, { "words", words },
                { "duplicate_lines", dups }, { "repeated_openings", rep }, { "name_spelling_variants", variants },
                { "names_by_count", names }, { "time_and_number_lines", numLines },
                { "note", "mechanical pre-pass only — Claude must still read the WHOLE story (CLAUDE INFO 16)" } };
        }

        static int Lev(string a, string b)
        {
            var d = new int[a.Length + 1, b.Length + 1];
            for (int i = 0; i <= a.Length; i++) d[i, 0] = i; for (int j = 0; j <= b.Length; j++) d[0, j] = j;
            for (int i = 1; i <= a.Length; i++) for (int j = 1; j <= b.Length; j++)
                    d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            return d[a.Length, b.Length];
        }

        /// <summary>[touch blade] the blade of a sword held in that hand: from the crossguard to the tip, built exactly like
        /// DirectorHandItems (grip at hand + along * .09, blade +y along the forearm -> hand line, tip 1.32 m, x Height / 1.75).</summary>
        static bool SwordSeg(PolyCharacter ch, bool left, out Vector3 s0, out Vector3 s1)
        {
            s0 = s1 = default;
            var hand = ch.Bone(left ? "LeftHand" : "RightHand"); if (hand == null) return false;
            var along = hand.parent ? (hand.position - hand.parent.position) : hand.up;
            along = along.sqrMagnitude > 1e-6f ? along.normalized : Vector3.down;
            float rs = ch.Height / 1.75f; var grip = hand.position + along * .09f * rs;
            s0 = grip + along * .18f * rs; s1 = grip + along * 1.32f * rs;
            return true;
        }

        internal static Vector3? PartPos(PolyCharacter ch, string part)
        {
            // [reach grip] Roblox hands: the palm middle measured on the avatar's own hand mesh (RbxHands)
            string pl = (part ?? "").ToLowerInvariant();
            if ((pl == "rhand" || pl == "rpalm" || pl == "lhand" || pl == "lpalm") && ch.RbxPalm(pl[0] == 'l', out var rp, out _)) return rp;
            Vector3? P(string n) { var tb = ch.Bone(n); return tb != null ? tb.position : (Vector3?)null; }
            Vector3? Mid(string x, string y)
            {
                var px = P(x); if (!px.HasValue) return null;
                var py = P(y); return py.HasValue ? Vector3.Lerp(px.Value, py.Value, 0.5f) : px;
            }
            // palm centre: hand bone -> middle-finger base; block characters (Corvin, Garrick, ... "[block skin]") have NO finger
            // bones: the hand bone is the wrist, so the palm is estimated 6 cm past it along the forearm (approximate: a bent wrist
            // or a turned hand moves the real palm; confirm with a close-up frame)
            Vector3? Palm(string side)
            {
                var m = P(side + "MiddleProximal"); var h = P(side + "Hand"); if (!h.HasValue) return null;
                if (m.HasValue) return Vector3.Lerp(h.Value, m.Value, 0.5f);
                var lo = P(side + "LowerArm"); if (!lo.HasValue) return h;
                var d = h.Value - lo.Value; return d.sqrMagnitude > 1e-8f ? h.Value + d.normalized * 0.06f : h;
            }
            switch ((part ?? "").ToLowerInvariant())
            {
                case "rhand": case "rpalm": return Palm("Right");
                case "lhand": case "lpalm": return Palm("Left");
                case "rwrist": return P("RightHand");
                case "lwrist": return P("LeftHand");
                case "rforearm": return Mid("RightLowerArm", "RightHand");
                case "lforearm": return Mid("LeftLowerArm", "LeftHand");
                case "rupperarm": return Mid("RightUpperArm", "RightLowerArm");
                case "lupperarm": return Mid("LeftUpperArm", "LeftLowerArm");
                case "head": return P("Head");
                case "chest": return P("UpperChest") ?? P("Chest");
                case "hips": return P("Hips");
                default: return P(part);
            }
        }

        // ---------------- [pops] /pops?who=<id>|all&from=&to=&fps=60&cm=3&k=3 ----------------
        /// <summary>READ-ONLY pop detector. Samples world positions of root, hips, head, both hands and feet every 1/fps s and
        /// flags a frame whose move is above "cm" AND k times the median move of the 4 frames around it (a jump, not a fast
        /// but smooth swing). Each pop says what is nearby: a hard camera cut (hidden by the cut), a place / show / hide /
        /// scene event (on purpose), else the clips playing. /motion cannot see this (it measures relative to the hips).
        /// Restores the user's frame afterwards.</summary>
        object PopTrace(Dictionary<string, string> q)
        {
            if (busy) return Err("busy: " + busyMsg);
            float from = QFloat(q, "from", 0), to = Mathf.Min(QFloat(q, "to", director.Duration), director.Duration), fps = Mathf.Clamp(QFloat(q, "fps", 60), 10, 120);
            float thr = QFloat(q, "cm", 3f) / 100f, kk = Mathf.Max(1.5f, QFloat(q, "k", 3f)), dt = 1f / fps;
            string who = q.TryGetValue("who", out var w0) && !string.IsNullOrEmpty(w0) ? w0 : "all";
            var chars = new List<(string id, PolyCharacter ch)>();
            foreach (var mc in model.cast) { if (who != "all" && mc.id != who) continue; var c0 = director.CharacterOf(mc.id); if (c0 != null) chars.Add((mc.id, c0)); }
            if (chars.Count == 0) return Err("no character " + who);
            int n = Mathf.FloorToInt((to - from) / dt) + 1;
            if (n * chars.Count > 12000) return Err($"range too long: {n} frames x {chars.Count} people (max 12000 samples per call; use who= or a shorter range)");
            string[] parts = { "root", "Hips", "Head", "LeftHand", "RightHand", "LeftFoot", "RightFoot" };
            var P = new Vector3[chars.Count, parts.Length, n]; var vis = new bool[chars.Count, n];
            for (int i = 0; i < n; i++)
            {
                director.Evaluate(from + i * dt);
                for (int c = 0; c < chars.Count; c++)
                {
                    var ch = chars[c].ch; vis[c, i] = ch.gameObject.activeInHierarchy && ch.Visible;
                    for (int p = 0; p < parts.Length; p++) { var b = p == 0 ? ch.transform : ch.Bone(parts[p]); P[c, p, i] = b != null ? b.position : Vector3.zero; }
                }
            }
            director.Evaluate(t); MarkDirty();
            var cuts = director.Rig != null ? director.Rig.HardCutTimes() : new List<float>();
            var pops = new List<object>(); int hidden = 0;
            var d = new float[n];
            for (int c = 0; c < chars.Count; c++)
                for (int p = 0; p < parts.Length; p++)
                {
                    for (int i = 1; i < n; i++) d[i] = (P[c, p, i] - P[c, p, i - 1]).magnitude;
                    for (int i = 1; i < n; i++)
                    {
                        if (d[i] < thr || !vis[c, i] || !vis[c, i - 1]) continue;
                        var nb = new List<float>();
                        for (int j = i - 2; j <= i + 2; j++) if (j != i && j >= 1 && j < n) nb.Add(d[j]);
                        nb.Sort(); float med = nb.Count > 0 ? nb[nb.Count / 2] : 0f;
                        if (d[i] < kk * Mathf.Max(med, 0.002f)) continue;
                        float tt = from + i * dt;
                        string near = null;
                        foreach (var ct in cuts) if (Mathf.Abs(tt - ct) <= dt * 1.5f) { near = "hard camera cut (hidden)"; break; }
                        if (near == null)
                            foreach (var e in model.events)
                                if (e.who == chars[c].id && (e.kind == "place" || e.kind == "show" || e.kind == "hide" || e.kind == "appear" || e.kind == "disappear") && Mathf.Abs(e.T - tt) <= 0.06f) { near = "\"" + e.kind + "\" at " + e.T.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " s (on purpose)"; break; }
                        if (near == null) foreach (var e in model.events) if (e.kind == "scene" && Mathf.Abs(e.T - tt) <= 0.06f) { near = "scene change (on purpose)"; break; }
                        if (near != null && near.StartsWith("hard")) hidden++;
                        if (pops.Count < 120)
                            pops.Add(new Dictionary<string, object> { { "t", Mathf.Round(tt * 1000) / 1000f }, { "who", chars[c].id }, { "part", parts[p] },
                                { "jump_cm", Mathf.Round(d[i] * 1000) / 10f }, { "around_cm", Mathf.Round(med * 1000) / 10f }, { "near", near ?? "nothing: a real pop (clip change / blend / pose)" } });
                    }
                }
            pops.Sort((a, b) => ((float)((Dictionary<string, object>)a)["t"]).CompareTo((float)((Dictionary<string, object>)b)["t"]));
            int real = 0; foreach (Dictionary<string, object> pp in pops) if (((string)pp["near"]).StartsWith("nothing")) real++;

            // [pops bounce] the clip-gap pop of file 14 (kneel_down -> kneel_idle: the one-shot ends, the body blends toward the
            // standing idle, the next clip pulls it down again): root / hips / head go OUT and come BACK within +-win seconds.
            // dev = how far the frame is from the straight line between t-win and t+win; a local peak above "bounce" cm is
            // reported (walk bob and nods stay under 8 cm).
            float bounceThr = QFloat(q, "bounce", 8f) / 100f, win = Mathf.Clamp(QFloat(q, "win", 0.3f), 0.1f, 1f);
            int W = Mathf.Max(2, Mathf.RoundToInt(win / dt));
            var bounces = new List<object>();
            // clip starts / ends per person (the real clip spans the engine built, after delays): a bounce near one = a clip gap
            var edges = new Dictionary<string, List<(float t, string what)>>();
            try
            {
                foreach (var tv in PolyApp.Review.DirSpy.Tracks(director))
                {
                    var l = new List<(float, string)>();
                    foreach (var a in tv.acts) { l.Add((a.t0, a.clip + " starts")); l.Add((a.t1, a.clip + " ends")); }
                    edges[tv.id] = l;
                }
            }
            catch { }
            for (int c = 0; c < chars.Count; c++)
                for (int p = 0; p <= 2; p++)
                {
                    var dev = new float[n];
                    for (int i = W; i < n - W; i++)
                    {
                        if (!vis[c, i - W] || !vis[c, i + W]) continue;
                        Vector3 a = P[c, p, i - W], b = P[c, p, i + W], x = P[c, p, i], ab = b - a;
                        float u = ab.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector3.Dot(x - a, ab) / ab.sqrMagnitude) : 0f;
                        dev[i] = (x - (a + ab * u)).magnitude;
                    }
                    for (int i = W; i < n - W; i++)
                    {
                        if (dev[i] < bounceThr || dev[i] < dev[i - 1] || dev[i] < dev[i + 1]) continue;
                        bool peak = true; for (int j = Mathf.Max(0, i - W); j <= Mathf.Min(n - 1, i + W); j++) if (dev[j] > dev[i]) { peak = false; break; }
                        if (!peak) continue;
                        float tt = from + i * dt; string near = null;
                        foreach (var ct in cuts) if (tt - win <= ct && ct <= tt + win) { near = "a hard camera cut inside it (maybe hidden)"; break; }
                        if (near == null) foreach (var e in model.events) if (e.who == chars[c].id && (e.kind == "place" || e.kind == "show" || e.kind == "hide") && Mathf.Abs(e.T - tt) <= win) { near = "\"" + e.kind + "\" (on purpose)"; break; }
                        var clips = new List<string>();
                        if (edges.TryGetValue(chars[c].id, out var el)) foreach (var ed in el) if (Mathf.Abs(ed.t - tt) <= win + 0.15f) clips.Add($"{ed.what} at {ed.t:0.00} s");
                        if (near == null)
                            near = clips.Count > 0 ? "a clip starts / ends here: a real clip-gap bounce (overlap the clips ~0.35 s with fade_in / fade_out)"
                                                   : "inside one clip's own motion (likely on purpose, e.g. a kneel arc)";
                        if (bounces.Count < 60)
                            bounces.Add(new Dictionary<string, object> { { "t", Mathf.Round(tt * 1000) / 1000f }, { "who", chars[c].id }, { "part", parts[p] },
                                { "bounce_cm", Mathf.Round(dev[i] * 1000) / 10f }, { "window_s", win }, { "near", near }, { "clip_edges", clips } });
                    }
                }
            bounces.Sort((a, b) => ((float)((Dictionary<string, object>)a)["t"]).CompareTo((float)((Dictionary<string, object>)b)["t"]));
            int realB = 0; foreach (Dictionary<string, object> bb in bounces) if (((string)bb["near"]).StartsWith("a clip")) realB++;
            return new Dictionary<string, object> { { "from", from }, { "to", to }, { "fps", fps }, { "frames", n }, { "people", chars.Count },
                { "real_pops", real }, { "hidden_by_cut", hidden }, { "real_bounces", realB }, { "pops", pops }, { "bounces", bounces },
                { "read_me", "A pop = one frame moves more than cm AND k x the frames around it. A bounce = root / hips / head go out and come back within +-win s by more than bounce cm (the clip-gap pop: overlap the clips ~0.35 s with fade_in / fade_out, or \"hold\" the first). \"near\" says why: hidden by a hard cut, on purpose, or real." } };
        }

        // ---------------- [motion 2026-11-09] /motion?who=&from=&to=&fps=30&hold=&move= ----------------
        /// <summary>READ-ONLY "floaty" detector (the clear start / clear end / hold rule). Samples the pose speed per frame = the
        /// fastest of head and both palms, measured relative to the hips (walking / turning the whole body is not counted), in cm/s.
        /// Each frame is "hold" (below "hold", default 6 cm/s), "move" (above "move", default 30 cm/s) or "drift" (in between).
        /// Returns the segments (drift / hold only when >= 0.25 s) and "floaty": every move that is followed by >= 0.8 s of drift
        /// before the next hold or move (the pose never settles = floaty), with times. Restores the user's frame afterwards.</summary>
        object MotionTrace(Dictionary<string, string> q)
        {
            if (busy) return Err("busy: " + busyMsg);
            string who = q.TryGetValue("who", out var w0) ? w0 : null;
            // [motion summary] who=all -> one short summary per visible cast member (10 fps unless fps is given)
            if (who == "all")
            {
                var allRes = new List<object>(); var q2 = new Dictionary<string, string>(q); q2["summary"] = "1";
                if (!q.ContainsKey("fps")) q2["fps"] = "10";
                foreach (var mc in model.cast) { if (mc.hidden || director.CharacterOf(mc.id) == null) continue; q2["who"] = mc.id; allRes.Add(MotionTrace(q2)); }
                return allRes;
            }
            var ch = director.CharacterOf(who); if (ch == null) return Err("no character " + who);
            float from = QFloat(q, "from", 0), to = Mathf.Min(QFloat(q, "to", director.Duration), director.Duration), fps = Mathf.Clamp(QFloat(q, "fps", 30), 5, 120);
            float holdV = QFloat(q, "hold", 6f) / 100f, moveV = QFloat(q, "move", 30f) / 100f, dt = 1f / fps;
            if ((to - from) / dt > 2400) return Err("range too long: max 2400 samples per call");
            string[] parts = { "head", "rhand", "lhand" };
            var prev = new Vector3?[3]; var kinds = new List<int>(); var T = new List<float>(); var spd = new List<float>();
            Vector3? prevRoot = null;
            for (float tt = from; tt <= to + 1e-4f; tt += dt)
            {
                director.Evaluate(tt);
                // walking / travelling (root faster than 25 cm/s) = "walk": arms swing on purpose, not judged
                var root = ch.transform.position; bool walking = prevRoot.HasValue && (root - prevRoot.Value).magnitude / dt > 0.25f; prevRoot = root;
                var hp = PartPos(ch, "hips"); float v = 0;
                for (int i = 0; i < 3; i++)
                {
                    var pp = PartPos(ch, parts[i]); if (!pp.HasValue || !hp.HasValue) continue;
                    var rel = Quaternion.Inverse(ch.transform.rotation) * (pp.Value - hp.Value);
                    if (prev[i].HasValue) v = Mathf.Max(v, (rel - prev[i].Value).magnitude / dt);
                    prev[i] = rel;
                }
                // [scenes] not in the scene that plays now = not judged (was counted as one long hold)
                if (T.Count > 0) { spd.Add(v); kinds.Add(walking || !director.InScene(who, tt) ? 3 : v < holdV ? 0 : v > moveV ? 2 : 1); T.Add(tt); }
                else T.Add(tt);
            }
            director.Evaluate(t); MarkDirty();
            if (T.Count > 0) T.RemoveAt(0);
            // runs of the same kind
            var runs = new List<(int k, float t0, float t1, float peak)>();
            for (int i = 0; i < kinds.Count; i++)
            {
                if (runs.Count > 0 && runs[runs.Count - 1].k == kinds[i]) { var r = runs[runs.Count - 1]; runs[runs.Count - 1] = (r.k, r.t0, T[i], Mathf.Max(r.peak, spd[i])); }
                else runs.Add((kinds[i], T[i] - dt, T[i], spd[i]));
            }
            string[] KN = { "hold", "drift", "move", "walk" };
            var segs = new List<object>(); float holdTotal = 0, driftTotal = 0, moveTotal = 0;
            for (int i = 0; i < runs.Count; i++)
            {
                var r = runs[i]; float len = r.t1 - r.t0;
                if (r.k == 0) holdTotal += len; else if (r.k == 1) driftTotal += len; else if (r.k == 2) moveTotal += len;
                if (r.k == 2 || len >= 0.25f)
                    segs.Add(new Dictionary<string, object> { { "kind", KN[r.k] }, { "t0", R3(r.t0) }, { "t1", R3(r.t1) }, { "peak_cm_s", R1(r.peak * 100f) } });
            }
            // ACTIONS = everything between two settles (a hold >= 0.25 s, or walking: the body travels, arms swing on purpose).
            // floaty (the reference-video rule "clear start, clear end, hold before the next action"):
            //   "slow"           an action of >= 1 s that never gets fast (peak < 150 cm/s) = drifts into the pose
            //   "never_settles"  an action that runs >= 2.5 s with no hold in it = goes from pose to pose without stopping
            // Calibrated 2026-11-09 on Lesson 8: 8A floaty reach (2.5 s in + 2.5 s out) vs 8B crisp (0.4 s in, 1 s hold, 0.5 s out).
            var actions = new List<object>(); var floaty = new List<object>();
            int a0 = -1;
            for (int i = 0; i <= runs.Count; i++)
            {
                bool settle = i == runs.Count || runs[i].k == 3 || (runs[i].k == 0 && runs[i].t1 - runs[i].t0 >= 0.25f);
                if (!settle) { if (a0 < 0) a0 = i; continue; }
                if (a0 >= 0)
                {
                    float at0 = runs[a0].t0, at1 = runs[i - 1].t1, pk = 0; bool any = false;
                    for (int j = a0; j < i; j++) { pk = Mathf.Max(pk, runs[j].peak); if (runs[j].k == 2) any = true; }
                    float alen = at1 - at0;
                    if (any)
                    {
                        var flags = new List<object>();
                        if (alen >= 1f && pk < 1.5f) flags.Add("slow");
                        if (alen >= 2.5f) flags.Add("never_settles");
                        var ad = new Dictionary<string, object> { { "t0", R3(at0) }, { "t1", R3(at1) }, { "len_s", R3(alen) }, { "peak_cm_s", R1(pk * 100f) }, { "flags", flags } };
                        actions.Add(ad); if (flags.Count > 0) floaty.Add(ad);
                    }
                    a0 = -1;
                }
            }
            if (QB(q, "summary", false))   // [motion summary] the verdict in a few lines: totals + every long hold (statue) + slow actions
            {
                float minHold = QFloat(q, "min", 1.5f), longest = 0, l0 = 0, l1 = 0; var holds = new List<object>(); var slow = new List<object>();
                foreach (var r in runs)
                {
                    if (r.k != 0) continue; float len = r.t1 - r.t0;
                    if (len > longest) { longest = len; l0 = r.t0; l1 = r.t1; }
                    if (len >= minHold && holds.Count < 40) holds.Add($"{R1(r.t0)}-{R1(r.t1)}");
                }
                foreach (var fo in floaty)
                {
                    var fd = (Dictionary<string, object>)fo; var fl = (List<object>)fd["flags"];
                    if (fl.Contains("slow") && slow.Count < 20) slow.Add($"{fd["t0"]}-{fd["t1"]} peak {fd["peak_cm_s"]}");
                }
                return new Dictionary<string, object> { { "who", who }, { "hold_s", R1(holdTotal) }, { "drift_s", R1(driftTotal) }, { "move_s", R1(moveTotal) },
                    { "longest_hold", longest > 0 ? $"{R1(longest)} s ({R1(l0)}-{R1(l1)})" : "none" }, { "holds_over_" + minHold + "s", holds }, { "slow_actions", slow } };
            }
            return new Dictionary<string, object> { { "who", who }, { "from", from }, { "to", to }, { "fps", fps }, { "hold_below_cm_s", R1(holdV * 100f) }, { "move_above_cm_s", R1(moveV * 100f) },
                { "hold_s", R3(holdTotal) }, { "drift_s", R3(driftTotal) }, { "move_s", R3(moveTotal) }, { "floaty", floaty },
                { "actions", actions.Count > 80 ? actions.GetRange(0, 80) : actions }, { "segments", segs.Count > 120 ? segs.GetRange(0, 120) : segs } };
        }

        // ---------------- [rig debug] /rigdiff?a=noa&b=corona  and  /rigfollow?a=&b=&from=&to=&fps= ----------------
        static readonly string[] RigBones = {
            "Hips","Spine","Chest","UpperChest","Neck","Head",
            "LeftShoulder","LeftUpperArm","LeftLowerArm","LeftHand","RightShoulder","RightUpperArm","RightLowerArm","RightHand",
            "LeftUpperLeg","LeftLowerLeg","LeftFoot","LeftToes","RightUpperLeg","RightLowerLeg","RightFoot","RightToes",
            "LeftIndexProximal","LeftMiddleProximal","LeftThumbProximal","RightIndexProximal","RightMiddleProximal","RightThumbProximal" };
        static string ChildOf(string b)
        {
            switch (b)
            {
                case "Hips": return "Spine"; case "Spine": return "Chest"; case "Chest": return "UpperChest"; case "UpperChest": return "Neck"; case "Neck": return "Head";
                case "LeftShoulder": return "LeftUpperArm"; case "LeftUpperArm": return "LeftLowerArm"; case "LeftLowerArm": return "LeftHand"; case "LeftHand": return "LeftMiddleProximal";
                case "RightShoulder": return "RightUpperArm"; case "RightUpperArm": return "RightLowerArm"; case "RightLowerArm": return "RightHand"; case "RightHand": return "RightMiddleProximal";
                case "LeftUpperLeg": return "LeftLowerLeg"; case "LeftLowerLeg": return "LeftFoot"; case "LeftFoot": return "LeftToes";
                case "RightUpperLeg": return "RightLowerLeg"; case "RightLowerLeg": return "RightFoot"; case "RightFoot": return "RightToes";
                case "LeftIndexProximal": return "LeftIndexIntermediate"; case "LeftMiddleProximal": return "LeftMiddleIntermediate"; case "LeftThumbProximal": return "LeftThumbIntermediate";
                case "RightIndexProximal": return "RightIndexIntermediate"; case "RightMiddleProximal": return "RightMiddleIntermediate"; case "RightThumbProximal": return "RightThumbIntermediate";
            }
            return null;
        }
        static float R1(float v) => Mathf.Round(v * 10f) / 10f;
        static float R3(float v) => Mathf.Round(v * 1000f) / 1000f;

        /// <summary>[rig debug] /bonedump?who=&t= : bone positions (cm, character frame: x right, y up, z forward) and the
        /// bone -> child directions (deg forward / sideways from vertical) at time t, plus the same at bind; head forward / up.</summary>
        object BoneDump(Dictionary<string, string> q)
        {
            if (busy) return Err("busy: " + busyMsg);
            string who = q.TryGetValue("who", out var w0) ? w0 : null;
            var ch = director.CharacterOf(who); if (ch == null) return Err("no character " + who);
            float tt = QFloat(q, "t", t);
            director.Evaluate(tt);
            var rows = new List<object>();
            var T = ch.transform; var mr = ch.ModelRootT;
            string Dir(Vector3 d) { if (d.sqrMagnitude < 1e-10f) return ""; d.Normalize(); return $"x{d.x:F2} y{d.y:F2} z{d.z:F2}"; }
            foreach (var n in RigBones)
            {
                var b = ch.Bone(n); if (!b) continue;
                Vector3 p = T.InverseTransformPoint(b.position) * 100f;
                string c = ChildOf(n); var cb = c != null ? ch.Bone(c) : null;
                string d = cb ? Dir(T.InverseTransformDirection(cb.position - b.position)) : "";
                string bd = "";
                if (c != null && ch.Bind.TryGetValue(n, out var bn) && ch.Bind.TryGetValue(c, out var bc)) bd = Dir(bc.mp - bn.mp);
                rows.Add($"{n}: p {p.x:F1} {p.y:F1} {p.z:F1} | dir {d} | bind {bd}");
            }
            var hd = ch.Bone("Head");
            if (hd) { var f = T.InverseTransformDirection(hd.forward); var u = T.InverseTransformDirection(hd.up); rows.Add($"Head fwd {Dir(f)} up {Dir(u)}"); }
            var uc = ch.Bone("UpperChest");
            if (uc) { var f = T.InverseTransformDirection(uc.forward); var u = T.InverseTransformDirection(uc.up); rows.Add($"UpperChest fwd {Dir(f)} up {Dir(u)}"); }
            // lean: + = forward (side view) / + = toward her right (front view), degrees; bone pitch = its up axis vs its bind up
            var hp = ch.Bone("Hips"); var lf = ch.Bone("LeftFoot"); var rf = ch.Bone("RightFoot");
            if (hp && hd)
            {
                Vector3 v = T.InverseTransformDirection(hd.position - hp.position);
                rows.Add($"LEAN Hips->Head side {Mathf.Atan2(v.z, v.y) * Mathf.Rad2Deg:F1} deg, front {Mathf.Atan2(v.x, v.y) * Mathf.Rad2Deg:F1} deg");
                if (lf && rf) { Vector3 m = T.InverseTransformPoint((lf.position + rf.position) * 0.5f), h = T.InverseTransformPoint(hp.position); rows.Add($"FEET mid vs hips: dz {(m.z - h.z) * 100f:F1} cm, dx {(m.x - h.x) * 100f:F1} cm"); }
                foreach (var n in new[] { "Hips", "Spine", "Chest", "UpperChest", "Neck", "Head" })
                {
                    var b = ch.Bone(n); if (!b || !ch.Bind.TryGetValue(n, out var bn)) continue;
                    Quaternion rel = Quaternion.Inverse(T.rotation) * b.rotation * Quaternion.Inverse(bn.mr) * Quaternion.Inverse(mr.rotation) * T.rotation;
                    Vector3 u = rel * Vector3.up;
                    rows.Add($"PITCH {n}: side {Mathf.Atan2(u.z, u.y) * Mathf.Rad2Deg:F1} front {Mathf.Atan2(u.x, u.y) * Mathf.Rad2Deg:F1}");
                }
            }
            director.Evaluate(t); MarkDirty();
            return new Dictionary<string, object> { { "t", tt }, { "rows", rows } };
        }

        object RigDiff(Dictionary<string, string> q)
        {
            var A = director.CharacterOf(q.TryGetValue("a", out var a) ? a : "noa"); var B = director.CharacterOf(q.TryGetValue("b", out var b) ? b : "corona");
            if (A == null || B == null) return Err("need both characters in the script");
            float hA = A.MeshHeight, hB = B.MeshHeight;
            var rows = new List<object>();
            foreach (var n in RigBones)
            {
                if (!A.Bind.TryGetValue(n, out var na) || !B.Bind.TryGetValue(n, out var nb)) { rows.Add(new Dictionary<string, object> { { "bone", n }, { "missing", (A.Bind.ContainsKey(n) ? "" : "A ") + (B.Bind.ContainsKey(n) ? "" : "B") } }); continue; }
                string c = ChildOf(n); Vector3 dA = Vector3.zero, dB = Vector3.zero; float lA = 0, lB = 0;
                if (c != null && A.Bind.TryGetValue(c, out var ca) && B.Bind.TryGetValue(c, out var cb)) { dA = ca.mp - na.mp; dB = cb.mp - nb.mp; lA = dA.magnitude / hA; lB = dB.magnitude / hB; }
                rows.Add(new Dictionary<string, object> {
                    { "bone", n }, { "parentA", na.parent }, { "parentB", nb.parent },
                    { "localRotDiff", R1(Quaternion.Angle(na.lr, nb.lr)) }, { "worldRotDiff", R1(Quaternion.Angle(na.mr, nb.mr)) },
                    { "dirDiff", dA != Vector3.zero && dB != Vector3.zero ? R1(Vector3.Angle(dA, dB)) : -1f },
                    { "lenA_h", R3(lA) }, { "lenB_h", R3(lB) },
                    { "posA_h", new[] { R3(na.mp.x / hA), R3(na.mp.y / hA), R3(na.mp.z / hA) } }, { "posB_h", new[] { R3(nb.mp.x / hB), R3(nb.mp.y / hB), R3(nb.mp.z / hB) } },
                    { "lrA", new[] { R3(na.lr.x), R3(na.lr.y), R3(na.lr.z), R3(na.lr.w) } }, { "lrB", new[] { R3(nb.lr.x), R3(nb.lr.y), R3(nb.lr.z), R3(nb.lr.w) } } });
            }
            var ca2 = A.ClipBones; var cb2 = B.ClipBones;
            return new Dictionary<string, object> { { "a", a }, { "b", b }, { "meshHeightA", hA }, { "meshHeightB", hB }, { "nodesA", A.Bind.Count }, { "nodesB", B.Bind.Count }, { "clipBones", ca2 != null ? ca2.Length : 0 }, { "bones", rows } };
        }

        /// <summary>Same clip on both: per bone the max angle between (a) local rotations, (b) local rotation relative to the
        /// character's own bind, (c) model-space bone direction (bone -> child). Sampled every 1/fps over [from, to].</summary>
        object RigFollow(Dictionary<string, string> q)
        {
            if (busy) return Err("busy: " + busyMsg);
            var A = director.CharacterOf(q.TryGetValue("a", out var a) ? a : "noa"); var B = director.CharacterOf(q.TryGetValue("b", out var b) ? b : "corona");
            if (A == null || B == null) return Err("need both characters in the script");
            float from = QFloat(q, "from", 0), to = Mathf.Min(QFloat(q, "to", director.Duration), director.Duration), fps = QFloat(q, "fps", 10);
            float dt = 1f / Mathf.Max(1, fps);
            if ((to - from) / dt > 1200) return Err("max 1200 samples");
            int nb = RigBones.Length;
            var mLoc = new float[nb]; var mRel = new float[nb]; var mDir = new float[nb]; var tDir = new float[nb]; var avDir = new float[nb]; int ns = 0;
            for (float tt = from; tt <= to + 1e-4f; tt += dt)
            {
                director.Evaluate(tt); ns++;
                for (int i = 0; i < nb; i++)
                {
                    string n = RigBones[i]; var ta = A.Bone(n); var tb = B.Bone(n); if (!ta || !tb) continue;
                    if (!A.Bind.TryGetValue(n, out var ba) || !B.Bind.TryGetValue(n, out var bb)) continue;
                    mLoc[i] = Mathf.Max(mLoc[i], Quaternion.Angle(ta.localRotation, tb.localRotation));
                    mRel[i] = Mathf.Max(mRel[i], Quaternion.Angle(Quaternion.Inverse(ba.lr) * ta.localRotation, Quaternion.Inverse(bb.lr) * tb.localRotation));
                    string c = ChildOf(n); var ca = c != null ? A.Bone(c) : null; var cb = c != null ? B.Bone(c) : null;
                    if (ca && cb)
                    {
                        Vector3 da = A.transform.InverseTransformDirection(ca.position - ta.position), db = B.transform.InverseTransformDirection(cb.position - tb.position);
                        float ang = Vector3.Angle(da, db); avDir[i] += ang;
                        if (ang > mDir[i]) { mDir[i] = ang; tDir[i] = tt; }
                    }
                }
            }
            director.Evaluate(t); MarkDirty();
            var rows = new List<object>();
            for (int i = 0; i < nb; i++)
                rows.Add(new Dictionary<string, object> { { "bone", RigBones[i] }, { "maxLocal", R1(mLoc[i]) }, { "maxRelBind", R1(mRel[i]) }, { "maxDir", R1(mDir[i]) }, { "avgDir", R1(avDir[i] / Mathf.Max(1, ns)) }, { "maxDirAt", R1(tDir[i]) } });
            return new Dictionary<string, object> { { "a", a }, { "b", b }, { "from", from }, { "to", to }, { "samples", ns }, { "bones", rows } };
        }

        // ---------------- /camtrace: camera motion analysis for Claude (find snaps / pops / jitter) ----------------
        /// <summary>Samples the camera every 1/fps s over [from, to], reports per-frame speeds and every place where the
        /// motion is not smooth: cuts (big jump in one frame), small jumps (look like a snap), velocity spikes (move starts or
        /// stops without easing), fov pops, roll pops. Restores the user's frame afterwards.</summary>
        object CamTrace(Dictionary<string, string> q)
        {
            if (busy) return Err("busy: " + busyMsg);
            float from = QFloat(q, "from", 0), to = QFloat(q, "to", director.Duration), fps = QFloat(q, "fps", 60);
            to = Mathf.Min(to, director.Duration); float dt = 1f / Mathf.Max(10, fps);
            var rig = director.Rig; var cam = renderCam;
            var P = new List<Vector3>(); var F = new List<Vector3>(); var Fov = new List<float>(); var Roll = new List<float>(); var Shot = new List<string>(); var T = new List<float>();
            for (float tt = from; tt <= to + 1e-4f; tt += dt)
            {
                director.Evaluate(tt);
                P.Add(cam.transform.position); F.Add(cam.transform.forward); Fov.Add(cam.fieldOfView);
                Roll.Add(Vector3.SignedAngle(Vector3.ProjectOnPlane(Vector3.up, cam.transform.forward), cam.transform.up, cam.transform.forward));
                Shot.Add(rig != null ? rig.LastShot : ""); T.Add(tt);
            }
            director.Evaluate(t); MarkDirty();
            var events = new List<object>(); var evIdx = new List<int>();
            float maxV = 0, maxW = 0;
            int n = P.Count;
            var v = new float[n]; var w = new float[n];
            for (int i = 1; i < n; i++) { v[i] = (P[i] - P[i - 1]).magnitude / dt; w[i] = Vector3.Angle(F[i], F[i - 1]) / dt; }
            for (int i = 2; i < n; i++)
            {
                float jump = (P[i] - P[i - 1]).magnitude, turn = Vector3.Angle(F[i], F[i - 1]);
                float dv = Mathf.Abs(v[i] - v[i - 1]) / dt, dw = Mathf.Abs(w[i] - w[i - 1]) / dt;
                float dfov = Mathf.Abs(Fov[i] - Fov[i - 1]), droll = Mathf.Abs(Mathf.DeltaAngle(Roll[i], Roll[i - 1]));
                string kind = null;
                bool bigCut = jump > 0.35f || turn > 12f;
                if (bigCut) kind = "cut";
                else if (jump > 0.04f || turn > 2.5f) kind = "small jump (reads as a snap)";
                else if (dv > 6f || dw > 400f) kind = "velocity spike (move starts/stops without easing)";
                else if (dfov > 0.6f) kind = "fov pop";
                else if (droll > 0.6f) kind = "roll pop";
                if (Shot[i] != Shot[i - 1] && kind == null) kind = "shot change (smooth)";
                if (kind == null) continue;
                if (!bigCut) { maxV = Mathf.Max(maxV, v[i]); maxW = Mathf.Max(maxW, w[i]); }
                events.Add(new Dictionary<string, object> {
                    { "t", Mathf.Round(T[i] * 1000) / 1000f }, { "kind", kind }, { "shot", Shot[i] }, { "prevShot", Shot[i - 1] },
                    { "jump_cm", Mathf.Round(jump * 1000) / 10f }, { "turn_deg", Mathf.Round(turn * 10) / 10f },
                    { "speed_before", Mathf.Round(v[i - 1] * 100) / 100f }, { "speed_after", Mathf.Round(v[i] * 100) / 100f },
                    { "turnrate_before", Mathf.Round(w[i - 1]) }, { "turnrate_after", Mathf.Round(w[i]) },
                    { "fov", Mathf.Round(Fov[i - 1] * 10) / 10f + " -> " + Mathf.Round(Fov[i] * 10) / 10f } });
                evIdx.Add(i);
                if (events.Count > 200) break;
            }
            // [camtrace cause] read-only: was each jump a WRITTEN cut, or something the rig did (line-of-sight pull, room clamp,
            // a smooth move turned into a cut, ...)? CameraRig.Diagnose is pure in t (same math as Evaluate, nothing stored).
            var unwritten = new List<object>(); var causeCount = new Dictionary<string, object>();
            if (rig != null)
                for (int k = 0; k < events.Count; k++)
                {
                    var ed = (Dictionary<string, object>)events[k]; int i = evIdx[k]; string kind = (string)ed["kind"];
                    if (kind == "shot change (smooth)") continue;
                    string cause;
                    try { cause = CamCause(rig.Diagnose(T[i - 1]), rig.Diagnose(T[i])); } catch (Exception ex) { cause = "? " + ex.Message; }
                    ed["cause"] = cause;
                    causeCount[cause] = causeCount.TryGetValue(cause, out var cc) ? (int)cc + 1 : 1;
                    if (kind == "cut" && cause != "written cut" && unwritten.Count < 40) unwritten.Add($"{ed["t"]} s: {ed["jump_cm"]} cm / {ed["turn_deg"]} deg in one frame - {cause}");
                }
            if (QB(q, "summary", false))   // [camtrace summary] counts + the snap times; the frame right after a cut is not a problem
            {
                int cuts = 0, spikes = 0, pops = 0; float lastCut = -9f; var snaps = new List<object>();
                foreach (var eo in events)
                {
                    var ed = (Dictionary<string, object>)eo; string ek = (string)ed["kind"]; float et = (float)ed["t"];
                    if (ek == "cut") { cuts++; lastCut = et; }
                    else if (et - lastCut <= 0.06f) continue;
                    else if (ek.StartsWith("small jump")) { if (snaps.Count < 30) snaps.Add(et); }
                    else if (ek.StartsWith("velocity")) spikes++;
                    else if (ek.EndsWith("pop")) pops++;
                }
                var sres = new Dictionary<string, object> { { "from", from }, { "to", to }, { "cuts", cuts }, { "snaps", snaps }, { "velocity_spikes", spikes }, { "pops", pops },
                    { "events_capped", events.Count > 200 }, { "shots", rig != null ? rig.DebugShots() : null } };
                if (rig != null) { sres["unwritten_jumps"] = unwritten; sres["causes"] = causeCount; }
                return sres;
            }
            var res = new Dictionary<string, object> { { "from", from }, { "to", to }, { "fps", 1f / dt }, { "samples", n },
                { "events", events }, { "shots", rig != null ? rig.DebugShots() : null } };
            if (rig != null) { res["unwritten_jumps"] = unwritten; res["causes"] = causeCount; }
            return res;
        }

        /// <summary>[camtrace cause] the reason for a one-frame camera jump between two samples (Diagnose before / after).</summary>
        static string CamCause(Dictionary<string, object> a, Dictionary<string, object> b)
        {
            float F(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) && v is float f ? f : 0f;
            bool B(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) && v is bool x && x;
            int sa = a.TryGetValue("shot", out var o1) ? (int)o1 : -1, sb = b.TryGetValue("shot", out var o2) ? (int)o2 : -1;
            if (sa != sb)
            {
                if (B(b, "move_turned_into_cut")) return $"a written move ({F(b, "written_move"):0.0} s) the rig turned into a cut (it would rush)";
                if (B(b, "hard_cut")) return "written cut";
                return "start of a blend into the next shot";
            }
            if (B(b, "los_per_frame") && Mathf.Abs(F(a, "los_fraction") - F(b, "los_fraction")) > 0.03f)
                return "line-of-sight pull (per frame; \"camera\": {\"los\": \"hold\"} plans one pull per shot)";
            if (Mathf.Abs(F(a, "clamp_m") - F(b, "clamp_m")) > 0.02f || Mathf.Abs(F(a, "fov_widened") - F(b, "fov_widened")) > 0.5f)
                return "room clamp / lens widening (\"exact\" shot or another angle keeps it still)";
            if (Mathf.Abs(F(a, "hold_pull_m") - F(b, "hold_pull_m")) > 0.02f) return "held line-of-sight pull changed";
            return "other (shot path, smoothing, handheld, focus punch or transition)";
        }
        static float QFloat(Dictionary<string, string> q, string k, float d) =>
            q.TryGetValue(k, out var s) && float.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var f) ? f : d;

        // ---------------- Music (Polybox Step 3 > Music: override + level) ----------------
        Vector2 musicScroll; string musicPreviewing;
        AudioSource musicPreviewSrc;
        int videoWait;
        void VolRow(string label, float v, System.Action<float> set)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{label}  {v * 100:0}%", small, GUILayout.Width(170));
            float nv = GUILayout.HorizontalSlider(v, 0f, 2f, GUILayout.MinWidth(120));
            if (GUILayout.Button("−", GUILayout.Width(28))) nv = v - 0.1f;
            if (GUILayout.Button("+", GUILayout.Width(28))) nv = v + 0.1f;
            if (GUILayout.Button("100%", GUILayout.Width(50))) nv = 1f;
            GUILayout.EndHorizontal();
            nv = Mathf.Round(Mathf.Clamp(nv, 0f, 2f) * 20f) / 20f;
            if (!Mathf.Approximately(nv, v)) set(nv);
        }
        void MusicTab()
        {
            if (model == null) return;
            GUILayout.Label("Playing: " + MusicSystem.Current, small);
            if (!string.IsNullOrEmpty(MusicSystem.Status)) GUILayout.Label(MusicSystem.Status, small);
            // [buses 2026-11-08] Master (everything) + one level per sound type; live in the preview, used by the export
            VolRow("Master (all)", AudioMix.Master, v => AudioMix.Master = v);
            VolRow("Music", AudioMix.Bus(AudioMix.BusMusic), v => AudioMix.SetBus(AudioMix.BusMusic, v));
            VolRow("Sound effects", AudioMix.Bus(AudioMix.BusSfx), v => AudioMix.SetBus(AudioMix.BusSfx, v));
            VolRow("Video clips", AudioMix.Bus(AudioMix.BusVideo), v => AudioMix.SetBus(AudioMix.BusVideo, v));
            VolRow("Voice-over", AudioMix.Bus(AudioMix.BusVoice), v => AudioMix.SetBus(AudioMix.BusVoice, v));
            string ov = MusicSystem.OverrideTrack;
            GUILayout.Label(string.IsNullOrEmpty(ov) ? "Track: from the script (\"music\")" : "Track override: " + ov + "  (not saved in the script)", small);
            GUILayout.BeginHorizontal();
            if (GUILayout.Toggle(string.IsNullOrEmpty(ov), "Use the script's music", "Button") && !string.IsNullOrEmpty(ov)) MusicSystem.OverrideTrack = "";
            if (GUILayout.Toggle(ov == "none", "No music", "Button") && ov != "none") MusicSystem.OverrideTrack = "none";
            GUILayout.EndHorizontal();
            if (!string.IsNullOrEmpty(ov) && ov != "none" && GUILayout.Button("Write this track into the script")) WriteMusicIntoScript(ov);
            musicScroll = GUILayout.BeginScrollView(musicScroll, GUILayout.Height(260));
            foreach (var id in MusicSystem.TrackIds) MusicRow(id, MusicSystem.TrackTitle(id));
            var files = MusicSystem.MusicFiles();
            if (files.Count > 0) GUILayout.Label("Files (Documents/PolyApp/Music + bundled)", small);
            foreach (var f in files) MusicRow(f, f);
            GUILayout.EndScrollView();
        }

        void MusicRow(string id, string title)
        {
            GUILayout.BeginHorizontal();
            bool sel = MusicSystem.OverrideTrack == id;
            if (GUILayout.Toggle(sel, title, "Button") && !sel) MusicSystem.OverrideTrack = id;
            bool on = musicPreviewing == id;
            if (GUILayout.Button(on ? "■" : "▶ 10 s", GUILayout.Width(56)))
            {
                if (musicPreviewSrc == null) musicPreviewSrc = gameObject.AddComponent<AudioSource>();
                musicPreviewSrc.Stop();
                if (on) musicPreviewing = null;
                else
                {
                    musicPreviewing = id; playing = false;
                    StartCoroutine(MusicSystem.RenderPreview(id, 10f, clip =>
                    {
                        if (musicPreviewing != id || clip == null) return;
                        musicPreviewSrc.clip = clip; musicPreviewSrc.Play();
                    }));
                }
            }
            GUILayout.EndHorizontal();
        }

        void WriteMusicIntoScript(string id)
        {
            try
            {
                var root = Json.Parse(scriptText) as Dictionary<string, object>;
                if (root == null) { error = "Script is not a JSON object."; return; }
                bool isFile = id.Contains(".");
                root["music"] = isFile ? (object)new Dictionary<string, object> { { "file", id }, { "vol", 0.4 } } : new Dictionary<string, object> { { "track", id }, { "vol", 0.45 } };
                scriptText = Json.Write(root, true);
                MusicSystem.OverrideTrack = "";
                ApplyScript();
                status = "Music written into the script (press Save to keep the file).";
            }
            catch (Exception e) { error = "Could not write music: " + e.Message; }
        }

        void ExportTab()
        {
            if (model == null) return;
            string size = model.portrait ? "1080×1920" : "1920×1080";
            GUILayout.Label("Codec", small);
            GUILayout.BeginHorizontal();
            if (GUILayout.Toggle(exportCodec == "h264", "H.264", "Button") && exportCodec != "h264") { exportCodec = "h264"; SaveExportPrefs(); }
            if (GUILayout.Toggle(exportCodec == "av1", "AV1", "Button") && exportCodec != "av1") { exportCodec = "av1"; SaveExportPrefs(); }
            GUILayout.EndHorizontal();
            GUILayout.Label(exportCodec == "av1"
                ? "AV1: same quality in about half the file size. YouTube, phones and newer PCs play it (Windows: free AV1 Video Extension)."
                : "H.264 plays everywhere.", small);
            if (exportCodec == "av1") Av1Panel();

            GUILayout.Label("Quality", small);
            GUILayout.BeginHorizontal();
            foreach (var (k, lbl) in new[] { ("normal", "Normal"), ("high", "High"), ("max", "Max") })
                if (GUILayout.Toggle(exportQuality == k, lbl, "Button") && exportQuality != k) { exportQuality = k; SaveExportPrefs(); }
            GUILayout.EndHorizontal();
            if (exportCodec == "h264") GUILayout.Label("(H.264 uses Unity's encoder at its high setting; the quality buttons steer AV1.)", small);

            GUILayout.Label("Frame rate", small);
            GUILayout.BeginHorizontal();
            foreach (var f in new[] { 30, 60, 120 })
                if (GUILayout.Toggle(exportFps == f, f + " fps", "Button") && exportFps != f) { exportFps = f; SaveExportPrefs(); }
            GUILayout.EndHorizontal();

            var lp = director.CurrentLook;
            bool grainy = lp != null && (lp.grain > 0.06f || lp.vhs > 0.05f);
            if (exportCodec == "av1")
                GUILayout.Label($"≈ {Ffmpeg.Bitrate(model.portrait ? 1080 : 1920, model.portrait ? 1920 : 1080, exportFps, exportQuality, grainy, true) / 1e6:0} Mbps", small);
            GUILayout.Label($"MP4 · {(exportCodec == "av1" ? "AV1" : "H.264")} · {size} · {exportFps} fps", small);

            bool canExport = exportCodec == "h264" || (Ffmpeg.Exe != null && !Ffmpeg.Probing && Ffmpeg.Av1Encoder != null);
            if (!busy)
            {
                GUI.enabled = canExport;
                if (GUILayout.Button("Export MP4", GUILayout.Height(32))) StartCoroutine(Export());
                GUI.enabled = true;
            }
            else if (exportJob != null && GUILayout.Button("Cancel export")) exportJob.cancel = true;
            GUILayout.Label("Saved to Documents/PolyApp/Exports", small);
            if (!string.IsNullOrEmpty(lastExportInfo)) GUILayout.Label("Last: " + lastExportInfo, small);
            if (!string.IsNullOrEmpty(lastExport) && GUILayout.Button("Show last export")) Application.OpenURL("file:///" + Path.GetDirectoryName(lastExport).Replace('\\', '/'));
        }

        void Av1Panel()
        {
            if (Ffmpeg.Busy) { GUILayout.Label(Ffmpeg.Status, small); return; }
            if (Ffmpeg.Exe == null)
            {
                GUILayout.Label("AV1 needs ffmpeg (free encoder, not installed on this PC).", small);
                if (GUILayout.Button("Get ffmpeg (free download, ~100 MB, into this project's tools folder)")) StartCoroutine(Ffmpeg.Download());
                if (GUILayout.Button("I installed it — look again")) Ffmpeg.Rescan();
                if (!string.IsNullOrEmpty(Ffmpeg.Status)) GUILayout.Label(Ffmpeg.Status, small);
                return;
            }
            Ffmpeg.ProbeInBackground();
            if (Ffmpeg.Probing) { GUILayout.Label("Checking AV1 encoders…", small); return; }
            var enc = Ffmpeg.Av1Encoder;
            GUILayout.Label(enc != null ? "AV1 encoder: " + Ffmpeg.Pretty(enc) : "This ffmpeg has no working AV1 encoder.", small);
        }

        // ---------------- pose + position editor (Scripts/Edit: E in the preview) ----------------
        Rect previewRect = new Rect(8, 8, 400, 700);

        string SaveScriptFile()
        {
            FreeCamOff();   // [free cam] saving never keeps the preview angle (it is never written to the script)
            try
            {
                string name = model != null ? Sanitize(model.title) : "script";
                string p = scriptPath != null && scriptPath.StartsWith(PolyPaths.Scripts) ? scriptPath : Path.Combine(PolyPaths.Scripts, name + ".json");
                File.WriteAllText(p, scriptText); scriptPath = p; PlayerPrefs.SetString(PrefScript, p);
                status = "Saved " + p; RefreshScriptList();
                return status;
            }
            catch (Exception e) { error = e.Message; return "Save failed: " + e.Message; }
        }

        void SetupPoseEditor()
        {
            PoseEditor.Attach(new PoseEditor.Host
            {
                Director = () => director, Camera = () => renderCam, World = () => world,
                GetT = () => t, SetT = v => { t = Mathf.Clamp(v, 0, director.Duration); playing = false; MarkDirty(); },
                Playing = () => playing, Busy = () => busy, Pause = () => playing = false,
                GetScript = () => scriptText, SetScript = s => { scriptText = s; ApplyScript(); },
                Save = SaveScriptFile, MarkDirty = MarkDirty, FreeCamOff = FreeCamOff,
                PreviewRect = () => previewRect, PreviewTexture = () => previewRT, Status = s => status = s,
            });
        }

        // [paint] texture clean-up studio (Edit/PaintStudio.cs) on the left of the preview area
        Rect paintArea;
        void SetupPaintStudio()
        {
            PaintStudio.Attach(new PaintStudio.Host
            {
                Area = () => paintArea, UiScale = () => UiScale, Pause = () => playing = false,
                ReloadCharacters = ReloadCharacters, Status = s => status = s,
                CastKeys = () => { var l = new List<string>(); if (model != null) foreach (var c in model.cast) l.Add(CharKey(c.type)); return l; },
            });
        }

        // [face tuner] live pixel-face adjustment (Edit/FaceTuner.cs): a panel on the left of the preview while open
        void SetupFaceTuner()
        {
            FaceTuner.Attach(new FaceTuner.Host
            {
                Area = () => paintArea, UiScale = () => UiScale, MarkDirty = MarkDirty, Status = s => status = s,
                Chars = () => chars, Camera = () => renderCam, Playing = () => playing,
            });
        }

        /// <summary>Reloads every character from disk (after a paint save / back to original).</summary>
        void ReloadCharacters()
        {
            foreach (var c in chars.Values) if (c != null) Destroy(c.gameObject);
            chars.Clear();
            if (model != null) ApplyScript();
        }

        static string Sanitize(string s)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return string.IsNullOrWhiteSpace(s) ? "script" : s.Trim();
        }

        void OnDestroy()
        {
            link?.Stop();
            if (previewRT != null) { previewRT.Release(); Destroy(previewRT); }
        }
    }
}
