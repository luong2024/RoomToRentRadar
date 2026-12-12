using RoomToRentRadarUIAppiumTests.Support;

namespace RoomToRentRadarUIAppiumTests.Journeys;

[TestFixture]
public sealed class US13_RegisterTermsJourney : JourneyBase
{
    [Test]
    public void Register_TermsRequiredThenAccepted_BlocksSubmitThenChecksBox()
    {
        EnsureGuestState();
        App.Tap(Locators.AccountRegisterButton);

        App.Tap(Locators.RoleStudentCard);
        App.ScrollToAndTap(Locators.RoleContinueButton);

        var uniqueEmail = $"e2e-{Guid.NewGuid():N}@example.com";
        App.EnterText(Locators.RegisterFullNameInput, "Nguyen Van Test");
        App.EnterText(Locators.RegisterEmailInput, uniqueEmail);

        App.ScrollToVisible(Locators.RegisterPasswordInput);
        App.EnterText(Locators.RegisterPasswordInput, "Student@1234");

        App.ScrollToVisible(Locators.RegisterConfirmPasswordInput);
        App.EnterText(Locators.RegisterConfirmPasswordInput, "Student@1234");

        // J5a: leave Terms unchecked -> submit -> terms error shown, stay on RegisterPage (BR-AUTH-08)
        var termsCheckbox = App.ScrollToVisible(Locators.RegisterTermsCheckBox);
        Assert.That(termsCheckbox.GetAttribute("checked"), Is.EqualTo("false"));

        App.ScrollToAndTap(Locators.RegisterSubmitButton);

        Assert.That(App.WaitForVisible(Locators.RegisterTermsError).Displayed, Is.True);
        Assert.That(App.IsVisibleNow(Locators.RegisterSubmitButton), Is.True);

        // J5b: open Terms -> "Accept & Continue" -> checkbox checked, error cleared; DO NOT re-submit (SMTP)
        App.Tap(Locators.RegisterTermsLink);
        App.Tap(Locators.TermsAcceptButton);

        var updatedCheckbox = App.WaitForVisible(Locators.RegisterTermsCheckBox);
        Assert.That(updatedCheckbox.GetAttribute("checked"), Is.EqualTo("true"));
        App.WaitUntilGone(Locators.RegisterTermsError);
    }
}
