using System.ComponentModel;

namespace RoomToRentRadar.Features.Auth;

public sealed record AuthLocale(string Code, string DisplayName);

public sealed class AuthCopy : INotifyPropertyChanged
{
    private const string LanguageKey = "auth_language";
    private static readonly AuthLocale[] SupportedLanguages =
    [
        new("vi", "Tiếng Việt"), new("en", "English"), new("zh", "简体中文"),
        new("ja", "日本語"), new("ko", "한국어")
    ];
    public static AuthCopy Current { get; } = new();
    private AuthLocale _selectedLanguage;

    public event PropertyChangedEventHandler? PropertyChanged;

    private AuthCopy()
    {
        var code = Preferences.Default.Get(LanguageKey, "vi");
        _selectedLanguage = SupportedLanguages.FirstOrDefault(language => language.Code == code) ?? SupportedLanguages[0];
    }

    public IReadOnlyList<AuthLocale> Languages => SupportedLanguages;

    public AuthLocale SelectedLanguage
    {
        get => _selectedLanguage;
        set
        {
            if (value is null || value == _selectedLanguage)
                return;

            _selectedLanguage = value;
            Preferences.Default.Set(LanguageKey, value.Code);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }
    }

    internal string Pick(string vietnamese, string english) => _selectedLanguage.Code switch
    {
        "vi" => vietnamese,
        "zh" => AuthTranslations.ForLanguage(english, 0),
        "ja" => AuthTranslations.ForLanguage(english, 1),
        "ko" => AuthTranslations.ForLanguage(english, 2),
        _ => english
    };

    public string SignIn => Pick("Đăng nhập", "Sign in");
    public string SignUp => Pick("Đăng ký", "Sign up");
    public string Welcome => Pick("Chào mừng", "Welcome");
    public string WelcomeBack => Pick("Kính chào quý khách", "Welcome back!");
    public string LoginIntro => Pick("Đăng nhập để lưu phòng yêu thích và liên hệ chủ trọ.", "Sign in to save rooms and contact landlords.");
    public string Start => Pick("Bắt đầu ngay", "Explore rooms");
    public string WelcomeHeading => Pick("Tìm phòng trọ hợp với bạn", "Find a room that fits");
    public string WelcomeIntro => Pick("Xem phòng trên bản đồ, lọc theo giá và diện tích, rồi xem đánh giá trước khi liên hệ.", "Browse the map, filter by rent and size, and read reviews before contacting a landlord.");
    public string PhotoDescription => Pick("Phòng trọ sáng với giường, bàn học và cửa sổ lớn", "A bright rental room with a bed, desk and large window");
    public string Password => Pick("Mật khẩu", "Password");
    public string PasswordHint => Pick("Ít nhất 6 ký tự", "At least 6 characters");
    public string ConfirmPassword => Pick("Nhập lại mật khẩu", "Confirm password");
    public string ShowPassword => Pick("Hiện mật khẩu", "Show password");
    public string HidePassword => Pick("Ẩn mật khẩu", "Hide password");
    public string NoAccount => Pick("Chưa có tài khoản?", "New here?");
    public string HaveAccount => Pick("Đã có tài khoản?", "Already have an account?");
    public string FullName => Pick("Họ và tên", "Full name");
    public string FullNameHint => Pick("Nguyễn Văn A", "Your full name");
    public string Phone => Pick("Số điện thoại", "Phone number");
    public string Role => Pick("Vai trò", "Role");
    public string ChooseRole => Pick("Chọn vai trò", "Select a role");
    public string RegisterHeading => Pick("Tạo tài khoản", "Create an account");
    public string RegisterIntro => Pick("Đăng ký để lưu phòng yêu thích hoặc đăng phòng cho thuê.", "Create an account to save rooms or post a listing.");
    public string Scan => Pick("Quét chip căn cước", "Scan identity card chip");
    public string ScanUnavailable => Pick("Quét NFC chưa khả dụng. Bạn vẫn có thể tạo tài khoản bằng email.", "NFC is currently unavailable. You can still register with email.");
    public string AlternativeTitle => Pick("Đăng nhập bằng cách khác", "Other sign-in options");
    public string Support => Pick("Trung tâm hỗ trợ", "Help center");
    public string Terms => Pick("Điều khoản sử dụng", "Terms of use");
    public string Privacy => Pick("Chính sách bảo mật", "Privacy policy");
    public string Close => Pick("Đóng", "Close");
    public string Next => Pick("Tiếp tục đăng nhập", "Continue to sign-in");
    public string Skip => Pick("Bỏ qua", "Skip");
    public string NeedsTitle => Pick("Bạn đang tìm phòng như thế nào?", "What kind of room are you looking for?");
    public string NeedsIntro => Pick("Bạn có thể nhập nhu cầu hoặc bỏ qua để đăng nhập ngay.", "Enter your preferences or skip straight to sign-in.");
    public string AreaHint => Pick("Khu vực muốn thuê", "Preferred area");
    public string BudgetHint => Pick("Ngân sách mỗi tháng (đ)", "Monthly budget (VND)");
    public string InvalidBudget => Pick("Nhập ngân sách bằng chữ số.", "Enter your budget in digits.");
    public string NavigationError => Pick("Chưa mở được màn hình. Hãy thử lại.", "Couldn't open this screen. Try again.");
    public string GoogleAction => Pick("Tiếp tục với Google", "Continue with Google");
    public string PhoneOtp => Pick("Số điện thoại và OTP", "Phone number and OTP");
    public string Biometric => Pick("Đăng nhập sinh trắc học", "Biometric sign-in");
    public string Guest => Pick("Xem phòng với tư cách khách", "Browse as a guest");
    public string ForgotPassword => Pick("Quên mật khẩu?", "Forgot your password?");
    public string Consent => Pick("Tôi đã đọc và đồng ý với điều khoản sử dụng và chính sách bảo mật.", "I have read and agree to the terms and privacy policy.");
    public string ConsentRequired => Pick("Hãy đọc và đồng ý với điều khoản sử dụng và chính sách bảo mật để tiếp tục.", "Read and accept the terms and privacy policy to continue.");
    public string NewPasswordHint => Pick("Ít nhất 8 ký tự", "At least 8 characters");
    public string Strength => Pick("Độ mạnh mật khẩu", "Password strength");
    public string Weak => Pick("Yếu", "Weak");
    public string Fair => Pick("Vừa", "Fair");
    public string Strong => Pick("Mạnh", "Strong");
    public string Tenant => Pick("Người thuê", "Student or tenant");
    public string Landlord => Pick("Chủ trọ", "Landlord");
    public string TenantHint => Pick("Lưu và so sánh phòng trước khi liên hệ chủ trọ.", "Save rooms and compare listings before contacting a landlord.");
    public string LandlordHint => Pick("Đăng phòng và theo dõi tình trạng duyệt sau khi đăng nhập.", "Post rooms and track their review status after you sign in.");
    public string Contact => Pick("Liên hệ hỗ trợ", "Contact support");
    public string Version => Pick("Phiên bản ứng dụng", "App version");
    public string Faq => Pick("Câu hỏi thường gặp", "Frequently asked questions");
    public string Language => Pick("Ngôn ngữ", "Language");
    public string Amenities => Pick("Tiện ích", "Amenities");
    public string AmenitiesHint => Pick("Ví dụ máy lạnh, chỗ để xe", "For example, air conditioning or parking");
    public string AreaSize => Pick("Diện tích mong muốn (m²)", "Preferred floor area (m²)");
    public string SizeHint => Pick("Ví dụ 25", "For example, 25");
    public string InvalidSize => Pick("Nhập diện tích lớn hơn 0 m².", "Enter a floor area greater than 0 m².");
    public string Fingerprint => Pick("Đăng nhập bằng vân tay", "Fingerprint sign-in");
    public string FaceId => Pick("Đăng nhập bằng Face ID", "Face ID sign-in");
    public string FacebookAction => Pick("Tiếp tục với Facebook", "Continue with Facebook");
    public string RecoverySupport => Pick("Yêu cầu hỗ trợ tài khoản", "Request account help");
    public string FacebookUnavailable => Pick("Đăng nhập Facebook chưa được cấu hình. Bạn có thể tiếp tục bằng email.", "Facebook sign-in is unavailable. Continue with email.");
    public string GoogleUnavailable => Pick("Đăng nhập Google chưa được cấu hình. Bạn có thể tiếp tục bằng email.", "Google sign-in is unavailable. Continue with email.");
    public string PhoneUnavailable => Pick("Dịch vụ gửi mã OTP qua SMS chưa được cấu hình. Bạn có thể tiếp tục bằng email.", "SMS verification is unavailable. Continue with email.");
}
