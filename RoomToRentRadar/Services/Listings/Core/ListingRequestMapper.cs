using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Requests.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadar.Services.Listings.Core;

/// <summary>
/// Builds the createListing payload from a validated form (GUARDRAILS §1.5.1): only whitelisted
/// contract fields can leave here, HouseRules is always null and the photoIds keep the display
/// order with a Standard cover first (BR-MED-05).
/// </summary>
public static class ListingRequestMapper
{
    public static UpsertListingRequest Map(ListingEditorFormState form, IReadOnlyList<PhotoSelection> photos)
    {
        ArgumentNullException.ThrowIfNull(form);
        ArgumentNullException.ThrowIfNull(photos);

        return new UpsertListingRequest(
            Title: form.TitleText.Trim(),
            Description: NullIfEmpty(form.DescriptionText),
            RoomType: form.RoomType ?? throw NotValidated(nameof(form.RoomType)),
            MonthlyRentVnd: form.MonthlyRentVnd ?? throw NotValidated(nameof(form.MonthlyRentVnd)),
            DepositVnd: form.DepositVnd ?? throw NotValidated(nameof(form.DepositVnd)),
            AreaM2: form.AreaM2 ?? throw NotValidated(nameof(form.AreaM2)),
            MaxOccupants: form.MaxOccupants,
            Furnishing: Enum.IsDefined(form.Furnishing) ? form.Furnishing : Furnishing.Unfurnished,
            AvailableFrom: form.AvailableFrom,
            Address: new AddressDto(
                AddressLine: form.AddressLine.Trim(),
                Ward: NullIfEmpty(form.WardName) ?? form.Ward.Trim(),
                District: NullIfEmpty(form.ProvinceName) ?? NullIfEmpty(form.District) ?? ListingEditorFormState.DefaultDistrict,
                ProvinceId: NullIfEmpty(form.ProvinceId),
                ProvinceName: NullIfEmpty(form.ProvinceName),
                WardId: NullIfEmpty(form.WardId),
                WardName: NullIfEmpty(form.WardName),
                HamletId: NullIfEmpty(form.HamletId),
                HamletName: NullIfEmpty(form.HamletName),
                StreetName: null),
            Location: new GeoPointDto(
                Latitude: form.Latitude ?? throw NotValidated(nameof(form.Latitude)),
                Longitude: form.Longitude ?? throw NotValidated(nameof(form.Longitude))),
            Utilities: MapUtilities(form),
            Amenities: MapEnumList(form.Amenities),
            SafetyFeatures: MapEnumList(form.SafetyFeatures),
            PhotoIds: OrderPhotoIds(photos),
            HouseRules: null);
    }

    private static UtilitiesDto? MapUtilities(ListingEditorFormState form)
    {
        var hasFeeInput =
            form.ElectricityPriceVndPerKwh.HasValue ||
            form.WaterPriceVnd.HasValue ||
            form.InternetFeeVnd.HasValue ||
            form.ParkingFeeVnd.HasValue ||
            !string.IsNullOrWhiteSpace(form.OtherFeesNote);

        if (!hasFeeInput && form.WaterPriceUnit == WaterPriceUnit.Included)
        {
            return null;
        }

        // BR-LST-03: a configured water price must be per m³ or per person; otherwise the water is included.
        var waterUnit = form.WaterPriceVnd is > 0 &&
                        form.WaterPriceUnit is WaterPriceUnit.PerCubicMeter or WaterPriceUnit.PerPerson
            ? form.WaterPriceUnit
            : WaterPriceUnit.Included;

        return new UtilitiesDto(
            form.ElectricityPriceVndPerKwh,
            form.WaterPriceVnd,
            waterUnit,
            form.InternetFeeVnd,
            form.ParkingFeeVnd,
            NullIfEmpty(form.OtherFeesNote));
    }

    private static IReadOnlyList<TEnum>? MapEnumList<TEnum>(IEnumerable<TEnum> values)
        where TEnum : struct, Enum
    {
        var defined = values.Where(value => Enum.IsDefined(value)).Distinct().ToList();
        return defined.Count == 0 ? null : defined;
    }

    private static IReadOnlyList<string> OrderPhotoIds(IReadOnlyList<PhotoSelection> photos)
    {
        var uploads = photos.Where(photo => !string.IsNullOrWhiteSpace(photo.PhotoId)).ToList();
        var cover =
            uploads.FirstOrDefault(photo => photo.IsCover && photo.Kind == PhotoKind.Standard) ??
            uploads.FirstOrDefault(photo => photo.Kind == PhotoKind.Standard);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var ordered = new List<string>(uploads.Count);

        if (cover is not null)
        {
            Add(cover);
        }

        foreach (var photo in uploads)
        {
            Add(photo);
        }

        return ordered;

        void Add(PhotoSelection photo)
        {
            var photoId = photo.PhotoId.Trim();
            if (seen.Add(photoId))
            {
                ordered.Add(photoId);
            }
        }
    }

    private static string? NullIfEmpty(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static InvalidOperationException NotValidated(string property) =>
        new($"ListingEditorFormState.{property} must be validated before mapping.");
}
