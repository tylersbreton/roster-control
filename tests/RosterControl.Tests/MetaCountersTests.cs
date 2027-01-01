using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;

namespace RosterControl.Tests;

/// <summary>OP.GG's matchup win rates filling the gaps in your notes: Counter Picks, bans, the pool check.</summary>
public class MetaCountersTests
{
    private static Matchup M(string c, string o, MatchupKind k, Position? role = null) => CounterPickScorerTests.M(c, o, k, "", role);
    private static ScopedEntry E(string c, ChampionPriority p = ChampionPriority.Main, Position? role = null) => CounterPickScorerTests.E(c, p, 3, role);

    private static MetaStat S(string champion, Position position, int games = 50000, double pickRate = 0.05, bool estimated = false) =>
        new(champion, position, games, 0.5, estimated ? null : pickRate, estimated ? null : 0.01, estimated ? null : 0.9, estimated);

    /// <summary>A matchup: <paramref name="winRate"/> is <paramref name="champion"/>'s, over 1,000 games.</summary>
    private static MetaMatchup V(string champion, Position position, string opponent, double winRate) =>
        new(champion, position, opponent, 1000, (int)Math.Round(winRate * 1000));

    private static MetaIndex Index(IEnumerable<MetaStat> stats, IEnumerable<MetaMatchup> matchups, DateOnly? day = null) =>
        new(new MetaDay(day ?? new DateOnly(2026, 12, 1), "16.23", DateTimeOffset.UnixEpoch, stats.ToList(), matchups.ToList()));

    private static readonly Position Mid = Position.Middle;

    [Test]
    public void Index_reads_either_champions_list_and_knows_the_main_role()
    {
        var meta = Index([S("Ahri", Mid, 90000), S("Ahri", Position.Top, 4000), S("Zed", Mid)], [V("Zed", Mid, "Ahri", 0.45)]);
        Assert.That(meta.Versus("ahri", Mid, "ZED")!.WinRate, Is.EqualTo(0.55).Within(1e-9), "Zed's list turned around");
        Assert.That(meta.Versus("Zed", Mid, "Ahri")!.WinRate, Is.EqualTo(0.45).Within(1e-9));
        Assert.That(meta.Versus("Ahri", Position.Top, "Zed"), Is.Null);
        Assert.That(meta.MainRole("Ahri"), Is.EqualTo(Mid));
        Assert.That(meta.RoleFor("Ahri", Position.Top), Is.EqualTo(Position.Top));
        Assert.That(meta.MainRole("Teemo"), Is.Null);
    }

    [Test]
    public void Counter_plan_suggests_winners_into_the_enemy_with_your_roster_first()
    {
        var top = Position.Top;
        var meta = Index([S("Darius", top), S("Vayne", top), S("Malphite", top), S("Ornn", top), S("Garen", top), S("Teemo", top), S("Quinn", top)],
        [
            V("Darius", top, "Vayne", 0.42),     // Vayne 58%, from Darius's list turned around
            V("Malphite", top, "Darius", 0.53),
            V("Ornn", top, "Darius", 0.51),      // in your roster: first, though Vayne and Malphite win more
            V("Garen", top, "Darius", 0.48),     // loses: never suggested
            new MetaMatchup("Teemo", top, "Darius", 60, 45), // 75% over 60 games: too few
            V("Quinn", top, "Darius", 0.52),     // already one of your answers
        ]);
        var suggested = CounterPlanner.Suggest(meta, top, "Darius", roster: ["Ornn", "Garen"], exclude: ["Quinn"]);
        Assert.That(suggested.Select(s => (s.ChampionId, s.InRoster)), Is.EqualTo(new[] { ("Ornn", true), ("Vayne", false), ("Malphite", false) }));
        Assert.That(suggested[1].WinRate, Is.EqualTo(0.58).Within(1e-9));
        Assert.That(CounterPlanner.Suggest(meta, Position.Middle, "Darius", [], []), Is.Empty, "no numbers in that role");
    }

    [Test]
    public void Published_roles_beat_bigger_estimated_ones_for_the_main_role()
    {
        var meta = Index([S("Brand", Position.Support, 40000), S("Brand", Position.Bottom, 90000, estimated: true)], []);
        Assert.That(meta.MainRole("Brand"), Is.EqualTo(Position.Support));
        Assert.That(meta.Published(Position.Bottom), Is.Empty, "estimated roles aren't who you meet in a role");
    }

    [Test]
    public void Stale_after_two_days_in_new_york()
    {
        var meta = Index([], [], new DateOnly(2026, 12, 1));
        // 2026-12-04 03:00 UTC is still Dec 3 in New York: two days, not stale.
        Assert.That(meta.IsStale(new DateTimeOffset(2026, 12, 4, 3, 0, 0, TimeSpan.Zero)), Is.False);
        Assert.That(meta.IsStale(new DateTimeOffset(2026, 12, 4, 6, 0, 0, TimeSpan.Zero)), Is.True);
    }

    [Test]
    public void OPGG_fills_pairs_without_notes_and_notes_win()
    {
        var meta = Index([S("Ahri", Mid), S("Annie", Mid), S("Lux", Mid), S("Zed", Mid), S("Yasuo", Mid)],
        [
            V("Ahri", Mid, "Zed", 0.53),    // good
            V("Ahri", Mid, "Yasuo", 0.50),  // neither
            V("Annie", Mid, "Zed", 0.46),   // weak
            V("Lux", Mid, "Zed", 0.55),     // good, but your note says weak
        ]);
        var notes = new[] { M("Lux", "Zed", MatchupKind.WeakAgainst) };
        var ranked = CounterPickScorer.Rank(["Zed", "Yasuo"], notes, [E("Ahri", role: Mid), E("Annie", role: Mid), E("Lux", role: Mid)], false, meta: meta);

        var ahri = ranked.Single(c => c.ChampionId == "Ahri");
        Assert.That(ahri.Score, Is.EqualTo(1));
        Assert.That(ahri.Reasons.Single().FromMeta, Is.True);
        Assert.That(ahri.Reasons.Single().WinRate, Is.EqualTo(0.53).Within(1e-9));
        Assert.That(ahri.MetaWinRate, Is.EqualTo(0.515).Within(1e-9), "average over both enemies");

        Assert.That(ranked.Single(c => c.ChampionId == "Annie").Score, Is.EqualTo(-1));

        var lux = ranked.Single(c => c.ChampionId == "Lux").Reasons.Single();
        Assert.That((lux.Favorable, lux.FromMeta), Is.EqualTo((false, false)), "your note decides");
        Assert.That(lux.WinRate, Is.EqualTo(0.55).Within(1e-9), "OP.GG's number is still shown beside it");

        Assert.That(ranked.Select(c => c.ChampionId), Is.EqualTo(new[] { "Ahri", "Annie", "Lux" }).Or.EqualTo(new[] { "Ahri", "Lux", "Annie" }));
        Assert.That(CounterPickScorer.Rank(["Zed"], notes, [E("Ahri", role: Mid)], false).Single().Reasons, Is.Empty, "no stats: notes only, as before");
    }

    [Test]
    public void Groups_without_a_role_use_the_champions_main_role()
    {
        var meta = Index([S("Ahri", Mid, 90000), S("Ahri", Position.Top, 3000), S("Zed", Mid)],
            [V("Ahri", Mid, "Zed", 0.56), V("Ahri", Position.Top, "Zed", 0.40)]);
        var ahri = CounterPickScorer.Rank(["Zed"], [], [E("Ahri")], false, meta: meta).Single();
        Assert.That(ahri.Reasons.Single().Favorable, Is.True);
        Assert.That(ahri.Reasons.Single().Role, Is.EqualTo(Mid));
        var top = CounterPickScorer.Rank(["Zed"], [], [E("Ahri", role: Position.Top)], false, meta: meta).Single();
        Assert.That(top.Reasons.Single().Favorable, Is.False);
    }

    [Test]
    public void Outside_the_roster_OPGG_suggests_the_ten_best_in_the_role()
    {
        var champions = Enumerable.Range(0, 15).Select(i => "C" + i.ToString("00")).ToList();
        var meta = Index(champions.Select(c => S(c, Mid)).Append(S("Zed", Mid)).Append(S("Garen", Position.Top)),
            champions.Select((c, i) => V(c, Mid, "Zed", 0.40 + i * 0.01)).Append(V("Garen", Position.Top, "Zed", 0.70)));
        var ranked = CounterPickScorer.Rank(["Zed"], [M("Lux", "Zed", MatchupKind.GoodAgainst)], [E("C14", role: Mid)], true, Mid, meta);

        var outside = ranked.Where(c => !c.InRoster).Select(c => c.ChampionId).ToList();
        Assert.That(outside, Does.Contain("Lux"), "champions your notes mention still come");
        var suggested = outside.Where(c => c != "Lux").ToList();
        Assert.That(suggested, Has.Count.EqualTo(2), "only 52%+ picks: C12 (52%) and C13 (53%); C14 is yours");
        Assert.That(suggested, Is.EqualTo(new[] { "C13", "C12" }));
        Assert.That(outside, Does.Not.Contain("Garen"), "not played in the scope's role");

        var lots = Index(champions.Select(c => S(c, Mid)).Append(S("Zed", Mid)), champions.Select(c => V(c, Mid, "Zed", 0.60)));
        Assert.That(CounterPickScorer.Rank(["Zed"], [], [], true, Mid, lots), Has.Count.EqualTo(CounterPickScorer.OutsideSuggestions));
        Assert.That(CounterPickScorer.Rank(["Zed"], [], [], false, Mid, lots), Is.Empty);
    }

    [Test]
    public void Bans_count_OPGG_threats_from_common_opponents_only()
    {
        var meta = Index([S("Ahri", Mid), S("Syndra", Mid), S("Zed", Mid), S("Fizz", Mid), S("Kassadin", Mid, 3000, estimated: true)],
        [
            V("Ahri", Mid, "Zed", 0.45), V("Syndra", Mid, "Zed", 0.47),
            V("Ahri", Mid, "Fizz", 0.46),
            V("Ahri", Mid, "Kassadin", 0.30), // estimated in mid: not someone you'll meet often
        ]);
        var bans = BanSuggester.Suggest([], [E("Ahri", role: Mid), E("Syndra", ChampionPriority.Secondary, Mid)], meta: meta);
        Assert.That(bans.Select(b => b.OpponentId), Is.EqualTo(new[] { "Zed", "Fizz" }));
        Assert.That(bans[0].Threatened.Select(t => t.FromMeta), Is.All.True);
        Assert.That(bans[0].Threatened[0].WinRate, Is.EqualTo(0.45).Within(1e-9));

        // Your note that Ahri beats Zed counts as an answer, not a threat.
        var noted = BanSuggester.Suggest([M("Ahri", "Zed", MatchupKind.GoodAgainst)], [E("Ahri", role: Mid), E("Syndra", ChampionPriority.Secondary, Mid)], meta: meta);
        var zed = noted.Single(b => b.OpponentId == "Zed");
        Assert.That(zed.Answers, Is.EqualTo(1));
        Assert.That(zed.Threatened.Select(t => t.Scoped.Entry.ChampionId), Is.EqualTo(new[] { "Syndra" }));
    }

    [Test]
    public void Pool_check_finds_enemies_nobody_beats()
    {
        var meta = Index([S("Zed", Mid, pickRate: 0.10), S("Fizz", Mid, pickRate: 0.08), S("Yasuo", Mid, pickRate: 0.06), S("Lux", Mid, pickRate: 0.04), S("Ahri", Mid, pickRate: 0.03)],
        [
            V("Ahri", Mid, "Zed", 0.53),
            V("Ahri", Mid, "Fizz", 0.47), V("Annie", Mid, "Fizz", 0.49),
            V("Ahri", Mid, "Yasuo", 0.55), // but your note says weak
        ]);
        var entries = new[] { E("Ahri").Entry, E("Annie").Entry };
        var rows = PoolCheck.Run(meta, Mid, entries, [M("Ahri", "Yasuo", MatchupKind.WeakAgainst), M("Annie", "Lux", MatchupKind.GoodAgainst)]);

        Assert.That(rows.Select(r => r.Enemy.Champion), Is.EqualTo(new[] { "Zed", "Fizz", "Yasuo", "Lux", "Ahri" }), "most picked first");
        Assert.That(rows.Where(r => r.Covered).Select(r => r.Enemy.Champion), Is.EqualTo(new[] { "Zed", "Lux" }));
        var fizz = rows.Single(r => r.Enemy.Champion == "Fizz");
        Assert.That(fizz.Best!.Entry.ChampionId, Is.EqualTo("Annie"), "closest to beating it");
        Assert.That(rows.Single(r => r.Enemy.Champion == "Ahri").Best, Is.Null, "your Ahri isn't an answer to Ahri; Annie has no numbers");
        Assert.That(rows.Single(r => r.Enemy.Champion == "Yasuo").Covered, Is.False, "your note decides");
    }
}
