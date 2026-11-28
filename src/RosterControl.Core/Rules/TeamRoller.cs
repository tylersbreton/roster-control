using RosterControl.Core.GameData;
using RosterControl.Core.Model;

namespace RosterControl.Core.Rules;

/// <summary>A player in a team roll: you (your active roster) or a friend (their shared roster file).</summary>
public sealed record TeamPlayer(string Name, IReadOnlyList<RosterGroup> Groups, bool IsYou = false)
{
    /// <summary>A friend's shared roster file as a player (unrated placements count as Secondary, no stars).</summary>
    public static TeamPlayer FromShared(string name, IEnumerable<SharedRosterFile.SharedGroup> groups) =>
        new(name, groups.Select((g, i) => new RosterGroup
        {
            Id = -(i + 1),
            Name = g.Name,
            Role = g.Role,
            Color = g.Color,
            Entries = g.Entries.Select(e => new RosterEntry
            {
                ChampionId = e.ChampionId,
                Proficiency = e.Proficiency ?? 0,
                Priority = e.Priority ?? ChampionPriority.Secondary,
            }).ToList(),
        }).ToList());
}

/// <summary>Where a seat's champion came from.</summary>
public enum SeatSource
{
    /// <summary>The player's groups for the seat's role.</summary>
    Groups,
    /// <summary>Every champion who usually plays the role (the player has no group for it, or its champions were taken).</summary>
    RolePool,
    /// <summary>Every champion (no role data was available).</summary>
    AllChampions,
}

/// <summary>One seat of a team roll: a role, the player in it (if any) and the champion rolled for it.</summary>
public sealed record TeamSeat(Position Role, TeamPlayer? Player, PickCandidate? Pick, SeatSource Source);

/// <summary>
/// Team rolls: one champion per role, never the same champion twice in a team. A player's champion comes from their
/// groups for the role; without one (or when those champions are taken) from every champion who usually plays it.
/// </summary>
public static class TeamRoller
{
    /// <summary>Champions who usually play <paramref name="role"/> (Meraki positions).</summary>
    public static IReadOnlyList<string> RolePool(IEnumerable<ChampionInfo> champions, Position role) =>
        champions.Where(c => c.Positions.Contains(role)).Select(c => c.Id).ToList();

    /// <summary>A different random role for each of <paramref name="players"/> players (at most five).</summary>
    public static IReadOnlyList<Position> DealRoles(int players, Random random)
    {
        var roles = PositionInfo.All.ToArray();
        random.Shuffle(roles);
        return roles.Take(Math.Clamp(players, 0, roles.Length)).ToList();
    }

    /// <summary>
    /// Rolls every seat. Seats whose player has a group for the role are rolled first, so a champion taken from the
    /// role pool doesn't use up someone's own pick.
    /// </summary>
    public static IReadOnlyList<TeamSeat> Roll(IReadOnlyList<(Position Role, TeamPlayer? Player)> seats, IReadOnlyList<ChampionInfo> champions,
        bool weighted, Random random)
    {
        var result = new TeamSeat?[seats.Count];
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var order = Enumerable.Range(0, seats.Count)
            .OrderBy(i => HasGroupFor(seats[i].Player, seats[i].Role) ? 0 : 1)
            .ToList();
        foreach (var i in order)
        {
            var seat = RollSeat(seats[i].Role, seats[i].Player, champions, weighted, taken, random);
            if (seat.Pick is { } pick) taken.Add(pick.ChampionId);
            result[i] = seat;
        }
        return result.Select(s => s!).ToList();
    }

    /// <summary>One seat, avoiding the champions in <paramref name="taken"/> (the rest of the team).</summary>
    public static TeamSeat RollSeat(Position role, TeamPlayer? player, IReadOnlyList<ChampionInfo> champions, bool weighted,
        IReadOnlySet<string> taken, Random random)
    {
        var known = champions.Select(c => c.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (player is not null)
        {
            var groups = player.Groups.Where(g => g.Role == role).ToList();
            var own = RandomPicker.FromGroups(groups, weighted, known).Where(c => !taken.Contains(c.ChampionId)).ToList();
            if (RandomPicker.Pick(own, random) is { } pick) return new TeamSeat(role, player, pick, SeatSource.Groups);
        }
        var pool = RandomPicker.FromAll(RolePool(champions, role)).Where(c => !taken.Contains(c.ChampionId)).ToList();
        if (RandomPicker.Pick(pool, random) is { } fromPool) return new TeamSeat(role, player, fromPool, SeatSource.RolePool);
        var all = RandomPicker.FromAll(known).Where(c => !taken.Contains(c.ChampionId)).ToList();
        return new TeamSeat(role, player, RandomPicker.Pick(all, random), SeatSource.AllChampions);
    }

    private static bool HasGroupFor(TeamPlayer? player, Position role) =>
        player?.Groups.Any(g => g.Role == role && g.Entries.Count > 0) == true;
}
