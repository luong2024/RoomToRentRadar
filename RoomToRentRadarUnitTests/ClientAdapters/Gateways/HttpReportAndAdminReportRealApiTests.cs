using System.Globalization;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Client.Adapters;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Mocks;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadarUnitTests.TestInfrastructure;

namespace RoomToRentRadarUnitTests.ClientAdapters.Gateways;

/// <summary>
/// US12 / T12.1 + T12.2 + T12.3 — End-to-end verification that the already-built MAUI client gateways
/// (<see cref="IReportGateway"/> and <see cref="IAdminGateway"/> report methods) work seamlessly against
/// the real ASP.NET Core API through <c>AddClientAdapters</c> (<c>NetworkErrorHandler</c> → <c>AuthTokenHandler</c>).
/// </summary>
[TestFixture]
public class HttpReportAndAdminReportRealApiTests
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
        foreach (var provider in _providers)
        {
            provider.Dispose();
        }

        _providers.Clear();
        _factory.Dispose();
    }

    [Test]
    [CancelAfter(30000)]
    public async Task ReportAndAdminGateways_FullModerationFlow_WorksEndToEndAgainstRealApi()
    {
        var landlord = await RegisterAndSignInAsync("rpt-landlord@example.com", "Landlord", "Nguyen Chu Tro");
        var student1 = await RegisterAndSignInAsync("rpt-stu1@example.com", "Student", "Sinh Vien 1");
        var student2 = await RegisterAndSignInAsync("rpt-stu2@example.com", "Student", "Sinh Vien 2");
        var student3 = await RegisterAndSignInAsync("rpt-stu3@example.com", "Student", "Sinh Vien 3");
        var admin = await SignInAdminAsync();

        var roomId = SeedAvailableRoom("room-e2e-1", landlord.UserId, "Phong tro gan ICTU");

        // 1. T12.2 HttpReportGateway.ReportRoomAsync -> 201 Created for 3 distinct students (Scam)
        var created1 = await student1.Reports.ReportRoomAsync(
            roomId,
            new CreateReportRequest(ReportReason.Scam, "Asked for deposit before viewing"));
        var created2 = await student2.Reports.ReportRoomAsync(
            roomId,
            new CreateReportRequest(ReportReason.Scam, "Fake photos"));
        var created3 = await student3.Reports.ReportRoomAsync(
            roomId,
            new CreateReportRequest(ReportReason.Scam, "Scam phone number"));

        Assert.Multiple(() =>
        {
            Assert.That(created1.Id, Is.Not.Empty);
            Assert.That(created1.Status, Is.EqualTo(ReportStatus.Open));
            Assert.That(created2.Status, Is.EqualTo(ReportStatus.Open));
            Assert.That(created3.Status, Is.EqualTo(ReportStatus.Open));
        });

        // 2. Duplicate report through HttpReportGateway propagates 409 ALREADY_REPORTED
        await AssertApiErrorAsync(
            () => student1.Reports.ReportRoomAsync(roomId, new CreateReportRequest(ReportReason.IncorrectInformation, null)),
            HttpStatusCode.Conflict,
            ProblemCodes.AlreadyReported);

        var openPage = await admin.Admin.ListReportsAsync(ReportStatus.Open, pageNumber: 1, pageSize: 50, reason: ReportReason.Scam);
        var detailBefore = await admin.Admin.GetReportDetailAsync(created1.Id);

        Assert.Multiple(() =>
        {
            Assert.That(openPage.TotalCount, Is.EqualTo(3));
            Assert.That(openPage.Items, Has.Count.EqualTo(3));
            Assert.That(openPage.Items.All(r => r.IsHighPriority), Is.True);
            Assert.That(openPage.Items[0].RoomTitle, Is.EqualTo("Phong tro gan ICTU"));
            Assert.That(openPage.Items[0].RoomStatus, Is.EqualTo(ListingStatus.Available));
            Assert.That(openPage.Items[0].ReporterName, Is.EqualTo("Sinh Vien 1"));
            Assert.That(detailBefore.Id, Is.EqualTo(created1.Id));
            Assert.That(detailBefore.OpenReportsCount, Is.EqualTo(3));
            Assert.That(detailBefore.ViolationHistoryCount, Is.EqualTo(0));
            Assert.That(detailBefore.Version, Is.EqualTo(1));
        });

        var resolved = await admin.Admin.ResolveReportAsync(
            created1.Id,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "Confirmed scam, listing suspended."),
            detailBefore.Version);

        Assert.Multiple(() =>
        {
            Assert.That(resolved.Id, Is.EqualTo(created1.Id));
            Assert.That(resolved.Status, Is.EqualTo(ReportStatus.ActionTaken));
            Assert.That(resolved.EnforcementAction, Is.EqualTo(ReportEnforcementAction.SuspendListing));
            Assert.That(resolved.Version, Is.EqualTo(2));
            Assert.That(resolved.RoomStatus, Is.EqualTo(ListingStatus.Suspended));
            Assert.That(resolved.IsHighPriority, Is.False);
            Assert.That(resolved.ResolutionNote, Is.EqualTo("Confirmed scam, listing suspended."));
            Assert.That(resolved.ResolvedAtUtc, Is.Not.Null);
        });

        var actionTakenPage = await admin.Admin.ListReportsAsync(ReportStatus.ActionTaken, pageNumber: 1, pageSize: 20);
        var remainingOpenPage = await admin.Admin.ListReportsAsync(ReportStatus.Open, pageNumber: 1, pageSize: 50);

        Assert.Multiple(() =>
        {
            Assert.That(actionTakenPage.TotalCount, Is.EqualTo(1));
            Assert.That(actionTakenPage.Items[0].Id, Is.EqualTo(created1.Id));
            Assert.That(remainingOpenPage.TotalCount, Is.EqualTo(2));
            Assert.That(remainingOpenPage.Items.All(r => !r.IsHighPriority), Is.True);
        });

        await AssertApiErrorAsync(
            () => admin.Admin.ResolveReportAsync(
                created1.Id,
                new ResolveReportRequest(ReportResolution.Dismissed, null, "Second resolve attempt"),
                expectedVersion: 1),
            HttpStatusCode.PreconditionFailed,
            ProblemCodes.EtagMismatch);

        await AssertApiErrorAsync(
            () => admin.Admin.ResolveReportAsync(
                created1.Id,
                new ResolveReportRequest(ReportResolution.Dismissed, null, "Second resolve attempt"),
                expectedVersion: resolved.Version),
            HttpStatusCode.Conflict,
            ProblemCodes.InvalidStateTransition);
    }

    [Test]
    [CancelAfter(30000)]
    public async Task ReportGateway_ValidationRoomNotFoundAndRateLimit_PropagatesExactApiErrorCodes()
    {
        var landlord = await RegisterAndSignInAsync("err-landlord@example.com", "Landlord", "Landlord");
        var student = await RegisterAndSignInAsync("err-student@example.com", "Student", "Student");

        // ROOM_NOT_FOUND
        await AssertApiErrorAsync(
            () => student.Reports.ReportRoomAsync("non-existent-room", new CreateReportRequest(ReportReason.Scam, null)),
            HttpStatusCode.NotFound,
            ProblemCodes.RoomNotFound);

        // VALIDATION_FAILED (Other without note)
        var firstRoomId = SeedAvailableRoom("err-room-1", landlord.UserId, "Phong tro sinh vien so 1");
        await AssertApiErrorAsync(
            () => student.Reports.ReportRoomAsync(firstRoomId, new CreateReportRequest(ReportReason.Other, "  ")),
            HttpStatusCode.BadRequest,
            ProblemCodes.ValidationFailed);

        // RATE_LIMITED (11th report on same UTC+7 calendar day)
        await student.Reports.ReportRoomAsync(firstRoomId, new CreateReportRequest(ReportReason.AlreadyRented, null));
        for (var i = 2; i <= 10; i++)
        {
            var id = SeedAvailableRoom($"err-room-{i}", landlord.UserId, $"Phong tro sinh vien so {i}");
            await student.Reports.ReportRoomAsync(id, new CreateReportRequest(ReportReason.AlreadyRented, null));
        }

        var eleventhRoomId = SeedAvailableRoom("err-room-11", landlord.UserId, "Phong tro sinh vien so 11");
        await AssertApiErrorAsync(
            () => student.Reports.ReportRoomAsync(eleventhRoomId, new CreateReportRequest(ReportReason.AlreadyRented, null)),
            HttpStatusCode.TooManyRequests,
            ProblemCodes.RateLimited);
    }

    [Test]
    [CancelAfter(30000)]
    public async Task UserReport_MyReports_AndAdminLockResolution_WorksEndToEndAgainstRealApi()
    {
        var targetLandlord = await RegisterAndSignInAsync("usr-rpt-landlord@example.com", "Landlord", "Chu Tro Vi Pham");
        var student1 = await RegisterAndSignInAsync("usr-rpt-stu1@example.com", "Student", "Sinh Vien A");
        var student2 = await RegisterAndSignInAsync("usr-rpt-stu2@example.com", "Student", "Sinh Vien B");
        var student3 = await RegisterAndSignInAsync("usr-rpt-stu3@example.com", "Student", "Sinh Vien C");
        var admin = await SignInAdminAsync();

        var roomId = SeedAvailableRoom("room-usr-e2e-1", targetLandlord.UserId, "Phong tro e2e");

        // 1. Self-report and Admin-target rejected with 400 VALIDATION_FAILED; missing user -> 404 NOT_FOUND.
        await AssertApiErrorAsync(
            () => student1.Reports.ReportUserAsync(student1.UserId, new CreateReportRequest(ReportReason.Harassment, null)),
            HttpStatusCode.BadRequest,
            ProblemCodes.ValidationFailed);
        await AssertApiErrorAsync(
            () => student1.Reports.ReportUserAsync("missing-user-404", new CreateReportRequest(ReportReason.Spam, null)),
            HttpStatusCode.NotFound,
            ProblemCodes.NotFound);
        await AssertApiErrorAsync(
            () => student1.Reports.ReportUserAsync(targetLandlord.UserId, new CreateReportRequest(ReportReason.AlreadyRented, null)),
            HttpStatusCode.BadRequest,
            ProblemCodes.ValidationFailed);

        // 2. Student1 reports a listing + reports the landlord; Student2 & Student3 also report the landlord for Scam -> HighPriority.
        var listingRpt = await student1.Reports.ReportRoomAsync(roomId, new CreateReportRequest(ReportReason.IncorrectInformation, "Wrong rent"));
        var userRpt1 = await student1.Reports.ReportUserAsync(targetLandlord.UserId, new CreateReportRequest(ReportReason.Scam, "Asked for deposit"));
        var userRpt2 = await student2.Reports.ReportUserAsync(targetLandlord.UserId, new CreateReportRequest(ReportReason.Scam, "Fake landlord"));
        var userRpt3 = await student3.Reports.ReportUserAsync(targetLandlord.UserId, new CreateReportRequest(ReportReason.Scam, "Scam messages"));

        // Duplicate open user report -> 409 ALREADY_REPORTED.
        await AssertApiErrorAsync(
            () => student1.Reports.ReportUserAsync(targetLandlord.UserId, new CreateReportRequest(ReportReason.Harassment, null)),
            HttpStatusCode.Conflict,
            ProblemCodes.AlreadyReported);

        // 3. My Reports returns ONLY student1's 2 reports (anti-IDOR), newest first, with null resolutionNote while Open.
        var stu1All = await student1.Reports.ListMyReportsAsync();
        var stu1UsersOnly = await student1.Reports.ListMyReportsAsync(targetType: ReportTargetType.User);
        var stu2All = await student2.Reports.ListMyReportsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(stu1All.TotalCount, Is.EqualTo(2));
            Assert.That(stu1All.Items[0].Id, Is.EqualTo(userRpt1.Id));
            Assert.That(stu1All.Items[0].TargetType, Is.EqualTo(ReportTargetType.User));
            Assert.That(stu1All.Items[0].TargetSummary, Is.EqualTo("Chu Tro Vi Pham"));
            Assert.That(stu1All.Items[0].ResolutionNote, Is.Null);
            Assert.That(stu1All.Items[1].Id, Is.EqualTo(listingRpt.Id));
            Assert.That(stu1All.Items[1].TargetType, Is.EqualTo(ReportTargetType.Listing));
            Assert.That(stu1All.Items[1].TargetSummary, Is.EqualTo("Phong tro e2e"));

            Assert.That(stu1UsersOnly.TotalCount, Is.EqualTo(1));
            Assert.That(stu2All.TotalCount, Is.EqualTo(1));
            Assert.That(stu2All.Items[0].Id, Is.EqualTo(userRpt2.Id));
        });

        // 4. Admin filters queue by targetType=User -> sees all 3 Open user reports flagged High Priority.
        var adminUserQueue = await admin.Admin.ListReportsAsync(ReportStatus.Open, pageNumber: 1, pageSize: 20, targetType: ReportTargetType.User);
        Assert.Multiple(() =>
        {
            Assert.That(adminUserQueue.TotalCount, Is.EqualTo(3));
            Assert.That(adminUserQueue.Items.All(r => r.TargetType == ReportTargetType.User && r.IsHighPriority), Is.True);
            Assert.That(adminUserQueue.Items[0].TargetUserId, Is.EqualTo(targetLandlord.UserId));
            Assert.That(adminUserQueue.Items[0].TargetUserName, Is.EqualTo("Chu Tro Vi Pham"));
            Assert.That(adminUserQueue.Items[0].TargetUserRole, Is.EqualTo(UserRole.Landlord));
            Assert.That(adminUserQueue.Items[0].RoomId, Is.Null);
        });

        var resolved = await admin.Admin.ResolveReportAsync(
            userRpt1.Id,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.LockUser, "Confirmed scammer, account locked."),
            expectedVersion: 1);

        Assert.Multiple(() =>
        {
            Assert.That(resolved.Status, Is.EqualTo(ReportStatus.ActionTaken));
            Assert.That(resolved.TargetType, Is.EqualTo(ReportTargetType.User));
            Assert.That(resolved.EnforcementAction, Is.EqualTo(ReportEnforcementAction.LockUser));
            Assert.That(resolved.ResolutionNote, Is.EqualTo("Confirmed scammer, account locked."));
            Assert.That(userRpt3.Id, Is.Not.Empty);
        });

        // 6. Locked landlord is now blocked from logging in (403 ACCOUNT_LOCKED).
        var freshAuth = CreateClientBundle().Auth;
        await AssertApiErrorAsync(
            () => freshAuth.LoginAsync(new LoginRequest("usr-rpt-landlord@example.com", Password)),
            HttpStatusCode.Forbidden,
            ProblemCodes.AccountLocked);

        // 7. Student1 sees ActionTaken + Admin resolutionNote in My Reports AND received inbox notification with TargetType=Report.
        var stu1Resolved = await student1.Reports.ListMyReportsAsync(status: ReportStatus.ActionTaken);
        var stu1Notifications = await student1.Notifications.ListMyNotificationsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(stu1Resolved.TotalCount, Is.EqualTo(1));
            Assert.That(stu1Resolved.Items[0].Id, Is.EqualTo(userRpt1.Id));
            Assert.That(stu1Resolved.Items[0].ResolutionNote, Is.EqualTo("Confirmed scammer, account locked."));

            var reportNotif = stu1Notifications.Items.FirstOrDefault(n => n.Type == NotificationType.ReportResolved);
            Assert.That(reportNotif, Is.Not.Null);
            Assert.That(reportNotif!.TargetType, Is.EqualTo(NotificationTargetType.Report));
            Assert.That(reportNotif.TargetId, Is.EqualTo(userRpt1.Id));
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
        return new SignedInBundle(tokens.User.Id, bundle.Reports, bundle.Admin, bundle.Notifications);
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

    private sealed record ClientBundle(
        InMemorySessionStore Session,
        IAuthGateway Auth,
        IReportGateway Reports,
        IAdminGateway Admin,
        INotificationGateway Notifications);

    private sealed record SignedInBundle(
        string UserId,
        IReportGateway Reports,
        IAdminGateway Admin,
        INotificationGateway Notifications);
}
