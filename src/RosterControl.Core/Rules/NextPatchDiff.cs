using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using RosterControl.Core.GameData;

namespace RosterControl.Core.Rules;

/// <summary>An item as Community Dragon lists it (one language).</summary>
/// <param name="Description">The raw description (stats in a &lt;stats&gt; block, then passives and actives).</param>
public sealed record ItemFacts(string Id, string Name, string Description, int Gold, string? Icon);

/// <summary>A rune or summoner spell as Community Dragon lists it (one language).</summary>
/// <param name="Text">The raw description.</param>
/// <param name="Cooldown">Summoner spells only.</param>
public sealed record TextFacts(string Id, string Name, string Text, double? Cooldown, string? Icon);

/// <summary>
/// Compares items, runes and summoner spells between live and the test server, and keeps the history of each change
/// across test builds (<see cref="Merge"/>).
/// </summary>
public static partial class NextPatchDiff
{
    /// <summary>
    /// An item's changes: stats and gold as numbers (from the English description), the rest of its text as text.
    /// Null when nothing differs. <paramref name="live"/> or <paramref name="test"/> is null for a new or removed item.
    /// </summary>
    public static NextEntry? Item(ItemFacts? live, ItemFacts? test)
    {
        if (live is null && test is null) return null;
        var lines = new List<NextLine>();
        var before = live is null ? [] : ItemStats.Parse(live.Description);
        var after = test is null ? [] : ItemStats.Parse(test.Description);
        if (live is not null && test is not null)
        {
            foreach (var key in before.Select(Key).Concat(after.Select(Key)).Distinct())
            {
                var b = before.FirstOrDefault(s => Key(s) == key);
                var a = after.FirstOrDefault(s => Key(s) == key);
                if (b is not null && a is not null && Math.Abs(b.Value - a.Value) < 0.0001) continue;
                var direction = b is null ? ChangeDirection.Buff : a is null ? ChangeDirection.Nerf : a.Value > b.Value ? ChangeDirection.Buff : ChangeDirection.Nerf;
                lines.Add(new NextLine(new PatchChangeLine("", NextLineKinds.ItemStat, key.Name, b?.ValueText, a?.ValueText,
                    b is null ? null : [b.Value], a is null ? null : [a.Value], direction)));
            }
            if (live.Gold != test.Gold)
                lines.Add(new NextLine(new PatchChangeLine("", NextLineKinds.Gold, "gold", null, null, [live.Gold], [test.Gold],
                    test.Gold < live.Gold ? ChangeDirection.Buff : ChangeDirection.Nerf)));
        }
        else if (test is not null)
        {
            // A new item: its stats and price, as what it will have.
            foreach (var s in after)
                lines.Add(new NextLine(new PatchChangeLine("", NextLineKinds.ItemStat, s.Name, null, s.ValueText, null, [s.Value], ChangeDirection.Adjusted)));
            if (test.Gold > 0) lines.Add(new NextLine(new PatchChangeLine("", NextLineKinds.Gold, "gold", null, null, null, [test.Gold], ChangeDirection.Adjusted)));
        }

        var text = new NextText(live is null ? null : Plain(live.Description, dropStats: true), test is null ? null : Plain(test.Description, dropStats: true));
        if (live is not null && test is not null && lines.Count == 0 && !text.Changed && live.Name == test.Name) return null;
        var status = live is null ? NextStatus.New : test is null ? NextStatus.Removed : NextStatus.Changed;
        var shown = test ?? live!;
        return new NextEntry(NextKind.Item, shown.Id, shown.Name, shown.Icon, status, Overall(lines, text.Changed && status == NextStatus.Changed), lines,
            text.Changed || status != NextStatus.Changed ? text : null);
    }

    /// <summary>A rune's or summoner spell's changes: the cooldown as a number (spells), the rest as text.</summary>
    public static NextEntry? Text(NextKind kind, TextFacts? live, TextFacts? test)
    {
        if (live is null && test is null) return null;
        var lines = new List<NextLine>();
        if (live?.Cooldown is { } c0 && test?.Cooldown is { } c1 && Math.Abs(c0 - c1) > 0.0001)
            lines.Add(new NextLine(new PatchChangeLine("", PatchChangeKinds.Cooldown, PatchChangeKinds.Cooldown, null, null, [c0], [c1],
                c1 < c0 ? ChangeDirection.Buff : ChangeDirection.Nerf)));
        var text = new NextText(live is null ? null : Plain(live.Text, dropStats: false), test is null ? null : Plain(test.Text, dropStats: false));
        if (live is not null && test is not null && lines.Count == 0 && !text.Changed && live.Name == test.Name) return null;
        var status = live is null ? NextStatus.New : test is null ? NextStatus.Removed : NextStatus.Changed;
        var shown = test ?? live!;
        return new NextEntry(kind, shown.Id, shown.Name, shown.Icon, status, Overall(lines, text.Changed && status == NextStatus.Changed), lines,
            text.Changed || status != NextStatus.Changed ? text : null);
    }

    /// <summary>
    /// <paramref name="english"/>'s entry in another language: its name and text from <paramref name="live"/> and
    /// <paramref name="test"/> in that language (the numbers come from English, where stat names are known).
    /// </summary>
    public static NextEntry Localize(NextEntry english, string? liveName, string? liveText, string? testName, string? testText, bool dropStats)
    {
        var name = testName ?? liveName ?? english.Name;
        if (english.Text is null) return english with { Name = name };
        var text = new NextText(english.Text.Before is null || liveText is null ? english.Text.Before : Plain(liveText, dropStats),
            english.Text.After is null || testText is null ? english.Text.After : Plain(testText, dropStats));
        return english with { Name = name, Text = text };
    }

    private static (string Name, bool Percent) Key(StatTotal s) => (s.Name, s.IsPercent);

    private static ChangeDirection Overall(IReadOnlyList<NextLine> lines, bool textChanged)
    {
        var live = lines.Where(l => !l.Reverted).ToList();
        if (textChanged || live.Count == 0) return ChangeDirection.Adjusted;
        return live.All(l => l.Line.Direction == ChangeDirection.Buff) ? ChangeDirection.Buff
            : live.All(l => l.Line.Direction == ChangeDirection.Nerf) ? ChangeDirection.Nerf
            : ChangeDirection.Adjusted;
    }

    // ---- Game text → plain text ----

    [GeneratedRegex(@"<stats>.*?</stats>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex StatsBlock();

    [GeneratedRegex(@"<br\s*/?>|</p>", RegexOptions.IgnoreCase)]
    private static partial Regex LineBreak();

    [GeneratedRegex(@"<li>", RegexOptions.IgnoreCase)]
    private static partial Regex ListItem();

    [GeneratedRegex(@"<[^>]*>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"[ \t\u00a0]+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex BlankLines();

    /// <summary>
    /// Game text without its markup: line breaks kept, list items as "• ", entities decoded. Items' stats are compared
    /// as numbers, so <paramref name="dropStats"/> leaves their block out.
    /// </summary>
    public static string Plain(string? html, bool dropStats)
    {
        if (string.IsNullOrEmpty(html)) return "";
        var text = dropStats ? StatsBlock().Replace(html, "") : html;
        text = LineBreak().Replace(text, "\n");
        text = ListItem().Replace(text, "\n• ");
        text = WebUtility.HtmlDecode(Tag().Replace(text, ""));
        var lines = text.Replace("\r", "").Split('\n').Select(l => Spaces().Replace(l, " ").Trim());
        return BlankLines().Replace(string.Join("\n", lines), "\n\n").Trim();
    }

    // ---- History across test builds ----

    /// <summary>
    /// <paramref name="current"/> with each line's and text's history carried over from <paramref name="previous"/>
    /// (the last test build's preview of the same patch): unchanged ones keep when they changed, ones that changed
    /// since get <paramref name="now"/> and what they were, and ones that went back to live stay listed as reverted.
    /// A new patch starts without history.
    /// </summary>
    public static NextPatch Merge(NextPatch current, NextPatch? previous, DateTimeOffset now)
    {
        if (previous is null || previous.Patch != current.Patch) return current with { ChangedAt = now };
        var changed = false;
        var entries = new List<NextEntry>();
        foreach (var entry in current.Entries)
        {
            var old = previous.Find(entry.Kind, entry.Id);
            var lines = new List<NextLine>();
            foreach (var line in entry.Lines)
            {
                var was = old?.Lines.FirstOrDefault(l => l.Key == line.Key);
                if (was is null || was.Reverted)
                {
                    // New since the last build (or changing again after going back to live).
                    lines.Add(line with { Updated = now, Was = was?.Line.After, WasTo = was?.Line.To });
                    changed = true;
                }
                else if (Same(was.Line, line.Line)) lines.Add(line with { Updated = was.Updated, Was = was.Was, WasTo = was.WasTo });
                else
                {
                    lines.Add(line with { Updated = now, Was = was.Line.After, WasTo = was.Line.To });
                    changed = true;
                }
            }
            // Lines that went back to live: listed as reverted, with the value they had.
            foreach (var was in old?.Lines.Where(l => entry.Lines.All(x => x.Key != l.Key)) ?? [])
            {
                if (was.Reverted) lines.Add(was);
                else
                {
                    lines.Add(Revert(was, now));
                    changed = true;
                }
            }

            var text = entry.Text;
            if (text is not null && old?.Text is { } oldText)
            {
                if (oldText.After == text.After) text = text with { Updated = oldText.Updated, Was = oldText.Was };
                else
                {
                    text = text with { Updated = now, Was = oldText.After };
                    changed = true;
                }
            }
            else if (text is not null)
            {
                text = text with { Updated = now };
                changed = true;
            }
            else if (old?.Text is { } t && entry.Status == NextStatus.Changed)
            {
                if (!t.Changed) text = t; // went back to live on an earlier build: keep saying so
                else
                {
                    // The text went back to live.
                    text = new NextText(t.Before, t.Before, now, t.After);
                    changed = true;
                }
            }
            if (old is null) changed = true;
            entries.Add(entry with { Lines = lines, Text = text });
        }
        // Whole entries that went back to live (every line and the text).
        foreach (var old in previous.Entries.Where(o => o.Status == NextStatus.Changed && current.Find(o.Kind, o.Id) is null))
        {
            var lines = old.Lines.Select(l => l.Reverted ? l : Revert(l, now)).ToList();
            var text = old.Text is { } t && t.Changed ? new NextText(t.Before, t.Before, now, t.After) : old.Text;
            if (old.Lines.Any(l => !l.Reverted) || old.Text is { Changed: true }) changed = true;
            entries.Add(old with { Overall = ChangeDirection.Adjusted, Lines = lines, Text = text });
        }
        // Something new or removed on the test server last build that isn't any more is simply dropped.
        if (previous.Entries.Any(o => o.Status != NextStatus.Changed && current.Find(o.Kind, o.Id) is null)) changed = true;

        return current with { Entries = Sorted(entries), ChangedAt = changed ? now : previous.ChangedAt };
    }

    /// <summary>A reverted entry: every line back to live, and its text too.</summary>
    public static bool IsReverted(NextEntry entry) =>
        entry.Lines.Count > 0 && entry.Lines.All(l => l.Reverted) && entry.Text is null or { Changed: false }
        || entry.Lines.Count == 0 && entry.Text is { Changed: false, Was: not null };

    private static NextLine Revert(NextLine line, DateTimeOffset now) => new(
        line.Line with { After = line.Line.Before, To = line.Line.From, Direction = ChangeDirection.Adjusted },
        now, line.Line.After, line.Line.To, Reverted: true);

    private static bool Same(PatchChangeLine a, PatchChangeLine b) =>
        a.After == b.After && (a.To is null ? b.To is null : b.To is not null && a.To.SequenceEqual(b.To));

    /// <summary>Champions, items, runes, spells; each A–Z.</summary>
    public static IReadOnlyList<NextEntry> Sorted(IEnumerable<NextEntry> entries) =>
        entries.OrderBy(e => e.Kind).ThenBy(e => e.Name, StringComparer.Create(CultureInfo.InvariantCulture, true)).ThenBy(e => e.Id, StringComparer.Ordinal).ToList();
}

/// <summary>How a word of a text changed between two versions.</summary>
public enum WordChange { Same, Removed, Added }

/// <summary>A run of text that stayed, went or came.</summary>
public sealed record WordPart(string Text, WordChange Kind);

/// <summary>Word-by-word differences between two texts (each Chinese, Japanese or Korean character counts as a word).</summary>
public static partial class TextDiff
{
    /// <summary>Above this many words on either side the texts are shown as replaced, not compared word by word.</summary>
    public const int MaxWords = 4000;

    [GeneratedRegex(@"\s+|[\u3040-\u30ff\u3400-\u4dbf\u4e00-\u9fff\uac00-\ud7af\uff00-\uffef]|[^\s\u3040-\u30ff\u3400-\u4dbf\u4e00-\u9fff\uac00-\ud7af\uff00-\uffef]+")]
    private static partial Regex Token();

    public static IReadOnlyList<WordPart> Words(string? before, string? after)
    {
        var a = Tokens(before ?? "");
        var b = Tokens(after ?? "");
        if (a.Length > MaxWords || b.Length > MaxWords)
            return Join([new WordPart(before ?? "", WordChange.Removed), new WordPart(after ?? "", WordChange.Added)]);

        // Longest common subsequence, then walk it.
        var n = a.Length;
        var m = b.Length;
        var lcs = new int[n + 1, m + 1];
        for (var i = n - 1; i >= 0; i--)
            for (var j = m - 1; j >= 0; j--)
                lcs[i, j] = a[i] == b[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
        // Between two unchanged words, everything removed comes before everything added: "50 magic" → "60 physical"
        // reads "<del>50 magic</del> <ins>60 physical</ins>", not word by word in turn.
        var parts = new List<WordPart>();
        var removed = new List<WordPart>();
        var added = new List<WordPart>();
        void Flush()
        {
            // A space both sides end on stays unchanged ("first <del>enemy</del> <ins>two enemies</ins> hit").
            WordPart? tail = null;
            if (removed.Count > 0 && added.Count > 0 && removed[^1].Text == added[^1].Text && string.IsNullOrWhiteSpace(removed[^1].Text))
            {
                tail = new WordPart(removed[^1].Text, WordChange.Same);
                removed.RemoveAt(removed.Count - 1);
                added.RemoveAt(added.Count - 1);
            }
            parts.AddRange(removed);
            parts.AddRange(added);
            if (tail is not null) parts.Add(tail);
            removed.Clear();
            added.Clear();
        }
        int x = 0, y = 0;
        while (x < n && y < m)
        {
            if (a[x] == b[y] && !(string.IsNullOrWhiteSpace(a[x]) && (removed.Count > 0 || added.Count > 0) && lcs[x, y] == lcs[x + 1, y + 1] + 1 && IsInsideChange(a, b, x, y, lcs)))
            {
                Flush();
                parts.Add(new WordPart(a[x], WordChange.Same));
                x++;
                y++;
            }
            else if (a[x] == b[y])
            {
                // A space inside a changed phrase: part of both sides.
                removed.Add(new WordPart(a[x++], WordChange.Removed));
                added.Add(new WordPart(b[y++], WordChange.Added));
            }
            else if (lcs[x + 1, y] >= lcs[x, y + 1]) removed.Add(new WordPart(a[x++], WordChange.Removed));
            else added.Add(new WordPart(b[y++], WordChange.Added));
        }
        while (x < n) removed.Add(new WordPart(a[x++], WordChange.Removed));
        while (y < m) added.Add(new WordPart(b[y++], WordChange.Added));
        Flush();
        return Join(parts);
    }

    /// <summary>A shared space followed by more changes on both sides (not by a shared word).</summary>
    private static bool IsInsideChange(string[] a, string[] b, int x, int y, int[,] lcs) =>
        x + 1 < a.Length && y + 1 < b.Length && a[x + 1] != b[y + 1];

    private static string[] Tokens(string text) => Token().Matches(text).Select(m => m.Value).ToArray();

    /// <summary>
    /// Neighbouring parts of one kind joined, and a space between two changed runs of the same kind joined into them
    /// ("<del>deals 50</del> <del>damage</del>" reads as one struck phrase).
    /// </summary>
    private static List<WordPart> Join(IEnumerable<WordPart> parts)
    {
        var list = parts.Where(p => p.Text.Length > 0).ToList();
        for (var i = 1; i < list.Count - 1; i++)
        {
            if (list[i].Kind == WordChange.Same && string.IsNullOrWhiteSpace(list[i].Text) && !list[i].Text.Contains('\n')
                && list[i - 1].Kind != WordChange.Same && list[i - 1].Kind == list[i + 1].Kind)
                list[i] = list[i] with { Kind = list[i - 1].Kind };
        }
        var joined = new List<WordPart>();
        var sb = new StringBuilder();
        WordChange? kind = null;
        foreach (var p in list)
        {
            if (kind is not null && p.Kind != kind)
            {
                joined.Add(new WordPart(sb.ToString(), kind.Value));
                sb.Clear();
            }
            kind = p.Kind;
            sb.Append(p.Text);
        }
        if (kind is not null) joined.Add(new WordPart(sb.ToString(), kind.Value));
        return joined;
    }
}
