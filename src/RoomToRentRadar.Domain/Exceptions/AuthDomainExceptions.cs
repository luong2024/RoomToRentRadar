namespace RoomToRentRadar.Domain.Exceptions;

public sealed class InvalidEmailException : DomainException
{
    public InvalidEmailException(string message)
        : base(message)
    {
    }
}

public sealed class InvalidRoleException : DomainException
{
    public InvalidRoleException(string message)
        : base(message)
    {
    }
}

public sealed class AdminSelfRegistrationForbiddenException : DomainException
{
    public AdminSelfRegistrationForbiddenException()
        : base("Self-registration with the ADMIN role is forbidden.")
    {
    }
}

public sealed class UserInactiveException : DomainException
{
    public UserInactiveException()
        : base("The user account is inactive.")
    {
    }
}

public sealed class InvalidUserStateException : DomainException
{
    public InvalidUserStateException(string message)
        : base(message)
    {
    }
}

public sealed class InvalidRefreshTokenStateException : DomainException
{
    public InvalidRefreshTokenStateException(string message)
        : base(message)
    {
    }
}

public sealed class LegalVersionMismatchException : DomainException
{
    public const string ErrorCode = "legal_version_mismatch";

    public string CurrentTermsVersion { get; }
    public string CurrentPrivacyVersion { get; }
    public string? CurrentTermsDocumentHash { get; }
    public string? CurrentPrivacyDocumentHash { get; }
    public IReadOnlyDictionary<string, string[]> Errors { get; }

    public LegalVersionMismatchException(
        string currentTermsVersion,
        string currentPrivacyVersion,
        IDictionary<string, string[]> errors,
        string message = "The accepted legal document version or content is outdated or invalid. Please review and accept the latest version.",
        string? currentTermsDocumentHash = null,
        string? currentPrivacyDocumentHash = null)
        : base(message)
    {
        CurrentTermsVersion = currentTermsVersion;
        CurrentPrivacyVersion = currentPrivacyVersion;
        CurrentTermsDocumentHash = currentTermsDocumentHash;
        CurrentPrivacyDocumentHash = currentPrivacyDocumentHash;
        Errors = new Dictionary<string, string[]>(errors, StringComparer.Ordinal);
    }
}

public sealed class LegalAcceptanceRequiredException : DomainException
{
    public const string ErrorCode = "legal_acceptance_required";

    public IReadOnlyDictionary<string, string[]> Errors { get; }

    public LegalAcceptanceRequiredException(
        IDictionary<string, string[]> errors,
        string message = "You must accept the required legal documents to continue.")
        : base(message)
    {
        Errors = new Dictionary<string, string[]>(errors, StringComparer.Ordinal);
    }
}

public sealed class TermsRecordAlreadyExistsException : DomainException
{
    public TermsRecordAlreadyExistsException(string recordId)
        : base($"Terms acceptance record '{recordId}' already exists.")
    {
    }

    public TermsRecordAlreadyExistsException(string recordId, Exception innerException)
        : base($"Terms acceptance record '{recordId}' already exists.", innerException)
    {
    }
}
