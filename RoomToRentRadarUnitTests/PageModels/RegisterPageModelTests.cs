using System.Globalization;
using System.Net;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NUnit.Framework;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Auth.Core;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadar.Services.Notifications.Core;

namespace RoomToRentRadarUnitTests.PageModels;

[TestFixture]
public class RegisterPageModelTests
{
    private IAuthGateway _authGateway = null!;
    private ISessionStore _sessionStore = null!;
    private INavigationService _navigation = null!;

    [SetUp]
    public void SetUp()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
        _authGateway = Substitute.For<IAuthGateway>();
        _sessionStore = Substitute.For<ISessionStore>();
        _navigation = Substitute.For<INavigationService>();
    }

    [TearDown]
    public void TearDown()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
    }

    [Test]
    public void SwitchRole_AndCultureChange_UpdatesLocalizedRoleDisplayName()
    {
        var sut = new RegisterPageModel(_authGateway, _sessionStore, _navigation);

        Assert.That(sut.RoleDisplayName, Is.EqualTo("Student"));
        sut.SwitchRoleCommand.Execute(null);
        Assert.That(sut.RoleDisplayName, Is.EqualTo("Landlord"));

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        Assert.That(sut.RoleDisplayName, Is.EqualTo("Chủ trọ"));
    }

    [Test]
    public async Task RegisterAsync_WhenEmailTaken_MapsLocalizedErrorFromErrorMessageMapper()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        _authGateway.RegisterAsync(Arg.Any<RegisterUserRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("Email taken", HttpStatusCode.Conflict, "EMAIL_TAKEN"));

        var sut = new RegisterPageModel(_authGateway, _sessionStore, _navigation)
        {
            FullName = "Nguyễn Văn An",
            Email = "student@ictu.edu.vn",
            Password = "Password123",
            ConfirmPassword = "Password123",
            IsAgreedToTerms = true
        };

        await sut.RegisterCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(sut.HasGeneralError, Is.True);
            Assert.That(sut.GeneralError, Is.EqualTo("Email này đã được sử dụng."));
            Assert.That(sut.IsBusy, Is.False);
        });
    }

    [Test]
    public void RegisterPageModel_WhenDereferenced_IsNotRootedByLocalizedStrings()
    {
        WeakReference CreateWeakModel()
        {
            var model = new RegisterPageModel(_authGateway, _sessionStore, _navigation);
            return new WeakReference(model);
        }

        var weakRef = CreateWeakModel();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.That(weakRef.IsAlive, Is.False, "RegisterPageModel must not leak via LocalizedStrings.PropertyChanged.");
    }

    [Test]
    public async Task RegisterAsync_WhenApiReturnsForbiddenRole_MapsLocalizedRegisterFailed()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        _authGateway.RegisterAsync(Arg.Any<RegisterUserRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("Forbidden role", HttpStatusCode.Forbidden, "FORBIDDEN_ROLE"));

        var sut = new RegisterPageModel(_authGateway, _sessionStore, _navigation)
        {
            FullName = "Nguyễn Văn An",
            Email = "student@ictu.edu.vn",
            Password = "Password123",
            ConfirmPassword = "Password123",
            IsAgreedToTerms = true
        };

        await sut.RegisterCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(sut.HasGeneralError, Is.True);
            Assert.That(sut.GeneralError, Is.EqualTo(AppResources.GetString("Auth_RegisterFailed", new CultureInfo("vi-VN"))));
            Assert.That(sut.IsBusy, Is.False);
        });
    }

    [Test]
    public async Task RegisterAsync_WhenApiReturnsInternalServerError_MapsUnexpectedError()
    {
        _authGateway.RegisterAsync(Arg.Any<RegisterUserRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("Boom", HttpStatusCode.InternalServerError, "INTERNAL_ERROR"));

        var sut = new RegisterPageModel(_authGateway, _sessionStore, _navigation)
        {
            FullName = "Nguyễn Văn An",
            Email = "student@ictu.edu.vn",
            Password = "Password123",
            ConfirmPassword = "Password123",
            IsAgreedToTerms = true
        };

        await sut.RegisterCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(sut.HasGeneralError, Is.True);
            Assert.That(sut.GeneralError, Is.EqualTo(AppResources.GetString("Error_Unexpected", new CultureInfo("en-US"))));
        });
    }

    [Test]
    public async Task RegisterAsync_WithoutTermsAccepted_BlocksSignupWithInlineTermsError()
    {
        var sut = new RegisterPageModel(_authGateway, _sessionStore, _navigation)
        {
            FullName = "Nguyen Van An",
            Email = "student@ictu.edu.vn",
            Password = "Password123",
            ConfirmPassword = "Password123",
            IsAgreedToTerms = false
        };

        await sut.RegisterCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(sut.HasTermsError, Is.True);
            Assert.That(sut.TermsError, Is.Not.Empty);
            Assert.That(sut.HasGeneralError, Is.False);
        });
        await _authGateway.DidNotReceiveWithAnyArgs().RegisterAsync(default!);

        sut.IsAgreedToTerms = true;
        Assert.That(sut.HasTermsError, Is.False);
    }

    [Test]
    public async Task OpenTermsCommand_PreparesCoordinatorNavigatesAndAcceptsCheckbox()
    {
        var coordinator = new TermsAcceptanceCoordinator();
        var sut = new RegisterPageModel(_authGateway, _sessionStore, _navigation, coordinator);

        await sut.OpenTermsCommand.ExecuteAsync(null);

        await _navigation.Received(1).GoToAsync(AppRoutes.TermsAndPrivacy);
        Assert.That(coordinator.Mode, Is.EqualTo(TermsDisplayMode.AcceptForSignup));

        coordinator.Accept();
        Assert.That(sut.IsAgreedToTerms, Is.True);
    }

    [Test]
    public async Task RegisterAsync_ValidWithTermsAccepted_SendsTermsFieldsAndSyncsNotifications()
    {
        var push = Substitute.For<IPushRegistrationCoordinator>();
        var badge = Substitute.For<INotificationBadgeService>();
        var tokens = new AuthTokensDto(
            "jwt-1", "ref-1", DateTime.UtcNow.AddMinutes(30), DateTime.UtcNow.AddDays(7),
            new UserProfileDto("u-1", "student@ictu.edu.vn", "Nguyen Van An", "Student", "Local", null, null, true, DateTime.UtcNow));

        _authGateway.RegisterAsync(Arg.Any<RegisterUserRequest>(), Arg.Any<CancellationToken>()).Returns(tokens);
        _sessionStore.SaveSessionAsync(tokens, Arg.Any<CancellationToken>()).Returns(true);

        var sut = new RegisterPageModel(_authGateway, _sessionStore, _navigation, null, push, badge)
        {
            FullName = "Nguyen Van An",
            Email = "student@ictu.edu.vn",
            Password = "Password123",
            ConfirmPassword = "Password123",
            IsAgreedToTerms = true
        };

        await sut.RegisterCommand.ExecuteAsync(null);

        await _authGateway.Received(1).RegisterAsync(
            Arg.Is<RegisterUserRequest>(r =>
                r.AcceptedTerms
                && r.TermsVersion == TermsAcceptanceCoordinator.CurrentTermsVersion),
            Arg.Any<CancellationToken>());
        await push.Received(1).SyncOnSignedInAsync();
        await badge.Received(1).RefreshUnreadCountAsync();
    }

    [Test]
    public void PasswordRules_LiveChecklistFlagsUpdateWithPassword()
    {
        var sut = new RegisterPageModel(_authGateway, _sessionStore, _navigation);
        Assert.Multiple(() =>
        {
            Assert.That(sut.HasPasswordMinLength, Is.False);
            Assert.That(sut.HasPasswordUpper, Is.False);
            Assert.That(sut.HasPasswordLower, Is.False);
            Assert.That(sut.HasPasswordDigit, Is.False);
        });

        sut.Password = "Strong12";
        Assert.Multiple(() =>
        {
            Assert.That(sut.HasPasswordMinLength, Is.True);
            Assert.That(sut.HasPasswordUpper, Is.True);
            Assert.That(sut.HasPasswordLower, Is.True);
            Assert.That(sut.HasPasswordDigit, Is.True);
        });
    }
}
