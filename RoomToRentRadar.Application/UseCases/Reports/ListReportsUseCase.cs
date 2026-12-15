using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;
using RoomToRentRadar.Ports.Inbound.UseCases.Reports;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Reports;

/// <summary>
/// <c>operationId: listReports</c> (US12, US18, UC-42, BR-RPT-05).
/// Lists moderation reports with optional status and targetType filters, dynamic Scam high-priority
/// flag (for both Listings and Users), and pagination.
/// </summary>
public sealed class ListReportsUseCase : IListReportsUseCase
{
    public const int MaxPageSize = 50;

    private readonly IListingReportRepository _reportRepository;

    public ListReportsUseCase(IListingReportRepository reportRepository)
    {
        ArgumentNullException.ThrowIfNull(reportRepository);
        _reportRepository = reportRepository;
    }

    public async Task<PagedResult<ReportDto>> ExecuteAsync(
        ListReportsQuery query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        ReportStatus? statusFilter = query.Status is not null
            ? ReportFilterParser.ParseStatus(query.Status)
            : null;

        ReportTargetType? targetTypeFilter = query.TargetType is not null
            ? ReportFilterParser.ParseTargetType(query.TargetType)
            : null;

        ReportReason? reasonFilter = query.Reason is not null
            ? ReportFilterParser.ParseReason(query.Reason)
            : null;

        if (query.PageNumber < 1)
        {
            throw new DomainValidationException(
                "Page number must be at least 1.",
                ProblemCodes.ValidationFailed);
        }

        if (query.PageSize is < 1 or > MaxPageSize)
        {
            throw new DomainValidationException(
                $"Page size must be between 1 and {MaxPageSize}.",
                ProblemCodes.ValidationFailed);
        }

        var rows = await _reportRepository
            .ListQueueAsync(statusFilter, targetTypeFilter, reasonFilter, query.PageNumber, query.PageSize, ct)
            .ConfigureAwait(false);

        var items = rows.Items
            .Select(ReportMapper.ToDto)
            .ToList();

        return new PagedResult<ReportDto>(
            items,
            rows.TotalCount,
            rows.PageNumber,
            rows.PageSize);
    }
}
