using System.Net.Mail;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Abstractions.Auth;
using RoomToRentRadar.Services.Api;

namespace RoomToRentRadar.Features.Auth
{
    /// <summary>
    /// US01 / T01.2: shared PageModel of LoginPage and RegisterPage (each page gets its own transient instance).
    /// AC1: validates email format and password length on the device before calling the API.
    /// AC4: shows a friendly Vietnamese error (local validation, or the API message via <see cref="IAuthFeedback"/>).
    /// The token itself is stored and attached by ApiAuthService / AuthTokenHandler (AC3).
    /// </summary>
    public partial class AuthPageModel : ObservableObject, IQueryAttributable
    {
        private const int MinPasswordLength = 6;

        private readonly IAuthService _authService;
        private readonly ApiAuthService _googleAuth;
        private readonly IAuthFeedback _authFeedback;
        private readonly ILogger<AuthPageModel> _logger;
        private bool _returnToCaller;

        public AuthPageModel(IAuthService authService, IAuthFeedback authFeedback, ILogger<AuthPageModel> logger, ApiAuthService googleAuth)
        {
            _authService = authService;
            _authFeedback = authFeedback;
            _googleAuth = googleAuth;
            _logger = logger;
        }

        [ObservableProperty]
        public partial string Email { get; set; } = string.Empty;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(PasswordStrength), nameof(PasswordStrengthText), nameof(HasPassword))]
        public partial string Password { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string ConfirmPassword { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string FullName { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string Phone { get; set; } = string.Empty;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsTenant), nameof(IsLandlord))]
        public partial string RoleValue { get; set; } = Constants.UserRoles.Student;

        public bool IsLandlord => RoleValue == Constants.UserRoles.Landlord;
        public bool IsTenant => !IsLandlord;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasError))]
        public partial string? ErrorMessage { get; set; }

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(LoginCommand))]
        [NotifyCanExecuteChangedFor(nameof(ContinueWithGoogleCommand))]
        [NotifyCanExecuteChangedFor(nameof(RegisterCommand))]
        [NotifyCanExecuteChangedFor(nameof(GoToLoginCommand))]
        [NotifyCanExecuteChangedFor(nameof(GoToRegisterCommand))]
        [NotifyCanExecuteChangedFor(nameof(BrowseAsGuestCommand))]
        [NotifyPropertyChangedFor(nameof(CanEdit))]
        public partial bool IsBusy { get; set; }

        public bool HasError => !string.IsNullOrEmpty(ErrorMessage);
        public bool CanEdit => !IsBusy;
        public AuthCopy Copy => AuthCopy.Current;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasRentalNeeds))]
        public partial string RentalNeeds { get; set; } = string.Empty;

        public bool HasRentalNeeds => !string.IsNullOrWhiteSpace(RentalNeeds);

        private bool CanSubmit() => !IsBusy;

        [RelayCommand(CanExecute = nameof(CanSubmit))]
        private async Task LoginAsync()
        {
            ErrorMessage = null;
            ValidateField("LoginEmailEntry", registration: false);
            ValidateField("LoginPasswordEntry", registration: false);
            if (EmailError is not null || PasswordError is not null)
            {
                return;
            }

            await SubmitAsync(() => _authService.LoginAsync(Email, Password));
        }

        [RelayCommand(CanExecute = nameof(CanSubmit))]
        private async Task RegisterAsync()
        {
            ErrorMessage = null;
            foreach (var field in RegistrationFields)
                ValidateField(field, registration: true);

            ConsentError = AcceptTerms ? null : Copy.ConsentRequired;
            if (FullNameError is not null || PhoneError is not null || EmailError is not null ||
                PasswordError is not null || ConfirmPasswordError is not null || ConsentError is not null)
                return;

            var role = IsLandlord ? Constants.UserRoles.Landlord : Constants.UserRoles.Student;
            await SubmitAsync(() => _authService.RegisterAsync(FullName, Email, Password, NormalizePhone(Phone), role), registering: true);
        }

        [RelayCommand(CanExecute = nameof(CanSubmit))]
        private Task BrowseAsGuestAsync() => Shell.Current.GoToAsync(AuthNavigation.MapRoute);

        [RelayCommand(CanExecute = nameof(CanSubmit))]
        private Task GoToRegisterAsync() => NavigateToAuthPageAsync(Constants.Routes.Register);

        [RelayCommand(CanExecute = nameof(CanSubmit))]
        private Task GoToLoginAsync()
        {
            var shell = Shell.Current;
            var stack = shell.Navigation.NavigationStack;
            var previousIsLogin = stack.Count >= 2 && stack[^2] is LoginPage;
            return previousIsLogin || IsLoginRoot(shell)
                ? shell.GoToAsync("..")
                : NavigateToAuthPageAsync($"../{Constants.Routes.Login}");
        }

        private Task NavigateToAuthPageAsync(string route) => _returnToCaller
            ? Shell.Current.GoToAsync(route, new ShellNavigationQueryParameters { ["returnToCaller"] = true })
            : Shell.Current.GoToAsync(route);

        public void ApplyQueryAttributes(IDictionary<string, object> query)
        {
            _returnToCaller |= query.TryGetValue("returnToCaller", out var returnToCaller) && returnToCaller is true;
            if (query.TryGetValue("rentalNeeds", out var needs) && needs is string summary)
                RentalNeeds = summary;
        }

        private static bool IsLoginRoot(Shell shell) =>
            shell.CurrentItem?.CurrentItem?.CurrentItem?.Route == "login-menu";

        /// <summary>
        /// Where to go after signing in. When the login/register pages were pushed on top of another screen
        /// (e.g. "Đăng nhập để xem số" on the room detail, US03 AC4), pop them and return to that screen so it can
        /// reload with the token. When opened from the flyout (nothing underneath), go to Home as before.
        /// </summary>
        private string AfterSignInRoute()
        {
            var shell = Shell.Current;
            var authPages = shell.Navigation.NavigationStack.Skip(1).Reverse()
                .TakeWhile(page => page is LoginPage or RegisterPage).Count();

            return (_returnToCaller || !IsLoginRoot(shell)) && authPages > 0
                ? string.Join("/", Enumerable.Repeat("..", authPages))
                : $"//{Constants.Routes.Home}";
        }

        /// <summary>Calls the API once (IsBusy blocks double taps); on success returns to the previous screen or Home.</summary>
        private async Task SubmitAsync(Func<Task<UserAccount?>> authCall, bool registering = false)
        {
            if (IsBusy)
            {
                return;
            }

            try
            {
                IsBusy = true;
                ErrorMessage = null;

                var user = await authCall();
                if (user is null)
                {
                    var feedback = _authFeedback.LastErrorMessage;
                    if (registering && feedback == "Không thể đăng ký: email không hợp lệ hoặc đã được sử dụng.")
                    {
                        EmailError = Copy.Pick("Email không hợp lệ hoặc đã được sử dụng.", "This email is invalid or already in use.");
                    }
                    else
                    {
                        ErrorMessage = feedback ?? (registering
                            ? Copy.Pick("Chưa tạo được tài khoản. Hãy thử lại.", "Couldn't create your account. Try again.")
                            : Copy.Pick("Đăng nhập chưa thành công. Hãy thử lại.", "Sign-in failed. Please try again."));
                    }
                    return;
                }

                _touchedFields.Clear();
                Password = string.Empty;
                ConfirmPassword = string.Empty;
                await Shell.Current.GoToAsync(registering ? AuthNavigation.MapRoute : AfterSignInRoute());
            }
            catch (Exception ex)
            {
                // ApiAuthService already turns network/API errors into messages; this only catches the unexpected.
                _logger.LogError(ex, "Unexpected error during sign-in/registration.");
                ErrorMessage = AuthCopy.Current.Pick("Đã có lỗi xảy ra. Vui lòng thử lại sau.", "Something went wrong. Please try again.");
            }
            finally
            {
                IsBusy = false;
            }
        }

        // ---------------------------------------------------------------------
        // AC1: client-side validation (the API validates again on the server)
        // ---------------------------------------------------------------------

        private string? ValidateEmail()
        {
            var email = Email?.Trim() ?? string.Empty;
            if (email.Length == 0)
            {
                return AuthCopy.Current.Pick("Vui lòng nhập email.", "Enter your email address.");
            }

            return MailAddress.TryCreate(email, out var address) && address.Address == email && address.Host.Contains('.')
                ? null
                : AuthCopy.Current.Pick("Email không đúng định dạng (ví dụ: sinhvien@ictu.edu.vn).", "Enter a valid email address.");
        }

        private string? ValidatePassword(bool registration)
        {
            if (!registration)
                return string.IsNullOrWhiteSpace(Password) || Password.Length < MinPasswordLength
                    ? Copy.Pick("Mật khẩu phải có ít nhất 6 ký tự.", "Use at least 6 characters.")
                    : null;

            return string.IsNullOrWhiteSpace(Password) || Password.Length < 8
                ? Copy.Pick("Mật khẩu phải có ít nhất 8 ký tự.", "Use at least 8 characters.")
                : null;
        }

        private string? ValidateConfirmPassword() =>
            Password == ConfirmPassword ? null : AuthCopy.Current.Pick("Mật khẩu nhập lại không khớp.", "Passwords do not match.");

        private string? ValidateFullName()
        {
            var fullName = FullName?.Trim() ?? string.Empty;
            if (fullName.Length == 0) return AuthCopy.Current.Pick("Vui lòng nhập họ tên.", "Enter your full name.");
            return fullName.Length > 100 ? AuthCopy.Current.Pick("Họ tên tối đa 100 ký tự.", "Use no more than 100 characters for your name.") : null;
        }

        private static string NormalizePhone(string phone)
        {
            var compact = string.Concat(phone.Where(character => !char.IsWhiteSpace(character) && character is not ('-' or '.')));
            return compact.StartsWith("+84", StringComparison.Ordinal) ? "0" + compact[3..] : compact;
        }

        private static string? ValidatePhone(string phone) =>
            phone.Length is >= 9 and <= 11 && phone.All(char.IsAsciiDigit)
                ? null
                : AuthCopy.Current.Pick("Số điện thoại không hợp lệ (9–11 chữ số).", "Enter a phone number with 9 to 11 digits.");
    }
}
