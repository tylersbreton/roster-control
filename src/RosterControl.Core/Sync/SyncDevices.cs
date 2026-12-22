using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RosterControl.Core.Sync;

/// <summary>
/// A device in a sync, as the others see it: one item per device in the synced data ("device:&lt;id&gt;"), encrypted with
/// everything else. Its public key lets another device hand it a new secret when a device is removed.
/// </summary>
/// <param name="Name">Shown in Settings; the device kind until someone renames it.</param>
/// <param name="Kind">"Windows PC", "Mac", "iPhone", "iPad", "Android phone" or "Android tablet".</param>
/// <param name="Key">The device's public key (P-256, SubjectPublicKeyInfo, base64).</param>
/// <param name="Joined">When it joined (Unix ms); null for a device that synced before devices were listed.</param>
/// <param name="Seen">When it last synced (Unix ms, updated at most every 20 hours).</param>
public sealed record SyncDeviceInfo(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("joined")] long? Joined,
    [property: JsonPropertyName("seen")] long Seen)
{
    public const string Prefix = "device:";
    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.Never };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static SyncDeviceInfo? FromJson(string? json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try
        {
            var d = JsonSerializer.Deserialize<SyncDeviceInfo>(json, Json);
            return d is { Name: not null, Kind: not null, Key: not null } ? d : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>A device in the list Settings shows.</summary>
public sealed record SyncDevice(string Id, string Name, string Kind, DateTimeOffset? LastSeen, DateTimeOffset? Joined, bool IsThis);

/// <summary>
/// The note a device leaves in the old space after removing another: the new secret, encrypted for each device that
/// stays ("sync:moved" in a sealed state). The removed device can open the note but finds no key for itself.
/// </summary>
public sealed record SyncMoved([property: JsonPropertyName("keys")] Dictionary<string, string> Keys, [property: JsonPropertyName("at")] long At)
{
    public const string Key = "sync:moved";

    public string ToJson() => JsonSerializer.Serialize(this);

    public static SyncMoved? FromJson(string? json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<SyncMoved>(json) is { Keys: not null } m ? m : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>Each device's key pair (P-256 ECDH), and handing a secret to one device through its public key.</summary>
public static class SyncDeviceKeys
{
    private static readonly byte[] Magic = "RCK1"u8.ToArray();

    /// <summary>A new key pair: the private key (PKCS#8) and the public key (SubjectPublicKeyInfo), base64.</summary>
    public static (string Private, string Public) New()
    {
        using var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        return (Convert.ToBase64String(ecdh.ExportPkcs8PrivateKey()), Convert.ToBase64String(ecdh.ExportSubjectPublicKeyInfo()));
    }

    /// <summary>The public key of a private key (base64 both).</summary>
    public static string PublicOf(string privateKey)
    {
        using var ecdh = ECDiffieHellman.Create();
        ecdh.ImportPkcs8PrivateKey(Convert.FromBase64String(privateKey), out _);
        return Convert.ToBase64String(ecdh.ExportSubjectPublicKeyInfo());
    }

    /// <summary>Encrypts <paramref name="secret"/> so only the holder of <paramref name="publicKey"/>'s private key can read it.</summary>
    public static string Wrap(string secret, string publicKey)
    {
        using var peer = ECDiffieHellman.Create();
        peer.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
        using var ephemeral = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var shared = ephemeral.DeriveKeyFromHash(peer.PublicKey, HashAlgorithmName.SHA256);
        var spki = ephemeral.ExportSubjectPublicKeyInfo();
        using var aes = Aes.Create();
        aes.Key = Derive(shared, "data");
        aes.GenerateIV();
        var cipher = aes.EncryptCbc(Encoding.UTF8.GetBytes(secret), aes.IV);
        var bytes = new byte[Magic.Length + 2 + spki.Length + 16 + cipher.Length + 32];
        var at = 0;
        Magic.CopyTo(bytes, at); at += Magic.Length;
        bytes[at++] = (byte)(spki.Length >> 8);
        bytes[at++] = (byte)spki.Length;
        spki.CopyTo(bytes, at); at += spki.Length;
        aes.IV.CopyTo(bytes, at); at += 16;
        cipher.CopyTo(bytes, at); at += cipher.Length;
        HMACSHA256.HashData(Derive(shared, "mac"), bytes.AsSpan(0, at)).CopyTo(bytes.AsSpan(at));
        return Convert.ToBase64String(bytes);
    }

    /// <summary>Reads what <see cref="Wrap"/> made for this device; null when it isn't for this key or was changed.</summary>
    public static string? Unwrap(string wrapped, string privateKey)
    {
        try
        {
            var bytes = Convert.FromBase64String(wrapped);
            if (bytes.Length < Magic.Length + 2 + 16 + 16 + 32 || !bytes.AsSpan(0, Magic.Length).SequenceEqual(Magic)) return null;
            var at = Magic.Length;
            var spkiLength = (bytes[at] << 8) | bytes[at + 1];
            at += 2;
            if (bytes.Length < at + spkiLength + 16 + 16 + 32) return null;
            using var me = ECDiffieHellman.Create();
            me.ImportPkcs8PrivateKey(Convert.FromBase64String(privateKey), out _);
            using var ephemeral = ECDiffieHellman.Create();
            ephemeral.ImportSubjectPublicKeyInfo(bytes.AsSpan(at, spkiLength), out _);
            at += spkiLength;
            var shared = me.DeriveKeyFromHash(ephemeral.PublicKey, HashAlgorithmName.SHA256);
            var mac = HMACSHA256.HashData(Derive(shared, "mac"), bytes.AsSpan(0, bytes.Length - 32));
            if (!CryptographicOperations.FixedTimeEquals(mac, bytes.AsSpan(bytes.Length - 32))) return null;
            using var aes = Aes.Create();
            aes.Key = Derive(shared, "data");
            var plain = aes.DecryptCbc(bytes.AsSpan(at + 16, bytes.Length - at - 16 - 32), bytes.AsSpan(at, 16));
            var secret = Encoding.UTF8.GetString(plain);
            return SyncSpace.IsSecret(secret) ? secret : null;
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            return null;
        }
    }

    private static byte[] Derive(byte[] shared, string purpose) =>
        HMACSHA256.HashData(shared, Encoding.UTF8.GetBytes("roster-control-sync-wrap-" + purpose));
}
