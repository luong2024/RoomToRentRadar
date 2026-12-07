using RoomToRentRadar.Application.UseCases.Landlord;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reviews;
using RoomToRentRadar.Ports.Contracts.Responses.Reviews;
using RoomToRentRadar.Ports.Inbound.UseCases.Reviews;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Reviews;

/// <summary>
/// Updates a student's own room review with optimistic concurrency check (US16 AC1, ADR-012).
/// </summary>
public sealed class UpdateRoomReviewUseCase : IUpdateRoomReviewUseCase
{
    private readonly IRoomReviewRepository _reviewRepository;
    private readonly IUserRepository _userRepository;
    private readonly IClock _clock;

    public UpdateRoomReviewUseCase(
        IRoomReviewRepository reviewRepository,
        IUserRepository userRepository,
        IClock clock)
    {
        _reviewRepository = reviewRepository ?? throw new ArgumentNullException(nameof(reviewRepository));
        _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<RoomReviewDto> ExecuteAsync(
        string roomId,
        string reviewId,
        string studentId,
        string? ifMatch,
        UpdateRoomReviewRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(studentId);

        if (string.IsNullOrWhiteSpace(roomId) || string.IsNullOrWhiteSpace(reviewId))
        {
            throw new EntityNotFoundException(ProblemCodes.NotFound, "Room review was not found.");
        }

        var expectedVersion = IfMatchParser.ParseRequiredVersion(ifMatch);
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

        if (review.Version != expectedVersion)
        {
            throw new EtagMismatchException("The If-Match header does not match the current review version.");
        }

        review.Update(request.Rating, request.Comment, _clock.UtcNow);
        await _reviewRepository.UpdateAsync(review, ct).ConfigureAwait(false);

        var user = await _userRepository.GetByIdAsync(normalizedStudentId, ct).ConfigureAwait(false);
        var studentName = user?.FullName ?? "Student";

        return RoomReviewMapper.ToDto(review, studentName, review.Version + 1);
    }
}
