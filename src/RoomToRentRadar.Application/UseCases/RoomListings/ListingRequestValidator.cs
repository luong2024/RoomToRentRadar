namespace RoomToRentRadar.Application.UseCases.RoomListings;

using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Options;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;

/// <summary>
/// Validates scalar listing fields, photos, coordinates, and official US08 creation requirements.
/// </summary>
internal static class ListingRequestValidator
{
    public const string DefaultCampusId = "campus-ictu";
    public const int MinTitleLength = 10;
    public const int MaxTitleLength = 100;
    public const int MaxAddressLength = 500;
    public const int MaxDescriptionLength = 2000;
    public const double MinAreaM2 = 5.0;
    public const double MaxAreaM2 = 200.0;
    public const decimal MinMonthlyRentVnd = 100_000m;
    public const decimal MaxMonthlyRentVnd = 50_000_000m;
    public const decimal MaxDepositMultiplier = 3m;
    public const decimal MaxDepositVnd = MaxMonthlyRentVnd * MaxDepositMultiplier;

    private static readonly HashSet<string> RoomTypes = new(StringComparer.Ordinal)
    {
        "BoardingRoom", "MiniApartment", "WholeHouse", "Dormitory"
    };

    public static GeoLocation? ValidateBaseAndPhotos(
        ListingWriteRequest request,
        bool requireNewPhotos,
        bool isCreate,
        ListingValidationOptions? options,
        bool requireCoordinates = false)
    {
        ArgumentNullException.ThrowIfNull(request);
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        ValidateTitle(request.Title, errors);
        ValidateCosts(request.MonthlyRentVnd, request.DepositVnd, errors);
        ValidateAreaAndRoomType(request.AreaM2, request.RoomType, request.Description, errors);
        ValidatePhotos(request.Photos, request.PanoramaPhotos, requireNewPhotos, errors);
        ValidateCoverSelection(request, isCreate, errors);
        var location = ValidateCoordinates(request.Latitude, request.Longitude, requireCoordinates, errors);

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
        else
        {
            var trimmedLength = title.Trim().Length;
            if (trimmedLength < MinTitleLength || trimmedLength > MaxTitleLength)
            {
                errors["title"] = [$"title must be between {MinTitleLength} and {MaxTitleLength} characters."];
            }
        }
    }

    private static void ValidateCosts(decimal monthlyRentVnd, decimal depositVnd, IDictionary<string, string[]> errors)
    {
        var rentIsValid = monthlyRentVnd >= MinMonthlyRentVnd &&
                          monthlyRentVnd <= MaxMonthlyRentVnd &&
                          decimal.Truncate(monthlyRentVnd) == monthlyRentVnd;
        if (!rentIsValid)
        {
            errors["monthlyRentVnd"] = [$"Rent must be a whole VND amount between {MinMonthlyRentVnd:N0} and {MaxMonthlyRentVnd:N0} VND."];
        }

        if (depositVnd < 0 || depositVnd > MaxDepositVnd || decimal.Truncate(depositVnd) != depositVnd)
        {
            errors["depositVnd"] = [$"Deposit must be a whole VND amount between 0 and {MaxDepositVnd:N0} VND."];
        }
        else if (rentIsValid && depositVnd > monthlyRentVnd * MaxDepositMultiplier)
        {
            errors["depositVnd"] = [$"Deposit cannot exceed {MaxDepositMultiplier:0} times the monthly rent."];
        }
    }

    private static void ValidateAreaAndRoomType(
        double areaM2,
        string? roomType,
        string? description,
        IDictionary<string, string[]> errors)
    {
        if (!double.IsFinite(areaM2) || areaM2 < MinAreaM2 || areaM2 > MaxAreaM2)
        {
            errors["areaM2"] = [$"Area must be a finite number between {MinAreaM2:0.#} and {MaxAreaM2:0.#} m²."];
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
        IReadOnlyList<ListingImageUpload>? panoramaPhotos,
        bool requireNewPhotos,
        IDictionary<string, string[]> errors)
    {
        if (photos is null)
        {
            errors["photos"] = ["At least three valid photos are required."];
            return;
        }

        if (requireNewPhotos && photos.Count < ListingPhotoLimits.MinStandardCountForPublish)
        {
            errors["photos"] = ["At least three valid standard photos are required."];
        }

        var panoCount = panoramaPhotos?.Count ?? 0;
        if (panoCount > ListingPhotoLimits.Max360Count)
        {
            errors["panoramaPhotos"] = [$"No more than {ListingPhotoLimits.Max360Count} 360-degree photos are allowed."];
        }

        if (photos.Count + panoCount > ListingPhotoLimits.MaxCount)
        {
            errors["photos"] = [$"No more than {ListingPhotoLimits.MaxCount} total photos are allowed."];
        }
    }

    private static void ValidateCoverSelection(
        ListingWriteRequest request,
        bool isCreate,
        IDictionary<string, string[]> errors)
    {
        var hasCoverId = !string.IsNullOrWhiteSpace(request.CoverImageId);
        var hasCoverIndex = request.CoverPhotoIndex.HasValue;

        if (hasCoverId && hasCoverIndex)
        {
            errors["coverImageId"] = ["Specify either coverImageId or coverPhotoIndex, not both."];
            return;
        }

        if (isCreate && hasCoverId)
        {
            errors["coverImageId"] = ["coverImageId cannot be used when creating a new listing; use coverPhotoIndex or set cover after uploading."];
        }

        if (hasCoverIndex)
        {
            var photoCount = request.Photos?.Count ?? 0;
            if (request.CoverPhotoIndex!.Value < 0 || request.CoverPhotoIndex.Value >= photoCount)
            {
                errors["coverPhotoIndex"] = ["coverPhotoIndex must be a valid 0-based index into the uploaded standard photos."];
            }
        }
    }

    private static GeoLocation? ValidateCoordinates(
        double? latitude,
        double? longitude,
        bool requireCoordinates,
        IDictionary<string, string[]> errors)
    {
        try
        {
            var location = GeoLocation.FromOptional(latitude, longitude);
            if (requireCoordinates && location is null)
            {
                errors["coordinates"] = ["Valid latitude and longitude coordinates are required when publishing immediately."];
            }

            return location;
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
