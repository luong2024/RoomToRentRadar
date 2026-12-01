#if DEBUG
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadar.Services.Media.Core;

/// <summary>
/// Debug-only seam so the UiCatalog harness can open the gallery without a running API (T03.2).
/// Compiled out of Release builds together with its only implementation.
/// </summary>
public interface IDebugGalleryRoomSource
{
    Task<RoomDetailDto?> TryGetRoomAsync(string roomId, CancellationToken cancellationToken = default);
}
#endif
