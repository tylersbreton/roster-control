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

    /// <summary>Games played since the made-up month: this many more Ahri-vs-Zed wins, the newest minutes ago (post-game summaries).</summary>
    public int NewerGames { get; set; }

    /// <summary>This many older games as a support (Thresh, with Jinx, against Caitlyn and Lulu), after the month's.</summary>
    public int SupportGames { get; set; }
    private readonly HashSet<string> _supportIds = [];

    /// <summary>This many older games in the jungle (Lee Sin against Vi), after the support games.</summary>
    public int JungleGames { get; set; }
    private readonly HashSet<string> _jungleIds = [];
    private readonly HashSet<string> _aramIds = [];

    /// <summary>This many older games at top (Garen against Darius), after the jungle games.</summary>
    public int TopGames { get; set; }
    private readonly HashSet<string> _topIds = [];

    /// <summary>This many older games as the ADC (Jinx with Thresh, against Caitlyn and Lulu), after the top games.</summary>
    public int AdcGames { get; set; }
    private readonly HashSet<string> _adcIds = [];

    /// <summary>The Solo/Duo standing a refresh reports (the LP history records changes).</summary>
    public RiotRank Solo { get; set; } = new("RANKED_SOLO_5x5", "GOLD", "II", 64, 41, 33);

    /// <summary>While set, timelines wait for it (to see the loading mask).</summary>
    public TaskCompletionSource? TimelineGate { get; set; }
    public int TimelineRequests { get; private set; }
    public bool IsConfigured => true;
    public string CacheFolder => Path.Combine(UiTestHost.Root, "riot-cache");

    public Task<RiotAccount> FindAccountAsync(string name, string tag, string platform, CancellationToken cancellationToken = default) =>
        name == "Nobody"
            ? throw new RiotException($"No Riot account is called {name}#{tag} on North America. Check the name, the tag after # and the region.", notFound: true)
            : Task.FromResult(new RiotAccount(platform, Puuid, name, tag));

    /// <summary>While set, refreshes report three games on the way and wait for it (to see Match history's fetching bar).</summary>
    public TaskCompletionSource? HistoryGate { get; set; }

    public async Task<RiotHistory> GetHistoryAsync(RiotAccount account, bool forceRefresh, IProgress<RiotHistory>? progress, CancellationToken cancellationToken)
    {
        Refreshes++;
        RiotHistory History(int pending) => new(account, Games(account), [Solo, new RiotRank("RANKED_FLEX_SR", "SILVER", "I", 12, 9, 7)],
            [new RiotMastery(KeyOf("Ahri"), 21, 245_310, Now - Day), new RiotMastery(KeyOf("Orianna"), 9, 78_420, Now - 3 * Day), new RiotMastery(KeyOf("Syndra"), 6, 41_200, Now - 20 * Day),
             new RiotMastery(KeyOf("Lux"), 12, 96_000, Now - 9 * Day)],
            FailWith is null ? DateTimeOffset.Now : null, pending, FailWith);
        if (HistoryGate is { } gate)
        {
            progress?.Report(History(3));
            await gate.Task.WaitAsync(cancellationToken);
        }
        return History(0);
    }

    /// <summary>A made-up 25 minutes: you (player 0) a little ahead of your lane opponent (player 1), your build and skill order.</summary>
    /// <summary>The players asked for in each rank lookup (an opened game's scoreboard).</summary>
    public List<IReadOnlyCollection<string>> RankLookups { get; } = [];

    /// <summary>Ranks now: you as the refresh says, Teammate1 (duo-friend) on a hot streak, Rival2 (repeat-rival) inactive, Teammate2s unranked.</summary>
    public Task<IReadOnlyDictionary<string, IReadOnlyList<RiotRank>>> GetRanksAsync(string platform, IReadOnlyCollection<string> puuids, CancellationToken cancellationToken = default)
    {
        RankLookups.Add(puuids);
        IReadOnlyList<RiotRank> For(string puuid) => puuid switch
        {
            Puuid => [Solo, new RiotRank(RiotRank.Flex, "SILVER", "I", 12, 9, 7)],
            "duo-friend" => [new RiotRank(RiotRank.Solo, "PLATINUM", "IV", 23, 88, 80, HotStreak: true, Veteran: true), new RiotRank(RiotRank.Flex, "GOLD", "I", 70, 12, 10)],
            "repeat-rival" => [new RiotRank(RiotRank.Solo, "DIAMOND", "III", 41, 140, 120, Inactive: true)],
            _ when puuid.StartsWith("ally-1-", StringComparison.Ordinal) => [],
            _ when puuid.StartsWith("enemy-mid-", StringComparison.Ordinal) => [new RiotRank(RiotRank.Solo, "GOLD", "I", 80, 50, 44, FreshBlood: true)],
            _ => [new RiotRank(RiotRank.Solo, "SILVER", "II", 35, 30, 31)],
        };
        return Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<RiotRank>>>(puuids.Distinct().ToDictionary(p => p, For));
    }

    /// <summary>Timelines "on the device": the ones fetched so far.</summary>
    public Dictionary<string, RiotTimeline> SavedTimelines { get; } = [];

    public RiotTimeline? GetSavedTimeline(string matchId) => SavedTimelines.GetValueOrDefault(matchId);

    public async Task<RiotTimeline> GetTimelineAsync(string platform, string matchId, CancellationToken cancellationToken, int minVersion = 0)
    {
        if (SavedTimelines.TryGetValue(matchId, out var saved) && saved.V >= minVersion) return saved;
        TimelineRequests++;
        if (TimelineGate is { } gate) await gate.Task.WaitAsync(cancellationToken);
        return SavedTimelines[matchId] = MakeTimeline(matchId, _supportIds.Contains(matchId), _aramIds.Contains(matchId), _jungleIds.Contains(matchId),
            _topIds.Contains(matchId) ? "top" : _adcIds.Contains(matchId) ? "adc" : "mid");
    }

    /// <summary>
    /// A made-up 25 minutes: you (player 0) a little ahead of your lane opponent (player 1), your build and skill order.
    /// As a support: in the bottom lane but at mid at 7 and 8 minutes (a roam, with a kill), wards before the dragon, the
    /// support quest done before the enemy support, and a death alone in their jungle at 23:20. In ARAM: three teamfights
    /// (won, lost, won; you die in the second), towers falling both ways and an inhibitor, and everyone's legendary items.
    /// In the jungle (version 4, with jungle CS): you (0) against their jungler (1), everyone else in lane (top 2 and 3, mid
    /// 4 and 5, bottom 6 to 9); a gank on top that paid, one at bottom traded, a minute at mid by their mid laner; their
    /// gank on top; their three grubs, your dragon and Herald, their Baron. Laners die twice after 14:00, somewhere.
    /// Laners (version 5, with gold on hand and turret plates): at mid, in the lane but at the dragon at 10 and 11 minutes
    /// (a roam), a kill on Zed with a teammate and a death to him and their jungler, two plates taken and one lost, their
    /// mid tower first; your jungler's fight in their jungle at 3:20. At top: a solo kill and a kill with your jungler,
    /// a death to Darius and their jungler, plates one way and the other, your tower first. As the ADC: Caitlyn's items a
    /// minute after yours at first, then before; a death in a fight after a teammate, one as the first of the team.
    /// </summary>
    private static RiotTimeline MakeTimeline(string matchId, bool support, bool aram = false, bool jungle = false, string lane = "mid")
    {
        var laning = !support && !aram && !jungle;
        (int X, int Y) Place(int player, int minute) => jungle
            ? player switch
            {
                0 => minute == 6 ? (7_400, 7_600) : minute is 11 or 12 ? (9_400, 4_600) : minute is 14 or 15 ? (5_000, 9_800) : (5_000, 7_000),
                1 => (9_000, 6_000),
                2 or 3 => (1_500, 10_000),
                4 or 5 => (7_400, 7_400),
                _ => (12_400, 2_200),
            }
            : support && player == 0 && minute is 7 or 8 ? (7_400, 7_400)
            : laning && lane == "mid" && player is 0 or 1 ? (player == 0 && minute is 10 or 11 ? (9_866, 4_414) : (7_400, 7_400 + player * 200))
            : laning && lane == "top" && player is 0 or 1 ? (1_500, 10_000 + player * 200)
            : player % 2 == 0 ? (12_000, 2_500) : (13_000, 3_200);
        var frames = Enumerable.Range(0, 26).Select(m => new RiotTimelineFrame(m * 60, Enumerable.Range(0, 10).Select(i => (IReadOnlyList<int>)
            [500 + m * (380 + (i == 0 ? 45 : 0) - (i == 1 ? 15 : 0)) + (m > 14 && i == 1 ? 600 : 0), m * 7 + (i == 0 ? m / 3 : 0), m * 420, Math.Min(18, 1 + m * 7 / 10),
             Place(i, m).X, Place(i, m).Y, jungle ? (i == 0 ? m * 6 : i == 1 ? m * 5 : 0) : 0, i == 0 ? 250 + m * 137 % 1_500 : 300]).ToList())).ToList();
        var events = new List<RiotTimelineEvent>
        {
            new(10, "buy", 0, Item: 1056), new(11, "buy", 0, Item: 2003), new(12, "buy", 0, Item: 2003), new(13, "undo", 0, Item: 2003),
            new(480, "buy", 0, Item: 1052), new(482, "buy", 0, Item: 1052), new(900, "buy", 0, Item: 6655), new(1200, "buy", 0, Item: 3020), new(1500, "buy", 0, Item: 3089),
            new(400, "kill", 0, Victim: 1, Assists: [2], X: 7_300, Y: 7_500, Bounty: 400), new(700, "monster", 2, Team: 100, Monster: "DRAGON", Sub: "FIRE_DRAGON", X: 9_866, Y: 4_414, Bounty: 25),
        };
        string[] order = ["Q", "W", "E", "Q", "Q", "R", "Q", "W", "Q", "W", "R", "W", "W", "E", "E", "R", "E", "E"];
        events.AddRange(order.Select((k, level) => new RiotTimelineEvent(60 + level * 80, "skill", 0, Slot: "QWER".IndexOf(k, StringComparison.Ordinal) + 1)));
        if (support)
        {
            events.AddRange(new[] { 200, 400, 640, 650, 900, 1100, 1300 }.Select(t => new RiotTimelineEvent(t, "ward", 0, Ward: t == 640 ? "control" : "trinket")));
            events.AddRange(new[] { 300, 700, 1000 }.Select(t => new RiotTimelineEvent(t, "ward", 1, Ward: "sight")));
            events.AddRange([new(500, "unward", 0, Ward: "sight"), new(1200, "unward", 0, Ward: "trinket"),
                new(420, "gone", 0, Item: 3865), new(450, "gone", 1, Item: 3865), new(760, "gone", 0, Item: 3866), new(800, "gone", 1, Item: 3866),
                new(1400, "kill", 1, Victim: 0, Assists: [], X: 10_500, Y: 7_500)]);
        }
        if (aram)
        {
            // Players: you 0, then blue even and red odd.
            events.AddRange([
                new(300, "kill", 0, Victim: 1, Assists: [2]), new(308, "kill", 3, Victim: 2, Assists: []), new(315, "kill", 4, Victim: 5, Assists: [0]),
                new(720, "kill", 1, Victim: 0, Assists: [3]), new(730, "kill", 3, Victim: 4, Assists: [1]), new(738, "kill", 2, Victim: 3, Assists: [0]),
                new(1100, "kill", 0, Victim: 7, Assists: [2, 4]), new(1110, "kill", 2, Victim: 9, Assists: [0]), new(1112, "kill", 6, Victim: 5, Assists: [0]), new(1118, "kill", 5, Victim: 6, Assists: []),
                new(480, "building", 0, Team: 200, Building: "TOWER_BUILDING"), new(840, "building", 1, Team: 100, Building: "TOWER_BUILDING"),
                new(1180, "building", 2, Team: 200, Building: "TOWER_BUILDING"), new(1250, "building", 0, Team: 200, Building: "INHIBITOR_BUILDING")]);
            for (var p = 1; p < 10; p++)
                events.AddRange([new(560 + p * 10, "buy", p, Item: p % 2 == 0 ? 3078 : 3071), new(1000 + p * 10, "buy", p, Item: p % 2 == 0 ? 3053 : 6333)]);
        }
        if (jungle)
        {
            events.RemoveAll(e => e.K == "monster");
            events.AddRange([
                new(300, "kill", 0, Victim: 3, Assists: [2], X: 1_500, Y: 10_000), new(500, "kill", 1, Victim: 2, Assists: [3], X: 1_600, Y: 10_100),
                new(560, "kill", 6, Victim: 7, Assists: [0, 8], X: 12_000, Y: 2_500), new(590, "kill", 7, Victim: 0, Assists: [9], X: 12_100, Y: 2_600),
                new(330, "monster", 1, Team: 200, Monster: "HORDE", X: 4_900, Y: 10_300), new(335, "monster", 1, Team: 200, Monster: "HORDE", X: 4_900, Y: 10_300),
                new(340, "monster", 1, Team: 200, Monster: "HORDE", X: 4_900, Y: 10_300),
                new(700, "monster", 0, Team: 100, Monster: "DRAGON", Sub: "FIRE_DRAGON", Assists: [6], X: 9_866, Y: 4_414),
                new(900, "monster", 0, Team: 100, Monster: "RIFTHERALD", X: 4_900, Y: 10_300),
                new(1400, "monster", 1, Team: 200, Monster: "BARON_NASHOR", X: 5_007, Y: 10_471),
                new(1450, "kill", 5, Victim: 0, X: 10_200, Y: 4_100)]);
        }
        else if (!support && !aram)
            events.AddRange([new(1000, "kill", 1, Victim: 0, Assists: [3], X: 8_200, Y: 9_600), new(1450, "kill", 5, Victim: 0, X: 10_200, Y: 4_100)]);
        // Players in a lane game: you 0, your opponent 1, then ally and enemy by role (your jungler 4, theirs 5).
        if (laning && lane == "mid")
            events.AddRange([
                new(480, "kill", 1, Victim: 0, Assists: [5], X: 7_500, Y: 7_300),
                new(200, "kill", 4, Victim: 5, Assists: [], X: 4_000, Y: 9_000),
                new(300, "plate", 0, Team: 200, Lane: "MID_LANE"), new(330, "plate", -1, Team: 200, Lane: "MID_LANE"), new(520, "plate", 1, Team: 100, Lane: "MID_LANE"),
                new(780, "building", 0, Assists: [4], Team: 200, Building: "TOWER_BUILDING", Lane: "MID_LANE", Bounty: 250)]);
        if (laning && lane == "top")
            events.AddRange([
                new(250, "kill", 0, Victim: 1, Assists: [], X: 1_500, Y: 10_000, Bounty: 300), new(560, "kill", 0, Victim: 1, Assists: [4], X: 1_400, Y: 10_200, Bounty: 300, Shutdown: 150),
                new(600, "kill", 1, Victim: 0, Assists: [5], X: 1_500, Y: 10_100),
                new(300, "plate", 0, Team: 200, Lane: "TOP_LANE"), new(520, "plate", 1, Team: 100, Lane: "TOP_LANE"), new(540, "plate", -1, Team: 100, Lane: "TOP_LANE"),
                new(800, "building", Team: 100, Building: "TOWER_BUILDING", Lane: "TOP_LANE")]);
        if (laning && lane == "adc")
            events.AddRange([
                new(960, "buy", 1, Item: 6655), new(1440, "buy", 1, Item: 3089),
                new(1300, "kill", 1, Victim: 0, Assists: [], X: 9_000, Y: 9_000), new(1306, "kill", 8, Victim: 1, Assists: [0], X: 9_100, Y: 9_000),
                new(1440, "kill", 7, Victim: 6, Assists: [], X: 10_100, Y: 4_000)]);
        // ARAM kills along the one lane, from your side towards theirs as the game goes.
        if (aram) events = events.Select(e => e.K == "kill" && e.X == 0 ? e with { X = 2_000 + e.T * 7, Y = 2_300 + e.T * 7 } : e).ToList();
        return new RiotTimeline(6, matchId, frames, events);
    }

    public Task ClearAsync(CancellationToken cancellationToken)
    {
        Clears++;
        SavedTimelines.Clear();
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
            ("Ahri", "MIDDLE", "Katarina", false, 420), ("Ahri", "MIDDLE", "Sylas", true, 420), ("Ahri", "MIDDLE", "Katarina", false, 420), ("Ahri", "MIDDLE", "Zed", true, 440),
            ("Orianna", "MIDDLE", "Zed", false, 420), ("Orianna", "MIDDLE", "Syndra", true, 420), ("Orianna", "MIDDLE", "Yasuo", true, 400), ("Orianna", "MIDDLE", "Galio", false, 420),
            ("Syndra", "MIDDLE", "Ahri", true, 420), ("Syndra", "MIDDLE", "Zed", false, 420),
            ("Viktor", "MIDDLE", "Zed", true, 420), ("Viktor", "MIDDLE", "Yasuo", true, 420), ("Viktor", "MIDDLE", "Ahri", false, 400),
            ("Ahri", "", "Lux", true, 450), ("Ahri", "", "Jinx", false, 450), ("Lux", "", "Ahri", true, 450), ("Jinx", "", "Garen", false, 450), ("Garen", "", "Darius", true, 450),
        };
        plan = [.. plan, .. Enumerable.Range(0, SupportGames).Select(n => ("Thresh", "UTILITY", "Lulu", n % 4 != 2, 420))];
        plan = [.. plan, .. Enumerable.Range(0, JungleGames).Select(n => ("LeeSin", "JUNGLE", "Vi", n % 4 != 1, 420))];
        plan = [.. plan, .. Enumerable.Range(0, TopGames).Select(n => ("Garen", "TOP", "Darius", n % 4 != 3, 420))];
        plan = [.. plan, .. Enumerable.Range(0, AdcGames).Select(n => ("Jinx", "BOTTOM", "Caitlyn", n % 4 != 0, 420))];
        // The other eight players: fixed champions per role, made-up Riot IDs.
        (string Role, string Ally, string Enemy)[] others = [("TOP", "Garen", "Darius"), ("JUNGLE", "LeeSin", "Vi"), ("BOTTOM", "Jinx", "Caitlyn"), ("UTILITY", "Thresh", "Lulu")];
        string[] aramAllies = ["Garen", "LeeSin", "Jinx", "Thresh"], aramEnemies = ["Darius", "Vi", "Caitlyn", "Lulu"];
        // Each rune's own numbers (format 6): Electrocute's damage, Taste of Blood's healing, Eyeball Collection's AD/AP,
        // Treasure Hunter's gold and stacks, Magical Footwear's boots time (m:s s), Cosmic Insight none.
        static RiotRunes RunesFor(int i) => new(8100, 8300, [8112, 8139, 8138, 8135, 8304, 8347], [5008, 5008, 5001],
            [[1200 + 60 * (i % 7), 0, 0], [280 + 10 * (i % 5), 0, 0], [18, 0, 0], [450, 4, 0], [10, 0, 5 + i % 4], [0, 0, 0]]);
        var games = new List<RiotMatch>();
        plan = [.. Enumerable.Repeat(("Ahri", "MIDDLE", "Zed", true, 420), NewerGames), .. plan];
        for (var i = 0; i < plan.Length; i++)
        {
            var (mine, role, theirs, win, queue) = plan[i];
            var runes = RunesFor(i);
            var aram = queue == 450;
            var supporting = role == "UTILITY";
            var jungling = role == "JUNGLE";
            var topping = role == "TOP";
            var carrying = role == "BOTTOM";
            RiotPlayer P(string puuid, string name, int team, string? position, string champion, bool won, int k, int d, int a, int[] items) =>
                new(puuid, name, puuid == account.Puuid ? account.TagLine : "NA1", team, position, KeyOf(champion), won, k, d, a, 13 + (k + a) % 5, 140 + 7 * (k + d), 9000 + 300 * k, 12000 + 900 * k + 400 * a, 15000, 24,
                    items, puuid == account.Puuid ? [4, 14] : [4, team == 100 ? 12 : 7], runes);
            var players = new List<RiotPlayer>
            {
                supporting
                    ? P(account.Puuid, account.GameName, 100, role, mine, win, 1, 4, 14, [3876, 3117, 3190, 0, 0, 0, 3364]) with
                    {
                        Vision = 58,
                        Stats = new RiotPlayerStats(ControlWards: 5, Shield: 5_200, HealOnTeammates: 1_800, Saves: 1, QuestInTime: true, VisionPerMinute: 2.2, KillParticipation: 0.62),
                    }
                    : P(account.Puuid, account.GameName, 100, aram ? null : role, mine, win, 6 + i % 5, 3 + i % 3, 8 + i % 4, [6655, 3020, 3089, 3135, 0, 0, 3340]),
                P($"enemy-mid-{i}", "Opponent", 200, aram ? null : role, theirs, !win, 4, 6, 5, [3142, 3111, 6692, 0, 0, 0, 3364]),
            };
            for (var o = 0; o < others.Length; o++)
            {
                // As a support, the other support slot is the mid lane.
                var other = (supporting && others[o].Role == "UTILITY") || (jungling && others[o].Role == "JUNGLE") || (topping && others[o].Role == "TOP")
                    || (carrying && others[o].Role == "BOTTOM") ? (Role: "MIDDLE", Ally: "Orianna", Enemy: "Syndra") : others[o];
                // Teammate1 is the same player in every third game (Insights → Played with).
                players.Add(P(o == 0 && i % 3 == 0 ? "duo-friend" : $"ally-{o}-{i}", $"Teammate{o + 1}", 100, aram ? null : other.Role, aram ? aramAllies[o] : other.Ally, win, 2 + o, 4, 7 + o, [3078, 3047, 3053, 0, 0, 0, 3364]));
                // Rival2 is the same player in every fourth game (Insights → Played against).
                players.Add(P(o == 1 && i % 4 == 0 ? "repeat-rival" : $"enemy-{o}-{i}", $"Rival{o + 1}", 200, aram ? null : other.Role, aram ? aramEnemies[o] : other.Enemy, !win, 3 + o, 5, 6, [3071, 3111, 6333, 0, 0, 0, 3340]));
            }
            // The month's games keep their ids whatever NewerGames is; newer games get higher ones.
            var id = i < NewerGames ? 6_000_000_000L + NewerGames - i : 5_000_000_000L + i - NewerGames;
            if (supporting) _supportIds.Add($"NA1_{id}");
            if (jungling)
            {
                // The jungle figures (format 5): camps on the other side, scuttles, a stolen buff, a dragon on spawn.
                _jungleIds.Add($"NA1_{id}");
                players[0] = players[0] with { Stats = new RiotPlayerStats(EnemyJungle: 14, Scuttles: 3, BuffsStolen: 1, EpicOnSpawn: 1, EarlyGankKills: 2, JungleCsAt10: 60) };
                players[1] = players[1] with { Stats = new RiotPlayerStats(EnemyJungle: 6, Scuttles: 1, JungleCsAt10: 50) };
            }
            if (topping)
            {
                // Riot's own figures: solo kills.
                _topIds.Add($"NA1_{id}");
                players[0] = players[0] with { Stats = new RiotPlayerStats(SoloKills: 2, TimeDead: 120) };
                players[1] = players[1] with { Stats = new RiotPlayerStats(SoloKills: 1, TimeDead: 150) };
            }
            if (carrying)
            {
                // Riot's own figures: the share of the team's damage and time dead.
                _adcIds.Add($"NA1_{id}");
                players[0] = players[0] with { Stats = new RiotPlayerStats(DamageShare: 0.32, TimeDead: 95) };
                players[1] = players[1] with { Stats = new RiotPlayerStats(DamageShare: 0.27, TimeDead: 140) };
            }
            if (aram)
            {
                _aramIds.Add($"NA1_{id}");
                // ARAM figures: you the most damage, Garen (2) the most taken, Thresh (8) healing and shielding; damage by kind.
                bool Magic(int n) => n switch { 0 => mine is "Ahri" or "Lux", 1 => theirs is "Ahri" or "Lux", 8 or 9 => true, _ => false };
                players = players.Select((p, n) => p with
                {
                    Damage = n == 0 ? p.Damage + 12_000 : p.Damage,
                    Taken = n == 2 ? 34_000 : n == 3 ? 28_000 : p.Taken,
                    Stats = new RiotPlayerStats(TimeDead: 40 + 18 * p.Deaths, Cc: n is 2 or 3 ? 45 : 14, HealOnTeammates: n == 8 ? 4_200 : 0, Shield: n == 8 ? 2_100 : n == 9 ? 3_000 : 0,
                        Physical: Magic(n) ? p.Damage / 10 : p.Damage * 9 / 10, Magic: Magic(n) ? p.Damage * 9 / 10 : p.Damage / 10, Snowballs: n == 0 ? 7 + i % 3 : 3, Poros: n == 0 && i % 2 == 0 ? 1 : 0),
                }).ToList();
            }
            games.Add(new RiotMatch(RiotMatch.Format, $"NA1_{id}", account.Platform, queue, aram ? 12 : 11, aram ? "ARAM" : "CLASSIC", "16.23.1", "16.23",
                i < NewerGames ? Now - (i + 1) * 40 * 60_000L : Now - (i - NewerGames + 1) * Day / 2, 1500 + 37 * i, false, [new RiotTeam(100, win, [KeyOf("Zed"), KeyOf("Yasuo")]), new RiotTeam(200, !win, [KeyOf("Katarina")])], players));
        }
        return games;
    }
}
