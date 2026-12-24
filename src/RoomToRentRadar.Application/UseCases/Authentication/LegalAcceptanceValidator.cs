using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.Authentication;

/// <summary>
/// Centralizes validation of Terms of Service, Privacy Policy, and 18+ age confirmation
/// across registration and re-acceptance flows, collecting all errors in a single pass.
/// </summary>
internal static class LegalAcceptanceValidator
{
    public const string TermsAcceptedField = "termsAccepted";
    public const string TermsVersionField = "termsVersion";
    public const string PrivacyAcceptedField = "privacyAccepted";
    public const string PrivacyVersionField = "privacyVersion";
    public const string AgeConfirmedField = "ageConfirmed";

    public static void CollectRegistrationErrors(
        bool termsAccepted,
        string? termsVersion,
        bool privacyAccepted,
        string? privacyVersion,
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
        else if (!string.Equals(termsVersion?.Trim(), currentDocs.Terms.Version, StringComparison.OrdinalIgnoreCase))
        {
            AddError(errors, TermsVersionField, "The Terms of Service version is outdated or invalid. Please review and accept the latest version.");
            hasVersionMismatch = true;
        }

        if (!privacyAccepted)
        {
            AddError(errors, PrivacyAcceptedField, "You must agree to the Privacy Policy.");
        }
        else if (!string.Equals(privacyVersion?.Trim(), currentDocs.Privacy.Version, StringComparison.OrdinalIgnoreCase))
        {
            AddError(errors, PrivacyVersionField, "The Privacy Policy version is outdated or invalid. Please review and accept the latest version.");
            hasVersionMismatch = true;
        }

        if (!ageConfirmed)
        {
            AddError(errors, AgeConfirmedField, "You must confirm that you are at least 18 years old.");
        }
    }

    public static void ValidateRegistration(
        bool termsAccepted,
        string? termsVersion,
        bool privacyAccepted,
        string? privacyVersion,
        bool ageConfirmed,
        LegalDocumentsSnapshot currentDocs)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        CollectRegistrationErrors(
            termsAccepted,
            termsVersion,
            privacyAccepted,
            privacyVersion,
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
            throw new LegalVersionMismatchException(currentDocs.Terms.Version, currentDocs.Privacy.Version, errors);
        }

        throw new LegalAcceptanceRequiredException(errors);
    }

    public static void ValidateReAcceptance(
        bool needTerms,
        bool needPrivacy,
        bool termsAccepted,
        string? termsVersion,
        bool privacyAccepted,
        string? privacyVersion,
        LegalDocumentsSnapshot currentDocs)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var hasVersionMismatch = false;

        if (needTerms || termsAccepted || !string.IsNullOrWhiteSpace(termsVersion))
        {
            if (needTerms && !termsAccepted)
            {
                AddError(errors, TermsAcceptedField, "You must agree to the updated Terms of Service.");
            }
            else if (!string.IsNullOrWhiteSpace(termsVersion) &&
                     !string.Equals(termsVersion.Trim(), currentDocs.Terms.Version, StringComparison.OrdinalIgnoreCase))
            {
                AddError(errors, TermsVersionField, "The Terms of Service version is outdated or invalid. Please review and accept the latest version.");
                hasVersionMismatch = true;
            }
            else if (termsAccepted && string.IsNullOrWhiteSpace(termsVersion))
            {
                AddError(errors, TermsVersionField, "The Terms of Service version is required.");
                hasVersionMismatch = true;
            }
        }

        if (needPrivacy || privacyAccepted || !string.IsNullOrWhiteSpace(privacyVersion))
        {
            if (needPrivacy && !privacyAccepted)
            {
                AddError(errors, PrivacyAcceptedField, "You must agree to the updated Privacy Policy.");
            }
            else if (!string.IsNullOrWhiteSpace(privacyVersion) &&
                     !string.Equals(privacyVersion.Trim(), currentDocs.Privacy.Version, StringComparison.OrdinalIgnoreCase))
            {
                AddError(errors, PrivacyVersionField, "The Privacy Policy version is outdated or invalid. Please review and accept the latest version.");
                hasVersionMismatch = true;
            }
            else if (privacyAccepted && string.IsNullOrWhiteSpace(privacyVersion))
            {
                AddError(errors, PrivacyVersionField, "The Privacy Policy version is required.");
                hasVersionMismatch = true;
            }
        }

        if (errors.Count == 0)
        {
            return;
        }

        if (hasVersionMismatch)
        {
            throw new LegalVersionMismatchException(currentDocs.Terms.Version, currentDocs.Privacy.Version, errors);
        }

        throw new LegalAcceptanceRequiredException(errors);
    }

    private static void AddError(IDictionary<string, string[]> errors, string field, string message)
    {
        errors[field] = [message];
    }
}
