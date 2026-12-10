namespace RoomToRentRadar.Ports.Contracts.Requests.Auth;

// BR-AUTH-09 (T13.10): whitelist-only OTP verification request.
public sealed record VerifyEmailRequest(
    string Email,
    string Code
);
