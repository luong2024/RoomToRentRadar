using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Client.Adapters;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Mocks;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadarUnitTests.TestInfrastructure;

namespace RoomToRentRadarUnitTests.PageModels;

/// <summary>
/// US12 / T12.2 — End-to-end integration tests wiring <see cref="ReportListingPageModel"/> directly to the
/// real <c>HttpReportGateway</c> (<c>AddClientAdapters</c> HTTP pipeline) and real ASP.NET Core T12.1 API
/// (<c>POST /api/rooms/{roomId}/reports</c>) backed by SQLite (UC-15, BR-RPT-01..03, BR-LST-04a, BR-AUTH-07, US15).
/// </summary>
[TestFixture]
public class ReportListingPageModelRealApiTests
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
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
        // Use a temp file-backed SQLite DB so background hosted services (e.g. PaymentReconciliationService)
        // never share a single in-memory SqliteConnection concurrently with HTTP requests in CI.
        _factory = new TestApiFactory(new TestApiHostOptions
        {
            UseFileDatabase = true,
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
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
    }

    [TestCase(ListingStatus.Available)]
    [TestCase(ListingStatus.Rented)]
    [TestCase(ListingStatus.Unpublished)]
    [CancelAfter(30000)]
    public async Task SubmitAsync_PubliclyViewableListing_SubmitsToRealApiShowsConfirmationAndQueuesForAdmin(
        ListingStatus status)
    {
        var landlord = await RegisterAndSignInAsync("pm-e2e-ll@example.com", "Landlord", "Chu Tro E2E");
        var student = await RegisterAndSignInAsync("pm-e2e-stu@example.com", "Student", "Sinh Vien E2E");
        var admin = await SignInAdminAsync();
        var roomId = SeedRoom($"room-pm-{status}", landlord.User.Id, $"Phong tro {status}", status);

        var navigation = Substitute.For<INavigationService>();
        using var vm = new ReportListingPageModel(student.Reports, student.Session, navigation, new ReportDraftStore())
        {
            RoomId = roomId,
            LandlordId = landlord.User.Id
        };

        await vm.InitializeAsync();
        Assert.Multiple(() =>
        {
            Assert.That(vm.IsFormVisible, Is.True);
            Assert.That(vm.IsGuest, Is.False);
            Assert.That(vm.IsSelfReport, Is.False);
            Assert.That(vm.CanSubmit, Is.False);
        });

        vm.SelectReason(vm.Reasons.Single(r => r.Reason == ReportReason.Scam));
        vm.Note = "  Asked for deposit before viewing the room.  ";

        await vm.SubmitAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsSubmitted, Is.True);
            Assert.That(vm.IsFormVisible, Is.False);
            Assert.That(vm.HasSubmitError, Is.False);
            Assert.That(vm.CreatedReport, Is.Not.Null);
            Assert.That(vm.CreatedReport!.Status, Is.EqualTo(ReportStatus.Open));
            Assert.That(vm.SubmittedReasonText, Is.EqualTo("Reason: Scam or fraud"));
        });

        var myReports = await student.Reports.ListMyReportsAsync();
        var adminQueue = await admin.Admin.ListReportsAsync(ReportStatus.Open, pageNumber: 1, pageSize: 20);

        Assert.Multiple(() =>
        {
            Assert.That(myReports.TotalCount, Is.EqualTo(1));
            Assert.That(myReports.Items[0].Id, Is.EqualTo(vm.CreatedReport!.Id));
            Assert.That(myReports.Items[0].Note, Is.EqualTo("Asked for deposit before viewing the room."));
            Assert.That(adminQueue.TotalCount, Is.EqualTo(1));
            Assert.That(adminQueue.Items[0].Id, Is.EqualTo(vm.CreatedReport.Id));
            Assert.That(adminQueue.Items[0].RoomId, Is.EqualTo(roomId));
        });
    }

    [Test]
    [CancelAfter(30000)]
    public async Task SubmitAsync_OtherReasonBlankNoteThenFilled_BlocksClientSideThenSucceedsAgainstRealApi()
    {
        var landlord = await RegisterAndSignInAsync("pm-other-ll@example.com", "Landlord", "Landlord");
        var student = await RegisterAndSignInAsync("pm-other-stu@example.com", "Student", "Student");
        var admin = await SignInAdminAsync();
        var roomId = SeedRoom("room-pm-other", landlord.User.Id, "Phong tro khac", ListingStatus.Available);

        var navigation = Substitute.For<INavigationService>();
        using var vm = new ReportListingPageModel(student.Reports, student.Session, navigation, new ReportDraftStore())
        {
            RoomId = roomId,
            LandlordId = landlord.User.Id
        };

        await vm.InitializeAsync();
        vm.SelectReason(vm.Reasons.Single(r => r.Reason == ReportReason.Other));
        vm.Note = "   ";

        await vm.SubmitAsync();

        var queueBefore = await admin.Admin.ListReportsAsync(ReportStatus.Open);
        Assert.Multiple(() =>
        {
            Assert.That(vm.HasNoteError, Is.True);
            Assert.That(vm.IsSubmitted, Is.False);
            Assert.That(queueBefore.TotalCount, Is.Zero);
        });

        vm.Note = "Electricity rate written in contract differs from listing.";
        await vm.SubmitAsync();

        var queueAfter = await admin.Admin.ListReportsAsync(ReportStatus.Open);
        Assert.Multiple(() =>
        {
            Assert.That(vm.HasNoteError, Is.False);
            Assert.That(vm.IsSubmitted, Is.True);
            Assert.That(queueAfter.TotalCount, Is.EqualTo(1));
            Assert.That(queueAfter.Items[0].Reason, Is.EqualTo(ReportReason.Other));
        });
    }

    [Test]
    [CancelAfter(30000)]
    public async Task SubmitAsync_DuplicateOpenReport_ShowsLocalized409ErrorAndSucceedsAfterAdminDismisses()
    {
        var landlord = await RegisterAndSignInAsync("pm-dup-ll@example.com", "Landlord", "Landlord");
        var student = await RegisterAndSignInAsync("pm-dup-stu@example.com", "Student", "Student");
        var admin = await SignInAdminAsync();
        var roomId = SeedRoom("room-pm-dup", landlord.User.Id, "Phong tro trung", ListingStatus.Available);

        var navigation = Substitute.For<INavigationService>();
        using var firstVm = new ReportListingPageModel(student.Reports, student.Session, navigation)
        {
            RoomId = roomId,
            LandlordId = landlord.User.Id
        };
        await firstVm.InitializeAsync();
        firstVm.SelectReason(firstVm.Reasons.Single(r => r.Reason == ReportReason.IncorrectInformation));
        firstVm.Note = "Wrong water fee";
        await firstVm.SubmitAsync();
        Assert.That(firstVm.IsSubmitted, Is.True);

        // Second submission while first report is still Open -> real 409 ALREADY_REPORTED
        using var secondVm = new ReportListingPageModel(student.Reports, student.Session, navigation)
        {
            RoomId = roomId,
            LandlordId = landlord.User.Id
        };
        await secondVm.InitializeAsync();
        secondVm.SelectReason(secondVm.Reasons.Single(r => r.Reason == ReportReason.Scam));
        secondVm.Note = "Kept note on 409";
        await secondVm.SubmitAsync();

        Assert.Multiple(() =>
        {
            Assert.That(secondVm.IsSubmitted, Is.False);
            Assert.That(secondVm.HasSubmitError, Is.True);
            Assert.That(secondVm.SubmitErrorMessage, Is.EqualTo("You have already reported this listing."));
            Assert.That(secondVm.Note, Is.EqualTo("Kept note on 409"));
        });

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        Assert.That(secondVm.SubmitErrorMessage, Is.EqualTo("Bạn đã báo cáo tin đăng này."));

        // Admin dismisses first report -> student can report again cleanly.
        await admin.Admin.ResolveReportAsync(
            firstVm.CreatedReport!.Id,
            new ResolveReportRequest(ReportResolution.Dismissed, null, "Reviewed."),
            expectedVersion: 1);

        await secondVm.SubmitAsync();
        Assert.Multiple(() =>
        {
            Assert.That(secondVm.IsSubmitted, Is.True);
            Assert.That(secondVm.HasSubmitError, Is.False);
        });
    }

    [Test]
    [CancelAfter(30000)]
    public async Task SubmitAsync_HiddenOrMissingListing_AndRateLimit_MapsExactLocalizedRealApiErrors()
    {
        var landlord = await RegisterAndSignInAsync("pm-err-ll@example.com", "Landlord", "Landlord");
        var student = await RegisterAndSignInAsync("pm-err-stu@example.com", "Student", "Student");
        var suspendedId = SeedRoom("room-pm-suspended", landlord.User.Id, "Suspended room", ListingStatus.Suspended);
        var navigation = Substitute.For<INavigationService>();

        // 1. Suspended room -> real 404 ROOM_NOT_FOUND
        using (var hiddenVm = new ReportListingPageModel(student.Reports, student.Session, navigation)
        {
            RoomId = suspendedId
        })
        {
            await hiddenVm.InitializeAsync();
            hiddenVm.SelectReason(hiddenVm.Reasons[0]);
            await hiddenVm.SubmitAsync();

            Assert.Multiple(() =>
            {
                Assert.That(hiddenVm.IsSubmitted, Is.False);
                Assert.That(hiddenVm.HasSubmitError, Is.True);
                Assert.That(hiddenVm.SubmitErrorMessage, Is.EqualTo("Listing does not exist."));
            });
        }

        // 2. 10 reports today -> 11th report through PageModel hits real 429 RATE_LIMITED
        for (var i = 1; i <= 10; i++)
        {
            var roomId = SeedRoom($"room-pm-quota-{i}", landlord.User.Id, $"Quota room {i}", ListingStatus.Available);
            await student.Reports.ReportRoomAsync(roomId, new CreateReportRequest(ReportReason.AlreadyRented, null));
        }

        var eleventhRoomId = SeedRoom("room-pm-quota-11", landlord.User.Id, "Quota room 11", ListingStatus.Available);
        using var rateLimitedVm = new ReportListingPageModel(student.Reports, student.Session, navigation)
        {
            RoomId = eleventhRoomId
        };
        await rateLimitedVm.InitializeAsync();
        rateLimitedVm.SelectReason(rateLimitedVm.Reasons[0]);
        await rateLimitedVm.SubmitAsync();

        Assert.Multiple(() =>
        {
            Assert.That(rateLimitedVm.IsSubmitted, Is.False);
            Assert.That(rateLimitedVm.HasSubmitError, Is.True);
            Assert.That(rateLimitedVm.SubmitErrorMessage, Is.EqualTo("Too many requests, please try again shortly."));
        });
    }

    [Test]
    [CancelAfter(30000)]
    public async Task LandlordOwnListing_WithLandlordIdBlocksClientSide_AndDeepLinkWithoutLandlordIdRejectedByRealApi()
    {
        var landlord = await RegisterAndSignInAsync("pm-own-ll@example.com", "Landlord", "Chu Tro Chinh Chu");
        var admin = await SignInAdminAsync();
        var roomId = SeedRoom("room-pm-own", landlord.User.Id, "Phong cua toi", ListingStatus.Available);
        var navigation = Substitute.For<INavigationService>();

        // 1. With LandlordId passed from RoomDetail / returnRoute -> blocked immediately with localized own-listing guard.
        using (var guardedVm = new ReportListingPageModel(landlord.Reports, landlord.Session, navigation)
        {
            RoomId = roomId,
            LandlordId = landlord.User.Id
        })
        {
            await guardedVm.InitializeAsync();

            Assert.Multiple(() =>
            {
                Assert.That(guardedVm.IsSelfReport, Is.True);
                Assert.That(guardedVm.IsFormVisible, Is.False);
                Assert.That(guardedVm.CanSubmit, Is.False);
                Assert.That(guardedVm.SelfReportTitleText, Is.EqualTo("Cannot report your own listing"));
                Assert.That(guardedVm.SelfReportMessageText, Is.EqualTo("You cannot submit a report against your own listing."));
            });

            LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
            Assert.Multiple(() =>
            {
                Assert.That(guardedVm.SelfReportTitleText, Is.EqualTo("Không thể tự báo cáo tin đăng"));
                Assert.That(guardedVm.SelfReportMessageText, Is.EqualTo("Bạn không thể gửi báo cáo đối với tin đăng của chính mình."));
            });
            LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
        }

        // 2. Deep-link without LandlordId -> server T12.1 still enforces anti-self-report (400 VALIDATION_FAILED).
        using var deepLinkVm = new ReportListingPageModel(landlord.Reports, landlord.Session, navigation)
        {
            RoomId = roomId
        };
        await deepLinkVm.InitializeAsync();
        deepLinkVm.SelectReason(deepLinkVm.Reasons[0]);
        await deepLinkVm.SubmitAsync();

        var queue = await admin.Admin.ListReportsAsync(ReportStatus.Open);
        Assert.Multiple(() =>
        {
            Assert.That(deepLinkVm.IsSubmitted, Is.False);
            Assert.That(deepLinkVm.HasSubmitError, Is.True);
            Assert.That(deepLinkVm.SubmitErrorMessage, Is.EqualTo("Please check the values you entered."));
            Assert.That(queue.TotalCount, Is.Zero);
        });
    }

    [Test]
    [CancelAfter(30000)]
    public async Task SubmitAsync_SessionExpired401MidFlow_PreservesDraftAcrossReSignInAndSubmitsToRealApi()
    {
        var landlord = await RegisterAndSignInAsync("pm-401-ll@example.com", "Landlord", "Landlord");
        var student = await RegisterAndSignInAsync("pm-401-stu@example.com", "Student", "Student");
        var roomId = SeedRoom("room-pm-401", landlord.User.Id, "Phong tro 401", ListingStatus.Available);

        var draftStore = new ReportDraftStore();
        var navigation = Substitute.For<INavigationService>();
        navigation.RequireSignInAsync(Arg.Any<string>()).Returns(false);

        using var firstVm = new ReportListingPageModel(student.Reports, student.Session, navigation, draftStore)
        {
            RoomId = roomId,
            LandlordId = landlord.User.Id
        };
        await firstVm.InitializeAsync();
        firstVm.SelectReason(firstVm.Reasons.Single(r => r.Reason == ReportReason.IncorrectInformation));
        firstVm.Note = "Actual rent is 3M, not 2M.";

        // Simulate expired/invalid access + revoked refresh token so the real ASP.NET Core API returns 401.
        await student.Session.SaveSessionAsync(new AuthTokensDto(
            AccessToken: "invalid.jwt.token",
            AccessTokenExpiresAtUtc: DateTime.UtcNow.AddMinutes(10),
            RefreshToken: "revoked-refresh-token",
            RefreshTokenExpiresAtUtc: DateTime.UtcNow.AddDays(1),
            User: student.User));

        await firstVm.SubmitAsync();

        // Confirm the real HTTP TokenRefreshCoordinator cleared the cached session on 401 before SignInAsync runs.
        var cachedAfter401 = await student.Session.GetCachedUserProfileAsync();
        Assert.Multiple(() =>
        {
            Assert.That(cachedAfter401, Is.Null);
            Assert.That(firstVm.IsGuest, Is.True);
            Assert.That(firstVm.IsSubmitted, Is.False);
            Assert.That(firstVm.HasSubmitError, Is.False);
            Assert.That(firstVm.SelectedReason, Is.EqualTo(ReportReason.IncorrectInformation));
            Assert.That(firstVm.Note, Is.EqualTo("Actual rent is 3M, not 2M."));
        });

        await firstVm.SignInAsync();

        await navigation.Received(1).GoBackAsync();
        await navigation.Received(1).RequireSignInAsync(
            $"//{AppRoutes.Explore}/{AppRoutes.RoomReport}?roomId={roomId}&landlordId={landlord.User.Id}");

        // User signs back in through real /api/auth/login, then Shell pushes a fresh ReportListingPageModel.
        var freshTokens = await student.Auth.LoginAsync(new LoginRequest("pm-401-stu@example.com", Password));
        await student.Session.SaveSessionAsync(freshTokens);

        using var restoredVm = new ReportListingPageModel(student.Reports, student.Session, navigation, draftStore)
        {
            RoomId = roomId,
            LandlordId = landlord.User.Id
        };
        await restoredVm.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(restoredVm.IsGuest, Is.False);
            Assert.That(restoredVm.IsFormVisible, Is.True);
            Assert.That(restoredVm.SelectedReason, Is.EqualTo(ReportReason.IncorrectInformation));
            Assert.That(restoredVm.Note, Is.EqualTo("Actual rent is 3M, not 2M."));
            Assert.That(restoredVm.CanSubmit, Is.True);
        });

        await restoredVm.SubmitAsync();

        Assert.Multiple(() =>
        {
            Assert.That(restoredVm.IsSubmitted, Is.True);
            Assert.That(restoredVm.CreatedReport, Is.Not.Null);
            Assert.That(restoredVm.CreatedReport!.Status, Is.EqualTo(ReportStatus.Open));
        });
    }

    [Test]
    [CancelAfter(30000)]
    public async Task SubmitAsync_SessionExpired401MidFlow_DifferentAccountBSignsIn_DoesNotLeakDraftAndPurgesIt()
    {
        var landlord = await RegisterAndSignInAsync("pm-401-switch-ll@example.com", "Landlord", "Landlord");
        var studentA = await RegisterAndSignInAsync("pm-401-switch-a@example.com", "Student", "Student A");
        _ = await RegisterAndSignInAsync("pm-401-switch-b@example.com", "Student", "Student B");
        var roomId = SeedRoom("room-pm-401-switch", landlord.User.Id, "Phong tro 401 switch", ListingStatus.Available);

        var draftStore = new ReportDraftStore();
        var navigation = Substitute.For<INavigationService>();
        navigation.RequireSignInAsync(Arg.Any<string>()).Returns(false);

        // 1. Account A starts reporting on the shared device and hits real 401.
        using var vmA = new ReportListingPageModel(studentA.Reports, studentA.Session, navigation, draftStore)
        {
            RoomId = roomId,
            LandlordId = landlord.User.Id
        };
        await vmA.InitializeAsync();
        vmA.SelectReason(vmA.Reasons.Single(r => r.Reason == ReportReason.Scam));
        vmA.Note = "Account A confidential report note";

        await studentA.Session.SaveSessionAsync(new AuthTokensDto(
            AccessToken: "invalid.jwt.token",
            AccessTokenExpiresAtUtc: DateTime.UtcNow.AddMinutes(10),
            RefreshToken: "revoked-refresh-token",
            RefreshTokenExpiresAtUtc: DateTime.UtcNow.AddDays(1),
            User: studentA.User));

        await vmA.SubmitAsync();
        Assert.That(vmA.IsGuest, Is.True);

        await vmA.SignInAsync();

        // 2. Account B signs in on the SAME device/session store through real /api/auth/login.
        var tokensB = await studentA.Auth.LoginAsync(new LoginRequest("pm-401-switch-b@example.com", Password));
        await studentA.Session.SaveSessionAsync(tokensB);

        using var vmB = new ReportListingPageModel(studentA.Reports, studentA.Session, navigation, draftStore)
        {
            RoomId = roomId,
            LandlordId = landlord.User.Id
        };
        await vmB.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vmB.IsGuest, Is.False);
            Assert.That(vmB.IsFormVisible, Is.True);
            Assert.That(vmB.SelectedReason, Is.Null);
            Assert.That(vmB.Reasons.All(r => !r.IsSelected), Is.True);
            Assert.That(vmB.Note, Is.Empty);
            Assert.That(vmB.CanSubmit, Is.False);
        });

        // 3. Even if Account A signs back in afterwards, switching to Account B already purged A's draft.
        var tokensA = await studentA.Auth.LoginAsync(new LoginRequest("pm-401-switch-a@example.com", Password));
        await studentA.Session.SaveSessionAsync(tokensA);

        using var vmALater = new ReportListingPageModel(studentA.Reports, studentA.Session, navigation, draftStore)
        {
            RoomId = roomId,
            LandlordId = landlord.User.Id
        };
        await vmALater.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(vmALater.SelectedReason, Is.Null);
            Assert.That(vmALater.Note, Is.Empty);
            Assert.That(vmALater.CanSubmit, Is.False);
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
            provider.GetRequiredService<IAdminGateway>());
    }

    private async Task<SignedInBundle> RegisterAndSignInAsync(string email, string role, string fullName)
    {
        var bundle = CreateClientBundle();
        var phone = role == "Landlord" ? "0912345678" : null;
        await bundle.Auth.RegisterAsync(new RegisterUserRequest(
            email, Password, fullName, role, phone, AcceptedTerms: true, TermsVersion: "1.0"));
        var tokens = await bundle.Auth.VerifyEmailAsync(
            new VerifyEmailRequest(email, _factory.EmailCapture.GetRequiredOtp(email)));
        await bundle.Session.SaveSessionAsync(tokens);
        return new SignedInBundle(tokens.User, bundle.Session, bundle.Auth, bundle.Reports, bundle.Admin);
    }

    private async Task<ClientBundle> SignInAdminAsync()
    {
        var bundle = CreateClientBundle();
        var tokens = await bundle.Auth.LoginAsync(new LoginRequest(AdminEmail, AdminPassword));
        await bundle.Session.SaveSessionAsync(tokens);
        return bundle;
    }

    private string SeedRoom(string id, string landlordId, string title, ListingStatus status)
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
        return id;
    }

    private sealed record ClientBundle(
        InMemorySessionStore Session,
        IAuthGateway Auth,
        IReportGateway Reports,
        IAdminGateway Admin);

    private sealed record SignedInBundle(
        UserProfileDto User,
        InMemorySessionStore Session,
        IAuthGateway Auth,
        IReportGateway Reports,
        IAdminGateway Admin);
}
