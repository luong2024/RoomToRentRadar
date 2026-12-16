using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadarUnitTests.TestInfrastructure;

namespace RoomToRentRadarUnitTests.Api;

/// <summary>
/// US21 / T21.1 end-to-end HTTP integration tests for Admin Dashboard Summary,
/// Reference Campus Master-Data Management, and Audit Log Explorer
/// (AC1–AC4, BR-ADM-05..07, ADR-012).
/// </summary>
[TestFixture]
public class AdminDashboardAndCampusEndpointsIntegrationTests
{
    private const string JwtSigningKey = "integration-test-signing-key-at-least-32-bytes-long!!";
    private const string AdminEmail = "admin@roomtorentradar.local";
    private const string AdminPassword = "Admin@12345";
    private const string StudentEmail = "student@roomtorentradar.local";
    private const string StudentPassword = "Student@123";
    private const string VerifiedLandlordEmail = "seed-landlord@roomtorentradar.local";
    private const string VerifiedLandlordPassword = "Landlord@123";

    private string _dbPath = null!;
    private string _mediaRoot = null!;
    private TestEmailSenderCapture _emailCapture = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    [SetUp]
    public void SetUp()
    {
        var suffix = Guid.NewGuid().ToString("N");
        _dbPath = Path.Combine(Path.GetTempPath(), $"rtrr-admin-us21-{suffix}.db");
        _mediaRoot = Path.Combine(Path.GetTempPath(), $"rtrr-admin-us21-media-{suffix}");
        Directory.CreateDirectory(_mediaRoot);
        _emailCapture = new TestEmailSenderCapture();

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(webHost =>
        {
            webHost.UseEnvironment("Development");
            webHost.UseSetting("DatabaseProvider", "Sqlite");
            webHost.UseSetting("Sqlite:ConnectionString", $"Data Source={_dbPath};Mode=ReadWriteCreate");
            webHost.UseSetting("Sqlite:SeedDemoRooms", "false");
            webHost.UseSetting("Sqlite:SeedExtendedDemoData", "false");
            webHost.UseSetting("Jwt:SigningKey", JwtSigningKey);
            webHost.UseSetting("Jwt:Issuer", "RoomToRentRadar.Api");
            webHost.UseSetting("Jwt:Audience", "RoomToRentRadar.Client");
            webHost.UseSetting("Media:RootPath", _mediaRoot);
            webHost.UseSetting("Media:PublicBaseUrl", "http://localhost:5000");
            webHost.UseSetting("Media:PhotoCleanupEnabled", "false");
            webHost.UseSetting("Push:UseMock", "true");
            webHost.ConfigureServices(services => TestEmailSenderCapture.Register(services, _emailCapture));
        });

        _client = _factory.CreateClient();
    }

    [TearDown]
    public void TearDown()
    {
        _client.Dispose();
        _factory.Dispose();
        SqliteTempFileCleanup.DeleteWithSidecars(_dbPath);

        if (Directory.Exists(_mediaRoot))
        {
            Directory.Delete(_mediaRoot, recursive: true);
        }
    }

    [Test]
    public async Task AdminEndpoints_EnforceAdminPolicy_Anonymous401AndNonAdmin403()
    {
        var studentToken = await LoginAsync(StudentEmail, StudentPassword);
        var landlordToken = await LoginAsync(VerifiedLandlordEmail, VerifiedLandlordPassword);

        var endpoints = new (HttpMethod Method, string Url, object? Body)[]
        {
            (HttpMethod.Get, "/api/admin/dashboard/summary", null),
            (HttpMethod.Get, "/api/admin/campuses", null),
            (HttpMethod.Get, "/api/admin/campuses/ICTU", null),
            (HttpMethod.Put, "/api/admin/campuses/ICTU", new UpdateAdminCampusRequest("ICTU", "ICTU", null, 21.5851, 105.8066, true)),
            (HttpMethod.Get, "/api/admin/audit-logs", null)
        };

        foreach (var (method, url, body) in endpoints)
        {
            using var anon = await SendAsync(method, url, token: null, body: body, ifMatch: "\"1\"");
            Assert.That(anon.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized), $"{method} {url} anonymous");

            using var student = await SendAsync(method, url, token: studentToken, body: body, ifMatch: "\"1\"");
            Assert.That(student.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), $"{method} {url} student");

            using var landlord = await SendAsync(method, url, token: landlordToken, body: body, ifMatch: "\"1\"");
            Assert.That(landlord.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), $"{method} {url} landlord");
        }
    }

    [Test]
    public async Task AdminDashboardSummary_ReturnsRealTimeKpiCounters()
    {
        var adminToken = await LoginAsync(AdminEmail, AdminPassword);

        using var response = await SendAsync(HttpMethod.Get, "/api/admin/dashboard/summary", adminToken);
        var payload = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), payload);

        using var doc = JsonDocument.Parse(payload);
        var root = doc.RootElement;
        var usersByRole = root.GetProperty("usersByRole");

        Assert.Multiple(() =>
        {
            Assert.That(usersByRole.GetProperty("totalAdmins").GetInt32(), Is.GreaterThanOrEqualTo(1));
            Assert.That(usersByRole.GetProperty("totalStudents").GetInt32(), Is.GreaterThanOrEqualTo(1));
            Assert.That(usersByRole.GetProperty("totalLandlords").GetInt32(), Is.GreaterThanOrEqualTo(1));
            Assert.That(usersByRole.GetProperty("totalUsers").GetInt32(), Is.EqualTo(
                usersByRole.GetProperty("totalAdmins").GetInt32() +
                usersByRole.GetProperty("totalStudents").GetInt32() +
                usersByRole.GetProperty("totalLandlords").GetInt32()));
            Assert.That(root.TryGetProperty("pendingLandlordsCount", out _), Is.True);
            Assert.That(root.GetProperty("listings").TryGetProperty("activeCount", out _), Is.True);
            Assert.That(root.GetProperty("listings").TryGetProperty("suspendedCount", out _), Is.True);
            Assert.That(root.GetProperty("listings").TryGetProperty("lowRatedFlaggedCount", out _), Is.True);
            Assert.That(root.TryGetProperty("openReportsCount", out _), Is.True);
        });
    }

    [Test]
    public async Task AdminCampuses_ListCampuses_Returns200WithOrderedAdminCampusDtos()
    {
        var adminToken = await LoginAsync(AdminEmail, AdminPassword);

        using var response = await SendAsync(HttpMethod.Get, "/api/admin/campuses", adminToken);
        var payload = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), payload);

        using var doc = JsonDocument.Parse(payload);
        var items = doc.RootElement.EnumerateArray().ToList();
        Assert.That(items.Count, Is.EqualTo(8), payload);

        var first = items[0];
        Assert.Multiple(() =>
        {
            Assert.That(first.GetProperty("id").GetString(), Is.EqualTo("ICTU"));
            Assert.That(first.GetProperty("isDefault").GetBoolean(), Is.True);
            Assert.That(first.TryGetProperty("name", out _), Is.True);
            Assert.That(first.TryGetProperty("shortName", out _), Is.True);
            Assert.That(first.TryGetProperty("address", out _), Is.True);
            Assert.That(first.TryGetProperty("latitude", out _), Is.True);
            Assert.That(first.TryGetProperty("longitude", out _), Is.True);
            Assert.That(first.TryGetProperty("isCoordinatesVerified", out _), Is.True);
            Assert.That(first.TryGetProperty("sortOrder", out _), Is.True);
            Assert.That(first.TryGetProperty("updatedAtUtc", out _), Is.True);
            Assert.That(first.GetProperty("version").GetInt64(), Is.GreaterThanOrEqualTo(1));
        });

        var sortKeys = items
            .Select(e => (
                IsDefault: e.GetProperty("isDefault").GetBoolean(),
                SortOrder: e.GetProperty("sortOrder").GetInt32(),
                Id: e.GetProperty("id").GetString()!))
            .ToList();

        var expectedOrder = sortKeys
            .OrderByDescending(k => k.IsDefault)
            .ThenBy(k => k.SortOrder)
            .ThenBy(k => k.Id, StringComparer.Ordinal)
            .ToList();

        Assert.That(sortKeys, Is.EqualTo(expectedOrder));
    }

    [Test]
    public async Task AdminCampuses_UpdateAndConcurrencyAndPublicReflection_WorksEndToEnd()
    {
        var adminToken = await LoginAsync(AdminEmail, AdminPassword);

        // 1. Get campus + ETag
        using var getRes = await SendAsync(HttpMethod.Get, "/api/admin/campuses/ICTU", adminToken);
        Assert.That(getRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var etag = getRes.Headers.ETag?.Tag;
        Assert.That(etag, Is.EqualTo("\"1\""));

        // 2. Missing If-Match -> 428 ProblemDetails
        var updateBody = new UpdateAdminCampusRequest(
            Name: "Trường ĐH CNTT & TT - Thái Nguyên",
            ShortName: "ICTU",
            Address: "Đường Z115, Quyết Thắng, TP. Thái Nguyên",
            Latitude: 21.5852,
            Longitude: 105.8067,
            IsCoordinatesVerified: true);

        using var missingIfMatch = await SendAsync(HttpMethod.Put, "/api/admin/campuses/ICTU", adminToken, updateBody);
        await AssertProblemAsync(missingIfMatch, HttpStatusCode.PreconditionRequired, ProblemCodes.IfMatchRequired);

        // 3. Stale/weak If-Match -> 412 ProblemDetails
        using var weakIfMatch = await SendAsync(HttpMethod.Put, "/api/admin/campuses/ICTU", adminToken, updateBody, ifMatch: "W/\"1\"");
        await AssertProblemAsync(weakIfMatch, HttpStatusCode.PreconditionFailed, ProblemCodes.EtagMismatch);

        // 4. Invalid coordinates -> 400 ProblemDetails
        var invalidBody = updateBody with { Latitude = 95.0 };
        using var invalidRes = await SendAsync(HttpMethod.Put, "/api/admin/campuses/ICTU", adminToken, invalidBody, ifMatch: etag);
        await AssertProblemAsync(invalidRes, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);

        // 5. Concurrent update race: 2 requests with same If-Match "1" -> one 200, one 412/409
        var t1 = SendAsync(HttpMethod.Put, "/api/admin/campuses/ICTU", adminToken, updateBody, ifMatch: etag);
        var t2 = SendAsync(HttpMethod.Put, "/api/admin/campuses/ICTU", adminToken, updateBody, ifMatch: etag);
        var results = await Task.WhenAll(t1, t2);
        using var r1 = results[0];
        using var r2 = results[1];

        var statuses = new[] { r1.StatusCode, r2.StatusCode };
        Assert.That(statuses, Does.Contain(HttpStatusCode.OK));
        Assert.That(
            statuses.Any(s => s is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict),
            Is.True,
            $"Expected one conflict/precondition failure, got {r1.StatusCode} & {r2.StatusCode}");

        // 6. Public /api/campuses reflects updated campus immediately without redeploying
        using var publicRes = await _client.GetAsync("/api/campuses");
        var publicJson = await publicRes.Content.ReadAsStringAsync();
        Assert.That(publicRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(publicJson, Does.Contain("Trường ĐH CNTT & TT - Thái Nguyên"));

        // 7. AuditLogs records CAMPUS_UPDATED and is filterable by action & actor
        using var auditRes = await SendAsync(
            HttpMethod.Get,
            "/api/admin/audit-logs?action=CAMPUS_UPDATED&pageNumber=1&pageSize=10",
            adminToken);
        var auditJson = await auditRes.Content.ReadAsStringAsync();
        Assert.That(auditRes.StatusCode, Is.EqualTo(HttpStatusCode.OK), auditJson);
        Assert.That(auditJson, Does.Contain("CAMPUS_UPDATED"));
        Assert.That(auditJson, Does.Contain("ICTU"));
    }

    [Test]
    public async Task AdminCampuses_UnknownCampusId_Returns404ProblemDetails()
    {
        var adminToken = await LoginAsync(AdminEmail, AdminPassword);

        using var getRes = await SendAsync(HttpMethod.Get, "/api/admin/campuses/UNKNOWN", adminToken);
        await AssertProblemAsync(getRes, HttpStatusCode.NotFound, ProblemCodes.NotFound);

        var body = new UpdateAdminCampusRequest("Unknown", "UNK", null, 21.5, 105.8, false);
        using var putRes = await SendAsync(HttpMethod.Put, "/api/admin/campuses/UNKNOWN", adminToken, body, ifMatch: "\"1\"");
        await AssertProblemAsync(putRes, HttpStatusCode.NotFound, ProblemCodes.NotFound);
    }

    [Test]
    public async Task AdminAuditLogs_FilterByActor_ReturnsMatchingEntries()
    {
        var adminToken = await LoginAsync(AdminEmail, AdminPassword);

        var updateBody = new UpdateAdminCampusRequest(
            Name: "Trường ĐH CNTT & TT",
            ShortName: "ICTU",
            Address: "Quyết Thắng, Thái Nguyên",
            Latitude: 21.5851,
            Longitude: 105.8066,
            IsCoordinatesVerified: true);

        using var updateRes = await SendAsync(
            HttpMethod.Put,
            "/api/admin/campuses/ICTU",
            adminToken,
            updateBody,
            ifMatch: "\"1\"");
        Assert.That(updateRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        using var matchRes = await SendAsync(
            HttpMethod.Get,
            $"/api/admin/audit-logs?actor={Uri.EscapeDataString(AdminEmail)}&pageNumber=1&pageSize=10",
            adminToken);
        var matchPayload = await matchRes.Content.ReadAsStringAsync();
        Assert.That(matchRes.StatusCode, Is.EqualTo(HttpStatusCode.OK), matchPayload);

        using var matchDoc = JsonDocument.Parse(matchPayload);
        Assert.That(matchDoc.RootElement.GetProperty("totalCount").GetInt32(), Is.GreaterThanOrEqualTo(1));

        using var noMatchRes = await SendAsync(
            HttpMethod.Get,
            "/api/admin/audit-logs?actor=nonexistent-actor-xyz&pageNumber=1&pageSize=10",
            adminToken);
        var noMatchPayload = await noMatchRes.Content.ReadAsStringAsync();
        Assert.That(noMatchRes.StatusCode, Is.EqualTo(HttpStatusCode.OK), noMatchPayload);

        using var noMatchDoc = JsonDocument.Parse(noMatchPayload);
        Assert.That(noMatchDoc.RootElement.GetProperty("totalCount").GetInt32(), Is.Zero);
    }

    [Test]
    public async Task AdminAuditLogs_InvalidDateRange_Returns400ProblemDetails()
    {
        var adminToken = await LoginAsync(AdminEmail, AdminPassword);

        using var res = await SendAsync(
            HttpMethod.Get,
            "/api/admin/audit-logs?fromUtc=2026-12-15T00:00:00Z&toUtc=2026-12-14T00:00:00Z",
            adminToken);

        await AssertProblemAsync(res, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
    }

    private async Task<string> LoginAsync(string email, string password)
    {
        using var response = await _client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(email, password));
        var payload = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), payload);

        using var doc = JsonDocument.Parse(payload);
        return doc.RootElement.GetProperty("accessToken").GetString()!;
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string url,
        string? token,
        object? body = null,
        string? ifMatch = null)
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

        return await _client.SendAsync(request);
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
}
