using System.Globalization;
using NSubstitute;
using NUnit.Framework;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Auth.Core;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadarUnitTests.PageModels;

[TestFixture]
public class TermsAndPrivacyPageModelTests
{
    private INavigationService _navigation = null!;
    private TermsAcceptanceCoordinator _coordinator = null!;

    [SetUp]
    public void SetUp()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
        _navigation = Substitute.For<INavigationService>();
        _coordinator = new TermsAcceptanceCoordinator();
    }

    [TearDown]
    public void TearDown()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
    }

    [Test]
    public void OnAppearing_AcceptForSignupMode_SetsIsAcceptModeTrue()
    {
        _coordinator.PrepareForSignup(() => { });
        var sut = new TermsAndPrivacyPageModel(_navigation, _coordinator);

        sut.OnAppearing();

        Assert.That(sut.IsAcceptMode, Is.True);
    }

    [Test]
    public void OnAppearing_ViewOnlyMode_SetsIsAcceptModeFalse()
    {
        _coordinator.PrepareForViewOnly();
        var sut = new TermsAndPrivacyPageModel(_navigation, _coordinator);

        sut.OnAppearing();

        Assert.That(sut.IsAcceptMode, Is.False);
    }

    [Test]
    public async Task AcceptCommand_InvokesCoordinatorCallbackAndNavigatesBack()
    {
        var accepted = false;
        _coordinator.PrepareForSignup(() => accepted = true);
        var sut = new TermsAndPrivacyPageModel(_navigation, _coordinator);
        sut.OnAppearing();

        await sut.AcceptCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(accepted, Is.True);
            Assert.That(_coordinator.Mode, Is.EqualTo(TermsDisplayMode.ViewOnly));
        });
        await _navigation.Received(1).GoToAsync("..");
    }

    [Test]
    public async Task CloseCommand_ClearsCoordinatorWithoutCallbackAndNavigatesBack()
    {
        var accepted = false;
        _coordinator.PrepareForSignup(() => accepted = true);
        var sut = new TermsAndPrivacyPageModel(_navigation, _coordinator);
        sut.OnAppearing();

        await sut.CloseCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(accepted, Is.False);
            Assert.That(_coordinator.Mode, Is.EqualTo(TermsDisplayMode.ViewOnly));
        });
        await _navigation.Received(1).GoToAsync("..");
    }

    [Test]
    public void OnDisappearing_ClearsPendingCoordinatorCallback()
    {
        var accepted = false;
        _coordinator.PrepareForSignup(() => accepted = true);
        var sut = new TermsAndPrivacyPageModel(_navigation, _coordinator);
        sut.OnAppearing();

        sut.OnDisappearing();
        _coordinator.Accept();

        Assert.Multiple(() =>
        {
            Assert.That(accepted, Is.False);
            Assert.That(_coordinator.Mode, Is.EqualTo(TermsDisplayMode.ViewOnly));
        });
    }

    [Test]
    public void CultureChange_UpdatesLocalizedTermsLabels()
    {
        var sut = new TermsAndPrivacyPageModel(_navigation, _coordinator);
        var changed = new List<string?>();
        sut.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        Assert.That(sut.TitleText, Is.EqualTo("Terms & Privacy"));
        Assert.That(sut.VersionBadgeText, Does.Contain(TermsAcceptanceCoordinator.CurrentTermsVersion));

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(sut.TitleText, Is.EqualTo("Điều khoản & Bảo mật"));
            Assert.That(sut.AcceptAndContinueText, Is.EqualTo("Đồng ý & Tiếp tục"));
            Assert.That(sut.CloseText, Is.EqualTo("Đóng"));
            Assert.That(changed, Does.Contain(nameof(TermsAndPrivacyPageModel.TitleText)));
            Assert.That(changed, Does.Contain(nameof(TermsAndPrivacyPageModel.VersionBadgeText)));
        });
    }
}
