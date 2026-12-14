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
using RoomToRentRadar.Services.Favourites.Core;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadarUnitTests.PageModels;

[TestFixture]
public sealed class VerifyEmailPageModelTests
{
    private IAuthGateway _authGateway = null!;
    private ISessionStore _sessionStore = null!;
    private INavigationService _navigation = null!;
    private IDelayProvider _delayProvider = null!;
    private VerifyEmailPageModel _vm = null!;

    [SetUp]
    public void SetUp()
    {
        AppResources.Culture = new CultureInfo("en-US");
        _authGateway = Substitute.For<IAuthGateway>();
        _sessionStore = Substitute.For<ISessionStore>();
        _navigation = Substitute.For<INavigationService>();
        _delayProvider = Substitute.For<IDelayProvider>();
        _delayProvider.DelayAsync(Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);

        _vm = new VerifyEmailPageModel(_authGateway, _sessionStore, _navigation, _delayProvider)
        {
            Email = "student@ictu.edu.vn"
        };
    }

    [TearDown]
    public void TearDown()
    {
        _vm.Dispose();
    }

    [Test]
    public void OtpCode_SanitizesNonDigitsAndUpdatesSixSlots()
    {
        _vm.OtpCode = "12a-34b56789";

        Assert.That(_vm.OtpCode, Is.EqualTo("123456"));
        Assert.That(_vm.Digit0, Is.EqualTo("1"));
        Assert.That(_vm.Digit5, Is.EqualTo("6"));
        Assert.That(_vm.CanSubmit, Is.True);
    }

    [Test]
    public async Task VerifyCommand_ValidCode_SavesSessionAndCompletesSignIn()
    {
        var tokens = new AuthTokensDto(
            "jwt-token",
            "refresh-token",
            DateTime.UtcNow.AddMinutes(30),
            DateTime.UtcNow.AddDays(7),
            new UserProfileDto("u1", "student@ictu.edu.vn", "Student", "Student", "Local", null, null, true, DateTime.UtcNow));

        _authGateway.VerifyEmailAsync(Arg.Any<VerifyEmailRequest>(), Arg.Any<CancellationToken>())
            .Returns(tokens);
        _sessionStore.SaveSessionAsync(tokens, Arg.Any<CancellationToken>()).Returns(true);

        _vm.OtpCode = "123456";
        await _vm.VerifyCommand.ExecuteAsync(null);

        Assert.That(_vm.HasGeneralError, Is.False);
        await _sessionStore.Received(1).SaveSessionAsync(tokens, Arg.Any<CancellationToken>());
        await _navigation.Received(1).CompleteSignInAsync();
    }

    [Test]
    public async Task VerifyCommand_InvalidCodeError_MapsLocalizedMessage()
    {
        _authGateway.VerifyEmailAsync(Arg.Any<VerifyEmailRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("Bad code", HttpStatusCode.BadRequest, ProblemCodes.InvalidVerificationCode));

        _vm.OtpCode = "999999";
        await _vm.VerifyCommand.ExecuteAsync(null);

        Assert.That(_vm.HasGeneralError, Is.True);
        Assert.That(_vm.GeneralError, Is.EqualTo(AppResources.GetString("Error_INVALID_VERIFICATION_CODE")));
    }

    [Test]
    public async Task ResendCommand_Succeeds_ShowsBannerAndRunsCountdownToZero()
    {
        _authGateway.ResendEmailVerificationAsync(Arg.Any<ResendEmailVerificationRequest>(), Arg.Any<CancellationToken>())
            .Returns(new ResendVerificationResultDto("student@ictu.edu.vn", 600, 3));

        await _vm.ResendCommand.ExecuteAsync(null);
        await Task.Delay(30);

        Assert.That(_vm.HasSuccessMessage, Is.True);
        Assert.That(_vm.RemainingCooldownSeconds, Is.EqualTo(0));
        Assert.That(_vm.CanResend, Is.True);
        await _delayProvider.Received(3).DelayAsync(TimeSpan.FromSeconds(1), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task CooldownQuery_ValidNumericString_ParsesAndRunsCountdown()
    {
        _vm.CooldownQuery = "2";
        await Task.Delay(30);

        Assert.That(_vm.InitialCooldownSeconds, Is.EqualTo(2));
        Assert.That(_vm.RemainingCooldownSeconds, Is.EqualTo(0));
        await _delayProvider.Received(2).DelayAsync(TimeSpan.FromSeconds(1), Arg.Any<CancellationToken>());
    }

    [Test]
    public void IsOtpFocused_TracksActiveSlotIndexAsUserTypes()
    {
        _vm.IsOtpFocused = true;
        Assert.That(_vm.IsSlot0Active, Is.True);
        Assert.That(_vm.IsSlot1Active, Is.False);

        _vm.OtpCode = "12";
        Assert.That(_vm.IsSlot0Active, Is.False);
        Assert.That(_vm.IsSlot2Active, Is.True);

        _vm.OtpCode = "123456";
        Assert.That(_vm.IsSlot5Active, Is.True);

        _vm.IsOtpFocused = false;
        Assert.That(_vm.IsSlot5Active, Is.False);
    }

    [Test]
    public async Task ResumeCooldownIfNeeded_AfterCancel_ResumesFromRemainingSecondsToZero()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var callCount = 0;
        _delayProvider.DelayAsync(Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                var ct = ci.Arg<CancellationToken>();
                if (Interlocked.Increment(ref callCount) == 1)
                {
                    return gate.Task.WaitAsync(ct);
                }

                return Task.CompletedTask;
            });

        var initialTask = _vm.StartCooldownAsync(2);
        Assert.That(_vm.RemainingCooldownSeconds, Is.EqualTo(2));

        // Simulate OnDisappearing cancelling the active loop while cooldown > 0
        _vm.CancelCooldown();
        await initialTask;
        Assert.That(_vm.RemainingCooldownSeconds, Is.EqualTo(2));
        Assert.That(_vm.CanResend, Is.False);

        // Simulate OnAppearing resuming from remaining seconds
        _vm.ResumeCooldownIfNeeded();
        await Task.Delay(30);

        Assert.That(_vm.RemainingCooldownSeconds, Is.EqualTo(0));
        Assert.That(_vm.CanResend, Is.True);
    }
}
