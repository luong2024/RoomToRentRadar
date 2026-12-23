using RoomToRentRadar.Application.DTOs;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;

public sealed class ListingFormRequest
{
    public string? Title { get; set; }
    public string? Address { get; set; }
    public decimal MonthlyRentVnd { get; set; }
    public decimal DepositVnd { get; set; }
    public double AreaM2 { get; set; }
    public string? RoomType { get; set; }
    public string? Description { get; set; }
    public string? Latitude { get; set; }
    public string? Longitude { get; set; }
    public string? CampusId { get; set; }
    public string? AvailableRoomCount { get; set; }
    public string? MaxOccupants { get; set; }
    public string? AvailableFrom { get; set; }
    public string? ProvinceCode { get; set; }
    public string? WardCode { get; set; }
    public string? StreetAddress { get; set; }
    public string? Fees { get; set; }
    public string? OtherFees { get; set; }
    public string? ContactInformation { get; set; }
    public string? Amenities { get; set; }
    public string? Facilities { get; set; }
    public string? RentalRules { get; set; }
    public List<Microsoft.AspNetCore.Http.IFormFile> Photos { get; set; } = [];
    public List<Microsoft.AspNetCore.Http.IFormFile> PanoramaPhotos { get; set; } = [];
    public List<string>? ImageUrlsToRetain { get; set; }
    public List<string>? PanoramaUrlsToRetain { get; set; }
    /// <summary>On update, replace all existing photos with the uploaded photos.</summary>
    public bool ReplaceGallery { get; set; }
    /// <summary>On update, remove all existing 360° panorama photos (optionally replacing them with newly uploaded panoramas).</summary>
    public bool ReplacePanoramas { get; set; }
    public string? PublishImmediately { get; set; }
    public string? CoverImageId { get; set; }
    public string? CoverPhotoIndex { get; set; }
}

public sealed record PublishListingRequest(string? CoverImageId = null);

public sealed record SelectListingCoverRequest(string CoverImageId);

public sealed record ListingWriteResponse(
    string ListingId,
    string Id,
    string Status,
    IReadOnlyList<string> ImageUrls,
    double? Latitude = null,
    double? Longitude = null,
    bool IsPublished = false,
    bool IsVerified = false,
    bool IsPubliclyVisible = false,
    string? CoverImageId = null,
    string? CoverImageUrl = null,
    IReadOnlyList<ListingImageDto>? Images = null);

public sealed record ListingCoordinatesResponse(string ListingId, double? Latitude, double? Longitude);

public sealed record LandlordListingSummaryResponse(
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
    bool CanPublish = false);

public sealed record LandlordListingDetailResponse(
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
    string? CoverImageId = null,
    string? CoverImageUrl = null,
    IReadOnlyList<ListingImageDto>? Images = null);
