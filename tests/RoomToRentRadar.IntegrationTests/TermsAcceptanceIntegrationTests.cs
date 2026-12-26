using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Documents;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.IntegrationTests;

public class TermsAcceptanceIntegrationTests
{
    private AuthWebApplicationFactory _factory = null!;
    private HttpClient _client = null!;

    [SetUp]
    public void SetUp()
    {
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
    public async Task GetCurrentTerms_ShouldReturn200AnonymouslyWithBothDocumentsAndHashes()
    {
        var response = await _client.GetAsync("/api/v1/terms/current");
        var body = await response.Content.ReadFromJsonAsync<CurrentLegalDocumentsResponse>();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(body, Is.Not.Null);
            Assert.That(body!.Terms.Version, Is.EqualTo("2026-01"));
            Assert.That(body.Privacy.Version, Is.EqualTo("2026-01"));
            Assert.That(body.Terms.DocumentHash, Has.Length.EqualTo(64));
            Assert.That(body.Privacy.DocumentHash, Has.Length.EqualTo(64));
        });
    }

    [Test]
    public async Task Register_WhenMissingConsents_ShouldReturn400WithProblemDetailsAndErrors()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new RegisterUserRequest("noconsent@example.com", "SecurePass123", "STUDENT"));

        var json = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(json.GetProperty("code").GetString(), Is.EqualTo("legal_acceptance_required"));
            Assert.That(json.GetProperty("errors").TryGetProperty("termsAccepted", out _), Is.True);
            Assert.That(json.GetProperty("errors").TryGetProperty("privacyAccepted", out _), Is.True);
            Assert.That(json.GetProperty("errors").TryGetProperty("ageConfirmed", out _), Is.True);
        });
    }

    [Test]
    public async Task Register_WhenOutdatedVersion_ShouldReturn400WithCurrentVersions()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new RegisterUserRequest(
                "oldver@example.com",
                "SecurePass123",
                "STUDENT",
                TermsAccepted: true,
                TermsVersion: "2025-01",
                PrivacyAccepted: true,
                PrivacyVersion: "2026-01",
                AgeConfirmed: true, TermsDocumentHash: AuthWebApplicationFactory.TestTermsDocumentHash, PrivacyDocumentHash: AuthWebApplicationFactory.TestPrivacyDocumentHash));

        var json = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(json.GetProperty("code").GetString(), Is.EqualTo("legal_version_mismatch"));
            Assert.That(json.GetProperty("currentTermsVersion").GetString(), Is.EqualTo("2026-01"));
            Assert.That(json.GetProperty("currentPrivacyVersion").GetString(), Is.EqualTo("2026-01"));
        });
    }

    [Test]
    public async Task LegacyUser_ShouldBeBlockedByServerSideMiddlewareUntilAccepted()
    {
        using var scope = _factory.Services.CreateScope();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        var user = User.RegisterLocalUser(
            EmailAddress.Create("legacy@example.com"),
            hasher.HashPassword("SecurePass123"),
            UserRole.Student,
            DateTimeOffset.UtcNow.AddDays(-30));
        await _factory.CosmosDb.Users.CreateItemAsync(CosmosUserRepository.MapToDocument(user), user.Id.ToString());

        var loginResponse = await _client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginWithEmailRequest("legacy@example.com", "SecurePass123"));
        var session = (await loginResponse.Content.ReadFromJsonAsync<AuthSessionResponse>())!;

        Assert.Multiple(() =>
        {
            Assert.That(loginResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(session.RequiresLegalAcceptance, Is.True);
            Assert.That(session.RequiresTermsAcceptance, Is.True);
            Assert.That(session.RequiresPrivacyAcceptance, Is.True);
        });

        using var authedClient = _factory.CreateClient();
        authedClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);

        // Protected endpoint must return 403 legal_acceptance_required
        var blocked = await authedClient.GetAsync("/api/v1/test-rbac/student");
        var blockedJson = await blocked.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Multiple(() =>
        {
            Assert.That(blocked.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(blockedJson.GetProperty("code").GetString(), Is.EqualTo("legal_acceptance_required"));
        });

        // Allow-listed accept endpoint must succeed concurrently and idempotently
        var acceptPayload = new AcceptTermsRequest(
            TermsAccepted: true,
            TermsVersion: "2026-01",
            PrivacyAccepted: true,
            PrivacyVersion: "2026-01",
            TermsDocumentHash: AuthWebApplicationFactory.TestTermsDocumentHash,
            PrivacyDocumentHash: AuthWebApplicationFactory.TestPrivacyDocumentHash);
        var acceptResponses = await Task.WhenAll(
            authedClient.PostAsJsonAsync("/api/v1/auth/terms/accept", acceptPayload),
            authedClient.PostAsJsonAsync("/api/v1/auth/terms/accept", acceptPayload));

        Assert.That(acceptResponses.Select(r => r.StatusCode), Is.All.EqualTo(HttpStatusCode.OK));

        // After acceptance, protected endpoint must succeed
        var allowed = await authedClient.GetAsync("/api/v1/test-rbac/student");
        Assert.That(allowed.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task AdminUser_WithoutAcceptedTerms_ShouldBypassServerSideGate()
    {
        using var scope = _factory.Services.CreateScope();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        var admin = User.ProvisionAdminUser(
            EmailAddress.Create("admin-bypass@example.com"),
            hasher.HashPassword("SecurePass123"),
            DateTimeOffset.UtcNow);
        await _factory.CosmosDb.Users.CreateItemAsync(CosmosUserRepository.MapToDocument(admin), admin.Id.ToString());

        var loginResponse = await _client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginWithEmailRequest("admin-bypass@example.com", "SecurePass123"));
        var session = (await loginResponse.Content.ReadFromJsonAsync<AuthSessionResponse>())!;

        using var adminClient = _factory.CreateClient();
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        var adminProbe = await adminClient.GetAsync("/api/v1/test-rbac/admin");

        Assert.Multiple(() =>
        {
            Assert.That(session.RequiresLegalAcceptance, Is.False);
            Assert.That(adminProbe.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        });
    }

    [Test]
    public async Task CosmosUserRepository_WhenRollbackAfter412_ShouldNotOverwriteWinningUpdate()
    {
        var db = CosmosDbContext.CreateInMemory();
        var user = User.RegisterLocalUser(
            EmailAddress.Create("race@example.com"),
            "hash",
            UserRole.Student,
            DateTimeOffset.UtcNow.AddHours(-1));
        await db.Users.CreateItemAsync(CosmosUserRepository.MapToDocument(user), user.Id.ToString());

        var uow = new CosmosUnitOfWork(db);
        var repo = new CosmosUserRepository(db, uow);
        var loaded = (await repo.GetByIdAsync(user.Id))!;

        // Simulate concurrent winner updating LastLoginAt in DB before our commit
        var winnerTime = DateTimeOffset.UtcNow;
        var winnerDoc = (await db.Users.ReadItemAsync(user.Id.ToString(), user.Id.ToString()))!;
        winnerDoc.LastLoginAt = winnerTime;
        await db.Users.ReplaceItemAsync(winnerDoc, winnerDoc.Id, winnerDoc.Id, winnerDoc.ETag);

        loaded.AcceptTerms("2026-01", DateTimeOffset.UtcNow);
        repo.Update(loaded);

        Assert.ThrowsAsync<ConcurrencyConflictException>(async () =>
            await uow.ExecuteInTransactionAsync(ct => uow.SaveChangesAsync(ct)));

        var afterRollback = (await db.Users.ReadItemAsync(user.Id.ToString(), user.Id.ToString()))!;
        Assert.That(afterRollback.LastLoginAt, Is.EqualTo(winnerTime));
    }
}
