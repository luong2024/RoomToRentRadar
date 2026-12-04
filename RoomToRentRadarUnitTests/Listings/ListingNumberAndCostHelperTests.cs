using System.Globalization;
using RoomToRentRadar.Converters;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.Services.Listings.Core;

namespace RoomToRentRadarUnitTests.Listings;

[TestFixture]
public sealed class ListingNumberAndCostHelperTests
{
    private static readonly CultureInfo Vietnamese = CultureFormatting.VietnameseCulture;
    private static readonly CultureInfo English = CultureFormatting.EnglishCulture;

    [TestCase("2.500.000", 2_500_000L)]
    [TestCase("2.500.000 ₫", 2_500_000L)]
    [TestCase("2.500.000\u20AB", 2_500_000L)]
    [TestCase("2500000", 2_500_000L)]
    [TestCase("2 500 000", 2_500_000L)]
    [TestCase("100.000", 100_000L)]
    [TestCase("0", 0L)]
    public void TryParseVnd_VietnameseInput_ReturnsWholeDong(string text, long expected)
    {
        var parsed = ListingNumberAndCostHelper.TryParseVnd(text, Vietnamese, out var value);

        Assert.That(parsed, Is.True);
        Assert.That(value, Is.EqualTo(expected));
    }

    [TestCase("2,500,000", 2_500_000L)]
    [TestCase("2,500,000 ₫", 2_500_000L)]
    [TestCase("2500000", 2_500_000L)]
    public void TryParseVnd_EnglishInput_ReturnsWholeDong(string text, long expected)
    {
        var parsed = ListingNumberAndCostHelper.TryParseVnd(text, English, out var value);

        Assert.That(parsed, Is.True);
        Assert.That(value, Is.EqualTo(expected));
    }

    [Test]
    public void TryParseVnd_EnglishSeparatorsInVietnameseCulture_AreRejected()
    {
        Assert.That(ListingNumberAndCostHelper.TryParseVnd("2,500,000", Vietnamese, out _), Is.False);
    }

    [Test]
    public void TryParseVnd_VietnameseSeparatorsInEnglishCulture_AreRejected()
    {
        Assert.That(ListingNumberAndCostHelper.TryParseVnd("2.500.000", English, out _), Is.False);
    }

    [TestCase("2,5")]
    [TestCase("2.500.000,5")]
    public void TryParseVnd_DecimalFractionInVietnameseCulture_IsRejected(string text)
    {
        Assert.That(ListingNumberAndCostHelper.TryParseVnd(text, Vietnamese, out _), Is.False);
    }

    [TestCase("2.5")]
    [TestCase("2,500,000.5")]
    public void TryParseVnd_DecimalFractionInEnglishCulture_IsRejected(string text)
    {
        Assert.That(ListingNumberAndCostHelper.TryParseVnd(text, English, out _), Is.False);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("abc")]
    [TestCase("12a")]
    [TestCase("-2500000")]
    [TestCase("99999999999999999999")]
    public void TryParseVnd_EmptyOrGarbage_IsRejected(string? text)
    {
        Assert.That(ListingNumberAndCostHelper.TryParseVnd(text, Vietnamese, out _), Is.False);
    }

    [TestCase("25,5", 25.5d)]
    [TestCase("25", 25d)]
    [TestCase("25 m²", 25d)]
    [TestCase("25,5m2", 25.5d)]
    public void TryParseArea_VietnameseInput_ReturnsFiniteArea(string text, double expected)
    {
        var parsed = ListingNumberAndCostHelper.TryParseArea(text, Vietnamese, out var value);

        Assert.That(parsed, Is.True);
        Assert.That(value, Is.EqualTo(expected));
    }

    [Test]
    public void TryParseArea_EnglishDecimal_ReturnsArea()
    {
        Assert.That(ListingNumberAndCostHelper.TryParseArea("25.5", English, out var value), Is.True);
        Assert.That(value, Is.EqualTo(25.5d));
    }

    [Test]
    public void TryParseArea_DotInVietnameseCulture_IsRejected()
    {
        Assert.That(ListingNumberAndCostHelper.TryParseArea("25.5", Vietnamese, out _), Is.False);
    }

    [TestCase("NaN")]
    [TestCase("Infinity")]
    [TestCase("-Infinity")]
    [TestCase("")]
    [TestCase(null)]
    [TestCase("abc")]
    [TestCase("1e2x")]
    public void TryParseArea_NaNInfinityOrGarbage_IsRejected(string? text)
    {
        Assert.That(ListingNumberAndCostHelper.TryParseArea(text, English, out _), Is.False);
    }

    [Test]
    public void FormatMoney_VietnameseCulture_UsesDotGrouping()
    {
        Assert.That(ListingNumberAndCostHelper.FormatMoney(2_500_000, Vietnamese), Is.EqualTo("2.500.000 ₫"));
    }

    [Test]
    public void FormatMoney_EnglishCulture_UsesCommaGrouping()
    {
        Assert.That(ListingNumberAndCostHelper.FormatMoney(2_500_000, English), Is.EqualTo("2,500,000 ₫"));
    }

    [Test]
    public void EstimateMonthlyTotal_WaterPerCubicMeter_UsesFourCubicMeters()
    {
        var total = ListingNumberAndCostHelper.EstimateMonthlyTotal(
            monthlyRentVnd: 2_000_000,
            electricityPriceVndPerKwh: 3_500,
            waterPriceVnd: 25_000,
            waterPriceUnit: WaterPriceUnit.PerCubicMeter,
            internetFeeVnd: 100_000,
            parkingFeeVnd: 50_000);

        Assert.That(total, Is.EqualTo(2_600_000L));
    }

    [Test]
    public void EstimateMonthlyTotal_WaterPerPerson_AddsOneUnit()
    {
        var total = ListingNumberAndCostHelper.EstimateMonthlyTotal(
            2_000_000, 3_500, 30_000, WaterPriceUnit.PerPerson, 100_000, 50_000);

        Assert.That(total, Is.EqualTo(2_530_000L));
    }

    [Test]
    public void EstimateMonthlyTotal_WaterIncluded_AddsNothing()
    {
        var total = ListingNumberAndCostHelper.EstimateMonthlyTotal(
            2_000_000, 3_500, 30_000, WaterPriceUnit.Included, 100_000, 50_000);

        Assert.That(total, Is.EqualTo(2_500_000L));
    }

    [Test]
    public void EstimateMonthlyTotal_NoUtilities_EqualsRent()
    {
        var total = ListingNumberAndCostHelper.EstimateMonthlyTotal(2_000_000, null, null, WaterPriceUnit.Included, null, null);

        Assert.That(total, Is.EqualTo(2_000_000L));
    }

    [Test]
    public void EstimateMonthlyTotal_MatchesDomainCalculator()
    {
        var expected = MonthlyCostCalculator.EstimateMonthlyTotalVnd(
            3_000_000, 4_000, 20_000, WaterPriceUnit.PerCubicMeter, 80_000, 40_000);

        var actual = ListingNumberAndCostHelper.EstimateMonthlyTotal(
            3_000_000, 4_000, 20_000, WaterPriceUnit.PerCubicMeter, 80_000, 40_000);

        Assert.That(actual, Is.EqualTo(expected));
    }

    [Test]
    public void EstimateMonthlyTotal_FromFormWithoutRent_ReturnsNull()
    {
        var form = new ListingEditorFormState { ElectricityPriceVndPerKwh = 3_500 };

        Assert.That(ListingNumberAndCostHelper.EstimateMonthlyTotal(form), Is.Null);
    }

    [Test]
    public void EstimateMonthlyTotal_FromForm_UsesParsedValues()
    {
        var form = new ListingEditorFormState
        {
            MonthlyRentVnd = 2_000_000,
            ElectricityPriceVndPerKwh = 3_500,
            WaterPriceVnd = 25_000,
            WaterPriceUnit = WaterPriceUnit.PerCubicMeter,
            InternetFeeVnd = 100_000,
            ParkingFeeVnd = 50_000
        };

        Assert.That(ListingNumberAndCostHelper.EstimateMonthlyTotal(form), Is.EqualTo(2_600_000L));
    }
}
