using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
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
            return CloneGallery(cachedEntry.Gallery);
        }

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            _cache.TryRemove(normalizedId, out _);
            return RoomGalleryModel.Empty(normalizedId);
        }

        response.EnsureSuccessStatusCode();

        var dto = await response.Content.ReadFromJsonAsync<RoomGalleryApiDto>(cancellationToken: cancellationToken);
        var model = dto is null ? RoomGalleryModel.Empty(normalizedId) : MapDtoToModel(dto);

        var etag = response.Headers.ETag?.ToString();
        _cache[normalizedId] = new CachedGalleryEntry(model, etag);

        return CloneGallery(model);
    }

    public void InvalidateCache(string roomId)
    {
        if (!string.IsNullOrWhiteSpace(roomId))
        {
            _cache.TryRemove(roomId.Trim(), out _);
        }
    }

    private static RoomGalleryModel MapDtoToModel(RoomGalleryApiDto dto)
    {
        var photos = (dto.Photos ?? [])
            .Where(p => !string.IsNullOrWhiteSpace(p.Url))
            .OrderBy(p => p.DisplayOrder)
            .ThenBy(p => p.UploadedAtUtc)
            .Select(p => new RoomPhotoModel
            {
                Id = p.Id,
                RoomId = string.IsNullOrWhiteSpace(p.RoomId) ? dto.RoomId : p.RoomId,
                Url = p.Url.Trim(),
                ThumbnailUrl = string.IsNullOrWhiteSpace(p.ThumbnailUrl) ? p.Url.Trim() : p.ThumbnailUrl.Trim(),
                Is360 = p.Is360,
                IsCover = p.IsCover,
                DisplayOrder = p.DisplayOrder,
                Width = p.Width,
                Height = p.Height,
                Caption = string.IsNullOrWhiteSpace(p.Caption) ? null : p.Caption.Trim(),
                UploadedAtUtc = p.UploadedAtUtc
            })
            .ToList();

        return new RoomGalleryModel
        {
            RoomId = dto.RoomId,
            TotalCount = photos.Count,
            HasPhotos = photos.Count > 0,
            Has360Photos = photos.Any(p => p.Is360),
            Photos = photos
        };
    }

    private static RoomGalleryModel CloneGallery(RoomGalleryModel source)
    {
        var clonedPhotos = source.Photos.Select(p => new RoomPhotoModel
        {
            Id = p.Id,
            RoomId = p.RoomId,
            Url = p.Url,
            ThumbnailUrl = p.ThumbnailUrl,
            Is360 = p.Is360,
            IsCover = p.IsCover,
            DisplayOrder = p.DisplayOrder,
            Width = p.Width,
            Height = p.Height,
            Caption = p.Caption,
            UploadedAtUtc = p.UploadedAtUtc
        }).ToList();

        return new RoomGalleryModel
        {
            RoomId = source.RoomId,
            TotalCount = clonedPhotos.Count,
            HasPhotos = clonedPhotos.Count > 0,
            Has360Photos = clonedPhotos.Any(p => p.Is360),
            Photos = clonedPhotos
        };
    }

    private sealed record CachedGalleryEntry(RoomGalleryModel Gallery, string? ETag);
}
