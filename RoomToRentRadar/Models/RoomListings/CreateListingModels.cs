using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Models.MapSearch;

namespace RoomToRentRadar.Models.RoomListings;

public enum ListingPhotoUploadStatus
{
    Pending,
    Uploading,
    Uploaded,
    Failed
}

/// <summary>
/// Represents a selectable room type item with standard code and localized display name.
/// </summary>
public sealed record RoomTypeOption(string Code, string DisplayName, string Icon, string Description)
{
    public static readonly IReadOnlyList<RoomTypeOption> DefaultOptions =
    [
        new("BoardingRoom", "Boarding Room", "🏠", "Traditional student boarding room"),
        new("MiniApartment", "Mini Apartment", "🏢", "Self-contained studio with modern amenities"),
        new("WholeHouse", "Whole House", "🏡", "Private house, ideal for group sharing"),
        new("Dormitory", "Dormitory", "🛏️", "Dormitory bunk bed or shared homestay")
    ];
}

/// <summary>
/// Represents a photo selected from the device for the listing creation form.
/// </summary>
public sealed partial class ListingPhotoItem : ObservableObject
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public required string FilePath { get; init; }
    public required string FileName { get; init; }
    public long FileSizeBytes { get; init; }
    public string ContentType { get; init; } = "image/jpeg";
    public byte[]? ContentBytes { get; init; }
    public Func<Task<Stream>>? StreamOpener { get; init; }
    public bool Is360 { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotCover))]
    public partial bool IsCover { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUploaded))]
    [NotifyPropertyChangedFor(nameof(IsUploading))]
    [NotifyPropertyChangedFor(nameof(IsFailed))]
    [NotifyPropertyChangedFor(nameof(StatusBadgeText))]
    public partial ListingPhotoUploadStatus UploadStatus { get; set; } = ListingPhotoUploadStatus.Pending;

    [ObservableProperty]
    public partial string? UploadError { get; set; }

    [ObservableProperty]
    public partial string? UploadedPhotoId { get; set; }

    [ObservableProperty]
    public partial string? UploadedUrl { get; set; }

    [ObservableProperty]
    public partial string? UploadedForListingId { get; set; }

    public bool IsNotCover => !IsCover;
    public bool IsUploaded => UploadStatus == ListingPhotoUploadStatus.Uploaded;
    public bool IsUploading => UploadStatus == ListingPhotoUploadStatus.Uploading;
    public bool IsFailed => UploadStatus == ListingPhotoUploadStatus.Failed;
    public bool HasConfirmedUpload =>
        IsUploaded &&
        !string.IsNullOrWhiteSpace(UploadedPhotoId) &&
        !string.IsNullOrWhiteSpace(UploadedUrl);

    public bool IsConfirmedForListing(string? listingId) =>
        HasConfirmedUpload &&
        !string.IsNullOrWhiteSpace(listingId) &&
        string.Equals(UploadedForListingId, listingId, StringComparison.Ordinal);

    public void ResetUploadState()
    {
        UploadStatus = ListingPhotoUploadStatus.Pending;
        UploadError = null;
        UploadedPhotoId = null;
        UploadedUrl = null;
        UploadedForListingId = null;
    }

    public string StatusBadgeText => UploadStatus switch
    {
        ListingPhotoUploadStatus.Uploading => "Uploading...",
        ListingPhotoUploadStatus.Uploaded => "Uploaded",
        ListingPhotoUploadStatus.Failed => "Failed",
        _ => FormattedFileSize
    };

    public string FormattedFileSize
    {
        get
        {
            if (FileSizeBytes < 1024)
                return $"{FileSizeBytes} B";
            if (FileSizeBytes < 1024 * 1024)
                return $"{FileSizeBytes / 1024.0:F1} KB";
            return $"{FileSizeBytes / (1024.0 * 1024.0):F1} MB";
        }
    }

    public static string ResolveContentType(string? contentType, string? fileName)
    {
        var normalized = contentType?.Split(';', 2)[0].Trim();
        if (!string.IsNullOrWhiteSpace(normalized) &&
            !string.Equals(normalized, "application/octet-stream", StringComparison.OrdinalIgnoreCase))
        {
            return string.Equals(normalized, "image/jpg", StringComparison.OrdinalIgnoreCase)
                ? "image/jpeg"
                : normalized;
        }

        var extension = Path.GetExtension(fileName ?? string.Empty);
        return string.Equals(extension, ".png", StringComparison.OrdinalIgnoreCase)
            ? "image/png"
            : "image/jpeg";
    }

    public async Task<Stream> OpenReadStreamAsync()
    {
        if (StreamOpener != null)
        {
            var stream = await StreamOpener();
            if (stream == null || !stream.CanRead)
            {
                throw new InvalidOperationException($"Unable to open data stream for image '{FileName}'.");
            }
            return stream;
        }

        if (ContentBytes != null)
        {
            return new MemoryStream(ContentBytes);
        }

        if (!string.IsNullOrWhiteSpace(FilePath) && File.Exists(FilePath))
        {
            return File.OpenRead(FilePath);
        }

        throw new FileNotFoundException($"Image file not found: '{FilePath}'", FilePath);
    }
}

/// <summary>
/// Data transfer object holding validated listing submission payload with actual photo streams.
/// </summary>
public sealed record CreateListingRequest(
    string Title,
    string Address,
    decimal MonthlyRentVnd,
    decimal DepositVnd,
    double AreaM2,
    string RoomType,
    string? Description,
    IReadOnlyList<ListingPhotoItem> Photos,
    IReadOnlyList<string>? PhotoUrls = null)
{
    public GeoCoordinate? Location { get; init; }
    public ListingExtendedMultipartPayload? ExtendedPayload { get; init; }
    public IReadOnlyList<ListingPhotoItem>? PanoramaPhotos { get; init; }
    public bool? PublishImmediately { get; init; }
    public int? CoverPhotoIndex { get; init; }
    public string? IdempotencyKey { get; init; }
}

/// <summary>
/// Result returned after submitting a listing creation request.
/// </summary>
public sealed record CreateListingResult(
    bool IsSuccess,
    string? ListingId = null,
    string? ErrorMessage = null)
{
    public GeoCoordinate? PersistedLocation { get; init; }
    public bool HasLocationResponseWarning { get; init; }
    public bool HasLocationError { get; init; }
    public bool IsPublished { get; init; }
    public string? CoverImageId { get; init; }
    public IReadOnlyList<ListingImageModel>? Images { get; init; }
    public IReadOnlyCollection<string>? ValidationErrorFields { get; init; }

    public static CreateListingResult Success(string listingId) => new(true, listingId);
    public static CreateListingResult Failure(string errorMessage) => new(false, null, errorMessage);
}
