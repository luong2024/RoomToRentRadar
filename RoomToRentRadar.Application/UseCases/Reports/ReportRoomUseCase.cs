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
/// <c>operationId: reportRoom</c> (US12, UC-15, BR-RPT-01..03, BR-LST-04a).
/// Files a moderation report on a publicly viewable listing after enforcing reason/note rules,
/// anti-self-report, duplicate-open-report protection, and the daily UTC+7 quota.
/// </summary>
public sealed class ReportRoomUseCase : IReportRoomUseCase
{
    private readonly IRoomRepository _roomRepository;
    private readonly IListingReportRepository _reportRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IClock _clock;

    public ReportRoomUseCase(
        IRoomRepository roomRepository,
        IListingReportRepository reportRepository,
        IUnitOfWork unitOfWork,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(roomRepository);
        ArgumentNullException.ThrowIfNull(reportRepository);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(clock);

        _roomRepository = roomRepository;
        _reportRepository = reportRepository;
        _unitOfWork = unitOfWork;
        _clock = clock;
    }

    public async Task<ReportCreatedDto> ExecuteAsync(
        ReportRoomCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (string.IsNullOrWhiteSpace(command.ReporterUserId))
        {
            throw new DomainValidationException("Reporter user id is required.", ProblemCodes.ValidationFailed);
        }

        if (string.IsNullOrWhiteSpace(command.RoomId))
        {
            throw new DomainValidationException("Room id is required.", ProblemCodes.ValidationFailed);
        }

        if (command.Request is null)
        {
            throw new DomainValidationException("Report request body is required.", ProblemCodes.ValidationFailed);
        }

        if (!string.IsNullOrWhiteSpace(command.Request.ConversationId))
        {
            throw new DomainValidationException(
                "Conversation id is only allowed for user reports.",
                ProblemCodes.ValidationFailed);
        }

        var now = _clock.UtcNow;

        // Validate reason and note invariants upfront before touching persistence (BR-RPT-01).
        var report = ListingReport.Create(
            id: Guid.NewGuid().ToString("N"),
            roomId: command.RoomId,
            reporterUserId: command.ReporterUserId,
            reason: command.Request.Reason,
            note: command.Request.Note,
            utcNow: now);

        var room = await _roomRepository
            .GetByIdAsync(report.RoomId!, ct)
            .ConfigureAwait(false);

        // BR-LST-04a: hidden or missing listings do not disclose existence and cannot be reported.
        if (room is null ||
            room.Status is not (ListingStatus.Available or ListingStatus.Rented or ListingStatus.Unpublished))
        {
            throw new EntityNotFoundException(
                ProblemCodes.RoomNotFound,
                $"Room '{report.RoomId}' was not found.");
        }

        if (string.Equals(room.LandlordId, report.ReporterUserId, StringComparison.Ordinal))
        {
            throw new DomainValidationException(
                "Landlords cannot report their own listing.",
                ProblemCodes.ValidationFailed);
        }

        // BR-RPT-03: at most one Open report per (RoomId, ReporterUserId).
        var alreadyOpen = await _reportRepository
            .HasOpenReportAsync(room.Id, report.ReporterUserId, ct)
            .ConfigureAwait(false);

        if (alreadyOpen)
        {
            throw new AlreadyReportedException(
                $"User '{report.ReporterUserId}' already has an open report for room '{room.Id}'.");
        }

        // BR-RPT-02: max 10 reports per user per Vietnam (UTC+7) calendar day.
        var (windowStartUtc, windowEndUtc) = ListingReport.GetVietnamCalendarDayWindowUtc(now);
        var reportsToday = await _reportRepository
            .CountByReporterInWindowAsync(report.ReporterUserId, windowStartUtc, windowEndUtc, ct)
            .ConfigureAwait(false);

        if (reportsToday >= ListingReport.MaxDailyReportsPerUser)
        {
            throw new RateLimitExceededException(
                $"Daily report limit of {ListingReport.MaxDailyReportsPerUser} reached.");
        }

        await _unitOfWork.ExecuteAsync(
            innerCt => _reportRepository.AddAsync(report, innerCt),
            ct).ConfigureAwait(false);

        return new ReportCreatedDto(report.Id, report.Status, report.CreatedAtUtc);
    }
}
