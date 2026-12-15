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

        string? normalizedNote;
        if (command.Request.Resolution == ReportResolution.Dismissed)
        {
            if (command.Request.Action.HasValue)
            {
                throw new DomainValidationException(
                    "Enforcement action cannot be specified when dismissing a report.",
                    ProblemCodes.ValidationFailed);
            }

            normalizedNote = ListingReport.ValidateOptionalResolutionNote(command.Request.Note);
        }
        else
        {
            if (!command.Request.Action.HasValue)
            {
                throw new DomainValidationException(
                    "Enforcement action is required when taking action on a report.",
                    ProblemCodes.ValidationFailed);
            }

            if (!Enum.IsDefined(command.Request.Action.Value))
            {
                throw new DomainValidationException(
                    $"Enforcement action '{(int)command.Request.Action.Value}' is not valid.",
                    ProblemCodes.ValidationFailed);
            }

            normalizedNote = ListingReport.ValidateResolutionNote(command.Request.Note);
        }

        var expectedVersion = StrongIfMatchParser.ParseRequiredVersion(command.IfMatch);

        var normalizedReportId = command.ReportId.Trim();
        var normalizedAdminId = command.AdminUserId.Trim();

        var report = await _reportRepository
            .GetByIdAsync(normalizedReportId, ct)
            .ConfigureAwait(false)
            ?? throw new EntityNotFoundException(
                ProblemCodes.NotFound,
                $"Report '{normalizedReportId}' was not found.");

        if (report.Version != expectedVersion)
        {
            throw new EtagMismatchException(
                $"If-Match '\"{expectedVersion}\"' does not match the current report version {report.Version}.");
        }

        if (report.Status != ReportStatus.Open)
        {
            throw new InvalidStateTransitionException(
                $"Report '{report.Id}' is already in terminal state '{report.Status}' and cannot be resolved again.");
        }

        return report.TargetType == ReportTargetType.Listing
            ? await ResolveListingReportAsync(report, normalizedAdminId, command.Request, normalizedNote, ct).ConfigureAwait(false)
            : await ResolveUserReportAsync(report, normalizedAdminId, command.Request, normalizedNote, ct).ConfigureAwait(false);
    }

    private async Task<ReportDto> ResolveListingReportAsync(
        ListingReport report,
        string normalizedAdminId,
        ResolveReportRequest request,
        string? normalizedNote,
        CancellationToken ct)
    {
        if (request.Action.HasValue
            && !ListingReport.IsEnforcementActionAllowedForTarget(ReportTargetType.Listing, request.Action.Value))
        {
            throw new DomainValidationException(
                $"Enforcement action '{request.Action.Value}' is not valid for target type 'Listing'.",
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

        if (request.Resolution == ReportResolution.ActionTaken
            && request.Action == ReportEnforcementAction.SuspendListing)
        {
            if (room.Status is ListingStatus.Available or ListingStatus.Rented or ListingStatus.Unpublished)
            {
                room.Suspend(normalizedNote!, now);
                didSuspendRoom = true;
            }
            else if (room.Status == ListingStatus.Suspended)
            {
                didSuspendRoom = false;
            }
            else
            {
                throw new InvalidStateTransitionException(
                    $"Room '{room.Id}' in state '{room.Status}' cannot be suspended.");
            }
        }

        report.Resolve(normalizedAdminId, request.Resolution, request.Action, normalizedNote, now);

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
            else if (request.Action == ReportEnforcementAction.WarnUser)
            {
                await NotifyLandlordActionRequiredAsync(room, normalizedNote!, now, ct)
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
            TargetType: ReportTargetType.Listing,
            EnforcementAction: report.EnforcementAction,
            ConversationId: report.ConversationId,
            Version: report.Version);
    }

    private async Task<ReportDto> ResolveUserReportAsync(
        ListingReport report,
        string normalizedAdminId,
        ResolveReportRequest request,
        string? normalizedNote,
        CancellationToken ct)
    {
        if (request.Action.HasValue
            && !ListingReport.IsEnforcementActionAllowedForTarget(ReportTargetType.User, request.Action.Value))
        {
            throw new DomainValidationException(
                $"Enforcement action '{request.Action.Value}' is not valid for target type 'User'.",
                ProblemCodes.ValidationFailed);
        }

        var targetUser = await _userRepository
            .GetByIdAsync(report.TargetUserId!, ct)
            .ConfigureAwait(false)
            ?? throw new UserNotFoundException(report.TargetUserId!);

        var now = _clock.UtcNow;
        var didLockUser = false;

        if (request.Resolution == ReportResolution.ActionTaken
            && request.Action == ReportEnforcementAction.LockUser)
        {
            if (!targetUser.IsLockedByAdmin)
            {
                targetUser.LockByAdmin(normalizedAdminId, normalizedNote!, now);
                didLockUser = true;
            }
            else
            {
                didLockUser = false;
            }
        }

        report.Resolve(normalizedAdminId, request.Resolution, request.Action, normalizedNote, now);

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

        if (request.Resolution == ReportResolution.ActionTaken)
        {
            if (request.Action == ReportEnforcementAction.WarnUser)
            {
                await NotifyReportedUserWarningAsync(targetUser, normalizedNote!, now, ct)
                    .ConfigureAwait(false);
            }
            else if (didLockUser)
            {
                await NotifyReportedUserLockedAsync(targetUser, targetUser.AdminLockReason!, now, ct)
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
            TargetUserRole: targetUser.Role,
            EnforcementAction: report.EnforcementAction,
            ConversationId: report.ConversationId,
            Version: report.Version);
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
            enforcementAction = report.EnforcementAction?.ToString(),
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
        else if (request.Resolution == ReportResolution.ActionTaken
            && request.Action == ReportEnforcementAction.WarnUser)
        {
            var warnDetailsJson = JsonSerializer.Serialize(new
            {
                adminUserId,
                targetUserId = room.LandlordId,
                roomId = room.Id,
                targetType = report.TargetType.ToString(),
                reason = report.ResolutionNote,
                reportId = report.Id
            });

            await AdminUserAuditWriter.WriteAsync(
                _auditLogRepository,
                action: "USER_WARNED",
                adminUserId: adminUserId,
                targetUserId: room.LandlordId,
                utcNow: now,
                detailsJson: warnDetailsJson,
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
            enforcementAction = report.EnforcementAction?.ToString(),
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

        if (request.Resolution == ReportResolution.ActionTaken
            && request.Action == ReportEnforcementAction.WarnUser)
        {
            var warnDetailsJson = JsonSerializer.Serialize(new
            {
                adminUserId,
                targetUserId = targetUser.Id,
                targetType = report.TargetType.ToString(),
                reason = report.ResolutionNote,
                reportId = report.Id
            });

            await AdminUserAuditWriter.WriteAsync(
                _auditLogRepository,
                action: "USER_WARNED",
                adminUserId: adminUserId,
                targetUserId: targetUser.Id,
                utcNow: now,
                detailsJson: warnDetailsJson,
                ct: ct).ConfigureAwait(false);
        }
        else if (didLockUser)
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

    private async Task NotifyReportedUserLockedAsync(
        User targetUser,
        string reason,
        DateTime now,
        CancellationToken ct)
    {
        try
        {
            var (title, body) = NotificationTextLocalizer.FormatReportUserLocked(
                targetUser.PreferredLanguage,
                reason);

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
                "Notifying locked user '{0}' about report enforcement failed: {1}",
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
