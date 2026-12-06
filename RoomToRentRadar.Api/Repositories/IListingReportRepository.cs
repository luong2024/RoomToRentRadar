using RoomToRentRadar.Api.Models;

namespace RoomToRentRadar.Api.Repositories;

/// <summary>US12 / T12.1 — lưu trữ báo cáo tin đăng (container ModerationReports, partition /listingId).</summary>
public interface IListingReportRepository
{
    Task<ListingReportDocument> AddAsync(ListingReportDocument report, CancellationToken cancellationToken = default);

    Task<ListingReportDocument?> GetAsync(string listingId, string reportId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ListingReportDocument>> GetByListingIdAsync(string listingId, CancellationToken cancellationToken = default);

    /// <summary>Toàn bộ báo cáo (cross-partition) — dùng cho hàng đợi kiểm duyệt.</summary>
    Task<IReadOnlyList<ListingReportDocument>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<ListingReportDocument> UpdateAsync(ListingReportDocument report, CancellationToken cancellationToken = default);
}
