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

public partial class CompleteGoogleRegistrationPageModel : ObservableObject
{
    // BR-AUTH-03: Vietnamese phone ^(0|\+84)[0-9]{9}$
    private static readonly Regex PhoneRegex = new(@"^(0|\+84)[0-9]{9}$", RegexOptions.Compiled);

    private readonly IAuthGateway _authGateway;
    private readonly ISessionStore _sessionStore;
    private readonly INavigationService _navigation;
    private readonly IGooglePendingRegistrationStore _pendingStore;
    private readonly IPushRegistrationCoordinator? _pushRegistrationCoordinator;
    private readonly INotificationBadgeService? _notificationBadgeService;
    private readonly ITermsAcceptanceCoordinator? _termsCoordinator;

    private string? _idToken;
    private string? _deviceInfo;

    [ObservableProperty]
    public partial string Email { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FullName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Role { get; set; } = "Student";

    [ObservableProperty]
    public partial bool IsStudent { get; set; } = true;

    [ObservableProperty]
    public partial bool IsLandlord { get; set; } = false;

    [ObservableProperty]
    public partial string StudentCode { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string PhoneNumber { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsIctuEmail { get; set; } = false;

    [ObservableProperty]
    public partial string FullNameError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string PhoneNumberError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsAgreedToTerms { get; set; } = false;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTermsError))]
    public partial string TermsError { get; set; } = string.Empty;

    public bool HasTermsError => !string.IsNullOrWhiteSpace(TermsError);

    [ObservableProperty]
    public partial string GeneralError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasGeneralError { get; set; } = false;

    [ObservableProperty]
    public partial bool IsBusy { get; set; } = false;

    public string TitleText => AppResources.GetString("Auth_GoogleComplete_Title");
    public string SubtitleText => AppResources.GetString("Auth_GoogleComplete_Subtitle");
    public string VerifiedEmailLabelText => AppResources.GetString("Auth_GoogleComplete_VerifiedEmailLabel");
    public string RoleLabelText => AppResources.GetString("Auth_GoogleComplete_RoleLabel");
    public string StudentRoleText => AppResources.GetString("Auth_Role_Student");
    public string LandlordRoleText => AppResources.GetString("Auth_Role_Landlord");
    public string FullNameLabelText => AppResources.GetString("Auth_GoogleComplete_FullNameLabel");
    public string FullNamePlaceholderText => AppResources.GetString("Auth_GoogleComplete_FullNamePlaceholder");
    public string StudentCodeLabelText => AppResources.GetString("Auth_GoogleComplete_StudentCodeLabel");
    public string StudentCodePlaceholderText => AppResources.GetString("Auth_GoogleComplete_StudentCodePlaceholder");
    public string PhoneLabelText => AppResources.GetString("Auth_GoogleComplete_PhoneLabel");
    public string PhonePlaceholderText => AppResources.GetString("Auth_GoogleComplete_PhonePlaceholder");
    public string LandlordHintText => AppResources.GetString("Auth_GoogleComplete_LandlordHint");
    public string TermsPrefixText => AppResources.GetString("Auth_TermsPrefix");
    public string TermsLinkText => AppResources.GetString("Auth_TermsLink");
    public string TermsCheckboxAccessibilityText => AppResources.GetString("Auth_TermsCheckboxAccessibility");
    public string SubmitText => AppResources.GetString("Auth_GoogleComplete_Submit");
    public string CancelText => AppResources.GetString("Auth_GoogleComplete_Cancel");

    public CompleteGoogleRegistrationPageModel(
        IAuthGateway authGateway,
        ISessionStore sessionStore,
        INavigationService navigation,
        IGooglePendingRegistrationStore pendingStore,
        IPushRegistrationCoordinator? pushRegistrationCoordinator = null,
        INotificationBadgeService? notificationBadgeService = null,
        ITermsAcceptanceCoordinator? termsCoordinator = null)
    {
        _authGateway = authGateway ?? throw new ArgumentNullException(nameof(authGateway));
        _sessionStore = sessionStore ?? throw new ArgumentNullException(nameof(sessionStore));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _pendingStore = pendingStore ?? throw new ArgumentNullException(nameof(pendingStore));
        _pushRegistrationCoordinator = pushRegistrationCoordinator;
        _notificationBadgeService = notificationBadgeService;
        _termsCoordinator = termsCoordinator;

        _ = new WeakLocalizationSubscription<CompleteGoogleRegistrationPageModel>(
            this,
            static vm => vm.OnLocalizationChanged());
    }

    partial void OnIsAgreedToTermsChanged(bool value)
    {
        if (value && HasTermsError)
        {
            TermsError = string.Empty;
        }
    }

    private void OnLocalizationChanged()
    {
        OnPropertyChanged(nameof(TitleText));
        OnPropertyChanged(nameof(SubtitleText));
        OnPropertyChanged(nameof(VerifiedEmailLabelText));
        OnPropertyChanged(nameof(RoleLabelText));
        OnPropertyChanged(nameof(StudentRoleText));
        OnPropertyChanged(nameof(LandlordRoleText));
        OnPropertyChanged(nameof(FullNameLabelText));
        OnPropertyChanged(nameof(FullNamePlaceholderText));
        OnPropertyChanged(nameof(StudentCodeLabelText));
        OnPropertyChanged(nameof(StudentCodePlaceholderText));
        OnPropertyChanged(nameof(PhoneLabelText));
        OnPropertyChanged(nameof(PhonePlaceholderText));
        OnPropertyChanged(nameof(LandlordHintText));
        OnPropertyChanged(nameof(TermsPrefixText));
        OnPropertyChanged(nameof(TermsLinkText));
        OnPropertyChanged(nameof(TermsCheckboxAccessibilityText));
        OnPropertyChanged(nameof(SubmitText));
        OnPropertyChanged(nameof(CancelText));
    }

    public void InitializeFromPending()
    {
        var ctx = _pendingStore.Current;
        if (ctx is not null && string.Equals(_idToken, ctx.IdToken, StringComparison.Ordinal))
        {
            return;
        }

        FullNameError = string.Empty;
        PhoneNumberError = string.Empty;
        TermsError = string.Empty;
        IsAgreedToTerms = false;
        GeneralError = string.Empty;
        HasGeneralError = false;

        if (ctx is null)
        {
            _idToken = null;
            _deviceInfo = null;
            Email = string.Empty;
            FullName = string.Empty;
            StudentCode = string.Empty;
            PhoneNumber = string.Empty;
            IsIctuEmail = false;
            GeneralError = AppResources.GetString("Auth_GoogleComplete_SessionExpired");
            HasGeneralError = true;
            return;
        }

        _idToken = ctx.IdToken;
        _deviceInfo = ctx.DeviceInfo;
        Email = ctx.PendingRegistration.Email;
        FullName = ctx.PendingRegistration.FullName;
        IsIctuEmail = ctx.PendingRegistration.IsIctuEmail;
        StudentCode = ctx.PendingRegistration.SuggestedStudentCode ?? string.Empty;
        PhoneNumber = string.Empty;
        SelectStudent();
    }

    [RelayCommand]
    private void SelectStudent()
    {
        Role = "Student";
        IsStudent = true;
        IsLandlord = false;
        PhoneNumberError = string.Empty;
    }

    [RelayCommand]
    private void SelectLandlord()
    {
        Role = "Landlord";
        IsStudent = false;
        IsLandlord = true;
    }

    [RelayCommand]
    private async Task OpenTermsAsync()
    {
        _termsCoordinator?.PrepareForSignup(() => IsAgreedToTerms = true);
        await _navigation.GoToAsync(AppRoutes.TermsAndPrivacy);
    }

    [RelayCommand]
    private async Task CompleteRegistrationAsync()
    {
        if (IsBusy) return;

        FullNameError = string.Empty;
        PhoneNumberError = string.Empty;
        TermsError = string.Empty;
        GeneralError = string.Empty;
        HasGeneralError = false;

        if (string.IsNullOrWhiteSpace(_idToken))
        {
            GeneralError = AppResources.GetString("Auth_GoogleComplete_SessionExpired");
            HasGeneralError = true;
            return;
        }

        bool isValid = true;
        if (string.IsNullOrWhiteSpace(FullName) || FullName.Trim().Length > 100)
        {
            FullNameError = AppResources.GetString("Auth_FullNameMinLength");
            isValid = false;
        }

        if (IsLandlord)
        {
            if (string.IsNullOrWhiteSpace(PhoneNumber))
            {
                PhoneNumberError = AppResources.GetString("Auth_PhoneRequiredForLandlord");
                isValid = false;
            }
            else if (!PhoneRegex.IsMatch(PhoneNumber.Trim()))
            {
                PhoneNumberError = AppResources.GetString("Auth_PhoneInvalidVi");
                isValid = false;
            }
        }

        // BR-AUTH-08 (T13.8): block Google sign-up completion until Terms & Privacy are accepted.
        if (!IsAgreedToTerms)
        {
            TermsError = AppResources.GetString("Auth_TermsRequired");
            isValid = false;
        }

        if (!isValid) return;

        try
        {
            IsBusy = true;

            var request = new GoogleLoginRequest(
                IdToken: _idToken,
                Role: IsStudent ? "Student" : "Landlord",
                FullName: FullName.Trim(),
                PhoneNumber: IsLandlord ? PhoneNumber.Trim() : null,
                StudentCode: IsStudent && !string.IsNullOrWhiteSpace(StudentCode)
                    ? StudentCode.Trim().ToUpperInvariant()
                    : null,
                DeviceInfo: _deviceInfo,
                AcceptedTerms: true,
                TermsVersion: TermsAcceptanceCoordinator.CurrentTermsVersion);

            var result = await _authGateway.LoginWithGoogleAsync(request);
            if (result.Tokens is not null && !string.IsNullOrEmpty(result.Tokens.AccessToken))
            {
                var saved = await _sessionStore.SaveSessionAsync(result.Tokens);
                if (!saved)
                {
                    GeneralError = AppResources.GetString("Auth_SessionSaveFailed");
                    HasGeneralError = true;
                    return;
                }

                _pendingStore.Clear();
                _idToken = null;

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
            if (string.Equals(apiEx.ErrorCode, ProblemCodes.ForbiddenRole, StringComparison.Ordinal))
            {
                GeneralError = AppResources.GetString("Auth_GoogleAdminBlocked");
            }
            else if (string.Equals(apiEx.ErrorCode, ProblemCodes.InvalidToken, StringComparison.Ordinal))
            {
                GeneralError = AppResources.GetString("Auth_GoogleComplete_SessionExpired");
            }
            else
            {
                GeneralError = AuthErrorMessageMapper.Map(apiEx, "Auth_GoogleSignInFailed");
            }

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
    private async Task CancelAsync()
    {
        _pendingStore.Clear();
        _idToken = null;
        await _navigation.GoToAsync("//" + AppRoutes.Login);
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
