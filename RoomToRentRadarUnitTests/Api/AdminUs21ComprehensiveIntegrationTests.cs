using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadarUnitTests.TestInfrastructure;

namespace RoomToRentRadarUnitTests.Api;

/// <summary>
/// US21 / T21.3 comprehensive HTTP + SQLite integration tests using <see cref="TestApiFactory"/>:
/// adversarial JWT / AdminPolicy enforcement &amp; ProblemDetails (AC4), real-time dashboard KPI deltas (AC1),
/// multi-version campus CRUD &amp; ETag lifecycle (AC2), and multi-criteria AuditLogs filtering &amp; pagination (AC3).
/// </summary>
[TestFixture]
public class AdminUs21ComprehensiveIntegrationTests
{
    private const string AdminUserId = "admin-us21-t213";
    private const string WrongSigningKey = "wrong-signing-key-for-adversarial-jwt-test-32-bytes!!";
    private static readonly DateTime FixedNow = new(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);

    private TestApiFactory _factory = null!;
    private HttpClient _adminClient = null!;

    [SetUp]
    public void SetUp()
    {
        _factory = new TestApiFactory(new TestApiHostOptions
        {
            SeedDemoRooms = false,
            SeedExtendedDemoData = false,
            UseMockPush = true
        });
        _adminClient = _factory.CreateAuthenticatedClient(AdminUserId, role: "Admin", isVerified: true);
    }

    [TearDown]
    public void TearDown()
    {
        _adminClient.Dispose();
        _factory.Dispose();
    }

    // AC4, BR-ADM-05..07: All 5 US21 endpoints reject expired, wrong-key, and malformed JWTs with 401.
    [Test]
    public async Task AllUs21Endpoints_WithExpiredWrongKeyOrMalformedJwt_Return401Unauthorized()
    {
        var expiredToken = _factory.Jwt.CreateExpiredToken(AdminUserId, role: "Admin");
        var wrongKeyToken = _factory.Jwt.CreateTokenWithSigningKey(WrongSigningKey, AdminUserId, role: "Admin");
        const string malformedToken = "not-a-valid-jwt-token";

        var endpoints = new (HttpMethod Method, string Url, object? Body)[]
        {
            (HttpMethod.Get, "/api/admin/dashboard/summary", null),
            (HttpMethod.Get, "/api/admin/campuses", null),
            (HttpMethod.Get, "/api/admin/campuses/ICTU", null),
            (HttpMethod.Put, "/api/admin/campuses/ICTU", new UpdateAdminCampusRequest("ICTU", "ICTU", null, 21.5851, 105.8066, true)),
            (HttpMethod.Get, "/api/admin/audit-logs", null)
        };

        var invalidTokens = new[]
        {
            (Label: "expired", Value: expiredToken),
            (Label: "wrong-key", Value: wrongKeyToken),
            (Label: "malformed", Value: malformedToken)
        };

        foreach (var (method, url, body) in endpoints)
        {
            foreach (var (label, token) in invalidTokens)
            {
                using var response = await SendAsync(method, url, token, body, ifMatch: "\"1\"");
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized), $"{method} {url} ({label})");
            }
        }
    }

    // AC3, AC4, BR-ADM-07, ADR-012: Invalid paging bounds and reversed date range return 400 ProblemDetails.
    [TestCase("/api/admin/audit-logs?pageNumber=0")]
    [TestCase("/api/admin/audit-logs?pageSize=0")]
    [TestCase("/api/admin/audit-logs?pageSize=201")]
    [TestCase("/api/admin/audit-logs?fromUtc=2026-12-20T12:00:00Z&toUtc=2026-12-20T11:00:00Z")]
    public async Task GetAuditLogs_WithInvalidPagingOrDateRange_Returns400ValidationProblemDetails(string url)
    {
        using var response = await _adminClient.GetAsync(url);
        await AssertProblemAsync(response, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
    }

    // AC1, BR-ADM-05: Dashboard summary updates in real time when users, rooms, reviews, and reports change.
    [Test]
    public async Task GetDashboardSummary_AfterSeedingDomainState_ReflectsRealTimeDeltasAndStrictLowRatingThreshold()
    {
        var before = await GetSummaryAsync();

        using (var lease = _factory.OpenDatabaseConnection())
        {
            var conn = lease.Connection;
            SeedUser(conn, "t213-stu-a", "t213-stua@ictu.edu.vn", "Student", true, null);
            SeedUser(conn, "t213-stu-b", "t213-stub@ictu.edu.vn", "Student", true, null);
            SeedUser(conn, "t213-ll-pending", "t213-llp@ictu.edu.vn", "Landlord", false, "Pending");
            SeedUser(conn, "t213-ll-approved", "t213-lla@ictu.edu.vn", "Landlord", true, "Approved");

            // Active room with AVG = (1 + 2)/2 = 1.5 (< 2.5 => flagged)
            SeedRoom(conn, "t213-room-low", "t213-ll-approved", "Available");
            SeedReview(conn, "t213-rev-1", "t213-room-low", "t213-stu-a", 1);
            SeedReview(conn, "t213-rev-2", "t213-room-low", "t213-stu-b", 2);

            // Active room with AVG = (2 + 3)/2 = 2.5 (NOT flagged)
            SeedRoom(conn, "t213-room-exact", "t213-ll-approved", "Available");
            SeedReview(conn, "t213-rev-3", "t213-room-exact", "t213-stu-a", 2);
            SeedReview(conn, "t213-rev-4", "t213-room-exact", "t213-stu-b", 3);

            // Suspended room with rating 1.0 (NOT flagged)
            SeedRoom(conn, "t213-room-susp", "t213-ll-approved", "Suspended");
            SeedReview(conn, "t213-rev-5", "t213-room-susp", "t213-stu-a", 1);

            // Open reports (1 Listing + 1 User)
            SeedReport(conn, "t213-rpt-1", "Listing", "t213-room-low", null, "t213-stu-a", "Open");
            SeedReport(conn, "t213-rpt-2", "User", null, "t213-ll-pending", "t213-stu-b", "Open");
        }

        var after = await GetSummaryAsync();

        Assert.Multiple(() =>
        {
            Assert.That(after.TotalStudents - before.TotalStudents, Is.EqualTo(2));
            Assert.That(after.TotalLandlords - before.TotalLandlords, Is.EqualTo(2));
            Assert.That(after.TotalUsers - before.TotalUsers, Is.EqualTo(4));
            Assert.That(after.PendingLandlords - before.PendingLandlords, Is.EqualTo(1));
            Assert.That(after.ActiveListings - before.ActiveListings, Is.EqualTo(2));
            Assert.That(after.SuspendedListings - before.SuspendedListings, Is.EqualTo(1));
            Assert.That(after.LowRatedFlagged - before.LowRatedFlagged, Is.EqualTo(1));
            Assert.That(after.OpenReports - before.OpenReports, Is.EqualTo(2));
        });
    }

    // AC2, ADR-012: Multi-version campus lifecycle (v1 -> v2 -> stale 412 -> v3), public reflection & audit log check.
    [Test]
    public async Task AdminCampuses_MultiVersionLifecycle_SyncsEtagsPublicApiAndCampusUpdatedAudit()
    {
        using var getV1 = await _adminClient.GetAsync("/api/admin/campuses/ICTU");
        Assert.That(getV1.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(getV1.Headers.ETag?.Tag, Is.EqualTo("\"1\""));

        // v1 -> v2
        var bodyV2 = new UpdateAdminCampusRequest("ICTU Version 2", "ICTU", "Z115 Quyet Thang", 21.5854, 105.8069, true);
        using var putV2 = await SendAsync(HttpMethod.Put, "/api/admin/campuses/ICTU", token: null, bodyV2, ifMatch: "\"1\"", client: _adminClient);
        Assert.Multiple(() =>
        {
            Assert.That(putV2.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(putV2.Headers.ETag?.Tag, Is.EqualTo("\"2\""));
        });

        // Stale v1 -> 412 ETAG_MISMATCH
        using var stalePut = await SendAsync(HttpMethod.Put, "/api/admin/campuses/ICTU", token: null, bodyV2, ifMatch: "\"1\"", client: _adminClient);
        await AssertProblemAsync(stalePut, HttpStatusCode.PreconditionFailed, ProblemCodes.EtagMismatch);

        // v2 -> v3 (clear address & toggle verification off)
        var bodyV3 = new UpdateAdminCampusRequest("ICTU Version 3", "ICTU", "   ", 21.5859, 105.8072, false);
        using var putV3 = await SendAsync(HttpMethod.Put, "/api/admin/campuses/ICTU", token: null, bodyV3, ifMatch: "\"2\"", client: _adminClient);
        var v3Json = await putV3.Content.ReadAsStringAsync();
        Assert.Multiple(() =>
        {
            Assert.That(putV3.StatusCode, Is.EqualTo(HttpStatusCode.OK), v3Json);
            Assert.That(putV3.Headers.ETag?.Tag, Is.EqualTo("\"3\""));
        });

        using var v3Doc = JsonDocument.Parse(v3Json);
        Assert.Multiple(() =>
        {
            Assert.That(v3Doc.RootElement.GetProperty("address").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(v3Doc.RootElement.GetProperty("isCoordinatesVerified").GetBoolean(), Is.False);
            Assert.That(v3Doc.RootElement.GetProperty("version").GetInt64(), Is.EqualTo(3));
        });

        // Public endpoint immediately reflects v3 without redeployment
        using var publicRes = await _factory.Client.GetAsync("/api/campuses");
        var publicJson = await publicRes.Content.ReadAsStringAsync();
        Assert.That(publicRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(publicJson, Does.Contain("ICTU Version 3"));

        // AuditLogs records both CAMPUS_UPDATED mutations and is paginated cleanly without duplicates
        using var page1Res = await _adminClient.GetAsync(
            $"/api/admin/audit-logs?actor={Uri.EscapeDataString(AdminUserId)}&action=campus_updated&entityType=Campus&pageNumber=1&pageSize=1");
        using var page2Res = await _adminClient.GetAsync(
            $"/api/admin/audit-logs?actor={Uri.EscapeDataString(AdminUserId)}&action=campus_updated&entityType=Campus&pageNumber=2&pageSize=1");

        var page1Json = await page1Res.Content.ReadAsStringAsync();
        var page2Json = await page2Res.Content.ReadAsStringAsync();
        Assert.Multiple(() =>
        {
            Assert.That(page1Res.StatusCode, Is.EqualTo(HttpStatusCode.OK), page1Json);
            Assert.That(page2Res.StatusCode, Is.EqualTo(HttpStatusCode.OK), page2Json);
        });

        using var p1 = JsonDocument.Parse(page1Json);
        using var p2 = JsonDocument.Parse(page2Json);
        var id1 = p1.RootElement.GetProperty("items")[0].GetProperty("id").GetString();
        var id2 = p2.RootElement.GetProperty("items")[0].GetProperty("id").GetString();

        Assert.Multiple(() =>
        {
            Assert.That(p1.RootElement.GetProperty("totalCount").GetInt32(), Is.EqualTo(2));
            Assert.That(id1, Is.Not.Null.And.Not.EqualTo(id2));
        });
    }

    private async Task<(int TotalUsers, int TotalStudents, int TotalLandlords, int PendingLandlords, int ActiveListings, int SuspendedListings, int LowRatedFlagged, int OpenReports)> GetSummaryAsync()
    {
        using var response = await _adminClient.GetAsync("/api/admin/dashboard/summary");
        var payload = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), payload);

        using var doc = JsonDocument.Parse(payload);
        var root = doc.RootElement;
        var users = root.GetProperty("usersByRole");
        var listings = root.GetProperty("listings");

        return (
            users.GetProperty("totalUsers").GetInt32(),
            users.GetProperty("totalStudents").GetInt32(),
            users.GetProperty("totalLandlords").GetInt32(),
            root.GetProperty("pendingLandlordsCount").GetInt32(),
            listings.GetProperty("activeCount").GetInt32(),
            listings.GetProperty("suspendedCount").GetInt32(),
            listings.GetProperty("lowRatedFlaggedCount").GetInt32(),
            root.GetProperty("openReportsCount").GetInt32());
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string url,
        string? token,
        object? body = null,
        string? ifMatch = null,
        HttpClient? client = null)
    {
        using var request = new HttpRequestMessage(method, url);
        if (!string.IsNullOrWhiteSpace(token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (!string.IsNullOrWhiteSpace(ifMatch))
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await (client ?? _factory.Client).SendAsync(request);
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
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"), payload);
        });

        using var problem = JsonDocument.Parse(payload);
        Assert.That(problem.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(expectedCode), payload);
    }

    private static void SeedUser(SqliteConnection conn, string id, string email, string role, bool isVerified, string? landlordStatus)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Users (
                Id, Email, NormalizedEmail, FullName, PasswordHash, Role, AuthProvider,
                SsoSubjectId, PhoneNumber, StudentCode, IsVerified, FailedLoginCount,
                LockoutEndUtc, CreatedAtUtc, UpdatedAtUtc, SelectedCampusId, PreferredLanguage,
                Version, LandlordVerificationStatus, IsLockedByAdmin
            ) VALUES (
                @id, @email, @normalizedEmail, @id, NULL, @role, 'Local',
                NULL, NULL, NULL, @isVerified, 0,
                NULL, @now, @now, 'ICTU', 'en',
                1, @llStatus, 0
            );
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@email", email);
        cmd.Parameters.AddWithValue("@normalizedEmail", email.ToLowerInvariant());
        cmd.Parameters.AddWithValue("@role", role);
        cmd.Parameters.AddWithValue("@isVerified", isVerified ? 1 : 0);
        cmd.Parameters.AddWithValue("@now", FixedNow.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@llStatus", (object?)landlordStatus ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    private static void SeedRoom(SqliteConnection conn, string id, string landlordId, string status)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Rooms (
                Id, LandlordId, Title, Description, RoomType, MonthlyRentVnd, DepositVnd,
                AreaM2, AddressLine, Ward, District, Latitude, Longitude,
                Status, NeedsReReview, IsSafetyVerified, LastUpdatedAtUtc, CreatedAtUtc, Version
            ) VALUES (
                @id, @landlordId, @id, 'Desc', 'Single', 2000000, 2000000,
                20, '123 Z115', 'Quyet Thang', 'Thai Nguyen', 21.5851, 105.8066,
                @status, 0, 0, @now, @now, 1
            );
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@landlordId", landlordId);
        cmd.Parameters.AddWithValue("@status", status);
        cmd.Parameters.AddWithValue("@now", FixedNow.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    private static void SeedReview(SqliteConnection conn, string id, string roomId, string studentId, int rating)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO RoomReviews (Id, RoomId, StudentId, Rating, Comment, CreatedAtUtc, UpdatedAtUtc, Version)
            VALUES (@id, @roomId, @studentId, @rating, 'Test', @now, @now, 1);
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@roomId", roomId);
        cmd.Parameters.AddWithValue("@studentId", studentId);
        cmd.Parameters.AddWithValue("@rating", rating);
        cmd.Parameters.AddWithValue("@now", FixedNow.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    private static void SeedReport(SqliteConnection conn, string id, string targetType, string? roomId, string? targetUserId, string reporterId, string status)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO ListingReports (
                Id, TargetType, RoomId, TargetUserId, ReporterUserId, Reason, Note, Status, CreatedAtUtc, Version
            ) VALUES (
                @id, @targetType, @roomId, @targetUserId, @reporterId, 'Scam', 'Note', @status, @now, 1
            );
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@targetType", targetType);
        cmd.Parameters.AddWithValue("@roomId", (object?)roomId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@targetUserId", (object?)targetUserId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@reporterId", reporterId);
        cmd.Parameters.AddWithValue("@status", status);
        cmd.Parameters.AddWithValue("@now", FixedNow.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }
}
