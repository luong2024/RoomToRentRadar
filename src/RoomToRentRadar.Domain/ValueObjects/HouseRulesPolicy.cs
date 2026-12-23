using System.Globalization;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.ValueObjects;

/// <summary>
/// Immutable value object representing structured house rules and building regulations for a room (US11 AC1 + T11.3).
/// </summary>
public sealed record HouseRulesPolicy
{
    public const int MaxQuietHoursLength = 200;
    public const int MaxRuleSectionLength = 300;
    public const int MaxAdditionalRulesCount = 10;
    public const int MaxAdditionalRuleItemLength = 200;

    public string QuietHours { get; }
    public string GuestPolicy { get; }
    public string CookingRules { get; }
    public string ParkingRules { get; }
    public IReadOnlyList<string> AdditionalRules { get; }

    public AccessHoursType? AccessHoursType { get; }
    public TimeOnly? CurfewTime { get; }
    public bool? LivesWithLandlord { get; }
    public bool? AllowsPets { get; }
    public bool? AllowsCooking { get; }
    public VisitorPolicy? VisitorPolicy { get; }
    public string? VisitorConditions { get; }
    public TenantGenderPreference? TenantGenderPreference { get; }
    public int? MinimumLeaseMonths { get; }
    public int? PaymentCycleMonths { get; }
    public bool? HasRentalContract { get; }

    private HouseRulesPolicy(
        string quietHours,
        string guestPolicy,
        string cookingRules,
        string parkingRules,
        IReadOnlyList<string> additionalRules,
        RentalRules validatedExtendedRules)
    {
        QuietHours = quietHours;
        GuestPolicy = guestPolicy;
        CookingRules = cookingRules;
        ParkingRules = parkingRules;
        AdditionalRules = additionalRules;

        AccessHoursType = validatedExtendedRules.AccessHoursType;
        CurfewTime = validatedExtendedRules.CurfewTime;
        LivesWithLandlord = validatedExtendedRules.LivesWithLandlord;
        AllowsPets = validatedExtendedRules.AllowsPets;
        AllowsCooking = validatedExtendedRules.AllowsCooking;
        VisitorPolicy = validatedExtendedRules.VisitorPolicy;
        VisitorConditions = validatedExtendedRules.VisitorConditions;
        TenantGenderPreference = validatedExtendedRules.TenantGenderPreference;
        MinimumLeaseMonths = validatedExtendedRules.MinimumLeaseMonths;
        PaymentCycleMonths = validatedExtendedRules.PaymentCycleMonths;
        HasRentalContract = validatedExtendedRules.HasRentalContract;
    }

    public static HouseRulesPolicy Create(
        string? quietHours,
        string? guestPolicy,
        string? cookingRules,
        string? parkingRules,
        IEnumerable<string>? additionalRules = null,
        AccessHoursType? accessHoursType = null,
        TimeOnly? curfewTime = null,
        bool? livesWithLandlord = null,
        bool? allowsPets = null,
        bool? allowsCooking = null,
        VisitorPolicy? visitorPolicy = null,
        string? visitorConditions = null,
        TenantGenderPreference? tenantGenderPreference = null,
        int? minimumLeaseMonths = null,
        int? paymentCycleMonths = null,
        bool? hasRentalContract = null)
    {
        var normalizedQuietHours = NormalizeRequired(quietHours, nameof(QuietHours), MaxQuietHoursLength);
        var normalizedGuestPolicy = NormalizeRequired(guestPolicy, nameof(GuestPolicy), MaxRuleSectionLength);
        var normalizedCookingRules = NormalizeRequired(cookingRules, nameof(CookingRules), MaxRuleSectionLength);
        var normalizedParkingRules = NormalizeRequired(parkingRules, nameof(ParkingRules), MaxRuleSectionLength);

        var normalizedAdditional = new List<string>();
        if (additionalRules is not null)
        {
            foreach (var raw in additionalRules)
            {
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                var trimmed = raw.Trim();
                if (trimmed.Length > MaxAdditionalRuleItemLength)
                {
                    throw new HouseRulesValidationException(
                        $"Each additional rule must not exceed {MaxAdditionalRuleItemLength} characters.");
                }

                normalizedAdditional.Add(trimmed);
                if (normalizedAdditional.Count > MaxAdditionalRulesCount)
                {
                    throw new HouseRulesValidationException(
                        $"A maximum of {MaxAdditionalRulesCount} additional rules is allowed.");
                }
            }
        }

        RentalRules validatedExtendedRules;
        try
        {
            validatedExtendedRules = RentalRules.Create(
                accessHoursType: accessHoursType,
                curfewTime: curfewTime,
                livesWithLandlord: livesWithLandlord,
                allowsPets: allowsPets,
                allowsCooking: allowsCooking,
                visitorPolicy: visitorPolicy,
                visitorConditions: visitorConditions,
                tenantGenderPreference: tenantGenderPreference,
                minimumLeaseMonths: minimumLeaseMonths,
                paymentCycleMonths: paymentCycleMonths,
                hasRentalContract: hasRentalContract);
        }
        catch (ListingDomainException ex)
        {
            throw new HouseRulesValidationException(ex.Message);
        }

        return new HouseRulesPolicy(
            normalizedQuietHours,
            normalizedGuestPolicy,
            normalizedCookingRules,
            normalizedParkingRules,
            normalizedAdditional.AsReadOnly(),
            validatedExtendedRules);
    }

    /// <summary>
    /// Rehydrates previously persisted house rules without rejecting legacy or drifted combinations on read.
    /// </summary>
    public static HouseRulesPolicy Rehydrate(
        string? quietHours,
        string? guestPolicy,
        string? cookingRules,
        string? parkingRules,
        IEnumerable<string>? additionalRules = null,
        AccessHoursType? accessHoursType = null,
        TimeOnly? curfewTime = null,
        bool? livesWithLandlord = null,
        bool? allowsPets = null,
        bool? allowsCooking = null,
        VisitorPolicy? visitorPolicy = null,
        string? visitorConditions = null,
        TenantGenderPreference? tenantGenderPreference = null,
        int? minimumLeaseMonths = null,
        int? paymentCycleMonths = null,
        bool? hasRentalContract = null)
    {
        var normalizedAdditional = (additionalRules ?? [])
            .Where(static r => !string.IsNullOrWhiteSpace(r))
            .Select(static r => r.Trim())
            .ToList()
            .AsReadOnly();

        var rehydratedExtendedRules = RentalRules.Rehydrate(
            accessHoursType: accessHoursType,
            curfewTime: curfewTime,
            livesWithLandlord: livesWithLandlord,
            allowsPets: allowsPets,
            allowsCooking: allowsCooking,
            visitorPolicy: visitorPolicy,
            visitorConditions: visitorConditions,
            tenantGenderPreference: tenantGenderPreference,
            minimumLeaseMonths: minimumLeaseMonths,
            paymentCycleMonths: paymentCycleMonths,
            hasRentalContract: hasRentalContract);

        return new HouseRulesPolicy(
            string.IsNullOrWhiteSpace(quietHours) ? "Not specified" : quietHours.Trim(),
            string.IsNullOrWhiteSpace(guestPolicy) ? "Not specified" : guestPolicy.Trim(),
            string.IsNullOrWhiteSpace(cookingRules) ? "Not specified" : cookingRules.Trim(),
            string.IsNullOrWhiteSpace(parkingRules) ? "Not specified" : parkingRules.Trim(),
            normalizedAdditional,
            rehydratedExtendedRules);
    }

    public RentalRules? ToRentalRules()
    {
        var rules = RentalRules.Create(
            accessHoursType: AccessHoursType,
            curfewTime: CurfewTime,
            livesWithLandlord: LivesWithLandlord,
            allowsPets: AllowsPets,
            allowsCooking: AllowsCooking,
            visitorPolicy: VisitorPolicy,
            visitorConditions: VisitorConditions,
            tenantGenderPreference: TenantGenderPreference,
            minimumLeaseMonths: MinimumLeaseMonths,
            paymentCycleMonths: PaymentCycleMonths,
            hasRentalContract: HasRentalContract);

        return rules.HasAnyValue ? rules : null;
    }

    public IReadOnlyList<string> ToSummaryLines()
    {
        var lines = new List<string>(15 + AdditionalRules.Count)
        {
            $"Quiet hours: {QuietHours}",
            $"Guest policy: {GuestPolicy}",
            $"Cooking rules: {CookingRules}",
            $"Parking rules: {ParkingRules}"
        };

        if (AccessHoursType.HasValue)
        {
            var accessText = AccessHoursType.Value == Enums.AccessHoursType.Curfew && CurfewTime.HasValue
                ? $"Curfew ({CurfewTime.Value.ToString("HH:mm", CultureInfo.InvariantCulture)})"
                : AccessHoursType.Value.ToString();
            lines.Add($"Access hours: {accessText}");
        }

        if (LivesWithLandlord.HasValue)
        {
            lines.Add($"Lives with landlord: {(LivesWithLandlord.Value ? "Yes" : "No")}");
        }

        if (AllowsPets.HasValue)
        {
            lines.Add($"Pets allowed: {(AllowsPets.Value ? "Yes" : "No")}");
        }

        if (AllowsCooking.HasValue)
        {
            lines.Add($"Cooking allowed: {(AllowsCooking.Value ? "Yes" : "No")}");
        }

        if (VisitorPolicy.HasValue)
        {
            var visitorText = VisitorPolicy.Value == Enums.VisitorPolicy.Conditional && !string.IsNullOrWhiteSpace(VisitorConditions)
                ? $"Conditional ({VisitorConditions})"
                : VisitorPolicy.Value.ToString();
            lines.Add($"Visitor policy: {visitorText}");
        }

        if (TenantGenderPreference.HasValue)
        {
            lines.Add($"Tenant preference: {TenantGenderPreference.Value}");
        }

        if (MinimumLeaseMonths.HasValue)
        {
            lines.Add(MinimumLeaseMonths.Value == 0
                ? "Minimum lease: Flexible"
                : $"Minimum lease: {MinimumLeaseMonths.Value.ToString(CultureInfo.InvariantCulture)} months");
        }

        if (PaymentCycleMonths.HasValue)
        {
            lines.Add($"Payment cycle: Every {PaymentCycleMonths.Value.ToString(CultureInfo.InvariantCulture)} month(s)");
        }

        if (HasRentalContract.HasValue)
        {
            lines.Add($"Rental contract: {(HasRentalContract.Value ? "Yes" : "No")}");
        }

        lines.AddRange(AdditionalRules);
        return lines;
    }

    public bool HasSameRules(HouseRulesPolicy? other)
    {
        if (other is null)
        {
            return false;
        }

        return string.Equals(QuietHours, other.QuietHours, StringComparison.Ordinal)
            && string.Equals(GuestPolicy, other.GuestPolicy, StringComparison.Ordinal)
            && string.Equals(CookingRules, other.CookingRules, StringComparison.Ordinal)
            && string.Equals(ParkingRules, other.ParkingRules, StringComparison.Ordinal)
            && AdditionalRules.SequenceEqual(other.AdditionalRules, StringComparer.Ordinal)
            && AccessHoursType == other.AccessHoursType
            && CurfewTime == other.CurfewTime
            && LivesWithLandlord == other.LivesWithLandlord
            && AllowsPets == other.AllowsPets
            && AllowsCooking == other.AllowsCooking
            && VisitorPolicy == other.VisitorPolicy
            && string.Equals(VisitorConditions, other.VisitorConditions, StringComparison.Ordinal)
            && TenantGenderPreference == other.TenantGenderPreference
            && MinimumLeaseMonths == other.MinimumLeaseMonths
            && PaymentCycleMonths == other.PaymentCycleMonths
            && HasRentalContract == other.HasRentalContract;
    }

    private static string NormalizeRequired(string? value, string fieldName, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new HouseRulesValidationException($"{fieldName} is required.");
        }

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            throw new HouseRulesValidationException($"{fieldName} must not exceed {maxLength} characters.");
        }

        return trimmed;
    }
}
