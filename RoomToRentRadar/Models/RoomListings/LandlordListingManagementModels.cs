using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Models.MapSearch;

namespace RoomToRentRadar.Models.RoomListings;

/// <summary>
/// Summary projection of a landlord-owned listing displayed in My Listings.
/// </summary>
public sealed record LandlordListingSummaryModel(
    string ListingId,
    string Title,
    string Address,
    decimal MonthlyRentVnd,
    decimal DepositVnd,
    double AreaM2,
    string RoomType,
    string Status,
    string ModerationState,
    bool IsVerified,
    bool IsPubliclyVisible,
    string? ThumbnailUrl,
    int PhotoCount,
    DateTime CreatedAtUtc,
    DateTime? LastUpdatedUtc,
    double? Latitude,
    double? Longitude,
    [property: JsonPropertyName("canPublish")] bool? ServerCanPublish = null)
{
    public string? DisplayThumbnailUrl => MediaUrlResolver.ResolveImageUrl(ThumbnailUrl);

    public string FormattedPrice => $"{MonthlyRentVnd:N0} ₫ / month";

    public string FormattedDeposit => DepositVnd > 0 ? $"Deposit {DepositVnd:N0} ₫" : "No deposit";

    public string FormattedArea => AreaM2 > 0 ? $"{AreaM2:0.#} m²" : "—";

    public string FormattedPhotoCount => PhotoCount == 1 ? "1 photo" : $"{PhotoCount} photos";

    public string RoomTypeDisplayText => RoomType switch
    {
        "BoardingRoom" => "Boarding Room",
        "MiniApartment" => "Mini Apartment",
        "WholeHouse" => "Whole House",
        "Dormitory" => "Dormitory",
        _ => string.IsNullOrWhiteSpace(RoomType) ? "Room" : RoomType
    };

    [JsonIgnore]
    public bool IsRemoved => string.Equals(ModerationState, "Removed", StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public bool CanEdit => !IsRemoved;

    public string StatusDisplayText => IsRemoved
        ? "Removed"
        : ModerationState switch
        {
            "Verified" when IsPubliclyVisible => "Published & Verified",
            "Published" => "Published",
            "Unpublished" => "Hidden / Draft",
            "PendingReview" => "Pending Review / Hidden",
            "Rejected" => "Rejected",
            "Rented" => "Rented",
            "UnderMaintenance" => "Under Maintenance",
            _ => Status
        };

    public string StatusBadgeBackgroundHex => IsPubliclyVisible
        ? "#DCFCE7"
        : IsRemoved || string.Equals(ModerationState, "Rejected", StringComparison.OrdinalIgnoreCase)
            ? "#FEE2E2"
            : "#FEF3C7";

    public string StatusBadgeTextHex => IsPubliclyVisible
        ? "#166534"
        : IsRemoved || string.Equals(ModerationState, "Rejected", StringComparison.OrdinalIgnoreCase)
            ? "#B91C1C"
            : "#92400E";

    public bool CanUnpublish => IsPubliclyVisible || IsVerified;

    [JsonIgnore]
    public bool CanPublish =>
        ServerCanPublish ?? (
            !CanUnpublish &&
            !IsRemoved &&
            !string.Equals(ModerationState, "Rejected", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(ModerationState, "PendingReview", StringComparison.OrdinalIgnoreCase));

    public string LastUpdatedDisplay =>
        $"Updated {(LastUpdatedUtc ?? CreatedAtUtc).ToLocalTime():MMM dd, yyyy HH:mm}";
}

public sealed record ListingImageModel(
    string? Id,
    string Url,
    bool Is360 = false,
    [property: JsonPropertyName("isCoverImage")] bool IsCover = false,
    int DisplayOrder = 0);

/// <summary>
/// Full landlord-owned listing projection used to prefill the edit form.
/// </summary>
public sealed record LandlordListingDetailModel(
    string ListingId,
    string Title,
    string Address,
    decimal MonthlyRentVnd,
    decimal DepositVnd,
    double AreaM2,
    string RoomType,
    string Description,
    string Status,
    string ModerationState,
    bool IsVerified,
    bool IsPubliclyVisible,
    IReadOnlyList<string> ImageUrls,
    DateTime CreatedAtUtc,
    DateTime? LastUpdatedUtc,
    double? Latitude,
    double? Longitude,
    int? AvailableRoomCount = null,
    int? MaxOccupants = null,
    string? AvailableFrom = null,
    RentalFeesDto? RentalFees = null,
    AdministrativeAddressDto? AdministrativeAddress = null,
    ContactInformationDto? ContactInformation = null,
    IReadOnlyList<string>? Amenities = null,
    RoomFacilitiesDto? Facilities = null,
    RentalRulesDto? RentalRules = null,
    IReadOnlyList<ListingImageModel>? Images = null,
    string? CoverImageId = null,
    string? CoverImageUrl = null)
{
    public GeoCoordinate? Location =>
        Latitude is double lat && Longitude is double lon && ListingLocation.IsValid(new GeoCoordinate(lat, lon))
            ? new GeoCoordinate(lat, lon)
            : null;
}

/// <summary>
/// Represents either a retained remote listing image or a newly picked local photo.
/// </summary>
public sealed partial class EditListingPhotoItem : ObservableObject
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string? RemotePhotoId { get; init; }
    public bool IsExisting { get; init; }
    public bool Is360 { get; init; }
    public string? RemoteUrl { get; init; }
    public ListingPhotoItem? LocalPhoto { get; init; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotCover))]
    public partial bool IsCover { get; set; }

    public bool IsNotCover => !IsCover;

    public string DisplaySource => IsExisting
        ? (MediaUrlResolver.ResolveImageUrl(RemoteUrl) ?? string.Empty)
        : (LocalPhoto?.FilePath ?? string.Empty);

    public string DisplayBadgeText => IsExisting
        ? "Saved"
        : (LocalPhoto?.StatusBadgeText ?? "New");

    public static EditListingPhotoItem FromRemoteUrl(
        string url,
        bool is360 = false,
        string? remotePhotoId = null,
        bool isCover = false) => new()
    {
        IsExisting = true,
        Is360 = is360,
        RemoteUrl = url,
        RemotePhotoId = remotePhotoId,
        IsCover = isCover
    };

    public static EditListingPhotoItem FromLocalPhoto(ListingPhotoItem photo, bool? is360 = null)
    {
        var item = new EditListingPhotoItem
        {
            IsExisting = false,
            Is360 = is360 ?? photo.Is360,
            LocalPhoto = photo,
            IsCover = photo.IsCover
        };
        photo.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(ListingPhotoItem.UploadStatus)
                or nameof(ListingPhotoItem.StatusBadgeText)
                or nameof(ListingPhotoItem.UploadError))
            {
                item.OnPropertyChanged(nameof(DisplayBadgeText));
            }
        };
        return item;
    }
}

/// <summary>
/// Payload for updating an existing landlord listing.
/// </summary>
public sealed record UpdateListingRequest(
    string ListingId,
    string Title,
    string Address,
    decimal MonthlyRentVnd,
    decimal DepositVnd,
    double AreaM2,
    string RoomType,
    string? Description,
    IReadOnlyList<string> RetainedImageUrls,
    IReadOnlyList<ListingPhotoItem> NewPhotos,
    GeoCoordinate? Location = null,
    ListingExtendedMultipartPayload? ExtendedPayload = null,
    IReadOnlyList<ListingPhotoItem>? NewPanoramaPhotos = null,
    IReadOnlyList<string>? RetainedPanoramaUrls = null,
    string? CoverImageId = null,
    int? CoverPhotoIndex = null);

/// <summary>
/// Result of an update or unpublish listing operation.
/// </summary>
public sealed record ListingManagementOperationResult(
    bool IsSuccess,
    string? ErrorMessage = null,
    string? ListingId = null,
    IReadOnlyList<string>? UpdatedImageUrls = null,
    GeoCoordinate? PersistedLocation = null,
    bool HasLocationError = false,
    bool HasConflictError = false,
    bool IsPublished = false,
    string? CoverImageId = null,
    IReadOnlyList<ListingImageModel>? Images = null,
    IReadOnlyCollection<string>? ValidationErrorFields = null)
{
    public static ListingManagementOperationResult Success(
        string? listingId = null,
        IReadOnlyList<string>? updatedImageUrls = null,
        GeoCoordinate? persistedLocation = null,
        bool isPublished = false,
        string? coverImageId = null,
        IReadOnlyList<ListingImageModel>? images = null) =>
        new(true, null, listingId, updatedImageUrls, persistedLocation, false, false, isPublished, coverImageId, images, null);

    public static ListingManagementOperationResult Failure(
        string errorMessage,
        bool hasLocationError = false,
        bool hasConflictError = false,
        IReadOnlyCollection<string>? validationErrorFields = null) =>
        new(false, errorMessage, null, null, null, hasLocationError, hasConflictError, false, null, null, validationErrorFields);
}
