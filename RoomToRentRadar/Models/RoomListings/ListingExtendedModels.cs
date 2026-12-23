using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace RoomToRentRadar.Models.RoomListings;

/// <summary>
/// Represents a selectable key/label option for pickers and segmented controls.
/// </summary>
public sealed record SelectableOption(string Code, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// Canonical Vietnamese administrative province/city entry (post-2025 dataset).
/// Preserves string codes including leading zeros.
/// </summary>
public sealed record AdministrativeProvinceModel(string Code, string Name)
{
    public override string ToString() => Name;
}

/// <summary>
/// Canonical Vietnamese administrative ward/commune entry belonging to a province.
/// </summary>
public sealed record AdministrativeWardModel(string Code, string Name, string ProvinceCode)
{
    public override string ToString() => Name;
}

/// <summary>
/// Logical resolution state of the listing map coordinates relative to the current address.
/// </summary>
public enum ListingLocationResolutionState
{
    Unknown = 0,
    Saved = 1,
    Resolving = 2,
    AutoLocated = 3,
    ManualLocated = 4,
    Stale = 5,
    Failed = 6
}

/// <summary>
/// Utility fee kinds supported by the backend contract.
/// </summary>
public enum UtilityFeeKind
{
    Electricity = 1,
    Water = 2,
    Garbage = 3,
    Internet = 4,
    Parking = 5
}

/// <summary>
/// Canonical amenity catalog matching backend AmenityCatalog (20 lowercase snake_case codes).
/// </summary>
public static class ListingAmenityCatalog
{
    public const string FurnitureGroup = "Furniture & Appliances";
    public const string LivingGroup = "Living & Space";
    public const string SecurityGroup = "Security & Safety";

    public sealed record AmenityDefinition(string Code, string Label, string Group);

    public static readonly IReadOnlyList<AmenityDefinition> All =
    [
        // Furniture & Appliances (9)
        new("aircon", "Air Conditioner", FurnitureGroup),
        new("water_heater", "Water Heater", FurnitureGroup),
        new("refrigerator", "Refrigerator", FurnitureGroup),
        new("bed", "Bed", FurnitureGroup),
        new("wardrobe", "Wardrobe", FurnitureGroup),
        new("study_desk", "Study Desk", FurnitureGroup),
        new("fan", "Fan", FurnitureGroup),
        new("kitchen_counter", "Kitchen Counter", FurnitureGroup),
        new("fully_furnished", "Fully Furnished", FurnitureGroup),

        // Living & Space (5)
        new("balcony", "Balcony", LivingGroup),
        new("window", "Window", LivingGroup),
        new("mezzanine", "Mezzanine", LivingGroup),
        new("clothes_drying_area", "Clothes Drying Area", LivingGroup),
        new("wifi", "Wi-Fi", LivingGroup),

        // Security & Safety (6)
        new("security_camera", "Security Camera", SecurityGroup),
        new("secure_gate", "Secure Gate", SecurityGroup),
        new("fire_safety_equipment", "Fire Safety Equipment", SecurityGroup),
        new("emergency_exit", "Emergency Exit", SecurityGroup),
        new("security_guard", "Security Guard", SecurityGroup),
        new("private_door_lock", "Private Door Lock", SecurityGroup)
    ];

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["aircon"] = "aircon",
        ["AirConditioner"] = "aircon",
        ["air_conditioner"] = "aircon",
        ["water_heater"] = "water_heater",
        ["WaterHeater"] = "water_heater",
        ["refrigerator"] = "refrigerator",
        ["Refrigerator"] = "refrigerator",
        ["bed"] = "bed",
        ["Bed"] = "bed",
        ["wardrobe"] = "wardrobe",
        ["Wardrobe"] = "wardrobe",
        ["study_desk"] = "study_desk",
        ["StudyDesk"] = "study_desk",
        ["fan"] = "fan",
        ["Fan"] = "fan",
        ["kitchen_counter"] = "kitchen_counter",
        ["KitchenCounter"] = "kitchen_counter",
        ["fully_furnished"] = "fully_furnished",
        ["FullyFurnished"] = "fully_furnished",
        ["balcony"] = "balcony",
        ["Balcony"] = "balcony",
        ["window"] = "window",
        ["Window"] = "window",
        ["mezzanine"] = "mezzanine",
        ["Mezzanine"] = "mezzanine",
        ["clothes_drying_area"] = "clothes_drying_area",
        ["ClothesDryingArea"] = "clothes_drying_area",
        ["wifi"] = "wifi",
        ["Wifi"] = "wifi",
        ["Wi-Fi"] = "wifi",
        ["security_camera"] = "security_camera",
        ["SecurityCamera"] = "security_camera",
        ["secure_gate"] = "secure_gate",
        ["SecureGate"] = "secure_gate",
        ["fire_safety_equipment"] = "fire_safety_equipment",
        ["FireSafetyEquipment"] = "fire_safety_equipment",
        ["emergency_exit"] = "emergency_exit",
        ["EmergencyExit"] = "emergency_exit",
        ["security_guard"] = "security_guard",
        ["SecurityGuard"] = "security_guard",
        ["private_door_lock"] = "private_door_lock",
        ["PrivateDoorLock"] = "private_door_lock"
    };

    public static bool TryNormalize(string? rawCode, out string canonicalCode)
    {
        if (string.IsNullOrWhiteSpace(rawCode))
        {
            canonicalCode = string.Empty;
            return false;
        }

        return Aliases.TryGetValue(rawCode.Trim(), out canonicalCode!);
    }
}

/// <summary>
/// Canonical billing unit options matching backend FeeBillingType enum and UtilityFee.AllowedBillingTypes.
/// </summary>
public static class ListingFeeBillingOptions
{
    public const string NotSpecifiedCode = "";
    public const string PerKwh = "PerKwh";
    public const string PerMonth = "PerMonth";
    public const string PerCubicMeter = "PerCubicMeter";
    public const string PerPersonPerMonth = "PerPersonPerMonth";
    public const string PerRoomPerMonth = "PerRoomPerMonth";
    public const string PerVehiclePerMonth = "PerVehiclePerMonth";
    public const string Free = "Free";
    public const string IncludedInRent = "IncludedInRent";

    public static readonly SelectableOption NotSpecified = new(NotSpecifiedCode, "Not specified");
    public static readonly SelectableOption PerKwhOption = new(PerKwh, "VND / kWh");
    public static readonly SelectableOption PerMonthOption = new(PerMonth, "VND / month");
    public static readonly SelectableOption PerCubicMeterOption = new(PerCubicMeter, "VND / m³");
    public static readonly SelectableOption PerPersonPerMonthOption = new(PerPersonPerMonth, "VND / person / month");
    public static readonly SelectableOption PerRoomPerMonthOption = new(PerRoomPerMonth, "VND / room / month");
    public static readonly SelectableOption PerVehiclePerMonthOption = new(PerVehiclePerMonth, "VND / vehicle / month");
    public static readonly SelectableOption FreeOption = new(Free, "Free");
    public static readonly SelectableOption IncludedInRentOption = new(IncludedInRent, "Included in rent");

    public static IReadOnlyList<SelectableOption> AllAdditionalFeeOptions { get; } =
    [
        PerMonthOption,
        PerPersonPerMonthOption,
        PerRoomPerMonthOption,
        PerVehiclePerMonthOption,
        PerKwhOption,
        PerCubicMeterOption,
        FreeOption,
        IncludedInRentOption
    ];

    public static IReadOnlyList<SelectableOption> GetAllowedOptions(UtilityFeeKind kind) => kind switch
    {
        UtilityFeeKind.Electricity => [NotSpecified, PerKwhOption, PerMonthOption, FreeOption, IncludedInRentOption],
        UtilityFeeKind.Water => [NotSpecified, PerCubicMeterOption, PerPersonPerMonthOption, PerRoomPerMonthOption, FreeOption, IncludedInRentOption],
        UtilityFeeKind.Garbage => [NotSpecified, PerPersonPerMonthOption, PerRoomPerMonthOption, FreeOption, IncludedInRentOption],
        UtilityFeeKind.Internet => [NotSpecified, PerPersonPerMonthOption, PerRoomPerMonthOption, FreeOption, IncludedInRentOption],
        UtilityFeeKind.Parking => [NotSpecified, PerVehiclePerMonthOption, FreeOption, IncludedInRentOption],
        _ => [NotSpecified]
    };

    public static bool RequiresAmount(string? billingTypeCode) =>
        !string.IsNullOrWhiteSpace(billingTypeCode) &&
        !string.Equals(billingTypeCode, Free, StringComparison.Ordinal) &&
        !string.Equals(billingTypeCode, IncludedInRent, StringComparison.Ordinal);

    public static bool IsFreeOrIncluded(string? billingTypeCode) =>
        string.Equals(billingTypeCode, Free, StringComparison.Ordinal) ||
        string.Equals(billingTypeCode, IncludedInRent, StringComparison.Ordinal);
}

/// <summary>
/// Observable chip model for the 20 boolean room amenities.
/// </summary>
public sealed partial class AmenityChipItem : ObservableObject
{
    public AmenityChipItem(string code, string label, string group)
    {
        Code = code;
        Label = label;
        Group = group;
    }

    public string Code { get; }
    public string Label { get; }
    public string Group { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectionIndicator))]
    public partial bool IsSelected { get; set; }

    public string SelectionIndicator => IsSelected ? "✓" : "+";
}

/// <summary>
/// Observable draft item for a structured utility fee (Electricity, Water, Garbage, Internet, Parking).
/// </summary>
public sealed partial class UtilityFeeDraftItem : ObservableObject
{
    public UtilityFeeDraftItem(UtilityFeeKind kind, string displayName, SelectableOption? defaultOption = null)
    {
        Kind = kind;
        DisplayName = displayName;
        AllowedOptions = ListingFeeBillingOptions.GetAllowedOptions(kind);
        DefaultOption = defaultOption is not null && AllowedOptions.Contains(defaultOption)
            ? defaultOption
            : AllowedOptions[0];
        SelectedOption = DefaultOption;
    }

    public UtilityFeeKind Kind { get; }
    public string DisplayName { get; }
    public IReadOnlyList<SelectableOption> AllowedOptions { get; }
    public SelectableOption DefaultOption { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAmountInputEnabled))]
    [NotifyPropertyChangedFor(nameof(IsSpecified))]
    [NotifyPropertyChangedFor(nameof(BillingTypeCode))]
    public partial SelectableOption? SelectedOption { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSpecified))]
    public partial string AmountText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    public string BillingTypeCode => SelectedOption?.Code ?? ListingFeeBillingOptions.NotSpecifiedCode;

    /// <summary>
    /// True when the user selected Free/IncludedInRent OR entered an amount for a chargeable billing unit.
    /// Leaving AmountText empty on a default chargeable unit keeps the fee optional/omitted.
    /// </summary>
    public bool IsSpecified =>
        ListingFeeBillingOptions.IsFreeOrIncluded(BillingTypeCode) ||
        (ListingFeeBillingOptions.RequiresAmount(BillingTypeCode) && !string.IsNullOrWhiteSpace(AmountText));

    public bool IsAmountInputEnabled => ListingFeeBillingOptions.RequiresAmount(BillingTypeCode);

    partial void OnAmountTextChanged(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || !ListingFeeBillingOptions.RequiresAmount(BillingTypeCode))
        {
            ErrorMessage = null;
            return;
        }

        ErrorMessage = Services.RoomListings.ListingExtendedFormValidator.TryParseFeeAmount(value, out _)
            ? null
            : $"{DisplayName} amount must be a whole VND amount up to {Services.RoomListings.ListingExtendedFormValidator.MaxFeeAmountVnd:N0} VND.";
    }

    partial void OnSelectedOptionChanged(SelectableOption? value)
    {
        ErrorMessage = null;
        if (!ListingFeeBillingOptions.RequiresAmount(value?.Code))
        {
            // Clear stale positive amount when switching to Not specified, Free, or IncludedInRent.
            AmountText = string.Empty;
        }
    }

    public void SelectByCode(string? billingTypeCode, decimal? amount)
    {
        var match = AllowedOptions.FirstOrDefault(o =>
            string.Equals(o.Code, billingTypeCode ?? string.Empty, StringComparison.OrdinalIgnoreCase))
            ?? DefaultOption;
        SelectedOption = match;
        AmountText = ListingFeeBillingOptions.RequiresAmount(match.Code) && amount.HasValue
            ? amount.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)
            : string.Empty;
        ErrorMessage = null;
    }

    public void Clear()
    {
        SelectedOption = DefaultOption;
        AmountText = string.Empty;
        ErrorMessage = null;
    }
}

/// <summary>
/// Observable draft item for custom additional fees with a stable client identity key.
/// </summary>
public sealed partial class AdditionalFeeDraftItem : ObservableObject
{
    public string ClientKey { get; } = Guid.NewGuid().ToString("N");

    public IReadOnlyList<SelectableOption> BillingOptions => ListingFeeBillingOptions.AllAdditionalFeeOptions;

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AmountText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAmountInputEnabled))]
    [NotifyPropertyChangedFor(nameof(BillingTypeCode))]
    public partial SelectableOption? SelectedOption { get; set; } = ListingFeeBillingOptions.PerMonthOption;

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    public string BillingTypeCode => SelectedOption?.Code ?? ListingFeeBillingOptions.PerMonth;

    public bool IsAmountInputEnabled => ListingFeeBillingOptions.RequiresAmount(BillingTypeCode);

    partial void OnAmountTextChanged(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || !ListingFeeBillingOptions.RequiresAmount(BillingTypeCode))
        {
            ErrorMessage = null;
            return;
        }

        ErrorMessage = Services.RoomListings.ListingExtendedFormValidator.TryParseFeeAmount(value, out _)
            ? null
            : $"Amount must be a whole VND amount up to {Services.RoomListings.ListingExtendedFormValidator.MaxFeeAmountVnd:N0} VND.";
    }

    partial void OnSelectedOptionChanged(SelectableOption? value)
    {
        ErrorMessage = null;
        if (!ListingFeeBillingOptions.RequiresAmount(value?.Code))
        {
            AmountText = string.Empty;
        }
    }
}

/// <summary>
/// API response DTOs matching backend LandlordListingDetailResponse (T08.6).
/// </summary>
public sealed record UtilityFeeDto(
    [property: JsonPropertyName("amount")] decimal? Amount,
    [property: JsonPropertyName("billingType")] string BillingType);

public sealed record AdditionalFeeDto(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("amount")] decimal? Amount,
    [property: JsonPropertyName("billingType")] string BillingType);

public sealed record RentalFeesDto(
    [property: JsonPropertyName("electricityFee")] UtilityFeeDto? ElectricityFee,
    [property: JsonPropertyName("waterFee")] UtilityFeeDto? WaterFee,
    [property: JsonPropertyName("garbageFee")] UtilityFeeDto? GarbageFee,
    [property: JsonPropertyName("internetFee")] UtilityFeeDto? InternetFee,
    [property: JsonPropertyName("parkingFee")] UtilityFeeDto? ParkingFee,
    [property: JsonPropertyName("otherFees")] IReadOnlyList<AdditionalFeeDto>? OtherFees);

public sealed record AdministrativeAddressDto(
    [property: JsonPropertyName("provinceCode")] string ProvinceCode,
    [property: JsonPropertyName("provinceName")] string ProvinceName,
    [property: JsonPropertyName("wardCode")] string WardCode,
    [property: JsonPropertyName("wardName")] string WardName,
    [property: JsonPropertyName("streetAddress")] string StreetAddress);

public sealed record ContactInformationDto(
    [property: JsonPropertyName("contactName")] string ContactName,
    [property: JsonPropertyName("contactPhone")] string ContactPhone,
    [property: JsonPropertyName("contactZalo")] string? ContactZalo,
    [property: JsonPropertyName("landlordType")] string LandlordType);

public sealed record RoomFacilitiesDto(
    [property: JsonPropertyName("washingMachineType")] string? WashingMachineType,
    [property: JsonPropertyName("bathroomType")] string? BathroomType,
    [property: JsonPropertyName("kitchenType")] string? KitchenType,
    [property: JsonPropertyName("parkingType")] string? ParkingType);

public sealed record RentalRulesDto(
    [property: JsonPropertyName("accessHoursType")] string? AccessHoursType,
    [property: JsonPropertyName("curfewTime")] string? CurfewTime,
    [property: JsonPropertyName("livesWithLandlord")] bool? LivesWithLandlord,
    [property: JsonPropertyName("allowsPets")] bool? AllowsPets,
    [property: JsonPropertyName("allowsCooking")] bool? AllowsCooking,
    [property: JsonPropertyName("visitorPolicy")] string? VisitorPolicy,
    [property: JsonPropertyName("visitorConditions")] string? VisitorConditions,
    [property: JsonPropertyName("tenantGenderPreference")] string? TenantGenderPreference,
    [property: JsonPropertyName("minimumLeaseMonths")] int? MinimumLeaseMonths,
    [property: JsonPropertyName("paymentCycleMonths")] int? PaymentCycleMonths,
    [property: JsonPropertyName("hasRentalContract")] bool? HasRentalContract);

/// <summary>
/// Pre-serialized presence-aware multipart field bag for extended T08.6 fields.
/// Only keys present in <see cref="Fields"/> are appended to multipart/form-data.
/// </summary>
public sealed record ListingExtendedMultipartPayload(IReadOnlyDictionary<string, string> Fields)
{
    public static ListingExtendedMultipartPayload Empty { get; } =
        new(new Dictionary<string, string>(StringComparer.Ordinal));
}
