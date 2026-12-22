#!/usr/bin/env dotnet
#:property PublishAot=false
// Sets up code signing for the iOS app through the App Store Connect API. Runs on the Mac: tools/mac-ios.sh signing.
//
// Registers the app id (and the widget extension's, both with App Groups turned on) and the iPhones and iPads paired
// with the Mac, creates an Apple Development and an Apple Distribution certificate (once; reused while Apple still lists
// them), makes fresh development and App Store profiles for the app and the widgets, and installs it all where the .NET
// iOS build finds it.
//
// The App Group itself (group.com.tylersbreton.rostercontrol) can't be made or assigned through the API: create it once
// in the developer portal (Certificates, Identifiers & Profiles → Identifiers → App Groups) and tick it under App Groups
// on both app ids, then run this again. Until every profile carries the group, builds for devices leave the widgets out.
//
// Certificates go in a keychain of their own, unlocked by a password stored next to it, so builds over ssh never need
// the login keychain or its password.
//
// Needs, on the Mac and never in the repo:
//   ~/.appstoreconnect/private_keys/AuthKey_<ASC_KEY_ID>.p8   the App Store Connect API key (App Manager)
//   ASC_KEY_ID, ASC_ISSUER_ID, APPLE_TEAM_ID                    environment (~/.appstoreconnect/rostercontrol.env)
// Writes ~/.appstoreconnect/rostercontrol/ (keys, certificates, keychain, signing.env for the build).
//
// The Mac app needs a Developer ID Application certificate, which only the account holder can create (not this API
// key). Made by hand, once:
//   dotnet run tools/AppleSigning.cs -- --developer-id-csr <request.csr>     a key and a request to upload at
//                                                                            developer.apple.com (G2 Sub-CA)
//   dotnet run tools/AppleSigning.cs -- --developer-id-install <file.cer>    the downloaded certificate, into the keychain
// (tools/mac-ios.sh developer-id-csr / developer-id-install do both from Windows.)

using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json.Nodes;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("macos")]

const string BundleId = "com.tylersbreton.rostercontrol";
const string AppName = "Roster Control";
const string DevProfileName = "Roster Control Development";
const string StoreProfileName = "Roster Control App Store";
const string WidgetsBundleId = BundleId + ".widgets";
const string WidgetsName = "Roster Control Widgets";
const string WidgetsDevProfileName = "Roster Control Widgets Development";
const string WidgetsStoreProfileName = "Roster Control Widgets App Store";
const string AppGroup = "group.com.tylersbreton.rostercontrol";

var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
var keyId = Env("ASC_KEY_ID");
var issuerId = Env("ASC_ISSUER_ID");
var teamId = Env("APPLE_TEAM_ID");
var apiKeyPath = Path.Combine(home, ".appstoreconnect", "private_keys", $"AuthKey_{keyId}.p8");
if (!File.Exists(apiKeyPath)) Fail($"The API key isn't at {apiKeyPath}.");

var state = Path.Combine(home, ".appstoreconnect", "rostercontrol");
Directory.CreateDirectory(state);
File.SetUnixFileMode(state, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
var keychain = Path.Combine(state, "signing.keychain-db");
var keychainPasswordFile = Path.Combine(state, "signing.keychain-password");
string[] profileDirs =
[
    Path.Combine(home, "Library", "Developer", "Xcode", "UserData", "Provisioning Profiles"),
    Path.Combine(home, "Library", "MobileDevice", "Provisioning Profiles"),
];

using var http = new HttpClient { BaseAddress = new Uri("https://api.appstoreconnect.apple.com") };

var developerIdDir = Path.Combine(state, "developer_id_application");

if (args is ["--developer-id-csr", var csrOut])
{
    Directory.CreateDirectory(developerIdDir);
    using var rsa = RSA.Create(2048);
    var request = new CertificateRequest($"CN={AppName}, O={teamId}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    WritePrivate(Path.Combine(developerIdDir, "key.pem"), rsa.ExportPkcs8PrivateKeyPem());
    File.WriteAllText(csrOut, request.CreateSigningRequestPem());
    Console.WriteLine($"Wrote {csrOut}; the key stays in {developerIdDir}.");
    return;
}

if (args is ["--developer-id-install", var cerIn])
{
    var keyFile = Path.Combine(developerIdDir, "key.pem");
    if (!File.Exists(keyFile)) Fail("No key: make the request with --developer-id-csr first.");
    var cert = X509CertificateLoader.LoadCertificateFromFile(cerIn);
    using var key = RSA.Create();
    key.ImportFromPem(File.ReadAllText(keyFile));
    if (!cert.GetRSAPublicKey()!.ExportParameters(false).Modulus!.SequenceEqual(key.ExportParameters(false).Modulus!))
        Fail("This certificate wasn't made from the request written here (its key doesn't match).");
    WritePrivate(Path.Combine(developerIdDir, "cert.pem"), cert.ExportCertificatePem());
    var identity = await InstallIdentityAsync(developerIdDir, cert, EnsureKeychain());
    SetEnvLine("MAC_IDENTITY", identity);
    Console.WriteLine($"The Mac app will be signed as {identity}.");
    return;
}

try
{
    var bundle = await EnsureBundleIdAsync(BundleId, AppName);
    var widgetsBundle = await EnsureBundleIdAsync(WidgetsBundleId, WidgetsName);
    await EnsureCapabilityAsync(bundle, BundleId, "APP_GROUPS");
    await EnsureCapabilityAsync(widgetsBundle, WidgetsBundleId, "APP_GROUPS");
    var devices = await EnsureDevicesAsync();
    await CheckAppRecordAsync();

    var keychainPassword = EnsureKeychain();
    var dev = await EnsureCertificateAsync("DEVELOPMENT", keychainPassword);
    var dist = await EnsureCertificateAsync("DISTRIBUTION", keychainPassword);

    var profiles = new[]
    {
        await EnsureProfileAsync(DevProfileName, "IOS_APP_DEVELOPMENT", bundle, dev.Id, devices, "ios_app_development"),
        await EnsureProfileAsync(StoreProfileName, "IOS_APP_STORE", bundle, dist.Id, [], "ios_app_store"),
        await EnsureProfileAsync(WidgetsDevProfileName, "IOS_APP_DEVELOPMENT", widgetsBundle, dev.Id, devices, "widgets_development"),
        await EnsureProfileAsync(WidgetsStoreProfileName, "IOS_APP_STORE", widgetsBundle, dist.Id, [], "widgets_app_store"),
    };
    // The widgets read what the app writes in the App Group's container: both need it in their profiles.
    var missing = new List<string>();
    foreach (var (name, path) in profiles)
        if (!(await RunAsync("security", "cms", "-D", "-i", path)).Contains($"<string>{AppGroup}</string>"))
            missing.Add(name);
    var widgets = missing.Count == 0;

    // The Mac app (downloaded from GitHub, not the App Store): the Developer ID Application certificate made by hand
    // (see the top), kept installed while it's valid.
    string? developerId = null;
    if (File.Exists(Path.Combine(developerIdDir, "cert.pem")) && File.Exists(Path.Combine(developerIdDir, "key.pem")))
    {
        var cert = X509Certificate2.CreateFromPem(File.ReadAllText(Path.Combine(developerIdDir, "cert.pem")));
        if (cert.NotAfter > DateTime.Now) developerId = await InstallIdentityAsync(developerIdDir, cert, keychainPassword);
        else Console.WriteLine("The Developer ID certificate has expired: make a new one (--developer-id-csr).");
    }
    else
    {
        Console.WriteLine("No Developer ID certificate for the Mac app yet: tools/mac-ios.sh developer-id-csr (account holder only).");
    }

    var env = new StringBuilder();
    void Line(string name, string value) => env.Append(name).Append("='").Append(value.Replace("'", "'\\''")).Append("'\n");
    Line("DEV_IDENTITY", dev.Identity);
    Line("DEV_PROFILE", DevProfileName);
    Line("DIST_IDENTITY", dist.Identity);
    Line("DIST_PROFILE", StoreProfileName);
    if (developerId is not null) Line("MAC_IDENTITY", developerId);
    Line("SIGNING_KEYCHAIN", keychain);
    Line("SIGNING_KEYCHAIN_PASSWORD_FILE", keychainPasswordFile);
    // Set only when the profiles carry the App Group: device and TestFlight builds include the widgets then (RosterControl.iOS.csproj).
    if (widgets)
    {
        Line("WIDGETS_DEV_PROFILE", profiles[2].Path);
        Line("WIDGETS_DIST_PROFILE", profiles[3].Path);
    }
    // Any other line already there was written by another branch's copy of this tool: keep it.
    string[] owned = ["DEV_IDENTITY", "DEV_PROFILE", "DIST_IDENTITY", "DIST_PROFILE", "MAC_IDENTITY", "SIGNING_KEYCHAIN", "SIGNING_KEYCHAIN_PASSWORD_FILE", "WIDGETS_DEV_PROFILE", "WIDGETS_DIST_PROFILE"];
    var envFile = Path.Combine(state, "signing.env");
    if (File.Exists(envFile))
        foreach (var kept in File.ReadAllLines(envFile))
            if (kept.Split('=', 2) is [var name, _] && !owned.Contains(name))
                env.Append(kept).Append('\n');
    WritePrivate(envFile, env.ToString());

    Console.WriteLine();
    Console.WriteLine($"Signing is ready: {dev.Identity} (devices), {dist.Identity} (TestFlight and the App Store).");
    Console.WriteLine(widgets
        ? $"Widgets: on (App Group {AppGroup} in every profile)."
        : $"Widgets: off for devices and TestFlight until the App Group {AppGroup} exists and is ticked on {BundleId} and {WidgetsBundleId} "
          + $"(developer portal → Identifiers); then run this again. Missing from: {string.Join(", ", missing)}.");
}
catch (ApiException ex)
{
    Fail(ex.Message);
}

// ── App id, devices, app record ─────────────────────────────────────────────────────────────────

async Task<string> EnsureBundleIdAsync(string identifier, string name)
{
    var found = await ApiAsync(HttpMethod.Get, $"/v1/bundleIds?filter[identifier]={identifier}&limit=200");
    foreach (var item in found["data"]!.AsArray())
        if ((string?)item!["attributes"]!["identifier"] == identifier)
        {
            Console.WriteLine($"App id {identifier} is registered.");
            return (string)item["id"]!;
        }

    var created = await ApiAsync(HttpMethod.Post, "/v1/bundleIds", Data("bundleIds", new JsonObject
    {
        ["identifier"] = identifier,
        ["name"] = name,
        ["platform"] = "IOS",
    }));
    Console.WriteLine($"Registered the app id {identifier}.");
    return (string)created["data"]!["id"]!;
}

/// <summary>Turns a capability on for an app id (App Groups: which groups it may use is set in the developer portal).</summary>
async Task EnsureCapabilityAsync(string bundle, string identifier, string capability)
{
    var current = await ApiAsync(HttpMethod.Get, $"/v1/bundleIds/{bundle}/bundleIdCapabilities");
    if (current["data"]!.AsArray().Any(c => (string?)c!["attributes"]!["capabilityType"] == capability))
    {
        Console.WriteLine($"{capability} is on for {identifier}.");
        return;
    }
    var body = Data("bundleIdCapabilities", new JsonObject { ["capabilityType"] = capability });
    body["data"]!["relationships"] = new JsonObject { ["bundleId"] = new JsonObject { ["data"] = Ref("bundleIds", bundle) } };
    await ApiAsync(HttpMethod.Post, "/v1/bundleIdCapabilities", body);
    Console.WriteLine($"Turned on {capability} for {identifier}.");
}

/// <summary>Registers the physical iPhones and iPads paired with this Mac; returns every enabled iOS device's id.</summary>
async Task<List<string>> EnsureDevicesAsync()
{
    var json = Path.Combine(Path.GetTempPath(), $"rc-devices-{Environment.ProcessId}.json");
    await RunAsync("xcrun", "devicectl", "list", "devices", "--json-output", json);
    var paired = JsonNode.Parse(await File.ReadAllTextAsync(json))!["result"]!["devices"]!.AsArray()
        .Select(d => (
            Udid: (string?)d!["hardwareProperties"]?["udid"],
            Name: (string?)d["deviceProperties"]?["name"] ?? "iPhone",
            Platform: (string?)d["hardwareProperties"]?["platform"],
            Reality: (string?)d["hardwareProperties"]?["reality"]))
        .Where(d => d.Udid is not null && d.Platform == "iOS" && d.Reality == "physical")
        .ToList();
    File.Delete(json);

    var registered = (await ApiAsync(HttpMethod.Get, "/v1/devices?filter[platform]=IOS&limit=200"))["data"]!.AsArray()
        .Select(d => (Id: (string)d!["id"]!, Udid: (string?)d["attributes"]!["udid"], Status: (string?)d["attributes"]!["status"]))
        .ToList();

    foreach (var device in paired)
    {
        if (registered.Any(r => string.Equals(r.Udid, device.Udid, StringComparison.OrdinalIgnoreCase)))
        {
            Console.WriteLine($"{device.Name} is registered.");
            continue;
        }
        var created = await ApiAsync(HttpMethod.Post, "/v1/devices", Data("devices", new JsonObject
        {
            ["name"] = device.Name,
            ["udid"] = device.Udid,
            ["platform"] = "IOS",
        }));
        registered.Add(((string)created["data"]!["id"]!, device.Udid, "ENABLED"));
        Console.WriteLine($"Registered {device.Name}.");
    }
    if (paired.Count == 0) Console.WriteLine("No iPhone or iPad is paired with this Mac: plug one in and run this again to add it.");
    return registered.Where(r => r.Status == "ENABLED").Select(r => r.Id).ToList();
}

async Task CheckAppRecordAsync()
{
    var apps = await ApiAsync(HttpMethod.Get, $"/v1/apps?filter[bundleId]={BundleId}");
    Console.WriteLine(apps["data"]!.AsArray().Count > 0
        ? "The App Store Connect app record exists."
        : $"No App Store Connect app record yet: create it (Apps → + → New App, bundle id {BundleId}) before uploading to TestFlight.");
}

// ── Certificates and the keychain ───────────────────────────────────────────────────────────────

async Task<(string Id, string Identity)> EnsureCertificateAsync(string type, string keychainPassword)
{
    var dir = Path.Combine(state, type.ToLowerInvariant());
    Directory.CreateDirectory(dir);
    var idFile = Path.Combine(dir, "id");
    var keyFile = Path.Combine(dir, "key.pem");
    var certFile = Path.Combine(dir, "cert.pem");

    X509Certificate2? cert = null;
    string? id = null;
    if (File.Exists(idFile) && File.Exists(keyFile) && File.Exists(certFile))
    {
        id = File.ReadAllText(idFile).Trim();
        try
        {
            await ApiAsync(HttpMethod.Get, $"/v1/certificates/{id}");
            cert = X509Certificate2.CreateFromPem(File.ReadAllText(certFile));
            if (cert.NotAfter < DateTime.Now.AddDays(7)) cert = null;
        }
        catch (ApiException ex) when (ex.Status == 404)
        {
            cert = null;
        }
    }

    if (cert is null)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest($"CN={AppName}, O={teamId}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var created = await ApiAsync(HttpMethod.Post, "/v1/certificates", Data("certificates", new JsonObject
        {
            ["certificateType"] = type,
            ["csrContent"] = request.CreateSigningRequestPem(),
        }));
        id = (string)created["data"]!["id"]!;
        cert = X509CertificateLoader.LoadCertificate(Convert.FromBase64String((string)created["data"]!["attributes"]!["certificateContent"]!));
        WritePrivate(keyFile, rsa.ExportPkcs8PrivateKeyPem());
        WritePrivate(certFile, cert.ExportCertificatePem());
        WritePrivate(idFile, id);
        Console.WriteLine($"Created the certificate {cert.GetNameInfo(X509NameType.SimpleName, false)}.");
    }

    return (id!, await InstallIdentityAsync(dir, cert, keychainPassword));
}

/// <summary>Puts a certificate with its key (key.pem in <paramref name="dir"/>) in the signing keychain, if it isn't there yet.</summary>
async Task<string> InstallIdentityAsync(string dir, X509Certificate2 cert, string keychainPassword)
{
    var keyFile = Path.Combine(dir, "key.pem");
    var certFile = Path.Combine(dir, "cert.pem");
    var identity = cert.GetNameInfo(X509NameType.SimpleName, false);
    var installed = await RunAsync("security", "find-identity", "-v", "-p", "codesigning", keychain);
    if (!installed.Contains(cert.Thumbprint, StringComparison.OrdinalIgnoreCase))
    {
        await ImportIssuerAsync(cert);
        var p12 = Path.Combine(dir, "identity.p12");
        var p12Password = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        try
        {
            // LibreSSL writes the older PKCS#12 encryption, which `security import` reads on every macOS.
            await RunAsync("openssl", "pkcs12", "-export", "-inkey", keyFile, "-in", certFile, "-out", p12, "-passout", $"pass:{p12Password}");
            await RunAsync("security", "import", p12, "-k", keychain, "-P", p12Password, "-T", "/usr/bin/codesign", "-T", "/usr/bin/security");
        }
        finally
        {
            File.Delete(p12);
        }
        // Lets codesign use the key without a prompt (there's no one to click Allow over ssh).
        await RunAsync("security", "set-key-partition-list", "-S", "apple-tool:,apple:,codesign:", "-s", "-k", keychainPassword, keychain);
        Console.WriteLine($"Installed {identity} in the signing keychain.");
    }
    else
    {
        Console.WriteLine($"{identity} is installed.");
    }
    return identity;
}

/// <summary>Sets one variable in signing.env, keeping the others.</summary>
void SetEnvLine(string name, string value)
{
    var file = Path.Combine(state, "signing.env");
    var lines = File.Exists(file) ? File.ReadAllLines(file).Where(l => !l.StartsWith(name + "=", StringComparison.Ordinal)).ToList() : [];
    lines.Add($"{name}='{value.Replace("'", "'\\''")}'");
    WritePrivate(file, string.Join('\n', lines) + "\n");
}

/// <summary>codesign needs the intermediate certificate that issued ours (Apple's WWDR); fetch it from the address in the certificate.</summary>
async Task ImportIssuerAsync(X509Certificate2 cert)
{
    var raw = cert.Extensions.FirstOrDefault(e => e.Oid?.Value == "1.3.6.1.5.5.7.1.1");
    var url = raw is null ? null : new X509AuthorityInformationAccessExtension(raw.RawData).EnumerateCAIssuersUris().FirstOrDefault();
    if (url is null) return;
    var file = Path.Combine(state, "issuer.cer");
    await File.WriteAllBytesAsync(file, await http.GetByteArrayAsync(url));
    try
    {
        await RunAsync("security", "import", file, "-k", keychain);
    }
    catch (InvalidOperationException ex) when (ex.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase))
    {
    }
    finally
    {
        File.Delete(file);
    }
}

string EnsureKeychain()
{
    string password;
    if (!File.Exists(keychain))
    {
        password = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        WritePrivate(keychainPasswordFile, password);
        RunAsync("security", "create-keychain", "-p", password, keychain).GetAwaiter().GetResult();
        Console.WriteLine("Created the signing keychain.");
    }
    else
    {
        password = File.ReadAllText(keychainPasswordFile).Trim();
    }
    // Unlocked now (a locked one can't be changed over ssh), no auto-lock, and in the search list so codesign finds the intermediate certificate.
    RunAsync("security", "unlock-keychain", "-p", password, keychain).GetAwaiter().GetResult();
    RunAsync("security", "set-keychain-settings", keychain).GetAwaiter().GetResult();
    var list = RunAsync("security", "list-keychains", "-d", "user").GetAwaiter().GetResult()
        .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(k => k.Trim('"'))
        .ToList();
    if (!list.Contains(keychain))
        RunAsync("security", ["list-keychains", "-d", "user", "-s", .. list, keychain]).GetAwaiter().GetResult();
    return password;
}

// ── Profiles ────────────────────────────────────────────────────────────────────────────────────

/// <summary>Replaces the profile so it always has the current certificate and devices, and installs it; returns where.</summary>
async Task<(string Name, string Path)> EnsureProfileAsync(string name, string type, string bundle, string certificateId, List<string> deviceIds, string key)
{
    var existing = await ApiAsync(HttpMethod.Get, $"/v1/profiles?filter[name]={Uri.EscapeDataString(name)}&limit=200");
    foreach (var item in existing["data"]!.AsArray())
        if ((string?)item!["attributes"]!["name"] == name)
            await ApiAsync(HttpMethod.Delete, $"/v1/profiles/{(string)item["id"]!}");

    var relationships = new JsonObject
    {
        ["bundleId"] = new JsonObject { ["data"] = Ref("bundleIds", bundle) },
        ["certificates"] = new JsonObject { ["data"] = new JsonArray(Ref("certificates", certificateId)) },
    };
    if (deviceIds.Count > 0)
        relationships["devices"] = new JsonObject { ["data"] = new JsonArray(deviceIds.Select(d => (JsonNode)Ref("devices", d)).ToArray()) };

    var body = Data("profiles", new JsonObject { ["name"] = name, ["profileType"] = type });
    body["data"]!["relationships"] = relationships;
    var created = (await ApiAsync(HttpMethod.Post, "/v1/profiles", body))["data"]!["attributes"]!;
    var uuid = (string)created["uuid"]!;
    var content = Convert.FromBase64String((string)created["profileContent"]!);

    var lastFile = Path.Combine(state, key + ".profile");
    var last = File.Exists(lastFile) ? File.ReadAllText(lastFile).Trim() : null;
    foreach (var dir in profileDirs)
    {
        Directory.CreateDirectory(dir);
        if (last is not null) File.Delete(Path.Combine(dir, last + ".mobileprovision"));
        await File.WriteAllBytesAsync(Path.Combine(dir, uuid + ".mobileprovision"), content);
    }
    File.WriteAllText(lastFile, uuid);
    Console.WriteLine($"Installed the profile \"{name}\".");
    return (name, Path.Combine(profileDirs[0], uuid + ".mobileprovision"));
}

// ── App Store Connect API ───────────────────────────────────────────────────────────────────────

async Task<JsonNode> ApiAsync(HttpMethod method, string path, JsonNode? body = null)
{
    using var request = new HttpRequestMessage(method, path);
    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token());
    if (body is not null) request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
    using var response = await http.SendAsync(request);
    var text = await response.Content.ReadAsStringAsync();
    if (!response.IsSuccessStatusCode)
    {
        var errors = string.Join("; ", (JsonNode.Parse(text)?["errors"]?.AsArray() ?? [])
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

static JsonObject Data(string type, JsonObject attributes) =>
    new() { ["data"] = new JsonObject { ["type"] = type, ["attributes"] = attributes } };

static JsonObject Ref(string type, string id) => new() { ["type"] = type, ["id"] = id };

// ── Helpers ─────────────────────────────────────────────────────────────────────────────────────

static string Env(string name) =>
    Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : Fail($"{name} isn't set (see ~/.appstoreconnect/rostercontrol.env).");

static void WritePrivate(string path, string content)
{
    File.WriteAllText(path, content);
    File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
}

static async Task<string> RunAsync(string file, params string[] args)
{
    var start = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true };
    foreach (var arg in args) start.ArgumentList.Add(arg);
    using var process = Process.Start(start)!;
    var output = process.StandardOutput.ReadToEndAsync();
    var error = process.StandardError.ReadToEndAsync();
    await process.WaitForExitAsync();
    if (process.ExitCode != 0)
        throw new InvalidOperationException($"{file} {args.FirstOrDefault()} failed: {(await error).Trim()} {(await output).Trim()}");
    return await output;
}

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
