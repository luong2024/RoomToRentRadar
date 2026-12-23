using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Domain.Entities;

/// <summary>
/// Aggregate root representing a tenant's saved rental cost estimate (US17 / T17.1).
/// </summary>
public sealed class RentalCostEstimate
{
    public const int MaxTitleLength = 200;
    public const int MaxRoomIdLength = 128;
    public const int MaxEstimatesPerTenant = 50;

    public Guid Id { get; }
    public Guid TenantId { get; }
    public string? Title { get; }
    public string? RoomId { get; }
    public RentalCostBreakdown Breakdown { get; }
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset UpdatedAt { get; }
    public string? ConcurrencyToken { get; }

    public decimal MonthlyRent => Breakdown.MonthlyRent;
    public decimal ElectricityCost => Breakdown.ElectricityCost;
    public decimal WaterCost => Breakdown.WaterCost;
    public decimal InternetCost => Breakdown.InternetCost;
    public decimal ServiceFee => Breakdown.ServiceFee;
    public decimal OtherMonthlyFee => Breakdown.OtherMonthlyFee;
    public decimal SecurityDeposit => Breakdown.SecurityDeposit;
    public decimal MovingFee => Breakdown.MovingFee;
    public decimal OtherUpfrontFee => Breakdown.OtherUpfrontFee;
    public decimal TotalMonthlyCost => Breakdown.TotalMonthlyCost;
    public decimal TotalUpfrontCost => Breakdown.TotalUpfrontCost;

    private RentalCostEstimate(
        Guid id,
        Guid tenantId,
        string? title,
        string? roomId,
        RentalCostBreakdown breakdown,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt,
        string? concurrencyToken)
    {
        Id = id;
        TenantId = tenantId;
        Title = title;
        RoomId = roomId;
        Breakdown = breakdown;
        CreatedAt = createdAt;
        UpdatedAt = updatedAt;
        ConcurrencyToken = concurrencyToken;
    }

    public static RentalCostEstimate Create(
        Guid tenantId,
        decimal? monthlyRent,
        decimal? electricityCost = null,
        decimal? waterCost = null,
        decimal? internetCost = null,
        decimal? serviceFee = null,
        decimal? otherMonthlyFee = null,
        decimal? securityDeposit = null,
        decimal? movingFee = null,
        decimal? otherUpfrontFee = null,
        string? title = null,
        string? roomId = null,
        DateTimeOffset? nowUtc = null)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        if (tenantId == Guid.Empty)
        {
            errors["tenantId"] = ["TenantId is required."];
        }

        var normalizedTitle = NormalizeOptionalMetadata(title, "title", MaxTitleLength, errors);
        var normalizedRoomId = NormalizeOptionalMetadata(roomId, "roomId", MaxRoomIdLength, errors);

        var breakdown = RentalCostBreakdown.ValidateAndBuild(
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

        if (errors.Count > 0 || breakdown is null)
        {
            throw new RentalCostValidationException(errors);
        }

        var timestamp = (nowUtc ?? DateTimeOffset.UtcNow).ToUniversalTime();

        return new RentalCostEstimate(
            id: Guid.NewGuid(),
            tenantId: tenantId,
            title: normalizedTitle,
            roomId: normalizedRoomId,
            breakdown: breakdown,
            createdAt: timestamp,
            updatedAt: timestamp,
            concurrencyToken: null);
    }

    public static RentalCostEstimate Rehydrate(
        Guid id,
        Guid tenantId,
        string? title,
        string? roomId,
        decimal monthlyRent,
        decimal electricityCost,
        decimal waterCost,
        decimal internetCost,
        decimal serviceFee,
        decimal otherMonthlyFee,
        decimal securityDeposit,
        decimal movingFee,
        decimal otherUpfrontFee,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt,
        string? concurrencyToken = null)
    {
        if (id == Guid.Empty)
        {
            throw new RentalCostValidationException("id", "Estimate Id cannot be empty.");
        }

        if (tenantId == Guid.Empty)
        {
            throw new RentalCostValidationException("tenantId", "TenantId cannot be empty.");
        }

        var breakdown = RentalCostBreakdown.Calculate(
            monthlyRent,
            electricityCost,
            waterCost,
            internetCost,
            serviceFee,
            otherMonthlyFee,
            securityDeposit,
            movingFee,
            otherUpfrontFee);

        var normalizedTitle = string.IsNullOrWhiteSpace(title) ? null : title.Trim();
        var normalizedRoomId = string.IsNullOrWhiteSpace(roomId) ? null : roomId.Trim();

        return new RentalCostEstimate(
            id: id,
            tenantId: tenantId,
            title: normalizedTitle,
            roomId: normalizedRoomId,
            breakdown: breakdown,
            createdAt: createdAt.ToUniversalTime(),
            updatedAt: updatedAt.ToUniversalTime(),
            concurrencyToken: concurrencyToken);
    }

    private static string? NormalizeOptionalMetadata(
        string? value,
        string fieldName,
        int maxLength,
        IDictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            errors[fieldName] = [$"{fieldName} must not exceed {maxLength} characters."];
            return null;
        }

        return trimmed;
    }
}
