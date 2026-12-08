using System.IO;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace LiquidNotch.Services;

public sealed record ContainerItem(string Name, string Status, bool Running)
{
    static readonly Brush DimBrush = Make(Color.FromArgb(0x55, 255, 255, 255));
    static Brush Make(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    public Brush Dot => Running ? Brushes.White : DimBrush;
}

public sealed class ServerService : IDisposable
{
    public sealed class Settings
    {
        public string Host { get; set; } = "";
        public string User { get; set; } = "";
        public string? KeyPath { get; set; }
        public string? Password { get; set; }
    }

    readonly Settings _cfg;
    readonly object _lock = new();
    SshClient? _ssh;

    ServerService(Settings cfg) => _cfg = cfg;

    // Baca %APPDATA%\LiquidNotch\server.json. Null kalau belum ada / isinya kosong.
    public static ServerService? TryCreate()
    {
        try
        {
            var path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "LiquidNotch", "server.json");
            if (!File.Exists(path)) return null;

            var cfg = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (cfg is null || cfg.Host == "" || cfg.User == "") return null;
            return new ServerService(cfg);
        }
        catch { return null; }
    }

    // Cek cepat: port 22 kebuka atau nggak (murah, tanpa login)
    public async Task<bool> PingAsync()
    {
        try
        {
            using var c = new TcpClient();
            var t = c.ConnectAsync(_cfg.Host, 22);
            if (await Task.WhenAny(t, Task.Delay(1500)) != t) return false;
            await t;
            return c.Connected;
        }
        catch { return false; }
    }

    public async Task<List<ContainerItem>> ContainersAsync()
    {
        var raw = await RunAsync("docker ps -a --format '{{.Names}}|{{.State}}|{{.Status}}'");
        var list = new List<ContainerItem>();
        foreach (var line in raw.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var p = line.Split('|', 3);
            if (p.Length < 3) continue;
            list.Add(new ContainerItem(p[0], Regex.Replace(p[2], "^Up ", ""), p[1] == "running"));
        }
        return list.OrderByDescending(c => c.Running).ThenBy(c => c.Name).ToList();
    }

    public async Task RestartAsync(string name)
    {
        if (!Regex.IsMatch(name, "^[a-zA-Z0-9_.-]+$")) throw new ArgumentException("invalid container name");
        await RunAsync($"docker restart {name}");
    }

    public async Task PowerAsync(string tag)
    {
        string cmd = tag == "reboot" ? "sudo -n systemctl reboot" : "sudo -n systemctl poweroff";
        try { await RunAsync(cmd); }
        catch (Exception ex) when (ex is SshConnectionException or SocketException or SshOperationTimeoutException)
        {
            // koneksi putus = server lagi mati / reboot, berarti perintahnya masuk
        }
    }

    Task<string> RunAsync(string cmd) => Task.Run(() =>
    {
        lock (_lock)
        {
            try
            {
                Connect();
                var r = _ssh!.RunCommand(cmd);
                if (r.ExitStatus != 0)
                    throw new InvalidOperationException(
                        string.IsNullOrWhiteSpace(r.Error) ? $"exit {r.ExitStatus}" : r.Error.Trim());
                return r.Result;
            }
            catch (Exception ex) when (ex is not InvalidOperationException)
            {
                try { _ssh?.Dispose(); } catch { }
                _ssh = null;
                throw;
            }
        }
    });

    void Connect()
    {
        if (_ssh is { IsConnected: true }) return;
        _ssh?.Dispose();

        var methods = new List<AuthenticationMethod>();
        var keyPath = string.IsNullOrWhiteSpace(_cfg.KeyPath)
            ? null : Environment.ExpandEnvironmentVariables(_cfg.KeyPath);
        if (keyPath != null && File.Exists(keyPath))
            methods.Add(new PrivateKeyAuthenticationMethod(_cfg.User, new PrivateKeyFile(keyPath)));

        if (!string.IsNullOrEmpty(_cfg.Password))
        {
            methods.Add(new PasswordAuthenticationMethod(_cfg.User, _cfg.Password));
            var kbd = new KeyboardInteractiveAuthenticationMethod(_cfg.User);
            kbd.AuthenticationPrompt += (_, e) =>
            {
                foreach (var p in e.Prompts) p.Response = _cfg.Password;
            };
            methods.Add(kbd);
        }

        var info = new ConnectionInfo(_cfg.Host, _cfg.User, methods.ToArray())
        {
            Timeout = TimeSpan.FromSeconds(5)
        };
        _ssh = new SshClient(info) { KeepAliveInterval = TimeSpan.FromSeconds(30) };
        _ssh.Connect();
    }

    public void Dispose() { try { _ssh?.Dispose(); } catch { } }
}