namespace RoomToRentRadar.Domain.Enums;

/// <summary>
/// Identifies the distinct legal consent artifact accepted by a user.
/// </summary>
public enum LegalDocumentType
{
    TermsOfService = 1,
    PrivacyPolicy = 2,
    AgeConfirmation18Plus = 3
}

public static class LegalDocumentTypeExtensions
{
    public const string TermsOfServiceName = "TERMS";
    public const string PrivacyPolicyName = "PRIVACY";
    public const string AgeConfirmation18PlusName = "AGE_18_PLUS";
    public const string AgeConfirmationVersion = "18+";

    public static string ToWireName(this LegalDocumentType documentType) => documentType switch
    {
        LegalDocumentType.TermsOfService => TermsOfServiceName,
        LegalDocumentType.PrivacyPolicy => PrivacyPolicyName,
        LegalDocumentType.AgeConfirmation18Plus => AgeConfirmation18PlusName,
        _ => throw new ArgumentOutOfRangeException(nameof(documentType), documentType, "Unsupported legal document type.")
    };

    public static LegalDocumentType Parse(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Legal document type cannot be empty.", nameof(value));
        }

        return value.Trim().ToUpperInvariant() switch
        {
            TermsOfServiceName => LegalDocumentType.TermsOfService,
            PrivacyPolicyName => LegalDocumentType.PrivacyPolicy,
            AgeConfirmation18PlusName => LegalDocumentType.AgeConfirmation18Plus,
            _ => throw new ArgumentException($"Unsupported legal document type '{value}'.", nameof(value))
        };
    }
}
