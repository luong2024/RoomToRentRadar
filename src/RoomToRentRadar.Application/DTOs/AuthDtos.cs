namespace RoomToRentRadar.Application.DTOs;

public sealed record RegisterUserCommand(
    string Email,
    string Password,
    string Role,
    bool TermsAccepted = false,
    string? TermsVersion = null,
    bool PrivacyAccepted = false,
    string? PrivacyVersion = null,
    bool AgeConfirmed = false,
    string? TermsDocumentHash = null,
    string? PrivacyDocumentHash = null);

public sealed record RegisterUserResult(
    Guid UserId,
    string Email,
    string Role,
    DateTimeOffset CreatedAt);

public sealed record LoginWithEmailCommand(
    string Email,
    string Password);

public sealed record LoginWithGoogleCommand(
    string IdToken,
    string? Role = null,
    bool TermsAccepted = false,
    string? TermsVersion = null,
    bool PrivacyAccepted = false,
    string? PrivacyVersion = null,
    bool AgeConfirmed = false,
    string? TermsDocumentHash = null,
    string? PrivacyDocumentHash = null);

public sealed record RefreshSessionCommand(
    string RefreshToken);

public sealed record LogoutCommand(
    string RefreshToken);

public sealed record AuthenticationResult(
    Guid UserId,
    string Email,
    string Role,
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt,
    string? AcceptedTermsVersion = null,
    string? CurrentTermsVersion = null,
    bool RequiresTermsAcceptance = false,
    string? AcceptedPrivacyVersion = null,
    string? CurrentPrivacyVersion = null,
    bool RequiresPrivacyAcceptance = false,
    bool RequiresLegalAcceptance = false);

public sealed record LegalDocumentDto(
    string DocumentType,
    string Version,
    DateTimeOffset EffectiveAtUtc,
    string Title,
    string Summary,
    string Content,
    string? Url,
    string DocumentHash);

public sealed record CurrentLegalDocumentsDto(
    LegalDocumentDto Terms,
    LegalDocumentDto Privacy);

public sealed record AcceptTermsCommand(
    Guid UserId,
    bool TermsAccepted,
    string? TermsVersion,
    bool PrivacyAccepted,
    string? PrivacyVersion,
    string? TermsDocumentHash = null,
    string? PrivacyDocumentHash = null);

public sealed record TermsAcceptanceResult(
    Guid UserId,
    string DocumentType,
    string Version,
    DateTimeOffset AcceptedAtUtc,
    string Source);

public sealed record TermsStatusResult(
    Guid UserId,
    string CurrentTermsVersion,
    string? AcceptedTermsVersion,
    DateTimeOffset? TermsAcceptedAtUtc,
    bool RequiresTermsAcceptance,
    string CurrentPrivacyVersion,
    string? AcceptedPrivacyVersion,
    DateTimeOffset? PrivacyAcceptedAtUtc,
    bool RequiresPrivacyAcceptance,
    bool RequiresLegalAcceptance);

public sealed record AcceptTermsResult(
    TermsStatusResult Status,
    IReadOnlyList<TermsAcceptanceResult> Recorded);
