using RosterControl.Core.Abstractions;
using RosterControl.Core.GameData;

namespace RosterControl.UITests;

/// <summary>
/// The Riot account service for the UI tests (no network): any Riot ID on any region is found, and its history is a
/// made-up month of a mid laner's games (Ahri mostly, against Zed, Yasuo and Syndra; Viktor, who isn't in the test roster), some ARAM, a rank and mastery.
/// Champions are Riot's numeric keys, looked up by Data Dragon id through <see cref="KeyOf"/> (set by the tests).
/// </summary>
public sealed class FakeRiot : IRiotService
{
    public const string Puuid = "fake-puuid-for-the-ui-tests-000000000000000000000000000000000000000000000";

    public Func<string, int> KeyOf { get; set; } = _ => 0;
    public int Refreshes { get; private set; }

    /// <summary>When set, refreshes keep the games but report this error (as a failed server request does).</summary>
    public string? FailWith { get; set; }
    public int Clears { get; private set; }
    public bool IsConfigured => true;
    public string CacheFolder => Path.Combine(Path.GetTempPath(), "rostercontrol-uitests-riot");

    public Task<RiotAccount> FindAccountAsync(string name, string tag, string platform, CancellationToken cancellationToken = default) =>
        name == "Nobody"
            ? throw new RiotException($"No Riot account is called {name}#{tag} on North America. Check the name, the tag after # and the region.", notFound: true)
            : Task.FromResult(new RiotAccount(platform, Puuid, name, tag));

    public Task<RiotHistory> GetHistoryAsync(RiotAccount account, bool forceRefresh, IProgress<RiotHistory>? progress, CancellationToken cancellationToken)
    {
        Refreshes++;
        return Task.FromResult(new RiotHistory(account, Games(account), [new RiotRank("RANKED_SOLO_5x5", "GOLD", "II", 64, 41, 33), new RiotRank("RANKED_FLEX_SR", "SILVER", "I", 12, 9, 7)],
            [new RiotMastery(KeyOf("Ahri"), 21, 245_310, Now - Day), new RiotMastery(KeyOf("Orianna"), 9, 78_420, Now - 3 * Day), new RiotMastery(KeyOf("Syndra"), 6, 41_200, Now - 20 * Day),
             new RiotMastery(KeyOf("Lux"), 12, 96_000, Now - 9 * Day)],
            FailWith is null ? DateTimeOffset.Now : null, 0, FailWith));
    }

    public Task ClearAsync(CancellationToken cancellationToken)
    {
        Clears++;
        return Task.CompletedTask;
    }

    private static readonly long Now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private const long Day = 86_400_000;

    private List<RiotMatch> Games(RiotAccount account)
    {
        // (my champion, my role, their champion, win, queue)
        var plan = new (string Mine, string Role, string Theirs, bool Win, int Queue)[]
        {
            ("Ahri", "MIDDLE", "Zed", true, 420), ("Ahri", "MIDDLE", "Zed", true, 420), ("Ahri", "MIDDLE", "Zed", false, 400), ("Ahri", "MIDDLE", "Zed", true, 420),
            ("Ahri", "MIDDLE", "Yasuo", true, 420), ("Ahri", "MIDDLE", "Yasuo", false, 440), ("Ahri", "MIDDLE", "Syndra", true, 420), ("Ahri", "MIDDLE", "Syndra", true, 400),
            ("Ahri", "MIDDLE", "Katarina", false, 420), ("Ahri", "MIDDLE", "Sylas", true, 420), ("Ahri", "MIDDLE", "Viktor", false, 420), ("Ahri", "MIDDLE", "Zed", true, 440),
            ("Orianna", "MIDDLE", "Zed", false, 420), ("Orianna", "MIDDLE", "Syndra", true, 420), ("Orianna", "MIDDLE", "Yasuo", true, 400), ("Orianna", "MIDDLE", "Galio", false, 420),
            ("Syndra", "MIDDLE", "Ahri", true, 420), ("Syndra", "MIDDLE", "Zed", false, 420),
            ("Viktor", "MIDDLE", "Zed", true, 420), ("Viktor", "MIDDLE", "Yasuo", true, 420), ("Viktor", "MIDDLE", "Ahri", false, 400),
            ("Ahri", "", "Lux", true, 450), ("Ahri", "", "Jinx", false, 450), ("Lux", "", "Ahri", true, 450), ("Jinx", "", "Garen", false, 450), ("Garen", "", "Darius", true, 450),
        };
        // The other eight players: fixed champions per role, made-up Riot IDs.
        (string Role, string Ally, string Enemy)[] others = [("TOP", "Garen", "Darius"), ("JUNGLE", "LeeSin", "Vi"), ("BOTTOM", "Jinx", "Caitlyn"), ("UTILITY", "Thresh", "Lulu")];
        string[] aramAllies = ["Garen", "LeeSin", "Jinx", "Thresh"], aramEnemies = ["Darius", "Vi", "Caitlyn", "Lulu"];
        var runes = new RiotRunes(8100, 8300, [8112, 8139, 8138, 8135, 8304, 8347], [5008, 5008, 5001]);
        var games = new List<RiotMatch>();
        for (var i = 0; i < plan.Length; i++)
        {
            var (mine, role, theirs, win, queue) = plan[i];
            var aram = queue == 450;
            RiotPlayer P(string puuid, string name, int team, string? position, string champion, bool won, int k, int d, int a, int[] items) =>
                new(puuid, name, puuid == account.Puuid ? account.TagLine : "NA1", team, position, KeyOf(champion), won, k, d, a, 13 + (k + a) % 5, 140 + 7 * (k + d), 9000 + 300 * k, 12000 + 900 * k + 400 * a, 15000, 24,
                    items, puuid == account.Puuid ? [4, 14] : [4, team == 100 ? 12 : 7], runes);
            var players = new List<RiotPlayer>
            {
                P(account.Puuid, account.GameName, 100, aram ? null : role, mine, win, 6 + i % 5, 3 + i % 3, 8 + i % 4, [6655, 3020, 3089, 3135, 0, 0, 3340]),
                P($"enemy-mid-{i}", "Opponent", 200, aram ? null : role, theirs, !win, 4, 6, 5, [3142, 3111, 6692, 0, 0, 0, 3364]),
            };
            for (var o = 0; o < others.Length; o++)
            {
                players.Add(P($"ally-{o}-{i}", $"Teammate{o + 1}", 100, aram ? null : others[o].Role, aram ? aramAllies[o] : others[o].Ally, win, 2 + o, 4, 7 + o, [3078, 3047, 3053, 0, 0, 0, 3364]));
                players.Add(P($"enemy-{o}-{i}", $"Rival{o + 1}", 200, aram ? null : others[o].Role, aram ? aramEnemies[o] : others[o].Enemy, !win, 3 + o, 5, 6, [3071, 3111, 6333, 0, 0, 0, 3340]));
            }
            games.Add(new RiotMatch(1, $"NA1_{5_000_000_000L + i}", account.Platform, queue, aram ? 12 : 11, aram ? "ARAM" : "CLASSIC", "16.23.1", "16.23",
                Now - (i + 1) * Day / 2, 1500 + 37 * i, false, [new RiotTeam(100, win, [KeyOf("Zed"), KeyOf("Yasuo")]), new RiotTeam(200, !win, [KeyOf("Katarina")])], players));
        }
        return games;
    }
}
