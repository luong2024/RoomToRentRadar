using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Inbound.UseCases.Chat;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Chat;

/// <summary>
/// Gets or creates the unique conversation for <c>(Room, Student)</c>
/// (US14 AC1, UC-17, BR-CHT-01, <c>operationId: startConversation</c>).
/// </summary>
public sealed class StartConversationUseCase : IStartConversationUseCase
{
    private readonly IRoomRepository _roomRepository;
    private readonly IUserRepository _userRepository;
    private readonly IConversationRepository _conversationRepository;
    private readonly IPhotoStoragePort _photoStorage;
    private readonly IClock _clock;

    public StartConversationUseCase(
        IRoomRepository roomRepository,
        IUserRepository userRepository,
        IConversationRepository conversationRepository,
        IPhotoStoragePort photoStorage,
        IClock clock)
    {
        _roomRepository = roomRepository ?? throw new ArgumentNullException(nameof(roomRepository));
        _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));
        _conversationRepository = conversationRepository ?? throw new ArgumentNullException(nameof(conversationRepository));
        _photoStorage = photoStorage ?? throw new ArgumentNullException(nameof(photoStorage));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<StartConversationResult> ExecuteAsync(string studentId, string roomId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(studentId);

        var normalizedStudentId = studentId.Trim();
        var user = await _userRepository.GetByIdAsync(normalizedStudentId, ct).ConfigureAwait(false)
            ?? throw new UserNotFoundException(normalizedStudentId);

        // BR-CHT-01: only a Student can initiate a conversation (even though StudentPolicy allows Admin on other endpoints).
        if (user.Role != UserRole.Student)
        {
            throw new ForbiddenRoleException("Only students can start a conversation with a landlord.");
        }

        if (string.IsNullOrWhiteSpace(roomId))
        {
            throw new EntityNotFoundException(ProblemCodes.RoomNotFound, "Room ID is required.");
        }

        var normalizedRoomId = roomId.Trim();
        var room = await _roomRepository.GetByIdAsync(normalizedRoomId, ct).ConfigureAwait(false);
        if (room is null || room.Status is ListingStatus.PendingReview or ListingStatus.Rejected or ListingStatus.Suspended)
        {
            throw new EntityNotFoundException(ProblemCodes.RoomNotFound, $"Room with ID '{normalizedRoomId}' was not found.");
        }

        if (room.Status != ListingStatus.Available)
        {
            throw new InvalidStateTransitionException(
                "Room is no longer available.",
                ProblemCodes.ListingNotAvailable);
        }

        var now = _clock.UtcNow;
        var candidate = Conversation.Create(room.Id, user.Id, room.LandlordId, now);
        var startResult = await _conversationRepository.GetOrCreateAsync(candidate, ct).ConfigureAwait(false);

        var summary = await _conversationRepository
            .GetSummaryForParticipantAsync(startResult.Conversation.Id, user.Id, ct)
            .ConfigureAwait(false)
            ?? throw new InvalidOperationException("Started conversation could not be loaded.");

        return new StartConversationResult(
            ChatMapper.ToDto(summary, _photoStorage, now),
            startResult.Created);
    }
}
