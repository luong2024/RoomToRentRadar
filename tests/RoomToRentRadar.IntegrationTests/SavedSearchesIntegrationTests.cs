using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.IntegrationTests;

[TestFixture]
public class SavedSearchesIntegrationTests
{
    private AuthWebApplicationFactory _factory = null!;
    private HttpClient _client = null!;

    [SetUp]
    public void SetUp()
    {
        Environment.SetEnvironmentVariable("CosmosDb__AccountEndpoint", "in-memory");
        Environment.SetEnvironmentVariable("CosmosDb__DatabaseName", "IntegrationTestDb");

        _factory = new AuthWebApplicationFactory();
        _client = _factory.CreateClient();
    }

    [TearDown]
    public void TearDown()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Test]
    public async Task SavedSearchesEndpoints_WithoutAuthToken_ShouldReturn401Unauthorized()
    {
        var id = Guid.NewGuid();
        var getList = await _client.GetAsync("/api/v1/saved-searches");
        var getById = await _client.GetAsync($"/api/v1/saved-searches/{id}");
        var post = await _client.PostAsJsonAsync("/api/v1/saved-searches", new CreateSavedSearchRequest("Test", new SavedSearchCriteriaRequest(MaxPrice: 2_000_000m)));
        var patch = await _client.PatchAsJsonAsync($"/api/v1/saved-searches/{id}/alert-rule", new UpdateSavedSearchAlertRuleRequest(SavedSearchAlertStatus.Paused));
        var delete = await _client.DeleteAsync($"/api/v1/saved-searches/{id}");

        Assert.Multiple(() =>
        {
            Assert.That(getList.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(getById.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(post.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(patch.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(delete.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        });
    }

    [Test]
    public async Task CrudAndAlertRulesFlow_WithPolygonAndFilters_ShouldSucceedEndToEnd()
    {
        var token = await RegisterAndLoginStudentAsync("student.savedsearch@ictu.edu.vn");

        // 1. Create saved search with filter + polygon
        var createRequest = new CreateSavedSearchRequest(
            Name: "ICTU Area Budget",
            Criteria: new SavedSearchCriteriaRequest(
                MinPrice: 1_000_000m,
                MaxPrice: 2_200_000m,
                MinArea: 18,
                RoomType: "BoardingRoom",
                PolygonCoordinates:
                [
                    new SavedSearchGeoPointRequest(21.5800, 105.8000),
                    new SavedSearchGeoPointRequest(21.5800, 105.8150),
                    new SavedSearchGeoPointRequest(21.5920, 105.8150),
                    new SavedSearchGeoPointRequest(21.5920, 105.8000)
                ],
                Amenities: ["Wifi", "AC"]),
            AlertEnabled: true,
            DailyLimit: 3);

        using var postReq = CreateAuthorizedJsonRequest(HttpMethod.Post, "/api/v1/saved-searches", token, createRequest);
        var postRes = await _client.SendAsync(postReq);
        Assert.That(postRes.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        var created = await postRes.Content.ReadFromJsonAsync<SavedSearchDto>();
        Assert.Multiple(() =>
        {
            Assert.That(created, Is.Not.Null);
            Assert.That(created!.Name, Is.EqualTo("ICTU Area Budget"));
            Assert.That(created.AlertRule.Status, Is.EqualTo(SavedSearchAlertStatus.Active));
            Assert.That(created.AlertRule.DailyLimit, Is.EqualTo(3));
            Assert.That(created.Criteria.PolygonCoordinates, Is.Not.Null.And.Count.GreaterThanOrEqualTo(4));
        });

        // 2. Pause alert rule (AC3)
        using var pauseReq = CreateAuthorizedJsonRequest(
            HttpMethod.Patch,
            $"/api/v1/saved-searches/{created!.Id}/alert-rule",
            token,
            new UpdateSavedSearchAlertRuleRequest(Status: SavedSearchAlertStatus.Paused));
        var pauseRes = await _client.SendAsync(pauseReq);
        Assert.That(pauseRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var paused = await pauseRes.Content.ReadFromJsonAsync<SavedSearchDto>();
        Assert.That(paused!.AlertRule.Status, Is.EqualTo(SavedSearchAlertStatus.Paused));

        // 3. Get list
        using var listReq = CreateAuthorizedRequest(HttpMethod.Get, "/api/v1/saved-searches", token);
        var listRes = await _client.SendAsync(listReq);
        Assert.That(listRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var list = await listRes.Content.ReadFromJsonAsync<SavedSearchListResultDto>();
        Assert.That(list!.TotalCount, Is.EqualTo(1));

        // 4. Delete saved search (AC3)
        using var deleteReq = CreateAuthorizedRequest(HttpMethod.Delete, $"/api/v1/saved-searches/{created.Id}", token);
        var deleteRes = await _client.SendAsync(deleteReq);
        Assert.That(deleteRes.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        // 5. Verify 404 after delete
        using var getAfterDeleteReq = CreateAuthorizedRequest(HttpMethod.Get, $"/api/v1/saved-searches/{created.Id}", token);
        var getAfterDeleteRes = await _client.SendAsync(getAfterDeleteReq);
        Assert.That(getAfterDeleteRes.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task UserIsolation_OtherUserCannotAccessOrDeleteSavedSearch()
    {
        var tokenA = await RegisterAndLoginStudentAsync("student.a.saved@ictu.edu.vn");
        var tokenB = await RegisterAndLoginStudentAsync("student.b.saved@ictu.edu.vn");

        using var postReq = CreateAuthorizedJsonRequest(
            HttpMethod.Post,
            "/api/v1/saved-searches",
            tokenA,
            new CreateSavedSearchRequest("User A Search", new SavedSearchCriteriaRequest(MaxPrice: 2_000_000m)));
        var postRes = await _client.SendAsync(postReq);
        var created = await postRes.Content.ReadFromJsonAsync<SavedSearchDto>();

        using var getByB = CreateAuthorizedRequest(HttpMethod.Get, $"/api/v1/saved-searches/{created!.Id}", tokenB);
        var getByBRes = await _client.SendAsync(getByB);

        using var deleteByB = CreateAuthorizedRequest(HttpMethod.Delete, $"/api/v1/saved-searches/{created.Id}", tokenB);
        var deleteByBRes = await _client.SendAsync(deleteByB);

        Assert.Multiple(() =>
        {
            Assert.That(getByBRes.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(deleteByBRes.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        });
    }

    [Test]
    public async Task CreateSavedSearch_WhenDailyLimitExceeds3_ShouldReturn400BadRequest()
    {
        var token = await RegisterAndLoginStudentAsync("student.limit@ictu.edu.vn");

        using var postReq = CreateAuthorizedJsonRequest(
            HttpMethod.Post,
            "/api/v1/saved-searches",
            token,
            new CreateSavedSearchRequest("Too Many Alerts", new SavedSearchCriteriaRequest(MaxPrice: 2_000_000m), AlertEnabled: true, DailyLimit: 5));

        var postRes = await _client.SendAsync(postReq);
        Assert.That(postRes.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    private async Task<string> RegisterAndLoginStudentAsync(string email)
    {
        var registerRes = await _client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new RegisterUserRequest(email, "StrongPass123!", "STUDENT", TermsAccepted: true, TermsVersion: "2026-01", PrivacyAccepted: true, PrivacyVersion: "2026-01", AgeConfirmed: true, TermsDocumentHash: AuthWebApplicationFactory.TestTermsDocumentHash, PrivacyDocumentHash: AuthWebApplicationFactory.TestPrivacyDocumentHash));
        Assert.That(registerRes.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        var loginRes = await _client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginWithEmailRequest(email, "StrongPass123!"));
        Assert.That(loginRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var session = await loginRes.Content.ReadFromJsonAsync<AuthSessionResponse>();
        Assert.That(session?.AccessToken, Is.Not.Null.And.Not.Empty);
        return session!.AccessToken;
    }

    private static HttpRequestMessage CreateAuthorizedRequest(HttpMethod method, string uri, string token)
    {
        var req = new HttpRequestMessage(method, uri);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return req;
    }

    private static HttpRequestMessage CreateAuthorizedJsonRequest<T>(HttpMethod method, string uri, string token, T payload)
    {
        var req = CreateAuthorizedRequest(method, uri, token);
        req.Content = JsonContent.Create(payload);
        return req;
    }
}
