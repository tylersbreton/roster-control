#!/usr/bin/env dotnet
#:property PublishAot=false
// Puts Android builds on Google Play's internal testing track through the Play Developer API, so testers' phones update
// from Play like any app. Runs on the PC; tools/android-play.ps1 -Upload builds and then calls this.
//
//   dotnet run tools/PlayUpload.cs status                 what the internal track holds now (changes nothing)
//   dotnet run tools/PlayUpload.cs upload <file.aab> [name] upload the bundle and roll it out to internal testing
//
// Needs, never in the repo: a Google Cloud service account's JSON key at
// %USERPROFILE%\.rostercontrol\android\play-service-account.json, the account invited in Play Console (Users and
// permissions) with "Release to testing tracks" on the app.
//
// While Play still counts the app as a draft (never sent for review), the API may only create draft releases: then the
// release is saved as a draft and has to be rolled out once in Play Console (Internal testing -> the draft -> Roll out).

using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

const string Package = "com.tylersbreton.rostercontrol";
const string Track = "internal";
const string Api = "https://androidpublisher.googleapis.com/androidpublisher/v3/applications/" + Package;
const string UploadApi = "https://androidpublisher.googleapis.com/upload/androidpublisher/v3/applications/" + Package;

var keyDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".rostercontrol", "android");
var keyFile = Path.Combine(keyDir, "play-service-account.json");
if (!File.Exists(keyFile)) { Console.Error.WriteLine($"No service account key at {keyFile}."); return 1; }
var account = JsonNode.Parse(File.ReadAllText(keyFile))!;

using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(20) };
http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Token(http, account));

try
{
    switch (args.FirstOrDefault())
    {
        case "status":
            await Status();
            return 0;
        case "upload" when args.Length >= 2:
            await Upload(args[1], args.Length >= 3 ? args[2] : null);
            return 0;
        default:
            Console.Error.WriteLine("Usage: dotnet run tools/PlayUpload.cs status | upload <file.aab> [release name]");
            return 2;
    }
}
catch (PlayException e)
{
    Console.Error.WriteLine($"Google Play: {e.Message}");
    if (e.Status is 401 or 403)
        Console.Error.WriteLine($"Check that {account["client_email"]} is invited in Play Console (Users and permissions) " +
            "with \"Release to testing tracks\" on Roster Control, and that the Google Play Android Developer API is on in its Cloud project.");
    return 1;
}

async Task Status()
{
    var edit = await NewEdit();
    try
    {
        var track = await Send(HttpMethod.Get, $"{Api}/edits/{edit}/tracks/{Track}");
        var releases = track["releases"]?.AsArray() ?? [];
        if (releases.Count == 0) Console.WriteLine("Internal testing has no releases yet.");
        foreach (var r in releases)
            Console.WriteLine($"{r!["status"],-10} {r["name"]}  version codes {string.Join(", ", r["versionCodes"]?.AsArray().Select(v => v!.ToString()) ?? [])}");
        Console.WriteLine($"Signed in as {account["client_email"]}.");
    }
    finally { await Send(HttpMethod.Delete, $"{Api}/edits/{edit}", allowEmpty: true); }
}

async Task Upload(string path, string? name)
{
    if (!File.Exists(path)) throw new FileNotFoundException("No bundle at " + path);
    try
    {
        await Release(path, name, "completed");
        Console.WriteLine("Rolled out to internal testing: testers' phones get it from Play, usually within minutes.");
    }
    catch (PlayException e) when (e.Message.Contains("draft", StringComparison.OrdinalIgnoreCase))
    {
        // A draft app takes only draft releases; the failed edit was never committed, so start over with one.
        Console.WriteLine("Play still counts the app as a draft, so the release is saved as a draft.");
        await Release(path, name, "draft");
        Console.WriteLine("Saved as a draft release: roll it out once in Play Console (Test and release -> Internal testing).");
    }
}

async Task Release(string path, string? name, string status)
{
    var edit = await NewEdit();
    var committed = false;
    try
    {
        Console.WriteLine($"Uploading {Path.GetFileName(path)} ({new FileInfo(path).Length / 1048576.0:0.0} MB)...");
        await using var file = File.OpenRead(path);
        var content = new StreamContent(file);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        var bundle = await Send(HttpMethod.Post, $"{UploadApi}/edits/{edit}/bundles?uploadType=media", content);
        var code = bundle["versionCode"]!.ToString();
        Console.WriteLine($"Uploaded version code {code}.");

        var release = new JsonObject { ["versionCodes"] = new JsonArray(code), ["status"] = status };
        if (!string.IsNullOrWhiteSpace(name)) release["name"] = name.Length > 50 ? name[..50] : name;
        var body = new JsonObject { ["track"] = Track, ["releases"] = new JsonArray(release) };
        await Send(HttpMethod.Put, $"{Api}/edits/{edit}/tracks/{Track}", Json(body));
        await Send(HttpMethod.Post, $"{Api}/edits/{edit}:commit");
        committed = true;
    }
    finally
    {
        if (!committed)
            try { await Send(HttpMethod.Delete, $"{Api}/edits/{edit}", allowEmpty: true); } catch (PlayException) { }
    }
}

async Task<string> NewEdit() => (await Send(HttpMethod.Post, $"{Api}/edits", Json(new JsonObject())))["id"]!.ToString();

async Task<JsonNode> Send(HttpMethod method, string url, HttpContent? content = null, bool allowEmpty = false)
{
    using var request = new HttpRequestMessage(method, url) { Content = content };
    using var response = await http.SendAsync(request);
    var text = await response.Content.ReadAsStringAsync();
    if (!response.IsSuccessStatusCode)
    {
        string message;
        try { message = JsonNode.Parse(text)?["error"]?["message"]?.ToString() ?? text; }
        catch (System.Text.Json.JsonException) { message = text; }
        throw new PlayException((int)response.StatusCode, $"{message} ({(int)response.StatusCode})");
    }
    return string.IsNullOrWhiteSpace(text) ? (allowEmpty ? new JsonObject() : throw new PlayException(0, "Empty answer from " + url)) : JsonNode.Parse(text)!;
}

static StringContent Json(JsonNode node) => new(node.ToJsonString(), Encoding.UTF8, "application/json");

// OAuth for a service account: a JWT signed with its private key, swapped for an hour-long access token.
static async Task<string> Token(HttpClient http, JsonNode account)
{
    static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    var tokenUri = account["token_uri"]?.ToString() ?? "https://oauth2.googleapis.com/token";
    var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    var header = B64(Encoding.UTF8.GetBytes("""{"alg":"RS256","typ":"JWT"}"""));
    var claims = B64(Encoding.UTF8.GetBytes(new JsonObject
    {
        ["iss"] = account["client_email"]!.ToString(),
        ["scope"] = "https://www.googleapis.com/auth/androidpublisher",
        ["aud"] = tokenUri,
        ["iat"] = now,
        ["exp"] = now + 3600,
    }.ToJsonString()));
    using var rsa = RSA.Create();
    rsa.ImportFromPem(account["private_key"]!.ToString());
    var signature = B64(rsa.SignData(Encoding.ASCII.GetBytes($"{header}.{claims}"), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));

    using var response = await http.PostAsync(tokenUri, new FormUrlEncodedContent(new Dictionary<string, string>
    {
        ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
        ["assertion"] = $"{header}.{claims}.{signature}",
    }));
    var text = await response.Content.ReadAsStringAsync();
    if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"Google sign-in failed ({(int)response.StatusCode}): {text}");
    return JsonNode.Parse(text)!["access_token"]!.ToString();
}

sealed class PlayException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}
