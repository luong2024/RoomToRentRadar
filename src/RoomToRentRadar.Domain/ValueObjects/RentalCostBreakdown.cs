using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.ValueObjects;

/// <summary>
/// Immutable value object holding normalized rental cost inputs and separated monthly vs. upfront totals (US17).
/// </summary>
public sealed record RentalCostBreakdown
{
    /// <summary>
    /// Maximum allowed value per cost field in VND (1 billion VND).
    /// Keeps individual fields and summed totals well within IEEE 754 binary64 exact integer precision for Cosmos DB JSON.
    /// </summary>
    public const decimal MaxCostAmountVnd = 1_000_000_000m;

    public decimal MonthlyRent { get; }
    public decimal ElectricityCost { get; }
    public decimal WaterCost { get; }
    public decimal InternetCost { get; }
    public decimal ServiceFee { get; }
    public decimal OtherMonthlyFee { get; }
    public decimal SecurityDeposit { get; }
    public decimal MovingFee { get; }
    public decimal OtherUpfrontFee { get; }
    public decimal TotalMonthlyCost { get; }
    public decimal TotalUpfrontCost { get; }

    private RentalCostBreakdown(
        decimal monthlyRent,
        decimal electricityCost,
        decimal waterCost,
        decimal internetCost,
        decimal serviceFee,
        decimal otherMonthlyFee,
        decimal securityDeposit,
        decimal movingFee,
        decimal otherUpfrontFee,
        decimal totalMonthlyCost,
        decimal totalUpfrontCost)
    {
        MonthlyRent = monthlyRent;
        ElectricityCost = electricityCost;
        WaterCost = waterCost;
        InternetCost = internetCost;
        ServiceFee = serviceFee;
        OtherMonthlyFee = otherMonthlyFee;
        SecurityDeposit = securityDeposit;
        MovingFee = movingFee;
        OtherUpfrontFee = otherUpfrontFee;
        TotalMonthlyCost = totalMonthlyCost;
        TotalUpfrontCost = totalUpfrontCost;
    }

    public static RentalCostBreakdown Calculate(
        decimal? monthlyRent,
        decimal? electricityCost = null,
        decimal? waterCost = null,
        decimal? internetCost = null,
        decimal? serviceFee = null,
        decimal? otherMonthlyFee = null,
        decimal? securityDeposit = null,
        decimal? movingFee = null,
        decimal? otherUpfrontFee = null)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var breakdown = ValidateAndBuild(
            monthlyRent,
            electricityCost,
            waterCost,
            internetCost,
            serviceFee,
            otherMonthlyFee,
            securityDeposit,
            movingFee,
            otherUpfrontFee,
            errors);

        if (errors.Count > 0)
        {
            throw new RentalCostValidationException(errors);
        }

        return breakdown!;
    }

    internal static RentalCostBreakdown? ValidateAndBuild(
        decimal? monthlyRent,
        decimal? electricityCost,
        decimal? waterCost,
        decimal? internetCost,
        decimal? serviceFee,
        decimal? otherMonthlyFee,
        decimal? securityDeposit,
        decimal? movingFee,
        decimal? otherUpfrontFee,
        IDictionary<string, string[]> errors)
    {
        decimal normalizedRent = 0m;
        if (!monthlyRent.HasValue)
        {
            errors["monthlyRent"] = ["monthlyRent is required and must be greater than 0."];
        }
        else if (monthlyRent.Value <= 0m)
        {
            errors["monthlyRent"] = ["monthlyRent must be greater than 0."];
        }
        else if (monthlyRent.Value > MaxCostAmountVnd)
        {
            errors["monthlyRent"] = [$"monthlyRent must not exceed {MaxCostAmountVnd:N0} VND."];
        }
        else if (decimal.Truncate(monthlyRent.Value) != monthlyRent.Value)
        {
            errors["monthlyRent"] = ["monthlyRent must be a whole VND amount."];
        }
        else
        {
            normalizedRent = decimal.Truncate(monthlyRent.Value);
        }

        var normalizedElectricity = NormalizeOptionalCost(electricityCost, "electricityCost", errors);
        var normalizedWater = NormalizeOptionalCost(waterCost, "waterCost", errors);
        var normalizedInternet = NormalizeOptionalCost(internetCost, "internetCost", errors);
        var normalizedService = NormalizeOptionalCost(serviceFee, "serviceFee", errors);
        var normalizedOtherMonthly = NormalizeOptionalCost(otherMonthlyFee, "otherMonthlyFee", errors);

        var normalizedDeposit = NormalizeOptionalCost(securityDeposit, "securityDeposit", errors);
        var normalizedMoving = NormalizeOptionalCost(movingFee, "movingFee", errors);
        var normalizedOtherUpfront = NormalizeOptionalCost(otherUpfrontFee, "otherUpfrontFee", errors);

        if (errors.Count > 0)
        {
            return null;
        }

        var rent = normalizedRent;
        decimal totalMonthlyCost = 0m;
        decimal totalUpfrontCost = 0m;

        try
        {
            checked
            {
                totalMonthlyCost = rent
                    + normalizedElectricity
                    + normalizedWater
                    + normalizedInternet
                    + normalizedService
                    + normalizedOtherMonthly;
            }
        }
        catch (OverflowException)
        {
            errors["monthlyRent"] = ["Total monthly cost exceeds the maximum supported numeric range."];
        }

        try
        {
            checked
            {
                totalUpfrontCost = normalizedDeposit
                    + normalizedMoving
                    + normalizedOtherUpfront;
            }
        }
        catch (OverflowException)
        {
            errors["securityDeposit"] = ["Total upfront cost exceeds the maximum supported numeric range."];
        }

        if (errors.Count > 0)
        {
            return null;
        }

        return new RentalCostBreakdown(
            monthlyRent: rent,
            electricityCost: normalizedElectricity,
            waterCost: normalizedWater,
            internetCost: normalizedInternet,
            serviceFee: normalizedService,
            otherMonthlyFee: normalizedOtherMonthly,
            securityDeposit: normalizedDeposit,
            movingFee: normalizedMoving,
            otherUpfrontFee: normalizedOtherUpfront,
            totalMonthlyCost: totalMonthlyCost,
            totalUpfrontCost: totalUpfrontCost);
    }

    private static decimal NormalizeOptionalCost(
        decimal? value,
        string fieldName,
        IDictionary<string, string[]> errors)
    {
        if (!value.HasValue)
        {
            return 0m;
        }

        if (value.Value < 0m)
        {
            errors[fieldName] = [$"{fieldName} must be greater than or equal to 0."];
            return 0m;
        }

        if (value.Value > MaxCostAmountVnd)
        {
            errors[fieldName] = [$"{fieldName} must not exceed {MaxCostAmountVnd:N0} VND."];
            return 0m;
        }

        if (decimal.Truncate(value.Value) != value.Value)
        {
            errors[fieldName] = [$"{fieldName} must be a whole VND amount."];
            return 0m;
        }

        return decimal.Truncate(value.Value);
    }
}
