using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using RoomToRentRadar.Models.RoomGallery;

namespace RoomToRentRadar.Services.RoomGallery;

/// <summary>
/// Fetches room gallery metadata from GET api/v1/rooms/{roomId}/gallery and caches responses
/// by ETag using HTTP If-None-Match / 304 Not Modified (AC3).
/// </summary>
public sealed class RoomGalleryService : IRoomGalleryService
{
    private readonly HttpClient _httpClient;
    private readonly ConcurrentDictionary<string, CachedGalleryEntry> _cache = new(StringComparer.OrdinalIgnoreCase);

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

        using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);

        if (!forceRefresh &&
            _cache.TryGetValue(normalizedId, out var cached) &&
            !string.IsNullOrWhiteSpace(cached.ETag))
        {
            request.Headers.TryAddWithoutValidation("If-None-Match", cached.ETag);
        }

        using var response = await _httpClient.SendAsync(request, cancellationToken);

        if (response.StatusCode == HttpStatusCode.NotModified &&
            _cache.TryGetValue(normalizedId, out var cachedEntry))
        {
            return RoomGalleryMapper.Clone(cachedEntry.Gallery);
        }

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            _cache.TryRemove(normalizedId, out _);
            return RoomGalleryModel.Empty(normalizedId);
        }

        response.EnsureSuccessStatusCode();

        var dto = await response.Content.ReadFromJsonAsync<RoomGalleryApiDto>(cancellationToken: cancellationToken);
        var model = dto is null ? RoomGalleryModel.Empty(normalizedId) : RoomGalleryMapper.ToModel(dto);

        var etag = response.Headers.ETag?.ToString();
        _cache[normalizedId] = new CachedGalleryEntry(model, etag);

        return RoomGalleryMapper.Clone(model);
    }

    public void InvalidateCache(string roomId)
    {
        if (!string.IsNullOrWhiteSpace(roomId))
        {
            _cache.TryRemove(roomId.Trim(), out _);
        }
    }

    private sealed record CachedGalleryEntry(RoomGalleryModel Gallery, string? ETag);
}
