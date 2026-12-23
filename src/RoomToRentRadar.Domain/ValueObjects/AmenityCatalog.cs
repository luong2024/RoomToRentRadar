using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.ValueObjects;

/// <summary>
/// Canonical catalog of the 20 boolean room amenities, preserving lowercase search tokens
/// already used by existing search queries and filters while accepting PascalCase aliases.
/// </summary>
public static class AmenityCatalog
{
    public static class Codes
    {
        // Furniture (9)
        public const string AirConditioner = "aircon";
        public const string WaterHeater = "water_heater";
        public const string Refrigerator = "refrigerator";
        public const string Bed = "bed";
        public const string Wardrobe = "wardrobe";
        public const string StudyDesk = "study_desk";
        public const string Fan = "fan";
        public const string KitchenCounter = "kitchen_counter";
        public const string FullyFurnished = "fully_furnished";

        // Living (5)
        public const string Balcony = "balcony";
        public const string Window = "window";
        public const string Mezzanine = "mezzanine";
        public const string ClothesDryingArea = "clothes_drying_area";
        public const string Wifi = "wifi";

        // Security (6)
        public const string SecurityCamera = "security_camera";
        public const string SecureGate = "secure_gate";
        public const string FireSafetyEquipment = "fire_safety_equipment";
        public const string EmergencyExit = "emergency_exit";
        public const string SecurityGuard = "security_guard";
        public const string PrivateDoorLock = "private_door_lock";
    }

    private static readonly IReadOnlyList<string> OrderedCanonicalCodes =
    [
        Codes.AirConditioner,
        Codes.WaterHeater,
        Codes.Refrigerator,
        Codes.Bed,
        Codes.Wardrobe,
        Codes.StudyDesk,
        Codes.Fan,
        Codes.KitchenCounter,
        Codes.FullyFurnished,
        Codes.Balcony,
        Codes.Window,
        Codes.Mezzanine,
        Codes.ClothesDryingArea,
        Codes.Wifi,
        Codes.SecurityCamera,
        Codes.SecureGate,
        Codes.FireSafetyEquipment,
        Codes.EmergencyExit,
        Codes.SecurityGuard,
        Codes.PrivateDoorLock
    ];

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        [Codes.AirConditioner] = Codes.AirConditioner,
        ["AirConditioner"] = Codes.AirConditioner,
        ["air_conditioner"] = Codes.AirConditioner,
        [Codes.WaterHeater] = Codes.WaterHeater,
        ["WaterHeater"] = Codes.WaterHeater,
        [Codes.Refrigerator] = Codes.Refrigerator,
        ["Refrigerator"] = Codes.Refrigerator,
        [Codes.Bed] = Codes.Bed,
        ["Bed"] = Codes.Bed,
        [Codes.Wardrobe] = Codes.Wardrobe,
        ["Wardrobe"] = Codes.Wardrobe,
        [Codes.StudyDesk] = Codes.StudyDesk,
        ["StudyDesk"] = Codes.StudyDesk,
        [Codes.Fan] = Codes.Fan,
        ["Fan"] = Codes.Fan,
        [Codes.KitchenCounter] = Codes.KitchenCounter,
        ["KitchenCounter"] = Codes.KitchenCounter,
        [Codes.FullyFurnished] = Codes.FullyFurnished,
        ["FullyFurnished"] = Codes.FullyFurnished,
        [Codes.Balcony] = Codes.Balcony,
        ["Balcony"] = Codes.Balcony,
        [Codes.Window] = Codes.Window,
        ["Window"] = Codes.Window,
        [Codes.Mezzanine] = Codes.Mezzanine,
        ["Mezzanine"] = Codes.Mezzanine,
        [Codes.ClothesDryingArea] = Codes.ClothesDryingArea,
        ["ClothesDryingArea"] = Codes.ClothesDryingArea,
        [Codes.Wifi] = Codes.Wifi,
        ["Wifi"] = Codes.Wifi,
        ["Wi-Fi"] = Codes.Wifi,
        [Codes.SecurityCamera] = Codes.SecurityCamera,
        ["SecurityCamera"] = Codes.SecurityCamera,
        [Codes.SecureGate] = Codes.SecureGate,
        ["SecureGate"] = Codes.SecureGate,
        [Codes.FireSafetyEquipment] = Codes.FireSafetyEquipment,
        ["FireSafetyEquipment"] = Codes.FireSafetyEquipment,
        [Codes.EmergencyExit] = Codes.EmergencyExit,
        ["EmergencyExit"] = Codes.EmergencyExit,
        [Codes.SecurityGuard] = Codes.SecurityGuard,
        ["SecurityGuard"] = Codes.SecurityGuard,
        [Codes.PrivateDoorLock] = Codes.PrivateDoorLock,
        ["PrivateDoorLock"] = Codes.PrivateDoorLock
    };

    public static IReadOnlyList<string> AllCanonicalCodes => OrderedCanonicalCodes;

    public static bool TryNormalize(string? rawCode, out string canonicalCode)
    {
        if (string.IsNullOrWhiteSpace(rawCode))
        {
            canonicalCode = string.Empty;
            return false;
        }

        return Aliases.TryGetValue(rawCode.Trim(), out canonicalCode!);
    }

    public static IReadOnlyList<string> NormalizeAndValidate(IEnumerable<string?>? rawCodes, string fieldName = "amenities")
    {
        if (rawCodes is null)
        {
            return Array.Empty<string>();
        }

        var normalized = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var raw in rawCodes)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                throw new ListingDomainException(fieldName, "Amenity codes cannot be null or whitespace.");
            }

            if (!TryNormalize(raw, out var canonical))
            {
                throw new ListingDomainException(fieldName, $"Amenity code '{raw.Trim()}' is not supported.");
            }

            if (seen.Add(canonical))
            {
                normalized.Add(canonical);
            }
        }

        return normalized.AsReadOnly();
    }
}
