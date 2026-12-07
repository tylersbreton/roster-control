#!/usr/bin/env dotnet
#:property PublishAot=false
// The iOS app's App Store downloads per day, from Apple's Sales and Trends daily summary report. Runs on the Mac (the
// only place with the App Store Connect keys): every morning by .github/workflows/app-store-downloads.yml, or by hand
// with tools/mac-ios.sh sales.
//
//   dotnet run tools/AppStoreSales.cs [--days 7] [--out app-store-downloads.json] [--tips]
//
// Fetches the last <days> days (Pacific time, as Apple's reports are) up to yesterday; a day's report is out by
// 5 am Pacific the next morning, and fetching a day again just replaces it. --out writes what cloud/collect/app-store.mjs
// stores in D1. --tips also prints the tips bought (units only, never money); the workflow doesn't pass it, because its
// log is public.
//
// Needs, on the Mac and never in the repo: ~/.appstoreconnect/private_keys/AuthKey_<ASC_SALES_KEY_ID>.p8 (a key with the
// Sales role, which can only read reports) and ASC_SALES_KEY_ID, ASC_ISSUER_ID, ASC_VENDOR_NUMBER
// (~/.appstoreconnect/rostercontrol.env).
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

const string AppleId = "6843056327"; // Roster Control on the App Store
var first = new DateOnly(2026, 12, 6); // its first day on sale

var days = int.TryParse(Arg("--days"), out var n) && n is > 0 and <= 365 ? n : 7;
var outPath = Arg("--out");
var tips = args.Contains("--tips");

var keyId = Env("ASC_SALES_KEY_ID");
var issuerId = Env("ASC_ISSUER_ID");
var vendor = Env("ASC_VENDOR_NUMBER");
var keyPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".appstoreconnect", "private_keys", $"AuthKey_{keyId}.p8");
if (!File.Exists(keyPath)) return Fail($"The Sales key isn't at {keyPath}.");
var pem = File.ReadAllText(keyPath);

using var http = new HttpClient { BaseAddress = new Uri("https://api.appstoreconnect.apple.com"), Timeout = TimeSpan.FromMinutes(2) };
var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles")));
var results = new JsonArray();
for (var day = Max(first, today.AddDays(-days)); day < today; day = day.AddDays(1))
{
    var date = day.ToString("yyyy-MM-dd");
    using var request = new HttpRequestMessage(HttpMethod.Get,
        $"/v1/salesReports?filter[frequency]=DAILY&filter[reportType]=SALES&filter[reportSubType]=SUMMARY&filter[vendorNumber]={vendor}&filter[reportDate]={date}&filter[version]=1_1");
    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token());
    request.Headers.Accept.ParseAdd("application/a-gzip");
    using var response = await http.SendAsync(request);
    var bytes = await response.Content.ReadAsByteArrayAsync();
    var counts = new Dictionary<string, long> { ["install"] = 0, ["redownload"] = 0, ["update"] = 0, ["tip"] = 0 };
    if (response.IsSuccessStatusCode)
    {
        using var gzip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
        using var reader = new StreamReader(gzip, Encoding.UTF8);
        var header = (await reader.ReadLineAsync())?.Split('\t') ?? [];
        int Column(string name) => Array.IndexOf(header, name) is var i and >= 0 ? i : throw new InvalidDataException($"The report has no \"{name}\" column.");
        int type = Column("Product Type Identifier"), units = Column("Units"), id = Column("Apple Identifier");
        while (await reader.ReadLineAsync() is { } line)
        {
            var cells = line.Split('\t');
            if (cells.Length <= Math.Max(type, Math.Max(units, id)) || !long.TryParse(cells[units], out var count)) continue;
            var kind = Kind(cells[type]);
            // App rows are the app's own; in-app purchase rows carry the tip's id (the vendor sells nothing else).
            if (kind == "tip" || (kind is not null && cells[id] == AppleId)) counts[kind] += count;
        }
    }
    else
    {
        var detail = ErrorDetail(bytes);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound && detail.Contains("no sales", StringComparison.OrdinalIgnoreCase))
        {
            // A finished day with nothing sold: recorded as zeros.
        }
        else if (response.StatusCode == System.Net.HttpStatusCode.NotFound && detail.Contains("not available yet", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine($"{date}: Apple's report isn't out yet.");
            continue;
        }
        else return Fail($"{date}: Apple answered {(int)response.StatusCode}: {detail}");
    }
    results.Add(new JsonObject { ["day"] = date, ["install"] = counts["install"], ["redownload"] = counts["redownload"], ["update"] = counts["update"] });
    Console.WriteLine($"{date}: {counts["install"]} first downloads, {counts["redownload"]} redownloads, {counts["update"]} updates" +
        (tips ? $", {counts["tip"]} tips" : ""));
}

if (outPath is not null)
{
    File.WriteAllText(outPath, new JsonObject { ["days"] = results }.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    Console.WriteLine($"{results.Count} day{(results.Count == 1 ? "" : "s")} written to {outPath}.");
}
return 0;

// Apple's product type → what it counts (https://developer.apple.com/help/app-store-connect/reference/product-type-identifiers):
// 1, 1F, 1T (iPhone, universal, iPad; F1 on a Mac) first downloads; 3… redownloads; 7… updates; IA…, FI1 in-app purchases.
static string? Kind(string type)
{
    if (type.StartsWith("IA") || type.StartsWith("FI")) return "tip";
    var t = type.StartsWith('F') ? type[1..] : type;
    return t.Length == 0 ? null : t[0] switch { '1' => "install", '3' => "redownload", '7' => "update", _ => null };
}

static string ErrorDetail(byte[] body)
{
    try
    {
        return string.Join("; ", JsonNode.Parse(body)?["errors"]?.AsArray().Select(e => (string?)e?["detail"] ?? (string?)e?["title"]) ?? []);
    }
    catch (JsonException)
    {
        return Encoding.UTF8.GetString(body);
    }
}

string Token()
{
    static string B(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    var header = B(Encoding.UTF8.GetBytes(new JsonObject { ["alg"] = "ES256", ["kid"] = keyId, ["typ"] = "JWT" }.ToJsonString()));
    var payload = B(Encoding.UTF8.GetBytes(new JsonObject { ["iss"] = issuerId, ["iat"] = now, ["exp"] = now + 15 * 60, ["aud"] = "appstoreconnect-v1" }.ToJsonString()));
    using var key = ECDsa.Create();
    key.ImportFromPem(pem);
    var signature = key.SignData(Encoding.ASCII.GetBytes($"{header}.{payload}"), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    return $"{header}.{payload}.{B(signature)}";
}

string? Arg(string name) => Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;

static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;

static string Env(string name) =>
    Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : throw new InvalidOperationException($"{name} isn't set (see ~/.appstoreconnect/rostercontrol.env).");

static int Fail(string message)
{
    Console.Error.WriteLine(message);
    return 1;
}
