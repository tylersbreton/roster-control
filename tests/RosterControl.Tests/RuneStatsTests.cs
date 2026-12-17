using System.Globalization;
using RosterControl.Core.GameData;
using RosterControl.Core.Rules;

namespace RosterControl.Tests;

public class RuneStatsTests
{
    private const string Me = "me-puuid-0000000000000000000000000000000000000000000000000000000000000000000";
    private const int Ahri = 103;
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");

    [Test]
    public void Post_game_lines_are_read_as_amounts_times_percents_and_text()
    {
        var electrocute = RuneStats.Parse(["Total Damage Dealt: @eogvar1@"]).Single();
        Assert.That((electrocute.Label, electrocute.Kind, electrocute.HasPerMinute), Is.EqualTo(("Total Damage Dealt", RuneStatKind.Amount, true)));
        Assert.That(RuneStats.Format(electrocute, [1840, 0, 0], En), Is.EqualTo("1,840"));

        // A time as minutes and seconds; Magical Footwear writes the seconds as two numbers.
        var waterwalking = RuneStats.Parse(["Total time active: @eogvar1@:@eogvar2@"]).Single();
        Assert.That((waterwalking.Kind, RuneStats.Value(waterwalking, [2, 35, 0])), Is.EqualTo((RuneStatKind.Duration, (double?)155)));
        Assert.That(RuneStats.Format(waterwalking, [2, 35, 0], En), Is.EqualTo("2:35"));
        var boots = RuneStats.Parse(["Boots Arrival Time: @eogvar1@:@eogvar2@@eogvar3@"]).Single();
        Assert.That(RuneStats.Format(boots, [10, 0, 5], En), Is.EqualTo("10:05"));
        Assert.That(boots.HasPerMinute, Is.False, "a time isn't counted per minute");

        // A percent keeps its sign and isn't per minute; units after the number stay.
        var conditioning = RuneStats.Parse(["Percent of game active: @eogvar1@%", "Total Bonus Armor: @eogvar2@"]);
        Assert.That(conditioning.Select(l => (l.Label, l.HasPerMinute)), Is.EqualTo(new[] { ("Percent of game active", false), ("Total Bonus Armor", true) }));
        Assert.That(RuneStats.Format(conditioning[0], [64, 0, 0], En), Is.EqualTo("64%"));

        // Two lines in one (a break), and two numbers in one line.
        Assert.That(RuneStats.Parse(["Max Attack Speed Uptime: @eogvar1@:@eogvar2@<br>Damage Dealt: @eogvar3@"]).Select(l => l.Kind),
            Is.EqualTo(new[] { RuneStatKind.Duration, RuneStatKind.Amount }));
        var jack = RuneStats.Parse(["Bonus stats gained: @eogvar1@ - @eogvar2@"]).Single();
        Assert.That((jack.Kind, RuneStats.Format(jack, [3, 5, 0], En)), Is.EqualTo((RuneStatKind.Text, "3 - 5")));

        // Other languages: a full-width colon, a trailing full stop.
        Assert.That(RuneStats.Parse(["PO gagnées : @eogvar2@."]).Single().Label, Is.EqualTo("PO gagnées"));
        Assert.That(RuneStats.Parse(["合計ダメージ：@eogvar1@"]).Single().Label, Is.EqualTo("合計ダメージ"));
    }

    [Test]
    public void Community_Dragon_labels_every_rune_that_reports_numbers()
    {
        var game = Fixtures.Game;
        Assert.That(RuneStats.Lines(game, 8112).Single().Label, Is.EqualTo("Total Damage Dealt"), "Electrocute");
        Assert.That(RuneStats.Lines(game, 8369).Select(l => l.Label), Is.EqualTo(new[] { "Damage Dealt", "Gold Gained" }), "First Strike");
        Assert.That(RuneStats.Lines(game, 8347), Is.Empty, "Cosmic Insight reports nothing");
    }

    [Test]
    public void Averages_count_only_your_games_on_the_champion_in_the_mode_per_game_and_per_minute()
    {
        var game = Fixtures.Game;
        var history = new RiotHistory(new RiotAccount("na1", Me, "TBiggs", "1414"),
        [
            Match(1, RiotQueues.RankedSolo, Ahri, win: true, minutes: 20, electrocute: 1000),
            Match(2, RiotQueues.NormalDraft, Ahri, win: false, minutes: 30, electrocute: 2000),
            Match(3, RiotQueues.Aram, Ahri, win: true, minutes: 15, electrocute: 5000),              // ARAM: apart
            Match(4, RiotQueues.RankedSolo, 238, win: true, minutes: 25, electrocute: 9000),          // another champion
            Match(5, RiotQueues.RankedSolo, Ahri, win: true, minutes: 25, electrocute: 9000, remake: true),
            Match(6, RiotQueues.RankedSolo, Ahri, win: true, minutes: 25, electrocute: null),         // saved before format 6
        ], [], [], null, 0, null);

        var rift = RuneStats.Averages(history, Ahri, RiotGameMode.Rift, game);
        Assert.That(rift[0].Rune, Is.EqualTo(8112), "the keystone first");
        var electrocute = rift[0];
        Assert.That((electrocute.Games, electrocute.Wins), Is.EqualTo((2, 1)));
        Assert.That(electrocute.Lines[0].PerGame, Is.EqualTo(1500));
        Assert.That(electrocute.Lines[0].PerMinute, Is.EqualTo(60), "3,000 damage over 50 minutes");
        // Magical Footwear's boots time: averaged as a time, not per minute.
        var boots = rift.Single(a => a.Rune == 8304);
        Assert.That((RuneStats.FormatValue(boots.Lines[0].Line, boots.Lines[0].PerGame, En), boots.Lines[0].PerMinute), Is.EqualTo(("10:05", (double?)null)));

        Assert.That(RuneStats.Averages(history, Ahri, RiotGameMode.Aram, game).Single(a => a.Rune == 8112).Lines[0].PerGame, Is.EqualTo(5000));

        // A game against the average a minute: 20% either way.
        Assert.That(RuneStats.Compare(electrocute.Lines[0], 3, 1800, 20), Is.EqualTo(1), "90 a minute against 60");
        Assert.That(RuneStats.Compare(electrocute.Lines[0], 3, 1200, 20), Is.EqualTo(0));
        Assert.That(RuneStats.Compare(electrocute.Lines[0], 3, 600, 20), Is.EqualTo(-1));
        Assert.That(RuneStats.Compare(electrocute.Lines[0], 2, 1800, 20), Is.Null, "too few games to compare with");
    }

    private static RiotMatch Match(long number, int queue, int champion, bool win, int minutes, double? electrocute, bool remake = false)
    {
        IReadOnlyList<IReadOnlyList<double>>? vars = electrocute is { } e ? [[e, 0, 0], [300, 0, 0], [18, 0, 0], [450, 4, 0], [10, 0, 5], [0, 0, 0]] : null;
        var runes = new RiotRunes(8100, 8300, [8112, 8139, 8138, 8135, 8304, 8347], [5008, 5008, 5001], vars);
        var aram = queue == RiotQueues.Aram;
        var me = new RiotPlayer(Me, "TBiggs", "1414", 100, aram ? null : "MIDDLE", champion, win, 5, 2, 7, 15, 180, 10000, 20000, 15000, 25,
            [3089, 0, 0, 0, 0, 0, 3340], [4, 14], runes);
        return new RiotMatch(RiotMatch.Format, $"NA1_{number}", "na1", queue, aram ? 12 : 11, aram ? "ARAM" : "CLASSIC", "16.23.1", "16.23",
            1_796_000_000_000 + number * 3_600_000, minutes * 60, remake, [new RiotTeam(100, win, []), new RiotTeam(200, !win, [])], [me]);
    }
}
