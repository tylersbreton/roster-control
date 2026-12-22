using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace RosterControl.Core.Sync;

/// <summary>
/// The devices that sync together share one secret, made on the first device and handed to the others with a share
/// code (kind <see cref="Rules.ShareCode.SyncKind"/>). Everything comes from it: the space's id on the server, the
/// token that lets a device read and write it (the server keeps only its hash), and the keys that encrypt the data, so
/// the server holds data it can't read. No account: whoever has the secret is one of the devices.
/// </summary>
public sealed class SyncSpace
{
    private static readonly byte[] Magic = "RCS1"u8.ToArray();

    public SyncSpace(string secret)
    {
        if (!IsSecret(secret)) throw new ArgumentException("Not a sync secret.", nameof(secret));
        Secret = secret;
        Id = Hash("space", secret)[..32];
        Token = Hash("token", secret);
    }

    /// <summary>256 random bits, URL-safe base64 (43 characters).</summary>
    public string Secret { get; }

    /// <summary>The space's id on the server (32 hex characters).</summary>
    public string Id { get; }

    /// <summary>Sent with every request (64 hex characters); the server stores only its SHA-256.</summary>
    public string Token { get; }

    public static SyncSpace New() =>
        new(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_'));

    public static bool IsSecret(string? s) => s is { Length: 43 } && s.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>Compresses and encrypts a state (encrypt-then-MAC, AES-CBC + HMAC-SHA256, as share codes): base64 to upload.</summary>
    public string Seal(SyncState state)
    {
        var plain = new MemoryStream();
        using (var gzip = new GZipStream(plain, CompressionLevel.SmallestSize, leaveOpen: true))
            gzip.Write(Encoding.UTF8.GetBytes(state.ToJson()));
        using var aes = Aes.Create();
        aes.Key = Key("data");
        aes.GenerateIV();
        var cipher = aes.EncryptCbc(plain.ToArray(), aes.IV);
        var bytes = new byte[Magic.Length + aes.IV.Length + cipher.Length + 32];
        Magic.CopyTo(bytes, 0);
        aes.IV.CopyTo(bytes, Magic.Length);
        cipher.CopyTo(bytes, Magic.Length + aes.IV.Length);
        HMACSHA256.HashData(Key("mac"), bytes.AsSpan(0, bytes.Length - 32)).CopyTo(bytes.AsSpan(bytes.Length - 32));
        return Convert.ToBase64String(bytes);
    }

    /// <summary>Opens what <see cref="Seal"/> made. Throws <see cref="InvalidDataException"/> if it was changed or isn't this space's.</summary>
    public SyncState Open(string data)
    {
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(data);
        }
        catch (FormatException ex)
        {
            throw new InvalidDataException("The synced data couldn't be read.", ex);
        }
        if (bytes.Length < Magic.Length + 16 + 16 + 32 || !bytes.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            throw new InvalidDataException("The synced data couldn't be read.");
        var mac = HMACSHA256.HashData(Key("mac"), bytes.AsSpan(0, bytes.Length - 32));
        if (!CryptographicOperations.FixedTimeEquals(mac, bytes.AsSpan(bytes.Length - 32)))
            throw new InvalidDataException("The synced data couldn't be read (it was changed, or isn't for this device's sync).");
        using var aes = Aes.Create();
        aes.Key = Key("data");
        var plain = aes.DecryptCbc(bytes.AsSpan(Magic.Length + 16, bytes.Length - Magic.Length - 16 - 32), bytes.AsSpan(Magic.Length, 16));
        try
        {
            using var gzip = new GZipStream(new MemoryStream(plain), CompressionMode.Decompress);
            using var reader = new StreamReader(gzip, Encoding.UTF8);
            return SyncState.FromJson(reader.ReadToEnd());
        }
        catch (System.Text.Json.JsonException ex)
        {
            throw new InvalidDataException("The synced data couldn't be read.", ex);
        }
    }

    private byte[] Key(string purpose) => SHA256.HashData(Encoding.UTF8.GetBytes($"roster-control-sync-{purpose}:{Secret}"));

    private static string Hash(string purpose, string secret) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"roster-control-sync-{purpose}:{secret}")));
}
