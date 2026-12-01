using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using RoomToRentRadar.Client.Adapters.Abstractions;

namespace RoomToRentRadar.Client.Adapters.Caching;

/// <summary>
/// Disk-backed photo cache for the gallery and the 360° viewer (US03 AC3, ADR-008).
/// The file name is the lowercase SHA-256 of the URL, so repeated visits never download twice.
/// Writes are capped by <c>maxCacheBytes</c>: the oldest files are pruned first.
/// </summary>
public sealed class DiskPhotoContentCache : IPhotoContentCache
{
    private const string FallbackExtension = ".img";
    private const string FallbackContentType = "application/octet-stream";
    private const long DefaultMaxCacheBytes = 100L * 1024 * 1024;

    private static readonly Dictionary<string, string> ContentTypesByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".png"] = "image/png",
        [".bmp"] = "image/bmp",
        [".webp"] = "image/webp"
    };

    private static readonly Dictionary<string, string> ExtensionsByContentType = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image/jpeg"] = ".jpg",
        ["image/png"] = ".png",
        ["image/bmp"] = ".bmp",
        ["image/webp"] = ".webp"
    };

    private readonly HttpClient _httpClient;
    private readonly string _cacheDirectory;
    private readonly bool _allowLocalFiles;
    private readonly long _maxCacheBytes;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _downloadGates = new(StringComparer.Ordinal);

    public DiskPhotoContentCache(
        HttpClient httpClient,
        string cacheDirectory,
        bool allowLocalFiles = false,
        long maxCacheBytes = DefaultMaxCacheBytes)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheDirectory);
        _cacheDirectory = cacheDirectory;
        _allowLocalFiles = allowLocalFiles;
        _maxCacheBytes = maxCacheBytes;
        Directory.CreateDirectory(_cacheDirectory);
    }

    public async Task<PhotoCacheResult> GetAsync(string url, CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            throw new ArgumentException("The photo URL must be an absolute URI.", nameof(url));
        }

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps && !uri.IsFile)
        {
            throw new ArgumentException($"Unsupported photo URL scheme '{uri.Scheme}'.", nameof(url));
        }

        var cacheKey = ToCacheKey(url);

        // Local files are served in place only for the Debug gallery harness; server DTOs must not read arbitrary files.
        if (uri.IsFile)
        {
            if (!_allowLocalFiles)
            {
                throw new ArgumentException("Local file photo URLs are not allowed in this build.", nameof(url));
            }

            var localPath = uri.LocalPath;
            if (!File.Exists(localPath) || new FileInfo(localPath).Length == 0)
            {
                throw new FileNotFoundException("The local photo file does not exist or is empty.", localPath);
            }

            return new PhotoCacheResult(cacheKey, localPath, ContentTypeFromPath(localPath));
        }

        var cachedPath = TryFindCachedFile(cacheKey);
        if (cachedPath != null)
        {
            return new PhotoCacheResult(cacheKey, cachedPath, ContentTypeFromPath(cachedPath));
        }

        // One download per key; concurrent callers wait and then reuse the file written by the first.
        var gate = _downloadGates.GetOrAdd(cacheKey, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            cachedPath = TryFindCachedFile(cacheKey);
            if (cachedPath != null)
            {
                return new PhotoCacheResult(cacheKey, cachedPath, ContentTypeFromPath(cachedPath));
            }

            using var response = await _httpClient.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();

            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            if (bytes.Length == 0)
            {
                throw new InvalidDataException($"The photo response for '{url}' was empty.");
            }

            // Captive portals and proxies answer 200 with HTML; never cache bytes the viewer cannot decode.
            if (!IsSupportedImage(bytes))
            {
                throw new InvalidDataException($"The photo response for '{url}' is not a supported image.");
            }

            var extension = ExtensionFromPath(uri.AbsolutePath) ?? ExtensionFromContentType(response.Content.Headers.ContentType?.MediaType);
            var contentType = response.Content.Headers.ContentType?.MediaType ?? ContentTypeFromExtension(extension);
            var finalPath = Path.Combine(_cacheDirectory, cacheKey + extension);
            var tempPath = finalPath + "." + Guid.NewGuid().ToString("N") + ".tmp";

            try
            {
                await File.WriteAllBytesAsync(tempPath, bytes, cancellationToken);
                File.Move(tempPath, finalPath, overwrite: true);
            }
            catch
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }

                throw;
            }

            PruneCache(finalPath, bytes.Length);

            return new PhotoCacheResult(cacheKey, finalPath, contentType);
        }
        finally
        {
            gate.Release();
        }
    }

    public void Invalidate(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        var cachedPath = TryFindCachedFile(ToCacheKey(url));
        if (cachedPath == null)
        {
            return;
        }

        try
        {
            File.Delete(cachedPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort: a locked cache file must not break the caller's fallback path.
        }
    }

    private string? TryFindCachedFile(string cacheKey)
    {
        foreach (var extension in ContentTypesByExtension.Keys.Append(FallbackExtension))
        {
            var path = Path.Combine(_cacheDirectory, cacheKey + extension);
            if (File.Exists(path) && new FileInfo(path).Length > 0)
            {
                return path;
            }
        }

        return null;
    }

    /// <summary>Deletes the oldest cached files (never the one just written) until the size budget holds.</summary>
    private void PruneCache(string newestPath, long newestBytes)
    {
        try
        {
            var candidates = new DirectoryInfo(_cacheDirectory)
                .GetFiles("*", SearchOption.TopDirectoryOnly)
                .Where(file =>
                    !file.Name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(file.FullName, newestPath, StringComparison.OrdinalIgnoreCase))
                .OrderBy(file => file.LastWriteTimeUtc)
                .ToList();

            long totalBytes = newestBytes + candidates.Sum(file => file.Length);
            foreach (var file in candidates)
            {
                if (totalBytes <= _maxCacheBytes)
                {
                    break;
                }

                try
                {
                    file.Delete();
                    totalBytes -= file.Length;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Keep the file counted; the next download prunes again.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Pruning is best effort and must never fail the download that triggered it.
        }
    }

    private static string ToCacheKey(string url)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(url));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static bool IsSupportedImage(ReadOnlySpan<byte> bytes) =>
        IsJpeg(bytes) || IsPng(bytes) || IsBmp(bytes) || IsWebP(bytes);

    private static bool IsJpeg(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;

    private static bool IsPng(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 8 &&
        bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47 &&
        bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A;

    private static bool IsBmp(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 2 && bytes[0] == 0x42 && bytes[1] == 0x4D;

    private static bool IsWebP(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 12 &&
        bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46 &&
        bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50;

    private static string? ExtensionFromPath(string path)
    {
        var extension = Path.GetExtension(path);
        return ContentTypesByExtension.ContainsKey(extension) ? extension : null;
    }

    private static string ExtensionFromContentType(string? mediaType) =>
        mediaType != null && ExtensionsByContentType.TryGetValue(mediaType, out var extension)
            ? extension
            : FallbackExtension;

    private static string ContentTypeFromPath(string path) =>
        ContentTypesByExtension.TryGetValue(Path.GetExtension(path), out var contentType)
            ? contentType
            : FallbackContentType;

    private static string ContentTypeFromExtension(string extension) =>
        ContentTypesByExtension.TryGetValue(extension, out var contentType)
            ? contentType
            : FallbackContentType;
}
