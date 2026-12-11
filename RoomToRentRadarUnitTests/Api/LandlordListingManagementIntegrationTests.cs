using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Requests.SavedSearches;
using RoomToRentRadar.Ports.Inbound.UseCases.Alerts;
using RoomToRentRadarUnitTests.Application;
using RoomToRentRadarUnitTests.TestInfrastructure;

namespace RoomToRentRadarUnitTests.Api;

/// <summary>
/// US08 / T08.3 end-to-end through the real HTTP pipeline (auth policy → controller → use case →
/// SQLite repository): the five landlord lifecycle transitions, ETag concurrency, public visibility
/// (BR-LST-04a), anti-IDOR ownership scoping and the BR-LST-11 listing cap on republish.
/// Photos and listing creation are covered by <c>LandlordListingFlowIntegrationTests</c>; this suite
/// seeds the initial room rows directly.
/// </summary>
[TestFixture]
public class LandlordListingManagementIntegrationTests
{
    private const string AdminEmail = "admin@roomtorentradar.local";
    private const string AdminPassword = "Admin@12345";

    private TestApiFactory _factory = null!;
    private HttpClient _client = null!;

    [SetUp]
    public void SetUp()
    {
        _factory = new TestApiFactory(new TestApiHostOptions { SeedDemoRooms = false });
        _client = _factory.Client;
    }

    [TearDown]
    public void TearDown() => _factory.Dispose();

    // -------------------------------------------------------- lifecycle persistence

    [Test]
    public async Task Lifecycle_PersistsEveryStep_UpdatesPublicVisibilityAndKeepsPublishedAt()
    {
        const string landlord = "life-landlord";
        SeedUser(landlord, "Landlord", isVerified: true);
        SeedRoom("life-room", landlord, ListingStatus.PendingReview, version: 1);
        var adminToken = await LoginAdminAsync();
        var landlordToken = _factory.GenerateJwt(landlord, "Landlord", isVerified: true);

        var approved = await SendAsync(
            HttpMethod.Post,
            "/api/admin/rooms/life-room/approve",
            adminToken,
            new { confirmedSafetyFeatures = Array.Empty<string>() },
            ifMatch: "\"1\"");
        Assert.That(approved.StatusCode, Is.EqualTo(HttpStatusCode.OK), await approved.Content.ReadAsStringAsync());
        Assert.That(approved.Headers.ETag!.Tag, Is.EqualTo("\"2\""));

        string publishedAtUtc;
        using (var body = JsonDocument.Parse(await approved.Content.ReadAsStringAsync()))
        {
            publishedAtUtc = body.RootElement.GetProperty("publishedAtUtc").GetString()!;
            Assert.Multiple(() =>
            {
                Assert.That(body.RootElement.GetProperty("status").GetString(), Is.EqualTo("Available"));
                Assert.That(body.RootElement.GetProperty("version").GetInt64(), Is.EqualTo(2));
            });
        }

        Assert.That(publishedAtUtc, Is.Not.Null.And.Not.Empty);
        Assert.That((await _client.GetAsync("/api/rooms/life-room")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await AssertSearchContainsAsync("life-room", contains: true);

        var rented = await SendAsync(
            HttpMethod.Post, "/api/landlord/rooms/life-room/mark-rented", landlordToken, ifMatch: "\"2\"");
        Assert.That(rented.StatusCode, Is.EqualTo(HttpStatusCode.OK), await rented.Content.ReadAsStringAsync());
        Assert.That(rented.Headers.ETag!.Tag, Is.EqualTo("\"3\""));
        await AssertLandlordStatusAsync(landlordToken, "life-room", "Rented", 3);
        await AssertSearchContainsAsync("life-room", contains: false);
        await AssertPublicStatusAsync("life-room", "Rented");

        var available = await SendAsync(
            HttpMethod.Post, "/api/landlord/rooms/life-room/mark-available", landlordToken, ifMatch: "\"3\"");
        Assert.That(available.StatusCode, Is.EqualTo(HttpStatusCode.OK), await available.Content.ReadAsStringAsync());
        Assert.That(available.Headers.ETag!.Tag, Is.EqualTo("\"4\""));
        await AssertSearchContainsAsync("life-room", contains: true);

        var unpublished = await SendAsync(
            HttpMethod.Post, "/api/landlord/rooms/life-room/unpublish", landlordToken, ifMatch: "\"4\"");
        Assert.That(unpublished.StatusCode, Is.EqualTo(HttpStatusCode.OK), await unpublished.Content.ReadAsStringAsync());
        Assert.That(unpublished.Headers.ETag!.Tag, Is.EqualTo("\"5\""));
        await AssertSearchContainsAsync("life-room", contains: false);
        await AssertPublicStatusAsync("life-room", "Unpublished");

        var republished = await SendAsync(
            HttpMethod.Post, "/api/landlord/rooms/life-room/republish", landlordToken, ifMatch: "\"5\"");
        Assert.That(republished.StatusCode, Is.EqualTo(HttpStatusCode.OK), await republished.Content.ReadAsStringAsync());
        Assert.That(republished.Headers.ETag!.Tag, Is.EqualTo("\"6\""));

        var detail = await SendAsync(HttpMethod.Get, "/api/landlord/rooms/life-room", landlordToken);
        Assert.That(detail.StatusCode, Is.EqualTo(HttpStatusCode.OK), await detail.Content.ReadAsStringAsync());
        using (var body = JsonDocument.Parse(await detail.Content.ReadAsStringAsync()))
        {
            Assert.Multiple(() =>
            {
                Assert.That(body.RootElement.GetProperty("status").GetString(), Is.EqualTo("Available"));
                Assert.That(body.RootElement.GetProperty("version").GetInt64(), Is.EqualTo(6));
                Assert.That(body.RootElement.GetProperty("publishedAtUtc").GetString(), Is.EqualTo(publishedAtUtc),
                    "BR-LST-06: PublishedAtUtc is the first publication and must not move on later transitions.");
            });
        }

        var list = await SendAsync(HttpMethod.Get, "/api/landlord/rooms", landlordToken);
        using (var body = JsonDocument.Parse(await list.Content.ReadAsStringAsync()))
        {
            var counts = body.RootElement.GetProperty("countsByStatus");
            Assert.Multiple(() =>
            {
                Assert.That(body.RootElement.GetProperty("totalCount").GetInt32(), Is.EqualTo(1));
                Assert.That(counts.GetProperty("Available").GetInt32(), Is.EqualTo(1));
                Assert.That(counts.GetProperty("Rented").GetInt32(), Is.Zero);
                Assert.That(counts.GetProperty("Unpublished").GetInt32(), Is.Zero);
            });
        }
    }

    // -------------------------------------------------------- rejected → resubmit (UC-41 retired)

    [Test]
    public async Task Rejected_Resubmit_Returns409AndKeepsRejectedStatusAndReason()
    {
        const string landlord = "reject-landlord";
        SeedUser(landlord, "Landlord", isVerified: true);
        SeedRoom("reject-room", landlord, ListingStatus.PendingReview, version: 1);
        var adminToken = await LoginAdminAsync();
        var landlordToken = _factory.GenerateJwt(landlord, "Landlord", isVerified: true);

        var rejected = await SendAsync(
            HttpMethod.Post,
            "/api/admin/rooms/reject-room/reject",
            adminToken,
            new { reason = "Photos do not match the listing." },
            ifMatch: "\"1\"");
        Assert.That(rejected.StatusCode, Is.EqualTo(HttpStatusCode.OK), await rejected.Content.ReadAsStringAsync());
        Assert.That(rejected.Headers.ETag!.Tag, Is.EqualTo("\"2\""));
        using (var body = JsonDocument.Parse(await rejected.Content.ReadAsStringAsync()))
        {
            Assert.Multiple(() =>
            {
                Assert.That(body.RootElement.GetProperty("status").GetString(), Is.EqualTo("Rejected"));
                Assert.That(body.RootElement.GetProperty("statusReason").GetString(),
                    Is.EqualTo("Photos do not match the listing."));
            });
        }

        // UC-41 retired (ADR-011 Addendum 2026-12-08): the landlord cannot push a legacy row back to PendingReview.
        var resubmitted = await SendAsync(
            HttpMethod.Post, "/api/landlord/rooms/reject-room/resubmit", landlordToken, ifMatch: "\"2\"");
        await AssertProblemAsync(resubmitted, HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION");

        await AssertLandlordStatusAsync(landlordToken, "reject-room", "Rejected", 2);
        var detail = await SendAsync(HttpMethod.Get, "/api/landlord/rooms/reject-room", landlordToken);
        using (var body = JsonDocument.Parse(await detail.Content.ReadAsStringAsync()))
        {
            Assert.That(body.RootElement.GetProperty("statusReason").GetString(),
                Is.EqualTo("Photos do not match the listing."));
        }

        var list = await SendAsync(HttpMethod.Get, "/api/landlord/rooms", landlordToken);
        using (var body = JsonDocument.Parse(await list.Content.ReadAsStringAsync()))
        {
            var counts = body.RootElement.GetProperty("countsByStatus");
            Assert.Multiple(() =>
            {
                Assert.That(counts.GetProperty("Rejected").GetInt32(), Is.EqualTo(1));
                Assert.That(counts.GetProperty("PendingReview").GetInt32(), Is.Zero);
            });
        }
    }

    // -------------------------------------------------------- suspended → resubmit (UC-41 retired)

    [Test]
    public async Task Suspended_Resubmit_Returns409AndKeepsSuspendedAndHidesPublicly()
    {
        const string landlord = "suspend-landlord";
        SeedUser(landlord, "Landlord", isVerified: true);
        SeedRoom("suspended-room", landlord, ListingStatus.Available, version: 1, verified: true);
        SeedRoom("rereview-room", landlord, ListingStatus.Available, version: 1, verified: true, needsReReview: true);
        var adminToken = await LoginAdminAsync();
        var landlordToken = _factory.GenerateJwt(landlord, "Landlord", isVerified: true);

        var suspended = await SendAsync(
            HttpMethod.Post,
            "/api/admin/rooms/suspended-room/suspend",
            adminToken,
            new { reason = "Reported by several students." },
            ifMatch: "\"1\"");
        Assert.That(suspended.StatusCode, Is.EqualTo(HttpStatusCode.OK), await suspended.Content.ReadAsStringAsync());
        Assert.That(suspended.Headers.ETag!.Tag, Is.EqualTo("\"2\""));
        using (var body = JsonDocument.Parse(await suspended.Content.ReadAsStringAsync()))
        {
            Assert.That(body.RootElement.GetProperty("status").GetString(), Is.EqualTo("Suspended"));
        }

        await AssertProblemAsync(
            await _client.GetAsync("/api/rooms/suspended-room"),
            HttpStatusCode.NotFound,
            "ROOM_NOT_FOUND");

        var landlordDetail = await SendAsync(
            HttpMethod.Get, "/api/landlord/rooms/suspended-room", landlordToken);
        Assert.That(landlordDetail.StatusCode, Is.EqualTo(HttpStatusCode.OK),
            await landlordDetail.Content.ReadAsStringAsync());
        using (var body = JsonDocument.Parse(await landlordDetail.Content.ReadAsStringAsync()))
        {
            Assert.That(body.RootElement.GetProperty("statusReason").GetString(),
                Is.EqualTo("Reported by several students."));
        }

        // UC-41 retired (ADR-011 Addendum 2026-12-08): the landlord cannot revive a Suspended listing.
        var resubmitted = await SendAsync(
            HttpMethod.Post, "/api/landlord/rooms/suspended-room/resubmit", landlordToken, ifMatch: "\"2\"");
        await AssertProblemAsync(resubmitted, HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION");

        await AssertLandlordStatusAsync(landlordToken, "suspended-room", "Suspended", 2);
        await AssertProblemAsync(
            await _client.GetAsync("/api/rooms/suspended-room"),
            HttpStatusCode.NotFound,
            "ROOM_NOT_FOUND");

        // UC-41 retired: republishing a legacy flagged row must clear NeedsReReview instead of
        // resurrecting the removed Admin re-review queue.
        var unpublished = await SendAsync(
            HttpMethod.Post, "/api/landlord/rooms/rereview-room/unpublish", landlordToken, ifMatch: "\"1\"");
        Assert.That(unpublished.StatusCode, Is.EqualTo(HttpStatusCode.OK), await unpublished.Content.ReadAsStringAsync());

        var republished = await SendAsync(
            HttpMethod.Post, "/api/landlord/rooms/rereview-room/republish", landlordToken, ifMatch: "\"2\"");
        Assert.That(republished.StatusCode, Is.EqualTo(HttpStatusCode.OK), await republished.Content.ReadAsStringAsync());
        using (var body = JsonDocument.Parse(await republished.Content.ReadAsStringAsync()))
        {
            Assert.Multiple(() =>
            {
                Assert.That(body.RootElement.GetProperty("status").GetString(), Is.EqualTo("Available"));
                Assert.That(body.RootElement.GetProperty("needsReReview").GetBoolean(), Is.False,
                    "Republish must clear the retired re-review flag.");
            });
        }
    }

    // -------------------------------------------------------- stale JWT trust gate (C19)

    [Test]
    public async Task Republish_WithStaleVerifiedJwt_RechecksAccountAndReturns403()
    {
        const string landlord = "stale-jwt-landlord";
        SeedUser(landlord, "Landlord", isVerified: true);
        SeedRoom("stale-jwt-room", landlord, ListingStatus.Unpublished, version: 1, verified: true);

        // The JWT was minted while the landlord was verified; only the DB state changes below.
        var landlordToken = _factory.GenerateJwt(landlord, "Landlord", isVerified: true);

        ExecuteNonQuery("UPDATE Users SET IsVerified = 0 WHERE Id = @id;", ("@id", landlord));
        var unverified = await SendAsync(
            HttpMethod.Post, "/api/landlord/rooms/stale-jwt-room/republish", landlordToken, ifMatch: "\"1\"");
        await AssertProblemAsync(unverified, HttpStatusCode.Forbidden, "LANDLORD_NOT_APPROVED");
        await AssertLandlordStatusAsync(landlordToken, "stale-jwt-room", "Unpublished", 1);

        ExecuteNonQuery(
            "UPDATE Users SET IsVerified = 1, IsLockedByAdmin = 1, AdminLockReason = @reason WHERE Id = @id;",
            ("@id", landlord),
            ("@reason", "Admin locked this account."));
        var locked = await SendAsync(
            HttpMethod.Post, "/api/landlord/rooms/stale-jwt-room/republish", landlordToken, ifMatch: "\"1\"");
        await AssertProblemAsync(locked, HttpStatusCode.Forbidden, "ACCOUNT_LOCKED");
        await AssertLandlordStatusAsync(landlordToken, "stale-jwt-room", "Unpublished", 1);
    }

    [Test]
    public async Task CreateListing_WithStaleVerifiedJwt_RechecksAccountAndReturns403()
    {
        const string landlord = "stale-create-landlord";
        SeedUser(landlord, "Landlord", isVerified: true);
        var landlordToken = _factory.GenerateJwt(landlord, "Landlord", isVerified: true);
        var photoIds = await UploadThreePhotosAsync(_factory, landlordToken);

        ExecuteNonQuery("UPDATE Users SET IsVerified = 0 WHERE Id = @id;", ("@id", landlord));
        var unverified = await SendAsync(
            HttpMethod.Post, "/api/landlord/rooms", landlordToken, ListingPayload(photoIds));
        await AssertProblemAsync(unverified, HttpStatusCode.Forbidden, "LANDLORD_NOT_APPROVED");

        ExecuteNonQuery(
            "UPDATE Users SET IsVerified = 1, IsLockedByAdmin = 1, AdminLockReason = @reason WHERE Id = @id;",
            ("@id", landlord),
            ("@reason", "Admin locked this account."));
        var locked = await SendAsync(
            HttpMethod.Post, "/api/landlord/rooms", landlordToken, ListingPayload(photoIds));
        await AssertProblemAsync(locked, HttpStatusCode.Forbidden, "ACCOUNT_LOCKED");

        using var lease = _factory.OpenDatabaseConnection();
        using var count = lease.Connection.CreateCommand();
        count.CommandText = "SELECT COUNT(1) FROM Rooms WHERE LandlordId = @id;";
        count.Parameters.AddWithValue("@id", landlord);
        Assert.That(Convert.ToInt64(count.ExecuteScalar(), CultureInfo.InvariantCulture), Is.Zero,
            "A blocked stale JWT must never create a listing.");
    }

    // -------------------------------------------------------- alert delivery & idempotency (H1)

    [Test]
    public async Task CreateListing_DirectPublish_DeliversExactlyOneAlertAcrossTransitionsAndSweep()
    {
        using var alertFactory = new TestApiFactory(new TestApiHostOptions
        {
            SeedDemoRooms = false,
            ExtraSettings = new Dictionary<string, string?>
            {
                // Drive the matcher deterministically instead of racing the hosted background loop.
                ["Push:MatcherEnabled"] = "false"
            }
        });

        const string landlord = "alert-landlord";
        const string student = "alert-student";
        SeedUser(landlord, "Landlord", isVerified: true, factory: alertFactory);
        SeedUser(student, "Student", isVerified: true, factory: alertFactory);
        var landlordToken = alertFactory.GenerateJwt(landlord, "Landlord", isVerified: true);
        var studentToken = alertFactory.GenerateJwt(student, "Student", isVerified: true);

        var searchResponse = await SendAsync(
            alertFactory.Client,
            HttpMethod.Post,
            "/api/me/saved-searches",
            studentToken,
            new CreateSavedSearchRequest(
                "Phòng gần ICTU",
                new SearchCriteriaDto(
                    "ICTU",
                    MinRentVnd: null,
                    MaxRentVnd: 3_000_000,
                    MinAreaM2: null,
                    MaxAreaM2: null,
                    RoomTypes: new[] { RoomType.BoardingRoom },
                    MaxDistanceKm: 5.0,
                    Sort: "distance",
                    Polygon: null),
                AlertState.Active));
        Assert.That(searchResponse.StatusCode, Is.EqualTo(HttpStatusCode.Created),
            await searchResponse.Content.ReadAsStringAsync());

        var photoIds = await UploadThreePhotosAsync(alertFactory, landlordToken);
        var created = await SendAsync(
            alertFactory.Client, HttpMethod.Post, "/api/landlord/rooms", landlordToken, ListingPayload(photoIds));
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created),
            await created.Content.ReadAsStringAsync());

        string roomId;
        using (var body = JsonDocument.Parse(await created.Content.ReadAsStringAsync()))
        {
            roomId = body.RootElement.GetProperty("id").GetString()!;
        }

        Assert.That(created.Headers.Location?.ToString(), Is.EqualTo($"/api/landlord/rooms/{roomId}"),
            "ADR-012: 201 Created carries the resource Location.");

        using var scope = alertFactory.WebApp.Services.CreateScope();
        var match = scope.ServiceProvider.GetRequiredService<IMatchListingAlertsUseCase>();
        var sweep = scope.ServiceProvider.GetRequiredService<ISweepPublishedListingAlertsUseCase>();

        await Assert.MultipleAsync(async () =>
        {
            Assert.That(await match.ExecuteAsync(roomId), Is.EqualTo(1), "The first match delivers one alert.");
            Assert.That(await match.ExecuteAsync(roomId), Is.Zero, "BR-ALR-05: re-matching is idempotent.");
            Assert.That(await sweep.ExecuteAsync(), Is.Zero, "The sweep must not duplicate a delivered alert.");
        });

        var update = await SendAsync(
            alertFactory.Client,
            HttpMethod.Put,
            $"/api/landlord/rooms/{roomId}",
            landlordToken,
            ListingPayload(photoIds),
            ifMatch: "\"1\"");
        Assert.That(update.StatusCode, Is.EqualTo(HttpStatusCode.OK), await update.Content.ReadAsStringAsync());

        var rented = await SendAsync(
            alertFactory.Client, HttpMethod.Post, $"/api/landlord/rooms/{roomId}/mark-rented",
            landlordToken, ifMatch: "\"2\"");
        Assert.That(rented.StatusCode, Is.EqualTo(HttpStatusCode.OK), await rented.Content.ReadAsStringAsync());
        var available = await SendAsync(
            alertFactory.Client, HttpMethod.Post, $"/api/landlord/rooms/{roomId}/mark-available",
            landlordToken, ifMatch: "\"3\"");
        Assert.That(available.StatusCode, Is.EqualTo(HttpStatusCode.OK), await available.Content.ReadAsStringAsync());

        var unpublished = await SendAsync(
            alertFactory.Client, HttpMethod.Post, $"/api/landlord/rooms/{roomId}/unpublish",
            landlordToken, ifMatch: "\"4\"");
        Assert.That(unpublished.StatusCode, Is.EqualTo(HttpStatusCode.OK), await unpublished.Content.ReadAsStringAsync());
        var republished = await SendAsync(
            alertFactory.Client, HttpMethod.Post, $"/api/landlord/rooms/{roomId}/republish",
            landlordToken, ifMatch: "\"5\"");
        Assert.That(republished.StatusCode, Is.EqualTo(HttpStatusCode.OK), await republished.Content.ReadAsStringAsync());

        await Assert.MultipleAsync(async () =>
        {
            Assert.That(await match.ExecuteAsync(roomId), Is.Zero,
                "Edit/mark-available/republish must not fire a second alert.");
            Assert.That(await sweep.ExecuteAsync(), Is.Zero, "The sweep must stay idempotent across transitions.");
        });

        using var lease = alertFactory.OpenDatabaseConnection();
        using var logs = lease.Connection.CreateCommand();
        logs.CommandText = "SELECT COUNT(1) FROM SavedSearchAlertLogs WHERE RoomId = @roomId;";
        logs.Parameters.AddWithValue("@roomId", roomId);
        Assert.That(Convert.ToInt64(logs.ExecuteScalar(), CultureInfo.InvariantCulture), Is.EqualTo(1),
            "BR-ALR-05: exactly one alert log for the search/listing pair.");

        using var notifications = lease.Connection.CreateCommand();
        notifications.CommandText =
            "SELECT COUNT(1) FROM Notifications WHERE TargetId = @roomId AND Type = 'NewListingMatch';";
        notifications.Parameters.AddWithValue("@roomId", roomId);
        Assert.That(Convert.ToInt64(notifications.ExecuteScalar(), CultureInfo.InvariantCulture), Is.EqualTo(1),
            "The student inbox must receive exactly one NewListingMatch notification.");
    }

    [Test]
    public async Task EditAndMarkAvailable_WithStaleVerifiedJwt_RechecksAccountAndReturns403()
    {
        const string landlord = "stale-edit-landlord";
        SeedUser(landlord, "Landlord", isVerified: true);
        SeedRoom("stale-edit-room", landlord, ListingStatus.Rented, version: 1, verified: true);
        var landlordToken = _factory.GenerateJwt(landlord, "Landlord", isVerified: true);

        ExecuteNonQuery("UPDATE Users SET IsVerified = 0 WHERE Id = @id;", ("@id", landlord));

        var markAvailable = await SendAsync(
            HttpMethod.Post, "/api/landlord/rooms/stale-edit-room/mark-available", landlordToken, ifMatch: "\"1\"");
        await AssertProblemAsync(markAvailable, HttpStatusCode.Forbidden, "LANDLORD_NOT_APPROVED");
        await AssertLandlordStatusAsync(landlordToken, "stale-edit-room", "Rented", 1);

        var update = await SendAsync(
            HttpMethod.Put,
            "/api/landlord/rooms/stale-edit-room",
            landlordToken,
            ListingPayload(Array.Empty<string>()),
            ifMatch: "\"1\"");
        await AssertProblemAsync(update, HttpStatusCode.Forbidden, "LANDLORD_NOT_APPROVED");
        await AssertLandlordStatusAsync(landlordToken, "stale-edit-room", "Rented", 1);
    }

    // -------------------------------------------------------- quota concurrency on a file DB (C09)

    [Test]
    public async Task CreateListing_ConcurrentRequestsAtQuotaBoundary_OnlyOneSucceeds()
    {
        using var fileFactory = new TestApiFactory(new TestApiHostOptions
        {
            SeedDemoRooms = false,
            UseFileDatabase = true
        });

        const string landlord = "quota-race-landlord";
        SeedUser(landlord, "Landlord", isVerified: true, factory: fileFactory);
        for (var index = 1; index <= 49; index++)
        {
            SeedRoom($"quota-room-{index:D2}", landlord, ListingStatus.Available, version: 1, factory: fileFactory);
        }

        var token = fileFactory.GenerateJwt(landlord, "Landlord", isVerified: true);
        var photosA = await UploadThreePhotosAsync(fileFactory, token);
        var photosB = await UploadThreePhotosAsync(fileFactory, token);

        var responses = await Task.WhenAll(
            SendCreateListingAsync(fileFactory, token, photosA),
            SendCreateListingAsync(fileFactory, token, photosB));
        try
        {
            var statuses = responses.Select(response => response.StatusCode).ToArray();
            Assert.Multiple(() =>
            {
                Assert.That(statuses.Count(status => status == HttpStatusCode.Created), Is.EqualTo(1),
                    $"Exactly one create must win the 49/50 race; got: {string.Join(", ", statuses)}.");
                Assert.That(statuses.Count(status => status == HttpStatusCode.Conflict), Is.EqualTo(1),
                    $"The losing request must be 409 LIMIT_EXCEEDED; got: {string.Join(", ", statuses)}.");
            });

            var conflict = responses.Single(response => response.StatusCode == HttpStatusCode.Conflict);
            using (var problem = JsonDocument.Parse(await conflict.Content.ReadAsStringAsync()))
            {
                Assert.That(problem.RootElement.GetProperty("errorCode").GetString(),
                    Is.EqualTo("LIMIT_EXCEEDED"));
            }

            var list = await SendAsync(fileFactory.Client, HttpMethod.Get, "/api/landlord/rooms", token);
            using (var body = JsonDocument.Parse(await list.Content.ReadAsStringAsync()))
            {
                Assert.Multiple(() =>
                {
                    Assert.That(body.RootElement.GetProperty("totalCount").GetInt32(), Is.EqualTo(50));
                    Assert.That(body.RootElement.GetProperty("countsByStatus").GetProperty("Available").GetInt32(),
                        Is.EqualTo(50));
                });
            }

            using var lease = fileFactory.OpenDatabaseConnection();
            using var count = lease.Connection.CreateCommand();
            count.CommandText = "SELECT COUNT(1) FROM Rooms WHERE Status <> 'Unpublished' AND LandlordId = @landlordId;";
            count.Parameters.AddWithValue("@landlordId", landlord);
            Assert.That(Convert.ToInt64(count.ExecuteScalar(), CultureInfo.InvariantCulture), Is.EqualTo(50),
                "BR-LST-11: the active-listing cap of 50 must hold after the race.");
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    // -------------------------------------------------------- RBAC + anti-IDOR

    [Test]
    public async Task RbacAndAntiIdor_EnforcedOnLifecycleEndpoints()
    {
        SeedUser("idor-owner", "Landlord", isVerified: true);
        SeedUser("idor-other", "Landlord", isVerified: true);
        SeedUser("idor-unverified", "Landlord", isVerified: false);
        SeedRoom("idor-owner-room", "idor-owner", ListingStatus.Available, version: 1, verified: true);
        SeedRoom("idor-unverified-room", "idor-unverified", ListingStatus.Available, version: 1);

        var ownerToken = _factory.GenerateJwt("idor-owner", "Landlord", isVerified: true);
        var otherToken = _factory.GenerateJwt("idor-other", "Landlord", isVerified: true);
        var unverifiedToken = _factory.GenerateJwt("idor-unverified", "Landlord", isVerified: false);
        var studentToken = _factory.GenerateJwt("idor-student", "Student", isVerified: true);

        await AssertProblemAsync(
            await SendAsync(HttpMethod.Get, "/api/landlord/rooms/idor-owner-room"),
            HttpStatusCode.Unauthorized,
            "UNAUTHORIZED");

        await AssertProblemAsync(
            await SendAsync(HttpMethod.Get, "/api/landlord/rooms/idor-owner-room", studentToken),
            HttpStatusCode.Forbidden,
            "FORBIDDEN");

        await AssertProblemAsync(
            await SendAsync(HttpMethod.Get, "/api/landlord/rooms/idor-owner-room", otherToken),
            HttpStatusCode.NotFound,
            "ROOM_NOT_FOUND");

        await AssertProblemAsync(
            await SendAsync(
                HttpMethod.Post, "/api/landlord/rooms/idor-owner-room/mark-rented", otherToken, ifMatch: "\"1\""),
            HttpStatusCode.NotFound,
            "ROOM_NOT_FOUND");

        var rented = await SendAsync(
            HttpMethod.Post, "/api/landlord/rooms/idor-unverified-room/mark-rented", unverifiedToken, ifMatch: "\"1\"");
        Assert.That(rented.StatusCode, Is.EqualTo(HttpStatusCode.OK), await rented.Content.ReadAsStringAsync());
        Assert.That(rented.Headers.ETag!.Tag, Is.EqualTo("\"2\""));

        var unpublished = await SendAsync(
            HttpMethod.Post, "/api/landlord/rooms/idor-unverified-room/unpublish", unverifiedToken, ifMatch: "\"2\"");
        Assert.That(unpublished.StatusCode, Is.EqualTo(HttpStatusCode.OK), await unpublished.Content.ReadAsStringAsync());
        Assert.That(unpublished.Headers.ETag!.Tag, Is.EqualTo("\"3\""));

        await AssertProblemAsync(
            await SendAsync(
                HttpMethod.Post, "/api/landlord/rooms/idor-unverified-room/republish", unverifiedToken, ifMatch: "\"3\""),
            HttpStatusCode.Forbidden,
            "FORBIDDEN");

        await AssertProblemAsync(
            await SendAsync(
                HttpMethod.Post, "/api/landlord/rooms/idor-unverified-room/resubmit", unverifiedToken, ifMatch: "\"3\""),
            HttpStatusCode.Forbidden,
            "FORBIDDEN");

        await AssertLandlordStatusAsync(ownerToken, "idor-owner-room", "Available", 1);
    }

    // -------------------------------------------------------- strong If-Match

    [Test]
    public async Task StrongIfMatch_RequiredAndEnforced_WithoutChangingVersion()
    {
        const string landlord = "ifmatch-landlord";
        SeedUser(landlord, "Landlord", isVerified: true);
        SeedRoom("ifmatch-room", landlord, ListingStatus.Available, version: 2, verified: true);
        var landlordToken = _factory.GenerateJwt(landlord, "Landlord", isVerified: true);

        await AssertProblemAsync(
            await SendAsync(HttpMethod.Post, "/api/landlord/rooms/ifmatch-room/mark-rented", landlordToken),
            HttpStatusCode.PreconditionRequired,
            "IF_MATCH_REQUIRED");
        await AssertLandlordStatusAsync(landlordToken, "ifmatch-room", "Available", 2);

        // ADR-012 §5: weak ETags never match a strong If-Match.
        await AssertProblemAsync(
            await SendAsync(
                HttpMethod.Post, "/api/landlord/rooms/ifmatch-room/mark-rented", landlordToken, ifMatch: "W/\"2\""),
            HttpStatusCode.PreconditionFailed,
            "ETAG_MISMATCH");
        await AssertLandlordStatusAsync(landlordToken, "ifmatch-room", "Available", 2);

        await AssertProblemAsync(
            await SendAsync(
                HttpMethod.Post, "/api/landlord/rooms/ifmatch-room/mark-rented", landlordToken, ifMatch: "\"1\""),
            HttpStatusCode.PreconditionFailed,
            "ETAG_MISMATCH");
        await AssertLandlordStatusAsync(landlordToken, "ifmatch-room", "Available", 2);

        var rented = await SendAsync(
            HttpMethod.Post, "/api/landlord/rooms/ifmatch-room/mark-rented", landlordToken, ifMatch: "\"2\"");
        Assert.That(rented.StatusCode, Is.EqualTo(HttpStatusCode.OK), await rented.Content.ReadAsStringAsync());
        Assert.That(rented.Headers.ETag!.Tag, Is.EqualTo("\"3\""));
        await AssertLandlordStatusAsync(landlordToken, "ifmatch-room", "Rented", 3);
    }

    // ADR-012 §5: duplicate If-Match headers are ambiguous, so they fail closed instead of using the first value.
    [Test]
    public async Task StrongIfMatch_DuplicateHeaders_RejectedAsEtagMismatch()
    {
        const string landlord = "ifmatch-dup-landlord";
        SeedUser(landlord, "Landlord", isVerified: true);
        SeedRoom("ifmatch-dup-room", landlord, ListingStatus.Available, version: 2, verified: true);
        var landlordToken = _factory.GenerateJwt(landlord, "Landlord", isVerified: true);

        using var request = new HttpRequestMessage(
            HttpMethod.Post, "/api/landlord/rooms/ifmatch-dup-room/mark-rented");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", landlordToken);
        request.Headers.TryAddWithoutValidation("If-Match", "\"2\"");
        request.Headers.TryAddWithoutValidation("If-Match", "\"1\"");

        var response = await _client.SendAsync(request);

        await AssertProblemAsync(response, HttpStatusCode.PreconditionFailed, "ETAG_MISMATCH");
        await AssertLandlordStatusAsync(landlordToken, "ifmatch-dup-room", "Available", 2);
    }

    // -------------------------------------------------------- query validation

    [TestCase("pageNumber=0")]
    [TestCase("pageSize=0")]
    [TestCase("pageSize=51")]
    [TestCase("status=NotAStatus")]
    [TestCase("status=0")]
    [TestCase("status=2")]
    [TestCase("status=Available,Rejected")]
    [TestCase("status=Rejected,Rented")]
    [TestCase("status=Available&status=Rented")]
    public async Task ListMyListings_InvalidQuery_Returns400ValidationFailed(string query)
    {
        var landlordToken = _factory.GenerateJwt("query-landlord", "Landlord", isVerified: true);

        var response = await SendAsync(HttpMethod.Get, $"/api/landlord/rooms?{query}", landlordToken);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    [Test]
    public async Task ListMyListings_ValidStatusName_Returns200()
    {
        const string landlord = "query-valid-landlord";
        SeedUser(landlord, "Landlord", isVerified: true);
        SeedRoom("query-room", landlord, ListingStatus.Available, version: 1, verified: true);
        var landlordToken = _factory.GenerateJwt(landlord, "Landlord", isVerified: true);

        var response = await SendAsync(HttpMethod.Get, "/api/landlord/rooms?status=Available", landlordToken);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Multiple(() =>
        {
            Assert.That(body.RootElement.GetProperty("totalCount").GetInt32(), Is.EqualTo(1));
            Assert.That(body.RootElement.GetProperty("items")[0].GetProperty("status").GetString(),
                Is.EqualTo("Available"));
        });
    }

    [Test]
    public async Task ListMyListings_StatusNameIsCaseInsensitive_Returns200()
    {
        const string landlord = "query-case-landlord";
        SeedUser(landlord, "Landlord", isVerified: true);
        SeedRoom("query-case-room", landlord, ListingStatus.Available, version: 1, verified: true);
        var landlordToken = _factory.GenerateJwt(landlord, "Landlord", isVerified: true);

        var response = await SendAsync(HttpMethod.Get, "/api/landlord/rooms?status=available", landlordToken);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(body.RootElement.GetProperty("totalCount").GetInt32(), Is.EqualTo(1));
    }

    [Test]
    public async Task ListMyListings_EmptyStatus_Returns200WithoutFilter()
    {
        const string landlord = "query-empty-landlord";
        SeedUser(landlord, "Landlord", isVerified: true);
        SeedRoom("query-empty-room", landlord, ListingStatus.Available, version: 1, verified: true);
        var landlordToken = _factory.GenerateJwt(landlord, "Landlord", isVerified: true);

        var response = await SendAsync(HttpMethod.Get, "/api/landlord/rooms?status=", landlordToken);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Multiple(() =>
        {
            Assert.That(body.RootElement.GetProperty("totalCount").GetInt32(), Is.EqualTo(1));
            Assert.That(body.RootElement.GetProperty("items")[0].GetProperty("id").GetString(),
                Is.EqualTo("query-empty-room"));
        });
    }

    // -------------------------------------------------------- BR-LST-11 cap on republish

    [Test]
    public async Task RepublishAtListingCap_Returns409LimitExceeded_ThenSucceedsAfterUnpublish()
    {
        const string landlord = "cap-landlord";
        SeedUser(landlord, "Landlord", isVerified: true);
        for (var index = 1; index <= 50; index++)
        {
            SeedRoom($"cap-room-{index:D2}", landlord, ListingStatus.Available, version: 1);
        }

        SeedRoom("cap-target", landlord, ListingStatus.Unpublished, version: 2, verified: true);
        var landlordToken = _factory.GenerateJwt(landlord, "Landlord", isVerified: true);

        var blocked = await SendAsync(
            HttpMethod.Post, "/api/landlord/rooms/cap-target/republish", landlordToken, ifMatch: "\"2\"");
        await AssertProblemAsync(blocked, HttpStatusCode.Conflict, "LIMIT_EXCEEDED");
        await AssertLandlordStatusAsync(landlordToken, "cap-target", "Unpublished", 2);

        var unpublished = await SendAsync(
            HttpMethod.Post, "/api/landlord/rooms/cap-room-01/unpublish", landlordToken, ifMatch: "\"1\"");
        Assert.That(unpublished.StatusCode, Is.EqualTo(HttpStatusCode.OK), await unpublished.Content.ReadAsStringAsync());

        var allowed = await SendAsync(
            HttpMethod.Post, "/api/landlord/rooms/cap-target/republish", landlordToken, ifMatch: "\"2\"");
        Assert.That(allowed.StatusCode, Is.EqualTo(HttpStatusCode.OK), await allowed.Content.ReadAsStringAsync());
        Assert.That(allowed.Headers.ETag!.Tag, Is.EqualTo("\"3\""));
        await AssertLandlordStatusAsync(landlordToken, "cap-target", "Available", 3);
    }

    // ----------------------------------------------------------------- helpers

    private async Task<string> LoginAdminAsync()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest(AdminEmail, AdminPassword));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("accessToken").GetString()!;
    }

    private Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string url,
        string? token = null,
        object? body = null,
        string? ifMatch = null) =>
        SendAsync(_client, method, url, token, body, ifMatch);

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpMethod method,
        string url,
        string? token = null,
        object? body = null,
        string? ifMatch = null)
    {
        using var request = new HttpRequestMessage(method, url);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> SendCreateListingAsync(
        TestApiFactory factory,
        string token,
        IReadOnlyList<string> photoIds) =>
        await SendAsync(factory.Client, HttpMethod.Post, "/api/landlord/rooms", token, ListingPayload(photoIds));

    private static async Task<string[]> UploadThreePhotosAsync(TestApiFactory factory, string token)
    {
        var photoIds = new List<string>();
        for (var index = 0; index < 3; index++)
        {
            using var content = new MultipartFormDataContent();
            var file = new ByteArrayContent(AppTestData.Jpeg());
            file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            content.Add(file, "file", $"photo-{index}.jpg");
            content.Add(new StringContent("Standard"), "kind");

            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/landlord/photos")
            {
                Content = content
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await factory.Client.SendAsync(request);
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created),
                await response.Content.ReadAsStringAsync());
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            photoIds.Add(body.RootElement.GetProperty("id").GetString()!);
        }

        return photoIds.ToArray();
    }

    private static object ListingPayload(IReadOnlyList<string> photoIds) => new
    {
        title = "Phong tro kiem thu gioi han 50 bai dang",
        description = "Phong sach, gan truong.",
        roomType = "BoardingRoom",
        monthlyRentVnd = 1_800_000,
        depositVnd = 1_800_000,
        areaM2 = 20.0,
        maxOccupants = 2,
        furnishing = "Basic",
        availableFrom = "2026-12-01",
        address = new { addressLine = "Tan Thinh", ward = "Tan Thinh", district = "TP. Thai Nguyen" },
        location = new { latitude = 21.5851, longitude = 105.8066 },
        utilities = new
        {
            electricityPriceVndPerKwh = 3_800,
            waterPriceVnd = 70_000,
            waterPriceUnit = "PerPerson",
            internetFeeVnd = 120_000,
            parkingFeeVnd = 60_000,
            otherFeesNote = (string?)null
        },
        amenities = new[] { "Wifi", "Bed" },
        safetyFeatures = new[] { "Cctv" },
        photoIds,
        houseRules = (object?)null
    };

    private void ExecuteNonQuery(string sql, params (string Name, object Value)[] parameters)
    {
        using var lease = _factory.OpenDatabaseConnection();
        using var command = lease.Connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        command.ExecuteNonQuery();
    }

    private async Task AssertLandlordStatusAsync(string token, string roomId, string expectedStatus, long expectedVersion)
    {
        var response = await SendAsync(HttpMethod.Get, $"/api/landlord/rooms/{roomId}", token);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Multiple(() =>
        {
            Assert.That(body.RootElement.GetProperty("status").GetString(), Is.EqualTo(expectedStatus));
            Assert.That(body.RootElement.GetProperty("version").GetInt64(), Is.EqualTo(expectedVersion));
        });
    }

    private async Task AssertSearchContainsAsync(string roomId, bool contains)
    {
        var response = await _client.GetAsync("/api/rooms?campusId=ICTU&pageSize=50");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var ids = body.RootElement.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("id").GetString())
            .ToList();
        Assert.That(ids.Contains(roomId), Is.EqualTo(contains), $"Public search visibility of '{roomId}'.");
    }

    private async Task AssertPublicStatusAsync(string roomId, string expectedStatus)
    {
        var response = await _client.GetAsync($"/api/rooms/{roomId}");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(body.RootElement.GetProperty("status").GetString(), Is.EqualTo(expectedStatus));
    }

    private void SeedUser(string id, string role, bool isVerified, TestApiFactory? factory = null)
    {
        var target = factory ?? _factory;
        using var lease = target.OpenDatabaseConnection();
        using var command = lease.Connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Users (
                Id, Email, NormalizedEmail, FullName, PasswordHash, Role, AuthProvider,
                SsoSubjectId, PhoneNumber, StudentCode, IsVerified, FailedLoginCount,
                LockoutEndUtc, CreatedAtUtc, UpdatedAtUtc, SelectedCampusId, PreferredLanguage, Version
            ) VALUES (
                @id, @email, @normalizedEmail, @fullName, NULL, @role, 'Local',
                NULL, '0912345678', NULL, @isVerified, 0,
                NULL, @now, @now, 'ICTU', 'en', 1
            );
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@email", id + "@example.com");
        command.Parameters.AddWithValue("@normalizedEmail", id.ToLowerInvariant() + "@example.com");
        command.Parameters.AddWithValue("@fullName", role + " Test");
        command.Parameters.AddWithValue("@role", role);
        command.Parameters.AddWithValue("@isVerified", isVerified ? 1 : 0);
        command.Parameters.AddWithValue("@now", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();
    }

    private void SeedRoom(
        string id,
        string landlordId,
        ListingStatus status,
        int version = 1,
        bool needsReReview = false,
        bool verified = false,
        string? statusReason = null,
        TestApiFactory? factory = null)
    {
        var createdAt = DateTime.UtcNow.AddDays(-1);
        var verifiedAtUtc = verified ? createdAt : (DateTime?)null;
        var publishedAtUtc = verified ? createdAt : (DateTime?)null;
        var target = factory ?? _factory;
        using var lease = target.OpenDatabaseConnection();
        using var command = lease.Connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Rooms (
                Id, LandlordId, Title, Description, RoomType, MonthlyRentVnd, DepositVnd, AreaM2,
                MaxOccupants, Furnishing, AvailableFrom, AddressLine, Ward, District, Latitude, Longitude,
                ElectricityPriceVndPerKwh, WaterPriceVnd, WaterPriceUnit, InternetFeeVnd, ParkingFeeVnd,
                OtherFeesNote, Status, StatusReason, NeedsReReview, IsSafetyVerified, VerifiedAtUtc,
                VerifiedByUserId, PublishedAtUtc, LastUpdatedAtUtc, CreatedAtUtc, Version
            ) VALUES (
                @id, @landlordId, @title, NULL, 'BoardingRoom', 1800000, 1800000, 20.0,
                2, 'Basic', NULL, 'So 1', 'Ward', 'District', 21.5851, 105.8066,
                NULL, NULL, NULL, NULL, NULL,
                NULL, @status, @statusReason, @needsReReview, @isSafetyVerified, @verifiedAtUtc,
                @verifiedByUserId, @publishedAtUtc, @lastUpdatedAtUtc, @createdAtUtc, @version
            );
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@landlordId", landlordId);
        command.Parameters.AddWithValue("@title", $"Lifecycle room {id}");
        command.Parameters.AddWithValue("@status", status.ToString());
        command.Parameters.AddWithValue("@statusReason", (object?)statusReason ?? DBNull.Value);
        command.Parameters.AddWithValue("@needsReReview", needsReReview ? 1 : 0);
        command.Parameters.AddWithValue("@isSafetyVerified", verified ? 1 : 0);
        command.Parameters.AddWithValue("@verifiedAtUtc", (object?)verifiedAtUtc ?? DBNull.Value);
        command.Parameters.AddWithValue("@verifiedByUserId", verified ? "seed-admin" : DBNull.Value);
        command.Parameters.AddWithValue("@publishedAtUtc", (object?)publishedAtUtc ?? DBNull.Value);
        command.Parameters.AddWithValue("@lastUpdatedAtUtc", createdAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@createdAtUtc", createdAt.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@version", version);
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
