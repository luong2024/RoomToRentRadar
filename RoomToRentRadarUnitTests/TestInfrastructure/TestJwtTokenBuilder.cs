using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace RoomToRentRadarUnitTests.TestInfrastructure;

/// <summary>
/// Generates valid, expired, and mismatched-signature JWT bearer tokens for API integration
/// and adversarial authorization tests.
/// </summary>
public sealed class TestJwtTokenBuilder
{
    public const string DefaultSigningKey = "shared-test-infrastructure-signing-key-32-bytes-long!!";
    public const string DefaultIssuer = "RoomToRentRadar.Api";
    public const string DefaultAudience = "RoomToRentRadar.Client";

    private readonly string _signingKey;
    private readonly string _issuer;
    private readonly string _audience;

    public TestJwtTokenBuilder(
        string signingKey = DefaultSigningKey,
        string issuer = DefaultIssuer,
        string audience = DefaultAudience)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(signingKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(audience);

        if (Encoding.UTF8.GetByteCount(signingKey) < 32)
        {
            throw new ArgumentException("JWT signing key must be at least 32 bytes.", nameof(signingKey));
        }

        _signingKey = signingKey;
        _issuer = issuer;
        _audience = audience;
    }

    public string CreateToken(
        string userId,
        string role = "Student",
        bool isVerified = true,
        TimeSpan? lifetime = null,
        IEnumerable<Claim>? extraClaims = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(role);

        var validFor = lifetime ?? TimeSpan.FromHours(1);
        if (validFor <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(lifetime), "Token lifetime must be positive.");
        }

        var now = DateTime.UtcNow;
        return BuildJwt(
            _signingKey,
            userId,
            role,
            isVerified,
            notBeforeUtc: now.AddMinutes(-1),
            expiresUtc: now.Add(validFor),
            extraClaims);
    }

    public string CreateExpiredToken(
        string userId,
        string role = "Student",
        bool isVerified = true,
        TimeSpan? expiredAgo = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(role);

        var ago = expiredAgo ?? TimeSpan.FromMinutes(10);
        if (ago <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(expiredAgo), "Expired duration must be positive.");
        }

        var expires = DateTime.UtcNow.Subtract(ago);
        var notBefore = expires.AddMinutes(-30);
        return BuildJwt(_signingKey, userId, role, isVerified, notBefore, expires, extraClaims: null);
    }

    public string CreateTokenWithSigningKey(
        string signingKey,
        string userId,
        string role = "Student",
        bool isVerified = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(signingKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(role);

        if (Encoding.UTF8.GetByteCount(signingKey) < 32)
        {
            throw new ArgumentException("JWT signing key must be at least 32 bytes.", nameof(signingKey));
        }

        var now = DateTime.UtcNow;
        return BuildJwt(
            signingKey,
            userId,
            role,
            isVerified,
            notBeforeUtc: now.AddMinutes(-1),
            expiresUtc: now.AddHours(1),
            extraClaims: null);
    }

    public static void AttachBearerToken(HttpRequestMessage request, string token)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    public static void AttachBearerToken(HttpClient client, string token)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    private string BuildJwt(
        string signingKey,
        string userId,
        string role,
        bool isVerified,
        DateTime notBeforeUtc,
        DateTime expiresUtc,
        IEnumerable<Claim>? extraClaims)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new("sub", userId),
            new("role", role),
            new(ClaimTypes.Role, role),
            new("is_verified", isVerified ? "true" : "false"),
            new("jti", Guid.NewGuid().ToString("N"))
        };

        if (extraClaims is not null)
        {
            claims.AddRange(extraClaims);
        }

        var token = new JwtSecurityToken(
            issuer: _issuer,
            audience: _audience,
            claims: claims,
            notBefore: notBeforeUtc,
            expires: expiresUtc,
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
