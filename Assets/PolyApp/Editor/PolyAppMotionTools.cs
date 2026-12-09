// Claude / MCP access to the Animations features (works through the always-on editor link):
// write PolyAppLogs/motion-request.json {"id": "...", "action": "...", ...} then run menu "PolyApp/Motion/Run request";
// the answer is written to PolyAppLogs/motion-result.json (same id). The MCP tool polyapp_animations does both.
// Actions: state | list {filter, group} | convert {fbx, name, loop} | convert_to {fbx, out} | preview {clip} | stop_preview
//          | mixamo_token {token} | mixamo_search {query} | mixamo_download {index | id, name, in_place}
//          | mb_check | mb_install | mb_download_model | mb_generate {name, segments:[{clip,from,to,forward}], return, loop, transition}
//          | remove {clip} | reload.   Long jobs (Mixamo, MotionBricks) start and return; poll with "state".
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace PolyApp
{
    public static class PolyAppMotionTools
    {
        static string Dir => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "PolyAppLogs"));

        [MenuItem("PolyApp/Motion/Run request")]
        public static void RunRequest()
        {
            Directory.CreateDirectory(Dir);
            string reqPath = Path.Combine(Dir, "motion-request.json");
            Dictionary<string, object> res;
            string id = "";
            try
            {
                var q = Json.Parse(File.ReadAllText(reqPath)) as Dictionary<string, object> ?? new Dictionary<string, object>();
                id = q.S("id", "");
                res = Handle(q);
            }
            catch (Exception e) { res = new Dictionary<string, object> { { "error", e.Message } }; }
            res["id"] = id;
            File.WriteAllText(Path.Combine(Dir, "motion-result.json"), Json.Write(res, true));
        }

        [MenuItem("PolyApp/Motion/Open Animations folder")]
        public static void OpenFolder() => EditorUtility.RevealInFinder(ClipStore.AnimationsDir);

        [MenuItem("PolyApp/Motion/Import FBX animation...")]
        public static void ImportMenu()
        {
            string p = EditorUtility.OpenFilePanel("FBX animation", ClipStore.AnimationsDir, "fbx");
            if (string.IsNullOrEmpty(p)) return;
            try { string n = ClipStore.ImportFbx("noa", p, null, null, "Imported", out var info); EditorUtility.DisplayDialog("PolyApp", "Added clip \"" + n + "\" to Noa (" + info + ").", "OK"); }
            catch (Exception e) { EditorUtility.DisplayDialog("PolyApp", "Import failed: " + e.Message, "OK"); }
        }

        static Dictionary<string, object> Handle(Dictionary<string, object> q)
        {
            string key = q.S("key", "noa");
            string action = q.S("action", "state");
            bool play = Application.isPlaying;
            if (play) { var _ = MotionJobs.I; }   // pumps MotionBricks output / preview redraws
            Dictionary<string, object> NeedPlay() => new Dictionary<string, object> { { "error", "enter Play mode first (polyapp_play_mode true)" } };
            switch (action)
            {
                case "state": return State(key);
                case "list":
                    {
                        var lib = ClipStore.Library(key);
                        string f = q.S("filter", "").ToLowerInvariant(), g = q.S("group", "");
                        var l = new List<object>();
                        var names = new List<string>(lib.Names); names.Sort(StringComparer.Ordinal);
                        foreach (var n in names)
                        {
                            var c = lib.Get(n);
                            if (f.Length > 0 && n.ToLowerInvariant().IndexOf(f, StringComparison.Ordinal) < 0 && (c.source ?? "").ToLowerInvariant().IndexOf(f, StringComparison.Ordinal) < 0) continue;
                            if (g.Length > 0 && !n.StartsWith(g, StringComparison.OrdinalIgnoreCase) && !(g == "user" && c.file == ClipStore.UserFileName)) continue;
                            l.Add(n + "  " + c.dur.ToString("0.00") + "s" + (c.loop ? " loop" : "") + "  [" + c.file + "] " + (c.source ?? ""));
                        }
                        return new Dictionary<string, object> { { "count", l.Count }, { "total", lib.Count }, { "clips", l } };
                    }
                case "convert":
                    {
                        bool? loop = q.Has("loop") ? q.B("loop") : (bool?)null;
                        string n = ClipStore.ImportFbx(key, q.S("fbx"), q.S("name"), loop, q.S("note", "Imported"), out var info);
                        return new Dictionary<string, object> { { "clip", n }, { "info", info } };
                    }
                case "convert_to":
                    {
                        var clip = FbxClipConverter.Convert(q.S("fbx"), ClipStore.Rig(key), q.B("loop"), out var info);
                        var doc = new Dictionary<string, object> { { "fps", 30.0 }, { "bones", new List<object>(ClipStore.Rig(key).bones) }, { "clips", new Dictionary<string, object> { { q.S("name", "test"), clip } } } };
                        File.WriteAllText(q.S("out"), Json.Write(doc, false));
                        return new Dictionary<string, object> { { "info", info }, { "out", q.S("out") } };
                    }
                case "remove": return new Dictionary<string, object> { { "removed", ClipStore.RemoveUserClip(key, q.S("clip")) } };
                case "reload": ClipStore.Reload(key); return State(key);
                case "preview":
                    if (!play) return NeedPlay();
                    PolyCharacter.PreviewSpeed = q.F("speed", 1f);
                    PolyCharacter.StartPreview(key, q.S("clip")); return State(key);
                case "stop_preview": PolyCharacter.StopPreview(); return State(key);
                case "mixamo_token":
                    Mixamo.Token = q.S("token", ""); Mixamo.AccountStatus = "";
                    if (play) MotionJobs.Run(Mixamo.CheckAccount());
                    return State(key);
                case "mixamo_search":
                    if (!play) return NeedPlay();
                    MotionJobs.Run(Mixamo.Search(q.S("query", ""), 1, q.S("type", "Motion"))); return State(key); // type: Motion | Character
                case "mixamo_download":
                    {
                        if (!play) return NeedPlay();
                        Mixamo.Item it = null;
                        if (q.Has("index")) { int i = q.I("index"); if (i >= 0 && i < Mixamo.Results.Count) it = Mixamo.Results[i]; }
                        else if (q.Has("id")) it = Mixamo.Results.Find(x => x.id == q.S("id")) ?? new Mixamo.Item { id = q.S("id"), name = q.S("title", "motion"), description = q.S("title", "") };
                        if (it == null) return new Dictionary<string, object> { { "error", "no such result (search first, then pass index)" } };
                        MotionJobs.Run(Mixamo.Download(it, key, q.S("name"), q.B("in_place", true)));
                        return State(key);
                    }
                case "mb_check": MotionBricks.Check(); return State(key);
                case "mb_install": MotionBricks.InstallPackages(); return State(key);
                case "mb_download_model":
                    if (!play) return NeedPlay();
                    MotionJobs.Run(MotionBricks.DownloadModel()); return State(key);
                case "mb_generate":
                    {
                        if (!play) return NeedPlay();
                        var r = new MotionBricks.Request
                        {
                            key = key, name = q.S("name", "mb_new_move"), about = q.S("about", ""), loop = q.B("loop"),
                            returnToStart = q.B("return", true), transition = q.S("transition", "normal"),
                        };
                        foreach (var o in q.L("segments") ?? new List<object>())
                            if (o is Dictionary<string, object> s)
                                r.segments.Add(new MotionBricks.Segment { clip = s.S("clip"), from = s.F("from", 0), to = s.F("to", -1), forward = s.F("forward", 0), side = s.F("side", 0) });
                        bool ok = MotionBricks.Generate(r);
                        var st = State(key); st["started"] = ok; return st;
                    }
            }
            return new Dictionary<string, object> { { "error", "unknown action " + action } };
        }

        static Dictionary<string, object> State(string key)
        {
            var lib = ClipStore.Library(key);
            int mx = 0, ual = 0, mb = 0, user = 0;
            foreach (var n in lib.Names)
            {
                var c = lib.Get(n);
                if (c.file == ClipStore.UserFileName) user++;
                if (n.StartsWith("mx_")) mx++; else if (n.StartsWith("ual_")) ual++; else if (n.StartsWith("mb_")) mb++;
            }
            var results = new List<object>();
            for (int i = 0; i < Mixamo.Results.Count && i < 30; i++) results.Add(i + ": " + Mixamo.Results[i].description + " (" + Mixamo.Results[i].name + ") id " + Mixamo.Results[i].id + (string.IsNullOrEmpty(Mixamo.Results[i].thumb) ? "" : " thumb " + Mixamo.Results[i].thumb));
            var log = new List<object>();
            for (int i = Math.Max(0, MotionBricks.Log.Count - 15); i < MotionBricks.Log.Count; i++) log.Add(MotionBricks.Log[i]);
            return new Dictionary<string, object>
            {
                { "playing", Application.isPlaying }, { "key", key },
                { "clips", new Dictionary<string, object> { { "total", lib.Count }, { "mx", mx }, { "ual", ual }, { "mb", mb }, { "user", user } } },
                { "userFile", ClipStore.UserFile(key) },
                { "preview", PolyCharacter.PreviewClip },
                { "mixamo", new Dictionary<string, object> {
                    { "token", !string.IsNullOrEmpty(Mixamo.Token) }, { "signedIn", Mixamo.SignedIn }, { "account", Mixamo.AccountStatus },
                    { "search", Mixamo.SearchStatus }, { "searching", Mixamo.Searching }, { "results", results },
                    { "downloading", Mixamo.Downloading }, { "download", Mixamo.DownloadStatus }, { "lastClip", Mixamo.LastClip } } },
                { "motionbricks", new Dictionary<string, object> {
                    { "python", MotionBricks.PythonExe }, { "pythonVersion", MotionBricks.PythonVersion }, { "missing", MotionBricks.Missing },
                    { "checking", MotionBricks.Checking }, { "installing", MotionBricks.Installing },
                    { "model", MotionBricks.ModelReady }, { "modelPath", MotionBricks.ModelPath }, { "modelDownloading", MotionBricks.ModelDownloading }, { "modelProgress", MotionBricks.ModelProgress },
                    { "ready", MotionBricks.Ready }, { "running", MotionBricks.Running }, { "progress", MotionBricks.GenProgress },
                    { "status", MotionBricks.Status }, { "lastClip", MotionBricks.LastClip }, { "log", log }, { "scripts", MotionBricks.ScriptsDir } } },
            };
        }
    }
}
