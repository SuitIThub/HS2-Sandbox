using System;
using System.Text;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Auto-start settings for a local reverse proxy (e.g. Caddy) that terminates TLS
    /// in front of the plain-HTTP web UI (playit.gg setup).
    /// </summary>
    internal sealed class TimelineWebProxySettings
    {
        /// <summary>Start the proxy together with the web server and stop it with it.</summary>
        public bool Enabled { get; set; }
        /// <summary>Full path to the proxy executable (e.g. caddy.exe). Empty = do not start anything.</summary>
        public string Exe { get; set; } = "";
        /// <summary>Command line arguments (Caddy: <c>run</c>).</summary>
        public string Args { get; set; } = "run";
        /// <summary>Working directory (Caddy: folder containing the Caddyfile). Empty = folder of the Caddyfile, else folder of the executable.</summary>
        public string WorkingDir { get; set; } = "";
        /// <summary>
        /// Full path to the Caddyfile. When set, it is passed to Caddy via <c>--config</c> and its folder
        /// is used as the working directory (unless <see cref="WorkingDir"/> is set). Empty = rely on the
        /// working directory containing a <c>Caddyfile</c>.
        /// </summary>
        public string Caddyfile { get; set; } = "";

        internal static void ParseFromJson(string json, TimelineWebProxySettings proxy)
        {
            int idx = json.IndexOf("\"proxy\"", StringComparison.Ordinal);
            if (idx < 0) return;
            int open = json.IndexOf('{', idx);
            if (open < 0) return;
            int close = json.IndexOf('}', open);
            if (close < 0) return;
            string block = json.Substring(open, close - open + 1);

            if (block.IndexOf("\"enabled\"", StringComparison.Ordinal) >= 0)
                proxy.Enabled = ReadBool(block, "\"enabled\"");
            string? exe = TimelineJsonHelper.TryReadJsonStringProperty(block, "exe");
            if (exe != null) proxy.Exe = exe;
            string? args = TimelineJsonHelper.TryReadJsonStringProperty(block, "args");
            if (args != null) proxy.Args = args;
            string? workingDir = TimelineJsonHelper.TryReadJsonStringProperty(block, "workingDir");
            if (workingDir != null) proxy.WorkingDir = workingDir;
            string? caddyfile = TimelineJsonHelper.TryReadJsonStringProperty(block, "caddyfile");
            if (caddyfile != null) proxy.Caddyfile = caddyfile;
        }

        internal static void AppendJson(StringBuilder sb, TimelineWebProxySettings proxy, string indent)
        {
            sb.Append(indent).Append("\"proxy\": {\n");
            sb.Append(indent).Append("  \"enabled\": ").Append(proxy.Enabled ? "true" : "false").Append(",\n");
            sb.Append(indent).Append("  \"exe\": \"").Append(TimelineJsonHelper.EscapeJsonString(proxy.Exe)).Append("\",\n");
            sb.Append(indent).Append("  \"args\": \"").Append(TimelineJsonHelper.EscapeJsonString(proxy.Args)).Append("\",\n");
            sb.Append(indent).Append("  \"workingDir\": \"").Append(TimelineJsonHelper.EscapeJsonString(proxy.WorkingDir)).Append("\",\n");
            sb.Append(indent).Append("  \"caddyfile\": \"").Append(TimelineJsonHelper.EscapeJsonString(proxy.Caddyfile)).Append("\"\n");
            sb.Append(indent).Append('}');
        }

        private static bool ReadBool(string block, string key)
        {
            int i = block.IndexOf(key, StringComparison.Ordinal);
            if (i < 0) return false;
            int colon = block.IndexOf(':', i);
            if (colon < 0) return false;
            return block.IndexOf("true", colon, Math.Min(10, block.Length - colon), StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
