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

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    [SetUp]
    public void SetUp()
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(webHost =>
        {
            webHost.UseEnvironment("Development");
            webHost.UseSetting("DatabaseProvider", "Sqlite");
            webHost.UseSetting("Sqlite:ConnectionString", "Data Source=:memory:");
            webHost.UseSetting("Sqlite:SeedDemoRooms", "false");
            webHost.UseSetting("Jwt:SigningKey", JwtSigningKey);
            webHost.UseSetting("Jwt:Issuer", "RoomToRentRadar.Api");
            webHost.UseSetting("Jwt:Audience", "RoomToRentRadar.Client");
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
            new RegisterUserRequest(email, "StrongPass123", "Test User", role, phone, studentCode));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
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

        var token2 = await RegisterAndGetTokenAsync("dup@ictu.edu.vn");
        await _client.SendAsync(AuthRequest(HttpMethod.Post, "/api/me/saved-searches", token2,
            new CreateSavedSearchRequest("Dup", ValidCriteria(), AlertState.Off)));
        var dup = await _client.SendAsync(AuthRequest(HttpMethod.Post, "/api/me/saved-searches", token2,
            new CreateSavedSearchRequest("Dup", ValidCriteria(), AlertState.Off)));
        Assert.That(dup.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
    }
}
