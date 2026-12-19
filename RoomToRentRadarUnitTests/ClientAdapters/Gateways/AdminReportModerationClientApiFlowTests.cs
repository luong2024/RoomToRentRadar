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
using RoomToRentRadar.Ports.Contracts.Requests.Chat;
using RoomToRentRadar.Ports.Contracts.Requests.Profile;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Chat.Core;
using RoomToRentRadar.Services.Device.Core;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadar.Services.Notifications.Core;
using RoomToRentRadarUnitTests.TestInfrastructure;

namespace RoomToRentRadarUnitTests.ClientAdapters.Gateways;

[TestFixture]
public class AdminReportModerationClientApiFlowTests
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
    public async Task ChatToReportUser_AdminQueueThreeWayFilter_ChatSnippetInspection_LockUser_AndNotificationsFlow()
    {
        var landlord = await RegisterAndSignInAsync("e2e-chat-ll@example.com", "Landlord", "Nguyễn Chủ Trọ");
        var student = await RegisterAndSignInAsync("e2e-chat-stu@example.com", "Student", "Trần Sinh Viên");
        var admin = await SignInAdminAsync();
        var roomId = SeedAvailableRoom("room-e2e-chat-1", landlord.UserId, "Phòng trọ Quyết Thắng");

        var studentNavRoutes = new List<string>();
        var studentNavigation = CreateNavigationMock(studentNavRoutes);
        var adminNavRoutes = new List<string>();
        var adminNavigation = CreateNavigationMock(adminNavRoutes);
        var adminDeviceActions = Substitute.For<IDeviceActions>();
        var campusSelection = Substitute.For<ICampusSelectionService>();
        campusSelection.SelectedCampusId.Returns("ICTU");
        var badgeService = Substitute.For<INotificationBadgeService>();

        var realtime = Substitute.For<IChatRealtimeCoordinator>();
        realtime.GetCurrentUserIdAsync(Arg.Any<CancellationToken>()).Returns(student.UserId);
        var unreadState = Substitute.For<IChatUnreadState>();

        var chatVm = new ChatConversationPageModel(student.Chat, realtime, unreadState, studentNavigation)
        {
            RoomId = roomId
        };
        await chatVm.AppearAsync();

        chatVm.DraftText = "Hi, can I visit the room this afternoon?";
        await chatVm.SendCommand.ExecuteAsync(null);
        await landlord.Chat.SendMessageAsync(
            chatVm.ConversationId,
            new SendMessageRequest(Guid.NewGuid().ToString("N"), "Transfer 2 million deposit first or stop wasting my time!"));

        Assert.That(chatVm.CanReportUser, Is.True);
        await chatVm.ReportUserCommand.ExecuteAsync(null);

        var reportRoute = studentNavRoutes.Last();
        var parsedConversationId = ExtractQueryParam(reportRoute, "conversationId");
        Assert.That(parsedConversationId, Is.EqualTo(chatVm.ConversationId));

        using var reportVm = new ReportListingPageModel(student.Reports, student.Session, studentNavigation)
        {
            TargetTypeParam = ExtractQueryParam(reportRoute, "targetType"),
            UserId = ExtractQueryParam(reportRoute, "userId"),
            TargetName = ExtractQueryParam(reportRoute, "targetName"),
            TargetRole = ExtractQueryParam(reportRoute, "targetRole"),
            ConversationId = parsedConversationId
        };
        await reportVm.InitializeAsync();
        Assert.Multiple(() =>
        {
            Assert.That(reportVm.IsUserTarget, Is.True);
            Assert.That(reportVm.HasChatContext, Is.True);
        });

        reportVm.SelectReason(reportVm.Reasons.Single(r => r.Reason == ReportReason.Harassment));
        reportVm.Note = "Demanded upfront deposit and sent rude threats in chat.";
        await reportVm.SubmitAsync();
        Assert.That(reportVm.IsSubmitted, Is.True);
        var createdReportId = reportVm.CreatedReport!.Id;

        var adminModVm = new AdminModerationPageModel(admin.Admin, adminNavigation, adminDeviceActions);
        await adminModVm.SelectReportsTabCommand.ExecuteAsync(null);
        await adminModVm.FilterReportTargetTypeCommand.ExecuteAsync("User");
        var harassChip = adminModVm.AvailableReportReasons.Single(c => c.Reason == ReportReason.Harassment);
        await adminModVm.SelectReportReasonCommand.ExecuteAsync(harassChip);

        Assert.Multiple(() =>
        {
            Assert.That(adminModVm.State, Is.EqualTo(ViewState.Content));
            Assert.That(adminModVm.OpenReportsCount, Is.EqualTo(1));
            Assert.That(adminModVm.Reports, Has.Count.EqualTo(1));
            Assert.That(adminModVm.Reports[0].Id, Is.EqualTo(createdReportId));
            Assert.That(adminModVm.Reports[0].IsUserTarget, Is.True);
            Assert.That(adminModVm.Reports[0].HasChatContext, Is.True);
        });

        await adminModVm.OpenReportDetailCommand.ExecuteAsync(adminModVm.Reports[0]);
        var detailReportId = ExtractQueryParam(adminNavRoutes.Last(), "reportId");
        Assert.That(detailReportId, Is.EqualTo(createdReportId));

        var adminDetailVm = new AdminReportDetailPageModel(admin.Admin, admin.Session, adminNavigation, deviceActions: adminDeviceActions);
        await adminDetailVm.InitializeAsync(detailReportId);

        Assert.Multiple(() =>
        {
            Assert.That(adminDetailVm.State, Is.EqualTo(ViewState.Content));
            Assert.That(adminDetailVm.IsUserTarget, Is.True);
            Assert.That(adminDetailVm.HasChatSnippet, Is.True);
            Assert.That(adminDetailVm.ChatMessages, Has.Count.EqualTo(2));
            Assert.That(adminDetailVm.ChatMessages[0].IsFromReportedUser, Is.False);
            Assert.That(adminDetailVm.ChatMessages[1].IsFromReportedUser, Is.True);
            Assert.That(adminDetailVm.ChatMessages[1].Body, Does.Contain("Transfer 2 million deposit"));
            Assert.That(adminDetailVm.OpenReportsCount, Is.EqualTo(1));
            Assert.That(adminDetailVm.ViolationHistoryCount, Is.EqualTo(0));
        });

        var lockOption = adminDetailVm.EnforcementOptions.Single(o => o.Action == ReportEnforcementAction.LockUser);
        adminDetailVm.SelectEnforcementActionCommand.Execute(lockOption);
        adminDetailVm.ResolutionNote = "Confirmed abusive deposit threat in chat.";
        await adminDetailVm.ResolveReportCommand.ExecuteAsync(null);

        await adminDeviceActions.Received(1).DisplayToastAsync(AppResources.GetString("AdminReport_Toast_Locked"));
        await adminNavigation.Received(1).GoBackAsync();

        await adminModVm.RefreshSilentlyAsync();
        Assert.Multiple(() =>
        {
            Assert.That(adminModVm.OpenReportsCount, Is.EqualTo(0));
            Assert.That(adminModVm.Reports, Is.Empty);
        });

        var studentNotifsVm = new NotificationsPageModel(student.Notifications, badgeService, studentNavigation, campusSelection);
        await studentNotifsVm.AppearAsync();
        var reporterRow = studentNotifsVm.Groups.SelectMany(g => g).Single(n => n.Type == NotificationType.ReportResolved);
        await studentNotifsVm.OpenNotificationCommand.ExecuteAsync(reporterRow);

        var myReportsRoute = studentNavRoutes.Last();
        var myReportsVm = new MyReportsPageModel(student.Reports, studentNavigation, campusSelection)
        {
            HighlightedReportId = ExtractQueryParam(myReportsRoute, "reportId")
        };
        await myReportsVm.AppearAsync();

        var landlordNotifsVm = new NotificationsPageModel(landlord.Notifications, badgeService, CreateNavigationMock([]), campusSelection);
        await landlordNotifsVm.AppearAsync();
        var landlordLockedRow = landlordNotifsVm.Groups.SelectMany(g => g).Single(n => n.Type == NotificationType.ReportResolved);

        var freshAuth = CreateClientBundle().Auth;
        await AssertApiErrorAsync(
            () => freshAuth.LoginAsync(new LoginRequest("e2e-chat-ll@example.com", Password)),
            HttpStatusCode.Forbidden,
            ProblemCodes.AccountLocked);

        Assert.Multiple(() =>
        {
            Assert.That(myReportsVm.Reports, Has.Count.EqualTo(1));
            Assert.That(myReportsVm.Reports[0].IsHighlighted, Is.True);
            Assert.That(myReportsVm.Reports[0].Status, Is.EqualTo(ReportStatus.ActionTaken));
            Assert.That(myReportsVm.Reports[0].ShowAdminResponseBox, Is.True);
            Assert.That(myReportsVm.Reports[0].ResolutionNote, Is.EqualTo("Confirmed abusive deposit threat in chat."));
            Assert.That(landlordLockedRow.Body, Does.Contain("Confirmed abusive deposit threat in chat."));
        });
    }

    [Test]
    [CancelAfter(30000)]
    public async Task ListingReport_AdminSuspendAndWarnFlows_UpdateVisibilityDeliverLandlordNotificationsAndShowReadOnlySummary()
    {
        var landlord = await RegisterAndSignInAsync("e2e-list-ll@example.com", "Landlord", "Chủ Trọ E2E");
        var student = await RegisterAndSignInAsync("e2e-list-stu@example.com", "Student", "Sinh Viên E2E");
        var admin = await SignInAdminAsync();
        var publicBundle = CreateClientBundle();

        var suspendRoomId = SeedAvailableRoom("room-e2e-suspend", landlord.UserId, "Phòng lừa đảo cần tạm ngưng");
        var warnRoomId = SeedAvailableRoom("room-e2e-warn", landlord.UserId, "Phòng sai giá điện");

        var rSuspend = await student.Reports.ReportRoomAsync(
            suspendRoomId,
            new CreateReportRequest(ReportReason.Scam, "Fake room photos"));
        var rWarn = await student.Reports.ReportRoomAsync(
            warnRoomId,
            new CreateReportRequest(ReportReason.IncorrectInformation, "Wrong electricity rate"));

        var adminNav = CreateNavigationMock([]);
        var adminDevice = Substitute.For<IDeviceActions>();
        var campusSelection = Substitute.For<ICampusSelectionService>();
        campusSelection.SelectedCampusId.Returns("ICTU");
        var badgeService = Substitute.For<INotificationBadgeService>();

        var suspendDetailVm = new AdminReportDetailPageModel(admin.Admin, admin.Session, adminNav, deviceActions: adminDevice);
        await suspendDetailVm.InitializeAsync(rSuspend.Id);
        suspendDetailVm.SelectEnforcementActionCommand.Execute(
            suspendDetailVm.EnforcementOptions.Single(o => o.Action == ReportEnforcementAction.SuspendListing));
        suspendDetailVm.ResolutionNote = "Confirmed fake photos and deposit fraud.";
        await suspendDetailVm.ResolveReportCommand.ExecuteAsync(null);

        await AssertApiErrorAsync(
            () => publicBundle.Rooms.GetRoomDetailAsync(suspendRoomId),
            HttpStatusCode.NotFound,
            ProblemCodes.RoomNotFound);

        var reopenedSuspendVm = new AdminReportDetailPageModel(admin.Admin, admin.Session, adminNav, deviceActions: adminDevice);
        await reopenedSuspendVm.InitializeAsync(rSuspend.Id);

        var warnDetailVm = new AdminReportDetailPageModel(admin.Admin, admin.Session, adminNav, deviceActions: adminDevice);
        await warnDetailVm.InitializeAsync(rWarn.Id);
        warnDetailVm.SelectEnforcementActionCommand.Execute(
            warnDetailVm.EnforcementOptions.Single(o => o.Action == ReportEnforcementAction.WarnUser));
        warnDetailVm.ResolutionNote = "Please update your electricity rate.";
        await warnDetailVm.ResolveReportCommand.ExecuteAsync(null);

        var liveWarnRoom = await publicBundle.Rooms.GetRoomDetailAsync(warnRoomId);

        var landlordNotifsVm = new NotificationsPageModel(landlord.Notifications, badgeService, CreateNavigationMock([]), campusSelection);
        await landlordNotifsVm.AppearAsync();
        var landlordItems = landlordNotifsVm.Groups.SelectMany(g => g).ToList();

        var studentNotifsVm = new NotificationsPageModel(student.Notifications, badgeService, CreateNavigationMock([]), campusSelection);
        await studentNotifsVm.AppearAsync();
        var studentItems = studentNotifsVm.Groups.SelectMany(g => g).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(reopenedSuspendVm.IsResolved, Is.True);
            Assert.That(reopenedSuspendVm.ShowStickyResolveBar, Is.False);
            Assert.That(reopenedSuspendVm.Status, Is.EqualTo(ReportStatus.ActionTaken));
            Assert.That(reopenedSuspendVm.ResolvedNote, Is.EqualTo("Confirmed fake photos and deposit fraud."));
            Assert.That(reopenedSuspendVm.HasResolvedAction, Is.True);

            Assert.That(liveWarnRoom.Status, Is.EqualTo(ListingStatus.Available));

            Assert.That(landlordItems.Any(n => n.Type == NotificationType.ListingSuspended && n.TargetId == suspendRoomId), Is.True);
            Assert.That(landlordItems.Any(n => n.Type == NotificationType.ReportResolved && n.TargetId == warnRoomId), Is.True);
            Assert.That(studentItems.Count(n => n.Type == NotificationType.ReportResolved && n.TargetType == NotificationTargetType.Report), Is.EqualTo(2));
        });
    }

    [Test]
    [CancelAfter(30000)]
    public async Task TwoAdminsOpenSameReport_ConcurrentResolutionTriggersLive412AndAutoRecoversToReadOnlySummary()
    {
        var landlord = await RegisterAndSignInAsync("e2e-412-ll@example.com", "Landlord", "Landlord Concurrency");
        var student = await RegisterAndSignInAsync("e2e-412-stu@example.com", "Student", "Student Concurrency");
        var adminA = await SignInAdminAsync();
        var adminB = await RegisterAndPromoteAdminAsync("e2e-412-admin-b@example.com", "Admin Moderator B");

        var roomId = SeedAvailableRoom("room-e2e-412", landlord.UserId, "Phòng kiểm thử 412");
        var created = await student.Reports.ReportRoomAsync(
            roomId,
            new CreateReportRequest(ReportReason.Scam, "Two admins reviewing simultaneously"));

        var navA = CreateNavigationMock([]);
        var navB = CreateNavigationMock([]);
        var deviceA = Substitute.For<IDeviceActions>();
        var deviceB = Substitute.For<IDeviceActions>();

        var vmA = new AdminReportDetailPageModel(adminA.Admin, adminA.Session, navA, deviceActions: deviceA);
        var vmB = new AdminReportDetailPageModel(adminB.Admin, adminB.Session, navB, deviceActions: deviceB);

        await vmA.InitializeAsync(created.Id);
        await vmB.InitializeAsync(created.Id);

        Assert.Multiple(() =>
        {
            Assert.That(vmA.IsOpen, Is.True);
            Assert.That(vmB.IsOpen, Is.True);
        });

        vmA.SelectEnforcementActionCommand.Execute(
            vmA.EnforcementOptions.Single(o => o.Action == ReportEnforcementAction.SuspendListing));
        vmA.ResolutionNote = "Admin A suspended scam listing first.";
        await vmA.ResolveReportCommand.ExecuteAsync(null);

        await navA.Received(1).GoBackAsync();

        vmB.SelectDismissCommand.Execute(null);
        vmB.ResolutionNote = "Admin B tried dismissing stale version.";
        await vmB.ResolveReportCommand.ExecuteAsync(null);

        await navB.DidNotReceive().GoBackAsync();
        Assert.Multiple(() =>
        {
            Assert.That(vmB.HasSubmitError, Is.True);
            Assert.That(vmB.SubmitErrorMessage, Is.EqualTo(AppResources.GetString("Error_ETAG_MISMATCH")));
            Assert.That(vmB.IsOpen, Is.False);
            Assert.That(vmB.IsResolved, Is.True);
            Assert.That(vmB.ShowStickyResolveBar, Is.False);
            Assert.That(vmB.Status, Is.EqualTo(ReportStatus.ActionTaken));
            Assert.That(vmB.ResolvedNote, Is.EqualTo("Admin A suspended scam listing first."));
            Assert.That(vmB.HasResolvedAction, Is.True);
            Assert.That(vmB.ResolvedActionLabel, Is.EqualTo(AppResources.GetString("AdminMod_Enforcement_SuspendListing")));
            Assert.That(vmB.IsSubmitting, Is.False);
        });
    }

    [Test]
    [CancelAfter(30000)]
    public async Task AdminModerationAndReportDetail_LiveCultureSwitchEnViWithRealApiData_UpdatesAllLabelsWithoutDataLoss()
    {
        var landlord = await RegisterAndSignInAsync("e2e-i18n-ll@example.com", "Landlord", "Chủ Trọ Song Ngữ");
        var student = await RegisterAndSignInAsync("e2e-i18n-stu@example.com", "Student", "Sinh Viên Song Ngữ");
        var admin = await SignInAdminAsync();

        await landlord.Profile.UpdateMyProfileAsync(new UpdateMyProfileRequest("Chủ Trọ Song Ngữ", "0912345678", "ICTU", "vi"));

        var roomId = SeedAvailableRoom("room-e2e-i18n", landlord.UserId, "Phòng Song Ngữ ICTU");
        var conv = await student.Chat.StartConversationAsync(roomId);
        await student.Chat.SendMessageAsync(conv.Id, new SendMessageRequest(Guid.NewGuid().ToString("N"), "Hello landlord"));
        await landlord.Chat.SendMessageAsync(conv.Id, new SendMessageRequest(Guid.NewGuid().ToString("N"), "Harassing reply"));

        var userReport = await student.Reports.ReportUserAsync(
            landlord.UserId,
            new CreateReportRequest(ReportReason.Harassment, "Abusive chat reply", conv.Id));

        var adminModVm = new AdminModerationPageModel(admin.Admin, CreateNavigationMock([]), Substitute.For<IDeviceActions>());
        await adminModVm.SelectReportsTabCommand.ExecuteAsync(null);

        var adminDetailVm = new AdminReportDetailPageModel(admin.Admin, admin.Session, CreateNavigationMock([]), deviceActions: Substitute.For<IDeviceActions>());
        await adminDetailVm.InitializeAsync(userReport.Id);
        var lockOption = adminDetailVm.EnforcementOptions.Single(o => o.Action == ReportEnforcementAction.LockUser);
        adminDetailVm.SelectEnforcementActionCommand.Execute(lockOption);

        Assert.Multiple(() =>
        {
            Assert.That(adminModVm.Reports[0].TargetTypeLabel, Is.EqualTo("User"));
            Assert.That(adminModVm.Reports[0].ChatBadgeLabel, Is.EqualTo("Chat"));
            Assert.That(adminDetailVm.ChatMessages[0].SenderTagText, Is.EqualTo("Reporter"));
            Assert.That(adminDetailVm.ChatMessages[1].SenderTagText, Is.EqualTo("Reported user"));
            Assert.That(adminDetailVm.ResolveButtonText, Is.EqualTo("Lock account & resolve"));
        });

        LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(adminModVm.Reports[0].TargetTypeLabel, Is.EqualTo("Người dùng"));
            Assert.That(adminModVm.Reports[0].StatusLabel, Is.EqualTo("Đang mở"));
            Assert.That(adminModVm.Reports[0].ChatBadgeLabel, Is.EqualTo("Tin nhắn"));
            Assert.That(adminDetailVm.TargetTypeLabel, Is.EqualTo("Người dùng"));
            Assert.That(adminDetailVm.ChatMessages[0].SenderTagText, Is.EqualTo("Người báo cáo"));
            Assert.That(adminDetailVm.ChatMessages[1].SenderTagText, Is.EqualTo("Người bị báo cáo"));
            Assert.That(adminDetailVm.ResolveButtonText, Is.EqualTo("Khóa tài khoản & xử lý"));
        });

        adminDetailVm.ResolutionNote = "Confirmed abusive chat.";
        await adminDetailVm.ResolveReportCommand.ExecuteAsync(null);

        var landlordNotifications = await landlord.Notifications.ListMyNotificationsAsync();
        var lockedNotif = landlordNotifications.Items.Single(n => n.Type == NotificationType.ReportResolved);
        Assert.That(lockedNotif.Title, Is.EqualTo("Tài khoản đã bị khóa"));
    }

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
            provider.GetRequiredService<IChatGateway>(),
            provider.GetRequiredService<IReportGateway>(),
            provider.GetRequiredService<IAdminGateway>(),
            provider.GetRequiredService<INotificationGateway>(),
            provider.GetRequiredService<IRoomGateway>(),
            provider.GetRequiredService<IProfileGateway>());
    }

    private async Task<SignedInBundle> RegisterAndSignInAsync(string email, string role, string fullName)
    {
        var bundle = CreateClientBundle();
        var phone = role == "Landlord" ? "0912345678" : null;
        await bundle.Auth.RegisterAsync(new RegisterUserRequest(
            email, Password, fullName, role, phone, AcceptedTerms: true, TermsVersion: "1.0"));
        var tokens = await bundle.Auth.VerifyEmailAsync(new VerifyEmailRequest(email, _factory.EmailCapture.GetRequiredOtp(email)));
        await bundle.Session.SaveSessionAsync(tokens);
        return new SignedInBundle(
            tokens.User.Id,
            bundle.Session,
            bundle.Auth,
            bundle.Chat,
            bundle.Reports,
            bundle.Admin,
            bundle.Notifications,
            bundle.Rooms,
            bundle.Profile);
    }

    private async Task<ClientBundle> SignInAdminAsync()
    {
        var bundle = CreateClientBundle();
        var tokens = await bundle.Auth.LoginAsync(new LoginRequest(AdminEmail, AdminPassword));
        await bundle.Session.SaveSessionAsync(tokens);
        return bundle;
    }

    private async Task<ClientBundle> RegisterAndPromoteAdminAsync(string email, string fullName)
    {
        var bundle = CreateClientBundle();
        await bundle.Auth.RegisterAsync(new RegisterUserRequest(
            email, Password, fullName, "Student", null, AcceptedTerms: true, TermsVersion: "1.0"));
        var verified = await bundle.Auth.VerifyEmailAsync(new VerifyEmailRequest(email, _factory.EmailCapture.GetRequiredOtp(email)));

        using (var lease = _factory.OpenDatabaseConnection())
        using (var cmd = lease.Connection.CreateCommand())
        {
            cmd.CommandText = "UPDATE Users SET Role = 'Admin', IsVerified = 1 WHERE Id = @id;";
            cmd.Parameters.AddWithValue("@id", verified.User.Id);
            cmd.ExecuteNonQuery();
        }

        var adminTokens = await bundle.Auth.LoginAsync(new LoginRequest(email, Password));
        await bundle.Session.SaveSessionAsync(adminTokens);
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

    private static INavigationService CreateNavigationMock(List<string> capturedRoutes)
    {
        var nav = Substitute.For<INavigationService>();
        nav.GoToAsync(Arg.Do<string>(route => capturedRoutes.Add(route)), Arg.Any<IDictionary<string, object>?>())
            .Returns(Task.CompletedTask);
        nav.GoBackAsync().Returns(Task.CompletedTask);
        return nav;
    }

    private static async Task AssertApiErrorAsync(
        AsyncTestDelegate action,
        HttpStatusCode expectedStatus,
        string expectedErrorCode)
    {
        await Assert.ThatAsync(
            action,
            Throws.TypeOf<ApiException>()
                .With.Property(nameof(ApiException.StatusCode)).EqualTo(expectedStatus)
                .And.Property(nameof(ApiException.ErrorCode)).EqualTo(expectedErrorCode));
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
        IChatGateway Chat,
        IReportGateway Reports,
        IAdminGateway Admin,
        INotificationGateway Notifications,
        IRoomGateway Rooms,
        IProfileGateway Profile);

    private sealed record SignedInBundle(
        string UserId,
        InMemorySessionStore Session,
        IAuthGateway Auth,
        IChatGateway Chat,
        IReportGateway Reports,
        IAdminGateway Admin,
        INotificationGateway Notifications,
        IRoomGateway Rooms,
        IProfileGateway Profile);
}
