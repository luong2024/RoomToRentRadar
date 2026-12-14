namespace RoomToRentRadar.Ports.Contracts.Responses.Auth;

// BR-AUTH-09 (T13.10): returned by POST /api/auth/register; JWTs are withheld until OTP verification succeeds.
public sealed record RegisterResultDto(
    string Email,
    bool RequiresEmailVerification,
    int ExpiresInSeconds,
    int ResendCooldownSeconds
);
