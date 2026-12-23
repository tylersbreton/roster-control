using NUnit.Framework;
using RosterControl.Core.Abstractions;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;

namespace RosterControl.Tests;

public class GalleryPicksTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    private static GalleryBuild Build(string id, string champion, Position? role, int copies, int daysAgo = 1, bool hidden = false) =>
        new(id, champion, role, "16.24", id, "", "", new GalleryBuildContent(new RunePageData(), new ItemSetData(), ["", ""], ""), copies, Now.AddDays(-daysAgo), Now.AddDays(-daysAgo), hidden);

    private static GalleryPicks.Spot[] Spots(params (string Champion, Position? Role)[] spots) => spots.Select(s => new GalleryPicks.Spot(s.Champion, s.Role)).ToArray();

    [Test]
    public void Builds_match_a_champion_in_a_group_for_their_role()
    {
        var week = new[]
        {
            Build("ahrimid", "Ahri", Position.Middle, 10),
            Build("ahritop", "Ahri", Position.Top, 50),
            Build("anyrole", "Zed", null, 5),
            Build("luxsupp", "Lux", Position.Support, 40),
            Build("jinxbot", "Jinx", Position.Bottom, 30),
        };
        var picks = GalleryPicks.Choose(week, Spots(("Ahri", Position.Middle), ("Zed", Position.Middle), ("Lux", null)), new HashSet<string>());
        // Lux's group has no role: any role counts. A build for any role counts for every group. Ahri Top isn't in a Top group.
        Assert.That(picks.Select(b => b.Id), Is.EqualTo(new[] { "luxsupp", "ahrimid", "anyrole" }));
    }

    [Test]
    public void Most_copied_first_one_per_champion_at_most_three_and_never_your_own_or_copied_ones()
    {
        var week = new[]
        {
            Build("a1", "Ahri", Position.Middle, 90), Build("a2", "Ahri", Position.Middle, 80),
            Build("z1", "Zed", Position.Middle, 70), Build("o1", "Orianna", Position.Middle, 60),
            Build("s1", "Syndra", Position.Middle, 50), Build("old", "Syndra", Position.Middle, 0),
            Build("down", "Syndra", Position.Middle, 99, hidden: true),
        };
        var spots = Spots(("Ahri", Position.Middle), ("Zed", Position.Middle), ("Orianna", Position.Middle), ("Syndra", Position.Middle));
        Assert.That(GalleryPicks.Choose(week, spots, new HashSet<string>()).Select(b => b.Id), Is.EqualTo(new[] { "a1", "z1", "o1" }));
        // a1 was copied (or published) here: Ahri's next build takes its place.
        Assert.That(GalleryPicks.Choose(week, spots, new HashSet<string> { "a1", "z1" }).Select(b => b.Id), Is.EqualTo(new[] { "a2", "o1", "s1" }));
        Assert.That(GalleryPicks.Choose(week, Spots(("Garen", Position.Top)), new HashSet<string>()), Is.Empty);
    }

    [Test]
    public void Spots_come_from_every_entry_with_its_groups_role()
    {
        var groups = new[]
        {
            new RosterGroup { Role = Position.Middle, Entries = [new RosterEntry { ChampionId = "Ahri" }, new RosterEntry { ChampionId = "Zed" }] },
            new RosterGroup { Role = null, Entries = [new RosterEntry { ChampionId = "Ahri" }] },
            new RosterGroup { Role = Position.Middle, Entries = [new RosterEntry { ChampionId = "Ahri" }] },
        };
        Assert.That(GalleryPicks.SpotsOf(groups), Is.EqualTo(Spots(("Ahri", Position.Middle), ("Zed", Position.Middle), ("Ahri", null))));
    }

    [TestCase(2026, 12, 21, "2026-12-21")] // Monday
    [TestCase(2026, 12, 27, "2026-12-21")] // Sunday: still Monday's week
    [TestCase(2026, 12, 28, "2026-12-28")]
    [TestCase(2027, 1, 1, "2026-12-28")] // across the new year
    public void A_week_starts_on_Monday(int year, int month, int day, string week) =>
        Assert.That(GalleryPicks.WeekOf(new DateTime(year, month, day, 23, 30, 0)), Is.EqualTo(week));
}
