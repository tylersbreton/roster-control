using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace RosterControl.Integrations;

/// <summary>
/// Serves the stream overlays to OBS Browser Sources: a small read-only HTTP server on this PC (or, when allowed, the
/// local network). Every address starts with a random key (<c>/k/{key}/{overlay id}</c>), so only someone given the link
/// can load an overlay; an overlay that isn't published (one the streamer removed) isn't found. A page gets its data as server-sent events (<c>…/events</c>): the latest state at once, then each
/// change. Only GET, one short request per connection (events stay open), nothing is written or run.
/// </summary>
public sealed class OverlayServer : IDisposable
{
    private const int MaxRequestBytes = 8 * 1024;
    private const int MaxEventClients = 32;
    private static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(15);

    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<string, string> _states = new();
    private readonly ConcurrentDictionary<string, string> _pages = new();
    private readonly ConcurrentDictionary<EventClient, byte> _clients = new();
    private readonly object _gate = new();
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private string _key = "";

    public OverlayServer(ILogger? logger = null) => _logger = logger ?? NullLogger.Instance;

    public bool IsRunning { get; private set; }
    public int Port { get; private set; }
    public bool AllowsNetwork { get; private set; }

    /// <summary>How many overlay pages are connected now (OBS sources, browser tabs).</summary>
    public int Connected => _clients.Count;

    /// <summary>Raised (on a worker thread) when <see cref="Connected"/> changes.</summary>
    public event Action? ConnectionsChanged;

    /// <summary>Starts listening (restarting with the new settings if it was). Throws <see cref="SocketException"/> when the port is taken.</summary>
    public void Start(int port, bool allowNetwork, string key)
    {
        lock (_gate)
        {
            StopLocked();
            var listener = new TcpListener(allowNetwork ? IPAddress.Any : IPAddress.Loopback, port);
            listener.Server.ExclusiveAddressUse = true;
            listener.Start();
            _listener = listener;
            _cts = new CancellationTokenSource();
            _key = key;
            Port = port;
            AllowsNetwork = allowNetwork;
            IsRunning = true;
            _ = AcceptLoopAsync(listener, _cts.Token);
            _logger.LogInformation("Overlay server on port {Port} ({Scope})", port, allowNetwork ? "local network" : "this PC only");
        }
    }

    public void Stop()
    {
        lock (_gate) StopLocked();
    }

    private void StopLocked()
    {
        if (!IsRunning) return;
        IsRunning = false;
        _cts?.Cancel();
        try { _listener?.Stop(); } catch (SocketException) { }
        _listener = null;
        foreach (var client in _clients.Keys) client.Close();
        _clients.Clear();
        ConnectionsChanged?.Invoke();
    }

    public void Dispose() => Stop();

    /// <summary>
    /// An overlay's latest state (JSON), sent to its pages now and to each page that connects later. <paramref name="page"/>:
    /// the page its link serves (<see cref="Pages"/>): the overlay page, or the live dashboard's.
    /// </summary>
    public void Publish(string overlay, string json, string page = Pages.Overlay)
    {
        _pages[overlay] = page;
        if (_states.TryGetValue(overlay, out var current) && current == json) return;
        _states[overlay] = json;
        foreach (var client in _clients.Keys.Where(c => c.Overlay == overlay)) _ = client.SendAsync(json);
    }

    /// <summary>Only these overlays stay: the others' links stop working and their open pages are told they were removed.</summary>
    public void Retain(IReadOnlyCollection<string> overlays)
    {
        foreach (var gone in _states.Keys.Where(k => !overlays.Contains(k)).ToList())
        {
            _states.TryRemove(gone, out _);
            _pages.TryRemove(gone, out _);
            foreach (var client in _clients.Keys.Where(c => c.Overlay == gone))
                _ = client.SendAsync("{\"removed\":true}").ContinueWith(_ => client.Close(), TaskScheduler.Default);
        }
    }

    /// <summary>The address of an overlay on <paramref name="host"/> (127.0.0.1, or this PC's address on the network).</summary>
    public static string Address(string host, int port, string key, string overlay) => $"http://{host}:{port}/k/{key}/{overlay}";

    /// <summary>This PC's name on the network (as other PCs can look it up), or null when it has none usable in a link.</summary>
    public static string? MachineName()
    {
        try
        {
            var name = System.Net.Dns.GetHostName();
            return name.Length > 0 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.') ? name : null;
        }
        catch (SocketException)
        {
            return null;
        }
    }

    /// <summary>This PC's IPv4 addresses on its local networks (up, not loopback, with a gateway first), for links from another PC.</summary>
    public static IReadOnlyList<string> NetworkAddresses()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .Select(n => (Props: n.GetIPProperties(), n))
                .OrderByDescending(x => x.Props.GatewayAddresses.Any(g => !g.Address.Equals(IPAddress.Any)))
                .SelectMany(x => x.Props.UnicastAddresses.Select(a => a.Address))
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a) && !a.ToString().StartsWith("169.254.", StringComparison.Ordinal))
                .Select(a => a.ToString()).Distinct().ToList();
        }
        catch (NetworkInformationException)
        {
            return [];
        }
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                return;
            }
            _ = HandleAsync(client, ct);
        }
    }

    private async Task HandleAsync(TcpClient client, CancellationToken ct)
    {
        var keep = false;
        try
        {
            client.NoDelay = true;
            var stream = client.GetStream();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            var request = await ReadRequestAsync(stream, timeout.Token).ConfigureAwait(false);
            if (request is null) return;
            var (method, path) = request.Value;
            if (method != "GET" && method != "HEAD")
            {
                await WriteAsync(stream, 405, "text/plain", "Only GET"u8.ToArray(), method == "HEAD", ct).ConfigureAwait(false);
                return;
            }
            var route = Route(path, _key, _states.ContainsKey);
            switch (route)
            {
                case { Kind: RouteKind.Page, Overlay: { } page }:
                    await WriteAsync(stream, 200, "text/html; charset=utf-8", Page(_pages.GetValueOrDefault(page) ?? Pages.Overlay), method == "HEAD", ct).ConfigureAwait(false);
                    break;
                case { Kind: RouteKind.Events, Overlay: { } overlay } when _clients.Count < MaxEventClients:
                    keep = true;
                    _ = ServeEventsAsync(client, stream, overlay, ct);
                    break;
                case { Kind: RouteKind.Emblem, Overlay: { } tier } when Emblem(tier) is { } png:
                    await WriteAsync(stream, 200, "image/png", png, method == "HEAD", ct, cache: true).ConfigureAwait(false);
                    break;
                default:
                    await WriteAsync(stream, 404, "text/plain", "Not found"u8.ToArray(), method == "HEAD", ct).ConfigureAwait(false);
                    break;
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Overlay request failed");
        }
        finally
        {
            if (!keep) client.Dispose();
        }
    }

    private async Task ServeEventsAsync(TcpClient tcp, NetworkStream stream, string overlay, CancellationToken ct)
    {
        var client = new EventClient(tcp, stream, overlay);
        _clients[client] = 0;
        ConnectionsChanged?.Invoke();
        try
        {
            var head = "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream; charset=utf-8\r\nCache-Control: no-store\r\nConnection: keep-alive\r\nX-Content-Type-Options: nosniff\r\n\r\n";
            await client.WriteRawAsync(Encoding.ASCII.GetBytes(head + "retry: 3000\n\n")).ConfigureAwait(false);
            if (_states.TryGetValue(overlay, out var json)) await client.SendAsync(json).ConfigureAwait(false);
            while (!ct.IsCancellationRequested && client.IsOpen)
            {
                await Task.Delay(Heartbeat, ct).ConfigureAwait(false);
                await client.WriteRawAsync(": ping\n\n"u8.ToArray()).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
        }
        finally
        {
            _clients.TryRemove(client, out _);
            client.Close();
            ConnectionsChanged?.Invoke();
        }
    }

    internal enum RouteKind { None, Page, Events, Emblem }

    internal readonly record struct RouteMatch(RouteKind Kind, string? Overlay);

    /// <summary>
    /// What a path asks for: /k/{key}/{overlay}, /k/{key}/{overlay}/events or /k/{key}/emblem/{tier}.png. The key must
    /// match, and the overlay be one that's published (<paramref name="known"/>).
    /// </summary>
    internal static RouteMatch Route(string path, string key, Func<string, bool> known)
    {
        var query = path.IndexOf('?');
        if (query >= 0) path = path[..query];
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3 || parts[0] != "k" || key.Length == 0 || !FixedTimeEquals(parts[1], key)) return default;
        var overlay = Core.Rules.OverlayIds.IsValid(parts[2]) && known(parts[2]) ? parts[2] : null;
        if (parts.Length == 3 && overlay is not null) return new(RouteKind.Page, overlay);
        if (parts.Length == 4 && overlay is not null && parts[3] == "events") return new(RouteKind.Events, overlay);
        if (parts.Length == 4 && parts[2] == "emblem" && parts[3].EndsWith(".png", StringComparison.Ordinal))
            return new(RouteKind.Emblem, parts[3][..^4]);
        return default;
    }

    private static bool FixedTimeEquals(string a, string b) =>
        System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    /// <summary>The request line's method and path; null when it isn't a complete HTTP request within the limits.</summary>
    private static async Task<(string Method, string Path)?> ReadRequestAsync(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[MaxRequestBytes];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(length), ct).ConfigureAwait(false);
            if (read == 0) return null;
            length += read;
            if (buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8) >= 0) break;
        }
        var text = Encoding.ASCII.GetString(buffer, 0, length);
        var line = text[..Math.Max(0, text.IndexOf("\r\n", StringComparison.Ordinal))].Split(' ');
        return line.Length == 3 && line[2].StartsWith("HTTP/1.", StringComparison.Ordinal) ? (line[0], line[1]) : null;
    }

    private static async Task WriteAsync(NetworkStream stream, int status, string type, byte[] body, bool headOnly, CancellationToken ct, bool cache = false)
    {
        var reason = status switch { 200 => "OK", 404 => "Not Found", 405 => "Method Not Allowed", _ => "Error" };
        var head = $"HTTP/1.1 {status} {reason}\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\nCache-Control: {(cache ? "max-age=86400" : "no-store")}\r\n" +
                   "X-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), ct).ConfigureAwait(false);
        if (!headOnly) await stream.WriteAsync(body, ct).ConfigureAwait(false);
    }

    private static readonly ConcurrentDictionary<string, byte[]> PageFiles = new();
    private static readonly ConcurrentDictionary<string, byte[]?> Emblems = new();

    /// <summary>The pages a link can serve.</summary>
    public static class Pages
    {
        /// <summary>Every overlay is the same page: it draws what its data says.</summary>
        public const string Overlay = "overlay";

        /// <summary>The live dashboard: a full screen of charts for another screen.</summary>
        public const string Dashboard = "dashboard";
    }

    /// <summary>A page's HTML (<see cref="Pages"/>).</summary>
    internal static byte[] Page(string page) => PageFiles.GetOrAdd(page is Pages.Dashboard ? Pages.Dashboard : Pages.Overlay,
        p => Resource(p + ".html") ?? "<!doctype html><title>Overlay</title>"u8.ToArray());

    /// <summary>A ranked emblem (Riot's, from its developer site, trimmed and scaled to 320 px): iron … challenger; null for an unknown tier.</summary>
    public static byte[]? Emblem(string tier) =>
        tier.All(char.IsAsciiLetterLower) ? Emblems.GetOrAdd(tier, t => Resource($"emblems.{t}.png")) : null;

    private static byte[]? Resource(string name)
    {
        var assembly = typeof(OverlayServer).Assembly;
        using var stream = assembly.GetManifestResourceStream($"RosterControl.Integrations.Overlays.{name}");
        if (stream is null) return null;
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    /// <summary>One connected overlay page, receiving events. Writes are one at a time.</summary>
    private sealed class EventClient(TcpClient tcp, NetworkStream stream, string overlay)
    {
        private readonly SemaphoreSlim _write = new(1, 1);
        public string Overlay { get; } = overlay;
        public bool IsOpen { get; private set; } = true;

        public Task SendAsync(string json) => WriteRawAsync(Encoding.UTF8.GetBytes("data: " + json.Replace("\n", "", StringComparison.Ordinal) + "\n\n"));

        public async Task WriteRawAsync(byte[] bytes)
        {
            if (!IsOpen) return;
            await _write.WaitAsync().ConfigureAwait(false);
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await stream.WriteAsync(bytes, timeout.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
            {
                Close();
            }
            finally
            {
                _write.Release();
            }
        }

        public void Close()
        {
            IsOpen = false;
            try { tcp.Dispose(); } catch (ObjectDisposedException) { }
        }
    }
}
