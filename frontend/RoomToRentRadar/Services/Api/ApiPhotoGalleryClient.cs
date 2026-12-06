using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace RoomToRentRadar.Services.Api
{
    /// <summary>
    /// US04 / T04.2: reads a room's photo gallery from PhotoGalleryController (T04.1), GET /api/rooms/{roomId}/photos.
    /// - AC1: all 2D photos in display order (the API allows up to 20; seed rooms have 8).
    /// - AC2: the 360° photo is returned separately (<see cref="GalleryPhoto.IsPanorama"/>) for the Pannellum viewer.
    /// - AC3: the last gallery of each room is kept in memory, so reopening the screen is instant and still works
    ///   offline; the image files themselves are cached by the platform image loader (the API marks them immutable).
    /// - AC4: <see cref="RoomGalleryResult.HasPhotos"/> = false → the page shows a placeholder.
    /// Uploading is a landlord feature (not part of T04.2), so this client is read-only.
    /// Uses the shared HttpClient registered in AuthFeatureModule (base address per platform + JWT).
    /// </summary>
    public sealed class ApiPhotoGalleryClient
    {
        private readonly HttpClient _http;
        private readonly ILogger<ApiPhotoGalleryClient> _logger;
        private readonly ConcurrentDictionary<int, RoomGalleryResult> _cache = new();

        public ApiPhotoGalleryClient(HttpClient http, ILogger<ApiPhotoGalleryClient> logger)
        {
            _http = http;
            _logger = logger;
        }

        /// <summary>Last gallery loaded for this room, or null. Lets the page draw immediately before refreshing.</summary>
        public RoomGalleryResult? GetCached(int roomId) => _cache.TryGetValue(roomId, out var cached) ? cached : null;

        /// <summary>
        /// Returns the gallery, or null when the room does not exist (404).
        /// Network or server failure: returns the cached gallery if there is one, otherwise throws
        /// <see cref="HttpRequestException"/> with a Vietnamese message for the UI.
        /// </summary>
        public async Task<RoomGalleryResult?> GetGalleryAsync(int roomId, CancellationToken cancellationToken = default)
        {
            if (roomId <= 0)
            {
                return null;
            }

            var path = string.Create(CultureInfo.InvariantCulture, $"api/rooms/{roomId}/photos");
            try
            {
                using var response = await _http.GetAsync(path, cancellationToken);
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    _cache.TryRemove(roomId, out _);
                    return null;
                }

                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("GET {Path} failed with {Status}.", path, (int)response.StatusCode);
                    return GetCached(roomId)
                           ?? throw new HttpRequestException("Không tải được ảnh phòng.", null, response.StatusCode);
                }

                var dto = await response.Content.ReadFromJsonAsync(PhotoGalleryJsonContext.Default.PhotoGalleryDto, cancellationToken)
                          ?? throw new JsonException("Empty gallery response.");

                var result = ToResult(dto);
                _cache[roomId] = result;
                return result;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException
                                       && !cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Could not load gallery of room {RoomId}.", roomId);
                return GetCached(roomId)
                       ?? throw (ex as HttpRequestException ?? new HttpRequestException("Không kết nối được máy chủ.", ex));
            }
        }

        private RoomGalleryResult ToResult(PhotoGalleryDto dto)
        {
            var photos = (dto.Photos ?? [])
                .Where(p => !string.IsNullOrWhiteSpace(p.Url))
                .OrderBy(p => p.SortOrder)
                .Select(ToPhoto)
                .ToList();

            var panorama = dto.Panorama is { Url.Length: > 0 } pano ? ToPhoto(pano) : null;
            return new RoomGalleryResult(dto.RoomId, photos, panorama, dto.HasPhotos, dto.MeetsMinimumPhotoCount);
        }

        /// <summary>
        /// Relative URLs from the API are made absolute against the API address; bundled image names
        /// (e.g. "dotnet_bot.png" in seed data) and absolute URLs are kept as they are.
        /// </summary>
        private GalleryPhoto ToPhoto(PhotoDto dto)
        {
            string url = dto.Url!;
            if (url.StartsWith('/') && _http.BaseAddress is { } baseAddress)
            {
                url = new Uri(baseAddress, url).ToString();
            }

            return new GalleryPhoto(dto.Key ?? url, url, dto.IsPanorama);
        }

        // ---------------------------------------------------------------- JSON (matches Api/Models/PhotoGalleryModels.cs)

        internal sealed record PhotoDto(string? Key, string? Url, bool IsPanorama, int SortOrder);

        internal sealed record PhotoGalleryDto(
            int RoomId, List<PhotoDto>? Photos, PhotoDto? Panorama, bool HasPhotos, bool MeetsMinimumPhotoCount, int MaxPhotos);
    }

    /// <summary>One photo for the UI. <paramref name="Source"/> is an http(s) URL or a bundled image name.</summary>
    public sealed record GalleryPhoto(string Key, string Source, bool IsPanorama)
    {
        public bool IsRemote => Source.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                                || Source.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Gallery of one room as the page needs it.</summary>
    /// <param name="HasPhotos">False → show the placeholder (AC4).</param>
    /// <param name="MeetsMinimumPhotoCount">True when the room has at least 8 photos (AC1).</param>
    public sealed record RoomGalleryResult(
        int RoomId, IReadOnlyList<GalleryPhoto> Photos, GalleryPhoto? Panorama, bool HasPhotos, bool MeetsMinimumPhotoCount);

    [JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
    [JsonSerializable(typeof(ApiPhotoGalleryClient.PhotoGalleryDto))]
    internal sealed partial class PhotoGalleryJsonContext : JsonSerializerContext
    {
    }
}
