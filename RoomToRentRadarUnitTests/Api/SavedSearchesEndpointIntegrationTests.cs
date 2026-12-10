using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Requests.SavedSearches;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.SavedSearches;

namespace RoomToRentRadarUnitTests.Api;

/// <summary>
/// US07 / T07.1: end-to-end tests for /api/me/saved-searches* (UC-07, UC-08, BR-SRCH-08, BR-ALR-01).
/// </summary>
[TestFixture]
public class SavedSearchesEndpointIntegrationTests
{
    private const string JwtSigningKey = "integration-test-signing-key-at-least-32-bytes-long!!";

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

    private async Task<string> RegisterAndGetTokenAsync(string email, string role = "Student")
    {
        var phone = role == "Landlord" ? "0912345678" : null;
        var studentCode = role == "Student" ? "DTC225180" : null;
        var response = await _client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterUserRequest(email, "StrongPass123", "Test User", role, phone, studentCode, AcceptedTerms: true, TermsVersion: "1.0"));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        var verifyResp = await _client.PostAsJsonAsync(
            "/api/auth/verify-email",
            new VerifyEmailRequest(email, _emailCapture.GetRequiredOtp(email)));
        Assert.That(verifyResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        using var body = JsonDocument.Parse(await verifyResp.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("accessToken").GetString()!;
    }

    private HttpRequestMessage AuthRequest(HttpMethod method, string url, string? token, object? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        if (token is not null)
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (body is not null)
        {
            req.Content = JsonContent.Create(body);
        }

        return req;
    }

    private static SearchCriteriaDto ValidCriteria() =>
        new("ICTU", 1_000_000, 3_000_000, 15, 30, new[] { RoomType.BoardingRoom }, 2.0, "distance",
            new[]
            {
                new GeoPointDto(21.580, 105.800),
                new GeoPointDto(21.580, 105.815),
                new GeoPointDto(21.592, 105.815)
            });

    [Test]
    public async Task Endpoints_UnauthenticatedAndWrongRole_EnforceAuthAndStudentPolicy()
    {
        var landlordToken = await RegisterAndGetTokenAsync("landlord@example.com", "Landlord");

        var anon = await _client.SendAsync(AuthRequest(HttpMethod.Get, "/api/me/saved-searches", null));
        var forbidden = await _client.SendAsync(AuthRequest(HttpMethod.Get, "/api/me/saved-searches", landlordToken));

        Assert.Multiple(() =>
        {
            Assert.That(anon.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(forbidden.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        });
    }

    [Test]
    public async Task CrudAndAlertState_StudentFlow_SucceedsAndEnforcesAntiIdor()
    {
        var studentA = await RegisterAndGetTokenAsync("studenta@ictu.edu.vn");
        var studentB = await RegisterAndGetTokenAsync("studentb@ictu.edu.vn");

        var createRes = await _client.SendAsync(AuthRequest(
            HttpMethod.Post,
            "/api/me/saved-searches",
            studentA,
            new CreateSavedSearchRequest("Near ICTU", ValidCriteria(), AlertState.Active)));
        Assert.That(createRes.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var created = await createRes.Content.ReadFromJsonAsync<SavedSearchDto>(ApiResponseReader.JsonOptions);
        Assert.That(created, Is.Not.Null);

        var listRes = await _client.SendAsync(AuthRequest(HttpMethod.Get, "/api/me/saved-searches", studentA));
        Assert.That(listRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var list = await listRes.Content.ReadFromJsonAsync<List<SavedSearchDto>>(ApiResponseReader.JsonOptions);
        Assert.That(list, Has.Count.EqualTo(1));

        var pauseRes = await _client.SendAsync(AuthRequest(
            HttpMethod.Put,
            $"/api/me/saved-searches/{created!.Id}/alert",
            studentA,
            new SetAlertStateRequest(AlertState.Paused)));
        Assert.That(pauseRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var paused = await pauseRes.Content.ReadFromJsonAsync<SavedSearchDto>(ApiResponseReader.JsonOptions);
        Assert.That(paused!.AlertState, Is.EqualTo(AlertState.Paused));

        // Anti-IDOR: studentB gets 404
        var idorPut = await _client.SendAsync(AuthRequest(
            HttpMethod.Put,
            $"/api/me/saved-searches/{created.Id}/alert",
            studentB,
            new SetAlertStateRequest(AlertState.Off)));
        Assert.That(idorPut.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

        var deleteRes = await _client.SendAsync(AuthRequest(
            HttpMethod.Delete,
            $"/api/me/saved-searches/{created.Id}",
            studentA));
        Assert.That(deleteRes.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
    }

    [Test]
    public async Task Create_MoreThanTenOrDuplicateName_Returns409()
    {
        var token = await RegisterAndGetTokenAsync("limit@ictu.edu.vn");

        for (var i = 1; i <= 10; i++)
        {
            var res = await _client.SendAsync(AuthRequest(
                HttpMethod.Post,
                "/api/me/saved-searches",
                token,
                new CreateSavedSearchRequest($"Search {i}", ValidCriteria(), AlertState.Off)));
            Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        }

        var eleventh = await _client.SendAsync(AuthRequest(
            HttpMethod.Post,
            "/api/me/saved-searches",
            token,
            new CreateSavedSearchRequest("Search 11", ValidCriteria(), AlertState.Off)));
        Assert.That(eleventh.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        using (var eleventhJson = JsonDocument.Parse(await eleventh.Content.ReadAsStringAsync()))
        {
            Assert.That(eleventhJson.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo("LIMIT_EXCEEDED"));
        }

        var token2 = await RegisterAndGetTokenAsync("dup@ictu.edu.vn");
        await _client.SendAsync(AuthRequest(HttpMethod.Post, "/api/me/saved-searches", token2,
            new CreateSavedSearchRequest("Dup", ValidCriteria(), AlertState.Off)));
        var dup = await _client.SendAsync(AuthRequest(HttpMethod.Post, "/api/me/saved-searches", token2,
            new CreateSavedSearchRequest("Dup", ValidCriteria(), AlertState.Off)));
        Assert.That(dup.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        using (var dupJson = JsonDocument.Parse(await dup.Content.ReadAsStringAsync()))
        {
            Assert.That(dupJson.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo("CONCURRENCY_CONFLICT"));
        }
    }

    [Test]
    public async Task UpdateAndDelete_StudentFlow_SupportsUpdateAndEnforcesAntiIdorAndConflicts()
    {
        var studentA = await RegisterAndGetTokenAsync("updatea@ictu.edu.vn");
        var studentB = await RegisterAndGetTokenAsync("updateb@ictu.edu.vn");

        var create1 = await _client.SendAsync(AuthRequest(
            HttpMethod.Post,
            "/api/me/saved-searches",
            studentA,
            new CreateSavedSearchRequest("First Search", ValidCriteria(), AlertState.Active)));
        var first = await create1.Content.ReadFromJsonAsync<SavedSearchDto>(ApiResponseReader.JsonOptions);

        await _client.SendAsync(AuthRequest(
            HttpMethod.Post,
            "/api/me/saved-searches",
            studentA,
            new CreateSavedSearchRequest("Second Search", ValidCriteria(), AlertState.Off)));

        // Owner updates name and criteria -> 200 OK
        var updatedCriteria = new SearchCriteriaDto("TUAF", 1_500_000, 3_500_000, null, null, null, 3.0, "price_asc", null);
        var updateRes = await _client.SendAsync(AuthRequest(
            HttpMethod.Put,
            $"/api/me/saved-searches/{first!.Id}",
            studentA,
            new UpdateSavedSearchRequest("Renamed Search", updatedCriteria)));
        Assert.That(updateRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var updated = await updateRes.Content.ReadFromJsonAsync<SavedSearchDto>(ApiResponseReader.JsonOptions);
        Assert.Multiple(() =>
        {
            Assert.That(updated!.Name, Is.EqualTo("Renamed Search"));
            Assert.That(updated.Criteria.CampusId, Is.EqualTo("TUAF"));
            Assert.That(updated.Criteria.Sort, Is.EqualTo("price_asc"));
        });

        // Duplicate name on update -> 409 CONCURRENCY_CONFLICT
        var dupUpdate = await _client.SendAsync(AuthRequest(
            HttpMethod.Put,
            $"/api/me/saved-searches/{first.Id}",
            studentA,
            new UpdateSavedSearchRequest("Second Search", updatedCriteria)));
        Assert.That(dupUpdate.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        using (var dupJson = JsonDocument.Parse(await dupUpdate.Content.ReadAsStringAsync()))
        {
            Assert.That(dupJson.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo("CONCURRENCY_CONFLICT"));
        }

        // Anti-IDOR on PUT and DELETE -> 404 NOT_FOUND
        var idorUpdate = await _client.SendAsync(AuthRequest(
            HttpMethod.Put,
            $"/api/me/saved-searches/{first.Id}",
            studentB,
            new UpdateSavedSearchRequest("Hijack", updatedCriteria)));
        Assert.That(idorUpdate.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

        var idorDelete = await _client.SendAsync(AuthRequest(
            HttpMethod.Delete,
            $"/api/me/saved-searches/{first.Id}",
            studentB));
        Assert.That(idorDelete.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Create_InvalidCriteriaOrEmptyPolygon_Returns400WithExpectedErrorCode()
    {
        var token = await RegisterAndGetTokenAsync("invalid@ictu.edu.vn");

        var cases = new (CreateSavedSearchRequest Request, string ExpectedCode)[]
        {
            (new("", ValidCriteria(), AlertState.Off), "VALIDATION_FAILED"),
            (new("Bad Rent", ValidCriteria() with { MinRentVnd = 4_000_000, MaxRentVnd = 2_000_000 }, AlertState.Off), "INVALID_PRICE_RANGE"),
            (new("Bad Area", ValidCriteria() with { MinAreaM2 = 30, MaxAreaM2 = 15 }, AlertState.Off), "INVALID_AREA_RANGE"),
            (new("Bad Dist", ValidCriteria() with { MaxDistanceKm = 0.05 }, AlertState.Off), "INVALID_DISTANCE_RANGE"),
            (new("Bad Sort", ValidCriteria() with { Sort = "newest" }, AlertState.Off), "INVALID_SORT_OPTION"),
            (new("Bad Campus", ValidCriteria() with { CampusId = "UNKNOWN" }, AlertState.Off), "CAMPUS_NOT_FOUND"),
            (new("Empty Polygon", ValidCriteria() with { Polygon = Array.Empty<GeoPointDto>() }, AlertState.Off), "VALIDATION_FAILED")
        };

        foreach (var (request, expectedCode) in cases)
        {
            var response = await _client.SendAsync(AuthRequest(HttpMethod.Post, "/api/me/saved-searches", token, request));
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), expectedCode);
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));

            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.That(json.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(expectedCode));
        }
    }
}
