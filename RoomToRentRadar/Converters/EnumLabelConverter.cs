using System.Globalization;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Resources.Strings;

namespace RoomToRentRadar.Converters;

/// <summary>
/// Culture-aware enum label display converter (OneWay) for room types, amenities and safety features
/// (US15 AC3, BR-I18N-03). Supports <see cref="IValueConverter"/> and
/// <see cref="IMultiValueConverter"/> (<c>[enum, culture]</c>).
/// </summary>
public sealed class EnumLabelConverter : IValueConverter, IMultiValueConverter
{
    private static readonly IReadOnlyDictionary<RoomType, string> RoomTypeResourceKeys = new Dictionary<RoomType, string>
    {
        [RoomType.BoardingRoom] = "RoomType_BoardingRoom",
        [RoomType.MiniApartment] = "RoomType_MiniApartment",
        [RoomType.WholeHouse] = "RoomType_WholeHouse",
        [RoomType.Dormitory] = "RoomType_Dormitory"
    };

    private static readonly IReadOnlyDictionary<Amenity, string> AmenityResourceKeys = new Dictionary<Amenity, string>
    {
        [Amenity.AirConditioner] = "Amenity_AirConditioner",
        [Amenity.WaterHeater] = "Amenity_WaterHeater",
        [Amenity.PrivateBathroom] = "Amenity_PrivateBathroom",
        [Amenity.Wifi] = "Amenity_Wifi",
        [Amenity.Kitchen] = "Amenity_Kitchen",
        [Amenity.WashingMachine] = "Amenity_WashingMachine",
        [Amenity.Fridge] = "Amenity_Fridge",
        [Amenity.Bed] = "Amenity_Bed",
        [Amenity.Wardrobe] = "Amenity_Wardrobe",
        [Amenity.Desk] = "Amenity_Desk",
        [Amenity.Balcony] = "Amenity_Balcony",
        [Amenity.Window] = "Amenity_Window",
        [Amenity.MotorbikeParking] = "Amenity_MotorbikeParking",
        [Amenity.Elevator] = "Amenity_Elevator",
        [Amenity.DryingArea] = "Amenity_DryingArea"
    };

    // Safety feature enum names differ from the resource keys, so the mapping stays explicit.
    private static readonly IReadOnlyDictionary<SafetyFeature, string> SafetyFeatureResourceKeys = new Dictionary<SafetyFeature, string>
    {
        [SafetyFeature.Cctv] = "Safety_Cctv",
        [SafetyFeature.SecureEntrance] = "Safety_SecureEntrance",
        [SafetyFeature.FireSafety] = "Safety_FireExtinguisher",
        [SafetyFeature.OwnerOrGuardOnSite] = "Safety_OwnerLivesOnSite",
        [SafetyFeature.WellLitAccess] = "Safety_WellLitAccessPath"
    };

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var resolvedCulture = CultureFormatting.ResolveCulture(parameter, culture);
        return FormatLabel(value, resolvedCulture);
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException($"{nameof(EnumLabelConverter)} supports OneWay display formatting only.");

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values is null || values.Length == 0)
        {
            return CultureFormatting.FallbackValue;
        }

        var cultureInput = values.Length > 1 && values[1] is CultureInfo or string
            ? values[1]
            : parameter;
        var resolvedCulture = CultureFormatting.ResolveCulture(cultureInput, culture);
        return FormatLabel(values[0], resolvedCulture);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException($"{nameof(EnumLabelConverter)} supports OneWay display formatting only.");

    /// <summary>Maps a supported enum value to its explicit resource key; unsupported inputs return false.</summary>
    internal static bool TryGetResourceKey(object? value, out string resourceKey)
    {
        var key = value switch
        {
            RoomType roomType => RoomTypeResourceKeys.GetValueOrDefault(roomType),
            Amenity amenity => AmenityResourceKeys.GetValueOrDefault(amenity),
            SafetyFeature safetyFeature => SafetyFeatureResourceKeys.GetValueOrDefault(safetyFeature),
            _ => null
        };

        resourceKey = key ?? string.Empty;
        return key is not null;
    }

    /// <summary>Looks up the localized label (BR-I18N-01), falling back to English and then the em dash placeholder.</summary>
    internal static string GetLocalizedLabel(string resourceKey, CultureInfo culture)
    {
        if (string.IsNullOrWhiteSpace(resourceKey))
        {
            return CultureFormatting.FallbackValue;
        }

        var label = AppResources.ResourceManager.GetString(resourceKey, culture);
        if (string.IsNullOrWhiteSpace(label))
        {
            label = AppResources.ResourceManager.GetString(resourceKey, CultureFormatting.EnglishCulture);
        }

        return string.IsNullOrWhiteSpace(label) ? CultureFormatting.FallbackValue : label;
    }

    private static string FormatLabel(object? value, CultureInfo culture) =>
        TryGetResourceKey(value, out var resourceKey)
            ? GetLocalizedLabel(resourceKey, culture)
            : CultureFormatting.FallbackValue;
}
