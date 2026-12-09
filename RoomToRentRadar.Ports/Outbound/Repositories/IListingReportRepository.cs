using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

/// <summary>
/// Read-model projection for a report row joined with listing metadata, reporter name and dynamic
/// high-priority scam flag (UC-42, BR-RPT-05).
/// </summary>
public sealed record ReportQueueRow(
    string Id,
    string RoomId,
    string RoomTitle,
    ListingStatus? RoomStatus,
    string ReporterId,
    string ReporterName,
    ReportReason Reason,
    string? Note,
    ReportStatus Status,
    bool IsHighPriority,
    DateTime CreatedAtUtc,
    DateTime? ResolvedAtUtc,
    string? ResolutionNote);

/// <summary>One page of <see cref="ReportQueueRow"/> items plus the unpaged total for the same filter.</summary>
public sealed record PagedReportRows(
    IReadOnlyList<ReportQueueRow> Items,
    int TotalCount,
    int PageNumber,
    int PageSize);

/// <summary>Persistence &amp; moderation-queue read port for <see cref="ListingReport"/> (US12, BR-RPT-01..05).</summary>
public interface IListingReportRepository
{
    Task<ListingReport?> GetByIdAsync(string reportId, CancellationToken ct = default);

    Task<bool> HasOpenReportAsync(string roomId, string reporterUserId, CancellationToken ct = default);

    Task<int> CountByReporterInWindowAsync(
        string reporterUserId,
        DateTime startUtcInclusive,
        DateTime endUtcExclusive,
        CancellationToken ct = default);

    Task AddAsync(ListingReport report, CancellationToken ct = default);

    Task UpdateAsync(ListingReport report, CancellationToken ct = default);

    Task<PagedReportRows> ListQueueAsync(
        ReportStatus? status,
        int pageNumber,
        int pageSize,
        CancellationToken ct = default);

    Task<ReportQueueRow?> GetDetailRowByIdAsync(string reportId, CancellationToken ct = default);
}
