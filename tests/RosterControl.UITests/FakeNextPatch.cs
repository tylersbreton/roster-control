using RosterControl.Core.GameData;

namespace RosterControl.UITests;

/// <summary>
/// The Worker's next-patch preview for the UI tests (no network): none until <see cref="Preview"/> is set, so the other
/// tests' navigation has no dot. <see cref="Sample"/> builds one from the test game data.
/// </summary>
public sealed class FakeNextPatch : INextPatchService
{
    public bool IsConfigured => true;

    public NextPatch? Preview { get; set; }

    public int Calls { get; private set; }

    public Task<NextPatch?> GetAsync(bool forceRefresh, CancellationToken cancellationToken)
    {
        Calls++;
        return Task.FromResult(Preview);
    }

    /// <summary>
    /// Patch live + 1 on the test server, changed again by its newest build (<paramref name="changedAt"/>): Ahri nerfed
    /// (health, again in the newest build; Q damage; an E cooldown change that went back to live), Garen buffed, a new
    /// champion; Luden's (more AP, more gold, reworded) and Zhonya's removed, a new item; Electrocute reworded with a
    /// longer cooldown; Flash's cooldown down.
    /// </summary>
    public static NextPatch Sample(GameDataSnapshot game, DateTimeOffset changedAt)
    {
        var earlier = changedAt.AddDays(-2);
        var parts = game.Version.Split('.');
        var live = $"{parts[0]}.{parts[1]}";
        var next = $"{parts[0]}.{int.Parse(parts[1]) + 1}";
        string Item(params string[] names) => names.Select(n => game.ShopItems.FirstOrDefault(i => i.Name == n)?.Id).First(id => id is not null)!;
        var luden = Item("Luden's Echo", "Luden's Companion");
        var zhonya = Item("Zhonya's Hourglass");
        var electrocute = game.RuneTrees.SelectMany(t => t.Rows[0]).First(r => r.Key == "Electrocute");
        var flash = game.SummonerSpells.First(s => s.Id == "SummonerFlash");

        static NextLine Line(string slot, string kind, string label, double[]? from, double[]? to, ChangeDirection d,
            DateTimeOffset? updated = null, double[]? wasTo = null, bool reverted = false, string? before = null, string? after = null) =>
            new(new PatchChangeLine(slot, kind, label, before, after, from, to, d), updated, null, wasTo, reverted);

        return new NextPatch(next, live, $"{next}.1+pbe", $"{live}.1+live", changedAt, changedAt,
        [
            new NextEntry(NextKind.Champion, "Ahri", "Ahri", null, NextStatus.Changed, ChangeDirection.Nerf,
            [
                Line("", PatchChangeKinds.Stat, "health", [590], [570], ChangeDirection.Nerf, changedAt, wasTo: [580]),
                Line("Q", PatchChangeKinds.Value, "Total damage", null, null, ChangeDirection.Nerf, earlier,
                    before: "40/65/90/115/140 (+45% AP)", after: "35/60/85/110/135 (+45% AP)"),
                Line("E", PatchChangeKinds.Cooldown, "cooldown", [12], [12], ChangeDirection.Adjusted, changedAt, wasTo: [13], reverted: true),
            ]),
            new NextEntry(NextKind.Champion, "Aurelia", "Aurelia", null, NextStatus.New, ChangeDirection.Adjusted, []),
            new NextEntry(NextKind.Champion, "Garen", "Garen", null, NextStatus.Changed, ChangeDirection.Buff,
            [
                Line("", PatchChangeKinds.Stat, "armorPerLevel", [4.2], [4.5], ChangeDirection.Buff),
            ]),
            new NextEntry(NextKind.Item, luden, "Luden's Echo", null, NextStatus.Changed, ChangeDirection.Adjusted,
            [
                Line("", NextLineKinds.ItemStat, "Ability Power", [90], [100], ChangeDirection.Buff),
                Line("", NextLineKinds.Gold, "gold", [2750], [2850], ChangeDirection.Nerf),
            ], new NextText("Passive: Echo deals 100 magic damage to the first enemy hit.", "Passive: Echo deals 120 magic damage to the first two enemies hit.", earlier)),
            new NextEntry(NextKind.Item, zhonya, "Zhonya's Hourglass", null, NextStatus.Removed, ChangeDirection.Nerf, [],
                new NextText("Active: become invulnerable and untargetable for 2.5 seconds.", null)),
            new NextEntry(NextKind.Item, "990001", "Prototype Lantern", null, NextStatus.New, ChangeDirection.Adjusted,
            [
                Line("", NextLineKinds.ItemStat, "Ability Power", null, [60], ChangeDirection.Adjusted),
                Line("", NextLineKinds.Gold, "gold", null, [2600], ChangeDirection.Adjusted),
            ], new NextText(null, "Passive: your next ability lights the way.")),
            new NextEntry(NextKind.Rune, electrocute.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), electrocute.Name,
                AssetUrls.Rune(electrocute.IconPath), NextStatus.Changed, ChangeDirection.Adjusted,
            [
                Line("", PatchChangeKinds.Cooldown, "cooldown", [20], [25], ChangeDirection.Nerf),
            ], new NextText("Hitting a champion with 3 separate attacks or abilities deals bonus damage.", "Hitting a champion with 3 separate attacks or abilities within 3s deals bonus adaptive damage.")),
            new NextEntry(NextKind.Spell, flash.Id, flash.Name, AssetUrls.Spell(game.Version, flash.ImageFile), NextStatus.Changed, ChangeDirection.Buff,
            [
                Line("", PatchChangeKinds.Cooldown, "cooldown", [300], [280], ChangeDirection.Buff, changedAt),
            ]),
        ]);
    }
}
