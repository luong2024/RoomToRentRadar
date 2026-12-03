using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadar.Client.Adapters.Abstractions;

/// <summary>Result of a conditional room-detail GET request carrying <c>If-None-Match</c>.</summary>
public sealed record ConditionalRoomDetailResult(RoomDetailDto? Detail, string? ETag, bool NotModified);

/// <summary>Executes conditional HTTP GET for room detail before ApiResponseReader throws on 304.</summary>
public interface IConditionalRoomDetailSource
{
    Task<ConditionalRoomDetailResult> GetRoomDetailConditionalAsync(
        string roomId,
        string? campusId = null,
        string? ifNoneMatch = null,
        CancellationToken ct = default);
}
