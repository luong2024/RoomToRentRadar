using System.ComponentModel.DataAnnotations;

namespace RoomToRentRadar.Shared.Dtos;

/// <summary>US12 — lý do báo cáo tin đăng sai sự thật.</summary>
public static class ListingReportReasons
{
    public const string FakePhoto = "FakePhoto";
    public const string WrongPrice = "WrongPrice";
    public const string RentedOut = "RentedOut";

    public static readonly IReadOnlyList<string> All = [FakePhoto, WrongPrice, RentedOut];

    /// <summary>Chuẩn hóa không phân biệt hoa thường; null nếu không hợp lệ.</summary>
    public static string? Normalize(string? reason) =>
        All.FirstOrDefault(r => string.Equals(r, reason?.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>Trạng thái báo cáo trong hàng đợi kiểm duyệt.</summary>
public static class ListingReportStatus
{
    public const string Open = "Open";
    public const string Resolved = "Resolved";
    public const string Dismissed = "Dismissed";

    public static readonly IReadOnlyList<string> All = [Open, Resolved, Dismissed];

    public static string? Normalize(string? status) =>
        All.FirstOrDefault(s => string.Equals(s, status?.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>Body của POST /api/v1/listings/{listingId}/reports.</summary>
public sealed class CreateListingReportRequest
{
    public const int MaxNoteLength = 500;

    /// <summary>FakePhoto | WrongPrice | RentedOut.</summary>
    [Required]
    public string Reason { get; set; } = string.Empty;

    /// <summary>Mô tả thêm (không bắt buộc, tối đa 500 ký tự).</summary>
    [MaxLength(MaxNoteLength)]
    public string? Note { get; set; }
}

/// <summary>Xác nhận đã tiếp nhận báo cáo (HTTP 201).</summary>
public sealed class ListingReportCreatedResponse
{
    public string ReportId { get; set; } = string.Empty;

    public string ListingId { get; set; } = string.Empty;

    public string Reason { get; set; } = string.Empty;

    public string Status { get; set; } = ListingReportStatus.Open;

    public DateTimeOffset CreatedAt { get; set; }

    public string Message { get; set; } = string.Empty;
}

/// <summary>Một báo cáo trong hàng đợi kiểm duyệt.</summary>
public sealed class ListingReportDto
{
    public string ReportId { get; set; } = string.Empty;

    public string ListingId { get; set; } = string.Empty;

    public string ListingTitle { get; set; } = string.Empty;

    public string CampusId { get; set; } = CampusIds.Default;

    public string ReporterId { get; set; } = string.Empty;

    public string Reason { get; set; } = string.Empty;

    public string Note { get; set; } = string.Empty;

    public string Status { get; set; } = ListingReportStatus.Open;

    /// <summary>Số báo cáo đang mở của cùng tin đăng — giúp ưu tiên xử lý.</summary>
    public int OpenReportsForListing { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string? ResolvedBy { get; set; }

    public string? ResolutionNote { get; set; }

    public DateTimeOffset? ResolvedAt { get; set; }
}

/// <summary>Response của GET /api/v1/moderation/reports.</summary>
public sealed class ListingReportQueueResponse
{
    public string? StatusFilter { get; set; }

    public string? ReasonFilter { get; set; }

    public int TotalCount { get; set; }

    public int OpenCount { get; set; }

    public List<ListingReportDto> Items { get; set; } = [];
}

/// <summary>Body của PUT /api/v1/moderation/reports/{listingId}/{reportId}.</summary>
public sealed class ResolveListingReportRequest
{
    /// <summary>Resolved (báo cáo đúng, đã xử lý) | Dismissed (báo cáo không chính xác).</summary>
    [Required]
    public string Status { get; set; } = string.Empty;

    [MaxLength(CreateListingReportRequest.MaxNoteLength)]
    public string? Note { get; set; }
}
