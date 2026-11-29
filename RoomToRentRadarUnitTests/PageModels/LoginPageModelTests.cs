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

#if DEBUG
    [Test]
    public async Task LoginWithIctuSsoAsync_WhenApiReturnsInvalidToken_MapsLocalizedSsoFailed()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        _authGateway.LoginWithIctuSsoAsync(Arg.Any<IctuSsoLoginRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("Invalid SSO token", HttpStatusCode.Unauthorized, "INVALID_TOKEN"));

        var sut = new LoginPageModel(_authGateway, _sessionStore, _navigation);

        await sut.LoginWithIctuSsoCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(sut.HasGeneralError, Is.True);
            Assert.That(sut.GeneralError, Is.EqualTo(AppResources.GetString("Auth_SsoFailed", new CultureInfo("vi-VN"))));
            Assert.That(sut.IsBusy, Is.False);
        });
    }
#endif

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
}
