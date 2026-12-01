using RoomToRentRadar.Datastore.Sqlite.Seed;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadarUnitTests.Compare.Fixtures;

[TestFixture]
public class CompareOracleTests
{
    private static CompareRoomDto Room(
        string id,
        ListingStatus status = ListingStatus.Available,
        long rent = 2_500_000,
        long deposit = 2_500_000,
        double area = 25.0,
        double distance = 1.2,
        int safetyScore = 3,
        long estimatedTotal = 3_000_000) =>
        new(
            Id: id,
            Title: $"Room {id}",
            CoverThumbUrl: null,
            Status: status,
            MonthlyRentVnd: rent,
            DepositVnd: deposit,
            AreaM2: area,
            RoomType: RoomType.BoardingRoom,
            DistanceKm: distance,
            Amenities: [Amenity.Wifi],
            SafetyScore: safetyScore,
            IsSafetyVerified: true,
            EstimatedMonthlyTotalVnd: estimatedTotal);

    [Test]
    public void EvaluateBestValue_ThreeDistinctAvailableRooms_HighlightsLowestCostDistanceAndHighestAreaSafety()
    {
        var rooms = new[]
        {
            Room("cheap", rent: 1_800_000, deposit: 1_800_000, area: 16.0, distance: 2.8, safetyScore: 1, estimatedTotal: 2_310_000),
            Room("near", rent: 2_500_000, deposit: 2_500_000, area: 25.0, distance: 0.8, safetyScore: 4, estimatedTotal: 3_000_000),
            Room("big", rent: 3_800_000, deposit: 3_800_000, area: 36.0, distance: 1.5, safetyScore: 5, estimatedTotal: 4_150_000)
        };

        var result = CompareOracle.EvaluateBestValue(rooms);

        Assert.Multiple(() =>
        {
            Assert.That(result.WinningRoomIds(CompareBestValueRow.MonthlyRent, rooms), Is.EqualTo(new[] { "cheap" }));
            Assert.That(result.WinningRoomIds(CompareBestValueRow.Deposit, rooms), Is.EqualTo(new[] { "cheap" }));
            Assert.That(result.WinningRoomIds(CompareBestValueRow.Area, rooms), Is.EqualTo(new[] { "big" }));
            Assert.That(result.WinningRoomIds(CompareBestValueRow.Distance, rooms), Is.EqualTo(new[] { "near" }));
            Assert.That(result.WinningRoomIds(CompareBestValueRow.SafetyScore, rooms), Is.EqualTo(new[] { "big" }));
            Assert.That(result.WinningRoomIds(CompareBestValueRow.EstimatedMonthlyTotal, rooms), Is.EqualTo(new[] { "cheap" }));
        });
    }

    [Test]
    public void EvaluateBestValue_AllCompetingRoomsEqualOnRow_HighlightsNoneOnThatRow()
    {
        var rooms = new[]
        {
            Room("a", rent: 2_500_000, deposit: 2_500_000, area: 25.0, distance: 1.0, safetyScore: 0, estimatedTotal: 3_000_000),
            Room("b", rent: 2_500_000, deposit: 2_500_000, area: 25.0, distance: 1.0, safetyScore: 0, estimatedTotal: 3_000_000),
            Room("c", rent: 2_500_000, deposit: 2_500_000, area: 25.0, distance: 1.0, safetyScore: 0, estimatedTotal: 3_000_000)
        };

        var result = CompareOracle.EvaluateBestValue(rooms);

        foreach (var row in Enum.GetValues<CompareBestValueRow>())
        {
            Assert.That(result.WinningColumns(row), Is.Empty, $"Row {row} must not highlight when all rooms tie.");
        }
    }

    [Test]
    public void EvaluateBestValue_TwoOfThreeRoomsTieForBest_HighlightsBothTiedColumns()
    {
        var rooms = new[]
        {
            Room("tie-1", rent: 2_000_000, deposit: 2_000_000, area: 30.0, distance: 1.0, safetyScore: 4, estimatedTotal: 2_500_000),
            Room("tie-2", rent: 2_000_000, deposit: 2_000_000, area: 30.0, distance: 1.0, safetyScore: 4, estimatedTotal: 2_500_000),
            Room("other", rent: 3_000_000, deposit: 3_000_000, area: 20.0, distance: 2.5, safetyScore: 2, estimatedTotal: 3_600_000)
        };

        var result = CompareOracle.EvaluateBestValue(rooms);

        foreach (var row in Enum.GetValues<CompareBestValueRow>())
        {
            Assert.That(
                result.WinningRoomIds(row, rooms),
                Is.EqualTo(new[] { "tie-1", "tie-2" }),
                $"Row {row} must highlight both tied winners.");
        }
    }

    [TestCase(ListingStatus.Rented)]
    [TestCase(ListingStatus.Unpublished)]
    public void EvaluateBestValue_UnavailableRoomHasBestNumbers_ExcludedFromCompeting(ListingStatus unavailableStatus)
    {
        // UC-13 A2 + Plan §3.2: unavailable room stays displayed in the table but never steals Best Value.
        var rooms = new[]
        {
            Room("unavailable-best", status: unavailableStatus, rent: 900_000, deposit: 500_000, area: 60.0, distance: 0.1, safetyScore: 5, estimatedTotal: 1_000_000),
            Room("avail-a", status: ListingStatus.Available, rent: 2_000_000, deposit: 2_000_000, area: 20.0, distance: 2.0, safetyScore: 2, estimatedTotal: 2_500_000),
            Room("avail-b", status: ListingStatus.Available, rent: 2_800_000, deposit: 2_800_000, area: 30.0, distance: 1.0, safetyScore: 4, estimatedTotal: 3_200_000)
        };

        var result = CompareOracle.EvaluateBestValue(rooms);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsBestValue(CompareBestValueRow.MonthlyRent, 0), Is.False);
            Assert.That(result.IsBestValue(CompareBestValueRow.Area, 0), Is.False);
            Assert.That(result.WinningRoomIds(CompareBestValueRow.MonthlyRent, rooms), Is.EqualTo(new[] { "avail-a" }));
            Assert.That(result.WinningRoomIds(CompareBestValueRow.Deposit, rooms), Is.EqualTo(new[] { "avail-a" }));
            Assert.That(result.WinningRoomIds(CompareBestValueRow.Area, rooms), Is.EqualTo(new[] { "avail-b" }));
            Assert.That(result.WinningRoomIds(CompareBestValueRow.Distance, rooms), Is.EqualTo(new[] { "avail-b" }));
            Assert.That(result.WinningRoomIds(CompareBestValueRow.SafetyScore, rooms), Is.EqualTo(new[] { "avail-b" }));
            Assert.That(result.WinningRoomIds(CompareBestValueRow.EstimatedMonthlyTotal, rooms), Is.EqualTo(new[] { "avail-a" }));
        });
    }

    [Test]
    public void EvaluateBestValue_FewerThanTwoAvailableRooms_HighlightsNothing()
    {
        var oneAvailableOneRented = new[]
        {
            Room("avail", status: ListingStatus.Available, rent: 2_000_000, area: 25.0),
            Room("rented", status: ListingStatus.Rented, rent: 3_000_000, area: 18.0)
        };

        var result = CompareOracle.EvaluateBestValue(oneAvailableOneRented);

        foreach (var row in Enum.GetValues<CompareBestValueRow>())
        {
            Assert.That(result.WinningColumns(row), Is.Empty, $"Row {row} requires at least 2 Available rooms.");
        }
    }

    [TestCase(WaterPriceUnit.PerCubicMeter, 20_000L, 2_500_000L + 350_000L + 80_000L + 100_000L + 50_000L)]
    [TestCase(WaterPriceUnit.PerPerson, 60_000L, 2_500_000L + 350_000L + 60_000L + 100_000L + 50_000L)]
    [TestCase(WaterPriceUnit.Included, 99_000L, 2_500_000L + 350_000L + 0L + 100_000L + 50_000L)]
    public void CalculateEstimatedMonthlyTotalVnd_CoversAllWaterPriceUnits(
        WaterPriceUnit unit,
        long waterPrice,
        long expectedTotal)
    {
        // BR-LST-03
        var actual = CompareOracle.CalculateEstimatedMonthlyTotalVnd(
            monthlyRentVnd: 2_500_000,
            electricityPriceVndPerKwh: 3_500,
            waterPriceVnd: waterPrice,
            waterPriceUnit: unit,
            internetFeeVnd: 100_000,
            parkingFeeVnd: 50_000);

        Assert.That(actual, Is.EqualTo(expectedTotal));
    }

    [Test]
    public void CalculateSafetyScore_VerifiedCountsConfirmedOnly_UnverifiedCountsDeclared()
    {
        // BR-LST-08
        var features = new (SafetyFeature, bool)[]
        {
            (SafetyFeature.Cctv, true),
            (SafetyFeature.SecureEntrance, true),
            (SafetyFeature.FireSafety, false),
            (SafetyFeature.WellLitAccess, false)
        };

        Assert.Multiple(() =>
        {
            Assert.That(CompareOracle.CalculateSafetyScore(isSafetyVerified: true, features), Is.EqualTo(2));
            Assert.That(CompareOracle.CalculateSafetyScore(isSafetyVerified: false, features), Is.EqualTo(4));
        });
    }

    [Test]
    public void CalculateDistanceKm_MatchesDomainHaversineCalculator()
    {
        var ictu = CampusSeedData.CreateCampuses().Single(c => c.Id == "ICTU");
        var tnue = CampusSeedData.CreateCampuses().Single(c => c.Id == "TNUE");

        var oracleDistance = CompareOracle.CalculateDistanceKm(tnue.Latitude, tnue.Longitude, ictu);
        var domainDistance = HaversineDistanceCalculator.CalculateDistanceKm(
            tnue.Latitude, tnue.Longitude, ictu.Latitude, ictu.Longitude);

        Assert.That(oracleDistance, Is.EqualTo(domainDistance));
    }
}
