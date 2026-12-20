using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Client.Adapters;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Abstractions.Rooms;
using RoomToRentRadar.Client.Adapters.Caching;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Client.Adapters.Mocks;
using RoomToRentRadar.Client.Adapters.Session;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Campuses;
using RoomToRentRadar.Ports.Contracts.Responses.Photos;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadarUnitTests.ClientAdapters.Caching;

[TestFixture]
public class OfflineCacheDiAndCampusTests
{
    private string _tempDir = null!;
    private string _dbPath = null!;

    [OneTimeSetUp]
    public void InitSqlite() => SQLitePCL.Batteries_V2.Init();

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "rtr-di-cache-" + Guid.NewGuid().ToString("N"));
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
    public async Task AddOfflineCache_UseMocksFalse_ResolvesAll5RoomInterfacesCampusAndReadersWithSingleRequestPerLoad()
    {
        var stub = new StubHttpMessageHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/rooms")
            {
                return JsonResponse(HttpStatusCode.OK, CreatePage("r1"));
            }

            if (req.RequestUri.AbsolutePath.StartsWith("/api/rooms/", StringComparison.Ordinal))
            {
                return JsonResponse(HttpStatusCode.OK, CreateDetail("r1"));
            }

            if (req.RequestUri.AbsolutePath == "/api/campuses")
            {
                return JsonResponse(HttpStatusCode.OK, new List<CampusDto> { new("ICTU", "ICTU", "ICTU", 21.5851, 105.8066, true) });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var options = new ApiOptions { UseMocks = false };
        var services = new ServiceCollection();
        services.AddSingleton<ISessionStore>(new InMemorySessionStore());
        services.ConfigureHttpClientDefaults(b => b.ConfigurePrimaryHttpMessageHandler(() => stub));
        services.AddClientAdapters(options);
        services.AddOfflineCache(options, new CacheOptions(_dbPath));

        using var provider = services.BuildServiceProvider();

        Assert.Multiple(() =>
        {
            Assert.That(provider.GetRequiredService<IRoomGateway>(), Is.InstanceOf<CachedRoomGateway>());
            Assert.That(provider.GetRequiredService<IRoomSearchGateway>(), Is.InstanceOf<CachedRoomGateway>());
            Assert.That(provider.GetRequiredService<IRoomDetailGateway>(), Is.InstanceOf<CachedRoomGateway>());
            Assert.That(provider.GetRequiredService<IRoomComparisonGateway>(), Is.InstanceOf<CachedRoomGateway>());
            Assert.That(provider.GetRequiredService<IRoomTravelTimesGateway>(), Is.InstanceOf<CachedRoomGateway>());
            Assert.That(provider.GetRequiredService<ICachedRoomReader>(), Is.InstanceOf<CachedRoomGateway>());
            Assert.That(provider.GetRequiredService<ICampusGateway>(), Is.InstanceOf<CachedCampusGateway>());
            Assert.That(provider.GetRequiredService<ICachedCampusReader>(), Is.InstanceOf<CachedCampusGateway>());
            Assert.That(provider.GetRequiredService<IFavouriteGateway>(), Is.InstanceOf<CachedFavouriteGateway>());
            Assert.That(provider.GetRequiredService<ICachedFavouritesReader>(), Is.InstanceOf<CachedFavouriteGateway>());
            Assert.That(provider.GetRequiredService<IPendingOperationQueue>(), Is.InstanceOf<SqlitePendingOperationQueue>());
            Assert.That(provider.GetRequiredService<IPendingOperationReplayer>(), Is.InstanceOf<PendingOperationReplayer>());
        });

        await provider.GetRequiredService<IRoomSearchGateway>().SearchRoomsAsync(new RoomSearchRequest());
        await provider.GetRequiredService<IRoomDetailGateway>().GetRoomDetailAsync("r1", "ICTU");
        await provider.GetRequiredService<ICampusGateway>().ListCampusesAsync();

        Assert.That(stub.CountForPath("/api/rooms"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/rooms/r1"), Is.EqualTo(1));
        Assert.That(stub.CountForPath("/api/campuses"), Is.EqualTo(1));
    }

    [Test]
    public void AddOfflineCache_UseMocksTrue_DoesNotDecorateMockGateways()
    {
        var options = new ApiOptions { UseMocks = true };
        var services = new ServiceCollection();
        services.AddSingleton<ISessionStore>(new InMemorySessionStore());
        services.AddClientAdapters(options, isDebugBuild: true);
        services.AddOfflineCache(options, new CacheOptions(_dbPath));

        using var provider = services.BuildServiceProvider();

        Assert.Multiple(() =>
        {
            Assert.That(provider.GetRequiredService<IRoomGateway>(), Is.InstanceOf<MockRoomGateway>());
            Assert.That(provider.GetRequiredService<IRoomSearchGateway>(), Is.InstanceOf<MockRoomGateway>());
            Assert.That(provider.GetRequiredService<IRoomDetailGateway>(), Is.InstanceOf<MockRoomGateway>());
            Assert.That(provider.GetRequiredService<IRoomComparisonGateway>(), Is.InstanceOf<MockRoomGateway>());
            Assert.That(provider.GetRequiredService<IRoomTravelTimesGateway>(), Is.InstanceOf<MockRoomGateway>());
            Assert.That(provider.GetRequiredService<ICampusGateway>(), Is.InstanceOf<MockCampusGateway>());
        });
    }

    [Test]
    public async Task CampusSelectionService_ReadsFromDiskCacheBeforeNetworkUnlessForced()
    {
        var store = new SqliteCacheStore(new CacheOptions(_dbPath), TimeProvider.System);
        var networkCalls = 0;
        var stub = new StubHttpMessageHandler(_ =>
        {
            networkCalls++;
            return JsonResponse(HttpStatusCode.OK, new List<CampusDto>
            {
                new("ICTU", "ĐH CNTT&TT", "ICTU", 21.5851, 105.8066, true),
                new("TUMP", "ĐH Y Dược", "TUMP", 21.59, 105.81, false)
            });
        });

        var httpCampus = new HttpCampusGateway(new HttpClient(stub) { BaseAddress = new Uri("http://localhost") });
        var cachedCampus = new CachedCampusGateway(httpCampus, store);

        // Cold startup populates disk cache once
        var initial = await cachedCampus.ListCampusesAsync();
        Assert.That(initial, Has.Count.EqualTo(2));
        Assert.That(networkCalls, Is.EqualTo(1));

        // Simulate app restart with new CampusSelectionService on offline network
        var offlineStub = new StubHttpMessageHandler(_ => throw new ApiException("offline", (HttpStatusCode)0, ApiErrorCodes.NetworkError, innerException: new HttpRequestException("offline")));
        var offlineHttpCampus = new HttpCampusGateway(new HttpClient(offlineStub) { BaseAddress = new Uri("http://localhost") });
        var offlineCachedCampus = new CachedCampusGateway(offlineHttpCampus, store);
        var profileGateway = new HttpProfileGateway(new HttpClient(offlineStub) { BaseAddress = new Uri("http://localhost") });
        var authGateway = new HttpAuthGateway(new HttpClient(offlineStub) { BaseAddress = new Uri("http://localhost") });

        var selectionService = new CampusSelectionService(
            offlineCachedCampus,
            profileGateway,
            authGateway,
            new InMemorySessionStore(),
            new InMemoryPreferencesStore(),
            cachedCampusReader: offlineCachedCampus);

        var campuses = await selectionService.GetCampusesAsync(forceRefresh: false);
        Assert.That(campuses, Has.Count.EqualTo(2));
        Assert.That(selectionService.SelectedCampus?.ShortName, Is.EqualTo("ICTU"));
        Assert.That(offlineStub.Requests, Is.Empty);

        await Assert.ThatAsync(
            async () => await selectionService.GetCampusesAsync(forceRefresh: true),
            Throws.TypeOf<ApiException>());
        Assert.That(offlineStub.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task AddClientAdaptersAndOfflineCache_HttpRoomGateway401_RefreshesTokenExactlyOnce()
    {
        var refreshSequence = 0;
        var stub = new StubHttpMessageHandler(req =>
        {
            var path = req.RequestUri?.AbsolutePath ?? string.Empty;
            if (path == "/api/auth/refresh")
            {
                refreshSequence++;
                var profile = new UserProfileDto(
                    "u1", "student@ictu.edu.vn", "Student", "Student", "Local", null, null, true, DateTime.UtcNow);
                var tokens = new AuthTokensDto(
                    $"access-{refreshSequence}",
                    $"refresh-{refreshSequence}",
                    DateTime.UtcNow.AddMinutes(30),
                    DateTime.UtcNow.AddDays(7),
                    profile);
                return JsonResponse(HttpStatusCode.OK, tokens);
            }

            return new HttpResponseMessage(HttpStatusCode.Unauthorized)
            {
                Content = new StringContent(
                    """{"title":"Unauthorized","status":401,"errorCode":"UNAUTHORIZED"}""",
                    Encoding.UTF8,
                    "application/problem+json")
            };
        });

        var store = new InMemorySessionStore();
        var initialProfile = new UserProfileDto(
            "u1", "student@ictu.edu.vn", "Student", "Student", "Local", null, null, true, DateTime.UtcNow);
        await store.SaveSessionAsync(new AuthTokensDto(
            "access-0", "refresh-0", DateTime.UtcNow.AddMinutes(30), DateTime.UtcNow.AddDays(7), initialProfile));

        var options = new ApiOptions { UseMocks = false };
        var services = new ServiceCollection();
        services.AddSingleton<ISessionStore>(store);
        services.ConfigureHttpClientDefaults(b => b.ConfigurePrimaryHttpMessageHandler(() => stub));
        services.AddClientAdapters(options);
        services.AddOfflineCache(options, new CacheOptions(_dbPath));

        using var provider = services.BuildServiceProvider();

        await Assert.ThatAsync(
            async () => await provider.GetRequiredService<IRoomSearchGateway>().SearchRoomsAsync(new RoomSearchRequest()),
            Throws.TypeOf<ApiException>().With.Property(nameof(ApiException.StatusCode)).EqualTo(HttpStatusCode.Unauthorized));

        Assert.Multiple(() =>
        {
            Assert.That(stub.CountForPath("/api/auth/refresh"), Is.EqualTo(1));
            Assert.That(stub.CountForPath("/api/rooms"), Is.EqualTo(2));
        });
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, object body) =>
        new(status)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(body, ApiResponseReader.JsonOptions),
                Encoding.UTF8,
                "application/json")
        };

    private static PagedResult<RoomCardDto> CreatePage(string roomId) => new(
        [
            new RoomCardDto(
                roomId, "Room " + roomId, 1_500_000, 18, RoomType.BoardingRoom, 0.5, true,
                ListingStatus.Available, null, 21.5851, 105.8066,
                new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), false)
        ],
        1, 1, 20);

    private static RoomDetailDto CreateDetail(string id) => new(
        Id: id,
        Title: "Room " + id,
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
        DistanceKm: 0.5,
        Utilities: new UtilitiesView(3500, 50000, WaterPriceUnit.PerPerson, 0, null, null, 1_750_000),
        Amenities: [Amenity.Wifi],
        Safety: new SafetyDto(4, false, []),
        HouseRules: null,
        Photos: Array.Empty<PhotoDto>(),
        Landlord: new LandlordContactDto("l1", "Seed Landlord", true, new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), null, null),
        IsFavourite: false,
        PublishedAtUtc: new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc),
        LastUpdatedAtUtc: new DateTime(2026, 11, 2, 0, 0, 0, DateTimeKind.Utc));
}
