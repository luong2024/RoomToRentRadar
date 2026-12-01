using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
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
            Assert.That(secondRoom.GetProperty("status").GetString(), Is.EqualTo("Rented"));
            Assert.That(secondRoom.GetProperty("roomType").GetString(), Is.EqualTo("BoardingRoom"));
            Assert.That(secondRoom.GetProperty("amenities")[0].GetString(), Is.EqualTo("Wifi"));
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
    public async Task MockCompareRoomsAsync_NullRoomIdsUnknownRoomOrUnknownCampus_ThrowsExpectedException()
    {
        // GUARDRAILS §1.5.5 & AGENTS.md §6: async exception assertions must be awaited in a public async Task test.
        await Assert.ThatAsync(
            async () => await _mockGateway.CompareRoomsAsync(null!),
            Throws.TypeOf<ArgumentNullException>());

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
