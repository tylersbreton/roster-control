using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;

namespace RosterControl.Tests;

/// <summary>The Draft page: your best pick at each step, blind or into your lane opponent; enemy roles; damage mix.</summary>
public class DraftAdvisorTests
{
    private static readonly Position Mid = Position.Middle;

    private static ScopedEntry E(string c, ChampionPriority p = ChampionPriority.Main, int proficiency = 3) => CounterPickScorerTests.E(c, p, proficiency, Mid);

    private static Matchup M(string c, string o, MatchupKind k, Position? role = null) => CounterPickScorerTests.M(c, o, k, "", role);

    private static MetaStat S(string champion, Position position, double pickRate = 0.05, double winRate = 0.5, double roleRate = 0.9) =>
        new(champion, position, 50000, winRate, pickRate, 0.01, roleRate);

    private static MetaMatchup V(string champion, string opponent, double winRate, Position? position = null) =>
        new(champion, position ?? Mid, opponent, 1000, (int)Math.Round(winRate * 1000));

    private static MetaIndex Index(IEnumerable<MetaStat> stats, IEnumerable<MetaMatchup> matchups) =>
        new(new MetaDay(new DateOnly(2026, 12, 1), "16.23", DateTimeOffset.UnixEpoch, stats.ToList(), matchups.ToList()));

    private static DraftState State(string[]? bans = null, string[]? allies = null, params DraftEnemy[] enemies) =>
        new(Mid, bans ?? [], allies ?? [], enemies);

    /// <summary>
    /// Mid: Zed (half the picks), Fizz (30%), Kassadin (20%). Ahri wins most lanes but Kassadin counters her; Orianna is
    /// steady everywhere.
    /// </summary>
    private static MetaIndex Mids() => Index(
        [S("Zed", Mid, 0.10), S("Fizz", Mid, 0.06), S("Kassadin", Mid, 0.04), S("Ahri", Mid, 0, 0.51), S("Orianna", Mid, 0, 0.5), S("Syndra", Mid, 0, 0.52)],
        [
            V("Ahri", "Zed", 0.53), V("Ahri", "Fizz", 0.53), V("Ahri", "Kassadin", 0.44),
            V("Orianna", "Zed", 0.51), V("Orianna", "Fizz", 0.51), V("Orianna", "Kassadin", 0.51),
            V("Syndra", "Zed", 0.56), V("Syndra", "Fizz", 0.55), V("Syndra", "Kassadin", 0.54),
        ]);

    [Test]
    public void Blind_pick_weighs_every_likely_opponent_and_counter_risk()
    {
        var advice = DraftAdvisor.Advise(State(), [E("Ahri"), E("Orianna")], [], Mids());
        Assert.That(advice.Blind, Is.True);
        Assert.That(advice.LikelyOpponents.Select(l => l.ChampionId), Is.EqualTo(new[] { "Zed", "Fizz", "Kassadin" }));
        var ahri = advice.Pool.Single(o => o.ChampionId == "Ahri");
        Assert.That(ahri.ExpectedWinRate, Is.EqualTo(0.5 * 0.53 + 0.3 * 0.53 + 0.2 * 0.44).Within(1e-9));
        Assert.That(ahri.Risk, Is.EqualTo(0.2).Within(1e-9), "Kassadin is a fifth of the likely opponents");
        Assert.That(ahri.Threats.Single().ChampionId, Is.EqualTo("Kassadin"));
        Assert.That(advice.Pool.Select(o => o.ChampionId), Is.EqualTo(new[] { "Orianna", "Ahri" }), "51% with no counters beats 51.2% with a hard counter");
    }

    [Test]
    public void Banned_and_picked_champions_leave_the_likely_opponents()
    {
        var advice = DraftAdvisor.Advise(State(bans: ["Kassadin"]), [E("Ahri"), E("Orianna")], [], Mids());
        Assert.That(advice.LikelyOpponents.Select(l => l.ChampionId), Is.EqualTo(new[] { "Zed", "Fizz" }));
        Assert.That(advice.LikelyOpponents[0].Share, Is.EqualTo(0.625).Within(1e-9));
        var ahri = advice.Pool[0];
        Assert.That(ahri.ChampionId, Is.EqualTo("Ahri"), "with Kassadin banned, Ahri has no counter left");
        Assert.That(ahri.ExpectedWinRate, Is.EqualTo(0.53).Within(1e-9));
        Assert.That(ahri.Risk, Is.Zero);

        // An enemy pick in another role is gone too (it can't be picked again).
        var jungleZed = DraftAdvisor.Advise(State(enemies: new DraftEnemy("Zed", Position.Jungle)), [E("Ahri")], [], Mids());
        Assert.That(jungleZed.Blind, Is.True);
        Assert.That(jungleZed.LikelyOpponents.Select(l => l.ChampionId), Is.EqualTo(new[] { "Fizz", "Kassadin" }));
    }

    [Test]
    public void Your_champions_that_are_banned_or_taken_are_not_suggested()
    {
        var advice = DraftAdvisor.Advise(State(bans: ["Orianna"], allies: ["Syndra"]), [E("Ahri"), E("Orianna"), E("Syndra")], [], Mids());
        Assert.That(advice.Pool.Select(o => o.ChampionId), Is.EqualTo(new[] { "Ahri" }));
    }

    [Test]
    public void Once_the_lane_opponent_is_picked_the_head_to_head_decides_and_your_note_wins()
    {
        var meta = Mids();
        var advice = DraftAdvisor.Advise(State(enemies: new DraftEnemy("Kassadin", Mid)), [E("Ahri"), E("Orianna")], [], meta);
        Assert.That(advice.Blind, Is.False);
        Assert.That(advice.Pool.Select(o => o.ChampionId), Is.EqualTo(new[] { "Orianna", "Ahri" }));
        Assert.That(advice.Pool[1].Verdict, Is.EqualTo(-1), "44% is weak");
        Assert.That(advice.Pool[1].HeadToHead, Is.True);
        Assert.That(advice.Pool[1].ExpectedWinRate, Is.EqualTo(0.44).Within(1e-9));

        // Your note says Ahri is good into Kassadin: it decides over OP.GG's 44%.
        var noted = DraftAdvisor.Advise(State(enemies: new DraftEnemy("Kassadin", Mid)), [E("Ahri"), E("Orianna")],
            [M("Ahri", "Kassadin", MatchupKind.GoodAgainst)], meta);
        Assert.That(noted.Pool[0].ChampionId, Is.EqualTo("Ahri"));
        Assert.That(noted.Pool[0].Verdict, Is.EqualTo(1));
        Assert.That(noted.Pool[0].Reasons.Single().FromMeta, Is.False);
    }

    [Test]
    public void Notes_against_enemies_in_other_roles_count_a_little()
    {
        var meta = Mids();
        var plain = DraftAdvisor.Advise(State(enemies: new DraftEnemy("LeeSin", Position.Jungle)), [E("Ahri")], [], meta).Pool[0];
        var noted = DraftAdvisor.Advise(State(enemies: new DraftEnemy("LeeSin", Position.Jungle)), [E("Ahri")],
            [M("Ahri", "LeeSin", MatchupKind.WeakAgainst)], meta).Pool[0];
        Assert.That(noted.Reasons.Single().EnemyId, Is.EqualTo("LeeSin"));
        Assert.That(noted.Value, Is.EqualTo(plain.Value - DraftAdvisor.NoteWeight).Within(1e-9));
    }

    [Test]
    public void Priority_and_stars_break_near_ties()
    {
        var meta = Index([S("Zed", Mid, 0.1), S("Ahri", Mid, 0), S("Lux", Mid, 0)], [V("Ahri", "Zed", 0.505), V("Lux", "Zed", 0.507)]);
        var advice = DraftAdvisor.Advise(State(), [E("Lux", ChampionPriority.Learning), E("Ahri", ChampionPriority.Main)], [], meta);
        Assert.That(advice.Pool.Select(o => o.ChampionId), Is.EqualTo(new[] { "Ahri", "Lux" }), "0.2 points apart: your Main first");
    }

    [Test]
    public void Outside_suggestions_only_when_they_beat_your_best()
    {
        var advice = DraftAdvisor.Advise(State(), [E("Ahri"), E("Orianna")], [], Mids());
        Assert.That(advice.Outside.Select(o => o.ChampionId), Is.EqualTo(new[] { "Syndra" }), "Zed, Fizz and Kassadin have no numbers against the field");
        Assert.That(advice.Outside[0].InPool, Is.False);

        var withSyndra = DraftAdvisor.Advise(State(), [E("Syndra")], [], Mids());
        Assert.That(withSyndra.Outside, Is.Empty, "nothing outside beats Syndra");

        var unknown = DraftAdvisor.Advise(State(enemies: new DraftEnemy("Zed", Mid)), [E("Teemo"), E("Orianna", ChampionPriority.Learning)], [], Mids());
        Assert.That(unknown.Pool.Select(o => o.ChampionId), Is.EqualTo(new[] { "Orianna", "Teemo" }), "an even 51% before a champion OP.GG knows nothing about");
        var weak = DraftAdvisor.Advise(State(enemies: new DraftEnemy("Kassadin", Mid)), [E("Teemo"), E("Ahri")], [], Mids());
        Assert.That(weak.Pool.Select(o => o.ChampionId), Is.EqualTo(new[] { "Teemo", "Ahri" }), "but a known weak matchup goes last");

        var noMeta = DraftAdvisor.Advise(State(), [E("Ahri")], [], null);
        Assert.That(noMeta.Outside, Is.Empty);
        Assert.That(noMeta.Pool.Single().ExpectedWinRate, Is.Null);
    }

    [Test]
    public void Enemy_roles_are_guessed_each_once_around_the_ones_you_set()
    {
        var meta = Index(
            [
                S("LeeSin", Position.Jungle, roleRate: 0.95), S("Zed", Mid, roleRate: 0.8), S("Zed", Position.Top, roleRate: 0.1),
                S("Yasuo", Mid, roleRate: 0.6), S("Yasuo", Position.Top, roleRate: 0.3), S("Yasuo", Position.Bottom, roleRate: 0.1),
            ], []);
        double L(string c, Position p) => DraftAdvisor.RoleLikelihood(meta, c, [], p);

        var roles = DraftAdvisor.GuessRoles(["LeeSin", "Zed", "Yasuo"], [null, null, null], L);
        Assert.That(roles, Is.EqualTo(new Position?[] { Position.Jungle, Mid, Position.Top }), "Zed is likelier mid than Yasuo is");

        var set = DraftAdvisor.GuessRoles(["LeeSin", "Zed", "Yasuo"], [null, Position.Top, null], L);
        Assert.That(set, Is.EqualTo(new Position?[] { Position.Jungle, Position.Top, Mid }), "your role for Zed stays; Yasuo takes mid");

        // A champion OP.GG has no numbers for falls back to the roles Data Dragon/Meraki list.
        Assert.That(DraftAdvisor.RoleLikelihood(null, "Ambessa", [Position.Top], Position.Top), Is.GreaterThan(DraftAdvisor.RoleLikelihood(null, "Ambessa", [Position.Top], Mid)));
    }

    [Test]
    public void Damage_mix_warns_once_a_team_is_one_sided()
    {
        ChampionInfo C(string id, bool ap) => new(id, 1, id, "", [], id + ".png", [], new ChampionStats(600, 100, 300, 40, 340, 30, 4, 30, 2, 550, 60, 3, 0.65, 2, AdaptiveAp: ap));
        Assert.That(DamageMix.Of([C("Zed", false), C("LeeSin", false)]).Missing, Is.Null, "two picks: too early to say");
        Assert.That(DamageMix.Of([C("Zed", false), C("LeeSin", false), C("Jinx", false)]).Missing, Is.EqualTo(DamageKind.Magic));
        Assert.That(DamageMix.Of([C("Ahri", true), C("Lux", true), C("Brand", true)]).Missing, Is.EqualTo(DamageKind.Physical));
        Assert.That(DamageMix.Of([C("Ahri", true), C("Zed", false), C("Jinx", false)]).Missing, Is.Null);
    }

    [Test]
    public void Draft_order_is_the_ranked_snake()
    {
        Assert.That(DraftOrder.Picks.Select(p => (p.Side == DraftSide.Blue ? "B" : "R") + (p.Index + 1)),
            Is.EqualTo(new[] { "B1", "R1", "R2", "B2", "B3", "R3", "R4", "B4", "B5", "R5" }));
        Assert.That(DraftOrder.Number(DraftSide.Red, 2), Is.EqualTo(6));
    }
}
