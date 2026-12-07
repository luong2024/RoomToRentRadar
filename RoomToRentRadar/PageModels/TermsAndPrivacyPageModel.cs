using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Auth.Core;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadar.PageModels;

/// <summary>
/// View model for SCR-AUTH-03 Terms of Service &amp; Privacy Policy (BR-AUTH-08, T13.8).
/// Supports read-only mode (from Account) and accept mode (from Register / CompleteGoogleRegistration).
/// </summary>
public partial class TermsAndPrivacyPageModel : ObservableObject
{
    private readonly INavigationService _navigation;
    private readonly ITermsAcceptanceCoordinator _coordinator;

    [ObservableProperty]
    public partial bool IsAcceptMode { get; set; }

    public string TitleText => AppResources.GetString("Terms_Title");
    public string VersionBadgeText => string.Format(
        AppResources.Culture ?? System.Globalization.CultureInfo.CurrentUICulture,
        AppResources.GetString("Terms_VersionBadge"),
        TermsAcceptanceCoordinator.CurrentTermsVersion);
    public string EffectiveDateText => AppResources.GetString("Terms_EffectiveDate");
    public string IntroText => AppResources.GetString("Terms_Intro");
    public string TosHeadingText => AppResources.GetString("Terms_Tos_Heading");
    public string TosBodyText => AppResources.GetString("Terms_Tos_Body");
    public string PrivacyHeadingText => AppResources.GetString("Terms_Privacy_Heading");
    public string PrivacyBodyText => AppResources.GetString("Terms_Privacy_Body");
    public string ContactHeadingText => AppResources.GetString("Terms_Contact_Heading");
    public string ContactBodyText => AppResources.GetString("Terms_Contact_Body");
    public string AcceptAndContinueText => AppResources.GetString("Terms_AcceptAndContinue");
    public string CloseText => AppResources.GetString("Common_Close");

    public TermsAndPrivacyPageModel(
        INavigationService navigation,
        ITermsAcceptanceCoordinator coordinator)
    {
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));

        _ = new WeakLocalizationSubscription<TermsAndPrivacyPageModel>(this, static vm => vm.OnLocalizationChanged());
    }

    public void OnAppearing()
    {
        IsAcceptMode = _coordinator.Mode == TermsDisplayMode.AcceptForSignup;
    }

    public void OnDisappearing()
    {
        _coordinator.Clear();
    }

    private void OnLocalizationChanged()
    {
        OnPropertyChanged(nameof(TitleText));
        OnPropertyChanged(nameof(VersionBadgeText));
        OnPropertyChanged(nameof(EffectiveDateText));
        OnPropertyChanged(nameof(IntroText));
        OnPropertyChanged(nameof(TosHeadingText));
        OnPropertyChanged(nameof(TosBodyText));
        OnPropertyChanged(nameof(PrivacyHeadingText));
        OnPropertyChanged(nameof(PrivacyBodyText));
        OnPropertyChanged(nameof(ContactHeadingText));
        OnPropertyChanged(nameof(ContactBodyText));
        OnPropertyChanged(nameof(AcceptAndContinueText));
        OnPropertyChanged(nameof(CloseText));
    }

    [RelayCommand]
    private async Task AcceptAsync()
    {
        _coordinator.Accept();
        await _navigation.GoToAsync("..");
    }

    [RelayCommand]
    private async Task CloseAsync()
    {
        _coordinator.Clear();
        await _navigation.GoToAsync("..");
    }
}
