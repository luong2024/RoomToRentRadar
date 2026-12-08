namespace RoomToRentRadar.Ports.Contracts.Requests.Auth;

/// <summary>
/// Request payload for <c>POST /api/auth/google</c> (BR-AUTH-04, BR-AUTH-08, T13.6, T13.7).
/// Step 1 omits <see cref="Role"/>; Step 2 supplies <see cref="Role"/> (<c>Student</c> or <c>Landlord</c>),
/// required <see cref="PhoneNumber"/> for <c>Landlord</c> accounts, and Terms acceptance.
/// </summary>
public record GoogleLoginRequest(
    string IdToken,
    string? Role = null,
    string? FullName = null,
    string? PhoneNumber = null,
    string? StudentCode = null,
    string? DeviceInfo = null,
    bool AcceptedTerms = false,
    string? TermsVersion = null
);
