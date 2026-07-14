using System;
using System.Collections.Specialized;
using System.IO;
using System.Net;
using System.Text;

namespace HS2SandboxPlugin
{
  internal sealed class TimelineWebHttpContext
  {
    private readonly HttpListenerContext? _listenerCtx;
    private readonly TlsHttpResponse? _tlsResponse;

    public string Path { get; }
    public string Method { get; }
    public NameValueCollection QueryString { get; }
    public NameValueCollection RequestHeaders { get; }
    public Stream RequestBody { get; }
    public bool IsClientConnected { get; private set; } = true;

    private TimelineWebHttpContext(
      string path,
      string method,
      NameValueCollection query,
      NameValueCollection headers,
      Stream body,
      HttpListenerContext? listenerCtx,
      TlsHttpResponse? tlsResponse)
    {
      Path = path;
      Method = method;
      QueryString = query;
      RequestHeaders = headers;
      RequestBody = body;
      _listenerCtx = listenerCtx;
      _tlsResponse = tlsResponse;
    }

    public static TimelineWebHttpContext FromHttpListener(HttpListenerContext ctx)
    {
      var req = ctx.Request;
      return new TimelineWebHttpContext(
        req.Url?.AbsolutePath ?? "/",
        req.HttpMethod ?? "GET",
        req.QueryString ?? new NameValueCollection(),
        req.Headers,
        req.InputStream,
        ctx,
        null);
    }

    internal static TimelineWebHttpContext FromTls(
      string path,
      string method,
      NameValueCollection query,
      WebHeaderCollection headers,
      byte[] body,
      TlsHttpResponse tlsResponse)
    {
      var headerCollection = new NameValueCollection(headers);
      return new TimelineWebHttpContext(
        path,
        method,
        query,
        headerCollection,
        new MemoryStream(body ?? Array.Empty<byte>()),
        null,
        tlsResponse);
    }

    public string ReadBody()
    {
      using var reader = new StreamReader(RequestBody, Encoding.UTF8);
      return reader.ReadToEnd();
    }

    public void WriteJson(string json)
    {
      byte[] bytes = Encoding.UTF8.GetBytes(json);
      WriteBytes(200, bytes, "application/json; charset=utf-8");
    }

    public void WriteText(int code, string text)
    {
      byte[] bytes = Encoding.UTF8.GetBytes(text);
      WriteBytes(code, bytes, "text/plain; charset=utf-8");
    }

    public void WriteBytes(int code, byte[] bytes, string contentType)
    {
      if (_listenerCtx != null)
      {
        var res = _listenerCtx.Response;
        res.StatusCode = code;
        res.ContentType = contentType;
        res.ContentLength64 = bytes.Length;
        res.OutputStream.Write(bytes, 0, bytes.Length);
        res.Close();
        return;
      }

      _tlsResponse!.WriteResponse(code, contentType, bytes, chunked: false);
      IsClientConnected = false;
    }

    public void WriteBytesWithHeaders(int code, byte[] bytes, string contentType, Action<WebHeaderCollection> addHeaders)
    {
      if (_listenerCtx != null)
      {
        var res = _listenerCtx.Response;
        res.StatusCode = code;
        res.ContentType = contentType;
        addHeaders(res.Headers);
        res.ContentLength64 = bytes.Length;
        res.OutputStream.Write(bytes, 0, bytes.Length);
        res.Close();
        return;
      }

      _tlsResponse!.WriteResponse(code, contentType, bytes, chunked: false, addHeaders);
      IsClientConnected = false;
    }

    public Stream OpenChunkedResponse(int code, string contentType, Action<WebHeaderCollection>? addHeaders = null)
    {
      if (_listenerCtx != null)
      {
        var res = _listenerCtx.Response;
        res.StatusCode = code;
        res.ContentType = contentType;
        addHeaders?.Invoke(res.Headers);
        res.SendChunked = true;
        return res.OutputStream;
      }

      return _tlsResponse!.OpenChunkedResponse(code, contentType, addHeaders);
    }

    public HttpListenerResponse? ListenerResponse => _listenerCtx?.Response;

    public void CloseResponse()
    {
      IsClientConnected = false;
      try
      {
        if (_listenerCtx != null)
          _listenerCtx.Response.Close();
        else
          _tlsResponse?.Close();
      }
      catch { }
    }
  }

  internal sealed class TlsHttpResponse
  {
    private readonly Stream _stream;
    private Stream? _chunkedBody;
    private bool _closed;

    public TlsHttpResponse(Stream stream) => _stream = stream;

    public void WriteResponse(int code, string contentType, byte[] body, bool chunked, Action<WebHeaderCollection>? addHeaders = null)
    {
      if (_closed) return;
      var headers = new WebHeaderCollection();
      addHeaders?.Invoke(headers);
      WriteStatusLine(code);
      WriteHeader("Content-Type", contentType);
      foreach (string key in headers.AllKeys)
      {
        if (key == null) continue;
        WriteHeader(key, headers[key] ?? "");
      }
      if (chunked)
        WriteRaw("Transfer-Encoding: chunked\r\n");
      else
        WriteRaw("Content-Length: " + body.Length + "\r\n");
      WriteRaw("Connection: close\r\n\r\n");
      if (chunked)
        WriteChunk(body);
      else
        _stream.Write(body, 0, body.Length);
      _stream.Flush();
      _closed = true;
    }

    public Stream OpenChunkedResponse(int code, string contentType, Action<WebHeaderCollection>? addHeaders)
    {
      if (_closed) throw new InvalidOperationException("TLS response already closed");
      var headers = new WebHeaderCollection();
      addHeaders?.Invoke(headers);
      WriteStatusLine(code);
      WriteHeader("Content-Type", contentType);
      foreach (string key in headers.AllKeys)
      {
        if (key == null) continue;
        WriteHeader(key, headers[key] ?? "");
      }
      WriteRaw("Transfer-Encoding: chunked\r\nConnection: close\r\n\r\n");
      _stream.Flush();
      _chunkedBody = new TlsChunkedWriteStream(_stream);
      return _chunkedBody;
    }

    public void Close()
    {
      if (_closed) return;
      try
      {
        if (_chunkedBody is TlsChunkedWriteStream chunked && !chunked.Terminated)
          chunked.WriteTerminator();
      }
      catch { }
      _closed = true;
      try { _stream.Flush(); } catch { }
    }

    private void WriteStatusLine(int code)
    {
      string text = code switch
      {
        200 => "OK",
        401 => "Unauthorized",
        404 => "Not Found",
        405 => "Method Not Allowed",
        500 => "Internal Server Error",
        503 => "Service Unavailable",
        _ => "OK"
      };
      WriteRaw("HTTP/1.1 " + code + " " + text + "\r\n");
    }

    private void WriteHeader(string name, string value) => WriteRaw(name + ": " + value + "\r\n");

    private void WriteRaw(string s) => _stream.Write(Encoding.ASCII.GetBytes(s), 0, s.Length);

    private void WriteChunk(byte[] data)
    {
      string header = data.Length.ToString("X") + "\r\n";
      byte[] hb = Encoding.ASCII.GetBytes(header);
      _stream.Write(hb, 0, hb.Length);
      _stream.Write(data, 0, data.Length);
      _stream.Write(Encoding.ASCII.GetBytes("\r\n"), 0, 2);
    }

    private sealed class TlsChunkedWriteStream : Stream
    {
      private readonly Stream _inner;
      public bool Terminated { get; private set; }

      public TlsChunkedWriteStream(Stream inner) => _inner = inner;

      public override void Write(byte[] buffer, int offset, int count)
      {
        if (Terminated) return;
        if (count <= 0) return;
        string header = count.ToString("X") + "\r\n";
        byte[] hb = Encoding.ASCII.GetBytes(header);
        _inner.Write(hb, 0, hb.Length);
        _inner.Write(buffer, offset, count);
        _inner.Write(Encoding.ASCII.GetBytes("\r\n"), 0, 2);
        _inner.Flush();
      }

      public void WriteTerminator()
      {
        if (Terminated) return;
        _inner.Write(Encoding.ASCII.GetBytes("0\r\n\r\n"), 0, 5);
        _inner.Flush();
        Terminated = true;
      }

      public override void Flush() => _inner.Flush();
      public override bool CanRead => false;
      public override bool CanSeek => false;
      public override bool CanWrite => !Terminated;
      public override long Length => throw new NotSupportedException();
      public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
      public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
      public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
      public override void SetLength(long value) => throw new NotSupportedException();
    }
  }
}
