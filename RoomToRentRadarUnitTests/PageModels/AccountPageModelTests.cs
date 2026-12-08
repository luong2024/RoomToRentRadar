using System.Net;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NUnit.Framework;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Campuses;
using RoomToRentRadar.Services.Auth.Core;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadar.Services.Notifications.Core;

namespace RoomToRentRadarUnitTests.PageModels;

[TestFixture]
public class AccountPageModelTests
{
    private IAuthGateway _authGateway = null!;
    private ISessionStore _sessionStore = null!;

    [SetUp]
    public void SetUp()
    {
        _authGateway = Substitute.For<IAuthGateway>();
        _sessionStore = Substitute.For<ISessionStore>();
    }

    [TearDown]
    public void TearDown()
    {
        // Reset culture to en-US after each test to ensure test isolation
        RoomToRentRadar.Resources.Strings.LocalizedStrings.Instance.SetCulture(new System.Globalization.CultureInfo("en-US"));
    }

    [Test]
    public async Task InitializeAsync_WhenCachedUserExists_AppliesProfileAndSetsNotGuest()
    {
        // Arrange
        var cachedUser = new UserProfileDto(
            Id: Guid.NewGuid().ToString(),
            Email: "student@ictu.edu.vn",
            FullName: "Lê Minh",
            Role: "Student",
            AuthProvider: "Google",
            PhoneNumber: null,
            StudentCode: "DTC123456",
            IsVerified: true,
            CreatedAtUtc: DateTime.UtcNow,
            SelectedCampusId: "ictu",
            PreferredLanguage: "en-US");

        _sessionStore.GetCachedUserProfileAsync().Returns(cachedUser);
        _sessionStore.GetAccessTokenAsync().Returns((string?)null);

        var model = new AccountPageModel(_authGateway, _sessionStore);

        // Act
        await model.InitializeAsync();

        // Assert
        Assert.That(model.IsGuest, Is.False);
        Assert.That(model.DisplayName, Is.EqualTo("Lê Minh"));
        Assert.That(model.Email, Is.EqualTo("student@ictu.edu.vn"));
        Assert.That(model.Initials, Is.EqualTo("LM"));
        Assert.That(model.RoleBadgeText, Is.EqualTo("Student · signed in with Google"));
    }

    [Test]
    public async Task InitializeAsync_WhenNoCachedUser_KeepsGuestState()
    {
        // Arrange
        _sessionStore.GetCachedUserProfileAsync().Returns((UserProfileDto?)null);
        _sessionStore.GetAccessTokenAsync().Returns((string?)null);

        var model = new AccountPageModel(_authGateway, _sessionStore);

        // Act
        await model.InitializeAsync();

        // Assert
        Assert.That(model.IsGuest, Is.True);
        Assert.That(model.RoleBadgeText, Is.EqualTo("Guest · not signed in"));
    }

    [Test]
    public async Task InitializeAsync_WhenBackendReturnsProfile_RefreshesProfileData()
    {
        // Arrange
        var cachedUser = new UserProfileDto(
            Id: Guid.NewGuid().ToString(),
            Email: "landlord@gmail.com",
            FullName: "Nguyễn Văn Tuân",
            Role: "Landlord",
            AuthProvider: "EmailPassword",
            PhoneNumber: "0912345678",
            StudentCode: null,
            IsVerified: false,
            CreatedAtUtc: DateTime.UtcNow,
            SelectedCampusId: "ictu",
            PreferredLanguage: "vi-VN");

        var updatedUser = cachedUser with { IsVerified = true };

        _sessionStore.GetCachedUserProfileAsync().Returns(cachedUser);
        _sessionStore.GetAccessTokenAsync().Returns("valid-jwt-token");
        _authGateway.GetCurrentUserProfileAsync("valid-jwt-token").Returns(updatedUser);

        var model = new AccountPageModel(_authGateway, _sessionStore);

        // Act
        await model.InitializeAsync();

        // Assert
        Assert.That(model.IsGuest, Is.False);
        Assert.That(model.RoleBadgeText, Is.EqualTo("Landlord · verified"));
    }

    [Test]
    public async Task SignOutAsync_WhenCalled_RevokesTokenOnBackendAndClearsSessionAndNavigatesToExplore()
    {
        // T00.15 AC-4: sign-out returns to the guest tab set //explore (previously //login).
        // Arrange
        _sessionStore.GetRefreshTokenAsync().Returns("sample-refresh-token");
        _sessionStore.GetAccessTokenAsync().Returns("sample-access-token");

        string? navigatedRoute = null;
        var model = new AccountPageModel(_authGateway, _sessionStore)
        {
            NavigateOverride = route =>
            {
                navigatedRoute = route;
                return Task.CompletedTask;
            }
        };

        // Act
        await model.SignOutCommand.ExecuteAsync(null);

        // Assert
        await _authGateway.Received(1).RevokeTokenAsync(
            Arg.Is<RevokeTokenRequest>(r => r.RefreshToken == "sample-refresh-token"),
            "sample-access-token");

        await _sessionStore.Received(1).ClearSessionAsync();
        Assert.That(navigatedRoute, Is.EqualTo("//explore"));
        Assert.That(model.IsGuest, Is.True);
        Assert.That(model.DisplayName, Is.Empty);
    }

    [Test]
    public async Task SignOutAsync_WhenBackendThrowsException_StillClearsSessionAndNavigatesToExplore()
    {
        // Arrange
        _sessionStore.GetRefreshTokenAsync().Returns("sample-refresh-token");
        _sessionStore.GetAccessTokenAsync().Returns("sample-access-token");

        _authGateway.RevokeTokenAsync(Arg.Any<RevokeTokenRequest>(), Arg.Any<string>())
            .ThrowsAsync(new ApiException("Server error", HttpStatusCode.InternalServerError, "INTERNAL_ERROR"));

        string? navigatedRoute = null;
        var model = new AccountPageModel(_authGateway, _sessionStore)
        {
            NavigateOverride = route =>
            {
                navigatedRoute = route;
                return Task.CompletedTask;
            }
        };

        // Act
        await model.SignOutCommand.ExecuteAsync(null);

        // Assert
        await _sessionStore.Received(1).ClearSessionAsync();
        Assert.That(navigatedRoute, Is.EqualTo("//explore"));
        Assert.That(model.IsGuest, Is.True);
    }

    [Test]
    public async Task SignOutAsync_WithNavigationService_CallsSignOutToGuest()
    {
        // Arrange
        _sessionStore.GetRefreshTokenAsync().Returns("sample-refresh-token");
        _sessionStore.GetAccessTokenAsync().Returns("sample-access-token");
        var navigation = Substitute.For<INavigationService>();

        var model = new AccountPageModel(_authGateway, _sessionStore, navigation);

        // Act
        await model.SignOutCommand.ExecuteAsync(null);

        // Assert
        await navigation.Received(1).SignOutToGuestAsync();
        await _sessionStore.Received(1).ClearSessionAsync();
        Assert.That(model.IsGuest, Is.True);
    }

    [Test]
    public async Task Account_NoNavigationService_StillUsesNavigateOverride()
    {
        // Arrange
        string? navigatedRoute = null;
        var model = new AccountPageModel(_authGateway, _sessionStore)
        {
            NavigateOverride = route =>
            {
                navigatedRoute = route;
                return Task.CompletedTask;
            }
        };

        // Act
        await model.NavigateSavedSearchesCommand.ExecuteAsync(null);

        // Assert
        Assert.That(navigatedRoute, Is.EqualTo("saved-searches"));
    }

    [Test]
    public async Task NavigateLanguageAsync_WhenVietnameseSelected_UpdatesLanguageNameAndBadge()
    {
        // Arrange
        var model = new AccountPageModel(_authGateway, _sessionStore)
        {
            DisplayActionSheetOverride = (title, cancel, destruction, buttons) =>
                Task.FromResult("Tiếng Việt (vi-VN)")
        };

        // Act
        await model.NavigateLanguageCommand.ExecuteAsync(null);

        // Assert
        Assert.That(model.LanguageName, Is.EqualTo("Tiếng Việt"));
        Assert.That(model.RoleBadgeText, Is.EqualTo("Khách · chưa đăng nhập"));
    }

    [Test]
    public void SwitchLanguage_WhenAuthenticatedLandlord_UpdatesRoleBadgeToVietnamese()
    {
        // Arrange
        var user = new UserProfileDto(
            Id: Guid.NewGuid().ToString(),
            Email: "landlord@gmail.com",
            FullName: "Nguyễn Văn Tuân",
            Role: "Landlord",
            AuthProvider: "EmailPassword",
            PhoneNumber: "0912345678",
            StudentCode: null,
            IsVerified: true,
            CreatedAtUtc: DateTime.UtcNow,
            SelectedCampusId: "ictu",
            PreferredLanguage: "en-US");

        var model = new AccountPageModel(_authGateway, _sessionStore);
        model.ApplyUserProfile(user);

        // Act
        model.SwitchLanguage("vi-VN");

        // Assert
        Assert.That(model.LanguageName, Is.EqualTo("Tiếng Việt"));
        Assert.That(model.RoleBadgeText, Is.EqualTo("Chủ trọ · đã xác minh"));
    }

    // ----- T13.4: campus row (SCR-ACC-02, BR-CMP-02) -----

    private static ICampusSelectionService CampusService(string id)
    {
        var service = Substitute.For<ICampusSelectionService>();
        service.SelectedCampusId.Returns(id);
        return service;
    }

    [Test]
    public async Task NavigateCampus_NavigatesToAccountCampusRoute_NoAlert()
    {
        string? navigatedRoute = null;
        var alerts = 0;
        var model = new AccountPageModel(_authGateway, _sessionStore)
        {
            NavigateOverride = route =>
            {
                navigatedRoute = route;
                return Task.CompletedTask;
            },
            DisplayAlertOverride = (_, _, _) =>
            {
                alerts++;
                return Task.CompletedTask;
            }
        };

        await model.NavigateCampusCommand.ExecuteAsync(null);

        Assert.That(navigatedRoute, Is.EqualTo(AppRoutes.AccountCampus));
        Assert.That(alerts, Is.Zero);
    }

    [Test]
    public void CampusName_ShowsSelectedShortName()
    {
        var service = CampusService("TNUT");
        service.SelectedCampus.Returns(new CampusDto("TNUT", "Name", "TNUT-short", 21.5, 105.8, false));

        var model = new AccountPageModel(_authGateway, _sessionStore, campusSelection: service);

        Assert.That(model.CampusName, Is.EqualTo("TNUT-short"));
    }

    [Test]
    public void CampusName_UpdatesWhenSelectionChanged()
    {
        var service = CampusService("ICTU");
        var model = new AccountPageModel(_authGateway, _sessionStore, campusSelection: service);

        service.SelectedCampusId.Returns("TUMP");
        service.SelectedCampusChanged += Raise.Event();

        Assert.That(model.CampusName, Is.EqualTo("TUMP"));
        GC.KeepAlive(model);
    }

    [Test]
    public async Task Initialize_SynchronizesCampusAndLoadsNames()
    {
        var service = CampusService("ICTU");
        service.SynchronizeAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            service.SelectedCampusId.Returns("TNUE");
            return Task.CompletedTask;
        });
        var model = new AccountPageModel(_authGateway, _sessionStore, campusSelection: service);

        await model.InitializeAsync();

        await service.Received(1).SynchronizeAsync(Arg.Any<CancellationToken>());
        await service.Received(1).GetCampusesAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>());
        Assert.That(model.CampusName, Is.EqualTo("TNUE"));
    }

    [Test]
    public async Task Initialize_CampusLoadThrows_IsSwallowed()
    {
        var service = CampusService("TNUT");
        service.GetCampusesAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("offline", 0));
        var model = new AccountPageModel(_authGateway, _sessionStore, campusSelection: service);

        await model.InitializeAsync();

        Assert.That(model.CampusName, Is.EqualTo("TNUT"));
    }

    [Test]
    public async Task NoCampusService_StillWorks()
    {
        var model = new AccountPageModel(_authGateway, _sessionStore);

        await model.InitializeAsync();

        Assert.That(model.CampusName, Is.EqualTo("ICTU"));
    }

    [Test]
    public void DefaultCounters_AreEmptyUntilRealFeatureApisAreImplemented()
    {
        var model = new AccountPageModel(_authGateway, _sessionStore);

        Assert.Multiple(() =>
        {
            Assert.That(model.SavedSearchesCount, Is.Zero);
            Assert.That(model.NotificationsCount, Is.Empty);
        });
    }

    [Test]
    public void AccountPageModel_WhenDereferenced_IsNotRootedByLocalizedStrings()
    {
        WeakReference CreateWeakModel()
        {
            var model = new AccountPageModel(_authGateway, _sessionStore);
            return new WeakReference(model);
        }

        var weakRef = CreateWeakModel();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        RoomToRentRadar.Resources.Strings.LocalizedStrings.Instance.SetCulture(new System.Globalization.CultureInfo("vi-VN"));

        Assert.That(weakRef.IsAlive, Is.False, "AccountPageModel must not leak via LocalizedStrings.PropertyChanged.");
    }

    [Test]
    public void CultureChange_WhenGuest_UpdatesRoleBadgeText()
    {
        var model = new AccountPageModel(_authGateway, _sessionStore);

        RoomToRentRadar.Resources.Strings.LocalizedStrings.Instance.SetCulture(new System.Globalization.CultureInfo("vi-VN"));

        Assert.That(
            model.RoleBadgeText,
            Is.EqualTo(RoomToRentRadar.Resources.Strings.AppResources.GetString("Role_Guest", new System.Globalization.CultureInfo("vi-VN"))));
    }

    [Test]
    public void Construct_WhenCurrentCultureIsVietnamese_InitializesLanguageNameAndAppliesUserProfileInVietnamese()
    {
        RoomToRentRadar.Resources.Strings.LocalizedStrings.Instance.SetCulture(new System.Globalization.CultureInfo("vi-VN"));

        var model = new AccountPageModel(_authGateway, _sessionStore);
        model.ApplyUserProfile(new RoomToRentRadar.Ports.Contracts.Responses.Auth.UserProfileDto(
            "u-1",
            "student@ictu.edu.vn",
            "Nguyễn Văn A",
            "Student",
            "Google",
            null,
            "DTC123",
            true,
            DateTime.UtcNow));

        Assert.Multiple(() =>
        {
            Assert.That(model.LanguageName, Is.EqualTo("Tiếng Việt"));
            Assert.That(model.RoleBadgeText, Is.EqualTo("Sinh viên · đăng nhập bằng Google"));
        });
    }

    [Test]
    public async Task NotificationsBadgeAndPushCoordinator_SyncOnInitializeToggleAndSignOut()
    {
        var badgeService = Substitute.For<INotificationBadgeService>();
        badgeService.UnreadCount.Returns(120);
        var pushCoordinator = Substitute.For<IPushRegistrationCoordinator>();
        pushCoordinator.IsPushEnabled.Returns(true);
        pushCoordinator.SetPushEnabledAsync(false, Arg.Any<CancellationToken>()).Returns(false);

        var model = new AccountPageModel(
            _authGateway,
            _sessionStore,
            notificationBadgeService: badgeService,
            pushRegistrationCoordinator: pushCoordinator);

        await model.InitializeAsync();
        Assert.Multiple(() =>
        {
            Assert.That(model.NotificationsCount, Is.EqualTo("99+"));
            Assert.That(model.HasNotifications, Is.True);
            Assert.That(model.IsPushNotificationsEnabled, Is.True);
        });

        await model.SetPushNotificationsEnabledAsync(false);
        Assert.That(model.IsPushNotificationsEnabled, Is.False);
        await pushCoordinator.Received(1).SetPushEnabledAsync(false, Arg.Any<CancellationToken>());

        await model.SignOutCommand.ExecuteAsync(null);
        await pushCoordinator.Received(1).UnregisterOnSignOutAsync(Arg.Any<CancellationToken>());
        badgeService.Received(1).Clear();
    }

    [Test]
    public async Task SetPushNotificationsEnabledAsync_WhenPermissionDenied_ShowsPermissionDeniedHint()
    {
        var pushCoordinator = Substitute.For<IPushRegistrationCoordinator>();
        pushCoordinator.IsPushEnabled.Returns(false);
        pushCoordinator.SetPushEnabledAsync(true, Arg.Any<CancellationToken>()).Returns(true);
        pushCoordinator.LastPermissionDenied.Returns(true);

        var shownAlerts = new List<(string Title, string Message)>();
        var model = new AccountPageModel(
            _authGateway,
            _sessionStore,
            pushRegistrationCoordinator: pushCoordinator)
        {
            DisplayAlertOverride = (title, message, _) =>
            {
                shownAlerts.Add((title, message));
                return Task.CompletedTask;
            }
        };

        await model.SetPushNotificationsEnabledAsync(true);

        Assert.That(shownAlerts, Has.Count.EqualTo(1));
        Assert.That(shownAlerts[0].Message, Is.EqualTo(RoomToRentRadar.Resources.Strings.AppResources.GetString("Notifications_PushPermissionDeniedHint")));
    }

    [Test]
    public async Task NavigateHelpCommand_PreparesViewOnlyTermsAndNavigatesToTermsAndPrivacy()
    {
        var coordinator = new TermsAcceptanceCoordinator();
        coordinator.PrepareForSignup(() => { });
        string? navigatedRoute = null;

        var model = new AccountPageModel(_authGateway, _sessionStore, termsCoordinator: coordinator)
        {
            NavigateOverride = route =>
            {
                navigatedRoute = route;
                return Task.CompletedTask;
            }
        };

        await model.NavigateHelpCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(coordinator.Mode, Is.EqualTo(TermsDisplayMode.ViewOnly));
            Assert.That(navigatedRoute, Is.EqualTo(AppRoutes.TermsAndPrivacy));
        });
    }
}
