using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using BepInEx;

namespace HS2SandboxPlugin
{
    internal sealed class TimelineWebConfig
    {
        public int Port { get; set; } = 5077;
        public string Bind { get; set; } = "+";
        public string Token { get; set; } = "";
        /// <summary>When true, no token is required and none is auto-generated.</summary>
        public bool AuthDisabled { get; set; }
        /// <summary>When true, the web server starts automatically when the timeline plugin loads.</summary>
        public bool AutoStart { get; set; }
        public string StudioDefaultMode { get; set; } = "live";
        public string StudioPreset { get; set; } = "medium";
        public TimelineWebTlsSettings Tls { get; } = new TimelineWebTlsSettings();
        public TimelineWebProxySettings Proxy { get; } = new TimelineWebProxySettings();

        public readonly Dictionary<string, StudioPreset> Presets = new(StringComparer.OrdinalIgnoreCase)
        {
            ["low"] = new StudioPreset(640, 360, 2, 55),
            ["medium"] = new StudioPreset(854, 480, 5, 65),
            ["high"] = new StudioPreset(1280, 720, 8, 75),
        };

        private static string ConfigPath =>
            Path.Combine(Paths.ConfigPath, "com.hs2.sandbox", "timeline_web.json");

        public static TimelineWebConfig Load()
        {
            var cfg = LoadFromFile();
            TimelineWebBepInConfig.ApplyFromEntries(cfg);
            return cfg;
        }

        /// <summary>Reads <c>timeline_web.json</c> only (no BepInEx overlay).</summary>
        public static TimelineWebConfig LoadFromFile()
        {
            var cfg = new TimelineWebConfig();
            try
            {
                if (!File.Exists(ConfigPath)) return cfg;
                string json = File.ReadAllText(ConfigPath);
                TryParse(json, cfg);
            }
            catch (Exception ex)
            {
                SandboxServices.Log.LogWarning($"TimelineWebConfig load: {ex.Message}");
            }
            return cfg;
        }

        public void Save()
        {
            try
            {
                string dir = Path.GetDirectoryName(ConfigPath) ?? "";
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                File.WriteAllText(ConfigPath, BuildJson(), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                SandboxServices.Log.LogError($"TimelineWebConfig save: {ex.Message}");
            }
        }

        public StudioPreset GetActivePreset()
        {
            if (Presets.TryGetValue(StudioPreset ?? "medium", out StudioPreset p))
                return p;
            return Presets["medium"];
        }

        /// <summary>
        /// When <see cref="Token"/> is empty and auth is enabled, generates a URL-safe token,
        /// writes <c>timeline_web.json</c>, and returns true.
        /// </summary>
        public bool EnsureTokenGenerated()
        {
            if (AuthDisabled || !string.IsNullOrEmpty(Token))
                return false;
            Token = GenerateToken();
            Save();
            return true;
        }

        private static string GenerateToken()
        {
            var bytes = new byte[24];
            using (var rng = RandomNumberGenerator.Create())
                rng.GetBytes(bytes);
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        public bool RequiresAuth => !AuthDisabled && !string.IsNullOrEmpty(Token);

        private string BuildJson()
        {
            var sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"port\": ").Append(Port).Append(",\n");
            sb.Append("  \"bind\": \"").Append(TimelineJsonHelper.EscapeJsonString(Bind)).Append("\",\n");
            sb.Append("  \"token\": \"").Append(TimelineJsonHelper.EscapeJsonString(Token)).Append("\",\n");
            sb.Append("  \"authDisabled\": ").Append(AuthDisabled ? "true" : "false").Append(",\n");
            sb.Append("  \"autoStart\": ").Append(AutoStart ? "true" : "false").Append(",\n");
            TimelineWebTlsSettings.AppendJson(sb, Tls, "  ");
            sb.Append(",\n");
            TimelineWebProxySettings.AppendJson(sb, Proxy, "  ");
            sb.Append(",\n  \"studio\": {\n");
            sb.Append("    \"defaultMode\": \"").Append(TimelineJsonHelper.EscapeJsonString(StudioDefaultMode)).Append("\",\n");
            sb.Append("    \"preset\": \"").Append(TimelineJsonHelper.EscapeJsonString(StudioPreset)).Append("\",\n");
            sb.Append("    \"presets\": {\n");
            int pi = 0;
            foreach (var kv in Presets)
            {
                if (pi++ > 0) sb.Append(",\n");
                var pr = kv.Value;
                sb.Append("      \"").Append(TimelineJsonHelper.EscapeJsonString(kv.Key)).Append("\": { ");
                sb.Append("\"width\": ").Append(pr.Width).Append(", ");
                sb.Append("\"height\": ").Append(pr.Height).Append(", ");
                sb.Append("\"fps\": ").Append(pr.Fps).Append(", ");
                sb.Append("\"jpegQuality\": ").Append(pr.JpegQuality).Append(" }");
            }
            sb.Append("\n    }\n  }\n}");
            return sb.ToString();
        }

        private static void TryParse(string json, TimelineWebConfig cfg)
        {
            cfg.Port = ReadInt(json, "\"port\"", cfg.Port);
            string? bind = ReadString(json, "\"bind\"");
            if (!string.IsNullOrEmpty(bind)) cfg.Bind = bind;
            string? token = ReadString(json, "\"token\"");
            if (token != null) cfg.Token = token;
            if (json.IndexOf("\"authDisabled\"", StringComparison.Ordinal) >= 0)
                cfg.AuthDisabled = ReadJsonBool(json, "\"authDisabled\"");
            if (json.IndexOf("\"autoStart\"", StringComparison.Ordinal) >= 0)
                cfg.AutoStart = ReadJsonBool(json, "\"autoStart\"");
            TimelineWebTlsSettings.ParseFromJson(json, cfg.Tls);
            TimelineWebProxySettings.ParseFromJson(json, cfg.Proxy);
            string? mode = ReadString(json, "\"defaultMode\"");
            if (!string.IsNullOrEmpty(mode)) cfg.StudioDefaultMode = mode;
            string? preset = ReadStringAfter(json, "\"preset\"");
            if (!string.IsNullOrEmpty(preset)) cfg.StudioPreset = preset;
            ParsePresets(json, cfg);
        }

        private static void ParsePresets(string json, TimelineWebConfig cfg)
        {
            int presetsIdx = json.IndexOf("\"presets\"", StringComparison.Ordinal);
            if (presetsIdx < 0) return;
            foreach (string key in new[] { "low", "medium", "high" })
            {
                int ki = json.IndexOf("\"" + key + "\"", presetsIdx, StringComparison.Ordinal);
                if (ki < 0) continue;
                int w = ReadIntNear(json, ki, "\"width\"", cfg.Presets[key].Width);
                int h = ReadIntNear(json, ki, "\"height\"", cfg.Presets[key].Height);
                int fps = ReadIntNear(json, ki, "\"fps\"", cfg.Presets[key].Fps);
                int q = ReadIntNear(json, ki, "\"jpegQuality\"", cfg.Presets[key].JpegQuality);
                cfg.Presets[key] = new StudioPreset(w, h, fps, q);
            }
        }

        private static int ReadIntNear(string json, int from, string key, int fallback)
        {
            int i = json.IndexOf(key, from, Math.Min(400, json.Length - from), StringComparison.Ordinal);
            if (i < 0) return fallback;
            return ReadInt(json, key, fallback, i);
        }

        private static int ReadInt(string json, string key, int fallback, int searchFrom = 0)
        {
            int i = json.IndexOf(key, searchFrom, StringComparison.Ordinal);
            if (i < 0) return fallback;
            int colon = json.IndexOf(':', i);
            if (colon < 0) return fallback;
            int end = colon + 1;
            while (end < json.Length && char.IsWhiteSpace(json[end])) end++;
            int start = end;
            while (end < json.Length && (char.IsDigit(json[end]) || json[end] == '-')) end++;
            if (end <= start) return fallback;
            return int.TryParse(json.Substring(start, end - start), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;
        }

        private static string? ReadString(string json, string key)
        {
            int i = json.IndexOf(key, StringComparison.Ordinal);
            if (i < 0) return null;
            return ReadQuotedAfterColon(json, i);
        }

        private static string? ReadStringAfter(string json, string key)
        {
            int i = json.LastIndexOf(key, StringComparison.Ordinal);
            if (i < 0) return null;
            return ReadQuotedAfterColon(json, i);
        }

        private static string? ReadQuotedAfterColon(string json, int keyIndex)
        {
            int colon = json.IndexOf(':', keyIndex);
            if (colon < 0) return null;
            int q = json.IndexOf('"', colon + 1);
            if (q < 0) return null;
            int q2 = json.IndexOf('"', q + 1);
            if (q2 < 0) return null;
            return json.Substring(q + 1, q2 - q - 1);
        }

        private static bool ReadJsonBool(string json, string key)
        {
            int i = json.IndexOf(key, StringComparison.Ordinal);
            if (i < 0) return false;
            int colon = json.IndexOf(':', i);
            if (colon < 0) return false;
            return json.IndexOf("true", colon, Math.Min(12, json.Length - colon), StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    internal readonly struct StudioPreset
    {
        public int Width { get; }
        public int Height { get; }
        public int Fps { get; }
        public int JpegQuality { get; }

        public StudioPreset(int width, int height, int fps, int jpegQuality)
        {
            Width = width;
            Height = height;
            Fps = fps;
            JpegQuality = jpegQuality;
        }
    }
}
