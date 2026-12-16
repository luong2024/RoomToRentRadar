using System.Globalization;
using RoomToRentRadar.DeviceAdapters;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Compare.Core;
using RoomToRentRadarUnitTests.Compare.Fixtures;
using SkiaSharp;

namespace RoomToRentRadarUnitTests.Compare;

/// <summary>
/// US10 / T10.5 (AC3, UC-14, BR-CPR-03): executes the real link-compiled
/// <see cref="SkiaComparisonImageRenderer"/> and verifies the export contract — RFC 2083 PNG framing,
/// the documented dynamic canvas height, intact header/column/footer bands, the unavailable warning
/// pill, the Best Value tint/check, and third-column presence on a tall Vietnamese value-metric table.
/// </summary>
[TestFixture]
public class SkiaComparisonImageRendererTests
{
    private const int CanvasWidth = 1080;
    private const float OuterMargin = 28f;
    private const float HeaderHeight = 132f;
    private const float ColumnHeaderHeight = 112f;
    private const float StandardRowHeight = 68f;
    private const float TallRowHeight = 84f;
    private const float AmenityRowHeight = 56f;
    private const float FooterHeight = 62f;
    private const float LabelColumnWidth = 260f;

    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    // docs/ui-ux-spec.md §3.1 tokens mirrored by the renderer.
    private static readonly SKColor BrandNavy = SKColor.Parse("#163A5F");
    private static readonly SKColor BrandAccent = SKColor.Parse("#4CB5AE");
    private static readonly SKColor RowAltBg = SKColor.Parse("#F8FAFC");
    private static readonly SKColor BestValueBg = SKColor.Parse("#E6F6F5");
    private static readonly SKColor SuccessGreen = SKColor.Parse("#15803D");
    private static readonly SKColor WarningBg = SKColor.Parse("#FEF3C7");
    private static readonly SKColor WarningText = SKColor.Parse("#B45309");
    private static readonly SKColor TextPrimary = SKColor.Parse("#1E293B");
    private static readonly SKColor TextSecondary = SKColor.Parse("#475569");
    private static readonly SKColor BorderSubtle = SKColor.Parse("#E2E8F0");

    [SetUp]
    public void SetUp() => LocalizedStrings.Instance.SetCulture(En);

    [TearDown]
    public void TearDown() => LocalizedStrings.Instance.SetCulture(En);

    [Test]
    public async Task RenderPngAsync_TwoAndThreeColumnsEnAndVi_ProducesValidRfc2083PngWithExpectedDimensions()
    {
        var twoColumnsEn = BuildDocument(
            [
                Room("r1", "Sunny Studio", rent: 1_800_000, deposit: 1_500_000, area: 18, distance: 0.7,
                    safetyScore: 2, estimatedTotal: 2_100_000, amenities: [Amenity.Wifi]),
                Room("r2", "Garden Room", rent: 2_500_000, deposit: 2_400_000, area: 25, distance: 1.4,
                    safetyScore: 4, estimatedTotal: 3_000_000, amenities: [Amenity.Wifi, Amenity.AirConditioner])
            ],
            "ICTU",
            En);

        var threeColumnsVi = BuildDocument(
            [
                Room("v1", "Phòng trọ gần trường", rent: 1_900_000, deposit: 1_700_000, area: 20, distance: 0.6,
                    safetyScore: 3, estimatedTotal: 2_200_000, amenities: [Amenity.Wifi]),
                Room("v2", "Căn hộ mini có ban công", rent: 2_600_000, deposit: 2_300_000, area: 26, distance: 1.1,
                    safetyScore: 4, estimatedTotal: 3_100_000, amenities: [Amenity.Wifi, Amenity.AirConditioner]),
                Room("v3", "Phòng rộng gần chợ đêm", rent: 3_200_000, deposit: 3_000_000, area: 32, distance: 2.3,
                    safetyScore: 5, estimatedTotal: 3_800_000,
                    amenities: [Amenity.Wifi, Amenity.AirConditioner, Amenity.Fridge])
            ],
            "Đại học Thái Nguyên",
            Vi);

        var renderer = new SkiaComparisonImageRenderer();

        foreach (var (label, document) in new[] { ("2-room en-US", twoColumnsEn), ("3-room vi-VN", threeColumnsVi) })
        {
            var minimumHeight = ExpectedMinimumCanvasHeight(document);
            var png = await renderer.RenderPngAsync(document);
            var inspection = PngTestData.Inspect(png);

            using var bitmap = DecodePng(png);
            var footerTop = bitmap.Height - (int)OuterMargin - (int)FooterHeight;

            Assert.Multiple(() =>
            {
                Assert.That(inspection.IsValid, Is.True, $"{label}: {inspection.FailureReason}");
                Assert.That(inspection.Width, Is.EqualTo(CanvasWidth), label);
                Assert.That(inspection.Height, Is.GreaterThanOrEqualTo(minimumHeight), label);
                Assert.That(inspection.HasIdat, Is.True, label);
                Assert.That(inspection.HasIend, Is.True, label);
                Assert.That(bitmap.Width, Is.EqualTo(CanvasWidth), label);
                Assert.That(bitmap.Height, Is.EqualTo(inspection.Height), label);

                // Brand header, Insights + section headers, and intact non-clipped bottom footer
                AssertRegionContains(bitmap, $"{label} brand navy header", 880, 40, 100, 60, BrandNavy, minimumCount: 2000);
                AssertRegionContains(bitmap, $"{label} teal accent strip", 880, 156, 100, 3, BrandAccent, minimumCount: 250);
                AssertRegionContains(bitmap, $"{label} insights green checkmarks", 56, 180, 40, 260, SuccessGreen, tolerance: 8);
                AssertRegionContains(bitmap, $"{label} footer band", 600, footerTop + 4, 300, 50, RowAltBg, minimumCount: 10000);
                AssertRegionContains(bitmap, $"{label} footer text glyphs", 52, footerTop + 20, 600, 30, TextSecondary, tolerance: 4);
            });
        }
    }

    [Test]
    public async Task RenderPngAsync_TallTableWithExtraValueRowsLongVietnameseTextAndAllAmenities_ExpandsHeightAndPreservesHeaderColumnsBadgesAndFooter()
    {
        var document = BuildTallThreeColumnDocument();
        var rows = document.Table.Rows;
        var columnHeaderTop = (int)(OuterMargin + HeaderHeight);
        var minimumExpectedHeight = ExpectedMinimumCanvasHeight(document);

        var png = await new SkiaComparisonImageRenderer().RenderPngAsync(document);
        var inspection = PngTestData.Inspect(png);

        using var bitmap = DecodePng(png);

        var footerTop = bitmap.Height - (int)OuterMargin - (int)FooterHeight;
        var pillTop = columnHeaderTop + (int)ColumnHeaderHeight - 32;
        var thirdColumnDividerX = (int)Math.Floor(ColumnLeft(2)) - 2;

        Assert.Multiple(() =>
        {
            Assert.That(inspection.IsValid, Is.True, inspection.FailureReason);
            Assert.That(inspection.Width, Is.EqualTo(CanvasWidth));
            Assert.That(inspection.Height, Is.GreaterThanOrEqualTo(minimumExpectedHeight));
            Assert.That(inspection.Height, Is.GreaterThan(1800), "The 25-row table must expand the canvas well beyond one screen.");

            Assert.That(bitmap.Width, Is.EqualTo(CanvasWidth));
            Assert.That(bitmap.Height, Is.EqualTo(inspection.Height));
            Assert.That(rows, Has.Count.EqualTo(25));

            // a) Brand header fill and the 5 px accent strip at its bottom edge.
            AssertRegionContains(bitmap, "brand navy header", 880, 40, 100, 60, BrandNavy, minimumCount: 2000);
            AssertRegionContains(bitmap, "teal accent strip", 880, 156, 100, 3, BrandAccent, minimumCount: 250);

            // b) Column header band and the crisp 1.5 px divider in front of column 3.
            AssertRegionContains(bitmap, "column header band", 470, columnHeaderTop + 6, 60, 26, RowAltBg, minimumCount: 1200);
            AssertRegionContains(bitmap, "column 3 divider", thirdColumnDividerX, columnHeaderTop + 6, 5, 90, BorderSubtle);

            // c) Column 3 title glyphs prove the third column is rendered, not clipped.
            AssertRegionContains(bitmap, "column 3 title glyphs", (int)ColumnLeft(2) + 10, columnHeaderTop + 18, 228, 46, TextPrimary, tolerance: 4);

            // d) Unavailable warning pill in the column 3 header.
            AssertRegionContains(bitmap, "unavailable pill fill", 820, pillTop + 4, 180, 14, WarningBg, minimumCount: 500);
            AssertRegionContains(bitmap, "unavailable pill glyphs", 815, pillTop + 2, 200, 22, WarningText, tolerance: 4);

            // e) Best Value tint and green badge rendered cleanly inside the table body.
            AssertRegionContains(bitmap, "best value cell tint", 295, columnHeaderTop + (int)ColumnHeaderHeight + 2, 230, 950, BestValueBg, minimumCount: 15000);
            AssertRegionContains(bitmap, "best value green badge", 299, columnHeaderTop + (int)ColumnHeaderHeight + 42, 230, 950, SuccessGreen, tolerance: 4, minimumCount: 100);

            // f) Footer band and footer text glyphs prove the bottom of the table is not clipped.
            AssertRegionContains(bitmap, "footer band", 600, footerTop + 4, 300, 50, RowAltBg, minimumCount: 10000);
            AssertRegionContains(bitmap, "footer text glyphs", 52, footerTop + 20, 600, 30, TextSecondary, tolerance: 4);
        });
    }

    [Test]
    public async Task RenderPngAsync_NullDocumentOrCancelledToken_ThrowsExpectedException()
    {
        var renderer = new SkiaComparisonImageRenderer();

        Assert.ThrowsAsync<ArgumentNullException>(async () => await renderer.RenderPngAsync(null!));

        var document = BuildDocument(
            [
                Room("r1", "Sunny Studio", rent: 1_800_000, deposit: 1_500_000, area: 18, distance: 0.7,
                    safetyScore: 2, estimatedTotal: 2_100_000, amenities: [Amenity.Wifi]),
                Room("r2", "Garden Room", rent: 2_500_000, deposit: 2_400_000, area: 25, distance: 1.4,
                    safetyScore: 4, estimatedTotal: 3_000_000, amenities: [Amenity.Wifi])
            ],
            "ICTU",
            En);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.ThrowsAsync<OperationCanceledException>(async () => await renderer.RenderPngAsync(document, cancellation.Token));
    }

    private static ComparisonExportDocument BuildDocument(
        IReadOnlyList<CompareRoomDto> rooms,
        string campusDisplayName,
        CultureInfo culture)
    {
        var table = ComparisonTableBuilder.Build(new ComparisonDto("ICTU", rooms), campusDisplayName, culture);
        return ComparisonTableBuilder.BuildExportDocument(table, new DateTime(2026, 12, 2), culture);
    }

    private static CompareRoomDto Room(
        string id,
        string title,
        long rent,
        long deposit,
        double area,
        double distance,
        int safetyScore,
        long estimatedTotal,
        IReadOnlyList<Amenity> amenities,
        ListingStatus status = ListingStatus.Available,
        RoomType roomType = RoomType.BoardingRoom) =>
        new(id, title, null, status, rent, deposit, area, roomType, distance, amenities, safetyScore, true, estimatedTotal);

    private static ComparisonExportDocument BuildTallThreeColumnDocument()
    {
        const string room1 = "cmp-r1";
        const string room2 = "cmp-r2";
        const string room3 = "cmp-r3";
        const string unavailableText = "Không còn trống";
        const string bestValueText = "Tốt nhất";
        const string longVietnameseTitle =
            "Phòng trọ ban công thoáng mát gần trường Đại học Công nghệ Thông tin và Truyền thông Thái Nguyên";

        var columns = new[]
        {
            new ComparisonColumnModel(room1, longVietnameseTitle, null, ListingStatus.Available, false, null, "Bỏ phòng 1"),
            new ComparisonColumnModel(room2, "Phòng studio có gác lửng gần chợ đêm", null, ListingStatus.Available, false, null, "Bỏ phòng 2"),
            new ComparisonColumnModel(room3, "Phòng trọ giá rẻ đã cho thuê", null, ListingStatus.Rented, true, unavailableText, "Bỏ phòng 3")
        };

        static ComparisonCellModel Available(
            string roomId,
            string displayText,
            string? subText = null,
            bool isBestValue = false,
            string? badge = null,
            bool? hasAmenity = null) =>
            new(roomId, displayText, subText, isBestValue, badge, hasAmenity, false, displayText);

        static ComparisonCellModel Unavailable(string roomId, string displayText) =>
            new(roomId, displayText, null, false, null, null, true, displayText);

        static ComparisonRowModel Row(
            ComparisonRowKind kind,
            string label,
            ComparisonCellModel first,
            ComparisonCellModel second,
            ComparisonCellModel third) =>
            new(kind, label, [first, second, third]);

        var rows = new List<ComparisonRowModel>
        {
            // Six legacy numeric rows (Rent, Deposit, EstimatedMonthlyCost, Area, Distance, SafetyScore), each two-line tall.
            Row(ComparisonRowKind.Rent, "Giá thuê",
                Available(room1, "1.800.000 ₫/tháng", isBestValue: true, badge: bestValueText),
                Available(room2, "2.500.000 ₫/tháng"),
                Unavailable(room3, "2.200.000 ₫/tháng")),
            Row(ComparisonRowKind.Deposit, "Tiền cọc",
                Available(room1, "1.500.000 ₫"),
                Available(room2, "2.400.000 ₫", isBestValue: true, badge: bestValueText),
                Unavailable(room3, "2.200.000 ₫")),
            Row(ComparisonRowKind.EstimatedMonthlyCost, "Chi phí hằng tháng ước tính",
                Available(room1, "2.100.000 ₫", isBestValue: true, badge: bestValueText),
                Available(room2, "3.000.000 ₫"),
                Unavailable(room3, "2.800.000 ₫")),
            Row(ComparisonRowKind.Area, "Diện tích",
                Available(room1, "18 m²", isBestValue: true, badge: bestValueText),
                Available(room2, "25 m²"),
                Unavailable(room3, "22 m²")),
            Row(ComparisonRowKind.Distance, "Khoảng cách tới trường",
                Available(room1, "700 m"),
                Available(room2, "1,4 km", isBestValue: true, badge: bestValueText),
                Unavailable(room3, "2,3 km")),
            Row(ComparisonRowKind.SafetyScore, "Điểm an toàn",
                Available(room1, "4/5", "Đã xác minh bởi Admin", isBestValue: true, badge: bestValueText),
                Available(room2, "3/5", "Tự khai báo"),
                Unavailable(room3, "2/5")),
            Row(ComparisonRowKind.RoomType, "Loại phòng",
                Available(room1, "Phòng trọ"),
                Available(room2, "Căn hộ mini"),
                Unavailable(room3, "Phòng trọ")),

            // Three tall value-metric-style rows reusing existing ComparisonRowKind values (T10.4 preview).
            Row(ComparisonRowKind.Rent, "Giá thuê mỗi m²",
                Available(room1, "88.889 ₫/m²", "Đã bao gồm phí dịch vụ", isBestValue: true, badge: bestValueText),
                Available(room2, "100.000 ₫/m²"),
                Unavailable(room3, "—")),
            Row(ComparisonRowKind.Deposit, "Chi phí chuyển vào ước tính",
                Available(room1, "3.600.000 ₫"),
                Available(room2, "4.900.000 ₫", "Chưa gồm phí hợp đồng", isBestValue: true, badge: bestValueText),
                Unavailable(room3, "—")),
            Row(ComparisonRowKind.EstimatedMonthlyCost, "Chi phí hằng tháng mỗi m²",
                Available(room1, "121.200 ₫/m²", "Ước tính theo BR-LST-03", isBestValue: true, badge: bestValueText),
                Available(room2, "128.000 ₫/m²"),
                Unavailable(room3, "—"))
        };

        var amenities = new[]
        {
            (Amenity.AirConditioner, "Điều hòa"),
            (Amenity.WaterHeater, "Nóng lạnh"),
            (Amenity.PrivateBathroom, "Vệ sinh khép kín"),
            (Amenity.Wifi, "Wifi"),
            (Amenity.Kitchen, "Khu bếp"),
            (Amenity.WashingMachine, "Máy giặt"),
            (Amenity.Fridge, "Tủ lạnh"),
            (Amenity.Bed, "Giường"),
            (Amenity.Wardrobe, "Tủ quần áo"),
            (Amenity.Desk, "Bàn học"),
            (Amenity.Balcony, "Ban công"),
            (Amenity.Window, "Cửa sổ"),
            (Amenity.MotorbikeParking, "Gửi xe máy"),
            (Amenity.Elevator, "Thang máy"),
            (Amenity.DryingArea, "Khu phơi đồ")
        };

        static ComparisonCellModel AmenityCell(string roomId, bool included, bool isUnavailable) =>
            new(roomId, included ? "Có" : "Không", null, false, null, included, isUnavailable, included ? "Có" : "Không");

        for (var i = 0; i < amenities.Length; i++)
        {
            rows.Add(Row(
                ComparisonRowKind.Amenity,
                amenities[i].Item2,
                AmenityCell(room1, i % 2 == 0, false),
                AmenityCell(room2, i % 3 != 0, false),
                AmenityCell(room3, i % 4 == 0, true)));
        }

        var table = new ComparisonTableModel(
            "ICTU",
            "Đại học Công nghệ Thông tin và Truyền thông - Đại học Thái Nguyên",
            columns,
            rows);

        return new ComparisonExportDocument(
            AppName: "RoomToRentRadar",
            Title: "So sánh phòng trọ",
            SubtitleCampusAndDate: "Đại học Công nghệ Thông tin và Truyền thông - Đại học Thái Nguyên · 02/12/2026",
            FooterText: "RoomToRentRadar · So sánh phòng trọ · 02/12/2026 · Chi phí hằng tháng chỉ là ước tính",
            BestValueBadgeText: bestValueText,
            UnavailableBadgeText: unavailableText,
            Table: table);
    }

    private static float RowHeight(ComparisonRowModel row)
    {
        if (row.Kind == ComparisonRowKind.Amenity)
        {
            return AmenityRowHeight;
        }

        var needsMultipleLines = row.Cells.Any(cell =>
            cell.IsBestValue
            || !string.IsNullOrWhiteSpace(cell.SubText)
            || !string.IsNullOrWhiteSpace(cell.DeltaText));
        return needsMultipleLines ? TallRowHeight : StandardRowHeight;
    }

    private static int ExpectedMinimumCanvasHeight(ComparisonExportDocument document)
    {
        var table = document.Table;
        var sectionCount = document.SectionTitles is null
            ? 0
            : table.Rows.Select(r => r.Section).Distinct().Count(s => document.SectionTitles.ContainsKey(s));

        var total = OuterMargin + HeaderHeight + ColumnHeaderHeight + sectionCount * 44f + FooterHeight + OuterMargin;
        foreach (var row in table.Rows)
        {
            total += RowHeight(row);
        }

        return (int)Math.Ceiling(total);
    }

    private static float ColumnLeft(int index) =>
        OuterMargin + LabelColumnWidth + index * ((CanvasWidth - OuterMargin * 2f - LabelColumnWidth) / 3f);

    private static SKBitmap DecodePng(byte[] png)
    {
        var bitmap = SKBitmap.Decode(png);
        Assert.That(bitmap, Is.Not.Null, "The rendered PNG must decode with SkiaSharp.");
        return bitmap!;
    }

    private static void AssertRegionContains(
        SKBitmap bitmap,
        string label,
        int left,
        int top,
        int width,
        int height,
        SKColor expected,
        int tolerance = 0,
        int minimumCount = 1)
    {
        var count = CountColorInRegion(bitmap, left, top, width, height, expected, tolerance);
        Assert.That(
            count,
            Is.GreaterThanOrEqualTo(minimumCount),
            $"{label}: expected {expected} (tolerance {tolerance}) in the {width}x{height} region at ({left},{top}); found {count}.");
    }

    private static int CountColorInRegion(
        SKBitmap bitmap,
        int left,
        int top,
        int width,
        int height,
        SKColor expected,
        int tolerance)
    {
        var right = Math.Min(bitmap.Width, left + width);
        var bottom = Math.Min(bitmap.Height, top + height);
        var count = 0;

        for (var y = Math.Max(0, top); y < bottom; y++)
        {
            for (var x = Math.Max(0, left); x < right; x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (Math.Abs(pixel.Red - expected.Red) <= tolerance
                    && Math.Abs(pixel.Green - expected.Green) <= tolerance
                    && Math.Abs(pixel.Blue - expected.Blue) <= tolerance)
                {
                    count++;
                }
            }
        }

        return count;
    }
}
