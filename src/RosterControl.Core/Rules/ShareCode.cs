using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RosterControl.Core.Rules;

/// <summary>
/// Share codes: a roster or a whole backup handed to another device with a short code (shown as <c>K7QM-4XPA</c>, or as
/// a QR code) instead of a file. The code is 8 characters from an alphabet without look-alikes (no 0, 1, I, L or O),
/// about 40 bits. The data is compressed and encrypted here with a key derived from the code, and the server only
/// gets a hash of the code as the share's id, so it never holds anything it can read. The server keeps a share
/// 30 minutes and deletes it when it's claimed (single use), and limits guesses per IP.
/// </summary>
public static class ShareCode
{
    public const string Alphabet = "23456789ABCDEFGHJKMNPQRSTUVWXYZ";
    public const int Length = 8;
    public const string UrlScheme = "rostercontrol";

    /// <summary>A share's content kinds.</summary>
    public const string RosterKind = "roster";
    public const string BackupKind = "backup";
    /// <summary>Joins this device to another's sync (Core/Sync/SyncSpace): the content is the sync secret.</summary>
    public const string SyncKind = "sync";

    private static readonly byte[] Magic = "RCS1"u8.ToArray();

    /// <summary>A new random code (8 characters, no separator).</summary>
    public static string Generate()
    {
        Span<char> code = stackalloc char[Length];
        for (var i = 0; i < Length; i++) code[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        return new string(code);
    }

    /// <summary>The code as shown: two groups of four (<c>K7QM-4XPA</c>).</summary>
    public static string Format(string code) => code.Length == Length ? $"{code[..4]}-{code[4..]}" : code;

    /// <summary>The link a QR code holds; scanning it opens the app on the code.</summary>
    public static string Link(string code) => $"{UrlScheme}://share/{code}";

    /// <summary>
    /// A code as typed or scanned: any case, with or without the dash and spaces, or as the QR code's link. Null when
    /// it isn't a code (wrong length, or a character codes don't use).
    /// </summary>
    public static string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var text = input.Trim();
        var prefix = UrlScheme + "://share/";
        if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) text = text[prefix.Length..];
        var chars = text.Where(c => !char.IsWhiteSpace(c) && c is not '-' and not '/').Select(char.ToUpperInvariant).ToArray();
        if (chars.Length != Length || chars.Any(c => !Alphabet.Contains(c))) return null;
        return new string(chars);
    }

    /// <summary>The share's id on the server: a hash of the code (the code itself is never sent).</summary>
    public static string Id(string code) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("roster-control-share-id:" + code)));

    /// <summary>Compresses and encrypts <paramref name="content"/> (JSON) for the code: base64 to upload.</summary>
    public static string Seal(string code, string kind, string content, string? appVersion)
    {
        var plain = new MemoryStream();
        using (var gzip = new GZipStream(plain, CompressionLevel.SmallestSize, leaveOpen: true))
            JsonSerializer.Serialize(gzip, new Envelope(kind, appVersion, content));
        var (encKey, macKey) = Keys(code);
        using var aes = Aes.Create();
        aes.Key = encKey;
        aes.GenerateIV();
        var cipher = aes.EncryptCbc(plain.ToArray(), aes.IV);
        var sealedBytes = new byte[Magic.Length + aes.IV.Length + cipher.Length + 32];
        Magic.CopyTo(sealedBytes, 0);
        aes.IV.CopyTo(sealedBytes, Magic.Length);
        cipher.CopyTo(sealedBytes, Magic.Length + aes.IV.Length);
        HMACSHA256.HashData(macKey, sealedBytes.AsSpan(0, sealedBytes.Length - 32)).CopyTo(sealedBytes.AsSpan(sealedBytes.Length - 32));
        return Convert.ToBase64String(sealedBytes);
    }

    /// <summary>Decrypts what <see cref="Seal"/> made. Throws <see cref="InvalidDataException"/> if it was changed or isn't one.</summary>
    public static (string Kind, string Content, string? AppVersion) Open(string code, string data)
    {
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(data);
        }
        catch (FormatException ex)
        {
            throw new InvalidDataException("The share couldn't be read.", ex);
        }
        if (bytes.Length < Magic.Length + 16 + 16 + 32 || !bytes.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            throw new InvalidDataException("The share couldn't be read.");
        var (encKey, macKey) = Keys(code);
        var mac = HMACSHA256.HashData(macKey, bytes.AsSpan(0, bytes.Length - 32));
        if (!CryptographicOperations.FixedTimeEquals(mac, bytes.AsSpan(bytes.Length - 32)))
            throw new InvalidDataException("The share couldn't be read (it was changed, or isn't for this code).");
        using var aes = Aes.Create();
        aes.Key = encKey;
        var iv = bytes.AsSpan(Magic.Length, 16);
        var plain = aes.DecryptCbc(bytes.AsSpan(Magic.Length + 16, bytes.Length - Magic.Length - 16 - 32), iv);
        try
        {
            using var gzip = new GZipStream(new MemoryStream(plain), CompressionMode.Decompress);
            var envelope = JsonSerializer.Deserialize<Envelope>(gzip) ?? throw new InvalidDataException("The share is empty.");
            return (envelope.Kind, envelope.Content, envelope.AppVersion);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            throw new InvalidDataException("The share couldn't be read.", ex);
        }
    }

    private static (byte[] Enc, byte[] Mac) Keys(string code) =>
        (SHA256.HashData(Encoding.UTF8.GetBytes("roster-control-share-key:" + code)),
         SHA256.HashData(Encoding.UTF8.GetBytes("roster-control-share-mac:" + code)));

    private sealed record Envelope(string Kind, string? AppVersion, string Content);
}
