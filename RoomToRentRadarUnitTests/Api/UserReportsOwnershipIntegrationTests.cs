using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Requests.Notifications;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadarUnitTests.TestInfrastructure;

namespace RoomToRentRadarUnitTests.Api;

/// <summary>
/// T18.4 / US18 — Deep API integration tests for user reporting, My Reports ownership (anti-IDOR),
/// cross-user quota &amp; Vietnam (UTC+7) midnight rollover, concurrency races, and AC4 localized
/// in-app + push notifications &amp; refresh-token revocation (UC-19, UC-26, UC-42, BR-RPT-01..08, BR-ADM-02, BR-I18N-04).
/// </summary>
[TestFixture]
public class UserReportsOwnershipIntegrationTests
{
    private TestApiFactory _factory = null!;
    private MutableTestClock _clock = null!;
    private CapturingPushNotificationPort _pushCapture = null!;

    [SetUp]
    public void SetUp()
    {
        _clock = new MutableTestClock();
        _pushCapture = new CapturingPushNotificationPort();
        _factory = CreateFactory(useFileDatabase: false, _clock, _pushCapture);
    }

    [TearDown]
    public void TearDown()
    {
        _factory.Dispose();
    }

    // ----------------------------------------------------------------- API-OWN-01..04: My Reports Ownership & Anti-IDOR

    [Test]
    public async Task ListMyReports_TargetUserDoesNotSeeReportsFiledAgainstThemOrTheirRooms()
    {
        // BR-RPT-07 / GUARDRAILS §1.5.6: a reported landlord must NOT see reports filed against them or their listings.
        SeedUser(_factory, "landlord-1", "Landlord", "en", "Chủ Trọ A");
        SeedUser(_factory, "student-1", "Student", "vi", "Sinh Viên 1");
        SeedUser(_factory, "student-2", "Student", "en", "Sinh Viên 2");
        SeedRoom(_factory, "room-1", "landlord-1", "Phòng trọ Quyết Thắng", ListingStatus.Available);

        using var student1Client = _factory.CreateAuthenticatedClient("student-1", "Student");
        using var landlordClient = _factory.CreateAuthenticatedClient("landlord-1", "Landlord");

        var roomReport = await student1Client.PostAsJsonAsync(
            "/api/rooms/room-1/reports",
            new CreateReportRequest(ReportReason.Scam, "Deposit scam"));
        var userReport = await student1Client.PostAsJsonAsync(
            "/api/users/landlord-1/reports",
            new CreateReportRequest(ReportReason.Harassment, "Rude messages"));
        Assert.That(roomReport.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That(userReport.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        // Landlord sees 0 submitted reports initially (none of the reports against them leak).
        var landlordInitial = await GetMyReportsAsync(landlordClient, "/api/me/reports");
        Assert.Multiple(() =>
        {
            Assert.That(landlordInitial.TotalCount, Is.EqualTo(0));
            Assert.That(landlordInitial.Items, Is.Empty);
        });

        // Once landlord submits a report against student-2, landlord sees ONLY that report.
        var landlordOwnReport = await landlordClient.PostAsJsonAsync(
            "/api/users/student-2/reports",
            new CreateReportRequest(ReportReason.Spam, "Spam chat messages"));
        Assert.That(landlordOwnReport.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var created = await ReadJsonAsync<ReportCreatedDto>(landlordOwnReport);

        var landlordAfter = await GetMyReportsAsync(landlordClient, "/api/me/reports");
        Assert.Multiple(() =>
        {
            Assert.That(landlordAfter.TotalCount, Is.EqualTo(1));
            Assert.That(landlordAfter.Items[0].Id, Is.EqualTo(created.Id));
            Assert.That(landlordAfter.Items[0].TargetType, Is.EqualTo(ReportTargetType.User));
            Assert.That(landlordAfter.Items[0].TargetId, Is.EqualTo("student-2"));
            Assert.That(landlordAfter.Items[0].TargetSummary, Is.EqualTo("Sinh Viên 2"));
        });
    }

    [Test]
    public async Task ListMyReports_AdminSeesOnlyOwnSubmittedReports_NotGlobalModerationQueue()
    {
        // BR-RPT-07: GET /api/me/reports is always caller-scoped even for Admin (distinct from /api/admin/reports).
        SeedUser(_factory, "landlord-1", "Landlord", "en", "Landlord One");
        SeedUser(_factory, "student-1", "Student", "en", "Student One");
        SeedUser(_factory, "student-2", "Student", "en", "Student Two");
        SeedUser(_factory, "admin-1", "Admin", "en", "Moderator One");
        SeedRoom(_factory, "room-1", "landlord-1", "Room Near ICTU", ListingStatus.Available);

        using var stu1 = _factory.CreateAuthenticatedClient("student-1", "Student");
        using var stu2 = _factory.CreateAuthenticatedClient("student-2", "Student");
        using var admin = _factory.CreateAuthenticatedClient("admin-1", "Admin");

        Assert.That((await stu1.PostAsJsonAsync("/api/rooms/room-1/reports", new CreateReportRequest(ReportReason.Scam, null))).StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That((await stu1.PostAsJsonAsync("/api/users/landlord-1/reports", new CreateReportRequest(ReportReason.Harassment, null))).StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That((await stu2.PostAsJsonAsync("/api/users/landlord-1/reports", new CreateReportRequest(ReportReason.Spam, null))).StatusCode, Is.EqualTo(HttpStatusCode.Created));

        var adminOwnResp = await admin.PostAsJsonAsync("/api/users/student-2/reports", new CreateReportRequest(ReportReason.FakeProfile, "Fake profile"));
        Assert.That(adminOwnResp.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var adminOwn = await ReadJsonAsync<ReportCreatedDto>(adminOwnResp);

        var adminMyReports = await GetMyReportsAsync(admin, "/api/me/reports");
        var adminQueueResp = await admin.GetAsync("/api/admin/reports?status=Open&pageNumber=1&pageSize=20");
        Assert.That(adminQueueResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var adminQueue = await ReadJsonAsync<PagedResult<ReportDto>>(adminQueueResp);

        Assert.Multiple(() =>
        {
            Assert.That(adminMyReports.TotalCount, Is.EqualTo(1));
            Assert.That(adminMyReports.Items[0].Id, Is.EqualTo(adminOwn.Id));
            Assert.That(adminMyReports.Items[0].TargetId, Is.EqualTo("student-2"));
            Assert.That(adminQueue.TotalCount, Is.EqualTo(4));
        });
    }

    [Test]
    public async Task ReportEndpoints_IgnoreSpoofedQueryParamsAndMassAssignmentBodyFields()
    {
        // GUARDRAILS §1.5.1 & §1.5.6: caller identity comes strictly from JWT `sub`, and request DTO whitelists only reason + note.
        SeedUser(_factory, "landlord-1", "Landlord", "en", "Landlord A");
        SeedUser(_factory, "student-1", "Student", "en", "Student Victim");
        SeedUser(_factory, "student-2", "Student", "en", "Student Attacker");

        using var stu1 = _factory.CreateAuthenticatedClient("student-1", "Student");
        using var stu2 = _factory.CreateAuthenticatedClient("student-2", "Student");

        Assert.That((await stu1.PostAsJsonAsync("/api/users/landlord-1/reports", new CreateReportRequest(ReportReason.Scam, "From stu1"))).StatusCode, Is.EqualTo(HttpStatusCode.Created));

        // Attempt to spoof reporterUserId / userId via query string on GET /api/me/reports -> must return 0 for stu2.
        var spoofedGet = await GetMyReportsAsync(stu2, "/api/me/reports?reporterUserId=student-1&userId=student-1");
        Assert.Multiple(() =>
        {
            Assert.That(spoofedGet.TotalCount, Is.EqualTo(0));
            Assert.That(spoofedGet.Items, Is.Empty);
        });

        // Attempt mass assignment on POST /api/users/landlord-1/reports.
        using var massAssignmentBody = new StringContent(
            """
            {
              "reason": "Harassment",
              "note": "Legitimate note",
              "reporterUserId": "student-1",
              "status": "ActionTaken",
              "targetType": "Listing",
              "resolutionNote": "Injected admin note",
              "isHighPriority": true
            }
            """,
            Encoding.UTF8,
            "application/json");
        var postResp = await stu2.PostAsync("/api/users/landlord-1/reports", massAssignmentBody);
        Assert.That(postResp.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var created = await ReadJsonAsync<ReportCreatedDto>(postResp);

        var stu1Reports = await GetMyReportsAsync(stu1, "/api/me/reports");
        var stu2Reports = await GetMyReportsAsync(stu2, "/api/me/reports");

        Assert.Multiple(() =>
        {
            Assert.That(created.Status, Is.EqualTo(ReportStatus.Open));
            Assert.That(stu1Reports.TotalCount, Is.EqualTo(1));
            Assert.That(stu1Reports.Items[0].Id, Is.Not.EqualTo(created.Id));

            Assert.That(stu2Reports.TotalCount, Is.EqualTo(1));
            Assert.That(stu2Reports.Items[0].Id, Is.EqualTo(created.Id));
            Assert.That(stu2Reports.Items[0].TargetType, Is.EqualTo(ReportTargetType.User));
            Assert.That(stu2Reports.Items[0].Status, Is.EqualTo(ReportStatus.Open));
            Assert.That(stu2Reports.Items[0].ResolutionNote, Is.Null);
        });
    }

    [Test]
    public async Task ListMyReports_MultiUserPaginationAndCombinedFilters_StrictOwnershipAndDeterministicOrder()
    {
        // US18 AC3 / UC-26 / BR-RPT-07: multi-page traversal with identical timestamps and combined filters across 3 users.
        SeedUser(_factory, "landlord-1", "Landlord", "en", "Landlord One");
        SeedUser(_factory, "landlord-2", "Landlord", "en", "Landlord Two");
        SeedUser(_factory, "stu-1", "Student", "en", "Student One");
        SeedUser(_factory, "stu-2", "Student", "en", "Student Two");
        SeedUser(_factory, "stu-3", "Student", "en", "Student Three");
        SeedUser(_factory, "admin-1", "Admin", "en", "Admin");

        for (var i = 1; i <= 3; i++)
        {
            SeedRoom(_factory, $"room-{i}", "landlord-1", $"Phòng trọ #{i}", ListingStatus.Available);
        }

        using var stu1 = _factory.CreateAuthenticatedClient("stu-1", "Student");
        using var stu2 = _factory.CreateAuthenticatedClient("stu-2", "Student");
        using var stu3 = _factory.CreateAuthenticatedClient("stu-3", "Student");
        using var admin = _factory.CreateAuthenticatedClient("admin-1", "Admin");

        var t0 = new DateTime(2026, 12, 8, 5, 0, 0, DateTimeKind.Utc);
        var tShared = t0.AddMinutes(10); // Identical timestamp for tie-break by Id DESC
        var tLatest = t0.AddMinutes(20);

        _clock.FixedUtcNow = t0;
        var r1 = await CreateRoomReportAsync(stu1, "room-1", ReportReason.Scam, "Room 1 scam");
        var other1 = await CreateUserReportAsync(stu2, "landlord-1", ReportReason.Spam, "From stu2");

        _clock.FixedUtcNow = tShared;
        var r2 = await CreateUserReportAsync(stu1, "landlord-1", ReportReason.Harassment, "Landlord 1 harassment");
        var r3 = await CreateRoomReportAsync(stu1, "room-2", ReportReason.Duplicate, "Room 2 duplicate");
        var r4 = await CreateUserReportAsync(stu1, "landlord-2", ReportReason.FakeProfile, "Landlord 2 fake");
        var other2 = await CreateUserReportAsync(stu3, "stu-1", ReportReason.Harassment, "Targets stu-1 directly");

        _clock.FixedUtcNow = tLatest;
        var r5 = await CreateRoomReportAsync(stu1, "room-3", ReportReason.AlreadyRented, "Room 3 rented");

        // Resolve r2 (User -> ActionTaken) and r3 (Listing -> Dismissed).
        _clock.FixedUtcNow = tLatest.AddMinutes(5);
        await ResolveReportOkAsync(admin, r2.Id, ReportResolution.ActionTaken, "Issued warning to landlord.");
        await ResolveReportOkAsync(admin, r3.Id, ReportResolution.Dismissed, "Listing verified not duplicate.");

        // Traverse stu-1's pages (pageSize=2) -> must see all 5 of stu-1's reports, zero duplicates, zero other users' reports.
        var page1 = await GetMyReportsAsync(stu1, "/api/me/reports?pageNumber=1&pageSize=2");
        var page2 = await GetMyReportsAsync(stu1, "/api/me/reports?pageNumber=2&pageSize=2");
        var page3 = await GetMyReportsAsync(stu1, "/api/me/reports?pageNumber=3&pageSize=2");

        var allCombined = page1.Items.Concat(page2.Items).Concat(page3.Items).ToList();
        var expectedOrder = new[]
        {
            (r5.Id, tLatest),
            (r2.Id, tShared),
            (r3.Id, tShared),
            (r4.Id, tShared),
            (r1.Id, t0)
        }
        .OrderByDescending(x => x.Item2)
        .ThenByDescending(x => x.Id, StringComparer.Ordinal)
        .Select(x => x.Id)
        .ToArray();

        // Combined status + targetType filters.
        var actionTakenUsers = await GetMyReportsAsync(stu1, "/api/me/reports?status=ActionTaken&targetType=User");
        var openOnly = await GetMyReportsAsync(stu1, "/api/me/reports?status=Open");

        Assert.Multiple(() =>
        {
            Assert.That(page1.TotalCount, Is.EqualTo(5));
            Assert.That(page1.Items, Has.Count.EqualTo(2));
            Assert.That(page2.Items, Has.Count.EqualTo(2));
            Assert.That(page3.Items, Has.Count.EqualTo(1));
            Assert.That(allCombined.Select(x => x.Id).ToArray(), Is.EqualTo(expectedOrder));
            Assert.That(allCombined.Select(x => x.Id), Does.Not.Contain(other1.Id));
            Assert.That(allCombined.Select(x => x.Id), Does.Not.Contain(other2.Id));

            Assert.That(actionTakenUsers.TotalCount, Is.EqualTo(1));
            Assert.That(actionTakenUsers.Items[0].Id, Is.EqualTo(r2.Id));
            Assert.That(actionTakenUsers.Items[0].ResolutionNote, Is.EqualTo("Issued warning to landlord."));
            Assert.That(actionTakenUsers.Items[0].ResolvedAtUtc, Is.Not.Null);

            Assert.That(openOnly.TotalCount, Is.EqualTo(3));
            Assert.That(openOnly.Items.All(i => i.Status == ReportStatus.Open && i.ResolutionNote is null && i.ResolvedAtUtc is null), Is.True);
        });
    }

    // ----------------------------------------------------------------- API-ROLE-01 & API-VAL-01: Roles & Validation

    [Test]
    public async Task ReportUser_RoleMatrix_AllowsStudentLandlordAdminReportersAndBlocksSelfOrAdminTargets()
    {
        // UC-19 / BR-RPT-06: Student, Landlord, and Admin can report Student/Landlord; nobody can report self or Admin.
        SeedUser(_factory, "stu-a", "Student", "en", "Student Alpha");
        SeedUser(_factory, "stu-b", "Student", "en", "Student Beta");
        SeedUser(_factory, "ll-a", "Landlord", "en", "Landlord Alpha");
        SeedUser(_factory, "adm-a", "Admin", "en", "Admin Alpha");
        SeedUser(_factory, "adm-b", "Admin", "en", "Admin Beta");

        using var stuA = _factory.CreateAuthenticatedClient("stu-a", "Student");
        using var llA = _factory.CreateAuthenticatedClient("ll-a", "Landlord");
        using var admA = _factory.CreateAuthenticatedClient("adm-a", "Admin");

        // Allowed combinations.
        var llReportsStu = await llA.PostAsJsonAsync("/api/users/stu-b/reports", new CreateReportRequest(ReportReason.Harassment, "Abusive chat"));
        var stuReportsStu = await stuA.PostAsJsonAsync("/api/users/stu-b/reports", new CreateReportRequest(ReportReason.Spam, null));
        var admReportsLl = await admA.PostAsJsonAsync("/api/users/ll-a/reports", new CreateReportRequest(ReportReason.FakeProfile, "Flagged during audit"));

        // Blocked combinations (self-report or Admin target).
        var admReportsOtherAdm = await admA.PostAsJsonAsync("/api/users/adm-b/reports", new CreateReportRequest(ReportReason.Scam, null));
        var admSelfReport = await admA.PostAsJsonAsync("/api/users/adm-a/reports", new CreateReportRequest(ReportReason.Scam, null));
        var llSelfReport = await llA.PostAsJsonAsync("/api/users/ll-a/reports", new CreateReportRequest(ReportReason.Spam, null));
        var llReportsAdm = await llA.PostAsJsonAsync("/api/users/adm-a/reports", new CreateReportRequest(ReportReason.Harassment, null));

        Assert.Multiple(() =>
        {
            Assert.That(llReportsStu.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            Assert.That(stuReportsStu.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            Assert.That(admReportsLl.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        });

        await AssertProblemAsync(admReportsOtherAdm, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
        await AssertProblemAsync(admSelfReport, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
        await AssertProblemAsync(llSelfReport, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
        await AssertProblemAsync(llReportsAdm, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);

        var llHistory = await GetMyReportsAsync(llA, "/api/me/reports");
        Assert.That(llHistory.Items.Single().TargetSummary, Is.EqualTo("Student Beta"));
    }

    [Test]
    public async Task ReportEndpoints_CrossTargetReasonsAdversarialInputsAndInvalidMyReportsQueries_ReturnExpectedProblems()
    {
        // BR-RPT-01 / UC-19 E1–E2 / UC-26 E1 / GUARDRAILS §1.5.5
        SeedUser(_factory, "landlord-1", "Landlord", "en", "Landlord");
        SeedUser(_factory, "student-1", "Student", "en", "Student");
        SeedRoom(_factory, "room-1", "landlord-1", "Phòng trọ sinh viên số 1", ListingStatus.Available);

        using var student = _factory.CreateAuthenticatedClient("student-1", "Student");

        // User-only reasons rejected on Listing report endpoint.
        foreach (var userOnlyReason in new[] { ReportReason.Harassment, ReportReason.Spam, ReportReason.FakeProfile })
        {
            var resp = await student.PostAsJsonAsync("/api/rooms/room-1/reports", new CreateReportRequest(userOnlyReason, "Invalid for listing"));
            await AssertProblemAsync(resp, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
        }

        // Listing-only reasons rejected on User report endpoint.
        foreach (var listingOnlyReason in new[] { ReportReason.IncorrectInformation, ReportReason.AlreadyRented, ReportReason.Duplicate })
        {
            var resp = await student.PostAsJsonAsync("/api/users/landlord-1/reports", new CreateReportRequest(listingOnlyReason, "Invalid for user"));
            await AssertProblemAsync(resp, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
        }

        // Other without note, note 501 chars -> 400; SQLi-like targetUserId -> 404 (never 500).
        await AssertProblemAsync(
            await student.PostAsJsonAsync("/api/users/landlord-1/reports", new CreateReportRequest(ReportReason.Other, "   ")),
            HttpStatusCode.BadRequest,
            ProblemCodes.ValidationFailed);
        await AssertProblemAsync(
            await student.PostAsJsonAsync("/api/users/landlord-1/reports", new CreateReportRequest(ReportReason.Harassment, new string('z', 501))),
            HttpStatusCode.BadRequest,
            ProblemCodes.ValidationFailed);
        await AssertProblemAsync(
            await student.PostAsJsonAsync($"/api/users/{Uri.EscapeDataString("' OR 1=1--")}/reports", new CreateReportRequest(ReportReason.Scam, null)),
            HttpStatusCode.NotFound,
            ProblemCodes.NotFound);

        // Exact 500 chars note on Other succeeds -> 201.
        var boundaryOk = await student.PostAsJsonAsync(
            "/api/users/landlord-1/reports",
            new CreateReportRequest(ReportReason.Other, new string('a', 500)));
        Assert.That(boundaryOk.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        // Invalid query parameters on GET /api/me/reports -> 400 VALIDATION_FAILED.
        foreach (var badQuery in new[]
                 {
                     "/api/me/reports?status=",
                     "/api/me/reports?status=1",
                     "/api/me/reports?status=Closed",
                     "/api/me/reports?targetType=",
                     "/api/me/reports?targetType=Room",
                     "/api/me/reports?pageNumber=0",
                     "/api/me/reports?pageSize=0",
                     "/api/me/reports?pageSize=51"
                 })
        {
            await AssertProblemAsync(await student.GetAsync(badQuery), HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
        }
    }

    // ----------------------------------------------------------------- API-QUOTA-01 & API-RERPT-01

    [Test]
    public async Task ReportUser_CrossUserIsolationTargetIndependenceAndVietnamMidnightRollover_EnforcesBrRpt02()
    {
        // BR-RPT-02: target independence (Listing vs User), per-reporter duplicate & quota isolation, and exact UTC+7 rollover.
        SeedUser(_factory, "stu-1", "Student", "en", "Student One");
        SeedUser(_factory, "stu-2", "Student", "en", "Student Two");
        SeedUser(_factory, "ll-1", "Landlord", "en", "Landlord Main");
        SeedRoom(_factory, "room-main", "ll-1", "Phòng trọ Main gần ICTU", ListingStatus.Available);

        for (var i = 1; i <= 5; i++)
        {
            SeedRoom(_factory, $"q-room-{i}", "ll-1", $"Phòng trọ quota số {i} ICTU", ListingStatus.Available);
            SeedUser(_factory, $"q-user-{i}", "Landlord", "en", $"Quota User {i}");
        }

        using var stu1 = _factory.CreateAuthenticatedClient("stu-1", "Student");
        using var stu2 = _factory.CreateAuthenticatedClient("stu-2", "Student");

        // 2026-12-08 16:59:59 UTC == 2026-12-08 23:59:59 UTC+7 (1 second before Vietnam midnight).
        _clock.FixedUtcNow = new DateTime(2026, 12, 8, 16, 59, 59, DateTimeKind.Utc);

        // 1. stu-1 opens BOTH a Listing report on ll-1's room AND a User report on ll-1 (separate unique indexes).
        Assert.That((await stu1.PostAsJsonAsync("/api/rooms/room-main/reports", new CreateReportRequest(ReportReason.Scam, null))).StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That((await stu1.PostAsJsonAsync("/api/users/ll-1/reports", new CreateReportRequest(ReportReason.Harassment, null))).StatusCode, Is.EqualTo(HttpStatusCode.Created));

        // 2. stu-2 is NOT blocked from reporting ll-1 even though stu-1 has an Open report against ll-1.
        Assert.That((await stu2.PostAsJsonAsync("/api/users/ll-1/reports", new CreateReportRequest(ReportReason.Spam, null))).StatusCode, Is.EqualTo(HttpStatusCode.Created));

        // 3. stu-1 fills remaining 8 slots (4 Listing + 4 User) to hit 10/10 at 23:59:59 UTC+7.
        for (var i = 1; i <= 4; i++)
        {
            Assert.That((await stu1.PostAsJsonAsync($"/api/rooms/q-room-{i}/reports", new CreateReportRequest(ReportReason.Duplicate, null))).StatusCode, Is.EqualTo(HttpStatusCode.Created));
            Assert.That((await stu1.PostAsJsonAsync($"/api/users/q-user-{i}/reports", new CreateReportRequest(ReportReason.Spam, null))).StatusCode, Is.EqualTo(HttpStatusCode.Created));
        }

        // 4. stu-1's 11th report on same Vietnam day -> 429 RATE_LIMITED; stu-2 is unaffected -> 201 Created.
        var stu1Eleventh = await stu1.PostAsJsonAsync("/api/users/q-user-5/reports", new CreateReportRequest(ReportReason.FakeProfile, null));
        await AssertProblemAsync(stu1Eleventh, HttpStatusCode.TooManyRequests, ProblemCodes.RateLimited);

        var stu2Unaffected = await stu2.PostAsJsonAsync("/api/users/q-user-5/reports", new CreateReportRequest(ReportReason.FakeProfile, null));
        Assert.That(stu2Unaffected.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        // 5. Advance clock 1 second to 2026-12-08 17:00:00 UTC == 2026-12-09 00:00:00 UTC+7 -> quota resets!
        _clock.FixedUtcNow = new DateTime(2026, 12, 8, 17, 0, 0, DateTimeKind.Utc);
        var stu1NextDay = await stu1.PostAsJsonAsync("/api/users/q-user-5/reports", new CreateReportRequest(ReportReason.FakeProfile, null));
        Assert.That(stu1NextDay.StatusCode, Is.EqualTo(HttpStatusCode.Created));
    }

    [Test]
    public async Task ReportUser_AfterDismissedAndActionTaken_AllowsReReportAndPreservesFullHistoryInMyReports()
    {
        // BR-RPT-02 + BR-RPT-07: partial unique index frees up after Dismissed AND after ActionTaken; history keeps all 3 entries.
        SeedUser(_factory, "stu-1", "Student", "en", "Student");
        SeedUser(_factory, "ll-1", "Landlord", "en", "Target Landlord");
        SeedUser(_factory, "adm-1", "Admin", "en", "Admin");

        using var stu1 = _factory.CreateAuthenticatedClient("stu-1", "Student");
        using var admin = _factory.CreateAuthenticatedClient("adm-1", "Admin");

        var t0 = new DateTime(2026, 12, 8, 8, 0, 0, DateTimeKind.Utc);
        _clock.FixedUtcNow = t0;
        var first = await CreateUserReportAsync(stu1, "ll-1", ReportReason.Spam, "First spam");

        // Duplicate while Open -> 409 ALREADY_REPORTED.
        await AssertProblemAsync(
            await stu1.PostAsJsonAsync("/api/users/ll-1/reports", new CreateReportRequest(ReportReason.Harassment, null)),
            HttpStatusCode.Conflict,
            ProblemCodes.AlreadyReported);

        // Resolve #1 as Dismissed -> re-report allowed.
        _clock.FixedUtcNow = t0.AddMinutes(10);
        await ResolveReportOkAsync(admin, first.Id, ReportResolution.Dismissed, "Insufficient proof on first report.");

        _clock.FixedUtcNow = t0.AddMinutes(20);
        var second = await CreateUserReportAsync(stu1, "ll-1", ReportReason.Harassment, "Second incident");

        // Resolve #2 as ActionTaken (warning, not locked) -> re-report allowed again.
        _clock.FixedUtcNow = t0.AddMinutes(30);
        await ResolveReportOkAsync(admin, second.Id, ReportResolution.ActionTaken, "Issued formal warning.");

        _clock.FixedUtcNow = t0.AddMinutes(40);
        var third = await CreateUserReportAsync(stu1, "ll-1", ReportReason.Scam, "Third incident");

        var history = await GetMyReportsAsync(stu1, "/api/me/reports?targetType=User");
        Assert.Multiple(() =>
        {
            Assert.That(history.TotalCount, Is.EqualTo(3));
            Assert.That(history.Items.Select(x => x.Id).ToArray(), Is.EqualTo(new[] { third.Id, second.Id, first.Id }));

            Assert.That(history.Items[0].Status, Is.EqualTo(ReportStatus.Open));
            Assert.That(history.Items[0].ResolutionNote, Is.Null);
            Assert.That(history.Items[0].ResolvedAtUtc, Is.Null);

            Assert.That(history.Items[1].Status, Is.EqualTo(ReportStatus.ActionTaken));
            Assert.That(history.Items[1].ResolutionNote, Is.EqualTo("Issued formal warning."));
            Assert.That(history.Items[1].ResolvedAtUtc, Is.Not.Null);

            Assert.That(history.Items[2].Status, Is.EqualTo(ReportStatus.Dismissed));
            Assert.That(history.Items[2].ResolutionNote, Is.EqualTo("Insufficient proof on first report."));
            Assert.That(history.Items[2].ResolvedAtUtc, Is.Not.Null);
        });
    }

    // ----------------------------------------------------------------- API-RACE-01: Concurrency

    [Test]
    [CancelAfter(30000)]
    public async Task ConcurrentReportUserAndConcurrentResolve_EnforceUniqueConstraintAndOptimisticConcurrencyWithout500()
    {
        // GUARDRAILS §1.5.2 & §1.5.5: parallel requests must resolve via SQLite partial unique index & optimistic concurrency without 500.
        var raceClock = new MutableTestClock();
        var racePush = new CapturingPushNotificationPort();
        using var fileFactory = CreateFactory(useFileDatabase: true, raceClock, racePush);

        SeedUser(fileFactory, "race-stu", "Student", "en", "Race Student");
        SeedUser(fileFactory, "race-ll", "Landlord", "en", "Race Landlord");
        SeedUser(fileFactory, "race-adm", "Admin", "en", "Race Admin");

        // 1. 5 concurrent POST /api/users/race-ll/reports from the same caller -> exactly 1 x 201 and 4 x 409 ALREADY_REPORTED.
        var createTasks = Enumerable.Range(0, 5).Select(async _ =>
        {
            using var client = fileFactory.CreateAuthenticatedClient("race-stu", "Student");
            return await client.PostAsJsonAsync(
                "/api/users/race-ll/reports",
                new CreateReportRequest(ReportReason.Harassment, "Concurrent burst"));
        }).ToArray();

        var createResponses = await Task.WhenAll(createTasks);
        var createdResponses = createResponses.Where(r => r.StatusCode == HttpStatusCode.Created).ToList();
        var conflictResponses = createResponses.Where(r => r.StatusCode == HttpStatusCode.Conflict).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(createdResponses, Has.Count.EqualTo(1));
            Assert.That(conflictResponses, Has.Count.EqualTo(4));
            Assert.That(createResponses.Any(r => (int)r.StatusCode >= 500), Is.False);
        });

        foreach (var conflict in conflictResponses)
        {
            await AssertProblemAsync(conflict, HttpStatusCode.Conflict, ProblemCodes.AlreadyReported);
        }

        var createdReport = await ReadJsonAsync<ReportCreatedDto>(createdResponses.Single());

        var resolveTasks = Enumerable.Range(0, 4).Select(async idx =>
        {
            using var adminClient = fileFactory.CreateAuthenticatedClient("race-adm", "Admin");
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/admin/reports/{createdReport.Id}/resolve")
            {
                Content = JsonContent.Create(new ResolveReportRequest(
                    ReportResolution.ActionTaken,
                    ReportEnforcementAction.LockUser,
                    $"Concurrent resolve #{idx}"))
            };
            request.Headers.TryAddWithoutValidation("If-Match", "\"1\"");
            return await adminClient.SendAsync(request);
        }).ToArray();

        var resolveResponses = await Task.WhenAll(resolveTasks);
        var okResolves = resolveResponses.Where(r => r.StatusCode == HttpStatusCode.OK).ToList();
        var rejectedResolves = resolveResponses.Where(r =>
            r.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(okResolves, Has.Count.EqualTo(1));
            Assert.That(rejectedResolves, Has.Count.EqualTo(3));
            Assert.That(resolveResponses.Any(r => (int)r.StatusCode >= 500), Is.False);
            Assert.That(CountAudit(fileFactory, "REPORT_RESOLVED", createdReport.Id), Is.EqualTo(1));
            Assert.That(CountAudit(fileFactory, "USER_LOCKED", "race-ll"), Is.EqualTo(1));
        });
    }

    // ----------------------------------------------------------------- API-AC4-01 & API-AC4-02: AC4 Push + Refresh Token Revocation

    [Test]
    public async Task ResolveUserReport_FullNotificationMatrix_DispatchesLocalizedInboxAndPushAndPrunesInvalidTokens()
    {
        // US18 AC4 / BR-RPT-08 / BR-I18N-04: verify real inbox + real IPushNotificationPort delivery in EN & VI, plus stale token deletion.
        SeedUser(_factory, "rep-vi", "Student", "vi", "Sinh Viên Việt");
        SeedUser(_factory, "rep-en", "Student", "en", "English Student");
        SeedUser(_factory, "target-vi", "Landlord", "vi", "Chủ Trọ Bị Báo Cáo");
        SeedUser(_factory, "adm-1", "Admin", "en", "Admin");

        using var repViClient = _factory.CreateAuthenticatedClient("rep-vi", "Student");
        using var repEnClient = _factory.CreateAuthenticatedClient("rep-en", "Student");
        using var targetClient = _factory.CreateAuthenticatedClient("target-vi", "Landlord");
        using var adminClient = _factory.CreateAuthenticatedClient("adm-1", "Admin");

        // Register real devices via PUT /api/me/devices/{installationId}.
        await RegisterDeviceAsync(repViClient, Guid.NewGuid(), "push-rep-vi-valid");
        await RegisterDeviceAsync(repViClient, Guid.NewGuid(), "push-rep-vi-stale");
        await RegisterDeviceAsync(repEnClient, Guid.NewGuid(), "push-rep-en-valid");
        await RegisterDeviceAsync(targetClient, Guid.NewGuid(), "push-target-vi-valid");
        _pushCapture.MarkInvalidToken("push-rep-vi-stale");

        // Scenario 1: Dismissed -> Vietnamese reporter receives inbox + push (TargetType=Report); stale token pruned; target receives nothing.
        var rDismiss = await CreateUserReportAsync(repViClient, "target-vi", ReportReason.Spam, "Spam chat");
        await ResolveReportOkAsync(adminClient, rDismiss.Id, ReportResolution.Dismissed, "Không đủ bằng chứng.");

        var dismissPushes = _pushCapture.Drain();
        Assert.Multiple(() =>
        {
            Assert.That(dismissPushes, Has.Count.EqualTo(1));
            Assert.That(dismissPushes[0].Tokens, Is.EquivalentTo(new[] { "push-rep-vi-valid", "push-rep-vi-stale" }));
            Assert.That(dismissPushes[0].Message.Type, Is.EqualTo(NotificationType.ReportResolved));
            Assert.That(dismissPushes[0].Message.TargetType, Is.EqualTo(NotificationTargetType.Report));
            Assert.That(dismissPushes[0].Message.TargetId, Is.EqualTo(rDismiss.Id));
            Assert.That(dismissPushes[0].Message.Title, Does.Contain("Báo cáo"));
            Assert.That(dismissPushes[0].Message.Body, Does.Contain("bác bỏ"));
            Assert.That(CountDeviceTokens(_factory, "rep-vi"), Is.EqualTo(1), "Invalid push token must be pruned from DeviceRegistrations.");
            Assert.That(CountDeviceTokens(_factory, "rep-vi", "push-rep-vi-stale"), Is.EqualTo(0));
        });

        var targetNotifsAfterDismiss = await GetNotificationsJsonAsync(targetClient);
        Assert.That(targetNotifsAfterDismiss.RootElement.GetProperty("items").GetArrayLength(), Is.EqualTo(0));

        var rWarn = await CreateUserReportAsync(repEnClient, "target-vi", ReportReason.Harassment, "Rude replies");
        await ResolveReportOkAsync(adminClient, rWarn.Id, ReportResolution.ActionTaken, "Please keep chat respectful.", ReportEnforcementAction.WarnUser);

        var warnPushes = _pushCapture.Drain();
        var reporterWarnPush = warnPushes.Single(p => p.Tokens.Contains("push-rep-en-valid"));
        var targetWarnPush = warnPushes.Single(p => p.Tokens.Contains("push-target-vi-valid"));

        Assert.Multiple(() =>
        {
            Assert.That(warnPushes, Has.Count.EqualTo(2));
            Assert.That(reporterWarnPush.Message.Type, Is.EqualTo(NotificationType.ReportResolved));
            Assert.That(reporterWarnPush.Message.TargetType, Is.EqualTo(NotificationTargetType.Report));
            Assert.That(reporterWarnPush.Message.TargetId, Is.EqualTo(rWarn.Id));
            Assert.That(reporterWarnPush.Message.Title, Does.Contain("Report reviewed"));
            Assert.That(reporterWarnPush.Message.Body, Does.Contain("action was taken"));

            Assert.That(targetWarnPush.Message.Type, Is.EqualTo(NotificationType.ReportResolved));
            Assert.That(targetWarnPush.Message.TargetType, Is.Null);
            Assert.That(targetWarnPush.Message.TargetId, Is.Null);
            Assert.That(targetWarnPush.Message.Title, Does.Contain("Thông báo"));
            Assert.That(targetWarnPush.Message.Body, Does.Contain("Please keep chat respectful."));
        });

        using (var targetNotifsAfterWarn = await GetNotificationsJsonAsync(targetClient))
        {
            var items = targetNotifsAfterWarn.RootElement.GetProperty("items");
            Assert.Multiple(() =>
            {
                Assert.That(items.GetArrayLength(), Is.EqualTo(1));
                Assert.That(items[0].GetProperty("type").GetString(), Is.EqualTo("ReportResolved"));
                Assert.That(items[0].GetProperty("targetType").ValueKind, Is.EqualTo(JsonValueKind.Null));
                Assert.That(items[0].GetProperty("body").GetString(), Does.Contain("Please keep chat respectful."));
            });
        }

        var rLock = await CreateUserReportAsync(repViClient, "target-vi", ReportReason.Scam, "Confirmed deposit scam");
        await ResolveReportOkAsync(adminClient, rLock.Id, ReportResolution.ActionTaken, "Confirmed scammer account.", ReportEnforcementAction.LockUser);

        var lockPushes = _pushCapture.Drain();
        var reporterLockPush = lockPushes.Single(p => p.Tokens.Contains("push-rep-vi-valid"));
        var targetLockPush = lockPushes.Single(p => p.Tokens.Contains("push-target-vi-valid"));

        Assert.Multiple(() =>
        {
            Assert.That(lockPushes, Has.Count.EqualTo(2));
            Assert.That(reporterLockPush.Tokens, Is.EqualTo(new[] { "push-rep-vi-valid" }));
            Assert.That(reporterLockPush.Message.TargetType, Is.EqualTo(NotificationTargetType.Report));
            Assert.That(reporterLockPush.Message.TargetId, Is.EqualTo(rLock.Id));
            Assert.That(reporterLockPush.Message.Body, Does.Contain("biện pháp xử lý"));

            Assert.That(targetLockPush.Tokens, Is.EqualTo(new[] { "push-target-vi-valid" }));
            Assert.That(targetLockPush.Message.Type, Is.EqualTo(NotificationType.ReportResolved));
            Assert.That(targetLockPush.Message.TargetType, Is.Null);
            Assert.That(targetLockPush.Message.TargetId, Is.Null);
            Assert.That(targetLockPush.Message.Title, Does.Contain("bị khóa"));
            Assert.That(targetLockPush.Message.Body, Does.Contain("Confirmed scammer account."));
        });

        using (var targetNotifsAfterLock = await GetNotificationsJsonAsync(targetClient))
        {
            var items = targetNotifsAfterLock.RootElement.GetProperty("items");
            Assert.Multiple(() =>
            {
                Assert.That(items.GetArrayLength(), Is.EqualTo(2));
                Assert.That(items[0].GetProperty("type").GetString(), Is.EqualTo("ReportResolved"));
                Assert.That(items[0].GetProperty("targetType").ValueKind, Is.EqualTo(JsonValueKind.Null));
                Assert.That(items[0].GetProperty("body").GetString(), Does.Contain("Confirmed scammer account."));
            });
        }
    }

    [Test]
    public async Task ResolveUserReport_ActionTakenWithLockUser_RevokesRefreshTokensAndIsIdempotentOnSecondReport()
    {
        // BR-RPT-08 / BR-ADM-02: locking a user via report resolution revokes all active refresh tokens atomically and is idempotent on subsequent reports.
        var targetTokens = await RegisterVerifyAndSignInAsync("lock-target@example.com", "StrongPass123", "Lock Target Landlord", "Landlord", "0912345678");
        var stu1Tokens = await RegisterVerifyAndSignInAsync("lock-stu1@example.com", "StrongPass123", "Reporter One", "Student", null);
        var stu2Tokens = await RegisterVerifyAndSignInAsync("lock-stu2@example.com", "StrongPass123", "Reporter Two", "Student", null);

        SeedUser(_factory, "adm-lock", "Admin", "en", "Admin Locker");

        using var stu1Client = _factory.CreateClient();
        TestJwtTokenBuilder.AttachBearerToken(stu1Client, stu1Tokens.AccessToken);
        using var stu2Client = _factory.CreateClient();
        TestJwtTokenBuilder.AttachBearerToken(stu2Client, stu2Tokens.AccessToken);
        using var adminClient = _factory.CreateAuthenticatedClient("adm-lock", "Admin");

        await RegisterDeviceAsync(stu1Client, Guid.NewGuid(), "push-lock-stu1");
        await RegisterDeviceAsync(stu2Client, Guid.NewGuid(), "push-lock-stu2");

        var r1 = await CreateUserReportAsync(stu1Client, targetTokens.User.Id, ReportReason.Scam, "Scam 1");
        var r2 = await CreateUserReportAsync(stu2Client, targetTokens.User.Id, ReportReason.Scam, "Scam 2");

        // 1. Resolve first report with LockUser=true -> locks user and revokes target's refresh token.
        await ResolveReportOkAsync(adminClient, r1.Id, ReportResolution.ActionTaken, "Confirmed scammer.", ReportEnforcementAction.LockUser);
        _pushCapture.Drain();

        // Refreshing with target's previously issued refresh token must now fail (401/403).
        var refreshResp = await _factory.Client.PostAsJsonAsync(
            "/api/auth/refresh",
            new RefreshTokenRequest(targetTokens.RefreshToken));
        Assert.That(
            refreshResp.StatusCode,
            Is.EqualTo(HttpStatusCode.Unauthorized).Or.EqualTo(HttpStatusCode.Forbidden),
            await refreshResp.Content.ReadAsStringAsync());

        // Logging in again must return 403 ACCOUNT_LOCKED.
        var loginResp = await _factory.Client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("lock-target@example.com", "StrongPass123"));
        await AssertProblemAsync(loginResp, HttpStatusCode.Forbidden, ProblemCodes.AccountLocked);

        // 2. Resolve second report ALSO with LockUser=true -> idempotent 200 OK, no duplicate USER_LOCKED audit, reporter 2 still notified!
        await ResolveReportOkAsync(adminClient, r2.Id, ReportResolution.ActionTaken, "Duplicate report on locked scammer.", ReportEnforcementAction.LockUser);

        var secondPushes = _pushCapture.Drain();
        using var stu2Notifs = await GetNotificationsJsonAsync(stu2Client);

        Assert.Multiple(() =>
        {
            Assert.That(CountAudit(_factory, "REPORT_RESOLVED", r1.Id), Is.EqualTo(1));
            Assert.That(CountAudit(_factory, "REPORT_RESOLVED", r2.Id), Is.EqualTo(1));
            Assert.That(CountAudit(_factory, "USER_LOCKED", targetTokens.User.Id), Is.EqualTo(1),
                "Idempotent LockUser=true on an already-locked user must not write a duplicate USER_LOCKED audit entry.");

            Assert.That(secondPushes, Has.Count.EqualTo(1));
            Assert.That(secondPushes[0].Tokens, Is.EqualTo(new[] { "push-lock-stu2" }));
            Assert.That(secondPushes[0].Message.TargetType, Is.EqualTo(NotificationTargetType.Report));
            Assert.That(secondPushes[0].Message.TargetId, Is.EqualTo(r2.Id));

            var items = stu2Notifs.RootElement.GetProperty("items");
            Assert.That(items.GetArrayLength(), Is.EqualTo(1));
            Assert.That(items[0].GetProperty("targetType").GetString(), Is.EqualTo("Report"));
            Assert.That(items[0].GetProperty("targetId").GetString(), Is.EqualTo(r2.Id));
        });
    }

    // ----------------------------------------------------------------- helpers

    private static TestApiFactory CreateFactory(
        bool useFileDatabase,
        MutableTestClock clock,
        CapturingPushNotificationPort pushCapture) =>
        new(new TestApiHostOptions
        {
            UseFileDatabase = useFileDatabase,
            SeedDemoRooms = false,
            SeedExtendedDemoData = false,
            SeedDemoPhotos = false,
            UseMockPush = true,
            DisableMediaBackgroundJobs = true,
            ConfigureWebHost = webHost => webHost.ConfigureServices(services =>
            {
                services.RemoveAll<IClock>();
                services.AddSingleton<IClock>(clock);
                services.RemoveAll<IPushNotificationPort>();
                services.AddSingleton<IPushNotificationPort>(pushCapture);
            })
        });

    private async Task<AuthTokensDto> RegisterVerifyAndSignInAsync(
        string email,
        string password,
        string fullName,
        string role,
        string? phone)
    {
        var regResp = await _factory.Client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterUserRequest(email, password, fullName, role, phone, AcceptedTerms: true, TermsVersion: "1.0"));
        Assert.That(regResp.StatusCode, Is.EqualTo(HttpStatusCode.Created), await regResp.Content.ReadAsStringAsync());

        var otp = _factory.EmailCapture.GetRequiredOtp(email);
        var verifyResp = await _factory.Client.PostAsJsonAsync(
            "/api/auth/verify-email",
            new VerifyEmailRequest(email, otp));
        Assert.That(verifyResp.StatusCode, Is.EqualTo(HttpStatusCode.OK), await verifyResp.Content.ReadAsStringAsync());

        return await ReadJsonAsync<AuthTokensDto>(verifyResp);
    }

    private static async Task RegisterDeviceAsync(HttpClient client, Guid installationId, string pushToken)
    {
        var resp = await client.PutAsJsonAsync(
            $"/api/me/devices/{installationId}",
            new RegisterDeviceRequest(pushToken, DevicePlatform.Android));
        Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), await resp.Content.ReadAsStringAsync());
    }

    private static async Task<ReportCreatedDto> CreateRoomReportAsync(
        HttpClient client,
        string roomId,
        ReportReason reason,
        string? note)
    {
        var resp = await client.PostAsJsonAsync($"/api/rooms/{roomId}/reports", new CreateReportRequest(reason, note));
        Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.Created), await resp.Content.ReadAsStringAsync());
        return await ReadJsonAsync<ReportCreatedDto>(resp);
    }

    private static async Task<ReportCreatedDto> CreateUserReportAsync(
        HttpClient client,
        string targetUserId,
        ReportReason reason,
        string? note)
    {
        var resp = await client.PostAsJsonAsync($"/api/users/{targetUserId}/reports", new CreateReportRequest(reason, note));
        Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.Created), await resp.Content.ReadAsStringAsync());
        return await ReadJsonAsync<ReportCreatedDto>(resp);
    }

    private static async Task<ReportDto> ResolveReportOkAsync(
        HttpClient adminClient,
        string reportId,
        ReportResolution resolution,
        string note,
        ReportEnforcementAction? action = null)
    {
        ReportEnforcementAction? effectiveAction = resolution == ReportResolution.ActionTaken
            ? action ?? ReportEnforcementAction.WarnUser
            : null;
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/admin/reports/{reportId}/resolve")
        {
            Content = JsonContent.Create(new ResolveReportRequest(resolution, effectiveAction, note))
        };
        request.Headers.TryAddWithoutValidation("If-Match", "\"1\"");
        var resp = await adminClient.SendAsync(request);
        Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK), await resp.Content.ReadAsStringAsync());
        return await ReadJsonAsync<ReportDto>(resp);
    }

    private static async Task<PagedResult<MyReportDto>> GetMyReportsAsync(HttpClient client, string url)
    {
        var resp = await client.GetAsync(url);
        Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK), await resp.Content.ReadAsStringAsync());
        return await ReadJsonAsync<PagedResult<MyReportDto>>(resp);
    }

    private static async Task<JsonDocument> GetNotificationsJsonAsync(HttpClient client)
    {
        var resp = await client.GetAsync("/api/me/notifications");
        var payload = await resp.Content.ReadAsStringAsync();
        Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK), payload);
        return JsonDocument.Parse(payload);
    }

    private static async Task<T> ReadJsonAsync<T>(HttpResponseMessage response)
    {
        var result = await response.Content.ReadFromJsonAsync<T>(ApiResponseReader.JsonOptions);
        Assert.That(result, Is.Not.Null);
        return result!;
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

    private static void SeedUser(TestApiFactory factory, string id, string role, string preferredLanguage, string fullName)
    {
        var now = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        var email = $"{id}@example.com";
        using var lease = factory.OpenDatabaseConnection();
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
        cmd.Parameters.AddWithValue("@fullName", fullName);
        cmd.Parameters.AddWithValue("@role", role);
        cmd.Parameters.AddWithValue("@phone", role == "Landlord" ? "0912345678" : (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@now", now);
        cmd.Parameters.AddWithValue("@lang", preferredLanguage);
        cmd.ExecuteNonQuery();
    }

    private static void SeedRoom(TestApiFactory factory, string id, string landlordId, string title, ListingStatus status)
    {
        var now = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        using var lease = factory.OpenDatabaseConnection();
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
                NULL, @status, NULL, 0, 1, @now,
                'seed-admin', @now, @now, @now, 1
            );
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@landlordId", landlordId);
        cmd.Parameters.AddWithValue("@title", title);
        cmd.Parameters.AddWithValue("@status", status.ToString());
        cmd.Parameters.AddWithValue("@now", now);
        cmd.ExecuteNonQuery();
    }

    private static int CountAudit(TestApiFactory factory, string action, string entityId)
    {
        using var lease = factory.OpenDatabaseConnection();
        using var cmd = lease.Connection.CreateCommand();
        cmd.CommandText = "SELECT COUNT(1) FROM AuditLogs WHERE Action = @action AND EntityId = @entityId;";
        cmd.Parameters.AddWithValue("@action", action);
        cmd.Parameters.AddWithValue("@entityId", entityId);
        return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static int CountDeviceTokens(TestApiFactory factory, string userId, string? pushToken = null)
    {
        using var lease = factory.OpenDatabaseConnection();
        using var cmd = lease.Connection.CreateCommand();
        if (pushToken is null)
        {
            cmd.CommandText = "SELECT COUNT(1) FROM DeviceRegistrations WHERE UserId = @userId;";
        }
        else
        {
            cmd.CommandText = "SELECT COUNT(1) FROM DeviceRegistrations WHERE UserId = @userId AND PushToken = @token;";
            cmd.Parameters.AddWithValue("@token", pushToken);
        }

        cmd.Parameters.AddWithValue("@userId", userId);
        return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private sealed class MutableTestClock : IClock
    {
        public DateTime? FixedUtcNow { get; set; }

        public DateTime UtcNow => FixedUtcNow ?? DateTime.UtcNow;
    }

    private sealed record CapturedPush(IReadOnlyList<string> Tokens, PushMessage Message);

    private sealed class CapturingPushNotificationPort : IPushNotificationPort
    {
        private readonly ConcurrentQueue<CapturedPush> _sent = new();
        private readonly HashSet<string> _invalidTokens = new(StringComparer.Ordinal);
        private readonly Lock _gate = new();

        public void MarkInvalidToken(string token)
        {
            lock (_gate)
            {
                _invalidTokens.Add(token);
            }
        }

        public IReadOnlyList<CapturedPush> Drain()
        {
            var list = new List<CapturedPush>();
            while (_sent.TryDequeue(out var item))
            {
                list.Add(item);
            }

            return list;
        }

        public Task<PushSendResult> SendAsync(
            IReadOnlyList<string> pushTokens,
            PushMessage message,
            CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            var tokensCopy = pushTokens.ToArray();
            _sent.Enqueue(new CapturedPush(tokensCopy, message));

            string[] invalid;
            lock (_gate)
            {
                invalid = tokensCopy.Where(t => _invalidTokens.Contains(t)).ToArray();
            }

            return Task.FromResult(new PushSendResult(
                SuccessCount: tokensCopy.Length - invalid.Length,
                InvalidTokens: invalid,
                HasTransientFailure: false));
        }
    }
}
