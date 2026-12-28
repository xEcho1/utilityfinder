using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace UtilityFinder.Launcher;

/// <summary>Starts the dedicated server, waits until it answers, launches the game and stops the server afterwards.</summary>
public sealed class ServerRunner(Paths paths, Settings settings, Action<string> log)
{
    private Process? _server;
    public bool IsRunning => _server is { HasExited: false };

    public static bool PortInUse(int port)
        => IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners().Any(e => e.Port == port);

    public void Start()
    {
        if (IsRunning) return;
        HideSecrets(paths.ConnectionLog, settings.ServerPassword); // left by a server that wasn't stopped from here
        var psi = new ProcessStartInfo(paths.Cs2Exe, ServerConfig.BuildArgs(settings))
        {
            WorkingDirectory = Path.GetDirectoryName(paths.Cs2Exe)!,
            UseShellExecute = true, // needed for WindowStyle to apply
            WindowStyle = settings.ShowServerConsole ? ProcessWindowStyle.Minimized : ProcessWindowStyle.Hidden,
        };
        log($"Starting server: {settings.Map}");
        _server = Process.Start(psi) ?? throw new InvalidOperationException("Could not start the CS2 server.");
    }

    /// <summary>Poll the server with an A2S_INFO query until it answers (map loaded) or the timeout hits.</summary>
    public async Task WaitUntilReadyAsync(TimeSpan timeout, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (_server is { HasExited: true })
                throw new InvalidOperationException($"The server stopped during startup (exit code {_server.ExitCode}). See \"Copy log\".");
            if (await QueryAsync(settings.Port, ct)) return;
            await Task.Delay(1500, ct);
        }
        throw new TimeoutException("The server did not answer within the time limit. See \"Copy log\".");
    }

    private static async Task<bool> QueryAsync(int port, CancellationToken ct) => await QueryInfoAsync(port, ct) is not null;

    /// <summary>Server info from an A2S_INFO query: players and bots, or null if the server did not answer.</summary>
    public static async Task<(int Players, int Bots, ulong SteamId)?> QueryInfoAsync(int port, CancellationToken ct)
    {
        using var udp = new UdpClient();
        var ep = new IPEndPoint(IPAddress.Loopback, port);
        byte[] query = [0xFF, 0xFF, 0xFF, 0xFF, 0x54, .. "Source Engine Query\0"u8];
        try
        {
            for (int i = 0; i < 2; i++)
            {
                await udp.SendAsync(query, ep, ct);
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(1000);
                var res = await udp.ReceiveAsync(cts.Token);
                var b = res.Buffer;
                if (b.Length >= 5 && b[4] == 0x49) return ParseInfo(b);
                if (b.Length >= 9 && b[4] == 0x41)                      // challenge: resend with it
                    query = [.. query.Take(25), b[5], b[6], b[7], b[8]];
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        catch (SocketException) { }
        return null;
    }

    /// <summary>
    /// A2S_INFO reply: header, protocol, 4 strings (name, map, folder, game), short app id, players, max, bots, type, system,
    /// password, VAC, version string, then what the flags say: 0x80 port, 0x10 the server's Steam id.
    /// </summary>
    public static (int Players, int Bots, ulong SteamId) ParseInfo(byte[] b)
    {
        int i = 6;
        for (int str = 0; str < 4 && i < b.Length; str++)
        {
            while (i < b.Length && b[i] != 0) i++;
            i++;
        }
        i += 2;
        if (i + 2 >= b.Length) return (0, 0, 0);
        int at = i + 7; // the version
        while (at < b.Length && b[at] != 0) at++;
        ulong id = 0;
        if (++at < b.Length && (b[at] & 0x10) != 0)
        {
            int from = at + 1 + ((b[at] & 0x80) != 0 ? 2 : 0);
            if (from + 8 <= b.Length) id = BitConverter.ToUInt64(b, from);
        }
        return (b[i], b[i + 2], id);
    }

    /// <summary>Real people on the server (players minus bots), or -1 if it did not answer.</summary>
    public async Task<int> HumansAsync(CancellationToken ct)
        => await QueryInfoAsync(settings.Port, ct) is { } info ? Math.Max(0, info.Players - info.Bots) : -1;

    private string? Password => settings.AllowInternet ? settings.ServerPassword : null;

    public string ConnectCommand => (Password is { } p ? $"password {p}; " : "") + $"connect 127.0.0.1:{settings.Port}";

    /// <summary>
    /// What friends on the internet type into their CS2 console, once Steam has given the server an address (null: it hasn't).
    /// The address is a new one with every start. (A login token would keep it, but then the server didn't answer friends: 2026-12-28.)
    /// </summary>
    public async Task<string?> FriendCommandAsync(CancellationToken ct)
        => await QueryInfoAsync(settings.Port, ct) is { } info && SteamAddress(info.SteamId) is { } a ? $"password {settings.ServerPassword}; connect {a}" : null;

    /// <summary>A server's Steam id the way the console takes it: [A:1:x:y]; null if it isn't logged on.</summary>
    public static string? SteamAddress(ulong id) => (uint)id != 0 && (id >> 52 & 0xF) == 4 ? $"[A:{id >> 56}:{(uint)id}:{id >> 32 & 0xFFFFF}]" : null;

    private bool GameRunning => Process.GetProcessesByName("cs2").Any(pr => pr.Id != _server?.Id);

    /// <summary>
    /// Opens CS2 connected to the server. steam://connect is dropped by CS2 when the game is not running yet,
    /// so a cold start passes +connect as a launch argument instead (Steam may ask once to allow that).
    /// </summary>
    public void LaunchGameAndConnect()
    {
        var addr = $"127.0.0.1:{settings.Port}";
        var url = GameRunning ? ConnectUrl : $"steam://run/730//{(Password is { } p ? $"+password%20{p}%20" : "")}+connect%20{addr}/";
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    private string ConnectUrl => $"steam://connect/127.0.0.1:{settings.Port}" + (Password is { } p ? $"/{p}" : "");

    /// <summary>Connect an already running CS2 (the "Connect again" button and the automatic retry).</summary>
    public void ConnectRunningGame()
        => Process.Start(new ProcessStartInfo(ConnectUrl) { UseShellExecute = true });

    /// <summary>
    /// Waits until a real player is on the server. If CS2 is up but nobody arrived after a while, asks it to connect once more.
    /// Returns false if nobody connected in time (the user can still connect by hand).
    /// </summary>
    public async Task<bool> WaitForPlayerAsync(CancellationToken ct)
    {
        DateTime? gameSeen = null;
        bool retried = false;
        var start = DateTime.UtcNow;
        while (!ct.IsCancellationRequested && IsRunning && DateTime.UtcNow - start < TimeSpan.FromMinutes(4))
        {
            if (await HumansAsync(ct) > 0) return true;
            if (GameRunning) gameSeen ??= DateTime.UtcNow;
            // CS2 needs ~30-60 s to reach the main menu; a connect sent before that is ignored.
            if (!retried && gameSeen is { } seen && DateTime.UtcNow - seen > TimeSpan.FromSeconds(75))
            {
                retried = true;
                log("CS2 is open but not connected yet. Asking it to connect again…");
                ConnectRunningGame();
            }
            await Task.Delay(3000, ct);
        }
        return false;
    }

    /// <summary>Wait for the game client to start and then exit. Returns when the client closed.</summary>
    public async Task WaitForClientExitAsync(CancellationToken ct)
    {
        bool seen = false;
        var started = DateTime.UtcNow;
        while (!ct.IsCancellationRequested && IsRunning)
        {
            bool running = Process.GetProcessesByName("cs2").Any(pr => pr.Id != _server?.Id);
            if (running) seen = true;
            else if (seen) return;
            else if (DateTime.UtcNow - started > TimeSpan.FromMinutes(5)) return; // game never started; keep server up
            await Task.Delay(3000, ct);
        }
    }

    /// <summary>The connection log may be passed on: takes the password out of it.</summary>
    public static void HideSecrets(string file, params string?[] secrets)
    {
        try
        {
            if (!File.Exists(file)) return;
            var text = File.ReadAllText(file);
            var clean = secrets.Where(s => s is { Length: > 0 }).Aggregate(text, (t, s) => t.Replace(s!, "(hidden)"));
            if (clean != text) File.WriteAllText(file, clean);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // still in use
    }

    public void Stop()
    {
        if (!IsRunning) return;
        try
        {
            log("Stopping server.");
            _server!.Kill(entireProcessTree: true);
            _server.WaitForExit(10_000);
            HideSecrets(paths.ConnectionLog, settings.ServerPassword);
        }
        catch (Exception ex)
        {
            log($"Could not stop the server cleanly: {ex.Message}");
        }
    }

    /// <summary>Adds an inbound UDP firewall rule for the port, via an elevated netsh (Windows asks for consent).</summary>
    public static bool AddFirewallRule(int port)
    {
        try
        {
            var psi = new ProcessStartInfo("netsh",
                $"advfirewall firewall add rule name=\"UtilityFinder CS2 server\" dir=in action=allow protocol=UDP localport={port}")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            using var p = Process.Start(psi);
            p?.WaitForExit(15_000);
            return p?.ExitCode == 0;
        }
        catch
        {
            return false; // user declined the UAC prompt
        }
    }

    /// <summary>Newest server-side log text (CounterStrikeSharp logs, then the game's logs folder).</summary>
    public string ReadLatestLog(int maxLines = 200)
    {
        var dirs = new[] { Path.Combine(paths.CssDir, "logs"), Path.Combine(paths.CsgoDir, "logs") };
        var newest = dirs.Where(Directory.Exists)
            .SelectMany(d => new DirectoryInfo(d).EnumerateFiles("*.*", SearchOption.AllDirectories))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .FirstOrDefault();
        if (newest is null) return "No server log found yet.";
        using var fs = new FileStream(newest.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var sr = new StreamReader(fs);
        var lines = sr.ReadToEnd().Split('\n');
        var text = $"{newest.FullName}\n" + string.Join('\n', lines.TakeLast(maxLines));
        // the log is made to be passed on
        if (settings.ServerPassword is { Length: > 0 } secret) text = text.Replace(secret, "(hidden)");
        return text;
    }
}
