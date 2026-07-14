using System;
using BepInEx.Configuration;

namespace HS2SandboxPlugin
{
    /// <summary>BepInEx Configuration Manager entries for Timeline Web Remote (mirrored in timeline_web.json).</summary>
    internal static class TimelineWebBepInConfig
    {
        public const string Section = "Timeline · Web Remote";

        public static ConfigEntry<bool>? AutoStart;
        public static ConfigEntry<int>? Port;
        public static ConfigEntry<string>? Bind;
        public static ConfigEntry<bool>? AuthDisabled;
        public static ConfigEntry<string>? Token;
        public static ConfigEntry<bool>? TlsEnabled;
        public static ConfigEntry<int>? TlsPort;
        public static ConfigEntry<string>? TlsBind;
        public static ConfigEntry<string>? TlsPublicHost;
        public static ConfigEntry<string>? TlsHostnames;
        public static ConfigEntry<bool>? TlsHttpDisabled;
        public static ConfigEntry<bool>? TlsPlainHttpOnly;
        public static ConfigEntry<bool>? ProxyEnabled;
        public static ConfigEntry<string>? ProxyExe;
        public static ConfigEntry<string>? ProxyArgs;
        public static ConfigEntry<string>? ProxyWorkingDir;
        public static ConfigEntry<string>? ProxyCaddyfile;

        private static bool _syncing;

        public static void Register(ConfigFile cfg, TimelineWebConfig initial)
        {
            if (AutoStart != null)
                return;

            AutoStart = cfg.Bind(
                Section,
                "Auto-start server",
                initial.AutoStart,
                "When enabled, the Timeline web remote server starts when Studio loads (no Web button click needed). Also mirrored in timeline_web.json.");

            Port = cfg.Bind(
                Section,
                "Port",
                initial.Port,
                new ConfigDescription(
                    "HTTP port for the Timeline web UI. Restart the web server after changing.",
                    new AcceptableValueRange<int>(1, 65535)));

            Bind = cfg.Bind(
                Section,
                "Bind address",
                initial.Bind,
                "Listen address: + (all interfaces / LAN), 127.0.0.1 (local only), or a specific IP. Restart the web server after changing.");

            AuthDisabled = cfg.Bind(
                Section,
                "Auth disabled",
                initial.AuthDisabled,
                "When enabled, no access token is required. Not recommended on untrusted networks.");

            Token = cfg.Bind(
                Section,
                "Access token",
                initial.Token,
                "Optional shared secret for the web UI (?token=…). Leave empty to auto-generate on first server start when auth is enabled.");

            TlsEnabled = cfg.Bind(
                Section,
                "Tunnel port enabled",
                initial.Tls.Enabled,
                "Extra listen port for playit.gg / reverse proxies. playit terminates HTTPS; this port receives plain HTTP.");

            TlsPort = cfg.Bind(
                Section,
                "Tunnel port",
                initial.Tls.Port,
                new ConfigDescription(
                    "Plain HTTP port for playit (point your HTTPS tunnel here, e.g. 5443).",
                    new AcceptableValueRange<int>(1, 65535)));

            TlsBind = cfg.Bind(
                Section,
                "TLS bind address",
                initial.Tls.Bind,
                "TLS listen address (default 127.0.0.1 — playit agent on same PC).");

            TlsPublicHost = cfg.Bind(
                Section,
                "TLS public host",
                initial.Tls.PublicHost,
                "Hostname shown in Open URL / playit domain (e.g. yourname.playit.plus).");

            TlsHostnames = cfg.Bind(
                Section,
                "TLS certificate hostnames",
                string.Join(", ", initial.Tls.GetEffectiveHostnames()),
                "Comma-separated DNS names for the self-signed certificate (include your playit.plus domain).");

            TlsHttpDisabled = cfg.Bind(
                Section,
                "Tunnel only (disable HTTP)",
                initial.Tls.HttpDisabled,
                "When the tunnel port is enabled, do not start plain HTTP on the main port.");

            TlsPlainHttpOnly = cfg.Bind(
                Section,
                "Tunnel plain HTTP only",
                initial.Tls.PlainHttpOnly,
                "Keep enabled for playit.gg (recommended). Unity cannot reliably terminate TLS locally.");

            ProxyEnabled = cfg.Bind(
                Section,
                "Proxy autostart",
                initial.Proxy.Enabled,
                "Start a local reverse proxy (e.g. Caddy terminating TLS in front of playit.gg) together with the web server and stop it with it.");

            ProxyExe = cfg.Bind(
                Section,
                "Proxy executable",
                initial.Proxy.Exe,
                "Full path to the proxy executable, e.g. C:\\Tools\\caddy.exe. Empty = do not start anything.");

            ProxyArgs = cfg.Bind(
                Section,
                "Proxy arguments",
                initial.Proxy.Args,
                "Command line arguments for the proxy (Caddy: run).");

            ProxyWorkingDir = cfg.Bind(
                Section,
                "Proxy working directory",
                initial.Proxy.WorkingDir,
                "Directory the proxy runs in. Empty = folder of the Caddyfile (below), else folder of the executable.");

            ProxyCaddyfile = cfg.Bind(
                Section,
                "Proxy Caddyfile",
                initial.Proxy.Caddyfile,
                "Full path to the Caddyfile, e.g. C:\\Users\\you\\caddy\\Caddyfile. Passed to Caddy via --config so the working directory no longer needs its own Caddyfile. Empty = rely on the working directory.");

            AutoStart.SettingChanged += OnSettingChanged;
            Port.SettingChanged += OnSettingChanged;
            Bind.SettingChanged += OnSettingChanged;
            AuthDisabled.SettingChanged += OnSettingChanged;
            Token.SettingChanged += OnSettingChanged;
            TlsEnabled.SettingChanged += OnSettingChanged;
            TlsPort.SettingChanged += OnSettingChanged;
            TlsBind.SettingChanged += OnSettingChanged;
            TlsPublicHost.SettingChanged += OnSettingChanged;
            TlsHostnames.SettingChanged += OnSettingChanged;
            TlsHttpDisabled.SettingChanged += OnSettingChanged;
            TlsPlainHttpOnly.SettingChanged += OnSettingChanged;
            ProxyEnabled.SettingChanged += OnSettingChanged;
            ProxyExe.SettingChanged += OnSettingChanged;
            ProxyArgs.SettingChanged += OnSettingChanged;
            ProxyWorkingDir.SettingChanged += OnSettingChanged;
            ProxyCaddyfile.SettingChanged += OnSettingChanged;

            SyncJsonFromEntries();
        }

        public static void ApplyFromEntries(TimelineWebConfig cfg)
        {
            if (AutoStart == null)
                return;

            cfg.AutoStart = AutoStart.Value;
            cfg.Port = Port!.Value;
            cfg.Bind = Bind!.Value ?? "+";
            cfg.AuthDisabled = AuthDisabled!.Value;
            cfg.Token = Token!.Value ?? "";
            cfg.Tls.Enabled = TlsEnabled!.Value;
            cfg.Tls.Port = TlsPort!.Value;
            cfg.Tls.Bind = TlsBind!.Value ?? "127.0.0.1";
            cfg.Tls.PublicHost = TlsPublicHost!.Value ?? "";
            cfg.Tls.HttpDisabled = TlsHttpDisabled!.Value;
            cfg.Tls.PlainHttpOnly = TlsPlainHttpOnly!.Value;
            ApplyHostnamesFromConfig(cfg.Tls, TlsHostnames!.Value ?? "");
            cfg.Proxy.Enabled = ProxyEnabled!.Value;
            cfg.Proxy.Exe = ProxyExe!.Value ?? "";
            cfg.Proxy.Args = ProxyArgs!.Value ?? "";
            cfg.Proxy.WorkingDir = ProxyWorkingDir!.Value ?? "";
            cfg.Proxy.Caddyfile = ProxyCaddyfile!.Value ?? "";
        }

        private static void ApplyHostnamesFromConfig(TimelineWebTlsSettings tls, string text)
        {
            tls.Hostnames.Clear();
            foreach (string part in (text ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string t = part.Trim();
                if (t.Length > 0) tls.Hostnames.Add(t);
            }
            if (tls.Hostnames.Count == 0)
                tls.Hostnames.Add("localhost");
        }

        private static void OnSettingChanged(object sender, EventArgs e)
        {
            if (_syncing)
                return;

            SyncJsonFromEntries();
            ActionTimeline.NotifyWebConfigChanged();
        }

        private static void SyncJsonFromEntries()
        {
            var cfg = TimelineWebConfig.LoadFromFile();
            ApplyFromEntries(cfg);
            _syncing = true;
            try
            {
                cfg.Save();
            }
            finally
            {
                _syncing = false;
            }
        }
    }
}
