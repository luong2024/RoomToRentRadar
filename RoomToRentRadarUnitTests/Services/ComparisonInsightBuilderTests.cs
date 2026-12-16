using System.Globalization;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Compare.Core;

namespace RoomToRentRadarUnitTests.Services;

/// <summary>
/// US10 / T10.4 tests for <see cref="ComparisonInsightBuilder"/>: deterministic real-value
/// advantages grouped per available room (cost, cost/m², move-in, distance, area, unique amenities
/// such as washing machine / AC, verified safety, and incomplete-utility caution).
/// </summary>
[TestFixture]
public class ComparisonInsightBuilderTests
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    [SetUp]
    public void SetUp() => LocalizedStrings.Instance.SetCulture(En);

    [TearDown]
    public void TearDown() => LocalizedStrings.Instance.SetCulture(En);

    private static CompareRoomDto MakeRoom(
        string id,
        string title,
        long rent,
        long deposit,
        double area,
        double distanceKm,
        int safetyScore,
        bool isSafetyVerified,
        IReadOnlyList<Amenity> amenities,
        ListingStatus status = ListingStatus.Available,
        long? electricity = 3_500,
        long? water = 50_000,
        WaterPriceUnit waterUnit = WaterPriceUnit.PerPerson,
        long? internet = 100_000,
        long? parking = 0,
        string? otherFeesNote = null)
    {
        var metrics = RoomValueMetricsCalculator.Calculate(
            rent, deposit, area, electricity, water, waterUnit, internet, parking, otherFeesNote);
        var bd = metrics.MonthlyCostBreakdown;
        var dtoMetrics = new CompareRoomValueMetricsDto(
            metrics.RentPerM2Vnd,
            metrics.EstimatedMonthlyCostPerM2Vnd,
            metrics.EstimatedMoveInCostVnd,
            new MonthlyCostBreakdownDto(
                bd.MonthlyRentVnd,
                bd.ElectricityPriceVndPerKwh,
                bd.AssumedElectricityKwh,
                bd.EstimatedElectricityVnd,
                bd.WaterPriceVnd,
                bd.WaterPriceUnit,
                bd.AssumedWaterCubicMeters,
                bd.EstimatedWaterVnd,
                bd.InternetFeeVnd,
                bd.ParkingFeeVnd,
                bd.OtherFeesNote,
                bd.HasOtherFeesNote,
                bd.IsUtilityPricingComplete,
                bd.EstimatedMonthlyTotalVnd));

        return new CompareRoomDto(
            Id: id,
            Title: title,
            CoverThumbUrl: null,
            Status: status,
            MonthlyRentVnd: rent,
            DepositVnd: deposit,
            AreaM2: area,
            RoomType: RoomType.BoardingRoom,
            DistanceKm: distanceKm,
            Amenities: amenities,
            SafetyScore: safetyScore,
            IsSafetyVerified: isSafetyVerified,
            EstimatedMonthlyTotalVnd: bd.EstimatedMonthlyTotalVnd,
            ValueMetrics: dtoMetrics);
    }

    [Test]
    public void Build_TwoAvailableRoomsWithDistinctTradeoffs_ProducesPerRoomFactualAdvantagesInEnglishAndVietnamese()
    {
        // Room A: cheaper monthly & per-m², lower move-in, has WashingMachine + Balcony.
        // Room B: closer to ICTU by 0.7 km, larger by 9 m², higher verified safety, has AirConditioner + Fridge.
        var rooms = new[]
        {
            MakeRoom("a", "Green Boarding", rent: 1_800_000, deposit: 1_800_000, area: 18, distanceKm: 1.5,
                safetyScore: 2, isSafetyVerified: true,
                amenities: [Amenity.Wifi, Amenity.WashingMachine, Amenity.Balcony]),
            MakeRoom("b", "Sunny Studio", rent: 2_500_000, deposit: 2_500_000, area: 27, distanceKm: 0.8,
                safetyScore: 5, isSafetyVerified: true,
                amenities: [Amenity.Wifi, Amenity.AirConditioner, Amenity.Fridge])
        };

        var summaryEn = ComparisonInsightBuilder.Build(rooms, "ICTU", En);
        var summaryVi = ComparisonInsightBuilder.Build(rooms, "ICTU", Vi);

        Assert.Multiple(() =>
        {
            Assert.That(summaryEn.HasInsights, Is.True);
            Assert.That(summaryEn.HasCaution, Is.False);
            Assert.That(summaryEn.RoomInsights, Has.Count.EqualTo(2));

            var insightAEn = summaryEn.RoomInsights.Single(i => i.RoomId == "a");
            var insightBEn = summaryEn.RoomInsights.Single(i => i.RoomId == "b");

            Assert.That(string.Join(" | ", insightAEn.Highlights), Does.Contain("700k"));
            Assert.That(string.Join(" | ", insightAEn.Highlights), Does.Contain("Washing machine"));
            Assert.That(string.Join(" | ", insightAEn.Highlights), Does.Contain("Balcony"));
            Assert.That(string.Join(" | ", insightAEn.Highlights), Does.Not.Contain("Wi-Fi"));

            Assert.That(string.Join(" | ", insightBEn.Highlights), Does.Contain("0.7 km").And.Contain("ICTU"));
            Assert.That(string.Join(" | ", insightBEn.Highlights), Does.Contain("9 m²"));
            Assert.That(string.Join(" | ", insightBEn.Highlights), Does.Contain("Air conditioner").And.Contain("Fridge"));
            Assert.That(string.Join(" | ", insightBEn.Highlights), Does.Contain("5/5"));

            // Vietnamese localization & comma decimals
            var insightAVi = summaryVi.RoomInsights.Single(i => i.RoomId == "a");
            var insightBVi = summaryVi.RoomInsights.Single(i => i.RoomId == "b");
            Assert.That(string.Join(" | ", insightAVi.Highlights), Does.Contain("Máy giặt"));
            Assert.That(string.Join(" | ", insightBVi.Highlights), Does.Contain("0,7 km").And.Contain("ICTU"));
            Assert.That(string.Join(" | ", insightBVi.Highlights), Does.Contain("Điều hòa"));
        });
    }

    [Test]
    public void Build_RoomWithManyUniqueAmenities_CapsDisplayedNamesAtThreeWithPlusCount()
    {
        var rooms = new[]
        {
            MakeRoom("a", "Basic Room", rent: 1_800_000, deposit: 1_800_000, area: 20, distanceKm: 1.0,
                safetyScore: 3, isSafetyVerified: true, amenities: [Amenity.Wifi]),
            MakeRoom("b", "Full Room", rent: 2_600_000, deposit: 2_600_000, area: 20, distanceKm: 1.0,
                safetyScore: 3, isSafetyVerified: true,
                amenities:
                [
                    Amenity.Wifi, Amenity.WashingMachine, Amenity.AirConditioner,
                    Amenity.PrivateBathroom, Amenity.Fridge, Amenity.Kitchen
                ])
        };

        var summary = ComparisonInsightBuilder.Build(rooms, "ICTU", En);
        var fullRoom = summary.RoomInsights.Single(i => i.RoomId == "b");
        var amenityLine = fullRoom.Highlights.Single(h => h.Contains("Washing machine", StringComparison.Ordinal));

        Assert.Multiple(() =>
        {
            Assert.That(amenityLine, Does.Contain("Washing machine"));
            Assert.That(amenityLine, Does.Contain("Air conditioner"));
            Assert.That(amenityLine, Does.Contain("Private bathroom"));
            Assert.That(amenityLine, Does.Contain("+2"));
            Assert.That(amenityLine, Does.Not.Contain("Kitchen"));
        });
    }

    [Test]
    public void Build_ThreeAvailableRooms_IdentifiesExclusiveAmenitiesAndUpToMargins()
    {
        var rooms = new[]
        {
            MakeRoom("a", "Cheap Room", rent: 1_800_000, deposit: 1_800_000, area: 16, distanceKm: 2.5,
                safetyScore: 2, isSafetyVerified: true, amenities: [Amenity.Wifi]),
            MakeRoom("b", "Near Room", rent: 2_400_000, deposit: 2_400_000, area: 24, distanceKm: 0.5,
                safetyScore: 4, isSafetyVerified: true, amenities: [Amenity.Wifi, Amenity.AirConditioner]),
            MakeRoom("c", "Big Room", rent: 3_200_000, deposit: 3_200_000, area: 36, distanceKm: 1.4,
                safetyScore: 5, isSafetyVerified: true,
                amenities: [Amenity.Wifi, Amenity.AirConditioner, Amenity.WashingMachine, Amenity.Elevator])
        };

        var summary = ComparisonInsightBuilder.Build(rooms, "ICTU", En);

        Assert.Multiple(() =>
        {
            Assert.That(summary.RoomInsights, Has.Count.EqualTo(3));
            var cheap = summary.RoomInsights.Single(i => i.RoomId == "a");
            var near = summary.RoomInsights.Single(i => i.RoomId == "b");
            var big = summary.RoomInsights.Single(i => i.RoomId == "c");

            Assert.That(string.Join(" | ", cheap.Highlights), Does.Contain("1.4M"));
            Assert.That(string.Join(" | ", near.Highlights), Does.Contain("2.0 km").And.Contain("ICTU"));
            Assert.That(string.Join(" | ", big.Highlights), Does.Contain("20 m²"));
            Assert.That(string.Join(" | ", big.Highlights), Does.Contain("Washing machine").And.Contain("Elevator"));
        });
    }

    [Test]
    public void Build_WhenOneRoomHasIncompleteUtilities_EmitsCautionAndAvoidsMisleadingTotalCostSavings()
    {
        // Room A has higher rent (2.1M) but undeclared utilities -> total looks like 2.1M.
        // Room B has lower rent (2.0M) + full utilities (total 2.5M).
        // Room A MUST NOT be praised as "cheaper/mo" on total; instead Room B has lower rent & caution is shown!
        var rooms = new[]
        {
            MakeRoom("a", "Undeclared Utilities", rent: 2_100_000, deposit: 2_100_000, area: 20, distanceKm: 1.0,
                safetyScore: 3, isSafetyVerified: true, amenities: [Amenity.Wifi],
                electricity: null, water: null, waterUnit: WaterPriceUnit.PerCubicMeter, internet: null, parking: null),
            MakeRoom("b", "Complete Utilities", rent: 2_000_000, deposit: 2_000_000, area: 20, distanceKm: 1.0,
                safetyScore: 3, isSafetyVerified: true, amenities: [Amenity.Wifi],
                electricity: 3_500, water: 50_000, waterUnit: WaterPriceUnit.PerPerson, internet: 100_000, parking: 0)
        };

        var summary = ComparisonInsightBuilder.Build(rooms, "ICTU", En);

        Assert.Multiple(() =>
        {
            Assert.That(summary.HasCaution, Is.True);
            Assert.That(summary.CautionText, Is.Not.Null.And.Not.Empty);
            Assert.That(summary.RoomInsights.Any(i => i.RoomId == "a"), Is.False,
                "Room with incomplete utilities and higher rent must not claim total-cost savings.");
            var roomB = summary.RoomInsights.Single(i => i.RoomId == "b");
            Assert.That(string.Join(" | ", roomB.Highlights), Does.Contain("100k"));
        });
    }

    [Test]
    public void Build_WhenUtilitiesCompleteWithOtherFeesNote_EmitsOtherFeesCaution()
    {
        var rooms = new[]
        {
            MakeRoom("a", "Room A", rent: 2_000_000, deposit: 2_000_000, area: 20, distanceKm: 1.0,
                safetyScore: 3, isSafetyVerified: true, amenities: [Amenity.Wifi], otherFeesNote: "Trash 30k/month"),
            MakeRoom("b", "Room B", rent: 2_400_000, deposit: 2_400_000, area: 25, distanceKm: 1.0,
                safetyScore: 3, isSafetyVerified: true, amenities: [Amenity.Wifi])
        };

        var summary = ComparisonInsightBuilder.Build(rooms, "ICTU", En);

        Assert.That(summary.HasCaution, Is.True);
        Assert.That(summary.CautionText, Is.Not.Null.And.Not.Empty);
    }

    [Test]
    public void Build_UnavailableRoomExcludedAndFewerThanTwoAvailableReturnsNoRoomInsights()
    {
        var threeRooms = new[]
        {
            MakeRoom("rented", "Rented Dream", rent: 1_000_000, deposit: 1_000_000, area: 45, distanceKm: 0.1,
                safetyScore: 5, isSafetyVerified: true, amenities: [Amenity.WashingMachine, Amenity.AirConditioner],
                status: ListingStatus.Rented),
            MakeRoom("a", "Available A", rent: 2_000_000, deposit: 2_000_000, area: 20, distanceKm: 1.5,
                safetyScore: 3, isSafetyVerified: true, amenities: [Amenity.Wifi]),
            MakeRoom("b", "Available B", rent: 2_400_000, deposit: 2_400_000, area: 28, distanceKm: 0.8,
                safetyScore: 4, isSafetyVerified: true, amenities: [Amenity.Wifi, Amenity.Fridge])
        };

        var twoWithOneRented = new[]
        {
            threeRooms[0],
            threeRooms[1]
        };

        var summaryThree = ComparisonInsightBuilder.Build(threeRooms, "ICTU", En);
        var summaryOneAvailable = ComparisonInsightBuilder.Build(twoWithOneRented, "ICTU", En);

        Assert.Multiple(() =>
        {
            Assert.That(summaryThree.RoomInsights.Any(i => i.RoomId == "rented"), Is.False);
            Assert.That(summaryThree.RoomInsights.Select(i => i.RoomId), Is.EquivalentTo(new[] { "a", "b" }));
            Assert.That(summaryOneAvailable.HasInsights, Is.False);
            Assert.That(summaryOneAvailable.RoomInsights, Is.Empty);
        });
    }

    [Test]
    public void Build_TwoIdenticalAvailableRooms_ReturnsEmptyRoomInsights()
    {
        var rooms = new[]
        {
            MakeRoom("a", "Room A", rent: 2_000_000, deposit: 2_000_000, area: 22, distanceKm: 1.0,
                safetyScore: 4, isSafetyVerified: true, amenities: [Amenity.Wifi, Amenity.AirConditioner]),
            MakeRoom("b", "Room B", rent: 2_000_000, deposit: 2_000_000, area: 22, distanceKm: 1.0,
                safetyScore: 4, isSafetyVerified: true, amenities: [Amenity.Wifi, Amenity.AirConditioner])
        };

        var summary = ComparisonInsightBuilder.Build(rooms, "ICTU", En);

        Assert.Multiple(() =>
        {
            Assert.That(summary.HasInsights, Is.False);
            Assert.That(summary.RoomInsights, Is.Empty);
        });
    }
}
