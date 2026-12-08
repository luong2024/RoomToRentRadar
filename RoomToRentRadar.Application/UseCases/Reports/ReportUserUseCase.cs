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
/// <c>operationId: reportUser</c> (US18 AC1–AC2, UC-19, BR-RPT-01..03, BR-RPT-06).
/// Files a moderation report against an existing Student or Landlord account after enforcing
/// user-scoped reason/note rules, anti-self-report, anti-admin-target, duplicate-open-report
/// protection, and the shared daily Vietnam (UTC+7) quota.
/// </summary>
public sealed class ReportUserUseCase : IReportUserUseCase
{
    private readonly IUserRepository _userRepository;
    private readonly IListingReportRepository _reportRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IClock _clock;

    public ReportUserUseCase(
        IUserRepository userRepository,
        IListingReportRepository reportRepository,
        IUnitOfWork unitOfWork,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(userRepository);
        ArgumentNullException.ThrowIfNull(reportRepository);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(clock);

        _userRepository = userRepository;
        _reportRepository = reportRepository;
        _unitOfWork = unitOfWork;
        _clock = clock;
    }

    public async Task<ReportCreatedDto> ExecuteAsync(
        ReportUserCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (string.IsNullOrWhiteSpace(command.ReporterUserId))
        {
            throw new DomainValidationException("Reporter user id is required.", ProblemCodes.ValidationFailed);
        }

        if (string.IsNullOrWhiteSpace(command.TargetUserId))
        {
            throw new DomainValidationException("Target user id is required.", ProblemCodes.ValidationFailed);
        }

        if (command.Request is null)
        {
            throw new DomainValidationException("Report request body is required.", ProblemCodes.ValidationFailed);
        }

        var now = _clock.UtcNow;

        // Validate self-report, user-scoped reason whitelist, and note invariants upfront (BR-RPT-01, BR-RPT-06).
        var report = ListingReport.CreateForUser(
            id: Guid.NewGuid().ToString("N"),
            targetUserId: command.TargetUserId,
            reporterUserId: command.ReporterUserId,
            reason: command.Request.Reason,
            note: command.Request.Note,
            utcNow: now);

        var targetUser = await _userRepository
            .GetByIdAsync(report.TargetUserId!, ct)
            .ConfigureAwait(false)
            ?? throw new UserNotFoundException(report.TargetUserId!);

        // BR-RPT-06: only Student and Landlord accounts may be reported; Admin accounts are protected.
        if (targetUser.Role == UserRole.Admin)
        {
            throw new DomainValidationException(
                "Administrator accounts cannot be reported.",
                ProblemCodes.ValidationFailed);
        }

        // BR-RPT-02 / US18 AC2: at most one Open report per (TargetUserId, ReporterUserId).
        var alreadyOpen = await _reportRepository
            .HasOpenUserReportAsync(targetUser.Id, report.ReporterUserId, ct)
            .ConfigureAwait(false);

        if (alreadyOpen)
        {
            throw new AlreadyReportedException(
                $"User '{report.ReporterUserId}' already has an open report for user '{targetUser.Id}'.");
        }

        // BR-RPT-02: shared max 10 reports per user per Vietnam (UTC+7) calendar day across Listing & User reports.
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
