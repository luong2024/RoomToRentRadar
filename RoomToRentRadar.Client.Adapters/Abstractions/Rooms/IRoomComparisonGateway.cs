using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadar.Client.Adapters.Abstractions.Rooms;

/// <summary>Room comparison operation (ISP slice of <see cref="IRoomGateway"/>).</summary>
public interface IRoomComparisonGateway
{
    Task<ComparisonDto> CompareRoomsAsync(IReadOnlyList<string> roomIds, string? campusId = null, CancellationToken ct = default);
}
