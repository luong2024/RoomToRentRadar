using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Api.Tests.Infrastructure;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Shared.Auth;
using RoomToRentRadar.Shared.Listings;
using RoomToRentRadar.Shared.Moderation;
using RoomToRentRadar.Shared.Reports;
using RoomToRentRadar.Shared.Serialization;
using RoomToRentRadar.SqliteDataAccess;

namespace RoomToRentRadar.Api.Tests.Integration;

[TestFixture]
public sealed class LandlordModerationAlertEndpointTests
{
    private const string OtherLandlordEmail = "other-landlord@example.test";
    private const string StudentEmail = "student@example.test";
    private const string Note = "Please fix the listing.";
    private static readonly Guid OtherLandlordId = new("dddddddd-0000-0000-0000-000000000001");
    private static readonly Guid ReporterId = new("dddddddd-0000-0000-0000-000000000002");
    private static readonly Guid AdminId = new("dddddddd-0000-0000-0000-000000000003");

    private ListingsApiFactory _factory = null!;
    private HttpClient _client = null!;
    private Guid _landlordId;
    private Guid _ownedListingId;
    private Guid _otherListingId;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _factory = new ListingsApiFactory();
        await _factory.InitializeDatabaseAsync();
        _client = _factory.CreateClient();
    }

    [SetUp]
    public async Task SetUp()
    {
        await _factory.ResetDataAsync();
        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        _landlordId = (await TestUsersSeed.SeedAsync(dbContext, UserRole.Landlord)).Id;
        await TestUsersSeed.SeedAdditionalAsync(
            dbContext, OtherLandlordId, OtherLandlordEmail, UserRole.Landlord, "Other Landlord");
        await TestUsersSeed.SeedAdditionalAsync(
            dbContext, ReporterId, "reporter@example.test", displayName: "Reporter");
        await TestUsersSeed.SeedAdditionalAsync(
            dbContext, AdminId, "admin@example.test", UserRole.Admin, "Admin Tester");
        await TestUsersSeed.SeedAdditionalAsync(
            dbContext, Guid.NewGuid(), StudentEmail, displayName: "Student Tester");
        await TestListingsSeed.SeedAsync(dbContext);

        // IdFor(0) is Guid.Empty, which EF replaces with a generated key on save, so
        // the first listing is resolved by title like the moderation fixtures do.
        _ownedListingId = await dbContext.Listings
            .Where(listing => listing.Title == "Test listing 0")
            .Select(listing => listing.Id)
            .SingleAsync();
        _otherListingId = TestListingsSeed.IdFor(1);
        await AssignOwnerAsync(_ownedListingId, _landlordId);
        await AssignOwnerAsync(_otherListingId, OtherLandlordId);
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Test]
    public async Task Alerts_AnonymousAndStudentsAreRejected()
    {
        var anonymous = await GetAlertsAsync(accessToken: null);
        var member = await GetAlertsAsync(await AccessTokenAsync(StudentEmail));

        await AssertProblemAsync(anonymous, HttpStatusCode.Unauthorized, "unauthorized");
        await AssertProblemAsync(member, HttpStatusCode.Forbidden, "forbidden");
    }

    [Test]
    public async Task Alerts_WarnOwner_ReturnsAlertForOwner()
    {
        var reportId = await SeedReportAsync(_ownedListingId, ListingReportStatus.Open);
        var before = DateTime.UtcNow;
        var resolve = await ResolveAsync(reportId, ModerationResolutionAction.WarnOwner);
        var after = DateTime.UtcNow;
        Assert.That(resolve.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        var response = await GetAlertsAsync(await AccessTokenAsync(TestUsersSeed.Email));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var alerts = await ReadAlertsAsync(response);
        Assert.That(alerts, Has.Count.EqualTo(1));
        var alert = alerts[0];
        Assert.Multiple(() =>
        {
            Assert.That(alert.ListingId, Is.EqualTo(_ownedListingId));
            Assert.That(alert.ListingTitle, Is.EqualTo("Test listing 0"));
            Assert.That(alert.Action, Is.EqualTo(ModerationResolutionAction.WarnOwner));
            Assert.That(alert.Note, Is.EqualTo(Note));
            Assert.That(alert.ResolvedAt, Is.InRange(before.AddSeconds(-1), after.AddSeconds(1)));
        });
    }

    [Test]
    public async Task Alerts_HideListing_CreatesAlert()
    {
        // The hide transition stamps Listing.UpdatedAt with the same instant as the
        // audit log; the explicit alert flag must survive that.
        var reportId = await SeedReportAsync(_ownedListingId, ListingReportStatus.Open);
        Assert.That(
            (await ResolveAsync(reportId, ModerationResolutionAction.HideListing)).StatusCode,
            Is.EqualTo(HttpStatusCode.NoContent));

        var alerts = await ReadAlertsAsync(await GetAlertsAsync(await AccessTokenAsync(TestUsersSeed.Email)));

        Assert.That(alerts, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(alerts[0].ListingId, Is.EqualTo(_ownedListingId));
            Assert.That(alerts[0].Action, Is.EqualTo(ModerationResolutionAction.HideListing));
            Assert.That(alerts[0].Note, Is.EqualTo(Note));
        });
        Assert.That((await ListingAsync(_ownedListingId)).Status, Is.EqualTo(ListingStatus.Hidden));
    }

    [Test]
    public async Task Alerts_RemoveListing_CreatesAlert()
    {
        var reportId = await SeedReportAsync(_ownedListingId, ListingReportStatus.Open);
        Assert.That(
            (await ResolveAsync(reportId, ModerationResolutionAction.RemoveListing)).StatusCode,
            Is.EqualTo(HttpStatusCode.NoContent));

        var alerts = await ReadAlertsAsync(await GetAlertsAsync(await AccessTokenAsync(TestUsersSeed.Email)));

        Assert.That(alerts, Has.Count.EqualTo(1));
        Assert.That(alerts[0].Action, Is.EqualTo(ModerationResolutionAction.RemoveListing));
    }

    [Test]
    public async Task Alerts_DismissOnly_ReturnsEmpty()
    {
        var reportId = await SeedReportAsync(_ownedListingId, ListingReportStatus.Open);
        Assert.That(
            (await ResolveAsync(reportId, ModerationResolutionAction.Dismiss)).StatusCode,
            Is.EqualTo(HttpStatusCode.NoContent));

        var alerts = await ReadAlertsAsync(await GetAlertsAsync(await AccessTokenAsync(TestUsersSeed.Email)));

        Assert.That(alerts, Is.Empty);
    }

    [Test]
    public async Task Alerts_AfterOwnerUnpublish_ReturnsEmptyUntilNextResolution()
    {
        var firstReport = await SeedReportAsync(_ownedListingId, ListingReportStatus.Open);
        Assert.That(
            (await ResolveAsync(firstReport, ModerationResolutionAction.WarnOwner)).StatusCode,
            Is.EqualTo(HttpStatusCode.NoContent));

        // An owner transition clears the explicit alert flag.
        Assert.That(
            (await OwnerActionAsync(HttpMethod.Post, _ownedListingId, "unpublish")).StatusCode,
            Is.EqualTo(HttpStatusCode.OK));

        var afterUnpublish = await ReadAlertsAsync(await GetAlertsAsync(await AccessTokenAsync(TestUsersSeed.Email)));
        Assert.That(afterUnpublish, Is.Empty);

        var secondReport = await SeedReportAsync(_ownedListingId, ListingReportStatus.Open);
        Assert.That(
            (await ResolveAsync(secondReport, ModerationResolutionAction.WarnOwner)).StatusCode,
            Is.EqualTo(HttpStatusCode.NoContent));

        var afterNewWarn = await ReadAlertsAsync(await GetAlertsAsync(await AccessTokenAsync(TestUsersSeed.Email)));
        Assert.That(afterNewWarn, Has.Count.EqualTo(1));
        Assert.That(afterNewWarn[0].ListingId, Is.EqualTo(_ownedListingId));
    }

    [Test]
    public async Task Alerts_AfterOwnerRepublishOfHiddenListing_ClearsAlert()
    {
        var reportId = await SeedReportAsync(_ownedListingId, ListingReportStatus.Open);
        Assert.That(
            (await ResolveAsync(reportId, ModerationResolutionAction.HideListing)).StatusCode,
            Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That(
            (await ReadAlertsAsync(await GetAlertsAsync(await AccessTokenAsync(TestUsersSeed.Email)))),
            Has.Count.EqualTo(1));

        Assert.That(
            (await OwnerActionAsync(HttpMethod.Post, _ownedListingId, "publish")).StatusCode,
            Is.EqualTo(HttpStatusCode.OK));

        var alerts = await ReadAlertsAsync(await GetAlertsAsync(await AccessTokenAsync(TestUsersSeed.Email)));
        var republished = await ListingAsync(_ownedListingId);
        Assert.Multiple(() =>
        {
            Assert.That(alerts, Is.Empty);
            Assert.That(republished.Status, Is.EqualTo(ListingStatus.PendingReview));
        });
    }

    [Test]
    public async Task Alerts_AfterOwnerDelete_ClearsAlertAndRetainsRemovedListing()
    {
        var reportId = await SeedReportAsync(_ownedListingId, ListingReportStatus.Open);
        Assert.That(
            (await ResolveAsync(reportId, ModerationResolutionAction.WarnOwner)).StatusCode,
            Is.EqualTo(HttpStatusCode.NoContent));

        Assert.That(
            (await OwnerActionAsync(HttpMethod.Delete, _ownedListingId, string.Empty)).StatusCode,
            Is.EqualTo(HttpStatusCode.NoContent));

        var alerts = await ReadAlertsAsync(await GetAlertsAsync(await AccessTokenAsync(TestUsersSeed.Email)));
        var listing = await ListingAsync(_ownedListingId);
        Assert.Multiple(() =>
        {
            Assert.That(alerts, Is.Empty);
            // Audit logs exist, so deletion retains the row as an ownerless Removed listing.
            Assert.That(listing.Status, Is.EqualTo(ListingStatus.Removed));
            Assert.That(listing.OwnerId, Is.Null);
            Assert.That(listing.ModerationAlertAt, Is.Null);
        });
    }

    [Test]
    public async Task Alerts_OnlyIncludeOwnedListings()
    {
        var reportId = await SeedReportAsync(_otherListingId, ListingReportStatus.Open);
        Assert.That(
            (await ResolveAsync(reportId, ModerationResolutionAction.WarnOwner)).StatusCode,
            Is.EqualTo(HttpStatusCode.NoContent));

        var ownerAlerts = await ReadAlertsAsync(await GetAlertsAsync(await AccessTokenAsync(TestUsersSeed.Email)));
        var otherAlerts = await ReadAlertsAsync(await GetAlertsAsync(await AccessTokenAsync(OtherLandlordEmail)));

        Assert.Multiple(() =>
        {
            Assert.That(ownerAlerts, Is.Empty);
            Assert.That(otherAlerts, Has.Count.EqualTo(1));
            Assert.That(otherAlerts[0].ListingId, Is.EqualTo(_otherListingId));
        });
    }

    private async Task<HttpResponseMessage> GetAlertsAsync(string? accessToken)
    {
        var message = new HttpRequestMessage(
            HttpMethod.Get, "/api/v1/listings/mine/moderation-alerts");
        if (accessToken is not null)
        {
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        return await _client.SendAsync(message);
    }

    private static async Task<List<LandlordModerationAlertDto>> ReadAlertsAsync(
        HttpResponseMessage response)
    {
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var alerts = await response.Content.ReadFromJsonAsync<List<LandlordModerationAlertDto>>(
            ApiJson.Options);
        Assert.That(alerts, Is.Not.Null);
        return alerts!;
    }

    private async Task<HttpResponseMessage> ResolveAsync(
        Guid reportId,
        ModerationResolutionAction action)
    {
        var message = new HttpRequestMessage(
            HttpMethod.Post, $"/api/v1/moderation/reports/{reportId}/resolve")
        {
            Content = JsonContent.Create(
                new ResolveModerationReportRequest
                {
                    Action = ModerationResolutionActionWire.ToWireValue(action),
                    Note = Note
                },
                options: ApiJson.Options)
        };
        message.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer", await AccessTokenAsync("admin@example.test"));
        return await _client.SendAsync(message);
    }

    private async Task<string> AccessTokenAsync(string email)
    {
        var response = await _client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(email, TestUsersSeed.Password),
            ApiJson.Options);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var login = await response.Content.ReadFromJsonAsync<LoginResponse>(ApiJson.Options);
        return login!.AccessToken;
    }

    private async Task<Guid> SeedReportAsync(Guid listingId, ListingReportStatus status)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var report = new ListingReport
        {
            Id = Guid.NewGuid(),
            ListingId = listingId,
            ReporterId = ReporterId,
            Reason = ListingReportReason.Spam,
            Status = status,
            CreatedAt = new DateTime(2026, 1, 2, 9, 0, 0, DateTimeKind.Utc)
        };
        dbContext.ListingReports.Add(report);
        await dbContext.SaveChangesAsync();
        return report.Id;
    }

    private async Task AssignOwnerAsync(Guid listingId, Guid ownerId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var listing = await dbContext.Listings.SingleAsync(candidate => candidate.Id == listingId);
        listing.OwnerId = ownerId;
        await dbContext.SaveChangesAsync();
    }

    private async Task<HttpResponseMessage> OwnerActionAsync(
        HttpMethod method,
        Guid listingId,
        string action)
    {
        var path = action.Length == 0
            ? $"/api/v1/listings/{listingId}"
            : $"/api/v1/listings/{listingId}/{action}";
        var message = new HttpRequestMessage(method, path);
        message.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer", await AccessTokenAsync(TestUsersSeed.Email));
        return await _client.SendAsync(message);
    }

    private async Task<Listing> ListingAsync(Guid listingId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await dbContext.Listings
            .AsNoTracking()
            .SingleAsync(candidate => candidate.Id == listingId);
    }

    private static async Task AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode status,
        string code)
    {
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(status));
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));
        });

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(document.RootElement.GetProperty("code").GetString(), Is.EqualTo(code));
    }
}
