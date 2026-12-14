using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Inbound.UseCases.Reviews;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Reviews;

/// <summary>
/// Deletes a student's own room review (US16 AC1, anti-IDOR).
/// </summary>
public sealed class DeleteRoomReviewUseCase : IDeleteRoomReviewUseCase
{
    private readonly IRoomReviewRepository _reviewRepository;

    public DeleteRoomReviewUseCase(IRoomReviewRepository reviewRepository)
    {
        _reviewRepository = reviewRepository ?? throw new ArgumentNullException(nameof(reviewRepository));
    }

    public async Task ExecuteAsync(
        string roomId,
        string reviewId,
        string studentId,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(studentId);

        if (string.IsNullOrWhiteSpace(roomId) || string.IsNullOrWhiteSpace(reviewId))
        {
            throw new EntityNotFoundException(ProblemCodes.NotFound, "Room review was not found.");
        }

        var normalizedRoomId = roomId.Trim();
        var normalizedReviewId = reviewId.Trim();
        var normalizedStudentId = studentId.Trim();

        var review = await _reviewRepository.GetByIdAsync(normalizedReviewId, ct).ConfigureAwait(false);
        if (review is null ||
            !string.Equals(review.RoomId, normalizedRoomId, StringComparison.Ordinal) ||
            !string.Equals(review.StudentId, normalizedStudentId, StringComparison.Ordinal))
        {
            throw new EntityNotFoundException(ProblemCodes.NotFound, "Room review was not found.");
        }

        await _reviewRepository.DeleteAsync(review.Id, normalizedStudentId, ct).ConfigureAwait(false);
    }
}
