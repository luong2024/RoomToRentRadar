using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Domain.Tests;

[TestFixture]
public class RentalCostEstimateTests
{
    private static readonly DateTimeOffset FixedNowUtc = new(2026, 12, 23, 8, 30, 0, TimeSpan.Zero);

    [Test]
    public void Calculate_WithAllCostsProvided_SeparatesMonthlyAndUpfrontTotals()
    {
        var breakdown = RentalCostBreakdown.Calculate(
            monthlyRent: 2_500_000m,
            electricityCost: 250_000m,
            waterCost: 100_000m,
            internetCost: 150_000m,
            serviceFee: 120_000m,
            otherMonthlyFee: 80_000m,
            securityDeposit: 5_000_000m,
            movingFee: 300_000m,
            otherUpfrontFee: 200_000m);

        Assert.Multiple(() =>
        {
            Assert.That(breakdown.MonthlyRent, Is.EqualTo(2_500_000m));
            Assert.That(breakdown.ElectricityCost, Is.EqualTo(250_000m));
            Assert.That(breakdown.WaterCost, Is.EqualTo(100_000m));
            Assert.That(breakdown.InternetCost, Is.EqualTo(150_000m));
            Assert.That(breakdown.ServiceFee, Is.EqualTo(120_000m));
            Assert.That(breakdown.OtherMonthlyFee, Is.EqualTo(80_000m));
            Assert.That(breakdown.SecurityDeposit, Is.EqualTo(5_000_000m));
            Assert.That(breakdown.MovingFee, Is.EqualTo(300_000m));
            Assert.That(breakdown.OtherUpfrontFee, Is.EqualTo(200_000m));
            Assert.That(breakdown.TotalMonthlyCost, Is.EqualTo(3_200_000m));
            Assert.That(breakdown.TotalUpfrontCost, Is.EqualTo(5_500_000m));
        });
    }

    [Test]
    public void Calculate_WithOnlyMonthlyRent_DefaultsAllOptionalCostsToZero()
    {
        var breakdown = RentalCostBreakdown.Calculate(monthlyRent: 1_800_000m);

        Assert.Multiple(() =>
        {
            Assert.That(breakdown.MonthlyRent, Is.EqualTo(1_800_000m));
            Assert.That(breakdown.ElectricityCost, Is.EqualTo(0m));
            Assert.That(breakdown.WaterCost, Is.EqualTo(0m));
            Assert.That(breakdown.InternetCost, Is.EqualTo(0m));
            Assert.That(breakdown.ServiceFee, Is.EqualTo(0m));
            Assert.That(breakdown.OtherMonthlyFee, Is.EqualTo(0m));
            Assert.That(breakdown.SecurityDeposit, Is.EqualTo(0m));
            Assert.That(breakdown.MovingFee, Is.EqualTo(0m));
            Assert.That(breakdown.OtherUpfrontFee, Is.EqualTo(0m));
            Assert.That(breakdown.TotalMonthlyCost, Is.EqualTo(1_800_000m));
            Assert.That(breakdown.TotalUpfrontCost, Is.EqualTo(0m));
        });
    }

    [Test]
    public void Calculate_WithExplicitZeroOptionalCosts_Succeeds()
    {
        var breakdown = RentalCostBreakdown.Calculate(
            monthlyRent: 2_000_000m,
            electricityCost: 0m,
            waterCost: 0m,
            internetCost: 0m,
            serviceFee: 0m,
            otherMonthlyFee: 0m,
            securityDeposit: 0m,
            movingFee: 0m,
            otherUpfrontFee: 0m);

        Assert.Multiple(() =>
        {
            Assert.That(breakdown.TotalMonthlyCost, Is.EqualTo(2_000_000m));
            Assert.That(breakdown.TotalUpfrontCost, Is.EqualTo(0m));
        });
    }

    [TestCase(null)]
    [TestCase(0)]
    [TestCase(-1)]
    public void Calculate_WithMissingZeroOrNegativeMonthlyRent_ThrowsWithMonthlyRentFieldError(int? rawRent)
    {
        decimal? monthlyRent = rawRent.HasValue ? rawRent.Value : null;

        var ex = Assert.Throws<RentalCostValidationException>(() =>
            RentalCostBreakdown.Calculate(monthlyRent: monthlyRent));

        Assert.That(ex!.Errors.ContainsKey("monthlyRent"), Is.True);
        Assert.That(ex.Errors["monthlyRent"], Is.Not.Empty);
    }

    [TestCase("electricityCost")]
    [TestCase("waterCost")]
    [TestCase("internetCost")]
    [TestCase("serviceFee")]
    [TestCase("otherMonthlyFee")]
    [TestCase("securityDeposit")]
    [TestCase("movingFee")]
    [TestCase("otherUpfrontFee")]
    public void Calculate_WithNegativeOptionalField_ThrowsWithExactFieldNameError(string fieldName)
    {
        var ex = Assert.Throws<RentalCostValidationException>(() => RentalCostBreakdown.Calculate(
            monthlyRent: 2_000_000m,
            electricityCost: fieldName == "electricityCost" ? -1m : null,
            waterCost: fieldName == "waterCost" ? -1m : null,
            internetCost: fieldName == "internetCost" ? -1m : null,
            serviceFee: fieldName == "serviceFee" ? -1m : null,
            otherMonthlyFee: fieldName == "otherMonthlyFee" ? -1m : null,
            securityDeposit: fieldName == "securityDeposit" ? -1m : null,
            movingFee: fieldName == "movingFee" ? -1m : null,
            otherUpfrontFee: fieldName == "otherUpfrontFee" ? -1m : null));

        Assert.That(ex!.Errors.ContainsKey(fieldName), Is.True);
        Assert.That(ex.Errors[fieldName], Is.Not.Empty);
    }

    [Test]
    public void Calculate_WithMultipleInvalidFields_AggregatesAllFieldErrors()
    {
        var ex = Assert.Throws<RentalCostValidationException>(() => RentalCostBreakdown.Calculate(
            monthlyRent: 0m,
            electricityCost: -50m,
            securityDeposit: -100m));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.Errors.ContainsKey("monthlyRent"), Is.True);
            Assert.That(ex.Errors.ContainsKey("electricityCost"), Is.True);
            Assert.That(ex.Errors.ContainsKey("securityDeposit"), Is.True);
        });
    }

    [Test]
    public void Calculate_WhenTotalsOverflowDecimal_ThrowsValidationException()
    {
        var ex = Assert.Throws<RentalCostValidationException>(() => RentalCostBreakdown.Calculate(
            monthlyRent: decimal.MaxValue,
            electricityCost: 1m,
            securityDeposit: decimal.MaxValue,
            movingFee: 1m));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.Errors.ContainsKey("monthlyRent"), Is.True);
            Assert.That(ex.Errors.ContainsKey("securityDeposit"), Is.True);
        });
    }

    [Test]
    public void Calculate_AtMaxCostAmountVnd_SucceedsWithinIeee754SafePrecision()
    {
        var max = RentalCostBreakdown.MaxCostAmountVnd;
        var breakdown = RentalCostBreakdown.Calculate(
            monthlyRent: max,
            electricityCost: max,
            waterCost: max,
            internetCost: max,
            serviceFee: max,
            otherMonthlyFee: max,
            securityDeposit: max,
            movingFee: max,
            otherUpfrontFee: max);

        Assert.Multiple(() =>
        {
            Assert.That(breakdown.TotalMonthlyCost, Is.EqualTo(max * 6m));
            Assert.That(breakdown.TotalUpfrontCost, Is.EqualTo(max * 3m));
            Assert.That(breakdown.TotalMonthlyCost, Is.LessThanOrEqualTo(9_007_199_254_740_991m));
            Assert.That(breakdown.TotalUpfrontCost, Is.LessThanOrEqualTo(9_007_199_254_740_991m));
        });
    }

    [Test]
    public void Calculate_AboveMaxCostAmountVndOrUnsafeIeee754Integer_ThrowsWithExactFieldErrors()
    {
        var justAboveMax = RentalCostBreakdown.MaxCostAmountVnd + 1m;
        var ex = Assert.Throws<RentalCostValidationException>(() => RentalCostBreakdown.Calculate(
            monthlyRent: justAboveMax,
            electricityCost: 9_007_199_254_740_993m,
            securityDeposit: justAboveMax));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.Errors.ContainsKey("monthlyRent"), Is.True);
            Assert.That(ex.Errors.ContainsKey("electricityCost"), Is.True);
            Assert.That(ex.Errors.ContainsKey("securityDeposit"), Is.True);
        });
    }

    [Test]
    public void Calculate_WithFractionalVndAmount_ThrowsWithExactFieldErrors()
    {
        var ex = Assert.Throws<RentalCostValidationException>(() => RentalCostBreakdown.Calculate(
            monthlyRent: 2_500_000.5m,
            waterCost: 100_000.25m,
            movingFee: 50_000.001m));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.Errors.ContainsKey("monthlyRent"), Is.True);
            Assert.That(ex.Errors.ContainsKey("waterCost"), Is.True);
            Assert.That(ex.Errors.ContainsKey("movingFee"), Is.True);
        });
    }

    [Test]
    public void Calculate_WithWholeVndTrailingZeroDecimals_SucceedsAndNormalizes()
    {
        var breakdown = RentalCostBreakdown.Calculate(
            monthlyRent: 2_500_000.00m,
            electricityCost: 200_000.0m,
            securityDeposit: 5_000_000.00m);

        Assert.Multiple(() =>
        {
            Assert.That(breakdown.MonthlyRent, Is.EqualTo(2_500_000m));
            Assert.That(breakdown.ElectricityCost, Is.EqualTo(200_000m));
            Assert.That(breakdown.SecurityDeposit, Is.EqualTo(5_000_000m));
            Assert.That(breakdown.TotalMonthlyCost, Is.EqualTo(2_700_000m));
            Assert.That(breakdown.TotalUpfrontCost, Is.EqualTo(5_000_000m));
        });
    }

    [Test]
    public void Create_WithMetadataAndWhitespace_TrimsAndNormalizesFields()
    {
        var tenantId = Guid.NewGuid();
        var estimate = RentalCostEstimate.Create(
            tenantId: tenantId,
            monthlyRent: 3_000_000m,
            securityDeposit: 3_000_000m,
            title: "  Phòng gần ĐH CNTT  ",
            roomId: "  room-101  ",
            nowUtc: FixedNowUtc);

        Assert.Multiple(() =>
        {
            Assert.That(estimate.Id, Is.Not.EqualTo(Guid.Empty));
            Assert.That(estimate.TenantId, Is.EqualTo(tenantId));
            Assert.That(estimate.Title, Is.EqualTo("Phòng gần ĐH CNTT"));
            Assert.That(estimate.RoomId, Is.EqualTo("room-101"));
            Assert.That(estimate.TotalMonthlyCost, Is.EqualTo(3_000_000m));
            Assert.That(estimate.TotalUpfrontCost, Is.EqualTo(3_000_000m));
            Assert.That(estimate.CreatedAt, Is.EqualTo(FixedNowUtc));
            Assert.That(estimate.UpdatedAt, Is.EqualTo(FixedNowUtc));
        });
    }

    [Test]
    public void Create_WithExcessiveTitleOrRoomIdLength_ThrowsWithExactFieldErrors()
    {
        var ex = Assert.Throws<RentalCostValidationException>(() => RentalCostEstimate.Create(
            tenantId: Guid.NewGuid(),
            monthlyRent: 2_000_000m,
            title: new string('a', RentalCostEstimate.MaxTitleLength + 1),
            roomId: new string('b', RentalCostEstimate.MaxRoomIdLength + 1)));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.Errors.ContainsKey("title"), Is.True);
            Assert.That(ex.Errors.ContainsKey("roomId"), Is.True);
        });
    }

    [Test]
    public void Create_WithEmptyTenantId_ThrowsValidationException()
    {
        var ex = Assert.Throws<RentalCostValidationException>(() =>
            RentalCostEstimate.Create(tenantId: Guid.Empty, monthlyRent: 2_000_000m));

        Assert.That(ex!.Errors.ContainsKey("tenantId"), Is.True);
    }

    [Test]
    public void Rehydrate_PreservesExactInputsTotalsAndTimestamps()
    {
        var id = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var createdAt = FixedNowUtc;
        var updatedAt = FixedNowUtc.AddMinutes(5);

        var estimate = RentalCostEstimate.Rehydrate(
            id: id,
            tenantId: tenantId,
            title: "Saved Room",
            roomId: "room-42",
            monthlyRent: 2_200_000m,
            electricityCost: 150_000m,
            waterCost: 80_000m,
            internetCost: 100_000m,
            serviceFee: 50_000m,
            otherMonthlyFee: 20_000m,
            securityDeposit: 2_200_000m,
            movingFee: 150_000m,
            otherUpfrontFee: 50_000m,
            createdAt: createdAt,
            updatedAt: updatedAt,
            concurrencyToken: "etag-1");

        Assert.Multiple(() =>
        {
            Assert.That(estimate.Id, Is.EqualTo(id));
            Assert.That(estimate.TenantId, Is.EqualTo(tenantId));
            Assert.That(estimate.Title, Is.EqualTo("Saved Room"));
            Assert.That(estimate.RoomId, Is.EqualTo("room-42"));
            Assert.That(estimate.TotalMonthlyCost, Is.EqualTo(2_600_000m));
            Assert.That(estimate.TotalUpfrontCost, Is.EqualTo(2_400_000m));
            Assert.That(estimate.CreatedAt, Is.EqualTo(createdAt));
            Assert.That(estimate.UpdatedAt, Is.EqualTo(updatedAt));
            Assert.That(estimate.ConcurrencyToken, Is.EqualTo("etag-1"));
        });
    }
}
