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
/// <c>operationId: listReports</c> (US12, UC-42, BR-RPT-05).
/// Lists moderation reports with optional status filter, dynamic Scam high-priority flag, and pagination.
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

        ReportStatus? statusFilter = null;
        if (query.Status is not null)
        {
            statusFilter = ParseStatus(query.Status);
        }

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
            .ListQueueAsync(statusFilter, query.PageNumber, query.PageSize, ct)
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

    private static ReportStatus ParseStatus(string rawStatus)
    {
        var trimmed = rawStatus.Trim();
        if (string.Equals(trimmed, nameof(ReportStatus.Open), StringComparison.OrdinalIgnoreCase))
        {
            return ReportStatus.Open;
        }

        if (string.Equals(trimmed, nameof(ReportStatus.Dismissed), StringComparison.OrdinalIgnoreCase))
        {
            return ReportStatus.Dismissed;
        }

        if (string.Equals(trimmed, nameof(ReportStatus.ActionTaken), StringComparison.OrdinalIgnoreCase))
        {
            return ReportStatus.ActionTaken;
        }

        throw new DomainValidationException(
            "Status must be 'Open', 'Dismissed', or 'ActionTaken'.",
            ProblemCodes.ValidationFailed);
    }
}
