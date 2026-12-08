namespace RoomToRentRadar.Ports.Contracts.Requests.Auth;

/// <summary>
/// Public registration payload for <c>POST /api/auth/register</c> (BR-AUTH-01..03, BR-AUTH-05, BR-AUTH-08).
/// </summary>
public record RegisterUserRequest(
    string Email,
    string Password,
    string FullName,
    string Role,
    string? PhoneNumber = null,
    string? StudentCode = null,
    bool AcceptedTerms = false,
    string? TermsVersion = null
);

