using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Application.Ports.Outbound;

public interface IRoomRepository : IRoomReader
{
    Task<Room> CreateAsync(Room room, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Room creation is not supported by this repository implementation.");

    /// <summary>Updates a room, preserving its stored location when no replacement is supplied.</summary>
    Task UpdateAsync(Room room, GeoLocation? locationUpdate = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Room updates are not supported by this repository implementation.");

    Task<IReadOnlyList<Room>> GetSimilarRoomsAsync(string roomId, decimal price, double area, CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<Room> Items, int TotalCount)> SearchAsync(SearchRoomsQuery query, CancellationToken ct = default);

    Task<bool> AssignLandlordAsync(string roomId, Guid landlordId, CancellationToken cancellationToken = default) =>
        Task.FromResult(false);
}
