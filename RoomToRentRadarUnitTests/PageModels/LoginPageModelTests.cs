using System.Globalization;
using System.Net;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NUnit.Framework;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Auth.Core;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadarUnitTests.PageModels;

[TestFixture]
public class LoginPageModelTests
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
    public async Task LoginAsync_EmptyFields_SetsLocalizedValidationErrors()
    {
        var sut = new LoginPageModel(_authGateway, _sessionStore, _navigation);

        await sut.LoginCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(sut.EmailError, Is.EqualTo("Please enter your email address."));
            Assert.That(sut.PasswordError, Is.EqualTo("Please enter your password."));
        });
        await _authGateway.DidNotReceiveWithAnyArgs().LoginAsync(default!);
    }

    [Test]
    public async Task LoginAsync_WhenApiReturnsInvalidCredentials_MapsLocalizedErrorMessageInVietnamese()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        _authGateway.LoginAsync(Arg.Any<LoginRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("Bad credentials", HttpStatusCode.Unauthorized, "INVALID_CREDENTIALS"));

        var sut = new LoginPageModel(_authGateway, _sessionStore, _navigation)
        {
            Email = "student@ictu.edu.vn",
            Password = "Password123"
        };

        await sut.LoginCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(sut.HasGeneralError, Is.True);
            Assert.That(sut.GeneralError, Is.EqualTo("Email hoặc mật khẩu không đúng."));
            Assert.That(sut.IsBusy, Is.False);
        });
    }

    [Test]
    public async Task LoginAsync_ValidResponse_SavesSessionAndCompletesSignIn()
    {
        var tokens = new AuthTokensDto(
            "access-1",
            "refresh-1",
            DateTime.UtcNow.AddMinutes(30),
            DateTime.UtcNow.AddDays(7),
            new UserProfileDto("u1", "student@ictu.edu.vn", "Student", "Student", "Local", null, "DTC1", true, DateTime.UtcNow));

        _authGateway.LoginAsync(Arg.Any<LoginRequest>(), Arg.Any<CancellationToken>()).Returns(tokens);
        _sessionStore.SaveSessionAsync(tokens).Returns(true);

        var sut = new LoginPageModel(_authGateway, _sessionStore, _navigation)
        {
            Email = "student@ictu.edu.vn",
            Password = "Password123"
        };

        await sut.LoginCommand.ExecuteAsync(null);

        await _sessionStore.Received(1).SaveSessionAsync(tokens);
        await _navigation.Received(1).CompleteSignInAsync();
        Assert.That(sut.HasGeneralError, Is.False);
    }

    [Test]
    public void LoginPageModel_WhenDereferenced_IsNotRootedByLocalizedStrings()
    {
        WeakReference CreateWeakModel()
        {
            var model = new LoginPageModel(_authGateway, _sessionStore, _navigation);
            return new WeakReference(model);
        }

        var weakRef = CreateWeakModel();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.That(weakRef.IsAlive, Is.False, "LoginPageModel must not leak via LocalizedStrings.PropertyChanged.");
    }

    [Test]
    public async Task LoginAsync_WhenApiReturnsUnauthorizedWithoutMappedCode_MapsLocalizedSignInFailed()
    {
        _authGateway.LoginAsync(Arg.Any<LoginRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("Unauthorized", HttpStatusCode.Unauthorized, "UNAUTHORIZED"));

        var sut = new LoginPageModel(_authGateway, _sessionStore, _navigation)
        {
            Email = "student@ictu.edu.vn",
            Password = "Password123"
        };

        await sut.LoginCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(sut.HasGeneralError, Is.True);
            Assert.That(sut.GeneralError, Is.EqualTo(AppResources.GetString("Auth_SignInFailed", new CultureInfo("en-US"))));
        });
    }

    [Test]
    public async Task LoginWithGoogleAsync_CancelledByUser_ReturnsSilentlyWithoutError()
    {
        var googleClient = Substitute.For<IGoogleAuthClient>();
        googleClient.IsConfigured.Returns(true);
        googleClient.SignInAsync(Arg.Any<CancellationToken>()).Returns(GoogleAuthClientResult.Cancelled());

        var sut = new LoginPageModel(
            _authGateway,
            _sessionStore,
            _navigation,
            googleAuthClient: googleClient,
            googlePendingRegistrationStore: new GooglePendingRegistrationStore());

        await sut.LoginWithGoogleCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(sut.HasGeneralError, Is.False);
            Assert.That(sut.GeneralError, Is.Empty);
            Assert.That(sut.IsBusy, Is.False);
        });
        await _authGateway.DidNotReceiveWithAnyArgs().LoginWithGoogleAsync(default!);
    }

    [Test]
    public async Task LoginWithGoogleAsync_NewUserRequiresRegistration_StoresPendingContextAndNavigates()
    {
        var googleClient = Substitute.For<IGoogleAuthClient>();
        googleClient.IsConfigured.Returns(true);
        googleClient.SignInAsync(Arg.Any<CancellationToken>()).Returns(GoogleAuthClientResult.Succeeded("google-id-token-1"));

        var pendingStore = new GooglePendingRegistrationStore();
        var pending = new GooglePendingRegistrationDto("new@gmail.com", "New User", false, null);
        _authGateway.LoginWithGoogleAsync(Arg.Any<GoogleLoginRequest>(), Arg.Any<CancellationToken>())
            .Returns(new GoogleLoginResultDto(RequiresRegistration: true, Tokens: null, PendingRegistration: pending));

        var sut = new LoginPageModel(
            _authGateway,
            _sessionStore,
            _navigation,
            googleAuthClient: googleClient,
            googlePendingRegistrationStore: pendingStore);

        await sut.LoginWithGoogleCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(pendingStore.Current, Is.Not.Null);
            Assert.That(pendingStore.Current!.IdToken, Is.EqualTo("google-id-token-1"));
            Assert.That(pendingStore.Current.PendingRegistration.Email, Is.EqualTo("new@gmail.com"));
            Assert.That(sut.HasGeneralError, Is.False);
        });
        await _navigation.Received(1).GoToAsync(AppRoutes.GoogleCompleteRegistration);
    }

    [Test]
    public async Task LoginWithGoogleAsync_ExistingUser_SavesSessionAndCompletesSignIn()
    {
        var googleClient = Substitute.For<IGoogleAuthClient>();
        googleClient.IsConfigured.Returns(true);
        googleClient.SignInAsync(Arg.Any<CancellationToken>()).Returns(GoogleAuthClientResult.Succeeded("google-id-token-2"));

        var tokens = new AuthTokensDto(
            "access-g",
            "refresh-g",
            DateTime.UtcNow.AddMinutes(30),
            DateTime.UtcNow.AddDays(7),
            new UserProfileDto("u-g", "user@gmail.com", "User G", "Student", "Google", null, null, true, DateTime.UtcNow));

        _authGateway.LoginWithGoogleAsync(Arg.Any<GoogleLoginRequest>(), Arg.Any<CancellationToken>())
            .Returns(new GoogleLoginResultDto(RequiresRegistration: false, Tokens: tokens, PendingRegistration: null));
        _sessionStore.SaveSessionAsync(tokens).Returns(true);

        var sut = new LoginPageModel(
            _authGateway,
            _sessionStore,
            _navigation,
            googleAuthClient: googleClient,
            googlePendingRegistrationStore: new GooglePendingRegistrationStore());

        await sut.LoginWithGoogleCommand.ExecuteAsync(null);

        await _sessionStore.Received(1).SaveSessionAsync(tokens);
        await _navigation.Received(1).CompleteSignInAsync();
        Assert.That(sut.HasGeneralError, Is.False);
    }

    [Test]
    public async Task LoginWithGoogleAsync_AdminForbiddenRole_ShowsLocalizedAdminBlockedMessage()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        var googleClient = Substitute.For<IGoogleAuthClient>();
        googleClient.IsConfigured.Returns(true);
        googleClient.SignInAsync(Arg.Any<CancellationToken>()).Returns(GoogleAuthClientResult.Succeeded("admin-google-token"));

        _authGateway.LoginWithGoogleAsync(Arg.Any<GoogleLoginRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("Admin blocked", HttpStatusCode.Forbidden, "FORBIDDEN_ROLE"));

        var sut = new LoginPageModel(
            _authGateway,
            _sessionStore,
            _navigation,
            googleAuthClient: googleClient,
            googlePendingRegistrationStore: new GooglePendingRegistrationStore());

        await sut.LoginWithGoogleCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(sut.HasGeneralError, Is.True);
            Assert.That(sut.GeneralError, Is.EqualTo(AppResources.GetString("Auth_GoogleAdminBlocked", new CultureInfo("vi-VN"))));
        });
    }

    [Test]
    public void CultureChange_UpdatesLocalizedLoginLabels()
    {
        var sut = new LoginPageModel(_authGateway, _sessionStore, _navigation);
        Assert.That(sut.SignInTitleText, Is.EqualTo("Sign In"));
        Assert.That(sut.EmailLabelText, Is.EqualTo("Email Address *"));

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(sut.SignInTitleText, Is.EqualTo("Đăng nhập"));
            Assert.That(sut.EmailLabelText, Is.EqualTo("Địa chỉ email *"));
            Assert.That(sut.PasswordLabelText, Is.EqualTo("Mật khẩu *"));
            Assert.That(sut.SignInButtonText, Is.EqualTo("Đăng nhập"));
        });
    }

    [Test]
    public async Task LoginAsync_WhenEmailNotVerified_NavigatesToVerifyEmail()
    {
        _authGateway.LoginAsync(Arg.Any<LoginRequest>(), Arg.Any<CancellationToken>())
            .Returns<AuthTokensDto>(_ => throw new ApiException("Email not verified.", HttpStatusCode.Forbidden, ProblemCodes.EmailNotVerified));

        var sut = new LoginPageModel(_authGateway, _sessionStore, _navigation)
        {
            Email = "unverified@ictu.edu.vn",
            Password = "StrongPass123"
        };

        await sut.LoginCommand.ExecuteAsync(null);

        await _navigation.Received(1).GoToAsync(
            $"{AppRoutes.VerifyEmail}?email={Uri.EscapeDataString("unverified@ictu.edu.vn")}&cooldown=0");
        Assert.That(sut.HasGeneralError, Is.False);
    }
}
