namespace RoomToRentRadar.Application.UseCases.RoomListings;

using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Options;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;

/// <summary>
/// Validates scalar listing fields, photos, coordinates, and transitional strict-mode requirements.
/// </summary>
internal static class ListingRequestValidator
{
    public const string DefaultCampusId = "campus-ictu";
    public const int MaxTitleLength = 200;
    public const int MaxAddressLength = 500;
    public const int MaxDescriptionLength = 4000;
    public const decimal MaxMonthlyRentVnd = 1_000_000_000m;
    public const decimal MaxDepositVnd = 10_000_000_000m;

    private static readonly HashSet<string> RoomTypes = new(StringComparer.Ordinal)
    {
        "BoardingRoom", "MiniApartment", "WholeHouse", "Dormitory"
    };

    public static GeoLocation? ValidateBaseAndPhotos(
        ListingWriteRequest request,
        bool requireNewPhotos,
        bool isCreate,
        ListingValidationOptions? options)
    {
        ArgumentNullException.ThrowIfNull(request);
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        ValidateTitle(request.Title, errors);
        ValidateCosts(request.MonthlyRentVnd, request.DepositVnd, errors);
        ValidateAreaAndRoomType(request.AreaM2, request.RoomType, request.Description, errors);
        ValidatePhotos(request.Photos, requireNewPhotos, errors);
        var location = ValidateCoordinates(request.Latitude, request.Longitude, errors);

        if (isCreate && options is { RequireExtendedFieldsOnCreate: true })
        {
            ValidateExtendedCreateRequirements(request, errors);
        }

        if (errors.Count > 0)
        {
            throw new RequestValidationException(errors);
        }

        return location;
    }

    private static void ValidateTitle(string? title, IDictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            errors["title"] = ["title is required."];
        }
        else if (title.Trim().Length > MaxTitleLength)
        {
            errors["title"] = [$"title must not exceed {MaxTitleLength} characters."];
        }
    }

    private static void ValidateCosts(decimal monthlyRentVnd, decimal depositVnd, IDictionary<string, string[]> errors)
    {
        if (monthlyRentVnd <= 0 || monthlyRentVnd > MaxMonthlyRentVnd)
        {
            errors["monthlyRentVnd"] = [$"Rent must be greater than zero and at most {MaxMonthlyRentVnd:N0} VND."];
        }

        if (depositVnd < 0 || depositVnd > MaxDepositVnd)
        {
            errors["depositVnd"] = [$"Deposit cannot be negative or exceed {MaxDepositVnd:N0} VND."];
        }
    }

    private static void ValidateAreaAndRoomType(
        double areaM2,
        string? roomType,
        string? description,
        IDictionary<string, string[]> errors)
    {
        if (!double.IsFinite(areaM2) || areaM2 <= 0)
        {
            errors["areaM2"] = ["Area must be a finite number greater than zero."];
        }

        if (string.IsNullOrWhiteSpace(roomType) || !RoomTypes.Contains(roomType))
        {
            errors["roomType"] = ["Room type is invalid."];
        }

        if (!string.IsNullOrWhiteSpace(description) && description.Trim().Length > MaxDescriptionLength)
        {
            errors["description"] = [$"Description must not exceed {MaxDescriptionLength} characters."];
        }
    }

    private static void ValidatePhotos(
        IReadOnlyList<ListingImageUpload>? photos,
        bool requireNewPhotos,
        IDictionary<string, string[]> errors)
    {
        if (photos is null)
        {
            errors["photos"] = ["At least three valid photos are required."];
            return;
        }

        if (requireNewPhotos && photos.Count < 3)
        {
            errors["photos"] = ["At least three valid photos are required."];
        }

        if (photos.Count > ListingPhotoLimits.MaxCount)
        {
            errors["photos"] = [$"No more than {ListingPhotoLimits.MaxCount} photos are allowed."];
        }
    }

    private static GeoLocation? ValidateCoordinates(
        double? latitude,
        double? longitude,
        IDictionary<string, string[]> errors)
    {
        try
        {
            return GeoLocation.FromOptional(latitude, longitude);
        }
        catch (InvalidLocationException)
        {
            errors["coordinates"] =
            [
                "Supply both coordinates. Latitude must be finite and between -90 and 90. Longitude must be finite and between -180 and 180."
            ];
            return null;
        }
    }

    private static void ValidateExtendedCreateRequirements(
        ListingWriteRequest request,
        IDictionary<string, string[]> errors)
    {
        if (!request.AvailableRoomCount.IsSpecified || !request.AvailableRoomCount.Value.HasValue)
        {
            errors["availableRoomCount"] = ["availableRoomCount is required."];
        }

        if (!request.MaxOccupants.IsSpecified || !request.MaxOccupants.Value.HasValue)
        {
            errors["maxOccupants"] = ["maxOccupants is required."];
        }

        if (!request.ProvinceCode.IsSpecified || string.IsNullOrWhiteSpace(request.ProvinceCode.Value))
        {
            errors["provinceCode"] = ["provinceCode is required."];
        }

        if (!request.WardCode.IsSpecified || string.IsNullOrWhiteSpace(request.WardCode.Value))
        {
            errors["wardCode"] = ["wardCode is required."];
        }

        if (!request.StreetAddress.IsSpecified || string.IsNullOrWhiteSpace(request.StreetAddress.Value))
        {
            errors["streetAddress"] = ["streetAddress is required."];
        }

        if (!request.ContactInformation.IsSpecified || request.ContactInformation.Value is null)
        {
            errors["contactInformation"] = ["contactInformation is required."];
        }

        if (!request.Facilities.IsSpecified || request.Facilities.Value is null)
        {
            errors["facilities"] = ["facilities is required."];
        }

        if (!request.RentalRules.IsSpecified || request.RentalRules.Value is null)
        {
            errors["rentalRules"] = ["rentalRules is required."];
        }
    }
}
