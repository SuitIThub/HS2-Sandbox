using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace HS2SandboxPlugin
{
    internal sealed class TimelineWebTlsSettings
    {
        public bool Enabled { get; set; }
        public int Port { get; set; } = 5443;
        /// <summary>Listen address for TLS (default loopback — use with playit agent on same PC).</summary>
        public string Bind { get; set; } = "127.0.0.1";
        /// <summary>When true, plain HTTP on <see cref="TimelineWebConfig.Port"/> is not started.</summary>
        public bool HttpDisabled { get; set; }
        /// <summary>
        /// Plain HTTP only on <see cref="Port"/> (default). Required for playit.gg and Unity — local TLS via SSPI is unreliable.
        /// </summary>
        public bool PlainHttpOnly { get; set; } = true;
        /// <summary>Host shown in Open / status URL (e.g. playit.plus domain). Falls back to bind + tls port.</summary>
        public string PublicHost { get; set; } = "";
        public List<string> Hostnames { get; } = new List<string> { "localhost" };

        public IReadOnlyList<string> GetEffectiveHostnames()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "localhost" };
            foreach (string h in Hostnames)
            {
                string t = (h ?? "").Trim();
                if (t.Length > 0) set.Add(t);
            }
            if (!string.IsNullOrWhiteSpace(PublicHost))
                set.Add(PublicHost.Trim());
            return set.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        }

        internal static void ParseFromJson(string json, TimelineWebTlsSettings tls)
        {
            if (json.IndexOf("\"tls\"", StringComparison.Ordinal) < 0) return;
            int tlsIdx = json.IndexOf("\"tls\"", StringComparison.Ordinal);
            if (json.IndexOf("\"enabled\"", tlsIdx, Math.Min(800, json.Length - tlsIdx), StringComparison.Ordinal) >= 0)
                tls.Enabled = ReadJsonBoolNear(json, tlsIdx, "\"enabled\"");
            tls.Port = ReadJsonIntNear(json, tlsIdx, "\"port\"", tls.Port);
            string? bind = ReadJsonStringNear(json, tlsIdx, "\"bind\"");
            if (!string.IsNullOrWhiteSpace(bind)) tls.Bind = bind.Trim();
            if (json.IndexOf("\"httpDisabled\"", tlsIdx, Math.Min(800, json.Length - tlsIdx), StringComparison.Ordinal) >= 0)
                tls.HttpDisabled = ReadJsonBoolNear(json, tlsIdx, "\"httpDisabled\"");
            if (json.IndexOf("\"plainHttpOnly\"", tlsIdx, Math.Min(900, json.Length - tlsIdx), StringComparison.Ordinal) >= 0)
                tls.PlainHttpOnly = ReadJsonBoolNear(json, tlsIdx, "\"plainHttpOnly\"");
            else
                tls.PlainHttpOnly = true;
            string? publicHost = ReadJsonStringNear(json, tlsIdx, "\"publicHost\"");
            if (publicHost != null) tls.PublicHost = publicHost;
            ParseHostnamesArray(json, tlsIdx, tls.Hostnames);
        }

        internal static void AppendJson(StringBuilder sb, TimelineWebTlsSettings tls, string indent)
        {
            sb.Append(indent).Append("\"tls\": {\n");
            sb.Append(indent).Append("  \"enabled\": ").Append(tls.Enabled ? "true" : "false").Append(",\n");
            sb.Append(indent).Append("  \"port\": ").Append(tls.Port).Append(",\n");
            sb.Append(indent).Append("  \"bind\": \"").Append(TimelineJsonHelper.EscapeJsonString(tls.Bind)).Append("\",\n");
            sb.Append(indent).Append("  \"httpDisabled\": ").Append(tls.HttpDisabled ? "true" : "false").Append(",\n");
            sb.Append(indent).Append("  \"plainHttpOnly\": ").Append(tls.PlainHttpOnly ? "true" : "false").Append(",\n");
            sb.Append(indent).Append("  \"publicHost\": \"").Append(TimelineJsonHelper.EscapeJsonString(tls.PublicHost)).Append("\",\n");
            sb.Append(indent).Append("  \"hostnames\": [");
            var names = tls.GetEffectiveHostnames();
            for (int i = 0; i < names.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append('"').Append(TimelineJsonHelper.EscapeJsonString(names[i])).Append('"');
            }
            sb.Append("]\n");
            sb.Append(indent).Append('}');
        }

        private static void ParseHostnamesArray(string json, int tlsIdx, List<string> hostnames)
        {
            int hIdx = json.IndexOf("\"hostnames\"", tlsIdx, StringComparison.Ordinal);
            if (hIdx < 0 || hIdx > tlsIdx + 1200) return;
            int arr = json.IndexOf('[', hIdx);
            if (arr < 0) return;
            int end = json.IndexOf(']', arr);
            if (end < 0) return;
            hostnames.Clear();
            int i = arr + 1;
            while (i < end)
            {
                int q = json.IndexOf('"', i);
                if (q < 0 || q >= end) break;
                int q2 = json.IndexOf('"', q + 1);
                if (q2 < 0 || q2 > end) break;
                string name = json.Substring(q + 1, q2 - q - 1);
                if (name.Length > 0) hostnames.Add(name);
                i = q2 + 1;
            }
            if (hostnames.Count == 0)
                hostnames.Add("localhost");
        }

        private static bool ReadJsonBoolNear(string json, int from, string key)
        {
            int i = json.IndexOf(key, from, Math.Min(600, json.Length - from), StringComparison.Ordinal);
            if (i < 0) return false;
            int colon = json.IndexOf(':', i);
            if (colon < 0) return false;
            return json.IndexOf("true", colon, Math.Min(12, json.Length - colon), StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static int ReadJsonIntNear(string json, int from, string key, int fallback)
        {
            int i = json.IndexOf(key, from, Math.Min(600, json.Length - from), StringComparison.Ordinal);
            if (i < 0) return fallback;
            int colon = json.IndexOf(':', i);
            if (colon < 0) return fallback;
            int end = colon + 1;
            while (end < json.Length && char.IsWhiteSpace(json[end])) end++;
            int start = end;
            while (end < json.Length && (char.IsDigit(json[end]) || json[end] == '-')) end++;
            if (end <= start) return fallback;
            return int.TryParse(json.Substring(start, end - start), out int v) ? v : fallback;
        }

        private static string? ReadJsonStringNear(string json, int from, string key)
        {
            int i = json.IndexOf(key, from, Math.Min(600, json.Length - from), StringComparison.Ordinal);
            if (i < 0) return null;
            int colon = json.IndexOf(':', i);
            if (colon < 0) return null;
            int q = json.IndexOf('"', colon + 1);
            if (q < 0) return null;
            int q2 = json.IndexOf('"', q + 1);
            if (q2 < 0) return null;
            return json.Substring(q + 1, q2 - q - 1);
        }
    }
}
