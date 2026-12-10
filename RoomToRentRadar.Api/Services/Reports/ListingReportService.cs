using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Api.Repositories;
using RoomToRentRadar.Api.Services.Mapping;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Services.Reports;

public interface IListingReportService
{
    /// <summary>Tạo báo cáo và đưa vào hàng đợi kiểm duyệt.</summary>
    /// <returns>null nếu không tìm thấy tin đăng hoặc tin không hiển thị công khai (chưa duyệt / đã xóa).</returns>
    /// <exception cref="RequestValidationException">Lý do / ghi chú không hợp lệ.</exception>
    /// <exception cref="ListingReportConflictException">Người dùng đã có báo cáo đang mở cho tin này.</exception>
    Task<ListingReportCreatedResponse?> CreateAsync(
        string listingId,
        string? reporterId,
        CreateListingReportRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Hàng đợi báo cáo cho Moderator, mới nhất trước; mặc định chỉ lấy báo cáo đang mở.</summary>
    Task<ListingReportQueueResponse> GetQueueAsync(
        string? status,
        string? reason,
        CancellationToken cancellationToken = default);

    /// <summary>Moderator đóng báo cáo (Resolved | Dismissed).</summary>
    /// <returns>null nếu không tìm thấy báo cáo.</returns>
    Task<ListingReportDto?> ResolveAsync(
        string listingId,
        string reportId,
        string moderatorId,
        ResolveListingReportRequest request,
        CancellationToken cancellationToken = default);
}

/// <summary>Xung đột trạng thái báo cáo -> HTTP 409.</summary>
public sealed class ListingReportConflictException(string message) : Exception(message);

/// <summary>
/// US12 / T12.1 — người thuê báo cáo tin sai sự thật (ảnh giả, sai giá, đã cho thuê);
/// báo cáo được xếp vào hàng đợi ModerationReports để Moderator xử lý.
/// </summary>
public sealed class ListingReportService(
    IListingRepository listingRepository,
    IListingReportRepository reportRepository,
    TimeProvider timeProvider) : IListingReportService
{
    public const string AnonymousReporter = "anonymous";
    public const string ConfirmationMessage = "Cảm ơn bạn! Báo cáo đã được gửi tới bộ phận kiểm duyệt.";

    public async Task<ListingReportCreatedResponse?> CreateAsync(
        string listingId,
        string? reporterId,
        CreateListingReportRequest request,
        CancellationToken cancellationToken = default)
    {
        var reason = ListingReportReasons.Normalize(request.Reason)
            ?? throw RequestValidationException.For(
                "reason",
                $"Lý do báo cáo không hợp lệ. Chọn một trong: {string.Join(", ", ListingReportReasons.All)}.");
        var note = NormalizeNote(request.Note);

        var listing = await listingRepository.GetByIdAsync(listingId, cancellationToken);
        if (listing is null || !listing.IsDetailVisible())
        {
            return null;
        }

        var reporter = string.IsNullOrWhiteSpace(reporterId) ? AnonymousReporter : reporterId.Trim();
        await EnsureNoOpenReportAsync(listing.Id, reporter, cancellationToken);

        var report = await reportRepository.AddAsync(new ListingReportDocument
        {
            ListingId = listing.Id,
            ReporterId = reporter,
            Reason = reason,
            Note = note,
            Status = ListingReportStatus.Open,
            CreatedAt = timeProvider.GetUtcNow()
        }, cancellationToken);

        return new ListingReportCreatedResponse
        {
            ReportId = report.Id,
            ListingId = report.ListingId,
            Reason = report.Reason,
            Status = report.Status,
            CreatedAt = report.CreatedAt,
            Message = ConfirmationMessage
        };
    }

    public async Task<ListingReportQueueResponse> GetQueueAsync(
        string? status,
        string? reason,
        CancellationToken cancellationToken = default)
    {
        var statusFilter = ParseFilter(status, ListingReportStatus.Normalize, ListingReportStatus.All, "status")
            ?? ListingReportStatus.Open;
        var reasonFilter = ParseFilter(reason, ListingReportReasons.Normalize, ListingReportReasons.All, "reason");

        var all = await reportRepository.GetAllAsync(cancellationToken);
        var openByListing = all
            .Where(r => r.Status == ListingReportStatus.Open)
            .GroupBy(r => r.ListingId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        var matches = all
            .Where(r => r.Status == statusFilter)
            .Where(r => reasonFilter is null || r.Reason == reasonFilter)
            .OrderByDescending(r => r.CreatedAt)
            .ToList();

        var items = new List<ListingReportDto>(matches.Count);
        foreach (var report in matches)
        {
            var listing = await listingRepository.GetByIdAsync(report.ListingId, cancellationToken);
            items.Add(ToDto(report, listing, openByListing.GetValueOrDefault(report.ListingId)));
        }

        return new ListingReportQueueResponse
        {
            StatusFilter = statusFilter,
            ReasonFilter = reasonFilter,
            TotalCount = items.Count,
            OpenCount = openByListing.Values.Sum(),
            Items = items
        };
    }

    public async Task<ListingReportDto?> ResolveAsync(
        string listingId,
        string reportId,
        string moderatorId,
        ResolveListingReportRequest request,
        CancellationToken cancellationToken = default)
    {
        var status = ListingReportStatus.Normalize(request.Status);
        if (status is null or ListingReportStatus.Open)
        {
            throw RequestValidationException.For(
                "status",
                $"Trạng thái xử lý phải là {ListingReportStatus.Resolved} hoặc {ListingReportStatus.Dismissed}.");
        }

        var note = NormalizeNote(request.Note);
        var report = await reportRepository.GetAsync(listingId, reportId, cancellationToken);
        if (report is null)
        {
            return null;
        }

        if (report.Status != ListingReportStatus.Open)
        {
            throw new ListingReportConflictException($"Báo cáo '{reportId}' đã được xử lý ({report.Status}).");
        }

        report.Status = status;
        report.ResolvedBy = moderatorId;
        report.ResolutionNote = note;
        report.ResolvedAt = timeProvider.GetUtcNow();
        await reportRepository.UpdateAsync(report, cancellationToken);

        var listing = await listingRepository.GetByIdAsync(report.ListingId, cancellationToken);
        var remaining = (await reportRepository.GetByListingIdAsync(report.ListingId, cancellationToken))
            .Count(r => r.Status == ListingReportStatus.Open);
        return ToDto(report, listing, remaining);
    }

    private async Task EnsureNoOpenReportAsync(string listingId, string reporterId, CancellationToken cancellationToken)
    {
        if (reporterId == AnonymousReporter)
        {
            return;
        }

        var existing = await reportRepository.GetByListingIdAsync(listingId, cancellationToken);
        if (existing.Any(r => r.Status == ListingReportStatus.Open
                              && string.Equals(r.ReporterId, reporterId, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ListingReportConflictException("Bạn đã báo cáo tin đăng này và báo cáo đang chờ kiểm duyệt.");
        }
    }

    private static string NormalizeNote(string? note)
    {
        var trimmed = note?.Trim() ?? string.Empty;
        return trimmed.Length <= CreateListingReportRequest.MaxNoteLength
            ? trimmed
            : throw RequestValidationException.For(
                "note",
                $"Ghi chú tối đa {CreateListingReportRequest.MaxNoteLength} ký tự.");
    }

    private static string? ParseFilter(
        string? value,
        Func<string?, string?> normalize,
        IReadOnlyList<string> allowed,
        string field)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return normalize(value)
            ?? throw RequestValidationException.For(field, $"Giá trị '{value}' không hợp lệ. Chọn một trong: {string.Join(", ", allowed)}.");
    }

    private static ListingReportDto ToDto(ListingReportDocument report, ListingDocument? listing, int openReportsForListing) => new()
    {
        ReportId = report.Id,
        ListingId = report.ListingId,
        ListingTitle = listing?.Title ?? string.Empty,
        CampusId = listing?.CampusId ?? CampusIds.Default,
        ReporterId = report.ReporterId,
        Reason = report.Reason,
        Note = report.Note,
        Status = report.Status,
        OpenReportsForListing = openReportsForListing,
        CreatedAt = report.CreatedAt,
        ResolvedBy = report.ResolvedBy,
        ResolutionNote = report.ResolutionNote,
        ResolvedAt = report.ResolvedAt
    };
}
