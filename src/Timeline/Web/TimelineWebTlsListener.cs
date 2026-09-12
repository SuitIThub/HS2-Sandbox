using System;
using System.Collections.Specialized;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;

namespace HS2SandboxPlugin
{
  /// <summary>
  /// Extra listen port for reverse proxies / playit.gg. Default is plain HTTP only (Unity cannot run a reliable TLS server).
  /// </summary>
  internal sealed class TimelineWebTlsListener : IDisposable
  {
    private const byte TlsHandshakeRecord = 0x16;

    private readonly TimelineWebServer _server;
    private readonly X509Certificate2? _certificate;
    private readonly string _bind;
    private readonly int _port;
    private readonly bool _plainHttpOnly;
    private readonly SemaphoreSlim _requestSlots;
    private readonly string _logLabel;
    private TcpListener? _listener;
    private Thread? _thread;
    private volatile bool _running;
    private int _tlsPassthroughWarnings;

    public TimelineWebTlsListener(
      TimelineWebServer server,
      X509Certificate2? certificate,
      string bind,
      int port,
      bool plainHttpOnly,
      SemaphoreSlim requestSlots,
      string logLabel = "tunnel")
    {
      _server = server;
      _certificate = certificate;
      _bind = bind;
      _port = port;
      _plainHttpOnly = plainHttpOnly;
      _requestSlots = requestSlots;
      _logLabel = string.IsNullOrEmpty(logLabel) ? "tunnel" : logLabel;
    }

    public void Start()
    {
      IPAddress ip = ResolveBindAddress(_bind);
      try
      {
        _listener = CreateReusableListener(ip, _port);
      }
      catch (SocketException) when (ip.Equals(IPAddress.Any))
      {
        SandboxServices.Log.LogWarning(
          $"Timeline Web UI {_logLabel}: could not bind 0.0.0.0:{_port}, falling back to 127.0.0.1.");
        ip = IPAddress.Loopback;
        _listener = CreateReusableListener(ip, _port);
      }
      _running = true;
      _thread = new Thread(AcceptLoop) { IsBackground = true, Name = "TimelineWeb-" + _logLabel };
      _thread.Start();
      if (_logLabel == "HTTP")
      {
        SandboxServices.Log.LogInfo($"Timeline Web UI HTTP listening on http://{ip}:{_port}/");
      }
      else if (_plainHttpOnly)
      {
        SandboxServices.Log.LogInfo(
          $"Timeline Web UI tunnel listening on http://{ip}:{_port}/ (plain HTTP for playit.gg).");
      }
      else
      {
        SandboxServices.Log.LogInfo(
          $"Timeline Web UI tunnel listening on {ip}:{_port} (HTTPS + HTTP auto-detect; Unity TLS may be unreliable).");
      }
    }

    /// <summary>
    /// Bind in user-mode Winsock (not HTTP.sys). ReuseAddress + non-exclusive so the port
    /// is reclaimable after StudioNeoV2 crashes instead of remaining a kernel ghost listen.
    /// </summary>
    internal static TcpListener CreateReusableListener(IPAddress ip, int port)
    {
      var listener = new TcpListener(ip, port);
      try { listener.ExclusiveAddressUse = false; } catch { }
      try
      {
        listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
      }
      catch { }
      try
      {
        listener.Server.LingerState = new LingerOption(true, 0);
      }
      catch { }
      listener.Start();
      return listener;
    }

    public void Stop()
    {
      _running = false;
      try { _listener?.Stop(); } catch { }
      _listener = null;
    }

    public void Dispose() => Stop();

    private void AcceptLoop()
    {
      while (_running && _listener != null)
      {
        try
        {
          TcpClient client = _listener.AcceptTcpClient();
          if (!_requestSlots.Wait(0))
          {
            using (client)
            {
              try
              {
                NetworkStream stream = client.GetStream();
                byte[] busy = Encoding.ASCII.GetBytes(
                    "HTTP/1.1 503 Service Unavailable\r\nConnection: close\r\nContent-Type: text/plain\r\nContent-Length: 11\r\n\r\nServer busy");
                stream.Write(busy, 0, busy.Length);
              }
              catch { }
            }
            continue;
          }
          ThreadPool.QueueUserWorkItem(_ =>
          {
            try { HandleClient(client); }
            finally { _requestSlots.Release(); }
          });
        }
        catch (SocketException) { break; }
        catch (ObjectDisposedException) { break; }
        catch (Exception ex)
        {
          if (_running) SandboxServices.Log.LogWarning($"Timeline Web {_logLabel}: {FormatException(ex)}");
        }
      }
    }

    private void HandleClient(TcpClient client)
    {
      using (client)
      {
        try
        {
          client.NoDelay = true;
          NetworkStream net = client.GetStream();
          net.ReadTimeout = 15000;

          int first = net.ReadByte();
          if (first < 0) return;

          if (_plainHttpOnly)
          {
            if (first == TlsHandshakeRecord)
            {
              if (Interlocked.Increment(ref _tlsPassthroughWarnings) <= 3)
              {
                SandboxServices.Log.LogWarning(
                    "Timeline Web " + _logLabel + ": received TLS bytes on plain-HTTP port. " +
                    "playit must forward decrypted HTTP to this port (not TLS passthrough). " +
                    "In playit, set the tunnel local target to HTTP on port " + _port + ".");
              }
              return;
            }
            using var plain = new PrefixedStream(net, (byte)first);
            HandlePlainHttpClient(plain);
            return;
          }

          using var prefixed = new PrefixedStream(net, (byte)first);
          if (first == TlsHandshakeRecord)
          {
            if (_certificate == null)
            {
              SandboxServices.Log.LogWarning("Timeline Web " + _logLabel + ": TLS connection but no certificate loaded.");
              return;
            }
            HandleTlsClient(prefixed);
          }
          else if (LooksLikeHttp(first))
          {
            HandlePlainHttpClient(prefixed);
          }
        }
        catch (IOException) { }
        catch (SocketException) { }
        catch (Exception ex)
        {
          SandboxServices.Log.LogWarning($"Timeline Web {_logLabel} client: {FormatException(ex)}");
        }
      }
    }

    private void HandleTlsClient(Stream prefixed)
    {
      using var ssl = new SslStream(prefixed, false);
      try
      {
        ssl.AuthenticateAsServer(_certificate!, false, SslProtocols.Tls12 | SslProtocols.Tls11, false);
      }
      catch (Exception ex)
      {
        SandboxServices.Log.LogWarning($"Timeline Web TLS handshake failed: {FormatException(ex)}");
        return;
      }

      HandlePlainHttpClient(ssl);
    }

    private void HandlePlainHttpClient(Stream stream)
    {
      if (!TryReadRequest(stream, out string method, out string path, out NameValueCollection query,
              out WebHeaderCollection headers, out byte[] body))
        return;

      var tlsResponse = new TlsHttpResponse(stream);
      var ctx = TimelineWebHttpContext.FromTls(path, method, query, headers, body, tlsResponse);
      _server.HandleRequest(ctx);
      tlsResponse.Close();
    }

    private static bool LooksLikeHttp(int firstByte)
    {
      char c = (char)firstByte;
      return c == 'G' || c == 'P' || c == 'H' || c == 'O' || c == 'D' || c == 'C' || c == 'T';
    }

    private static string FormatException(Exception ex)
    {
      if (ex is AggregateException agg)
      {
        if (agg.InnerExceptions.Count == 1)
          return FormatException(agg.InnerExceptions[0]);
        var sb = new StringBuilder(ex.Message);
        foreach (Exception inner in agg.InnerExceptions)
          sb.Append(" | ").Append(FormatException(inner));
        return sb.ToString();
      }
      if (ex.InnerException != null)
        return ex.Message + " → " + FormatException(ex.InnerException);
      return ex.Message;
    }

    private static bool TryReadRequest(
      Stream stream,
      out string method,
      out string path,
      out NameValueCollection query,
      out WebHeaderCollection headers,
      out byte[] body)
    {
      method = "GET";
      path = "/";
      query = new NameValueCollection();
      headers = new WebHeaderCollection();
      body = Array.Empty<byte>();

      string? requestLine = ReadAsciiLine(stream, 8192);
      if (string.IsNullOrEmpty(requestLine)) return false;

      string[] parts = requestLine.Split(' ');
      if (parts.Length < 2) return false;
      method = parts[0].ToUpperInvariant();
      ParsePathAndQuery(parts[1], out path, out query);

      while (true)
      {
        string? line = ReadAsciiLine(stream, 8192);
        if (line == null) return false;
        if (line.Length == 0) break;
        int colon = line.IndexOf(':');
        if (colon <= 0) continue;
        string name = line.Substring(0, colon).Trim();
        string value = line.Substring(colon + 1).Trim();
        headers[name] = value;
      }

      int contentLength = 0;
      string? len = headers["Content-Length"];
      if (!string.IsNullOrEmpty(len) && int.TryParse(len, out int parsed) && parsed > 0)
        contentLength = Math.Min(parsed, 4 * 1024 * 1024);

      if (contentLength > 0)
      {
        body = new byte[contentLength];
        int read = 0;
        while (read < contentLength)
        {
          int n = stream.Read(body, read, contentLength - read);
          if (n <= 0) break;
          read += n;
        }
        if (read < contentLength)
          Array.Resize(ref body, read);
      }

      return true;
    }

    private static void ParsePathAndQuery(string target, out string path, out NameValueCollection query)
    {
      query = new NameValueCollection();
      path = "/";
      if (string.IsNullOrEmpty(target)) return;
      int q = target.IndexOf('?');
      string rawPath = q >= 0 ? target.Substring(0, q) : target;
      path = string.IsNullOrEmpty(rawPath) ? "/" : rawPath;
      if (q < 0 || q >= target.Length - 1) return;
      string qs = target.Substring(q + 1);
      foreach (string pair in qs.Split('&'))
      {
        if (pair.Length == 0) continue;
        int eq = pair.IndexOf('=');
        if (eq < 0)
          query[Uri.UnescapeDataString(pair)] = "";
        else
        {
          query[Uri.UnescapeDataString(pair.Substring(0, eq))] =
            Uri.UnescapeDataString(pair.Substring(eq + 1));
        }
      }
    }

    private static string? ReadAsciiLine(Stream stream, int maxLen)
    {
      var sb = new StringBuilder();
      while (sb.Length < maxLen)
      {
        int b = stream.ReadByte();
        if (b < 0) return sb.Length > 0 ? sb.ToString() : null;
        if (b == '\n')
        {
          if (sb.Length > 0 && sb[sb.Length - 1] == '\r')
            sb.Length--;
          return sb.ToString();
        }
        sb.Append((char)b);
      }
      return sb.ToString();
    }

    private static IPAddress ResolveBindAddress(string bind)
    {
      if (string.IsNullOrWhiteSpace(bind) || bind == "+" || bind == "*" || bind == "0.0.0.0")
        return IPAddress.Any;
      if (string.Equals(bind, "localhost", StringComparison.OrdinalIgnoreCase))
        return IPAddress.Loopback;
      if (IPAddress.TryParse(bind.Trim(), out IPAddress? ip))
        return ip;
      return IPAddress.Loopback;
    }

    private sealed class PrefixedStream : Stream
    {
      private readonly Stream _inner;
      private readonly byte _first;
      private bool _firstConsumed;

      public PrefixedStream(Stream inner, byte first)
      {
        _inner = inner;
        _first = first;
      }

      public override int Read(byte[] buffer, int offset, int count)
      {
        if (!_firstConsumed)
        {
          _firstConsumed = true;
          buffer[offset] = _first;
          return 1;
        }
        return _inner.Read(buffer, offset, count);
      }

      public override void Flush() => _inner.Flush();
      public override bool CanRead => _inner.CanRead;
      public override bool CanSeek => false;
      public override bool CanWrite => _inner.CanWrite;
      public override long Length => throw new NotSupportedException();
      public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
      public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
      public override void SetLength(long value) => throw new NotSupportedException();
      public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);
    }
  }
}
