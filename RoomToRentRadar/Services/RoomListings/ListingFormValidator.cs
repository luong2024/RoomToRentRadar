using System.Globalization;
using RoomToRentRadar.Models.RoomListings;

namespace RoomToRentRadar.Services.RoomListings;

/// <summary>
/// Validation results for the landlord listing editor form.
/// </summary>
public sealed record ListingFormValidationResult(
    bool IsValid,
    string? TitleError,
    string? RoomTypeError,
    string? AreaError,
    string? AddressError,
    string? PriceError,
    string? DepositError,
    string? PhotosError,
    string? DescriptionError,
    decimal ParsedPrice,
    decimal ParsedDeposit,
    double ParsedArea);

/// <summary>
/// Pure validation and numeric parsing helper for listing edit forms.
/// </summary>
public static class ListingFormValidator
{
    public const long MaxPhotoSizeBytes = 10L * 1024 * 1024;
    public const int MinPhotosCount = 3;
    public const int MaxPhotosCount = 20;
    public const int MaxPanoramaPhotosCount = 12;

    public static ListingFormValidationResult Validate(
        string? title,
        string? roomType,
        string? areaText,
        string? address,
        string? priceText,
        string? depositText,
        string? description,
        IReadOnlyCollection<EditListingPhotoItem> photos,
        IReadOnlyList<RoomTypeOption> allowedRoomTypes)
    {
        ArgumentNullException.ThrowIfNull(photos);
        ArgumentNullException.ThrowIfNull(allowedRoomTypes);

        string? titleError = null;
        if (string.IsNullOrWhiteSpace(title))
        {
            titleError = "Please enter a listing title.";
        }
        else if (title.Trim().Length < 10 || title.Trim().Length > 100)
        {
            titleError = "Title must be between 10 and 100 characters.";
        }

        string? roomTypeError = null;
        if (string.IsNullOrWhiteSpace(roomType))
        {
            roomTypeError = "Please select a room type.";
        }
        else if (allowedRoomTypes.All(option => !string.Equals(option.Code, roomType, StringComparison.Ordinal)))
        {
            roomTypeError = "Selected room type is invalid.";
        }

        string? areaError = null;
        double parsedArea = 0;
        if (string.IsNullOrWhiteSpace(areaText))
        {
            areaError = "Please enter the room area.";
        }
        else if (!TryParseArea(areaText, out parsedArea))
        {
            areaError = "Area must be a valid number.";
        }
        else if (!double.IsFinite(parsedArea) || parsedArea < 5 || parsedArea > 200)
        {
            areaError = "Area must be between 5 m² and 200 m².";
        }

        string? addressError = null;
        if (string.IsNullOrWhiteSpace(address))
        {
            addressError = "Please enter the room address.";
        }
        else if (address.Trim().Length > 200)
        {
            addressError = "Address cannot exceed 200 characters.";
        }

        string? priceError = null;
        decimal parsedPrice = 0;
        var hasValidPrice = false;
        if (string.IsNullOrWhiteSpace(priceText))
        {
            priceError = "Please enter the monthly rent.";
        }
        else if (!TryParseWholeAmount(priceText, out parsedPrice))
        {
            priceError = "Monthly rent must be a valid number.";
        }
        else if (parsedPrice < 100_000 || parsedPrice > 50_000_000)
        {
            priceError = "Monthly rent must be between 100,000 and 50,000,000 VND.";
        }
        else
        {
            hasValidPrice = true;
        }

        string? depositError = null;
        decimal parsedDeposit = 0;
        if (string.IsNullOrWhiteSpace(depositText))
        {
            depositError = "Please enter the deposit amount (enter 0 if no deposit).";
        }
        else if (!TryParseWholeAmount(depositText, out parsedDeposit))
        {
            depositError = "Deposit must be a valid number.";
        }
        else if (parsedDeposit < 0)
        {
            depositError = "Deposit cannot be negative.";
        }
        else if (hasValidPrice && parsedDeposit > 3 * parsedPrice)
        {
            depositError = "Deposit cannot exceed 3 times the monthly rent.";
        }

        string? photosError = ValidatePhotos(photos);

        string? descriptionError = null;
        if (!string.IsNullOrWhiteSpace(description) && description.Trim().Length > 2000)
        {
            descriptionError = "Description cannot exceed 2,000 characters.";
        }

        var isValid =
            titleError is null &&
            roomTypeError is null &&
            areaError is null &&
            addressError is null &&
            priceError is null &&
            depositError is null &&
            photosError is null &&
            descriptionError is null;

        return new ListingFormValidationResult(
            isValid,
            titleError,
            roomTypeError,
            areaError,
            addressError,
            priceError,
            depositError,
            photosError,
            descriptionError,
            parsedPrice,
            parsedDeposit,
            parsedArea);
    }

    public static string? ValidatePhotos(IReadOnlyCollection<EditListingPhotoItem> photos)
    {
        if (photos.Count < MinPhotosCount)
        {
            return $"Please keep or select at least {MinPhotosCount} photos.";
        }

        if (photos.Count > MaxPhotosCount)
        {
            return $"No more than {MaxPhotosCount} photos are allowed.";
        }

        foreach (var item in photos)
        {
            if (item.IsExisting || item.LocalPhoto is null)
            {
                continue;
            }

            if (ValidateNewPhoto(item.LocalPhoto) is { } error)
            {
                return error;
            }
        }

        return null;
    }

    public static string? ValidateNewPhoto(ListingPhotoItem photo)
    {
        ArgumentNullException.ThrowIfNull(photo);
        var ext = Path.GetExtension(photo.FileName)?.ToLowerInvariant();
        if (ext is not ".jpg" and not ".jpeg" and not ".png")
        {
            return $"Photo '{photo.FileName}' must be in JPG or PNG format.";
        }

        if (photo.FileSizeBytes > MaxPhotoSizeBytes)
        {
            return $"Photo '{photo.FileName}' exceeds the 10 MB size limit.";
        }

        return null;
    }

    public static bool TryParseWholeAmount(string? input, out decimal result)
    {
        result = 0;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        var cleaned = input
            .Replace(".", string.Empty, StringComparison.Ordinal)
            .Replace(",", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Trim();
        return decimal.TryParse(cleaned, NumberStyles.Integer, CultureInfo.InvariantCulture, out result);
    }

    public static bool TryParseArea(string? input, out double result)
    {
        result = 0;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        var normalized = input.Replace(",", ".", StringComparison.Ordinal).Trim();
        if (double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            && double.IsFinite(parsed))
        {
            result = parsed;
            return true;
        }

        return false;
    }
}
