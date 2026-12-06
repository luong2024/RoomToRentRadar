using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.Validators;

namespace RoomToRentRadar.Application.UseCases.Moderation;

public sealed class RejectRoomListingUseCase : IRejectRoomListingUseCase
{
    private readonly IRoomModerationRepository _moderationRepository;
    private readonly IRoomListingCacheInvalidator _cacheInvalidator;
    private readonly IRoomListingVisibilityWriter? _visibilityWriter;
    private readonly TimeProvider _timeProvider;

    public RejectRoomListingUseCase(
        IRoomModerationRepository moderationRepository,
        IRoomListingCacheInvalidator cacheInvalidator,
        IRoomListingVisibilityWriter? visibilityWriter = null,
        TimeProvider? timeProvider = null)
    {
        _moderationRepository = moderationRepository ?? throw new ArgumentNullException(nameof(moderationRepository));
        _cacheInvalidator = cacheInvalidator ?? throw new ArgumentNullException(nameof(cacheInvalidator));
        _visibilityWriter = visibilityWriter;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<RoomModerationDecisionDto> ExecuteAsync(
        RejectRoomModerationCommand command,
        CancellationToken cancellationToken = default)
    {
        var (roomId, moderatorId, trimmedReason) = RoomModerationValidator.ValidateRejectCommand(command);

        var room = await _moderationRepository.GetByIdForModerationAsync(roomId, cancellationToken)
            ?? throw new NotFoundException($"Room '{roomId}' was not found.");

        var moderatedAt = _timeProvider.GetUtcNow();
        room.Reject(moderatorId, trimmedReason, moderatedAt);

        await _moderationRepository.SaveModerationAsync(room, cancellationToken);

        var campusesToInvalidate = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(room.CampusId))
        {
            campusesToInvalidate.Add(room.CampusId.Trim());
        }

        if (_visibilityWriter is not null)
        {
            var hiddenCampuses = await _visibilityWriter.HideAsync(room.Id, cancellationToken);
            foreach (var campusId in hiddenCampuses)
            {
                if (!string.IsNullOrWhiteSpace(campusId))
                {
                    campusesToInvalidate.Add(campusId.Trim());
                }
            }
        }

        foreach (var campusId in campusesToInvalidate)
        {
            await _cacheInvalidator.InvalidateCampusAsync(campusId, cancellationToken);
        }

        return RoomModerationMapper.ToDecisionDto(room);
    }
}
