using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace UtilityFinder.UI;

/// <summary>
/// Offers the plugin's own pictures to the hint box. The box is drawn by each player's game, which has no file of ours, so
/// the pictures are served over http. Only those built into the dll are given out, and only to the addresses of players
/// on the server. While the game server itself takes only this PC, so does this one; with friends allowed, each of them
/// gets the address under which their PC reaches this one. An invisible test picture tells, per player, whether their game
/// loads them at all; until it has asked for that one, they see the game's own pictures. The game keeps what it has loaded
/// until it is closed and doesn't ask for the same address again: the test picture gets a new address with every start of the
/// plugin, the others one with a mark of their content, so that a changed picture is fetched anew.
/// Friends on the internet come over Steam's relay and can't reach this PC: they get the pictures from a folder on the web
/// (setting IconUrl), once every file there has been compared with ours.
/// </summary>
public sealed class IconServer : IDisposable
{
    private const string Probe = "probe";
    private static readonly byte[] ProbePng = Convert.FromBase64String( // one transparent pixel
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private readonly Dictionary<string, (string Name, byte[] Body)> _files = []; // by the name in the address
    private readonly Dictionary<string, string> _address = []; // picture name -> name in the address
    private readonly System.Collections.Concurrent.ConcurrentDictionary<IPAddress, Client> _clients = new();
    private readonly Action<string> _log;
    private readonly bool _friends;

    /// <summary>One player's way to the pictures.</summary>
    public sealed class Client(IconServer server, string host, bool web = false)
    {
        private readonly Stopwatch _probing = new();
        internal readonly HashSet<string> Asked = [];

        /// <summary>This player's game has fetched the test picture.</summary>
        public bool Works { get; internal set; }
        public bool Has(string name) => server._address.ContainsKey(name);
        public string Url(string name) => web ? server.WebUrl(server._address.GetValueOrDefault(name, name)) : $"http://{host}:{server.Port}/{server._address.GetValueOrDefault(name, name)}.png";

        /// <summary>The test picture, for the first seconds in which pictures are shown; then "", so a failed one doesn't stay in the box.</summary>
        public string ProbeTag()
        {
            if (Works || web) return "";
            if (!_probing.IsRunning) _probing.Start();
            return _probing.Elapsed.TotalSeconds < 20 ? $"<img src='{Url(Probe)}'>" : "";
        }
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <param name="friends">Take other PCs too (only those of players on the server).</param>
    /// <param name="web">Folder on the web with the same pictures, for friends who can't reach this PC.</param>
    public IconServer(Action<string> log, int port = 27085, bool friends = false, string web = "")
    {
        _log = log;
        _friends = friends;
        var bind = friends ? IPAddress.Any : IPAddress.Loopback;
        Offer(Probe, ProbePng, Guid.NewGuid().ToString("N")[..8]);
        var asm = typeof(IconServer).Assembly;
        foreach (var name in asm.GetManifestResourceNames().Where(n => n.StartsWith("icon.") && n.EndsWith(".png")))
        {
            using var s = asm.GetManifestResourceStream(name)!;
            using var m = new MemoryStream();
            s.CopyTo(m);
            Offer(name[5..^4], m.ToArray(), Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(m.ToArray()))[..8]);
        }
        _listener = new TcpListener(bind, port);
        try { _listener.Start(); }
        catch (SocketException) // taken, for example by a second server: any free port will do
        {
            _listener = new TcpListener(bind, 0);
            _listener.Start();
        }
        _ = AcceptAsync();
        _web = web.Trim();
        WebChecked = _web.Length == 0;
        if (!WebChecked) _ = CheckWebAsync();
    }

    private readonly string _web;
    private volatile Client? _webClient;
    private volatile bool _webChecked;
    /// <summary>It is known whether the folder on the web can be used.</summary>
    public bool WebChecked { get => _webChecked; private set => _webChecked = value; }

    private string WebUrl(string file) => _web.Contains("{name}") ? _web.Replace("{name}", file) : $"{_web.TrimEnd('/')}/{file}.png";

    /// <summary>The names the files have on the web (without ".png"), with their content.</summary>
    public IEnumerable<(string File, byte[] Body)> WebFiles => _files.Where(f => f.Value.Name != Probe).Select(f => (f.Key, f.Value.Body));

    /// <summary>A picture that is missing would leave a hole in the box, and nobody tells us: so all of them are fetched once.</summary>
    private async Task CheckWebAsync()
    {
        try
        {
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15) };
            var bad = (await Task.WhenAll(WebFiles.Select(async f =>
            {
                try { return (await http.GetByteArrayAsync(WebUrl(f.File), _stop.Token)).AsSpan().SequenceEqual(f.Body) ? null : f.File + " is another picture"; }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or UriFormatException) { return $"{f.File}: {ex.Message}"; }
            }))).Where(b => b is not null).ToList();
            if (bad.Count == 0) _webClient = new Client(this, "", web: true) { Works = true };
            _log(bad.Count == 0 ? "friends on the internet get the pictures from the web" : $"the pictures on the web can't be used ({bad.Count} wrong or missing, {bad[0]}): friends on the internet see the game's own");
        }
        finally { WebChecked = true; }
    }

    private void Offer(string name, byte[] body, string mark)
    {
        _address[name] = $"{name}-{mark}";
        _files[$"{name}-{mark}"] = (name, body);
    }

    /// <summary>The pictures for a player at this address ("192.168.1.20:27005"); null if their PC can't get them.</summary>
    public Client? For(string? playerAddress)
    {
        var ip = Lead.AddressOf(playerAddress);
        if (ip is not null && IPAddress.IsLoopback(ip)) ip = IPAddress.Loopback;
        else if (_webClient is { } fromWeb) return fromWeb;
        else if (!_friends || ip is not { AddressFamily: AddressFamily.InterNetwork }) return null;
        if (_clients.TryGetValue(ip, out var known)) return known;
        try
        {
            // which of this PC's addresses leads to them (nothing is sent)
            using var route = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            route.Connect(ip, 9);
            return _clients.GetOrAdd(ip, new Client(this, ((IPEndPoint)route.LocalEndPoint!).Address.ToString()));
        }
        catch (SocketException) { return null; }
    }

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_stop.Token); }
            catch (Exception) when (_stop.IsCancellationRequested) { return; }
            catch (SocketException) { continue; }
            _ = ServeAsync(client);
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using var c = client;
        if (c.Client.RemoteEndPoint is not IPEndPoint from || !_clients.TryGetValue(from.Address, out var player)) return; // nobody on the server
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        timeout.CancelAfter(5000);
        try
        {
            var stream = c.GetStream();
            var buf = new byte[4096];
            int n = 0;
            while (n < buf.Length && !Encoding.ASCII.GetString(buf, 0, n).Contains("\r\n\r\n"))
            {
                int got = await stream.ReadAsync(buf.AsMemory(n), timeout.Token);
                if (got == 0) break;
                n += got;
            }
            var first = Encoding.ASCII.GetString(buf, 0, n).Split("\r\n")[0].Split(' ');
            bool head = first[0] == "HEAD";
            var name = first.Length >= 2 && (head || first[0] == "GET") ? first[1].Split('?')[0].TrimStart('/') : "";
            name = name.EndsWith(".png") ? name[..^4] : "";
            bool found = _files.TryGetValue(name, out var file);
            var body = file.Body ?? [];
            name = file.Name ?? name;
            var header = $"HTTP/1.1 {(found ? "200 OK" : "404 Not Found")}\r\nContent-Type: image/png\r\nContent-Length: {body.Length}\r\n" +
                         "Cache-Control: max-age=3600\r\nConnection: close\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(header), timeout.Token);
            if (!head) await stream.WriteAsync(body, timeout.Token);
            if (!found) return;
            if (name == Probe) player.Works = true;
            lock (player.Asked) if (!player.Asked.Add(name)) return;
            _log($"{(IPAddress.IsLoopback(from.Address) ? "the game on this PC" : "a friend's game")} loaded the picture \"{name}\"");
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
    }
}
