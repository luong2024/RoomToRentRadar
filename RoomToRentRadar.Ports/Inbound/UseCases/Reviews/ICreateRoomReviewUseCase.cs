using RoomToRentRadar.Ports.Contracts.Requests.Reviews;
using RoomToRentRadar.Ports.Contracts.Responses.Reviews;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Reviews;

/// <summary>
/// Submits a student's rating and optional review for a room (US16 AC1, AC4).
/// </summary>
public interface ICreateRoomReviewUseCase
{
    Task<RoomReviewDto> ExecuteAsync(
        string roomId,
        string studentId,
        CreateRoomReviewRequest request,
        CancellationToken ct = default);
}
