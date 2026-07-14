using System.Net;

namespace HS2SandboxPlugin
{
    internal static class TimelineWebAuth
    {
        /// <summary>Shell assets loaded by the browser without custom headers or query tokens.</summary>
        public static bool IsPublicAsset(string? path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            return path == "/" || path == "/index.html"
                || path == "/app.css" || path == "/app.js"
                || path == "/manifest.webmanifest" || path == "/sw.js"
                || path == "/icon-192.png" || path == "/icon-512.png"
                || path == "/favicon.ico";
        }

        public static bool IsAuthorized(HttpListenerRequest request, TimelineWebConfig config)
        {
            return IsAuthorized(
                request.Url?.AbsolutePath ?? "/",
                request.QueryString ?? new System.Collections.Specialized.NameValueCollection(),
                request.Headers,
                config);
        }

        public static bool IsAuthorized(TimelineWebHttpContext ctx, TimelineWebConfig config)
        {
            return IsAuthorized(ctx.Path, ctx.QueryString, ctx.RequestHeaders, config);
        }

        public static bool IsAuthorized(
            string path,
            System.Collections.Specialized.NameValueCollection query,
            System.Collections.Specialized.NameValueCollection requestHeaders,
            TimelineWebConfig config)
        {
            if (config.AuthDisabled || string.IsNullOrEmpty(config.Token))
                return true;

            if (IsPublicAsset(path))
                return true;

            string? auth = requestHeaders["Authorization"];
            if (!string.IsNullOrEmpty(auth) && auth.StartsWith("Bearer ", System.StringComparison.OrdinalIgnoreCase))
            {
                if (auth.Substring(7).Trim() == config.Token)
                    return true;
            }

            string? header = requestHeaders["X-Timeline-Token"];
            if (header == config.Token)
                return true;

            string? queryToken = query["token"];
            return queryToken == config.Token;
        }
    }
}
