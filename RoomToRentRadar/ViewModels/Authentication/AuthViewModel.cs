using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;

namespace RoomToRentRadar.ViewModels.Authentication;

public partial class AuthViewModel : ObservableObject
#if ANDROID || IOS || MACCATALYST || WINDOWS
    , IQueryAttributable
#endif
{
    private readonly IAuthenticationPort _authenticationPort;
    private readonly IGoogleAuthAdapter _googleAuthAdapter;
    private readonly IAuthenticationSessionService _sessionService;
    private readonly IRouteGuardService _routeGuardService;
    private readonly INavigationService _navigationService;

    public AuthViewModel(
        IAuthenticationPort authenticationPort,
        IGoogleAuthAdapter googleAuthAdapter,
        IAuthenticationSessionService sessionService,
        IRouteGuardService routeGuardService,
        INavigationService navigationService)
    {
        ArgumentNullException.ThrowIfNull(authenticationPort);
        ArgumentNullException.ThrowIfNull(googleAuthAdapter);
        ArgumentNullException.ThrowIfNull(sessionService);
        ArgumentNullException.ThrowIfNull(routeGuardService);
        ArgumentNullException.ThrowIfNull(navigationService);

        _authenticationPort = authenticationPort;
        _googleAuthAdapter = googleAuthAdapter;
        _sessionService = sessionService;
        _routeGuardService = routeGuardService;
        _navigationService = navigationService;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoginView))]
    public partial bool IsSignUpView { get; set; }

    public bool IsLoginView => !IsSignUpView;

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial bool HasError { get; set; }

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    [ObservableProperty]
    public partial bool IsSuccess { get; set; }

    [ObservableProperty]
    public partial string? SuccessMessage { get; set; }

    [ObservableProperty]
    public partial string? ReturnUrl { get; set; }

    // Login fields
    [ObservableProperty]
    public partial string LoginEmail { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LoginPassword { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsPasswordHidden { get; set; } = true;

    [ObservableProperty]
    public partial bool IsConfirmPasswordHidden { get; set; } = true;

    [ObservableProperty]
    public partial string? LoginEmailError { get; set; }

    [ObservableProperty]
    public partial string? LoginPasswordError { get; set; }

    // Sign Up fields
    [ObservableProperty]
    public partial string SignUpEmail { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SignUpPassword { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SignUpConfirmPassword { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? SignUpEmailError { get; set; }

    [ObservableProperty]
    public partial string? SignUpPasswordError { get; set; }

    [ObservableProperty]
    public partial string? SignUpConfirmPasswordError { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStudentSelected))]
    [NotifyPropertyChangedFor(nameof(IsLandlordSelected))]
    public partial string? SelectedRole { get; set; }

    public bool IsStudentSelected => SelectedRole == UserRoleConstants.Student;
    public bool IsLandlordSelected => SelectedRole == UserRoleConstants.Landlord;

    [ObservableProperty]
    public partial string? RoleError { get; set; }

    // Google Role Selection Dialog fields
    [ObservableProperty]
    public partial bool IsRoleSelectionDialogOpen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGoogleStudentSelected))]
    [NotifyPropertyChangedFor(nameof(IsGoogleLandlordSelected))]
    public partial string? GoogleSelectedRole { get; set; }

    public bool IsGoogleStudentSelected => GoogleSelectedRole == UserRoleConstants.Student;
    public bool IsGoogleLandlordSelected => GoogleSelectedRole == UserRoleConstants.Landlord;

    [ObservableProperty]
    public partial string? GoogleRoleError { get; set; }

    [ObservableProperty]
    public partial string? PendingGoogleIdToken { get; set; }

    public Func<Task>? FlipToLoginHandler { get; set; }

    public Func<AuthUser, Task>? OnAuthenticationSuccessHandler { get; set; }

    /// <summary>
    /// Single decode point for the inbound returnUrl query parameter.
    /// </summary>
    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query is null)
        {
            return;
        }

        if ((query.TryGetValue("returnUrl", out var rawReturnUrl) ||
             query.TryGetValue("redirect", out rawReturnUrl)) &&
            rawReturnUrl is not null)
        {
            var rawString = rawReturnUrl.ToString();
            ReturnUrl = string.IsNullOrWhiteSpace(rawString)
                ? null
                : UnescapeQueryParameterOnce(rawString.Trim());
        }
    }

    private static string UnescapeQueryParameterOnce(string value)
    {
        try
        {
            return Uri.UnescapeDataString(value);
        }
        catch
        {
            return value;
        }
    }

    public string GetPostLoginRedirectRoute(AuthUser user) =>
        _routeGuardService.ResolvePostLoginRedirectRoute(ReturnUrl, user);

    [RelayCommand]
    public void ToggleForm()
    {
        ClearErrors();
        ClearAllFormFields();
        IsSignUpView = !IsSignUpView;
    }

    [RelayCommand]
    public void TogglePasswordVisibility()
    {
        IsPasswordHidden = !IsPasswordHidden;
    }

    [RelayCommand]
    public void ToggleConfirmPasswordVisibility()
    {
        IsConfirmPasswordHidden = !IsConfirmPasswordHidden;
    }

    [RelayCommand]
    public async Task SkipAuthAsync()
    {
        ReturnUrl = null;
        await _navigationService.GoToAsync($"//{AppRoutes.Home}");
    }

    [RelayCommand]
    public void SelectRole(string? role)
    {
        if (role is UserRoleConstants.Student or UserRoleConstants.Landlord)
        {
            SelectedRole = role;
            RoleError = null;
        }
    }

    [RelayCommand]
    public void SelectGoogleRole(string? role)
    {
        if (role is UserRoleConstants.Student or UserRoleConstants.Landlord)
        {
            GoogleSelectedRole = role;
            GoogleRoleError = null;
        }
    }

    [RelayCommand]
    public void CancelGoogleRole()
    {
        IsRoleSelectionDialogOpen = false;
        GoogleSelectedRole = null;
        GoogleRoleError = null;
        PendingGoogleIdToken = null;
    }

    [RelayCommand]
    public async Task SignInAsync(CancellationToken cancellationToken)
    {
        if (IsLoading) return;

        ClearStatus();

        if (!ValidateLoginForm())
        {
            return;
        }

        try
        {
            IsLoading = true;
            var normalizedEmail = LoginEmail.Trim().ToLowerInvariant();
            var request = new LoginWithEmailRequest(normalizedEmail, LoginPassword);

            var result = await _authenticationPort.LoginWithEmailAsync(request, cancellationToken);
            if (result.IsSuccess)
            {
                await CompleteAuthenticationAsync(result, "Signed in successfully!", cancellationToken);
            }
            else
            {
                SetError(result.ErrorMessage ?? "Sign in failed. Please check your credentials.");
            }
        }
        catch (Exception ex)
        {
            SetError(ex.Message);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    public async Task SignUpAsync(CancellationToken cancellationToken)
    {
        if (IsLoading) return;

        ClearStatus();

        if (!ValidateSignUpForm())
        {
            return;
        }

        try
        {
            IsLoading = true;
            var normalizedEmail = SignUpEmail.Trim().ToLowerInvariant();
            var request = new RegisterUserRequest(normalizedEmail, SignUpPassword, SelectedRole!);

            var result = await _authenticationPort.RegisterAsync(request, cancellationToken);
            if (result.IsSuccess)
            {
                SetSuccess("Account created successfully! You can now sign in.");

                // Auto-clear all form inputs on both Login and Register after successful account creation
                ClearAllFormFields();

                if (FlipToLoginHandler is not null)
                {
                    await FlipToLoginHandler.Invoke();
                }
            }
            else
            {
                // On failure: Retain inputs on Register form so user can correct them without retyping
                SetError(result.ErrorMessage ?? "Account creation failed.");
            }
        }
        catch (Exception ex)
        {
            SetError(ex.Message);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    public async Task GoogleSignInAsync(CancellationToken cancellationToken)
    {
        if (IsLoading) return;

        ClearStatus();

        try
        {
            IsLoading = true;
            var googleAuthResult = await _googleAuthAdapter.AuthenticateWithGoogleAsync(cancellationToken);

            if (!googleAuthResult.IsSuccess || string.IsNullOrWhiteSpace(googleAuthResult.IdToken))
            {
                SetError(googleAuthResult.ErrorMessage ?? "Google sign-in was canceled or failed. Please try again.");
                return;
            }

            var loginRequest = new LoginWithGoogleRequest(googleAuthResult.IdToken);
            var result = await _authenticationPort.LoginWithGoogleAsync(loginRequest, cancellationToken);

            if (result.IsSuccess)
            {
                await CompleteAuthenticationAsync(result, "Google sign-in successful!", cancellationToken);
            }
            else if (result.RequiresRoleSelection || !string.IsNullOrWhiteSpace(result.PendingGoogleIdToken))
            {
                // New user flow: Backend requires role selection
                PendingGoogleIdToken = result.PendingGoogleIdToken ?? googleAuthResult.IdToken;
                GoogleSelectedRole = null;
                GoogleRoleError = null;
                IsRoleSelectionDialogOpen = true;
            }
            else
            {
                SetError(result.ErrorMessage ?? "Google sign-in was canceled or failed. Please try again.");
            }
        }
        catch (Exception ex)
        {
            SetError(ex.Message);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    public async Task ConfirmGoogleRoleAsync(CancellationToken cancellationToken)
    {
        if (IsLoading) return;

        var roleError = AuthFormValidator.ValidateRegistrationRole(GoogleSelectedRole);
        if (roleError is not null)
        {
            GoogleRoleError = roleError;
            return;
        }

        if (string.IsNullOrWhiteSpace(PendingGoogleIdToken))
        {
            SetError("Google session expired. Please sign in again.");
            IsRoleSelectionDialogOpen = false;
            return;
        }

        try
        {
            IsLoading = true;
            var request = new LoginWithGoogleRequest(PendingGoogleIdToken, GoogleSelectedRole);
            var result = await _authenticationPort.LoginWithGoogleAsync(request, cancellationToken);

            if (result.IsSuccess)
            {
                IsRoleSelectionDialogOpen = false;
                PendingGoogleIdToken = null;
                await CompleteAuthenticationAsync(result, "Account created and signed in with Google!", cancellationToken);
            }
            else
            {
                GoogleRoleError = result.ErrorMessage;
            }
        }
        catch (Exception ex)
        {
            GoogleRoleError = ex.Message;
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task CompleteAuthenticationAsync(
        AuthResult result,
        string successMessage,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(result.AccessToken) && result.User is not null)
        {
            await _sessionService.SaveSessionAsync(
                result.AccessToken,
                result.RefreshToken ?? string.Empty,
                result.User,
                cancellationToken);
        }

        SetSuccess(successMessage);

        if (result.User is not null)
        {
            await HandlePostAuthenticationNavigationAsync(result.User);
        }
    }

    private async Task HandlePostAuthenticationNavigationAsync(AuthUser user)
    {
        var destinationRoute = GetPostLoginRedirectRoute(user);
        ReturnUrl = null;

        await _navigationService.GoToAsync(destinationRoute);

        if (OnAuthenticationSuccessHandler is not null)
        {
            await OnAuthenticationSuccessHandler.Invoke(user);
        }
    }

    public bool ValidateLoginForm()
    {
        LoginEmailError = AuthFormValidator.ValidateEmail(LoginEmail);
        LoginPasswordError = AuthFormValidator.ValidateLoginPassword(LoginPassword);
        return LoginEmailError is null && LoginPasswordError is null;
    }

    public bool ValidateSignUpForm()
    {
        SignUpEmailError = AuthFormValidator.ValidateEmail(SignUpEmail);
        SignUpPasswordError = AuthFormValidator.ValidateSignUpPassword(SignUpPassword);
        SignUpConfirmPasswordError = AuthFormValidator.ValidateConfirmPassword(SignUpPassword, SignUpConfirmPassword);
        RoleError = AuthFormValidator.ValidateRegistrationRole(SelectedRole);

        return SignUpEmailError is null &&
               SignUpPasswordError is null &&
               SignUpConfirmPasswordError is null &&
               RoleError is null;
    }

    public void ClearLoginFields()
    {
        LoginEmail = string.Empty;
        LoginPassword = string.Empty;
        LoginEmailError = null;
        LoginPasswordError = null;
        IsPasswordHidden = true;
    }

    public void ClearSignUpFields()
    {
        SignUpEmail = string.Empty;
        SignUpPassword = string.Empty;
        SignUpConfirmPassword = string.Empty;
        SelectedRole = null;
        SignUpEmailError = null;
        SignUpPasswordError = null;
        SignUpConfirmPasswordError = null;
        RoleError = null;
        IsConfirmPasswordHidden = true;
    }

    public void ClearAllFormFields()
    {
        ClearLoginFields();
        ClearSignUpFields();
    }

    public void ClearStatus()
    {
        ClearErrors();
        IsSuccess = false;
        SuccessMessage = null;
    }

    public void ClearErrors()
    {
        HasError = false;
        ErrorMessage = null;
        LoginEmailError = null;
        LoginPasswordError = null;
        SignUpEmailError = null;
        SignUpPasswordError = null;
        SignUpConfirmPasswordError = null;
        RoleError = null;
        GoogleRoleError = null;
    }

    private void SetError(string message)
    {
        IsSuccess = false;
        SuccessMessage = null;
        HasError = true;
        ErrorMessage = message;
    }

    private void SetSuccess(string message)
    {
        HasError = false;
        ErrorMessage = null;
        IsSuccess = true;
        SuccessMessage = message;
    }
}
