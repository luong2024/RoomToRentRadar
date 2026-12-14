using RoomToRentRadar.Ports.Contracts.Requests.Reviews;
using RoomToRentRadar.Ports.Contracts.Responses.Reviews;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Reviews;

/// <summary>
/// Updates a student's own room review with optimistic concurrency check (US16 AC1, ADR-012).
/// </summary>
public interface IUpdateRoomReviewUseCase
{
    Task<RoomReviewDto> ExecuteAsync(
        string roomId,
        string reviewId,
        string studentId,
        string? ifMatch,
        UpdateRoomReviewRequest request,
        CancellationToken ct = default);
}
