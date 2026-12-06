using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.Validators;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.UseCases.Moderation;

public sealed class ApproveRoomListingUseCase : IApproveRoomListingUseCase
{
    private readonly IRoomModerationRepository _moderationRepository;
    private readonly IRoomModerationProjectionSynchronizer _projectionSynchronizer;
    private readonly IRoomListingCacheInvalidator _cacheInvalidator;
    private readonly TimeProvider _timeProvider;

    public ApproveRoomListingUseCase(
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
        ApproveRoomModerationCommand command,
        CancellationToken cancellationToken = default)
    {
        var (roomId, moderatorId) = RoomModerationValidator.ValidateApproveCommand(command);

        var room = await _moderationRepository.GetByIdForModerationAsync(roomId, cancellationToken)
            ?? throw new NotFoundException($"Room '{roomId}' was not found.");

        // Validate projection eligibility BEFORE persisting Approved so an unpublishable room
        // (e.g., missing campusId or coordinates) cannot become Approved without a public projection.
        if (room.IsPendingModeration)
        {
            var eligibilityErrors = RoomListing.GetPublishEligibilityErrors(room);
            if (eligibilityErrors.Count > 0)
            {
                throw new RequestValidationException(eligibilityErrors);
            }
        }

        var moderatedAt = _timeProvider.GetUtcNow();
        room.Approve(moderatorId, moderatedAt);

        await _moderationRepository.SaveModerationAsync(room, cancellationToken);

        // Complete projection synchronization and cache invalidation even if the caller disconnects.
        // If either step fails transiently, PendingSyncId remains durably stored for background reconciliation.
        var affectedCampuses = await _projectionSynchronizer.PublishApprovedAsync(
            room,
            room.PendingSyncId,
            CancellationToken.None);

        foreach (var campusId in affectedCampuses.Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.Ordinal))
        {
            await _cacheInvalidator.InvalidateCampusAsync(campusId.Trim(), CancellationToken.None);
        }

        await _projectionSynchronizer.CompleteSyncAsync(
            room.Id,
            room.PendingSyncId,
            isPublication: true,
            CancellationToken.None);

        return RoomModerationMapper.ToDecisionDto(room);
    }
}
