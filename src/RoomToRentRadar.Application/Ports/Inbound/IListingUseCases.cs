namespace RoomToRentRadar.Application.Ports.Inbound;

using RoomToRentRadar.Application.Common;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;

public static class ListingPhotoLimits
{
    public const int MaxCount = RoomPhoto.MaxPhotosPerRoom;
    public const int Max360Count = RoomPhoto.Max360PhotosPerRoom;
    public const int MinStandardCountForPublish = RoomPhoto.MinStandardPhotosForPublish;
    public const long MaxBytesPerPhoto = RoomPhoto.MaxFileSizeBytes;
}

public sealed record ListingImageUpload(Func<Stream> OpenReadStream, string FileName, string ContentType, long Length);

public sealed record UtilityFeeInput(decimal? Amount, FeeBillingType BillingType);

public sealed record AdditionalFeeInput(string? Name, decimal? Amount, FeeBillingType BillingType);

public sealed record RentalFeesPatch
{
    public OptionalField<UtilityFeeInput?> ElectricityFee { get; init; }
    public OptionalField<UtilityFeeInput?> WaterFee { get; init; }
    public OptionalField<UtilityFeeInput?> GarbageFee { get; init; }
    public OptionalField<UtilityFeeInput?> InternetFee { get; init; }
    public OptionalField<UtilityFeeInput?> ParkingFee { get; init; }
}

public sealed record ContactInformationPatch
{
    public OptionalField<string?> ContactName { get; init; }
    public OptionalField<string?> ContactPhone { get; init; }
    public OptionalField<string?> ContactZalo { get; init; }
    public OptionalField<LandlordType?> LandlordType { get; init; }
}

public sealed record RoomFacilitiesPatch
{
    public OptionalField<FacilityAccessType?> WashingMachineType { get; init; }
    public OptionalField<FacilityAccessType?> BathroomType { get; init; }
    public OptionalField<FacilityAccessType?> KitchenType { get; init; }
    public OptionalField<FacilityAccessType?> ParkingType { get; init; }
}

public sealed record RentalRulesPatch
{
    public OptionalField<AccessHoursType?> AccessHoursType { get; init; }
    public OptionalField<TimeOnly?> CurfewTime { get; init; }
    public OptionalField<bool?> LivesWithLandlord { get; init; }
    public OptionalField<bool?> AllowsPets { get; init; }
    public OptionalField<bool?> AllowsCooking { get; init; }
    public OptionalField<VisitorPolicy?> VisitorPolicy { get; init; }
    public OptionalField<string?> VisitorConditions { get; init; }
    public OptionalField<TenantGenderPreference?> TenantGenderPreference { get; init; }
    public OptionalField<int?> MinimumLeaseMonths { get; init; }
    public OptionalField<int?> PaymentCycleMonths { get; init; }
    public OptionalField<bool?> HasRentalContract { get; init; }
}

public sealed record ListingWriteRequest(
    string? Title,
    string? Address,
    decimal MonthlyRentVnd,
    decimal DepositVnd,
    double AreaM2,
    string? RoomType,
    string? Description,
    IReadOnlyList<ListingImageUpload> Photos,
    IReadOnlyList<string>? ImageUrlsToRetain = null,
    double? Latitude = null,
    double? Longitude = null,
    string? CampusId = null)
{
    public OptionalField<int?> AvailableRoomCount { get; init; }
    public OptionalField<int?> MaxOccupants { get; init; }
    public OptionalField<DateOnly?> AvailableFrom { get; init; }
    public OptionalField<string?> ProvinceCode { get; init; }
    public OptionalField<string?> WardCode { get; init; }
    public OptionalField<string?> StreetAddress { get; init; }
    public OptionalField<RentalFeesPatch?> Fees { get; init; }
    public OptionalField<IReadOnlyList<AdditionalFeeInput>?> OtherFees { get; init; }
    public OptionalField<ContactInformationPatch?> ContactInformation { get; init; }
    public OptionalField<IReadOnlyList<string>?> Amenities { get; init; }
    public OptionalField<RoomFacilitiesPatch?> Facilities { get; init; }
    public OptionalField<RentalRulesPatch?> RentalRules { get; init; }
    public bool? PublishImmediately { get; init; }
    public IReadOnlyList<ListingImageUpload>? PanoramaPhotos { get; init; }
    public IReadOnlyList<string>? PanoramaUrlsToRetain { get; init; }
    public string? CoverImageId { get; init; }
    public int? CoverPhotoIndex { get; init; }
    public string? IdempotencyKey { get; init; }
}

public sealed record ListingWriteResult(
    string ListingId,
    string Status,
    IReadOnlyList<string> ImageUrls,
    GeoLocation? Location = null,
    bool IsPublished = false,
    bool IsVerified = false,
    bool IsPubliclyVisible = false,
    string? CoverImageId = null,
    string? CoverImageUrl = null,
    IReadOnlyList<ListingImageDto>? Images = null);

public sealed record ListingCoordinatesResult(string ListingId, GeoLocation? Location);

public sealed record AdministrativeAddressDetail(
    string ProvinceCode,
    string ProvinceName,
    string WardCode,
    string WardName,
    string StreetAddress);

public interface IGetListingCoordinatesUseCase
{
    Task<ListingCoordinatesResult> ExecuteAsync(Guid ownerId, string listingId, CancellationToken cancellationToken = default);
}

public interface ICreateListingUseCase
{
    Task<ListingWriteResult> ExecuteAsync(Guid ownerId, ListingWriteRequest request, CancellationToken cancellationToken = default);
}

public interface IUpdateListingUseCase
{
    Task<ListingWriteResult> ExecuteAsync(Guid ownerId, string listingId, ListingWriteRequest request, CancellationToken cancellationToken = default);
}

public interface IUnpublishListingUseCase
{
    Task ExecuteAsync(Guid ownerId, string listingId, CancellationToken cancellationToken = default);
}

public interface IPublishListingUseCase
{
    Task<ListingWriteResult> ExecuteAsync(
        Guid ownerId,
        string listingId,
        string? coverImageId = null,
        CancellationToken cancellationToken = default);
}

public interface ISelectListingCoverUseCase
{
    Task<ListingWriteResult> ExecuteAsync(
        Guid ownerId,
        string listingId,
        string coverImageId,
        CancellationToken cancellationToken = default);
}

public sealed record LandlordListingSummary(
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
    GeoLocation? Location,
    bool CanPublish = false);

public sealed record LandlordListingDetail(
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
    GeoLocation? Location,
    int? AvailableRoomCount = null,
    int? MaxOccupants = null,
    DateOnly? AvailableFrom = null,
    RentalFees? RentalFees = null,
    AdministrativeAddressDetail? AdministrativeAddress = null,
    ContactInformation? ContactInformation = null,
    IReadOnlyList<string>? Amenities = null,
    RoomFacilities? Facilities = null,
    RentalRules? RentalRules = null,
    string? CoverImageId = null,
    string? CoverImageUrl = null,
    IReadOnlyList<ListingImageDto>? Images = null);

public interface IGetLandlordListingsUseCase
{
    Task<IReadOnlyList<LandlordListingSummary>> ExecuteAsync(Guid ownerId, CancellationToken cancellationToken = default);
}

public interface IGetLandlordListingDetailUseCase
{
    Task<LandlordListingDetail> ExecuteAsync(Guid ownerId, string listingId, CancellationToken cancellationToken = default);
}
