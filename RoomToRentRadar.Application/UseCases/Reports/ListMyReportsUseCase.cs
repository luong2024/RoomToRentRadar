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
/// <c>operationId: listMyReports</c> (US18 AC3, UC-26, BR-RPT-07).
/// Returns the authenticated caller's submitted listing and user reports ordered newest first.
/// </summary>
public sealed class ListMyReportsUseCase : IListMyReportsUseCase
{
    public const int MaxPageSize = 50;

    private readonly IListingReportRepository _reportRepository;

    public ListMyReportsUseCase(IListingReportRepository reportRepository)
    {
        ArgumentNullException.ThrowIfNull(reportRepository);
        _reportRepository = reportRepository;
    }

    public async Task<PagedResult<MyReportDto>> ExecuteAsync(
        ListMyReportsQuery query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (string.IsNullOrWhiteSpace(query.ReporterUserId))
        {
            throw new DomainValidationException(
                "Reporter user id is required.",
                ProblemCodes.ValidationFailed);
        }

        ReportStatus? statusFilter = query.Status is not null
            ? ReportFilterParser.ParseStatus(query.Status)
            : null;

        ReportTargetType? targetTypeFilter = query.TargetType is not null
            ? ReportFilterParser.ParseTargetType(query.TargetType)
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
            .ListByReporterAsync(
                query.ReporterUserId.Trim(),
                statusFilter,
                targetTypeFilter,
                query.PageNumber,
                query.PageSize,
                ct)
            .ConfigureAwait(false);

        var items = rows.Items
            .Select(ReportMapper.ToMyReportDto)
            .ToList();

        return new PagedResult<MyReportDto>(
            items,
            rows.TotalCount,
            rows.PageNumber,
            rows.PageSize);
    }
}
