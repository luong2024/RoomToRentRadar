using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RoomToRentRadar.Models.RoomDetails;

public enum HouseRulesAccessHoursType
{
    Unrestricted = 1,
    Curfew = 2
}

public enum HouseRulesVisitorPolicy
{
    Allowed = 1,
    NotAllowed = 2,
    Conditional = 3
}

public enum HouseRulesTenantGenderPreference
{
    Any = 1,
    Male = 2,
    Female = 3
}

public sealed class RoomHouseRulesApiDto
{
    public string RoomId { get; set; } = string.Empty;
    public Guid? LandlordId { get; set; }
    public int Version { get; set; }
    public string QuietHours { get; set; } = string.Empty;
    public string GuestPolicy { get; set; } = string.Empty;
    public string CookingRules { get; set; } = string.Empty;
    public string ParkingRules { get; set; } = string.Empty;
    public List<string> AdditionalRules { get; set; } = [];
    public DateTimeOffset? UpdatedAtUtc { get; set; }
    public Guid? UpdatedByUserId { get; set; }
    public bool IsLegacyFallback { get; set; }

    [JsonConverter(typeof(FlexibleNullableEnumJsonConverter<HouseRulesAccessHoursType>))]
    public HouseRulesAccessHoursType? AccessHoursType { get; set; }
    public string? CurfewTime { get; set; }
    public bool? LivesWithLandlord { get; set; }
    public bool? AllowsPets { get; set; }
    public bool? AllowsCooking { get; set; }

    [JsonConverter(typeof(FlexibleNullableEnumJsonConverter<HouseRulesVisitorPolicy>))]
    public HouseRulesVisitorPolicy? VisitorPolicy { get; set; }
    public string? VisitorConditions { get; set; }

    [JsonConverter(typeof(FlexibleNullableEnumJsonConverter<HouseRulesTenantGenderPreference>))]
    public HouseRulesTenantGenderPreference? TenantGenderPreference { get; set; }
    public int? MinimumLeaseMonths { get; set; }
    public int? PaymentCycleMonths { get; set; }
    public bool? HasRentalContract { get; set; }
}

public sealed class HouseRulesVersionApiDto
{
    public string RoomId { get; set; } = string.Empty;
    public int Version { get; set; }
    public string QuietHours { get; set; } = string.Empty;
    public string GuestPolicy { get; set; } = string.Empty;
    public string CookingRules { get; set; } = string.Empty;
    public string ParkingRules { get; set; } = string.Empty;
    public List<string> AdditionalRules { get; set; } = [];
    public string? ChangeNote { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public Guid UpdatedByUserId { get; set; }

    [JsonConverter(typeof(FlexibleNullableEnumJsonConverter<HouseRulesAccessHoursType>))]
    public HouseRulesAccessHoursType? AccessHoursType { get; set; }
    public string? CurfewTime { get; set; }
    public bool? LivesWithLandlord { get; set; }
    public bool? AllowsPets { get; set; }
    public bool? AllowsCooking { get; set; }

    [JsonConverter(typeof(FlexibleNullableEnumJsonConverter<HouseRulesVisitorPolicy>))]
    public HouseRulesVisitorPolicy? VisitorPolicy { get; set; }
    public string? VisitorConditions { get; set; }

    [JsonConverter(typeof(FlexibleNullableEnumJsonConverter<HouseRulesTenantGenderPreference>))]
    public HouseRulesTenantGenderPreference? TenantGenderPreference { get; set; }
    public int? MinimumLeaseMonths { get; set; }
    public int? PaymentCycleMonths { get; set; }
    public bool? HasRentalContract { get; set; }
}

public sealed record UpdateHouseRulesApiRequest(
    string QuietHours,
    string GuestPolicy,
    string CookingRules,
    string ParkingRules,
    List<string>? AdditionalRules = null,
    string? ChangeNote = null,
    int? ExpectedVersion = null,
    HouseRulesAccessHoursType? AccessHoursType = null,
    string? CurfewTime = null,
    bool? LivesWithLandlord = null,
    bool? AllowsPets = null,
    bool? AllowsCooking = null,
    HouseRulesVisitorPolicy? VisitorPolicy = null,
    string? VisitorConditions = null,
    HouseRulesTenantGenderPreference? TenantGenderPreference = null,
    int? MinimumLeaseMonths = null,
    int? PaymentCycleMonths = null,
    bool? HasRentalContract = null);

public sealed class RoomHouseRulesModel
{
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    public string RoomId { get; set; } = string.Empty;
    public Guid? LandlordId { get; set; }
    public int Version { get; set; }
    public string QuietHours { get; set; } = string.Empty;
    public string GuestPolicy { get; set; } = string.Empty;
    public string CookingRules { get; set; } = string.Empty;
    public string ParkingRules { get; set; } = string.Empty;
    public List<string> AdditionalRules { get; set; } = [];
    public DateTimeOffset? UpdatedAtUtc { get; set; }
    public Guid? UpdatedByUserId { get; set; }
    public bool IsLegacyFallback { get; set; }

    public HouseRulesAccessHoursType? AccessHoursType { get; set; }
    public string? CurfewTime { get; set; }
    public bool? LivesWithLandlord { get; set; }
    public bool? AllowsPets { get; set; }
    public bool? AllowsCooking { get; set; }
    public HouseRulesVisitorPolicy? VisitorPolicy { get; set; }
    public string? VisitorConditions { get; set; }
    public HouseRulesTenantGenderPreference? TenantGenderPreference { get; set; }
    public int? MinimumLeaseMonths { get; set; }
    public int? PaymentCycleMonths { get; set; }
    public bool? HasRentalContract { get; set; }

    public string VersionBadgeText => IsLegacyFallback ? "Legacy" : $"v{Version}";

    public string NaturalStatusText => IsLegacyFallback
        ? "Standard rules"
        : UpdatedAtUtc.HasValue
            ? $"Updated {UpdatedAtUtc.Value.ToOffset(VietnamOffset).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}"
            : "Active rules";

    public bool HasAdditionalRules => AdditionalRules.Count > 0;

    public string FormattedUpdatedAt => UpdatedAtUtc.HasValue
        ? $"Updated {UpdatedAtUtc.Value.ToOffset(VietnamOffset).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)} (ICT)"
        : string.Empty;

    public string AccessHoursDisplay => HouseRulesFormattingHelper.FormatAccessHours(AccessHoursType, CurfewTime);
    public string GuestAndPetSummary => HouseRulesFormattingHelper.FormatGuestAndPet(VisitorPolicy, VisitorConditions, AllowsPets);
    public string CookingPolicyDisplay => AllowsCooking switch
    {
        true => "Cooking allowed",
        false => "Cooking not allowed",
        null => string.Empty
    };
    public string TenantPreferenceDisplay => HouseRulesFormattingHelper.FormatTenantPreference(TenantGenderPreference, LivesWithLandlord);
    public string LeaseTermsDisplay => HouseRulesFormattingHelper.FormatLeaseTerms(MinimumLeaseMonths, HasRentalContract);
    public string PaymentCycleDisplay => HouseRulesFormattingHelper.FormatPaymentCycle(PaymentCycleMonths);
    public bool HasAccessHoursDisplay => !string.IsNullOrEmpty(AccessHoursDisplay);
    public bool HasGuestAndPetSummary => !string.IsNullOrEmpty(GuestAndPetSummary);
    public bool HasCookingPolicyDisplay => !string.IsNullOrEmpty(CookingPolicyDisplay);
    public bool HasTenantPreferenceDisplay => !string.IsNullOrEmpty(TenantPreferenceDisplay);
    public bool HasLeaseTermsDisplay => !string.IsNullOrEmpty(LeaseTermsDisplay);
    public bool HasPaymentCycleDisplay => !string.IsNullOrEmpty(PaymentCycleDisplay);
    public bool HasStructuredDetails =>
        HasAccessHoursDisplay ||
        HasGuestAndPetSummary ||
        HasCookingPolicyDisplay ||
        HasTenantPreferenceDisplay ||
        HasLeaseTermsDisplay ||
        HasPaymentCycleDisplay;

    public RentalRulesApiDto? ToRentalRulesApiDto(RentalRulesApiDto? fallback = null)
    {
        var dto = new RentalRulesApiDto
        {
            AccessHoursType = AccessHoursType?.ToString() ?? fallback?.AccessHoursType,
            CurfewTime = AccessHoursType == HouseRulesAccessHoursType.Unrestricted
                ? null
                : CurfewTime ?? fallback?.CurfewTime,
            LivesWithLandlord = LivesWithLandlord ?? fallback?.LivesWithLandlord,
            AllowsPets = AllowsPets ?? fallback?.AllowsPets,
            AllowsCooking = AllowsCooking ?? fallback?.AllowsCooking,
            VisitorPolicy = VisitorPolicy?.ToString() ?? fallback?.VisitorPolicy,
            VisitorConditions = VisitorPolicy is HouseRulesVisitorPolicy.Allowed or HouseRulesVisitorPolicy.NotAllowed
                ? null
                : VisitorConditions ?? fallback?.VisitorConditions,
            TenantGenderPreference = TenantGenderPreference?.ToString() ?? fallback?.TenantGenderPreference,
            MinimumLeaseMonths = MinimumLeaseMonths ?? fallback?.MinimumLeaseMonths,
            PaymentCycleMonths = PaymentCycleMonths ?? fallback?.PaymentCycleMonths,
            HasRentalContract = HasRentalContract ?? fallback?.HasRentalContract
        };

        return dto.AccessHoursType is not null ||
               dto.CurfewTime is not null ||
               dto.LivesWithLandlord.HasValue ||
               dto.AllowsPets.HasValue ||
               dto.AllowsCooking.HasValue ||
               dto.VisitorPolicy is not null ||
               dto.VisitorConditions is not null ||
               dto.TenantGenderPreference is not null ||
               dto.MinimumLeaseMonths.HasValue ||
               dto.PaymentCycleMonths.HasValue ||
               dto.HasRentalContract.HasValue
            ? dto
            : null;
    }
}

public sealed class HouseRulesVersionModel
{
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    public string RoomId { get; set; } = string.Empty;
    public int Version { get; set; }
    public string QuietHours { get; set; } = string.Empty;
    public string GuestPolicy { get; set; } = string.Empty;
    public string CookingRules { get; set; } = string.Empty;
    public string ParkingRules { get; set; } = string.Empty;
    public List<string> AdditionalRules { get; set; } = [];
    public string? ChangeNote { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public Guid UpdatedByUserId { get; set; }

    public HouseRulesAccessHoursType? AccessHoursType { get; set; }
    public string? CurfewTime { get; set; }
    public bool? LivesWithLandlord { get; set; }
    public bool? AllowsPets { get; set; }
    public bool? AllowsCooking { get; set; }
    public HouseRulesVisitorPolicy? VisitorPolicy { get; set; }
    public string? VisitorConditions { get; set; }
    public HouseRulesTenantGenderPreference? TenantGenderPreference { get; set; }
    public int? MinimumLeaseMonths { get; set; }
    public int? PaymentCycleMonths { get; set; }
    public bool? HasRentalContract { get; set; }

    public string VersionBadgeText => $"v{Version}";

    public string EditionLabel => $"Update #{Version}";

    public bool HasChangeNote => !string.IsNullOrWhiteSpace(ChangeNote);

    public bool HasAdditionalRules => AdditionalRules.Count > 0;

    public string FormattedUpdatedAt => $"{UpdatedAtUtc.ToOffset(VietnamOffset).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)} (ICT)";

    public string StructuredSummaryDisplay => HouseRulesFormattingHelper.FormatCompactSummary(
        AccessHoursType,
        CurfewTime,
        VisitorPolicy,
        VisitorConditions,
        AllowsPets,
        AllowsCooking,
        TenantGenderPreference,
        LivesWithLandlord,
        MinimumLeaseMonths,
        PaymentCycleMonths,
        HasRentalContract);

    public bool HasStructuredSummary => !string.IsNullOrEmpty(StructuredSummaryDisplay);
}

internal static class HouseRulesFormattingHelper
{
    public static string NormalizeCurfewTime(string? curfewTime)
    {
        if (string.IsNullOrWhiteSpace(curfewTime))
        {
            return string.Empty;
        }

        var trimmed = curfewTime.Trim();
        return TimeOnly.TryParseExact(
            trimmed,
            ["HH:mm", "H:mm", "HH:mm:ss", "H:mm:ss"],
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var parsed)
            ? parsed.ToString("HH:mm", CultureInfo.InvariantCulture)
            : trimmed;
    }

    public static string FormatAccessHours(HouseRulesAccessHoursType? accessHoursType, string? curfewTime) =>
        accessHoursType switch
        {
            HouseRulesAccessHoursType.Unrestricted => "Unrestricted (24/7)",
            HouseRulesAccessHoursType.Curfew when !string.IsNullOrWhiteSpace(curfewTime) => $"Curfew at {NormalizeCurfewTime(curfewTime)}",
            HouseRulesAccessHoursType.Curfew => "Curfew",
            _ => string.Empty
        };

    public static string FormatGuestAndPet(
        HouseRulesVisitorPolicy? visitorPolicy,
        string? visitorConditions,
        bool? allowsPets)
    {
        var parts = new List<string>();
        var visitorText = visitorPolicy switch
        {
            HouseRulesVisitorPolicy.Allowed => "Visitors allowed",
            HouseRulesVisitorPolicy.NotAllowed => "No visitors",
            HouseRulesVisitorPolicy.Conditional when !string.IsNullOrWhiteSpace(visitorConditions) =>
                $"Visitors: {visitorConditions.Trim()}",
            HouseRulesVisitorPolicy.Conditional => "Visitors conditional",
            _ => null
        };
        if (!string.IsNullOrEmpty(visitorText))
        {
            parts.Add(visitorText);
        }

        if (allowsPets.HasValue)
        {
            parts.Add(allowsPets.Value ? "Pets allowed" : "No pets");
        }

        return string.Join(" • ", parts);
    }

    public static string FormatTenantPreference(
        HouseRulesTenantGenderPreference? genderPreference,
        bool? livesWithLandlord)
    {
        var parts = new List<string>();
        var genderText = genderPreference switch
        {
            HouseRulesTenantGenderPreference.Any => "Any gender",
            HouseRulesTenantGenderPreference.Male => "Male only",
            HouseRulesTenantGenderPreference.Female => "Female only",
            _ => null
        };
        if (!string.IsNullOrEmpty(genderText))
        {
            parts.Add(genderText);
        }

        if (livesWithLandlord.HasValue)
        {
            parts.Add(livesWithLandlord.Value ? "Lives with landlord" : "Separate from landlord");
        }

        return string.Join(" • ", parts);
    }

    public static string FormatLeaseTerms(int? minimumLeaseMonths, bool? hasRentalContract)
    {
        var parts = new List<string>();
        if (minimumLeaseMonths.HasValue)
        {
            parts.Add(minimumLeaseMonths.Value == 0
                ? "No minimum lease"
                : $"Min lease: {minimumLeaseMonths.Value} months");
        }

        if (hasRentalContract.HasValue)
        {
            parts.Add(hasRentalContract.Value ? "Written contract" : "No formal contract");
        }

        return string.Join(" • ", parts);
    }

    public static string FormatPaymentCycle(int? paymentCycleMonths) =>
        paymentCycleMonths.HasValue
            ? $"Pay every {paymentCycleMonths.Value} {(paymentCycleMonths.Value == 1 ? "month" : "months")}"
            : string.Empty;

    public static string FormatCompactSummary(
        HouseRulesAccessHoursType? accessHoursType,
        string? curfewTime,
        HouseRulesVisitorPolicy? visitorPolicy,
        string? visitorConditions,
        bool? allowsPets,
        bool? allowsCooking,
        HouseRulesTenantGenderPreference? genderPreference,
        bool? livesWithLandlord,
        int? minimumLeaseMonths,
        int? paymentCycleMonths,
        bool? hasRentalContract)
    {
        var cookingText = allowsCooking switch
        {
            true => "Cooking allowed",
            false => "Cooking not allowed",
            null => string.Empty
        };

        var segments = new[]
        {
            FormatAccessHours(accessHoursType, curfewTime),
            FormatGuestAndPet(visitorPolicy, visitorConditions, allowsPets),
            cookingText,
            FormatTenantPreference(genderPreference, livesWithLandlord),
            FormatLeaseTerms(minimumLeaseMonths, hasRentalContract),
            FormatPaymentCycle(paymentCycleMonths)
        }
        .Where(static s => !string.IsNullOrEmpty(s));

        return string.Join(" | ", segments);
    }
}

internal sealed class FlexibleNullableEnumJsonConverter<TEnum> : JsonConverter<TEnum?> where TEnum : struct, Enum
{
    public override TEnum? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var intVal))
        {
            var enumVal = (TEnum)Enum.ToObject(typeof(TEnum), intVal);
            if (Enum.IsDefined(enumVal))
            {
                return enumVal;
            }

            throw new JsonException($"Unsupported numeric value {intVal} for enum '{typeof(TEnum).Name}'.");
        }

        if (reader.TokenType == JsonTokenType.String)
        {
            var raw = reader.GetString();
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            if (Enum.TryParse<TEnum>(raw, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed))
            {
                return parsed;
            }

            throw new JsonException($"Unsupported string value '{raw}' for enum '{typeof(TEnum).Name}'.");
        }

        throw new JsonException($"Unexpected JSON token '{reader.TokenType}' for enum '{typeof(TEnum).Name}'.");
    }

    public override void Write(Utf8JsonWriter writer, TEnum? value, JsonSerializerOptions options)
    {
        if (value.HasValue)
        {
            writer.WriteNumberValue(Convert.ToInt32(value.Value, CultureInfo.InvariantCulture));
        }
        else
        {
            writer.WriteNullValue();
        }
    }
}
