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
        var getDetail = await _factory.Client.GetAsync("/api/admin/reports/rpt-1");
        var resolveReport = await PostResolveAsync(
            _factory.Client,
            "rpt-1",
            new ResolveReportRequest(ReportResolution.Dismissed, null, "Invalid"),
            ifMatch: "\"1\"");

        await AssertProblemAsync(postReport, HttpStatusCode.Unauthorized, ProblemCodes.Unauthorized);
        await AssertProblemAsync(listReports, HttpStatusCode.Unauthorized, ProblemCodes.Unauthorized);
        await AssertProblemAsync(getDetail, HttpStatusCode.Unauthorized, ProblemCodes.Unauthorized);
        await AssertProblemAsync(resolveReport, HttpStatusCode.Unauthorized, ProblemCodes.Unauthorized);
    }

    [Test]
    public async Task AdminReportEndpoints_NonAdminRoles_Return403Forbidden()
    {
        using var studentClient = _factory.CreateAuthenticatedClient("stu-1", "Student");
        using var landlordClient = _factory.CreateAuthenticatedClient("ll-1", "Landlord");

        var stuList = await studentClient.GetAsync("/api/admin/reports");
        var llList = await landlordClient.GetAsync("/api/admin/reports");
        var stuDetail = await studentClient.GetAsync("/api/admin/reports/rpt-1");
        var llDetail = await landlordClient.GetAsync("/api/admin/reports/rpt-1");
        var stuResolve = await PostResolveAsync(
            studentClient,
            "rpt-1",
            new ResolveReportRequest(ReportResolution.Dismissed, null, "Note"),
            ifMatch: "\"1\"");
        var llResolve = await PostResolveAsync(
            landlordClient,
            "rpt-1",
            new ResolveReportRequest(ReportResolution.Dismissed, null, "Note"),
            ifMatch: "\"1\"");

        await AssertProblemAsync(stuList, HttpStatusCode.Forbidden, ProblemCodes.Forbidden);
        await AssertProblemAsync(llList, HttpStatusCode.Forbidden, ProblemCodes.Forbidden);
        await AssertProblemAsync(stuDetail, HttpStatusCode.Forbidden, ProblemCodes.Forbidden);
        await AssertProblemAsync(llDetail, HttpStatusCode.Forbidden, ProblemCodes.Forbidden);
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

        var resolved = await PostResolveAsync(
            adminClient,
            firstReportId,
            new ResolveReportRequest(ReportResolution.Dismissed, null, "Verified rent."),
            ifMatch: "\"1\"");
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
        var dismissOne = await PostResolveAsync(
            adminClient,
            scam1Id,
            new ResolveReportRequest(ReportResolution.Dismissed, null, "Not enough evidence."),
            ifMatch: "\"1\"");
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
        var emptyReason = await adminClient.GetAsync("/api/admin/reports?reason=");
        var badReason = await adminClient.GetAsync("/api/admin/reports?reason=NotAReason");
        var numericReason = await adminClient.GetAsync("/api/admin/reports?reason=1");
        var badPage = await adminClient.GetAsync("/api/admin/reports?pageNumber=0");
        var badSize = await adminClient.GetAsync("/api/admin/reports?pageSize=51");

        await AssertProblemAsync(emptyStatus, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
        await AssertProblemAsync(badStatus, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
        await AssertProblemAsync(numericStatus, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
        await AssertProblemAsync(emptyReason, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
        await AssertProblemAsync(badReason, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
        await AssertProblemAsync(numericReason, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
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

        var resolve1 = await PostResolveAsync(
            adminClient,
            reportId1,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "Confirmed scam listing."),
            ifMatch: "\"1\"");
        var resolve1Json = await resolve1.Content.ReadAsStringAsync();
        Assert.That(resolve1.StatusCode, Is.EqualTo(HttpStatusCode.OK), resolve1Json);
        Assert.That(resolve1.Headers.ETag?.Tag, Is.EqualTo("\"2\""));

        using (var doc = JsonDocument.Parse(resolve1Json))
        {
            Assert.Multiple(() =>
            {
                Assert.That(doc.RootElement.GetProperty("status").GetString(), Is.EqualTo("ActionTaken"));
                Assert.That(doc.RootElement.GetProperty("enforcementAction").GetString(), Is.EqualTo("SuspendListing"));
                Assert.That(doc.RootElement.GetProperty("version").GetInt32(), Is.EqualTo(2));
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

        var resolve2 = await PostResolveAsync(
            adminClient,
            reportId2,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "Listing already suspended."),
            ifMatch: "\"1\"");
        Assert.That(resolve2.StatusCode, Is.EqualTo(HttpStatusCode.OK), await resolve2.Content.ReadAsStringAsync());

        Assert.Multiple(() =>
        {
            Assert.That(CountAudit("REPORT_RESOLVED", reportId2), Is.EqualTo(1));
            Assert.That(CountAudit("LISTING_SUSPENDED", "room-1"), Is.EqualTo(1));
        });

        var landlordNotifsAfter = await landlordClient.GetAsync("/api/me/notifications");
        using (var doc = JsonDocument.Parse(await landlordNotifsAfter.Content.ReadAsStringAsync()))
        {
            Assert.That(doc.RootElement.GetProperty("items").GetArrayLength(), Is.EqualTo(1));
        }

        var staleDoubleResolve = await PostResolveAsync(
            adminClient,
            reportId1,
            new ResolveReportRequest(ReportResolution.Dismissed, null, "Stale double attempt"),
            ifMatch: "\"1\"");
        await AssertProblemAsync(staleDoubleResolve, HttpStatusCode.PreconditionFailed, ProblemCodes.EtagMismatch);

        var matchingVersionDoubleResolve = await PostResolveAsync(
            adminClient,
            reportId1,
            new ResolveReportRequest(ReportResolution.Dismissed, null, "Double attempt"),
            ifMatch: "\"2\"");
        await AssertProblemAsync(matchingVersionDoubleResolve, HttpStatusCode.Conflict, ProblemCodes.InvalidStateTransition);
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

        var resolved = await PostResolveAsync(
            adminClient,
            reportId,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, "Please update water price."),
            ifMatch: "\"1\"");
        Assert.That(resolved.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(CountAudit("USER_WARNED", "landlord-1"), Is.EqualTo(1));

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

        var badCombo = await PostResolveAsync(
            adminClient,
            reportId,
            new ResolveReportRequest(ReportResolution.Dismissed, ReportEnforcementAction.SuspendListing, "Cannot suspend when dismissed."),
            ifMatch: "\"1\"");
        await AssertProblemAsync(badCombo, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);

        var shortNote = await PostResolveAsync(
            adminClient,
            reportId,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "bad"),
            ifMatch: "\"1\"");
        await AssertProblemAsync(shortNote, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);

        var missing = await PostResolveAsync(
            adminClient,
            "missing-report",
            new ResolveReportRequest(ReportResolution.Dismissed, null, "Does not exist."),
            ifMatch: "\"1\"");
        await AssertProblemAsync(missing, HttpStatusCode.NotFound, ProblemCodes.NotFound);

        SeedOpenReportDirectly("rpt-pending", "room-pending", "student-1");
        var pendingSuspend = await PostResolveAsync(
            adminClient,
            "rpt-pending",
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "Trying to suspend pending."),
            ifMatch: "\"1\"");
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

        var badSuspend = await PostResolveAsync(
            adminClient,
            created!.Id,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "Invalid suspend."),
            ifMatch: "\"1\"");
        await AssertProblemAsync(badSuspend, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);

        var badDismissLock = await PostResolveAsync(
            adminClient,
            created.Id,
            new ResolveReportRequest(ReportResolution.Dismissed, ReportEnforcementAction.LockUser, "Invalid dismiss lock."),
            ifMatch: "\"1\"");
        await AssertProblemAsync(badDismissLock, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);

        var okRes = await PostResolveAsync(
            adminClient,
            created.Id,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.LockUser, "Confirmed abusive behavior."),
            ifMatch: "\"1\"");
        Assert.That(okRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(okRes.Headers.ETag?.Tag, Is.EqualTo("\"2\""));
        var resolved = await okRes.Content.ReadFromJsonAsync<ReportDto>(ApiResponseReader.JsonOptions);

        Assert.Multiple(() =>
        {
            Assert.That(resolved!.Status, Is.EqualTo(ReportStatus.ActionTaken));
            Assert.That(resolved.TargetType, Is.EqualTo(ReportTargetType.User));
            Assert.That(resolved.TargetUserId, Is.EqualTo("res-ll"));
            Assert.That(resolved.EnforcementAction, Is.EqualTo(ReportEnforcementAction.LockUser));
            Assert.That(CountAudit("REPORT_RESOLVED", created.Id), Is.EqualTo(1));
            Assert.That(CountAudit("USER_LOCKED", "res-ll"), Is.EqualTo(1));
        });

        using var landlordClient = _factory.CreateAuthenticatedClient("res-ll", "Landlord");
        var lockedUserNotifs = await landlordClient.GetAsync("/api/me/notifications");
        using var lockedDoc = JsonDocument.Parse(await lockedUserNotifs.Content.ReadAsStringAsync());
        var lockedItems = lockedDoc.RootElement.GetProperty("items");
        Assert.Multiple(() =>
        {
            Assert.That(lockedItems.GetArrayLength(), Is.EqualTo(1));
            Assert.That(lockedItems[0].GetProperty("type").GetString(), Is.EqualTo("ReportResolved"));
            Assert.That(lockedItems[0].GetProperty("body").GetString(), Does.Contain("Confirmed abusive behavior."));
        });
    }

    [Test]
    public async Task GetReportDetail_ChatSnippetAccountViolationsAndReasonFilters_MeetUs20Ac1AndAc2()
    {
        SeedUser("u20-ll", "Landlord", "en", "Landlord Twenty");
        SeedUser("u20-stu1", "Student", "en", "Student One");
        SeedUser("u20-stu2", "Student", "en", "Student Two");
        SeedUser("u20-adm", "Admin", "en", "Admin Twenty");
        SeedRoom("u20-room-1", "u20-ll", ListingStatus.Available, DateTime.UtcNow.AddDays(-5));
        SeedRoom("u20-room-2", "u20-ll", ListingStatus.Available, DateTime.UtcNow.AddDays(-4));
        SeedConversation("u20-conv-1", "u20-room-1", "u20-stu1", "u20-ll");
        SeedConversation("u20-conv-other", "u20-room-1", "u20-stu2", "u20-ll");
        for (var i = 1; i <= 12; i++)
        {
            SeedMessage($"u20-m-{i:D2}", "u20-conv-1", i % 2 == 1 ? "u20-stu1" : "u20-ll", $"Chat msg {i}", DateTime.UtcNow.AddMinutes(-30 + i));
        }

        using var stu1 = _factory.CreateAuthenticatedClient("u20-stu1", "Student");
        using var stu2 = _factory.CreateAuthenticatedClient("u20-stu2", "Student");
        using var admin = _factory.CreateAuthenticatedClient("u20-adm", "Admin");

        var badRoomConv = await stu1.PostAsJsonAsync(
            "/api/rooms/u20-room-1/reports",
            new CreateReportRequest(ReportReason.Scam, "Bad conv on room", "u20-conv-1"));
        await AssertProblemAsync(badRoomConv, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);

        var idorConv = await stu1.PostAsJsonAsync(
            "/api/users/u20-ll/reports",
            new CreateReportRequest(ReportReason.Harassment, "Not my conv", "u20-conv-other"));
        await AssertProblemAsync(idorConv, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);

        var priorRoomRptRes = await stu2.PostAsJsonAsync(
            "/api/rooms/u20-room-2/reports",
            new CreateReportRequest(ReportReason.Duplicate, "Duplicate listing"));
        var priorRoomRpt = await priorRoomRptRes.Content.ReadFromJsonAsync<ReportCreatedDto>(ApiResponseReader.JsonOptions);
        var resolvedPrior = await PostResolveAsync(
            admin,
            priorRoomRpt!.Id,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, "Warned landlord for duplicate."),
            ifMatch: "\"1\"");
        Assert.That(resolvedPrior.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var chatUserRptRes = await stu1.PostAsJsonAsync(
            "/api/users/u20-ll/reports",
            new CreateReportRequest(ReportReason.Harassment, "Abusive in chat", "u20-conv-1"));
        Assert.That(chatUserRptRes.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var chatUserRpt = await chatUserRptRes.Content.ReadFromJsonAsync<ReportCreatedDto>(ApiResponseReader.JsonOptions);

        SeedMessage("u20-m-after", "u20-conv-1", "u20-ll", "Message after report", DateTime.UtcNow.AddMinutes(5));

        var filteredHarass = await admin.GetAsync("/api/admin/reports?status=Open&targetType=User&reason=Harassment");
        var filteredJson = await filteredHarass.Content.ReadAsStringAsync();
        Assert.That(filteredHarass.StatusCode, Is.EqualTo(HttpStatusCode.OK), filteredJson);
        using (var doc = JsonDocument.Parse(filteredJson))
        {
            Assert.That(doc.RootElement.GetProperty("totalCount").GetInt32(), Is.EqualTo(1));
            Assert.That(doc.RootElement.GetProperty("items")[0].GetProperty("id").GetString(), Is.EqualTo(chatUserRpt!.Id));
        }

        var mismatched = await admin.GetAsync("/api/admin/reports?status=Open&targetType=Listing&reason=Harassment");
        Assert.That(mismatched.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using (var doc = JsonDocument.Parse(await mismatched.Content.ReadAsStringAsync()))
        {
            Assert.That(doc.RootElement.GetProperty("totalCount").GetInt32(), Is.Zero);
        }

        var missingDetail = await admin.GetAsync("/api/admin/reports/not-found-id");
        await AssertProblemAsync(missingDetail, HttpStatusCode.NotFound, ProblemCodes.NotFound);

        var detailRes = await admin.GetAsync($"/api/admin/reports/{chatUserRpt!.Id}");
        var detailJson = await detailRes.Content.ReadAsStringAsync();
        Assert.That(detailRes.StatusCode, Is.EqualTo(HttpStatusCode.OK), detailJson);
        Assert.That(detailRes.Headers.ETag?.Tag, Is.EqualTo("\"1\""));

        var detail = JsonSerializer.Deserialize<ReportDetailDto>(detailJson, ApiResponseReader.JsonOptions);
        Assert.That(detail, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(detail!.TargetType, Is.EqualTo(ReportTargetType.User));
            Assert.That(detail.ViolationHistoryCount, Is.EqualTo(1));
            Assert.That(detail.OpenReportsCount, Is.EqualTo(1));
            Assert.That(detail.TargetUser, Is.Not.Null);
            Assert.That(detail.TargetUser!.UserId, Is.EqualTo("u20-ll"));
            Assert.That(detail.Listing, Is.Null);
            Assert.That(detail.ChatSnippet, Is.Not.Null);
            Assert.That(detail.ChatSnippet!.ConversationId, Is.EqualTo("u20-conv-1"));
            Assert.That(detail.ChatSnippet.Messages, Has.Count.EqualTo(10));
            Assert.That(detail.ChatSnippet.Messages[0].Id, Is.EqualTo("u20-m-03"));
            Assert.That(detail.ChatSnippet.Messages[^1].Id, Is.EqualTo("u20-m-12"));
        });
    }

    [Test]
    public async Task ResolveReport_MissingIfMatch428_OptionalDismissNote_AndConcurrentRace()
    {
        using var fileFactory = new TestApiFactory(new TestApiHostOptions
        {
            UseFileDatabase = true,
            SeedDemoRooms = false,
            SeedExtendedDemoData = false,
            SeedDemoPhotos = false,
            UseMockPush = true,
            DisableMediaBackgroundJobs = true
        });

        SeedUser("race-ll", "Landlord", "en", "Race Landlord", fileFactory);
        SeedUser("race-stu1", "Student", "en", "Race Student 1", fileFactory);
        SeedUser("race-stu2", "Student", "en", "Race Student 2", fileFactory);
        SeedUser("race-adm", "Admin", "en", "Race Admin", fileFactory);
        SeedRoom("race-room", "race-ll", ListingStatus.Available, DateTime.UtcNow.AddDays(-2), factory: fileFactory);

        using var stu1 = fileFactory.CreateAuthenticatedClient("race-stu1", "Student");
        using var stu2 = fileFactory.CreateAuthenticatedClient("race-stu2", "Student");
        using var admin1 = fileFactory.CreateAuthenticatedClient("race-adm", "Admin");
        using var admin2 = fileFactory.CreateAuthenticatedClient("race-adm", "Admin");

        var r1 = await (await stu1.PostAsJsonAsync(
            "/api/rooms/race-room/reports",
            new CreateReportRequest(ReportReason.Duplicate, null)))
            .Content.ReadFromJsonAsync<ReportCreatedDto>(ApiResponseReader.JsonOptions);
        var r2 = await (await stu2.PostAsJsonAsync(
            "/api/rooms/race-room/reports",
            new CreateReportRequest(ReportReason.Scam, "Suspicious")))
            .Content.ReadFromJsonAsync<ReportCreatedDto>(ApiResponseReader.JsonOptions);

        var noIfMatch = await PostResolveAsync(
            admin1,
            r1!.Id,
            new ResolveReportRequest(ReportResolution.Dismissed, null, null),
            ifMatch: null);
        await AssertProblemAsync(noIfMatch, HttpStatusCode.PreconditionRequired, ProblemCodes.IfMatchRequired);

        var weakIfMatch = await PostResolveAsync(
            admin1,
            r1.Id,
            new ResolveReportRequest(ReportResolution.Dismissed, null, null),
            ifMatch: "W/\"1\"");
        await AssertProblemAsync(weakIfMatch, HttpStatusCode.PreconditionFailed, ProblemCodes.EtagMismatch);

        var dismissNullNote = await PostResolveAsync(
            admin1,
            r1.Id,
            new ResolveReportRequest(ReportResolution.Dismissed, null, null),
            ifMatch: "\"1\"");
        Assert.That(dismissNullNote.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var dismissedDto = await dismissNullNote.Content.ReadFromJsonAsync<ReportDto>(ApiResponseReader.JsonOptions);
        Assert.Multiple(() =>
        {
            Assert.That(dismissedDto!.Status, Is.EqualTo(ReportStatus.Dismissed));
            Assert.That(dismissedDto.ResolutionNote, Is.Null);
            Assert.That(dismissedDto.EnforcementAction, Is.Null);
            Assert.That(dismissedDto.Version, Is.EqualTo(2));
        });

        var t1 = PostResolveAsync(
            admin1,
            r2!.Id,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, "Warning from admin 1"),
            ifMatch: "\"1\"");
        var t2 = PostResolveAsync(
            admin2,
            r2.Id,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, "Warning from admin 2"),
            ifMatch: "\"1\"");

        var responses = await Task.WhenAll(t1, t2);
        try
        {
            var statuses = responses.Select(r => r.StatusCode).ToArray();
            Assert.Multiple(() =>
            {
                Assert.That(statuses.Count(s => s == HttpStatusCode.OK), Is.EqualTo(1));
                Assert.That(statuses.Count(s => s is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict), Is.EqualTo(1));
                Assert.That(CountAudit("REPORT_RESOLVED", r2.Id, fileFactory), Is.EqualTo(1));
            });
        }
        finally
        {
            foreach (var r in responses)
            {
                r.Dispose();
            }
        }
    }

    // ----------------------------------------------------------------- helpers

    private void SeedUser(string id, string role, string preferredLanguage, string? fullName = null, TestApiFactory? factory = null)
    {
        var now = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        var email = $"{id}@example.com";
        using var lease = (factory ?? _factory).OpenDatabaseConnection();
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
        bool needsReReview = false,
        TestApiFactory? factory = null)
    {
        var createdAt = createdAtUtc.ToString("O", CultureInfo.InvariantCulture);
        var isLive = status is ListingStatus.Available or ListingStatus.Rented or ListingStatus.Unpublished;
        using var lease = (factory ?? _factory).OpenDatabaseConnection();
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

    private static Task<HttpResponseMessage> PostResolveAsync(
        HttpClient client,
        string reportId,
        ResolveReportRequest request,
        string? ifMatch)
    {
        var httpRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/admin/reports/{reportId}/resolve")
        {
            Content = JsonContent.Create(request, options: ApiResponseReader.JsonOptions)
        };
        if (ifMatch is not null)
        {
            httpRequest.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return client.SendAsync(httpRequest);
    }

    private void SeedConversation(string id, string roomId, string studentId, string landlordId)
    {
        using var lease = _factory.OpenDatabaseConnection();
        using var cmd = lease.Connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Conversations (Id, RoomId, StudentId, LandlordId, CreatedAtUtc)
            VALUES (@id, @roomId, @studentId, @landlordId, @now);
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@roomId", roomId);
        cmd.Parameters.AddWithValue("@studentId", studentId);
        cmd.Parameters.AddWithValue("@landlordId", landlordId);
        cmd.Parameters.AddWithValue("@now", DateTime.UtcNow.AddHours(-1).ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    private void SeedMessage(string id, string conversationId, string senderId, string body, DateTime sentAtUtc)
    {
        using var lease = _factory.OpenDatabaseConnection();
        using var cmd = lease.Connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Messages (Id, ConversationId, SenderId, ClientMessageId, Body, SentAtUtc)
            VALUES (@id, @conversationId, @senderId, @clientId, @body, @sentAt);
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@conversationId", conversationId);
        cmd.Parameters.AddWithValue("@senderId", senderId);
        cmd.Parameters.AddWithValue("@clientId", $"client-{id}");
        cmd.Parameters.AddWithValue("@body", body);
        cmd.Parameters.AddWithValue("@sentAt", sentAtUtc.ToString("O", CultureInfo.InvariantCulture));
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

    private int CountAudit(string action, string entityId, TestApiFactory? factory = null)
    {
        using var lease = (factory ?? _factory).OpenDatabaseConnection();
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
