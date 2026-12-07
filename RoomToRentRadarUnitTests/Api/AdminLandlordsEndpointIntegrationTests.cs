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
using RoomToRentRadar.Ports.Contracts.Requests.Auth;

namespace RoomToRentRadarUnitTests.Api;

/// <summary>
/// US08 / T08.5 / UC-40 / BR-AUTH-03 end-to-end pending-landlord queue through the real HTTP pipeline:
/// Admin-only RBAC, oldest-first least-privilege projection, paging validation and approval removal.
/// </summary>
[TestFixture]
public class AdminLandlordsEndpointIntegrationTests
{
    private const string JwtSigningKey = "integration-test-signing-key-at-least-32-bytes-long!!";
    private const string AdminEmail = "admin@roomtorentradar.local";
    private const string AdminPassword = "Admin@12345";
    private const string StudentEmail = "student@roomtorentradar.local";
    private const string StudentPassword = "Student@123";
    private const string LandlordEmail = "seed-landlord@roomtorentradar.local";
    private const string LandlordPassword = "Landlord@123";

    /// <summary>Older than the configured seed accounts (2026-11-01T08:00Z), so seeded rows sort last.</summary>
    private static readonly DateTime SeedAccountCreatedAtUtc = new(2026, 10, 1, 8, 0, 0, DateTimeKind.Utc);

    private string _mediaRoot = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    [SetUp]
    public void SetUp()
    {
        _mediaRoot = Path.Combine(Path.GetTempPath(), "rtrr-admin-landlords-" + Guid.NewGuid().ToString("N"));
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
    public async Task ListPendingLandlords_Anonymous_Returns401()
    {
        var response = await _client.GetAsync("/api/admin/landlords");

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "UNAUTHORIZED");
    }

    [Test]
    public async Task ListPendingLandlords_StudentAndLandlord_Return403()
    {
        var studentToken = await LoginAsync(StudentEmail, StudentPassword);
        var landlordToken = await LoginAsync(LandlordEmail, LandlordPassword);

        var studentResponse = await SendAsync(HttpMethod.Get, "/api/admin/landlords", studentToken);
        var landlordResponse = await SendAsync(HttpMethod.Get, "/api/admin/landlords", landlordToken);

        await AssertProblemAsync(studentResponse, HttpStatusCode.Forbidden, "FORBIDDEN");
        await AssertProblemAsync(landlordResponse, HttpStatusCode.Forbidden, "FORBIDDEN");
    }

    // ------------------------------------------------------------------- queue

    [Test]
    public async Task ListPendingLandlords_Admin_ReturnsOnlyUnverifiedLandlordsOldestFirst()
    {
        var adminToken = await LoginAsync(AdminEmail, AdminPassword);
        var now = DateTime.UtcNow;
        SeedLandlord("pending-old", "pending-old@example.com", isVerified: false, SeedAccountCreatedAtUtc, "0912345601");
        SeedLandlord("pending-new", "pending-new@example.com", isVerified: false, SeedAccountCreatedAtUtc.AddHours(1), "0912345602");
        SeedLandlord("already-verified", "already-verified@example.com", isVerified: true, now.AddHours(-4), null);

        var response = await SendAsync(HttpMethod.Get, "/api/admin/landlords?pageNumber=1&pageSize=50", adminToken);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = body.RootElement;
        var items = root.GetProperty("items");

        Assert.Multiple(() =>
        {
            Assert.That(root.GetProperty("totalCount").GetInt32(), Is.EqualTo(items.GetArrayLength()));
            Assert.That(root.GetProperty("pageNumber").GetInt32(), Is.EqualTo(1));
            Assert.That(root.GetProperty("pageSize").GetInt32(), Is.EqualTo(50));

            Assert.That(items[0].GetProperty("id").GetString(), Is.EqualTo("pending-old"));
            Assert.That(items[1].GetProperty("id").GetString(), Is.EqualTo("pending-new"));
            Assert.That(items[0].GetProperty("fullName").GetString(), Is.EqualTo("Pending Test Landlord"));
            Assert.That(items[0].GetProperty("email").GetString(), Is.EqualTo("pending-old@example.com"));
            Assert.That(items[0].GetProperty("phoneNumber").GetString(), Is.EqualTo("0912345601"));
            Assert.That(items[0].GetProperty("createdAtUtc").GetString(), Is.Not.Null.And.Not.Empty);

            Assert.That(IdsOf(items), Does.Not.Contain("already-verified"));
            Assert.That(IdsOf(items), Does.Not.Contain("seed-landlord"));
            Assert.That(IdsOf(items), Does.Not.Contain("seed-student"));
            Assert.That(IdsOf(items), Does.Not.Contain("seed-admin"));

            Assert.That(IsAscendingByCreatedAtUtc(items), Is.True, "the queue must be oldest first");

            // Least privilege: no credentials or SSO identifiers in the projection.
            Assert.That(items[0].TryGetProperty("passwordHash", out _), Is.False);
            Assert.That(items[0].TryGetProperty("ssoSubjectId", out _), Is.False);
        });
    }

    [Test]
    public async Task ListPendingLandlords_Admin_SecondPageWithPageSizeTwoContinuesOldestFirst()
    {
        var adminToken = await LoginAsync(AdminEmail, AdminPassword);
        SeedLandlord("pending-old", "pending-old@example.com", isVerified: false, SeedAccountCreatedAtUtc);
        SeedLandlord("pending-new", "pending-new@example.com", isVerified: false, SeedAccountCreatedAtUtc.AddHours(1));

        var firstPage = await SendAsync(HttpMethod.Get, "/api/admin/landlords?pageNumber=1&pageSize=2", adminToken);
        var secondPage = await SendAsync(HttpMethod.Get, "/api/admin/landlords?pageNumber=2&pageSize=2", adminToken);

        using var firstBody = JsonDocument.Parse(await firstPage.Content.ReadAsStringAsync());
        using var secondBody = JsonDocument.Parse(await secondPage.Content.ReadAsStringAsync());
        var firstPageIds = IdsOf(firstBody.RootElement.GetProperty("items"));
        var secondPageIds = IdsOf(secondBody.RootElement.GetProperty("items"));

        Assert.Multiple(() =>
        {
            Assert.That(firstPage.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(secondPage.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(firstPageIds, Is.EqualTo(new[] { "pending-old", "pending-new" }));
            Assert.That(firstPageIds, Does.Not.Contain("seed-landlord-pending"),
                "the seeded pending landlord is newer, so it belongs to a later page");
            Assert.That(secondPageIds, Does.Not.Contain("pending-old"));
            Assert.That(secondPageIds, Does.Not.Contain("pending-new"));
            Assert.That(firstBody.RootElement.GetProperty("pageSize").GetInt32(), Is.EqualTo(2));
            Assert.That(secondBody.RootElement.GetProperty("pageNumber").GetInt32(), Is.EqualTo(2));
        });
    }

    [TestCase("pageNumber=0", "Page number must be at least 1.")]
    [TestCase("pageSize=51", "Page size must be between 1 and 50.")]
    public async Task ListPendingLandlords_InvalidPaging_Returns400ValidationFailed(
        string queryString,
        string expectedDetail)
    {
        var adminToken = await LoginAsync(AdminEmail, AdminPassword);

        var response = await SendAsync(HttpMethod.Get, $"/api/admin/landlords?{queryString}", adminToken);

        var payload = await response.Content.ReadAsStringAsync();
        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        Assert.That(payload, Does.Contain(expectedDetail));
    }

    // ------------------------------------------------------------------- approval

    [Test]
    public async Task ApproveLandlord_Admin_RemovesLandlordFromPendingQueue()
    {
        var adminToken = await LoginAsync(AdminEmail, AdminPassword);
        SeedLandlord("pending-to-approve", "pending-to-approve@example.com", isVerified: false, DateTime.UtcNow);

        var before = await SendAsync(HttpMethod.Get, "/api/admin/landlords?pageNumber=1&pageSize=50", adminToken);
        Assert.That(before.StatusCode, Is.EqualTo(HttpStatusCode.OK), await before.Content.ReadAsStringAsync());
        using (var body = JsonDocument.Parse(await before.Content.ReadAsStringAsync()))
        {
            Assert.That(IdsOf(body.RootElement.GetProperty("items")), Does.Contain("pending-to-approve"));
        }

        var approve = await SendAsync(
            HttpMethod.Patch,
            "/api/auth/admin/landlords/pending-to-approve/approve",
            adminToken);
        Assert.That(approve.StatusCode, Is.EqualTo(HttpStatusCode.OK), await approve.Content.ReadAsStringAsync());

        var after = await SendAsync(HttpMethod.Get, "/api/admin/landlords?pageNumber=1&pageSize=50", adminToken);
        Assert.That(after.StatusCode, Is.EqualTo(HttpStatusCode.OK), await after.Content.ReadAsStringAsync());
        using (var body = JsonDocument.Parse(await after.Content.ReadAsStringAsync()))
        {
            Assert.That(IdsOf(body.RootElement.GetProperty("items")), Does.Not.Contain("pending-to-approve"),
                "BR-AUTH-03: an approved landlord leaves the pending queue");
        }
    }

    // ----------------------------------------------------------------- helpers

    private static List<string?> IdsOf(JsonElement items) =>
        items.EnumerateArray().Select(item => item.GetProperty("id").GetString()).ToList();

    private static bool IsAscendingByCreatedAtUtc(JsonElement items)
    {
        var timestamps = items.EnumerateArray()
            .Select(item => DateTime.Parse(
                item.GetProperty("createdAtUtc").GetString()!,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind))
            .ToList();

        return timestamps.SequenceEqual(timestamps.OrderBy(timestamp => timestamp));
    }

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
        object? body = null)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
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

    private void SeedLandlord(
        string id,
        string email,
        bool isVerified,
        DateTime createdAtUtc,
        string? phoneNumber = "0912345678")
    {
        var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Users (
                Id, Email, NormalizedEmail, FullName, PasswordHash, Role, AuthProvider,
                SsoSubjectId, PhoneNumber, StudentCode, IsVerified, FailedLoginCount,
                LockoutEndUtc, CreatedAtUtc, UpdatedAtUtc, SelectedCampusId, PreferredLanguage, Version
            ) VALUES (
                @id, @email, @normalizedEmail, 'Pending Test Landlord', NULL, 'Landlord', 'Local',
                NULL, @phoneNumber, NULL, @isVerified, 0,
                NULL, @createdAtUtc, @createdAtUtc, 'ICTU', 'en', 1
            );
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@email", email);
        command.Parameters.AddWithValue("@normalizedEmail", email.ToLowerInvariant());
        command.Parameters.AddWithValue("@phoneNumber", (object?)phoneNumber ?? DBNull.Value);
        command.Parameters.AddWithValue("@isVerified", isVerified ? 1 : 0);
        command.Parameters.AddWithValue("@createdAtUtc", createdAtUtc.ToString("O", CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();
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
