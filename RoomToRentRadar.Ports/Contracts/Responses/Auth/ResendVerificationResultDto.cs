namespace RoomToRentRadar.Ports.Contracts.Responses.Auth;

// BR-AUTH-09 (T13.10): returned by POST /api/auth/resend-verification.
public sealed record ResendVerificationResultDto(
    string Email,
    int ExpiresInSeconds,
    int ResendCooldownSeconds
);
