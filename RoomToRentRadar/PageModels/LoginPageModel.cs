using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Auth.Core;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadar.Services.Notifications.Core;

namespace RoomToRentRadar.PageModels;

public partial class LoginPageModel : ObservableObject
{
    private static readonly Regex EmailRegex = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly IAuthGateway _authGateway;
    private readonly ISessionStore _sessionStore;
    private readonly INavigationService _navigation;
    private readonly IPushRegistrationCoordinator? _pushRegistrationCoordinator;
    private readonly INotificationBadgeService? _notificationBadgeService;
    private readonly IGoogleAuthClient? _googleAuthClient;
    private readonly IGooglePendingRegistrationStore? _googlePendingRegistrationStore;

    public Func<string>? DeviceModelOverride { get; set; }
    public Func<string, string, string, Task>? DisplayAlertOverride { get; set; }

    [ObservableProperty]
    public partial string Email { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Password { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EmailError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string PasswordError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string GeneralError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasGeneralError { get; set; } = false;

    [ObservableProperty]
    public partial bool IsBusy { get; set; } = false;

    public bool IsGoogleSignInVisible => true;

    public string TaglineText => AppResources.GetString("Auth_Tagline");
    public string SignInTitleText => AppResources.GetString("Auth_SignIn_Title");
    public string EmailLabelText => AppResources.GetString("Auth_EmailLabel");
    public string EmailPlaceholderText => AppResources.GetString("Auth_EmailPlaceholder");
    public string PasswordLabelText => AppResources.GetString("Auth_PasswordLabel");
    public string PasswordPlaceholderText => AppResources.GetString("Auth_PasswordPlaceholder");
    public string SignInButtonText => AppResources.GetString("Auth_SignIn_Title");
    public string ContinueWithGoogleText => AppResources.GetString("Auth_ContinueWithGoogle");
    public string OrSignInWithEmailText => AppResources.GetString("Auth_OrSignInWithEmail");
    public string DontHaveAccountText => AppResources.GetString("Auth_DontHaveAccount");
    public string SignUpNowText => AppResources.GetString("Auth_SignUpNow");
    public string ContinueAsGuestText => AppResources.GetString("Auth_ContinueAsGuest");

    public LoginPageModel(
        IAuthGateway authGateway,
        ISessionStore sessionStore,
        INavigationService navigation,
        IPushRegistrationCoordinator? pushRegistrationCoordinator = null,
        INotificationBadgeService? notificationBadgeService = null,
        IGoogleAuthClient? googleAuthClient = null,
        IGooglePendingRegistrationStore? googlePendingRegistrationStore = null)
    {
        _authGateway = authGateway ?? throw new ArgumentNullException(nameof(authGateway));
        _sessionStore = sessionStore ?? throw new ArgumentNullException(nameof(sessionStore));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _pushRegistrationCoordinator = pushRegistrationCoordinator;
        _notificationBadgeService = notificationBadgeService;
        _googleAuthClient = googleAuthClient;
        _googlePendingRegistrationStore = googlePendingRegistrationStore;

        _ = new WeakLocalizationSubscription<LoginPageModel>(this, static vm => vm.OnLocalizationChanged());
    }

    private void OnLocalizationChanged()
    {
        OnPropertyChanged(nameof(TaglineText));
        OnPropertyChanged(nameof(SignInTitleText));
        OnPropertyChanged(nameof(EmailLabelText));
        OnPropertyChanged(nameof(EmailPlaceholderText));
        OnPropertyChanged(nameof(PasswordLabelText));
        OnPropertyChanged(nameof(PasswordPlaceholderText));
        OnPropertyChanged(nameof(SignInButtonText));
        OnPropertyChanged(nameof(ContinueWithGoogleText));
        OnPropertyChanged(nameof(OrSignInWithEmailText));
        OnPropertyChanged(nameof(DontHaveAccountText));
        OnPropertyChanged(nameof(SignUpNowText));
        OnPropertyChanged(nameof(ContinueAsGuestText));
    }

    [RelayCommand]
    private async Task LoginAsync()
    {
        if (IsBusy) return;

        EmailError = string.Empty;
        PasswordError = string.Empty;
        GeneralError = string.Empty;
        HasGeneralError = false;

        bool isValid = true;

        if (string.IsNullOrWhiteSpace(Email))
        {
            EmailError = AppResources.GetString("Auth_EmailRequired");
            isValid = false;
        }
        else if (!EmailRegex.IsMatch(Email.Trim()))
        {
            EmailError = AppResources.GetString("Auth_EmailInvalid");
            isValid = false;
        }

        if (string.IsNullOrWhiteSpace(Password))
        {
            PasswordError = AppResources.GetString("Auth_PasswordRequired");
            isValid = false;
        }

        if (!isValid) return;

        try
        {
            IsBusy = true;
            var request = new LoginRequest(Email.Trim(), Password);
            var response = await _authGateway.LoginAsync(request);

            if (response != null && !string.IsNullOrEmpty(response.AccessToken))
            {
                var saved = await _sessionStore.SaveSessionAsync(response);
                if (!saved)
                {
                    GeneralError = AppResources.GetString("Auth_SessionSaveFailed");
                    HasGeneralError = true;
                    return;
                }

                try
                {
                    await _navigation.CompleteSignInAsync();
                    await SyncNotificationsAfterSignInAsync();
                }
                catch (Exception)
                {
                    GeneralError = AppResources.GetString("Auth_NavigationFailed");
                    HasGeneralError = true;
                }
            }
            else
            {
                GeneralError = AppResources.GetString("Auth_SignInFailed");
                HasGeneralError = true;
            }
        }
        catch (ApiException apiEx)
        {
            // BR-AUTH-09 (T13.11): unverified Local account routes straight to OTP verification screen.
            if (string.Equals(apiEx.ErrorCode, ProblemCodes.EmailNotVerified, StringComparison.Ordinal))
            {
                var targetEmail = Uri.EscapeDataString(Email.Trim());
                await _navigation.GoToAsync($"{AppRoutes.VerifyEmail}?email={targetEmail}&cooldown=0");
                return;
            }

            GeneralError = AuthErrorMessageMapper.Map(apiEx, "Auth_SignInFailed");
            HasGeneralError = true;
        }
        catch (HttpRequestException)
        {
            GeneralError = AppResources.GetString("Error_NETWORK_ERROR");
            HasGeneralError = true;
        }
        catch (Exception)
        {
            GeneralError = AppResources.GetString("Error_Unexpected");
            HasGeneralError = true;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task LoginWithGoogleAsync()
    {
        if (IsBusy) return;

        HasGeneralError = false;
        GeneralError = string.Empty;

        if (_googleAuthClient is null || !_googleAuthClient.IsConfigured)
        {
            GeneralError = AppResources.GetString("Auth_GoogleNotConfigured");
            HasGeneralError = true;
            return;
        }

        try
        {
            IsBusy = true;

            var oauthResult = await _googleAuthClient.SignInAsync();
            if (oauthResult.Status == GoogleAuthClientStatus.Cancelled)
            {
                return;
            }

            if (oauthResult.Status == GoogleAuthClientStatus.NotConfigured)
            {
                GeneralError = AppResources.GetString("Auth_GoogleNotConfigured");
                HasGeneralError = true;
                return;
            }

            if (oauthResult.Status != GoogleAuthClientStatus.Succeeded || string.IsNullOrWhiteSpace(oauthResult.IdToken))
            {
                GeneralError = AppResources.GetString("Auth_GoogleSignInFailed");
                HasGeneralError = true;
                return;
            }

            var deviceModel = GetDeviceModel();
            var request = new GoogleLoginRequest(oauthResult.IdToken, DeviceInfo: deviceModel);
            var response = await _authGateway.LoginWithGoogleAsync(request);

            if (response.RequiresRegistration && response.PendingRegistration is not null)
            {
                if (_googlePendingRegistrationStore is null)
                {
                    GeneralError = AppResources.GetString("Auth_GoogleSignInFailed");
                    HasGeneralError = true;
                    return;
                }

                _googlePendingRegistrationStore.Set(new GooglePendingRegistrationContext(
                    IdToken: oauthResult.IdToken,
                    PendingRegistration: response.PendingRegistration,
                    DeviceInfo: deviceModel));

                await _navigation.GoToAsync(AppRoutes.GoogleCompleteRegistration);
                return;
            }

            if (response.Tokens is not null && !string.IsNullOrEmpty(response.Tokens.AccessToken))
            {
                var saved = await _sessionStore.SaveSessionAsync(response.Tokens);
                if (!saved)
                {
                    GeneralError = AppResources.GetString("Auth_SessionSaveFailed");
                    HasGeneralError = true;
                    return;
                }

                try
                {
                    await _navigation.CompleteSignInAsync();
                    await SyncNotificationsAfterSignInAsync();
                }
                catch (Exception)
                {
                    GeneralError = AppResources.GetString("Auth_NavigationFailed");
                    HasGeneralError = true;
                }
            }
            else
            {
                GeneralError = AppResources.GetString("Auth_GoogleSignInFailed");
                HasGeneralError = true;
            }
        }
        catch (ApiException apiEx)
        {
            GeneralError = string.Equals(apiEx.ErrorCode, ProblemCodes.ForbiddenRole, StringComparison.Ordinal)
                ? AppResources.GetString("Auth_GoogleAdminBlocked")
                : AuthErrorMessageMapper.Map(apiEx, "Auth_GoogleSignInFailed");
            HasGeneralError = true;
        }
        catch (HttpRequestException)
        {
            GeneralError = AppResources.GetString("Error_NETWORK_ERROR");
            HasGeneralError = true;
        }
        catch (Exception)
        {
            GeneralError = AppResources.GetString("Error_Unexpected");
            HasGeneralError = true;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task NavigateToRegisterAsync()
    {
        await _navigation.GoToAsync(AppRoutes.RoleSelection);
    }

    [RelayCommand]
    private async Task ForgotPasswordAsync()
    {
        var title = AppResources.GetString("Auth_ForgotPasswordTitle");
        var message = AppResources.GetString("Auth_ForgotPasswordMessage");
        var ok = AppResources.GetString("Common_Ok");

        if (DisplayAlertOverride != null)
        {
            await DisplayAlertOverride(title, message, ok);
            return;
        }

#if !UNIT_TESTS
        if (Shell.Current != null)
        {
            await Shell.Current.DisplayAlertAsync(title, message, ok);
        }
#endif
    }

    [RelayCommand]
    private async Task ContinueAsGuestAsync()
    {
        await _navigation.GoToAsync("//" + AppRoutes.Explore);
    }

    private string GetDeviceModel()
    {
        if (DeviceModelOverride != null)
        {
            return DeviceModelOverride();
        }

#if !UNIT_TESTS
        return DeviceInfo.Current.Model;
#else
        return "UnitTestDevice";
#endif
    }

    private async Task SyncNotificationsAfterSignInAsync()
    {
        if (_pushRegistrationCoordinator != null)
        {
            await _pushRegistrationCoordinator.SyncOnSignedInAsync();
        }

        if (_notificationBadgeService != null)
        {
            _ = _notificationBadgeService.RefreshUnreadCountAsync();
        }
    }
}
