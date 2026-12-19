using System.Text.Json;
using System.Text.Json.Serialization;
using RosterControl.Core.GameData;

namespace RosterControl.Integrations;

/// <summary>
/// The Worker's next-patch format (GET /v1/next-patch?lang=ko_kr): written by tools/next-patch.cs, one document per
/// language, and read by the app. Unknown fields and values are ignored, so a newer format still reads.
/// </summary>
public static class NextPatchJson
{
    public const int Format = 1;

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string Serialize(NextPatch preview) => JsonSerializer.Serialize(new PreviewDto(Format, preview.Patch, preview.Live, preview.Build,
        preview.LiveBuild, preview.WrittenAt.ToString("O"), preview.ChangedAt.ToString("O"), preview.Entries.Select(ToDto).ToList<EntryDto?>()), Options);

    /// <summary>The preview in <paramref name="json"/>; null when it isn't the format (or has no patch).</summary>
    public static NextPatch? Read(ReadOnlySpan<byte> json)
    {
        PreviewDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<PreviewDto>(json, Options);
        }
        catch (JsonException)
        {
            return null; // a cut-off download or a file that isn't ours
        }
        if (dto?.Patch is not { Length: > 0 } patch) return null;
        var entries = (dto.Entries ?? [])
            .Where(e => e?.Id is { Length: > 0 } && Enum.TryParse<NextKind>(e.Kind, true, out var kind) && Enum.IsDefined(kind) && !char.IsAsciiDigit(e.Kind![0]))
            .Select(e => new NextEntry(Enum.Parse<NextKind>(e!.Kind!, true), e.Id!, e.Name ?? e.Id!, e.Icon, StatusOf(e.Status), DirectionOf(e.Overall),
                (e.Lines ?? []).Where(l => l?.Kind is { Length: > 0 } && l.Label is { Length: > 0 }).Select(l => new NextLine(
                    new PatchChangeLine(l!.Slot ?? "", l.Kind!, l.Label!, l.Before, l.After, l.From, l.To, DirectionOf(l.Direction)),
                    Date(l.Updated), l.Was, l.WasTo, l.Reverted == true)).ToList(),
                e.Text is { } t ? new NextText(t.Before, t.After, Date(t.Updated), t.Was) : null))
            .ToList();
        return new NextPatch(patch, dto.Live ?? "", dto.Build ?? "", dto.LiveBuild ?? "", Date(dto.WrittenAt) ?? DateTimeOffset.MinValue,
            Date(dto.ChangedAt) ?? Date(dto.WrittenAt) ?? DateTimeOffset.MinValue, entries);
    }

    private static DateTimeOffset? Date(string? text) => DateTimeOffset.TryParse(text, System.Globalization.CultureInfo.InvariantCulture,
        System.Globalization.DateTimeStyles.RoundtripKind, out var at) ? at : null;

    private static EntryDto ToDto(NextEntry e) => new(e.Kind.ToString().ToLowerInvariant(), e.Id, e.Name, e.Icon, e.Status.ToString().ToLowerInvariant(),
        Name(e.Overall), e.Lines.Select(l => (LineDto?)new LineDto(l.Line.Slot, l.Line.Kind, l.Line.Label, l.Line.Before, l.Line.After, l.Line.From?.ToArray(),
            l.Line.To?.ToArray(), Name(l.Line.Direction), l.Updated?.ToString("O"), l.Was, l.WasTo?.ToArray(), l.Reverted ? true : null)).ToList(),
        e.Text is { } t ? new TextDto(t.Before, t.After, t.Updated?.ToString("O"), t.Was) : null);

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

    private static NextStatus StatusOf(string? name) => name switch
    {
        "new" => NextStatus.New,
        "removed" => NextStatus.Removed,
        _ => NextStatus.Changed,
    };

    private sealed record PreviewDto(int Format, string? Patch, string? Live, string? Build, string? LiveBuild, string? WrittenAt, string? ChangedAt,
        List<EntryDto?>? Entries);

    private sealed record EntryDto(string? Kind, string? Id, string? Name, string? Icon, string? Status, string? Overall, List<LineDto?>? Lines, TextDto? Text);

    private sealed record LineDto(string? Slot, string? Kind, string? Label, string? Before, string? After, double[]? From, double[]? To,
        string? Direction, string? Updated, string? Was, double[]? WasTo, bool? Reverted);

    private sealed record TextDto(string? Before, string? After, string? Updated, string? Was);
}
