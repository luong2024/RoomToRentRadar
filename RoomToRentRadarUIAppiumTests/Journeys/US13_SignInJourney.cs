using RoomToRentRadarUIAppiumTests.Support;

namespace RoomToRentRadarUIAppiumTests.Journeys;

[TestFixture]
public sealed class US13_SignInJourney : JourneyBase
{
    [Test]
    public void SignIn_ValidDemoStudent_ShowsEmailOnAccount()
    {
        var creds = App.Settings.LoadDemoStudentCredentials();

        EnsureGuestState();
        App.Tap(Locators.AccountSignInButton);

        App.EnterText(Locators.LoginEmailInput, creds.Email);
        App.EnterText(Locators.LoginPasswordInput, creds.Password);
        App.Tap(Locators.LoginSignInButton);

        App.WaitUntilGone(Locators.LoginSignInButton, App.Settings.InitialLaunchTimeout);
        App.WaitForVisible(Locators.TabAccount);
        App.Tap(Locators.TabAccount);

        var emailLabel = App.WaitForVisible(Locators.AccountUserEmail);
        Assert.That(emailLabel.Text?.Trim(), Is.EqualTo(creds.Email).IgnoreCase);
    }

    [Test]
    public void SignIn_WrongPassword_StaysOnLoginWithErrorAndRemainsGuest()
    {
        var creds = App.Settings.LoadDemoStudentCredentials();

        EnsureGuestState();
        App.Tap(Locators.AccountSignInButton);

        App.EnterText(Locators.LoginEmailInput, creds.Email);
        App.EnterText(Locators.LoginPasswordInput, "WrongPassword#999");
        App.Tap(Locators.LoginSignInButton);

        Assert.That(App.WaitForVisible(Locators.LoginErrorBanner).Displayed, Is.True);
        Assert.That(App.IsVisibleNow(Locators.LoginSignInButton), Is.True);

        App.Tap(Locators.LoginContinueAsGuestButton);
        App.WaitForVisible(Locators.TabAccount);
        App.Tap(Locators.TabAccount);
        Assert.That(App.WaitForVisible(Locators.AccountGuestCard).Displayed, Is.True);
    }
}
