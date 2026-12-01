namespace RoomToRentRadar.Client.Adapters.Abstractions;

/// <summary>Location and media type of a cached photo file (US03 AC3, ADR-008).</summary>
public sealed record PhotoCacheResult(string CacheKey, string FilePath, string ContentType);

/// <summary>
/// Downloads a photo once and keeps it on disk so the gallery can re-open it offline (US03 AC3).
/// </summary>
public interface IPhotoContentCache
{
    Task<PhotoCacheResult> GetAsync(string url, CancellationToken cancellationToken = default);

    /// <summary>Deletes the cached copy of <paramref name="url"/> so the next call downloads it again.</summary>
    void Invalidate(string url);
}
