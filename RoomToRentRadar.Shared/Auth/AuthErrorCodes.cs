namespace RoomToRentRadar.Shared.Auth;

/// <summary>Stable ProblemDetails <c>code</c> values shared by the API and the mobile client.</summary>
public static class AuthErrorCodes
{
    public const string InvalidEmail = "invalid_email";
    public const string WeakPassword = "weak_password";
    public const string InvalidDisplayName = "invalid_display_name";
    public const string InvalidRole = "invalid_role";
    public const string EmailAlreadyRegistered = "email_already_registered";
    public const string EmailDeliveryFailed = "email_delivery_failed";
    public const string InvalidOtpChallenge = "invalid_otp_challenge";
    public const string InvalidOtp = "invalid_otp";
    public const string OtpAttemptsExceeded = "otp_attempts_exceeded";
    public const string InvalidProfileField = "invalid_profile_field";
}
