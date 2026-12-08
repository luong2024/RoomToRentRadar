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
/// <c>operationId: resolveReport</c> (US12, UC-42, BR-RPT-04, BR-AUD-01, BR-I18N-04).
/// Resolves a single Open listing report, optionally suspending the listing in the same unit-of-work
/// transaction, then writes audit log(s) and dispatches localized post-commit notifications.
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

        // BR-RPT-04: suspendListing is only allowed when resolution is ActionTaken.
        if (command.Request.Resolution == ReportResolution.Dismissed && command.Request.SuspendListing)
        {
            throw new DomainValidationException(
                "Cannot suspend a listing when dismissing a report.",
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

        var room = await _roomRepository
            .GetByIdAsync(report.RoomId, ct)
            .ConfigureAwait(false)
            ?? throw new EntityNotFoundException(
                ProblemCodes.RoomNotFound,
                $"Room '{report.RoomId}' was not found.");

        var now = _clock.UtcNow;
        var previousRoomStatus = room.Status;
        var previousNeedsReReview = room.NeedsReReview;
        var didSuspendRoom = false;

        if (command.Request.Resolution == ReportResolution.ActionTaken && command.Request.SuspendListing)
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

        report.Resolve(normalizedAdminId, command.Request.Resolution, trimmedNote, now);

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

        await WriteAuditLogsAsync(
            normalizedAdminId,
            report,
            room,
            command.Request,
            previousRoomStatus,
            previousNeedsReReview,
            didSuspendRoom,
            now,
            ct).ConfigureAwait(false);

        var reporterDisplayName = await NotifyReporterAsync(
            report,
            room,
            command.Request.Resolution,
            now,
            ct).ConfigureAwait(false);

        if (command.Request.Resolution == ReportResolution.ActionTaken)
        {
            if (didSuspendRoom)
            {
                await NotifyLandlordSuspendedAsync(room, room.StatusReason!, now, ct)
                    .ConfigureAwait(false);
            }
            else if (!command.Request.SuspendListing)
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
            ResolutionNote: report.ResolutionNote);
    }

    private async Task WriteAuditLogsAsync(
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

    private async Task<string> NotifyReporterAsync(
        ListingReport report,
        Room room,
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
                room.Title,
                resolution);

            await ModerationNotificationDispatcher.DispatchAsync(
                _notificationRepository,
                _deviceRepository,
                _pushPort,
                report.ReporterUserId,
                NotificationType.ReportResolved,
                title,
                body,
                room.Id,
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
