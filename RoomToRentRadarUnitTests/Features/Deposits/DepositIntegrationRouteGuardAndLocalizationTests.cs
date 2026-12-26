using System.Collections;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Infrastructure.DependencyInjection;
using RoomToRentRadar.Infrastructure.Services;
using RoomToRentRadar.Models.Deposits;
using RoomToRentRadar.Models.RoomDetails;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Deposits;
using RoomToRentRadar.Services.RoomDetails;
using RoomToRentRadar.Services.RoomListings;
using RoomToRentRadar.ViewModels.Deposits;
using RoomToRentRadar.ViewModels.RoomDetails;
using RoomToRentRadar.ViewModels.RoomListings;
using RoomToRentRadar.Views.Deposits;
using static RoomToRentRadarUnitTests.Features.Deposits.DepositAttemptStoreAndCallbackTests;

namespace RoomToRentRadarUnitTests.Features.Deposits;

[TestFixture]
public sealed class DepositIntegrationRouteGuardAndLocalizationTests
{
    private CultureInfo _originalCulture = null!;

    [SetUp]
    public void SetUp()
    {
        _originalCulture = LocalizationResourceManager.Instance.CurrentCulture;
    }

    [TearDown]
    public void TearDown()
    {
        LocalizationResourceManager.Instance.SetCulture(_originalCulture);
    }

    [Test]
    public async Task RouteGuard_EnforcesStudentRoleAndPreservesGuestReturnUrlForDepositRoutes()
    {
        var student = new AuthUser(Guid.NewGuid(), "student@ictu.edu.vn", UserRoleConstants.Student, "Local", true);
        var landlord = new AuthUser(Guid.NewGuid(), "landlord@ictu.edu.vn", UserRoleConstants.Landlord, "Local", true);
        var admin = new AuthUser(Guid.NewGuid(), "admin@ictu.edu.vn", UserRoleConstants.Admin, "Local", true);

        var session = new FakeSessionState(user: null);
        var guard = new RouteGuardService(session);

        var guestDecision = await guard.InterceptNavigationAsync($"{AppRoutes.DepositCheckout}?roomId=room-101");
        Assert.Multiple(() =>
        {
            Assert.That(guestDecision.IsAllowed, Is.False);
            Assert.That(guestDecision.Status, Is.EqualTo(RouteAccessStatus.RequiresAuthentication));
            Assert.That(guestDecision.RedirectRoute, Does.StartWith($"//{AppRoutes.Login}?returnUrl="));
            Assert.That(guestDecision.RedirectRoute, Does.Contain("deposit-checkout"));
        });

        // Student logs in -> intended destination restores checkout route cleanly.
        var postLogin = guard.ResolvePostLoginRedirectRoute($"{AppRoutes.DepositCheckout}?roomId=room-101", student);
        Assert.That(postLogin, Is.EqualTo($"{AppRoutes.DepositCheckout}?roomId=room-101"));

        // Landlord & Admin are denied role access to both checkout and payment result.
        Assert.Multiple(() =>
        {
            Assert.That(guard.EvaluateRouteAccess(AppRoutes.DepositCheckout, student), Is.EqualTo(RouteAccessStatus.Allowed));
            Assert.That(guard.EvaluateRouteAccess(AppRoutes.DepositNotifications, student), Is.EqualTo(RouteAccessStatus.Allowed));
            Assert.That(guard.EvaluateRouteAccess(AppRoutes.DepositNotifications, landlord), Is.EqualTo(RouteAccessStatus.Allowed));
            Assert.That(guard.EvaluateRouteAccess(AppRoutes.DepositNotifications, admin), Is.EqualTo(RouteAccessStatus.AccessDeniedRoleMismatch));
            Assert.That(guard.EvaluateRouteAccess(AppRoutes.DepositNotifications, null), Is.EqualTo(RouteAccessStatus.RequiresAuthentication));
            Assert.That(guard.EvaluateRouteAccess(AppRoutes.DepositHistory, student), Is.EqualTo(RouteAccessStatus.Allowed));
            Assert.That(guard.EvaluateRouteAccess(AppRoutes.DepositHistory, landlord), Is.EqualTo(RouteAccessStatus.AccessDeniedRoleMismatch));
            Assert.That(guard.EvaluateRouteAccess(AppRoutes.DepositHistory, null), Is.EqualTo(RouteAccessStatus.RequiresAuthentication));
            Assert.That(guard.EvaluateRouteAccess(AppRoutes.DepositPaymentResult, student), Is.EqualTo(RouteAccessStatus.Allowed));
            Assert.That(guard.EvaluateRouteAccess(AppRoutes.DepositCheckout, landlord), Is.EqualTo(RouteAccessStatus.AccessDeniedRoleMismatch));
            Assert.That(guard.EvaluateRouteAccess(AppRoutes.DepositPaymentResult, landlord), Is.EqualTo(RouteAccessStatus.AccessDeniedRoleMismatch));
            Assert.That(guard.EvaluateRouteAccess(AppRoutes.DepositCheckout, admin), Is.EqualTo(RouteAccessStatus.AccessDeniedRoleMismatch));
            Assert.That(guard.EvaluateRouteAccess(AppRoutes.DepositPaymentResult, admin), Is.EqualTo(RouteAccessStatus.AccessDeniedRoleMismatch));
        });
    }

    [Test]
    public async Task DepositNotificationsShortcut_FollowsSessionAndOpensOnlyForParticipants()
    {
        var session = new Mock<IAuthenticationSessionService>();
        AuthUser? user = null;
        session.SetupGet(s => s.CurrentUser).Returns(() => user);
        session.SetupGet(s => s.IsAuthenticated).Returns(() => user is not null);
        var navigation = new Mock<INavigationService>();
        var coordinator = Mock.Of<IFavouritesCoordinator>();
        var store = new FavouritesListStore(Mock.Of<IFavouritesService>(), session.Object, coordinator, new FavouritesCache());
        var vm = new RoomListingsViewModel(Mock.Of<IRoomListingsService>(), Mock.Of<IErrorHandler>(), navigation.Object,
            session.Object, Mock.Of<IFavoriteFeedbackService>(), coordinator, store);
        Assert.That(vm.CanViewDepositNotifications, Is.False);
        await vm.OpenDepositNotificationsAsync();

        foreach (var role in new[] { UserRoleConstants.Student, UserRoleConstants.Landlord, UserRoleConstants.Admin })
        {
            user = new AuthUser(Guid.NewGuid(), "test@example.com", role, "Local", true);
            session.Raise(s => s.CurrentUserChanged += null, session.Object, user);
            Assert.That(vm.CanViewDepositNotifications, Is.EqualTo(role != UserRoleConstants.Admin));
            await vm.OpenDepositNotificationsAsync();
        }

        navigation.Verify(n => n.GoToAsync(AppRoutes.DepositNotifications), Times.Exactly(2));
    }

    [Test]
    public void DepositNotificationsShortcut_RoleCheckIsCaseInsensitive()
    {
        var session = new Mock<IAuthenticationSessionService>();
        AuthUser? user = null;
        session.SetupGet(s => s.CurrentUser).Returns(() => user);
        session.SetupGet(s => s.IsAuthenticated).Returns(() => user is not null);
        var vm = new RoomToRentRadar.ViewModels.RoomListings.RoomListingsViewModel(
            Mock.Of<IRoomListingsService>(), Mock.Of<IErrorHandler>(), Mock.Of<INavigationService>(), session.Object,
            Mock.Of<IFavoriteFeedbackService>(), Mock.Of<IFavouritesCoordinator>(),
            new FavouritesListStore(Mock.Of<IFavouritesService>(), session.Object, Mock.Of<IFavouritesCoordinator>(), new FavouritesCache()));

        foreach (var (role, expected) in new[]
        {
            (UserRoleConstants.Student.ToUpperInvariant(), true),
            (UserRoleConstants.Landlord.ToUpperInvariant(), true),
            (UserRoleConstants.Admin.ToUpperInvariant(), false)
        })
        {
            user = new AuthUser(Guid.NewGuid(), "test@example.com", role, "Local", true);
            Assert.That(vm.CanViewDepositNotifications, Is.EqualTo(expected), role);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task RoomDetailViewModel_DepositEntryPoint_RoutesResumeAccordingToAmountConfirmation(bool requiresReconfirmation)
    {
        var studentId = Guid.NewGuid();
        var txId = Guid.NewGuid();
        var navigatedRoutes = new List<string>();

        var room = new RoomDetailModel
        {
            Id = "room-101",
            Title = "Bright Studio Near ICTU",
            Price = 3_500_000m,
            Deposit = 1_500_000m,
            Status = ListingStatus.Available,
            IsAvailable = true,
            AvailableRoomCount = 1
        };

        var roomService = new Mock<IRoomDetailService>();
        roomService.Setup(s => s.GetRoomDetailAsync("room-101", It.IsAny<CancellationToken>())).ReturnsAsync(room);

        var sessionMock = new Mock<IAuthenticationSessionService>();
        var currentUser = (AuthUser?)null;
        long epoch = 1;
        sessionMock.SetupGet(s => s.IsAuthenticated).Returns(() => currentUser is not null);
        sessionMock.SetupGet(s => s.CurrentUser).Returns(() => currentUser);
        sessionMock.SetupGet(s => s.SessionEpoch).Returns(() => epoch);

        var favCoordinator = new Mock<IFavouritesCoordinator>();
        var favReader = new Mock<IFavouriteIdsReader>();
        favReader.Setup(f => f.GetMyFavouriteIdsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new HashSet<string>());
        var errorHandler = new Mock<IErrorHandler>();
        var storage = new InMemorySecureStorage();
        using var attemptStore = new SecureDepositAttemptStore(storage, sessionMock.Object);

        var vm = new RoomDetailViewModel(
            roomService.Object,
            errorHandler.Object,
            sessionMock.Object,
            favCoordinator.Object,
            favReader.Object,
            navigateAsync: route =>
            {
                navigatedRoutes.Add(route);
                return Task.CompletedTask;
            },
            depositAttemptStore: attemptStore);

        vm.RoomId = "room-101";
        await vm.LoadRoomDetailsCommand.ExecuteAsync(null);

        // Guest sees deposit button and tapping navigates to deposit-checkout (RouteGuard redirects guest to login).
        Assert.Multiple(() =>
        {
            Assert.That(vm.ShowDepositAction, Is.True);
            Assert.That(vm.CanStartDeposit, Is.True);
        });
        await vm.OpenDepositCheckoutCommand.ExecuteAsync(null);
        Assert.That(navigatedRoutes.Last(), Is.EqualTo($"{AppRoutes.DepositCheckout}?roomId=room-101"));

        // A student resumes through Checkout when the updated amount still needs confirmation.
        currentUser = new AuthUser(studentId, "student@ictu.edu.vn", UserRoleConstants.Student, "Local", true);
        epoch++;
        var now = DateTimeOffset.UtcNow;
        await attemptStore.SaveAttemptAsync(new DepositAttemptRecord(
            studentId, "room-101", "idem-1", txId, "DEP2026", "https://test-payment.momo.vn/v2/gateway/pay?t=1",
            "Pending", 1_500_000m, now, now.AddMinutes(15), now,
            AwaitingAmountReconfirmation: requiresReconfirmation));

        await vm.RefreshActiveDepositStatusAsync();
        Assert.That(vm.HasActiveDepositAttempt, Is.True);

        await vm.OpenDepositCheckoutCommand.ExecuteAsync(null);
        var expectedRoute = requiresReconfirmation
            ? $"{AppRoutes.DepositCheckout}?roomId=room-101"
            : $"{AppRoutes.DepositPaymentResult}?transactionId={txId:D}&triggerReconcile=true";
        Assert.That(navigatedRoutes.Last(), Is.EqualTo(expectedRoute));

        // Landlord does not see the Student deposit button.
        currentUser = new AuthUser(Guid.NewGuid(), "landlord@ictu.edu.vn", UserRoleConstants.Landlord, "Local", true);
        epoch++;
        sessionMock.Raise(s => s.CurrentUserChanged += null, sessionMock.Object, currentUser);
        Assert.Multiple(() =>
        {
            Assert.That(vm.ShowDepositAction, Is.False);
            Assert.That(vm.CanStartDeposit, Is.False);
        });
    }

    [Test]
    public void DependencyInjection_ResolvesDepositServicesAsSingletonsAndViewModelsAsTransient()
    {
        var services = new ServiceCollection();
        services.AddSingleton<ISecureStorageService, InMemorySecureStorage>();
        services.AddSingleton<IAuthSessionState>(new FakeSessionState(null));
        services.AddSingleton<IAuthenticationSessionService>(new Mock<IAuthenticationSessionService>().Object);
        services.AddSingleton<INavigationService>(new Mock<INavigationService>().Object);
        services.AddSingleton<IRoomDetailService>(new Mock<IRoomDetailService>().Object);
        services.AddTransient<RoomToRentRadar.Infrastructure.Api.AuthenticationHeaderHandler>();
        services.AddDepositPaymentInfrastructure();
        services.AddDepositPaymentFeature();

        using var provider = services.BuildServiceProvider();

        var svc1 = provider.GetRequiredService<IDepositPaymentService>();
        var svc2 = provider.GetRequiredService<IDepositPaymentService>();
        var store1 = provider.GetRequiredService<IDepositAttemptStore>();
        var store2 = provider.GetRequiredService<IDepositAttemptStore>();
        var coord1 = provider.GetRequiredService<IDepositPaymentCallbackCoordinator>();
        var coord2 = provider.GetRequiredService<IDepositPaymentCallbackCoordinator>();
        var checkoutVm1 = provider.GetRequiredService<DepositCheckoutViewModel>();
        var checkoutVm2 = provider.GetRequiredService<DepositCheckoutViewModel>();
        var resultVm1 = provider.GetRequiredService<DepositPaymentResultViewModel>();
        var resultVm2 = provider.GetRequiredService<DepositPaymentResultViewModel>();
        var notificationsVm1 = provider.GetRequiredService<DepositNotificationsViewModel>();
        var notificationsVm2 = provider.GetRequiredService<DepositNotificationsViewModel>();

        Assert.Multiple(() =>
        {
            Assert.That(svc1, Is.SameAs(svc2));
            Assert.That(store1, Is.SameAs(store2));
            Assert.That(coord1, Is.SameAs(coord2));
            Assert.That(checkoutVm1, Is.Not.SameAs(checkoutVm2));
            Assert.That(resultVm1, Is.Not.SameAs(resultVm2));
            Assert.That(notificationsVm1, Is.Not.SameAs(notificationsVm2));
            Assert.That(services.Any(s => s.ServiceType == typeof(DepositNotificationsPage) &&
                s.Lifetime == ServiceLifetime.Transient), Is.True);
        });
    }

    [Test]
    public void LocalizationAndCurrencyFormatting_ProvidesDistinctEnAndViStringsForAllDepositKeys()
    {
        string[] requiredKeys =
        [
            "Deposit_NotificationsTitle",
            "Deposit_NotificationsEmpty",
            "Deposit_NotificationsRefresh",
            "Deposit_NotificationsSandbox",
            "Deposit_NotificationsSucceeded",
            "Deposit_NotificationsExpired",
            "Deposit_NotificationsReview",
            "Deposit_RoomDetail_PayAction",
            "Deposit_RoomDetail_ResumeAction",
            "Deposit_Checkout_Title",
            "Deposit_Checkout_ConfirmAndPay",
            "Deposit_Result_Title",
            "Deposit_Status_Succeeded",
            "Deposit_Status_Pending",
            "Deposit_Status_Unknown",
            "Deposit_Status_Failed",
            "Deposit_Status_Cancelled",
            "Deposit_Status_Expired",
            "Deposit_Status_ManualReview",
            "Deposit_Status_Unrecognized",
            "Deposit_Result_RefreshAction",
            "Deposit_Result_RetryNewDepositAction",
            "Deposit_Error_Network",
            "Deposit_Error_SessionExpired",
            "Deposit_Error_RoomUnavailable",
            "Deposit_Error_TransactionNotFound",
            "Deposit_Error_RateLimited",
            "Deposit_Error_PaymentUnavailable",
            "Deposit_Error_NavigationFailed"
        ];

        var manager = LocalizationResourceManager.Instance;
        Assert.Multiple(() =>
        {
            foreach (var key in requiredKeys)
            {
                manager.SetCulture(new CultureInfo("en"));
                var en = manager[key];
                manager.SetCulture(new CultureInfo("vi"));
                var vi = manager[key];

                Assert.That(en, Is.Not.EqualTo(key), $"Missing EN translation for {key}");
                Assert.That(vi, Is.Not.EqualTo(key), $"Missing VI translation for {key}");
                Assert.That(vi, Is.Not.EqualTo(en), $"Expected localized VI text to differ from EN for {key}");
            }

            var enFormatted = DepositCurrencyFormatter.FormatAmount(1_500_000m, "VND", new CultureInfo("en"));
            var viFormatted = DepositCurrencyFormatter.FormatAmount(1_500_000m, "VND", new CultureInfo("vi"));
            Assert.That(enFormatted, Is.EqualTo("1,500,000 ₫"));
            Assert.That(viFormatted, Is.EqualTo("1.500.000 ₫"));
        });
    }

    [Test]
    public void Localization_DepositStringsStayInSyncAndLabelSandboxPaymentOptions()
    {
        string[] forbiddenTerms =
        [
            "sandbox",
            "demo",
            "simulated",
            "test environment",
            "test account",
            "no real money",
            "thử nghiệm",
            "mô phỏng",
            "tiền thật"
        ];

        var neutralEntries = ReadDepositResourceEntries(CultureInfo.InvariantCulture);
        var enEntries = ReadDepositResourceEntries(new CultureInfo("en"));
        var viEntries = ReadDepositResourceEntries(new CultureInfo("vi"));

        Assert.Multiple(() =>
        {
            Assert.That(neutralEntries, Is.Not.Empty);
            Assert.That(enEntries.Keys, Is.EquivalentTo(neutralEntries.Keys), "AppResources.en.resx deposit keys must match AppResources.resx.");
            Assert.That(viEntries.Keys, Is.EquivalentTo(neutralEntries.Keys), "AppResources.vi.resx deposit keys must match AppResources.resx.");

            foreach (var (cultureLabel, entries) in new[]
            {
                ("neutral", neutralEntries),
                ("en", enEntries),
                ("vi", viEntries)
            })
            {
                foreach (var (key, value) in entries)
                {
                    Assert.That(value, Is.Not.Empty, $"Empty value for {key} ({cultureLabel}).");
                    if (key is "Deposit_PaymentOptionsTitle" or "Deposit_PaymentQrDescription"
                        or "Deposit_SimulatedBankTitle" or "Deposit_NotificationsSandbox" or "Deposit_DemoQrTitle")
                    {
                        var expectedMarker = key is "Deposit_SimulatedBankTitle" or "Deposit_DemoQrTitle"
                            ? (cultureLabel == "vi" ? "mô phỏng" : "simulated")
                            : (cultureLabel == "vi" ? "thử nghiệm" : "sandbox");
                        Assert.That(value, Does.Contain(expectedMarker).IgnoreCase);
                        continue;
                    }

                    foreach (var forbidden in forbiddenTerms)
                    {
                        Assert.That(
                            value.Contains(forbidden, StringComparison.OrdinalIgnoreCase),
                            Is.False,
                            $"Deposit string '{key}' ({cultureLabel}) must not contain '{forbidden}', got: \"{value}\"");
                    }
                }
            }
        });
    }

    private static Dictionary<string, string> ReadDepositResourceEntries(CultureInfo culture)
    {
        var resourceSet = AppResources.ResourceManager.GetResourceSet(culture, createIfNotExists: true, tryParents: false);
        Assert.That(resourceSet, Is.Not.Null, $"Resource set missing for culture '{culture.Name}'.");

        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (DictionaryEntry entry in resourceSet!)
        {
            if (entry.Key is string key &&
                key.StartsWith("Deposit_", StringComparison.Ordinal) &&
                entry.Value is string value)
            {
                entries[key] = value;
            }
        }

        return entries;
    }
}
