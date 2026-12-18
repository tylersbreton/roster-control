using System.Text.Json;
using System.Text.Json.Serialization;
using RosterControl.Core.GameData;

namespace RosterControl.Integrations;

/// <summary>
/// The Worker's patch-changes format (GET /v1/patch-changes?patch=16.24): written by tools/patch-changes.cs, one row per
/// champion, and read by the app. Unknown fields and values are ignored, so a newer format still reads.
/// </summary>
public static class PatchChangesJson
{
    public const int Format = 1;

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>One champion's changes, as stored in a row.</summary>
    public static string Champion(ChampionPatchChange change) => JsonSerializer.Serialize(ToDto(change), Options);

    public static string Serialize(PatchChanges changes) => JsonSerializer.Serialize(
        new ChangesDto(Format, changes.Patch, changes.Previous, changes.WrittenAt.ToString("O"), changes.Champions.Select(ToDto).ToList()), Options);

    /// <summary>The changes in <paramref name="json"/>; null when it isn't the format (or has no patch).</summary>
    public static PatchChanges? Read(ReadOnlySpan<byte> json)
    {
        var dto = JsonSerializer.Deserialize<ChangesDto>(json, Options);
        if (dto?.Patch is not { Length: > 0 } patch) return null;
        var champions = (dto.Champions ?? [])
            .Where(c => c?.Champion is { Length: > 0 })
            .Select(c => new ChampionPatchChange(c!.Champion!, DirectionOf(c.Overall), (c.Lines ?? [])
                .Where(l => l?.Kind is { Length: > 0 } && l.Label is { Length: > 0 })
                .Select(l => new PatchChangeLine(l!.Slot ?? "", l.Kind!, l.Label!, l.Before, l.After, l.From, l.To, DirectionOf(l.Direction)))
                .ToList()))
            .Where(c => c.Lines.Count > 0)
            .ToList();
        var writtenAt = DateTimeOffset.TryParse(dto.WrittenAt, out var at) ? at : DateTimeOffset.MinValue;
        return new PatchChanges(patch, dto.Previous ?? "", writtenAt, champions);
    }

    private static ChampionDto ToDto(ChampionPatchChange c) => new(c.Champion, Name(c.Overall),
        c.Lines.Select(l => new LineDto(l.Slot, l.Kind, l.Label, l.Before, l.After, l.From?.ToArray(), l.To?.ToArray(), Name(l.Direction))).ToList());

    private static string Name(ChangeDirection d) => d switch
    {
        ChangeDirection.Buff => "buff",
        ChangeDirection.Nerf => "nerf",
        _ => "adjusted",
    };

    private static ChangeDirection DirectionOf(string? name) => name switch
    {
        "buff" => ChangeDirection.Buff,
        "nerf" => ChangeDirection.Nerf,
        _ => ChangeDirection.Adjusted,
    };

    private sealed record ChangesDto(int Format, string? Patch, string? Previous, string? WrittenAt, List<ChampionDto?>? Champions);

    private sealed record ChampionDto(string? Champion, string? Overall, List<LineDto?>? Lines);

    private sealed record LineDto(string? Slot, string? Kind, string? Label, string? Before, string? After, double[]? From, double[]? To, string? Direction);
}
