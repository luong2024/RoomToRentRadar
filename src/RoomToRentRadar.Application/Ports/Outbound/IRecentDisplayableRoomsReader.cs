using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.Ports.Outbound;

/// <summary>
/// Narrow outbound port (ISP) for querying recently published/verified displayable rooms
/// used by the background listing-alert dispatcher (US07 AC2).
/// </summary>
public interface IRecentDisplayableRoomsReader
{
    Task<IReadOnlyList<Room>> GetDisplayableUpdatedSinceAsync(
        DateTimeOffset sinceUtc,
        CancellationToken cancellationToken = default);
}
