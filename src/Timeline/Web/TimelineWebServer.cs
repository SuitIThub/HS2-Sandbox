using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using UnityEngine;

namespace HS2SandboxPlugin
{
    internal sealed class TimelineWebServer : IDisposable
    {
        public static TimelineWebServer? Instance { get; private set; }
        public static bool IsMainThread => Thread.CurrentThread.ManagedThreadId == _mainThreadId;
        private static int _mainThreadId;

        private HttpListener? _listener;
        private TimelineWebTlsListener? _tlsListener;
        private TimelineWebProxyLauncher? _proxyLauncher;
        private Thread? _thread;
        private volatile bool _running;
        private TimelineWebConfig _config = new();
        private readonly List<SseClient> _sseClients = new();
        private readonly object _sseLock = new();
        private readonly SemaphoreSlim _requestSlots = new(12, 12);

        public bool IsRunning => _running;
        public TimelineWebConfig Config => _config;
        public string? LastError { get; private set; }

        public static void MarkMainThread() => _mainThreadId = Thread.CurrentThread.ManagedThreadId;

        public static void BroadcastEvent(string eventName, string jsonData)
        {
            Instance?.PushSse(eventName, jsonData);
        }

        public void Start(TimelineWebConfig? config = null)
        {
            if (_running) return;
            _config = config ?? TimelineWebConfig.Load();
            if (_config.EnsureTokenGenerated())
            {
                SandboxServices.Log.LogInfo(
                    "Timeline Web UI: generated access token (saved to timeline_web.json). " +
                    "Use the Open button or copy the URL from the log.");
                SandboxServices.Log.LogInfo($"Timeline Web UI token: {_config.Token}");
            }
            MarkMainThread();
            // When the external reverse proxy (Caddy) is autostarted, it owns TLS termination and the
            // tunnel port. Running the in-process TLS listener too would (a) fight Caddy for the same
            // port (Caddy's https_port defaults to 5443, same as our tunnel port default) so Caddy fails
            // to bind and exits, and (b) risk the unreliable Mono SslStream path hanging Studio when
            // playit forwards TLS bytes. So the proxy takes over and we only serve plain HTTP upstream.
            bool proxyFronts = _config.Proxy.Enabled;
            try
            {
                if (_config.Tls.Enabled && !proxyFronts)
                {
                    X509Certificate2? cert = null;
                    if (!_config.Tls.PlainHttpOnly)
                    {
                        cert = TimelineWebTlsCertificate.LoadOrCreate(_config.Tls, out bool created);
                        if (created)
                        {
                            SandboxServices.Log.LogInfo(
                                "Timeline Web TLS: created self-signed certificate at BepInEx/config/com.hs2.sandbox/timeline_web_tls.pfx");
                        }
                    }
                    _tlsListener = new TimelineWebTlsListener(
                        this, cert, _config.Tls.Bind, _config.Tls.Port, _config.Tls.PlainHttpOnly, _requestSlots);
                    _tlsListener.Start();
                }
                else if (_config.Tls.Enabled && proxyFronts)
                {
                    SandboxServices.Log.LogInfo(
                        "Timeline Web: proxy autostart is on — the external proxy handles TLS/tunnel, so the " +
                        "in-process tunnel port is not started (avoids a port clash with Caddy on the same port).");
                }

                // The external proxy needs the plain-HTTP upstream, so keep HTTP on when the proxy fronts,
                // even if "Tunnel only (disable HTTP)" was set for the in-process listener.
                if (proxyFronts || !_config.Tls.Enabled || !_config.Tls.HttpDisabled)
                {
                    _listener = new HttpListener();
                    if (!TryStartListener(_listener, _config, out string? startHint))
                        throw new InvalidOperationException(startHint ?? "HttpListener.Start failed");
                    _thread = new Thread(ListenLoop) { IsBackground = true, Name = "TimelineWebServer" };
                    _thread.Start();
                }

                _running = true;
                LastError = null;
                Instance = this;
                SandboxServices.Log.LogInfo($"Timeline Web UI listening on {GetPublicUrl()}");

                if (_config.Proxy.Enabled)
                {
                    _proxyLauncher = new TimelineWebProxyLauncher();
                    _proxyLauncher.Start(_config.Proxy);
                }
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                SandboxServices.Log.LogError($"Timeline Web UI start failed: {ex.Message}");
                if (ex is HttpListenerException)
                {
                    SandboxServices.Log.LogError(
                        "Timeline Web UI: if access was denied, run as admin once: " +
                        $"netsh http add urlacl url=http://+:{_config.Port}/ user=Everyone");
                }
                Stop();
            }
        }

        private static bool TryStartListener(HttpListener listener, TimelineWebConfig config, out string? hint)
        {
            hint = null;
            int port = config.Port;
            string host = NormalizeBindHost(config.Bind);

            var attempts = new List<(string label, int mode)>();
            if (host != "+")
            {
                attempts.Add((host, -1));
            }
            else
            {
                attempts.Add(("all interfaces", 0));
                attempts.Add(("local IPs only", 1));
                attempts.Add(("loopback only", 2));
            }

            foreach (var (label, mode) in attempts)
            {
                listener.Prefixes.Clear();
                if (host != "+")
                {
                    listener.Prefixes.Add($"http://{host}:{port}/");
                }
                else if (mode == 2)
                {
                    listener.Prefixes.Add($"http://127.0.0.1:{port}/");
                }
                else
                {
                    AddWildcardPrefixes(listener, port, includeWildcard: mode == 0);
                }

                try
                {
                    listener.Start();
                    if (label == "loopback only")
                    {
                        SandboxServices.Log.LogWarning(
                            "Timeline Web UI: listening on 127.0.0.1 only — use Open on this PC or fix URL ACL for LAN access.");
                    }
                    else if (label == "local IPs only")
                    {
                        SandboxServices.Log.LogInfo("Timeline Web UI: bound to local interface IPs (no + wildcard).");
                    }
                    return true;
                }
                catch (HttpListenerException ex)
                {
                    hint = ex.Message;
                }
            }

            hint = (hint ?? "HttpListener.Start failed") +
                   $". Try (admin): netsh http add urlacl url=http://+:{port}/ user=Everyone";
            return false;
        }

        private static void AddWildcardPrefixes(HttpListener listener, int port, bool includeWildcard)
        {
            var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void TryAdd(string h)
            {
                if (string.IsNullOrEmpty(h) || !added.Add(h)) return;
                listener.Prefixes.Add($"http://{h}:{port}/");
            }

            if (includeWildcard) TryAdd("+");
            TryAdd("127.0.0.1");
            TryAdd("localhost");
            foreach (string ip in GetAllLocalIPv4())
                TryAdd(ip);

            if (!includeWildcard && added.Count == 0)
                TryAdd("127.0.0.1");
        }

        private static string NormalizeBindHost(string bind)
        {
            if (string.IsNullOrWhiteSpace(bind)) return "+";
            bind = bind.Trim();
            if (bind == "0.0.0.0" || bind == "*" || bind.Equals("any", StringComparison.OrdinalIgnoreCase))
                return "+";
            return bind;
        }

        private static IEnumerable<string> GetAllLocalIPv4()
        {
            var ips = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var addr in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (addr.Address.AddressFamily == AddressFamily.InterNetwork)
                            ips.Add(addr.Address.ToString());
                    }
                }
            }
            catch { }
            return ips;
        }

        public void Stop()
        {
            _running = false;
            _proxyLauncher?.Stop();
            _proxyLauncher = null;
            try { _listener?.Stop(); } catch { }
            _listener = null;
            _tlsListener?.Stop();
            _tlsListener = null;
            lock (_sseLock) _sseClients.Clear();
            if (Instance == this) Instance = null;
        }

        public void Dispose() => Stop();

        public string GetLanUrl()
        {
            string ip = GetLocalIPv4() ?? "127.0.0.1";
            return $"http://{ip}:{_config.Port}/";
        }

        public string GetTlsUrl()
        {
            string host = !string.IsNullOrWhiteSpace(_config.Tls.PublicHost)
                ? _config.Tls.PublicHost.Trim()
                : NormalizeTlsDisplayHost(_config.Tls.Bind);
            return $"https://{host}:{_config.Tls.Port}/";
        }

        private static string NormalizeTlsDisplayHost(string bind)
        {
            if (string.IsNullOrWhiteSpace(bind) || bind == "+" || bind == "*" || bind == "0.0.0.0")
                return "127.0.0.1";
            if (string.Equals(bind, "localhost", StringComparison.OrdinalIgnoreCase))
                return "localhost";
            return bind.Trim();
        }

        /// <summary>LAN URL including <c>?token=</c> when auth is required.</summary>
        public string GetPublicUrl()
        {
            string url = _config.Tls.Enabled ? GetTlsUrl() : GetLanUrl();
            if (!_config.RequiresAuth) return url;
            string sep = url.Contains("?") ? "&" : "?";
            return url + sep + "token=" + Uri.EscapeDataString(_config.Token);
        }

        private static string? GetLocalIPv4()
        {
            string? linkLocal = null;
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var addr in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (addr.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string ip = addr.Address.ToString();
                        if (ip.StartsWith("169.254.", StringComparison.Ordinal))
                        {
                            linkLocal ??= ip;
                            continue;
                        }
                        return ip;
                    }
                }
            }
            catch { }
            return linkLocal;
        }

        private void ListenLoop()
        {
            while (_running && _listener != null)
            {
                try
                {
                    var ctx = _listener.GetContext();
                    if (!_requestSlots.Wait(0))
                    {
                        try
                        {
                            var busy = TimelineWebHttpContext.FromHttpListener(ctx);
                            busy.WriteText(503, "Server busy");
                        }
                        catch { }
                        continue;
                    }
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        try { HandleRequest(TimelineWebHttpContext.FromHttpListener(ctx)); }
                        finally { _requestSlots.Release(); }
                    });
                }
                catch (HttpListenerException) { break; }
                catch (ObjectDisposedException) { break; }
                catch (Exception ex)
                {
                    if (_running) SandboxServices.Log.LogWarning($"TimelineWebServer: {ex.Message}");
                }
            }
        }

        internal void HandleRequest(TimelineWebHttpContext ctx)
        {
            try
            {
                if (!TimelineWebAuth.IsAuthorized(ctx, _config))
                {
                    ctx.WriteText(401, "Unauthorized");
                    return;
                }

                string path = ctx.Path;
                string method = ctx.Method;

                if (path == "/" || path == "/index.html")
                {
                    ServeEmbedded(ctx, "index.html", "text/html; charset=utf-8");
                    return;
                }
                if (path == "/app.css")
                {
                    ServeEmbedded(ctx, "app.css", "text/css; charset=utf-8");
                    return;
                }
                if (path == "/app.js")
                {
                    ServeEmbedded(ctx, "app.js", "application/javascript; charset=utf-8");
                    return;
                }
                if (path == "/sw.js")
                {
                    ServeEmbedded(ctx, "sw.js", "application/javascript; charset=utf-8");
                    return;
                }
                if (path == "/manifest.webmanifest")
                {
                    ServeEmbedded(ctx, "manifest.webmanifest", "application/manifest+json; charset=utf-8");
                    return;
                }
                if (path == "/icon-192.png")
                {
                    ServeEmbedded(ctx, "icon-192.png", "image/png");
                    return;
                }
                if (path == "/icon-512.png")
                {
                    ServeEmbedded(ctx, "icon-512.png", "image/png");
                    return;
                }
                if (path == "/favicon.ico")
                {
                    ServeEmbedded(ctx, "icon-192.png", "image/png");
                    return;
                }

                if (path == "/api/status" && method == "GET")
                {
                    ctx.WriteJson(ActionTimeline.WebGetStatusJson(this));
                    return;
                }
                if (path == "/api/dashboard" && method == "GET")
                {
                    ctx.WriteJson(TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebGetDashboardJson()));
                    return;
                }
                if (path == "/api/events" && method == "GET")
                {
                    HandleSse(ctx);
                    return;
                }
                if (path == "/api/studio/mjpeg" && method == "GET")
                {
                    HandleMjpeg(ctx);
                    return;
                }
                if (path == "/api/studio/snapshot.jpg" && method == "GET")
                {
                    if (StudioCaptureGuard.IsTimelineScreenshotActive)
                    {
                        ctx.WriteText(503, "Timeline screenshot in progress");
                        return;
                    }
                    TimelineMainThreadQueue.RunSync(() => StudioLiveCapture.CaptureSnapshot(_config));
                    byte[]? snap = StudioLiveCapture.GetLastSnapshot();
                    if (snap == null) { ctx.WriteText(503, "Capture failed"); return; }
                    ctx.WriteBytes(200, snap, "image/jpeg");
                    return;
                }
                if (path == "/api/studio/screenshot-latest" && method == "GET")
                {
                    if (!StudioLiveCapture.TryReadScreenshotLatest(out byte[] bytes, out string ct))
                    {
                        ctx.WriteText(404, "No screenshot yet");
                        return;
                    }
                    ctx.WriteBytes(200, bytes, ct);
                    return;
                }
                if (path == "/api/studio/status" && method == "GET")
                {
                    ctx.WriteJson(StudioLiveCapture.BuildStatusJson(_config));
                    return;
                }
                if (path == "/api/studio/settings" && method == "PUT")
                {
                    string body = ctx.ReadBody();
                    TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebApplyStudioSettings(body, _config));
                    _config.Save();
                    ctx.WriteJson(StudioLiveCapture.BuildStatusJson(_config));
                    return;
                }
                if (path == "/api/timeline" && method == "GET")
                {
                    ctx.WriteJson(TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebGetTimelineJson()));
                    return;
                }
                if (path == "/api/timeline/run" && method == "GET")
                {
                    ctx.WriteJson(TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebGetRunStateJson()));
                    return;
                }
                if (path == "/api/timeline/run" && method == "POST")
                {
                    string body = ctx.ReadBody();
                    TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebPostRun(body));
                    ctx.WriteJson(TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebGetRunStateJson()));
                    BroadcastEvent("runState", TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebGetRunStateJson()));
                    return;
                }
                if (path == "/api/timeline/pending" && method == "POST")
                {
                    string body = ctx.ReadBody();
                    TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebPostPending(body));
                    ctx.WriteJson(TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebGetRunStateJson()));
                    BroadcastEvent("runState", TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebGetRunStateJson()));
                    return;
                }
                if (path == "/api/timeline/view" && method == "POST")
                {
                    string body = ctx.ReadBody();
                    TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebPostView(body));
                    ctx.WriteJson(TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebGetTimelineJson()));
                    BroadcastEvent("timelineChanged", TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebGetTimelineJson()));
                    return;
                }
                if (path.StartsWith("/api/timeline/commands", StringComparison.Ordinal))
                {
                    HandleTimelineCommands(ctx, path, method);
                    return;
                }
                if (path == "/api/variables" && method == "GET")
                {
                    ctx.WriteJson(TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebGetVariablesJson()));
                    return;
                }
                if (path == "/api/variables" && method == "PUT")
                {
                    string body = ctx.ReadBody();
                    TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebPutVariables(body));
                    ctx.WriteJson(TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebGetVariablesJson()));
                    BroadcastEvent("variablesChanged", TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebGetVariablesJson()));
                    return;
                }
                if (path == "/api/globals" && method == "GET")
                {
                    ctx.WriteJson(TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebGetGlobalsJson()));
                    return;
                }
                if (path == "/api/globals" && method == "PUT")
                {
                    string body = ctx.ReadBody();
                    TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebPutGlobals(body));
                    ctx.WriteJson(TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebGetGlobalsJson()));
                    BroadcastEvent("variablesChanged", TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebGetGlobalsJson()));
                    return;
                }
                if (path == "/api/log" && method == "GET")
                {
                    HandleLog(ctx);
                    return;
                }
                if (path == "/api/meta/categories" && method == "GET")
                {
                    ctx.WriteJson(ActionTimeline.WebGetCategoriesJson());
                    return;
                }
                if (path.StartsWith("/api/meta/command-schema/", StringComparison.Ordinal) && method == "GET")
                {
                    string typeId = Uri.UnescapeDataString(path.Substring("/api/meta/command-schema/".Length));
                    ctx.WriteJson(TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebGetCommandSchemaJson(typeId)));
                    return;
                }
                if (path == "/api/meta/options" && method == "GET")
                {
                    string source = ctx.QueryString["source"] ?? "";
                    ctx.WriteJson(TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebGetMetaOptionsJson(source)));
                    return;
                }

                ctx.WriteText(404, "Not found");
            }
            catch (Exception ex)
            {
                try { ctx.WriteText(500, ex.Message); } catch { }
            }
        }

        private void HandleTimelineCommands(TimelineWebHttpContext ctx, string path, string method)
        {
            if (path == "/api/timeline/commands" && method == "POST")
            {
                string body = ctx.ReadBody();
                TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebAddCommand(body));
                string json = TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebGetTimelineJson());
                ctx.WriteJson(json);
                BroadcastEvent("timelineChanged", json);
                return;
            }

            string rest = path.Substring("/api/timeline/commands/".Length);
            int slash = rest.IndexOf('/');
            string indexStr = slash >= 0 ? rest.Substring(0, slash) : rest;
            if (!int.TryParse(indexStr, out int index))
            {
                ctx.WriteText(400, "Bad index");
                return;
            }

            if (slash >= 0 && rest.EndsWith("/fields", StringComparison.Ordinal) && method == "PATCH")
            {
                string body = ctx.ReadBody();
                TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebPatchCommandField(index, body));
                string json = TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebGetTimelineJson());
                ctx.WriteJson(json);
                BroadcastEvent("timelineChanged", json);
                return;
            }

            if (method == "PATCH")
            {
                string body = ctx.ReadBody();
                TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebPatchCommand(index, body));
                string json = TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebGetTimelineJson());
                ctx.WriteJson(json);
                BroadcastEvent("timelineChanged", json);
                return;
            }
            if (method == "DELETE")
            {
                TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebDeleteCommand(index));
                string json = TimelineMainThreadQueue.RunSync(() => ActionTimeline.WebGetTimelineJson());
                ctx.WriteJson(json);
                BroadcastEvent("timelineChanged", json);
                return;
            }
            ctx.WriteText(405, "Method not allowed");
        }

        private void HandleMjpeg(TimelineWebHttpContext ctx)
        {
            var stream = ctx.OpenChunkedResponse(200, "multipart/x-mixed-replace; boundary=frame");
            var boundary = Encoding.ASCII.GetBytes("\r\n--frame\r\nContent-Type: image/jpeg\r\n\r\n");
            var end = Encoding.ASCII.GetBytes("\r\n");
            var preset = _config.GetActivePreset();
            int frameDelayMs = Math.Max(50, 1000 / Math.Max(1, preset.Fps));
            StudioLiveCapture.OnMjpegStreamOpened();

            try
            {
                int lastVersion = 0;
                while (_running && ctx.IsClientConnected)
                {
                    if (!StudioLiveCapture.ShouldCaptureLive || StudioCaptureGuard.IsTimelineScreenshotActive)
                    {
                        Thread.Sleep(50);
                        continue;
                    }

                    int waitUntil = Environment.TickCount + frameDelayMs + 250;
                    bool gotFrame = false;
                    while (_running && ctx.IsClientConnected && Environment.TickCount < waitUntil)
                    {
                        if (StudioLiveCapture.TryCopyLiveJpeg(lastVersion, out byte[] jpeg, out int version))
                        {
                            lastVersion = version;
                            stream.Write(boundary, 0, boundary.Length);
                            stream.Write(jpeg, 0, jpeg.Length);
                            stream.Write(end, 0, end.Length);
                            stream.Flush();
                            gotFrame = true;
                            break;
                        }
                        Thread.Sleep(Math.Max(10, frameDelayMs / 4));
                    }

                    if (!gotFrame)
                        Thread.Sleep(frameDelayMs);
                }
            }
            catch { }
            finally
            {
                StudioLiveCapture.OnMjpegStreamClosed();
                ctx.CloseResponse();
            }
        }

        private void HandleSse(TimelineWebHttpContext ctx)
        {
            var stream = ctx.OpenChunkedResponse(200, "text/event-stream", h => h.Add("Cache-Control", "no-cache"));
            var client = new SseClient(stream);
            lock (_sseLock) _sseClients.Add(client);
            try
            {
                client.WriteComment("connected");
                while (_running && client.IsConnected && ctx.IsClientConnected)
                {
                    Thread.Sleep(500);
                    client.WriteComment("ping");
                }
            }
            catch { }
            finally
            {
                lock (_sseLock) _sseClients.Remove(client);
                ctx.CloseResponse();
            }
        }

        private void PushSse(string eventName, string data)
        {
            lock (_sseLock)
            {
                for (int i = _sseClients.Count - 1; i >= 0; i--)
                {
                    try { _sseClients[i].WriteEvent(eventName, data); }
                    catch { _sseClients.RemoveAt(i); }
                }
            }
        }

        private sealed class SseClient
        {
            private readonly Stream _stream;
            public bool IsConnected { get; private set; } = true;

            public SseClient(Stream stream) => _stream = stream;

            public void WriteEvent(string eventName, string data)
            {
                if (!IsConnected) return;
                var sb = new StringBuilder();
                sb.Append("event: ").Append(eventName).Append('\n');
                sb.Append("data: ").Append(data).Append("\n\n");
                byte[] bytes = Encoding.UTF8.GetBytes(sb.ToString());
                _stream.Write(bytes, 0, bytes.Length);
                _stream.Flush();
            }

            public void WriteComment(string text)
            {
                if (!IsConnected) return;
                byte[] bytes = Encoding.UTF8.GetBytes(": " + text + "\n\n");
                _stream.Write(bytes, 0, bytes.Length);
                _stream.Flush();
            }
        }

        private static void ServeEmbedded(TimelineWebHttpContext ctx, string fileName, string contentType)
        {
            byte[]? bytes = LoadEmbedded(fileName);
            if (bytes == null) { ctx.WriteText(404, "Missing " + fileName); return; }
            ctx.WriteBytes(200, bytes, contentType);
        }

        private static byte[]? LoadEmbedded(string fileName)
        {
            var asm = Assembly.GetExecutingAssembly();
            string name = $"HS2Sandbox.Timeline.timeline-web.{fileName}";
            using var stream = asm.GetManifestResourceStream(name);
            if (stream == null) return null;
            var buf = new byte[stream.Length];
            int read = 0;
            while (read < buf.Length)
                read += stream.Read(buf, read, buf.Length - read);
            return buf;
        }

        private static void HandleLog(TimelineWebHttpContext ctx)
        {
            long offset = 0;
            string? offStr = ctx.QueryString["offset"];
            if (!string.IsNullOrEmpty(offStr) && long.TryParse(offStr, System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out long o) && o >= 0)
                offset = o;

            var snap = BepInExLogReader.Read(offset, allowTruncate: offset == 0);
            string bodyText = snap.Text ?? "";
            if (snap.FileMissing)
                bodyText = snap.Error ?? "Log file not found";

            byte[] bytes = Encoding.UTF8.GetBytes(bodyText);
            ctx.WriteBytesWithHeaders(200, bytes, "text/plain; charset=utf-8", h =>
            {
                h.Add("X-Log-Path", BepInExLogReader.LogFilePath);
                h.Add("X-Log-Offset", snap.TotalBytes.ToString(System.Globalization.CultureInfo.InvariantCulture));
                h.Add("X-Log-Start", snap.StartOffset.ToString(System.Globalization.CultureInfo.InvariantCulture));
                if (snap.Truncated) h.Add("X-Log-Truncated", "true");
                if (snap.FileMissing) h.Add("X-Log-Missing", "true");
                if (!string.IsNullOrEmpty(snap.Error)) h.Add("X-Log-Error", snap.Error);
            });
        }

        public void TickBroadcast()
        {
            if (!_running || ActionTimeline.ActiveInstance == null) return;
            if (StudioCaptureGuard.IsTimelineScreenshotActive) return;
            string dash = ActionTimeline.WebGetDashboardJson();
            PushSse("display", dash);
            string run = ActionTimeline.WebGetRunStateJson();
            PushSse("runState", run);
        }
    }
}
