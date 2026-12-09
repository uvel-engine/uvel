using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Windows;
using Uvel.WPF;

namespace Uvel
{
    /// <summary>
    /// Uvel Generative OS Daemon Host (Personal Ephemeral Software Runtime).
    /// Keeps the WPF Application &amp; CLR pre-warmed in memory so new ephemeral XML apps
    /// spawn as native Windows windows in ~15-40ms with zero cold-start penalty.
    ///
    /// Endpoints on http://127.0.0.1:{port}:
    ///   GET  /status  -> Active ephemeral windows &amp; uptime
    ///   POST /spawn   -> Raw XML body (or ?path=...): instantly launches a native window
    ///   POST /update  -> ?id={appId} with raw XML body: live hot-updates a running ephemeral window
    ///   POST /close   -> ?id={appId}: closes an ephemeral window (or all if id=*)
    /// </summary>
    public class UvelDaemonHost
    {
        private readonly int _port;
        private HttpListener _listener;
        private Thread _httpThread;
        private Application _wpfApp;
        private bool _running;
        private readonly DateTime _startedAt = DateTime.Now;

        private readonly object _appsLock = new object();
        private readonly Dictionary<string, EphemeralAppSession> _sessions = new Dictionary<string, EphemeralAppSession>(StringComparer.OrdinalIgnoreCase);

        public class EphemeralAppSession
        {
            public string Id { get; set; }
            public string Title { get; set; }
            public string XmlPath { get; set; }
            public DateTime SpawnedAt { get; set; }
            public double SpawnMs { get; set; }
            public WpfEngine Engine { get; set; }
            public Window Window { get; set; }
        }

        public UvelDaemonHost(int port)
        {
            _port = port;
        }

        public void Run()
        {
            _running = true;

            _httpThread = new Thread(HttpLoop)
            {
                IsBackground = true,
                Name = "UvelDaemonHttp"
            };
            _httpThread.Start();

            // Run a persistent hidden-shutdown WPF Application loop on the main STA thread
            _wpfApp = Application.Current ?? new Application();
            _wpfApp.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine("  [DAEMON] Uvel Generative OS Host ready on http://127.0.0.1:" + _port);
            Console.ResetColor();
            Console.WriteLine("  [DAEMON] Zero-cold-start WPF dispatcher pre-warmed. Waiting for ephemeral apps...");

            _wpfApp.Run();
        }

        public void Stop()
        {
            _running = false;
            try { if (_listener != null) _listener.Stop(); } catch { }
            if (_wpfApp != null)
            {
                try
                {
                    _wpfApp.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        _wpfApp.Shutdown();
                    }));
                }
                catch { }
            }
        }

        private void HttpLoop()
        {
            try
            {
                _listener = new HttpListener();
                _listener.Prefixes.Add("http://127.0.0.1:" + _port + "/");
                _listener.Prefixes.Add("http://localhost:" + _port + "/");
                _listener.Start();

                while (_running)
                {
                    HttpListenerContext ctx;
                    try
                    {
                        ctx = _listener.GetContext();
                    }
                    catch
                    {
                        break;
                    }
                    ThreadPool.QueueUserWorkItem(HandleRequest, ctx);
                }
            }
            catch (Exception ex)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine("  [DAEMON ERROR] " + ex.Message);
                Console.ResetColor();
            }
        }

        private void HandleRequest(object state)
        {
            HttpListenerContext ctx = (HttpListenerContext)state;
            string path = ctx.Request.Url.AbsolutePath.ToLowerInvariant().TrimEnd('/');
            if (string.IsNullOrEmpty(path)) path = "/status";

            ctx.Response.Headers.Add("Access-Control-Allow-Origin", "*");
            ctx.Response.Headers.Add("Access-Control-Allow-Methods", "GET, POST, OPTIONS");
            ctx.Response.Headers.Add("Access-Control-Allow-Headers", "Content-Type");

            if (ctx.Request.HttpMethod == "OPTIONS")
            {
                ctx.Response.StatusCode = 204;
                ctx.Response.Close();
                return;
            }

            string responseJson = "{\"ok\":false}";
            int statusCode = 200;

            try
            {
                switch (path)
                {
                    case "/status":
                    case "/apps":
                        responseJson = BuildStatusJson();
                        break;

                    case "/spawn":
                        responseJson = HandleSpawn(ctx.Request);
                        break;

                    case "/update":
                        responseJson = HandleUpdate(ctx.Request);
                        break;

                    case "/close":
                        responseJson = HandleClose(ctx.Request);
                        break;

                    case "/shutdown":
                        responseJson = "{\"ok\":true,\"message\":\"Shutting down Uvel Daemon\"}";
                        WriteJson(ctx.Response, 200, responseJson);
                        Stop();
                        return;

                    default:
                        statusCode = 404;
                        responseJson = "{\"ok\":false,\"error\":\"Unknown daemon endpoint\"}";
                        break;
                }
            }
            catch (Exception ex)
            {
                statusCode = 500;
                responseJson = "{\"ok\":false,\"error\":\"" + UvelSystemApi.EscapeJson(ex.Message) + "\"}";
            }

            WriteJson(ctx.Response, statusCode, responseJson);
        }

        private string HandleSpawn(HttpListenerRequest req)
        {
            string appId = req.QueryString["id"];
            if (string.IsNullOrEmpty(appId))
                appId = "ephemeral_" + Guid.NewGuid().ToString("N").Substring(0, 8);

            string filePath = req.QueryString["path"];
            string xmlBody = ReadRequestBody(req);

            if (string.IsNullOrWhiteSpace(xmlBody) && !string.IsNullOrWhiteSpace(filePath))
            {
                string resolved = UvelSystemApi.ExpandPath(filePath);
                if (!File.Exists(resolved))
                    throw new FileNotFoundException("XML file not found: " + resolved);
                filePath = resolved;
            }
            else if (string.IsNullOrWhiteSpace(xmlBody))
            {
                throw new ArgumentException("Provide XML body or ?path= query parameter");
            }

            string resultTitle = "";
            double spawnMs = 0;
            Exception spawnErr = null;

            _wpfApp.Dispatcher.Invoke(new Action(delegate
            {
                try
                {
                    Stopwatch sw = Stopwatch.StartNew();

                    // If session with same ID exists, close old window first
                    CloseSessionOnUiThread(appId);

                    WpfEngine engine = new WpfEngine();
                    engine.IsDevMode = true;

                    Window win;
                    if (!string.IsNullOrWhiteSpace(xmlBody))
                        win = engine.SpawnEphemeralWindow(xmlBody, true);
                    else
                        win = engine.SpawnEphemeralWindow(filePath, false);

                    sw.Stop();
                    spawnMs = sw.Elapsed.TotalMilliseconds;
                    resultTitle = win != null ? win.Title : appId;

                    if (win != null)
                    {
                        EphemeralAppSession session = new EphemeralAppSession
                        {
                            Id = appId,
                            Title = resultTitle,
                            XmlPath = filePath ?? "(inline ephemeral)",
                            SpawnedAt = DateTime.Now,
                            SpawnMs = spawnMs,
                            Engine = engine,
                            Window = win
                        };

                        lock (_appsLock)
                        {
                            _sessions[appId] = session;
                        }

                        string capturedId = appId;
                        win.Closed += delegate
                        {
                            lock (_appsLock)
                            {
                                _sessions.Remove(capturedId);
                            }
                            engine.DisposeEphemeral();
                        };

                        win.Show();
                        win.Activate();
                    }
                }
                catch (Exception ex)
                {
                    spawnErr = ex;
                }
            }));

            if (spawnErr != null)
                throw spawnErr;

            Console.WriteLine(string.Format("  [SPAWN] {0} ('{1}') opened in {2:F1}ms", appId, resultTitle, spawnMs));

            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "{{\"ok\":true,\"id\":\"{0}\",\"title\":\"{1}\",\"spawnMs\":{2:F1}}}",
                UvelSystemApi.EscapeJson(appId),
                UvelSystemApi.EscapeJson(resultTitle),
                spawnMs);
        }

        private string HandleUpdate(HttpListenerRequest req)
        {
            string appId = req.QueryString["id"];
            string xmlBody = ReadRequestBody(req);
            if (string.IsNullOrEmpty(appId))
                throw new ArgumentException("Query parameter ?id= is required");
            if (string.IsNullOrWhiteSpace(xmlBody))
                throw new ArgumentException("Updated XML body is required");

            bool updated = false;
            _wpfApp.Dispatcher.Invoke(new Action(delegate
            {
                EphemeralAppSession session = null;
                lock (_appsLock)
                {
                    _sessions.TryGetValue(appId, out session);
                }
                if (session != null && session.Engine != null)
                {
                    session.Engine.ReloadFromXmlString(xmlBody);
                    session.Title = session.Window != null ? session.Window.Title : session.Title;
                    updated = true;
                }
            }));

            if (!updated)
                return "{\"ok\":false,\"error\":\"Session not found: " + UvelSystemApi.EscapeJson(appId) + "\"}";

            return "{\"ok\":true,\"id\":\"" + UvelSystemApi.EscapeJson(appId) + "\"}";
        }

        private string HandleClose(HttpListenerRequest req)
        {
            string appId = req.QueryString["id"] ?? "*";
            int closed = 0;

            _wpfApp.Dispatcher.Invoke(new Action(delegate
            {
                if (appId == "*" || appId.Equals("all", StringComparison.OrdinalIgnoreCase))
                {
                    List<string> ids;
                    lock (_appsLock) { ids = new List<string>(_sessions.Keys); }
                    foreach (string id in ids)
                    {
                        if (CloseSessionOnUiThread(id)) closed++;
                    }
                }
                else
                {
                    if (CloseSessionOnUiThread(appId)) closed++;
                }
            }));

            return "{\"ok\":true,\"closed\":" + closed + "}";
        }

        private bool CloseSessionOnUiThread(string appId)
        {
            EphemeralAppSession session = null;
            lock (_appsLock)
            {
                if (_sessions.TryGetValue(appId, out session))
                    _sessions.Remove(appId);
            }
            if (session != null)
            {
                try { if (session.Window != null) session.Window.Close(); } catch { }
                try { if (session.Engine != null) session.Engine.DisposeEphemeral(); } catch { }
                return true;
            }
            return false;
        }

        private string BuildStatusJson()
        {
            StringBuilder sb = new StringBuilder();
            double uptimeSec = (DateTime.Now - _startedAt).TotalSeconds;
            sb.Append("{\"ok\":true,\"daemon\":\"Uvel Generative OS\",\"port\":").Append(_port);
            sb.Append(",\"uptimeSeconds\":").Append(((int)uptimeSec).ToString());
            sb.Append(",\"apps\":[");

            lock (_appsLock)
            {
                int i = 0;
                foreach (KeyValuePair<string, EphemeralAppSession> kvp in _sessions)
                {
                    if (i++ > 0) sb.Append(",");
                    EphemeralAppSession s = kvp.Value;
                    sb.Append("{\"id\":\"").Append(UvelSystemApi.EscapeJson(s.Id)).Append("\"");
                    sb.Append(",\"title\":\"").Append(UvelSystemApi.EscapeJson(s.Title)).Append("\"");
                    sb.Append(",\"spawnMs\":").Append(s.SpawnMs.ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
                    sb.Append("}");
                }
            }
            sb.Append("]}");
            return sb.ToString();
        }

        private static string ReadRequestBody(HttpListenerRequest req)
        {
            if (!req.HasEntityBody) return "";
            using (StreamReader reader = new StreamReader(req.InputStream, req.ContentEncoding ?? Encoding.UTF8))
            {
                return reader.ReadToEnd();
            }
        }

        private static void WriteJson(HttpListenerResponse res, int statusCode, string json)
        {
            try
            {
                byte[] bytes = Encoding.UTF8.GetBytes(json);
                res.StatusCode = statusCode;
                res.ContentType = "application/json; charset=utf-8";
                res.ContentLength64 = bytes.Length;
                res.OutputStream.Write(bytes, 0, bytes.Length);
                res.Close();
            }
            catch { }
        }

        /// <summary>
        /// CLI client helper: sends an XML file or inline XML to a running Uvel Daemon,
        /// or returns false if no daemon is listening so the CLI can auto-start or run directly.
        /// </summary>
        public static bool TrySendSpawnRequest(int port, string xmlPath, string appId, out string responseJson)
        {
            responseJson = "";
            try
            {
                string fullPath = Path.GetFullPath(xmlPath);
                string xml = File.ReadAllText(fullPath, Encoding.UTF8);
                string url = "http://127.0.0.1:" + port + "/spawn?path=" + Uri.EscapeDataString(fullPath);
                if (!string.IsNullOrEmpty(appId))
                    url += "&id=" + Uri.EscapeDataString(appId);

                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "POST";
                req.ContentType = "application/xml; charset=utf-8";
                req.Timeout = 2500;
                byte[] payload = Encoding.UTF8.GetBytes(xml);
                req.ContentLength = payload.Length;
                using (Stream s = req.GetRequestStream())
                {
                    s.Write(payload, 0, payload.Length);
                }
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    responseJson = sr.ReadToEnd();
                    return resp.StatusCode == HttpStatusCode.OK;
                }
            }
            catch
            {
                return false;
            }
        }
    }
}
