using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Infrastructure.Adapters.Security;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Infrastructure.Adapters.Mocks;

/// <summary>
/// Deterministic Google ID token verifier for Development/Tests only (GUARDRAILS §1.5.4).
/// Format: "mock-google:&lt;email&gt;:&lt;fullName&gt;[:&lt;hd&gt;][[:&lt;subId&gt;]]"
/// </summary>
public sealed class MockGoogleIdTokenVerifierAdapter : IGoogleIdTokenVerifierPort
{
    public const string MockPrefix = "mock-google:";

    public Task<GoogleUserPayload> VerifyIdTokenAsync(string idToken, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(idToken))
        {
            throw new InvalidTokenException("Google ID token is required.");
        }

        var trimmed = idToken.Trim();
        if (!trimmed.StartsWith(MockPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidTokenException(
                "Mock Google verifier only accepts tokens starting with 'mock-google:<email>:<fullName>[:<hd>][:<subId>]'.");
        }

        var parts = trimmed[MockPrefix.Length..].Split(':');
        if (parts.Length < 2 || string.IsNullOrWhiteSpace(parts[0]) || string.IsNullOrWhiteSpace(parts[1]))
        {
            throw new InvalidTokenException(
                "Mock Google token must follow format 'mock-google:<email>:<fullName>[:<hd>][:<subId>]'.");
        }

        var email = EmailAddress.Create(parts[0].Trim());
        var fullName = parts[1].Trim();
        var hostedDomain = parts.Length >= 3 && !string.IsNullOrWhiteSpace(parts[2]) ? parts[2].Trim() : null;
        var subjectId = parts.Length >= 4 && !string.IsNullOrWhiteSpace(parts[3])
            ? parts[3].Trim()
            : $"mock-google-sub-{email.Value}";

        var isIctuHostedDomain = !string.IsNullOrWhiteSpace(hostedDomain)
            && string.Equals(hostedDomain, GoogleAuthSettings.DefaultAllowedHostedDomain, StringComparison.OrdinalIgnoreCase)
            && email.IsIctuStudentEmail();

        var suggestedStudentCode = isIctuHostedDomain
            ? email.Value.Split('@')[0].ToUpperInvariant()
            : null;

        return Task.FromResult(new GoogleUserPayload(
            Email: email.Value,
            EmailVerified: true,
            FullName: fullName,
            SubjectId: subjectId,
            HostedDomain: hostedDomain,
            IsIctuHostedDomain: isIctuHostedDomain,
            SuggestedStudentCode: suggestedStudentCode));
    }
}
