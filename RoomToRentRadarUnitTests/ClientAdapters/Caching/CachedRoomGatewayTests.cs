using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Caching;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.Photos;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadarUnitTests.ClientAdapters.Caching;

[TestFixture]
public class CachedRoomGatewayTests
{
    private string _tempDir = null!;
    private string _dbPath = null!;

    [OneTimeSetUp]
    public void InitSqlite() => SQLitePCL.Batteries_V2.Init();

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "rtr-room-gw-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "roomtorentradar-cache.db3");
    }

    [TearDown]
    public void TearDown()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Test]
    public async Task GetRoomDetailAsync_200Then304_SendsIfNoneMatchReturnsCachedAndExtendsExpiry()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        var store = new SqliteCacheStore(new CacheOptions(_dbPath), clock);
        var callCount = 0;
        var stub = new StubHttpMessageHandler(req =>
        {
            callCount++;
            if (callCount == 1)
            {
                var resp = JsonResponse(HttpStatusCode.OK, CreateDetail("room-1", "Title v1", 0.5));
                resp.Headers.TryAddWithoutValidation("ETag", "W/\"v1\"");
                return resp;
            }

            var notModified = new HttpResponseMessage(HttpStatusCode.NotModified);
            notModified.Headers.TryAddWithoutValidation("ETag", "W/\"v1\"");
            return notModified;
        });

        var gateway = CreateGateway(stub, store);

        var first = await gateway.GetRoomDetailAsync("room-1", "ICTU");
        Assert.That(first.Title, Is.EqualTo("Title v1"));

        clock.Advance(TimeSpan.FromDays(5));
        var second = await gateway.GetRoomDetailAsync("room-1", "ICTU");
        Assert.That(second.Title, Is.EqualTo("Title v1"));
        Assert.That(stub.Requests[1].Headers["If-None-Match"], Does.Contain("W/\"v1\""));

        // Advancing 3 more days makes 8 days from first fetch (expired without Touch),
        // but only 3 days from 304 Touch (still valid within 7 days).
        clock.Advance(TimeSpan.FromDays(3));
        var peeked = await gateway.PeekRoomDetailAsync("room-1", "ICTU");
        Assert.That(peeked, Is.Not.Null);
        Assert.That(peeked!.Title, Is.EqualTo("Title v1"));
    }

    [Test]
    public async Task GetRoomDetailAsync_200Updates_404Deletes_500AndNetworkErrorKeepCacheAndThrow()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        var store = new SqliteCacheStore(new CacheOptions(_dbPath), clock);
        var mode = "200-v1";
        var stub = new StubHttpMessageHandler(_ => mode switch
        {
            "200-v1" => WithEtag(JsonResponse(HttpStatusCode.OK, CreateDetail("room-1", "V1", 0.5)), "W/\"1\""),
            "200-v2" => WithEtag(JsonResponse(HttpStatusCode.OK, CreateDetail("room-1", "V2", 0.5)), "W/\"2\""),
            "500" => Problem(HttpStatusCode.InternalServerError, ProblemCodes.InternalError),
            "net" => throw new ApiException("Network down", (HttpStatusCode)0, ApiErrorCodes.NetworkError, innerException: new HttpRequestException("offline")),
            "404" => Problem(HttpStatusCode.NotFound, ProblemCodes.RoomNotFound),
            _ => throw new InvalidOperationException()
        });

        var gateway = CreateGateway(stub, store);

        await gateway.GetRoomDetailAsync("room-1", "ICTU");
        Assert.That((await gateway.PeekRoomDetailAsync("room-1", "ICTU"))?.Title, Is.EqualTo("V1"));

        mode = "200-v2";
        var updated = await gateway.GetRoomDetailAsync("room-1", "ICTU");
        Assert.That(updated.Title, Is.EqualTo("V2"));
        Assert.That((await gateway.PeekRoomDetailAsync("room-1", "ICTU"))?.Title, Is.EqualTo("V2"));

        mode = "500";
        await Assert.ThatAsync(
            async () => await gateway.GetRoomDetailAsync("room-1", "ICTU"),
            Throws.TypeOf<ApiException>().With.Property(nameof(ApiException.StatusCode)).EqualTo(HttpStatusCode.InternalServerError));
        Assert.That((await gateway.PeekRoomDetailAsync("room-1", "ICTU"))?.Title, Is.EqualTo("V2"));

        mode = "net";
        await Assert.ThatAsync(
            async () => await gateway.GetRoomDetailAsync("room-1", "ICTU"),
            Throws.TypeOf<ApiException>().With.Property(nameof(ApiException.IsNetworkError)).True);
        Assert.That((await gateway.PeekRoomDetailAsync("room-1", "ICTU"))?.Title, Is.EqualTo("V2"));

        mode = "404";
        await Assert.ThatAsync(
            async () => await gateway.GetRoomDetailAsync("room-1", "ICTU"),
            Throws.TypeOf<ApiException>().With.Property(nameof(ApiException.StatusCode)).EqualTo(HttpStatusCode.NotFound));
        Assert.That(await gateway.PeekRoomDetailAsync("room-1", "ICTU"), Is.Null);
    }

    [Test]
    public async Task SearchRoomsAsync_OnlyCachesPage1WithPageSizeGreaterThan1()
    {
        var store = new SqliteCacheStore(new CacheOptions(_dbPath), TimeProvider.System);
        var stub = new StubHttpMessageHandler(_ => JsonResponse(HttpStatusCode.OK, CreatePage("r1")));
        var gateway = CreateGateway(stub, store);

        var page1 = new RoomSearchRequest(CampusId: "ICTU", PageNumber: 1, PageSize: 20);
        var page2 = new RoomSearchRequest(CampusId: "ICTU", PageNumber: 2, PageSize: 20);
        var countOnly = new RoomSearchRequest(CampusId: "ICTU", PageNumber: 1, PageSize: 1);

        await gateway.SearchRoomsAsync(page1);
        await gateway.SearchRoomsAsync(page2);
        await gateway.SearchRoomsAsync(countOnly);

        Assert.That((await gateway.PeekFirstPageAsync(page1))?.Items.Single().Id, Is.EqualTo("r1"));
        Assert.That(await gateway.PeekFirstPageAsync(page2), Is.Null);
        Assert.That(await gateway.PeekFirstPageAsync(countOnly), Is.Null);
    }

    [Test]
    public async Task GetRoomDetailAsync_SameRoomDifferentCampuses_CachedSeparately()
    {
        var store = new SqliteCacheStore(new CacheOptions(_dbPath), TimeProvider.System);
        var stub = new StubHttpMessageHandler(req =>
        {
            var isTnu = req.RequestUri!.Query.Contains("TNU", StringComparison.Ordinal);
            var distance = isTnu ? 3.4 : 0.6;
            var etag = isTnu ? "W/\"tnu\"" : "W/\"ictu\"";
            return WithEtag(JsonResponse(HttpStatusCode.OK, CreateDetail("room-shared", "Shared", distance)), etag);
        });
        var gateway = CreateGateway(stub, store);

        var ictu = await gateway.GetRoomDetailAsync("room-shared", "ICTU");
        var tnu = await gateway.GetRoomDetailAsync("room-shared", "TNU");

        Assert.That(ictu.DistanceKm, Is.EqualTo(0.6));
        Assert.That(tnu.DistanceKm, Is.EqualTo(3.4));
        Assert.That((await gateway.PeekRoomDetailAsync("room-shared", "ICTU"))?.DistanceKm, Is.EqualTo(0.6));
        Assert.That((await gateway.PeekRoomDetailAsync("room-shared", "TNU"))?.DistanceKm, Is.EqualTo(3.4));
    }

    private static CachedRoomGateway CreateGateway(StubHttpMessageHandler stub, SqliteCacheStore store)
    {
        var http = new HttpRoomGateway(new HttpClient(stub) { BaseAddress = new Uri("http://localhost") });
        return new CachedRoomGateway(http, store, http);
    }

    private static HttpResponseMessage WithEtag(HttpResponseMessage response, string etag)
    {
        response.Headers.TryAddWithoutValidation("ETag", etag);
        return response;
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, object body) =>
        new(status)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(body, ApiResponseReader.JsonOptions),
                Encoding.UTF8,
                "application/json")
        };

    private static HttpResponseMessage Problem(HttpStatusCode status, string errorCode) =>
        new(status)
        {
            Content = new StringContent(
                $$"""{"title":"Error","status":{{(int)status}},"errorCode":"{{errorCode}}"}""",
                Encoding.UTF8,
                "application/problem+json")
        };

    private static PagedResult<RoomCardDto> CreatePage(string roomId) => new(
        [
            new RoomCardDto(
                roomId, "Room " + roomId, 1_500_000, 18, RoomType.BoardingRoom, 0.5, true,
                ListingStatus.Available, null, 21.5851, 105.8066,
                new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), false)
        ],
        1, 1, 20);

    private static RoomDetailDto CreateDetail(string id, string title, double distanceKm) => new(
        Id: id,
        Title: title,
        Description: "Nice room",
        RoomType: RoomType.BoardingRoom,
        Status: ListingStatus.Available,
        IsVerified: true,
        MonthlyRentVnd: 1_500_000,
        DepositVnd: 1_500_000,
        AreaM2: 18,
        MaxOccupants: 2,
        Furnishing: Furnishing.Full,
        AvailableFrom: new DateOnly(2026, 12, 1),
        Address: new AddressDto("Ngõ Z115", "Quyết Thắng", "Thái Nguyên"),
        Location: new GeoPointDto(21.5851, 105.8066),
        DistanceKm: distanceKm,
        Utilities: new UtilitiesView(3500, 50000, WaterPriceUnit.PerPerson, 0, null, null, 1_750_000),
        Amenities: [Amenity.Wifi],
        Safety: new SafetyDto(4, false, []),
        HouseRules: null,
        Photos: Array.Empty<PhotoDto>(),
        Landlord: new LandlordContactDto("l1", "Seed Landlord", true, new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), null, null),
        IsFavourite: false,
        PublishedAtUtc: new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc),
        LastUpdatedAtUtc: new DateTime(2026, 11, 2, 0, 0, 0, DateTimeKind.Utc));

    private sealed class FakeTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;
        public override DateTimeOffset GetUtcNow() => _utcNow;
        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }
}
