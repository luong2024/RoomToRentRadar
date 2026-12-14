namespace RoomToRentRadar.Ports.Inbound.UseCases.Reviews;

/// <summary>
/// Deletes a student's own room review (US16 AC1).
/// </summary>
public interface IDeleteRoomReviewUseCase
{
    Task ExecuteAsync(
        string roomId,
        string reviewId,
        string studentId,
        CancellationToken ct = default);
}
