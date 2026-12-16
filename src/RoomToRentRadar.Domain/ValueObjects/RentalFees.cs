using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.ValueObjects;

public enum UtilityFeeKind
{
    Electricity = 1,
    Water = 2,
    Garbage = 3,
    Internet = 4,
    Parking = 5
}

/// <summary>
/// Tracks which fee slots were explicitly modified or cleared during an update so persistence adapters
/// can preserve untouched legacy/unrecognized fee entries without resurrecting explicitly removed fees.
/// </summary>
[Flags]
public enum RentalFeeFieldMask
{
    None = 0,
    Electricity = 1 << 0,
    Water = 1 << 1,
    Garbage = 1 << 2,
    Internet = 1 << 3,
    Parking = 1 << 4,
    OtherFees = 1 << 5,
    AllUtilityFees = Electricity | Water | Garbage | Internet | Parking,
    All = AllUtilityFees | OtherFees
}

internal static class FeeValidationHelper
{
    public const decimal MaxFeeAmountVnd = 100_000_000m;

    public static decimal? ValidateAmount(decimal? amount, FeeBillingType billingType, string fieldName)
    {
        if (!Enum.IsDefined(billingType))
        {
            throw new ListingDomainException(fieldName, $"BillingType '{billingType}' is invalid.");
        }

        if (amount.HasValue)
        {
            if (amount.Value < 0m)
            {
                throw new ListingDomainException(fieldName, $"{fieldName} amount cannot be negative.");
            }

            if (amount.Value > MaxFeeAmountVnd)
            {
                throw new ListingDomainException(fieldName, $"{fieldName} amount cannot exceed {MaxFeeAmountVnd:N0} VND.");
            }

            if (decimal.Truncate(amount.Value) != amount.Value)
            {
                throw new ListingDomainException(fieldName, $"{fieldName} amount must be a whole VND amount.");
            }
        }

        if (billingType is FeeBillingType.Free or FeeBillingType.IncludedInRent)
        {
            if (amount is > 0m)
            {
                throw new ListingDomainException(fieldName, $"{fieldName} cannot have a positive amount when BillingType is {billingType}.");
            }

            return amount;
        }

        if (!amount.HasValue)
        {
            throw new ListingDomainException(fieldName, $"{fieldName} amount is required when BillingType is {billingType}.");
        }

        return amount.Value;
    }
}

/// <summary>
/// Value object representing a structured utility fee with its billing unit or inclusion mode.
/// </summary>
public sealed record UtilityFee
{
    private static readonly IReadOnlyDictionary<UtilityFeeKind, HashSet<FeeBillingType>> AllowedBillingTypes =
        new Dictionary<UtilityFeeKind, HashSet<FeeBillingType>>
        {
            [UtilityFeeKind.Electricity] =
            [
                FeeBillingType.PerKwh, FeeBillingType.PerMonth, FeeBillingType.Free, FeeBillingType.IncludedInRent
            ],
            [UtilityFeeKind.Water] =
            [
                FeeBillingType.PerCubicMeter, FeeBillingType.PerPersonPerMonth, FeeBillingType.PerRoomPerMonth,
                FeeBillingType.Free, FeeBillingType.IncludedInRent
            ],
            [UtilityFeeKind.Garbage] =
            [
                FeeBillingType.PerPersonPerMonth, FeeBillingType.PerRoomPerMonth, FeeBillingType.Free, FeeBillingType.IncludedInRent
            ],
            [UtilityFeeKind.Internet] =
            [
                FeeBillingType.PerPersonPerMonth, FeeBillingType.PerRoomPerMonth, FeeBillingType.Free, FeeBillingType.IncludedInRent
            ],
            [UtilityFeeKind.Parking] =
            [
                FeeBillingType.PerVehiclePerMonth, FeeBillingType.Free, FeeBillingType.IncludedInRent
            ]
        };

    public decimal? Amount { get; }
    public FeeBillingType BillingType { get; }

    private UtilityFee(decimal? amount, FeeBillingType billingType)
    {
        Amount = amount;
        BillingType = billingType;
    }

    public static UtilityFee Create(UtilityFeeKind kind, decimal? amount, FeeBillingType billingType, string fieldName)
    {
        if (!Enum.IsDefined(kind) || !AllowedBillingTypes.TryGetValue(kind, out var allowed))
        {
            throw new ListingDomainException(fieldName, $"Utility fee kind '{kind}' is invalid.");
        }

        if (!Enum.IsDefined(billingType) || !allowed.Contains(billingType))
        {
            throw new ListingDomainException(fieldName, $"BillingType '{billingType}' is not allowed for {kind}.");
        }

        var validatedAmount = FeeValidationHelper.ValidateAmount(amount, billingType, fieldName);
        return new UtilityFee(validatedAmount, billingType);
    }

    /// <summary>
    /// Rehydrates a previously persisted utility fee without re-applying stricter write-time rules
    /// (for example, legacy fractional VND amounts stored prior to whole-VND enforcement).
    /// </summary>
    public static UtilityFee Rehydrate(decimal? amount, FeeBillingType billingType) =>
        new(amount, billingType);

    public static bool IsAllowedBillingType(UtilityFeeKind kind, FeeBillingType billingType) =>
        AllowedBillingTypes.TryGetValue(kind, out var allowed) && allowed.Contains(billingType);
}

/// <summary>
/// Value object representing a custom additional rental fee.
/// </summary>
public sealed record AdditionalFee
{
    public const int MaxNameLength = 100;

    public string Name { get; }
    public decimal? Amount { get; }
    public FeeBillingType BillingType { get; }

    private AdditionalFee(string name, decimal? amount, FeeBillingType billingType)
    {
        Name = name;
        Amount = amount;
        BillingType = billingType;
    }

    public static AdditionalFee Create(string? name, decimal? amount, FeeBillingType billingType, string fieldName = "otherFees")
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ListingDomainException(fieldName, "Additional fee name is required.");
        }

        var trimmedName = name.Trim();
        if (trimmedName.Length > MaxNameLength)
        {
            throw new ListingDomainException(fieldName, $"Additional fee name must not exceed {MaxNameLength} characters.");
        }

        var validatedAmount = FeeValidationHelper.ValidateAmount(amount, billingType, fieldName);
        return new AdditionalFee(trimmedName, validatedAmount, billingType);
    }

    /// <summary>
    /// Rehydrates a previously persisted additional fee without mutating stored legacy values.
    /// </summary>
    public static AdditionalFee Rehydrate(string name, decimal? amount, FeeBillingType billingType) =>
        new((name ?? string.Empty).Trim(), amount, billingType);
}

/// <summary>
/// Value object grouping optional utility fees and custom additional fees for a room listing.
/// </summary>
public sealed record RentalFees
{
    public const int MaxOtherFeesCount = 15;

    public UtilityFee? ElectricityFee { get; }
    public UtilityFee? WaterFee { get; }
    public UtilityFee? GarbageFee { get; }
    public UtilityFee? InternetFee { get; }
    public UtilityFee? ParkingFee { get; }
    public IReadOnlyList<AdditionalFee> OtherFees { get; }

    private RentalFees(
        UtilityFee? electricityFee,
        UtilityFee? waterFee,
        UtilityFee? garbageFee,
        UtilityFee? internetFee,
        UtilityFee? parkingFee,
        IReadOnlyList<AdditionalFee> otherFees)
    {
        ElectricityFee = electricityFee;
        WaterFee = waterFee;
        GarbageFee = garbageFee;
        InternetFee = internetFee;
        ParkingFee = parkingFee;
        OtherFees = otherFees;
    }

    public static RentalFees Create(
        UtilityFee? electricityFee = null,
        UtilityFee? waterFee = null,
        UtilityFee? garbageFee = null,
        UtilityFee? internetFee = null,
        UtilityFee? parkingFee = null,
        IEnumerable<AdditionalFee>? otherFees = null)
    {
        var materializedOtherFees = new List<AdditionalFee>();
        if (otherFees is not null)
        {
            foreach (var item in otherFees)
            {
                if (item is null)
                {
                    throw new ListingDomainException("otherFees", "Other fees cannot contain null entries.");
                }

                materializedOtherFees.Add(item);
                if (materializedOtherFees.Count > MaxOtherFeesCount)
                {
                    throw new ListingDomainException("otherFees", $"A maximum of {MaxOtherFeesCount} additional fees is allowed.");
                }
            }
        }

        return new RentalFees(
            electricityFee,
            waterFee,
            garbageFee,
            internetFee,
            parkingFee,
            materializedOtherFees.AsReadOnly());
    }

    /// <summary>
    /// Rehydrates previously persisted rental fees without dropping or altering stored legacy entries.
    /// </summary>
    public static RentalFees Rehydrate(
        UtilityFee? electricityFee = null,
        UtilityFee? waterFee = null,
        UtilityFee? garbageFee = null,
        UtilityFee? internetFee = null,
        UtilityFee? parkingFee = null,
        IEnumerable<AdditionalFee>? otherFees = null)
    {
        var materializedOtherFees = otherFees?.Where(f => f is not null).ToList() ?? [];
        return new RentalFees(
            electricityFee,
            waterFee,
            garbageFee,
            internetFee,
            parkingFee,
            materializedOtherFees.AsReadOnly());
    }

    public bool IsEmpty =>
        ElectricityFee is null &&
        WaterFee is null &&
        GarbageFee is null &&
        InternetFee is null &&
        ParkingFee is null &&
        OtherFees.Count == 0;
}
