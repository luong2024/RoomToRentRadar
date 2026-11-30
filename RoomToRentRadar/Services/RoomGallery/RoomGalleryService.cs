using System.Net;
using System.Net.Http.Json;
using RoomToRentRadar.Models.RoomGallery;

namespace RoomToRentRadar.Services.RoomGallery;

/// <summary>
/// Fetches room gallery metadata from GET api/v1/rooms/{roomId}/gallery and caches responses
/// by ETag using HTTP If-None-Match / 304 Not Modified (AC3), with race-safe cache versioning.
/// </summary>
public sealed class RoomGalleryService : IRoomGalleryService
{
    private readonly HttpClient _httpClient;
    private readonly object _cacheLock = new();
    private readonly Dictionary<string, CachedGalleryEntry> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _invalidationVersions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _latestCompletedSequences = new(StringComparer.OrdinalIgnoreCase);
    private long _nextRequestSequence;

    public RoomGalleryService(HttpClient httpClient)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    }

    public async Task<RoomGalleryModel> GetGalleryAsync(
        string roomId,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return RoomGalleryModel.Empty(string.Empty);
        }

        var normalizedId = roomId.Trim();
        var endpoint = $"api/v1/rooms/{Uri.EscapeDataString(normalizedId)}/gallery";

        CachedGalleryEntry? sentSnapshot = null;
        long startInvalidationVersion;
        long requestSequence;

        lock (_cacheLock)
        {
            requestSequence = ++_nextRequestSequence;
            _invalidationVersions.TryGetValue(normalizedId, out startInvalidationVersion);

            if (!forceRefresh &&
                _cache.TryGetValue(normalizedId, out var existing) &&
                !string.IsNullOrWhiteSpace(existing.ETag))
            {
                sentSnapshot = existing;
            }
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
        if (sentSnapshot is not null)
        {
            request.Headers.TryAddWithoutValidation("If-None-Match", sentSnapshot.ETag);
        }

        using var response = await _httpClient.SendAsync(request, cancellationToken);

        if (response.StatusCode == HttpStatusCode.NotModified)
        {
            if (forceRefresh)
            {
                throw new HttpRequestException(
                    "Unexpected HTTP 304 Not Modified response for unconditional room gallery request.",
                    inner: null,
                    statusCode: HttpStatusCode.NotModified);
            }

            bool stillValid;
            lock (_cacheLock)
            {
                _invalidationVersions.TryGetValue(normalizedId, out var currentInvalidationVersion);
                stillValid = currentInvalidationVersion == startInvalidationVersion;
            }

            if (stillValid && sentSnapshot is not null)
            {
                return RoomGalleryMapper.Clone(sentSnapshot.Gallery);
            }

            // Cache was invalidated while the conditional request was in flight; re-fetch unconditionally at most once.
            return await GetGalleryAsync(normalizedId, forceRefresh: true, cancellationToken);
        }

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            lock (_cacheLock)
            {
                _latestCompletedSequences.TryGetValue(normalizedId, out var latestSequence);
                if (requestSequence >= latestSequence)
                {
                    _latestCompletedSequences[normalizedId] = requestSequence;
                    _cache.Remove(normalizedId);
                }
            }

            return RoomGalleryModel.Empty(normalizedId);
        }

        response.EnsureSuccessStatusCode();

        var dto = await response.Content.ReadFromJsonAsync<RoomGalleryApiDto>(cancellationToken: cancellationToken);
        var model = dto is null ? RoomGalleryModel.Empty(normalizedId) : RoomGalleryMapper.ToModel(dto);
        var etag = response.Headers.ETag?.ToString();

        lock (_cacheLock)
        {
            _invalidationVersions.TryGetValue(normalizedId, out var currentInvalidationVersion);
            _latestCompletedSequences.TryGetValue(normalizedId, out var latestSequence);
            var wasInvalidated = currentInvalidationVersion != startInvalidationVersion;
            var isStale = requestSequence < latestSequence;

            if (!wasInvalidated && !isStale)
            {
                _latestCompletedSequences[normalizedId] = requestSequence;
                _cache[normalizedId] = new CachedGalleryEntry(model, etag);
            }
        }

        return RoomGalleryMapper.Clone(model);
    }

    public void InvalidateCache(string roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return;
        }

        var normalizedId = roomId.Trim();
        lock (_cacheLock)
        {
            _cache.Remove(normalizedId);
            _invalidationVersions[normalizedId] = _invalidationVersions.TryGetValue(normalizedId, out var version)
                ? version + 1
                : 1;
        }
    }

    private sealed record CachedGalleryEntry(RoomGalleryModel Gallery, string? ETag);
}
