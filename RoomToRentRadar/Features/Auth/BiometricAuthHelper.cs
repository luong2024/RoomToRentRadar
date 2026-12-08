#if WINDOWS
using Windows.Security.Credentials.UI;
#endif

namespace RoomToRentRadar.Features.Auth
{
    public enum BiometricMethod
    {
        FaceId,
        Fingerprint
    }

    public sealed record BiometricVerificationResult(bool Success, string Message, bool UsedHardwarePrompt);

    /// <summary>
    /// Platform-safe biometric verification &amp; SecureStorage credential helper for US01 (T01.2).
    /// Uses native Windows Hello when enrolled on Windows and gracefully falls back to a confirmation
    /// dialog when biometric hardware is unavailable (e.g., unpackaged emulator/VM testing).
    /// </summary>
    internal static class BiometricAuthHelper
    {
        private const string BioEmailKey = "rtr_bio_email";
        private const string BioSecretKey = "rtr_bio_secret";
        private const string BioMethodKey = "rtr_bio_method";

        public static async Task SaveBiometricCredentialsAsync(string email, string password, BiometricMethod method)
        {
            try
            {
                await SecureStorage.Default.SetAsync(BioEmailKey, email);
                await SecureStorage.Default.SetAsync(BioSecretKey, password);
                await SecureStorage.Default.SetAsync(BioMethodKey, method.ToString());
            }
            catch
            {
                // Fallback for unpackaged Windows apps where SecureStorage may not be available
                Preferences.Default.Set(BioEmailKey, email);
                Preferences.Default.Set(BioMethodKey, method.ToString());
            }
        }

        public static async Task<(string? Email, string? Password)> TryGetSavedCredentialsAsync()
        {
            try
            {
                var email = await SecureStorage.Default.GetAsync(BioEmailKey);
                var secret = await SecureStorage.Default.GetAsync(BioSecretKey);
                if (!string.IsNullOrWhiteSpace(email) && !string.IsNullOrWhiteSpace(secret))
                {
                    return (email, secret);
                }
            }
            catch
            {
                // Ignore SecureStorage unavailability on unpackaged desktop targets
            }

            return (null, null);
        }

        public static void ClearBiometricCredentials()
        {
            try
            {
                SecureStorage.Default.Remove(BioEmailKey);
                SecureStorage.Default.Remove(BioSecretKey);
                SecureStorage.Default.Remove(BioMethodKey);
            }
            catch
            {
                // Ignore SecureStorage unavailability on unpackaged desktop targets
            }

            Preferences.Default.Remove(BioEmailKey);
            Preferences.Default.Remove(BioMethodKey);
        }

        public static async Task<BiometricVerificationResult> AuthenticateAsync(BiometricMethod method)
        {
            var label = method == BiometricMethod.FaceId ? "Face ID" : "Vân tay";

#if WINDOWS
            try
            {
                var availability = await UserConsentVerifier.CheckAvailabilityAsync();
                if (availability == UserConsentVerifierAvailability.Available)
                {
                    var result = await UserConsentVerifier.RequestVerificationAsync(
                        $"Xác thực {label} để đăng nhập RoomToRentRadar");

                    return result == UserConsentVerificationResult.Verified
                        ? new BiometricVerificationResult(true, $"Xác thực {label} thành công.", true)
                        : new BiometricVerificationResult(false, $"Xác thực {label} đã bị hủy hoặc không khớp.", true);
                }
            }
            catch
            {
                // Fall back to explicit confirmation dialog if Windows Hello API is unavailable
            }
#endif

            if (Shell.Current is not null)
            {
                var confirmed = await Shell.Current.DisplayAlertAsync(
                    $"Xác thực {label}",
                    $"Thiết bị hiện chưa cấu hình sinh trắc học phần cứng cho {label}. Bạn có muốn mô phỏng xác thực {label} thành công để tiếp tục kiểm thử?",
                    $"Xác nhận {label}",
                    "Hủy");

                return confirmed
                    ? new BiometricVerificationResult(true, $"Đã xác thực {label} (chế độ kiểm thử).", false)
                    : new BiometricVerificationResult(false, $"Bạn đã hủy xác thực {label}.", false);
            }

            return new BiometricVerificationResult(false, $"Không thể khởi tạo hộp thoại xác thực {label}.", false);
        }
    }
}
