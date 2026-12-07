namespace RoomToRentRadar.Application.Ports.Outbound;

using RoomToRentRadar.Domain.Entities;

/// <summary>
/// Read-only port for retrieving listings owned by a specific landlord.
/// </summary>
public interface ILandlordRoomReader
{
    Task<IReadOnlyList<Room>> GetByLandlordIdAsync(Guid landlordId, CancellationToken cancellationToken = default);
}
