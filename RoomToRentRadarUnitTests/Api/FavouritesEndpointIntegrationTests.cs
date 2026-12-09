using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;

namespace RoomToRentRadarUnitTests.Api;

/// <summary>
/// US06 / T06.1 end-to-end integration tests for <c>/api/me/favourites</c>:
/// auth/RBAC, idempotent add/remove, account sync across sessions, live rent/status,
/// anti-IDOR isolation, and 200-item cap (<c>LIMIT_EXCEEDED</c>).
/// </summary>
[TestFixture]
public class FavouritesEndpointIntegrationTests
{
    private const string JwtSigningKey = "integration-test-signing-key-at-least-32-bytes-long!!";
    private const string Password = "StrongPass123";

    private TestEmailSenderCapture _emailCapture = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    [SetUp]
    public void SetUp()
    {
        _emailCapture = new TestEmailSenderCapture();
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(webHost =>
        {
            webHost.UseEnvironment("Development");
            webHost.UseSetting("DatabaseProvider", "Sqlite");
            webHost.UseSetting("Sqlite:ConnectionString", "Data Source=:memory:");
            webHost.UseSetting("Sqlite:SeedDemoRooms", "false");
            webHost.UseSetting("Sqlite:SeedExtendedDemoData", "false");
            webHost.UseSetting("Jwt:SigningKey", JwtSigningKey);
            webHost.UseSetting("Jwt:Issuer", "RoomToRentRadar.Api");
            webHost.UseSetting("Jwt:Audience", "RoomToRentRadar.Client");
            webHost.ConfigureServices(services => TestEmailSenderCapture.Register(services, _emailCapture));
        });
        _client = _factory.CreateClient();
    }

    [TearDown]
    public void TearDown()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Test]
    public async Task FavouritesEndpoints_AnonymousCaller_Returns401Unauthorized()
    {
        var listResp = await _client.GetAsync("/api/me/favourites");
        var putResp = await _client.PutAsync("/api/me/favourites/room-1", null);
        var delResp = await _client.DeleteAsync("/api/me/favourites/room-1");

        Assert.Multiple(() =>
        {
            Assert.That(listResp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(putResp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(delResp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        });
    }

    [Test]
    public async Task FavouritesEndpoints_LandlordRole_Returns403Forbidden()
    {
        var landlordToken = await RegisterAndGetTokenAsync("landlord-fav@example.com", UserRole.Landlord);

        var listResp = await SendAsync(HttpMethod.Get, "/api/me/favourites", landlordToken);
        var putResp = await SendAsync(HttpMethod.Put, "/api/me/favourites/room-1", landlordToken);
        var delResp = await SendAsync(HttpMethod.Delete, "/api/me/favourites/room-1", landlordToken);

        Assert.Multiple(() =>
        {
            Assert.That(listResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(putResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(delResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        });
    }

    [Test]
    public async Task FavouritesFlow_AddSyncUpdatePriceAndStatusRemove_WorksEndToEnd()
    {
        SeedLandlordAndRoom("landlord-owner", "room-sync-1", ListingStatus.Available, rentVnd: 1_800_000);

        var studentATokenDevice1 = await RegisterAndGetTokenAsync("student-a@ictu.edu.vn", UserRole.Student);
        var studentATokenDevice2 = await LoginAndGetTokenAsync("student-a@ictu.edu.vn");
        var studentBToken = await RegisterAndGetTokenAsync("student-b@ictu.edu.vn", UserRole.Student);

        // 1. Add favourite (and repeat idempotently) on device 1
        var putFirst = await SendAsync(HttpMethod.Put, "/api/me/favourites/room-sync-1", studentATokenDevice1);
        var putSecond = await SendAsync(HttpMethod.Put, "/api/me/favourites/room-sync-1", studentATokenDevice1);
        Assert.Multiple(() =>
        {
            Assert.That(putFirst.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(putSecond.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        });

        // 2. Device 2 (same account) sees the favourite immediately (US06 AC2)
        var listDevice2 = await SendAsync(HttpMethod.Get, "/api/me/favourites", studentATokenDevice2);
        Assert.That(listDevice2.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using (var doc = JsonDocument.Parse(await listDevice2.Content.ReadAsStringAsync()))
        {
            var items = doc.RootElement.GetProperty("items");
            Assert.That(items.GetArrayLength(), Is.EqualTo(1));
            var room = items[0].GetProperty("room");
            Assert.Multiple(() =>
            {
                Assert.That(room.GetProperty("id").GetString(), Is.EqualTo("room-sync-1"));
                Assert.That(room.GetProperty("monthlyRentVnd").GetInt64(), Is.EqualTo(1_800_000L));
                Assert.That(room.GetProperty("status").GetString(), Is.EqualTo("Available"));
                Assert.That(room.GetProperty("isFavourite").GetBoolean(), Is.True);
            });
        }

        // 3. Anti-IDOR: Student B cannot see or remove Student A's favourite
        var listStudentB = await SendAsync(HttpMethod.Get, "/api/me/favourites", studentBToken);
        using (var docB = JsonDocument.Parse(await listStudentB.Content.ReadAsStringAsync()))
        {
            Assert.That(docB.RootElement.GetProperty("totalCount").GetInt32(), Is.Zero);
        }
        await SendAsync(HttpMethod.Delete, "/api/me/favourites/room-sync-1", studentBToken);

        // 4. Room price & status update -> Student A's favourites reflect live values (US06 AC3)
        UpdateRoomPriceAndStatus("room-sync-1", newRentVnd: 2_400_000, ListingStatus.Rented);
        var listAfterUpdate = await SendAsync(HttpMethod.Get, "/api/me/favourites", studentATokenDevice2);
        using (var docUpdated = JsonDocument.Parse(await listAfterUpdate.Content.ReadAsStringAsync()))
        {
            var room = docUpdated.RootElement.GetProperty("items")[0].GetProperty("room");
            Assert.Multiple(() =>
            {
                Assert.That(room.GetProperty("monthlyRentVnd").GetInt64(), Is.EqualTo(2_400_000L));
                Assert.That(room.GetProperty("status").GetString(), Is.EqualTo("Rented"));
            });
        }

        // 5. Remove idempotently
        var delFirst = await SendAsync(HttpMethod.Delete, "/api/me/favourites/room-sync-1", studentATokenDevice1);
        var delSecond = await SendAsync(HttpMethod.Delete, "/api/me/favourites/room-sync-1", studentATokenDevice1);
        Assert.Multiple(() =>
        {
            Assert.That(delFirst.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(delSecond.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        });

        var listEmpty = await SendAsync(HttpMethod.Get, "/api/me/favourites", studentATokenDevice2);
        using var docEmpty = JsonDocument.Parse(await listEmpty.Content.ReadAsStringAsync());
        Assert.That(docEmpty.RootElement.GetProperty("totalCount").GetInt32(), Is.Zero);
    }

    [Test]
    public async Task FavouritesFlow_SuspendedRoomAfterSave_StillAppearsInListAndCanBeRemoved()
    {
        SeedLandlordAndRoom("landlord-susp", "room-susp-1", ListingStatus.Available, rentVnd: 1_900_000);
        var studentToken = await RegisterAndGetTokenAsync("student-susp@ictu.edu.vn", UserRole.Student);

        var putResp = await SendAsync(HttpMethod.Put, "/api/me/favourites/room-susp-1", studentToken);
        Assert.That(putResp.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        UpdateRoomPriceAndStatus("room-susp-1", newRentVnd: 1_900_000, ListingStatus.Suspended);

        var listResp = await SendAsync(HttpMethod.Get, "/api/me/favourites", studentToken);
        Assert.That(listResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using (var doc = JsonDocument.Parse(await listResp.Content.ReadAsStringAsync()))
        {
            Assert.That(doc.RootElement.GetProperty("totalCount").GetInt32(), Is.EqualTo(1));
            var room = doc.RootElement.GetProperty("items")[0].GetProperty("room");
            Assert.Multiple(() =>
            {
                Assert.That(room.GetProperty("id").GetString(), Is.EqualTo("room-susp-1"));
                Assert.That(room.GetProperty("status").GetString(), Is.EqualTo("Suspended"));
            });
        }

        var delResp = await SendAsync(HttpMethod.Delete, "/api/me/favourites/room-susp-1", studentToken);
        Assert.That(delResp.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        var listAfterDelete = await SendAsync(HttpMethod.Get, "/api/me/favourites", studentToken);
        using var docAfter = JsonDocument.Parse(await listAfterDelete.Content.ReadAsStringAsync());
        Assert.That(docAfter.RootElement.GetProperty("totalCount").GetInt32(), Is.Zero);
    }

    [Test]
    public async Task AddFavourite_MissingOrHiddenRoom_Returns404WithRoomNotFoundCode()
    {
        SeedLandlordAndRoom("landlord-owner", "room-pending", ListingStatus.PendingReview, rentVnd: 1_500_000);
        var studentToken = await RegisterAndGetTokenAsync("student-404@ictu.edu.vn", UserRole.Student);

        var missingResp = await SendAsync(HttpMethod.Put, "/api/me/favourites/does-not-exist", studentToken);
        var hiddenResp = await SendAsync(HttpMethod.Put, "/api/me/favourites/room-pending", studentToken);

        Assert.That(missingResp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(hiddenResp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

        using var doc = JsonDocument.Parse(await hiddenResp.Content.ReadAsStringAsync());
        Assert.That(doc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(ProblemCodes.RoomNotFound));
    }

    [Test]
    public async Task AddFavourite_Exceeds200Limit_Returns409WithLimitExceededCode()
    {
        var studentToken = await RegisterAndGetTokenAsync("student-cap@ictu.edu.vn", UserRole.Student);
        SeedLandlord("landlord-cap");
        for (var i = 1; i <= Favourite.MaxFavouritesPerUser + 1; i++)
        {
            SeedRoomOnly("landlord-cap", $"room-cap-{i}", ListingStatus.Available, 1_500_000);
        }

        // Seed 200 favourites directly so the integration test stays fast while exercising the real 201st HTTP call.
        SeedFavouritesForUser("student-cap@ictu.edu.vn", Favourite.MaxFavouritesPerUser);

        var resp201 = await SendAsync(HttpMethod.Put, "/api/me/favourites/room-cap-201", studentToken);

        Assert.That(resp201.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        using var doc = JsonDocument.Parse(await resp201.Content.ReadAsStringAsync());
        Assert.That(doc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(ProblemCodes.LimitExceeded));
    }

    private async Task<string> RegisterAndGetTokenAsync(string email, UserRole role)
    {
        var phoneNumber = role == UserRole.Landlord ? "0912345678" : null;
        var response = await _client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterUserRequest(email, Password, "Test User", role.ToString(), phoneNumber, AcceptedTerms: true, TermsVersion: "1.0"));
        response.EnsureSuccessStatusCode();
        var verifyResp = await _client.PostAsJsonAsync(
            "/api/auth/verify-email",
            new VerifyEmailRequest(email, _emailCapture.GetRequiredOtp(email)));
        verifyResp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await verifyResp.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("accessToken").GetString()!;
    }

    private async Task<string> LoginAndGetTokenAsync(string email)
    {
        var response = await _client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(email, Password));
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("accessToken").GetString()!;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string token)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _client.SendAsync(request);
    }

    private void SeedLandlordAndRoom(string landlordId, string roomId, ListingStatus status, long rentVnd)
    {
        SeedLandlord(landlordId);
        SeedRoomOnly(landlordId, roomId, status, rentVnd);
    }

    private void SeedLandlord(string landlordId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SqliteDbContext>();
        using var lease = SqliteConnectionLease.Acquire(db);
        using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT OR IGNORE INTO Users (
                Id, Email, NormalizedEmail, FullName, Role, AuthProvider,
                IsVerified, FailedLoginCount, CreatedAtUtc, UpdatedAtUtc, Version
            ) VALUES (
                @id, @email, @norm, 'Landlord', 'Landlord', 'Local',
                1, 0, @now, @now, 1
            );
            """;
        var email = $"{landlordId}@example.com";
        cmd.Parameters.AddWithValue("@id", landlordId);
        cmd.Parameters.AddWithValue("@email", email);
        cmd.Parameters.AddWithValue("@norm", email.ToUpperInvariant());
        cmd.Parameters.AddWithValue("@now", DateTime.UtcNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    private void SeedRoomOnly(string landlordId, string roomId, ListingStatus status, long rentVnd)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SqliteDbContext>();
        using var lease = SqliteConnectionLease.Acquire(db);
        using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Rooms (
                Id, LandlordId, Title, RoomType, MonthlyRentVnd, DepositVnd, AreaM2,
                AddressLine, Ward, District, Latitude, Longitude,
                Status, NeedsReReview, IsSafetyVerified, VerifiedAtUtc, PublishedAtUtc,
                LastUpdatedAtUtc, CreatedAtUtc, Version
            ) VALUES (
                @id, @landlordId, @title, 'BoardingRoom', @rent, @rent, 20.0,
                'Tân Thịnh', 'Tân Thịnh', 'TP. Thái Nguyên', 21.5851, 105.8066,
                @status, 0, 1, @now, @now,
                @now, @now, 1
            );
            """;
        cmd.Parameters.AddWithValue("@id", roomId);
        cmd.Parameters.AddWithValue("@landlordId", landlordId);
        cmd.Parameters.AddWithValue("@title", $"Phòng {roomId} gần ICTU");
        cmd.Parameters.AddWithValue("@rent", rentVnd);
        cmd.Parameters.AddWithValue("@status", status.ToString());
        cmd.Parameters.AddWithValue("@now", DateTime.UtcNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    private void UpdateRoomPriceAndStatus(string roomId, long newRentVnd, ListingStatus newStatus)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SqliteDbContext>();
        using var lease = SqliteConnectionLease.Acquire(db);
        using var cmd = lease.CreateCommand();
        cmd.CommandText = "UPDATE Rooms SET MonthlyRentVnd = @rent, Status = @status WHERE Id = @id;";
        cmd.Parameters.AddWithValue("@id", roomId);
        cmd.Parameters.AddWithValue("@rent", newRentVnd);
        cmd.Parameters.AddWithValue("@status", newStatus.ToString());
        cmd.ExecuteNonQuery();
    }

    private void SeedFavouritesForUser(string email, int count)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SqliteDbContext>();
        using var lease = SqliteConnectionLease.Acquire(db);

        using var userCmd = lease.CreateCommand();
        userCmd.CommandText = "SELECT Id FROM Users WHERE NormalizedEmail = @norm LIMIT 1;";
        userCmd.Parameters.AddWithValue("@norm", email.Trim().ToLowerInvariant());
        var userId = (string)userCmd.ExecuteScalar()!;

        var now = DateTime.UtcNow.ToString("O");
        for (var i = 1; i <= count; i++)
        {
            using var favCmd = lease.CreateCommand();
            favCmd.CommandText = "INSERT INTO Favourites (UserId, RoomId, CreatedAtUtc) VALUES (@uid, @rid, @now);";
            favCmd.Parameters.AddWithValue("@uid", userId);
            favCmd.Parameters.AddWithValue("@rid", $"room-cap-{i}");
            favCmd.Parameters.AddWithValue("@now", now);
            favCmd.ExecuteNonQuery();
        }
    }
}
