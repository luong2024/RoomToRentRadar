using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Auth.Core;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadar.Services.Notifications.Core;

namespace RoomToRentRadar.PageModels;

#if !UNIT_TESTS
[QueryProperty(nameof(Role), "role")]
#endif
public partial class RegisterPageModel : ObservableObject
{
    private static readonly Regex EmailRegex = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    // BR-AUTH-03: Vietnamese phone ^(0|\+84)[0-9]{9}$
    private static readonly Regex PhoneRegex = new(@"^(0|\+84)[0-9]{9}$", RegexOptions.Compiled);

    private readonly IAuthGateway _authGateway;
    private readonly ISessionStore _sessionStore;
    private readonly INavigationService _navigation;
    private readonly ITermsAcceptanceCoordinator? _termsCoordinator;
    private readonly IPushRegistrationCoordinator? _pushRegistrationCoordinator;
    private readonly INotificationBadgeService? _notificationBadgeService;

    [ObservableProperty]
    public partial string Role { get; set; } = "Student";

    [ObservableProperty]
    public partial bool IsStudent { get; set; } = true;

    [ObservableProperty]
    public partial bool IsLandlord { get; set; } = false;

    [ObservableProperty]
    public partial string RoleDisplayName { get; set; } = AppResources.GetString("Auth_Role_Student");

    [ObservableProperty]
    public partial string FullName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Email { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StudentCode { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string PhoneNumber { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPasswordMinLength))]
    [NotifyPropertyChangedFor(nameof(HasPasswordUpper))]
    [NotifyPropertyChangedFor(nameof(HasPasswordLower))]
    [NotifyPropertyChangedFor(nameof(HasPasswordDigit))]
    public partial string Password { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ConfirmPassword { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsAgreedToTerms { get; set; } = false;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTermsError))]
    public partial string TermsError { get; set; } = string.Empty;

    public bool HasTermsError => !string.IsNullOrWhiteSpace(TermsError);

    // SCR-AUTH-02 / BR-AUTH-05: live password rule indicators
    public bool HasPasswordMinLength => Password.Length is >= 8 and <= 128;
    public bool HasPasswordUpper => Password.Any(char.IsUpper);
    public bool HasPasswordLower => Password.Any(char.IsLower);
    public bool HasPasswordDigit => Password.Any(char.IsDigit);

    [ObservableProperty]
    public partial string FullNameError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EmailError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StudentCodeError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string PhoneNumberError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string PasswordError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ConfirmPasswordError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string GeneralError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasGeneralError { get; set; } = false;

    [ObservableProperty]
    public partial bool IsBusy { get; set; } = false;

    // Localized UI labels (US15 / T13.8 / T13.9)
    public string TitleText => AppResources.GetString("Auth_Register_Title");
    public string RoleLabelText => AppResources.GetString("Auth_Register_RoleLabel");
    public string SwitchRoleText => AppResources.GetString("Auth_Register_SwitchRole");
    public string FullNameLabelText => AppResources.GetString("Auth_Register_FullNameLabel");
    public string FullNamePlaceholderText => AppResources.GetString("Auth_Register_FullNamePlaceholder");
    public string EmailLabelText => AppResources.GetString("Auth_EmailLabel");
    public string EmailPlaceholderText => AppResources.GetString("Auth_Register_EmailPlaceholder");
    public string StudentCodeLabelText => AppResources.GetString("Auth_GoogleComplete_StudentCodeLabel");
    public string StudentCodePlaceholderText => AppResources.GetString("Auth_GoogleComplete_StudentCodePlaceholder");
    public string PhoneLabelText => AppResources.GetString("Auth_GoogleComplete_PhoneLabel");
    public string PhonePlaceholderText => AppResources.GetString("Auth_GoogleComplete_PhonePlaceholder");
    public string LandlordHintText => AppResources.GetString("Auth_GoogleComplete_LandlordHint");
    public string PasswordLabelText => AppResources.GetString("Auth_PasswordLabel");
    public string PasswordPlaceholderText => AppResources.GetString("Auth_Register_PasswordPlaceholder");
    public string PasswordRuleLengthText => AppResources.GetString("Auth_PasswordRule_Length");
    public string PasswordRuleUpperText => AppResources.GetString("Auth_PasswordRule_Upper");
    public string PasswordRuleLowerText => AppResources.GetString("Auth_PasswordRule_Lower");
    public string PasswordRuleDigitText => AppResources.GetString("Auth_PasswordRule_Digit");
    public string ConfirmPasswordLabelText => AppResources.GetString("Auth_Register_ConfirmPasswordLabel");
    public string ConfirmPasswordPlaceholderText => AppResources.GetString("Auth_Register_ConfirmPasswordPlaceholder");
    public string TermsPrefixText => AppResources.GetString("Auth_TermsPrefix");
    public string TermsLinkText => AppResources.GetString("Auth_TermsLink");
    public string TermsCheckboxAccessibilityText => AppResources.GetString("Auth_TermsCheckboxAccessibility");
    public string SubmitText => AppResources.GetString("Auth_Register_Title");
    public string AlreadyHaveAccountText => AppResources.GetString("Auth_Register_AlreadyHaveAccount");
    public string SignInLinkText => AppResources.GetString("Auth_Register_SignInLink");

    public RegisterPageModel(
        IAuthGateway authGateway,
        ISessionStore sessionStore,
        INavigationService navigation,
        ITermsAcceptanceCoordinator? termsCoordinator = null,
        IPushRegistrationCoordinator? pushRegistrationCoordinator = null,
        INotificationBadgeService? notificationBadgeService = null)
    {
        _authGateway = authGateway ?? throw new ArgumentNullException(nameof(authGateway));
        _sessionStore = sessionStore ?? throw new ArgumentNullException(nameof(sessionStore));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _termsCoordinator = termsCoordinator;
        _pushRegistrationCoordinator = pushRegistrationCoordinator;
        _notificationBadgeService = notificationBadgeService;

        UpdateRoleState();
        _ = new WeakLocalizationSubscription<RegisterPageModel>(this, static vm => vm.OnLocalizationChanged());
    }

    partial void OnRoleChanged(string value)
    {
        UpdateRoleState();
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
        UpdateRoleState();
        OnPropertyChanged(nameof(TitleText));
        OnPropertyChanged(nameof(RoleLabelText));
        OnPropertyChanged(nameof(SwitchRoleText));
        OnPropertyChanged(nameof(FullNameLabelText));
        OnPropertyChanged(nameof(FullNamePlaceholderText));
        OnPropertyChanged(nameof(EmailLabelText));
        OnPropertyChanged(nameof(EmailPlaceholderText));
        OnPropertyChanged(nameof(StudentCodeLabelText));
        OnPropertyChanged(nameof(StudentCodePlaceholderText));
        OnPropertyChanged(nameof(PhoneLabelText));
        OnPropertyChanged(nameof(PhonePlaceholderText));
        OnPropertyChanged(nameof(LandlordHintText));
        OnPropertyChanged(nameof(PasswordLabelText));
        OnPropertyChanged(nameof(PasswordPlaceholderText));
        OnPropertyChanged(nameof(PasswordRuleLengthText));
        OnPropertyChanged(nameof(PasswordRuleUpperText));
        OnPropertyChanged(nameof(PasswordRuleLowerText));
        OnPropertyChanged(nameof(PasswordRuleDigitText));
        OnPropertyChanged(nameof(ConfirmPasswordLabelText));
        OnPropertyChanged(nameof(ConfirmPasswordPlaceholderText));
        OnPropertyChanged(nameof(TermsPrefixText));
        OnPropertyChanged(nameof(TermsLinkText));
        OnPropertyChanged(nameof(TermsCheckboxAccessibilityText));
        OnPropertyChanged(nameof(SubmitText));
        OnPropertyChanged(nameof(AlreadyHaveAccountText));
        OnPropertyChanged(nameof(SignInLinkText));
    }

    private void UpdateRoleState()
    {
        IsStudent = !string.Equals(Role, "Landlord", StringComparison.OrdinalIgnoreCase);
        IsLandlord = !IsStudent;
        RoleDisplayName = AppResources.GetString(IsStudent ? "Auth_Role_Student" : "Auth_Role_Landlord");
    }

    [RelayCommand]
    private void SwitchRole()
    {
        Role = IsStudent ? "Landlord" : "Student";
    }

    [RelayCommand]
    private async Task OpenTermsAsync()
    {
        _termsCoordinator?.PrepareForSignup(() => IsAgreedToTerms = true);
        await _navigation.GoToAsync(AppRoutes.TermsAndPrivacy);
    }

    [RelayCommand]
    private async Task RegisterAsync()
    {
        if (IsBusy) return;

        FullNameError = string.Empty;
        EmailError = string.Empty;
        StudentCodeError = string.Empty;
        PhoneNumberError = string.Empty;
        PasswordError = string.Empty;
        ConfirmPasswordError = string.Empty;
        TermsError = string.Empty;
        GeneralError = string.Empty;
        HasGeneralError = false;

        bool isValid = true;

        if (string.IsNullOrWhiteSpace(FullName) || FullName.Trim().Length > 100)
        {
            FullNameError = AppResources.GetString("Auth_FullNameMinLength");
            isValid = false;
        }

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

        // BR-AUTH-05: Password 8–128 chars with >= 1 upper, >= 1 lower, >= 1 digit
        if (string.IsNullOrWhiteSpace(Password))
        {
            PasswordError = AppResources.GetString("Auth_PasswordRequired");
            isValid = false;
        }
        else if (Password.Length < 8 || Password.Length > 128)
        {
            PasswordError = AppResources.GetString("Auth_PasswordLength");
            isValid = false;
        }
        else if (!Password.Any(char.IsUpper) || !Password.Any(char.IsLower) || !Password.Any(char.IsDigit))
        {
            PasswordError = AppResources.GetString("Auth_PasswordComplexity");
            isValid = false;
        }

        if (string.IsNullOrWhiteSpace(ConfirmPassword))
        {
            ConfirmPasswordError = AppResources.GetString("Auth_ConfirmPasswordRequired");
            isValid = false;
        }
        else if (Password != ConfirmPassword)
        {
            ConfirmPasswordError = AppResources.GetString("Auth_PasswordsDoNotMatch");
            isValid = false;
        }

        // BR-AUTH-08 (T13.8): block signup inline under checkbox until Terms & Privacy are accepted.
        if (!IsAgreedToTerms)
        {
            TermsError = AppResources.GetString("Auth_TermsRequired");
            isValid = false;
        }

        if (!isValid) return;

        try
        {
            IsBusy = true;
            var normalizedStudentCode = IsStudent && !string.IsNullOrWhiteSpace(StudentCode) ? StudentCode.Trim().ToUpperInvariant() : null;
            var normalizedPhone = !IsStudent && !string.IsNullOrWhiteSpace(PhoneNumber) ? PhoneNumber.Trim() : null;

            var request = new RegisterUserRequest(
                Email: Email.Trim(),
                Password: Password,
                FullName: FullName.Trim(),
                Role: IsStudent ? "Student" : "Landlord",
                PhoneNumber: normalizedPhone,
                StudentCode: normalizedStudentCode,
                AcceptedTerms: true,
                TermsVersion: TermsAcceptanceCoordinator.CurrentTermsVersion
            );

            var response = await _authGateway.RegisterAsync(request);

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
                GeneralError = AppResources.GetString("Auth_RegisterFailed");
                HasGeneralError = true;
            }
        }
        catch (ApiException apiEx)
        {
            GeneralError = AuthErrorMessageMapper.Map(apiEx, "Auth_RegisterFailed");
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

    private async Task SyncNotificationsAfterSignInAsync()
    {
        if (_pushRegistrationCoordinator != null)
        {
            await _pushRegistrationCoordinator.SyncOnSignedInAsync();
        }

        if (_notificationBadgeService != null)
        {
            await _notificationBadgeService.RefreshUnreadCountAsync();
        }
    }

    [RelayCommand]
    private async Task NavigateToLoginAsync()
    {
        await _navigation.GoToAsync("//" + AppRoutes.Login);
    }
}
