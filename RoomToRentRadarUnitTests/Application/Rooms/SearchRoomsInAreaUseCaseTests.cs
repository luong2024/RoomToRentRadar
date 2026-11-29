using RoomToRentRadar.Application.UseCases.Rooms;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Application.Rooms;

/// <summary>
/// UC-06 (Draw an area on the map) / <c>operationId: searchRoomsInArea</c> /
/// BR-SRCH-01, -03, -04, -07 and BR-LST-06.
/// </summary>
[TestFixture]
public class SearchRoomsInAreaUseCaseTests
{
    private static readonly Campus Ictu = new(
        "ICTU", "Trường Đại học Công nghệ Thông tin và Truyền thông", "ICTU", 21.5851, 105.8066, isDefault: true, sortOrder: 1);

    /// <summary>A square of about 2.2 x 2.1 km around ICTU.</summary>
    private static readonly GeoPointDto[] Square =
    [
        new(21.575, 105.795), new(21.575, 105.815), new(21.595, 105.815), new(21.595, 105.795)
    ];

    // Distances from ICTU: z115 0.3 km, thao-nguyen 0.7 km, tan-thinh 0.9 km.
    private static readonly RoomSearchCandidate Z115 = Room("z115", 21.5875, 105.8080, rent: 1_500_000L);
    private static readonly RoomSearchCandidate ThaoNguyen = Room("thao-nguyen", 21.5900, 105.8020, rent: 1_200_000L);
    private static readonly RoomSearchCandidate TanThinh =
        Room("tan-thinh", 21.5790, 105.8120, rent: 2_800_000L, type: RoomType.MiniApartment);

    private ICampusRepository _campusRepository = null!;
    private IRoomSearchReadModel _readModel = null!;
    private IPhotoStoragePort _photoStorage = null!;
    private SearchRoomsInAreaUseCase _sut = null!;
    private RoomSearchQueryFilter? _capturedFilter;

    [SetUp]
    public void SetUp()
    {
        _campusRepository = Substitute.For<ICampusRepository>();
        _readModel = Substitute.For<IRoomSearchReadModel>();
        _photoStorage = Substitute.For<IPhotoStoragePort>();
        _sut = new SearchRoomsInAreaUseCase(_campusRepository, _readModel, _photoStorage);
        _capturedFilter = null;

        _campusRepository.GetByIdAsync("ICTU", Arg.Any<CancellationToken>()).Returns(Ictu);
        GivenCandidates(TanThinh, Z115, ThaoNguyen);
    }

    // ----------------------------------------------------------------- prefilter

    [Test]
    public async Task ExecuteAsync_PassesFiltersAndPolygonBoundingBoxToTheReadModel()
    {
        await _sut.ExecuteAsync(Request() with
        {
            MinRentVnd = 1_000_000L,
            MaxRentVnd = 3_000_000L,
            MinAreaM2 = 10,
            MaxAreaM2 = 40,
            RoomTypes = [RoomType.BoardingRoom, RoomType.MiniApartment]
        });

        Assert.That(_capturedFilter, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(_capturedFilter!.MinRentVnd, Is.EqualTo(1_000_000L));
            Assert.That(_capturedFilter.MaxRentVnd, Is.EqualTo(3_000_000L));
            Assert.That(_capturedFilter.MinAreaM2, Is.EqualTo(10));
            Assert.That(_capturedFilter.MaxAreaM2, Is.EqualTo(40));
            Assert.That(_capturedFilter.RoomTypes, Is.EqualTo(new[] { RoomType.BoardingRoom, RoomType.MiniApartment }));
            // The box is never narrower than the polygon, and at most about 1 cm wider.
            Assert.That(_capturedFilter.MinLat, Is.LessThan(21.575).And.EqualTo(21.575).Within(1e-6));
            Assert.That(_capturedFilter.MaxLat, Is.GreaterThan(21.595).And.EqualTo(21.595).Within(1e-6));
            Assert.That(_capturedFilter.MinLng, Is.LessThan(105.795).And.EqualTo(105.795).Within(1e-6));
            Assert.That(_capturedFilter.MaxLng, Is.GreaterThan(105.815).And.EqualTo(105.815).Within(1e-6));
        });
    }

    [Test]
    public async Task ExecuteAsync_NoRoomTypes_SendsNoRoomTypeFilter()
    {
        await _sut.ExecuteAsync(Request() with { RoomTypes = [] });

        Assert.That(_capturedFilter!.RoomTypes, Is.Null);
    }

    [Test]
    public async Task ExecuteAsync_RepeatedRoomTypes_SendsEachOnce()
    {
        var repeated = Enumerable.Repeat(RoomType.BoardingRoom, 50_000).ToArray();

        await _sut.ExecuteAsync(Request() with { RoomTypes = repeated });

        Assert.That(_capturedFilter!.RoomTypes, Is.EqualTo(new[] { RoomType.BoardingRoom }));
    }

    // ----------------------------------------------------------------- matching

    [Test]
    public async Task ExecuteAsync_KeepsOnlyRoomsInsideThePolygon()
    {
        GivenCandidates(Z115, Room("thinh-dan", 21.5710, 105.8190), ThaoNguyen);

        var result = await _sut.ExecuteAsync(Request());

        Assert.Multiple(() =>
        {
            Assert.That(Ids(result), Is.EqualTo(new[] { "z115", "thao-nguyen" }));
            Assert.That(result.TotalCount, Is.EqualTo(2));
            Assert.That(result.Truncated, Is.False);
        });
    }

    [Test]
    public async Task ExecuteAsync_ConcavePolygon_ExcludesARoomInTheNotchOfTheBoundingBox()
    {
        // The square without its north-west block, which is where thao-nguyen stands.
        GeoPointDto[] notched =
        [
            new(21.575, 105.795), new(21.575, 105.815), new(21.595, 105.815),
            new(21.595, 105.805), new(21.585, 105.805), new(21.585, 105.795)
        ];

        var result = await _sut.ExecuteAsync(Request() with { Polygon = notched });

        Assert.That(Ids(result), Is.EqualTo(new[] { "z115", "tan-thinh" }));
    }

    [TestCase(ListingStatus.PendingReview)]
    [TestCase(ListingStatus.Unpublished)]
    [TestCase(ListingStatus.Suspended)]
    [TestCase(ListingStatus.Rented)]
    [TestCase(ListingStatus.Rejected)]
    public async Task ExecuteAsync_RoomNotAvailable_IsDropped(ListingStatus status)
    {
        GivenCandidates(Z115, ThaoNguyen with { Status = status });

        var result = await _sut.ExecuteAsync(Request());

        Assert.That(Ids(result), Is.EqualTo(new[] { "z115" }));
    }

    [Test]
    public async Task ExecuteAsync_UnverifiedRoom_IsDropped()
    {
        GivenCandidates(Z115, ThaoNguyen with { IsVerified = false });

        var result = await _sut.ExecuteAsync(Request());

        Assert.That(Ids(result), Is.EqualTo(new[] { "z115" }));
    }

    [Test]
    public async Task ExecuteAsync_RoomOfAnotherType_IsDropped()
    {
        var result = await _sut.ExecuteAsync(Request() with { RoomTypes = [RoomType.MiniApartment] });

        Assert.That(Ids(result), Is.EqualTo(new[] { "tan-thinh" }));
    }

    [Test]
    public async Task ExecuteAsync_MaxDistance_DropsRoomsFartherFromTheCampus()
    {
        var result = await _sut.ExecuteAsync(Request() with { MaxDistanceKm = 0.7 });

        Assert.That(Ids(result), Is.EqualTo(new[] { "z115", "thao-nguyen" }));
    }

    [Test]
    public async Task ExecuteAsync_BrokenCandidates_AreSkipped()
    {
        GivenCandidates(Z115, null!, ThaoNguyen with { Latitude = double.NaN });

        var result = await _sut.ExecuteAsync(Request());

        Assert.That(Ids(result), Is.EqualTo(new[] { "z115" }));
    }

    [Test]
    public async Task ExecuteAsync_NothingInside_ReturnsEmptyResult()
    {
        GivenCandidates();

        var result = await _sut.ExecuteAsync(Request());

        Assert.Multiple(() =>
        {
            Assert.That(result.Items, Is.Empty);
            Assert.That(result.TotalCount, Is.Zero);
            Assert.That(result.Truncated, Is.False);
        });
    }

    // ----------------------------------------------------------------- sort

    [TestCase("distance", "z115,thao-nguyen,tan-thinh")]
    [TestCase("price_asc", "thao-nguyen,z115,tan-thinh")]
    [TestCase("price_desc", "tan-thinh,z115,thao-nguyen")]
    [TestCase("  price_asc  ", "thao-nguyen,z115,tan-thinh")]
    public async Task ExecuteAsync_OrdersByTheSelectedSort(string sort, string expected)
    {
        var result = await _sut.ExecuteAsync(Request() with { Sort = sort });

        Assert.That(Ids(result), Is.EqualTo(expected.Split(',')));
    }

    [TestCase("distance")]
    [TestCase("price_asc")]
    [TestCase("price_desc")]
    public async Task ExecuteAsync_EqualKeys_AreOrderedById(string sort)
    {
        GivenCandidates(Z115 with { Id = "b" }, Z115 with { Id = "c" }, Z115 with { Id = "a" });

        var result = await _sut.ExecuteAsync(Request() with { Sort = sort });

        Assert.That(Ids(result), Is.EqualTo(new[] { "a", "b", "c" }));
    }

    [TestCase("newest")]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("DISTANCE")]
    [TestCase("area_asc")]
    [TestCase(null)]
    public async Task ExecuteAsync_SortNotAllowedForAnArea_ThrowsWithoutSearching(string? sort)
    {
        await AssertRejectedAsync(Request() with { Sort = sort! }, ProblemCodes.InvalidSortOption);
    }

    // ----------------------------------------------------------------- 200 limit

    [Test]
    public async Task ExecuteAsync_ExactlyTwoHundredMatches_IsNotTruncated()
    {
        GivenCandidates(Enumerable.Range(0, 200).Select(i => Z115 with { Id = $"room-{i:000}" }).ToArray());

        var result = await _sut.ExecuteAsync(Request());

        Assert.Multiple(() =>
        {
            Assert.That(result.Items, Has.Count.EqualTo(200));
            Assert.That(result.TotalCount, Is.EqualTo(200));
            Assert.That(result.Truncated, Is.False);
        });
    }

    [Test]
    public async Task ExecuteAsync_MoreThanTwoHundred_KeepsTheNearestBeforeSortingByPrice()
    {
        // UC-06 E2: the farthest room is cut although it is the cheapest and has the smallest id.
        var farthestAndCheapest = Room("aaa-far", 21.5945, 105.8140, rent: 100_000L);
        var near = Enumerable.Range(0, 200).Select(i => Z115 with { Id = $"room-{i:000}" });
        GivenCandidates([farthestAndCheapest, .. near]);

        var result = await _sut.ExecuteAsync(Request() with { Sort = "price_asc" });

        Assert.Multiple(() =>
        {
            Assert.That(result.Items, Has.Count.EqualTo(200));
            Assert.That(result.TotalCount, Is.EqualTo(201));
            Assert.That(result.Truncated, Is.True);
            Assert.That(Ids(result), Does.Not.Contain("aaa-far"));
        });
    }

    [Test]
    public async Task ExecuteAsync_TieAtTheLimit_CutsByIdSoTheResultIsStable()
    {
        GivenCandidates(Enumerable.Range(0, 201).Reverse().Select(i => Z115 with { Id = $"room-{i:000}" }).ToArray());

        var result = await _sut.ExecuteAsync(Request());

        Assert.Multiple(() =>
        {
            Assert.That(Ids(result).First(), Is.EqualTo("room-000"));
            Assert.That(Ids(result).Last(), Is.EqualTo("room-199"));
        });
    }

    // ----------------------------------------------------------------- card mapping

    [Test]
    public async Task ExecuteAsync_MapsTheCardWithCampusDistanceAndPublicPhotoUrl()
    {
        var published = new DateTime(2026, 11, 20, 8, 0, 0, DateTimeKind.Utc);
        GivenCandidates(ThaoNguyen with
        {
            CoverThumbPath = "rooms/thao-nguyen/cover.jpg",
            PublishedAtUtc = published,
            Furnishing = Furnishing.Basic
        });
        _photoStorage.GetPublicUrl("rooms/thao-nguyen/cover.jpg").Returns("https://api.test/media/cover.jpg");

        var result = await _sut.ExecuteAsync(Request());

        Assert.That(result.Items.Single(), Is.EqualTo(new RoomCardDto(
            Id: "thao-nguyen",
            Title: "Room thao-nguyen",
            MonthlyRentVnd: 1_200_000L,
            AreaM2: 20,
            RoomType: RoomType.BoardingRoom,
            DistanceKm: 0.7,
            IsVerified: true,
            Status: ListingStatus.Available,
            CoverThumbUrl: "https://api.test/media/cover.jpg",
            Latitude: 21.5900,
            Longitude: 105.8020,
            PublishedAtUtc: published,
            IsFavourite: false,
            Furnishing: Furnishing.Basic)));
    }

    // ----------------------------------------------------------------- invalid input

    private static IEnumerable<TestCaseData> InvalidRequests()
    {
        var valid = Request();
        yield return Case("polygon missing", valid with { Polygon = null! });
        yield return Case("point missing", valid with { Polygon = [Square[0], null!, Square[2]] });
        yield return Case("two points", valid with { Polygon = [Square[0], Square[1]] });
        yield return Case("21 points", valid with { Polygon = Enumerable.Repeat(Square[0], 21).ToArray() });
        yield return Case("latitude NaN", valid with { Polygon = [new(double.NaN, 105.8), Square[1], Square[2]] });
        yield return Case("longitude infinite", valid with { Polygon = [new(21.58, double.PositiveInfinity), Square[1], Square[2]] });
        yield return Case("crossing edges", valid with { Polygon = [Square[0], Square[2], Square[1], Square[3]] });
        yield return Case("area too large", valid with { Polygon = [new(21.0, 105.0), new(21.0, 106.0), new(22.0, 106.0)] });
        yield return Case("unknown room type", valid with { RoomTypes = [(RoomType)99] });
        yield return Case("rent min above max", valid with { MinRentVnd = 2, MaxRentVnd = 1 }, ProblemCodes.InvalidPriceRange);
        yield return Case("area NaN", valid with { MinAreaM2 = double.NaN }, ProblemCodes.InvalidAreaRange);
        yield return Case("distance zero", valid with { MaxDistanceKm = 0 }, ProblemCodes.InvalidDistanceRange);
        yield return Case("campus blank", valid with { CampusId = "  " }, ProblemCodes.CampusNotFound);

        static TestCaseData Case(string name, AreaSearchRequest request, string? code = null) =>
            new TestCaseData(request, code).SetArgDisplayNames(name);
    }

    [TestCaseSource(nameof(InvalidRequests))]
    public async Task ExecuteAsync_InvalidInput_ThrowsWithoutSearching(AreaSearchRequest request, string? expectedCode)
    {
        await AssertRejectedAsync(request, expectedCode);
    }

    [Test]
    public async Task ExecuteAsync_UnknownCampus_ThrowsCampusNotFound()
    {
        var exception = Assert.ThrowsAsync<DomainValidationException>(
            () => _sut.ExecuteAsync(Request() with { CampusId = "NOPE" }));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.CampusNotFound));
        await _readModel.DidNotReceiveWithAnyArgs().QueryCandidatesAsync(default!, default);
    }

    [Test]
    public void ExecuteAsync_HugeUnknownCampusId_IsNotEchoedInTheError()
    {
        // The audit log stores the exception message, and anyone can call this endpoint.
        var huge = new string('x', 100_000);

        var exception = Assert.ThrowsAsync<DomainValidationException>(
            () => _sut.ExecuteAsync(Request() with { CampusId = huge }));

        Assert.That(exception!.Message, Has.Length.LessThan(100));
    }

    // ----------------------------------------------------------------- helpers

    private async Task AssertRejectedAsync(AreaSearchRequest request, string? expectedCode)
    {
        var exception = Assert.ThrowsAsync<DomainValidationException>(() => _sut.ExecuteAsync(request));

        // No code means the API answers VALIDATION_FAILED (ADR-012).
        Assert.That(exception!.ErrorCode ?? ProblemCodes.ValidationFailed,
            Is.EqualTo(expectedCode ?? ProblemCodes.ValidationFailed));
        await _campusRepository.DidNotReceiveWithAnyArgs().GetByIdAsync(default!, default);
        await _readModel.DidNotReceiveWithAnyArgs().QueryCandidatesAsync(default!, default);
    }

    private void GivenCandidates(params RoomSearchCandidate[] candidates) =>
        _readModel
            .QueryCandidatesAsync(Arg.Any<RoomSearchQueryFilter>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                _capturedFilter = callInfo.Arg<RoomSearchQueryFilter>();
                return Task.FromResult<IReadOnlyList<RoomSearchCandidate>>(candidates);
            });

    private static AreaSearchRequest Request() => new(
        CampusId: "ICTU",
        MinRentVnd: null,
        MaxRentVnd: null,
        MinAreaM2: null,
        MaxAreaM2: null,
        RoomTypes: null,
        MaxDistanceKm: null,
        Sort: "distance",
        Polygon: Square);

    private static string[] Ids(AreaSearchResultDto result) => result.Items.Select(item => item.Id).ToArray();

    private static RoomSearchCandidate Room(
        string id,
        double latitude,
        double longitude,
        long rent = 2_000_000L,
        RoomType type = RoomType.BoardingRoom) => new(
            Id: id,
            Title: $"Room {id}",
            MonthlyRentVnd: rent,
            AreaM2: 20,
            RoomType: type,
            Status: ListingStatus.Available,
            IsVerified: true,
            CoverThumbPath: null,
            Latitude: latitude,
            Longitude: longitude,
            PublishedAtUtc: null);
}
