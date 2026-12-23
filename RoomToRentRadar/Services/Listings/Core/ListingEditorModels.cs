using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadar.Services.Listings.Core;

/// <summary>Wizard steps of SCR-LL-02: four input steps, the review and the confirmation screen.</summary>
public enum ListingEditorStep
{
    Photos,
    Details,
    Location,
    Amenities,
    Review,
    Submitted
}

/// <summary>Per-photo upload state of the photos step (BR-MED-03); no fake percentage is ever shown.</summary>
public enum PhotoUploadStatus
{
    Queued,
    Uploading,
    Uploaded,
    Failed,
    Expired
}

/// <summary>Entry guard of the editor (UC-30 pre: verified landlord, BR-AUTH-03).</summary>
public enum ListingEditorAccessState
{
    Checking,
    Guest,
    ForbiddenRole,
    UnverifiedLandlord,
    Ready
}

/// <summary>One room-type chip; <see cref="Label"/> follows the current UI language (BR-I18N-03).</summary>
public sealed partial class RoomTypeOption : ObservableObject
{
    public RoomTypeOption(RoomType value, string labelKey)
    {
        Value = value;
        LabelKey = labelKey;
        Label = AppResources.GetString(labelKey);
    }

    public RoomType Value { get; }

    public string LabelKey { get; }

    [ObservableProperty]
    public partial string Label { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public static IReadOnlyList<RoomTypeOption> All { get; } =
    [
        new(RoomType.BoardingRoom, "RoomType_BoardingRoom"),
        new(RoomType.MiniApartment, "RoomType_MiniApartment"),
        new(RoomType.WholeHouse, "RoomType_WholeHouse"),
        new(RoomType.Dormitory, "RoomType_Dormitory")
    ];
}

/// <summary>One furnishing level chip (BR-LST-02: Unfurnished is the default, never value 0).</summary>
public sealed partial class FurnishingOption : ObservableObject
{
    public FurnishingOption(Furnishing value, string labelKey)
    {
        Value = value;
        LabelKey = labelKey;
        Label = AppResources.GetString(labelKey);
    }

    public Furnishing Value { get; }

    public string LabelKey { get; }

    [ObservableProperty]
    public partial string Label { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public static IReadOnlyList<FurnishingOption> All { get; } =
    [
        new(Furnishing.Unfurnished, "Furnishing_None"),
        new(Furnishing.Basic, "Furnishing_Partial"),
        new(Furnishing.Full, "Furnishing_Full")
    ];
}

/// <summary>How the water price is charged (BR-LST-03); Included is the default and never value 0.</summary>
public sealed partial class WaterUnitOption : ObservableObject
{
    public WaterUnitOption(WaterPriceUnit value, string labelKey)
    {
        Value = value;
        LabelKey = labelKey;
        Label = AppResources.GetString(labelKey);
    }

    public WaterPriceUnit Value { get; }

    public string LabelKey { get; }

    [ObservableProperty]
    public partial string Label { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public static IReadOnlyList<WaterUnitOption> All { get; } =
    [
        new(WaterPriceUnit.PerCubicMeter, "WaterPriceUnit_PerCubicMeter"),
        new(WaterPriceUnit.PerPerson, "WaterPriceUnit_PerPerson"),
        new(WaterPriceUnit.Included, "WaterPriceUnit_Included")
    ];
}

/// <summary>One amenity chip of step 4; the collection is rebuilt per editor session.</summary>
public sealed partial class SelectableAmenityItem : ObservableObject
{
    public SelectableAmenityItem(Amenity value)
    {
        Value = value;
        LabelKey = $"Amenity_{value}";
        Label = AppResources.GetString(LabelKey);
    }

    public Amenity Value { get; }

    public string LabelKey { get; }

    [ObservableProperty]
    public partial string Label { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public static IReadOnlyList<SelectableAmenityItem> CreateAll() =>
        Enum.GetValues<Amenity>().Select(value => new SelectableAmenityItem(value)).ToList();
}

/// <summary>One landlord-declared safety chip of step 4 (BR-LST-02; never admin-verified here).</summary>
public sealed partial class SelectableSafetyItem : ObservableObject
{
    public SelectableSafetyItem(SafetyFeature value, string labelKey)
    {
        Value = value;
        LabelKey = labelKey;
        Label = AppResources.GetString(labelKey);
    }

    public SafetyFeature Value { get; }

    public string LabelKey { get; }

    [ObservableProperty]
    public partial string Label { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public static IReadOnlyList<SelectableSafetyItem> CreateAll() =>
    [
        new(SafetyFeature.Cctv, "Safety_Cctv"),
        new(SafetyFeature.SecureEntrance, "Safety_SecureEntrance"),
        new(SafetyFeature.FireSafety, "Safety_FireExtinguisher"),
        new(SafetyFeature.OwnerOrGuardOnSite, "Safety_OwnerLivesOnSite"),
        new(SafetyFeature.WellLitAccess, "Safety_WellLitAccessPath")
    ];
}

/// <summary>One uploaded photo as consumed by <see cref="ListingRequestMapper"/>; the list order is the display order.</summary>
public sealed record PhotoSelection(string PhotoId, PhotoKind Kind, bool IsCover);

/// <summary>
/// Editable state shared by every wizard step. Raw text is what the landlord typed; the parsed
/// values are kept in sync by the PageModel so the validator and the mapper stay culture-free.
/// </summary>
public sealed class ListingEditorFormState
{
    public const string DefaultDistrict = "TP. Thái Nguyên";

    // Step 2 — Details.
    public string TitleText { get; set; } = string.Empty;
    public string DescriptionText { get; set; } = string.Empty;
    public RoomType? RoomType { get; set; }
    public Furnishing Furnishing { get; set; } = Furnishing.Unfurnished;
    public string RentText { get; set; } = string.Empty;
    public string DepositText { get; set; } = string.Empty;
    public string AreaText { get; set; } = string.Empty;
    public long? MonthlyRentVnd { get; set; }
    public long? DepositVnd { get; set; }
    public double? AreaM2 { get; set; }
    public int? MaxOccupants { get; set; }
    public DateOnly? AvailableFrom { get; set; }

    // Step 3 — Location. Catalog ids are nullable so drafts written before T08.9 still deserialize.
    public string AddressLine { get; set; } = string.Empty;
    public string? ProvinceId { get; set; }
    public string? ProvinceName { get; set; }
    public string? WardId { get; set; }
    public string? WardName { get; set; }
    public string? HamletId { get; set; }
    public string? HamletName { get; set; }
    public AddressSubdivisionKind? HamletKind { get; set; }
    public string Ward { get; set; } = string.Empty;
    public string District { get; set; } = DefaultDistrict;
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public bool HasConfirmedPin { get; set; }

    // Step 4 — Amenities, costs and safety.
    public List<Amenity> Amenities { get; set; } = [];
    public List<SafetyFeature> SafetyFeatures { get; set; } = [];
    public string ElectricityText { get; set; } = string.Empty;
    public string WaterText { get; set; } = string.Empty;
    public string InternetText { get; set; } = string.Empty;
    public string ParkingText { get; set; } = string.Empty;
    public string OtherFeesNote { get; set; } = string.Empty;
    public WaterPriceUnit WaterPriceUnit { get; set; } = WaterPriceUnit.Included;
    public long? ElectricityPriceVndPerKwh { get; set; }
    public long? WaterPriceVnd { get; set; }
    public long? InternetFeeVnd { get; set; }
    public long? ParkingFeeVnd { get; set; }
}

/// <summary>Local draft persisted per user (UC-30 A1); never contains tokens or raw image bytes.</summary>
public sealed class ListingDraftModel
{
    public DateTime SavedAtUtc { get; set; }
    public ListingEditorStep Step { get; set; } = ListingEditorStep.Photos;
    public ListingEditorFormState Form { get; set; } = new();
    public List<ListingDraftPhotoEntry> Photos { get; set; } = [];

    /// <summary>Last settled Location camera (MAP-09); null for drafts written before T08.9.</summary>
    public MapCamera? Camera { get; set; }
}

/// <summary>Photo metadata of a local draft; the image itself lives in the draft photo folder.</summary>
public sealed class ListingDraftPhotoEntry
{
    public string LocalId { get; set; } = string.Empty;
    public string StoredFilePath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public PhotoKind Kind { get; set; } = PhotoKind.Standard;
    public string? UploadedPhotoId { get; set; }
    public DateTime? UploadedAtUtc { get; set; }
    public bool IsCover { get; set; }
    public int DisplayOrder { get; set; }
}
