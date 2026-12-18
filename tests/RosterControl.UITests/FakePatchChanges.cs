using RosterControl.Core.GameData;

namespace RosterControl.UITests;

/// <summary>
/// The Worker's patch changes for the UI tests (no network): for whatever patch the app asks about, Ahri nerfed (a Q
/// number and a base stat), Annie buffed (a cooldown) and Zed adjusted; nothing until <see cref="Enabled"/> is set.
/// </summary>
public sealed class FakePatchChanges : IPatchChangesService
{
    public bool IsConfigured => true;

    /// <summary>Off by default, so the other tests' Patch review and banner stay as they were.</summary>
    public bool Enabled { get; set; }

    public int Calls { get; private set; }

    public static string PreviousOf(string patch)
    {
        var parts = patch.Split('.');
        return parts.Length == 2 && int.TryParse(parts[1], out var minor) && minor > 1 ? $"{parts[0]}.{minor - 1}" : patch;
    }

    public Task<PatchChanges?> GetAsync(string patch, bool forceRefresh, CancellationToken cancellationToken)
    {
        Calls++;
        if (!Enabled) return Task.FromResult<PatchChanges?>(null);
        return Task.FromResult<PatchChanges?>(new PatchChanges(patch, PreviousOf(patch), DateTimeOffset.UtcNow,
        [
            new ChampionPatchChange("Ahri", ChangeDirection.Nerf,
            [
                new PatchChangeLine("", PatchChangeKinds.Stat, "armor", null, null, [21], [19], ChangeDirection.Nerf),
                new PatchChangeLine("Q", PatchChangeKinds.Value, "Total damage", "40/65/90/115/140 (+45% AP)", "35/60/85/110/135 (+45% AP)", null, null, ChangeDirection.Nerf),
            ]),
            new ChampionPatchChange("Annie", ChangeDirection.Buff,
            [
                new PatchChangeLine("W", PatchChangeKinds.Cooldown, "cooldown", null, null, [8, 8, 8, 8, 8], [8, 7.5, 7, 6.5, 6], ChangeDirection.Buff),
            ]),
            new ChampionPatchChange("Zed", ChangeDirection.Adjusted,
            [
                new PatchChangeLine("E", PatchChangeKinds.Value, "Total damage", "70/90/110/130/150 (+65% bonus AD)", "60/85/110/135/160 (+65% bonus AD)", null, null, ChangeDirection.Adjusted),
                new PatchChangeLine("R", PatchChangeKinds.Value, "Shadow damage", null, "25% AD", null, null, ChangeDirection.Adjusted),
            ]),
        ]));
    }
}
