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

    // ----- US15: language picker sheet (SCR-ACC-03, UC-25, BR-I18N-01..03) -----
    // Replaces NavigateLanguageAsync_WhenVietnameseSelected_UpdatesLanguageNameAndBadge (ActionSheet removed per plan §5.3).

    private static ILanguageService CreateLanguageMock(string current = "en")
    {
        var service = Substitute.For<ILanguageService>();
        service.CurrentLanguage.Returns(current);
        service.SynchronizeAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        return service;
    }

    // A01: OpenLanguageSheetCommand opens sheet with 2 options (en, vi) and marks current selected
    [TestCase("en", true, false)]
    [TestCase("vi", false, true)]
    public void OpenLanguageSheetCommand_OpensSheetAndMarksCurrentSelected(string current, bool enSelected, bool viSelected)
    {
        var language = CreateLanguageMock(current);
        var model = new AccountPageModel(_authGateway, _sessionStore, languageService: language);

        model.OpenLanguageSheetCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(model.IsLanguageSheetOpen, Is.True);
            Assert.That(model.LanguageOptions, Has.Count.EqualTo(2));
            Assert.That(model.LanguageOptions[0].Code, Is.EqualTo("en"));
            Assert.That(model.LanguageOptions[0].IsSelected, Is.EqualTo(enSelected));
            Assert.That(model.LanguageOptions[0].AutomationId, Is.EqualTo("LanguageRowEn"));
            Assert.That(model.LanguageOptions[1].Code, Is.EqualTo("vi"));
            Assert.That(model.LanguageOptions[1].IsSelected, Is.EqualTo(viSelected));
            Assert.That(model.LanguageOptions[1].AutomationId, Is.EqualTo("LanguageRowVi"));
        });
    }

    // A02: SelectLanguageCommand("vi") calls ChangeLanguage("vi") once, closes sheet, updates LanguageName, triggers sync
    [Test]
    public async Task SelectLanguageCommand_WhenVietnameseSelected_ChangesLanguageClosesSheetAndSyncs()
    {
        var syncStarted = new TaskCompletionSource();
        var language = CreateLanguageMock("en");
        language.When(s => s.ChangeLanguage("vi")).Do(_ =>
        {
            language.CurrentLanguage.Returns("vi");
            RoomToRentRadar.Resources.Strings.LocalizedStrings.Instance.SetCulture(new System.Globalization.CultureInfo("vi-VN"));
        });
        language.SynchronizeAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            syncStarted.TrySetResult();
            return Task.CompletedTask;
        });

        var model = new AccountPageModel(_authGateway, _sessionStore, languageService: language);
        model.OpenLanguageSheetCommand.Execute(null);

        model.SelectLanguageCommand.Execute("vi");
        await syncStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Multiple(() =>
        {
            Assert.That(model.IsLanguageSheetOpen, Is.False);
            Assert.That(model.LanguageName, Is.EqualTo("Tiếng Việt"));
            Assert.That(model.RoleBadgeText, Is.EqualTo("Khách · chưa đăng nhập"));
        });
        language.Received(1).ChangeLanguage("vi");
        await language.Received(1).SynchronizeAsync(Arg.Any<CancellationToken>());
    }

    // A03: Selecting the already-selected row still closes sheet and calls ChangeLanguage
    [Test]
    public void SelectLanguageCommand_WhenCurrentLanguageSelected_ClosesSheetAndCallsChangeLanguage()
    {
        var language = CreateLanguageMock("en");
        var model = new AccountPageModel(_authGateway, _sessionStore, languageService: language);
        model.OpenLanguageSheetCommand.Execute(null);

        model.SelectLanguageCommand.Execute("en");

        Assert.That(model.IsLanguageSheetOpen, Is.False);
        language.Received(1).ChangeLanguage("en");
    }

    // A04: CloseLanguageSheetCommand closes sheet without changing language or syncing
    [Test]
    public async Task CloseLanguageSheetCommand_ClosesSheetWithoutCallingService()
    {
        var language = CreateLanguageMock("en");
        var model = new AccountPageModel(_authGateway, _sessionStore, languageService: language);
        model.OpenLanguageSheetCommand.Execute(null);

        model.CloseLanguageSheetCommand.Execute(null);

        Assert.That(model.IsLanguageSheetOpen, Is.False);
        language.DidNotReceive().ChangeLanguage(Arg.Any<string>());
        await language.DidNotReceive().SynchronizeAsync(Arg.Any<CancellationToken>());
    }

    // A05: Sample texts are formatted in each row's own culture regardless of active UI culture
    [TestCase("en-US")]
    [TestCase("vi-VN")]
    public void LanguageOptions_SampleText_AlwaysMatchesRowOwnCulture(string activeUiCulture)
    {
        RoomToRentRadar.Resources.Strings.LocalizedStrings.Instance.SetCulture(new System.Globalization.CultureInfo(activeUiCulture));
        var language = CreateLanguageMock(activeUiCulture.StartsWith("vi") ? "vi" : "en");
        var model = new AccountPageModel(_authGateway, _sessionStore, languageService: language);

        model.OpenLanguageSheetCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(model.LanguageOptions[0].Name, Is.EqualTo("English"));
            Assert.That(model.LanguageOptions[0].SampleText, Is.EqualTo("2,500,000 ₫ · 15 Nov 2026"));
            Assert.That(model.LanguageOptions[1].Name, Is.EqualTo("Tiếng Việt"));
            Assert.That(model.LanguageOptions[1].SampleText, Is.EqualTo("2.500.000 ₫ · 15/11/2026"));
        });
    }

    // A06: Guest user can open and select without blocking even if SynchronizeAsync is slow
    [Test]
    public void SelectLanguageCommand_AsGuestWithPendingSync_ReturnsImmediatelyAndClosesSheet()
    {
        var neverEndingSync = new TaskCompletionSource();
        var language = CreateLanguageMock("en");
        language.SynchronizeAsync(Arg.Any<CancellationToken>()).Returns(neverEndingSync.Task);

        var model = new AccountPageModel(_authGateway, _sessionStore, languageService: language);
        model.OpenLanguageSheetCommand.Execute(null);

        model.SelectLanguageCommand.Execute("vi");

        Assert.That(model.IsLanguageSheetOpen, Is.False);
        language.Received(1).ChangeLanguage("vi");
    }

    // A07: Title is always bilingual "Language / Ngôn ngữ"; subtitle switches with active language
    [Test]
    public void LanguageSheetText_TitleStaysBilingualAndSubtitleSwitchesWithCulture()
    {
        var model = new AccountPageModel(_authGateway, _sessionStore);

        RoomToRentRadar.Resources.Strings.LocalizedStrings.Instance.SetCulture(new System.Globalization.CultureInfo("en-US"));
        var enTitle = model.LanguageSheetTitleText;
        var enSubtitle = model.LanguageSheetSubtitleText;

        RoomToRentRadar.Resources.Strings.LocalizedStrings.Instance.SetCulture(new System.Globalization.CultureInfo("vi-VN"));
        var viTitle = model.LanguageSheetTitleText;
        var viSubtitle = model.LanguageSheetSubtitleText;

        Assert.Multiple(() =>
        {
            Assert.That(enTitle, Is.EqualTo("Language / Ngôn ngữ"));
            Assert.That(viTitle, Is.EqualTo("Language / Ngôn ngữ"));
            Assert.That(enSubtitle, Does.Contain("Applies to every screen right away"));
            Assert.That(viSubtitle, Does.Contain("Áp dụng ngay cho mọi màn hình"));
        });
    }

    // A08: After switching language, ItemLanguageText, LanguageName and RoleBadgeText update immediately
    [Test]
    public void SelectLanguageCommand_UpdatesAccountLabelsAndRoleBadgeImmediately()
    {
        var language = CreateLanguageMock("en");
        language.When(s => s.ChangeLanguage("vi")).Do(_ =>
        {
            language.CurrentLanguage.Returns("vi");
            RoomToRentRadar.Resources.Strings.LocalizedStrings.Instance.SetCulture(new System.Globalization.CultureInfo("vi-VN"));
        });

        var model = new AccountPageModel(_authGateway, _sessionStore, languageService: language);
        model.SelectLanguageCommand.Execute("vi");

        Assert.Multiple(() =>
        {
            Assert.That(model.ItemLanguageText, Is.EqualTo(RoomToRentRadar.Resources.Strings.AppResources.GetString("Account_Item_Language", new System.Globalization.CultureInfo("vi-VN"))));
            Assert.That(model.LanguageName, Is.EqualTo("Tiếng Việt"));
            Assert.That(model.RoleBadgeText, Is.EqualTo("Khách · chưa đăng nhập"));
        });
    }

    // A10: Opening when already open and closing when already closed are idempotent and do not throw
    [Test]
    public void LanguageSheetCommands_CalledRepeatedly_DoNotThrow()
    {
        var model = new AccountPageModel(_authGateway, _sessionStore);

        Assert.DoesNotThrow(() =>
        {
            model.CloseLanguageSheetCommand.Execute(null);
            model.OpenLanguageSheetCommand.Execute(null);
            model.OpenLanguageSheetCommand.Execute(null);
            model.CloseLanguageSheetCommand.Execute(null);
            model.CloseLanguageSheetCommand.Execute(null);
        });
        Assert.That(model.IsLanguageSheetOpen, Is.False);
    }

    // A11: SynchronizeAsync failure does not break SelectLanguageCommand
    [Test]
    public async Task SelectLanguageCommand_WhenSynchronizeThrows_DoesNotFailCommand()
    {
        var language = CreateLanguageMock("en");
        language.SynchronizeAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("network down")));
        var model = new AccountPageModel(_authGateway, _sessionStore, languageService: language);
        model.OpenLanguageSheetCommand.Execute(null);

        Assert.DoesNotThrow(() => model.SelectLanguageCommand.Execute("vi"));
        await Task.Delay(50);

        Assert.That(model.IsLanguageSheetOpen, Is.False);
        language.Received(1).ChangeLanguage("vi");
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

    [Test]
    public async Task NavigateMyReportsCommand_NavigatesToMyReportsAndLocalizesLabel()
    {
        string? navigatedRoute = null;
        var model = new AccountPageModel(_authGateway, _sessionStore)
        {
            NavigateOverride = route =>
            {
                navigatedRoute = route;
                return Task.CompletedTask;
            }
        };

        await model.NavigateMyReportsCommand.ExecuteAsync(null);
        RoomToRentRadar.Resources.Strings.LocalizedStrings.Instance.SetCulture(new System.Globalization.CultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(navigatedRoute, Is.EqualTo(AppRoutes.MyReports));
            Assert.That(model.ItemMyReportsText, Is.EqualTo("Báo cáo của tôi"));
        });
    }

    [Test]
    public void ThemeSheet_OpenSelectAndRelocalize_UpdatesThemeServiceAndLabels()
    {
        var preferences = new RoomToRentRadar.Client.Adapters.Mocks.InMemoryPreferencesStore();
        var applied = new List<string>();
        var applier = Substitute.For<IThemeApplier>();
        applier.When(a => a.Apply(Arg.Any<string>())).Do(c => applied.Add(c.Arg<string>()));
        var themeService = new RoomToRentRadar.Client.Adapters.Session.ThemeService(preferences, applier);

        var model = new AccountPageModel(_authGateway, _sessionStore, themeService: themeService);

        model.OpenThemeSheetCommand.Execute(null);
        Assert.Multiple(() =>
        {
            Assert.That(model.IsThemeSheetOpen, Is.True);
            Assert.That(model.ThemeOptions, Has.Count.EqualTo(3));
            Assert.That(model.ThemeOptions.Single(o => o.IsSelected).Code, Is.EqualTo("system"));
            Assert.That(model.ThemeName, Is.EqualTo("System default"));
        });

        model.SelectThemeCommand.Execute("dark");
        Assert.Multiple(() =>
        {
            Assert.That(model.IsThemeSheetOpen, Is.False);
            Assert.That(themeService.CurrentTheme, Is.EqualTo("dark"));
            Assert.That(applied, Is.EqualTo(new[] { "dark" }));
            Assert.That(model.ThemeName, Is.EqualTo("Dark"));
            Assert.That(model.ThemeOptions.Single(o => o.IsSelected).Code, Is.EqualTo("dark"));
        });

        RoomToRentRadar.Resources.Strings.LocalizedStrings.Instance.SetCulture(new System.Globalization.CultureInfo("vi-VN"));
        Assert.Multiple(() =>
        {
            Assert.That(model.ItemAppearanceText, Is.EqualTo("Giao diện"));
            Assert.That(model.ThemeName, Is.EqualTo("Tối"));
            Assert.That(model.AppearanceRowDescription, Is.EqualTo("Giao diện: Tối"));
            Assert.That(model.ThemeSheetTitleText, Is.EqualTo("Giao diện"));
        });

        model.SelectThemeCommand.Execute("unsupported");
        Assert.That(themeService.CurrentTheme, Is.EqualTo("dark"));
    }

    [Test]
    public void AccountSheets_OpeningThemeOrLanguageSheet_ClosesTheOtherSheet()
    {
        var language = CreateLanguageMock("en");
        var model = new AccountPageModel(_authGateway, _sessionStore, languageService: language);

        model.OpenLanguageSheetCommand.Execute(null);
        Assert.That(model.IsLanguageSheetOpen, Is.True);

        model.OpenThemeSheetCommand.Execute(null);
        Assert.Multiple(() =>
        {
            Assert.That(model.IsThemeSheetOpen, Is.True);
            Assert.That(model.IsLanguageSheetOpen, Is.False);
        });

        model.OpenLanguageSheetCommand.Execute(null);
        Assert.Multiple(() =>
        {
            Assert.That(model.IsLanguageSheetOpen, Is.True);
            Assert.That(model.IsThemeSheetOpen, Is.False);
        });
    }
}
