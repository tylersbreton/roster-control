using RosterControl.Core.Abstractions;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;

namespace RosterControl.UITests;

/// <summary>
/// 30 days of OP.GG-shaped stats for the UI tests (no network, no Cloudflare), ending today (so they're never stale).
/// The newest day uses the numbers OP.GG reported for Ahri mid on 2026-11-30, including her record against all 52 mid
/// opponents; earlier days drift around them. A dozen other mid champions have numbers too (Counter Picks, the
/// roster's win rates, the pool check, sorting by win rate).
/// </summary>
public sealed class FakeMetaStats : IMetaStatsService
{
    public static readonly DateOnly Newest = DateOnly.FromDateTime(DateTime.Now);

    /// <summary>Other mid champions OP.GG publishes numbers for (games, win rate, pick rate, ban rate).</summary>
    public static readonly (string Champion, int Games, double WinRate, double PickRate, double BanRate)[] OtherMid =
    [
        ("Sylas", 160000, 0.497, 0.09, 0.08), ("Syndra", 150000, 0.505, 0.08, 0.03), ("Zed", 140000, 0.502, 0.08, 0.21),
        ("Viktor", 130000, 0.510, 0.07, 0.05), ("Yasuo", 120000, 0.490, 0.06, 0.12), ("Katarina", 100000, 0.508, 0.05, 0.06),
        ("Ekko", 95000, 0.505, 0.05, 0.02), ("Fizz", 90000, 0.512, 0.045, 0.07), ("Galio", 80000, 0.510, 0.04, 0.01),
        ("Orianna", 78000, 0.495, 0.04, 0.01), ("Kassadin", 70000, 0.515, 0.035, 0.04),
    ];
    /// <summary>How much <see cref="OtherMid"/>[n]'s win rate rises each day: Sylas most, Kassadin falls most, Katarina flat.</summary>
    public static double WinSlope(int n) => (5 - n) * 0.0002;

    /// <summary>Pick rates: every third rises, falls or stays.</summary>
    public static double PickSlope(int n) => (n % 3 - 1) * 0.0003;

    public bool IsConfigured => true;
    public int Calls { get; private set; }

    /// <summary>
    /// Patch review's comparison: the newest <c>CurrentDays</c> days belong to <c>Current</c> and the rest to
    /// <c>Previous</c>, and Ahri mid's win rate is <c>AhriDrop</c> lower on the current patch. Null: every day is 16.23.
    /// </summary>
    public (string Previous, string Current, int CurrentDays, double AhriDrop)? PatchSplit { get; set; }
    public int Clears { get; private set; }
    public string CacheFolder => Path.Combine(UiTestHost.Root, "meta-cache");

    public Task ClearCacheAsync(CancellationToken cancellationToken)
    {
        Clears++;
        return Task.CompletedTask;
    }

    /// <summary>Ahri mid vs every opponent on 2026-11-30 (opponent, games, Ahri's wins).</summary>
    public static readonly (string Opponent, int Games, int Wins)[] AhriMid =
    [
        ("Sylas", 10880, 5673), ("Syndra", 9703, 5082), ("Viktor", 8656, 4433), ("Zed", 8185, 4142), ("TwistedFate", 7700, 3888),
        ("Yasuo", 7555, 3796), ("Akali", 7400, 3872), ("Yone", 7058, 3785), ("Katarina", 6375, 3104), ("Lissandra", 5958, 3026),
        ("Ekko", 5878, 2907), ("Orianna", 5688, 3005), ("Leblanc", 5440, 2746), ("Locke", 5097, 2690), ("Annie", 5096, 2458),
        ("Galio", 4994, 2747), ("Lux", 4823, 2429), ("Fizz", 4735, 2344), ("Vladimir", 4727, 2332), ("Malzahar", 4514, 2377),
        ("Hwei", 4109, 2097), ("Xerath", 4054, 2095), ("Veigar", 4044, 2033), ("Zoe", 3875, 1938), ("Mel", 3810, 1845),
        ("Ezreal", 3754, 2087), ("Aurora", 3734, 1835), ("Kassadin", 3729, 1897), ("Diana", 3458, 1739), ("Taliyah", 3361, 1734),
        ("Azir", 3089, 1685), ("Vex", 2683, 1342), ("Akshan", 2680, 1358), ("Irelia", 2493, 1346), ("Anivia", 2320, 1215),
        ("Qiyana", 2281, 1176), ("Talon", 1808, 923), ("Ryze", 1719, 934), ("AurelionSol", 1712, 916), ("Velkoz", 1499, 749),
        ("Cassiopeia", 1491, 746), ("Naafiri", 899, 436), ("Swain", 741, 381), ("Kayle", 672, 334), ("Ziggs", 655, 347),
        ("Pantheon", 614, 352), ("Tristana", 596, 322), ("Sion", 579, 314), ("Riven", 566, 315), ("Brand", 540, 282),
        ("Malphite", 440, 265), ("Smolder", 345, 209),
    ];

    public Task<MetaHistory> GetHistoryAsync(bool forceRefresh, CancellationToken cancellationToken)
    {
        Calls++;
        var days = Enumerable.Range(0, MetaHistory.MaxDays).Select(i =>
        {
            var day = Newest.AddDays(i - (MetaHistory.MaxDays - 1));
            var drift = (Math.Sin(i / 4.0) - Math.Sin(29 / 4.0)) * 0.006 + (i - 29) * 0.0002; // 0 on the newest day
            var share = 0.6 + 0.4 * i / 29.0; // fewer games earlier in the patch
            var stats = new List<MetaStat>
            {
                new("Ahri", Position.Middle, (int)(268757 * share), 0.514 + drift - (InCurrent(i) ? PatchSplit!.Value.AhriDrop : 0), 0.11 + (29 - i) * 0.0004, 0.04, 0.96),
                new("Ahri", Position.Top, 4000 + i * 50, 0.47 - drift, 0.002, 0.04, 0.03),
                new("Ahri", Position.Jungle, 2200, 0.477, null, null, null, Estimated: true),
                new("Annie", Position.Middle, 70000, 0.52, 0.03, 0.01, 0.83),
            };
            // Each moves at its own pace over the patch (the newest day as above): the movers on Champion stats.
            stats.AddRange(OtherMid.Select((m, n) => new MetaStat(m.Champion, Position.Middle, m.Games,
                m.WinRate - (29 - i) * WinSlope(n), m.PickRate - (29 - i) * PickSlope(n), m.BanRate, 0.9)));
            var matchups = AhriMid.Select((m, n) =>
            {
                var games = (int)(m.Games * share);
                var wobble = Math.Sin(i / 3.0 + n) * 0.01 * (29 - i) / 29.0;
                return new MetaMatchup("Ahri", Position.Middle, m.Opponent, games, (int)Math.Round(games * ((double)m.Wins / m.Games + wobble)));
            }).ToList();
            matchups.Add(new("Ahri", Position.Top, "Darius", 300, 120));
            matchups.Add(new("Ahri", Position.Jungle, "LeeSin", 1200, 560));
            matchups.Add(new("Ahri", Position.Jungle, "Graves", 1000, 489));
            matchups.Add(new("Annie", Position.Middle, "Ahri", 5096, 2638));
            matchups.Add(new("Galio", Position.Middle, "Katarina", 4000, 2240)); // 56%: OP.GG's pick from outside the roster
            matchups.Add(new("Orianna", Position.Middle, "Katarina", 3000, 1350)); // 45%: weak, with no note of yours
            var patch = PatchSplit is { } split ? (InCurrent(i) ? split.Current : split.Previous) : "16.23";
            return new MetaDay(day, patch, new DateTimeOffset(day.ToDateTime(new TimeOnly(5, 2)), TimeSpan.Zero), stats, matchups);
        }).ToList();
        return Task.FromResult(new MetaHistory(days, null));
    }

    private bool InCurrent(int i) => PatchSplit is { } split && i >= MetaHistory.MaxDays - split.CurrentDays;
}
