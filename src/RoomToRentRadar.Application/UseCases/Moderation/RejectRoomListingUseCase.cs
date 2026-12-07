using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.Validators;

namespace RoomToRentRadar.Application.UseCases.Moderation;

public sealed class RejectRoomListingUseCase : IRejectRoomListingUseCase
{
    private readonly IRoomModerationRepository _moderationRepository;
    private readonly IRoomModerationProjectionSynchronizer _projectionSynchronizer;
    private readonly IRoomListingCacheInvalidator _cacheInvalidator;
    private readonly TimeProvider _timeProvider;

    public RejectRoomListingUseCase(
        IRoomModerationRepository moderationRepository,
        IRoomModerationProjectionSynchronizer projectionSynchronizer,
        IRoomListingCacheInvalidator cacheInvalidator,
        TimeProvider? timeProvider = null)
    {
        _moderationRepository = moderationRepository ?? throw new ArgumentNullException(nameof(moderationRepository));
        _projectionSynchronizer = projectionSynchronizer ?? throw new ArgumentNullException(nameof(projectionSynchronizer));
        _cacheInvalidator = cacheInvalidator ?? throw new ArgumentNullException(nameof(cacheInvalidator));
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

        // Complete visibility hiding and cache invalidation even if the caller disconnects.
        // If either step fails transiently, PendingSyncId remains durably stored for background reconciliation.
        var affectedCampuses = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(room.CampusId))
        {
            affectedCampuses.Add(room.CampusId.Trim());
        }

        var hiddenCampuses = await _projectionSynchronizer.HideRejectedAsync(
            room,
            room.PendingSyncId,
            CancellationToken.None);

        foreach (var campusId in hiddenCampuses)
        {
            if (!string.IsNullOrWhiteSpace(campusId))
            {
                affectedCampuses.Add(campusId.Trim());
            }
        }

        foreach (var campusId in affectedCampuses)
        {
            await _cacheInvalidator.InvalidateCampusAsync(campusId, CancellationToken.None);
        }

        await _projectionSynchronizer.CompleteSyncAsync(
            room.Id,
            room.PendingSyncId,
            isPublication: false,
            CancellationToken.None);

        return RoomModerationMapper.ToDecisionDto(room);
    }
}
