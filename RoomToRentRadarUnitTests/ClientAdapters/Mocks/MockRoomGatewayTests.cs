using System.Net;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Mocks;
using RoomToRentRadar.Datastore.Sqlite.Seed;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadarUnitTests.ClientAdapters.Mocks;

/// <summary>
/// T00.14 Phase 8 (AC-4): MockRoomGateway reproduces the seed rooms and the search semantics of
/// SearchRoomsUseCase (filters, four sorts, paging, campus origin, problem error codes) deterministically.
/// </summary>
[TestFixture]
public class MockRoomGatewayTests
{
    private const double IctuLatitude = 21.5851;
    private const double IctuLongitude = 105.8066;
    private const double TnueLatitude = 21.59861;
    private const double TnueLongitude = 105.82163;

    private static readonly string[] DistanceOrder =
        ["seed-z115", "seed-thao-nguyen", "seed-tan-thinh", "seed-thinh-dan", "seed-ktx-32"];

    private readonly MockRoomGateway _gateway = new();

    [Test]
    public async Task SearchRoomsAsync_DefaultRequest_Returns5RoomsOrderedByDistance()
    {
        var result = await _gateway.SearchRoomsAsync(new RoomSearchRequest());

        Assert.That(result.TotalCount, Is.EqualTo(5));
        Assert.That(result.Items.Select(c => c.Id).ToList(), Is.EqualTo(DistanceOrder));
        foreach (var card in result.Items)
        {
            Assert.Multiple(() =>
            {
                Assert.That(card.DistanceKm, Is.EqualTo(
                    HaversineDistanceCalculator.CalculateDistanceKm(IctuLatitude, IctuLongitude, card.Latitude, card.Longitude)));
                Assert.That(card.IsVerified, Is.True);
                Assert.That(card.Status, Is.EqualTo(ListingStatus.Available));
                Assert.That(card.CoverThumbUrl, Is.Null);
                Assert.That(card.IsFavourite, Is.False);
            });
        }
    }

    [Test]
    public async Task SearchRoomsAsync_PriceAsc_OrdersByRentAscending()
    {
        var result = await _gateway.SearchRoomsAsync(new RoomSearchRequest(Sort: "price_asc"));

        Assert.That(result.Items.Select(c => c.Id).ToList(), Is.EqualTo(new[]
        {
            "seed-thao-nguyen", "seed-z115", "seed-ktx-32", "seed-tan-thinh", "seed-thinh-dan"
        }));
    }

    [Test]
    public async Task SearchRoomsAsync_PriceDesc_OrdersByRentDescending()
    {
        var result = await _gateway.SearchRoomsAsync(new RoomSearchRequest(Sort: "price_desc"));

        Assert.That(result.Items.Select(c => c.Id).ToList(), Is.EqualTo(new[]
        {
            "seed-thinh-dan", "seed-tan-thinh", "seed-ktx-32", "seed-z115", "seed-thao-nguyen"
        }));
    }

    [Test]
    public async Task SearchRoomsAsync_Newest_OrdersByPublishedAtDescending()
    {
        var result = await _gateway.SearchRoomsAsync(new RoomSearchRequest(Sort: "newest"));

        Assert.That(result.Items.Select(c => c.Id).ToList(), Is.EqualTo(new[]
        {
            "seed-ktx-32", "seed-thinh-dan", "seed-thao-nguyen", "seed-tan-thinh", "seed-z115"
        }));
    }

    [Test]
    public async Task SearchRoomsAsync_RoomTypeFilter_ReturnsOnlyMatchingType()
    {
        var result = await _gateway.SearchRoomsAsync(new RoomSearchRequest(RoomTypes: new[] { RoomType.BoardingRoom }));

        Assert.That(result.TotalCount, Is.EqualTo(2));
        Assert.That(result.Items.Select(c => c.Id).ToList(), Is.EqualTo(new[] { "seed-z115", "seed-thao-nguyen" }));
        Assert.That(result.Items.All(c => c.RoomType == RoomType.BoardingRoom), Is.True);
    }

    [Test]
    public async Task SearchRoomsAsync_RentRangeFilter_AppliesInclusiveBounds()
    {
        var result = await _gateway.SearchRoomsAsync(new RoomSearchRequest(MinRentVnd: 1_500_000, MaxRentVnd: 2_800_000));

        Assert.That(result.Items.Select(c => c.Id).ToList(), Is.EqualTo(new[] { "seed-z115", "seed-tan-thinh", "seed-ktx-32" }));
    }

    [Test]
    public async Task SearchRoomsAsync_AreaRangeFilter_AppliesInclusiveBounds()
    {
        var result = await _gateway.SearchRoomsAsync(new RoomSearchRequest(MinAreaM2: 18, MaxAreaM2: 28));

        Assert.That(result.Items.Select(c => c.Id).ToList(), Is.EqualTo(new[] { "seed-z115", "seed-tan-thinh", "seed-ktx-32" }));
    }

    [Test]
    public async Task SearchRoomsAsync_MaxDistanceFilter_CutsByExactDistance()
    {
        var result = await _gateway.SearchRoomsAsync(new RoomSearchRequest(MaxDistanceKm: 1.0));

        Assert.That(result.TotalCount, Is.EqualTo(3));
        Assert.That(result.Items.Select(c => c.Id).ToList(), Is.EqualTo(new[] { "seed-z115", "seed-thao-nguyen", "seed-tan-thinh" }));
        Assert.That(result.Items.All(c => c.DistanceKm <= 1.0), Is.True);
    }

    [Test]
    public async Task SearchRoomsAsync_Paging_ReturnsCorrectPageAndTotals()
    {
        var result = await _gateway.SearchRoomsAsync(new RoomSearchRequest(PageNumber: 2, PageSize: 2));

        Assert.Multiple(() =>
        {
            Assert.That(result.Items.Select(c => c.Id).ToList(), Is.EqualTo(new[] { "seed-tan-thinh", "seed-thinh-dan" }));
            Assert.That(result.TotalCount, Is.EqualTo(5));
            Assert.That(result.TotalPages, Is.EqualTo(3));
            Assert.That(result.PageNumber, Is.EqualTo(2));
            Assert.That(result.PageSize, Is.EqualTo(2));
            Assert.That(result.HasPreviousPage, Is.True);
            Assert.That(result.HasNextPage, Is.True);
        });
    }

    [Test]
    public async Task SearchRoomsAsync_TnueCampus_ChangesDistanceKm()
    {
        var result = await _gateway.SearchRoomsAsync(new RoomSearchRequest(CampusId: "TNUE"));

        Assert.That(result.TotalCount, Is.EqualTo(5));
        foreach (var card in result.Items)
        {
            var expected = HaversineDistanceCalculator.CalculateDistanceKm(TnueLatitude, TnueLongitude, card.Latitude, card.Longitude);
            Assert.That(card.DistanceKm, Is.EqualTo(expected), card.Id);
            Assert.That(card.DistanceKm, Is.Not.EqualTo(
                HaversineDistanceCalculator.CalculateDistanceKm(IctuLatitude, IctuLongitude, card.Latitude, card.Longitude)), card.Id);
        }
    }

    [Test]
    public async Task SearchRoomsAsync_UnknownCampus_ThrowsApiExceptionCampusNotFound()
    {
        await Assert.ThatAsync(
            async () => await _gateway.SearchRoomsAsync(new RoomSearchRequest(CampusId: "NOPE")),
            Throws.TypeOf<ApiException>()
                .With.Property(nameof(ApiException.StatusCode)).EqualTo(HttpStatusCode.BadRequest)
                .And.Property(nameof(ApiException.ErrorCode)).EqualTo(ProblemCodes.CampusNotFound));
    }

    [Test]
    public async Task SearchRoomsAsync_UnknownSort_ThrowsApiExceptionInvalidSortOption()
    {
        await Assert.ThatAsync(
            async () => await _gateway.SearchRoomsAsync(new RoomSearchRequest(Sort: "bogus")),
            Throws.TypeOf<ApiException>()
                .With.Property(nameof(ApiException.StatusCode)).EqualTo(HttpStatusCode.BadRequest)
                .And.Property(nameof(ApiException.ErrorCode)).EqualTo(ProblemCodes.InvalidSortOption));
    }

    [Test]
    public async Task SearchRoomsAsync_EmptySort_ThrowsApiExceptionInvalidSortOption()
    {
        // Ruling 21: only null means the default; a present-but-empty sort is rejected like on the server.
        await Assert.ThatAsync(
            async () => await _gateway.SearchRoomsAsync(new RoomSearchRequest(Sort: "")),
            Throws.TypeOf<ApiException>()
                .With.Property(nameof(ApiException.StatusCode)).EqualTo(HttpStatusCode.BadRequest)
                .And.Property(nameof(ApiException.ErrorCode)).EqualTo(ProblemCodes.InvalidSortOption));
    }

    [Test]
    public async Task SearchRoomsAsync_TwoCalls_ReturnIdenticalResults()
    {
        var first = await _gateway.SearchRoomsAsync(new RoomSearchRequest());
        var second = await _gateway.SearchRoomsAsync(new RoomSearchRequest());

        Assert.That(second.Items, Is.EqualTo(first.Items));
        Assert.That(second.TotalCount, Is.EqualTo(first.TotalCount));
    }

    [Test]
    public async Task SearchRoomsInAreaAsync_PolygonContainingRooms_ReturnsThoseRooms()
    {
        var polygon = new[]
        {
            new GeoPointDto(21.575, 105.795),
            new GeoPointDto(21.595, 105.795),
            new GeoPointDto(21.595, 105.815),
            new GeoPointDto(21.575, 105.815)
        };
        var request = new AreaSearchRequest("ICTU", null, null, null, null, null, null, "distance", polygon);

        var result = await _gateway.SearchRoomsInAreaAsync(request);

        Assert.That(result.TotalCount, Is.EqualTo(3));
        Assert.That(result.Truncated, Is.False);
        Assert.That(result.Items.Select(c => c.Id).ToList(), Is.EqualTo(new[] { "seed-z115", "seed-thao-nguyen", "seed-tan-thinh" }));
    }

    [Test]
    public async Task GetRoomDetailAsync_SeedRoom_ReturnsDetailMatchingSeed()
    {
        var seed = RoomSeedData.CreateRooms().Single(r => r.Id == "seed-z115");

        var detail = await _gateway.GetRoomDetailAsync("seed-z115");

        Assert.Multiple(() =>
        {
            Assert.That(detail.Id, Is.EqualTo(seed.Id));
            Assert.That(detail.Title, Is.EqualTo(seed.Title));
            Assert.That(detail.Description, Is.EqualTo(seed.Description));
            Assert.That(detail.Address.Ward, Is.EqualTo(seed.Ward));
            Assert.That(detail.Address.District, Is.EqualTo(seed.District));
            Assert.That(detail.Address.AddressLine, Is.EqualTo(seed.AddressLine));
            Assert.That(detail.MonthlyRentVnd, Is.EqualTo(seed.MonthlyRentVnd));
            Assert.That(detail.AreaM2, Is.EqualTo(seed.AreaM2));
            Assert.That(detail.RoomType, Is.EqualTo(seed.RoomType));
            Assert.That(detail.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(detail.IsVerified, Is.True);
            Assert.That(detail.DistanceKm, Is.EqualTo(
                HaversineDistanceCalculator.CalculateDistanceKm(IctuLatitude, IctuLongitude, seed.Latitude, seed.Longitude)));
            Assert.That(detail.Photos, Has.Count.EqualTo(3));
            Assert.That(detail.HouseRules, Is.Not.Null);
            Assert.That(detail.Safety.Score, Is.EqualTo(3));
            Assert.That(detail.Safety.Features, Has.Count.EqualTo(3));
            Assert.That(detail.Utilities.EstimatedMonthlyTotalVnd, Is.EqualTo(2_060_000L));
            Assert.That(detail.Landlord.Id, Is.EqualTo("seed-landlord"));
            Assert.That(detail.PublishedAtUtc, Is.EqualTo(seed.PublishedAtUtc));
        });
    }

    [Test]
    public async Task GetRoomDetailAsync_SeedRooms_FollowsBrLst03EstimatedMonthlyFormula()
    {
        var perPerson = await _gateway.GetRoomDetailAsync("seed-z115");
        var perM3 = await _gateway.GetRoomDetailAsync("seed-tan-thinh");
        var included = await _gateway.GetRoomDetailAsync("seed-thinh-dan");

        Assert.Multiple(() =>
        {
            Assert.That(perPerson.Utilities.EstimatedMonthlyTotalVnd, Is.EqualTo(2_060_000L));
            Assert.That(perM3.Utilities.EstimatedMonthlyTotalVnd, Is.EqualTo(3_450_000L));
            Assert.That(included.Utilities.EstimatedMonthlyTotalVnd, Is.EqualTo(4_000_000L));
        });
    }

    [Test]
    public async Task GetRoomDetailAsync_SeedRentedRoom_ReturnsRentedStatusAndSimilarRooms()
    {
        var seed = RoomSeedData.CreateRooms().Single(r => r.Id == "seed-da-thue");

        var detail = await _gateway.GetRoomDetailAsync("seed-da-thue");
        var similar = await _gateway.GetSimilarRoomsAsync("seed-da-thue");

        Assert.Multiple(() =>
        {
            Assert.That(detail.Id, Is.EqualTo(seed.Id));
            Assert.That(detail.Title, Is.EqualTo(seed.Title));
            Assert.That(detail.Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(detail.MonthlyRentVnd, Is.EqualTo(seed.MonthlyRentVnd));
            Assert.That(similar, Is.Not.Empty);
            Assert.That(similar.All(c => c.Status == ListingStatus.Available), Is.True);
        });
    }

    [Test]
    public async Task GetRoomDetailAsync_UnknownRoom_ThrowsApiExceptionRoomNotFound()
    {
        await Assert.ThatAsync(
            async () => await _gateway.GetRoomDetailAsync("does-not-exist"),
            Throws.TypeOf<ApiException>()
                .With.Property(nameof(ApiException.StatusCode)).EqualTo(HttpStatusCode.NotFound)
                .And.Property(nameof(ApiException.ErrorCode)).EqualTo(ProblemCodes.RoomNotFound));
    }

    [Test]
    public async Task GetSimilarRoomsAsync_SeedRoom_ExcludesSelfAndPrefersSameType()
    {
        var similar = await _gateway.GetSimilarRoomsAsync("seed-z115");

        Assert.That(similar.Select(c => c.Id), Does.Not.Contain("seed-z115"));
        Assert.That(similar[0].Id, Is.EqualTo("seed-thao-nguyen")); // the other BoardingRoom
        Assert.That(similar.All(c => c.Id != "seed-z115"), Is.True);
    }

    [Test]
    public async Task GetSimilarRoomsAsync_UnknownRoom_ThrowsApiExceptionRoomNotFound()
    {
        await Assert.ThatAsync(
            async () => await _gateway.GetSimilarRoomsAsync("does-not-exist"),
            Throws.TypeOf<ApiException>()
                .With.Property(nameof(ApiException.StatusCode)).EqualTo(HttpStatusCode.NotFound)
                .And.Property(nameof(ApiException.ErrorCode)).EqualTo(ProblemCodes.RoomNotFound));
    }

    [Test]
    public async Task CompareRoomsAsync_SeedRooms_ReturnsComparisonForRequestedIds()
    {
        var comparison = await _gateway.CompareRoomsAsync(new[] { "seed-z115", "seed-ktx-32" });

        Assert.That(comparison.CampusId, Is.EqualTo("ICTU"));
        Assert.That(comparison.Rooms.Select(r => r.Id).ToList(), Is.EqualTo(new[] { "seed-z115", "seed-ktx-32" }));
        Assert.That(comparison.Rooms[0].MonthlyRentVnd, Is.EqualTo(1_500_000L));
        Assert.That(comparison.Rooms[1].MonthlyRentVnd, Is.EqualTo(2_000_000L));
    }

    [Test]
    public async Task CompareRoomsAsync_UnknownRoom_ThrowsApiExceptionRoomNotFound()
    {
        await Assert.ThatAsync(
            async () => await _gateway.CompareRoomsAsync(new[] { "seed-z115", "does-not-exist" }),
            Throws.TypeOf<ApiException>()
                .With.Property(nameof(ApiException.StatusCode)).EqualTo(HttpStatusCode.NotFound)
                .And.Property(nameof(ApiException.ErrorCode)).EqualTo(ProblemCodes.RoomNotFound));
    }

    [TestCaseSource(nameof(InvalidCompareIdSets))]
    public async Task CompareRoomsAsync_InvalidCountOrDuplicates_ThrowsValidationFailed(string[] ids)
    {
        await Assert.ThatAsync(
            async () => await _gateway.CompareRoomsAsync(ids),
            Throws.TypeOf<ApiException>()
                .With.Property(nameof(ApiException.StatusCode)).EqualTo(HttpStatusCode.BadRequest)
                .And.Property(nameof(ApiException.ErrorCode)).EqualTo(ProblemCodes.ValidationFailed));
    }

    private static IEnumerable<TestCaseData> InvalidCompareIdSets()
    {
        yield return new TestCaseData(new object[] { new[] { "seed-z115" } }).SetName("MockCompare_OneId");
        yield return new TestCaseData(new object[] { new[] { "seed-z115", "seed-ktx-32", "seed-z115-2", "seed-z115-3" } }).SetName("MockCompare_FourIds");
        yield return new TestCaseData(new object[] { new[] { "seed-z115", "seed-z115" } }).SetName("MockCompare_DuplicateId");
    }

    [Test]
    public async Task CompareRoomsAsync_IncludesRentedSeedRoomWithRentedStatus()
    {
        var comparison = await _gateway.CompareRoomsAsync(new[] { "seed-z115", "seed-da-thue" });

        Assert.That(comparison.Rooms[0].Status, Is.EqualTo(ListingStatus.Available));
        Assert.That(comparison.Rooms[1].Status, Is.EqualTo(ListingStatus.Rented));
    }

    [Test]
    public async Task GetRoomTravelTimesAsync_SeedRoom_ReturnsAllThreeModesMatchingSpec()
    {
        var travel = await _gateway.GetRoomTravelTimesAsync("seed-z115");

        Assert.Multiple(() =>
        {
            Assert.That(travel.CampusId, Is.EqualTo("ICTU"));
            Assert.That(travel.IsFallback, Is.False);
            Assert.That(travel.StraightLineDistanceKm, Is.EqualTo(
                HaversineDistanceCalculator.CalculateDistanceKm(IctuLatitude, IctuLongitude, 21.5875, 105.8080)));
            Assert.That(travel.Items, Has.Count.EqualTo(3));

            var motorbike = travel.Items[0];
            var bus = travel.Items[1];
            var walking = travel.Items[2];

            Assert.That(motorbike.Mode, Is.EqualTo(TravelMode.Motorbike));
            Assert.That(motorbike.IsEstimate, Is.False);
            Assert.That(motorbike.DistanceMeters, Is.GreaterThan(0));
            Assert.That(motorbike.DurationSeconds, Is.GreaterThan(0));

            Assert.That(bus.Mode, Is.EqualTo(TravelMode.Bus));
            Assert.That(bus.IsEstimate, Is.True);
            Assert.That(bus.DistanceMeters, Is.EqualTo(motorbike.DistanceMeters));
            Assert.That(bus.DurationSeconds, Is.EqualTo(
                (int)Math.Round(motorbike.DurationSeconds * 1.6, MidpointRounding.AwayFromZero) + 600));

            Assert.That(walking.Mode, Is.EqualTo(TravelMode.Walking));
            Assert.That(walking.IsEstimate, Is.False);
            Assert.That(walking.DistanceMeters, Is.GreaterThan(0));
            Assert.That(walking.DurationSeconds, Is.GreaterThan(0));
        });
    }

    [Test]
    public async Task GetRoomTravelTimesAsync_WithCampusId_UsesRequestedCampus()
    {
        var travel = await _gateway.GetRoomTravelTimesAsync("seed-z115", "TNUE");

        Assert.Multiple(() =>
        {
            Assert.That(travel.CampusId, Is.EqualTo("TNUE"));
            Assert.That(travel.IsFallback, Is.False);
            Assert.That(travel.StraightLineDistanceKm, Is.EqualTo(
                HaversineDistanceCalculator.CalculateDistanceKm(TnueLatitude, TnueLongitude, 21.5875, 105.8080)));
            Assert.That(travel.Items, Has.Count.EqualTo(3));
        });
    }

    [Test]
    public async Task GetRoomTravelTimesAsync_UnknownRoom_ThrowsApiExceptionRoomNotFound()
    {
        await Assert.ThatAsync(
            async () => await _gateway.GetRoomTravelTimesAsync("does-not-exist"),
            Throws.TypeOf<ApiException>()
                .With.Property(nameof(ApiException.StatusCode)).EqualTo(HttpStatusCode.NotFound)
                .And.Property(nameof(ApiException.ErrorCode)).EqualTo(ProblemCodes.RoomNotFound));
    }

    [TestCase("")]
    [TestCase("   ")]
    public async Task GetRoomTravelTimesAsync_BlankRoomId_ThrowsArgumentException(string blankRoomId)
    {
        await Assert.ThatAsync(
            async () => await _gateway.GetRoomTravelTimesAsync(blankRoomId),
            Throws.InstanceOf<ArgumentException>());
    }
}