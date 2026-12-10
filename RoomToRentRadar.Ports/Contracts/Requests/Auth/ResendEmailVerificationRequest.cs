namespace RoomToRentRadar.Ports.Contracts.Requests.Auth;

// BR-AUTH-09 (T13.10): whitelist-only resend OTP request.
public sealed record ResendEmailVerificationRequest(
    string Email
);
