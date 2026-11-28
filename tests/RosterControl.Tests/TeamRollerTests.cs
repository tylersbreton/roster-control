using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;

namespace RosterControl.Tests;

/// <summary>Team rolls (1.8): one champion per role, never twice, from a player's own group when they have one.</summary>
public class TeamRollerTests
{
    private static ChampionInfo Champ(string id, params Position[] positions) => new(id, 0, id, "", ["Fighter"], id + ".png", positions);

    private static readonly IReadOnlyList<ChampionInfo> Champions =
    [
        Champ("Garen", Position.Top), Champ("Darius", Position.Top),
        Champ("LeeSin", Position.Jungle), Champ("Vi", Position.Jungle),
        Champ("Ahri", Position.Middle), Champ("Syndra", Position.Middle),
        Champ("Jinx", Position.Bottom), Champ("Caitlyn", Position.Bottom),
        Champ("Thresh", Position.Support), Champ("Lulu", Position.Support),
        Champ("Pantheon", Position.Top, Position.Middle, Position.Support),
    ];

    private static RosterGroup Group(Position role, params string[] ids) => new()
    {
        Name = role.DisplayName(),
        Role = role,
        Entries = ids.Select(id => new RosterEntry { ChampionId = id }).ToList(),
    };

    [Test]
    public void Every_role_rolls_from_champions_who_play_it_and_never_twice()
    {
        var seats = PositionInfo.All.Select(r => (r, (TeamPlayer?)null)).ToList();
        for (var seed = 0; seed < 200; seed++)
        {
            var team = TeamRoller.Roll(seats, Champions, weighted: false, new Random(seed));
            Assert.That(team.Select(s => s.Role), Is.EqualTo(PositionInfo.All));
            Assert.That(team.All(s => s.Source == SeatSource.RolePool));
            Assert.That(team.All(s => Champions.Single(c => c.Id == s.Pick!.ChampionId).Positions.Contains(s.Role)));
            Assert.That(team.Select(s => s.Pick!.ChampionId).Distinct().Count(), Is.EqualTo(5));
        }
    }

    [Test]
    public void Roles_are_dealt_once_each()
    {
        var random = new Random(3);
        for (var players = 0; players <= 6; players++)
        {
            var roles = TeamRoller.DealRoles(players, random);
            Assert.That(roles, Has.Count.EqualTo(Math.Min(players, 5)));
            Assert.That(roles.Distinct().Count(), Is.EqualTo(roles.Count));
        }
    }

    [Test]
    public void A_player_gets_their_own_group_for_the_role_or_any_champion_for_it()
    {
        var alex = new TeamPlayer("Alex", [Group(Position.Top, "Darius")]);
        var top = TeamRoller.RollSeat(Position.Top, alex, Champions, false, new HashSet<string>(), new Random(1));
        Assert.That(top.Pick!.ChampionId, Is.EqualTo("Darius"));
        Assert.That(top.Source, Is.EqualTo(SeatSource.Groups));
        Assert.That(top.Pick.Placements.Single().Group.Name, Is.EqualTo("Top"));

        var mid = TeamRoller.RollSeat(Position.Middle, alex, Champions, false, new HashSet<string>(), new Random(1));
        Assert.That(mid.Source, Is.EqualTo(SeatSource.RolePool), "no Middle group");
        Assert.That(new[] { "Ahri", "Syndra", "Pantheon" }, Does.Contain(mid.Pick!.ChampionId));

        // Their only Top champion is taken: any Top champion instead.
        var taken = TeamRoller.RollSeat(Position.Top, alex, Champions, false, new HashSet<string>(["Darius"]), new Random(1));
        Assert.That(taken.Source, Is.EqualTo(SeatSource.RolePool));
        Assert.That(taken.Pick!.ChampionId, Is.Not.EqualTo("Darius"));
    }

    [Test]
    public void Own_picks_go_first_so_the_role_pool_does_not_take_them()
    {
        // Pantheon is Bea's only Support champion; the Top seat (no player) could also roll Pantheon.
        var bea = new TeamPlayer("Bea", [Group(Position.Support, "Pantheon")]);
        for (var seed = 0; seed < 100; seed++)
        {
            var team = TeamRoller.Roll([(Position.Top, null), (Position.Support, bea)], Champions, false, new Random(seed));
            Assert.That(team[1].Pick!.ChampionId, Is.EqualTo("Pantheon"));
            Assert.That(team[0].Pick!.ChampionId, Is.Not.EqualTo("Pantheon"));
            Assert.That(team[0].Role, Is.EqualTo(Position.Top), "seats keep their order");
        }
    }

    [Test]
    public void Without_role_data_any_champion_can_come_up()
    {
        var noRoles = Champions.Select(c => c with { Positions = [] }).ToList();
        var seat = TeamRoller.RollSeat(Position.Jungle, null, noRoles, false, new HashSet<string>(), new Random(2));
        Assert.That(seat.Source, Is.EqualTo(SeatSource.AllChampions));
        Assert.That(seat.Pick, Is.Not.Null);
    }

    [Test]
    public void Shared_roster_groups_become_a_player()
    {
        var file = SharedRosterFile.Create("Duo", [Group(Position.Top, "Garen")], includeRatings: false, null, null, null);
        var player = TeamPlayer.FromShared("Alex", file.Groups);
        Assert.That(player.Groups.Single().Role, Is.EqualTo(Position.Top));
        Assert.That(player.Groups.Single().Entries.Single().Priority, Is.EqualTo(ChampionPriority.Secondary), "unrated: Secondary");
    }

    [Test]
    public void Standard_skill_order_follows_the_max_order()
    {
        var order = SkillOrderRules.Standard(['Q', 'E', 'W']);
        Assert.That(order, Is.EqualTo("QEWQQRQEQERE" + "EWWRWW"));
        Assert.That(SkillOrderRules.InvalidLevels(order), Is.Empty);
        Assert.That(SkillOrderRules.MaxOrder(order), Is.EqualTo(new[] { 'Q', 'E', 'W' }));
        var eFirst = SkillOrderRules.Standard(['E']);
        Assert.That(SkillOrderRules.RankAt(eFirst, 'E', 5), Is.EqualTo(3));
        Assert.That(SkillOrderRules.MaxOrder(eFirst), Is.EqualTo(new[] { 'E', 'Q', 'W' }));
    }
}
