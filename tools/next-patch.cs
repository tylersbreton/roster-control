#!/usr/bin/env dotnet
#:project ../src/RosterControl.Integrations/RosterControl.Integrations.csproj
#:property PublishAot=false
// Works out the next-patch preview: the test server's (PBE) champions, items, runes and summoner spells against live,
// in every app language, and writes SQL that stores it for the Worker (GET /v1/next-patch). Run by the next-patch
// GitHub Action every few hours.
//
//   dotnet run tools/next-patch.cs -- --sql next-patch.sql [--worker https://…] [--cache folder] [--json folder] [--force]
//
// Cheap when nothing changed: it first reads both game builds' version (two tiny files) and stops when the Worker
// already has them. With --cache, game files are kept between runs and only downloaded again when they changed.
// Writes the SQL file only when there's something to store; the workflow runs it with wrangler when it exists.

using System.Text;
using RosterControl.Core.GameData;
using RosterControl.Integrations;

string? sql = null, json = null, worker = null, cache = null;
var force = false;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--sql": sql = args[++i]; break;
        case "--json": json = args[++i]; break;
        case "--worker": worker = args[++i].TrimEnd('/'); break;
        case "--cache": cache = args[++i]; break;
        case "--force": force = true; break;
        default: Console.Error.WriteLine($"Unknown argument {args[i]}"); return 2;
    }
}

using var http = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(90) };
http.DefaultRequestHeaders.UserAgent.ParseAdd("RosterControl-NextPatch/1.0");
var files = new ConditionalFiles(http, cache, Console.WriteLine);
var builder = new NextPatchBuilder(files, Console.WriteLine);
var builds = await builder.FindAsync(CancellationToken.None);
if (builds is null)
{
    Console.WriteLine("Nothing to preview.");
    return 0;
}
Console.WriteLine($"Test server {builds.Patch} ({builds.Build}), live {builds.Live} ({builds.LiveBuild}).");

// What the Worker has now, per language: the history to carry over (and, in English, whether anything's new).
var previous = new Dictionary<string, NextPatch?>();
if (worker is not null)
{
    foreach (var locale in NextPatchBuilder.Locales)
    {
        using var response = await http.GetAsync($"{worker}/v1/next-patch?lang={locale}");
        // A language the Worker doesn't have yet comes back in English: no history for it then.
        var served = response.Headers.TryGetValues("X-Next-Patch-Locale", out var values) ? values.FirstOrDefault() : null;
        previous[locale] = response.IsSuccessStatusCode && served == locale ? NextPatchJson.Read(await response.Content.ReadAsByteArrayAsync()) : null;
    }
    if (!force && previous.GetValueOrDefault("default") is { } stored && stored.Build == builds.Build && stored.LiveBuild == builds.LiveBuild
        && NextPatchBuilder.Locales.All(l => previous.GetValueOrDefault(l) is not null))
    {
        Console.WriteLine("The Worker already has this test build against this live build; nothing to do.");
        return 0;
    }
}

var previews = await builder.BuildAsync(builds, previous, DateTimeOffset.UtcNow, CancellationToken.None);
var (downloaded, unchanged) = files.Counts;
Console.WriteLine($"Game files: {downloaded} downloaded, {unchanged} unchanged since the last run.");
var english = previews["default"];
Console.WriteLine($"Changed since the last test build: {(english.ChangedAt == english.WrittenAt ? "yes" : "no")}.");
foreach (var e in english.Entries.Take(60))
    Console.WriteLine($"  {e.Kind} {e.Name} ({e.Status}, {e.Overall}, {e.Lines.Count} lines{(e.Text is { Changed: true } ? ", text" : "")})");

if (json is not null)
{
    Directory.CreateDirectory(json);
    foreach (var (locale, preview) in previews) await File.WriteAllTextAsync(Path.Combine(json, locale + ".json"), NextPatchJson.Serialize(preview));
}
if (sql is not null)
{
    static string Q(string s) => "'" + s.Replace("'", "''") + "'";
    var text = new StringBuilder();
    text.AppendLine("DELETE FROM next_patch_parts;");
    foreach (var (locale, preview) in previews)
    {
        var part = 0;
        // D1 takes statements up to 100 KB: each language's document goes in parts well under that.
        foreach (var chunk in Chunks(NextPatchJson.Serialize(preview), 60_000))
            text.AppendLine($"INSERT INTO next_patch_parts (locale, part, body) VALUES ({Q(locale)}, {part++}, {Q(chunk)});");
    }
    text.AppendLine($"INSERT OR REPLACE INTO next_patch_run (id, patch, live, build, live_build, written_at, changed_at, entries) VALUES (1, {Q(english.Patch)}, "
        + $"{Q(english.Live)}, {Q(english.Build)}, {Q(english.LiveBuild)}, {Q(english.WrittenAt.ToString("O"))}, {Q(english.ChangedAt.ToString("O"))}, {english.Entries.Count});");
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
