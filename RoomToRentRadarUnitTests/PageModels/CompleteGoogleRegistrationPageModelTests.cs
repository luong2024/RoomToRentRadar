using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Services.Auth.Core;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadarUnitTests.PageModels;

[TestFixture]
public class CompleteGoogleRegistrationPageModelTests
{
    private IAuthGateway _authGateway = null!;
    private ISessionStore _sessionStore = null!;
    private INavigationService _navigation = null!;
    private GooglePendingRegistrationStore _pendingStore = null!;
    private CompleteGoogleRegistrationPageModel _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _authGateway = Substitute.For<IAuthGateway>();
        _sessionStore = Substitute.For<ISessionStore>();
        _navigation = Substitute.For<INavigationService>();
        _pendingStore = new GooglePendingRegistrationStore();
        _pendingStore.Set(new GooglePendingRegistrationContext(
            IdToken: "google-id-token-step2",
            PendingRegistration: new GooglePendingRegistrationDto(
                Email: "dtc235210045@ictu.edu.vn",
                FullName: "Nguyen Minh",
                IsIctuEmail: true,
                SuggestedStudentCode: "DTC235210045"),
            DeviceInfo: "Pixel 8"));

        _sut = new CompleteGoogleRegistrationPageModel(
            _authGateway,
            _sessionStore,
            _navigation,
            _pendingStore);
    }

    [Test]
    public void InitializeFromPending_PopulatesVerifiedEmailFullNameAndSuggestedStudentCode()
    {
        _sut.InitializeFromPending();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Email, Is.EqualTo("dtc235210045@ictu.edu.vn"));
            Assert.That(_sut.FullName, Is.EqualTo("Nguyen Minh"));
            Assert.That(_sut.IsIctuEmail, Is.True);
            Assert.That(_sut.StudentCode, Is.EqualTo("DTC235210045"));
            Assert.That(_sut.IsStudent, Is.True);
            Assert.That(_sut.IsLandlord, Is.False);
        });
    }

    [Test]
    public async Task CompleteRegistrationCommand_LandlordWithoutPhone_SetsPhoneErrorAndDoesNotCallGateway()
    {
        _sut.InitializeFromPending();
        _sut.SelectLandlordCommand.Execute(null);
        _sut.PhoneNumber = string.Empty;

        await _sut.CompleteRegistrationCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.PhoneNumberError, Is.Not.Empty);
            Assert.That(_sut.IsLandlord, Is.True);
        });
        await _authGateway.DidNotReceive().LoginWithGoogleAsync(Arg.Any<GoogleLoginRequest>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task CompleteRegistrationCommand_ValidStudent_SubmitsStep2SavesSessionClearsPendingAndCompletesSignIn()
    {
        _sut.InitializeFromPending();
        _sut.IsAgreedToTerms = true;
        var tokens = new AuthTokensDto(
            AccessToken: "jwt-1",
            RefreshToken: "ref-1",
            AccessTokenExpiresAtUtc: DateTime.UtcNow.AddMinutes(30),
            RefreshTokenExpiresAtUtc: DateTime.UtcNow.AddDays(7),
            User: new UserProfileDto(
                "u-1", "dtc235210045@ictu.edu.vn", "Nguyen Minh", "Student", "Google",
                null, "DTC235210045", true, DateTime.UtcNow));

        _authGateway.LoginWithGoogleAsync(Arg.Any<GoogleLoginRequest>(), Arg.Any<CancellationToken>())
            .Returns(new GoogleLoginResultDto(false, tokens));
        _sessionStore.SaveSessionAsync(tokens, Arg.Any<CancellationToken>()).Returns(true);

        await _sut.CompleteRegistrationCommand.ExecuteAsync(null);

        await _authGateway.Received(1).LoginWithGoogleAsync(
            Arg.Is<GoogleLoginRequest>(r =>
                r.IdToken == "google-id-token-step2"
                && r.Role == "Student"
                && r.FullName == "Nguyen Minh"
                && r.StudentCode == "DTC235210045"
                && r.AcceptedTerms
                && r.TermsVersion == TermsAcceptanceCoordinator.CurrentTermsVersion),
            Arg.Any<CancellationToken>());
        await _sessionStore.Received(1).SaveSessionAsync(tokens, Arg.Any<CancellationToken>());
        await _navigation.Received(1).CompleteSignInAsync();
        Assert.That(_pendingStore.Current, Is.Null);
    }

    [Test]
    public async Task CompleteRegistrationCommand_WithoutTermsAccepted_SetsInlineTermsErrorAndDoesNotCallGateway()
    {
        _sut.InitializeFromPending();
        _sut.IsAgreedToTerms = false;

        await _sut.CompleteRegistrationCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasTermsError, Is.True);
            Assert.That(_sut.TermsError, Is.Not.Empty);
        });
        await _authGateway.DidNotReceive().LoginWithGoogleAsync(Arg.Any<GoogleLoginRequest>(), Arg.Any<CancellationToken>());

        _sut.IsAgreedToTerms = true;
        Assert.That(_sut.HasTermsError, Is.False);
    }

    [Test]
    public async Task OpenTermsCommand_PreparesCoordinatorNavigatesAndChecksTermsOnAccept()
    {
        var coordinator = new TermsAcceptanceCoordinator();
        var sut = new CompleteGoogleRegistrationPageModel(
            _authGateway,
            _sessionStore,
            _navigation,
            _pendingStore,
            termsCoordinator: coordinator);
        sut.InitializeFromPending();

        await sut.OpenTermsCommand.ExecuteAsync(null);

        await _navigation.Received(1).GoToAsync(AppRoutes.TermsAndPrivacy);
        coordinator.Accept();
        Assert.That(sut.IsAgreedToTerms, Is.True);
    }

    [Test]
    public async Task CancelCommand_ClearsPendingStoreAndNavigatesBackToLogin()
    {
        _sut.InitializeFromPending();

        await _sut.CancelCommand.ExecuteAsync(null);

        Assert.That(_pendingStore.Current, Is.Null);
        await _navigation.Received(1).GoToAsync("//" + AppRoutes.Login);
    }

    [Test]
    public void InitializeFromPending_CalledAgainWithSameToken_PreservesUserEnteredFormState()
    {
        _sut.InitializeFromPending();
        _sut.SelectLandlordCommand.Execute(null);
        _sut.FullName = "Edited Landlord Name";
        _sut.PhoneNumber = "0912345678";

        // Simulates OnAppearing firing again after returning from another app.
        _sut.InitializeFromPending();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsLandlord, Is.True);
            Assert.That(_sut.IsStudent, Is.False);
            Assert.That(_sut.FullName, Is.EqualTo("Edited Landlord Name"));
            Assert.That(_sut.PhoneNumber, Is.EqualTo("0912345678"));
        });
    }
}
