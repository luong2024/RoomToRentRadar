using System.Globalization;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Client.Adapters;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Mocks;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadar.Services.Notifications.Core;
using RoomToRentRadarUnitTests.TestInfrastructure;

namespace RoomToRentRadarUnitTests.ClientAdapters.Gateways;

/// <summary>
/// T18.4 / US18 — Full-stack Client-to-API E2E integration tests wiring real MAUI PageModels
/// (<see cref="ReportListingPageModel"/>, <see cref="NotificationsPageModel"/>, <see cref="MyReportsPageModel"/>)
/// and real HTTP gateways (<see cref="IReportGateway"/>, <see cref="INotificationGateway"/>, <see cref="IAdminGateway"/>)
/// against the real ASP.NET Core API + SQLite database, plus <see cref="MockReportGateway"/> vs Real API parity.
/// </summary>
[TestFixture]
public class UserReportsClientApiFlowTests
{
    private const string Password = "StrongPass123";
    private const string AdminEmail = "admin@roomtorentradar.local";
    private const string AdminPassword = "Admin@12345";
    private static readonly Uri ApiBase = new("http://10.0.2.2:5000");

    private TestApiFactory _factory = null!;
    private readonly List<ServiceProvider> _providers = [];

    [SetUp]
    public void SetUp()
    {
        LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("en-US"));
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
        LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("en-US"));
        foreach (var provider in _providers)
        {
            provider.Dispose();
        }

        _providers.Clear();
        _factory.Dispose();
    }

    [Test]
    [CancelAfter(30000)]
    public async Task UserReport_AdminResolve_NotificationDeepLink_AndMyReportsFlow_WorksEndToEndAcrossClientAndRealApi()
    {
        // US18 AC1–AC4 / UC-19 / UC-26 / UC-42 / US15: end-to-end client PageModel stack against real API + SQLite.
        var landlord = await RegisterAndSignInAsync("flow-ll@example.com", "Landlord", "Nguyễn Chủ Trọ");
        var student = await RegisterAndSignInAsync("flow-stu@example.com", "Student", "Sinh Viên Một");
        var admin = await SignInAdminAsync();

        var capturedRoutes = new List<string>();
        var navigation = Substitute.For<INavigationService>();
        navigation.GoToAsync(Arg.Do<string>(route => capturedRoutes.Add(route)), Arg.Any<IDictionary<string, object>?>())
            .Returns(Task.CompletedTask);
        var campusSelection = Substitute.For<ICampusSelectionService>();
        campusSelection.SelectedCampusId.Returns("ICTU");
        var badgeService = Substitute.For<INotificationBadgeService>();

        // 1. Student opens SCR-ROOM-04 in User mode and submits a Harassment report against the landlord.
        using var reportVm = new ReportListingPageModel(student.Reports, student.Session, navigation)
        {
            TargetTypeParam = "User",
            UserId = landlord.UserId,
            TargetName = "Nguyễn Chủ Trọ",
            TargetRole = "Landlord"
        };

        await reportVm.InitializeAsync();
        Assert.Multiple(() =>
        {
            Assert.That(reportVm.IsUserTarget, Is.True);
            Assert.That(reportVm.IsFormVisible, Is.True);
            Assert.That(reportVm.HasTargetSummary, Is.True);
            Assert.That(reportVm.TargetDisplayName, Is.EqualTo("Nguyễn Chủ Trọ"));
        });

        reportVm.SelectReason(reportVm.Reasons.Single(r => r.Reason == ReportReason.Harassment));
        reportVm.Note = "Repeated abusive messages in chat.";
        await reportVm.SubmitAsync();

        Assert.Multiple(() =>
        {
            Assert.That(reportVm.IsSubmitted, Is.True);
            Assert.That(reportVm.CreatedReport, Is.Not.Null);
            Assert.That(reportVm.CreatedReport!.Status, Is.EqualTo(ReportStatus.Open));
        });

        var createdReportId = reportVm.CreatedReport!.Id;

        // 2. Tap "View my reports" CTA -> deep-links to my-reports?reportId={createdReportId}.
        await reportVm.ViewMyReportsCommand.ExecuteAsync(null);
        Assert.That(capturedRoutes.Last(), Is.EqualTo($"my-reports?reportId={createdReportId}"));

        // 3. Open SCR-ACC-04 (MyReportsPageModel) against real API -> card is highlighted and Open without Admin response box.
        var myReportsOpenVm = new MyReportsPageModel(student.Reports, navigation, campusSelection)
        {
            HighlightedReportId = ExtractQueryParam(capturedRoutes.Last(), "reportId")
        };
        await myReportsOpenVm.AppearAsync();

        Assert.Multiple(() =>
        {
            Assert.That(myReportsOpenVm.State, Is.EqualTo(ViewState.Content));
            Assert.That(myReportsOpenVm.Reports, Has.Count.EqualTo(1));
            Assert.That(myReportsOpenVm.Reports[0].Id, Is.EqualTo(createdReportId));
            Assert.That(myReportsOpenVm.Reports[0].IsHighlighted, Is.True);
            Assert.That(myReportsOpenVm.Reports[0].Status, Is.EqualTo(ReportStatus.Open));
            Assert.That(myReportsOpenVm.Reports[0].TargetSummary, Is.EqualTo("Nguyễn Chủ Trọ"));
            Assert.That(myReportsOpenVm.Reports[0].ShowAdminResponseBox, Is.False);
            Assert.That(myReportsOpenVm.Reports[0].CanOpenListing, Is.False);
        });

        // 4. Admin resolves the user report via real IAdminGateway (ActionTaken without lock).
        var resolved = await admin.Admin.ResolveReportAsync(
            createdReportId,
            new ResolveReportRequest(
                ReportResolution.ActionTaken,
                "Formal warning issued to landlord.",
                SuspendListing: false,
                LockUser: false));
        Assert.That(resolved.Status, Is.EqualTo(ReportStatus.ActionTaken));

        // 5. Student opens SCR-NOTI-01 (NotificationsPageModel) backed by real HttpNotificationGateway and taps ReportResolved notification.
        var notificationsVm = new NotificationsPageModel(student.Notifications, badgeService, navigation, campusSelection);
        await notificationsVm.AppearAsync();

        var reportNotificationRow = notificationsVm.Groups
            .SelectMany(g => g)
            .Single(row => row.Type == NotificationType.ReportResolved);

        Assert.Multiple(() =>
        {
            Assert.That(reportNotificationRow.IsRead, Is.False);
            Assert.That(reportNotificationRow.TargetType, Is.EqualTo(NotificationTargetType.Report));
            Assert.That(reportNotificationRow.TargetId, Is.EqualTo(createdReportId));
        });

        await notificationsVm.OpenNotificationCommand.ExecuteAsync(reportNotificationRow);
        var deepLinkRoute = capturedRoutes.Last();
        Assert.Multiple(() =>
        {
            Assert.That(reportNotificationRow.IsRead, Is.True);
            Assert.That(deepLinkRoute, Is.EqualTo($"my-reports?reportId={createdReportId}"));
        });

        // 6. Follow deep-link back into MyReportsPageModel -> now shows ActionTaken + Admin resolution note + filters + live VI switch.
        var myReportsResolvedVm = new MyReportsPageModel(student.Reports, navigation, campusSelection)
        {
            HighlightedReportId = ExtractQueryParam(deepLinkRoute, "reportId")
        };
        await myReportsResolvedVm.AppearAsync();

        var actionTakenChip = myReportsResolvedVm.StatusFilters.Single(c => c.Status == ReportStatus.ActionTaken);
        await myReportsResolvedVm.SelectStatusFilterCommand.ExecuteAsync(actionTakenChip);
        var userChip = myReportsResolvedVm.TypeFilters.Single(c => c.TargetType == ReportTargetType.User);
        await myReportsResolvedVm.SelectTypeFilterCommand.ExecuteAsync(userChip);

        Assert.Multiple(() =>
        {
            Assert.That(myReportsResolvedVm.State, Is.EqualTo(ViewState.Content));
            Assert.That(myReportsResolvedVm.Reports, Has.Count.EqualTo(1));
            Assert.That(myReportsResolvedVm.Reports[0].Id, Is.EqualTo(createdReportId));
            Assert.That(myReportsResolvedVm.Reports[0].IsHighlighted, Is.True);
            Assert.That(myReportsResolvedVm.Reports[0].Status, Is.EqualTo(ReportStatus.ActionTaken));
            Assert.That(myReportsResolvedVm.Reports[0].ShowAdminResponseBox, Is.True);
            Assert.That(myReportsResolvedVm.Reports[0].ResolutionNote, Is.EqualTo("Formal warning issued to landlord."));
        });

        LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("vi-VN"));
        Assert.Multiple(() =>
        {
            Assert.That(myReportsResolvedVm.TitleText, Is.EqualTo("Báo cáo của tôi"));
            Assert.That(myReportsResolvedVm.Reports[0].StatusLabel, Is.EqualTo("Đã xử lý"));
            Assert.That(myReportsResolvedVm.Reports[0].AdminResponseHeadingText, Is.EqualTo("Phản hồi từ Quản trị viên"));
        });
    }

    [Test]
    [CancelAfter(30000)]
    public async Task MyReportsPageModel_OtherStudentAndReportedTarget_EnforcesAntiIdorAndDuplicateErrorLocalizationAgainstRealApi()
    {
        // US18 AC2–AC3 / BR-RPT-02 / BR-RPT-07 / US15: anti-IDOR in MyReportsPageModel and 409 mapping in ReportListingPageModel against real API.
        var targetLandlord = await RegisterAndSignInAsync("idor-ll@example.com", "Landlord", "Chủ Trọ Bị Báo Cáo");
        var student1 = await RegisterAndSignInAsync("idor-stu1@example.com", "Student", "Sinh Viên 1");
        var student2 = await RegisterAndSignInAsync("idor-stu2@example.com", "Student", "Sinh Viên 2");
        var navigation = Substitute.For<INavigationService>();

        // Student 1 files an Open User report against targetLandlord.
        await student1.Reports.ReportUserAsync(
            targetLandlord.UserId,
            new CreateReportRequest(ReportReason.Scam, "Asked for upfront fee"));

        // Neither student2 nor targetLandlord sees student1's report in MyReportsPageModel.
        var student2MyReports = new MyReportsPageModel(student2.Reports, navigation);
        var landlordMyReports = new MyReportsPageModel(targetLandlord.Reports, navigation);

        await student2MyReports.AppearAsync();
        await landlordMyReports.AppearAsync();

        Assert.Multiple(() =>
        {
            Assert.That(student2MyReports.State, Is.EqualTo(ViewState.Empty));
            Assert.That(student2MyReports.Reports, Is.Empty);
            Assert.That(landlordMyReports.State, Is.EqualTo(ViewState.Empty));
            Assert.That(landlordMyReports.Reports, Is.Empty);
        });

        // Student 1 attempting a duplicate Open user report via ReportListingPageModel hits real 409 ALREADY_REPORTED and localizes cleanly.
        using var dupVm = new ReportListingPageModel(student1.Reports, student1.Session, navigation)
        {
            TargetTypeParam = "User",
            UserId = targetLandlord.UserId,
            TargetName = "Chủ Trọ Bị Báo Cáo",
            TargetRole = "Landlord"
        };
        await dupVm.InitializeAsync();
        dupVm.SelectReason(dupVm.Reasons.Single(r => r.Reason == ReportReason.Harassment));
        await dupVm.SubmitAsync();

        Assert.Multiple(() =>
        {
            Assert.That(dupVm.IsSubmitted, Is.False);
            Assert.That(dupVm.HasSubmitError, Is.True);
            Assert.That(dupVm.SubmitErrorMessage, Is.EqualTo("You have already reported this user."));
        });

        LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("vi-VN"));
        Assert.That(dupVm.SubmitErrorMessage, Is.EqualTo("Bạn đã báo cáo người dùng này."));
    }

    [Test]
    [CancelAfter(30000)]
    public async Task MockVsRealApiParity_ReportUserAndListMyReports_MatchesStatusErrorCodesAndOrdering()
    {
        // Contract parity between Debug-only MockReportGateway and Real ASP.NET Core API for US18 operations.
        var targetLandlord = await RegisterAndSignInAsync("par-ll@example.com", "Landlord", "Parity Landlord");
        var student1 = await RegisterAndSignInAsync("par-stu1@example.com", "Student", "Parity Student 1");
        var student2 = await RegisterAndSignInAsync("par-stu2@example.com", "Student", "Parity Student 2");
        var admin = await SignInAdminAsync();
        var adminId = (await admin.Session.GetCachedUserProfileAsync())!.Id;
        var roomId = SeedAvailableRoom("room-parity-1", targetLandlord.UserId, "Phòng trọ Parity gần ICTU");

        var mockSession = new InMemorySessionStore();
        var mockClock = new DateTime(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc);
        var mockGateway = new MockReportGateway(
            mockSession,
            () => mockClock,
            knownRoomIds: new HashSet<string>(StringComparer.Ordinal) { roomId },
            knownUserIds: new HashSet<string>(StringComparer.Ordinal) { targetLandlord.UserId, student1.UserId, student2.UserId, adminId },
            adminUserIds: new HashSet<string>(StringComparer.Ordinal) { adminId });

        await mockSession.SaveSessionAsync(student1.Tokens);

        // 1. Error parity matrix (self-report, admin target, listing-only reason, missing user, Other without note).
        await AssertErrorParityAsync(
            () => student1.Reports.ReportUserAsync(student1.UserId, new CreateReportRequest(ReportReason.Harassment, null)),
            () => mockGateway.ReportUserAsync(student1.UserId, new CreateReportRequest(ReportReason.Harassment, null)),
            HttpStatusCode.BadRequest,
            ProblemCodes.ValidationFailed);

        await AssertErrorParityAsync(
            () => student1.Reports.ReportUserAsync(adminId, new CreateReportRequest(ReportReason.Scam, null)),
            () => mockGateway.ReportUserAsync(adminId, new CreateReportRequest(ReportReason.Scam, null)),
            HttpStatusCode.BadRequest,
            ProblemCodes.ValidationFailed);

        await AssertErrorParityAsync(
            () => student1.Reports.ReportUserAsync(targetLandlord.UserId, new CreateReportRequest(ReportReason.AlreadyRented, null)),
            () => mockGateway.ReportUserAsync(targetLandlord.UserId, new CreateReportRequest(ReportReason.AlreadyRented, null)),
            HttpStatusCode.BadRequest,
            ProblemCodes.ValidationFailed);

        await AssertErrorParityAsync(
            () => student1.Reports.ReportUserAsync("missing-parity-user", new CreateReportRequest(ReportReason.Spam, null)),
            () => mockGateway.ReportUserAsync("missing-parity-user", new CreateReportRequest(ReportReason.Spam, null)),
            HttpStatusCode.NotFound,
            ProblemCodes.NotFound);

        await AssertErrorParityAsync(
            () => student1.Reports.ReportUserAsync(targetLandlord.UserId, new CreateReportRequest(ReportReason.Other, "   ")),
            () => mockGateway.ReportUserAsync(targetLandlord.UserId, new CreateReportRequest(ReportReason.Other, "   ")),
            HttpStatusCode.BadRequest,
            ProblemCodes.ValidationFailed);

        // 2. Submit Listing report, then User report -> verify duplicate 409 parity & ListMyReports ordering/filtering parity.
        var realRoom = await student1.Reports.ReportRoomAsync(roomId, new CreateReportRequest(ReportReason.Scam, "Room scam"));
        var mockRoom = await mockGateway.ReportRoomAsync(roomId, new CreateReportRequest(ReportReason.Scam, "Room scam"));

        await Task.Delay(25); // Ensure real API timestamps differ cleanly between listing & user report.
        mockClock = mockClock.AddMinutes(1);

        var realUser = await student1.Reports.ReportUserAsync(targetLandlord.UserId, new CreateReportRequest(ReportReason.Harassment, "User abuse"));
        var mockUser = await mockGateway.ReportUserAsync(targetLandlord.UserId, new CreateReportRequest(ReportReason.Harassment, "User abuse"));

        await AssertErrorParityAsync(
            () => student1.Reports.ReportUserAsync(targetLandlord.UserId, new CreateReportRequest(ReportReason.Spam, null)),
            () => mockGateway.ReportUserAsync(targetLandlord.UserId, new CreateReportRequest(ReportReason.Spam, null)),
            HttpStatusCode.Conflict,
            ProblemCodes.AlreadyReported);

        var realAll = await student1.Reports.ListMyReportsAsync();
        var mockAll = await mockGateway.ListMyReportsAsync();
        var realUsersOnly = await student1.Reports.ListMyReportsAsync(targetType: ReportTargetType.User);
        var mockUsersOnly = await mockGateway.ListMyReportsAsync(targetType: ReportTargetType.User);

        // Ownership parity: student2 sees 0 reports in both real API and mock.
        await mockSession.SaveSessionAsync(student2.Tokens);
        var realStu2 = await student2.Reports.ListMyReportsAsync();
        var mockStu2 = await mockGateway.ListMyReportsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(realRoom.Status, Is.EqualTo(mockRoom.Status));
            Assert.That(realUser.Status, Is.EqualTo(mockUser.Status));

            Assert.That(realAll.TotalCount, Is.EqualTo(mockAll.TotalCount).And.EqualTo(2));
            Assert.That(realAll.Items.Select(x => x.TargetType).ToArray(), Is.EqualTo(mockAll.Items.Select(x => x.TargetType).ToArray()));
            Assert.That(realAll.Items.Select(x => x.TargetType).ToArray(), Is.EqualTo(new[] { ReportTargetType.User, ReportTargetType.Listing }));
            Assert.That(realAll.Items.Select(x => x.Reason).ToArray(), Is.EqualTo(mockAll.Items.Select(x => x.Reason).ToArray()));
            Assert.That(realAll.Items.Select(x => x.Status).ToArray(), Is.EqualTo(mockAll.Items.Select(x => x.Status).ToArray()));

            Assert.That(realUsersOnly.TotalCount, Is.EqualTo(mockUsersOnly.TotalCount).And.EqualTo(1));
            Assert.That(realUsersOnly.Items[0].TargetId, Is.EqualTo(mockUsersOnly.Items[0].TargetId).And.EqualTo(targetLandlord.UserId));

            Assert.That(realStu2.TotalCount, Is.EqualTo(mockStu2.TotalCount).And.EqualTo(0));
        });
    }

    // ----------------------------------------------------------------- helpers

    private ClientBundle CreateClientBundle()
    {
        var session = new InMemorySessionStore();
        var services = new ServiceCollection();
        services.AddSingleton<ISessionStore>(session);
        services.ConfigureHttpClientDefaults(builder =>
            builder.ConfigurePrimaryHttpMessageHandler(() => _factory.WebApp.Server.CreateHandler()));
        services.AddClientAdapters(new ApiOptions { BaseUrl = ApiBase });

        var provider = services.BuildServiceProvider();
        _providers.Add(provider);

        return new ClientBundle(
            session,
            provider.GetRequiredService<IAuthGateway>(),
            provider.GetRequiredService<IReportGateway>(),
            provider.GetRequiredService<IAdminGateway>(),
            provider.GetRequiredService<INotificationGateway>());
    }

    private async Task<SignedInBundle> RegisterAndSignInAsync(string email, string role, string fullName)
    {
        var bundle = CreateClientBundle();
        var phone = role == "Landlord" ? "0912345678" : null;
        await bundle.Auth.RegisterAsync(new RegisterUserRequest(
            email, Password, fullName, role, phone, AcceptedTerms: true, TermsVersion: "1.0"));
        var tokens = await bundle.Auth.VerifyEmailAsync(new VerifyEmailRequest(email, _factory.EmailCapture.GetRequiredOtp(email)));
        await bundle.Session.SaveSessionAsync(tokens);
        return new SignedInBundle(tokens.User.Id, tokens, bundle.Session, bundle.Reports, bundle.Admin, bundle.Notifications);
    }

    private async Task<ClientBundle> SignInAdminAsync()
    {
        var bundle = CreateClientBundle();
        var tokens = await bundle.Auth.LoginAsync(new LoginRequest(AdminEmail, AdminPassword));
        await bundle.Session.SaveSessionAsync(tokens);
        return bundle;
    }

    private string SeedAvailableRoom(string id, string landlordId, string title)
    {
        var now = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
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
                NULL, 'Available', NULL, 0, 1, @now,
                'seed-admin', @now, @now, @now, 1
            );
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@landlordId", landlordId);
        cmd.Parameters.AddWithValue("@title", title);
        cmd.Parameters.AddWithValue("@now", now);
        cmd.ExecuteNonQuery();
        return id;
    }

    private static async Task AssertErrorParityAsync(
        AsyncTestDelegate realAction,
        AsyncTestDelegate mockAction,
        HttpStatusCode expectedStatus,
        string expectedErrorCode)
    {
        ApiException? realEx = null;
        ApiException? mockEx = null;

        try { await realAction(); }
        catch (ApiException ex) { realEx = ex; }

        try { await mockAction(); }
        catch (ApiException ex) { mockEx = ex; }

        Assert.Multiple(() =>
        {
            Assert.That(realEx, Is.Not.Null, "Real API should have thrown ApiException.");
            Assert.That(mockEx, Is.Not.Null, "MockReportGateway should have thrown ApiException.");
            Assert.That(realEx!.StatusCode, Is.EqualTo(expectedStatus));
            Assert.That(mockEx!.StatusCode, Is.EqualTo(expectedStatus));
            Assert.That(realEx.ErrorCode, Is.EqualTo(expectedErrorCode));
            Assert.That(mockEx.ErrorCode, Is.EqualTo(expectedErrorCode));
        });
    }

    private static string ExtractQueryParam(string route, string key)
    {
        var qIndex = route.IndexOf('?', StringComparison.Ordinal);
        if (qIndex < 0)
        {
            return string.Empty;
        }

        foreach (var pair in route[(qIndex + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            if (parts.Length == 2 && string.Equals(parts[0], key, StringComparison.Ordinal))
            {
                return Uri.UnescapeDataString(parts[1]);
            }
        }

        return string.Empty;
    }

    private sealed record ClientBundle(
        InMemorySessionStore Session,
        IAuthGateway Auth,
        IReportGateway Reports,
        IAdminGateway Admin,
        INotificationGateway Notifications);

    private sealed record SignedInBundle(
        string UserId,
        RoomToRentRadar.Ports.Contracts.Responses.Auth.AuthTokensDto Tokens,
        InMemorySessionStore Session,
        IReportGateway Reports,
        IAdminGateway Admin,
        INotificationGateway Notifications);
}
