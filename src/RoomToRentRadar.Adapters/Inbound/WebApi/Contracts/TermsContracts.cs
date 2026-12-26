namespace RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;

public sealed record LegalDocumentResponse(
    string DocumentType,
    string Version,
    DateTimeOffset EffectiveAtUtc,
    string Title,
    string Summary,
    string Content,
    string? Url,
    string DocumentHash);

public sealed record CurrentLegalDocumentsResponse(
    LegalDocumentResponse Terms,
    LegalDocumentResponse Privacy);

public sealed record AcceptTermsRequest(
    bool TermsAccepted = false,
    string? TermsVersion = null,
    bool PrivacyAccepted = false,
    string? PrivacyVersion = null,
    string? TermsDocumentHash = null,
    string? PrivacyDocumentHash = null);

public sealed record TermsAcceptanceResponse(
    Guid UserId,
    string DocumentType,
    string Version,
    DateTimeOffset AcceptedAtUtc,
    string Source);

public sealed record TermsStatusResponse(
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

public sealed record AcceptTermsResponse(
    TermsStatusResponse Status,
    IReadOnlyList<TermsAcceptanceResponse> Recorded);
