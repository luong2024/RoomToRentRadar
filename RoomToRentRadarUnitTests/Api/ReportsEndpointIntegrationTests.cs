using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;
using RoomToRentRadarUnitTests.TestInfrastructure;

namespace RoomToRentRadarUnitTests.Api;

/// <summary>
/// US12 / T12.1 end-to-end integration tests through the real HTTP pipeline, SQLite migrations (0014),
/// Application use cases, localized notifications and audit logging (UC-15, UC-42, BR-RPT-01..05, BR-LST-04a).
/// </summary>
[TestFixture]
public class ReportsEndpointIntegrationTests
{
    private TestApiFactory _factory = null!;

    [SetUp]
    public void SetUp()
    {
        _factory = new TestApiFactory(new TestApiHostOptions
        {
            SeedDemoRooms = false,
            SeedExtendedDemoData = false,
            SeedDemoPhotos = false,
            UseMockPush = true,
            DisableMediaBackgroundJobs = true
        });
    }

    [TearDown]
    public void TearDown()
    {
        _factory.Dispose();
    }

    // ----------------------------------------------------------------- Auth & RBAC

    [Test]
    public async Task Endpoints_Anonymous_Return401Unauthorized()
    {
        var postReport = await _factory.Client.PostAsJsonAsync(
            "/api/rooms/room-1/reports",
            new CreateReportRequest(ReportReason.Scam, "Scam"));
        var listReports = await _factory.Client.GetAsync("/api/admin/reports");
        var resolveReport = await _factory.Client.PostAsJsonAsync(
            "/api/admin/reports/rpt-1/resolve",
            new ResolveReportRequest(ReportResolution.Dismissed, "Invalid", false));

        await AssertProblemAsync(postReport, HttpStatusCode.Unauthorized, ProblemCodes.Unauthorized);
        await AssertProblemAsync(listReports, HttpStatusCode.Unauthorized, ProblemCodes.Unauthorized);
        await AssertProblemAsync(resolveReport, HttpStatusCode.Unauthorized, ProblemCodes.Unauthorized);
    }

    [Test]
    public async Task AdminReportEndpoints_NonAdminRoles_Return403Forbidden()
    {
        using var studentClient = _factory.CreateAuthenticatedClient("stu-1", "Student");
        using var landlordClient = _factory.CreateAuthenticatedClient("ll-1", "Landlord");

        var stuList = await studentClient.GetAsync("/api/admin/reports");
        var llList = await landlordClient.GetAsync("/api/admin/reports");
        var stuResolve = await studentClient.PostAsJsonAsync(
            "/api/admin/reports/rpt-1/resolve",
            new ResolveReportRequest(ReportResolution.Dismissed, "Note", false));
        var llResolve = await landlordClient.PostAsJsonAsync(
            "/api/admin/reports/rpt-1/resolve",
            new ResolveReportRequest(ReportResolution.Dismissed, "Note", false));

        await AssertProblemAsync(stuList, HttpStatusCode.Forbidden, ProblemCodes.Forbidden);
        await AssertProblemAsync(llList, HttpStatusCode.Forbidden, ProblemCodes.Forbidden);
        await AssertProblemAsync(stuResolve, HttpStatusCode.Forbidden, ProblemCodes.Forbidden);
        await AssertProblemAsync(llResolve, HttpStatusCode.Forbidden, ProblemCodes.Forbidden);
    }

    // ----------------------------------------------------------------- reportRoom (POST /api/rooms/{roomId}/reports)

    [TestCase(ListingStatus.Available)]
    [TestCase(ListingStatus.Rented)]
    [TestCase(ListingStatus.Unpublished)]
    public async Task ReportRoom_PubliclyViewableListing_Returns201Created(ListingStatus status)
    {
        SeedUser("landlord-1", "Landlord", "en");
        SeedUser("student-1", "Student", "vi");
        SeedRoom("room-1", "landlord-1", status, DateTime.UtcNow.AddDays(-2));

        using var studentClient = _factory.CreateAuthenticatedClient("student-1", "Student");
        var response = await studentClient.PostAsJsonAsync(
            "/api/rooms/room-1/reports",
            new CreateReportRequest(ReportReason.IncorrectInformation, "Rent is higher than listed."));

        var payload = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created), payload);

        using var doc = JsonDocument.Parse(payload);
        var root = doc.RootElement;
        Assert.Multiple(() =>
        {
            Assert.That(root.GetProperty("id").GetString(), Is.Not.Null.And.Not.Empty);
            Assert.That(root.GetProperty("status").GetString(), Is.EqualTo("Open"));
            Assert.That(root.GetProperty("createdAtUtc").GetDateTime(), Is.GreaterThan(DateTime.UtcNow.AddMinutes(-5)));
        });
    }

    [TestCase(ListingStatus.PendingReview)]
    [TestCase(ListingStatus.Rejected)]
    [TestCase(ListingStatus.Suspended)]
    public async Task ReportRoom_HiddenOrMissingListing_Returns404RoomNotFound(ListingStatus hiddenStatus)
    {
        SeedUser("landlord-1", "Landlord", "en");
        SeedUser("student-1", "Student", "en");
        SeedRoom("room-hidden", "landlord-1", hiddenStatus, DateTime.UtcNow.AddDays(-1));

        using var studentClient = _factory.CreateAuthenticatedClient("student-1", "Student");
        var hiddenResp = await studentClient.PostAsJsonAsync(
            "/api/rooms/room-hidden/reports",
            new CreateReportRequest(ReportReason.Scam, null));
        var missingResp = await studentClient.PostAsJsonAsync(
            "/api/rooms/does-not-exist/reports",
            new CreateReportRequest(ReportReason.Scam, null));

        await AssertProblemAsync(hiddenResp, HttpStatusCode.NotFound, ProblemCodes.RoomNotFound);
        await AssertProblemAsync(missingResp, HttpStatusCode.NotFound, ProblemCodes.RoomNotFound);
    }

    [Test]
    public async Task ReportRoom_LandlordOwnListingBlocked_OtherLandlordAllowed()
    {
        SeedUser("landlord-1", "Landlord", "en");
        SeedUser("landlord-2", "Landlord", "en");
        SeedRoom("room-1", "landlord-1", ListingStatus.Available, DateTime.UtcNow.AddDays(-1));

        using var ownerClient = _factory.CreateAuthenticatedClient("landlord-1", "Landlord");
        using var otherLandlordClient = _factory.CreateAuthenticatedClient("landlord-2", "Landlord");

        var selfReport = await ownerClient.PostAsJsonAsync(
            "/api/rooms/room-1/reports",
            new CreateReportRequest(ReportReason.Duplicate, null));
        var otherReport = await otherLandlordClient.PostAsJsonAsync(
            "/api/rooms/room-1/reports",
            new CreateReportRequest(ReportReason.Duplicate, "Copied photos from my listing."));

        await AssertProblemAsync(selfReport, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
        Assert.That(otherReport.StatusCode, Is.EqualTo(HttpStatusCode.Created));
    }

    [Test]
    public async Task ReportRoom_OtherMissingNoteOrNoteOver500_Returns400ValidationFailed()
    {
        SeedUser("landlord-1", "Landlord", "en");
        SeedUser("student-1", "Student", "en");
        SeedRoom("room-1", "landlord-1", ListingStatus.Available, DateTime.UtcNow.AddDays(-1));

        using var studentClient = _factory.CreateAuthenticatedClient("student-1", "Student");

        var otherBlank = await studentClient.PostAsJsonAsync(
            "/api/rooms/room-1/reports",
            new CreateReportRequest(ReportReason.Other, "   "));
        var tooLong = await studentClient.PostAsJsonAsync(
            "/api/rooms/room-1/reports",
            new CreateReportRequest(ReportReason.Scam, new string('x', 501)));
        using var invalidReasonContent = new StringContent(
            """{"reason":"NotARealReason","note":"hello"}""",
            Encoding.UTF8,
            "application/json");
        var invalidReason = await studentClient.PostAsync("/api/rooms/room-1/reports", invalidReasonContent);

        await AssertProblemAsync(otherBlank, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
        await AssertProblemAsync(tooLong, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
        await AssertProblemAsync(invalidReason, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
    }

    [Test]
    public async Task ReportRoom_DuplicateOpenBlocked_CanReportAgainAfterResolution()
    {
        SeedUser("landlord-1", "Landlord", "en");
        SeedUser("student-1", "Student", "vi");
        SeedUser("admin-1", "Admin", "en");
        SeedRoom("room-1", "landlord-1", ListingStatus.Available, DateTime.UtcNow.AddDays(-1));

        using var studentClient = _factory.CreateAuthenticatedClient("student-1", "Student");
        using var adminClient = _factory.CreateAuthenticatedClient("admin-1", "Admin");

        var first = await studentClient.PostAsJsonAsync(
            "/api/rooms/room-1/reports",
            new CreateReportRequest(ReportReason.IncorrectInformation, "Wrong rent"));
        Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        using var firstDoc = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        var firstReportId = firstDoc.RootElement.GetProperty("id").GetString()!;

        var duplicate = await studentClient.PostAsJsonAsync(
            "/api/rooms/room-1/reports",
            new CreateReportRequest(ReportReason.Scam, "Second open report"));
        await AssertProblemAsync(duplicate, HttpStatusCode.Conflict, ProblemCodes.AlreadyReported);

        var resolved = await adminClient.PostAsJsonAsync(
            $"/api/admin/reports/{firstReportId}/resolve",
            new ResolveReportRequest(ReportResolution.Dismissed, "Verified rent.", SuspendListing: false));
        Assert.That(resolved.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var reReport = await studentClient.PostAsJsonAsync(
            "/api/rooms/room-1/reports",
            new CreateReportRequest(ReportReason.IncorrectInformation, "Changed again"));
        Assert.That(reReport.StatusCode, Is.EqualTo(HttpStatusCode.Created));
    }

    [Test]
    public async Task ReportRoom_EleventhReportSameVietnamDay_Returns429RateLimited()
    {
        SeedUser("landlord-1", "Landlord", "en");
        SeedUser("student-1", "Student", "en");
        for (var i = 1; i <= 11; i++)
        {
            SeedRoom($"room-{i}", "landlord-1", ListingStatus.Available, DateTime.UtcNow.AddDays(-1));
        }

        using var studentClient = _factory.CreateAuthenticatedClient("student-1", "Student");
        for (var i = 1; i <= 10; i++)
        {
            var resp = await studentClient.PostAsJsonAsync(
                $"/api/rooms/room-{i}/reports",
                new CreateReportRequest(ReportReason.AlreadyRented, null));
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.Created), $"Report #{i} should succeed.");
        }

        var eleventh = await studentClient.PostAsJsonAsync(
            "/api/rooms/room-11/reports",
            new CreateReportRequest(ReportReason.AlreadyRented, null));
        await AssertProblemAsync(eleventh, HttpStatusCode.TooManyRequests, ProblemCodes.RateLimited);
    }

    // ----------------------------------------------------------------- listReports & HighPriority & OpenReportCount

    [Test]
    public async Task ListReports_ThreeDistinctScamReports_FlagsHighPrioritySortsFirstAndUpdatesModerationOpenCount()
    {
        SeedUser("landlord-1", "Landlord", "en");
        SeedUser("admin-1", "Admin", "en");
        SeedUser("stu-1", "Student", "en", "Student One");
        SeedUser("stu-2", "Student", "en", "Student Two");
        SeedUser("stu-3", "Student", "en", "Student Three");
        SeedUser("stu-4", "Student", "en", "Student Four");

        SeedRoom("room-normal", "landlord-1", ListingStatus.Available, DateTime.UtcNow.AddDays(-5), needsReReview: true);
        SeedRoom("room-scam", "landlord-1", ListingStatus.Available, DateTime.UtcNow.AddDays(-4), needsReReview: true);

        using var c1 = _factory.CreateAuthenticatedClient("stu-1", "Student");
        using var c2 = _factory.CreateAuthenticatedClient("stu-2", "Student");
        using var c3 = _factory.CreateAuthenticatedClient("stu-3", "Student");
        using var c4 = _factory.CreateAuthenticatedClient("stu-4", "Student");
        using var adminClient = _factory.CreateAuthenticatedClient("admin-1", "Admin");

        // Older normal report first.
        var normalResp = await c1.PostAsJsonAsync(
            "/api/rooms/room-normal/reports",
            new CreateReportRequest(ReportReason.IncorrectInformation, "Old normal report"));
        Assert.That(normalResp.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        // 3 distinct users report room-scam for Scam.
        var scam1 = await c2.PostAsJsonAsync("/api/rooms/room-scam/reports", new CreateReportRequest(ReportReason.Scam, "Scam A"));
        var scam2 = await c3.PostAsJsonAsync("/api/rooms/room-scam/reports", new CreateReportRequest(ReportReason.Scam, "Scam B"));
        var scam3 = await c4.PostAsJsonAsync("/api/rooms/room-scam/reports", new CreateReportRequest(ReportReason.Scam, "Scam C"));
        Assert.That(scam1.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That(scam2.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That(scam3.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        using var scam1Doc = JsonDocument.Parse(await scam1.Content.ReadAsStringAsync());
        var scam1Id = scam1Doc.RootElement.GetProperty("id").GetString()!;

        // 1. Admin report queue: 3 scam reports are IsHighPriority=true and appear BEFORE the older normal report.
        var listResp = await adminClient.GetAsync("/api/admin/reports?status=Open&pageNumber=1&pageSize=50");
        var listJson = await listResp.Content.ReadAsStringAsync();
        Assert.That(listResp.StatusCode, Is.EqualTo(HttpStatusCode.OK), listJson);

        using (var doc = JsonDocument.Parse(listJson))
        {
            var items = doc.RootElement.GetProperty("items");
            Assert.Multiple(() =>
            {
                Assert.That(doc.RootElement.GetProperty("totalCount").GetInt32(), Is.EqualTo(4));
                Assert.That(items[0].GetProperty("roomId").GetString(), Is.EqualTo("room-scam"));
                Assert.That(items[0].GetProperty("isHighPriority").GetBoolean(), Is.True);
                Assert.That(items[1].GetProperty("isHighPriority").GetBoolean(), Is.True);
                Assert.That(items[2].GetProperty("isHighPriority").GetBoolean(), Is.True);
                Assert.That(items[3].GetProperty("roomId").GetString(), Is.EqualTo("room-normal"));
                Assert.That(items[3].GetProperty("isHighPriority").GetBoolean(), Is.False);
            });
        }

        // 2. Live OpenReportCount on GET /api/admin/rooms?queue=rereview now reflects real ListingReports rows.
        var modRoomsResp = await adminClient.GetAsync("/api/admin/rooms?queue=rereview&pageNumber=1&pageSize=20");
        var modRoomsJson = await modRoomsResp.Content.ReadAsStringAsync();
        Assert.That(modRoomsResp.StatusCode, Is.EqualTo(HttpStatusCode.OK), modRoomsJson);
        using (var modDoc = JsonDocument.Parse(modRoomsJson))
        {
            var items = modDoc.RootElement.GetProperty("items").EnumerateArray().ToList();
            var scamRoom = items.Single(x => x.GetProperty("id").GetString() == "room-scam");
            var normalRoom = items.Single(x => x.GetProperty("id").GetString() == "room-normal");
            Assert.Multiple(() =>
            {
                Assert.That(scamRoom.GetProperty("openReportCount").GetInt32(), Is.EqualTo(3));
                Assert.That(normalRoom.GetProperty("openReportCount").GetInt32(), Is.EqualTo(1));
            });
        }

        // 3. Resolving 1 of the 3 scam reports drops open scam reporters to 2 -> remaining 2 lose IsHighPriority!
        var dismissOne = await adminClient.PostAsJsonAsync(
            $"/api/admin/reports/{scam1Id}/resolve",
            new ResolveReportRequest(ReportResolution.Dismissed, "Not enough evidence.", SuspendListing: false));
        Assert.That(dismissOne.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var afterResp = await adminClient.GetAsync("/api/admin/reports?status=Open&pageNumber=1&pageSize=50");
        using (var afterDoc = JsonDocument.Parse(await afterResp.Content.ReadAsStringAsync()))
        {
            var items = afterDoc.RootElement.GetProperty("items").EnumerateArray().ToList();
            Assert.Multiple(() =>
            {
                Assert.That(items, Has.Count.EqualTo(3));
                Assert.That(items.All(x => !x.GetProperty("isHighPriority").GetBoolean()), Is.True);
                Assert.That(items[0].GetProperty("roomId").GetString(), Is.EqualTo("room-normal"));
            });
        }
    }

    [Test]
    public async Task ListReports_InvalidQueryParameters_Returns400ValidationFailed()
    {
        using var adminClient = _factory.CreateAuthenticatedClient("admin-1", "Admin");

        var emptyStatus = await adminClient.GetAsync("/api/admin/reports?status=");
        var badStatus = await adminClient.GetAsync("/api/admin/reports?status=Closed");
        var numericStatus = await adminClient.GetAsync("/api/admin/reports?status=1");
        var badPage = await adminClient.GetAsync("/api/admin/reports?pageNumber=0");
        var badSize = await adminClient.GetAsync("/api/admin/reports?pageSize=51");

        await AssertProblemAsync(emptyStatus, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
        await AssertProblemAsync(badStatus, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
        await AssertProblemAsync(numericStatus, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
        await AssertProblemAsync(badPage, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
        await AssertProblemAsync(badSize, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
    }

    // ----------------------------------------------------------------- resolveReport (POST /api/admin/reports/{reportId}/resolve)

    [Test]
    public async Task ResolveReport_ActionTakenWithSuspend_SuspendsRoomAtomicallyAuditsNotifiesAndIsIdempotentOnSecondReport()
    {
        SeedUser("landlord-1", "Landlord", "en", "Landlord En");
        SeedUser("student-1", "Student", "vi", "Sinh Vien 1");
        SeedUser("student-2", "Student", "en", "Student 2");
        SeedUser("admin-1", "Admin", "en", "Admin");
        SeedRoom("room-1", "landlord-1", ListingStatus.Available, DateTime.UtcNow.AddDays(-2));

        using var student1 = _factory.CreateAuthenticatedClient("student-1", "Student");
        using var student2 = _factory.CreateAuthenticatedClient("student-2", "Student");
        using var landlordClient = _factory.CreateAuthenticatedClient("landlord-1", "Landlord");
        using var adminClient = _factory.CreateAuthenticatedClient("admin-1", "Admin");

        var r1Resp = await student1.PostAsJsonAsync(
            "/api/rooms/room-1/reports",
            new CreateReportRequest(ReportReason.Scam, "Fake deposit"));
        var r2Resp = await student2.PostAsJsonAsync(
            "/api/rooms/room-1/reports",
            new CreateReportRequest(ReportReason.Scam, "Same scam"));

        using var r1Doc = JsonDocument.Parse(await r1Resp.Content.ReadAsStringAsync());
        using var r2Doc = JsonDocument.Parse(await r2Resp.Content.ReadAsStringAsync());
        var reportId1 = r1Doc.RootElement.GetProperty("id").GetString()!;
        var reportId2 = r2Doc.RootElement.GetProperty("id").GetString()!;

        // Resolve first report with SuspendListing = true
        var resolve1 = await adminClient.PostAsJsonAsync(
            $"/api/admin/reports/{reportId1}/resolve",
            new ResolveReportRequest(ReportResolution.ActionTaken, "Confirmed scam listing.", SuspendListing: true));
        var resolve1Json = await resolve1.Content.ReadAsStringAsync();
        Assert.That(resolve1.StatusCode, Is.EqualTo(HttpStatusCode.OK), resolve1Json);

        using (var doc = JsonDocument.Parse(resolve1Json))
        {
            Assert.Multiple(() =>
            {
                Assert.That(doc.RootElement.GetProperty("status").GetString(), Is.EqualTo("ActionTaken"));
                Assert.That(doc.RootElement.GetProperty("roomStatus").GetString(), Is.EqualTo("Suspended"));
                Assert.That(doc.RootElement.GetProperty("resolutionNote").GetString(), Is.EqualTo("Confirmed scam listing."));
                Assert.That(doc.RootElement.GetProperty("resolvedAtUtc").ValueKind, Is.EqualTo(JsonValueKind.String));
            });
        }

        // Public GET /api/rooms/room-1 now returns 404 ROOM_NOT_FOUND because room is Suspended (BR-LST-04a).
        var publicRoom = await _factory.Client.GetAsync("/api/rooms/room-1");
        await AssertProblemAsync(publicRoom, HttpStatusCode.NotFound, ProblemCodes.RoomNotFound);

        // Reporter 1 (vi) received Vietnamese ReportResolved notification; Landlord (en) received English ListingSuspended.
        var stu1Notifs = await student1.GetAsync("/api/me/notifications");
        using (var doc = JsonDocument.Parse(await stu1Notifs.Content.ReadAsStringAsync()))
        {
            var items = doc.RootElement.GetProperty("items");
            Assert.Multiple(() =>
            {
                Assert.That(items.GetArrayLength(), Is.EqualTo(1));
                Assert.That(items[0].GetProperty("type").GetString(), Is.EqualTo("ReportResolved"));
                Assert.That(items[0].GetProperty("title").GetString(), Does.Contain("Báo cáo"));
            });
        }

        var landlordNotifs = await landlordClient.GetAsync("/api/me/notifications");
        using (var doc = JsonDocument.Parse(await landlordNotifs.Content.ReadAsStringAsync()))
        {
            var items = doc.RootElement.GetProperty("items");
            Assert.Multiple(() =>
            {
                Assert.That(items.GetArrayLength(), Is.EqualTo(1));
                Assert.That(items[0].GetProperty("type").GetString(), Is.EqualTo("ListingSuspended"));
                Assert.That(items[0].GetProperty("body").GetString(), Does.Contain("Confirmed scam listing."));
            });
        }

        // Audit logs recorded both REPORT_RESOLVED and LISTING_SUSPENDED.
        Assert.Multiple(() =>
        {
            Assert.That(CountAudit("REPORT_RESOLVED", reportId1), Is.EqualTo(1));
            Assert.That(CountAudit("LISTING_SUSPENDED", "room-1"), Is.EqualTo(1));
        });

        // Resolve second report on ALREADY-SUSPENDED room with SuspendListing = true -> idempotent 200 OK, no duplicate suspend!
        var resolve2 = await adminClient.PostAsJsonAsync(
            $"/api/admin/reports/{reportId2}/resolve",
            new ResolveReportRequest(ReportResolution.ActionTaken, "Listing already suspended.", SuspendListing: true));
        Assert.That(resolve2.StatusCode, Is.EqualTo(HttpStatusCode.OK), await resolve2.Content.ReadAsStringAsync());

        Assert.Multiple(() =>
        {
            Assert.That(CountAudit("REPORT_RESOLVED", reportId2), Is.EqualTo(1));
            Assert.That(CountAudit("LISTING_SUSPENDED", "room-1"), Is.EqualTo(1));
        });

        // Landlord still has only 1 ListingSuspended notification (no duplicate spam).
        var landlordNotifsAfter = await landlordClient.GetAsync("/api/me/notifications");
        using (var doc = JsonDocument.Parse(await landlordNotifsAfter.Content.ReadAsStringAsync()))
        {
            Assert.That(doc.RootElement.GetProperty("items").GetArrayLength(), Is.EqualTo(1));
        }

        // Resolving reportId1 again -> 409 INVALID_STATE_TRANSITION.
        var doubleResolve = await adminClient.PostAsJsonAsync(
            $"/api/admin/reports/{reportId1}/resolve",
            new ResolveReportRequest(ReportResolution.Dismissed, "Double attempt", SuspendListing: false));
        await AssertProblemAsync(doubleResolve, HttpStatusCode.Conflict, ProblemCodes.InvalidStateTransition);
    }

    [Test]
    public async Task ResolveReport_ActionTakenWithoutSuspend_NotifiesLandlordToReviewAndKeepsRoomAvailable()
    {
        SeedUser("landlord-1", "Landlord", "vi", "Chu Tro");
        SeedUser("student-1", "Student", "en", "Student");
        SeedUser("admin-1", "Admin", "en", "Admin");
        SeedRoom("room-1", "landlord-1", ListingStatus.Available, DateTime.UtcNow.AddDays(-1));

        using var studentClient = _factory.CreateAuthenticatedClient("student-1", "Student");
        using var landlordClient = _factory.CreateAuthenticatedClient("landlord-1", "Landlord");
        using var adminClient = _factory.CreateAuthenticatedClient("admin-1", "Admin");

        var created = await studentClient.PostAsJsonAsync(
            "/api/rooms/room-1/reports",
            new CreateReportRequest(ReportReason.IncorrectInformation, "Water price is wrong"));
        using var createdDoc = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var reportId = createdDoc.RootElement.GetProperty("id").GetString()!;

        var resolved = await adminClient.PostAsJsonAsync(
            $"/api/admin/reports/{reportId}/resolve",
            new ResolveReportRequest(ReportResolution.ActionTaken, "Please update water price.", SuspendListing: false));
        Assert.That(resolved.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // Room stays publicly visible.
        var publicRoom = await _factory.Client.GetAsync("/api/rooms/room-1");
        Assert.That(publicRoom.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        // Landlord (vi) received Vietnamese ReportResolved notification asking them to review/update.
        var landlordNotifs = await landlordClient.GetAsync("/api/me/notifications");
        using var doc = JsonDocument.Parse(await landlordNotifs.Content.ReadAsStringAsync());
        var items = doc.RootElement.GetProperty("items");
        Assert.Multiple(() =>
        {
            Assert.That(items.GetArrayLength(), Is.EqualTo(1));
            Assert.That(items[0].GetProperty("type").GetString(), Is.EqualTo("ReportResolved"));
            Assert.That(items[0].GetProperty("body").GetString(), Does.Contain("Please update water price."));
        });
    }

    [Test]
    public async Task ResolveReport_ValidationAndNotFoundAndInvalidStateErrors_ReturnExpectedProblemCodes()
    {
        SeedUser("landlord-1", "Landlord", "en");
        SeedUser("student-1", "Student", "en");
        SeedUser("admin-1", "Admin", "en");
        SeedRoom("room-1", "landlord-1", ListingStatus.Available, DateTime.UtcNow.AddDays(-1));
        SeedRoom("room-pending", "landlord-1", ListingStatus.PendingReview, DateTime.UtcNow.AddDays(-1));

        using var studentClient = _factory.CreateAuthenticatedClient("student-1", "Student");
        using var adminClient = _factory.CreateAuthenticatedClient("admin-1", "Admin");

        var created = await studentClient.PostAsJsonAsync(
            "/api/rooms/room-1/reports",
            new CreateReportRequest(ReportReason.Scam, "Check this"));
        using var createdDoc = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var reportId = createdDoc.RootElement.GetProperty("id").GetString()!;

        // 1. Dismissed + SuspendListing=true -> 400 VALIDATION_FAILED
        var badCombo = await adminClient.PostAsJsonAsync(
            $"/api/admin/reports/{reportId}/resolve",
            new ResolveReportRequest(ReportResolution.Dismissed, "Cannot suspend when dismissed.", SuspendListing: true));
        await AssertProblemAsync(badCombo, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);

        // 2. ActionTaken + SuspendListing=true with note < 5 chars -> 400 VALIDATION_FAILED
        var shortNote = await adminClient.PostAsJsonAsync(
            $"/api/admin/reports/{reportId}/resolve",
            new ResolveReportRequest(ReportResolution.ActionTaken, "bad", SuspendListing: true));
        await AssertProblemAsync(shortNote, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);

        // 3. Unknown reportId -> 404 NOT_FOUND
        var missing = await adminClient.PostAsJsonAsync(
            "/api/admin/reports/missing-report/resolve",
            new ResolveReportRequest(ReportResolution.Dismissed, "Does not exist.", SuspendListing: false));
        await AssertProblemAsync(missing, HttpStatusCode.NotFound, ProblemCodes.NotFound);

        // 4. Open report on room that later became PendingReview + SuspendListing=true -> 409 INVALID_STATE_TRANSITION
        SeedOpenReportDirectly("rpt-pending", "room-pending", "student-1");
        var pendingSuspend = await adminClient.PostAsJsonAsync(
            "/api/admin/reports/rpt-pending/resolve",
            new ResolveReportRequest(ReportResolution.ActionTaken, "Trying to suspend pending.", SuspendListing: true));
        await AssertProblemAsync(pendingSuspend, HttpStatusCode.Conflict, ProblemCodes.InvalidStateTransition);
    }

    [Test]
    public async Task UserReportsAndMyReports_Unauthenticated_Returns401()
    {
        var postRes = await _factory.Client.PostAsJsonAsync(
            "/api/users/landlord-1/reports",
            new CreateReportRequest(ReportReason.Harassment, "Rude"));
        var getRes = await _factory.Client.GetAsync("/api/me/reports");

        Assert.Multiple(() =>
        {
            Assert.That(postRes.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(getRes.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        });
    }

    [Test]
    public async Task ReportUser_AdminTarget_SelfReport_AndSharedDailyQuota_EnforcesBrRpt02And06()
    {
        SeedUser("quota-stu", "Student", "en", "Quota Student");
        SeedUser("quota-admin", "Admin", "en", "Admin User");
        using var studentClient = _factory.CreateAuthenticatedClient("quota-stu", "Student");

        // Reporting an Admin -> 400 VALIDATION_FAILED
        var adminTargetRes = await studentClient.PostAsJsonAsync(
            "/api/users/quota-admin/reports",
            new CreateReportRequest(ReportReason.Scam, null));
        await AssertProblemAsync(adminTargetRes, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);

        // Self-report -> 400 VALIDATION_FAILED
        var selfRes = await studentClient.PostAsJsonAsync(
            "/api/users/quota-stu/reports",
            new CreateReportRequest(ReportReason.Spam, null));
        await AssertProblemAsync(selfRes, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);

        // Shared 10/day quota across 5 Listing + 5 User reports; 11th report -> 429 RATE_LIMITED
        SeedUser("quota-ll", "Landlord", "en", "Quota Landlord");
        for (var i = 1; i <= 5; i++)
        {
            var roomId = $"quota-room-{i}";
            SeedRoom(roomId, "quota-ll", ListingStatus.Available, DateTime.UtcNow.AddDays(-1));
            var r = await studentClient.PostAsJsonAsync(
                $"/api/rooms/{roomId}/reports",
                new CreateReportRequest(ReportReason.Duplicate, null));
            Assert.That(r.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        }

        for (var i = 1; i <= 5; i++)
        {
            var uid = $"quota-target-{i}";
            SeedUser(uid, "Landlord", "en", $"Target {i}");
            var r = await studentClient.PostAsJsonAsync(
                $"/api/users/{uid}/reports",
                new CreateReportRequest(ReportReason.Spam, null));
            Assert.That(r.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        }

        SeedUser("quota-target-11", "Student", "en", "Target 11");
        var eleventh = await studentClient.PostAsJsonAsync(
            "/api/users/quota-target-11/reports",
            new CreateReportRequest(ReportReason.Harassment, null));
        await AssertProblemAsync(eleventh, HttpStatusCode.TooManyRequests, ProblemCodes.RateLimited);

        // Invalid query strings on GET /api/me/reports and GET /api/admin/reports -> 400 VALIDATION_FAILED
        var badMyReports = await studentClient.GetAsync("/api/me/reports?targetType=Invalid");
        await AssertProblemAsync(badMyReports, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);

        using var adminClient = _factory.CreateAuthenticatedClient("quota-admin", "Admin");
        var badAdminReports = await adminClient.GetAsync("/api/admin/reports?targetType=");
        await AssertProblemAsync(badAdminReports, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
    }

    [Test]
    public async Task ResolveUserReport_CrossFlagsRejected_AndLockUserWritesUserLockedAudit()
    {
        SeedUser("res-stu", "Student", "vi", "Reporter SV");
        SeedUser("res-ll", "Landlord", "en", "Abusive Landlord");
        SeedUser("res-adm", "Admin", "en", "Moderator");

        using var studentClient = _factory.CreateAuthenticatedClient("res-stu", "Student");
        using var adminClient = _factory.CreateAuthenticatedClient("res-adm", "Admin");

        var createdRes = await studentClient.PostAsJsonAsync(
            "/api/users/res-ll/reports",
            new CreateReportRequest(ReportReason.Harassment, "Threatening messages"));
        Assert.That(createdRes.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var created = await createdRes.Content.ReadFromJsonAsync<ReportCreatedDto>(ApiResponseReader.JsonOptions);

        // SuspendListing=true on User report -> 400 VALIDATION_FAILED
        var badSuspend = await adminClient.PostAsJsonAsync(
            $"/api/admin/reports/{created!.Id}/resolve",
            new ResolveReportRequest(ReportResolution.ActionTaken, "Invalid suspend.", SuspendListing: true, LockUser: false));
        await AssertProblemAsync(badSuspend, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);

        // Dismissed + LockUser=true -> 400 VALIDATION_FAILED
        var badDismissLock = await adminClient.PostAsJsonAsync(
            $"/api/admin/reports/{created.Id}/resolve",
            new ResolveReportRequest(ReportResolution.Dismissed, "Invalid dismiss lock.", SuspendListing: false, LockUser: true));
        await AssertProblemAsync(badDismissLock, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);

        // ActionTaken + LockUser=true -> 200 OK + writes REPORT_RESOLVED & USER_LOCKED audit logs
        var okRes = await adminClient.PostAsJsonAsync(
            $"/api/admin/reports/{created.Id}/resolve",
            new ResolveReportRequest(ReportResolution.ActionTaken, "Confirmed abusive behavior.", SuspendListing: false, LockUser: true));
        Assert.That(okRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var resolved = await okRes.Content.ReadFromJsonAsync<ReportDto>(ApiResponseReader.JsonOptions);

        Assert.Multiple(() =>
        {
            Assert.That(resolved!.Status, Is.EqualTo(ReportStatus.ActionTaken));
            Assert.That(resolved.TargetType, Is.EqualTo(ReportTargetType.User));
            Assert.That(resolved.TargetUserId, Is.EqualTo("res-ll"));
            Assert.That(CountAudit("REPORT_RESOLVED", created.Id), Is.EqualTo(1));
            Assert.That(CountAudit("USER_LOCKED", "res-ll"), Is.EqualTo(1));
        });
    }

    // ----------------------------------------------------------------- helpers

    private void SeedUser(string id, string role, string preferredLanguage, string? fullName = null)
    {
        var now = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        var email = $"{id}@example.com";
        using var lease = _factory.OpenDatabaseConnection();
        using var cmd = lease.Connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Users (
                Id, Email, NormalizedEmail, FullName, PasswordHash, Role, AuthProvider,
                SsoSubjectId, PhoneNumber, StudentCode, IsVerified, FailedLoginCount,
                LockoutEndUtc, CreatedAtUtc, UpdatedAtUtc, SelectedCampusId, PreferredLanguage, Version
            ) VALUES (
                @id, @email, @normalizedEmail, @fullName, 'hash', @role, 'Local',
                NULL, @phone, NULL, 1, 0,
                NULL, @now, @now, 'ICTU', @lang, 1
            );
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@email", email);
        cmd.Parameters.AddWithValue("@normalizedEmail", email.ToLowerInvariant());
        cmd.Parameters.AddWithValue("@fullName", fullName ?? $"User {id}");
        cmd.Parameters.AddWithValue("@role", role);
        cmd.Parameters.AddWithValue("@phone", role == "Landlord" ? "0912345678" : (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@now", now);
        cmd.Parameters.AddWithValue("@lang", preferredLanguage);
        cmd.ExecuteNonQuery();
    }

    private void SeedRoom(
        string id,
        string landlordId,
        ListingStatus status,
        DateTime createdAtUtc,
        bool needsReReview = false)
    {
        var createdAt = createdAtUtc.ToString("O", CultureInfo.InvariantCulture);
        var isLive = status is ListingStatus.Available or ListingStatus.Rented or ListingStatus.Unpublished;
        using var lease = _factory.OpenDatabaseConnection();
        using var cmd = lease.Connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Rooms (
                Id, LandlordId, Title, Description, RoomType, MonthlyRentVnd, DepositVnd, AreaM2,
                MaxOccupants, Furnishing, AvailableFrom, AddressLine, Ward, District, Latitude, Longitude,
                ElectricityPriceVndPerKwh, WaterPriceVnd, WaterPriceUnit, InternetFeeVnd, ParkingFeeVnd,
                OtherFeesNote, Status, StatusReason, NeedsReReview, IsSafetyVerified, VerifiedAtUtc,
                VerifiedByUserId, PublishedAtUtc, LastUpdatedAtUtc, CreatedAtUtc, Version
            ) VALUES (
                @id, @landlordId, @title, 'Clean room near ICTU', 'BoardingRoom', 2000000, 2000000, 22.0,
                2, 'Basic', NULL, '12 Duong Z115', 'Quyet Thang', 'TP. Thai Nguyen', 21.5851, 105.8066,
                NULL, NULL, NULL, NULL, NULL,
                NULL, @status, NULL, @needsReReview, @verified, @verifiedAt,
                @verifiedBy, @publishedAt, @createdAt, @createdAt, 1
            );
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@landlordId", landlordId);
        cmd.Parameters.AddWithValue("@title", $"Room {id}");
        cmd.Parameters.AddWithValue("@status", status.ToString());
        cmd.Parameters.AddWithValue("@needsReReview", needsReReview ? 1 : 0);
        cmd.Parameters.AddWithValue("@verified", isLive ? 1 : 0);
        cmd.Parameters.AddWithValue("@verifiedAt", isLive ? createdAt : (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@verifiedBy", isLive ? "seed-admin" : (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@publishedAt", isLive ? createdAt : (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@createdAt", createdAt);
        cmd.ExecuteNonQuery();
    }

    private void SeedOpenReportDirectly(string id, string roomId, string reporterUserId)
    {
        using var lease = _factory.OpenDatabaseConnection();
        using var cmd = lease.Connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO ListingReports (Id, RoomId, ReporterUserId, Reason, Note, Status, CreatedAtUtc, Version)
            VALUES (@id, @roomId, @reporterId, 'Scam', 'Direct seed', 'Open', @now, 1);
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@roomId", roomId);
        cmd.Parameters.AddWithValue("@reporterId", reporterUserId);
        cmd.Parameters.AddWithValue("@now", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    private int CountAudit(string action, string entityId)
    {
        using var lease = _factory.OpenDatabaseConnection();
        using var cmd = lease.Connection.CreateCommand();
        cmd.CommandText = "SELECT COUNT(1) FROM AuditLogs WHERE Action = @action AND EntityId = @entityId;";
        cmd.Parameters.AddWithValue("@action", action);
        cmd.Parameters.AddWithValue("@entityId", entityId);
        return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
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
