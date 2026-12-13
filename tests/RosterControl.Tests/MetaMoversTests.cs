using RosterControl.Core.GameData;
using RosterControl.Core.Model;

namespace RosterControl.Tests;

/// <summary>The champions whose OP.GG win or pick rate moved most over the current patch.</summary>
public class MetaMoversTests
{
    private static readonly Position Mid = Position.Middle;
    private static readonly DateOnly First = new(2026, 12, 1);

    /// <summary>Days of stats: <paramref name="rows"/> gives each champion's (games, win rate) per day, oldest first.</summary>
    private static MetaHistory History(string[] patches, params (string Champion, Position Position, (int Games, double WinRate)[] Days)[] rows) =>
        new(patches.Select((patch, d) => new MetaDay(First.AddDays(d), patch, DateTimeOffset.UnixEpoch,
            rows.Where(r => r.Days.Length > d && r.Days[d].Games > 0)
                .Select(r => new MetaStat(r.Champion, r.Position, r.Days[d].Games, r.Days[d].WinRate, 0.05, 0.01, 0.9)).ToList(), [])).ToList(), null);

    private static MetaMoverList WinRate(MetaHistory history, Func<string, Position?>? roleFor = null) =>
        MetaMovers.For(history, s => s.WinRate, roleFor ?? (_ => Mid), minGames: 2000, count: 2);

    [Test]
    public void Risers_and_fallers_since_the_patch_began()
    {
        var history = History(["16.22", "16.23", "16.23", "16.23"],
            ("Ahri", Mid, [(9000, 0.40), (3000, 0.50), (6000, 0.52), (9000, 0.53)]),
            ("Zed", Mid, [(9000, 0.60), (3000, 0.52), (6000, 0.50), (9000, 0.49)]),
            ("Lux", Mid, [(9000, 0.50), (3000, 0.50), (6000, 0.505), (9000, 0.51)]),
            ("Annie", Mid, [(9000, 0.50), (3000, 0.50), (6000, 0.50), (9000, 0.50)]));
        var movers = WinRate(history);
        Assert.That(movers.Patch, Is.EqualTo("16.23"));
        Assert.That(movers.Since, Is.EqualTo(First.AddDays(1)), "the last patch's day isn't compared");
        Assert.That(movers.Risers.Select(m => m.Champion), Is.EqualTo(new[] { "Ahri", "Lux" }), "biggest rise first; at most 2 here");
        Assert.That(movers.Risers[0].Change, Is.EqualTo(0.03).Within(1e-9));
        Assert.That(movers.Risers[0].Values, Has.Count.EqualTo(3));
        Assert.That(movers.Fallers.Select(m => m.Champion), Is.EqualTo(new[] { "Zed" }), "no change isn't a fall");
        Assert.That(movers.Fallers[0].Change, Is.EqualTo(-0.03).Within(1e-9));
    }

    [Test]
    public void Few_games_are_left_out_and_the_first_days_need_a_tenth_of_them()
    {
        var history = History(["16.23", "16.23", "16.23"],
            ("Ahri", Mid, [(100, 0.30), (1000, 0.48), (5000, 0.50)]), // starts on the day it had 200+ games
            ("Hwei", Mid, [(500, 0.40), (1000, 0.45), (1500, 0.60)])); // under 2,000 on the newest day
        var movers = WinRate(history);
        Assert.That(movers.Risers.Select(m => m.Champion), Is.EqualTo(new[] { "Ahri" }));
        Assert.That(movers.Risers[0].From, Is.EqualTo(0.48), "the 100-game day is noise");
        Assert.That(movers.Risers[0].Since, Is.EqualTo(First.AddDays(1)));
    }

    [Test]
    public void One_day_into_a_patch_there_are_no_movers_yet()
    {
        var movers = WinRate(History(["16.22", "16.23"], ("Ahri", Mid, [(9000, 0.40), (9000, 0.50)])));
        Assert.That((movers.Patch, movers.Risers.Count, movers.Fallers.Count), Is.EqualTo(("16.23", 0, 0)));
        Assert.That(MetaMovers.For(MetaHistory.Empty, s => s.WinRate, _ => Mid), Is.SameAs(MetaMoverList.Empty));
    }

    [Test]
    public void Each_champion_is_compared_in_the_role_asked_for()
    {
        var history = History(["16.23", "16.23"],
            ("Ahri", Mid, [(9000, 0.50), (9000, 0.52)]),
            ("Ahri", Position.Top, [(3000, 0.40), (3000, 0.50)]));
        Assert.That(WinRate(history, _ => Mid).Risers.Single().Position, Is.EqualTo(Mid));
        Assert.That(WinRate(history, _ => Position.Top).Risers.Single().Change, Is.EqualTo(0.10).Within(1e-9));
        Assert.That(MetaMovers.For(history, s => s.PickRate, _ => Mid).Risers, Is.Empty, "pick rate didn't move");
    }
}
