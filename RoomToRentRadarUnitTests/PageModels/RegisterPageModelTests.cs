using System.Globalization;
using System.Net;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NUnit.Framework;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Navigation.Core;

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
}
