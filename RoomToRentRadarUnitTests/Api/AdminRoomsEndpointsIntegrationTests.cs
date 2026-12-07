using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;

namespace RoomToRentRadarUnitTests.Api;

/// <summary>
/// US08 / T08.4 end-to-end moderation through the real HTTP pipeline (Application use cases, SQLite
/// repositories, audit/notification writers): RBAC, queues, strong ETag behaviour, lifecycle
/// transitions, public visibility and BR-LST-04a.
/// </summary>
[TestFixture]
public class AdminRoomsEndpointsIntegrationTests
{
    private const string JwtSigningKey = "integration-test-signing-key-at-least-32-bytes-long!!";
    private const string AdminEmail = "admin@roomtorentradar.local";
    private const string AdminPassword = "Admin@12345";
    private const string StudentEmail = "student@roomtorentradar.local";
    private const string StudentPassword = "Student@123";
    private const string LandlordEmail = "seed-landlord@roomtorentradar.local";
    private const string LandlordPassword = "Landlord@123";

    private string _mediaRoot = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    [SetUp]
    public void SetUp()
    {
        _mediaRoot = Path.Combine(Path.GetTempPath(), "rtrr-admin-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_mediaRoot);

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
            webHost.UseSetting("Media:RootPath", _mediaRoot);
            webHost.UseSetting("Media:PublicBaseUrl", "http://localhost:5000");
            webHost.UseSetting("Media:PhotoCleanupEnabled", "false");
            webHost.UseSetting("Push:UseMock", "true");
        });
        _client = _factory.CreateClient();
    }

    [TearDown]
    public void TearDown()
    {
        _client.Dispose();
        _factory.Dispose();

        if (Directory.Exists(_mediaRoot))
        {
            Directory.Delete(_mediaRoot, recursive: true);
        }
    }

    // ------------------------------------------------------------------- RBAC

    [Test]
    public async Task ListModerationRooms_Anonymous_Returns401()
    {
        var response = await _client.GetAsync("/api/admin/rooms?queue=pending");

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "UNAUTHORIZED");
    }

    [Test]
    public async Task ListModerationRooms_StudentAndLandlord_Return403()
    {
        var studentToken = await LoginAsync(StudentEmail, StudentPassword);
        var landlordToken = await LoginAsync(LandlordEmail, LandlordPassword);

        var studentResponse = await SendAsync(HttpMethod.Get, "/api/admin/rooms?queue=pending", studentToken);
        var landlordResponse = await SendAsync(HttpMethod.Get, "/api/admin/rooms?queue=pending", landlordToken);

        await AssertProblemAsync(studentResponse, HttpStatusCode.Forbidden, "FORBIDDEN");
        await AssertProblemAsync(landlordResponse, HttpStatusCode.Forbidden, "FORBIDDEN");
    }

    // ------------------------------------------------------------------- queue

    [Test]
    public async Task ListModerationRooms_Admin_ReturnsPendingOldestFirstWithPagingAndZeroReports()
    {
        var adminToken = await LoginAsync(AdminEmail, AdminPassword);
        SeedLandlord("mod-landlord", "mod-landlord@example.com", isVerified: true);

        var now = DateTime.UtcNow;
        SeedRoom("pending-old", "mod-landlord", ListingStatus.PendingReview, needsReReview: false, now.AddHours(-3));
        SeedRoom("pending-middle", "mod-landlord", ListingStatus.PendingReview, needsReReview: false, now.AddHours(-2));
        SeedRoom("pending-new", "mod-landlord", ListingStatus.PendingReview, needsReReview: false, now.AddHours(-1));
        SeedRoom("available-not-listed", "mod-landlord", ListingStatus.Available, needsReReview: false, now.AddHours(-5), verified: true);

        var firstPage = await SendAsync(HttpMethod.Get, "/api/admin/rooms?queue=pending&pageNumber=1&pageSize=2", adminToken);
        Assert.That(firstPage.StatusCode, Is.EqualTo(HttpStatusCode.OK), await firstPage.Content.ReadAsStringAsync());
        using (var body = JsonDocument.Parse(await firstPage.Content.ReadAsStringAsync()))
        {
            var root = body.RootElement;
            Assert.Multiple(() =>
            {
                Assert.That(root.GetProperty("totalCount").GetInt32(), Is.EqualTo(3));
                Assert.That(root.GetProperty("pageNumber").GetInt32(), Is.EqualTo(1));
                Assert.That(root.GetProperty("pageSize").GetInt32(), Is.EqualTo(2));
                Assert.That(root.GetProperty("items").GetArrayLength(), Is.EqualTo(2));
                Assert.That(root.GetProperty("items")[0].GetProperty("id").GetString(), Is.EqualTo("pending-old"));
                Assert.That(root.GetProperty("items")[1].GetProperty("id").GetString(), Is.EqualTo("pending-middle"));
                Assert.That(root.GetProperty("items")[0].GetProperty("openReportCount").GetInt32(), Is.Zero,
                    "ListingReports is absent before T12.1, so the count must degrade to 0.");
                Assert.That(root.GetProperty("items")[0].GetProperty("status").GetString(), Is.EqualTo("PendingReview"));
            });
        }

        var secondPage = await SendAsync(HttpMethod.Get, "/api/admin/rooms?queue=pending&pageNumber=2&pageSize=2", adminToken);
        using (var body = JsonDocument.Parse(await secondPage.Content.ReadAsStringAsync()))
        {
            Assert.Multiple(() =>
            {
                Assert.That(body.RootElement.GetProperty("items").GetArrayLength(), Is.EqualTo(1));
                Assert.That(body.RootElement.GetProperty("items")[0].GetProperty("id").GetString(),
                    Is.EqualTo("pending-new"));
            });
        }
    }

    [Test]
    public async Task GetModerationRoom_Admin_ReturnsLandlordAndStrongEtag()
    {
        var adminToken = await LoginAsync(AdminEmail, AdminPassword);
        SeedLandlord("mod-landlord", "mod-landlord@example.com", isVerified: true);
        SeedRoom("detail-room", "mod-landlord", ListingStatus.PendingReview, needsReReview: false, DateTime.UtcNow);
        SeedSafetyFeature("detail-room", SafetyFeature.Cctv);
        SeedSafetyFeature("detail-room", SafetyFeature.SecureEntrance);

        var response = await SendAsync(HttpMethod.Get, "/api/admin/rooms/detail-room", adminToken);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        Assert.Multiple(() =>
        {
            Assert.That(response.Headers.ETag, Is.Not.Null);
            Assert.That(response.Headers.ETag!.Tag, Is.EqualTo("\"1\""));
            Assert.That(response.Headers.ETag.IsWeak, Is.False);
        });

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = body.RootElement;
        var landlord = root.GetProperty("landlord");
        Assert.Multiple(() =>
        {
            Assert.That(root.GetProperty("id").GetString(), Is.EqualTo("detail-room"));
            Assert.That(root.GetProperty("status").GetString(), Is.EqualTo("PendingReview"));
            Assert.That(root.GetProperty("version").GetInt64(), Is.EqualTo(1));
            Assert.That(landlord.GetProperty("id").GetString(), Is.EqualTo("mod-landlord"));
            Assert.That(landlord.GetProperty("fullName").GetString(), Is.EqualTo("Moderation Landlord"));
            Assert.That(landlord.GetProperty("email").GetString(), Is.EqualTo("mod-landlord@example.com"));
            Assert.That(landlord.GetProperty("isVerified").GetBoolean(), Is.True);
            Assert.That(
                root.GetProperty("listing").GetProperty("safetyFeatures").EnumerateArray()
                    .Select(item => item.GetString()),
                Is.EquivalentTo(new[] { "Cctv", "SecureEntrance" }));
        });
    }

    // ------------------------------------------------------------------- approve

    [Test]
    public async Task ApproveListing_Admin_ApprovesPublishesAndWritesAuditAndNotification()
    {
        var adminToken = await LoginAsync(AdminEmail, AdminPassword);
        SeedLandlord("mod-landlord", "mod-landlord@example.com", isVerified: true);
        SeedRoom("approve-room", "mod-landlord", ListingStatus.PendingReview, needsReReview: false, DateTime.UtcNow);
        SeedSafetyFeature("approve-room", SafetyFeature.Cctv);

        var response = await SendAsync(
            HttpMethod.Post,
            "/api/admin/rooms/approve-room/approve",
            adminToken,
            new { confirmedSafetyFeatures = new[] { "Cctv" } },
            ifMatch: "\"1\"");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        Assert.Multiple(() =>
        {
            Assert.That(response.Headers.ETag!.Tag, Is.EqualTo("\"2\""));
            Assert.That(response.Headers.ETag.IsWeak, Is.False);
        });

        using (var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()))
        {
            Assert.Multiple(() =>
            {
                Assert.That(body.RootElement.GetProperty("status").GetString(), Is.EqualTo("Available"));
                Assert.That(body.RootElement.GetProperty("version").GetInt64(), Is.EqualTo(2));
            });
        }

        Assert.That(CountAudit("LISTING_APPROVED", "approve-room"), Is.EqualTo(1));
        Assert.That(CountNotifications("ListingApproved", "approve-room", "mod-landlord"), Is.EqualTo(1));

        var publicSearch = await _client.GetAsync("/api/rooms?campusId=ICTU");
        using (var body = JsonDocument.Parse(await publicSearch.Content.ReadAsStringAsync()))
        {
            Assert.That(
                body.RootElement.GetProperty("items").EnumerateArray()
                    .Select(item => item.GetProperty("id").GetString()),
                Does.Contain("approve-room"),
                "BR-LST-04: an approved, verified listing must appear in the public search.");
        }

        var stale = await SendAsync(
            HttpMethod.Post,
            "/api/admin/rooms/approve-room/approve",
            adminToken,
            new { confirmedSafetyFeatures = Array.Empty<string>() },
            ifMatch: "\"1\"");
        await AssertProblemAsync(stale, HttpStatusCode.PreconditionFailed, "ETAG_MISMATCH");

        var current = await SendAsync(
            HttpMethod.Post,
            "/api/admin/rooms/approve-room/approve",
            adminToken,
            new { confirmedSafetyFeatures = Array.Empty<string>() },
            ifMatch: "\"2\"");
        await AssertProblemAsync(current, HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION");
    }

    [TestCase(null, HttpStatusCode.PreconditionRequired, "IF_MATCH_REQUIRED")]
    [TestCase("W/\"1\"", HttpStatusCode.PreconditionFailed, "ETAG_MISMATCH")]
    [TestCase("\"9\"", HttpStatusCode.PreconditionFailed, "ETAG_MISMATCH")]
    public async Task ApproveListing_InvalidIfMatch_ReturnsExpectedProblem(
        string? ifMatch,
        HttpStatusCode expectedStatus,
        string expectedCode)
    {
        var adminToken = await LoginAsync(AdminEmail, AdminPassword);
        SeedLandlord("mod-landlord", "mod-landlord@example.com", isVerified: true);
        SeedRoom("ifmatch-room", "mod-landlord", ListingStatus.PendingReview, needsReReview: false, DateTime.UtcNow);

        var response = await SendAsync(
            HttpMethod.Post,
            "/api/admin/rooms/ifmatch-room/approve",
            adminToken,
            new { confirmedSafetyFeatures = Array.Empty<string>() },
            ifMatch);

        await AssertProblemAsync(response, expectedStatus, expectedCode);
    }

    [Test]
    public async Task ApproveListing_UndeclaredSafetyFeature_Returns400UndeclaredSafetyFeature()
    {
        var adminToken = await LoginAsync(AdminEmail, AdminPassword);
        SeedLandlord("mod-landlord", "mod-landlord@example.com", isVerified: true);
        SeedRoom("safety-room", "mod-landlord", ListingStatus.PendingReview, needsReReview: false, DateTime.UtcNow);
        SeedSafetyFeature("safety-room", SafetyFeature.Cctv);

        var response = await SendAsync(
            HttpMethod.Post,
            "/api/admin/rooms/safety-room/approve",
            adminToken,
            new { confirmedSafetyFeatures = new[] { "FireSafety" } },
            ifMatch: "\"1\"");

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "UNDECLARED_SAFETY_FEATURE");
    }

    [Test]
    public async Task ApproveListing_UnverifiedLandlord_Returns409InvalidStateTransition()
    {
        var adminToken = await LoginAsync(AdminEmail, AdminPassword);
        SeedLandlord("unverified-landlord", "unverified-landlord@example.com", isVerified: false);
        SeedRoom("unverified-room", "unverified-landlord", ListingStatus.PendingReview, needsReReview: false, DateTime.UtcNow);

        var response = await SendAsync(
            HttpMethod.Post,
            "/api/admin/rooms/unverified-room/approve",
            adminToken,
            new { confirmedSafetyFeatures = Array.Empty<string>() },
            ifMatch: "\"1\"");

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION");
    }

    // ------------------------------------------------------------------- reject

    [Test]
    public async Task RejectListing_Admin_ReturnsRejectedWithReason()
    {
        var adminToken = await LoginAsync(AdminEmail, AdminPassword);
        SeedLandlord("mod-landlord", "mod-landlord@example.com", isVerified: true);
        SeedRoom("reject-room", "mod-landlord", ListingStatus.PendingReview, needsReReview: false, DateTime.UtcNow);

        var response = await SendAsync(
            HttpMethod.Post,
            "/api/admin/rooms/reject-room/reject",
            adminToken,
            new { reason = "Photos do not match the listing." },
            ifMatch: "\"1\"");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        Assert.That(response.Headers.ETag!.Tag, Is.EqualTo("\"2\""));
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Multiple(() =>
        {
            Assert.That(body.RootElement.GetProperty("status").GetString(), Is.EqualTo("Rejected"));
            Assert.That(body.RootElement.GetProperty("statusReason").GetString(),
                Is.EqualTo("Photos do not match the listing."));
        });
    }

    [Test]
    public async Task RejectListing_ReasonTooShort_Returns400()
    {
        var adminToken = await LoginAsync(AdminEmail, AdminPassword);
        SeedLandlord("mod-landlord", "mod-landlord@example.com", isVerified: true);
        SeedRoom("reject-short-room", "mod-landlord", ListingStatus.PendingReview, needsReReview: false, DateTime.UtcNow);

        var response = await SendAsync(
            HttpMethod.Post,
            "/api/admin/rooms/reject-short-room/reject",
            adminToken,
            new { reason = "no" },
            ifMatch: "\"1\"");

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    [Test]
    public async Task RejectListing_AvailableRoom_Returns409()
    {
        var adminToken = await LoginAsync(AdminEmail, AdminPassword);
        SeedLandlord("mod-landlord", "mod-landlord@example.com", isVerified: true);
        SeedRoom("reject-available-room", "mod-landlord", ListingStatus.Available, needsReReview: false, DateTime.UtcNow, verified: true);

        var response = await SendAsync(
            HttpMethod.Post,
            "/api/admin/rooms/reject-available-room/reject",
            adminToken,
            new { reason = "Reason that is long enough." },
            ifMatch: "\"1\"");

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION");
    }

    // ------------------------------------------------------------------- suspend

    [Test]
    public async Task SuspendListing_Available_ReturnsSuspendedAndHidesPublicDetail()
    {
        var adminToken = await LoginAsync(AdminEmail, AdminPassword);
        SeedLandlord("mod-landlord", "mod-landlord@example.com", isVerified: true);
        SeedRoom("suspend-room", "mod-landlord", ListingStatus.Available, needsReReview: false, DateTime.UtcNow, verified: true);

        var before = await _client.GetAsync("/api/rooms/suspend-room");
        Assert.That(before.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var response = await SendAsync(
            HttpMethod.Post,
            "/api/admin/rooms/suspend-room/suspend",
            adminToken,
            new { reason = "Reported by several students." },
            ifMatch: "\"1\"");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        Assert.That(response.Headers.ETag!.Tag, Is.EqualTo("\"2\""));
        using (var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()))
        {
            Assert.That(body.RootElement.GetProperty("status").GetString(), Is.EqualTo("Suspended"));
        }

        var after = await _client.GetAsync("/api/rooms/suspend-room");
        await AssertProblemAsync(after, HttpStatusCode.NotFound, "ROOM_NOT_FOUND");
    }

    [Test]
    public async Task SuspendListing_PendingReview_Returns409()
    {
        var adminToken = await LoginAsync(AdminEmail, AdminPassword);
        SeedLandlord("mod-landlord", "mod-landlord@example.com", isVerified: true);
        SeedRoom("suspend-pending-room", "mod-landlord", ListingStatus.PendingReview, needsReReview: false, DateTime.UtcNow);

        var response = await SendAsync(
            HttpMethod.Post,
            "/api/admin/rooms/suspend-pending-room/suspend",
            adminToken,
            new { reason = "Reason that is long enough." },
            ifMatch: "\"1\"");

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION");
    }

    // ------------------------------------------------------------------- acknowledge

    [Test]
    public async Task AcknowledgeListingChanges_AvailableWithFlag_ClearsFlagThenConflicts()
    {
        var adminToken = await LoginAsync(AdminEmail, AdminPassword);
        SeedLandlord("mod-landlord", "mod-landlord@example.com", isVerified: true);
        SeedRoom("ack-room", "mod-landlord", ListingStatus.Available, needsReReview: true, DateTime.UtcNow, verified: true);

        var response = await SendAsync(
            HttpMethod.Post,
            "/api/admin/rooms/ack-room/acknowledge-changes",
            adminToken,
            body: null,
            ifMatch: "\"1\"");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        Assert.That(response.Headers.ETag!.Tag, Is.EqualTo("\"2\""));
        using (var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()))
        {
            Assert.Multiple(() =>
            {
                Assert.That(body.RootElement.GetProperty("needsReReview").GetBoolean(), Is.False);
                Assert.That(body.RootElement.GetProperty("version").GetInt64(), Is.EqualTo(2));
            });
        }

        var second = await SendAsync(
            HttpMethod.Post,
            "/api/admin/rooms/ack-room/acknowledge-changes",
            adminToken,
            body: null,
            ifMatch: "\"2\"");
        await AssertProblemAsync(second, HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION");
    }

    [Test]
    public async Task AcknowledgeListingChanges_UnpublishedWithFlag_Returns409()
    {
        var adminToken = await LoginAsync(AdminEmail, AdminPassword);
        SeedLandlord("mod-landlord", "mod-landlord@example.com", isVerified: true);
        SeedRoom("ack-unpublished-room", "mod-landlord", ListingStatus.Unpublished, needsReReview: true, DateTime.UtcNow, verified: true);

        var response = await SendAsync(
            HttpMethod.Post,
            "/api/admin/rooms/ack-unpublished-room/acknowledge-changes",
            adminToken,
            body: null,
            ifMatch: "\"1\"");

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION");
    }

    // ------------------------------------------------------------------- concurrency

    [Test]
    public async Task ApproveListing_TwoAdminSessionsSameVersion_OnlyFirstSucceeds()
    {
        var adminTokenOne = await LoginAsync(AdminEmail, AdminPassword);
        var adminTokenTwo = await LoginAsync(AdminEmail, AdminPassword);
        SeedLandlord("mod-landlord", "mod-landlord@example.com", isVerified: true);
        SeedRoom("race-room", "mod-landlord", ListingStatus.PendingReview, needsReReview: false, DateTime.UtcNow);

        var first = await SendAsync(
            HttpMethod.Post,
            "/api/admin/rooms/race-room/approve",
            adminTokenOne,
            new { confirmedSafetyFeatures = Array.Empty<string>() },
            ifMatch: "\"1\"");
        var second = await SendAsync(
            HttpMethod.Post,
            "/api/admin/rooms/race-room/approve",
            adminTokenTwo,
            new { confirmedSafetyFeatures = Array.Empty<string>() },
            ifMatch: "\"1\"");

        Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.OK), await first.Content.ReadAsStringAsync());
        Assert.That(second.StatusCode, Is.AnyOf(HttpStatusCode.PreconditionFailed, HttpStatusCode.Conflict));
        Assert.That(CountAudit("LISTING_APPROVED", "race-room"), Is.EqualTo(1));
    }

    // ----------------------------------------------------------------- helpers

    private async Task<string> LoginAsync(string email, string password)
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("accessToken").GetString()!;
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string url,
        string token,
        object? body = null,
        string? ifMatch = null)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return await _client.SendAsync(request);
    }

    /// <summary>
    /// Seeding uses the shared in-memory connection on purpose; it is owned by <see cref="SqliteDbContext"/>
    /// and must not be disposed here.
    /// </summary>
    private SqliteConnection OpenConnection()
    {
        var dbContext = _factory.Services.GetRequiredService<SqliteDbContext>();
        return dbContext.CreateOpenConnection();
    }

    private void SeedLandlord(string id, string email, bool isVerified)
    {
        var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Users (
                Id, Email, NormalizedEmail, FullName, PasswordHash, Role, AuthProvider,
                SsoSubjectId, PhoneNumber, StudentCode, IsVerified, FailedLoginCount,
                LockoutEndUtc, CreatedAtUtc, UpdatedAtUtc, SelectedCampusId, PreferredLanguage, Version
            ) VALUES (
                @id, @email, @normalizedEmail, 'Moderation Landlord', NULL, 'Landlord', 'Local',
                NULL, '0912345678', NULL, @isVerified, 0,
                NULL, @now, @now, 'ICTU', 'en', 1
            );
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@email", email);
        command.Parameters.AddWithValue("@normalizedEmail", email.ToLowerInvariant());
        command.Parameters.AddWithValue("@isVerified", isVerified ? 1 : 0);
        command.Parameters.AddWithValue("@now", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();
    }

    private void SeedRoom(
        string id,
        string landlordId,
        ListingStatus status,
        bool needsReReview,
        DateTime createdAtUtc,
        int version = 1,
        bool verified = false)
    {
        var createdAt = createdAtUtc.ToString("O", CultureInfo.InvariantCulture);
        var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Rooms (
                Id, LandlordId, Title, Description, RoomType, MonthlyRentVnd, DepositVnd, AreaM2,
                MaxOccupants, Furnishing, AvailableFrom, AddressLine, Ward, District, Latitude, Longitude,
                ElectricityPriceVndPerKwh, WaterPriceVnd, WaterPriceUnit, InternetFeeVnd, ParkingFeeVnd,
                OtherFeesNote, Status, StatusReason, NeedsReReview, IsSafetyVerified, VerifiedAtUtc,
                VerifiedByUserId, PublishedAtUtc, LastUpdatedAtUtc, CreatedAtUtc, Version
            ) VALUES (
                @id, @landlordId, @title, NULL, 'BoardingRoom', 1800000, 1800000, 20.0,
                2, 'Basic', NULL, 'So 1', 'Ward', 'District', 21.5851, 105.8066,
                NULL, NULL, NULL, NULL, NULL,
                NULL, @status, NULL, @needsReReview, @isSafetyVerified, @verifiedAtUtc,
                @verifiedByUserId, @publishedAtUtc, @createdAtUtc, @createdAtUtc, @version
            );
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@landlordId", landlordId);
        command.Parameters.AddWithValue("@title", $"Moderation room {id}");
        command.Parameters.AddWithValue("@status", status.ToString());
        command.Parameters.AddWithValue("@needsReReview", needsReReview ? 1 : 0);
        command.Parameters.AddWithValue("@isSafetyVerified", verified ? 1 : 0);
        command.Parameters.AddWithValue("@verifiedAtUtc", verified ? createdAt : DBNull.Value);
        command.Parameters.AddWithValue("@verifiedByUserId", verified ? "seed-admin" : DBNull.Value);
        command.Parameters.AddWithValue("@publishedAtUtc", verified ? createdAt : DBNull.Value);
        command.Parameters.AddWithValue("@createdAtUtc", createdAt);
        command.Parameters.AddWithValue("@version", version);
        command.ExecuteNonQuery();
    }

    private void SeedSafetyFeature(string roomId, SafetyFeature feature)
    {
        var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO RoomSafetyFeatures (RoomId, FeatureCode, IsConfirmed)
            VALUES (@roomId, @featureCode, 0);
            """;
        command.Parameters.AddWithValue("@roomId", roomId);
        command.Parameters.AddWithValue("@featureCode", feature.ToString());
        command.ExecuteNonQuery();
    }

    private int CountAudit(string action, string roomId)
    {
        var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(1) FROM AuditLogs WHERE Action = @action AND EntityId = @roomId;";
        command.Parameters.AddWithValue("@action", action);
        command.Parameters.AddWithValue("@roomId", roomId);
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private int CountNotifications(string type, string roomId, string userId)
    {
        var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(1) FROM Notifications
            WHERE Type = @type AND TargetId = @roomId AND UserId = @userId;
            """;
        command.Parameters.AddWithValue("@type", type);
        command.Parameters.AddWithValue("@roomId", roomId);
        command.Parameters.AddWithValue("@userId", userId);
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static async Task AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        string expectedCode)
    {
        var payload = await response.Content.ReadAsStringAsync();
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(expectedStatus), payload);
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));
        });

        using var problem = JsonDocument.Parse(payload);
        Assert.That(problem.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(expectedCode), payload);
    }
}
