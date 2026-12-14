using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Services;

namespace RoomToRentRadar.Services.Listings.Core;

/// <summary>Field names of the client validation dictionary, identical to the request property names.</summary>
public static class ListingFormFields
{
    public const string Title = "title";
    public const string Description = "description";
    public const string RoomType = "roomType";
    public const string MonthlyRentVnd = "monthlyRentVnd";
    public const string DepositVnd = "depositVnd";
    public const string AreaM2 = "areaM2";
    public const string MaxOccupants = "maxOccupants";
    public const string AddressLine = "addressLine";
    public const string ProvinceId = "provinceId";
    public const string WardId = "wardId";
    public const string HamletId = "hamletId";
    // Legacy text fields stay for old drafts and read compatibility (BR-ADDR-04).
    public const string Ward = "ward";
    public const string District = "district";
    public const string Location = "location";
    public const string PhotoIds = "photoIds";
    public const string ElectricityPriceVndPerKwh = "electricityPriceVndPerKwh";
    public const string WaterPriceVnd = "waterPriceVnd";
    public const string WaterPriceUnit = "waterPriceUnit";
    public const string InternetFeeVnd = "internetFeeVnd";
    public const string ParkingFeeVnd = "parkingFeeVnd";
    public const string OtherFeesNote = "otherFeesNote";
}

/// <summary>Field → resource key errors of one validation pass; valid when no error is stored.</summary>
public sealed class ListingValidationResult
{
    public static ListingValidationResult Valid { get; } = new(new Dictionary<string, string>());

    public ListingValidationResult(IReadOnlyDictionary<string, string> errors)
    {
        Errors = errors;
    }

    public IReadOnlyDictionary<string, string> Errors { get; }

    public bool IsValid => Errors.Count == 0;

    public string? GetError(string field) => Errors.TryGetValue(field, out var errorKey) ? errorKey : null;
}

/// <summary>
/// Client-side rules of SCR-LL-02, mirrored 1:1 from the Domain/Application limits (BR-LST-01..03,
/// BR-MED-01..03, UC-30). Every check returns resource keys so the PageModel only translates.
/// </summary>
public static class ListingFormValidator
{
    public const long MaxElectricityPriceVndPerKwh = 10_000;
    public const int MaxOccupantsAllowed = 10;

    public static ListingValidationResult ValidatePhotosStep(IReadOnlyList<ListingPhotoItem> photos)
    {
        ArgumentNullException.ThrowIfNull(photos);

        var errors = new Dictionary<string, string>(StringComparer.Ordinal);

        if (HasDuplicateIds(photos))
        {
            errors.TryAdd(ListingFormFields.PhotoIds, "ListingEditor_Err_PhotoDuplicate");
        }

        var invalidPhoto = photos.FirstOrDefault(photo => photo.ErrorKey is not null);
        if (invalidPhoto is not null)
        {
            errors.TryAdd(ListingFormFields.PhotoIds, invalidPhoto.ErrorKey!);
        }

        var standardCount = photos.Count(photo => photo.Kind == PhotoKind.Standard);
        var panoramaCount = photos.Count(photo => photo.Kind == PhotoKind.Panorama);
        if (standardCount < PhotoFileRules.MinStandardPhotos)
        {
            errors.TryAdd(ListingFormFields.PhotoIds, "ListingEditor_Err_PhotosMin");
        }
        else if (standardCount > PhotoFileRules.MaxStandardPhotos ||
                 panoramaCount > PhotoFileRules.MaxPanoramaPhotos ||
                 photos.Count > PhotoFileRules.MaxStandardPhotos + PhotoFileRules.MaxPanoramaPhotos)
        {
            errors.TryAdd(ListingFormFields.PhotoIds, "ListingEditor_Err_PhotosMax");
        }

        var cover = photos.FirstOrDefault(photo => photo.IsCover);
        if (cover is { Kind: PhotoKind.Panorama })
        {
            errors.TryAdd(ListingFormFields.PhotoIds, "ListingEditor_Err_Cover");
        }

        return new ListingValidationResult(errors);
    }

    public static ListingValidationResult ValidateDetailsStep(ListingEditorFormState form)
    {
        ArgumentNullException.ThrowIfNull(form);

        var errors = new Dictionary<string, string>(StringComparer.Ordinal);

        var titleLength = (form.TitleText ?? string.Empty).Trim().Length;
        if (titleLength < Room.TitleMinLength || titleLength > Room.TitleMaxLength)
        {
            errors.TryAdd(ListingFormFields.Title, "ListingEditor_Err_Title");
        }

        if (form.RoomType is not RoomType roomType || !Enum.IsDefined(roomType))
        {
            errors.TryAdd(ListingFormFields.RoomType, "ListingEditor_Err_RoomType");
        }

        if (form.MonthlyRentVnd is not long rent ||
            rent < Room.MonthlyRentMinVnd ||
            rent > Room.MonthlyRentMaxVnd)
        {
            errors.TryAdd(ListingFormFields.MonthlyRentVnd, "ListingEditor_Err_Rent");
        }

        if (form.DepositVnd is not long deposit ||
            deposit < 0 ||
            (form.MonthlyRentVnd is long rentForDeposit &&
             deposit > Room.DepositMonthsMultiplier * rentForDeposit))
        {
            errors.TryAdd(ListingFormFields.DepositVnd, "ListingEditor_Err_Deposit");
        }

        if (form.AreaM2 is not double area ||
            !double.IsFinite(area) ||
            area < Room.AreaMinM2 ||
            area > Room.AreaMaxM2)
        {
            errors.TryAdd(ListingFormFields.AreaM2, "ListingEditor_Err_Area");
        }

        if (form.MaxOccupants is int occupants && (occupants < 1 || occupants > MaxOccupantsAllowed))
        {
            errors.TryAdd(ListingFormFields.MaxOccupants, "ListingEditor_Err_Occupants");
        }

        if ((form.DescriptionText ?? string.Empty).Trim().Length > Room.DescriptionMaxLength)
        {
            errors.TryAdd(ListingFormFields.Description, "ListingEditor_Err_Description");
        }

        return new ListingValidationResult(errors);
    }

    public static ListingValidationResult ValidateLocationStep(ListingEditorFormState form)
    {
        ArgumentNullException.ThrowIfNull(form);

        var errors = new Dictionary<string, string>(StringComparer.Ordinal);

        var address = (form.AddressLine ?? string.Empty).Trim();
        if (address.Length == 0 || address.Length > Room.AddressLineMaxLength)
        {
            errors.TryAdd(ListingFormFields.AddressLine, "ListingEditor_Err_Address");
        }

        // BR-ADDR-02/03: the UI supplies catalog ids; display names are never validated here.
        if (string.IsNullOrWhiteSpace(form.ProvinceId))
        {
            errors.TryAdd(ListingFormFields.ProvinceId, "ListingEditor_Err_Province");
        }

        if (string.IsNullOrWhiteSpace(form.WardId))
        {
            errors.TryAdd(ListingFormFields.WardId, "ListingEditor_Err_WardSelection");
        }

        // Hamlet/Street stays optional (BR-ADDR-01).

        if (!form.HasConfirmedPin)
        {
            errors.TryAdd(ListingFormFields.Location, "ListingEditor_Err_PinMissing");
        }
        else if (form.Latitude is not double latitude || form.Longitude is not double longitude)
        {
            errors.TryAdd(ListingFormFields.Location, "ListingEditor_Err_PinMissing");
        }
        else if (!IsInsideThaiNguyen(latitude, longitude))
        {
            errors.TryAdd(ListingFormFields.Location, "ListingEditor_Err_PinOutside");
        }

        return new ListingValidationResult(errors);
    }

    public static ListingValidationResult ValidateAmenitiesStep(ListingEditorFormState form)
    {
        ArgumentNullException.ThrowIfNull(form);

        var errors = new Dictionary<string, string>(StringComparer.Ordinal);

        if (form.ElectricityPriceVndPerKwh is long electricity &&
            (electricity < 0 || electricity > MaxElectricityPriceVndPerKwh))
        {
            errors.TryAdd(ListingFormFields.ElectricityPriceVndPerKwh, "ListingEditor_Err_Electricity");
        }

        if (form.WaterPriceVnd is < 0)
        {
            errors.TryAdd(ListingFormFields.WaterPriceVnd, "ListingEditor_Err_Water");
        }

        if (form.InternetFeeVnd is < 0)
        {
            errors.TryAdd(ListingFormFields.InternetFeeVnd, "ListingEditor_Err_InternetFee");
        }

        if (form.ParkingFeeVnd is < 0)
        {
            errors.TryAdd(ListingFormFields.ParkingFeeVnd, "ListingEditor_Err_ParkingFee");
        }

        if ((form.OtherFeesNote ?? string.Empty).Trim().Length > Room.OtherFeesNoteMaxLength)
        {
            errors.TryAdd(ListingFormFields.OtherFeesNote, "ListingEditor_Err_OtherFees");
        }

        if (!Enum.IsDefined(form.WaterPriceUnit) ||
            (form.WaterPriceVnd is > 0 &&
             form.WaterPriceUnit is not (WaterPriceUnit.PerCubicMeter or WaterPriceUnit.PerPerson)))
        {
            errors.TryAdd(ListingFormFields.WaterPriceUnit, "ListingEditor_Err_WaterUnit");
        }

        return new ListingValidationResult(errors);
    }

    /// <summary>
    /// Everything a createListing submit needs: all four steps plus a finished upload of every photo
    /// with a server id younger than the 23.5 h re-upload threshold (BR-MED-03). The "submit already
    /// running" guard stays in the PageModel.
    /// </summary>
    public static ListingValidationResult ValidateForSubmit(
        ListingEditorFormState form,
        IReadOnlyList<ListingPhotoItem> photos,
        DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(form);
        ArgumentNullException.ThrowIfNull(photos);

        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        Merge(errors, ValidatePhotosStep(photos));
        Merge(errors, ValidateDetailsStep(form));
        Merge(errors, ValidateLocationStep(form));
        Merge(errors, ValidateAmenitiesStep(form));

        if (photos.Any(photo => photo.UploadStatus is PhotoUploadStatus.Queued or PhotoUploadStatus.Uploading))
        {
            errors.TryAdd(ListingFormFields.PhotoIds, "ListingEditor_Err_UploadsPending");
        }

        if (photos.Any(photo =>
                photo.UploadStatus == PhotoUploadStatus.Failed ||
                (photo.UploadStatus == PhotoUploadStatus.Uploaded && string.IsNullOrWhiteSpace(photo.UploadedPhotoId))))
        {
            errors.TryAdd(ListingFormFields.PhotoIds, "ListingEditor_Err_UploadFailed");
        }

        if (photos.Any(photo =>
                photo.UploadStatus == PhotoUploadStatus.Expired ||
                (photo.UploadStatus == PhotoUploadStatus.Uploaded &&
                 photo.UploadedAtUtc is DateTime uploadedAt &&
                 FileListingDraftStore.IsUploadExpired(uploadedAt, utcNow))))
        {
            errors.TryAdd(ListingFormFields.PhotoIds, "ListingEditor_Err_UploadExpired");
        }

        return new ListingValidationResult(errors);
    }

    private static bool HasDuplicateIds(IReadOnlyList<ListingPhotoItem> photos)
    {
        var localIds = new HashSet<string>(StringComparer.Ordinal);
        var uploadedIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var photo in photos)
        {
            if (!localIds.Add(photo.LocalId))
            {
                return true;
            }

            if (!string.IsNullOrWhiteSpace(photo.UploadedPhotoId) && !uploadedIds.Add(photo.UploadedPhotoId))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsInsideThaiNguyen(double latitude, double longitude) =>
        double.IsFinite(latitude) &&
        double.IsFinite(longitude) &&
        latitude >= Room.ThaiNguyenMinLat &&
        latitude <= Room.ThaiNguyenMaxLat &&
        longitude >= Room.ThaiNguyenMinLng &&
        longitude <= Room.ThaiNguyenMaxLng;

    private static void Merge(Dictionary<string, string> target, ListingValidationResult result)
    {
        foreach (var (field, errorKey) in result.Errors)
        {
            target.TryAdd(field, errorKey);
        }
    }
}
