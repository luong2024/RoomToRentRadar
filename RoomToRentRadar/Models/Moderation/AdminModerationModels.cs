using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Infrastructure.Api;

namespace RoomToRentRadar.Models.Moderation;

/// <summary>
/// Moderation lifecycle state returned by the admin moderation API (T14.1).
/// </summary>
[JsonConverter(typeof(FlexibleRoomModerationStatusJsonConverter))]
public enum RoomModerationStatus
{
    Pending = 0,
    Approved = 1,
    Rejected = 2,
    Unpublished = 3,
    Removed = 4
}

/// <summary>
/// Accepts both numeric enum values (ASP.NET Core default) and case-insensitive string names.
/// </summary>
public sealed class FlexibleRoomModerationStatusJsonConverter : JsonConverter<RoomModerationStatus>
{
    public override RoomModerationStatus Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var numericValue) &&
            Enum.IsDefined(typeof(RoomModerationStatus), numericValue))
        {
            return (RoomModerationStatus)numericValue;
        }

        if (reader.TokenType == JsonTokenType.String)
        {
            var raw = reader.GetString();
            if (Enum.TryParse<RoomModerationStatus>(raw, ignoreCase: true, out var parsed))
            {
                return parsed;
            }

            if (int.TryParse(raw, out var parsedInt) && Enum.IsDefined(typeof(RoomModerationStatus), parsedInt))
            {
                return (RoomModerationStatus)parsedInt;
            }
        }

        throw new JsonException($"Invalid {nameof(RoomModerationStatus)} value.");
    }

    public override void Write(Utf8JsonWriter writer, RoomModerationStatus value, JsonSerializerOptions options) =>
        writer.WriteNumberValue((int)value);
}

/// <summary>
/// Represents a pending room listing awaiting administrator moderation.
/// Maps from backend <c>PendingRoomModerationDto</c>.
/// </summary>
public sealed record PendingRoomModerationItem(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("campusId")] string CampusId,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("price")] decimal Price,
    [property: JsonPropertyName("deposit")] decimal? Deposit,
    [property: JsonPropertyName("currency")] string Currency,
    [property: JsonPropertyName("area")] double Area,
    [property: JsonPropertyName("roomType")] string RoomType,
    [property: JsonPropertyName("address")] string Address,
    [property: JsonPropertyName("thumbnailUrl")] string? ThumbnailUrl,
    [property: JsonPropertyName("imageUrls")] IReadOnlyList<string> ImageUrls,
    [property: JsonPropertyName("amenities")] IReadOnlyList<string> Amenities,
    [property: JsonPropertyName("houseRules")] IReadOnlyList<string> HouseRules,
    [property: JsonPropertyName("latitude")] double? Latitude,
    [property: JsonPropertyName("longitude")] double? Longitude,
    [property: JsonPropertyName("landlordId")] Guid? LandlordId,
    [property: JsonPropertyName("landlordName")] string? LandlordName,
    [property: JsonPropertyName("landlordEmail")] string? LandlordEmail,
    [property: JsonPropertyName("landlordPhone")] string LandlordPhone,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("moderationStatus")] RoomModerationStatus ModerationStatus,
    [property: JsonPropertyName("createdAt")] DateTimeOffset CreatedAt,
    [property: JsonPropertyName("lastUpdatedAt")] DateTimeOffset? LastUpdatedAt) : INotifyPropertyChanged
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
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanModerate)));
        }
    }

    [JsonIgnore]
    public bool CanModerate => !_isStaleOrLocked;

    [JsonIgnore]
    public Guid? RoomGuid => Guid.TryParse(Id, out var parsed) ? parsed : null;

    [JsonIgnore]
    public string? DisplayThumbnailUrl =>
        MediaUrlResolver.ResolveImageUrl(
            !string.IsNullOrWhiteSpace(ThumbnailUrl)
                ? ThumbnailUrl
                : ImageUrls?.FirstOrDefault());

    [JsonIgnore]
    public IReadOnlyList<string> ResolvedImageUrls
    {
        get
        {
            var resolved = (ImageUrls ?? [])
                .Select(url => MediaUrlResolver.ResolveImageUrl(url))
                .Where(url => !string.IsNullOrWhiteSpace(url))
                .Select(url => url!)
                .Distinct(StringComparer.Ordinal)
                .ToList();

            if (resolved.Count == 0 && !string.IsNullOrWhiteSpace(DisplayThumbnailUrl))
            {
                resolved.Add(DisplayThumbnailUrl);
            }

            return resolved;
        }
    }

    [JsonIgnore]
    public int PhotoCount => ResolvedImageUrls.Count;

    [JsonIgnore]
    public bool HasImages => PhotoCount > 0;

    [JsonIgnore]
    public string FormattedPhotoCount => PhotoCount == 1 ? "1 ảnh" : $"{PhotoCount} ảnh";

    [JsonIgnore]
    public string FormattedPrice => $"{Price:N0} ₫/tháng";

    [JsonIgnore]
    public string FormattedDeposit => Deposit is > 0 ? $"Cọc {Deposit.Value:N0} ₫" : "Không yêu cầu cọc";

    [JsonIgnore]
    public string FormattedArea => Area > 0 ? $"{Area:0.#} m²" : "—";

    [JsonIgnore]
    public string RoomTypeDisplayText => RoomType switch
    {
        "BoardingRoom" => "Phòng trọ",
        "MiniApartment" => "Căn hộ mini",
        "WholeHouse" => "Nhà nguyên căn",
        "Dormitory" => "Ký túc xá",
        "PrivateRoom" => "Phòng riêng",
        "SharedRoom" => "Ở ghép",
        _ => string.IsNullOrWhiteSpace(RoomType) ? "Phòng trọ" : RoomType
    };

    [JsonIgnore]
    public string CampusDisplayText => CampusId switch
    {
        "campus-ictu" => "ICTU",
        "campus-tnut" => "TNUT",
        "campus-tnue" => "TNUE",
        "campus-tump" => "TUMP",
        "campus-tuaf" => "TUAF",
        _ => string.IsNullOrWhiteSpace(CampusId) ? "ICTU" : CampusId.ToUpperInvariant()
    };

    [JsonIgnore]
    public string LandlordDisplayName =>
        !string.IsNullOrWhiteSpace(LandlordName)
            ? LandlordName.Trim()
            : (!string.IsNullOrWhiteSpace(LandlordEmail) ? LandlordEmail.Trim() : "Chủ trọ");

    [JsonIgnore]
    public string LandlordPhoneDisplay =>
        string.IsNullOrWhiteSpace(LandlordPhone) ? "Chưa cung cấp SĐT" : LandlordPhone.Trim();

    [JsonIgnore]
    public bool HasLandlordEmail => !string.IsNullOrWhiteSpace(LandlordEmail);

    [JsonIgnore]
    public string SubmittedAtDisplay => $"Gửi duyệt: {CreatedAt.ToLocalTime():dd/MM/yyyy HH:mm}";

    [JsonIgnore]
    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);

    [JsonIgnore]
    public string DescriptionDisplay =>
        HasDescription ? Description.Trim() : "Chủ trọ chưa nhập mô tả chi tiết cho phòng này.";

    [JsonIgnore]
    public bool HasAmenities => Amenities is { Count: > 0 };

    [JsonIgnore]
    public string AmenitiesSummaryText =>
        HasAmenities ? string.Join(" • ", Amenities.Where(a => !string.IsNullOrWhiteSpace(a))) : "Chưa cập nhật tiện ích";

    [JsonIgnore]
    public bool HasHouseRules => HouseRules is { Count: > 0 };

    [JsonIgnore]
    public string HouseRulesSummaryText =>
        HasHouseRules ? string.Join(" • ", HouseRules.Where(r => !string.IsNullOrWhiteSpace(r))) : "Chưa cập nhật nội quy";
}

/// <summary>
/// Maps from backend <c>RoomModerationDecisionDto</c>.
/// </summary>
public sealed record RoomModerationDecisionResult(
    [property: JsonPropertyName("roomId")] string RoomId,
    [property: JsonPropertyName("campusId")] string CampusId,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("moderationStatus")] RoomModerationStatus ModerationStatus,
    [property: JsonPropertyName("isVerified")] bool IsVerified,
    [property: JsonPropertyName("moderatedBy")] Guid ModeratedBy,
    [property: JsonPropertyName("moderatedAt")] DateTimeOffset ModeratedAt,
    [property: JsonPropertyName("rejectionReason")] string? RejectionReason);

/// <summary>
/// JSON request body for <c>POST /api/v1/admin/rooms/{id}/reject</c>.
/// </summary>
public sealed record RejectRoomModerationPayload(
    [property: JsonPropertyName("reason")] string Reason);

public enum AdminModerationErrorKind
{
    None = 0,
    Validation,
    Unauthorized,
    Forbidden,
    NotFound,
    Conflict,
    Network,
    Server,
    Unknown
}

public enum ModerationBannerVariant
{
    Approved = 0,
    Rejected = 1,
    ConflictWarning = 2,
    Removed = 3
}

/// <summary>
/// Normalized result returned by <see cref="RoomToRentRadar.Services.Moderation.IAdminModerationService.GetPendingRoomsAsync"/>.
/// </summary>
public sealed record AdminModerationQueueResult(
    bool IsSuccess,
    IReadOnlyList<PendingRoomModerationItem> Items,
    int Page,
    int PageSize,
    int TotalCount,
    string? ErrorMessage = null,
    AdminModerationErrorKind ErrorKind = AdminModerationErrorKind.None)
{
    public bool HasMorePages => Page > 0 && PageSize > 0 && ((long)Page * PageSize) < TotalCount;

    public static AdminModerationQueueResult Success(
        IReadOnlyList<PendingRoomModerationItem> items,
        int page,
        int pageSize,
        int totalCount) =>
        new(true, items, page, pageSize, totalCount);

    public static AdminModerationQueueResult Failure(
        string errorMessage,
        AdminModerationErrorKind errorKind = AdminModerationErrorKind.Unknown) =>
        new(false, [], 1, 20, 0, errorMessage, errorKind);
}

/// <summary>
/// Normalized result returned by approve/reject moderation actions.
/// </summary>
public sealed record AdminModerationActionResult(
    bool IsSuccess,
    RoomModerationDecisionResult? Decision = null,
    string? ErrorMessage = null,
    AdminModerationErrorKind ErrorKind = AdminModerationErrorKind.None)
{
    public bool RequiresQueueRefresh =>
        ErrorKind is AdminModerationErrorKind.Conflict or AdminModerationErrorKind.NotFound;

    public static AdminModerationActionResult Success(RoomModerationDecisionResult decision) =>
        new(true, decision);

    public static AdminModerationActionResult Failure(
        string errorMessage,
        AdminModerationErrorKind errorKind = AdminModerationErrorKind.Unknown) =>
        new(false, null, errorMessage, errorKind);
}

public sealed partial class ModerationCampusOption : ObservableObject
{
    public ModerationCampusOption(string? campusId, string displayName, bool isSelected = false)
    {
        CampusId = campusId;
        DisplayName = displayName;
        IsSelected = isSelected;
    }

    public string? CampusId { get; }
    public string DisplayName { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public static IReadOnlyList<ModerationCampusOption> CreateDefaults() =>
    [
        new(null, "Tất cả cơ sở", isSelected: true),
        new("campus-ictu", "ICTU"),
        new("campus-tnut", "TNUT"),
        new("campus-tnue", "TNUE"),
        new("campus-tump", "TUMP"),
        new("campus-tuaf", "TUAF")
    ];
}

public sealed partial class ModerationSortOption : ObservableObject
{
    public ModerationSortOption(string sortOrder, string displayName, bool isSelected = false)
    {
        SortOrder = sortOrder;
        DisplayName = displayName;
        IsSelected = isSelected;
    }

    public string SortOrder { get; }
    public string DisplayName { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public static IReadOnlyList<ModerationSortOption> CreateDefaults() =>
    [
        new("asc", "Cũ nhất trước", isSelected: true),
        new("desc", "Mới nhất trước")
    ];
}

public sealed partial class RejectQuickReasonOption : ObservableObject
{
    public RejectQuickReasonOption(string reasonText, bool isSelected = false)
    {
        ReasonText = reasonText;
        IsSelected = isSelected;
    }

    public string ReasonText { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public static IReadOnlyList<RejectQuickReasonOption> CreateDefaults() =>
    [
        new("Ảnh mờ/thiếu ảnh thực tế"),
        new("Thông tin giá/diện tích không rõ ràng"),
        new("Địa chỉ không chính xác"),
        new("Mô tả phòng hoặc tiện ích chưa trung thực"),
        new("Thông tin liên hệ chủ trọ không hợp lệ")
    ];
}
