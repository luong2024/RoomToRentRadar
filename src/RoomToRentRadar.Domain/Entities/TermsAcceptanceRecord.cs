using System.Text.RegularExpressions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Entities;

/// <summary>
/// Immutable audit record capturing a user's acceptance of a specific legal document version
/// or 18+ age confirmation. Uses a deterministic ID per (userId, documentType, canonicalVersion).
/// </summary>
public sealed partial class TermsAcceptanceRecord
{
    public const int MaxVersionLength = 32;
    public const int Sha256HexLength = 64;

    public string Id { get; private set; } = string.Empty;

    public Guid UserId { get; private set; }

    public LegalDocumentType DocumentType { get; private set; }

    public string TermsVersion { get; private set; } = string.Empty;

    public DateTimeOffset AcceptedAt { get; private set; }

    public TermsAcceptanceSource Source { get; private set; }

    public string? DocumentHash { get; private set; }

    private TermsAcceptanceRecord()
    {
    }

    public static string BuildId(Guid userId, LegalDocumentType documentType, string version)
    {
        if (userId == Guid.Empty)
        {
            throw new InvalidUserStateException("User ID is required to build a terms acceptance ID.");
        }

        if (!Enum.IsDefined(documentType))
        {
            throw new InvalidUserStateException($"Legal document type '{documentType}' is not defined.");
        }

        var normalizedVersion = NormalizeAndValidateVersion(version, documentType);
        var canonicalKey = normalizedVersion.ToLowerInvariant();
        return $"{userId:D}:{documentType.ToWireName()}:{canonicalKey}";
    }

    public static TermsAcceptanceRecord Create(
        Guid userId,
        LegalDocumentType documentType,
        string version,
        DateTimeOffset acceptedAtUtc,
        TermsAcceptanceSource source,
        string? documentHash = null)
    {
        if (userId == Guid.Empty)
        {
            throw new InvalidUserStateException("User ID is required for terms acceptance.");
        }

        if (!Enum.IsDefined(documentType))
        {
            throw new InvalidUserStateException($"Legal document type '{documentType}' is not defined.");
        }

        if (!Enum.IsDefined(source))
        {
            throw new InvalidUserStateException($"Terms acceptance source '{source}' is not defined.");
        }

        var normalizedVersion = NormalizeAndValidateVersion(version, documentType);
        var normalizedHash = NormalizeAndValidateDocumentHash(documentHash);

        return new TermsAcceptanceRecord
        {
            Id = BuildId(userId, documentType, normalizedVersion),
            UserId = userId,
            DocumentType = documentType,
            TermsVersion = normalizedVersion,
            AcceptedAt = acceptedAtUtc.ToUniversalTime(),
            Source = source,
            DocumentHash = normalizedHash
        };
    }

    public static TermsAcceptanceRecord Reconstitute(
        string id,
        Guid userId,
        LegalDocumentType documentType,
        string version,
        DateTimeOffset acceptedAtUtc,
        TermsAcceptanceSource source,
        string? documentHash = null)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new InvalidUserStateException("Terms acceptance record ID cannot be empty.");
        }

        if (userId == Guid.Empty)
        {
            throw new InvalidUserStateException("User ID is required for terms acceptance record.");
        }

        if (!Enum.IsDefined(documentType))
        {
            throw new InvalidUserStateException($"Legal document type '{documentType}' is not defined.");
        }

        if (!Enum.IsDefined(source))
        {
            throw new InvalidUserStateException($"Terms acceptance source '{source}' is not defined.");
        }

        var normalizedVersion = NormalizeAndValidateVersion(version, documentType);
        var normalizedHash = NormalizeAndValidateDocumentHash(documentHash);

        return new TermsAcceptanceRecord
        {
            Id = id.Trim(),
            UserId = userId,
            DocumentType = documentType,
            TermsVersion = normalizedVersion,
            AcceptedAt = acceptedAtUtc.ToUniversalTime(),
            Source = source,
            DocumentHash = normalizedHash
        };
    }

    public static string NormalizeAndValidateVersion(
        string? version,
        LegalDocumentType documentType = LegalDocumentType.TermsOfService)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            throw new InvalidUserStateException("Legal document version is required.");
        }

        var trimmed = version.Trim();

        if (documentType == LegalDocumentType.AgeConfirmation18Plus)
        {
            if (!string.Equals(trimmed, LegalDocumentTypeExtensions.AgeConfirmationVersion, StringComparison.Ordinal))
            {
                throw new InvalidUserStateException(
                    $"Age confirmation version must be '{LegalDocumentTypeExtensions.AgeConfirmationVersion}'.");
            }

            return LegalDocumentTypeExtensions.AgeConfirmationVersion;
        }

        if (trimmed.Length > MaxVersionLength ||
            trimmed is "." or ".." ||
            trimmed.StartsWith('.') ||
            trimmed.EndsWith('.') ||
            !VersionPattern().IsMatch(trimmed))
        {
            throw new InvalidUserStateException(
                $"Legal document version '{trimmed}' is invalid. Allowed characters: letters, digits, '.', '_', '-' (max {MaxVersionLength} chars; cannot be '.' or '..' or start/end with '.').");
        }

        return trimmed;
    }

    private static string? NormalizeAndValidateDocumentHash(string? documentHash)
    {
        if (string.IsNullOrWhiteSpace(documentHash))
        {
            return null;
        }

        var normalized = documentHash.Trim().ToLowerInvariant();
        if (normalized.Length != Sha256HexLength || !Sha256HexPattern().IsMatch(normalized))
        {
            throw new InvalidUserStateException("Document hash must be a 64-character SHA-256 hexadecimal string.");
        }

        return normalized;
    }

    [GeneratedRegex("^[A-Za-z0-9._-]+$")]
    private static partial Regex VersionPattern();

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex Sha256HexPattern();
}
