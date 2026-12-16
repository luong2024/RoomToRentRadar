using System.Globalization;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Compare.Core;

namespace RoomToRentRadarUnitTests.Services;

/// <summary>
/// US10 AC2–AC3 / BR-CPR-02 / BR-CPR-03 tests for <see cref="ComparisonTableBuilder"/>.
/// </summary>
[TestFixture]
public class ComparisonTableBuilderTests
{
    private static readonly CultureInfo EnUs = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo ViVn = CultureInfo.GetCultureInfo("vi-VN");

    [TearDown]
    public void TearDown() => AppResources.Culture = EnUs;

    private static CompareRoomDto MakeRoom(
        string id,
        string title,
        long rent,
        long deposit,
        double area,
        double distanceKm,
        int safetyScore,
        bool isSafetyVerified,
        long estMonthlyTotal,
        ListingStatus status = ListingStatus.Available,
        RoomType roomType = RoomType.BoardingRoom,
        IReadOnlyList<Amenity>? amenities = null) =>
        new(
            id, title, null, status, rent, deposit, area, roomType, distanceKm,
            amenities ?? [Amenity.Wifi], safetyScore, isSafetyVerified, estMonthlyTotal);

    [Test]
    public void Build_ThreeAvailableRooms_HighlightsBestValuePerNumericRowAndShowsUnionAmenities()
    {
        var dto = new ComparisonDto("ICTU",
        [
            MakeRoom("r1", "Room A", 1_800_000, 1_800_000, 20, 1.5, 3, true, 2_300_000,
                amenities: [Amenity.Wifi, Amenity.Desk]),
            MakeRoom("r2", "Room B", 2_400_000, 2_000_000, 28, 0.7, 5, true, 2_900_000,
                amenities: [Amenity.AirConditioner, Amenity.Wifi]),
            MakeRoom("r3", "Room C", 2_100_000, 1_800_000, 25, 1.1, 4, false, 2_500_000,
                amenities: [Amenity.Wifi])
        ]);

        var table = ComparisonTableBuilder.Build(dto, "ICTU", EnUs);

        ComparisonRowModel Row(ComparisonRowKind kind) => table.Rows.First(r => r.Kind == kind);

        Assert.Multiple(() =>
        {
            // Rent: r1 lowest
            Assert.That(Row(ComparisonRowKind.Rent).Cells.Select(c => c.IsBestValue), Is.EqualTo(new[] { true, false, false }));
            Assert.That(Row(ComparisonRowKind.Rent).Cells[0].BestValueBadgeText, Is.EqualTo("Best Value"));

            // Deposit: partial tie (r1 & r3 both 1.8M) -> both highlighted
            Assert.That(Row(ComparisonRowKind.Deposit).Cells.Select(c => c.IsBestValue), Is.EqualTo(new[] { true, false, true }));

            // Estimated monthly cost: r1 lowest
            Assert.That(Row(ComparisonRowKind.EstimatedMonthlyCost).Cells.Select(c => c.IsBestValue), Is.EqualTo(new[] { true, false, false }));

            // Area: r2 largest
            Assert.That(Row(ComparisonRowKind.Area).Cells.Select(c => c.IsBestValue), Is.EqualTo(new[] { false, true, false }));

            // Distance: r2 closest
            Assert.That(Row(ComparisonRowKind.Distance).Cells.Select(c => c.IsBestValue), Is.EqualTo(new[] { false, true, false }));

            // RoomType: categorical -> no Best Value
            Assert.That(Row(ComparisonRowKind.RoomType).Cells.All(c => !c.IsBestValue), Is.True);

            // SafetyScore: r2 highest (5/5)
            Assert.That(Row(ComparisonRowKind.SafetyScore).Cells.Select(c => c.IsBestValue), Is.EqualTo(new[] { false, true, false }));

            // Union amenities: differing amenities first (AirConditioner (1), Desk (10)), then shared (Wifi (4))
            var amenityRows = table.Rows.Where(r => r.Kind == ComparisonRowKind.Amenity).ToList();
            Assert.That(amenityRows, Has.Count.EqualTo(3));
            Assert.That(amenityRows[0].Label, Is.EqualTo(AppResources.GetString("Amenity_AirConditioner", EnUs)));
            Assert.That(amenityRows[0].HasDifference, Is.True);
            Assert.That(amenityRows[0].Cells.Select(c => c.HasAmenity), Is.EqualTo(new bool?[] { false, true, false }));
            Assert.That(amenityRows[1].Label, Is.EqualTo(AppResources.GetString("Amenity_Desk", EnUs)));
            Assert.That(amenityRows[1].HasDifference, Is.True);
            Assert.That(amenityRows[1].Cells.Select(c => c.HasAmenity), Is.EqualTo(new bool?[] { true, false, false }));
            Assert.That(amenityRows[2].Label, Is.EqualTo(AppResources.GetString("Amenity_Wifi", EnUs)));
            Assert.That(amenityRows[2].HasDifference, Is.False);
            Assert.That(amenityRows[2].Cells.Select(c => c.HasAmenity), Is.EqualTo(new bool?[] { true, true, true }));
        });
    }

    [Test]
    public void Build_AllWayTieOnNumericRow_HighlightsNoCell()
    {
        var dto = new ComparisonDto("ICTU",
        [
            MakeRoom("r1", "Room A", 2_000_000, 2_000_000, 25, 1.0, 4, true, 2_500_000),
            MakeRoom("r2", "Room B", 2_000_000, 2_000_000, 25, 1.0, 4, true, 2_500_000)
        ]);

        var table = ComparisonTableBuilder.Build(dto, "ICTU", EnUs);

        Assert.That(table.Rows.SelectMany(r => r.Cells).All(c => !c.IsBestValue), Is.True);
    }

    [Test]
    public void Build_UnavailableRoomExcludedFromBestValue_AndFewerThanTwoAvailableHighlightsNone()
    {
        // Case 1: 2 Available + 1 Rented (cheaper rented room must NOT win Best Value)
        var dto3 = new ComparisonDto("ICTU",
        [
            MakeRoom("r-rented", "Rented Cheap", 1_000_000, 1_000_000, 40, 0.2, 5, true, 1_400_000, ListingStatus.Rented),
            MakeRoom("r-a", "Available A", 2_000_000, 2_000_000, 20, 1.2, 3, true, 2_500_000, ListingStatus.Available),
            MakeRoom("r-b", "Available B", 2_500_000, 2_500_000, 28, 0.8, 4, true, 3_000_000, ListingStatus.Available)
        ]);

        var table3 = ComparisonTableBuilder.Build(dto3, "ICTU", EnUs);
        var rentRow3 = table3.Rows.First(r => r.Kind == ComparisonRowKind.Rent);
        var areaRow3 = table3.Rows.First(r => r.Kind == ComparisonRowKind.Area);

        // Case 2: 1 Available + 1 Rented -> fewer than 2 Available -> NO Best Value anywhere
        var dto2 = new ComparisonDto("ICTU",
        [
            MakeRoom("r-rented", "Rented", 1_000_000, 1_000_000, 40, 0.2, 5, true, 1_400_000, ListingStatus.Rented),
            MakeRoom("r-a", "Available A", 2_000_000, 2_000_000, 20, 1.2, 3, true, 2_500_000, ListingStatus.Available)
        ]);

        var table2 = ComparisonTableBuilder.Build(dto2, "ICTU", EnUs);

        Assert.Multiple(() =>
        {
            Assert.That(table3.Columns[0].IsUnavailable, Is.True);
            Assert.That(table3.Columns[0].StatusBadgeText, Is.EqualTo("No longer available"));
            Assert.That(rentRow3.Cells.Select(c => c.IsBestValue), Is.EqualTo(new[] { false, true, false }));
            Assert.That(areaRow3.Cells.Select(c => c.IsBestValue), Is.EqualTo(new[] { false, false, true }));
            Assert.That(table2.Rows.SelectMany(r => r.Cells).All(c => !c.IsBestValue), Is.True);
        });
    }

    [Test]
    public void Build_NoAmenitiesOnAnyRoom_EmitsAmenityEmptyFallbackRow()
    {
        var dto = new ComparisonDto("ICTU",
        [
            MakeRoom("r1", "Room A", 1_800_000, 1_800_000, 20, 1.0, 2, false, 2_200_000, amenities: []),
            MakeRoom("r2", "Room B", 2_000_000, 2_000_000, 22, 1.2, 3, true, 2_500_000, amenities: [])
        ]);

        var table = ComparisonTableBuilder.Build(dto, "ICTU", EnUs);

        Assert.That(table.Rows.Any(r => r.Kind == ComparisonRowKind.Amenity), Is.False);
        Assert.That(table.Rows.Count(r => r.Kind == ComparisonRowKind.AmenityEmpty), Is.EqualTo(1));
    }

    [Test]
    public void BuildExportDocument_VietnameseCulture_ContainsAppNameCampusAndFormattedDate()
    {
        var dto = new ComparisonDto("ICTU",
        [
            MakeRoom("r1", "Phòng A", 2_500_000, 2_500_000, 25, 0.9, 4, true, 2_950_000),
            MakeRoom("r2", "Phòng B", 1_900_000, 1_900_000, 20, 1.4, 3, true, 2_400_000)
        ]);

        var table = ComparisonTableBuilder.Build(dto, "ICTU", ViVn);
        var doc = ComparisonTableBuilder.BuildExportDocument(table, new DateTime(2026, 12, 2), ViVn);

        Assert.Multiple(() =>
        {
            Assert.That(doc.AppName, Is.EqualTo("RoomToRentRadar"));
            Assert.That(doc.Title, Is.EqualTo("So sánh phòng"));
            Assert.That(doc.SubtitleCampusAndDate, Does.Contain("ICTU"));
            Assert.That(doc.SubtitleCampusAndDate, Does.Contain("02/12/2026"));
            Assert.That(doc.BestValueBadgeText, Is.EqualTo("Tốt nhất"));
            Assert.That(table.Rows.First(r => r.Kind == ComparisonRowKind.Rent).Cells[0].DisplayText, Is.EqualTo("2,5 tr/tháng"));
            Assert.That(table.Rows.First(r => r.Kind == ComparisonRowKind.Distance).Cells[0].DisplayText, Is.EqualTo("0,9 km"));
            Assert.That(doc.InsightsTitle, Is.Not.Null.And.Not.Empty);
            Assert.That(doc.SectionTitles, Is.Not.Null.And.Not.Empty);
        });
    }

    [Test]
    public void Build_WithValueMetricsAndIncompleteUtilities_AppliesBrCpr04BestValueDeltasAndBreakdownRows()
    {
        static CompareRoomDto BuildWithMetrics(
            string id,
            string title,
            long rent,
            long deposit,
            double area,
            double distanceKm,
            long? electricity,
            long? water,
            WaterPriceUnit waterUnit,
            long? internet,
            long? parking,
            string? otherFeesNote,
            IReadOnlyList<Amenity> amenities)
        {
            var calc = RoomToRentRadar.Domain.Services.RoomValueMetricsCalculator.Calculate(
                rent, deposit, area, electricity, water, waterUnit, internet, parking, otherFeesNote);
            var bd = calc.MonthlyCostBreakdown;
            return new CompareRoomDto(
                id, title, null, ListingStatus.Available, rent, deposit, area, RoomType.BoardingRoom,
                distanceKm, amenities, 4, true, bd.EstimatedMonthlyTotalVnd,
                new CompareRoomValueMetricsDto(
                    calc.RentPerM2Vnd,
                    calc.EstimatedMonthlyCostPerM2Vnd,
                    calc.EstimatedMoveInCostVnd,
                    new MonthlyCostBreakdownDto(
                        bd.MonthlyRentVnd, bd.ElectricityPriceVndPerKwh, bd.AssumedElectricityKwh,
                        bd.EstimatedElectricityVnd, bd.WaterPriceVnd, bd.WaterPriceUnit,
                        bd.AssumedWaterCubicMeters, bd.EstimatedWaterVnd, bd.InternetFeeVnd,
                        bd.ParkingFeeVnd, bd.OtherFeesNote, bd.HasOtherFeesNote,
                        bd.IsUtilityPricingComplete, bd.EstimatedMonthlyTotalVnd)));
        }

        // Room A: incomplete utilities -> looks cheapest on Est/m² (85k) but MUST NOT win EstMonthlyCostPerM2 (BR-CPR-04)!
        // Room B: complete utilities -> 118k/m² (loses to C)
        // Room C: complete utilities -> 108k/m² (wins EstMonthlyCostPerM2 among complete rooms!)
        var dto = new ComparisonDto("ICTU",
        [
            BuildWithMetrics("a", "Incomplete Room", 1_700_000, 1_700_000, 20, 1.5,
                null, null, WaterPriceUnit.PerCubicMeter, null, null, null, [Amenity.Wifi]),
            BuildWithMetrics("b", "Complete B", 2_400_000, 2_400_000, 25, 0.8,
                3_500, 50_000, WaterPriceUnit.PerPerson, 100_000, 50_000, "Trash 20k", [Amenity.Wifi, Amenity.WashingMachine]),
            BuildWithMetrics("c", "Complete C", 2_700_000, 2_700_000, 30, 1.2,
                3_500, null, WaterPriceUnit.Included, 100_000, 0, null, [Amenity.Wifi, Amenity.AirConditioner])
        ]);

        var table = ComparisonTableBuilder.Build(dto, "ICTU", EnUs);
        ComparisonRowModel Row(ComparisonRowKind kind) => table.Rows.Single(r => r.Kind == kind);

        Assert.Multiple(() =>
        {
            Assert.That(table.HasCostBreakdown, Is.True);
            Assert.That(table.HasIncompleteUtilities, Is.True);
            Assert.That(table.HasAnyOtherFeesNote, Is.True);
            Assert.That(table.EffectiveInsights.HasCaution, Is.True);

            // Rent/m²: A = 85k, B = 96k, C = 90k -> A wins Rent/m² (doesn't depend on utilities)
            Assert.That(Row(ComparisonRowKind.RentPerM2).Cells.Select(c => c.IsBestValue), Is.EqualTo(new[] { true, false, false }));

            // EstimatedMonthlyCostPerM2 (BR-CPR-04): A is incomplete -> excluded & IsCaution=true; C (105k) beats B (118k)
            var estPerM2 = Row(ComparisonRowKind.EstimatedMonthlyCostPerM2);
            Assert.That(estPerM2.Cells.Select(c => c.IsBestValue), Is.EqualTo(new[] { false, false, true }));
            Assert.That(estPerM2.Cells[0].IsCaution, Is.True);
            Assert.That(estPerM2.Cells[0].SubText, Is.Not.Null.And.Not.Empty);

            // EstimatedMoveInCost: A = 3.4M, B = 4.8M, C = 5.4M -> A wins, B has +1.4M delta
            var moveIn = Row(ComparisonRowKind.EstimatedMoveInCost);
            Assert.That(moveIn.Cells.Select(c => c.IsBestValue), Is.EqualTo(new[] { true, false, false }));
            Assert.That(moveIn.Cells[1].DeltaText, Does.StartWith("+"));

            // Distance delta on non-winning rooms
            var distance = Row(ComparisonRowKind.Distance);
            Assert.That(distance.Cells[1].IsBestValue, Is.True);
            Assert.That(distance.Cells[0].DeltaText, Is.EqualTo("+0.7 km"));
            Assert.That(distance.Cells[2].DeltaText, Is.EqualTo("+0.4 km"));

            // Area delta on non-winning rooms
            var area = Row(ComparisonRowKind.Area);
            Assert.That(area.Cells[2].IsBestValue, Is.True);
            Assert.That(area.Cells[0].DeltaText, Is.EqualTo("-10 m²"));

            // Breakdown rows emitted and hidden when collapsed
            Assert.That(table.Rows.Any(r => r.Kind == ComparisonRowKind.UtilityElectricity && r.IsBreakdownRow), Is.True);
            Assert.That(table.Rows.Any(r => r.Kind == ComparisonRowKind.UtilityWater && r.IsBreakdownRow), Is.True);
            Assert.That(table.Rows.Any(r => r.Kind == ComparisonRowKind.UtilityOtherFees && r.IsBreakdownRow), Is.True);

            var collapsed = ComparisonTableBuilder.FilterRows(table, showDifferencesOnly: false, isBreakdownExpanded: false);
            var expanded = ComparisonTableBuilder.FilterRows(table, showDifferencesOnly: false, isBreakdownExpanded: true);
            var diffOnly = ComparisonTableBuilder.FilterRows(table, showDifferencesOnly: true, isBreakdownExpanded: false);

            Assert.That(collapsed.Any(r => r.IsBreakdownRow), Is.False);
            Assert.That(expanded.Any(r => r.IsBreakdownRow), Is.True);
            Assert.That(diffOnly.Any(r => r.Kind == ComparisonRowKind.RoomType), Is.False, "Identical RoomType row must be hidden in differences-only mode.");
            Assert.That(diffOnly.Any(r => r.Kind == ComparisonRowKind.Amenity && r.Label == AppResources.GetString("Amenity_Wifi", EnUs)), Is.False,
                "Shared Wifi amenity must be hidden in differences-only mode.");
            Assert.That(diffOnly.Any(r => r.Kind == ComparisonRowKind.Amenity && r.Label == AppResources.GetString("Amenity_WashingMachine", EnUs)), Is.True);
        });
    }
}
