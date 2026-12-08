using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RosterControl.Core.Rules;

namespace RosterControl.LeagueClient;

/// <summary>Where the client's local API listens and its password, from the "lockfile" it writes while running.</summary>
public sealed record LcuEndpoint(int Port, string Password);

/// <summary>Finds the running League client's lockfile.</summary>
public static partial class Lockfile
{
    /// <summary>"LeagueClient:pid:port:password:https" → the port and password.</summary>
    public static LcuEndpoint? Parse(string? text)
    {
        var parts = text?.Trim().Split(':');
        return parts is { Length: >= 5 } && int.TryParse(parts[2], out var port) && port is > 0 and < 65536 && parts[3].Length > 0
            ? new LcuEndpoint(port, parts[3])
            : null;
    }

    /// <summary>Folders the lockfile can be in: the running client's own folder first, then where Riot says League is installed, then the default.</summary>
    public static IEnumerable<string> Folders()
    {
        foreach (var name in new[] { "LeagueClientUx", "LeagueClient" })
        {
            Process[] processes;
            try
            {
                processes = Process.GetProcessesByName(name);
            }
            catch (InvalidOperationException)
            {
                continue;
            }
            foreach (var p in processes)
            {
                string? folder = null;
                try
                {
                    folder = Path.GetDirectoryName(p.MainModule?.FileName);
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException)
                {
                    // Not allowed to read its path (a different user, or elevated): the other places are still tried.
                }
                finally
                {
                    p.Dispose();
                }
                if (folder is not null) yield return folder;
            }
        }
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var settings = Path.Combine(programData, "Riot Games", "Metadata", "league_of_legends.live", "league_of_legends.live.product_settings.yaml");
        string? installed = null;
        try
        {
            if (File.Exists(settings) && InstallPath().Match(File.ReadAllText(settings)) is { Success: true } m)
                installed = m.Groups[1].Value.Replace('/', Path.DirectorySeparatorChar);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        if (installed is not null) yield return installed;
        yield return @"C:\Riot Games\League of Legends";
    }

    /// <summary>The lockfile's text (the client keeps it open, so it's read with sharing), or null.</summary>
    public static string? Read(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    [GeneratedRegex("""product_install_full_path:\s*"([^"]+)"$""", RegexOptions.Multiline)]
    private static partial Regex InstallPath();
}

/// <summary>
/// Watches the League client for champ select while it's turned on: once a second during champ select, every few
/// seconds otherwise, a GET of the client's local API on 127.0.0.1. Read only: it never sends anything that changes
/// the client. Only Summoner's Rift drafts count (the game flow's map and mode are checked once per champ select):
/// ARAM, arcade modes, Arena and the rest are ignored. <see cref="Changed"/> is raised (on a background thread) when
/// what the Draft page shows changes, and with null when champ select ends or the client closes.
/// </summary>
/// <remarks>
/// Off is off: until <see cref="Start"/> and after <see cref="Stop"/>, nothing looks for the client's process or
/// lockfile and nothing connects to its port. <see cref="Stop"/> cancels the loop, including a request under way, and
/// the loop closes its connection as it ends.
/// </remarks>
public sealed class LeagueClientWatcher : IDisposable
{
    private readonly ILogger _logger;
    private readonly object _gate = new();
    private CancellationTokenSource? _cts;
    private bool _stopped;
    private int _sessions;
    private string? _signature;

    public LeagueClientWatcher(ILogger<LeagueClientWatcher>? logger = null) => _logger = (ILogger?)logger ?? NullLogger.Instance;

    /// <summary>The champ select now, or null when there's none (or the client isn't running).</summary>
    public ChampSelectState? Current { get; private set; }

    public bool IsRunning
    {
        get
        {
            lock (_gate) return _cts is not null;
        }
    }

    /// <summary>The loop while it runs (tests wait for it to end after <see cref="Stop"/>).</summary>
    internal Task? Loop { get; private set; }

    public event Action<ChampSelectState?>? Changed;

    /// <summary>A game just ended (the client's game flow reached its end-of-game screen): new games can be fetched.</summary>
    public event Action? GameEnded;

    /// <summary>The client's game flow phase last seen outside champ select ("InProgress", "EndOfGame"…).</summary>
    private string? _phase;

    public void Start()
    {
        lock (_gate)
        {
            if (_cts is not null) return;
            _stopped = false;
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            Loop = Task.Run(() => RunAsync(token), CancellationToken.None);
        }
    }

    /// <summary>Stops everything at once: the loop, any request under way, and the connection.</summary>
    public void Stop()
    {
        lock (_gate)
        {
            _stopped = true;
            if (_cts is not null)
            {
                _cts.Cancel();
                _cts.Dispose();
                _cts = null;
            }
        }
        Publish(null);
    }

    public void Dispose() => Stop();

    private async Task RunAsync(CancellationToken ct)
    {
        _logger.LogInformation("League client sync on");
        Connection? connection = null;
        // Summoner's Rift (true) or another map or mode (false) for the champ select under way; null: not checked yet.
        bool? rift = null;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var delay = TimeSpan.FromSeconds(5);
                try
                {
                    if (connection is null || !connection.StillValid())
                    {
                        connection?.Dispose();
                        connection = Connection.Find(ct);
                        if (connection is not null) _logger.LogInformation("Found the League client");
                    }
                    if (connection is null)
                    {
                        rift = null;
                        Publish(null);
                    }
                    else
                    {
                        using var response = await connection.Http.GetAsync("lol-champ-select/v1/session", ct);
                        if (response.IsSuccessStatusCode)
                        {
                            var session = await response.Content.ReadAsStringAsync(ct);
                            rift ??= await IsSummonersRiftAsync(connection.Http, ct);
                            Publish(rift == true ? ChampSelectParser.Parse(session) : null);
                            delay = TimeSpan.FromSeconds(rift is null ? 2 : 1);
                        }
                        else
                        {
                            // 404: no champ select. The next one is checked for its map and mode again.
                            rift = null;
                            Publish(null);
                            delay = TimeSpan.FromSeconds(response.StatusCode == HttpStatusCode.NotFound ? 2 : 3);
                            await CheckGameEndAsync(connection.Http, ct);
                        }
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or ObjectDisposedException)
                {
                    // The client closed or is restarting: look for its lockfile again.
                    _logger.LogDebug(ex, "League client not reachable");
                    connection?.Dispose();
                    connection = null;
                    rift = null;
                    Publish(null);
                }
                try
                {
                    await Task.Delay(delay, ct);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
        finally
        {
            connection?.Dispose();
            _logger.LogInformation("League client sync off");
        }
    }

    /// <summary>Raises <see cref="GameEnded"/> when the game flow moves on to its end-of-game screen.</summary>
    private async Task CheckGameEndAsync(HttpClient http, CancellationToken ct)
    {
        using var response = await http.GetAsync("lol-gameflow/v1/gameflow-phase", ct);
        var phase = response.IsSuccessStatusCode ? (await response.Content.ReadAsStringAsync(ct)).Trim().Trim('"') : null;
        var ended = IsGameEnd(_phase, phase);
        _phase = phase;
        bool stopped;
        lock (_gate) stopped = _stopped;
        if (ended && !stopped) GameEnded?.Invoke();
    }

    /// <summary>The phase just became "EndOfGame" (once per game, not on every poll of the end screen).</summary>
    internal static bool IsGameEnd(string? previous, string? phase) => phase == "EndOfGame" && previous != "EndOfGame";

    /// <summary>Whether the game being drafted is on Summoner's Rift in its classic mode; null when the client didn't say.</summary>
    private static async Task<bool?> IsSummonersRiftAsync(HttpClient http, CancellationToken ct)
    {
        using var response = await http.GetAsync("lol-gameflow/v1/session", ct);
        if (!response.IsSuccessStatusCode) return null;
        return ChampSelectParser.IsSummonersRift(await response.Content.ReadAsStringAsync(ct));
    }

    /// <summary>A connection to the running client, found through its lockfile. Only the loop uses it.</summary>
    private sealed class Connection : IDisposable
    {
        private readonly string _lockfile;
        private readonly LcuEndpoint _endpoint;

        private Connection(string lockfile, LcuEndpoint endpoint)
        {
            _lockfile = lockfile;
            _endpoint = endpoint;
            // The client's certificate is its own (self-signed); the connection only ever goes to this PC.
            var handler = new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(2) };
            handler.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true;
            Http = new HttpClient(handler) { BaseAddress = new Uri($"https://127.0.0.1:{endpoint.Port}/"), Timeout = TimeSpan.FromSeconds(4) };
            Http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes("riot:" + endpoint.Password)));
            Http.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        }

        public HttpClient Http { get; }

        /// <summary>The lockfile still names this port and password (a restarted client writes a new one).</summary>
        public bool StillValid() => Lockfile.Parse(Lockfile.Read(_lockfile)) == _endpoint;

        public static Connection? Find(CancellationToken ct)
        {
            foreach (var folder in Lockfile.Folders().Distinct(StringComparer.OrdinalIgnoreCase))
            {
                ct.ThrowIfCancellationRequested();
                var path = Path.Combine(folder, "lockfile");
                if (Lockfile.Parse(Lockfile.Read(path)) is { } endpoint) return new Connection(path, endpoint);
            }
            return null;
        }

        public void Dispose() => Http.Dispose();
    }

    /// <summary>Numbers each new champ select and raises <see cref="Changed"/> when the state shown changes.</summary>
    internal void Publish(ChampSelectState? parsed)
    {
        ChampSelectState? next;
        lock (_gate)
        {
            if (parsed is not null && _stopped) return; // a poll that finished after Stop
            if (parsed is not null && Current is null) _sessions++;
            next = parsed is null ? null : parsed with { Session = _sessions };
            var signature = next?.Signature;
            if (signature == _signature) return;
            _signature = signature;
            Current = next;
        }
        Changed?.Invoke(next);
    }
}
