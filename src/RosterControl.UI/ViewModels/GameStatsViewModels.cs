using RosterControl.Core.GameData;
using RosterControl.Core.Rules;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// Where the player spent their time, for one game or many: a heat map over the map (seen from the blue side for many
/// games, so red side games are turned around), and the share of minute marks in each zone beside their lane opponent's.
/// </summary>
public sealed class MapTimeViewModel
{
    /// <param name="opponentLabel">The opponent's rows' name (capitalised); <paramref name="opponentInText"/> the same in a sentence.</param>
    public MapTimeViewModel(string version, MapTimeTrends trends, string? opponentLabel, string? opponentInText, bool manyGames)
    {
        MapUrl = AssetUrls.Map(version, 11);
        var most = Math.Max(1, trends.Heat.Select(c => c.Count).DefaultIfEmpty(1).Max());
        var total = Math.Max(1, trends.Heat.Sum(c => c.Count));
        Heat = trends.Heat.Select(c => new MapHeatCell(c.Column, c.Row, (double)c.Count / most,
            manyGames ? L.F("{0} of your minute marks here", PlayerStatsFormat.Percent((double)c.Count / total))
                : L.P("Here at {0} minute mark", "Here at {0} minute marks", c.Count))).ToList();
        HasSamples = trends.Mine.Samples > 0;
        var theirs = trends.Theirs.Samples > 0;
        var them = opponentLabel ?? L.T("Lane opponent");
        var themText = opponentInText ?? them;
        var rows = new List<RowBarItem>();
        foreach (var zone in Enum.GetValues<MapZone>())
        {
            var mine = trends.Mine[zone];
            rows.Add(new RowBarItem(ZoneName(zone), double.IsNaN(mine) ? 0 : mine, Pct(mine), L.F("{0} · you: {1}", ZoneName(zone), Pct(mine)), Palette.Gold, true, zone != MapZone.Base));
            if (theirs)
                rows.Add(new RowBarItem(them, trends.Theirs[zone], Pct(trends.Theirs[zone]), L.F("{0} · {1}: {2}", ZoneName(zone), them, Pct(trends.Theirs[zone])), Palette.Muted));
        }
        Zones = rows;
        Summary = !HasSamples ? L.T("No places in these timelines.")
            : theirs ? L.F("You spent {0} of your time on their half of the map, {1} {2}.", Pct(trends.Mine.EnemyHalf), themText, Pct(trends.Theirs.EnemyHalf))
            : L.F("You spent {0} of your time on their half of the map.", Pct(trends.Mine.EnemyHalf));
        Legend = theirs ? L.F("Gold bars: you; grey bars: {0}.", themText) + " " : "";
        Legend += manyGames
            ? L.T("From where you were at each minute mark of the timelines: a sample, not every second. Red side games are turned around so your base is at the bottom left.")
            : L.T("From where you were at each minute mark of the timeline: a sample, not every second.");
    }

    public string MapUrl { get; }
    public IReadOnlyList<MapHeatCell> Heat { get; }
    public IReadOnlyList<RowBarItem> Zones { get; }
    public bool HasSamples { get; }
    public string Summary { get; }
    public string Legend { get; }

    private static string Pct(double share) => double.IsNaN(share) ? "–" : PlayerStatsFormat.Percent(share);

    public static string ZoneName(MapZone zone) => zone switch
    {
        MapZone.Base => L.T("Your base"),
        MapZone.Lane => L.T("Your side's lanes"),
        MapZone.Jungle => L.T("Your jungle"),
        MapZone.River => L.T("River"),
        MapZone.EnemyJungle => L.T("Their jungle"),
        MapZone.EnemyLane => L.T("Their side's lanes"),
        _ => L.T("Their base"),
    };
}

/// <summary>
/// Where gold came from, for one game or the average of many: a bar of parts for the player and one for their lane
/// opponent (minions and camps, kills and shutdowns, objectives, gold over time, the rest in grey), the part that
/// differs most between them, and what's estimated.
/// </summary>
public sealed class GoldSourcesViewModel
{
    private static readonly (string Key, GoldSource[] Sources)[] Groups =
    [
        ("farm", [GoldSource.Minions, GoldSource.Monsters]),
        ("kills", [GoldSource.Kills, GoldSource.Shutdowns]),
        ("objectives", [GoldSource.Objectives]),
        ("passive", [GoldSource.Passive]),
        ("other", [GoldSource.Other]),
    ];

    /// <param name="fromRiot">Games whose kills, shutdowns and objectives are Riot's figures, of <paramref name="games"/>.</param>
    /// <param name="opponentLabel">The opponent's bar's name (capitalised); <paramref name="opponentInText"/> the same in a sentence.</param>
    public GoldSourcesViewModel(Func<GoldSource, double> mine, Func<GoldSource, double>? theirs, string? opponentLabel, string? opponentInText, int games, int fromRiot)
    {
        var them = opponentLabel ?? L.T("Lane opponent");
        var themText = opponentInText ?? them;
        Mine = Segments(mine);
        Theirs = theirs is null ? [] : Segments(theirs);
        HasTheirs = theirs is not null;
        TheirLabel = them;
        double Share(Func<GoldSource, double> of, string key)
        {
            var total = Enum.GetValues<GoldSource>().Sum(of);
            return total <= 0 ? double.NaN : Groups.First(g => g.Key == key).Sources.Sum(of) / total;
        }
        // The takeaway: the part that differs most from the opponent's, else the biggest.
        if (theirs is not null)
        {
            var (key, gap) = Groups.Where(g => g.Key != "other").Select(g => (g.Key, Gap: Share(mine, g.Key) - Share(theirs, g.Key)))
                .Where(x => double.IsFinite(x.Gap)).MaxBy(x => Math.Abs(x.Gap));
            Summary = key is null ? "" : L.F("{0}: {1} of your gold, {2} for {3}.", GroupName(key), PlayerStatsFormat.Percent(Share(mine, key)),
                PlayerStatsFormat.Percent(Share(theirs, key)), themText);
        }
        else
        {
            var key = Groups.Where(g => g.Key != "other").MaxBy(g => Share(mine, g.Key)).Key;
            Summary = L.F("{0}: {1} of your gold.", GroupName(key), PlayerStatsFormat.Percent(Share(mine, key)));
        }
        var riot = fromRiot == games ? L.T("Kills, shutdowns and objectives are Riot's figures.")
            : fromRiot == 0 ? L.T("Kills are worked out from the victims' levels; shutdowns and objectives are in the rest (the timeline is older).")
            : L.F("Kills, shutdowns and objectives are Riot's figures in {0} of {1} games; in the older ones kills are worked out and the others are in the rest.", fromRiot, games);
        Caption = L.T("Minions, camps and the gold over time are worked out from the game's gold values.") + " " + riot + " "
            + L.T("The rest is assists, turret plates, the team's gold for towers and monsters, items that make gold, and what the estimates are off by.");
    }

    public IReadOnlyList<BarSegment> Mine { get; }
    public IReadOnlyList<BarSegment> Theirs { get; }
    public bool HasTheirs { get; }
    public string TheirLabel { get; }
    public string Summary { get; }
    public string Caption { get; }

    private static string GroupName(string key) => key switch
    {
        "farm" => L.T("Minions and camps"),
        "kills" => L.T("Kills and shutdowns"),
        "objectives" => L.T("Objectives"),
        "passive" => L.T("Gold over time"),
        _ => L.T("The rest"),
    };

    private static IReadOnlyList<BarSegment> Segments(Func<GoldSource, double> of) => Groups.Select((g, i) =>
    {
        var value = g.Sources.Sum(of);
        var text = L.F("{0} gold", value.ToString("N0", L.Culture));
        if (g.Key == "farm") text += " · " + L.F("minions {0}, camps {1}", of(GoldSource.Minions).ToString("N0", L.Culture), of(GoldSource.Monsters).ToString("N0", L.Culture));
        if (g.Key == "kills" && of(GoldSource.Shutdowns) > 0) text += " · " + L.F("{0} from shutdowns", of(GoldSource.Shutdowns).ToString("N0", L.Culture));
        return new BarSegment(GroupName(g.Key), value, i, text, g.Key == "other" ? Palette.Muted : null);
    }).ToList();
}

/// <summary>CS efficiency's rows: each phase, the player's share (gold) and their lane opponent's (grey).</summary>
public static class CsEfficiencyRows
{
    public static string PhaseName(int index) => index switch
    {
        0 => L.T("0–10 min"),
        1 => L.T("10–20 min"),
        _ => L.T("20 min on"),
    };

    public static IReadOnlyList<RowBarItem> Rows(IReadOnlyList<double> mine, IReadOnlyList<double>? theirs, string? opponentName)
    {
        var them = opponentName ?? L.T("Lane opponent");
        var rows = new List<RowBarItem>();
        for (var i = 0; i < mine.Count; i++)
        {
            if (double.IsNaN(mine[i])) continue;
            rows.Add(new RowBarItem(PhaseName(i), mine[i], PlayerStatsFormat.Percent(mine[i]), L.F("{0} · you: {1}", PhaseName(i), PlayerStatsFormat.Percent(mine[i])), Palette.Gold, true, i > 0));
            if (theirs is not null && i < theirs.Count && !double.IsNaN(theirs[i]))
                rows.Add(new RowBarItem(them, theirs[i], PlayerStatsFormat.Percent(theirs[i]), L.F("{0} · {1}: {2}", PhaseName(i), them, PlayerStatsFormat.Percent(theirs[i])), Palette.Muted));
        }
        return rows;
    }

    public static string Caption(bool jungle) => jungle
        ? L.T("Your camp CS against your side's six camps taken the moment each is up (4 CS each), so a full clear every time is 100%; invading can take you past it. The Rift Scuttler and epic monsters aren't counted.")
        : L.T("Your minion CS against one lane's minions (the waves come on a fixed schedule), so last-hitting every minion of your lane is 100%; taking other lanes' waves can take you past it. Super minions aren't counted.");

    public static string Summary(IReadOnlyList<double> mine, bool jungle)
    {
        var parts = mine.Select((v, i) => (v, i)).Where(x => !double.IsNaN(x.v)).Select(x => L.F("{0} {1}", PhaseName(x.i), PlayerStatsFormat.Percent(x.v))).ToList();
        if (parts.Count == 0) return "";
        return (jungle ? L.T("Your side's camp CS you took:") : L.T("One lane's minions you took:")) + " " + string.Join(" · ", parts);
    }
}
