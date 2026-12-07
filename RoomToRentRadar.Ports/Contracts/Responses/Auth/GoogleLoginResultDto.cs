namespace RoomToRentRadar.Ports.Contracts.Responses.Auth;

public record GooglePendingRegistrationDto(
    string Email,
    string FullName,
    bool IsIctuEmail,
    string? SuggestedStudentCode = null
);

public record GoogleLoginResultDto(
    bool RequiresRegistration,
    AuthTokensDto? Tokens = null,
    GooglePendingRegistrationDto? PendingRegistration = null
);

public record GoogleUserPayload(
    string Email,
    bool EmailVerified,
    string FullName,
    string SubjectId,
    string? HostedDomain = null,
    bool IsIctuHostedDomain = false,
    string? SuggestedStudentCode = null
);
