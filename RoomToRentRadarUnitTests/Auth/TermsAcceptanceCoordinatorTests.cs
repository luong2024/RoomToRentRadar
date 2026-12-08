using RoomToRentRadar.Services.Auth.Core;

namespace RoomToRentRadarUnitTests.Auth;

[TestFixture]
public class TermsAcceptanceCoordinatorTests
{
    [Test]
    public void PrepareForSignup_ThenAccept_InvokesCallbackOnceAndResetsToViewOnly()
    {
        var sut = new TermsAcceptanceCoordinator();
        var calls = 0;

        sut.PrepareForSignup(() => calls++);
        Assert.That(sut.Mode, Is.EqualTo(TermsDisplayMode.AcceptForSignup));

        sut.Accept();
        Assert.Multiple(() =>
        {
            Assert.That(calls, Is.EqualTo(1));
            Assert.That(sut.Mode, Is.EqualTo(TermsDisplayMode.ViewOnly));
        });

        // Second Accept is a safe no-op
        sut.Accept();
        Assert.That(calls, Is.EqualTo(1));
    }

    [Test]
    public void PrepareForViewOnly_ClearsPendingSignupCallback()
    {
        var sut = new TermsAcceptanceCoordinator();
        var called = false;

        sut.PrepareForSignup(() => called = true);
        sut.PrepareForViewOnly();

        Assert.That(sut.Mode, Is.EqualTo(TermsDisplayMode.ViewOnly));
        sut.Accept();
        Assert.That(called, Is.False);
    }

    [Test]
    public void Clear_CancelsPendingSignupWithoutInvokingCallback()
    {
        var sut = new TermsAcceptanceCoordinator();
        var called = false;

        sut.PrepareForSignup(() => called = true);
        sut.Clear();

        Assert.That(sut.Mode, Is.EqualTo(TermsDisplayMode.ViewOnly));
        sut.Accept();
        Assert.That(called, Is.False);
    }
}
