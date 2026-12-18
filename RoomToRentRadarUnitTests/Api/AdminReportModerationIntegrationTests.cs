using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Requests.Notifications;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadarUnitTests.TestInfrastructure;

namespace RoomToRentRadarUnitTests.Api;

[TestFixture]
public class AdminReportModerationIntegrationTests
{
    private TestApiFactory _factory = null!;
    private MutableTestClock _clock = null!;
    private CapturingPushNotificationPort _pushCapture = null!;

    [SetUp]
    public void SetUp()
    {
        _clock = new MutableTestClock
        {
            FixedUtcNow = new DateTime(2026, 12, 16, 10, 0, 0, DateTimeKind.Utc)
        };
        _pushCapture = new CapturingPushNotificationPort();
        _factory = CreateFactory(useFileDatabase: false, _clock, _pushCapture);
    }

    [TearDown]
    public void TearDown()
    {
        _factory.Dispose();
    }

    [Test]
    public async Task ListReports_ThreeWayFilterMatrixPaginationAndUserScamHighPriorityDrop_MeetsAc1()
    {
        SeedUser(_factory, "ll-1", "Landlord", "en", "Landlord One");
        SeedUser(_factory, "ll-2", "Landlord", "en", "Landlord Two");
        SeedUser(_factory, "stu-1", "Student", "en", "Student One");
        SeedUser(_factory, "stu-2", "Student", "en", "Student Two");
        SeedUser(_factory, "stu-3", "Student", "en", "Student Three");
        SeedUser(_factory, "stu-4", "Student", "en", "Student Four");
        SeedUser(_factory, "adm-1", "Admin", "en", "Admin One");
        SeedRoom(_factory, "room-1", "ll-1", "Room Near ICTU", ListingStatus.Available);
        SeedRoom(_factory, "room-2", "ll-2", "Room Near TNUE", ListingStatus.Available);

        using var stu1 = _factory.CreateAuthenticatedClient("stu-1", "Student");
        using var stu2 = _factory.CreateAuthenticatedClient("stu-2", "Student");
        using var stu3 = _factory.CreateAuthenticatedClient("stu-3", "Student");
        using var stu4 = _factory.CreateAuthenticatedClient("stu-4", "Student");
        using var admin = _factory.CreateAuthenticatedClient("adm-1", "Admin");

        var t0 = _clock.UtcNow;
        var listingDup = await CreateRoomReportAsync(stu1, "room-1", ReportReason.Duplicate, "Duplicate listing");

        _clock.FixedUtcNow = t0.AddMinutes(1);
        var userScam1 = await CreateUserReportAsync(stu1, "ll-1", ReportReason.Scam, "Scam 1");
        _clock.FixedUtcNow = t0.AddMinutes(2);
        var userScam2 = await CreateUserReportAsync(stu2, "ll-1", ReportReason.Scam, "Scam 2");
        _clock.FixedUtcNow = t0.AddMinutes(3);
        var userScam3 = await CreateUserReportAsync(stu3, "ll-1", ReportReason.Scam, "Scam 3");

        _clock.FixedUtcNow = t0.AddMinutes(4);
        var userHarass = await CreateUserReportAsync(stu4, "ll-2", ReportReason.Harassment, "Harassment in chat");

        _clock.FixedUtcNow = t0.AddMinutes(5);
        var listingResolved = await CreateRoomReportAsync(stu4, "room-2", ReportReason.IncorrectInformation, "Wrong rent");
        _clock.FixedUtcNow = t0.AddMinutes(6);
        await ResolveReportOkAsync(admin, listingResolved.Id, ReportResolution.ActionTaken, "Warned landlord.", ReportEnforcementAction.WarnUser);

        var openPage1 = await GetPagedReportsAsync(admin, "/api/admin/reports?status=Open&pageNumber=1&pageSize=2");
        var openPage2 = await GetPagedReportsAsync(admin, "/api/admin/reports?status=Open&pageNumber=2&pageSize=2");
        var openPage3 = await GetPagedReportsAsync(admin, "/api/admin/reports?status=Open&pageNumber=3&pageSize=2");
        var allOpenCombined = openPage1.Items.Concat(openPage2.Items).Concat(openPage3.Items).ToList();

        var userScamFiltered = await GetPagedReportsAsync(admin, "/api/admin/reports?status=Open&targetType=User&reason=Scam");
        var listingDupFiltered = await GetPagedReportsAsync(admin, "/api/admin/reports?status=Open&targetType=Listing&reason=Duplicate");
        var actionTakenFiltered = await GetPagedReportsAsync(admin, "/api/admin/reports?status=ActionTaken&targetType=Listing&reason=IncorrectInformation");
        var allStatuses = await GetPagedReportsAsync(admin, "/api/admin/reports?pageNumber=1&pageSize=20");

        Assert.Multiple(() =>
        {
            Assert.That(openPage1.TotalCount, Is.EqualTo(5));
            Assert.That(allOpenCombined.Select(r => r.Id).ToArray(), Is.EqualTo(new[]
            {
                userScam1.Id, userScam2.Id, userScam3.Id, listingDup.Id, userHarass.Id
            }));
            Assert.That(allOpenCombined.Take(3).All(r => r.IsHighPriority), Is.True);
            Assert.That(allOpenCombined.Skip(3).All(r => !r.IsHighPriority), Is.True);

            Assert.That(userScamFiltered.TotalCount, Is.EqualTo(3));
            Assert.That(listingDupFiltered.TotalCount, Is.EqualTo(1));
            Assert.That(listingDupFiltered.Items[0].Id, Is.EqualTo(listingDup.Id));
            Assert.That(actionTakenFiltered.TotalCount, Is.EqualTo(1));
            Assert.That(actionTakenFiltered.Items[0].Id, Is.EqualTo(listingResolved.Id));
            Assert.That(allStatuses.TotalCount, Is.EqualTo(6));
        });

        _clock.FixedUtcNow = t0.AddMinutes(10);
        await ResolveReportOkAsync(admin, userScam1.Id, ReportResolution.Dismissed, null);

        var openAfterDrop = await GetPagedReportsAsync(admin, "/api/admin/reports?status=Open&pageNumber=1&pageSize=20");
        var dismissedPage = await GetPagedReportsAsync(admin, "/api/admin/reports?status=Dismissed&targetType=User&reason=Scam");

        Assert.Multiple(() =>
        {
            Assert.That(openAfterDrop.TotalCount, Is.EqualTo(4));
            Assert.That(openAfterDrop.Items.All(r => !r.IsHighPriority), Is.True);
            Assert.That(openAfterDrop.Items[0].Id, Is.EqualTo(listingDup.Id));
            Assert.That(dismissedPage.TotalCount, Is.EqualTo(1));
            Assert.That(dismissedPage.Items[0].Id, Is.EqualTo(userScam1.Id));
        });
    }

    [Test]
    public async Task GetReportDetail_ListingAndUserContext_ExcludesSensitivePiiComputesLockAndViolationSymmetry()
    {
        var now = _clock.UtcNow;
        SeedUser(
            _factory,
            "ll-pii",
            "Landlord",
            "en",
            "Landlord Pii",
            passwordHash: "super-secret-bcrypt-hash-value",
            ssoSubjectId: "google-sso-secret-999",
            lockoutEndUtc: now.AddMinutes(20));
        SeedUser(
            _factory,
            "stu-expired-lock",
            "Student",
            "en",
            "Expired Lock Student",
            passwordHash: "another-secret-password-hash",
            ssoSubjectId: "google-sso-student-777",
            lockoutEndUtc: now.AddMinutes(-10));
        SeedUser(_factory, "stu-rep-1", "Student", "en", "Reporter One");
        SeedUser(_factory, "stu-rep-2", "Student", "en", "Reporter Two");
        SeedUser(_factory, "adm-1", "Admin", "en", "Admin Inspector");

        SeedRoom(_factory, "room-pii-1", "ll-pii", "Room Pii One", ListingStatus.Available);
        SeedRoom(_factory, "room-pii-2", "ll-pii", "Room Pii Two", ListingStatus.Available);
        SeedPhoto(_factory, "photo-pii-1", "room-pii-1", "ll-pii", "rooms/room-pii-1/cover-thumb.jpg", sortOrder: 0);

        using var stu1 = _factory.CreateAuthenticatedClient("stu-rep-1", "Student");
        using var stu2 = _factory.CreateAuthenticatedClient("stu-rep-2", "Student");
        using var admin = _factory.CreateAuthenticatedClient("adm-1", "Admin");

        var priorRoom = await CreateRoomReportAsync(stu2, "room-pii-2", ReportReason.Duplicate, "Prior room violation");
        await ResolveReportOkAsync(admin, priorRoom.Id, ReportResolution.ActionTaken, "Warned on room 2", ReportEnforcementAction.WarnUser);

        var priorUser = await CreateUserReportAsync(stu2, "ll-pii", ReportReason.Spam, "Prior user violation");
        await ResolveReportOkAsync(admin, priorUser.Id, ReportResolution.ActionTaken, "Warned user", ReportEnforcementAction.WarnUser);

        var currentListingReport = await CreateRoomReportAsync(stu1, "room-pii-1", ReportReason.Scam, "Deposit fraud");
        var currentUserReport = await CreateUserReportAsync(stu1, "ll-pii", ReportReason.Harassment, "Harassment");
        var expiredLockUserReport = await CreateUserReportAsync(stu1, "stu-expired-lock", ReportReason.FakeProfile, "Fake student");

        var listingDetailResp = await admin.GetAsync($"/api/admin/reports/{currentListingReport.Id}");
        var listingRawJson = await listingDetailResp.Content.ReadAsStringAsync();
        Assert.That(listingDetailResp.StatusCode, Is.EqualTo(HttpStatusCode.OK), listingRawJson);
        Assert.That(listingDetailResp.Headers.ETag?.Tag, Is.EqualTo("\"1\""));

        var userDetailResp = await admin.GetAsync($"/api/admin/reports/{currentUserReport.Id}");
        var userRawJson = await userDetailResp.Content.ReadAsStringAsync();
        Assert.That(userDetailResp.StatusCode, Is.EqualTo(HttpStatusCode.OK), userRawJson);
        Assert.That(userDetailResp.Headers.ETag?.Tag, Is.EqualTo("\"1\""));

        var expiredLockResp = await admin.GetAsync($"/api/admin/reports/{expiredLockUserReport.Id}");
        var expiredLockRawJson = await expiredLockResp.Content.ReadAsStringAsync();
        Assert.That(expiredLockResp.StatusCode, Is.EqualTo(HttpStatusCode.OK), expiredLockRawJson);

        var listingDetail = JsonSerializer.Deserialize<ReportDetailDto>(listingRawJson, ApiResponseReader.JsonOptions)!;
        var userDetail = JsonSerializer.Deserialize<ReportDetailDto>(userRawJson, ApiResponseReader.JsonOptions)!;
        var expiredDetail = JsonSerializer.Deserialize<ReportDetailDto>(expiredLockRawJson, ApiResponseReader.JsonOptions)!;

        Assert.Multiple(() =>
        {
            foreach (var raw in new[] { listingRawJson, userRawJson, expiredLockRawJson })
            {
                Assert.That(raw, Does.Not.Contain("passwordHash").IgnoreCase);
                Assert.That(raw, Does.Not.Contain("super-secret-bcrypt-hash-value"));
                Assert.That(raw, Does.Not.Contain("another-secret-password-hash"));
                Assert.That(raw, Does.Not.Contain("refreshTokens").IgnoreCase);
                Assert.That(raw, Does.Not.Contain("ssoSubjectId").IgnoreCase);
                Assert.That(raw, Does.Not.Contain("google-sso-secret-999"));
                Assert.That(raw, Does.Not.Contain("google-sso-student-777"));
            }

            Assert.That(listingDetail.ViolationHistoryCount, Is.EqualTo(2));
            Assert.That(listingDetail.OpenReportsCount, Is.EqualTo(1));
            Assert.That(listingDetail.Listing, Is.Not.Null);
            Assert.That(listingDetail.Listing!.CoverThumbUrl, Does.Contain("rooms/room-pii-1/cover-thumb.jpg"));
            Assert.That(listingDetail.Listing.LandlordIsLocked, Is.True);

            Assert.That(userDetail.ViolationHistoryCount, Is.EqualTo(2));
            Assert.That(userDetail.OpenReportsCount, Is.EqualTo(1));
            Assert.That(userDetail.TargetUser, Is.Not.Null);
            Assert.That(userDetail.TargetUser!.IsLocked, Is.True);
            Assert.That(userDetail.TargetUser.IsLockedByAdmin, Is.False);

            Assert.That(expiredDetail.TargetUser, Is.Not.Null);
            Assert.That(expiredDetail.TargetUser!.IsLocked, Is.False);
            Assert.That(expiredDetail.ViolationHistoryCount, Is.EqualTo(0));
        });
    }

    [Test]
    public async Task GetReportDetail_ChatSnippetReverseLandlordToStudentEmptyAndBoundaryMessages_EnforcesBrCht02()
    {
        SeedUser(_factory, "ll-chat", "Landlord", "en", "Chat Landlord");
        SeedUser(_factory, "stu-chat", "Student", "en", "Chat Student");
        SeedUser(_factory, "stu-outsider", "Student", "en", "Outsider Student");
        SeedUser(_factory, "adm-chat", "Admin", "en", "Chat Admin");
        SeedRoom(_factory, "room-chat-1", "ll-chat", "Chat Room One", ListingStatus.Available);
        SeedRoom(_factory, "room-chat-2", "ll-chat", "Chat Room Two", ListingStatus.Available);

        var t0 = _clock.UtcNow;
        SeedConversation(_factory, "conv-reverse", "room-chat-1", "stu-chat", "ll-chat", t0.AddHours(-1));
        SeedMessage(_factory, "msg-before", "conv-reverse", "stu-chat", "Rude message before", t0.AddMinutes(-5));
        SeedMessage(_factory, "msg-exact", "conv-reverse", "stu-chat", "Exact boundary message", t0);
        SeedMessage(_factory, "msg-after", "conv-reverse", "stu-chat", "Message after report", t0.AddSeconds(1));

        SeedConversation(_factory, "conv-empty-prior", "room-chat-2", "stu-outsider", "ll-chat", t0.AddHours(-1));
        SeedMessage(_factory, "msg-future-only", "conv-empty-prior", "stu-outsider", "Future only", t0.AddMinutes(5));

        using var landlord = _factory.CreateAuthenticatedClient("ll-chat", "Landlord");
        using var outsider = _factory.CreateAuthenticatedClient("stu-outsider", "Student");
        using var admin = _factory.CreateAuthenticatedClient("adm-chat", "Admin");

        var missingConvResp = await landlord.PostAsJsonAsync(
            "/api/users/stu-chat/reports",
            new CreateReportRequest(ReportReason.Harassment, "Missing conv", "conv-does-not-exist"));
        await AssertProblemAsync(missingConvResp, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);

        var outsiderConvResp = await outsider.PostAsJsonAsync(
            "/api/users/ll-chat/reports",
            new CreateReportRequest(ReportReason.Harassment, "Not my conv", "conv-reverse"));
        await AssertProblemAsync(outsiderConvResp, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);

        var reverseReport = await CreateUserReportAsync(landlord, "stu-chat", ReportReason.Harassment, "Abusive tenant", "conv-reverse");
        var emptyChatReport = await CreateUserReportAsync(landlord, "stu-outsider", ReportReason.Spam, "No prior msgs", "conv-empty-prior");
        var noChatReport = await CreateUserReportAsync(outsider, "ll-chat", ReportReason.FakeProfile, "No conversation attached");

        var reverseDetail = await GetReportDetailAsync(admin, reverseReport.Id);
        var emptyChatDetail = await GetReportDetailAsync(admin, emptyChatReport.Id);
        var noChatDetail = await GetReportDetailAsync(admin, noChatReport.Id);

        Assert.Multiple(() =>
        {
            Assert.That(reverseDetail.Reporter.Id, Is.EqualTo("ll-chat"));
            Assert.That(reverseDetail.TargetUser!.UserId, Is.EqualTo("stu-chat"));
            Assert.That(reverseDetail.ChatSnippet, Is.Not.Null);
            Assert.That(reverseDetail.ChatSnippet!.ConversationId, Is.EqualTo("conv-reverse"));
            Assert.That(
                reverseDetail.ChatSnippet.Messages.Select(m => m.Id).ToArray(),
                Is.EqualTo(new[] { "msg-before", "msg-exact" }));

            Assert.That(emptyChatDetail.ChatSnippet, Is.Not.Null);
            Assert.That(emptyChatDetail.ChatSnippet!.ConversationId, Is.EqualTo("conv-empty-prior"));
            Assert.That(emptyChatDetail.ChatSnippet.Messages, Is.Empty);

            Assert.That(noChatDetail.ChatSnippet, Is.Null);
        });
    }

    [TestCase(ListingStatus.Rented)]
    [TestCase(ListingStatus.Unpublished)]
    public async Task ResolveReport_SuspendListingOnRentedAndUnpublishedRooms_SuspendsHidesAndAuditsPreviousStatus(
        ListingStatus initialStatus)
    {
        SeedUser(_factory, "ll-adr11", "Landlord", "en", "Landlord ADR11");
        SeedUser(_factory, "stu-adr11", "Student", "en", "Student ADR11");
        SeedUser(_factory, "adm-adr11", "Admin", "en", "Admin ADR11");
        SeedRoom(_factory, "room-adr11", "ll-adr11", "ADR11 Moderation Room", initialStatus);

        using var student = _factory.CreateAuthenticatedClient("stu-adr11", "Student");
        using var admin = _factory.CreateAuthenticatedClient("adm-adr11", "Admin");

        var created = await CreateRoomReportAsync(student, "room-adr11", ReportReason.Scam, "Scam listing");
        var resolveResp = await PostResolveAsync(
            admin,
            created.Id,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "Confirmed fraud on listing."),
            ifMatch: "\"1\"");

        var payload = await resolveResp.Content.ReadAsStringAsync();
        Assert.That(resolveResp.StatusCode, Is.EqualTo(HttpStatusCode.OK), payload);
        Assert.That(resolveResp.Headers.ETag?.Tag, Is.EqualTo("\"2\""));

        var dto = JsonSerializer.Deserialize<ReportDto>(payload, ApiResponseReader.JsonOptions)!;
        var publicRoomResp = await _factory.Client.GetAsync("/api/rooms/room-adr11");
        await AssertProblemAsync(publicRoomResp, HttpStatusCode.NotFound, ProblemCodes.RoomNotFound);

        var suspendAudit = ReadAuditRows(_factory, "LISTING_SUSPENDED", "room-adr11").Single();
        using var suspendJson = JsonDocument.Parse(suspendAudit.DetailsJson);

        Assert.Multiple(() =>
        {
            Assert.That(dto.Status, Is.EqualTo(ReportStatus.ActionTaken));
            Assert.That(dto.EnforcementAction, Is.EqualTo(ReportEnforcementAction.SuspendListing));
            Assert.That(dto.RoomStatus, Is.EqualTo(ListingStatus.Suspended));
            Assert.That(suspendAudit.UserId, Is.EqualTo("adm-adr11"));
            Assert.That(suspendJson.RootElement.GetProperty("previousStatus").GetString(), Is.EqualTo(initialStatus.ToString()));
            Assert.That(suspendJson.RootElement.GetProperty("newStatus").GetString(), Is.EqualTo("Suspended"));
            Assert.That(suspendJson.RootElement.GetProperty("reportId").GetString(), Is.EqualTo(created.Id));
        });
    }

    [Test]
    public async Task ResolveReport_LockUserOnAdminTargetOrSelf_Returns403ForbiddenRoleWithZeroSideEffects()
    {
        SeedUser(_factory, "adm-actor", "Admin", "en", "Admin Actor");
        SeedUser(_factory, "adm-other", "Admin", "en", "Admin Other");
        SeedUser(_factory, "stu-rep", "Student", "en", "Student Reporter");

        SeedOpenUserReportDirectly(_factory, "rpt-lock-other-admin", "adm-other", "stu-rep", _clock.UtcNow);
        SeedOpenUserReportDirectly(_factory, "rpt-lock-self-admin", "adm-actor", "stu-rep", _clock.UtcNow);

        using var admin = _factory.CreateAuthenticatedClient("adm-actor", "Admin");
        using var student = _factory.CreateAuthenticatedClient("stu-rep", "Student");

        await RegisterDeviceAsync(student, Guid.NewGuid(), "push-e5-stu");

        var lockOtherResp = await PostResolveAsync(
            admin,
            "rpt-lock-other-admin",
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.LockUser, "Try locking another admin"),
            ifMatch: "\"1\"");
        var lockSelfResp = await PostResolveAsync(
            admin,
            "rpt-lock-self-admin",
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.LockUser, "Try self lock"),
            ifMatch: "\"1\"");

        await AssertProblemAsync(lockOtherResp, HttpStatusCode.Forbidden, ProblemCodes.ForbiddenRole);
        await AssertProblemAsync(lockSelfResp, HttpStatusCode.Forbidden, ProblemCodes.ForbiddenRole);

        var otherDetail = await GetReportDetailAsync(admin, "rpt-lock-other-admin");
        var selfDetail = await GetReportDetailAsync(admin, "rpt-lock-self-admin");
        var pushes = _pushCapture.Drain();

        Assert.Multiple(() =>
        {
            Assert.That(otherDetail.Status, Is.EqualTo(ReportStatus.Open));
            Assert.That(otherDetail.Version, Is.EqualTo(1));
            Assert.That(otherDetail.TargetUser!.IsLockedByAdmin, Is.False);

            Assert.That(selfDetail.Status, Is.EqualTo(ReportStatus.Open));
            Assert.That(selfDetail.Version, Is.EqualTo(1));
            Assert.That(selfDetail.TargetUser!.IsLockedByAdmin, Is.False);

            Assert.That(ReadAuditRows(_factory, "REPORT_RESOLVED", "rpt-lock-other-admin"), Is.Empty);
            Assert.That(ReadAuditRows(_factory, "REPORT_RESOLVED", "rpt-lock-self-admin"), Is.Empty);
            Assert.That(ReadAuditRows(_factory, "USER_LOCKED", "adm-other"), Is.Empty);
            Assert.That(ReadAuditRows(_factory, "USER_LOCKED", "adm-actor"), Is.Empty);
            Assert.That(pushes, Is.Empty);
        });
    }

    [Test]
    public async Task ResolveListingReport_FullEnViNotificationAndPushMatrix_DeliversInboxPushPrunesTokensAndIsIdempotent()
    {
        SeedUser(_factory, "rep-vi", "Student", "vi", "Sinh Viên Việt");
        SeedUser(_factory, "rep-en", "Student", "en", "English Student");
        SeedUser(_factory, "ll-en", "Landlord", "en", "English Landlord");
        SeedUser(_factory, "ll-vi", "Landlord", "vi", "Chủ Trọ Việt");
        SeedUser(_factory, "adm-notif", "Admin", "en", "Admin Notif");

        SeedRoom(_factory, "room-en-1", "ll-en", "Sunny Studio Z115", ListingStatus.Available);
        SeedRoom(_factory, "room-vi-1", "ll-vi", "Phòng Trọ Gần ICTU", ListingStatus.Available);

        using var repVi = _factory.CreateAuthenticatedClient("rep-vi", "Student");
        using var repEn = _factory.CreateAuthenticatedClient("rep-en", "Student");
        using var llEn = _factory.CreateAuthenticatedClient("ll-en", "Landlord");
        using var llVi = _factory.CreateAuthenticatedClient("ll-vi", "Landlord");
        using var admin = _factory.CreateAuthenticatedClient("adm-notif", "Admin");

        await RegisterDeviceAsync(repVi, Guid.NewGuid(), "tok-rep-vi-ok");
        await RegisterDeviceAsync(repVi, Guid.NewGuid(), "tok-rep-vi-stale");
        await RegisterDeviceAsync(repEn, Guid.NewGuid(), "tok-rep-en-ok");
        await RegisterDeviceAsync(llEn, Guid.NewGuid(), "tok-ll-en-ok");
        await RegisterDeviceAsync(llVi, Guid.NewGuid(), "tok-ll-vi-ok");
        await RegisterDeviceAsync(llVi, Guid.NewGuid(), "tok-ll-vi-stale");
        _pushCapture.MarkInvalidToken("tok-rep-vi-stale");
        _pushCapture.MarkInvalidToken("tok-ll-vi-stale");

        var rDismiss = await CreateRoomReportAsync(repVi, "room-en-1", ReportReason.Duplicate, "Duplicate check");
        await ResolveReportOkAsync(admin, rDismiss.Id, ReportResolution.Dismissed, null);

        var dismissPushes = _pushCapture.Drain();
        using var llEnNotifsAfterDismiss = await GetNotificationsJsonAsync(llEn);
        Assert.Multiple(() =>
        {
            Assert.That(dismissPushes, Has.Count.EqualTo(1));
            Assert.That(dismissPushes[0].Tokens, Is.EquivalentTo(new[] { "tok-rep-vi-ok", "tok-rep-vi-stale" }));
            Assert.That(dismissPushes[0].Message.Type, Is.EqualTo(NotificationType.ReportResolved));
            Assert.That(dismissPushes[0].Message.TargetType, Is.EqualTo(NotificationTargetType.Report));
            Assert.That(dismissPushes[0].Message.TargetId, Is.EqualTo(rDismiss.Id));
            Assert.That(dismissPushes[0].Message.Title, Does.Contain("Báo cáo"));
            Assert.That(dismissPushes[0].Message.Body, Does.Contain("bác bỏ"));
            Assert.That(CountDeviceTokens(_factory, "rep-vi", "tok-rep-vi-stale"), Is.EqualTo(0));
            Assert.That(CountDeviceTokens(_factory, "rep-vi", "tok-rep-vi-ok"), Is.EqualTo(1));
            Assert.That(llEnNotifsAfterDismiss.RootElement.GetProperty("items").GetArrayLength(), Is.EqualTo(0));
        });

        var rWarn = await CreateRoomReportAsync(repEn, "room-vi-1", ReportReason.IncorrectInformation, "Wrong electricity rate");
        await ResolveReportOkAsync(admin, rWarn.Id, ReportResolution.ActionTaken, "Please correct electricity price.", ReportEnforcementAction.WarnUser);

        var warnPushes = _pushCapture.Drain();
        var repWarnPush = warnPushes.Single(p => p.Tokens.Contains("tok-rep-en-ok"));
        var llWarnPush = warnPushes.Single(p => p.Tokens.Contains("tok-ll-vi-ok"));
        using var llViNotifs = await GetNotificationsJsonAsync(llVi);
        Assert.Multiple(() =>
        {
            Assert.That(warnPushes, Has.Count.EqualTo(2));
            Assert.That(repWarnPush.Message.Type, Is.EqualTo(NotificationType.ReportResolved));
            Assert.That(repWarnPush.Message.TargetType, Is.EqualTo(NotificationTargetType.Report));
            Assert.That(repWarnPush.Message.TargetId, Is.EqualTo(rWarn.Id));
            Assert.That(repWarnPush.Message.Title, Is.EqualTo("Report reviewed"));
            Assert.That(repWarnPush.Message.Body, Does.Contain("action was taken"));

            Assert.That(llWarnPush.Message.Type, Is.EqualTo(NotificationType.ReportResolved));
            Assert.That(llWarnPush.Message.TargetType, Is.EqualTo(NotificationTargetType.Room));
            Assert.That(llWarnPush.Message.TargetId, Is.EqualTo("room-vi-1"));
            Assert.That(llWarnPush.Message.Title, Is.EqualTo("Cần kiểm tra lại tin đăng"));
            Assert.That(llWarnPush.Message.Body, Does.Contain("Please correct electricity price."));
            Assert.That(CountDeviceTokens(_factory, "ll-vi", "tok-ll-vi-stale"), Is.EqualTo(0));
            Assert.That(llViNotifs.RootElement.GetProperty("items").GetArrayLength(), Is.EqualTo(1));
        });

        var rSuspend1 = await CreateRoomReportAsync(repVi, "room-en-1", ReportReason.Scam, "Deposit scam 1");
        var rSuspend2 = await CreateRoomReportAsync(repEn, "room-en-1", ReportReason.Scam, "Deposit scam 2");

        await ResolveReportOkAsync(admin, rSuspend1.Id, ReportResolution.ActionTaken, "Confirmed deposit scam.", ReportEnforcementAction.SuspendListing);

        var suspend1Pushes = _pushCapture.Drain();
        var repSusp1Push = suspend1Pushes.Single(p => p.Tokens.Contains("tok-rep-vi-ok"));
        var llSusp1Push = suspend1Pushes.Single(p => p.Tokens.Contains("tok-ll-en-ok"));
        Assert.Multiple(() =>
        {
            Assert.That(suspend1Pushes, Has.Count.EqualTo(2));
            Assert.That(repSusp1Push.Message.Type, Is.EqualTo(NotificationType.ReportResolved));
            Assert.That(repSusp1Push.Message.TargetType, Is.EqualTo(NotificationTargetType.Report));
            Assert.That(repSusp1Push.Message.TargetId, Is.EqualTo(rSuspend1.Id));
            Assert.That(repSusp1Push.Message.Body, Does.Contain("biện pháp xử lý"));

            Assert.That(llSusp1Push.Message.Type, Is.EqualTo(NotificationType.ListingSuspended));
            Assert.That(llSusp1Push.Message.TargetType, Is.EqualTo(NotificationTargetType.Room));
            Assert.That(llSusp1Push.Message.TargetId, Is.EqualTo("room-en-1"));
            Assert.That(llSusp1Push.Message.Title, Is.EqualTo("Listing suspended"));
            Assert.That(llSusp1Push.Message.Body, Does.Contain("Sunny Studio Z115").And.Contain("Confirmed deposit scam."));
        });

        await ResolveReportOkAsync(admin, rSuspend2.Id, ReportResolution.ActionTaken, "Already suspended duplicate report.", ReportEnforcementAction.SuspendListing);

        var suspend2Pushes = _pushCapture.Drain();
        using var llEnNotifsAfterSecondSuspend = await GetNotificationsJsonAsync(llEn);
        Assert.Multiple(() =>
        {
            Assert.That(suspend2Pushes, Has.Count.EqualTo(1));
            Assert.That(suspend2Pushes[0].Tokens, Is.EqualTo(new[] { "tok-rep-en-ok" }));
            Assert.That(suspend2Pushes[0].Message.TargetType, Is.EqualTo(NotificationTargetType.Report));
            Assert.That(suspend2Pushes[0].Message.TargetId, Is.EqualTo(rSuspend2.Id));
            Assert.That(llEnNotifsAfterSecondSuspend.RootElement.GetProperty("items").GetArrayLength(), Is.EqualTo(1));
            Assert.That(ReadAuditRows(_factory, "LISTING_SUSPENDED", "room-en-1"), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task ResolveReport_AllSixResolutionPaths_PersistStructuredAuditDetailsWithoutSecretsAndExposeViaAuditEndpoint()
    {
        SeedUser(_factory, "ll-aud", "Landlord", "en", "Audit Landlord");
        SeedUser(_factory, "stu-aud-1", "Student", "en", "Audit Student 1");
        SeedUser(_factory, "stu-aud-2", "Student", "en", "Audit Student 2");
        SeedUser(_factory, "stu-target", "Student", "en", "Audit Target Student");
        SeedUser(_factory, "adm-aud", "Admin", "en", "Audit Admin");

        SeedRoom(_factory, "room-aud-1", "ll-aud", "Audit Room 1", ListingStatus.Available);
        SeedRoom(_factory, "room-aud-2", "ll-aud", "Audit Room 2", ListingStatus.Available);
        SeedRoom(_factory, "room-aud-3", "ll-aud", "Audit Room 3", ListingStatus.Available);

        using var stu1 = _factory.CreateAuthenticatedClient("stu-aud-1", "Student");
        using var stu2 = _factory.CreateAuthenticatedClient("stu-aud-2", "Student");
        using var admin = _factory.CreateAuthenticatedClient("adm-aud", "Admin");

        var rListDismiss = await CreateRoomReportAsync(stu1, "room-aud-1", ReportReason.Duplicate, "Check dup");
        var rListWarn = await CreateRoomReportAsync(stu1, "room-aud-2", ReportReason.IncorrectInformation, "Wrong info");
        var rListSuspend = await CreateRoomReportAsync(stu1, "room-aud-3", ReportReason.Scam, "Scam room");
        var rUserDismiss = await CreateUserReportAsync(stu1, "ll-aud", ReportReason.Spam, "Check spam");
        var rUserWarn = await CreateUserReportAsync(stu2, "ll-aud", ReportReason.Harassment, "Warn user");
        var rUserLock = await CreateUserReportAsync(stu1, "stu-target", ReportReason.FakeProfile, "Lock fake user");

        await ResolveReportOkAsync(admin, rListDismiss.Id, ReportResolution.Dismissed, "Not duplicate");
        await ResolveReportOkAsync(admin, rListWarn.Id, ReportResolution.ActionTaken, "Update listing info", ReportEnforcementAction.WarnUser);
        await ResolveReportOkAsync(admin, rListSuspend.Id, ReportResolution.ActionTaken, "Confirmed scam listing", ReportEnforcementAction.SuspendListing);
        await ResolveReportOkAsync(admin, rUserDismiss.Id, ReportResolution.Dismissed, null);
        await ResolveReportOkAsync(admin, rUserWarn.Id, ReportResolution.ActionTaken, "Keep communication polite", ReportEnforcementAction.WarnUser);
        await ResolveReportOkAsync(admin, rUserLock.Id, ReportResolution.ActionTaken, "Fake account locked", ReportEnforcementAction.LockUser);

        var nonAdminAuditResp = await stu1.GetAsync("/api/admin/audit-logs");
        await AssertProblemAsync(nonAdminAuditResp, HttpStatusCode.Forbidden, ProblemCodes.Forbidden);

        var auditApiResp = await admin.GetAsync("/api/admin/audit-logs?action=REPORT_RESOLVED&pageNumber=1&pageSize=50");
        var auditApiRaw = await auditApiResp.Content.ReadAsStringAsync();
        Assert.That(auditApiResp.StatusCode, Is.EqualTo(HttpStatusCode.OK), auditApiRaw);

        using var auditApiDoc = JsonDocument.Parse(auditApiRaw);
        var apiItems = auditApiDoc.RootElement.GetProperty("items").EnumerateArray().ToList();

        var suspendReportAudit = ReadAuditRows(_factory, "REPORT_RESOLVED", rListSuspend.Id).Single();
        var lockReportAudit = ReadAuditRows(_factory, "REPORT_RESOLVED", rUserLock.Id).Single();
        var warnLandlordAudit = ReadAuditRows(_factory, "USER_WARNED", "ll-aud");
        var suspendRoomAudit = ReadAuditRows(_factory, "LISTING_SUSPENDED", "room-aud-3").Single();
        var lockUserAudit = ReadAuditRows(_factory, "USER_LOCKED", "stu-target").Single();

        using var suspendReportJson = JsonDocument.Parse(suspendReportAudit.DetailsJson);
        using var lockReportJson = JsonDocument.Parse(lockReportAudit.DetailsJson);
        using var lockUserJson = JsonDocument.Parse(lockUserAudit.DetailsJson);

        var allDetails = ReadAllAuditDetails(_factory);
        Assert.Multiple(() =>
        {
            Assert.That(apiItems, Has.Count.EqualTo(6));
            Assert.That(apiItems.All(x => x.GetProperty("userId").GetString() == "adm-aud"), Is.True);
            Assert.That(apiItems.All(x => x.GetProperty("entityType").GetString() == "ListingReport"), Is.True);

            Assert.That(suspendReportAudit.UserId, Is.EqualTo("adm-aud"));
            Assert.That(suspendReportJson.RootElement.GetProperty("targetType").GetString(), Is.EqualTo("Listing"));
            Assert.That(suspendReportJson.RootElement.GetProperty("resolution").GetString(), Is.EqualTo("ActionTaken"));
            Assert.That(suspendReportJson.RootElement.GetProperty("enforcementAction").GetString(), Is.EqualTo("SuspendListing"));
            Assert.That(suspendReportJson.RootElement.GetProperty("didSuspendRoom").GetBoolean(), Is.True);
            Assert.That(suspendReportJson.RootElement.GetProperty("note").GetString(), Is.EqualTo("Confirmed scam listing"));

            Assert.That(lockReportJson.RootElement.GetProperty("targetType").GetString(), Is.EqualTo("User"));
            Assert.That(lockReportJson.RootElement.GetProperty("enforcementAction").GetString(), Is.EqualTo("LockUser"));
            Assert.That(lockReportJson.RootElement.GetProperty("didLockUser").GetBoolean(), Is.True);

            Assert.That(warnLandlordAudit, Has.Count.EqualTo(2));
            Assert.That(suspendRoomAudit.EntityType, Is.EqualTo("Room"));
            Assert.That(lockUserAudit.EntityType, Is.EqualTo("User"));
            Assert.That(lockUserJson.RootElement.GetProperty("reportId").GetString(), Is.EqualTo(rUserLock.Id));
            Assert.That(lockUserJson.RootElement.GetProperty("reason").GetString(), Is.EqualTo("Fake account locked"));

            foreach (var details in allDetails)
            {
                Assert.That(details, Does.Not.Contain("password").IgnoreCase);
                Assert.That(details, Does.Not.Contain("refreshToken").IgnoreCase);
                Assert.That(details, Does.Not.Contain("secret").IgnoreCase);
            }
        });
    }

    [Test]
    public async Task ResolveReport_FullIfMatchHeaderMatrixAndPrecedence_Returns428_412_409AndUpdatesEtag()
    {
        SeedUser(_factory, "ll-etag", "Landlord", "en", "ETag Landlord");
        SeedUser(_factory, "stu-etag", "Student", "en", "ETag Student");
        SeedUser(_factory, "adm-etag", "Admin", "en", "ETag Admin");
        SeedRoom(_factory, "room-etag", "ll-etag", "ETag Concurrency Room", ListingStatus.Available);

        using var student = _factory.CreateAuthenticatedClient("stu-etag", "Student");
        using var admin = _factory.CreateAuthenticatedClient("adm-etag", "Admin");

        var created = await CreateRoomReportAsync(student, "room-etag", ReportReason.Duplicate, "Dup");

        var detailBeforeResp = await admin.GetAsync($"/api/admin/reports/{created.Id}");
        Assert.That(detailBeforeResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(detailBeforeResp.Headers.ETag?.Tag, Is.EqualTo("\"1\""));

        var missingResp = await PostResolveAsync(
            admin,
            created.Id,
            new ResolveReportRequest(ReportResolution.Dismissed, null, null),
            ifMatch: null);
        await AssertProblemAsync(missingResp, HttpStatusCode.PreconditionRequired, ProblemCodes.IfMatchRequired);

        var whitespaceResp = await PostResolveAsync(
            admin,
            created.Id,
            new ResolveReportRequest(ReportResolution.Dismissed, null, null),
            ifMatch: "   ");
        await AssertProblemAsync(whitespaceResp, HttpStatusCode.PreconditionRequired, ProblemCodes.IfMatchRequired);

        foreach (var badIfMatch in new[] { "*", "W/\"1\"", "w/\"1\"", "\"\"", "\"abc\"", "\"0\"", "\"-1\"", "\"+1\"", "\"1,000\"", "\"99\"" })
        {
            var badResp = await PostResolveAsync(
                admin,
                created.Id,
                new ResolveReportRequest(ReportResolution.Dismissed, null, null),
                ifMatch: badIfMatch);
            await AssertProblemAsync(badResp, HttpStatusCode.PreconditionFailed, ProblemCodes.EtagMismatch);
        }

        var resolveResp = await PostResolveAsync(
            admin,
            created.Id,
            new ResolveReportRequest(ReportResolution.Dismissed, null, "Reviewed ok."),
            ifMatch: "\"1\"");
        Assert.That(resolveResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(resolveResp.Headers.ETag?.Tag, Is.EqualTo("\"2\""));

        var detailAfterResp = await admin.GetAsync($"/api/admin/reports/{created.Id}");
        var detailAfter = await detailAfterResp.Content.ReadFromJsonAsync<ReportDetailDto>(ApiResponseReader.JsonOptions);
        Assert.Multiple(() =>
        {
            Assert.That(detailAfterResp.Headers.ETag?.Tag, Is.EqualTo("\"2\""));
            Assert.That(detailAfter!.Version, Is.EqualTo(2));
            Assert.That(detailAfter.Status, Is.EqualTo(ReportStatus.Dismissed));
        });

        var staleOnResolved = await PostResolveAsync(
            admin,
            created.Id,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, "Stale retry"),
            ifMatch: "\"1\"");
        await AssertProblemAsync(staleOnResolved, HttpStatusCode.PreconditionFailed, ProblemCodes.EtagMismatch);

        var matchingOnResolved = await PostResolveAsync(
            admin,
            created.Id,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, "Matching version retry"),
            ifMatch: "\"2\"");
        await AssertProblemAsync(matchingOnResolved, HttpStatusCode.Conflict, ProblemCodes.InvalidStateTransition);
    }

    [Test]
    [CancelAfter(30000)]
    public async Task ResolveReport_FileBackedMultiAdminOpposingActions_ListingSuspendVsDismiss_SingleWinnerAndConsistentSideEffects()
    {
        var raceClock = new MutableTestClock();
        var racePush = new CapturingPushNotificationPort();
        using var fileFactory = CreateFactory(useFileDatabase: true, raceClock, racePush);

        SeedUser(fileFactory, "race-ll", "Landlord", "en", "Race Landlord");
        SeedUser(fileFactory, "race-stu", "Student", "vi", "Race Student");
        SeedUser(fileFactory, "race-adm-1", "Admin", "en", "Admin Suspend");
        SeedUser(fileFactory, "race-adm-2", "Admin", "en", "Admin Dismiss");
        SeedRoom(fileFactory, "race-room", "race-ll", "Opposing Race Test Room", ListingStatus.Available);

        using var student = fileFactory.CreateAuthenticatedClient("race-stu", "Student");
        using var landlord = fileFactory.CreateAuthenticatedClient("race-ll", "Landlord");
        await RegisterDeviceAsync(student, Guid.NewGuid(), "race-stu-tok");
        await RegisterDeviceAsync(landlord, Guid.NewGuid(), "race-ll-tok");

        var created = await CreateRoomReportAsync(student, "race-room", ReportReason.Scam, "Potential scam");

        var tasks = new[]
        {
            SendOpposingResolveAsync(fileFactory, "race-adm-1", created.Id, new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "Suspended by admin 1")),
            SendOpposingResolveAsync(fileFactory, "race-adm-2", created.Id, new ResolveReportRequest(ReportResolution.Dismissed, null, "Dismissed by admin 2")),
            SendOpposingResolveAsync(fileFactory, "race-adm-1", created.Id, new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "Suspended burst 3")),
            SendOpposingResolveAsync(fileFactory, "race-adm-2", created.Id, new ResolveReportRequest(ReportResolution.Dismissed, null, "Dismissed burst 4")),
            SendOpposingResolveAsync(fileFactory, "race-adm-1", created.Id, new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "Suspended burst 5"))
        };

        var responses = await Task.WhenAll(tasks);
        try
        {
            var winners = responses.Where(r => r.StatusCode == HttpStatusCode.OK).ToList();
            var rejected = responses.Where(r => r.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict).ToList();
            Assert.Multiple(() =>
            {
                Assert.That(winners, Has.Count.EqualTo(1));
                Assert.That(rejected, Has.Count.EqualTo(4));
                Assert.That(responses.Any(r => (int)r.StatusCode >= 500), Is.False);
            });

            var winnerDto = await winners.Single().Content.ReadFromJsonAsync<ReportDto>(ApiResponseReader.JsonOptions);
            var pushes = racePush.Drain();
            using var stuNotifs = await GetNotificationsJsonAsync(student);
            using var llNotifs = await GetNotificationsJsonAsync(landlord);
            var publicRoomResp = await fileFactory.Client.GetAsync("/api/rooms/race-room");

            Assert.Multiple(() =>
            {
                Assert.That(ReadAuditRows(fileFactory, "REPORT_RESOLVED", created.Id), Has.Count.EqualTo(1));
                Assert.That(stuNotifs.RootElement.GetProperty("items").GetArrayLength(), Is.EqualTo(1));
                Assert.That(pushes.Count(p => p.Tokens.Contains("race-stu-tok")), Is.EqualTo(1));

                if (winnerDto!.Status == ReportStatus.ActionTaken)
                {
                    Assert.That(winnerDto.EnforcementAction, Is.EqualTo(ReportEnforcementAction.SuspendListing));
                    Assert.That(publicRoomResp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
                    Assert.That(ReadAuditRows(fileFactory, "LISTING_SUSPENDED", "race-room"), Has.Count.EqualTo(1));
                    Assert.That(llNotifs.RootElement.GetProperty("items").GetArrayLength(), Is.EqualTo(1));
                    Assert.That(pushes.Count(p => p.Tokens.Contains("race-ll-tok")), Is.EqualTo(1));
                }
                else
                {
                    Assert.That(winnerDto.Status, Is.EqualTo(ReportStatus.Dismissed));
                    Assert.That(publicRoomResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                    Assert.That(ReadAuditRows(fileFactory, "LISTING_SUSPENDED", "race-room"), Is.Empty);
                    Assert.That(llNotifs.RootElement.GetProperty("items").GetArrayLength(), Is.EqualTo(0));
                    Assert.That(pushes.Count(p => p.Tokens.Contains("race-ll-tok")), Is.EqualTo(0));
                }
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

    [Test]
    [CancelAfter(30000)]
    public async Task ResolveReport_FileBackedMultiAdminOpposingActions_UserLockVsWarn_SingleWinnerAndConsistentSideEffects()
    {
        var raceClock = new MutableTestClock();
        var racePush = new CapturingPushNotificationPort();
        using var fileFactory = CreateFactory(useFileDatabase: true, raceClock, racePush);

        SeedUser(fileFactory, "race-target", "Landlord", "vi", "Race Target");
        SeedUser(fileFactory, "race-stu", "Student", "en", "Race Student");
        SeedUser(fileFactory, "race-adm-lock", "Admin", "en", "Admin Lock");
        SeedUser(fileFactory, "race-adm-warn", "Admin", "en", "Admin Warn");

        using var student = fileFactory.CreateAuthenticatedClient("race-stu", "Student");
        using var target = fileFactory.CreateAuthenticatedClient("race-target", "Landlord");
        using var adminCheck = fileFactory.CreateAuthenticatedClient("race-adm-lock", "Admin");

        await RegisterDeviceAsync(student, Guid.NewGuid(), "u-race-stu-tok");
        await RegisterDeviceAsync(target, Guid.NewGuid(), "u-race-target-tok");

        var created = await CreateUserReportAsync(student, "race-target", ReportReason.Harassment, "Abusive chat");

        var tasks = new[]
        {
            SendOpposingResolveAsync(fileFactory, "race-adm-lock", created.Id, new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.LockUser, "Locked by admin 1")),
            SendOpposingResolveAsync(fileFactory, "race-adm-warn", created.Id, new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, "Warned by admin 2")),
            SendOpposingResolveAsync(fileFactory, "race-adm-lock", created.Id, new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.LockUser, "Locked burst 3")),
            SendOpposingResolveAsync(fileFactory, "race-adm-warn", created.Id, new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, "Warned burst 4"))
        };

        var responses = await Task.WhenAll(tasks);
        try
        {
            var winners = responses.Where(r => r.StatusCode == HttpStatusCode.OK).ToList();
            var rejected = responses.Where(r => r.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict).ToList();
            Assert.Multiple(() =>
            {
                Assert.That(winners, Has.Count.EqualTo(1));
                Assert.That(rejected, Has.Count.EqualTo(3));
                Assert.That(responses.Any(r => (int)r.StatusCode >= 500), Is.False);
            });

            var winnerDto = await winners.Single().Content.ReadFromJsonAsync<ReportDto>(ApiResponseReader.JsonOptions);
            var detailAfter = await GetReportDetailAsync(adminCheck, created.Id);
            var pushes = racePush.Drain();

            Assert.Multiple(() =>
            {
                Assert.That(ReadAuditRows(fileFactory, "REPORT_RESOLVED", created.Id), Has.Count.EqualTo(1));
                Assert.That(pushes.Count(p => p.Tokens.Contains("u-race-stu-tok")), Is.EqualTo(1));
                Assert.That(pushes.Count(p => p.Tokens.Contains("u-race-target-tok")), Is.EqualTo(1));

                if (winnerDto!.EnforcementAction == ReportEnforcementAction.LockUser)
                {
                    Assert.That(detailAfter.TargetUser!.IsLockedByAdmin, Is.True);
                    Assert.That(ReadAuditRows(fileFactory, "USER_LOCKED", "race-target"), Has.Count.EqualTo(1));
                    Assert.That(ReadAuditRows(fileFactory, "USER_WARNED", "race-target"), Is.Empty);
                }
                else
                {
                    Assert.That(winnerDto.EnforcementAction, Is.EqualTo(ReportEnforcementAction.WarnUser));
                    Assert.That(detailAfter.TargetUser!.IsLockedByAdmin, Is.False);
                    Assert.That(ReadAuditRows(fileFactory, "USER_WARNED", "race-target"), Has.Count.EqualTo(1));
                    Assert.That(ReadAuditRows(fileFactory, "USER_LOCKED", "race-target"), Is.Empty);
                }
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

    [Test]
    [CancelAfter(30000)]
    public async Task ResolveReport_ConcurrentTargetRoomOrUserMutation_PreservesAtomicityWithout500()
    {
        var raceClock = new MutableTestClock();
        var racePush = new CapturingPushNotificationPort();
        using var fileFactory = CreateFactory(useFileDatabase: true, raceClock, racePush);

        SeedUser(fileFactory, "cross-ll", "Landlord", "en", "Cross Landlord");
        SeedUser(fileFactory, "cross-stu", "Student", "en", "Cross Student");
        SeedUser(fileFactory, "cross-adm-1", "Admin", "en", "Cross Admin 1");
        SeedUser(fileFactory, "cross-adm-2", "Admin", "en", "Cross Admin 2");
        SeedRoom(fileFactory, "cross-room", "cross-ll", "Cross Concurrency Room", ListingStatus.Available);

        using var student = fileFactory.CreateAuthenticatedClient("cross-stu", "Student");
        using var adminCheck = fileFactory.CreateAuthenticatedClient("cross-adm-1", "Admin");

        var roomReport = await CreateRoomReportAsync(student, "cross-room", ReportReason.Scam, "Cross room race");
        var userReport = await CreateUserReportAsync(student, "cross-ll", ReportReason.Harassment, "Cross user race");

        var roomResolveTask = SendOpposingResolveAsync(
            fileFactory,
            "cross-adm-1",
            roomReport.Id,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "Suspended via report"));
        var landlordMarkRentedTask = Task.Run(async () =>
        {
            using var llClient = fileFactory.CreateAuthenticatedClient("cross-ll", "Landlord");
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/landlord/rooms/cross-room/mark-rented");
            req.Headers.TryAddWithoutValidation("If-Match", "\"1\"");
            return await llClient.SendAsync(req);
        });

        var roomRaceResults = await Task.WhenAll(roomResolveTask, landlordMarkRentedTask);
        try
        {
            Assert.Multiple(() =>
            {
                Assert.That(roomRaceResults.Any(r => (int)r.StatusCode >= 500), Is.False);
                Assert.That(
                    roomRaceResults[1].StatusCode,
                    Is.AnyOf(HttpStatusCode.OK, HttpStatusCode.Conflict, HttpStatusCode.PreconditionFailed));
                Assert.That(roomRaceResults.Any(r => r.StatusCode == HttpStatusCode.OK), Is.True);
            });
            var roomReportDetail = await GetReportDetailAsync(adminCheck, roomReport.Id);

            if (roomRaceResults[0].StatusCode == HttpStatusCode.Conflict)
            {
                await AssertProblemAsync(roomRaceResults[0], HttpStatusCode.Conflict, ProblemCodes.ConcurrencyConflict);
                Assert.Multiple(() =>
                {
                    Assert.That(roomRaceResults[1].StatusCode, Is.EqualTo(HttpStatusCode.OK));
                    Assert.That(roomReportDetail.Status, Is.EqualTo(ReportStatus.Open));
                    Assert.That(roomReportDetail.Version, Is.EqualTo(1));
                    Assert.That(ReadAuditRows(fileFactory, "REPORT_RESOLVED", roomReport.Id), Is.Empty);
                });
            }
            else
            {
                Assert.Multiple(() =>
                {
                    Assert.That(roomRaceResults[0].StatusCode, Is.EqualTo(HttpStatusCode.OK));
                    Assert.That(roomReportDetail.Status, Is.EqualTo(ReportStatus.ActionTaken));
                    Assert.That(roomReportDetail.Listing!.Status, Is.EqualTo(ListingStatus.Suspended));
                });
            }
        }
        finally
        {
            foreach (var r in roomRaceResults)
            {
                r.Dispose();
            }
        }

        var userResolveTask = SendOpposingResolveAsync(
            fileFactory,
            "cross-adm-1",
            userReport.Id,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.LockUser, "Locked via report"));
        var directAdminLockTask = Task.Run(async () =>
        {
            using var adm2 = fileFactory.CreateAuthenticatedClient("cross-adm-2", "Admin");
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/admin/users/cross-ll/lock")
            {
                Content = JsonContent.Create(new ReasonRequest("Locked directly from user management"), options: ApiResponseReader.JsonOptions)
            };
            req.Headers.TryAddWithoutValidation("If-Match", "\"1\"");
            return await adm2.SendAsync(req);
        });

        var userRaceResults = await Task.WhenAll(userResolveTask, directAdminLockTask);
        try
        {
            Assert.Multiple(() =>
            {
                Assert.That(userRaceResults.Any(r => (int)r.StatusCode >= 500), Is.False);
                Assert.That(
                    userRaceResults[1].StatusCode,
                    Is.AnyOf(HttpStatusCode.OK, HttpStatusCode.Conflict, HttpStatusCode.PreconditionFailed));
                Assert.That(userRaceResults.Any(r => r.StatusCode == HttpStatusCode.OK), Is.True);
            });
            var userReportDetail = await GetReportDetailAsync(adminCheck, userReport.Id);

            if (userRaceResults[0].StatusCode == HttpStatusCode.Conflict)
            {
                await AssertProblemAsync(userRaceResults[0], HttpStatusCode.Conflict, ProblemCodes.ConcurrencyConflict);
                Assert.Multiple(() =>
                {
                    Assert.That(userRaceResults[1].StatusCode, Is.EqualTo(HttpStatusCode.OK));
                    Assert.That(userReportDetail.Status, Is.EqualTo(ReportStatus.Open));
                    Assert.That(userReportDetail.Version, Is.EqualTo(1));
                    Assert.That(ReadAuditRows(fileFactory, "REPORT_RESOLVED", userReport.Id), Is.Empty);
                });
            }
            else
            {
                Assert.Multiple(() =>
                {
                    Assert.That(userRaceResults[0].StatusCode, Is.EqualTo(HttpStatusCode.OK));
                    Assert.That(userReportDetail.Status, Is.EqualTo(ReportStatus.ActionTaken));
                    Assert.That(userReportDetail.TargetUser!.IsLockedByAdmin, Is.True);
                });
            }
        }
        finally
        {
            foreach (var r in userRaceResults)
            {
                r.Dispose();
            }
        }
    }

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

    private static Task<HttpResponseMessage> SendOpposingResolveAsync(
        TestApiFactory factory,
        string adminUserId,
        string reportId,
        ResolveReportRequest body) =>
        Task.Run(async () =>
        {
            using var adminClient = factory.CreateAuthenticatedClient(adminUserId, "Admin");
            return await PostResolveAsync(adminClient, reportId, body, ifMatch: "\"1\"");
        });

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

    private static async Task<ReportDto> ResolveReportOkAsync(
        HttpClient adminClient,
        string reportId,
        ReportResolution resolution,
        string? note,
        ReportEnforcementAction? action = null,
        string ifMatch = "\"1\"")
    {
        var resp = await PostResolveAsync(adminClient, reportId, new ResolveReportRequest(resolution, action, note), ifMatch);
        var payload = await resp.Content.ReadAsStringAsync();
        Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK), payload);
        return JsonSerializer.Deserialize<ReportDto>(payload, ApiResponseReader.JsonOptions)!;
    }

    private static async Task<ReportCreatedDto> CreateRoomReportAsync(
        HttpClient client,
        string roomId,
        ReportReason reason,
        string? note)
    {
        var resp = await client.PostAsJsonAsync($"/api/rooms/{roomId}/reports", new CreateReportRequest(reason, note));
        var payload = await resp.Content.ReadAsStringAsync();
        Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.Created), payload);
        return JsonSerializer.Deserialize<ReportCreatedDto>(payload, ApiResponseReader.JsonOptions)!;
    }

    private static async Task<ReportCreatedDto> CreateUserReportAsync(
        HttpClient client,
        string targetUserId,
        ReportReason reason,
        string? note,
        string? conversationId = null)
    {
        var resp = await client.PostAsJsonAsync($"/api/users/{targetUserId}/reports", new CreateReportRequest(reason, note, conversationId));
        var payload = await resp.Content.ReadAsStringAsync();
        Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.Created), payload);
        return JsonSerializer.Deserialize<ReportCreatedDto>(payload, ApiResponseReader.JsonOptions)!;
    }

    private static async Task<PagedResult<ReportDto>> GetPagedReportsAsync(HttpClient adminClient, string url)
    {
        var resp = await adminClient.GetAsync(url);
        var payload = await resp.Content.ReadAsStringAsync();
        Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK), payload);
        return JsonSerializer.Deserialize<PagedResult<ReportDto>>(payload, ApiResponseReader.JsonOptions)!;
    }

    private static async Task<ReportDetailDto> GetReportDetailAsync(HttpClient adminClient, string reportId)
    {
        var resp = await adminClient.GetAsync($"/api/admin/reports/{reportId}");
        var payload = await resp.Content.ReadAsStringAsync();
        Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK), payload);
        return JsonSerializer.Deserialize<ReportDetailDto>(payload, ApiResponseReader.JsonOptions)!;
    }

    private static async Task RegisterDeviceAsync(HttpClient client, Guid installationId, string pushToken)
    {
        var resp = await client.PutAsJsonAsync(
            $"/api/me/devices/{installationId}",
            new RegisterDeviceRequest(pushToken, DevicePlatform.Android));
        Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), await resp.Content.ReadAsStringAsync());
    }

    private static async Task<JsonDocument> GetNotificationsJsonAsync(HttpClient client)
    {
        var resp = await client.GetAsync("/api/me/notifications");
        var payload = await resp.Content.ReadAsStringAsync();
        Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK), payload);
        return JsonDocument.Parse(payload);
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

    private static void SeedUser(
        TestApiFactory factory,
        string id,
        string role,
        string preferredLanguage,
        string fullName,
        string passwordHash = "hash",
        string? ssoSubjectId = null,
        DateTime? lockoutEndUtc = null)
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
                @id, @email, @normalizedEmail, @fullName, @passwordHash, @role, 'Local',
                @ssoSubjectId, @phone, NULL, 1, 0,
                @lockoutEndUtc, @now, @now, 'ICTU', @lang, 1
            );
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@email", email);
        cmd.Parameters.AddWithValue("@normalizedEmail", email.ToLowerInvariant());
        cmd.Parameters.AddWithValue("@fullName", fullName);
        cmd.Parameters.AddWithValue("@passwordHash", passwordHash);
        cmd.Parameters.AddWithValue("@role", role);
        cmd.Parameters.AddWithValue("@ssoSubjectId", (object?)ssoSubjectId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@phone", role == "Landlord" ? "0912345678" : (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@lockoutEndUtc", lockoutEndUtc.HasValue ? lockoutEndUtc.Value.ToString("O", CultureInfo.InvariantCulture) : DBNull.Value);
        cmd.Parameters.AddWithValue("@now", now);
        cmd.Parameters.AddWithValue("@lang", preferredLanguage);
        cmd.ExecuteNonQuery();
    }

    private static void SeedRoom(
        TestApiFactory factory,
        string id,
        string landlordId,
        string title,
        ListingStatus status)
    {
        var now = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        var isLive = status is ListingStatus.Available or ListingStatus.Rented or ListingStatus.Unpublished;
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
                NULL, @status, NULL, 0, @verified, @verifiedAt,
                @verifiedBy, @publishedAt, @now, @now, 1
            );
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@landlordId", landlordId);
        cmd.Parameters.AddWithValue("@title", title);
        cmd.Parameters.AddWithValue("@status", status.ToString());
        cmd.Parameters.AddWithValue("@verified", isLive ? 1 : 0);
        cmd.Parameters.AddWithValue("@verifiedAt", isLive ? now : (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@verifiedBy", isLive ? "seed-admin" : (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@publishedAt", isLive ? now : (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@now", now);
        cmd.ExecuteNonQuery();
    }

    private static void SeedPhoto(
        TestApiFactory factory,
        string id,
        string roomId,
        string uploadedByUserId,
        string thumbPath,
        int sortOrder)
    {
        var now = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        using var lease = factory.OpenDatabaseConnection();
        using var cmd = lease.Connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO RoomPhotos (
                Id, RoomId, UploadedByUserId, Kind, ContentType, SizeBytes, Width, Height,
                OriginalPath, MediumPath, ThumbPath, SortOrder, CreatedAtUtc, AttachedAtUtc
            ) VALUES (
                @id, @roomId, @uploadedBy, 'Standard', 'image/jpeg', 1024, 800, 600,
                @thumbPath, @thumbPath, @thumbPath, @sortOrder, @now, @now
            );
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@roomId", roomId);
        cmd.Parameters.AddWithValue("@uploadedBy", uploadedByUserId);
        cmd.Parameters.AddWithValue("@thumbPath", thumbPath);
        cmd.Parameters.AddWithValue("@sortOrder", sortOrder);
        cmd.Parameters.AddWithValue("@now", now);
        cmd.ExecuteNonQuery();
    }

    private static void SeedConversation(
        TestApiFactory factory,
        string id,
        string roomId,
        string studentId,
        string landlordId,
        DateTime createdAtUtc)
    {
        using var lease = factory.OpenDatabaseConnection();
        using var cmd = lease.Connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Conversations (Id, RoomId, StudentId, LandlordId, CreatedAtUtc)
            VALUES (@id, @roomId, @studentId, @landlordId, @now);
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@roomId", roomId);
        cmd.Parameters.AddWithValue("@studentId", studentId);
        cmd.Parameters.AddWithValue("@landlordId", landlordId);
        cmd.Parameters.AddWithValue("@now", createdAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    private static void SeedMessage(
        TestApiFactory factory,
        string id,
        string conversationId,
        string senderId,
        string body,
        DateTime sentAtUtc)
    {
        using var lease = factory.OpenDatabaseConnection();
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

    private static void SeedOpenUserReportDirectly(
        TestApiFactory factory,
        string id,
        string targetUserId,
        string reporterUserId,
        DateTime createdAtUtc)
    {
        using var lease = factory.OpenDatabaseConnection();
        using var cmd = lease.Connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO ListingReports (Id, TargetType, RoomId, TargetUserId, ReporterUserId, Reason, Note, Status, CreatedAtUtc, Version)
            VALUES (@id, 'User', NULL, @targetUserId, @reporterId, 'Harassment', 'Direct seed', 'Open', @now, 1);
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@targetUserId", targetUserId);
        cmd.Parameters.AddWithValue("@reporterId", reporterUserId);
        cmd.Parameters.AddWithValue("@now", createdAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    private static IReadOnlyList<AuditRow> ReadAuditRows(TestApiFactory factory, string action, string entityId)
    {
        var rows = new List<AuditRow>();
        using var lease = factory.OpenDatabaseConnection();
        using var cmd = lease.Connection.CreateCommand();
        cmd.CommandText = """
            SELECT UserId, EntityType, EntityId, COALESCE(DetailsJson, '{}')
            FROM AuditLogs
            WHERE Action = @action AND EntityId = @entityId;
            """;
        cmd.Parameters.AddWithValue("@action", action);
        cmd.Parameters.AddWithValue("@entityId", entityId);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new AuditRow(
                reader.IsDBNull(0) ? string.Empty : reader.GetString(0),
                reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                reader.GetString(3)));
        }

        return rows;
    }

    private static IReadOnlyList<string> ReadAllAuditDetails(TestApiFactory factory)
    {
        var list = new List<string>();
        using var lease = factory.OpenDatabaseConnection();
        using var cmd = lease.Connection.CreateCommand();
        cmd.CommandText = "SELECT COALESCE(DetailsJson, '') FROM AuditLogs;";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(reader.GetString(0));
        }

        return list;
    }

    private static int CountDeviceTokens(TestApiFactory factory, string userId, string pushToken)
    {
        using var lease = factory.OpenDatabaseConnection();
        using var cmd = lease.Connection.CreateCommand();
        cmd.CommandText = "SELECT COUNT(1) FROM DeviceRegistrations WHERE UserId = @userId AND PushToken = @token;";
        cmd.Parameters.AddWithValue("@userId", userId);
        cmd.Parameters.AddWithValue("@token", pushToken);
        return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private sealed record AuditRow(string UserId, string EntityType, string EntityId, string DetailsJson);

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
