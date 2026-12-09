// Mixamo downloader inside PolyApp. Uses the same web API as mixamo.com (the method Polybox uses in
// source/tools/mixamo-export.js): search, export on the X Bot (FBX 7 binary, without skin, 30 fps), poll the job, download
// the FBX from the presigned link, convert it to the character's clip (FbxClipConverter) and add it to the user's clips.
// SIGN-IN: the user signs in on mixamo.com in their own browser and gives the app their session token
// (localStorage "access_token" on mixamo.com). The app never sees or stores a password. Token = PlayerPrefs
// "polyapp.mixamo.token" on this computer only; "Sign out" deletes it. Search works without a token.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace PolyApp
{
    public static class Mixamo
    {
        const string Api = "https://www.mixamo.com/api/v1/";
        public const string XBot = "2dee24f8-3b49-48af-b735-c6377509eaac";   // X Bot (Mixamo's default character)
        const string PrefToken = "polyapp.mixamo.token";

        public class Item { public string id, name, description, thumb; public bool downloaded; }

        public static readonly List<Item> Results = new List<Item>();
        public static string SearchStatus = "", DownloadStatus = "", AccountStatus = "";
        public static bool Searching, Downloading;
        public static int SignedIn = -1;           // -1 unknown, 0 no / expired, 1 yes
        public static float DownloadProgress;
        public static string LastClip;

        public static string Token
        {
            get => PlayerPrefs.GetString(PrefToken, "");
            set
            {
                string t = (value ?? "").Trim().Trim('"', '\'');
                if (t.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) t = t.Substring(7).Trim();
                if (string.IsNullOrEmpty(t)) PlayerPrefs.DeleteKey(PrefToken); else PlayerPrefs.SetString(PrefToken, t);
                PlayerPrefs.Save();
                SignedIn = string.IsNullOrEmpty(t) ? 0 : -1;
            }
        }

        static UnityWebRequest Req(string method, string url, string body = null)
        {
            var r = new UnityWebRequest(url, method) { downloadHandler = new DownloadHandlerBuffer(), timeout = 60 };
            if (body != null) { r.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body)); r.SetRequestHeader("Content-Type", "application/json"); }
            r.SetRequestHeader("Accept", "application/json");
            r.SetRequestHeader("X-Api-Key", "mixamo2");
            if (!string.IsNullOrEmpty(Token)) r.SetRequestHeader("Authorization", "Bearer " + Token);
            return r;
        }

        /// <summary>Sends with retries on 429 (Mixamo rate limit). result = parsed JSON (or null), error = text or null.</summary>
        static IEnumerator Send(Func<UnityWebRequest> make, Action<object, long, string> done)
        {
            for (int i = 0; i < 6; i++)
            {
                using (var r = make())
                {
                    yield return r.SendWebRequest();
                    if (r.responseCode == 429) { yield return new WaitForSecondsRealtime(4 + i * 3); continue; }
                    object j = null;
                    try { if (!string.IsNullOrEmpty(r.downloadHandler.text)) j = Json.Parse(r.downloadHandler.text); } catch { }
                    string err = r.result == UnityWebRequest.Result.Success ? null : (r.responseCode == 401 ? "not signed in (token missing or expired)" : r.error + " (" + r.responseCode + ")");
                    done(j, r.responseCode, err);
                    yield break;
                }
            }
            done(null, 429, "Mixamo is busy (too many requests); try again in a minute");
        }

        public static IEnumerator CheckAccount()
        {
            if (string.IsNullOrEmpty(Token)) { SignedIn = 0; AccountStatus = "Not signed in."; yield break; }
            AccountStatus = "Checking the token…";
            yield return Send(() => Req("GET", Api + "characters/primary"), (j, code, err) =>
            {
                SignedIn = err == null ? 1 : 0;
                AccountStatus = err == null ? "Signed in to Mixamo." : (code == 401 ? "Token expired: sign in on mixamo.com again and paste a new token." : "Could not check: " + err);
            });
        }

        public static IEnumerator Search(string query, int page = 1, string type = "Motion")
        {
            if (Searching) yield break;
            Searching = true; SearchStatus = "Searching Mixamo…";
            string url = Api + "products?page=" + page + "&limit=48&order=&type=" + UnityWebRequest.EscapeURL(string.IsNullOrEmpty(type) ? "Motion" : type) + "&query=" + UnityWebRequest.EscapeURL(query ?? "");
            yield return Send(() => Req("GET", url), (j, code, err) =>
            {
                Results.Clear();
                if (err != null) { SearchStatus = "Search failed: " + err; return; }
                var list = (j as Dictionary<string, object>)?.L("results");
                if (list != null)
                    foreach (var o in list)
                        if (o is Dictionary<string, object> d)
                            Results.Add(new Item { id = d.S("id"), name = d.S("name") ?? "", description = d.S("description") ?? "", thumb = d.S("thumbnail") ?? d.S("thumbnail_animated") });
                SearchStatus = Results.Count + " result(s) for \"" + query + "\"";
            });
            Searching = false;
        }

        /// <summary>Export + download + convert. name = clip name (without "mx_"; made unique).</summary>
        public static IEnumerator Download(Item it, string key, string name, bool inPlace, Action<string> done = null)
        {
            if (Downloading) { done?.Invoke(null); yield break; }
            Downloading = true; DownloadProgress = 0; LastClip = null;
            string fail = null, clipName = null;
            if (string.IsNullOrEmpty(Token)) { fail = "Sign in first (paste your Mixamo token)."; }

            Dictionary<string, object> details = null; string productName = it.name;
            if (fail == null)
            {
                DownloadStatus = "Mixamo: reading \"" + it.description + "\"…";
                yield return Send(() => Req("GET", Api + "products/" + it.id + "?similar=0&character_id=" + XBot), (j, code, err) =>
                {
                    if (err != null) { fail = err; return; }
                    var d = j as Dictionary<string, object>;
                    details = d?.O("details"); productName = d?.S("name") ?? it.name;
                    if (details == null) fail = "no details for this motion";
                });
            }
            bool ip = false, loop = false;
            if (fail == null)
            {
                var g = details.O("gms_hash");
                if (g == null) fail = "this item cannot be exported (no gms_hash)";
                else
                {
                    ip = inPlace && details.B("supports_inplace");
                    loop = details.B("loopable");
                    var pars = new List<string>();
                    if (g.L("params") is List<object> pl)
                        foreach (var p in pl) if (p is List<object> pv && pv.Count > 1) pars.Add(NumStr(pv[1]));
                    var gms = new Dictionary<string, object>
                    {
                        { "model-id", g.Get("model-id") }, { "mirror", false }, { "trim", g.Get("trim") }, { "overdrive", 0.0 },
                        { "params", string.Join(",", pars) }, { "arm-space", g.Get("arm-space") ?? 0.0 }, { "inplace", ip },
                    };
                    var body = new Dictionary<string, object>
                    {
                        { "character_id", XBot }, { "gms_hash", new List<object> { gms } },
                        { "preferences", new Dictionary<string, object> { { "format", "fbx7" }, { "skin", "false" }, { "fps", "30" }, { "reducekf", "0" } } },
                        { "product_name", productName }, { "type", "Motion" },
                    };
                    DownloadStatus = "Mixamo: exporting…";
                    string bodyText = Json.Write(body, false);
                    yield return Send(() => Req("POST", Api + "animations/export", bodyText), (j, code, err) => { if (err != null) fail = "export failed: " + err; });
                }
            }
            string fileUrl = null;
            if (fail == null)
            {
                for (int i = 0; i < 80 && fileUrl == null && fail == null; i++)
                {
                    yield return new WaitForSecondsRealtime(1.5f);
                    DownloadProgress = Mathf.Min(0.5f, i / 40f);
                    yield return Send(() => Req("GET", Api + "characters/" + XBot + "/monitor"), (j, code, err) =>
                    {
                        if (err != null) { fail = err; return; }
                        var m = j as Dictionary<string, object>;
                        string st = m?.S("status");
                        if (st == "completed") fileUrl = m.S("job_result");
                        else if (st == "failed") fail = "Mixamo export failed: " + (m.S("message") ?? "");
                        else DownloadStatus = "Mixamo: preparing the file (" + (st ?? "…") + ")";
                    });
                }
                if (fileUrl == null && fail == null) fail = "Mixamo export timed out";
            }
            string fbx = null;
            if (fail == null)
            {
                DownloadStatus = "Downloading the FBX…";
                fbx = Path.Combine(ClipStore.MixamoDir, ClipStore.Slug(it.description.Length > 0 ? it.description : it.name) + ".fbx");
                using (var r = new UnityWebRequest(fileUrl, "GET") { downloadHandler = new DownloadHandlerFile(fbx) { removeFileOnAbort = true }, timeout = 120 })
                {
                    var op = r.SendWebRequest();
                    while (!op.isDone) { DownloadProgress = 0.5f + 0.45f * r.downloadProgress; yield return null; }
                    if (r.result != UnityWebRequest.Result.Success) fail = "download failed: " + r.error;
                }
            }
            if (fail == null)
            {
                DownloadStatus = "Converting for " + key + "…";
                yield return null;
                try
                {
                    string want = "mx_" + (string.IsNullOrEmpty(name) ? ClipStore.Slug(it.description.Length > 0 ? it.description : it.name) : ClipStore.Slug(name));
                    clipName = ClipStore.ImportFbx(key, fbx, want, loop && LooksLooping(it), "Mixamo " + productName + " - " + it.description + (ip ? ", in place" : ""), out var info);
                    DownloadStatus = "Added \"" + clipName + "\" (" + info + ").";
                    it.downloaded = true; LastClip = clipName;
                }
                catch (Exception e) { fail = "conversion failed: " + e.Message; }
            }
            if (fail != null) DownloadStatus = "✗ " + fail;
            DownloadProgress = 1; Downloading = false;
            done?.Invoke(clipName);
        }

        // Mixamo marks most motions "loopable"; one-shot gestures still look better held than repeated
        static bool LooksLooping(Item it) => FbxClipConverter.GuessLoop(it.name + " " + it.description);

        static string NumStr(object o) => o is double d ? d.ToString("R", CultureInfo.InvariantCulture) : (o?.ToString() ?? "0");
    }
}
