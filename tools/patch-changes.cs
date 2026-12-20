#!/usr/bin/env dotnet
#:project ../src/RosterControl.Integrations/RosterControl.Integrations.csproj
#:property PublishAot=false
// Works out the newest patch's champion changes (base stats, ability numbers, cooldowns, costs) from the game files of
// it and the patch before, and writes SQL that stores them for the Worker (GET /v1/patch-changes). Also its item, rune
// and summoner spell changes in every app language, compared the same way as the next-patch preview (GET /v1/patch-items). Run by the
// patch-changes GitHub Action every few hours; does nothing while Data Dragon or Community Dragon hasn't caught up with
// a new patch, or when the Worker already has this patch's numbers for the same game version.
//
//   dotnet run tools/patch-changes.cs -- --sql patch.sql [--worker https://…] [--json changes.json] [--force]
//
// Writes the SQL file only when there's something to store; the workflow runs it with wrangler when it exists.

using System.Text;
using System.Text.Json;
using RosterControl.Integrations;

string? sql = null, json = null, worker = null;
var force = false;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--sql": sql = args[++i]; break;
        case "--json": json = args[++i]; break;
        case "--worker": worker = args[++i].TrimEnd('/'); break;
        case "--force": force = true; break;
        default: Console.Error.WriteLine($"Unknown argument {args[i]}"); return 2;
    }
}

using var http = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(60) };
http.DefaultRequestHeaders.UserAgent.ParseAdd("RosterControl-PatchChanges/1.0");
var builder = new PatchChangesBuilder(http, Console.WriteLine);
var patches = await builder.FindPatchesAsync(CancellationToken.None);
if (patches is null)
{
    Console.WriteLine("The newest patch isn't on both Data Dragon and Community Dragon yet; nothing to do.");
    return 0;
}
Console.WriteLine($"Patch {patches.Patch} ({patches.Version}) against {patches.Previous} ({patches.PreviousVersion}).");

if (worker is not null && !force)
{
    using var response = await http.GetAsync($"{worker}/v1/patch-changes?patch={patches.Patch}");
    if (response.IsSuccessStatusCode)
    {
        using var stored = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        // Worked out before items were added: once more, for them.
        using var items = await http.GetAsync($"{worker}/v1/patch-items?patch={patches.Patch}");
        if (stored.RootElement.TryGetProperty("version", out var v) && v.GetString() == patches.Version && items.IsSuccessStatusCode)
        {
            Console.WriteLine($"The Worker already has {patches.Patch} for {patches.Version}; nothing to do.");
            return 0;
        }
    }
}

var changes = await builder.BuildAsync(patches, DateTimeOffset.UtcNow, CancellationToken.None);
Console.WriteLine($"{changes.Champions.Count} champions changed: {string.Join(", ", changes.Champions.Select(c => $"{c.Champion} ({c.Overall}, {c.Lines.Count})"))}");
var others = await new NextPatchBuilder(new ConditionalFiles(http, null), Console.WriteLine)
    .ComparePatchesAsync(patches.Previous, patches.Patch, changes.WrittenAt, CancellationToken.None);
if (json is not null) await File.WriteAllTextAsync(json, PatchChangesJson.Serialize(changes));
if (sql is not null)
{
    static string Q(string s) => "'" + s.Replace("'", "''") + "'";
    var text = new StringBuilder();
    // One statement per champion keeps each well under D1's statement size limit.
    text.AppendLine($"DELETE FROM patch_changes WHERE patch = {Q(changes.Patch)};");
    foreach (var c in changes.Champions)
        text.AppendLine($"INSERT INTO patch_changes (patch, champion, body) VALUES ({Q(changes.Patch)}, {Q(c.Champion)}, {Q(PatchChangesJson.Champion(c))});");
    text.AppendLine($"DELETE FROM patch_item_parts WHERE patch = {Q(changes.Patch)};");
    foreach (var (locale, list) in others)
    {
        var part = 0;
        // D1 takes statements up to 100 KB: each language's document goes in parts well under that.
        foreach (var chunk in Chunks(NextPatchJson.Serialize(list), 60_000))
            text.AppendLine($"INSERT INTO patch_item_parts (patch, locale, part, body) VALUES ({Q(changes.Patch)}, {Q(locale)}, {part++}, {Q(chunk)});");
    }
    text.AppendLine($"INSERT OR REPLACE INTO patch_runs (patch, previous, version, written_at, champions) VALUES ({Q(changes.Patch)}, {Q(changes.Previous)}, {Q(patches.Version)}, {Q(changes.WrittenAt.ToString("O"))}, {changes.Champions.Count});");
    await File.WriteAllTextAsync(sql, text.ToString());
    Console.WriteLine($"Wrote {sql}.");
}
return 0;

/// <summary>Pieces of <paramref name="text"/> of at most <paramref name="maxBytes"/> UTF-8 bytes once quoted for SQL (pairs never split).</summary>
static IEnumerable<string> Chunks(string text, int maxBytes)
{
    var sb = new StringBuilder();
    var bytes = 0;
    for (var i = 0; i < text.Length; i++)
    {
        var take = char.IsHighSurrogate(text[i]) && i + 1 < text.Length ? text.Substring(i, 2) : text[i].ToString();
        var size = Encoding.UTF8.GetByteCount(take) * (take == "'" ? 2 : 1);
        if (bytes + size > maxBytes && sb.Length > 0)
        {
            yield return sb.ToString();
            sb.Clear();
            bytes = 0;
        }
        sb.Append(take);
        bytes += size;
        i += take.Length - 1;
    }
    if (sb.Length > 0) yield return sb.ToString();
}
