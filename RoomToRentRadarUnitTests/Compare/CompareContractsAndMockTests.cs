using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Client.Adapters;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Abstractions.Rooms;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Client.Adapters.Mocks;
using RoomToRentRadar.Client.Adapters.Mocks.SampleData;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Pages.Controls.Cards.Models;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadarUnitTests.Compare.Fixtures;

namespace RoomToRentRadarUnitTests.Compare;

/// <summary>
/// US10 / T10.2 foundation coverage for the Compare contracts, <see cref="MockRoomGateway.CompareRoomsAsync"/>,
/// EN/VI localization keys, and <see cref="MainLandingPageModel"/> compare tray wiring already present on <c>develop2</c>.
/// </summary>
[TestFixture]
public class CompareContractsAndMockTests
{
    private static readonly CultureInfo En = new("en-US");
    private static readonly CultureInfo Vi = new("vi-VN");

    private readonly MockRoomGateway _mockGateway = new();

    [SetUp]
    public void SetUp() => LocalizedStrings.Instance.SetCulture(En);

    [TearDown]
    public void TearDown() => LocalizedStrings.Instance.SetCulture(En);

    // ---------------------------------------------------------------------
    // Shared DTO & OpenAPI contract surface
    // ---------------------------------------------------------------------

    [Test]
    public void ComparisonDto_JsonRoundTrip_PreservesCamelCaseStringEnumsAndUnavailableStatus()
    {
        const string json = """
        {
          "campusId": "TNUE",
          "rooms": [
            {
              "id": "cmp-1",
              "title": "Available Studio",
              "coverThumbUrl": "http://localhost/media/rooms/cmp-1/cover-t.jpg",
              "status": "Available",
              "monthlyRentVnd": 2500000,
              "depositVnd": 2500000,
              "areaM2": 25.5,
              "roomType": "MiniApartment",
              "distanceKm": 0.8,
              "amenities": ["Wifi", "AirConditioner", "PrivateBathroom"],
              "safetyScore": 4,
              "isSafetyVerified": true,
              "estimatedMonthlyTotalVnd": 3000000
            },
            {
              "id": "cmp-2",
              "title": "Rented Boarding Room",
              "coverThumbUrl": null,
              "status": "Rented",
              "monthlyRentVnd": 1500000,
              "depositVnd": 1500000,
              "areaM2": 18.0,
              "roomType": "BoardingRoom",
              "distanceKm": 1.4,
              "amenities": ["Wifi"],
              "safetyScore": 2,
              "isSafetyVerified": false,
              "estimatedMonthlyTotalVnd": 1950000
            }
          ]
        }
        """;

        var deserialized = JsonSerializer.Deserialize<ComparisonDto>(json, ApiResponseReader.JsonOptions);
        Assert.That(deserialized, Is.Not.Null);

        var reserialized = JsonSerializer.Serialize(deserialized, ApiResponseReader.JsonOptions);
        using var doc = JsonDocument.Parse(reserialized);
        var secondRoom = doc.RootElement.GetProperty("rooms")[1];

        Assert.Multiple(() =>
        {
            Assert.That(deserialized!.CampusId, Is.EqualTo("TNUE"));
            Assert.That(deserialized.Rooms, Has.Count.EqualTo(2));
            Assert.That(deserialized.Rooms[0].CoverThumbUrl, Is.EqualTo("http://localhost/media/rooms/cmp-1/cover-t.jpg"));
            Assert.That(deserialized.Rooms[0].RoomType, Is.EqualTo(RoomType.MiniApartment));
            Assert.That(deserialized.Rooms[0].Amenities, Is.EqualTo(new[] { Amenity.Wifi, Amenity.AirConditioner, Amenity.PrivateBathroom }));
            Assert.That(deserialized.Rooms[0].SafetyScore, Is.EqualTo(4));
            Assert.That(deserialized.Rooms[0].IsSafetyVerified, Is.True);
            Assert.That(deserialized.Rooms[1].CoverThumbUrl, Is.Null);
            Assert.That(deserialized.Rooms[1].Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(deserialized.Rooms[1].IsSafetyVerified, Is.False);
            Assert.That(deserialized.Rooms[0].ValueMetrics, Is.Null);
            Assert.That(deserialized.Rooms[1].ValueMetrics, Is.Null);
            Assert.That(secondRoom.GetProperty("status").GetString(), Is.EqualTo("Rented"));
            Assert.That(secondRoom.GetProperty("roomType").GetString(), Is.EqualTo("BoardingRoom"));
            Assert.That(secondRoom.GetProperty("amenities")[0].GetString(), Is.EqualTo("Wifi"));
        });
    }

    [Test]
    public void ComparisonDto_WithValueMetrics_JsonRoundTrip_PreservesNestedBreakdownCamelCaseAndNulls()
    {
        // BR-CPR-04 additive contract: nested valueMetrics/monthlyCostBreakdown survive camelCase JSON with
        // string enums, null estimates (undeclared/unusable) and Included water preserved as 0.
        // Room A: unusable area sentinel -> per-m² metrics null; water undeclared -> estimatedWaterVnd null.
        var unusableAreaMetrics = new CompareRoomValueMetricsDto(
            RentPerM2Vnd: null,
            EstimatedMonthlyCostPerM2Vnd: null,
            EstimatedMoveInCostVnd: 4_000_000,
            MonthlyCostBreakdown: new MonthlyCostBreakdownDto(
                MonthlyRentVnd: 2_000_000,
                ElectricityPriceVndPerKwh: 3_500,
                AssumedElectricityKwh: 100,
                EstimatedElectricityVnd: 350_000,
                WaterPriceVnd: null,
                WaterPriceUnit: WaterPriceUnit.PerCubicMeter,
                AssumedWaterCubicMeters: 4,
                EstimatedWaterVnd: null,
                InternetFeeVnd: 100_000,
                ParkingFeeVnd: 50_000,
                OtherFeesNote: null,
                HasOtherFeesNote: false,
                IsUtilityPricingComplete: false,
                EstimatedMonthlyTotalVnd: 2_500_000));
        // Room B: Included water is declared but free -> estimatedWaterVnd 0 and a trimmed other-fees note.
        var includedWaterMetrics = new CompareRoomValueMetricsDto(
            RentPerM2Vnd: 80_000,
            EstimatedMonthlyCostPerM2Vnd: 108_667,
            EstimatedMoveInCostVnd: 2_400_000,
            MonthlyCostBreakdown: new MonthlyCostBreakdownDto(
                MonthlyRentVnd: 1_200_000,
                ElectricityPriceVndPerKwh: 3_500,
                AssumedElectricityKwh: 100,
                EstimatedElectricityVnd: 350_000,
                WaterPriceVnd: 100_000,
                WaterPriceUnit: WaterPriceUnit.Included,
                AssumedWaterCubicMeters: 4,
                EstimatedWaterVnd: 0,
                InternetFeeVnd: 80_000,
                ParkingFeeVnd: 0,
                OtherFeesNote: "Phí rác 20k",
                HasOtherFeesNote: true,
                IsUtilityPricingComplete: true,
                EstimatedMonthlyTotalVnd: 1_630_000));

        var original = new ComparisonDto("ICTU",
        [
            new CompareRoomDto(
                "cmp-a", "Undeclared Water Room", null, ListingStatus.Available,
                2_000_000, 2_000_000, 22, RoomType.BoardingRoom, 0.8, [Amenity.Wifi], 3, true, 2_500_000,
                unusableAreaMetrics),
            new CompareRoomDto(
                "cmp-b", "Included Water Room", "http://localhost/media/rooms/cmp-b/cover-t.jpg", ListingStatus.Rented,
                1_200_000, 1_200_000, 15, RoomType.MiniApartment, 1.2, [Amenity.Wifi, Amenity.AirConditioner], 2, false, 1_630_000,
                includedWaterMetrics)
        ]);

        var json = JsonSerializer.Serialize(original, ApiResponseReader.JsonOptions);

        Assert.Multiple(() =>
        {
            Assert.That(json, Does.Contain("\"valueMetrics\""));
            Assert.That(json, Does.Contain("\"rentPerM2Vnd\""));
            Assert.That(json, Does.Contain("\"monthlyCostBreakdown\""));
            Assert.That(json, Does.Contain("\"isUtilityPricingComplete\""));
            Assert.That(json, Does.Contain("\"hasOtherFeesNote\""));
            Assert.That(json, Does.Contain("\"waterPriceUnit\":\"Included\""));
            Assert.That(json, Does.Contain("\"rentPerM2Vnd\":null"));
            Assert.That(json, Does.Contain("\"estimatedWaterVnd\":null"));
        });

        var deserialized = JsonSerializer.Deserialize<ComparisonDto>(json, ApiResponseReader.JsonOptions);

        Assert.That(deserialized, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(deserialized!.CampusId, Is.EqualTo(original.CampusId));
            Assert.That(deserialized.Rooms, Has.Count.EqualTo(2));
            Assert.That(deserialized.Rooms[0].Id, Is.EqualTo("cmp-a"));
            Assert.That(deserialized.Rooms[1].Id, Is.EqualTo("cmp-b"));
            Assert.That(deserialized.Rooms[0].ValueMetrics, Is.EqualTo(original.Rooms[0].ValueMetrics));
            Assert.That(deserialized.Rooms[1].ValueMetrics, Is.EqualTo(original.Rooms[1].ValueMetrics));
        });
    }

    [Test]
    public void CompareGatewayAndRouteContracts_MatchOpenApiOperationIdAndShellRoute()
    {
        var method = typeof(IRoomGateway).GetMethod(nameof(IRoomGateway.CompareRoomsAsync));
        var ispMethod = typeof(IRoomComparisonGateway).GetMethod(nameof(IRoomComparisonGateway.CompareRoomsAsync));
        var operation = method?.GetCustomAttribute<ApiOperationAttribute>();

        Assert.Multiple(() =>
        {
            Assert.That(method, Is.Not.Null);
            Assert.That(ispMethod, Is.Not.Null);
            Assert.That(_mockGateway, Is.InstanceOf<IRoomComparisonGateway>());
            Assert.That(operation, Is.Not.Null);
            Assert.That(operation!.OperationId, Is.EqualTo("compareRooms"));
            Assert.That(AppRoutes.Compare, Is.EqualTo("compare"));
        });
    }

    [Test]
    public void OpenApiCompareRoomsContract_DeclaresMinTwoMaxThreeIdsAndBadRequestResponse()
    {
        // docs/api/openapi.yaml (compareRooms) & BR-CPR-01: lock the 2..3 id bounds in the contract;
        // runtime 0/1/4/duplicate validation tests attach to GET /api/rooms/compare once T10.1 lands.
        var repoRoot = FindRepoRoot();
        var openApiYaml = File.ReadAllText(Path.Combine(repoRoot, "docs", "api", "openapi.yaml"));
        var compareBlock = Regex.Match(
            openApiYaml,
            @"/api/rooms/compare:(?<body>[\s\S]*?)\r?\n  /api/rooms/\{roomId\}:",
            RegexOptions.CultureInvariant);

        Assert.That(compareBlock.Success, Is.True, "Expected /api/rooms/compare operation in docs/api/openapi.yaml.");
        var body = compareBlock.Groups["body"].Value;

        Assert.Multiple(() =>
        {
            Assert.That(body, Does.Contain("operationId: compareRooms"));
            Assert.That(body, Does.Contain("minItems: 2"));
            Assert.That(body, Does.Contain("maxItems: 3"));
            Assert.That(body, Does.Contain("'400': { $ref: '#/components/responses/BadRequest' }"));
        });
    }

    // ---------------------------------------------------------------------
    // MockRoomGateway.CompareRoomsAsync cross-checked against CompareOracle
    // ---------------------------------------------------------------------

    [Test]
    public async Task MockCompareRoomsAsync_ThreeSeedRooms_PreservesOrderAndMatchesCompareOracle()
    {
        var requestedIds = new[] { "seed-thinh-dan", "seed-z115", "seed-thao-nguyen" };
        var ictu = CompareDatasetSeeder.Campus("ICTU");

        var comparison = await _mockGateway.CompareRoomsAsync(requestedIds);

        Assert.That(comparison.CampusId, Is.EqualTo("ICTU"));
        Assert.That(comparison.Rooms.Select(r => r.Id).ToArray(), Is.EqualTo(requestedIds));

        foreach (var dto in comparison.Rooms)
        {
            var sample = SampleRooms.Find(dto.Id)!;
            var expectedDistance = CompareOracle.CalculateDistanceKm(sample.Latitude, sample.Longitude, ictu);
            var expectedEstimatedTotal = CompareOracle.CalculateEstimatedMonthlyTotalVnd(
                sample.MonthlyRentVnd,
                sample.ElectricityPriceVndPerKwh,
                sample.WaterPriceVnd,
                sample.WaterPriceUnit,
                sample.InternetFeeVnd,
                sample.ParkingFeeVnd);
            var expectedSafetyScore = sample.IsSafetyVerified ? 3 : 1;
            var expectedAmenities = ExpectedMockAmenities(sample.Furnishing);

            // BR-CPR-04 golden values, pre-computed from the single BR-LST-03 formula.
            var (goldenRentPerM2, goldenCostPerM2, goldenMoveIn, goldenEstimatedWater, goldenTotal, goldenComplete, goldenHasNote) =
                dto.Id switch
                {
                    "seed-thao-nguyen" => (80_000L, 112_000L, 2_400_000L, (long?)50_000L, 1_680_000L, true, true),
                    "seed-z115" => (83_333L, 114_444L, 3_000_000L, (long?)60_000L, 2_060_000L, true, true),
                    "seed-thinh-dan" => (100_000L, 114_286L, 7_000_000L, (long?)0L, 4_000_000L, true, false),
                    _ => throw new AssertionException($"No golden value metrics for '{dto.Id}'.")
                };

            Assert.Multiple(() =>
            {
                Assert.That(dto.Title, Is.EqualTo(sample.Title));
                Assert.That(dto.MonthlyRentVnd, Is.EqualTo(sample.MonthlyRentVnd));
                Assert.That(dto.DepositVnd, Is.EqualTo(sample.DepositVnd));
                Assert.That(dto.AreaM2, Is.EqualTo(sample.AreaM2));
                Assert.That(dto.RoomType, Is.EqualTo(sample.RoomType));
                Assert.That(dto.DistanceKm, Is.EqualTo(expectedDistance));
                Assert.That(dto.EstimatedMonthlyTotalVnd, Is.EqualTo(expectedEstimatedTotal));
                Assert.That(dto.SafetyScore, Is.EqualTo(expectedSafetyScore));
                Assert.That(dto.IsSafetyVerified, Is.EqualTo(sample.IsSafetyVerified));
                Assert.That(dto.Amenities, Is.EqualTo(expectedAmenities));
                Assert.That(dto.ValueMetrics, Is.Not.Null);
                Assert.That(dto.ValueMetrics!.RentPerM2Vnd, Is.EqualTo(goldenRentPerM2));
                Assert.That(dto.ValueMetrics.EstimatedMonthlyCostPerM2Vnd, Is.EqualTo(goldenCostPerM2));
                Assert.That(dto.ValueMetrics.EstimatedMoveInCostVnd, Is.EqualTo(goldenMoveIn));
                Assert.That(dto.ValueMetrics.MonthlyCostBreakdown.EstimatedWaterVnd, Is.EqualTo(goldenEstimatedWater));
                Assert.That(dto.ValueMetrics.MonthlyCostBreakdown.EstimatedMonthlyTotalVnd, Is.EqualTo(goldenTotal));
                Assert.That(dto.ValueMetrics.MonthlyCostBreakdown.EstimatedMonthlyTotalVnd, Is.EqualTo(dto.EstimatedMonthlyTotalVnd));
                Assert.That(dto.ValueMetrics.MonthlyCostBreakdown.IsUtilityPricingComplete, Is.EqualTo(goldenComplete));
                Assert.That(dto.ValueMetrics.MonthlyCostBreakdown.HasOtherFeesNote, Is.EqualTo(goldenHasNote));
            });
        }

        // Cross-check Best Value evaluation on the returned 3 seed rooms (US10 AC2 / BR-CPR-02).
        var bestValue = CompareOracle.EvaluateBestValue(comparison.Rooms);
        Assert.Multiple(() =>
        {
            Assert.That(bestValue.WinningRoomIds(CompareBestValueRow.MonthlyRent, comparison.Rooms), Is.EqualTo(new[] { "seed-thao-nguyen" }));
            Assert.That(bestValue.WinningRoomIds(CompareBestValueRow.Deposit, comparison.Rooms), Is.EqualTo(new[] { "seed-thao-nguyen" }));
            Assert.That(bestValue.WinningRoomIds(CompareBestValueRow.Area, comparison.Rooms), Is.EqualTo(new[] { "seed-thinh-dan" }));
            Assert.That(bestValue.WinningRoomIds(CompareBestValueRow.Distance, comparison.Rooms), Is.EqualTo(new[] { "seed-z115" }));
            Assert.That(bestValue.WinningRoomIds(CompareBestValueRow.SafetyScore, comparison.Rooms), Is.EqualTo(new[] { "seed-thinh-dan", "seed-z115" }));
            Assert.That(bestValue.WinningRoomIds(CompareBestValueRow.EstimatedMonthlyTotal, comparison.Rooms), Is.EqualTo(new[] { "seed-thao-nguyen" }));
        });
    }

    [Test]
    public async Task MockCompareRoomsAsync_ExplicitCampusTnue_RecalculatesDistancesForTnue()
    {
        var requestedIds = new[] { "seed-z115", "seed-tan-thinh" };
        var tnue = CompareDatasetSeeder.Campus("TNUE");

        var comparison = await _mockGateway.CompareRoomsAsync(requestedIds, campusId: "TNUE");

        Assert.That(comparison.CampusId, Is.EqualTo("TNUE"));
        foreach (var dto in comparison.Rooms)
        {
            var sample = SampleRooms.Find(dto.Id)!;
            Assert.That(dto.DistanceKm, Is.EqualTo(CompareOracle.CalculateDistanceKm(sample.Latitude, sample.Longitude, tnue)));
        }
    }

    [Test]
    public async Task MockCompareRoomsAsync_NullInvalidCountBlankOrDuplicateIds_ThrowsExpectedException()
    {
        // GUARDRAILS §1.5.5 & AGENTS.md §6: runtime 0/1/4/blank/duplicate id boundaries + unknown room/campus.
        await Assert.ThatAsync(
            async () => await _mockGateway.CompareRoomsAsync(null!),
            Throws.TypeOf<ArgumentNullException>());

        var invalidIdSets = new IReadOnlyList<string>[]
        {
            [],
            ["seed-z115"],
            ["seed-z115", "seed-tan-thinh", "seed-thao-nguyen", "seed-thinh-dan"],
            ["seed-z115", "seed-z115"],
            ["seed-z115", " seed-z115 ", "seed-tan-thinh"],
            ["seed-z115", "   "]
        };

        foreach (var invalidIds in invalidIdSets)
        {
            await Assert.ThatAsync(
                async () => await _mockGateway.CompareRoomsAsync(invalidIds),
                Throws.TypeOf<ApiException>()
                    .With.Property(nameof(ApiException.StatusCode)).EqualTo(HttpStatusCode.BadRequest)
                    .And.Property(nameof(ApiException.ErrorCode)).EqualTo(ProblemCodes.ValidationFailed));
        }

        await Assert.ThatAsync(
            async () => await _mockGateway.CompareRoomsAsync(["seed-z115", "does-not-exist"]),
            Throws.TypeOf<ApiException>()
                .With.Property(nameof(ApiException.StatusCode)).EqualTo(HttpStatusCode.NotFound)
                .And.Property(nameof(ApiException.ErrorCode)).EqualTo(ProblemCodes.RoomNotFound));

        await Assert.ThatAsync(
            async () => await _mockGateway.CompareRoomsAsync(["seed-z115", "seed-tan-thinh"], campusId: "UNKNOWN"),
            Throws.TypeOf<ApiException>()
                .With.Property(nameof(ApiException.StatusCode)).EqualTo(HttpStatusCode.BadRequest)
                .And.Property(nameof(ApiException.ErrorCode)).EqualTo(ProblemCodes.CampusNotFound));
    }

    [Test]
    public async Task MockCompareRoomsAsync_IncludesRentedSeedRoomWithUnavailableStatus()
    {
        // UC-13 A2: MockRoomGateway includes seed-da-thue with ListingStatus.Rented.
        var comparison = await _mockGateway.CompareRoomsAsync(["seed-z115", "seed-da-thue"]);

        Assert.Multiple(() =>
        {
            Assert.That(comparison.Rooms, Has.Count.EqualTo(2));
            Assert.That(comparison.Rooms[0].Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(comparison.Rooms[1].Id, Is.EqualTo("seed-da-thue"));
            Assert.That(comparison.Rooms[1].Status, Is.EqualTo(ListingStatus.Rented));
        });
    }

    [Test]
    public async Task CompareRoomsAsync_MockAndRealHttpGateway_MatchOnSeedScalarFieldsAndErrors()
    {
        // Parity between MockRoomGateway and real HttpRoomGateway -> WebApplicationFactory<Program> (demo seed on).
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(webHost =>
        {
            webHost.UseEnvironment("Development");
            webHost.UseSetting("DatabaseProvider", "Sqlite");
            webHost.UseSetting("Sqlite:ConnectionString", "Data Source=:memory:");
            webHost.UseSetting("Sqlite:SeedDemoRooms", "true");
            webHost.UseSetting("Sqlite:SeedExtendedDemoData", "false");
            webHost.UseSetting("DemoData:SeedPhotos", "false");
            webHost.UseSetting("Jwt:SigningKey", CompareTestFactory.JwtSigningKey);
            webHost.UseSetting("Jwt:Issuer", CompareTestFactory.JwtIssuer);
            webHost.UseSetting("Jwt:Audience", CompareTestFactory.JwtAudience);
            webHost.UseSetting("Routing:OpenRouteServiceApiKey", "test-ors-api-key");
        });

        var services = new ServiceCollection();
        services.AddSingleton<ISessionStore>(new InMemorySessionStore());
        services.ConfigureHttpClientDefaults(builder =>
            builder.ConfigurePrimaryHttpMessageHandler(() => factory.Server.CreateHandler()));
        services.AddClientAdapters(new ApiOptions { BaseUrl = new Uri("http://localhost") });
        using var provider = services.BuildServiceProvider();
        var httpGateway = provider.GetRequiredService<IRoomComparisonGateway>();

        var ids = new[] { "seed-thinh-dan", "seed-z115", "seed-thao-nguyen" };
        var mockIctu = await _mockGateway.CompareRoomsAsync(ids);
        var realIctu = await httpGateway.CompareRoomsAsync(ids);
        var mockTnue = await _mockGateway.CompareRoomsAsync(ids, "TNUE");
        var realTnue = await httpGateway.CompareRoomsAsync(ids, "TNUE");

        Assert.Multiple(() =>
        {
            Assert.That(realIctu.CampusId, Is.EqualTo(mockIctu.CampusId));
            Assert.That(realTnue.CampusId, Is.EqualTo(mockTnue.CampusId));
            Assert.That(realIctu.Rooms.Select(r => r.Id), Is.EqualTo(mockIctu.Rooms.Select(r => r.Id)));
            Assert.That(realIctu.Rooms.Select(r => r.MonthlyRentVnd), Is.EqualTo(mockIctu.Rooms.Select(r => r.MonthlyRentVnd)));
            Assert.That(realIctu.Rooms.Select(r => r.DepositVnd), Is.EqualTo(mockIctu.Rooms.Select(r => r.DepositVnd)));
            Assert.That(realIctu.Rooms.Select(r => r.AreaM2), Is.EqualTo(mockIctu.Rooms.Select(r => r.AreaM2)));
            Assert.That(realIctu.Rooms.Select(r => r.RoomType), Is.EqualTo(mockIctu.Rooms.Select(r => r.RoomType)));
            Assert.That(realIctu.Rooms.Select(r => r.DistanceKm), Is.EqualTo(mockIctu.Rooms.Select(r => r.DistanceKm)));
            Assert.That(realIctu.Rooms.Select(r => r.EstimatedMonthlyTotalVnd), Is.EqualTo(mockIctu.Rooms.Select(r => r.EstimatedMonthlyTotalVnd)));
            Assert.That(realTnue.Rooms.Select(r => r.DistanceKm), Is.EqualTo(mockTnue.Rooms.Select(r => r.DistanceKm)));
            // BR-CPR-04: the full additive value-metrics block must be identical on mock and real API too.
            Assert.That(realIctu.Rooms.Select(r => r.ValueMetrics), Is.EqualTo(mockIctu.Rooms.Select(r => r.ValueMetrics)));
            Assert.That(realTnue.Rooms.Select(r => r.ValueMetrics), Is.EqualTo(mockTnue.Rooms.Select(r => r.ValueMetrics)));
        });

        // BR-CPR-04 parity for the Rented demo row: the live API seeds seed-da-thue (RoomSeedData), the mock mirrors it.
        var rentedIds = new[] { "seed-z115", "seed-da-thue" };
        var mockRented = await _mockGateway.CompareRoomsAsync(rentedIds);
        var realRented = await httpGateway.CompareRoomsAsync(rentedIds);
        Assert.Multiple(() =>
        {
            Assert.That(realRented.Rooms.Select(r => r.Status), Is.EqualTo(mockRented.Rooms.Select(r => r.Status)));
            Assert.That(realRented.Rooms.Select(r => r.ValueMetrics), Is.EqualTo(mockRented.Rooms.Select(r => r.ValueMetrics)));
        });

        // Error contract parity on 0/1/4/duplicate ids, unknown campus, and missing room.
        foreach (var badIds in new IReadOnlyList<string>[] { ["seed-z115"], ["seed-z115", "seed-z115"], ["seed-z115", "seed-tan-thinh", "seed-thao-nguyen", "seed-thinh-dan"] })
        {
            await Assert.ThatAsync(
                async () => await httpGateway.CompareRoomsAsync(badIds),
                Throws.TypeOf<ApiException>()
                    .With.Property(nameof(ApiException.StatusCode)).EqualTo(HttpStatusCode.BadRequest)
                    .And.Property(nameof(ApiException.ErrorCode)).EqualTo(ProblemCodes.ValidationFailed));
        }

        await Assert.ThatAsync(
            async () => await httpGateway.CompareRoomsAsync(["seed-z115", "seed-tan-thinh"], "NO_CAMPUS"),
            Throws.TypeOf<ApiException>()
                .With.Property(nameof(ApiException.StatusCode)).EqualTo(HttpStatusCode.BadRequest)
                .And.Property(nameof(ApiException.ErrorCode)).EqualTo(ProblemCodes.CampusNotFound));

        await Assert.ThatAsync(
            async () => await httpGateway.CompareRoomsAsync(["seed-z115", "does-not-exist"]),
            Throws.TypeOf<ApiException>()
                .With.Property(nameof(ApiException.StatusCode)).EqualTo(HttpStatusCode.NotFound)
                .And.Property(nameof(ApiException.ErrorCode)).EqualTo(ProblemCodes.RoomNotFound));
    }

    private static IReadOnlyList<Amenity> ExpectedMockAmenities(Furnishing furnishing)
    {
        var amenities = new List<Amenity>
        {
            Amenity.Wifi, Amenity.Bed, Amenity.Wardrobe, Amenity.Desk, Amenity.Window, Amenity.MotorbikeParking
        };

        if (furnishing == Furnishing.Full)
        {
            amenities.AddRange([Amenity.AirConditioner, Amenity.WaterHeater, Amenity.Fridge]);
        }

        return amenities;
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

    // ---------------------------------------------------------------------
    // Localization (US15) & Existing Explore Compare Tray (MainLandingPageModel)
    // ---------------------------------------------------------------------

    [Test]
    public async Task ExploreCompareTray_GuestCountVisibilityLocalizationAndNavigation_WorkWithoutSignIn()
    {
        var roomGateway = Substitute.For<IRoomGateway>();
        var navigation = Substitute.For<INavigationService>();
        var pageModel = new MainLandingPageModel(roomGateway, navigation);

        Assert.Multiple(() =>
        {
            Assert.That(pageModel.CompareCount, Is.EqualTo(0));
            Assert.That(pageModel.HasCompareSelection, Is.False);
            Assert.That(pageModel.CompareNowText, Is.EqualTo("Compare now"));
        });

        pageModel.CompareCount = 2;
        Assert.Multiple(() =>
        {
            Assert.That(pageModel.HasCompareSelection, Is.True);
            Assert.That(pageModel.CompareCountText, Is.EqualTo("Compare (2)"));
        });

        // Switch runtime language EN -> VI (US15) and confirm Compare labels re-evaluate immediately.
        LocalizedStrings.Instance.SetCulture(Vi);
        pageModel.CompareCount = 3;

        Assert.Multiple(() =>
        {
            Assert.That(pageModel.CompareCountText, Is.EqualTo("So sánh (3)"));
            Assert.That(pageModel.CompareNowText, Is.EqualTo("So sánh ngay"));
        });

        // BR-AUTH-07: opening Compare works for guests without invoking RequireSignInAsync.
        await pageModel.OpenCompareCommand.ExecuteAsync(null);
        await navigation.Received(1).GoToAsync(AppRoutes.Compare);
        await navigation.DidNotReceive().RequireSignInAsync(Arg.Any<string>());
    }

    [Test]
    public void RoomCardDisplayModel_CompareButtonLabel_FollowsActiveLanguage()
    {
        var card = new RoomCardDisplayModel
        {
            Id = "seed-z115",
            Title = "Phòng trọ Sinh viên Z115",
            PricePerMonth = 1_500_000m,
            AreaSquareMeters = 18,
            DistanceMeters = 300,
            RoomType = RoomType.BoardingRoom,
            CampusName = "ICTU"
        };

        var enText = card.CompareText;
        LocalizedStrings.Instance.SetCulture(Vi);
        var viText = card.CompareText;

        Assert.Multiple(() =>
        {
            Assert.That(enText, Is.EqualTo("Compare"));
            Assert.That(viText, Is.EqualTo("So sánh"));
        });
    }
}
