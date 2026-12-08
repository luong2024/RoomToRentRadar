using System.Net.Mail;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Abstractions.Auth;
using RoomToRentRadar.Models;

namespace RoomToRentRadar.Features.Auth
{
    /// <summary>
    /// Shared PageModel for US01 Authentication (T01.2 — Liễu Hải Nam).
    /// - Clean Email/Password login (biometric buttons appear once a registered account is linked)
    /// - Registration with Student / Landlord (Host) role selection + CCCD capture/scan
    /// - Post-registration Fingerprint / Face ID activation step before entering role workspace
    /// </summary>
    public partial class AuthPageModel : ObservableObject
    {
        private const string TokenStorageKey = "rtr_auth_token";
        private const string UserIdStorageKey = "rtr_auth_user_id";
        private const string UserEmailStorageKey = "rtr_auth_user_email";
        private const string UserRoleStorageKey = "rtr_auth_user_role";
        private const string UserNameStorageKey = "rtr_auth_user_name";
        private const string CccdNumberStorageKey = "rtr_cccd_number";
        private const string CccdDobStorageKey = "rtr_cccd_dob";
        private const string CccdAddressStorageKey = "rtr_cccd_address";
        private const string CccdVerifiedStorageKey = "rtr_cccd_verified";

        private readonly IAuthService _authService;
        private readonly IErrorHandler _errorHandler;
        private string _pendingBiometricPassword = string.Empty;
        private UserAccount? _registeredUser;

        [ObservableProperty]
        public partial string FullName { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string Email { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string Phone { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string Password { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string ConfirmPassword { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string SelectedRole { get; set; } = Constants.UserRoles.Student;

        // CCCD capture & scan fields
        [ObservableProperty]
        public partial bool IsCccdVerificationEnabled { get; set; }

        [ObservableProperty]
        public partial string CccdPhotoPath { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string CccdNumber { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string CccdDateOfBirth { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string CccdAddress { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string CccdQrInput { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string CccdScanStatus { get; set; } = string.Empty;

        // Post-registration Fingerprint / Face ID setup state
        [ObservableProperty]
        public partial bool IsRegistrationCompleted { get; set; }

        [ObservableProperty]
        public partial string RegisteredSummary { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string BiometricSetupMessage { get; set; } = string.Empty;

        [ObservableProperty]
        public partial bool IsBiometricActivatedNow { get; set; }

        // Biometric login availability on LoginPage (only shown after registered/linked)
        [ObservableProperty]
        public partial bool HasLinkedBiometricAccount { get; set; }

        [ObservableProperty]
        public partial string LinkedBiometricEmail { get; set; } = string.Empty;

        [ObservableProperty]
        public partial bool IsPasswordHidden { get; set; } = true;

        [ObservableProperty]
        public partial bool IsConfirmPasswordHidden { get; set; } = true;

        [ObservableProperty]
        public partial bool IsBusy { get; set; }

        [ObservableProperty]
        public partial string ErrorMessage { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string StatusMessage { get; set; } = string.Empty;

        [ObservableProperty]
        public partial bool IsSignedIn { get; set; }

        [ObservableProperty]
        public partial string CurrentUserSummary { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string CurrentRoleDisplay { get; set; } = string.Empty;

        public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
        public bool HasStatus => !string.IsNullOrWhiteSpace(StatusMessage);
        public bool IsNotBusy => !IsBusy;
        public bool IsNotSignedIn => !IsSignedIn;
        public bool IsRegistrationFormVisible => !IsRegistrationCompleted;
        public bool HasCccdPhoto => !string.IsNullOrWhiteSpace(CccdPhotoPath);
        public bool HasCccdScanStatus => !string.IsNullOrWhiteSpace(CccdScanStatus);
        public bool HasBiometricSetupMessage => !string.IsNullOrWhiteSpace(BiometricSetupMessage);
        public string PasswordToggleText => IsPasswordHidden ? "Hiện" : "Ẩn";
        public string ConfirmPasswordToggleText => IsConfirmPasswordHidden ? "Hiện" : "Ẩn";

        public bool IsStudentRoleSelected => string.Equals(SelectedRole, Constants.UserRoles.Student, StringComparison.OrdinalIgnoreCase);
        public bool IsLandlordRoleSelected => string.Equals(SelectedRole, Constants.UserRoles.Landlord, StringComparison.OrdinalIgnoreCase);

        public string StudentRoleCardBackground => IsStudentRoleSelected ? "#E0F2FE" : "#F8FAFC";
        public string StudentRoleCardBorder => IsStudentRoleSelected ? "#0284C7" : "#CBD5E1";
        public string LandlordRoleCardBackground => IsLandlordRoleSelected ? "#E0F2FE" : "#F8FAFC";
        public string LandlordRoleCardBorder => IsLandlordRoleSelected ? "#0284C7" : "#CBD5E1";

        public string PostRegisterContinueText => IsLandlordRoleSelected
            ? "Tiếp tục vào Không gian Chủ trọ (Host)"
            : "Tiếp tục vào Không gian Sinh viên";

        public string BiometricStatusLabel => HasLinkedBiometricAccount
            ? $"Đăng nhập nhanh khả dụng cho {LinkedBiometricEmail}"
            : string.Empty;

        public IReadOnlyList<string> AvailableRoles { get; } =
        [
            Constants.UserRoles.Student,
            Constants.UserRoles.Landlord
        ];

        public AuthPageModel(IAuthService authService, IErrorHandler errorHandler)
        {
            _authService = authService;
            _errorHandler = errorHandler;
            RefreshSessionState();
        }

        partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));
        partial void OnStatusMessageChanged(string value) => OnPropertyChanged(nameof(HasStatus));
        partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(IsNotBusy));
        partial void OnIsSignedInChanged(bool value) => OnPropertyChanged(nameof(IsNotSignedIn));
        partial void OnIsPasswordHiddenChanged(bool value) => OnPropertyChanged(nameof(PasswordToggleText));
        partial void OnIsConfirmPasswordHiddenChanged(bool value) => OnPropertyChanged(nameof(ConfirmPasswordToggleText));
        partial void OnCccdPhotoPathChanged(string value) => OnPropertyChanged(nameof(HasCccdPhoto));
        partial void OnCccdScanStatusChanged(string value) => OnPropertyChanged(nameof(HasCccdScanStatus));
        partial void OnIsRegistrationCompletedChanged(bool value) => OnPropertyChanged(nameof(IsRegistrationFormVisible));
        partial void OnBiometricSetupMessageChanged(string value) => OnPropertyChanged(nameof(HasBiometricSetupMessage));
        partial void OnHasLinkedBiometricAccountChanged(bool value) => OnPropertyChanged(nameof(BiometricStatusLabel));
        partial void OnLinkedBiometricEmailChanged(string value) => OnPropertyChanged(nameof(BiometricStatusLabel));

        partial void OnSelectedRoleChanged(string value)
        {
            OnPropertyChanged(nameof(IsStudentRoleSelected));
            OnPropertyChanged(nameof(IsLandlordRoleSelected));
            OnPropertyChanged(nameof(StudentRoleCardBackground));
            OnPropertyChanged(nameof(StudentRoleCardBorder));
            OnPropertyChanged(nameof(LandlordRoleCardBackground));
            OnPropertyChanged(nameof(LandlordRoleCardBorder));
            OnPropertyChanged(nameof(PostRegisterContinueText));
        }

        [RelayCommand]
        private void SelectStudentRole() => SelectedRole = Constants.UserRoles.Student;

        [RelayCommand]
        private void SelectLandlordRole() => SelectedRole = Constants.UserRoles.Landlord;

        [RelayCommand]
        private void TogglePasswordVisibility() => IsPasswordHidden = !IsPasswordHidden;

        [RelayCommand]
        private void ToggleConfirmPasswordVisibility() => IsConfirmPasswordHidden = !IsConfirmPasswordHidden;

        [RelayCommand]
        private void FillStudentDemo()
        {
            ClearMessages();
            Email = "student@ictu.edu.vn";
            Password = "123456";
            StatusMessage = "Đã điền tài khoản Sinh viên mẫu (ICTU).";
        }

        [RelayCommand]
        private async Task CaptureCccdAsync()
        {
            if (IsBusy)
                return;

            ClearMessages();
            try
            {
                IsBusy = true;
                var scanResult = await CccdScannerHelper.CaptureAndScanAsync();
                ApplyCccdScanResult(scanResult);
            }
            catch (Exception ex)
            {
                ErrorMessage = "Không thể mở camera chụp CCCD lúc này.";
                _errorHandler.HandleError(ex);
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        private async Task PickCccdAsync()
        {
            if (IsBusy)
                return;

            ClearMessages();
            try
            {
                IsBusy = true;
                var scanResult = await CccdScannerHelper.PickAndScanAsync();
                ApplyCccdScanResult(scanResult);
            }
            catch (Exception ex)
            {
                ErrorMessage = "Không thể chọn ảnh CCCD từ thiết bị lúc này.";
                _errorHandler.HandleError(ex);
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        private void ParseCccdQr()
        {
            ClearMessages();
            var result = CccdScannerHelper.TryParseQrPayload(CccdQrInput, CccdPhotoPath);
            ApplyCccdScanResult(result);
        }

        [RelayCommand]
        private void FillDemoCccd()
        {
            ClearMessages();
            CccdQrInput = "019203004567|091234567|Nguyễn Minh Anh|15082004|Nữ|Quyết Thắng, TP. Thái Nguyên|10052022";
            var result = CccdScannerHelper.TryParseQrPayload(CccdQrInput, CccdPhotoPath);
            ApplyCccdScanResult(result);

            if (string.IsNullOrWhiteSpace(Email))
                Email = "minhanh.cccd@ictu.edu.vn";
            if (string.IsNullOrWhiteSpace(Phone))
                Phone = "0987654321";
        }

        [RelayCommand]
        private void ClearCccd()
        {
            IsCccdVerificationEnabled = false;
            CccdPhotoPath = string.Empty;
            CccdNumber = string.Empty;
            CccdDateOfBirth = string.Empty;
            CccdAddress = string.Empty;
            CccdQrInput = string.Empty;
            CccdScanStatus = string.Empty;
        }

        private void ApplyCccdScanResult(CccdScanResult result)
        {
            if (!result.Success)
            {
                CccdScanStatus = result.Message;
                return;
            }

            IsCccdVerificationEnabled = true;

            if (!string.IsNullOrWhiteSpace(result.ImagePath))
                CccdPhotoPath = result.ImagePath;

            if (!string.IsNullOrWhiteSpace(result.CccdNumber))
                CccdNumber = result.CccdNumber;

            if (!string.IsNullOrWhiteSpace(result.FullName))
                FullName = result.FullName;

            if (!string.IsNullOrWhiteSpace(result.DateOfBirth))
                CccdDateOfBirth = result.DateOfBirth;

            if (!string.IsNullOrWhiteSpace(result.Address))
                CccdAddress = result.Address;

            CccdScanStatus = result.Message;
        }

        [RelayCommand]
        public async Task AppearingAsync()
        {
            RefreshSessionState();
            await RestoreCachedSessionInfoAsync();
        }

        [RelayCommand]
        private async Task LoginAsync()
        {
            if (IsBusy)
                return;

            ClearMessages();

            var normalizedEmail = Email.Trim();
            if (!IsValidEmail(normalizedEmail))
            {
                ErrorMessage = "Email không đúng định dạng (ví dụ: student@ictu.edu.vn).";
                return;
            }

            if (string.IsNullOrEmpty(Password) || Password.Length < 6)
            {
                ErrorMessage = "Mật khẩu phải có ít nhất 6 ký tự.";
                return;
            }

            try
            {
                IsBusy = true;
                var user = await _authService.LoginAsync(normalizedEmail, Password);
                if (user is null)
                {
                    ErrorMessage = "Email hoặc mật khẩu không đúng. Vui lòng kiểm tra lại.";
                    return;
                }

                await CacheSessionAsync(user);
                RefreshSessionState();
                Password = string.Empty;
                StatusMessage = $"Đăng nhập thành công ({GetRoleLabel(user.Role)}).";

                await NavigateToRoleDashboardAsync(user);
            }
            catch (Exception ex)
            {
                ErrorMessage = "Không thể đăng nhập lúc này. Vui lòng thử lại.";
                _errorHandler.HandleError(ex);
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        private Task LoginWithFaceIdAsync() => AuthenticateWithBiometricAsync(BiometricMethod.FaceId);

        [RelayCommand]
        private Task LoginWithFingerprintAsync() => AuthenticateWithBiometricAsync(BiometricMethod.Fingerprint);

        private async Task AuthenticateWithBiometricAsync(BiometricMethod method)
        {
            if (IsBusy)
                return;

            ClearMessages();
            var methodName = method == BiometricMethod.FaceId ? "Face ID" : "Vân tay";

            try
            {
                IsBusy = true;

                var (savedEmail, savedPassword) = await BiometricAuthHelper.TryGetSavedCredentialsAsync();
                if (string.IsNullOrWhiteSpace(savedEmail) || string.IsNullOrWhiteSpace(savedPassword))
                {
                    ErrorMessage = $"Vui lòng đăng ký và kích hoạt {methodName} trước khi sử dụng đăng nhập nhanh.";
                    HasLinkedBiometricAccount = false;
                    return;
                }

                var verification = await BiometricAuthHelper.AuthenticateAsync(method);
                if (!verification.Success)
                {
                    ErrorMessage = verification.Message;
                    return;
                }

                var user = await _authService.LoginAsync(savedEmail, savedPassword);
                if (user is null)
                {
                    BiometricAuthHelper.ClearBiometricCredentials();
                    HasLinkedBiometricAccount = false;
                    LinkedBiometricEmail = string.Empty;
                    ErrorMessage = "Thông tin sinh trắc học đã lưu không còn hợp lệ. Vui lòng đăng nhập lại bằng mật khẩu.";
                    return;
                }

                await BiometricAuthHelper.SaveBiometricCredentialsAsync(savedEmail, savedPassword, method);
                await CacheSessionAsync(user);
                HasLinkedBiometricAccount = true;
                LinkedBiometricEmail = savedEmail;
                RefreshSessionState();
                Password = string.Empty;
                StatusMessage = $"{verification.Message} Xin chào {user.FullName}!";

                await NavigateToRoleDashboardAsync(user);
            }
            catch (Exception ex)
            {
                ErrorMessage = $"Không thể xác thực bằng {methodName} lúc này.";
                _errorHandler.HandleError(ex);
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        private async Task RegisterAsync()
        {
            if (IsBusy)
                return;

            ClearMessages();

            var normalizedName = FullName.Trim();
            var normalizedEmail = Email.Trim();
            var normalizedPhone = Phone.Trim();
            var normalizedCccd = CccdNumber.Trim();

            var usingCccd = IsCccdVerificationEnabled || HasCccdPhoto || !string.IsNullOrWhiteSpace(normalizedCccd);
            if (usingCccd && (normalizedCccd.Length != 12 || !normalizedCccd.All(char.IsDigit)))
            {
                ErrorMessage = "Số Căn cước công dân (CCCD) phải gồm đúng 12 chữ số.";
                return;
            }

            if (string.IsNullOrWhiteSpace(normalizedName))
            {
                ErrorMessage = "Vui lòng nhập họ và tên (hoặc chụp quét từ CCCD).";
                return;
            }

            if (!IsValidEmail(normalizedEmail))
            {
                ErrorMessage = "Email không đúng định dạng (ví dụ: student@ictu.edu.vn).";
                return;
            }

            if (string.IsNullOrWhiteSpace(normalizedPhone) || normalizedPhone.Length < 9)
            {
                ErrorMessage = "Vui lòng nhập số điện thoại hợp lệ (tối thiểu 9 ký tự).";
                return;
            }

            if (string.IsNullOrEmpty(Password) || Password.Length < 6)
            {
                ErrorMessage = "Mật khẩu phải có ít nhất 6 ký tự.";
                return;
            }

            if (!string.Equals(Password, ConfirmPassword, StringComparison.Ordinal))
            {
                ErrorMessage = "Mật khẩu xác nhận không khớp.";
                return;
            }

            var role = string.IsNullOrWhiteSpace(SelectedRole)
                ? Constants.UserRoles.Student
                : SelectedRole;

            try
            {
                IsBusy = true;
                var user = await _authService.RegisterAsync(
                    normalizedName,
                    normalizedEmail,
                    Password,
                    normalizedPhone,
                    role);

                if (user is null)
                {
                    ErrorMessage = "Email này đã tồn tại trong hệ thống hoặc thông tin chưa hợp lệ.";
                    return;
                }

                await CacheSessionAsync(user);
                if (usingCccd)
                {
                    await CacheCccdAsync(normalizedCccd, CccdDateOfBirth.Trim(), CccdAddress.Trim());
                }

                _pendingBiometricPassword = Password;
                _registeredUser = user;
                RefreshSessionState();
                Password = string.Empty;
                ConfirmPassword = string.Empty;

                var cccdSummary = usingCccd ? $" • CCCD: ****{normalizedCccd[^4..]}" : string.Empty;
                RegisteredSummary = $"{user.FullName} ({GetRoleLabel(user.Role)}) • {user.Email}{cccdSummary}";
                BiometricSetupMessage = string.Empty;
                IsBiometricActivatedNow = false;
                IsRegistrationCompleted = true;
            }
            catch (Exception ex)
            {
                ErrorMessage = "Không thể đăng ký tài khoản lúc này. Vui lòng thử lại.";
                _errorHandler.HandleError(ex);
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        private Task SetupFingerprintAfterRegisterAsync() => ActivateBiometricAfterRegisterAsync(BiometricMethod.Fingerprint);

        [RelayCommand]
        private Task SetupFaceIdAfterRegisterAsync() => ActivateBiometricAfterRegisterAsync(BiometricMethod.FaceId);

        private async Task ActivateBiometricAfterRegisterAsync(BiometricMethod method)
        {
            if (IsBusy || _registeredUser is null || string.IsNullOrWhiteSpace(_pendingBiometricPassword))
                return;

            var label = method == BiometricMethod.FaceId ? "Face ID" : "Vân tay";

            try
            {
                IsBusy = true;
                var verification = await BiometricAuthHelper.AuthenticateAsync(method);
                if (!verification.Success)
                {
                    BiometricSetupMessage = verification.Message;
                    return;
                }

                await BiometricAuthHelper.SaveBiometricCredentialsAsync(
                    _registeredUser.Email,
                    _pendingBiometricPassword,
                    method);

                HasLinkedBiometricAccount = true;
                LinkedBiometricEmail = _registeredUser.Email;
                IsBiometricActivatedNow = true;
                BiometricSetupMessage = $"Đã kích hoạt {label} cho tài khoản {_registeredUser.Email}. Nút {label} đã sẵn sàng trên màn hình Đăng nhập!";
            }
            catch (Exception ex)
            {
                BiometricSetupMessage = $"Không thể kích hoạt {label} lúc này.";
                _errorHandler.HandleError(ex);
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        private async Task ContinueAfterRegisterAsync()
        {
            var user = _registeredUser ?? _authService.CurrentUser;
            _pendingBiometricPassword = string.Empty;
            IsRegistrationCompleted = false;

            if (user is not null)
            {
                await NavigateToRoleDashboardAsync(user);
            }
        }

        [RelayCommand]
        private async Task OpenDashboardAsync()
        {
            if (IsBusy || _authService.CurrentUser is null)
                return;

            await NavigateToRoleDashboardAsync(_authService.CurrentUser);
        }

        [RelayCommand]
        private void Logout()
        {
            ClearMessages();
            _authService.Logout();
            ClearCachedSession();
            RefreshSessionState();
            StatusMessage = "Bạn đã đăng xuất khỏi thiết bị này.";
        }

        [RelayCommand]
        private async Task GoToRegisterAsync()
        {
            if (IsBusy || Shell.Current is null)
                return;

            ClearMessages();
            await Shell.Current.GoToAsync(Constants.Routes.Register);
        }

        [RelayCommand]
        private async Task GoToLoginAsync()
        {
            if (IsBusy || Shell.Current is null)
                return;

            ClearMessages();
            await Shell.Current.GoToAsync("..");
        }

        private static async Task NavigateToRoleDashboardAsync(UserAccount user)
        {
            if (Shell.Current is null)
                return;

            var targetRoute = string.Equals(user.Role, Constants.UserRoles.Landlord, StringComparison.OrdinalIgnoreCase)
                ? AuthRoutes.LandlordDashboard
                : AuthRoutes.StudentDashboard;

            await Shell.Current.GoToAsync(targetRoute);
        }

        private void ClearMessages()
        {
            ErrorMessage = string.Empty;
            StatusMessage = string.Empty;
        }

        private void RefreshSessionState()
        {
            var user = _authService.CurrentUser;
            IsSignedIn = _authService.IsSignedIn && user is not null;
            CurrentUserSummary = user is null
                ? string.Empty
                : $"{user.FullName} • {user.Email}";
            CurrentRoleDisplay = user is null
                ? string.Empty
                : GetRoleLabel(user.Role);
        }

        private static string GetRoleLabel(string role) => role switch
        {
            Constants.UserRoles.Landlord => "Chủ trọ (Host / Landlord)",
            Constants.UserRoles.Admin => "Quản trị viên ICTU",
            _ => "Sinh viên (User)"
        };

        private static bool IsValidEmail(string email)
        {
            if (string.IsNullOrWhiteSpace(email) || email.Contains(' '))
                return false;

            if (!MailAddress.TryCreate(email, out var parsed))
                return false;

            var atIndex = email.IndexOf('@');
            var dotIndex = email.LastIndexOf('.');
            return string.Equals(parsed.Address, email, StringComparison.OrdinalIgnoreCase)
                && atIndex > 0
                && dotIndex > atIndex + 1
                && dotIndex < email.Length - 1;
        }

        private static async Task CacheSessionAsync(UserAccount user)
        {
            try
            {
                var sessionToken = $"rtr-jwt-pending:{user.Id}:{user.Role}:{Guid.NewGuid():N}";
                await SecureStorage.Default.SetAsync(TokenStorageKey, sessionToken);
                await SecureStorage.Default.SetAsync(UserIdStorageKey, user.Id.ToString());
                await SecureStorage.Default.SetAsync(UserEmailStorageKey, user.Email);
                await SecureStorage.Default.SetAsync(UserRoleStorageKey, user.Role);
                await SecureStorage.Default.SetAsync(UserNameStorageKey, user.FullName);
            }
            catch
            {
                // Unpackaged Windows builds (<WindowsPackageType>None</WindowsPackageType>) may not support SecureStorage
            }
        }

        private static async Task CacheCccdAsync(string cccdNumber, string dob, string address)
        {
            try
            {
                await SecureStorage.Default.SetAsync(CccdNumberStorageKey, cccdNumber);
                await SecureStorage.Default.SetAsync(CccdDobStorageKey, dob);
                await SecureStorage.Default.SetAsync(CccdAddressStorageKey, address);
                await SecureStorage.Default.SetAsync(CccdVerifiedStorageKey, "true");
            }
            catch
            {
                Preferences.Default.Set(CccdNumberStorageKey, cccdNumber);
                Preferences.Default.Set(CccdVerifiedStorageKey, true);
            }
        }

        private async Task RestoreCachedSessionInfoAsync()
        {
            try
            {
                var cachedEmail = await SecureStorage.Default.GetAsync(UserEmailStorageKey);
                if (!IsSignedIn && string.IsNullOrWhiteSpace(Email) && !string.IsNullOrWhiteSpace(cachedEmail))
                {
                    Email = cachedEmail;
                }
            }
            catch
            {
                // Ignore SecureStorage unavailability on unpackaged desktop targets
            }

            var (bioEmail, bioSecret) = await BiometricAuthHelper.TryGetSavedCredentialsAsync();
            HasLinkedBiometricAccount = !string.IsNullOrWhiteSpace(bioEmail) && !string.IsNullOrWhiteSpace(bioSecret);
            LinkedBiometricEmail = bioEmail ?? string.Empty;
        }

        private static void ClearCachedSession()
        {
            try
            {
                SecureStorage.Default.Remove(TokenStorageKey);
                SecureStorage.Default.Remove(UserIdStorageKey);
                SecureStorage.Default.Remove(UserEmailStorageKey);
                SecureStorage.Default.Remove(UserRoleStorageKey);
                SecureStorage.Default.Remove(UserNameStorageKey);
            }
            catch
            {
                // Ignore SecureStorage unavailability on unpackaged desktop targets
            }
        }
    }
}
