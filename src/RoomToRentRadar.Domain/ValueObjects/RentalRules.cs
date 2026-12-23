using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.ValueObjects;

/// <summary>
/// Tracks which rental rule slots were explicitly modified or cleared during an update so persistence adapters
/// can preserve untouched legacy/unrecognized enum values without resurrecting explicitly changed or removed fields.
/// </summary>
[Flags]
public enum RentalRuleFieldMask
{
    None = 0,
    AccessHoursType = 1 << 0,
    CurfewTime = 1 << 1,
    LivesWithLandlord = 1 << 2,
    AllowsPets = 1 << 3,
    AllowsCooking = 1 << 4,
    VisitorPolicy = 1 << 5,
    VisitorConditions = 1 << 6,
    TenantGenderPreference = 1 << 7,
    MinimumLeaseMonths = 1 << 8,
    PaymentCycleMonths = 1 << 9,
    HasRentalContract = 1 << 10,
    All = AccessHoursType | CurfewTime | LivesWithLandlord | AllowsPets | AllowsCooking |
          VisitorPolicy | VisitorConditions | TenantGenderPreference |
          MinimumLeaseMonths | PaymentCycleMonths | HasRentalContract
}

/// <summary>
/// Value object representing structured rental rules and lease conditions (T08.6).
/// Stored independently of US11 RoomHouseRules text policies.
/// </summary>
public sealed record RentalRules
{
    public const int MaxVisitorConditionsLength = 500;
    public static readonly IReadOnlySet<int> AllowedMinimumLeaseMonths = new HashSet<int> { 0, 3, 6, 12 };
    public static readonly IReadOnlySet<int> AllowedPaymentCycleMonths = new HashSet<int> { 1, 3, 6 };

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

    private RentalRules(
        AccessHoursType? accessHoursType,
        TimeOnly? curfewTime,
        bool? livesWithLandlord,
        bool? allowsPets,
        bool? allowsCooking,
        VisitorPolicy? visitorPolicy,
        string? visitorConditions,
        TenantGenderPreference? tenantGenderPreference,
        int? minimumLeaseMonths,
        int? paymentCycleMonths,
        bool? hasRentalContract)
    {
        AccessHoursType = accessHoursType;
        CurfewTime = curfewTime;
        LivesWithLandlord = livesWithLandlord;
        AllowsPets = allowsPets;
        AllowsCooking = allowsCooking;
        VisitorPolicy = visitorPolicy;
        VisitorConditions = visitorConditions;
        TenantGenderPreference = tenantGenderPreference;
        MinimumLeaseMonths = minimumLeaseMonths;
        PaymentCycleMonths = paymentCycleMonths;
        HasRentalContract = hasRentalContract;
    }

    public bool HasAnyValue =>
        AccessHoursType.HasValue ||
        CurfewTime.HasValue ||
        LivesWithLandlord.HasValue ||
        AllowsPets.HasValue ||
        AllowsCooking.HasValue ||
        VisitorPolicy.HasValue ||
        !string.IsNullOrWhiteSpace(VisitorConditions) ||
        TenantGenderPreference.HasValue ||
        MinimumLeaseMonths.HasValue ||
        PaymentCycleMonths.HasValue ||
        HasRentalContract.HasValue;

    public bool HasAllCoreRules =>
        AccessHoursType.HasValue &&
        LivesWithLandlord.HasValue &&
        AllowsPets.HasValue &&
        AllowsCooking.HasValue &&
        VisitorPolicy.HasValue &&
        TenantGenderPreference.HasValue &&
        MinimumLeaseMonths.HasValue &&
        PaymentCycleMonths.HasValue &&
        HasRentalContract.HasValue;

    public static RentalRules Create(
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
        if (accessHoursType.HasValue && !Enum.IsDefined(accessHoursType.Value))
        {
            throw new ListingDomainException("accessHoursType", "AccessHoursType is invalid.");
        }

        TimeOnly? normalizedCurfewTime;
        if (accessHoursType == Enums.AccessHoursType.Curfew)
        {
            if (!curfewTime.HasValue)
            {
                throw new ListingDomainException("curfewTime", "CurfewTime is required when AccessHoursType is Curfew.");
            }

            normalizedCurfewTime = curfewTime.Value;
        }
        else if (accessHoursType == Enums.AccessHoursType.Unrestricted)
        {
            // Clear stale curfew time when transitioning to unrestricted access hours.
            normalizedCurfewTime = null;
        }
        else
        {
            if (curfewTime.HasValue)
            {
                throw new ListingDomainException("curfewTime", "CurfewTime requires AccessHoursType to be Curfew.");
            }

            normalizedCurfewTime = null;
        }

        if (visitorPolicy.HasValue && !Enum.IsDefined(visitorPolicy.Value))
        {
            throw new ListingDomainException("visitorPolicy", "VisitorPolicy is invalid.");
        }

        string? normalizedVisitorConditions;
        if (visitorPolicy == Enums.VisitorPolicy.Conditional)
        {
            if (string.IsNullOrWhiteSpace(visitorConditions))
            {
                throw new ListingDomainException("visitorConditions", "VisitorConditions is required when VisitorPolicy is Conditional.");
            }

            var trimmed = visitorConditions.Trim();
            if (trimmed.Length > MaxVisitorConditionsLength)
            {
                throw new ListingDomainException("visitorConditions", $"VisitorConditions must not exceed {MaxVisitorConditionsLength} characters.");
            }

            normalizedVisitorConditions = trimmed;
        }
        else if (visitorPolicy is Enums.VisitorPolicy.Allowed or Enums.VisitorPolicy.NotAllowed)
        {
            // Clear stale visitor conditions when switching away from Conditional.
            normalizedVisitorConditions = null;
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(visitorConditions))
            {
                throw new ListingDomainException("visitorConditions", "VisitorConditions requires VisitorPolicy to be Conditional.");
            }

            normalizedVisitorConditions = null;
        }

        if (tenantGenderPreference.HasValue && !Enum.IsDefined(tenantGenderPreference.Value))
        {
            throw new ListingDomainException("tenantGenderPreference", "TenantGenderPreference is invalid.");
        }

        if (minimumLeaseMonths.HasValue && !AllowedMinimumLeaseMonths.Contains(minimumLeaseMonths.Value))
        {
            throw new ListingDomainException("minimumLeaseMonths", "MinimumLeaseMonths must be one of 0, 3, 6, or 12.");
        }

        if (paymentCycleMonths.HasValue && !AllowedPaymentCycleMonths.Contains(paymentCycleMonths.Value))
        {
            throw new ListingDomainException("paymentCycleMonths", "PaymentCycleMonths must be one of 1, 3, or 6.");
        }

        return new RentalRules(
            accessHoursType,
            normalizedCurfewTime,
            livesWithLandlord,
            allowsPets,
            allowsCooking,
            visitorPolicy,
            normalizedVisitorConditions,
            tenantGenderPreference,
            minimumLeaseMonths,
            paymentCycleMonths,
            hasRentalContract);
    }

    /// <summary>
    /// Rehydrates previously persisted rental rules without rejecting legacy combinations on read.
    /// </summary>
    public static RentalRules Rehydrate(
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
        bool? hasRentalContract = null) =>
        new(
            accessHoursType,
            curfewTime,
            livesWithLandlord,
            allowsPets,
            allowsCooking,
            visitorPolicy,
            string.IsNullOrWhiteSpace(visitorConditions) ? null : visitorConditions.Trim(),
            tenantGenderPreference,
            minimumLeaseMonths,
            paymentCycleMonths,
            hasRentalContract);
}
