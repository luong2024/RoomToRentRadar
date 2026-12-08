using RoomToRentRadar.Application.UseCases.Rooms;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reviews;
using RoomToRentRadar.Ports.Contracts.Responses.Reviews;
using RoomToRentRadar.Ports.Inbound.UseCases.Reviews;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Reviews;

/// <summary>
/// Submits a student's rating and optional review for a room (US16 AC1, AC4).
/// </summary>
public sealed class CreateRoomReviewUseCase : ICreateRoomReviewUseCase
{
    private readonly IRoomRepository _roomRepository;
    private readonly IRoomReviewRepository _reviewRepository;
    private readonly IUserRepository _userRepository;
    private readonly ICurrentUserContextPort _currentUserContext;
    private readonly IClock _clock;

    public CreateRoomReviewUseCase(
        IRoomRepository roomRepository,
        IRoomReviewRepository reviewRepository,
        IUserRepository userRepository,
        ICurrentUserContextPort currentUserContext,
        IClock clock)
    {
        _roomRepository = roomRepository ?? throw new ArgumentNullException(nameof(roomRepository));
        _reviewRepository = reviewRepository ?? throw new ArgumentNullException(nameof(reviewRepository));
        _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));
        _currentUserContext = currentUserContext ?? throw new ArgumentNullException(nameof(currentUserContext));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<RoomReviewDto> ExecuteAsync(
        string roomId,
        string studentId,
        CreateRoomReviewRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(studentId);

        if (string.IsNullOrWhiteSpace(roomId))
        {
            throw new EntityNotFoundException(ProblemCodes.RoomNotFound, "Room ID is required.");
        }

        var normalizedRoomId = roomId.Trim();
        var normalizedStudentId = studentId.Trim();

        var room = await _roomRepository.GetByIdAsync(normalizedRoomId, ct).ConfigureAwait(false);
        if (room is null)
        {
            throw new EntityNotFoundException(ProblemCodes.RoomNotFound, $"Room '{normalizedRoomId}' was not found.");
        }

        RoomQueryHelper.EnsureViewable(room, normalizedRoomId, _currentUserContext);

        // AC4: Landlords cannot rate their own rooms.
        if (string.Equals(room.LandlordId, normalizedStudentId, StringComparison.Ordinal))
        {
            throw new ForbiddenRoleException("Landlords cannot rate their own rooms.");
        }

        // AC4: Duplicate reviews from the same student on the same room are rejected (409).
        var existing = await _reviewRepository
            .GetByRoomAndStudentAsync(room.Id, normalizedStudentId, ct)
            .ConfigureAwait(false);
        if (existing is not null)
        {
            throw new ConcurrencyConflictException(
                $"Student '{normalizedStudentId}' has already reviewed room '{room.Id}'.");
        }

        var user = await _userRepository.GetByIdAsync(normalizedStudentId, ct).ConfigureAwait(false);
        var studentName = user?.FullName ?? "Student";

        var review = RoomReview.Create(
            id: Guid.NewGuid().ToString("N"),
            roomId: room.Id,
            studentId: normalizedStudentId,
            rating: request.Rating,
            comment: request.Comment,
            utcNow: _clock.UtcNow);

        await _reviewRepository.AddAsync(review, ct).ConfigureAwait(false);

        return RoomReviewMapper.ToDto(review, studentName, review.Version);
    }
}
