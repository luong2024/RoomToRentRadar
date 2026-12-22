using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.Validators;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Application.UseCases.Moderation;

public sealed class RemoveReportedListingUseCase : IRemoveReportedListingUseCase
{
    private readonly IRoomModerationRepository _moderationRepository;
    private readonly IRoomModerationProjectionSynchronizer _projectionSynchronizer;
    private readonly IRoomListingCacheInvalidator _cacheInvalidator;
    private readonly IListingReportRepository _reportRepository;
    private readonly TimeProvider _timeProvider;

    public RemoveReportedListingUseCase(
        IRoomModerationRepository moderationRepository,
        IRoomModerationProjectionSynchronizer projectionSynchronizer,
        IRoomListingCacheInvalidator cacheInvalidator,
        IListingReportRepository reportRepository,
        TimeProvider? timeProvider = null)
    {
        _moderationRepository = moderationRepository ?? throw new ArgumentNullException(nameof(moderationRepository));
        _projectionSynchronizer = projectionSynchronizer ?? throw new ArgumentNullException(nameof(projectionSynchronizer));
        _cacheInvalidator = cacheInvalidator ?? throw new ArgumentNullException(nameof(cacheInvalidator));
        _reportRepository = reportRepository ?? throw new ArgumentNullException(nameof(reportRepository));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<RemoveReportedListingResultDto> ExecuteAsync(
        RemoveReportedListingCommand command,
        CancellationToken cancellationToken = default)
    {
        var (roomId, adminId, trimmedReason) = RoomModerationValidator.ValidateRemoveCommand(command);

        var room = await _moderationRepository.GetByIdForModerationAsync(roomId, cancellationToken)
            ?? throw new NotFoundException($"Room '{roomId}' was not found.");

        var removedAtUtc = _timeProvider.GetUtcNow();
        // Validate and apply room removal invariants in memory before claiming the source report.
        room.RemoveByAdmin(adminId, trimmedReason, removedAtUtc);

        var claimedSourceReportCount = 0;
        ListingReport? claimedSourceReport = null;
        ReportStatus previousReportStatus = default;
        Guid? previousReviewedByUserId = null;
        DateTimeOffset? previousReviewedAtUtc = null;
        string? previousResolutionNote = null;

        if (!string.IsNullOrWhiteSpace(command.ReportId))
        {
            var trimmedReportId = command.ReportId.Trim();
            var sourceReport = await _reportRepository.GetByIdAsync(trimmedReportId, roomId, cancellationToken)
                ?? throw new NotFoundException($"Listing report '{trimmedReportId}' was not found for room '{roomId}'.");

            if (!string.IsNullOrWhiteSpace(command.ExpectedReportETag) &&
                !string.Equals(sourceReport.ETag, command.ExpectedReportETag.Trim(), StringComparison.Ordinal))
            {
                throw new ConcurrencyConflictException(
                    $"Listing report '{trimmedReportId}' was modified concurrently. Please refresh and retry.");
            }

            if (sourceReport.Status is not (ReportStatus.Pending or ReportStatus.InReview))
            {
                throw new ConcurrencyConflictException(
                    $"Listing report '{trimmedReportId}' is already '{sourceReport.Status}' and can no longer be used to remove this listing. Please refresh and retry.");
            }

            previousReportStatus = sourceReport.Status;
            previousReviewedByUserId = sourceReport.ReviewedByUserId;
            previousReviewedAtUtc = sourceReport.ReviewedAtUtc;
            previousResolutionNote = sourceReport.ResolutionNote;

            // Atomically claim and resolve the source report using its persistence ETag BEFORE saving
            // room removal. If another admin concurrently dismisses/resolves this report, UpdateAsync
            // fails with ConcurrencyConflictException (409) and the listing is never removed.
            sourceReport.ApplyReviewDecision(
                ReportStatus.Resolved,
                adminId,
                RemovedListingReportCloser.BuildResolutionNote(trimmedReason),
                removedAtUtc);
            await _reportRepository.UpdateAsync(sourceReport, cancellationToken);
            claimedSourceReport = sourceReport;
            claimedSourceReportCount = 1;
        }

        try
        {
            room = await SaveRoomRemovalWithRetryAsync(
                room,
                roomId,
                adminId,
                trimmedReason,
                removedAtUtc,
                cancellationToken);
        }
        catch
        {
            if (claimedSourceReport is not null)
            {
                await CompensateClaimedReportAsync(
                    claimedSourceReport,
                    previousReportStatus,
                    previousReviewedByUserId,
                    previousReviewedAtUtc,
                    previousResolutionNote);
            }

            throw;
        }

        // Complete projection hiding and campus cache invalidation even if the caller disconnects.
        // PendingSyncId stays durably set until both steps succeed so reconciliation can recover transient failures.
        var affectedCampuses = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(room.CampusId))
        {
            affectedCampuses.Add(room.CampusId.Trim());
        }

        var hiddenCampuses = await _projectionSynchronizer.HideRemovedAsync(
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

        // Close all open (Pending / InReview) reports for the removed listing with short retries
        // using CancellationToken.None so caller disconnect cannot strand open reports.
        var additionalResolvedReportsCount = await RemovedListingReportCloser.CloseOpenReportsAsync(
            _reportRepository,
            room.Id,
            adminId,
            trimmedReason,
            removedAtUtc,
            cancellationToken: CancellationToken.None);

        try
        {
            await _projectionSynchronizer.MarkReportsReconciledAsync(room.Id, CancellationToken.None);
        }
        catch
        {
            // Best-effort marker only; background reconciliation is idempotent if this patch fails.
        }

        return RoomModerationMapper.ToRemovedResultDto(room, claimedSourceReportCount + additionalResolvedReportsCount);
    }

    private async Task<Room> SaveRoomRemovalWithRetryAsync(
        Room initialRoom,
        string roomId,
        Guid adminId,
        string trimmedReason,
        DateTimeOffset removedAtUtc,
        CancellationToken cancellationToken)
    {
        const int maxRoomSaveAttempts = 3;
        var currentRoom = initialRoom;

        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await _moderationRepository.SaveModerationAsync(currentRoom, cancellationToken);
                return currentRoom;
            }
            catch (ConcurrencyConflictException) when (attempt < maxRoomSaveAttempts && !cancellationToken.IsCancellationRequested)
            {
                var reloaded = await _moderationRepository.GetByIdForModerationAsync(roomId, cancellationToken)
                    ?? throw new NotFoundException($"Room '{roomId}' was not found.");
                reloaded.RemoveByAdmin(adminId, trimmedReason, removedAtUtc);
                currentRoom = reloaded;
            }
        }
    }

    private async Task CompensateClaimedReportAsync(
        ListingReport claimedReport,
        ReportStatus previousStatus,
        Guid? previousReviewedByUserId,
        DateTimeOffset? previousReviewedAtUtc,
        string? previousResolutionNote)
    {
        // Use CancellationToken.None so caller disconnect/cancellation cannot leave the source report
        // permanently closed when the room removal itself did not commit.
        const int maxCompensationAttempts = 3;
        var current = claimedReport;

        for (var attempt = 1; attempt <= maxCompensationAttempts; attempt++)
        {
            try
            {
                if (current.Status == ReportStatus.Resolved)
                {
                    current.CompensateFailedRemovalClaim(
                        previousStatus,
                        previousReviewedByUserId,
                        previousReviewedAtUtc,
                        previousResolutionNote,
                        _timeProvider.GetUtcNow());
                }

                await _reportRepository.UpdateAsync(current, CancellationToken.None);
                return;
            }
            catch (ConcurrencyConflictException) when (attempt < maxCompensationAttempts)
            {
                var reloaded = await _reportRepository.GetByIdAsync(current.Id, current.RoomId, CancellationToken.None);
                if (reloaded is null || reloaded.Status != ReportStatus.Resolved)
                {
                    return;
                }

                current = reloaded;
            }
            catch when (attempt < maxCompensationAttempts)
            {
                // Retry transient compensation write failure.
            }
            catch
            {
                // Preserve the original room-removal failure if compensation cannot complete after retries.
                return;
            }
        }
    }
}
