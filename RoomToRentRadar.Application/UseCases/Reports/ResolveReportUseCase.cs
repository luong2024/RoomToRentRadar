using System.Diagnostics;
using System.Text.Json;
using RoomToRentRadar.Application.Localization;
using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Application.UseCases.Admin;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;
using RoomToRentRadar.Ports.Inbound.UseCases.Reports;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Transactions;

namespace RoomToRentRadar.Application.UseCases.Reports;

/// <summary>
/// <c>operationId: resolveReport</c> (US12, US18, UC-42, BR-RPT-04, BR-RPT-08, BR-AUD-01, BR-I18N-04).
/// Resolves a single Open listing or user report, optionally suspending the listing or locking the
/// reported user in the same unit-of-work transaction, then writes audit log(s) and dispatches
/// localized post-commit notifications.
/// </summary>
public sealed class ResolveReportUseCase : IResolveReportUseCase
{
    private readonly IListingReportRepository _reportRepository;
    private readonly IRoomRepository _roomRepository;
    private readonly IUserRepository _userRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly INotificationRepository _notificationRepository;
    private readonly IDeviceRegistrationRepository _deviceRepository;
    private readonly IPushNotificationPort _pushPort;
    private readonly IClock _clock;

    public ResolveReportUseCase(
        IListingReportRepository reportRepository,
        IRoomRepository roomRepository,
        IUserRepository userRepository,
        IUnitOfWork unitOfWork,
        IAuditLogRepository auditLogRepository,
        INotificationRepository notificationRepository,
        IDeviceRegistrationRepository deviceRepository,
        IPushNotificationPort pushPort,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(reportRepository);
        ArgumentNullException.ThrowIfNull(roomRepository);
        ArgumentNullException.ThrowIfNull(userRepository);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(auditLogRepository);
        ArgumentNullException.ThrowIfNull(notificationRepository);
        ArgumentNullException.ThrowIfNull(deviceRepository);
        ArgumentNullException.ThrowIfNull(pushPort);
        ArgumentNullException.ThrowIfNull(clock);

        _reportRepository = reportRepository;
        _roomRepository = roomRepository;
        _userRepository = userRepository;
        _unitOfWork = unitOfWork;
        _auditLogRepository = auditLogRepository;
        _notificationRepository = notificationRepository;
        _deviceRepository = deviceRepository;
        _pushPort = pushPort;
        _clock = clock;
    }

    public async Task<ReportDto> ExecuteAsync(
        ResolveReportCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (string.IsNullOrWhiteSpace(command.AdminUserId))
        {
            throw new DomainValidationException("The admin is required.", ProblemCodes.ValidationFailed);
        }

        if (string.IsNullOrWhiteSpace(command.ReportId))
        {
            throw new DomainValidationException("Report id is required.", ProblemCodes.ValidationFailed);
        }

        if (command.Request is null)
        {
            throw new DomainValidationException("Resolve request body is required.", ProblemCodes.ValidationFailed);
        }

        if (!Enum.IsDefined(command.Request.Resolution))
        {
            throw new DomainValidationException(
                $"Report resolution '{(int)command.Request.Resolution}' is not valid.",
                ProblemCodes.ValidationFailed);
        }

        var trimmedNote = ListingReport.ValidateResolutionNote(command.Request.Note);

        // BR-RPT-04 / BR-RPT-08: destructive action flags are only permitted with ActionTaken.
        if (command.Request.Resolution == ReportResolution.Dismissed && command.Request.SuspendListing)
        {
            throw new DomainValidationException(
                "Cannot suspend a listing when dismissing a report.",
                ProblemCodes.ValidationFailed);
        }

        if (command.Request.Resolution == ReportResolution.Dismissed && command.Request.LockUser)
        {
            throw new DomainValidationException(
                "Cannot lock a user when dismissing a report.",
                ProblemCodes.ValidationFailed);
        }

        var normalizedReportId = command.ReportId.Trim();
        var normalizedAdminId = command.AdminUserId.Trim();

        var report = await _reportRepository
            .GetByIdAsync(normalizedReportId, ct)
            .ConfigureAwait(false)
            ?? throw new EntityNotFoundException(
                ProblemCodes.NotFound,
                $"Report '{normalizedReportId}' was not found.");

        if (report.Status != ReportStatus.Open)
        {
            throw new InvalidStateTransitionException(
                $"Report '{report.Id}' is already in terminal state '{report.Status}' and cannot be resolved again.");
        }

        return report.TargetType == ReportTargetType.Listing
            ? await ResolveListingReportAsync(report, normalizedAdminId, command.Request, trimmedNote, ct).ConfigureAwait(false)
            : await ResolveUserReportAsync(report, normalizedAdminId, command.Request, trimmedNote, ct).ConfigureAwait(false);
    }

    private async Task<ReportDto> ResolveListingReportAsync(
        ListingReport report,
        string normalizedAdminId,
        ResolveReportRequest request,
        string trimmedNote,
        CancellationToken ct)
    {
        if (request.LockUser)
        {
            throw new DomainValidationException(
                "Cannot lock a user when resolving a listing report.",
                ProblemCodes.ValidationFailed);
        }

        var room = await _roomRepository
            .GetByIdAsync(report.RoomId!, ct)
            .ConfigureAwait(false)
            ?? throw new EntityNotFoundException(
                ProblemCodes.RoomNotFound,
                $"Room '{report.RoomId}' was not found.");

        var now = _clock.UtcNow;
        var previousRoomStatus = room.Status;
        var previousNeedsReReview = room.NeedsReReview;
        var didSuspendRoom = false;

        if (request.Resolution == ReportResolution.ActionTaken && request.SuspendListing)
        {
            if (room.Status is ListingStatus.Available or ListingStatus.Rented or ListingStatus.Unpublished)
            {
                // Enforces Room.StatusReasonMinLength (5..500 chars) and transitions to Suspended.
                room.Suspend(trimmedNote, now);
                didSuspendRoom = true;
            }
            else if (room.Status == ListingStatus.Suspended)
            {
                // Idempotent: listing is already suspended; resolve the report without re-suspending.
                didSuspendRoom = false;
            }
            else
            {
                throw new InvalidStateTransitionException(
                    $"Room '{room.Id}' in state '{room.Status}' cannot be suspended.");
            }
        }

        report.Resolve(normalizedAdminId, request.Resolution, trimmedNote, now);

        await _unitOfWork.ExecuteAsync(
            async innerCt =>
            {
                await _reportRepository.UpdateAsync(report, innerCt).ConfigureAwait(false);
                if (didSuspendRoom)
                {
                    await _roomRepository.UpdateAsync(room, innerCt).ConfigureAwait(false);
                }
            },
            ct).ConfigureAwait(false);

        await WriteListingAuditLogsAsync(
            normalizedAdminId,
            report,
            room,
            request,
            previousRoomStatus,
            previousNeedsReReview,
            didSuspendRoom,
            now,
            ct).ConfigureAwait(false);

        var reporterDisplayName = await NotifyReporterAsync(
            report,
            room.Title,
            request.Resolution,
            now,
            ct).ConfigureAwait(false);

        if (request.Resolution == ReportResolution.ActionTaken)
        {
            if (didSuspendRoom)
            {
                await NotifyLandlordSuspendedAsync(room, room.StatusReason!, now, ct)
                    .ConfigureAwait(false);
            }
            else if (!request.SuspendListing)
            {
                await NotifyLandlordActionRequiredAsync(room, trimmedNote, now, ct)
                    .ConfigureAwait(false);
            }
        }

        var detailRow = await _reportRepository
            .GetDetailRowByIdAsync(report.Id, ct)
            .ConfigureAwait(false);

        if (detailRow is not null)
        {
            return ReportMapper.ToDto(detailRow);
        }

        return new ReportDto(
            Id: report.Id,
            RoomId: report.RoomId,
            RoomTitle: room.Title,
            RoomStatus: room.Status,
            ReporterId: report.ReporterUserId,
            ReporterName: reporterDisplayName,
            Reason: report.Reason,
            Note: report.Note,
            Status: report.Status,
            IsHighPriority: false,
            CreatedAtUtc: report.CreatedAtUtc,
            ResolvedAtUtc: report.ResolvedAtUtc,
            ResolutionNote: report.ResolutionNote,
            TargetType: ReportTargetType.Listing);
    }

    private async Task<ReportDto> ResolveUserReportAsync(
        ListingReport report,
        string normalizedAdminId,
        ResolveReportRequest request,
        string trimmedNote,
        CancellationToken ct)
    {
        if (request.SuspendListing)
        {
            throw new DomainValidationException(
                "Cannot suspend a listing when resolving a user report.",
                ProblemCodes.ValidationFailed);
        }

        var targetUser = await _userRepository
            .GetByIdAsync(report.TargetUserId!, ct)
            .ConfigureAwait(false)
            ?? throw new UserNotFoundException(report.TargetUserId!);

        var now = _clock.UtcNow;
        var didLockUser = false;

        if (request.Resolution == ReportResolution.ActionTaken && request.LockUser)
        {
            if (!targetUser.IsLockedByAdmin)
            {
                // BR-RPT-08 / BR-ADM-02: forbids self-lock & locking Admin (403) and revokes refresh tokens.
                targetUser.LockByAdmin(normalizedAdminId, trimmedNote, now);
                didLockUser = true;
            }
            else
            {
                // Idempotent: target user is already admin-locked; resolve the report without error.
                didLockUser = false;
            }
        }

        report.Resolve(normalizedAdminId, request.Resolution, trimmedNote, now);

        await _unitOfWork.ExecuteAsync(
            async innerCt =>
            {
                await _reportRepository.UpdateAsync(report, innerCt).ConfigureAwait(false);
                if (didLockUser)
                {
                    await _userRepository.UpdateAsync(targetUser, innerCt).ConfigureAwait(false);
                }
            },
            ct).ConfigureAwait(false);

        await WriteUserReportAuditLogsAsync(
            normalizedAdminId,
            report,
            targetUser,
            request,
            didLockUser,
            now,
            ct).ConfigureAwait(false);

        var reporterDisplayName = await NotifyReporterAsync(
            report,
            targetUser.FullName,
            request.Resolution,
            now,
            ct).ConfigureAwait(false);

        // BR-RPT-08: warn reported user on ActionTaken without lock; locked users have tokens revoked (matches US19).
        if (request.Resolution == ReportResolution.ActionTaken && !request.LockUser)
        {
            await NotifyReportedUserWarningAsync(targetUser, trimmedNote, now, ct)
                .ConfigureAwait(false);
        }

        var detailRow = await _reportRepository
            .GetDetailRowByIdAsync(report.Id, ct)
            .ConfigureAwait(false);

        if (detailRow is not null)
        {
            return ReportMapper.ToDto(detailRow);
        }

        return new ReportDto(
            Id: report.Id,
            RoomId: null,
            RoomTitle: null,
            RoomStatus: null,
            ReporterId: report.ReporterUserId,
            ReporterName: reporterDisplayName,
            Reason: report.Reason,
            Note: report.Note,
            Status: report.Status,
            IsHighPriority: false,
            CreatedAtUtc: report.CreatedAtUtc,
            ResolvedAtUtc: report.ResolvedAtUtc,
            ResolutionNote: report.ResolutionNote,
            TargetType: ReportTargetType.User,
            TargetUserId: targetUser.Id,
            TargetUserName: targetUser.FullName,
            TargetUserRole: targetUser.Role);
    }

    private async Task WriteListingAuditLogsAsync(
        string adminUserId,
        ListingReport report,
        Room room,
        ResolveReportRequest request,
        ListingStatus previousRoomStatus,
        bool previousNeedsReReview,
        bool didSuspendRoom,
        DateTime now,
        CancellationToken ct)
    {
        var reportDetailsJson = JsonSerializer.Serialize(new
        {
            targetType = report.TargetType.ToString(),
            roomId = report.RoomId,
            reporterUserId = report.ReporterUserId,
            reason = report.Reason.ToString(),
            resolution = request.Resolution.ToString(),
            suspendListing = request.SuspendListing,
            didSuspendRoom,
            note = report.ResolutionNote
        });

        await ModerationAuditWriter.WriteEntityAsync(
            _auditLogRepository,
            action: "REPORT_RESOLVED",
            adminUserId: adminUserId,
            entityType: "ListingReport",
            entityId: report.Id,
            utcNow: now,
            detailsJson: reportDetailsJson,
            ct: ct).ConfigureAwait(false);

        if (didSuspendRoom)
        {
            var suspendDetailsJson = JsonSerializer.Serialize(new
            {
                previousStatus = previousRoomStatus.ToString(),
                newStatus = room.Status.ToString(),
                previousNeedsReReview,
                newNeedsReReview = room.NeedsReReview,
                reason = room.StatusReason,
                reportId = report.Id
            });

            await ModerationAuditWriter.WriteAsync(
                _auditLogRepository,
                action: "LISTING_SUSPENDED",
                adminUserId: adminUserId,
                roomId: room.Id,
                utcNow: now,
                detailsJson: suspendDetailsJson,
                ct: ct).ConfigureAwait(false);
        }
    }

    private async Task WriteUserReportAuditLogsAsync(
        string adminUserId,
        ListingReport report,
        User targetUser,
        ResolveReportRequest request,
        bool didLockUser,
        DateTime now,
        CancellationToken ct)
    {
        var reportDetailsJson = JsonSerializer.Serialize(new
        {
            targetType = report.TargetType.ToString(),
            targetUserId = targetUser.Id,
            reporterUserId = report.ReporterUserId,
            reason = report.Reason.ToString(),
            resolution = request.Resolution.ToString(),
            lockUser = request.LockUser,
            didLockUser,
            note = report.ResolutionNote
        });

        await ModerationAuditWriter.WriteEntityAsync(
            _auditLogRepository,
            action: "REPORT_RESOLVED",
            adminUserId: adminUserId,
            entityType: "ListingReport",
            entityId: report.Id,
            utcNow: now,
            detailsJson: reportDetailsJson,
            ct: ct).ConfigureAwait(false);

        if (didLockUser)
        {
            var lockDetailsJson = JsonSerializer.Serialize(new
            {
                adminUserId,
                targetUserId = targetUser.Id,
                reason = targetUser.AdminLockReason,
                reportId = report.Id
            });

            await AdminUserAuditWriter.WriteAsync(
                _auditLogRepository,
                action: "USER_LOCKED",
                adminUserId: adminUserId,
                targetUserId: targetUser.Id,
                utcNow: now,
                detailsJson: lockDetailsJson,
                ct: ct).ConfigureAwait(false);
        }
    }

    private async Task<string> NotifyReporterAsync(
        ListingReport report,
        string targetSummary,
        ReportResolution resolution,
        DateTime now,
        CancellationToken ct)
    {
        try
        {
            var reporter = await _userRepository
                .GetByIdAsync(report.ReporterUserId, ct)
                .ConfigureAwait(false);

            if (reporter is null)
            {
                return string.Empty;
            }

            var (title, body) = NotificationTextLocalizer.FormatReportResolvedForReporter(
                reporter.PreferredLanguage,
                targetSummary,
                resolution,
                report.TargetType);

            // US18 AC4 / BR-RPT-08: reporter notification always points at NotificationTargetType.Report + report.Id.
            await ModerationNotificationDispatcher.DispatchAsync(
                _notificationRepository,
                _deviceRepository,
                _pushPort,
                report.ReporterUserId,
                NotificationType.ReportResolved,
                title,
                body,
                NotificationTargetType.Report,
                report.Id,
                now,
                ct).ConfigureAwait(false);

            return reporter.FullName;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning(
                "Notifying reporter '{0}' about report '{1}' failed: {2}",
                report.ReporterUserId, report.Id, ex.GetType().Name);
            return string.Empty;
        }
    }

    private async Task NotifyReportedUserWarningAsync(
        User targetUser,
        string note,
        DateTime now,
        CancellationToken ct)
    {
        try
        {
            var (title, body) = NotificationTextLocalizer.FormatReportWarningForReportedUser(
                targetUser.PreferredLanguage,
                note);

            await ModerationNotificationDispatcher.DispatchAsync(
                _notificationRepository,
                _deviceRepository,
                _pushPort,
                targetUser.Id,
                NotificationType.ReportResolved,
                title,
                body,
                targetType: null,
                targetId: null,
                now,
                ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning(
                "Notifying reported user '{0}' about upheld report failed: {1}",
                targetUser.Id, ex.GetType().Name);
        }
    }

    private async Task NotifyLandlordSuspendedAsync(
        Room room,
        string reason,
        DateTime now,
        CancellationToken ct)
    {
        try
        {
            var landlord = await _userRepository
                .GetByIdAsync(room.LandlordId, ct)
                .ConfigureAwait(false);

            if (landlord is null)
            {
                return;
            }

            var (title, body) = NotificationTextLocalizer.FormatListingSuspended(
                landlord.PreferredLanguage,
                room.Title,
                reason);

            await ModerationNotificationDispatcher.DispatchAsync(
                _notificationRepository,
                _deviceRepository,
                _pushPort,
                room.LandlordId,
                NotificationType.ListingSuspended,
                title,
                body,
                room.Id,
                now,
                ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning(
                "Notifying landlord '{0}' about suspended room '{1}' failed: {2}",
                room.LandlordId, room.Id, ex.GetType().Name);
        }
    }

    private async Task NotifyLandlordActionRequiredAsync(
        Room room,
        string note,
        DateTime now,
        CancellationToken ct)
    {
        try
        {
            var landlord = await _userRepository
                .GetByIdAsync(room.LandlordId, ct)
                .ConfigureAwait(false);

            if (landlord is null)
            {
                return;
            }

            var (title, body) = NotificationTextLocalizer.FormatReportActionForLandlord(
                landlord.PreferredLanguage,
                room.Title,
                note);

            await ModerationNotificationDispatcher.DispatchAsync(
                _notificationRepository,
                _deviceRepository,
                _pushPort,
                room.LandlordId,
                NotificationType.ReportResolved,
                title,
                body,
                room.Id,
                now,
                ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning(
                "Notifying landlord '{0}' about upheld report on room '{1}' failed: {2}",
                room.LandlordId, room.Id, ex.GetType().Name);
        }
    }
}
