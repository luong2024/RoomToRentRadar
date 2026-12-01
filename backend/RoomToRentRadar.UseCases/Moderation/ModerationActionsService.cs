using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Inbound;
using RoomToRentRadar.Ports.Models.Moderation;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Shared.Listings;
using RoomToRentRadar.Shared.Moderation;
using RoomToRentRadar.Shared.Reports;

namespace RoomToRentRadar.UseCases.Moderation;

/// <summary>
/// Claim, release and resolve act on the whole report group of a listing. Every
/// write runs in a short transaction with conditional updates (claim state and
/// listing <see cref="Listing.Version"/>); losing races get a conflict and roll back.
/// </summary>
public sealed class ModerationActionsService(
    IModerationActionRepository actionRepository,
    IUnitOfWork unitOfWork) : IModerationActionsUseCase
{
    public static readonly TimeSpan ClaimDuration = TimeSpan.FromMinutes(15);

    public Task<ModerationActionOutcome> ClaimAsync(
        Guid reportId,
        Guid actorId,
        CancellationToken cancellationToken)
        => ExecuteReportActionAsync(
            ct => actionRepository.FindActiveReportListingIdAsync(reportId, ct),
            async (listingId, now) =>
            {
                if (await actionRepository.HasActiveClaimByOtherAsync(
                        listingId, actorId, now, cancellationToken))
                {
                    return ReportActionStep.Failed(ModerationActionOutcome.ClaimConflict);
                }

                var expectedReports = await actionRepository.CountActiveReportsAsync(
                    listingId, cancellationToken);
                var updated = await actionRepository.ClaimActiveReportsAsync(
                    listingId,
                    actorId,
                    now,
                    now.Add(ClaimDuration),
                    cancellationToken);
                if (updated != expectedReports)
                {
                    return ReportActionStep.Failed(ModerationActionOutcome.ClaimConflict);
                }

                return ReportActionStep.Completed(
                    CreateAuditLog(actorId, ModerationAuditAction.Claim, listingId, reportId, now));
            },
            cancellationToken);

    public Task<ModerationActionOutcome> ReleaseAsync(
        Guid reportId,
        Guid actorId,
        bool isAdmin,
        CancellationToken cancellationToken)
        => ExecuteReportActionAsync(
            ct => actionRepository.FindActiveReportListingIdAsync(reportId, ct),
            async (listingId, now) =>
            {
                var claimOwners = await actionRepository.GetActiveClaimOwnersAsync(
                    listingId, now, cancellationToken);
                if (claimOwners.Count == 0)
                {
                    return ReportActionStep.Failed(ModerationActionOutcome.ClaimConflict);
                }

                if (!isAdmin && claimOwners.Any(owner => owner != actorId))
                {
                    return ReportActionStep.Failed(ModerationActionOutcome.NotClaimOwner);
                }

                var released = await actionRepository.ReleaseActiveReportsAsync(
                    listingId, actorId, isAdmin, now, cancellationToken);
                if (released == 0)
                {
                    return ReportActionStep.Failed(ModerationActionOutcome.ClaimConflict);
                }

                return ReportActionStep.Completed(
                    CreateAuditLog(actorId, ModerationAuditAction.Release, listingId, reportId, now));
            },
            cancellationToken);

    public Task<ModerationActionOutcome> ResolveAsync(
        Guid reportId,
        Guid actorId,
        bool isAdmin,
        ModerationResolutionAction action,
        string note,
        CancellationToken cancellationToken)
        => ExecuteReportActionAsync(
            ct => actionRepository.FindReportListingIdAsync(reportId, ct),
            async (listingId, now) =>
            {
                var activeStatuses = await actionRepository.GetActiveReportStatusesAsync(
                    listingId, cancellationToken);
                if (activeStatuses.Count == 0)
                {
                    return ReportActionStep.Failed(ModerationActionOutcome.InvalidReportState);
                }

                // A single status identifies the group's state; a mix of open and
                // in-review reports has no single previous status to record.
                ListingReportStatus? previousReportStatus = activeStatuses.Count == 1
                    ? activeStatuses[0]
                    : null;

                var claimOwners = await actionRepository.GetActiveClaimOwnersAsync(
                    listingId, now, cancellationToken);
                if (!isAdmin)
                {
                    if (claimOwners.Count == 0)
                    {
                        return ReportActionStep.Failed(ModerationActionOutcome.ClaimConflict);
                    }

                    if (claimOwners.Any(owner => owner != actorId))
                    {
                        return ReportActionStep.Failed(ModerationActionOutcome.NotClaimOwner);
                    }
                }

                var listing = await actionRepository.GetListingStateAsync(
                    listingId, cancellationToken);
                if (listing is null)
                {
                    return ReportActionStep.Failed(ModerationActionOutcome.ReportNotFound);
                }

                ListingStatus? nextListingStatus = null;
                switch (action)
                {
                    case ModerationResolutionAction.HideListing:
                        if (listing.Status == ListingStatus.Removed)
                        {
                            return ReportActionStep.Failed(ModerationActionOutcome.InvalidListingTransition);
                        }

                        if (listing.Status != ListingStatus.Hidden)
                        {
                            nextListingStatus = ListingStatus.Hidden;
                        }

                        break;
                    case ModerationResolutionAction.RemoveListing:
                        if (listing.Status != ListingStatus.Removed)
                        {
                            nextListingStatus = ListingStatus.Removed;
                        }

                        break;
                }

                // Only a real status change touches the listing, and it must win the
                // version check; dismiss, warn_owner and no-op transitions leave the
                // listing untouched.
                if (nextListingStatus is { } status)
                {
                    var listingUpdated = await actionRepository.TransitionListingAsync(
                        listingId, listing.Version, status, now, cancellationToken);
                    if (listingUpdated == 0)
                    {
                        return ReportActionStep.Failed(ModerationActionOutcome.ResolutionConflict);
                    }
                }

                var nextReportStatus = action == ModerationResolutionAction.Dismiss
                    ? ListingReportStatus.Dismissed
                    : ListingReportStatus.Resolved;

                var resolvedReports = await actionRepository.ResolveActiveReportsAsync(
                    listingId, nextReportStatus, cancellationToken);
                if (resolvedReports == 0)
                {
                    return ReportActionStep.Failed(ModerationActionOutcome.ResolutionConflict);
                }

                // A dismissal leaves the listing's alert state untouched; every other
                // resolution raises (or re-raises) the owner-visible alert.
                if (action != ModerationResolutionAction.Dismiss)
                {
                    await actionRepository.SetModerationAlertAsync(listingId, now, cancellationToken);
                }

                var auditLog = new ModerationAuditLog
                {
                    Id = Guid.NewGuid(),
                    ActorUserId = actorId,
                    Action = ModerationAuditAction.Resolve,
                    ResolutionAction = action,
                    ListingId = listingId,
                    ReportId = reportId,
                    PreviousReportStatus = previousReportStatus,
                    NextReportStatus = nextReportStatus,
                    Note = note,
                    CreatedAt = now
                };
                return ReportActionStep.Completed(auditLog);
            },
            cancellationToken);

    public async Task<ModerationActionOutcome> ApproveListingAsync(
        Guid listingId,
        Guid actorId,
        CancellationToken cancellationToken)
    {
        var listing = await actionRepository.GetListingStateAsync(listingId, cancellationToken);
        if (listing is null)
        {
            return ModerationActionOutcome.ListingNotFound;
        }

        if (listing.Status == ListingStatus.Published)
        {
            return ModerationActionOutcome.Success;
        }

        if (listing.Status != ListingStatus.PendingReview)
        {
            return ModerationActionOutcome.InvalidListingTransition;
        }

        var now = DateTime.UtcNow;
        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);

        var listingUpdated = await actionRepository.TransitionListingAsync(
            listingId, listing.Version, ListingStatus.Published, now, cancellationToken);
        if (listingUpdated == 0)
        {
            return ModerationActionOutcome.ResolutionConflict;
        }

        actionRepository.AddAuditLog(new ModerationAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actorId,
            Action = ModerationAuditAction.Approve,
            ListingId = listingId,
            CreatedAt = now
        });
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ModerationActionOutcome.Success;
    }

    private async Task<ModerationActionOutcome> ExecuteReportActionAsync(
        Func<CancellationToken, Task<Guid?>> findListingIdAsync,
        Func<Guid, DateTime, Task<ReportActionStep>> operation,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);

        var listingId = await findListingIdAsync(cancellationToken);
        if (listingId is null)
        {
            return ModerationActionOutcome.ReportNotFound;
        }

        var step = await operation(listingId.Value, now);
        if (!step.IsSuccess)
        {
            return step.Error
                ?? throw new InvalidOperationException("A failed report action must provide an outcome.");
        }

        actionRepository.AddAuditLog(step.AuditLog!);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ModerationActionOutcome.Success;
    }

    private static ModerationAuditLog CreateAuditLog(
        Guid actorId,
        ModerationAuditAction action,
        Guid listingId,
        Guid reportId,
        DateTime now)
        => new()
        {
            Id = Guid.NewGuid(),
            ActorUserId = actorId,
            Action = action,
            ListingId = listingId,
            ReportId = reportId,
            CreatedAt = now
        };

    private readonly struct ReportActionStep
    {
        private ReportActionStep(ModerationActionOutcome? error, ModerationAuditLog? auditLog)
        {
            Error = error;
            AuditLog = auditLog;
        }

        public ModerationActionOutcome? Error { get; }

        public ModerationAuditLog? AuditLog { get; }

        public bool IsSuccess => AuditLog is not null;

        public static ReportActionStep Failed(ModerationActionOutcome error)
            => error == ModerationActionOutcome.Success
                ? throw new ArgumentOutOfRangeException(
                    nameof(error),
                    "A failed report action cannot report success.")
                : new(error, null);

        public static ReportActionStep Completed(ModerationAuditLog auditLog)
            => new(null, auditLog ?? throw new ArgumentNullException(nameof(auditLog)));
    }
}
