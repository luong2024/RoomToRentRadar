using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.IdentityModel.Tokens;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Infrastructure.Adapters.Security;

/// <summary>
/// Cryptographically verifies Google OIDC <c>id_token</c>s against Google JWKS (ADR-005, BR-AUTH-04/04a).
/// </summary>
public sealed class GoogleIdTokenVerifierAdapter : IGoogleIdTokenVerifierPort
{
    public static readonly IReadOnlyList<string> AllowedIssuers = new[]
    {
        "https://accounts.google.com",
        "accounts.google.com"
    };

    private readonly JwtSecurityTokenHandler _tokenHandler = new() { MapInboundClaims = false };
    private readonly IGoogleJwksProvider _jwksProvider;
    private readonly GoogleAuthSettings _settings;

    public GoogleIdTokenVerifierAdapter(IGoogleJwksProvider jwksProvider, GoogleAuthSettings settings)
    {
        _jwksProvider = jwksProvider ?? throw new ArgumentNullException(nameof(jwksProvider));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    }

    public async Task<GoogleUserPayload> VerifyIdTokenAsync(string idToken, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(idToken))
        {
            throw new InvalidTokenException("Google ID token is required.");
        }

        var allowedAudiences = _settings.AllowedClientIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (allowedAudiences.Length == 0)
        {
            throw new InvalidTokenException("Google Sign-In is not configured on the server (AllowedClientIds is empty).");
        }

        var trimmedToken = idToken.Trim();
        var segments = trimmedToken.Split('.');
        if (segments.Length != 3 || !_tokenHandler.CanReadToken(trimmedToken))
        {
            throw new InvalidTokenException("Google ID token must be a valid 3-part JWT.");
        }

        var signingKeys = await _jwksProvider.GetSigningKeysAsync(forceRefresh: false, ct);
        ClaimsPrincipal principal;

        try
        {
            principal = ValidateJwt(trimmedToken, signingKeys, allowedAudiences);
        }
        catch (SecurityTokenSignatureKeyNotFoundException)
        {
            var refreshedKeys = await _jwksProvider.GetSigningKeysAsync(forceRefresh: true, ct);
            principal = ValidateWithCatch(trimmedToken, refreshedKeys, allowedAudiences);
        }
        catch (SecurityTokenInvalidSignatureException)
        {
            var refreshedKeys = await _jwksProvider.GetSigningKeysAsync(forceRefresh: true, ct);
            principal = ValidateWithCatch(trimmedToken, refreshedKeys, allowedAudiences);
        }
        catch (SecurityTokenException ex)
        {
            throw new InvalidTokenException($"Google ID token validation failed: {ex.Message}");
        }

        var emailVerifiedRaw = principal.FindFirst("email_verified")?.Value;
        if (!string.Equals(emailVerifiedRaw, "true", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidTokenException("Google account email is not verified.");
        }

        var emailClaim = principal.FindFirst("email")?.Value ?? principal.FindFirst(ClaimTypes.Email)?.Value;
        if (string.IsNullOrWhiteSpace(emailClaim))
        {
            throw new InvalidTokenException("Google ID token does not contain an email claim.");
        }

        var email = EmailAddress.Create(emailClaim);

        var subClaim = principal.FindFirst("sub")?.Value ?? principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrWhiteSpace(subClaim))
        {
            throw new InvalidTokenException("Google ID token does not contain a subject ('sub') claim.");
        }

        var nameClaim = principal.FindFirst("name")?.Value ?? principal.FindFirst(ClaimTypes.Name)?.Value;
        var fullName = !string.IsNullOrWhiteSpace(nameClaim)
            ? nameClaim.Trim()
            : email.Value.Split('@')[0];

        var hostedDomain = principal.FindFirst("hd")?.Value?.Trim();
        var allowedHostedDomain = string.IsNullOrWhiteSpace(_settings.AllowedHostedDomain)
            ? GoogleAuthSettings.DefaultAllowedHostedDomain
            : _settings.AllowedHostedDomain.Trim();

        var isIctuHostedDomain = !string.IsNullOrWhiteSpace(hostedDomain)
            && string.Equals(hostedDomain, allowedHostedDomain, StringComparison.OrdinalIgnoreCase)
            && email.IsIctuStudentEmail();

        var suggestedStudentCode = isIctuHostedDomain
            ? email.Value.Split('@')[0].ToUpperInvariant()
            : null;

        return new GoogleUserPayload(
            Email: email.Value,
            EmailVerified: true,
            FullName: fullName,
            SubjectId: subClaim.Trim(),
            HostedDomain: string.IsNullOrWhiteSpace(hostedDomain) ? null : hostedDomain,
            IsIctuHostedDomain: isIctuHostedDomain,
            SuggestedStudentCode: suggestedStudentCode);
    }

    private ClaimsPrincipal ValidateWithCatch(
        string token,
        IReadOnlyCollection<SecurityKey> signingKeys,
        string[] allowedAudiences)
    {
        try
        {
            return ValidateJwt(token, signingKeys, allowedAudiences);
        }
        catch (SecurityTokenException ex)
        {
            throw new InvalidTokenException($"Google ID token validation failed: {ex.Message}");
        }
    }

    private ClaimsPrincipal ValidateJwt(
        string token,
        IReadOnlyCollection<SecurityKey> signingKeys,
        string[] allowedAudiences)
    {
        var parameters = new TokenValidationParameters
        {
            RequireSignedTokens = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKeys = signingKeys,
            ValidateIssuer = true,
            ValidIssuers = AllowedIssuers,
            ValidateAudience = true,
            ValidAudiences = allowedAudiences,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1)
        };

        return _tokenHandler.ValidateToken(token, parameters, out _);
    }
}
