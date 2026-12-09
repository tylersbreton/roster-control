using System.Globalization;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;

namespace RosterControl.Core.Rules;

/// <summary>
/// A build the player actually played: the finished items (legendaries and boots, in their inventory order), the rune
/// page and spells, with how many games it was played and won.
/// </summary>
public sealed record PlayedBuild(
    IReadOnlyList<int> Items,
    RiotRunes Runes,
    IReadOnlyList<int> Spells,
    Position? Role,
    int Games,
    int Wins,
    DateTimeOffset LastPlayed)
{
    public double WinRate => Games == 0 ? double.NaN : (double)Wins / Games;
}

/// <summary>
/// "From your games" on a champion's Builds tab: the player's games on the champion grouped by what they finished
/// building and their keystone and secondary tree, most played first, so the ones that win can be saved as a build.
/// </summary>
public static class PlayedBuilds
{
    /// <summary>Items finished by the end of a game that make up the build (not starters, components, potions or trinkets).</summary>
    public static bool IsCore(ItemInfo? item) => item is { Tier: ItemTier.Legendary or ItemTier.Boots };

    public static IReadOnlyList<PlayedBuild> For(RiotHistory history, int championKey, Position? role, Func<int, ItemInfo?> item)
    {
        if (history.Account?.Puuid is not { } puuid) return [];
        var games = history.Matches
            .Where(m => !m.Remake && RiotQueues.ModeOf(m.Queue) == RiotGameMode.Rift && m.Player(puuid) is { } p && p.Champion == championKey && (role is null || p.Role == role))
            .OrderByDescending(m => m.Start)
            .Select(m => (Match: m, Me: m.Player(puuid)!))
            .ToList();
        return games
            .Select(g => (g.Match, g.Me, Core: g.Me.Items.Where(i => i > 0 && IsCore(item(i))).ToList()))
            .Where(g => g.Core.Count >= 2)
            .GroupBy(g => string.Join(",", g.Core.Order()) + "|" + (g.Me.Runes?.Perks.FirstOrDefault() ?? 0) + "|" + (g.Me.Runes?.Secondary ?? 0))
            .Select(group =>
            {
                // The newest game shows the build: its item order, full rune page and spells.
                var newest = group.First();
                return new PlayedBuild(newest.Core, newest.Me.Runes ?? new RiotRunes(0, 0, [], []), newest.Me.Spells, newest.Me.Role,
                    group.Count(), group.Count(g => g.Me.Win), newest.Match.StartedAt);
            })
            .OrderByDescending(b => b.Games).ThenByDescending(b => b.Wins).ThenByDescending(b => b.LastPlayed)
            .ToList();
    }

    /// <summary>A saved build from one the player played (runes, items as the core block, spells by Data Dragon id).</summary>
    public static Build ToBuild(PlayedBuild played, string championId, string name, string gameVersion, Func<int, string?> spellId)
    {
        var perks = played.Runes.Perks.ToList();
        return new Build
        {
            ChampionId = championId,
            Name = name,
            Role = played.Role,
            GameVersion = gameVersion,
            Runes = new RunePageData
            {
                PrimaryStyleId = played.Runes.Primary == 0 ? null : played.Runes.Primary,
                SubStyleId = played.Runes.Secondary == 0 ? null : played.Runes.Secondary,
                PrimaryPerks = [.. Enumerable.Range(0, 4).Select(i => i < perks.Count ? perks[i] : 0)],
                SubPerks = [.. perks.Skip(4).Take(2)],
                Shards = [.. Enumerable.Range(0, 3).Select(i => i < played.Runes.Shards.Count ? played.Runes.Shards[i] : 0)],
            },
            Items = new ItemSetData
            {
                Blocks =
                [
                    new ItemBlockData { Name = "Starting Items" },
                    new ItemBlockData { Name = "Core Build", Items = [.. played.Items.Select(i => i.ToString(CultureInfo.InvariantCulture))] },
                    new ItemBlockData { Name = "Situational" },
                ],
            },
            SummonerSpells = [.. played.Spells.Take(2).Select(s => spellId(s) ?? ""), .. Enumerable.Repeat("", Math.Max(0, 2 - played.Spells.Count))],
        };
    }
}
