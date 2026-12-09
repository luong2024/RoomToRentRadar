using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadarUnitTests.TestInfrastructure;

namespace RoomToRentRadarUnitTests.Api;

/// <summary>
/// US19 / T19.3 end-to-end HTTP integration tests for Admin Landlord Verification (UC-40)
/// and User Account Management (UC-45) through the real ASP.NET Core pipeline, JWT auth,
/// AdminPolicy, SQLite datastore, AuditLogs and Notifications (BR-ADM-01..04, ADR-012).
/// </summary>
[TestFixture]
public class AdminLandlordAndUserEndpointsIntegrationTests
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
        _dbPath = Path.Combine(Path.GetTempPath(), $"rtrr-admin-us19-{suffix}.db");
        _mediaRoot = Path.Combine(Path.GetTempPath(), $"rtrr-admin-us19-media-{suffix}");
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

    // ------------------------------------------------------------------- RBAC / AdminPolicy (AC4, BR-ADM-04)

    [Test]
    public async Task AllSevenAdminEndpoints_Anonymous_Return401Unauthorized()
    {
        var requests = new[]
        {
            (HttpMethod.Get, "/api/admin/landlords", (object?)null, (string?)null),
            (HttpMethod.Post, "/api/admin/landlords/u-1/approve", null, "\"1\""),
            (HttpMethod.Post, "/api/admin/landlords/u-1/reject", new ReasonRequest("Reason"), "\"1\""),
            (HttpMethod.Get, "/api/admin/users", null, null),
            (HttpMethod.Get, "/api/admin/users/u-1", null, null),
            (HttpMethod.Post, "/api/admin/users/u-1/lock", new ReasonRequest("Reason"), "\"1\""),
            (HttpMethod.Post, "/api/admin/users/u-1/unlock", null, "\"1\"")
        };

        foreach (var (method, url, body, ifMatch) in requests)
        {
            using var response = await SendAsync(method, url, token: null, body: body, ifMatch: ifMatch);
            await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "UNAUTHORIZED");
        }
    }

    [Test]
    public async Task AllSevenAdminEndpoints_StudentAndLandlord_Return403Forbidden()
    {
        var studentToken = (await LoginAsync(StudentEmail, StudentPassword)).AccessToken;
        var verifiedLandlordToken = (await LoginAsync(VerifiedLandlordEmail, VerifiedLandlordPassword)).AccessToken;
        var pendingLandlord = await RegisterAsync("pending-rbac@example.com", "Landlord@123", "Pending RBAC", "Landlord", "0911000001");

        var requests = new[]
        {
            (HttpMethod.Get, "/api/admin/landlords", (object?)null, (string?)null),
            (HttpMethod.Post, $"/api/admin/landlords/{pendingLandlord.UserId}/approve", null, "\"1\""),
            (HttpMethod.Post, $"/api/admin/landlords/{pendingLandlord.UserId}/reject", new ReasonRequest("Reason"), "\"1\""),
            (HttpMethod.Get, "/api/admin/users", null, null),
            (HttpMethod.Get, $"/api/admin/users/{pendingLandlord.UserId}", null, null),
            (HttpMethod.Post, $"/api/admin/users/{pendingLandlord.UserId}/lock", new ReasonRequest("Reason"), "\"1\""),
            (HttpMethod.Post, $"/api/admin/users/{pendingLandlord.UserId}/unlock", null, "\"1\"")
        };

        foreach (var token in new[] { studentToken, verifiedLandlordToken, pendingLandlord.AccessToken })
        {
            foreach (var (method, url, body, ifMatch) in requests)
            {
                using var response = await SendAsync(method, url, token, body, ifMatch);
                await AssertProblemAsync(response, HttpStatusCode.Forbidden, "FORBIDDEN");
            }
        }
    }

    [Test]
    public async Task LockUser_SelfOrAnotherAdmin_Returns403ForbiddenRole()
    {
        var adminAuth = await LoginAsync(AdminEmail, AdminPassword);
        SeedAdmin("admin-second", "admin2@roomtorentradar.local");

        using var getSelf = await SendAsync(HttpMethod.Get, $"/api/admin/users/{adminAuth.UserId}", adminAuth.AccessToken);
        var selfEtag = getSelf.Headers.ETag!.Tag;

        using var selfLock = await SendAsync(
            HttpMethod.Post,
            $"/api/admin/users/{adminAuth.UserId}/lock",
            adminAuth.AccessToken,
            new ReasonRequest("Trying to lock myself"),
            ifMatch: selfEtag);

        using var otherAdminLock = await SendAsync(
            HttpMethod.Post,
            "/api/admin/users/admin-second/lock",
            adminAuth.AccessToken,
            new ReasonRequest("Trying to lock another admin"),
            ifMatch: "\"1\"");

        await AssertProblemAsync(selfLock, HttpStatusCode.Forbidden, "FORBIDDEN_ROLE");
        await AssertProblemAsync(otherAdminLock, HttpStatusCode.Forbidden, "FORBIDDEN_ROLE");
    }

    // ------------------------------------------------------------------- If-Match / ETag & Concurrency (BR-ADM-04, ADR-012)

    [Test]
    public async Task AllMutatingEndpoints_MissingWeakOrStaleIfMatch_Return428And412()
    {
        var admin = await LoginAsync(AdminEmail, AdminPassword);
        var landlord = await RegisterAsync("etag-ll@example.com", "Landlord@123", "ETag Landlord", "Landlord", "0911000010");
        var student = await RegisterAsync("etag-st@example.com", "Student@123", "ETag Student", "Student", "0911000011");

        // Missing If-Match -> 428 IF_MATCH_REQUIRED
        using (var r1 = await SendAsync(HttpMethod.Post, $"/api/admin/landlords/{landlord.UserId}/approve", admin.AccessToken))
            await AssertProblemAsync(r1, HttpStatusCode.PreconditionRequired, "IF_MATCH_REQUIRED");
        using (var r2 = await SendAsync(HttpMethod.Post, $"/api/admin/landlords/{landlord.UserId}/reject", admin.AccessToken, new ReasonRequest("Invalid phone")))
            await AssertProblemAsync(r2, HttpStatusCode.PreconditionRequired, "IF_MATCH_REQUIRED");
        using (var r3 = await SendAsync(HttpMethod.Post, $"/api/admin/users/{student.UserId}/lock", admin.AccessToken, new ReasonRequest("Spam")))
            await AssertProblemAsync(r3, HttpStatusCode.PreconditionRequired, "IF_MATCH_REQUIRED");
        using (var r4 = await SendAsync(HttpMethod.Post, $"/api/admin/users/{student.UserId}/unlock", admin.AccessToken))
            await AssertProblemAsync(r4, HttpStatusCode.PreconditionRequired, "IF_MATCH_REQUIRED");

        // Weak and malformed If-Match -> 412 ETAG_MISMATCH
        foreach (var badEtag in new[] { "W/\"1\"", "\"not-a-number\"", "\"999\"" })
        {
            using var rApprove = await SendAsync(HttpMethod.Post, $"/api/admin/landlords/{landlord.UserId}/approve", admin.AccessToken, ifMatch: badEtag);
            await AssertProblemAsync(rApprove, HttpStatusCode.PreconditionFailed, "ETAG_MISMATCH");

            using var rLock = await SendAsync(HttpMethod.Post, $"/api/admin/users/{student.UserId}/lock", admin.AccessToken, new ReasonRequest("Spam"), ifMatch: badEtag);
            await AssertProblemAsync(rLock, HttpStatusCode.PreconditionFailed, "ETAG_MISMATCH");
        }

        // Stale If-Match -> 412 ETAG_MISMATCH
        using var getDetail = await SendAsync(HttpMethod.Get, $"/api/admin/users/{student.UserId}", admin.AccessToken);
        Assert.That(getDetail.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var initialEtag = getDetail.Headers.ETag?.Tag;
        Assert.That(initialEtag, Is.EqualTo("\"2\""));

        using var lockOk = await SendAsync(
            HttpMethod.Post,
            $"/api/admin/users/{student.UserId}/lock",
            admin.AccessToken,
            new ReasonRequest("Violation"),
            ifMatch: initialEtag);
        Assert.Multiple(() =>
        {
            Assert.That(lockOk.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(lockOk.Headers.ETag?.Tag, Is.EqualTo("\"3\""));
        });

        using var staleUnlock = await SendAsync(
            HttpMethod.Post,
            $"/api/admin/users/{student.UserId}/unlock",
            admin.AccessToken,
            ifMatch: initialEtag);
        await AssertProblemAsync(staleUnlock, HttpStatusCode.PreconditionFailed, "ETAG_MISMATCH");
    }

    [Test]
    public async Task ApproveLandlord_ConcurrentRequestsWithSameIfMatch_OnlyOneSucceeds()
    {
        var admin = await LoginAsync(AdminEmail, AdminPassword);
        var landlord = await RegisterAsync("race-approve@example.com", "Landlord@123", "Race Landlord", "Landlord", "0911000020");

        var task1 = SendAsync(HttpMethod.Post, $"/api/admin/landlords/{landlord.UserId}/approve", admin.AccessToken, ifMatch: "\"2\"");
        var task2 = SendAsync(HttpMethod.Post, $"/api/admin/landlords/{landlord.UserId}/approve", admin.AccessToken, ifMatch: "\"2\"");

        var responses = await Task.WhenAll(task1, task2);
        try
        {
            var statuses = responses.Select(r => r.StatusCode).ToArray();
            var okCount = statuses.Count(s => s == HttpStatusCode.OK);
            var conflictCount = statuses.Count(s => s is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed);

            Assert.Multiple(() =>
            {
                Assert.That(okCount, Is.EqualTo(1), $"Expected exactly 1 OK, got: {string.Join(", ", statuses)}");
                Assert.That(conflictCount, Is.EqualTo(1), $"Expected exactly 1 Conflict/PreconditionFailed, got: {string.Join(", ", statuses)}");
                Assert.That(CountAudit("LANDLORD_APPROVED", landlord.UserId), Is.EqualTo(1));
                Assert.That(CountNotifications("LandlordApproved", landlord.UserId), Is.EqualTo(1));
            });
        }
        finally
        {
            foreach (var r in responses) r.Dispose();
        }
    }

    [Test]
    public async Task ApproveAndRejectLandlord_ConcurrentRequestsWithSameIfMatch_OnlyOneWins()
    {
        var admin = await LoginAsync(AdminEmail, AdminPassword);
        var landlord = await RegisterAsync("race-split@example.com", "Landlord@123", "Race Split Landlord", "Landlord", "0911000021");

        var approveTask = SendAsync(HttpMethod.Post, $"/api/admin/landlords/{landlord.UserId}/approve", admin.AccessToken, ifMatch: "\"2\"");
        var rejectTask = SendAsync(HttpMethod.Post, $"/api/admin/landlords/{landlord.UserId}/reject", admin.AccessToken, new ReasonRequest("Phone invalid"), ifMatch: "\"2\"");

        var responses = await Task.WhenAll(approveTask, rejectTask);
        try
        {
            var statuses = responses.Select(r => r.StatusCode).ToArray();
            Assert.Multiple(() =>
            {
                Assert.That(statuses.Count(s => s == HttpStatusCode.OK), Is.EqualTo(1));
                Assert.That(statuses.Count(s => s is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed), Is.EqualTo(1));
                Assert.That(
                    CountAudit("LANDLORD_APPROVED", landlord.UserId) + CountAudit("LANDLORD_REJECTED", landlord.UserId),
                    Is.EqualTo(1));
            });
        }
        finally
        {
            foreach (var r in responses) r.Dispose();
        }
    }

    [Test]
    public async Task LockUser_ConcurrentRequestsWithSameIfMatch_OnlyOneSucceeds()
    {
        var admin = await LoginAsync(AdminEmail, AdminPassword);
        var student = await RegisterAsync("race-lock@example.com", "Student@123", "Race Student", "Student", "0911000022");

        var task1 = SendAsync(HttpMethod.Post, $"/api/admin/users/{student.UserId}/lock", admin.AccessToken, new ReasonRequest("Spam 1"), ifMatch: "\"2\"");
        var task2 = SendAsync(HttpMethod.Post, $"/api/admin/users/{student.UserId}/lock", admin.AccessToken, new ReasonRequest("Spam 2"), ifMatch: "\"2\"");

        var responses = await Task.WhenAll(task1, task2);
        try
        {
            var statuses = responses.Select(r => r.StatusCode).ToArray();
            Assert.Multiple(() =>
            {
                Assert.That(statuses.Count(s => s == HttpStatusCode.OK), Is.EqualTo(1));
                Assert.That(statuses.Count(s => s is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed), Is.EqualTo(1));
                Assert.That(CountAudit("USER_LOCKED", student.UserId), Is.EqualTo(1));
            });
        }
        finally
        {
            foreach (var r in responses) r.Dispose();
        }
    }

    // ------------------------------------------------------------------- Landlord Verification E2E (AC1, AC2, AC4)

    [Test]
    public async Task LandlordVerification_ApproveFlow_UpdatesVerificationNotifiesAuditsAndRefreshesClaim()
    {
        var admin = await LoginAsync(AdminEmail, AdminPassword);
        var older = await RegisterAsync("ll-older@example.com", "Landlord@123", "Older Landlord", "Landlord", "0911000031");
        await Task.Delay(25);
        var newer = await RegisterAsync("ll-newer@example.com", "Landlord@123", "Newer Landlord", "Landlord", "0911000032");

        using var listResp = await SendAsync(HttpMethod.Get, "/api/admin/landlords?pageNumber=1&pageSize=10", admin.AccessToken);
        Assert.That(listResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using (var listJson = JsonDocument.Parse(await listResp.Content.ReadAsStringAsync()))
        {
            var items = listJson.RootElement.GetProperty("items");
            Assert.That(items.GetArrayLength(), Is.GreaterThanOrEqualTo(2));
            var ids = items.EnumerateArray().Select(e => e.GetProperty("id").GetString()).ToList();
            Assert.That(ids.IndexOf(older.UserId), Is.LessThan(ids.IndexOf(newer.UserId)), "Queue must be oldest first");
        }

        // Approve older landlord
        using var approveResp = await SendAsync(
            HttpMethod.Post,
            $"/api/admin/landlords/{older.UserId}/approve",
            admin.AccessToken,
            ifMatch: "\"2\"");
        Assert.That(approveResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(approveResp.Headers.ETag?.Tag, Is.EqualTo("\"3\""));

        using (var detailJson = JsonDocument.Parse(await approveResp.Content.ReadAsStringAsync()))
        {
            Assert.Multiple(() =>
            {
                Assert.That(detailJson.RootElement.GetProperty("isVerified").GetBoolean(), Is.True);
                Assert.That(detailJson.RootElement.GetProperty("landlordVerificationStatus").GetString(), Is.EqualTo("Approved"));
                Assert.That(detailJson.RootElement.GetProperty("version").GetInt32(), Is.EqualTo(3));
            });
        }

        // Verify refresh token now yields is_verified = true (UC-40)
        using var refreshResp = await _client.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest(older.RefreshToken));
        Assert.That(refreshResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using (var refreshJson = JsonDocument.Parse(await refreshResp.Content.ReadAsStringAsync()))
        {
            var newAccessToken = refreshJson.RootElement.GetProperty("accessToken").GetString()!;
            var jwt = new JwtSecurityTokenHandler().ReadJwtToken(newAccessToken);
            Assert.That(jwt.Claims.FirstOrDefault(c => c.Type == "is_verified")?.Value, Is.EqualTo("true"));
        }

        // Audit + Notification written, and re-approving returns 409 INVALID_STATE_TRANSITION
        Assert.Multiple(() =>
        {
            Assert.That(CountAudit("LANDLORD_APPROVED", older.UserId), Is.EqualTo(1));
            Assert.That(CountNotifications("LandlordApproved", older.UserId), Is.EqualTo(1));
        });

        using var refreshedDetail = await SendAsync(HttpMethod.Get, $"/api/admin/users/{older.UserId}", admin.AccessToken);
        var currentEtag = refreshedDetail.Headers.ETag!.Tag;

        using var approveAgain = await SendAsync(
            HttpMethod.Post,
            $"/api/admin/landlords/{older.UserId}/approve",
            admin.AccessToken,
            ifMatch: currentEtag);
        await AssertProblemAsync(approveAgain, HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION");
    }

    [Test]
    public async Task LandlordVerification_RejectFlow_ValidatesReasonNotifiesAuditsAndRejectsNonLandlord()
    {
        var admin = await LoginAsync(AdminEmail, AdminPassword);
        var landlord = await RegisterAsync("ll-reject@example.com", "Landlord@123", "Reject Landlord", "Landlord", "0911000033");
        var student = await RegisterAsync("st-not-ll@example.com", "Student@123", "Not A Landlord", "Student", "0911000034");

        // Blank reason -> 400
        using var blankReason = await SendAsync(
            HttpMethod.Post,
            $"/api/admin/landlords/{landlord.UserId}/reject",
            admin.AccessToken,
            new ReasonRequest("   "),
            ifMatch: "\"2\"");
        await AssertProblemAsync(blankReason, HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        // Non-landlord target -> 400
        using var nonLandlord = await SendAsync(
            HttpMethod.Post,
            $"/api/admin/landlords/{student.UserId}/approve",
            admin.AccessToken,
            ifMatch: "\"2\"");
        await AssertProblemAsync(nonLandlord, HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        // Valid reject -> 200
        using var rejectOk = await SendAsync(
            HttpMethod.Post,
            $"/api/admin/landlords/{landlord.UserId}/reject",
            admin.AccessToken,
            new ReasonRequest("  Could not reach phone number  "),
            ifMatch: "\"2\"");
        Assert.That(rejectOk.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using (var detailJson = JsonDocument.Parse(await rejectOk.Content.ReadAsStringAsync()))
        {
            Assert.Multiple(() =>
            {
                Assert.That(detailJson.RootElement.GetProperty("isVerified").GetBoolean(), Is.False);
                Assert.That(detailJson.RootElement.GetProperty("landlordVerificationStatus").GetString(), Is.EqualTo("Rejected"));
                Assert.That(detailJson.RootElement.GetProperty("landlordRejectionReason").GetString(), Is.EqualTo("Could not reach phone number"));
            });
        }

        Assert.Multiple(() =>
        {
            Assert.That(CountAudit("LANDLORD_REJECTED", landlord.UserId), Is.EqualTo(1));
            Assert.That(CountNotifications("LandlordRejected", landlord.UserId), Is.EqualTo(1));
        });
    }

    // ------------------------------------------------------------------- User Lock/Unlock, Search & Token Revocation (AC3, AC4)

    [Test]
    public async Task UserManagement_LockRevokesRefreshTokensBlocksLoginAndUnlockRestoresAccess()
    {
        var admin = await LoginAsync(AdminEmail, AdminPassword);
        var student = await RegisterAsync("lock-target@example.com", "Student@123", "Tran Van Lock", "Student", "0911000040");

        // Filter search finds the student
        using var searchResp = await SendAsync(
            HttpMethod.Get,
            "/api/admin/users?search=Tran%20Van%20Lock&role=Student&status=Active",
            admin.AccessToken);
        Assert.That(searchResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using (var searchJson = JsonDocument.Parse(await searchResp.Content.ReadAsStringAsync()))
        {
            Assert.That(searchJson.RootElement.GetProperty("totalCount").GetInt32(), Is.EqualTo(1));
        }

        // Lock the student
        using var lockResp = await SendAsync(
            HttpMethod.Post,
            $"/api/admin/users/{student.UserId}/lock",
            admin.AccessToken,
            new ReasonRequest("Repeated fake reports"),
            ifMatch: "\"2\"");
        Assert.That(lockResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(lockResp.Headers.ETag?.Tag, Is.EqualTo("\"3\""));

        // Immediate refresh token revocation (AC3, BR-ADM-02)
        using var refreshAfterLock = await _client.PostAsJsonAsync(
            "/api/auth/refresh",
            new RefreshTokenRequest(student.RefreshToken));
        Assert.That(refreshAfterLock.StatusCode, Is.AnyOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden));

        // Password login blocked with 403 ACCOUNT_LOCKED
        using var loginAfterLock = await _client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("lock-target@example.com", "Student@123"));
        await AssertProblemAsync(loginAfterLock, HttpStatusCode.Forbidden, "ACCOUNT_LOCKED");

        // Audit log written without secrets
        var lockAuditDetails = ReadLatestAuditDetails("USER_LOCKED", student.UserId);
        Assert.Multiple(() =>
        {
            Assert.That(CountAudit("USER_LOCKED", student.UserId), Is.EqualTo(1));
            Assert.That(lockAuditDetails, Does.Not.Contain("Student@123"));
            Assert.That(lockAuditDetails, Does.Not.Contain(student.RefreshToken));
        });

        // Locking an already admin-locked user with current ETag returns 409 INVALID_STATE_TRANSITION (UC-45 E2, BR-ADM-02)
        using var lockAgain = await SendAsync(
            HttpMethod.Post,
            $"/api/admin/users/{student.UserId}/lock",
            admin.AccessToken,
            new ReasonRequest("Second lock attempt"),
            ifMatch: "\"3\"");
        await AssertProblemAsync(lockAgain, HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION");

        // Unlock restores login access
        using var unlockResp = await SendAsync(
            HttpMethod.Post,
            $"/api/admin/users/{student.UserId}/unlock",
            admin.AccessToken,
            ifMatch: "\"3\"");
        Assert.That(unlockResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(unlockResp.Headers.ETag?.Tag, Is.EqualTo("\"4\""));
        Assert.That(CountAudit("USER_UNLOCKED", student.UserId), Is.EqualTo(1));

        var loginAfterUnlock = await LoginAsync("lock-target@example.com", "Student@123");
        Assert.That(loginAfterUnlock.AccessToken, Is.Not.Empty);

        // Unlocking an active (not locked) user returns 409 INVALID_STATE_TRANSITION
        using var latestDetail = await SendAsync(HttpMethod.Get, $"/api/admin/users/{student.UserId}", admin.AccessToken);
        var latestEtag = latestDetail.Headers.ETag!.Tag;

        using var unlockAgain = await SendAsync(
            HttpMethod.Post,
            $"/api/admin/users/{student.UserId}/unlock",
            admin.AccessToken,
            ifMatch: latestEtag);
        await AssertProblemAsync(unlockAgain, HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION");
    }

    [Test]
    public async Task GetAdminUser_MissingUser_Returns404NotFound()
    {
        var admin = await LoginAsync(AdminEmail, AdminPassword);

        using var response = await SendAsync(HttpMethod.Get, "/api/admin/users/does-not-exist", admin.AccessToken);

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "NOT_FOUND");
    }

    // ------------------------------------------------------------------- Helpers

    private sealed record AuthSession(string UserId, string AccessToken, string RefreshToken);

    private async Task<AuthSession> LoginAsync(string email, string password)
    {
        using var response = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password));
        var payload = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), payload);

        using var doc = JsonDocument.Parse(payload);
        var root = doc.RootElement;
        return new AuthSession(
            root.GetProperty("user").GetProperty("id").GetString()!,
            root.GetProperty("accessToken").GetString()!,
            root.GetProperty("refreshToken").GetString()!);
    }

    private async Task<AuthSession> RegisterAsync(
        string email,
        string password,
        string fullName,
        string role,
        string phoneNumber)
    {
        using var response = await _client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterUserRequest(
                Email: email,
                Password: password,
                FullName: fullName,
                Role: role,
                PhoneNumber: phoneNumber,
                AcceptedTerms: true,
                TermsVersion: "1.0"));
        var payload = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created), payload);

        using var verifyResponse = await _client.PostAsJsonAsync(
            "/api/auth/verify-email",
            new VerifyEmailRequest(email, _emailCapture.GetRequiredOtp(email)));
        var verifyPayload = await verifyResponse.Content.ReadAsStringAsync();
        Assert.That(verifyResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), verifyPayload);

        using var doc = JsonDocument.Parse(verifyPayload);
        var root = doc.RootElement;
        return new AuthSession(
            root.GetProperty("user").GetProperty("id").GetString()!,
            root.GetProperty("accessToken").GetString()!,
            root.GetProperty("refreshToken").GetString()!);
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

    private SqliteConnection OpenConnection()
    {
        var dbContext = _factory.Services.GetRequiredService<SqliteDbContext>();
        return dbContext.CreateOpenConnection();
    }

    private void SeedAdmin(string id, string email)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Users (
                Id, Email, NormalizedEmail, FullName, PasswordHash, Role, AuthProvider,
                SsoSubjectId, PhoneNumber, StudentCode, IsVerified, FailedLoginCount,
                LockoutEndUtc, CreatedAtUtc, UpdatedAtUtc, SelectedCampusId, PreferredLanguage,
                Version, IsLockedByAdmin
            ) VALUES (
                @id, @email, @normalizedEmail, 'Second Admin', NULL, 'Admin', 'Local',
                NULL, NULL, NULL, 1, 0,
                NULL, @now, @now, 'ICTU', 'en',
                1, 0
            );
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@email", email);
        command.Parameters.AddWithValue("@normalizedEmail", email.ToLowerInvariant());
        command.Parameters.AddWithValue("@now", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();
    }

    private int CountAudit(string action, string entityId)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(1) FROM AuditLogs WHERE Action = @action AND EntityId = @entityId;";
        command.Parameters.AddWithValue("@action", action);
        command.Parameters.AddWithValue("@entityId", entityId);
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private string ReadLatestAuditDetails(string action, string entityId)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COALESCE(DetailsJson, '')
            FROM AuditLogs
            WHERE Action = @action AND EntityId = @entityId
            ORDER BY TimestampUtc DESC
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("@action", action);
        command.Parameters.AddWithValue("@entityId", entityId);
        return Convert.ToString(command.ExecuteScalar(), CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private int CountNotifications(string type, string userId)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(1) FROM Notifications
            WHERE Type = @type AND UserId = @userId;
            """;
        command.Parameters.AddWithValue("@type", type);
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
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"), payload);
        });

        using var problem = JsonDocument.Parse(payload);
        Assert.That(problem.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(expectedCode), payload);
    }
}
