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
        // One look at the running processes for both names (each GetProcessesByName lists them all: this runs every few
        // seconds while the client is closed). LeagueClientUx's folders come first, as before.
        Process[] processes;
        try
        {
            processes = Process.GetProcesses();
        }
        catch (InvalidOperationException)
        {
            processes = [];
        }
        var found = new List<(int Order, Process Process)>();
        foreach (var p in processes)
        {
            var order = ProcessOrder(p);
            if (order >= 0) found.Add((order, p));
            else p.Dispose();
        }
        foreach (var (_, p) in found.OrderBy(f => f.Order))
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
        if (InstalledFolder() is { } installed) yield return installed;
        yield return @"C:\Riot Games\League of Legends";
    }

    /// <summary>0 for LeagueClientUx, 1 for LeagueClient (looked for in that order, like GetProcessesByName), -1 otherwise.</summary>
    private static int ProcessOrder(Process p)
    {
        try
        {
            return p.ProcessName switch
            {
                "LeagueClientUx" => 0,
                "LeagueClient" => 1,
                _ => -1,
            };
        }
        catch (InvalidOperationException)
        {
            return -1; // exited meanwhile
        }
    }

    private static readonly object InstalledGate = new();
    private static (DateTime WrittenAt, string? Folder)? _installed;

    /// <summary>Where Riot's settings say League is installed: the file is read again only when it changes.</summary>
    private static string? InstalledFolder()
    {
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var settings = Path.Combine(programData, "Riot Games", "Metadata", "league_of_legends.live", "league_of_legends.live.product_settings.yaml");
        try
        {
            var file = new FileInfo(settings);
            if (!file.Exists) return null;
            lock (InstalledGate)
            {
                if (_installed is { } known && known.WrittenAt == file.LastWriteTimeUtc) return known.Folder;
                var folder = InstallPath().Match(File.ReadAllText(settings)) is { Success: true } m ? m.Groups[1].Value.Replace('/', Path.DirectorySeparatorChar) : null;
                _installed = (file.LastWriteTimeUtc, folder);
                return folder;
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        return null;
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
/// Watches the League client for the items turned on (<see cref="LeagueClientFeatures"/>): once a second during champ
/// select, every few seconds otherwise, a GET of the client's local API on 127.0.0.1. Read only: it never sends
/// anything that changes the client. Each item reads only its own endpoints: Draft sync the champ select session (only
/// Summoner's Rift drafts count: the game flow's map and mode are checked once per champ select); after a game and
/// your champion the game flow phase, then the end-of-game screen or the game's session. <see cref="Changed"/> is
/// raised (on a background thread) when what the Draft page shows changes, and with null when champ select ends, the
/// client closes or Draft sync is turned off.
/// </summary>
/// <remarks>
/// Off is off: with no item on (before <see cref="SetFeatures"/>, after <see cref="Stop"/> or
/// <c>SetFeatures(None)</c>), nothing looks for the client's process or lockfile and nothing connects to its port.
/// Stopping cancels the loop, including a request under way, and the loop closes its connection as it ends.
/// </remarks>
public sealed class LeagueClientWatcher : IDisposable
{
    private readonly ILogger _logger;
    private readonly Func<CancellationToken, ClientConnection?> _find;
    private readonly object _gate = new();
    private CancellationTokenSource? _cts;
    private bool _stopped;
    private LeagueClientFeatures _features;
    private int _sessions;
    private string? _signature;

    public LeagueClientWatcher(ILogger<LeagueClientWatcher>? logger = null) : this(logger, ClientConnection.Find)
    {
    }

    /// <param name="find">Finds the client (tests: a fake one). Called only while an item is on.</param>
    internal LeagueClientWatcher(ILogger<LeagueClientWatcher>? logger, Func<CancellationToken, ClientConnection?> find)
    {
        _logger = (ILogger?)logger ?? NullLogger.Instance;
        _find = find;
    }

    /// <summary>The items being read now (<see cref="LeagueClientFeatures.None"/>: stopped).</summary>
    public LeagueClientFeatures Features
    {
        get
        {
            lock (_gate) return _features;
        }
    }

    /// <summary>Waits are multiplied by this (tests make the loop fast).</summary>
    internal double Pace { get; set; } = 1;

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

    /// <summary>
    /// The result of the game that just ended, as the client's end-of-game screen shows it (for the stream overlay's
    /// counter, before Riot's match data has the game). Not raised when the client doesn't say.
    /// </summary>
    public event Action<ClientGameResult>? GameFinished;

    /// <summary>The client's game flow phase last seen outside champ select ("InProgress", "EndOfGame"…).</summary>
    private string? _phase;

    /// <summary>The champion you're playing in the game under way (the stream overlays), or null outside a game.</summary>
    public InGameChampion? InGame { get; private set; }

    /// <summary>Raised (on a background thread) when <see cref="InGame"/> changes: a game started or ended.</summary>
    public event Action<InGameChampion?>? InGameChanged;

    /// <summary>Your champion and skin in the last champ select (any map or mode), for when the game's session doesn't say.</summary>
    private (int Champion, int SkinId)? _lastPick;

    /// <summary>The player's PUUID on this client (from lol-summoner), found once per connection.</summary>
    private string? _puuid;

    /// <summary>Tries to read the champion in this game so far (a few, while the client is still loading it).</summary>
    private int _inGameTries;

    /// <summary>Game flow phases while a game is on.</summary>
    internal static bool IsInGame(string? phase) => phase is "GameStart" or "InProgress" or "Reconnect";

    /// <summary>Reads every item (Draft sync, after a game, your champion).</summary>
    public void Start() => SetFeatures(LeagueClientFeatures.All);

    /// <summary>
    /// Reads only <paramref name="features"/> from now on. None stops everything, as <see cref="Stop"/>. An item turned off
    /// clears what it showed (the champ select, your champion) at once.
    /// </summary>
    public void SetFeatures(LeagueClientFeatures features)
    {
        features &= LeagueClientFeatures.All;
        if (features == LeagueClientFeatures.None)
        {
            Stop();
            return;
        }
        LeagueClientFeatures dropped;
        lock (_gate)
        {
            dropped = _features & ~features;
            _features = features;
            if (_cts is null)
            {
                _stopped = false;
                _cts = new CancellationTokenSource();
                var token = _cts.Token;
                Loop = Task.Run(() => RunAsync(token), CancellationToken.None);
            }
        }
        if (dropped.HasFlag(LeagueClientFeatures.Draft)) Publish(null);
        if (dropped.HasFlag(LeagueClientFeatures.InGame)) PublishInGame(null);
    }

    /// <summary>Stops everything at once: the loop, any request under way, and the connection.</summary>
    public void Stop()
    {
        lock (_gate)
        {
            _stopped = true;
            _features = LeagueClientFeatures.None;
            if (_cts is not null)
            {
                _cts.Cancel();
                _cts.Dispose();
                _cts = null;
            }
        }
        Publish(null);
        PublishInGame(null);
    }

    private bool Reads(LeagueClientFeatures feature)
    {
        lock (_gate) return !_stopped && (_features & feature) != 0;
    }

    private Task Wait(TimeSpan delay, CancellationToken ct) => Task.Delay(TimeSpan.FromMilliseconds(delay.TotalMilliseconds * Pace), ct);

    public void Dispose() => Stop();

    private async Task RunAsync(CancellationToken ct)
    {
        _logger.LogInformation("League client sync on ({Features})", Features);
        ClientConnection? connection = null;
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
                        connection = _find(ct);
                        _puuid = null;
                        if (connection is not null) _logger.LogInformation("Found the League client");
                    }
                    if (connection is null)
                    {
                        rift = null;
                        Publish(null);
                        PublishInGame(null);
                    }
                    else
                    {
                        var inChampSelect = false;
                        if (Reads(LeagueClientFeatures.Draft))
                        {
                            using var response = await connection.Http.GetAsync("lol-champ-select/v1/session", ct);
                            if (response.IsSuccessStatusCode)
                            {
                                inChampSelect = true;
                                var session = await response.Content.ReadAsStringAsync(ct);
                                _lastPick = ChampSelectParser.LocalPick(session) ?? _lastPick;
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
                            }
                        }
                        else
                        {
                            rift = null;
                            _lastPick = null;
                            delay = TimeSpan.FromSeconds(2);
                        }
                        // The game flow only for the items that need it (not while Draft sync follows a champ select).
                        if (!inChampSelect && Reads(LeagueClientFeatures.AfterGame | LeagueClientFeatures.InGame))
                            await CheckGameFlowAsync(connection.Http, ct);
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
                    PublishInGame(null);
                }
                try
                {
                    await Wait(delay, ct);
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

    /// <summary>
    /// The game flow phase: your champion as a game starts (your champion item), and <see cref="GameEnded"/> with the
    /// end-of-game screen's result as it ends (the after-a-game item).
    /// </summary>
    private async Task CheckGameFlowAsync(HttpClient http, CancellationToken ct)
    {
        using var response = await http.GetAsync("lol-gameflow/v1/gameflow-phase", ct);
        var phase = response.IsSuccessStatusCode ? (await response.Content.ReadAsStringAsync(ct)).Trim().Trim('"') : null;
        var ended = IsGameEnd(_phase, phase);
        _phase = phase;
        if (Reads(LeagueClientFeatures.InGame)) await CheckInGameAsync(http, phase, ct);
        else
        {
            _inGameTries = 0;
            PublishInGame(null);
        }
        if (!ended || !Reads(LeagueClientFeatures.AfterGame)) return;
        GameEnded?.Invoke();
        try
        {
            using var eog = await http.GetAsync("lol-end-of-game/v1/eog-stats-block", ct);
            using var session = await http.GetAsync("lol-gameflow/v1/session", ct);
            var result = ParseEndOfGame(eog.IsSuccessStatusCode ? await eog.Content.ReadAsStringAsync(ct) : null,
                session.IsSuccessStatusCode ? await session.Content.ReadAsStringAsync(ct) : null, DateTimeOffset.UtcNow);
            if (result is not null) GameFinished?.Invoke(result);
            else _logger.LogInformation("The end-of-game screen didn't give a result");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            _logger.LogDebug(ex, "Couldn't read the end-of-game screen");
        }
    }

    /// <summary>Reads the champion you're playing as a game starts (once it's known), and forgets it as the game ends.</summary>
    private async Task CheckInGameAsync(HttpClient http, string? phase, CancellationToken ct)
    {
        if (!IsInGame(phase))
        {
            _inGameTries = 0;
            // Between games: the next game's champion comes from its own champ select or session.
            if (phase is not null && phase != "ChampSelect") _lastPick = null;
            PublishInGame(null);
            return;
        }
        if (InGame is not null || _inGameTries >= 5) return;
        _inGameTries++;
        try
        {
            if (_puuid is null)
            {
                using var me = await http.GetAsync("lol-summoner/v1/current-summoner", ct);
                if (me.IsSuccessStatusCode) _puuid = ParsePuuid(await me.Content.ReadAsStringAsync(ct));
            }
            using var session = await http.GetAsync("lol-gameflow/v1/session", ct);
            var json = session.IsSuccessStatusCode ? await session.Content.ReadAsStringAsync(ct) : null;
            var champion = ParseInGame(json, _puuid, _lastPick);
            if (champion is not null) _logger.LogInformation("In a game as champion {Champion}", champion.ChampionKey);
            PublishInGame(champion);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            _logger.LogDebug(ex, "Couldn't read the game's champion");
        }
    }

    /// <summary>The "puuid" of lol-summoner/v1/current-summoner, or null.</summary>
    internal static string? ParsePuuid(string? json)
    {
        try
        {
            if (string.IsNullOrEmpty(json)) return null;
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object && doc.RootElement.TryGetProperty("puuid", out var p)
                && p.GetString() is { Length: > 0 } puuid ? puuid : null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The champion and skin you're playing, from the game flow session's "playerChampionSelections" (yours by PUUID;
    /// else your team list's champion), falling back to your last champ select pick. Null when neither says.
    /// </summary>
    internal static InGameChampion? ParseInGame(string? sessionJson, string? puuid, (int Champion, int SkinId)? lastPick)
    {
        InGameChampion? FromPick() => lastPick is { Champion: > 0 } p ? new InGameChampion(p.Champion, p.SkinId / 1000 == p.Champion ? p.SkinId % 1000 : 0) : null;
        try
        {
            if (string.IsNullOrEmpty(sessionJson) || string.IsNullOrEmpty(puuid)) return FromPick();
            using var doc = System.Text.Json.JsonDocument.Parse(sessionJson);
            if (!doc.RootElement.TryGetProperty("gameData", out var data) || data.ValueKind != System.Text.Json.JsonValueKind.Object) return FromPick();
            static bool Mine(System.Text.Json.JsonElement e, string puuid) =>
                e.ValueKind == System.Text.Json.JsonValueKind.Object && e.TryGetProperty("puuid", out var p) && p.ValueKind == System.Text.Json.JsonValueKind.String && p.GetString() == puuid;
            static int Int(System.Text.Json.JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.TryGetInt32(out var i) ? i : 0;
            if (data.TryGetProperty("playerChampionSelections", out var picks) && picks.ValueKind == System.Text.Json.JsonValueKind.Array)
                foreach (var pick in picks.EnumerateArray())
                    if (Mine(pick, puuid) && Int(pick, "championId") is var champion and > 0)
                        return new InGameChampion(champion, Math.Max(0, Int(pick, "selectedSkinIndex")));
            foreach (var team in new[] { "teamOne", "teamTwo" })
                if (data.TryGetProperty(team, out var players) && players.ValueKind == System.Text.Json.JsonValueKind.Array)
                    foreach (var player in players.EnumerateArray())
                        if (Mine(player, puuid) && Int(player, "championId") is var champion and > 0)
                            return lastPick is { } p && p.Champion == champion ? FromPick() : new InGameChampion(champion, 0);
            return FromPick();
        }
        catch (System.Text.Json.JsonException)
        {
            return FromPick();
        }
    }

    private void PublishInGame(InGameChampion? champion)
    {
        lock (_gate)
        {
            if (champion is not null && (_stopped || !_features.HasFlag(LeagueClientFeatures.InGame))) return;
            if (champion == InGame) return;
            InGame = champion;
        }
        InGameChanged?.Invoke(champion);
    }

    /// <summary>
    /// The game's id, queue, result and whether it was a remake, from the end-of-game stats (lol-end-of-game) and the game
    /// flow session (lol-gameflow, for the queue). Null when either doesn't say who won or which game it was.
    /// </summary>
    internal static ClientGameResult? ParseEndOfGame(string? eogJson, string? sessionJson, DateTimeOffset now)
    {
        try
        {
            long? gameId = null;
            int queue = 0;
            bool? win = null;
            var remake = false;
            if (!string.IsNullOrEmpty(sessionJson))
            {
                using var session = System.Text.Json.JsonDocument.Parse(sessionJson);
                if (session.RootElement.TryGetProperty("gameData", out var data) && data.ValueKind == System.Text.Json.JsonValueKind.Object)
                {
                    if (data.TryGetProperty("gameId", out var id) && id.TryGetInt64(out var g) && g > 0) gameId = g;
                    if (data.TryGetProperty("queue", out var q) && q.ValueKind == System.Text.Json.JsonValueKind.Object && q.TryGetProperty("id", out var qid) && qid.TryGetInt32(out var qi)) queue = qi;
                }
            }
            if (string.IsNullOrEmpty(eogJson)) return null;
            using var eog = System.Text.Json.JsonDocument.Parse(eogJson);
            var root = eog.RootElement;
            if (root.TryGetProperty("gameId", out var eid) && eid.TryGetInt64(out var e) && e > 0) gameId = e;
            if (queue == 0 && root.TryGetProperty("queueId", out var eq) && eq.TryGetInt32(out var eqi)) queue = eqi;
            if (root.TryGetProperty("gameEndedInEarlySurrender", out var early) && early.ValueKind == System.Text.Json.JsonValueKind.True) remake = true;
            if (root.TryGetProperty("teams", out var teams) && teams.ValueKind == System.Text.Json.JsonValueKind.Array)
                foreach (var team in teams.EnumerateArray())
                    if (team.TryGetProperty("isPlayerTeam", out var mine) && mine.ValueKind == System.Text.Json.JsonValueKind.True
                        && team.TryGetProperty("isWinningTeam", out var won) && won.ValueKind is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False)
                        win = won.GetBoolean();
            // The champion and the line (the last-game overlay shows them before Riot publishes the game): what the screen has.
            int? champion = null, kills = null, deaths = null, assists = null, cs = null, duration = null;
            if (root.TryGetProperty("gameLength", out var length) && length.TryGetInt32(out var seconds) && seconds > 0) duration = seconds;
            if (root.TryGetProperty("localPlayer", out var local) && local.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                if (local.TryGetProperty("championId", out var c) && c.TryGetInt32(out var ci) && ci > 0) champion = ci;
                if (local.TryGetProperty("stats", out var stats) && stats.ValueKind == System.Text.Json.JsonValueKind.Object)
                {
                    int? Stat(string name) => stats.TryGetProperty(name, out var v) && v.TryGetInt32(out var n) ? n : null;
                    if (win is null)
                    {
                        if (Stat("WIN") > 0) win = true;
                        else if (Stat("LOSE") > 0) win = false;
                    }
                    kills = Stat("CHAMPIONS_KILLED");
                    deaths = Stat("NUM_DEATHS");
                    assists = Stat("ASSISTS");
                    if (Stat("MINIONS_KILLED") is { } lane) cs = lane + (Stat("NEUTRAL_MINIONS_KILLED") ?? 0);
                }
            }
            return gameId is { } game && win is { } result
                ? new ClientGameResult(game, queue, result, remake, now, champion, kills, deaths, assists, cs, duration)
                : null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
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

    /// <summary>Numbers each new champ select and raises <see cref="Changed"/> when the state shown changes.</summary>
    internal void Publish(ChampSelectState? parsed)
    {
        ChampSelectState? next;
        lock (_gate)
        {
            // A poll that finished after Stop, or after Draft sync was turned off.
            if (parsed is not null && (_stopped || !_features.HasFlag(LeagueClientFeatures.Draft))) return;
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

/// <summary>A connection to the running client, found through its lockfile. Only the watcher's loop uses it.</summary>
internal sealed class ClientConnection : IDisposable
{
    private readonly Func<bool> _stillValid;

    /// <summary>Tests: a client that answers through <paramref name="http"/>.</summary>
    internal ClientConnection(HttpClient http, Func<bool>? stillValid = null)
    {
        Http = http;
        _stillValid = stillValid ?? (() => true);
    }

    private ClientConnection(string lockfile, LcuEndpoint endpoint)
    {
        _stillValid = () => Lockfile.Parse(Lockfile.Read(lockfile)) == endpoint;
        // The client's certificate is its own (self-signed); the connection only ever goes to this PC.
        var handler = new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(2) };
        handler.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true;
        Http = new HttpClient(handler) { BaseAddress = new Uri($"https://127.0.0.1:{endpoint.Port}/"), Timeout = TimeSpan.FromSeconds(4) };
        Http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes("riot:" + endpoint.Password)));
        Http.DefaultRequestHeaders.Accept.ParseAdd("application/json");
    }

    public HttpClient Http { get; }

    /// <summary>The lockfile still names this port and password (a restarted client writes a new one).</summary>
    public bool StillValid() => _stillValid();

    public static ClientConnection? Find(CancellationToken ct)
    {
        foreach (var folder in Lockfile.Folders().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            var path = Path.Combine(folder, "lockfile");
            if (Lockfile.Parse(Lockfile.Read(path)) is { } endpoint) return new ClientConnection(path, endpoint);
        }
        return null;
    }

    public void Dispose() => Http.Dispose();
}
