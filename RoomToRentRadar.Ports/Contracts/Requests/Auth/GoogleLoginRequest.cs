namespace RoomToRentRadar.Ports.Contracts.Requests.Auth;

/// <summary>
/// Request payload for <c>POST /api/auth/google</c> (BR-AUTH-04a, T13.6).
/// Step 1 omits <see cref="Role"/>; Step 2 supplies <see cref="Role"/> (<c>Student</c> or <c>Landlord</c>)
/// and required <see cref="PhoneNumber"/> for <c>Landlord</c> accounts.
/// </summary>
public record GoogleLoginRequest(
    string IdToken,
    string? Role = null,
    string? FullName = null,
    string? PhoneNumber = null,
    string? StudentCode = null,
    string? DeviceInfo = null
);
