using System.ComponentModel;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Navigation.Core;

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
    public partial string Password { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ConfirmPassword { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsAgreedToTerms { get; set; } = false;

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

    public RegisterPageModel(
        IAuthGateway authGateway,
        ISessionStore sessionStore,
        INavigationService navigation)
    {
        _authGateway = authGateway ?? throw new ArgumentNullException(nameof(authGateway));
        _sessionStore = sessionStore ?? throw new ArgumentNullException(nameof(sessionStore));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        UpdateRoleState();
        _ = new WeakLocalizationSubscription(this);
    }

    partial void OnRoleChanged(string value)
    {
        UpdateRoleState();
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
    private async Task RegisterAsync()
    {
        if (IsBusy) return;

        FullNameError = string.Empty;
        EmailError = string.Empty;
        StudentCodeError = string.Empty;
        PhoneNumberError = string.Empty;
        PasswordError = string.Empty;
        ConfirmPasswordError = string.Empty;
        GeneralError = string.Empty;
        HasGeneralError = false;

        bool isValid = true;

        if (string.IsNullOrWhiteSpace(FullName) || FullName.Trim().Length < 2)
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

        if (!IsAgreedToTerms)
        {
            GeneralError = AppResources.GetString("Auth_TermsRequired");
            HasGeneralError = true;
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
                StudentCode: normalizedStudentCode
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

    [RelayCommand]
    private async Task NavigateToLoginAsync()
    {
        await _navigation.GoToAsync("//" + AppRoutes.Login);
    }

    private sealed class WeakLocalizationSubscription
    {
        private readonly WeakReference<RegisterPageModel> _target;

        public WeakLocalizationSubscription(RegisterPageModel target)
        {
            _target = new WeakReference<RegisterPageModel>(target);
            LocalizedStrings.Instance.PropertyChanged += OnPropertyChanged;
        }

        private void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (_target.TryGetTarget(out var target))
                target.UpdateRoleState();
            else
                LocalizedStrings.Instance.PropertyChanged -= OnPropertyChanged;
        }
    }
}
