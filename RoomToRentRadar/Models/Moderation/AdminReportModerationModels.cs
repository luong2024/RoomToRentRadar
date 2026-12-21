using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace RoomToRentRadar.Models.Moderation;

/// <summary>
/// Active tab on the Admin Moderation screen (T14.4 / US14).
/// </summary>
public enum AdminModerationSection
{
    Reports = 0,
    PendingListings = 1
}

/// <summary>
/// Lifecycle status of a user-submitted listing report (matches backend <c>ReportStatus</c>).
/// </summary>
[JsonConverter(typeof(FlexibleModerationReportStatusJsonConverter))]
public enum ModerationReportStatus
{
    Pending = 0,
    InReview = 1,
    Resolved = 2,
    Dismissed = 3
}

/// <summary>
/// Categorizes why a user reported a listing (matches backend <c>ReportReason</c>).
/// </summary>
[JsonConverter(typeof(FlexibleModerationReportReasonJsonConverter))]
public enum ModerationReportReason
{
    InaccurateInfo = 1,
    SuspectedScam = 2,
    AlreadyRented = 3,
    DuplicateListing = 4,
    InappropriateContent = 5,
    Other = 99
}

public sealed class FlexibleModerationReportStatusJsonConverter : JsonConverter<ModerationReportStatus>
{
    public override ModerationReportStatus Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var numericValue) &&
            Enum.IsDefined(typeof(ModerationReportStatus), numericValue))
        {
            return (ModerationReportStatus)numericValue;
        }

        if (reader.TokenType == JsonTokenType.String)
        {
            var raw = reader.GetString();
            if (Enum.TryParse<ModerationReportStatus>(raw, ignoreCase: true, out var parsed))
            {
                return parsed;
            }

            if (int.TryParse(raw, out var parsedInt) && Enum.IsDefined(typeof(ModerationReportStatus), parsedInt))
            {
                return (ModerationReportStatus)parsedInt;
            }
        }

        throw new JsonException($"Invalid {nameof(ModerationReportStatus)} value.");
    }

    public override void Write(Utf8JsonWriter writer, ModerationReportStatus value, JsonSerializerOptions options) =>
        writer.WriteNumberValue((int)value);
}

public sealed class FlexibleModerationReportReasonJsonConverter : JsonConverter<ModerationReportReason>
{
    public override ModerationReportReason Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var numericValue) &&
            Enum.IsDefined(typeof(ModerationReportReason), numericValue))
        {
            return (ModerationReportReason)numericValue;
        }

        if (reader.TokenType == JsonTokenType.String)
        {
            var raw = reader.GetString();
            if (Enum.TryParse<ModerationReportReason>(raw, ignoreCase: true, out var parsed))
            {
                return parsed;
            }

            if (int.TryParse(raw, out var parsedInt) && Enum.IsDefined(typeof(ModerationReportReason), parsedInt))
            {
                return (ModerationReportReason)parsedInt;
            }
        }

        throw new JsonException($"Invalid {nameof(ModerationReportReason)} value.");
    }

    public override void Write(Utf8JsonWriter writer, ModerationReportReason value, JsonSerializerOptions options) =>
        writer.WriteNumberValue((int)value);
}

/// <summary>
/// Represents a reported room listing in the Admin moderation queue.
/// Maps from backend <c>ModerationReportItemDto</c>.
/// </summary>
public sealed record ModerationReportItem(
    [property: JsonPropertyName("reportId")] string ReportId,
    [property: JsonPropertyName("roomId")] string RoomId,
    [property: JsonPropertyName("roomTitleSnapshot")] string RoomTitleSnapshot,
    [property: JsonPropertyName("roomLandlordId")] Guid? RoomLandlordId,
    [property: JsonPropertyName("reporterUserId")] Guid ReporterUserId,
    [property: JsonPropertyName("reason")] ModerationReportReason Reason,
    [property: JsonPropertyName("note")] string? Note,
    [property: JsonPropertyName("status")] ModerationReportStatus Status,
    [property: JsonPropertyName("createdAtUtc")] DateTimeOffset CreatedAtUtc,
    [property: JsonPropertyName("updatedAtUtc")] DateTimeOffset UpdatedAtUtc,
    [property: JsonPropertyName("reviewedByUserId")] Guid? ReviewedByUserId,
    [property: JsonPropertyName("reviewedAtUtc")] DateTimeOffset? ReviewedAtUtc,
    [property: JsonPropertyName("resolutionNote")] string? ResolutionNote,
    [property: JsonPropertyName("eTag")] string? ETag) : INotifyPropertyChanged
{
    private bool _isStaleOrLocked;

    public event PropertyChangedEventHandler? PropertyChanged;

    [JsonIgnore]
    public bool IsStaleOrLocked
    {
        get => _isStaleOrLocked;
        set
        {
            if (_isStaleOrLocked == value)
            {
                return;
            }

            _isStaleOrLocked = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsStaleOrLocked)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanMarkInReview)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanReviewOrRemove)));
        }
    }

    [JsonIgnore]
    public bool IsOpenReport => Status is ModerationReportStatus.Pending or ModerationReportStatus.InReview;

    [JsonIgnore]
    public bool IsPendingStatus => Status == ModerationReportStatus.Pending;

    [JsonIgnore]
    public bool IsInReviewStatus => Status == ModerationReportStatus.InReview;

    [JsonIgnore]
    public bool IsResolvedStatus => Status == ModerationReportStatus.Resolved;

    [JsonIgnore]
    public bool IsDismissedStatus => Status == ModerationReportStatus.Dismissed;

    [JsonIgnore]
    public bool CanMarkInReview => !_isStaleOrLocked && Status == ModerationReportStatus.Pending;

    [JsonIgnore]
    public bool CanReviewOrRemove => !_isStaleOrLocked && IsOpenReport;

    [JsonIgnore]
    public string RoomTitleDisplay =>
        string.IsNullOrWhiteSpace(RoomTitleSnapshot) ? $"Phòng #{RoomId}" : RoomTitleSnapshot.Trim();

    [JsonIgnore]
    public string ReasonDisplayText => Reason switch
    {
        ModerationReportReason.InaccurateInfo => "Thông tin không chính xác",
        ModerationReportReason.SuspectedScam => "Nghi ngờ lừa đảo",
        ModerationReportReason.AlreadyRented => "Phòng đã cho thuê",
        ModerationReportReason.DuplicateListing => "Tin đăng trùng lặp",
        ModerationReportReason.InappropriateContent => "Nội dung không phù hợp",
        ModerationReportReason.Other => "Lý do khác",
        _ => Reason.ToString()
    };

    [JsonIgnore]
    public string StatusDisplayText => Status switch
    {
        ModerationReportStatus.Pending => "Chờ xử lý",
        ModerationReportStatus.InReview => "Đang xem xét",
        ModerationReportStatus.Resolved => "Đã xử lý",
        ModerationReportStatus.Dismissed => "Đã bác bỏ",
        _ => Status.ToString()
    };

    [JsonIgnore]
    public bool HasNote => !string.IsNullOrWhiteSpace(Note);

    [JsonIgnore]
    public string NoteDisplay => HasNote ? Note!.Trim() : "Người báo cáo không để lại ghi chú chi tiết.";

    [JsonIgnore]
    public bool HasResolutionNote => !string.IsNullOrWhiteSpace(ResolutionNote);

    [JsonIgnore]
    public string CreatedAtDisplay => $"Báo cáo lúc: {CreatedAtUtc.ToLocalTime():dd/MM/yyyy HH:mm}";

    [JsonIgnore]
    public bool HasReviewedAt => ReviewedAtUtc.HasValue;

    [JsonIgnore]
    public string ReviewedAtDisplay => ReviewedAtUtc.HasValue
        ? $"Xử lý lúc: {ReviewedAtUtc.Value.ToLocalTime():dd/MM/yyyy HH:mm}"
        : string.Empty;

    [JsonIgnore]
    public string ReporterShortId => ReporterUserId == Guid.Empty
        ? "—"
        : ReporterUserId.ToString("D")[..8].ToUpperInvariant();
}

/// <summary>
/// JSON request body for <c>PATCH /api/v1/moderation/reports/{reportId}</c>.
/// </summary>
public sealed record ReviewListingReportPayload(
    [property: JsonPropertyName("roomId")] string RoomId,
    [property: JsonPropertyName("status")] ModerationReportStatus Status,
    [property: JsonPropertyName("resolutionNote")] string? ResolutionNote = null,
    [property: JsonPropertyName("expectedETag")] string? ExpectedETag = null);

/// <summary>
/// JSON request body for <c>POST /api/v1/admin/rooms/{id}/remove</c>.
/// </summary>
public sealed record RemoveReportedListingPayload(
    [property: JsonPropertyName("removalReason")] string RemovalReason);

/// <summary>
/// Maps from backend <c>RemoveReportedListingResultDto</c>.
/// </summary>
public sealed record RemoveReportedListingResult(
    [property: JsonPropertyName("roomId")] string RoomId,
    [property: JsonPropertyName("campusId")] string CampusId,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("moderationStatus")] RoomModerationStatus ModerationStatus,
    [property: JsonPropertyName("isVerified")] bool IsVerified,
    [property: JsonPropertyName("isPublished")] bool IsPublished,
    [property: JsonPropertyName("removalReason")] string RemovalReason,
    [property: JsonPropertyName("removedByAdminId")] Guid RemovedByAdminId,
    [property: JsonPropertyName("removedAtUtc")] DateTimeOffset RemovedAtUtc,
    [property: JsonPropertyName("resolvedReportsCount")] int ResolvedReportsCount);

/// <summary>
/// Normalized result returned by <see cref="RoomToRentRadar.Services.Moderation.IAdminModerationService.GetModerationReportsAsync"/>.
/// </summary>
public sealed record AdminReportQueueResult(
    bool IsSuccess,
    IReadOnlyList<ModerationReportItem> Items,
    int Page,
    int PageSize,
    int TotalCount,
    string? ErrorMessage = null,
    AdminModerationErrorKind ErrorKind = AdminModerationErrorKind.None)
{
    public bool HasMorePages => Page > 0 && PageSize > 0 && ((long)Page * PageSize) < TotalCount;

    public static AdminReportQueueResult Success(
        IReadOnlyList<ModerationReportItem> items,
        int page,
        int pageSize,
        int totalCount) =>
        new(true, items, page, pageSize, totalCount);

    public static AdminReportQueueResult Failure(
        string errorMessage,
        AdminModerationErrorKind errorKind = AdminModerationErrorKind.Unknown) =>
        new(false, [], 1, 20, 0, errorMessage, errorKind);
}

/// <summary>
/// Normalized result returned by <see cref="RoomToRentRadar.Services.Moderation.IAdminModerationService.ReviewReportAsync"/>.
/// </summary>
public sealed record AdminReportReviewActionResult(
    bool IsSuccess,
    ModerationReportItem? Report = null,
    string? ErrorMessage = null,
    AdminModerationErrorKind ErrorKind = AdminModerationErrorKind.None)
{
    public bool RequiresQueueRefresh =>
        ErrorKind is AdminModerationErrorKind.Conflict or AdminModerationErrorKind.NotFound;

    public static AdminReportReviewActionResult Success(ModerationReportItem report) =>
        new(true, report);

    public static AdminReportReviewActionResult Failure(
        string errorMessage,
        AdminModerationErrorKind errorKind = AdminModerationErrorKind.Unknown) =>
        new(false, null, errorMessage, errorKind);
}

/// <summary>
/// Normalized result returned by <see cref="RoomToRentRadar.Services.Moderation.IAdminModerationService.RemoveReportedListingAsync"/>.
/// </summary>
public sealed record AdminRemoveListingActionResult(
    bool IsSuccess,
    RemoveReportedListingResult? Result = null,
    string? ErrorMessage = null,
    AdminModerationErrorKind ErrorKind = AdminModerationErrorKind.None)
{
    public bool RequiresQueueRefresh =>
        ErrorKind is AdminModerationErrorKind.Conflict or AdminModerationErrorKind.NotFound;

    public static AdminRemoveListingActionResult Success(RemoveReportedListingResult result) =>
        new(true, result);

    public static AdminRemoveListingActionResult Failure(
        string errorMessage,
        AdminModerationErrorKind errorKind = AdminModerationErrorKind.Unknown) =>
        new(false, null, errorMessage, errorKind);
}

public sealed partial class ReportStatusFilterOption : ObservableObject
{
    public ReportStatusFilterOption(ModerationReportStatus? status, string displayName, bool isSelected = false)
    {
        Status = status;
        DisplayName = displayName;
        IsSelected = isSelected;
    }

    public ModerationReportStatus? Status { get; }
    public string DisplayName { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public static IReadOnlyList<ReportStatusFilterOption> CreateDefaults() =>
    [
        new(ModerationReportStatus.Pending, "Chờ xử lý", isSelected: true),
        new(ModerationReportStatus.InReview, "Đang xem xét"),
        new(ModerationReportStatus.Resolved, "Đã xử lý"),
        new(ModerationReportStatus.Dismissed, "Đã bác bỏ"),
        new(null, "Tất cả")
    ];
}

public sealed partial class RemovalQuickReasonOption : ObservableObject
{
    public RemovalQuickReasonOption(string reasonText, bool isSelected = false)
    {
        ReasonText = reasonText;
        IsSelected = isSelected;
    }

    public string ReasonText { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public static IReadOnlyList<RemovalQuickReasonOption> CreateDefaults() =>
    [
        new("Tin đăng giả mạo hoặc có dấu hiệu lừa đảo tiền cọc"),
        new("Thông tin giá, diện tích hoặc hình ảnh sai sự thật nghiêm trọng"),
        new("Nội dung vi phạm chính sách cộng đồng hoặc chứa thông tin không phù hợp"),
        new("Phòng đã cho thuê nhưng chủ trọ không gỡ sau nhiều báo cáo"),
        new("Tin đăng trùng lặp spam gây ảnh hưởng đến kết quả tìm kiếm")
    ];
}

public sealed partial class ReportResolutionQuickNoteOption : ObservableObject
{
    public ReportResolutionQuickNoteOption(string noteText, bool isSelected = false)
    {
        NoteText = noteText;
        IsSelected = isSelected;
    }

    public string NoteText { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public static IReadOnlyList<ReportResolutionQuickNoteOption> CreateDefaults() =>
    [
        new("Đã xác minh tin đăng hợp lệ, không phát hiện vi phạm"),
        new("Thông tin báo cáo chưa đủ căn cứ để gỡ tin"),
        new("Chủ trọ đã cập nhật lại thông tin phòng chính xác"),
        new("Đã liên hệ nhắc nhở chủ trọ và đóng báo cáo")
    ];
}
