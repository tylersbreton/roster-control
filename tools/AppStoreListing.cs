#!/usr/bin/env dotnet
#:property PublishAot=false
// Fills in the App Store listing through the App Store Connect API. Runs on the Mac: tools/mac-ios.sh listing.
//
// Everything App Store Connect lets an API key set, from files in the repo, in every language:
//   store/ios/<locale>/name.txt, subtitle.txt, keywords.txt, description.txt, promotional_text.txt
//   store/ios/review_notes.txt                       notes for App Review
//   artifacts/app-store/<locale>/iphone-*.png, ipad-*.png   screenshots (the UI test App_Store_screenshots writes them)
// plus the category (Reference), age rating answers, content rights (third-party content: Riot's game data), the
// privacy policy, support and marketing addresses (the website in that language), What's New from the release notes
// (from the second version on), free pricing, availability
// everywhere but mainland China (which needs a government ICP filing), the newest processed build of the version, and
// the tips in store/ios/tips.json (in-app purchases).
//
// It never submits: App Review stays a person's decision (App Store Connect → the version → Add for Review). The App
// Privacy answers ("data collected") can only be given on the website; src/RosterControl.iOS/Resources/PrivacyInfo.xcprivacy
// and docs/privacy/ say what they are.
//
//   dotnet run tools/AppStoreListing.cs [--dry-run] [--no-screenshots] [--withdraw-review] [version]
//
// version: the App Store version (e.g. 1.14.0); defaults to Directory.Build.props. --dry-run reads and reports only.
// --withdraw-review first takes a version waiting for review back out, so this version (number, build) replaces it.
// Needs, on the Mac and never in the repo: ~/.appstoreconnect/private_keys/AuthKey_<ASC_KEY_ID>.p8 and ASC_KEY_ID,
// ASC_ISSUER_ID (~/.appstoreconnect/rostercontrol.env). App Review's contact details come from REVIEW_FIRST_NAME,
// REVIEW_LAST_NAME, REVIEW_PHONE and REVIEW_EMAIL in that file when they're set (otherwise fill them in on the website).

using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

const string BundleId = "com.tylersbreton.rostercontrol";
const string Site = "https://tylersbreton.github.io/roster-control/";
const string Copyright = "2026 tylersbreton";
// App Store Connect locale → the website's folder in that language (tools/site-i18n.mjs).
var locales = new (string Locale, string SiteDir)[]
{
    ("en-US", ""), ("en-GB", ""), ("es-ES", "es-es/"), ("es-MX", "es/"), ("pt-BR", "pt-br/"),
    ("fr-FR", "fr/"), ("de-DE", "de/"), ("it", "it/"), ("pl", "pl/"), ("cs", "cs/"), ("hu", "hu/"), ("ro", "ro/"),
    ("el", "el/"), ("ru", "ru/"), ("tr", "tr/"), ("ko", "ko/"), ("zh-Hans", "zh-cn/"), ("zh-Hant", "zh-tw/"), ("ja", "ja/"),
    ("vi", "vi/"),
};
// Screenshot file prefix → App Store Connect display type (6.9" iPhone 1320×2868, 13" iPad 2752×2064).
var displayTypes = new (string Prefix, string Type)[] { ("iphone-", "APP_IPHONE_67"), ("ipad-", "APP_IPAD_PRO_3GEN_129") };
string[] editableStates = ["PREPARE_FOR_SUBMISSION", "DEVELOPER_REJECTED", "REJECTED", "METADATA_REJECTED", "INVALID_BINARY"];

var dryRun = args.Contains("--dry-run");
var screenshots = !args.Contains("--no-screenshots");
var version = args.FirstOrDefault(a => !a.StartsWith("--"))?.TrimStart('v')
    ?? Regex.Match(File.ReadAllText("Directory.Build.props"), "<Version>([^<]+)</Version>").Groups[1].Value;

var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
var keyId = Env("ASC_KEY_ID");
var issuerId = Env("ASC_ISSUER_ID");
var apiKeyPath = Path.Combine(home, ".appstoreconnect", "private_keys", $"AuthKey_{keyId}.p8");
if (!File.Exists(apiKeyPath)) Fail($"The API key isn't at {apiKeyPath}.");

using var http = new HttpClient { BaseAddress = new Uri("https://api.appstoreconnect.apple.com"), Timeout = TimeSpan.FromMinutes(5) };
using var upload = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
var problems = new List<string>();
// What's New only exists once a version has been on the store (App Store Connect refuses it on the first).
var released = false;

try
{
    var apps = await GetAsync($"/v1/apps?filter[bundleId]={BundleId}");
    var app = apps["data"]!.AsArray().FirstOrDefault() ?? throw new ApiException(404, $"No app with bundle id {BundleId} in App Store Connect.");
    var appId = (string)app["id"]!;
    Console.WriteLine($"{(string?)app["attributes"]!["name"]} ({appId}), version {version}{(dryRun ? " — dry run, nothing is changed" : "")}");

    if (args.Contains("--withdraw-review")) await WithdrawReviewAsync(appId);
    await SetAppAsync(appId, app);
    var appInfoId = await SetAppInfoAsync(appId);
    await SetAgeRatingAsync(appInfoId);
    var versionId = await EnsureVersionAsync(appId);
    if (versionId is not null)
    {
        await SetVersionLocalizationsAsync(versionId);
        await SetReviewDetailAsync(versionId);
        await SetBuildAsync(appId, versionId);
    }
    await SetPriceAsync(appId);
    await SetAvailabilityAsync(appId);
    await SetTipsAsync(appId);

    Console.WriteLine();
    if (problems.Count > 0)
    {
        Console.WriteLine("Needs a look:");
        foreach (var p in problems) Console.WriteLine("  • " + p);
    }
    Console.WriteLine(dryRun ? "Dry run done." : "Listing updated. Still to do on appstoreconnect.apple.com: App Privacy, then Add for Review.");
}
catch (ApiException ex)
{
    Fail(ex.Message);
}

// ── App, app info, age rating ──────────────────────────────────────────────────────────────────

async Task SetAppAsync(string appId, JsonNode app)
{
    var attributes = app["attributes"]!;
    if ((string?)attributes["contentRightsDeclaration"] != "USES_THIRD_PARTY_CONTENT")
        await WriteAsync(HttpMethod.Patch, $"/v1/apps/{appId}", Patch("apps", appId, new JsonObject { ["contentRightsDeclaration"] = "USES_THIRD_PARTY_CONTENT" }),
            "content rights: uses third-party content (Riot's game data)");
    if ((string?)attributes["primaryLocale"] is { } primary && primary != "en-US")
        problems.Add($"The app's primary language is {primary}; English (U.S.) was expected.");
}

async Task<string> SetAppInfoAsync(string appId)
{
    var infos = (await GetAsync($"/v1/apps/{appId}/appInfos?include=primaryCategory"))["data"]!.AsArray();
    // A live app has two: the live one and the one being edited.
    var info = infos.FirstOrDefault(i => (string?)i!["attributes"]!["state"] is not ("READY_FOR_DISTRIBUTION" or "READY_FOR_SALE")) ?? infos[0]!;
    var infoId = (string)info!["id"]!;
    if ((string?)info["relationships"]?["primaryCategory"]?["data"]?["id"] != "REFERENCE")
    {
        var body = new JsonObject
        {
            ["data"] = new JsonObject
            {
                ["type"] = "appInfos", ["id"] = infoId,
                ["relationships"] = new JsonObject { ["primaryCategory"] = new JsonObject { ["data"] = Ref("appCategories", "REFERENCE") } },
            },
        };
        await WriteAsync(HttpMethod.Patch, $"/v1/appInfos/{infoId}", body, "category: Reference");
    }

    var existing = (await GetAsync($"/v1/appInfos/{infoId}/appInfoLocalizations?limit=50"))["data"]!.AsArray()
        .ToDictionary(l => (string)l!["attributes"]!["locale"]!, l => l!);
    // App names are unique across the App Store: the wanted name is tried on the primary language first, and if Apple
    // turns it down (taken), the current name stays everywhere.
    var name = Text("en-US", "name");
    if (existing.GetValueOrDefault("en-US") is { } english && (string?)english["attributes"]!["name"] is { } currentName && currentName != name)
    {
        if (dryRun) Console.WriteLine($"would try the name \"{name}\" (now \"{currentName}\")");
        else
        {
            try
            {
                var englishId = (string)english["id"]!;
                await ApiAsync(HttpMethod.Patch, $"/v1/appInfoLocalizations/{englishId}", Patch("appInfoLocalizations", englishId, new JsonObject { ["name"] = name }));
                english["attributes"]!["name"] = name;
                Console.WriteLine($"name: \"{name}\"");
            }
            catch (ApiException ex)
            {
                problems.Add($"The name \"{name}\" wasn't accepted, so it stays \"{currentName}\": {ex.Message}");
                name = currentName;
            }
        }
    }
    foreach (var (locale, siteDir) in locales)
    {
        var wanted = new JsonObject
        {
            ["name"] = name,
            ["subtitle"] = Text(locale, "subtitle"),
            ["privacyPolicyUrl"] = $"{Site}{siteDir}privacy/",
        };
        await UpsertAsync(existing.GetValueOrDefault(locale), "appInfoLocalizations", wanted, "appInfo", "appInfos", infoId, locale, $"{locale}: name, subtitle, privacy policy");
    }
    return infoId;
}

async Task SetAgeRatingAsync(string appInfoId)
{
    JsonNode declaration;
    try { declaration = (await GetAsync($"/v1/appInfos/{appInfoId}/ageRatingDeclaration"))["data"]!; }
    catch (ApiException ex) when (ex.Status == 404) { problems.Add("No age rating declaration to fill in; answer it on the website."); return; }
    var attributes = declaration["attributes"]!.AsObject();
    // A reference app: no violence, mature themes, gambling, chat, user content, ads or web browsing. Champion art shows
    // fantasy characters, but the app depicts no violence. Only the questions App Store Connect asks are answered.
    string[] none =
    [
        "alcoholTobaccoOrDrugUseOrReferences", "contests", "gamblingSimulated", "gunsOrOtherWeapons", "horrorOrFearThemes",
        "matureOrSuggestiveThemes", "medicalOrTreatmentInformation", "profanityOrCrudeHumor", "sexualContentGraphicAndNudity",
        "sexualContentOrNudity", "violenceCartoonOrFantasy", "violenceRealistic", "violenceRealisticProlongedGraphicOrSadistic",
    ];
    string[] no =
    [
        "advertising", "ageAssurance", "datingAndRelationships", "gambling", "healthOrWellnessTopics", "lootBox", "messagingAndChat",
        "parentalControls", "seventeenPlus", "sharedLocation", "socialMedia", "socialMediaAgeRestricted", "unrestrictedWebAccess",
        "userGeneratedContent",
    ];
    var changes = new JsonObject();
    foreach (var key in none.Where(attributes.ContainsKey))
        if ((string?)attributes[key] != "NONE") changes[key] = "NONE";
    foreach (var key in no.Where(attributes.ContainsKey))
        if (attributes[key] is null || (bool)attributes[key]!) changes[key] = false;
    var unknown = attributes.Where(a => a.Value is null && !none.Contains(a.Key) && !no.Contains(a.Key)
        && a.Key is not ("kidsAgeBand" or "ageRatingOverride" or "ageRatingOverrideV2" or "koreaAgeRatingOverride" or "developerAgeRatingInfoUrl"
            or "gracRatingClassificationNumber")).Select(a => a.Key).ToList();
    if (unknown.Count > 0) problems.Add("Age rating questions this tool doesn't answer yet: " + string.Join(", ", unknown) + ".");
    if (changes.Count > 0)
        await WriteAsync(HttpMethod.Patch, $"/v1/ageRatingDeclarations/{(string)declaration["id"]!}", Patch("ageRatingDeclarations", (string)declaration["id"]!, changes),
            $"age rating: {changes.Count} answers (none of the listed content)");
}

// ── The version: text, screenshots, review notes, build ────────────────────────────────────────

async Task<string?> EnsureVersionAsync(string appId)
{
    var versions = (await GetAsync($"/v1/apps/{appId}/appStoreVersions?filter[platform]=IOS&limit=20"))["data"]!.AsArray();
    string State(JsonNode v) => (string?)v["attributes"]!["appVersionState"] ?? (string?)v["attributes"]!["appStoreState"] ?? "";
    released = versions.Any(v => State(v!) is "READY_FOR_SALE" or "READY_FOR_DISTRIBUTION" or "REPLACED_WITH_NEW_VERSION" or "REMOVED_FROM_SALE");
    var editing = versions.FirstOrDefault(v => editableStates.Contains(State(v!)));
    if (editing is null)
    {
        if (versions.FirstOrDefault(v => (string?)v!["attributes"]!["versionString"] == version) is { } done)
        {
            problems.Add($"Version {version} is {State(done)}: nothing to edit. Bump the version for the next release.");
            return null;
        }
        if (versions.FirstOrDefault(v => State(v!) is "WAITING_FOR_REVIEW" or "IN_REVIEW" or "PENDING_DEVELOPER_RELEASE" or "PROCESSING_FOR_DISTRIBUTION") is { } busy)
        {
            problems.Add($"Version {(string?)busy["attributes"]!["versionString"]} is {State(busy)}: {version} can be added once it's out (release it after approval).");
            return null;
        }
        if (dryRun) { Console.WriteLine($"would create version {version}"); return null; }
        try
        {
            var created = await ApiAsync(HttpMethod.Post, "/v1/appStoreVersions", new JsonObject
            {
                ["data"] = new JsonObject
                {
                    ["type"] = "appStoreVersions",
                    ["attributes"] = new JsonObject { ["platform"] = "IOS", ["versionString"] = version, ["copyright"] = Copyright, ["releaseType"] = "MANUAL" },
                    ["relationships"] = new JsonObject { ["app"] = new JsonObject { ["data"] = Ref("apps", appId) } },
                },
            });
            Console.WriteLine($"created version {version} (released by hand after approval)");
            return (string)created["data"]!["id"]!;
        }
        catch (ApiException ex)
        {
            problems.Add($"Couldn't add version {version}: {ex.Message}");
            return null;
        }
    }
    var id = (string)editing!["id"]!;
    var attributes = editing["attributes"]!;
    var changes = new JsonObject();
    if ((string?)attributes["versionString"] != version) changes["versionString"] = version;
    if ((string?)attributes["copyright"] != Copyright) changes["copyright"] = Copyright;
    if ((string?)attributes["releaseType"] != "MANUAL") changes["releaseType"] = "MANUAL";
    Console.WriteLine($"version {(string?)attributes["versionString"]} is {State(editing)}");
    if (changes.Count > 0) await WriteAsync(HttpMethod.Patch, $"/v1/appStoreVersions/{id}", Patch("appStoreVersions", id, changes), "version: number, copyright, manual release");
    return id;
}

async Task SetVersionLocalizationsAsync(string versionId)
{
    var existing = (await GetAsync($"/v1/appStoreVersions/{versionId}/appStoreVersionLocalizations?limit=50"))["data"]!.AsArray()
        .ToDictionary(l => (string)l!["attributes"]!["locale"]!, l => l!);
    foreach (var (locale, siteDir) in locales)
    {
        var wanted = new JsonObject
        {
            ["description"] = Text(locale, "description"),
            ["keywords"] = Text(locale, "keywords"),
            ["promotionalText"] = Text(locale, "promotional_text"),
            ["supportUrl"] = Site + siteDir,
            ["marketingUrl"] = Site + siteDir,
        };
        if (released && WhatsNew(locale) is { } notes) wanted["whatsNew"] = notes;
        var id = await UpsertAsync(existing.GetValueOrDefault(locale), "appStoreVersionLocalizations", wanted, "appStoreVersion", "appStoreVersions", versionId, locale,
            $"{locale}: description, keywords, promotional text, links");
        if (screenshots && id is not null) await SetScreenshotsAsync(id, locale);
    }
}

async Task SetScreenshotsAsync(string localizationId, string locale)
{
    var dir = Path.Combine("artifacts", "app-store", locale);
    if (!Directory.Exists(dir)) { problems.Add($"{locale}: no screenshots in {dir}."); return; }
    var sets = (await GetAsync($"/v1/appStoreVersionLocalizations/{localizationId}/appScreenshotSets"))["data"]!.AsArray()
        .ToDictionary(s => (string)s!["attributes"]!["screenshotDisplayType"]!, s => (string)s!["id"]!);
    foreach (var (prefix, type) in displayTypes)
    {
        var files = Directory.GetFiles(dir, prefix + "*.png").Order(StringComparer.Ordinal).ToList();
        if (files.Count == 0) { problems.Add($"{locale}: no {prefix}*.png screenshots."); continue; }
        var wanted = files.Select(f => (Name: Path.GetFileName(f), Bytes: File.ReadAllBytes(f))).Select(f => (f.Name, f.Bytes, Md5: Convert.ToHexStringLower(MD5.HashData(f.Bytes)))).ToList();
        if (!sets.TryGetValue(type, out var setId))
        {
            if (dryRun) { Console.WriteLine($"{locale}: would add {wanted.Count} {type} screenshots"); continue; }
            setId = (string)(await ApiAsync(HttpMethod.Post, "/v1/appScreenshotSets", new JsonObject
            {
                ["data"] = new JsonObject
                {
                    ["type"] = "appScreenshotSets",
                    ["attributes"] = new JsonObject { ["screenshotDisplayType"] = type },
                    ["relationships"] = new JsonObject { ["appStoreVersionLocalization"] = new JsonObject { ["data"] = Ref("appStoreVersionLocalizations", localizationId) } },
                },
            }))["data"]!["id"]!;
        }
        var current = (await GetAsync($"/v1/appScreenshotSets/{setId}/appScreenshots?limit=10"))["data"]!.AsArray();
        if (current.Select(s => (string?)s!["attributes"]!["sourceFileChecksum"]).SequenceEqual(wanted.Select(w => (string?)w.Md5)))
            continue; // already these, in this order
        if (dryRun) { Console.WriteLine($"{locale}: would replace {current.Count} {type} screenshots with {wanted.Count}"); continue; }
        foreach (var old in current) await ApiAsync(HttpMethod.Delete, $"/v1/appScreenshots/{(string)old!["id"]!}");
        foreach (var (name, bytes, md5) in wanted)
        {
            var reserved = (await ApiAsync(HttpMethod.Post, "/v1/appScreenshots", new JsonObject
            {
                ["data"] = new JsonObject
                {
                    ["type"] = "appScreenshots",
                    ["attributes"] = new JsonObject { ["fileName"] = name, ["fileSize"] = bytes.Length },
                    ["relationships"] = new JsonObject { ["appScreenshotSet"] = new JsonObject { ["data"] = Ref("appScreenshotSets", setId) } },
                },
            }))["data"]!;
            await UploadAsync(reserved, "appScreenshots", bytes, md5, $"{locale}/{name}");
        }
        Console.WriteLine($"{locale}: uploaded {wanted.Count} {type} screenshots");
        // App Store Connect checks each image after the upload (size, no transparency): report any it turns down.
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var states = (await GetAsync($"/v1/appScreenshotSets/{setId}/appScreenshots?limit=10"))["data"]!.AsArray()
                .Select(s => (Name: (string?)s!["attributes"]!["fileName"], Delivery: s["attributes"]!["assetDeliveryState"])).ToList();
            var failed = states.Where(s => (string?)s.Delivery?["state"] == "FAILED").ToList();
            foreach (var f in failed)
                problems.Add($"{locale}/{f.Name} was turned down: {string.Join("; ", (f.Delivery?["errors"]?.AsArray() ?? []).Select(e => (string?)e!["description"]))}");
            if (failed.Count > 0 || states.All(s => (string?)s.Delivery?["state"] == "COMPLETE")) break;
            await Task.Delay(3000);
        }
    }
}

async Task SetReviewDetailAsync(string versionId)
{
    var wanted = new JsonObject
    {
        ["notes"] = File.ReadAllText(Path.Combine("store", "ios", "review_notes.txt")).Trim(),
        ["demoAccountRequired"] = false,
    };
    foreach (var (env, attribute) in new[] { ("REVIEW_FIRST_NAME", "contactFirstName"), ("REVIEW_LAST_NAME", "contactLastName"), ("REVIEW_PHONE", "contactPhone"), ("REVIEW_EMAIL", "contactEmail") })
        if (Environment.GetEnvironmentVariable(env) is { Length: > 0 } value) wanted[attribute] = value;
    JsonNode? existing = null;
    try { existing = (await GetAsync($"/v1/appStoreVersions/{versionId}/appStoreReviewDetail"))["data"]; }
    catch (ApiException ex) when (ex.Status == 404) { }
    await UpsertAsync(existing, "appStoreReviewDetails", wanted, "appStoreVersion", "appStoreVersions", versionId, null, "App Review notes",
        ["contactFirstName", "contactLastName", "contactPhone", "contactEmail"]);
    var contact = existing?["attributes"];
    if (!wanted.ContainsKey("contactEmail") && string.IsNullOrEmpty((string?)contact?["contactEmail"]))
        problems.Add("App Review needs a contact name, phone and email: add REVIEW_* to ~/.appstoreconnect/rostercontrol.env or fill them in on the website.");
}

async Task SetBuildAsync(string appId, string versionId)
{
    var builds = (await GetAsync($"/v1/builds?filter[app]={appId}&filter[preReleaseVersion.version]={version}&filter[processingState]=VALID&filter[expired]=false&sort=-uploadedDate&limit=1"))["data"]!.AsArray();
    if (builds.FirstOrDefault() is not { } build) { problems.Add($"No processed build of {version} yet: upload one (tools/mac-ios.sh testflight), then run this again."); return; }
    var buildId = (string)build["id"]!;
    var current = (await GetAsync($"/v1/appStoreVersions/{versionId}/relationships/build"))["data"];
    if ((string?)current?["id"] == buildId) { Console.WriteLine($"build {(string?)build["attributes"]!["version"]} already chosen"); return; }
    await WriteAsync(HttpMethod.Patch, $"/v1/appStoreVersions/{versionId}/relationships/build", new JsonObject { ["data"] = Ref("builds", buildId) },
        $"build: {(string?)build["attributes"]!["version"]} (the newest of {version})");
}

// ── Price and countries ────────────────────────────────────────────────────────────────────────

async Task SetPriceAsync(string appId)
{
    try
    {
        var schedule = (await GetAsync($"/v1/apps/{appId}/appPriceSchedule"))["data"]!;
        var prices = await GetAsync($"/v1/appPriceSchedules/{(string)schedule["id"]!}/manualPrices?include=appPricePoint&limit=5");
        var charged = (prices["included"]?.AsArray() ?? []).Select(p => (string?)p!["attributes"]?["customerPrice"])
            .Where(p => !decimal.TryParse(p, System.Globalization.CultureInfo.InvariantCulture, out var price) || price != 0).ToList();
        if (charged.Count > 0) problems.Add($"The app has a price ({string.Join(", ", charged)}); set it to free on the website.");
        else Console.WriteLine("price: free (set already)");
        return;
    }
    catch (ApiException ex) when (ex.Status == 404) { }
    var points = (await GetAsync($"/v1/apps/{appId}/appPricePoints?filter[territory]=USA&limit=200"))["data"]!.AsArray();
    var free = points.FirstOrDefault(p => decimal.TryParse((string?)p!["attributes"]!["customerPrice"], System.Globalization.CultureInfo.InvariantCulture, out var price) && price == 0)
        ?? throw new ApiException(404, "No free price point found.");
    await WriteAsync(HttpMethod.Post, "/v1/appPriceSchedules", new JsonObject
    {
        ["data"] = new JsonObject
        {
            ["type"] = "appPriceSchedules",
            ["relationships"] = new JsonObject
            {
                ["app"] = new JsonObject { ["data"] = Ref("apps", appId) },
                ["baseTerritory"] = new JsonObject { ["data"] = Ref("territories", "USA") },
                ["manualPrices"] = new JsonObject { ["data"] = new JsonArray(Ref("appPrices", "${free}")) },
            },
        },
        ["included"] = new JsonArray(new JsonObject
        {
            ["type"] = "appPrices", ["id"] = "${free}",
            ["attributes"] = new JsonObject { ["startDate"] = null },
            ["relationships"] = new JsonObject { ["appPricePoint"] = new JsonObject { ["data"] = Ref("appPricePoints", (string)free["id"]!) } },
        }),
    }, "price: free");
}

async Task SetAvailabilityAsync(string appId)
{
    static bool Wanted(string territory) => territory != "CHN";
    JsonNode? availability = null;
    try { availability = (await GetAsync($"/v1/apps/{appId}/appAvailabilityV2"))["data"]; }
    catch (ApiException ex) when (ex.Status == 404) { }
    if (availability is null)
    {
        var territories = (await GetAsync("/v1/territories?limit=200"))["data"]!.AsArray().Select(t => (string)t!["id"]!).ToList();
        var included = new JsonArray();
        var refs = new JsonArray();
        foreach (var t in territories)
        {
            refs.Add(Ref("territoryAvailabilities", "${" + t + "}"));
            included.Add(new JsonObject
            {
                ["type"] = "territoryAvailabilities", ["id"] = "${" + t + "}",
                ["attributes"] = new JsonObject { ["available"] = Wanted(t) },
                ["relationships"] = new JsonObject { ["territory"] = new JsonObject { ["data"] = Ref("territories", t) } },
            });
        }
        await WriteAsync(HttpMethod.Post, "/v2/appAvailabilities", new JsonObject
        {
            ["data"] = new JsonObject
            {
                ["type"] = "appAvailabilities",
                ["attributes"] = new JsonObject { ["availableInNewTerritories"] = true },
                ["relationships"] = new JsonObject
                {
                    ["app"] = new JsonObject { ["data"] = Ref("apps", appId) },
                    ["territoryAvailabilities"] = new JsonObject { ["data"] = refs },
                },
            },
            ["included"] = included,
        }, $"availability: {territories.Count(Wanted)} countries and regions (all but mainland China)");
        return;
    }
    var rows = new List<JsonNode>();
    for (string? next = $"/v2/appAvailabilities/{(string)availability["id"]!}/territoryAvailabilities?limit=200&include=territory"; next is not null;)
    {
        var page = await GetAsync(next);
        rows.AddRange(page["data"]!.AsArray()!);
        next = (string?)page["links"]?["next"] is { } url ? new Uri(url).PathAndQuery : null;
    }
    foreach (var row in rows)
    {
        var territory = (string?)row["relationships"]?["territory"]?["data"]?["id"] ?? "";
        if ((bool?)row["attributes"]!["available"] == Wanted(territory)) continue;
        var id = (string)row["id"]!;
        await WriteAsync(HttpMethod.Patch, $"/v1/territoryAvailabilities/{id}", Patch("territoryAvailabilities", id, new JsonObject { ["available"] = Wanted(territory) }),
            $"availability: {territory} {(Wanted(territory) ? "on" : "off")}");
    }
}

/// <summary>
/// This version's release notes in the locale's language (the app's What's new: CHANGELOG.md, or
/// src/RosterControl.UI/Strings/Changelog/&lt;code&gt;.md), as plain text: bullets kept, Markdown marks removed.
/// </summary>
string? WhatsNew(string locale)
{
    var code = locale switch { "en-US" or "en-GB" => null, "ko" => "ko-KR", "zh-Hans" => "zh-CN", "zh-Hant" => "zh-TW", "ja" => "ja-JP", _ => locale };
    var path = code is null ? "CHANGELOG.md" : Path.Combine("src", "RosterControl.UI", "Strings", "Changelog", code + ".md");
    if (!File.Exists(path)) return null;
    var notes = File.ReadAllText(path).Replace("\r\n", "\n");
    var section = Regex.Match(notes, $@"^## {Regex.Escape(version)}\n(.*?)(?=^## |\z)", RegexOptions.Multiline | RegexOptions.Singleline);
    if (!section.Success) { problems.Add($"{locale}: no {version} notes in {path} for What's New."); return null; }
    var text = Regex.Replace(section.Groups[1].Value.Trim(), @"^- ", "• ", RegexOptions.Multiline);
    text = Regex.Replace(text, @"\*\*(.+?)\*\*|\*(.+?)\*|`(.+?)`", m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value);
    return text.Length > 4000 ? text[..3999] + "…" : text;
}

/// <summary>
/// --withdraw-review: takes the version waiting for review back out (App Store Connect's Remove from Review), so a newer
/// build or version can go in its place. A version already in review can't be withdrawn this way.
/// </summary>
async Task WithdrawReviewAsync(string appId)
{
    var submissions = (await GetAsync($"/v1/reviewSubmissions?filter[app]={appId}&filter[platform]=IOS&limit=20"))["data"]!.AsArray();
    var waiting = submissions.Where(s => (string?)s!["attributes"]!["state"] is "WAITING_FOR_REVIEW" or "READY_FOR_REVIEW").ToList();
    if (waiting.Count == 0) { Console.WriteLine("nothing waiting for review"); return; }
    foreach (var submission in waiting)
    {
        var id = (string)submission!["id"]!;
        await WriteAsync(HttpMethod.Patch, $"/v1/reviewSubmissions/{id}", Patch("reviewSubmissions", id, new JsonObject { ["canceled"] = true }),
            "withdrawn from review (the version goes back to being editable)");
    }
    // App Store Connect takes a moment to make the version editable again.
    if (!dryRun) await Task.Delay(TimeSpan.FromSeconds(20));
}

// ── Tips (consumable in-app purchases) ─────────────────────────────────────────────────────────

/// <summary>
/// The tips in store/ios/tips.json: each one created if missing, with its names in every language, its price (US dollars;
/// Apple prices the other countries from it), the same countries as the app, and App Review's screenshot of the tip
/// sheet (artifacts/app-store/review-tips.png). New tips are reviewed with the next app version: App Store Connect lists
/// them on the version page to add before submitting.
/// </summary>
async Task SetTipsAsync(string appId)
{
    var path = Path.Combine("store", "ios", "tips.json");
    if (!File.Exists(path)) return;
    var config = JsonNode.Parse(File.ReadAllText(path))!;
    JsonArray current;
    try { current = (await GetAsync($"/v1/apps/{appId}/inAppPurchasesV2?limit=200"))["data"]!.AsArray(); }
    catch (ApiException ex) { problems.Add($"Tips: couldn't list in-app purchases ({ex.Message})."); return; }
    var existing = current.ToDictionary(p => (string)p!["attributes"]!["productId"]!, p => p!);
    List<string>? territories = null;
    foreach (var product in config["products"]!.AsArray())
    {
        var productId = (string)product!["id"]!;
        try
        {
            string iapId;
            if (existing.TryGetValue(productId, out var found))
            {
                iapId = (string)found["id"]!;
                Console.WriteLine($"tip {productId}: {(string?)found["attributes"]!["state"]}");
            }
            else
            {
                if (dryRun) { Console.WriteLine($"would create the tip {productId} ({(string?)product["price"]} USD)"); continue; }
                iapId = (string)(await ApiAsync(HttpMethod.Post, "/v2/inAppPurchases", new JsonObject
                {
                    ["data"] = new JsonObject
                    {
                        ["type"] = "inAppPurchases",
                        ["attributes"] = new JsonObject
                        {
                            ["name"] = (string?)product["reference"],
                            ["productId"] = productId,
                            ["inAppPurchaseType"] = "CONSUMABLE",
                            ["reviewNote"] = (string?)config["reviewNote"],
                        },
                        ["relationships"] = new JsonObject { ["app"] = new JsonObject { ["data"] = Ref("apps", appId) } },
                    },
                }))["data"]!["id"]!;
                Console.WriteLine($"created the tip {productId}");
            }

            var localizations = (await GetAsync($"/v2/inAppPurchases/{iapId}/inAppPurchaseLocalizations?limit=50"))["data"]!.AsArray()
                .ToDictionary(l => (string)l!["attributes"]!["locale"]!, l => l!);
            foreach (var (locale, texts) in product["localizations"]!.AsObject())
                await UpsertAsync(localizations.GetValueOrDefault(locale), "inAppPurchaseLocalizations",
                    new JsonObject { ["name"] = (string?)texts!["name"], ["description"] = (string?)texts["description"] },
                    "inAppPurchaseV2", "inAppPurchases", iapId, locale, $"tip {productId} {locale}: name");

            if (await MissingAsync($"/v2/inAppPurchases/{iapId}/iapPriceSchedule"))
            {
                var price = decimal.Parse((string)product["price"]!, System.Globalization.CultureInfo.InvariantCulture);
                var points = (await GetAsync($"/v2/inAppPurchases/{iapId}/pricePoints?filter[territory]=USA&limit=200"))["data"]!.AsArray();
                var point = points.FirstOrDefault(p => decimal.TryParse((string?)p!["attributes"]!["customerPrice"], System.Globalization.CultureInfo.InvariantCulture, out var v) && v == price)
                    ?? throw new ApiException(404, $"No {price} USD price point.");
                await WriteAsync(HttpMethod.Post, "/v1/inAppPurchasePriceSchedules", new JsonObject
                {
                    ["data"] = new JsonObject
                    {
                        ["type"] = "inAppPurchasePriceSchedules",
                        ["relationships"] = new JsonObject
                        {
                            ["inAppPurchase"] = new JsonObject { ["data"] = Ref("inAppPurchases", iapId) },
                            ["baseTerritory"] = new JsonObject { ["data"] = Ref("territories", "USA") },
                            ["manualPrices"] = new JsonObject { ["data"] = new JsonArray(Ref("inAppPurchasePrices", "${price}")) },
                        },
                    },
                    ["included"] = new JsonArray(new JsonObject
                    {
                        ["type"] = "inAppPurchasePrices", ["id"] = "${price}",
                        ["attributes"] = new JsonObject { ["startDate"] = null },
                        ["relationships"] = new JsonObject
                        {
                            ["inAppPurchaseV2"] = new JsonObject { ["data"] = Ref("inAppPurchases", iapId) },
                            ["inAppPurchasePricePoint"] = new JsonObject { ["data"] = Ref("inAppPurchasePricePoints", (string)point["id"]!) },
                        },
                    }),
                }, $"tip {productId}: {price} USD");
            }

            if (await MissingAsync($"/v2/inAppPurchases/{iapId}/inAppPurchaseAvailability"))
            {
                territories ??= (await GetAsync("/v1/territories?limit=200"))["data"]!.AsArray().Select(t => (string)t!["id"]!).Where(t => t != "CHN").ToList();
                await WriteAsync(HttpMethod.Post, "/v1/inAppPurchaseAvailabilities", new JsonObject
                {
                    ["data"] = new JsonObject
                    {
                        ["type"] = "inAppPurchaseAvailabilities",
                        ["attributes"] = new JsonObject { ["availableInNewTerritories"] = true },
                        ["relationships"] = new JsonObject
                        {
                            ["inAppPurchase"] = new JsonObject { ["data"] = Ref("inAppPurchases", iapId) },
                            ["availableTerritories"] = new JsonObject { ["data"] = new JsonArray(territories.Select(t => (JsonNode)Ref("territories", t)).ToArray()) },
                        },
                    },
                }, $"tip {productId}: {territories.Count} countries and regions");
            }

            var review = Path.Combine("artifacts", "app-store", "review-tips.png");
            if (await MissingAsync($"/v2/inAppPurchases/{iapId}/appStoreReviewScreenshot"))
            {
                if (!File.Exists(review)) { problems.Add($"Tip {productId}: no {review} for App Review (run App_Store_screenshots)."); continue; }
                if (dryRun) { Console.WriteLine($"would add the review screenshot to {productId}"); continue; }
                var bytes = File.ReadAllBytes(review);
                var reserved = (await ApiAsync(HttpMethod.Post, "/v1/inAppPurchaseAppStoreReviewScreenshots", new JsonObject
                {
                    ["data"] = new JsonObject
                    {
                        ["type"] = "inAppPurchaseAppStoreReviewScreenshots",
                        ["attributes"] = new JsonObject { ["fileName"] = "review-tips.png", ["fileSize"] = bytes.Length },
                        ["relationships"] = new JsonObject { ["inAppPurchaseV2"] = new JsonObject { ["data"] = Ref("inAppPurchases", iapId) } },
                    },
                }))["data"]!;
                await UploadAsync(reserved, "inAppPurchaseAppStoreReviewScreenshots", bytes, Convert.ToHexStringLower(MD5.HashData(bytes)), "review-tips.png");
                Console.WriteLine($"tip {productId}: review screenshot");
            }
        }
        catch (ApiException ex)
        {
            problems.Add($"Tip {productId}: {ex.Message}");
        }
    }
}

/// <summary>True when a to-one relationship has nothing (App Store Connect answers 404 or a null "data").</summary>
async Task<bool> MissingAsync(string path)
{
    try { return (await GetAsync(path))["data"] is null; }
    catch (ApiException ex) when (ex.Status == 404) { return true; }
}

/// <summary>Uploads a reserved asset's bytes as App Store Connect asks, then marks it uploaded.</summary>
async Task UploadAsync(JsonNode reserved, string type, byte[] bytes, string md5, string what)
{
    var id = (string)reserved["id"]!;
    foreach (var op in reserved["attributes"]!["uploadOperations"]!.AsArray())
    {
        using var request = new HttpRequestMessage(new HttpMethod((string)op!["method"]!), (string)op["url"]!)
        {
            Content = new ByteArrayContent(bytes, (int)op["offset"]!, (int)op["length"]!),
        };
        foreach (var header in op["requestHeaders"]?.AsArray() ?? [])
        {
            var (headerName, value) = ((string)header!["name"]!, (string)header["value"]!);
            if (!request.Headers.TryAddWithoutValidation(headerName, value)) request.Content.Headers.TryAddWithoutValidation(headerName, value);
        }
        using var response = await upload.SendAsync(request);
        if (!response.IsSuccessStatusCode) throw new ApiException((int)response.StatusCode, $"Uploading {what} failed ({(int)response.StatusCode}).");
    }
    await ApiAsync(HttpMethod.Patch, $"/v1/{type}/{id}", Patch(type, id, new JsonObject { ["uploaded"] = true, ["sourceFileChecksum"] = md5 }));
}

// ── Helpers ────────────────────────────────────────────────────────────────────────────────────

string Text(string locale, string field)
{
    var path = Path.Combine("store", "ios", locale, field + ".txt");
    if (!File.Exists(path)) throw new ApiException(0, $"Missing {path}.");
    return File.ReadAllText(path).Replace("\r\n", "\n").Trim();
}

/// <summary>Creates a localization (or review detail) or updates the fields that differ; returns its id.</summary>
async Task<string?> UpsertAsync(JsonNode? existing, string type, JsonObject wanted, string parentRelation, string parentType, string parentId, string? locale, string what,
    string[]? sendAlong = null)
{
    if (existing is null)
    {
        if (dryRun) { Console.WriteLine($"would add {what}"); return null; }
        var attributes = (JsonObject)wanted.DeepClone();
        if (locale is not null) attributes["locale"] = locale;
        var created = await ApiAsync(HttpMethod.Post, $"/v1/{type}", new JsonObject
        {
            ["data"] = new JsonObject
            {
                ["type"] = type,
                ["attributes"] = attributes,
                ["relationships"] = new JsonObject { [parentRelation] = new JsonObject { ["data"] = Ref(parentType, parentId) } },
            },
        });
        Console.WriteLine($"added {what}");
        return (string)created["data"]!["id"]!;
    }
    var id = (string)existing["id"]!;
    var current = existing["attributes"]!;
    var changes = new JsonObject();
    foreach (var (key, value) in wanted)
        if (!JsonNode.DeepEquals(current[key], value)) changes[key] = value?.DeepClone();
    // Fields App Store Connect wants in every update of this resource (App Review's contact), unchanged.
    if (changes.Count > 0)
        foreach (var key in sendAlong ?? [])
            if (!changes.ContainsKey(key) && (wanted[key] ?? current[key]) is { } value) changes[key] = value.DeepClone();
    if (changes.Count > 0) await WriteAsync(HttpMethod.Patch, $"/v1/{type}/{id}", Patch(type, id, changes), $"{what} ({string.Join(", ", changes.Select(c => c.Key))})");
    return id;
}

async Task WriteAsync(HttpMethod method, string path, JsonNode body, string what)
{
    if (dryRun) { Console.WriteLine("would set " + what); return; }
    try
    {
        await ApiAsync(method, path, body);
        Console.WriteLine("set " + what);
    }
    catch (ApiException ex)
    {
        problems.Add($"{what}: {ex.Message}");
    }
}

Task<JsonNode> GetAsync(string path) => ApiAsync(HttpMethod.Get, path);

async Task<JsonNode> ApiAsync(HttpMethod method, string path, JsonNode? body = null)
{
    using var request = new HttpRequestMessage(method, path);
    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token());
    if (body is not null) request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
    using var response = await http.SendAsync(request);
    var text = await response.Content.ReadAsStringAsync();
    if (!response.IsSuccessStatusCode)
    {
        var errors = string.Join("; ", (JsonNode.Parse(text.Length > 0 ? text : "{}")?["errors"]?.AsArray() ?? [])
            .Select(e => $"{(string?)e!["title"]}: {(string?)e["detail"]}"));
        throw new ApiException((int)response.StatusCode, $"{method} {path.Split('?')[0]} failed ({(int)response.StatusCode}): {(errors.Length > 0 ? errors : text)}");
    }
    return text.Length == 0 ? new JsonObject() : JsonNode.Parse(text)!;
}

string Token()
{
    static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    var header = Base64Url(Encoding.UTF8.GetBytes(new JsonObject { ["alg"] = "ES256", ["kid"] = keyId, ["typ"] = "JWT" }.ToJsonString()));
    var payload = Base64Url(Encoding.UTF8.GetBytes(new JsonObject
    {
        ["iss"] = issuerId,
        ["iat"] = now,
        ["exp"] = now + 15 * 60,
        ["aud"] = "appstoreconnect-v1",
    }.ToJsonString()));
    using var key = ECDsa.Create();
    key.ImportFromPem(File.ReadAllText(apiKeyPath));
    var signature = key.SignData(Encoding.ASCII.GetBytes($"{header}.{payload}"), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    return $"{header}.{payload}.{Base64Url(signature)}";
}

static JsonObject Patch(string type, string id, JsonObject attributes) =>
    new() { ["data"] = new JsonObject { ["type"] = type, ["id"] = id, ["attributes"] = attributes } };

static JsonObject Ref(string type, string id) => new() { ["type"] = type, ["id"] = id };

static string Env(string name) =>
    Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : Fail($"{name} isn't set (see ~/.appstoreconnect/rostercontrol.env).");

static string Fail(string message)
{
    Console.Error.WriteLine(message);
    Environment.Exit(1);
    return "";
}

sealed class ApiException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}
