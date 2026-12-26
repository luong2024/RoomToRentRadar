using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.Authentication;

/// <summary>
/// Centralizes validation of Terms of Service, Privacy Policy, document content hashes,
/// and 18+ age confirmation across registration and re-acceptance flows.
/// </summary>
internal static class LegalAcceptanceValidator
{
    public const string TermsAcceptedField = "termsAccepted";
    public const string TermsVersionField = "termsVersion";
    public const string TermsDocumentHashField = "termsDocumentHash";
    public const string PrivacyAcceptedField = "privacyAccepted";
    public const string PrivacyVersionField = "privacyVersion";
    public const string PrivacyDocumentHashField = "privacyDocumentHash";
    public const string AgeConfirmedField = "ageConfirmed";

    public static void CollectRegistrationErrors(
        bool termsAccepted,
        string? termsVersion,
        string? termsDocumentHash,
        bool privacyAccepted,
        string? privacyVersion,
        string? privacyDocumentHash,
        bool ageConfirmed,
        LegalDocumentsSnapshot currentDocs,
        IDictionary<string, string[]> errors,
        out bool hasVersionMismatch)
    {
        hasVersionMismatch = false;

        if (!termsAccepted)
        {
            AddError(errors, TermsAcceptedField, "You must agree to the Terms of Service.");
        }
        else
        {
            if (!string.Equals(termsVersion?.Trim(), currentDocs.Terms.Version, StringComparison.OrdinalIgnoreCase))
            {
                AddError(errors, TermsVersionField, "The Terms of Service version is outdated or invalid. Please review and accept the latest version.");
                hasVersionMismatch = true;
            }

            if (!string.Equals(termsDocumentHash?.Trim(), currentDocs.Terms.DocumentHash, StringComparison.OrdinalIgnoreCase))
            {
                AddError(errors, TermsDocumentHashField, "The Terms of Service content has changed or hash is missing. Please review and accept the latest version.");
                hasVersionMismatch = true;
            }
        }

        if (!privacyAccepted)
        {
            AddError(errors, PrivacyAcceptedField, "You must agree to the Privacy Policy.");
        }
        else
        {
            if (!string.Equals(privacyVersion?.Trim(), currentDocs.Privacy.Version, StringComparison.OrdinalIgnoreCase))
            {
                AddError(errors, PrivacyVersionField, "The Privacy Policy version is outdated or invalid. Please review and accept the latest version.");
                hasVersionMismatch = true;
            }

            if (!string.Equals(privacyDocumentHash?.Trim(), currentDocs.Privacy.DocumentHash, StringComparison.OrdinalIgnoreCase))
            {
                AddError(errors, PrivacyDocumentHashField, "The Privacy Policy content has changed or hash is missing. Please review and accept the latest version.");
                hasVersionMismatch = true;
            }
        }

        if (!ageConfirmed)
        {
            AddError(errors, AgeConfirmedField, "You must confirm that you are at least 18 years old.");
        }
    }

    public static void ValidateRegistration(
        bool termsAccepted,
        string? termsVersion,
        string? termsDocumentHash,
        bool privacyAccepted,
        string? privacyVersion,
        string? privacyDocumentHash,
        bool ageConfirmed,
        LegalDocumentsSnapshot currentDocs)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        CollectRegistrationErrors(
            termsAccepted,
            termsVersion,
            termsDocumentHash,
            privacyAccepted,
            privacyVersion,
            privacyDocumentHash,
            ageConfirmed,
            currentDocs,
            errors,
            out var hasVersionMismatch);

        if (errors.Count == 0)
        {
            return;
        }

        if (hasVersionMismatch)
        {
            throw new LegalVersionMismatchException(
                currentDocs.Terms.Version,
                currentDocs.Privacy.Version,
                errors,
                currentTermsDocumentHash: currentDocs.Terms.DocumentHash,
                currentPrivacyDocumentHash: currentDocs.Privacy.DocumentHash);
        }

        throw new LegalAcceptanceRequiredException(errors);
    }

    public static void ValidateReAcceptance(
        bool needTerms,
        bool needPrivacy,
        bool termsAccepted,
        string? termsVersion,
        string? termsDocumentHash,
        bool privacyAccepted,
        string? privacyVersion,
        string? privacyDocumentHash,
        LegalDocumentsSnapshot currentDocs)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var hasVersionMismatch = false;

        ValidateReAcceptanceDocument(
            needDocument: needTerms,
            accepted: termsAccepted,
            version: termsVersion,
            documentHash: termsDocumentHash,
            expected: currentDocs.Terms,
            acceptedField: TermsAcceptedField,
            versionField: TermsVersionField,
            hashField: TermsDocumentHashField,
            label: "Terms of Service",
            errors,
            ref hasVersionMismatch);

        ValidateReAcceptanceDocument(
            needDocument: needPrivacy,
            accepted: privacyAccepted,
            version: privacyVersion,
            documentHash: privacyDocumentHash,
            expected: currentDocs.Privacy,
            acceptedField: PrivacyAcceptedField,
            versionField: PrivacyVersionField,
            hashField: PrivacyDocumentHashField,
            label: "Privacy Policy",
            errors,
            ref hasVersionMismatch);

        if (errors.Count == 0)
        {
            return;
        }

        if (hasVersionMismatch)
        {
            throw new LegalVersionMismatchException(
                currentDocs.Terms.Version,
                currentDocs.Privacy.Version,
                errors,
                currentTermsDocumentHash: currentDocs.Terms.DocumentHash,
                currentPrivacyDocumentHash: currentDocs.Privacy.DocumentHash);
        }

        throw new LegalAcceptanceRequiredException(errors);
    }

    private static void ValidateReAcceptanceDocument(
        bool needDocument,
        bool accepted,
        string? version,
        string? documentHash,
        LegalDocumentSnapshot expected,
        string acceptedField,
        string versionField,
        string hashField,
        string label,
        IDictionary<string, string[]> errors,
        ref bool hasVersionMismatch)
    {
        if (!needDocument && !accepted && string.IsNullOrWhiteSpace(version) && string.IsNullOrWhiteSpace(documentHash))
        {
            return;
        }

        if (needDocument && !accepted)
        {
            AddError(errors, acceptedField, $"You must agree to the updated {label}.");
            return;
        }

        if (!string.IsNullOrWhiteSpace(version) &&
            !string.Equals(version.Trim(), expected.Version, StringComparison.OrdinalIgnoreCase))
        {
            AddError(errors, versionField, $"The {label} version is outdated or invalid. Please review and accept the latest version.");
            hasVersionMismatch = true;
        }
        else if (accepted && string.IsNullOrWhiteSpace(version))
        {
            AddError(errors, versionField, $"The {label} version is required.");
            hasVersionMismatch = true;
        }

        if (!string.IsNullOrWhiteSpace(documentHash) &&
            !string.Equals(documentHash.Trim(), expected.DocumentHash, StringComparison.OrdinalIgnoreCase))
        {
            AddError(errors, hashField, $"The {label} content has changed. Please review and accept the latest version.");
            hasVersionMismatch = true;
        }
        else if (accepted && string.IsNullOrWhiteSpace(documentHash))
        {
            AddError(errors, hashField, $"The {label} document hash is required.");
            hasVersionMismatch = true;
        }
    }

    private static void AddError(IDictionary<string, string[]> errors, string field, string message)
    {
        errors[field] = [message];
    }
}
