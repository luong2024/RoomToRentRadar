using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Compare.Core;
using RoomToRentRadarUnitTests.Compare.Fixtures;

namespace RoomToRentRadarUnitTests.Compare;

/// <summary>
/// US10 / T10.2 (Groups 4 &amp; 5) — Exhaustive parity between <see cref="ComparisonTableBuilder"/> and
/// <see cref="CompareOracle"/> across all Best Value rules (BR-CPR-02, BR-LST-08, UC-13 A2), EN/VI formatting
/// (US15, ui-ux-spec §6), plus static XAML / zero-emoji / x:DataType / resource-key guards for <c>SCR-CMP-01</c>.
/// </summary>
[TestFixture]
public class CompareTableAndStyleTests
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    [SetUp]
    public void SetUp() => LocalizedStrings.Instance.SetCulture(En);

    [TearDown]
    public void TearDown() => LocalizedStrings.Instance.SetCulture(En);

    private static CompareRoomDto MakeRoom(
        string id,
        ListingStatus status = ListingStatus.Available,
        long rent = 2_500_000,
        long deposit = 2_500_000,
        double area = 25.0,
        double distance = 1.2,
        int safetyScore = 3,
        bool isSafetyVerified = true,
        long estimatedTotal = 3_000_000,
        RoomType roomType = RoomType.BoardingRoom,
        IReadOnlyList<Amenity>? amenities = null,
        CompareRoomValueMetricsDto? valueMetrics = null) =>
        new(
            Id: id,
            Title: $"Room {id}",
            CoverThumbUrl: null,
            Status: status,
            MonthlyRentVnd: rent,
            DepositVnd: deposit,
            AreaM2: area,
            RoomType: roomType,
            DistanceKm: distance,
            Amenities: amenities ?? [Amenity.Wifi],
            SafetyScore: safetyScore,
            IsSafetyVerified: isSafetyVerified,
            EstimatedMonthlyTotalVnd: estimatedTotal,
            ValueMetrics: valueMetrics);

    private static void AssertMatchesOracleBestValue(ComparisonTableModel table, IReadOnlyList<CompareRoomDto> rooms)
    {
        var expected = CompareOracle.EvaluateBestValue(rooms);
        var mapping = new (ComparisonRowKind Kind, CompareBestValueRow OracleRow)[]
        {
            (ComparisonRowKind.Rent, CompareBestValueRow.MonthlyRent),
            (ComparisonRowKind.Deposit, CompareBestValueRow.Deposit),
            (ComparisonRowKind.EstimatedMoveInCost, CompareBestValueRow.EstimatedMoveInCost),
            (ComparisonRowKind.RentPerM2, CompareBestValueRow.RentPerM2),
            (ComparisonRowKind.Area, CompareBestValueRow.Area),
            (ComparisonRowKind.Distance, CompareBestValueRow.Distance),
            (ComparisonRowKind.SafetyScore, CompareBestValueRow.SafetyScore),
            (ComparisonRowKind.EstimatedMonthlyCost, CompareBestValueRow.EstimatedMonthlyTotal),
            (ComparisonRowKind.EstimatedMonthlyCostPerM2, CompareBestValueRow.EstimatedMonthlyCostPerM2)
        };

        Assert.Multiple(() =>
        {
            foreach (var (kind, oracleRow) in mapping)
            {
                var row = table.Rows.Single(r => r.Kind == kind);
                var actualIndices = row.Cells
                    .Select((cell, index) => (cell, index))
                    .Where(x => x.cell.IsBestValue)
                    .Select(x => x.index)
                    .ToHashSet();

                Assert.That(
                    actualIndices,
                    Is.EquivalentTo(expected.WinningColumns(oracleRow)),
                    $"Row {kind} Best Value columns must match CompareOracle.{oracleRow}.");

                foreach (var cell in row.Cells)
                {
                    if (cell.IsBestValue)
                    {
                        Assert.That(cell.BestValueBadgeText, Is.Not.Null.And.Not.Empty);
                    }
                    else
                    {
                        Assert.That(cell.BestValueBadgeText, Is.Null);
                    }
                }
            }

            // Categorical rows (RoomType, Amenity, AmenityEmpty) never receive Best Value highlights.
            foreach (var row in table.Rows.Where(r => r.Kind is ComparisonRowKind.RoomType or ComparisonRowKind.Amenity or ComparisonRowKind.AmenityEmpty))
            {
                Assert.That(row.Cells.All(c => !c.IsBestValue), Is.True, $"Non-numeric row {row.Kind} must never highlight Best Value.");
            }
        });
    }

    [Test]
    public void Build_ThreeDistinctAvailableRooms_MatchesCompareOracleOnEveryNumericRow()
    {
        var rooms = new[]
        {
            MakeRoom("cheap", rent: 1_800_000, deposit: 1_800_000, area: 16.0, distance: 2.8, safetyScore: 1, estimatedTotal: 2_310_000),
            MakeRoom("near", rent: 2_500_000, deposit: 2_500_000, area: 25.0, distance: 0.8, safetyScore: 4, estimatedTotal: 3_000_000),
            MakeRoom("big", rent: 3_800_000, deposit: 3_800_000, area: 36.0, distance: 1.5, safetyScore: 5, estimatedTotal: 4_150_000)
        };

        var table = ComparisonTableBuilder.Build(new ComparisonDto("ICTU", rooms), "ICTU", En);

        AssertMatchesOracleBestValue(table, rooms);
    }

    [Test]
    public void Build_MixedNullAndPopulatedValueMetrics_BuildsLocalizedTablesAndExportDocument()
    {
        // BR-CPR-04 additivity: a populated ValueMetrics block must not break the legacy 6 numeric rows,
        // RoomType/Amenity rows, Best Value highlighting or the BR-CPR-03 export document in either culture.
        var populatedMetrics = CompareOracle.CalculateValueMetrics(
            monthlyRentVnd: 2_000_000,
            depositVnd: 1_000_000,
            areaM2: 20.0,
            electricityPriceVndPerKwh: 3_000,
            waterPriceVnd: 20_000,
            waterPriceUnit: WaterPriceUnit.PerCubicMeter,
            internetFeeVnd: 100_000,
            parkingFeeVnd: 50_000,
            otherFeesNote: "Phí rác");

        var rooms = new[]
        {
            MakeRoom("null-first", rent: 1_800_000, deposit: 1_800_000, area: 16.0, distance: 2.8, safetyScore: 1, estimatedTotal: 2_310_000),
            MakeRoom("populated", rent: 2_000_000, deposit: 1_000_000, area: 20.0, distance: 0.8, safetyScore: 4, estimatedTotal: 2_530_000, valueMetrics: populatedMetrics),
            MakeRoom("null-last", rent: 3_800_000, deposit: 3_800_000, area: 36.0, distance: 1.5, safetyScore: 5, estimatedTotal: 4_150_000,
                amenities: [Amenity.Wifi, Amenity.AirConditioner], valueMetrics: null)
        };

        var tableEn = ComparisonTableBuilder.Build(new ComparisonDto("ICTU", rooms), "ICTU", En);
        var tableVi = ComparisonTableBuilder.Build(new ComparisonDto("ICTU", rooms), "ICTU", Vi);
        var date = new DateTime(2026, 12, 2);
        var docEn = ComparisonTableBuilder.BuildExportDocument(tableEn, date, En);
        var docVi = ComparisonTableBuilder.BuildExportDocument(tableVi, date, Vi);

        Assert.Multiple(() =>
        {
            Assert.That(tableEn.Columns.Select(c => c.RoomId), Is.EqualTo(new[] { "null-first", "populated", "null-last" }));
            Assert.That(tableVi.Columns.Select(c => c.RoomId), Is.EqualTo(new[] { "null-first", "populated", "null-last" }));

            foreach (var table in new[] { tableEn, tableVi })
            {
                var kinds = table.Rows.Select(r => r.Kind).ToList();
                Assert.That(kinds, Does.Contain(ComparisonRowKind.Rent));
                Assert.That(kinds, Does.Contain(ComparisonRowKind.Deposit));
                Assert.That(kinds, Does.Contain(ComparisonRowKind.EstimatedMonthlyCost));
                Assert.That(kinds, Does.Contain(ComparisonRowKind.Area));
                Assert.That(kinds, Does.Contain(ComparisonRowKind.Distance));
                Assert.That(kinds, Does.Contain(ComparisonRowKind.SafetyScore));
                Assert.That(kinds, Does.Contain(ComparisonRowKind.RoomType));
                Assert.That(kinds.Any(kind => kind is ComparisonRowKind.Amenity or ComparisonRowKind.AmenityEmpty), Is.True);
            }

            Assert.That(docEn.Title, Is.Not.Null.And.Not.Empty);
            Assert.That(docEn.FooterText, Is.Not.Null.And.Not.Empty);
            Assert.That(docEn.Table.Columns, Has.Count.EqualTo(3));
            Assert.That(docVi.Title, Is.Not.Null.And.Not.Empty);
            Assert.That(docVi.FooterText, Is.Not.Null.And.Not.Empty);
            Assert.That(docVi.Table.Columns, Has.Count.EqualTo(3));
        });

        AssertMatchesOracleBestValue(tableEn, rooms);
        AssertMatchesOracleBestValue(tableVi, rooms);
    }

    [Test]
    public void Build_UnverifiedHigherSafetyScore_DoesNotWinBestValueOverVerifiedRoom()
    {
        // BR-LST-08 + BR-CPR-02 (BEST-08): self-declared unverified scores must not beat Admin-verified rooms.
        var twoRooms = new[]
        {
            MakeRoom("verified-2", rent: 2_000_000, safetyScore: 2, isSafetyVerified: true),
            MakeRoom("unverified-4", rent: 2_500_000, safetyScore: 4, isSafetyVerified: false)
        };
        var threeRooms = new[]
        {
            MakeRoom("verified-3", rent: 2_000_000, safetyScore: 3, isSafetyVerified: true),
            MakeRoom("verified-1", rent: 2_200_000, safetyScore: 1, isSafetyVerified: true),
            MakeRoom("unverified-5", rent: 2_500_000, safetyScore: 5, isSafetyVerified: false)
        };
        var allUnverified = new[]
        {
            MakeRoom("unv-a", safetyScore: 4, isSafetyVerified: false),
            MakeRoom("unv-b", safetyScore: 2, isSafetyVerified: false)
        };
        var verifiedZeroVsUnverified = new[]
        {
            MakeRoom("ver-0", safetyScore: 0, isSafetyVerified: true),
            MakeRoom("unv-3", safetyScore: 3, isSafetyVerified: false)
        };

        var tableTwo = ComparisonTableBuilder.Build(new ComparisonDto("ICTU", twoRooms), "ICTU", En);
        var tableThree = ComparisonTableBuilder.Build(new ComparisonDto("ICTU", threeRooms), "ICTU", En);
        var tableAllUnv = ComparisonTableBuilder.Build(new ComparisonDto("ICTU", allUnverified), "ICTU", En);
        var tableZero = ComparisonTableBuilder.Build(new ComparisonDto("ICTU", verifiedZeroVsUnverified), "ICTU", En);

        AssertMatchesOracleBestValue(tableTwo, twoRooms);
        AssertMatchesOracleBestValue(tableThree, threeRooms);
        AssertMatchesOracleBestValue(tableAllUnv, allUnverified);
        AssertMatchesOracleBestValue(tableZero, verifiedZeroVsUnverified);

        Assert.Multiple(() =>
        {
            Assert.That(tableTwo.Rows.Single(r => r.Kind == ComparisonRowKind.SafetyScore).Cells.Select(c => c.IsBestValue),
                Is.EqualTo(new[] { true, false }));
            Assert.That(tableThree.Rows.Single(r => r.Kind == ComparisonRowKind.SafetyScore).Cells.Select(c => c.IsBestValue),
                Is.EqualTo(new[] { true, false, false }));
            Assert.That(tableAllUnv.Rows.Single(r => r.Kind == ComparisonRowKind.SafetyScore).Cells.All(c => !c.IsBestValue), Is.True);
            Assert.That(tableZero.Rows.Single(r => r.Kind == ComparisonRowKind.SafetyScore).Cells.All(c => !c.IsBestValue), Is.True);
        });
    }

    [TestCase(ListingStatus.Rented)]
    [TestCase(ListingStatus.Unpublished)]
    public void Build_UnavailableRoomWithBestNumbers_ExcludedFromBestValueAndShowsStatusBadge(ListingStatus unavailableStatus)
    {
        // UC-13 A2: unavailable room keeps column and values, gets "No longer available", never wins Best Value.
        var rooms = new[]
        {
            MakeRoom("unavail", status: unavailableStatus, rent: 900_000, deposit: 500_000, area: 60.0, distance: 0.1, safetyScore: 5, isSafetyVerified: true, estimatedTotal: 1_000_000),
            MakeRoom("avail-1", status: ListingStatus.Available, rent: 2_000_000, deposit: 2_000_000, area: 20.0, distance: 2.0, safetyScore: 2, isSafetyVerified: true, estimatedTotal: 2_500_000),
            MakeRoom("avail-2", status: ListingStatus.Available, rent: 2_800_000, deposit: 2_800_000, area: 30.0, distance: 1.0, safetyScore: 4, isSafetyVerified: true, estimatedTotal: 3_200_000)
        };

        var tableEn = ComparisonTableBuilder.Build(new ComparisonDto("ICTU", rooms), "ICTU", En);
        var tableVi = ComparisonTableBuilder.Build(new ComparisonDto("ICTU", rooms), "ICTU", Vi);

        AssertMatchesOracleBestValue(tableEn, rooms);
        AssertMatchesOracleBestValue(tableVi, rooms);

        Assert.Multiple(() =>
        {
            Assert.That(tableEn.Columns[0].IsUnavailable, Is.True);
            Assert.That(tableEn.Columns[0].StatusBadgeText, Is.EqualTo("No longer available"));
            Assert.That(tableVi.Columns[0].StatusBadgeText, Is.EqualTo("Không còn trống"));
        });
    }

    [Test]
    public void Build_Sub50MeterDistanceAndExportDocument_FormatCorrectlyInEnglishAndVietnamese()
    {
        // BR-SRCH-03 / ui-ux-spec §6 / BR-CPR-03
        var rooms = new[]
        {
            MakeRoom("near", rent: 2_500_000, distance: 0.02, safetyScore: 4, isSafetyVerified: true),
            MakeRoom("far", rent: 2_950_000, distance: 1.2, safetyScore: 2, isSafetyVerified: false)
        };
        var date = new DateTime(2026, 12, 2);

        var tableEn = ComparisonTableBuilder.Build(new ComparisonDto("ICTU", rooms), "ICTU", En);
        var docEn = ComparisonTableBuilder.BuildExportDocument(tableEn, date, En);

        var tableVi = ComparisonTableBuilder.Build(new ComparisonDto("ICTU", rooms), "ICTU", Vi);
        var docVi = ComparisonTableBuilder.BuildExportDocument(tableVi, date, Vi);

        Assert.Multiple(() =>
        {
            Assert.That(tableEn.Rows.Single(r => r.Kind == ComparisonRowKind.Distance).Cells[0].DisplayText, Is.EqualTo("< 0.1 km"));
            Assert.That(tableEn.Rows.Single(r => r.Kind == ComparisonRowKind.Distance).Cells[1].DisplayText, Is.EqualTo("1.2 km"));
            Assert.That(docEn.AppName, Is.EqualTo("RoomToRentRadar"));
            Assert.That(docEn.Title, Is.EqualTo("Compare rooms"));
            Assert.That(docEn.SubtitleCampusAndDate, Does.Contain("ICTU").And.Contain("2 Dec 2026"));
            Assert.That(docEn.FooterText, Does.Contain("RoomToRentRadar").And.Contain("2 Dec 2026"));

            Assert.That(tableVi.Rows.Single(r => r.Kind == ComparisonRowKind.Distance).Cells[0].DisplayText, Is.EqualTo("< 0,1 km"));
            Assert.That(tableVi.Rows.Single(r => r.Kind == ComparisonRowKind.Distance).Cells[1].DisplayText, Is.EqualTo("1,2 km"));
            Assert.That(docVi.AppName, Is.EqualTo("RoomToRentRadar"));
            Assert.That(docVi.Title, Is.EqualTo("So sánh phòng"));
            Assert.That(docVi.SubtitleCampusAndDate, Does.Contain("ICTU").And.Contain("02/12/2026"));
            Assert.That(docVi.FooterText, Does.Contain("RoomToRentRadar").And.Contain("02/12/2026"));
        });
    }

    [Test]
    public void ComparePageXamlAndCodeBehind_ComplyWithZeroEmojiCompiledBindingsAndTouchTargets()
    {
        // PM-09 (GUARDRAILS §1.4, AGENTS.md §6): no emoji icons, x:DataType on page & every DataTemplate, >= 48 dp targets.
        var repoRoot = FindRepoRoot();
        var xamlPath = Path.Combine(repoRoot, "RoomToRentRadar", "Pages", "ComparePage.xaml");
        var codeBehindPath = Path.Combine(repoRoot, "RoomToRentRadar", "Pages", "ComparePage.xaml.cs");
        var matrixBuilderPath = Path.Combine(repoRoot, "RoomToRentRadar", "Pages", "CompareMatrixViewBuilder.cs");
        var pageModelPath = Path.Combine(repoRoot, "RoomToRentRadar", "PageModels", "ComparePageModel.cs");

        var xaml = File.ReadAllText(xamlPath);
        var codeBehind = File.ReadAllText(codeBehindPath);
        var matrixBuilder = File.ReadAllText(matrixBuilderPath);
        var pageModel = File.ReadAllText(pageModelPath);

        var doc = XDocument.Parse(xaml);
        XNamespace xNs = "http://schemas.microsoft.com/winfx/2009/xaml";
        var rootDataType = doc.Root?.Attribute(xNs + "DataType")?.Value;
        var dataTemplates = doc.Descendants().Where(e => e.Name.LocalName == "DataTemplate").ToList();

        // Surrogate-pair emoji range (U+1F000..U+1FAFF) and common dingbat/symbol icons banned by GUARDRAILS §1.4.
        var bannedEmojiPattern = new Regex(@"[\uD83C-\uDBFF][\uDC00-\uDFFF]|[\u2600-\u27BF]", RegexOptions.CultureInvariant);

        Assert.Multiple(() =>
        {
            Assert.That(rootDataType, Is.EqualTo("vm:ComparePageModel"), "ComparePage.xaml must declare x:DataType on root ContentPage.");
            Assert.That(dataTemplates, Is.Not.Empty);
            foreach (var template in dataTemplates)
            {
                Assert.That(template.Attribute(xNs + "DataType")?.Value, Is.Not.Null.And.Not.Empty,
                    "Every DataTemplate in ComparePage.xaml must specify x:DataType.");
            }

            Assert.That(bannedEmojiPattern.IsMatch(xaml), Is.False, "ComparePage.xaml must not contain emoji icons.");
            Assert.That(bannedEmojiPattern.IsMatch(codeBehind), Is.False, "ComparePage.xaml.cs must not contain emoji icons.");
            Assert.That(bannedEmojiPattern.IsMatch(matrixBuilder), Is.False, "CompareMatrixViewBuilder.cs must not contain emoji icons.");
            Assert.That(bannedEmojiPattern.IsMatch(pageModel), Is.False, "ComparePageModel.cs must not contain emoji icons.");

            // Touch targets >= 48 dp (ui-ux-spec §7, AGENTS.md §6)
            Assert.That(xaml, Does.Contain("WidthRequest=\"48\""));
            Assert.That(xaml, Does.Contain("HeightRequest=\"48\""));
            Assert.That(xaml, Does.Contain("ButtonHeight=\"48\""));
            Assert.That(matrixBuilder, Does.Contain("WidthRequest = 48"));
            Assert.That(matrixBuilder, Does.Contain("HeightRequest = 48"));

            // Sprint 2 Defect D6: lifecycle uses OnAppearing/OnDisappearing instead of Unloaded detaching forever
            Assert.That(codeBehind, Does.Contain("OnDisappearing"));
            Assert.That(codeBehind, Does.Not.Contain("Unloaded += OnPageUnloaded"));
        });
    }

    [Test]
    public void CompareLocalizationKeys_ExistInBothEnglishAndVietnameseWithMatchingPlaceholders()
    {
        // US15 / AGENTS.md §6: every Compare_* resource key exists in both en-US and vi-VN with identical format slots.
        var repoRoot = FindRepoRoot();
        var enResx = XDocument.Load(Path.Combine(repoRoot, "RoomToRentRadar", "Resources", "Strings", "AppResources.resx"));
        var viResx = XDocument.Load(Path.Combine(repoRoot, "RoomToRentRadar", "Resources", "Strings", "AppResources.vi.resx"));

        Dictionary<string, string> ReadCompareKeys(XDocument resx) => resx.Root!
            .Elements("data")
            .Select(e => (Key: e.Attribute("name")?.Value, Value: e.Element("value")?.Value ?? string.Empty))
            .Where(pair => pair.Key is not null && pair.Key.StartsWith("Compare_", StringComparison.Ordinal))
            .ToDictionary(pair => pair.Key!, pair => pair.Value, StringComparer.Ordinal);

        var enKeys = ReadCompareKeys(enResx);
        var viKeys = ReadCompareKeys(viResx);
        var placeholderRegex = new Regex(@"\{\d+\}", RegexOptions.CultureInvariant);

        Assert.That(enKeys, Is.Not.Empty);
        Assert.Multiple(() =>
        {
            Assert.That(viKeys.Keys, Is.EquivalentTo(enKeys.Keys), "Compare_* keys must match 1:1 between en-US and vi-VN.");
            foreach (var (key, enValue) in enKeys)
            {
                Assert.That(enValue, Is.Not.Empty, $"en-US value for {key} cannot be empty.");
                Assert.That(viKeys[key], Is.Not.Empty, $"vi-VN value for {key} cannot be empty.");

                var enSlots = placeholderRegex.Matches(enValue).Select(m => m.Value).Distinct().OrderBy(s => s).ToArray();
                var viSlots = placeholderRegex.Matches(viKeys[key]).Select(m => m.Value).Distinct().OrderBy(s => s).ToArray();
                Assert.That(viSlots, Is.EqualTo(enSlots), $"Format placeholders mismatch for localization key '{key}'.");
            }
        });
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RoomToRentRadar.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root containing RoomToRentRadar.slnx.");
    }
}
