using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Caching;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Client.Adapters.Mocks;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Campuses;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadarUnitTests.ClientAdapters.Caching;

[TestFixture]
public class CacheClearingSessionStoreTests
{
    private string _tempDir = null!;
    private string _dbPath = null!;

    [OneTimeSetUp]
    public void InitSqlite() => SQLitePCL.Batteries_V2.Init();

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "rtr-session-cache-" + Guid.NewGuid().ToString("N"));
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
    public async Task SaveAndClearSession_WipesOnSignOutExpiryGuestToUserAndAccountSwitch_KeepsOnTokenRefresh()
    {
        var store = new SqliteCacheStore(new CacheOptions(_dbPath), TimeProvider.System);
        var inner = new InMemorySessionStore();
        var decoratingStore = new CacheClearingSessionStore(inner, store);

        // 1. Sign-out clears cache
        await store.SetQueryAsync("q1", CreatePage("r1"), null, store.Generation);
        await decoratingStore.ClearSessionAsync();
        Assert.That(await store.GetQueryAsync("q1"), Is.Null);

        // 2. Guest -> User A clears guest cache before saving User A tokens
        await store.SetQueryAsync("guest-q", CreatePage("r-guest"), null, store.Generation);
        Assert.That(await decoratingStore.SaveSessionAsync(Tokens("user-A", "a1")), Is.True);
        Assert.That(await store.GetQueryAsync("guest-q"), Is.Null);

        // 3. Token refresh for User A keeps cache intact
        await store.SetQueryAsync("user-a-q", CreatePage("r-a"), null, store.Generation);
        await store.SetCampusesAsync([new CampusDto("ICTU", "ICTU", "ICTU", 21.5851, 105.8066, true)], store.Generation);
        Assert.That(await decoratingStore.SaveSessionAsync(Tokens("user-A", "a2")), Is.True);
        Assert.That(await store.GetQueryAsync("user-a-q"), Is.Not.Null);
        Assert.That(await store.GetCampusesAsync(), Is.Not.Null);

        // 4. Account switch User A -> User B clears cache
        Assert.That(await decoratingStore.SaveSessionAsync(Tokens("user-B", "b1")), Is.True);
        Assert.That(await store.GetQueryAsync("user-a-q"), Is.Null);
        Assert.That(await store.GetCampusesAsync(), Is.Null);

        // 5. Session expiry (ClearSessionAsync) clears cache
        await store.SetQueryAsync("user-b-q", CreatePage("r-b"), null, store.Generation);
        await decoratingStore.ClearSessionAsync();
        Assert.That(await store.GetQueryAsync("user-b-q"), Is.Null);
    }

    [Test]
    public async Task SignOutWhileSearchIsInFlight_PreventsRepopulatingCache()
    {
        var store = new SqliteCacheStore(new CacheOptions(_dbPath), TimeProvider.System);
        var sessionStore = new CacheClearingSessionStore(new InMemorySessionStore(), store);
        await sessionStore.SaveSessionAsync(Tokens("user-A", "a1"));

        var requestStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseNetwork = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stub = new StubHttpMessageHandler(async (_, ct) =>
        {
            requestStarted.TrySetResult();
            await releaseNetwork.Task.WaitAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(CreatePage("r-late"), ApiResponseReader.JsonOptions),
                    Encoding.UTF8,
                    "application/json")
            };
        });

        var http = new HttpRoomGateway(new HttpClient(stub) { BaseAddress = new Uri("http://localhost") });
        var gateway = new CachedRoomGateway(http, store, http);
        var query = new RoomSearchRequest(CampusId: "ICTU", PageNumber: 1, PageSize: 20);

        var inFlight = gateway.SearchRoomsAsync(query);
        await requestStarted.Task;

        await sessionStore.ClearSessionAsync();
        releaseNetwork.SetResult();
        await inFlight;

        Assert.That(await gateway.PeekFirstPageAsync(query), Is.Null);
    }

    private static AuthTokensDto Tokens(string userId, string token) => new(
        "access-" + token,
        "refresh-" + token,
        DateTime.UtcNow.AddMinutes(30),
        DateTime.UtcNow.AddDays(7),
        new UserProfileDto(userId, $"{userId}@ictu.edu.vn", userId, "Student", "Local", null, null, true, DateTime.UtcNow));

    private static PagedResult<RoomCardDto> CreatePage(string roomId) => new(
        [
            new RoomCardDto(
                roomId, "Room " + roomId, 1_500_000, 18, RoomType.BoardingRoom, 0.5, true,
                ListingStatus.Available, null, 21.5851, 105.8066,
                new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), false)
        ],
        1, 1, 20);
}
