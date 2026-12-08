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
    public List<Microsoft.AspNetCore.Http.IFormFile> Photos { get; set; } = [];
    public List<Microsoft.AspNetCore.Http.IFormFile> PanoramaPhotos { get; set; } = [];
    public List<string>? ImageUrlsToRetain { get; set; }
    /// <summary>On update, replace all existing photos with the uploaded photos.</summary>
    public bool ReplaceGallery { get; set; }
}

public sealed record ListingWriteResponse(
    string ListingId,
    string Id,
    string Status,
    IReadOnlyList<string> ImageUrls,
    double? Latitude = null,
    double? Longitude = null);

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
    double? Longitude);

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
    IReadOnlyList<ListingImageResponse>? Images = null);

public sealed record ListingImageResponse(
    string Id,
    string Url,
    bool Is360,
    bool IsCover,
    int DisplayOrder);
