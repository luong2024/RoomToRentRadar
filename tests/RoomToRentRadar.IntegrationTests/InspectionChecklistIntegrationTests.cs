using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.IntegrationTests;

[TestFixture]
public sealed class InspectionChecklistIntegrationTests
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
        _client?.Dispose();
        _factory?.Dispose();
    }

    [Test]
    public async Task Endpoints_RequireStudentAuthentication()
    {
        var room = SeedRoom("room-checklist-auth");
        var landlord = await RegisterAndLoginAsync($"landlord.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");

        var anonymousGet = await _client.GetAsync(Route(room.Id));
        var landlordGet = await SendAuthorizedAsync(HttpMethod.Get, Route(room.Id), landlord.AccessToken, null);

        Assert.Multiple(() =>
        {
            Assert.That(anonymousGet.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(landlordGet.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        });
    }

    [Test]
    public async Task FirstGetThenSaveThenGet_RestoresCompletionAndNotes()
    {
        var student = await RegisterAndLoginAsync($"student.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var room = SeedRoom("room-checklist-lifecycle");

        var initialResponse = await SendAuthorizedAsync(HttpMethod.Get, Route(room.Id), student.AccessToken, null);
        var initial = await initialResponse.Content.ReadFromJsonAsync<InspectionChecklistDto>();

        var saveResponse = await SendAuthorizedAsync(
            HttpMethod.Put,
            Route(room.Id),
            student.AccessToken,
            new SaveInspectionChecklistRequest(
            [
                new SaveInspectionChecklistItemRequest("locks", true, "Door lock is secure"),
                new SaveInspectionChecklistItemRequest("lighting", false, "Replace dim bulb")
            ]));
        var saved = await saveResponse.Content.ReadFromJsonAsync<InspectionChecklistDto>();

        var reopenedResponse = await SendAuthorizedAsync(HttpMethod.Get, Route(room.Id), student.AccessToken, null);
        var reopened = await reopenedResponse.Content.ReadFromJsonAsync<InspectionChecklistDto>();

        var savedLocks = saved!.Items.Single(item => item.Code == "locks");
        var reopenedLocks = reopened!.Items.Single(item => item.Code == "locks");
        var reopenedLighting = reopened.Items.Single(item => item.Code == "lighting");
        Assert.Multiple(() =>
        {
            Assert.That(initialResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(initial!.Items, Has.Count.EqualTo(4));
            Assert.That(initial.Items.All(item => !item.IsCompleted), Is.True);
            Assert.That(saveResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(savedLocks.IsCompleted, Is.True);
            Assert.That(savedLocks.Note, Is.EqualTo("Door lock is secure"));
            Assert.That(reopenedResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(reopenedLocks.IsCompleted, Is.True);
            Assert.That(reopenedLocks.Note, Is.EqualTo("Door lock is secure"));
            Assert.That(reopenedLighting.Note, Is.EqualTo("Replace dim bulb"));
        });
    }

    [Test]
    public async Task SaveEmptyNote_ClearsPreviouslyPersistedNote()
    {
        var student = await RegisterAndLoginAsync($"student.clear.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var room = SeedRoom("room-checklist-clear");

        using var initialSaveResponse = await SendAuthorizedAsync(
            HttpMethod.Put,
            Route(room.Id),
            student.AccessToken,
            new SaveInspectionChecklistRequest(
            [new SaveInspectionChecklistItemRequest("ventilation", true, "Window opens")]));
        Assert.That(initialSaveResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var clearResponse = await SendAuthorizedAsync(
            HttpMethod.Put,
            Route(room.Id),
            student.AccessToken,
            new SaveInspectionChecklistRequest(
            [new SaveInspectionChecklistItemRequest("ventilation", true, "  ")]));
        var cleared = await clearResponse.Content.ReadFromJsonAsync<InspectionChecklistDto>();

        Assert.That(cleared!.Items.Single(item => item.Code == "ventilation").Note, Is.Null);
    }

    [Test]
    public async Task OtherTenant_CannotReadOrMutateFirstTenantChecklist()
    {
        var tenantA = await RegisterAndLoginAsync($"student.a.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var tenantB = await RegisterAndLoginAsync($"student.b.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var room = SeedRoom("room-checklist-tenant-isolation");

        await SendAuthorizedAsync(
            HttpMethod.Put,
            Route(room.Id),
            tenantA.AccessToken,
            new SaveInspectionChecklistRequest(
            [new SaveInspectionChecklistItemRequest("locks", true, "Tenant A private note")]));

        var tenantBInitialResponse = await SendAuthorizedAsync(HttpMethod.Get, Route(room.Id), tenantB.AccessToken, null);
        var tenantBInitial = await tenantBInitialResponse.Content.ReadFromJsonAsync<InspectionChecklistDto>();

        await SendAuthorizedAsync(
            HttpMethod.Put,
            Route(room.Id),
            tenantB.AccessToken,
            new SaveInspectionChecklistRequest(
            [new SaveInspectionChecklistItemRequest("locks", false, "Tenant B private note")]));

        var tenantAAfterResponse = await SendAuthorizedAsync(HttpMethod.Get, Route(room.Id), tenantA.AccessToken, null);
        var tenantAAfter = await tenantAAfterResponse.Content.ReadFromJsonAsync<InspectionChecklistDto>();

        Assert.Multiple(() =>
        {
            Assert.That(tenantBInitialResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(tenantBInitial!.Items.Single(item => item.Code == "locks").Note, Is.Null);
            Assert.That(tenantAAfter!.Items.Single(item => item.Code == "locks").IsCompleted, Is.True);
            Assert.That(tenantAAfter.Items.Single(item => item.Code == "locks").Note, Is.EqualTo("Tenant A private note"));
        });
    }

    [Test]
    public async Task SaveForOneRoom_DoesNotAffectAnotherRoom()
    {
        var student = await RegisterAndLoginAsync($"student.rooms.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var roomA = SeedRoom("room-checklist-a");
        var roomB = SeedRoom("room-checklist-b");

        await SendAuthorizedAsync(
            HttpMethod.Put,
            Route(roomA.Id),
            student.AccessToken,
            new SaveInspectionChecklistRequest(
            [new SaveInspectionChecklistItemRequest("water_supply", true, "Good pressure")]));

        var roomBResponse = await SendAuthorizedAsync(HttpMethod.Get, Route(roomB.Id), student.AccessToken, null);
        var roomBChecklist = await roomBResponse.Content.ReadFromJsonAsync<InspectionChecklistDto>();

        Assert.Multiple(() =>
        {
            Assert.That(roomBResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(roomBChecklist!.Items.Single(item => item.Code == "water_supply").IsCompleted, Is.False);
            Assert.That(roomBChecklist.Items.Single(item => item.Code == "water_supply").Note, Is.Null);
        });
    }

    [Test]
    public async Task UnknownRoom_ReturnsNotFound()
    {
        var student = await RegisterAndLoginAsync($"student.missing.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");

        var response = await SendAuthorizedAsync(
            HttpMethod.Get,
            Route("missing-room"),
            student.AccessToken,
            null);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task InvalidItemAndOverlongNote_ReturnBadRequest()
    {
        var student = await RegisterAndLoginAsync($"student.invalid.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var room = SeedRoom("room-checklist-invalid");

        var invalidItemResponse = await SendAuthorizedAsync(
            HttpMethod.Put,
            Route(room.Id),
            student.AccessToken,
            new SaveInspectionChecklistRequest(
            [new SaveInspectionChecklistItemRequest("electrical_safety", true, null)]));
        var overlongNoteResponse = await SendAuthorizedAsync(
            HttpMethod.Put,
            Route(room.Id),
            student.AccessToken,
            new SaveInspectionChecklistRequest(
            [new SaveInspectionChecklistItemRequest(
                "locks",
                false,
                new string('x', InspectionChecklist.MaxNoteLength + 1))]));

        Assert.Multiple(() =>
        {
            Assert.That(invalidItemResponse.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(overlongNoteResponse.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        });
    }

    private Room SeedRoom(string id)
    {
        var room = new Room
        {
            Id = id,
            Title = "Inspection test room",
            Price = 2_000_000m,
            Area = 20,
            Address = "Thai Nguyen",
            IsVerified = true,
            Status = RoomStatus.Available
        };
        _factory.RoomRepository.Upsert(room);
        return room;
    }

    private static string Route(string roomId) => $"/api/v1/rooms/{roomId}/inspection-checklist";

    private async Task<AuthSessionResponse> RegisterAndLoginAsync(string email, string role)
    {
        var register = await _client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new RegisterUserRequest(email, "StrongPassword123!", role, TermsAccepted: true, TermsVersion: "2026-01", PrivacyAccepted: true, PrivacyVersion: "2026-01", AgeConfirmed: true, TermsDocumentHash: AuthWebApplicationFactory.TestTermsDocumentHash, PrivacyDocumentHash: AuthWebApplicationFactory.TestPrivacyDocumentHash));
        Assert.That(register.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        var login = await _client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginWithEmailRequest(email, "StrongPassword123!"));
        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        return (await login.Content.ReadFromJsonAsync<AuthSessionResponse>())!;
    }

    private async Task<HttpResponseMessage> SendAuthorizedAsync(
        HttpMethod method,
        string url,
        string token,
        object? body)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await _client.SendAsync(request);
    }
}
