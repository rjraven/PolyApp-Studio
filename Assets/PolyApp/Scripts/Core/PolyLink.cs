// PolyLink: a tiny local HTTP server (127.0.0.1:47812) that lets the PolyApp MCP server (tools/polyapp-mcp) drive the
// running app: load scripts, play, seek, screenshots, voices, export. Only listens on localhost.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using UnityEngine;

namespace PolyApp
{
    public class PolyLink
    {
        public const int Port = 47812;

        class Req
        {
            public string path, method, body;
            public Dictionary<string, string> query = new Dictionary<string, string>();
            public HttpListenerContext ctx;
        }

        /// <summary>Return this from the handler to answer later (e.g. a screenshot that must wait one engine frame).
        /// Set Result, then Done = true.</summary>
        public class Pending { public object Result; public bool Done; }

        readonly List<KeyValuePair<HttpListenerContext, Pending>> waiting = new List<KeyValuePair<HttpListenerContext, Pending>>();

        HttpListener listener;
        Thread thread;
        readonly ConcurrentQueue<Req> queue = new ConcurrentQueue<Req>();
        volatile bool running;

        /// <summary>Handler runs on the main thread; returns a JSON-serialisable object (Dictionary / List / primitives).</summary>
        public Func<string, string, Dictionary<string, string>, string, object> Handler;

        public string Error { get; private set; }

        /// <summary>Extra routes registered by self-contained parts of the app (e.g. the pose editor: "/edit").
        /// Key = path prefix; the route gets (method, full path, query, body) on the main thread. Checked before Handler.</summary>
        public static readonly Dictionary<string, Func<string, string, Dictionary<string, string>, string, object>> Routes =
            new Dictionary<string, Func<string, string, Dictionary<string, string>, string, object>>();

        static Func<string, string, Dictionary<string, string>, string, object> RouteFor(string path)
        {
            foreach (var kv in Routes) if (path == kv.Key || path.StartsWith(kv.Key + "/", StringComparison.Ordinal)) return kv.Value;
            return null;
        }

        float nextTry;

        public void Start()
        {
            if (running) return;
            try
            {
                listener = new HttpListener();
                listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
                listener.Start();
                running = true;
                thread = new Thread(Loop) { IsBackground = true, Name = "PolyLink" };
                thread.Start();
                Debug.Log("[PolyApp] App link listening on 127.0.0.1:" + Port);
            }
            catch (Exception e)
            {
                // port still held after a reload: retry quietly from Pump() (logged once per message so Claude can see why)
                if (Error != e.Message) Debug.LogWarning("[PolyApp] App link could not open port " + Port + ": " + e.GetType().Name + ": " + e.Message);
                Error = e.Message;
                try { listener?.Close(); } catch { }
                listener = null; running = false;
                nextTry = Time.realtimeSinceStartup + 2f;
            }
        }

        void Loop()
        {
            while (running)
            {
                try
                {
                    var ctx = listener.GetContext();
                    var r = new Req { ctx = ctx, method = ctx.Request.HttpMethod, path = ctx.Request.Url.AbsolutePath.TrimEnd('/') };
                    foreach (string k in ctx.Request.QueryString) if (k != null) r.query[k] = ctx.Request.QueryString[k];
                    if (ctx.Request.HasEntityBody)
                        using (var sr = new StreamReader(ctx.Request.InputStream, Encoding.UTF8)) r.body = sr.ReadToEnd();
                    queue.Enqueue(r);
                }
                catch (Exception) { if (!running) break; }
            }
        }

        /// <summary>Call every frame from the main thread.</summary>
        public void Pump()
        {
            if (!running && Time.realtimeSinceStartup >= nextTry) Start();
            for (int w = waiting.Count - 1; w >= 0; w--)
                if (waiting[w].Value.Done) { Respond(waiting[w].Key, 200, Json.Write(waiting[w].Value.Result, false)); waiting.RemoveAt(w); }
            int n = 0;
            while (n++ < 8 && queue.TryDequeue(out var r))
            {
                object result;
                int code = 200;
                try { var rt = RouteFor(r.path); result = rt != null ? rt(r.method, r.path, r.query, r.body) : Handler != null ? Handler(r.method, r.path, r.query, r.body) : null; }
                catch (Exception e) { result = new Dictionary<string, object> { { "error", e.Message } }; code = 500; }
                if (result is Pending p) { waiting.Add(new KeyValuePair<HttpListenerContext, Pending>(r.ctx, p)); continue; }
                Respond(r.ctx, code, Json.Write(result, false));
            }
        }

        static void Respond(HttpListenerContext ctx, int code, string json)
        {
            try
            {
                var bytes = Encoding.UTF8.GetBytes(json ?? "null");
                ctx.Response.StatusCode = code;
                ctx.Response.ContentType = "application/json";
                ctx.Response.ContentLength64 = bytes.Length;
                ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                ctx.Response.OutputStream.Close();
            }
            catch { }
        }

        public void Stop()
        {
            running = false;
            try { listener?.Stop(); listener?.Close(); } catch { }
            listener = null;
        }
    }
}
