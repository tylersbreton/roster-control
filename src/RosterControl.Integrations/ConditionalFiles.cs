using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RosterControl.Integrations;

/// <summary>
/// Downloads with a folder of earlier copies: each request carries the copy's ETag, so a file that hasn't changed comes
/// back as "304 Not Modified" without its content. Used by the next-patch job, whose folder is kept between runs (most
/// of the ~700 game files stay the same from one test build to the next).
/// </summary>
public sealed class ConditionalFiles(HttpClient http, string? folder, Action<string>? log = null)
{
    private int _downloaded, _unchanged;

    /// <summary>Downloaded in full / answered "not modified", so far.</summary>
    public (int Downloaded, int Unchanged) Counts => (_downloaded, _unchanged);

    /// <summary>The JSON at <paramref name="url"/>; null when it isn't there (404). Retries other failures twice.</summary>
    public async Task<JsonDocument?> GetJsonAsync(Uri url, CancellationToken ct)
    {
        var bytes = await GetAsync(url, ct).ConfigureAwait(false);
        return bytes is null ? null : JsonDocument.Parse(bytes);
    }

    public async Task<byte[]?> GetAsync(Uri url, CancellationToken ct)
    {
        var file = folder is null ? null : Path.Combine(folder, Name(url));
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                string? etag = null;
                if (file is not null && File.Exists(file) && File.Exists(file + ".etag"))
                {
                    etag = await File.ReadAllTextAsync(file + ".etag", ct).ConfigureAwait(false);
                    if (EntityTagHeaderValue.TryParse(etag, out var tag)) request.Headers.IfNoneMatch.Add(tag);
                }
                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.NotModified && file is not null)
                {
                    Interlocked.Increment(ref _unchanged);
                    return await File.ReadAllBytesAsync(file, ct).ConfigureAwait(false);
                }
                if (response.StatusCode == HttpStatusCode.NotFound) return null;
                response.EnsureSuccessStatusCode();
                var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                Interlocked.Increment(ref _downloaded);
                if (file is not null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    await File.WriteAllBytesAsync(file, bytes, ct).ConfigureAwait(false);
                    if (response.Headers.ETag is { } fresh) await File.WriteAllTextAsync(file + ".etag", fresh.ToString(), ct).ConfigureAwait(false);
                    else File.Delete(file + ".etag");
                }
                return bytes;
            }
            catch (Exception ex) when (attempt < 3 && ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                log?.Invoke($"{url}: {ex.Message}; trying again.");
                await Task.Delay(TimeSpan.FromSeconds(2 * attempt), ct).ConfigureAwait(false);
            }
        }
    }

    /// <summary>A file name for a URL: readable end, plus a hash so different URLs never share one.</summary>
    internal static string Name(Uri url)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url.AbsoluteUri)))[..16].ToLowerInvariant();
        var tail = new string(url.AbsolutePath.Split('/').LastOrDefault("file").Where(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_').ToArray());
        return $"{hash}-{(tail.Length > 60 ? tail[^60..] : tail)}";
    }
}
