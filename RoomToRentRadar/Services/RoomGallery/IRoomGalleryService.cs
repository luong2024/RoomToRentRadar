using RoomToRentRadar.Models.RoomGallery;

namespace RoomToRentRadar.Services.RoomGallery;

/// <summary>
/// Retrieves room photo galleries with ETag/304 conditional caching support (US03 / T03.2).
/// </summary>
public interface IRoomGalleryService
{
    Task<RoomGalleryModel> GetGalleryAsync(
        string roomId,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default);

    void InvalidateCache(string roomId);
}
