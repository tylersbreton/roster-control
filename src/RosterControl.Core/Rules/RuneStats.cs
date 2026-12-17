using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using RosterControl.Core.GameData;

namespace RosterControl.Core.Rules;

/// <summary>What a rune's post-game line counts: an amount (damage, healing, gold…), a time (m:ss), or something else.</summary>
public enum RuneStatKind { Amount, Duration, Text }

/// <summary>
/// One of a rune's post-game lines, from Community Dragon's "Total Damage Dealt: @eogvar1@": the label ("Total Damage
/// Dealt") and the value part ("@eogvar1@"; "@eogvar1@:@eogvar2@" for a time, "@eogvar1@%" for a percent).
/// </summary>
public sealed record RuneStatLine(string Label, string Template, RuneStatKind Kind, int Var)
{
    /// <summary>A per-minute figure makes sense: an amount that adds up over a game (not a percent or a time).</summary>
    public bool HasPerMinute => Kind == RuneStatKind.Amount && !Template.Contains('%', StringComparison.Ordinal);
}

/// <summary>A rune's line averaged over the player's games: per game, and per minute of those games when it adds up.</summary>
public sealed record RuneLineAverage(RuneStatLine Line, double PerGame, double? PerMinute, IReadOnlyList<double> MeanVars);

/// <summary>A rune over the player's games on a champion: how often they took it, their wins, and its lines' averages.</summary>
public sealed record RuneAverage(int Rune, int Games, int Wins, IReadOnlyList<RuneLineAverage> Lines)
{
    public double WinRate => Games == 0 ? double.NaN : (double)Wins / Games;
}

/// <summary>
/// The numbers runes report about themselves (Riot's var1-3 in a game, format 6): Electrocute's damage, Conqueror's
/// healing, First Strike's damage and gold. Only what the rune itself did, not the player's damage while it was taken.
/// Riot gives a whole game's total, so averages are per game or per minute, never by time in the game.
/// </summary>
public static class RuneStats
{
    private static readonly Regex VarPattern = new(@"@eogvar([1-3])@", RegexOptions.Compiled);
    private static readonly Regex TimePattern = new(@"@eogvar([1-3])@\s*:\s*@eogvar([1-3])@(?:@eogvar([1-3])@)?", RegexOptions.Compiled);
    private static readonly Regex Labeled = new(@"^(?<label>[^@]*?)\s*[:：]\s*(?<value>.*@eogvar.*)$", RegexOptions.Compiled);
    private static readonly Regex Break = new(@"<br\s*/?>", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex Tag = new("<[^>]+>", RegexOptions.Compiled);
    private static readonly ConcurrentDictionary<string, IReadOnlyList<RuneStatLine>> Parsed = new();

    /// <summary>The rune's post-game lines in the game data's language; empty when Community Dragon has none for it.</summary>
    public static IReadOnlyList<RuneStatLine> Lines(GameDataSnapshot game, int rune) =>
        game.RuneStatTexts.TryGetValue(rune, out var texts) ? Parsed.GetOrAdd(string.Join("\n", texts), _ => Parse(texts)) : [];

    /// <summary>Parses Community Dragon's lines; a line with a break in it ("…@eogvar2@&lt;br&gt;Damage Dealt: …") becomes two.</summary>
    public static IReadOnlyList<RuneStatLine> Parse(IEnumerable<string> texts)
    {
        var lines = new List<RuneStatLine>();
        foreach (var part in texts.SelectMany(t => Break.Split(t)))
        {
            var text = Tag.Replace(part, "").Trim();
            if (!VarPattern.IsMatch(text)) continue;
            var m = Labeled.Match(text);
            var label = m.Success ? m.Groups["label"].Value.Trim() : VarPattern.Replace(text, "").Trim(' ', ':', '：', '.');
            var value = (m.Success ? m.Groups["value"].Value : text).Trim().TrimEnd('.', '。');
            var vars = VarPattern.Matches(value).Select(v => v.Groups[1].Value).Distinct().ToList();
            var kind = TimePattern.IsMatch(value) ? RuneStatKind.Duration : vars.Count == 1 ? RuneStatKind.Amount : RuneStatKind.Text;
            var first = int.Parse(VarPattern.Match(value).Groups[1].Value, CultureInfo.InvariantCulture);
            lines.Add(new RuneStatLine(label, value, kind, first));
        }
        return lines;
    }

    /// <summary>The line's figure in one game: the amount, or the time in seconds; null for a line that is neither.</summary>
    public static double? Value(RuneStatLine line, IReadOnlyList<double> vars) => line.Kind switch
    {
        RuneStatKind.Amount => Var(vars, line.Var),
        RuneStatKind.Duration when TimePattern.Match(line.Template) is { Success: true } t =>
            Var(vars, int.Parse(t.Groups[1].Value, CultureInfo.InvariantCulture)) * 60
            + (t.Groups[3].Success
                ? Var(vars, int.Parse(t.Groups[2].Value, CultureInfo.InvariantCulture)) * 10 + Var(vars, int.Parse(t.Groups[3].Value, CultureInfo.InvariantCulture))
                : Var(vars, int.Parse(t.Groups[2].Value, CultureInfo.InvariantCulture))),
        _ => null,
    };

    /// <summary>The line's value as the client writes it ("1,840", "2:35", "34%"), from a game's numbers or averaged ones.</summary>
    public static string Format(RuneStatLine line, IReadOnlyList<double> vars, CultureInfo culture)
    {
        if (line.Kind == RuneStatKind.Duration && Value(line, vars) is { } seconds)
            return TimePattern.Replace(line.Template, Time(seconds, culture));
        return VarPattern.Replace(line.Template, v => Number(Var(vars, int.Parse(v.Groups[1].Value, CultureInfo.InvariantCulture)), culture));
    }

    /// <summary>An averaged figure as the line writes it: an amount with the line's unit, a time as m:ss.</summary>
    public static string FormatValue(RuneStatLine line, double value, CultureInfo culture) => line.Kind switch
    {
        RuneStatKind.Duration => TimePattern.Replace(line.Template, Time(value, culture)),
        _ => VarPattern.Replace(line.Template, Number(value, culture)),
    };

    /// <summary>1,840 / 72 / 3.5: whole numbers from 10 on.</summary>
    public static string Number(double value, CultureInfo culture) => value.ToString(Math.Abs(value) >= 10 ? "N0" : "0.#", culture);

    private static string Time(double seconds, CultureInfo culture)
    {
        var s = (int)Math.Round(seconds);
        return (s / 60).ToString(culture) + ":" + (s % 60).ToString("00", culture);
    }

    private static double Var(IReadOnlyList<double> vars, int n) => n >= 1 && n <= vars.Count ? vars[n - 1] : 0;

    /// <summary>
    /// Each rune the player took on the champion (Riot's numeric key) in the mode's games that have runes' numbers (format
    /// 6; remakes left out): keystones first, then the most taken. Only the player's own games (the account's PUUID).
    /// </summary>
    public static IReadOnlyList<RuneAverage> Averages(RiotHistory history, int championKey, RiotGameMode mode, GameDataSnapshot game)
    {
        if (history.Account?.Puuid is not { } puuid) return [];
        var totals = new Dictionary<int, Totals>();
        foreach (var match in history.Matches)
        {
            if (match.Remake || match.Duration <= 0 || RiotQueues.ModeOf(match.Queue) != mode) continue;
            if (match.Player(puuid) is not { } me || me.Champion != championKey || me.Runes?.Vars is null) continue;
            var minutes = match.Duration / 60.0;
            foreach (var perk in me.Runes.Perks.Distinct())
            {
                if (me.Runes.VarsOf(perk) is not { } vars || game.Rune(perk) is null) continue;
                if (!totals.TryGetValue(perk, out var t)) totals[perk] = t = new Totals(Lines(game, perk));
                t.Add(vars, minutes, me.Win);
            }
        }
        return totals
            .Select(kv => kv.Value.ToAverage(kv.Key))
            .OrderBy(a => game.Rune(a.Rune)!.Row == 0 ? 0 : 1)
            .ThenByDescending(a => a.Games)
            .ThenBy(a => game.Rune(a.Rune)!.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// How a game's figure compares with the player's average a minute (games differ in length): above (1), below (−1) or
    /// about the same (0) at 20% either way; null without at least <paramref name="minGames"/> games to compare with.
    /// </summary>
    public static int? Compare(RuneLineAverage average, int games, double gameValue, double gameMinutes, int minGames = 3)
    {
        if (games < minGames || average.PerMinute is not { } perMinute || perMinute <= 0 || gameMinutes <= 0) return null;
        var ratio = gameValue / gameMinutes / perMinute;
        return ratio >= 1.2 ? 1 : ratio <= 0.8 ? -1 : 0;
    }

    private sealed class Totals(IReadOnlyList<RuneStatLine> lines)
    {
        private readonly double[] _sums = new double[lines.Count];
        private readonly double[] _vars = new double[3];
        private double _minutes;
        private int _games, _wins;

        public void Add(IReadOnlyList<double> vars, double minutes, bool win)
        {
            _games++;
            if (win) _wins++;
            _minutes += minutes;
            for (var i = 0; i < 3; i++) _vars[i] += Var(vars, i + 1);
            for (var i = 0; i < lines.Count; i++) _sums[i] += Value(lines[i], vars) ?? 0;
        }

        public RuneAverage ToAverage(int rune)
        {
            var mean = _vars.Select(v => v / _games).ToList();
            var averages = lines.Select((line, i) => new RuneLineAverage(line, _sums[i] / _games,
                line.HasPerMinute && _minutes > 0 ? _sums[i] / _minutes : null, mean)).ToList();
            return new RuneAverage(rune, _games, _wins, averages);
        }
    }
}
