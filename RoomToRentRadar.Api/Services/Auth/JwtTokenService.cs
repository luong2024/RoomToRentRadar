using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RoomToRentRadar.Api.Models;

namespace RoomToRentRadar.Api.Services.Auth;

/// <summary>
/// Tạo và xác thực HS256 JWT thuần .NET (không phụ thuộc thêm package ngoài).
/// </summary>
public sealed class JwtTokenService : IJwtTokenService
{
    private const string HeaderJson = """{"alg":"HS256","typ":"JWT"}""";

    private readonly JwtOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly byte[] _keyBytes;

    public JwtTokenService(JwtOptions options, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.SigningKey) || Encoding.UTF8.GetByteCount(options.SigningKey) < 32)
        {
            throw new InvalidOperationException("Jwt:SigningKey phải có độ dài tối thiểu 32 byte.");
        }

        _options = options;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _keyBytes = Encoding.UTF8.GetBytes(options.SigningKey);
    }

    public (string Token, DateTimeOffset ExpiresAt) CreateToken(UserAccountDocument user)
    {
        ArgumentNullException.ThrowIfNull(user);

        var now = _timeProvider.GetUtcNow();
        var expiresAt = now.AddHours(Math.Max(1, _options.ExpirationHours));

        var payload = new Dictionary<string, object?>
        {
            ["sub"] = user.Id,
            ["email"] = user.Email,
            ["name"] = user.FullName,
            ["role"] = user.Role,
            ["iss"] = _options.Issuer,
            ["aud"] = _options.Audience,
            ["iat"] = now.ToUnixTimeSeconds(),
            ["exp"] = expiresAt.ToUnixTimeSeconds()
        };

        var headerEncoded = Base64UrlEncode(Encoding.UTF8.GetBytes(HeaderJson));
        var payloadEncoded = Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(payload));
        var signingInput = $"{headerEncoded}.{payloadEncoded}";
        var signature = ComputeHmac(signingInput);

        return ($"{signingInput}.{Base64UrlEncode(signature)}", expiresAt);
    }

    public ClaimsPrincipal? ValidateToken(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        var parts = token.Trim().Split('.');
        if (parts.Length != 3)
        {
            return null;
        }

        var headerBytes = Base64UrlDecode(parts[0]);
        var payloadBytes = Base64UrlDecode(parts[1]);
        var signatureBytes = Base64UrlDecode(parts[2]);
        if (headerBytes is null || payloadBytes is null || signatureBytes is null)
        {
            return null;
        }

        var expectedSignature = ComputeHmac($"{parts[0]}.{parts[1]}");
        if (!CryptographicOperations.FixedTimeEquals(signatureBytes, expectedSignature))
        {
            return null;
        }

        try
        {
            using var headerDoc = JsonDocument.Parse(headerBytes);
            if (!headerDoc.RootElement.TryGetProperty("alg", out var algProp)
                || !string.Equals(algProp.GetString(), "HS256", StringComparison.Ordinal))
            {
                return null;
            }

            using var payloadDoc = JsonDocument.Parse(payloadBytes);
            var root = payloadDoc.RootElement;

            var issuer = GetString(root, "iss");
            var audience = GetString(root, "aud");
            if (!string.Equals(issuer, _options.Issuer, StringComparison.Ordinal)
                || !string.Equals(audience, _options.Audience, StringComparison.Ordinal))
            {
                return null;
            }

            if (!root.TryGetProperty("exp", out var expProp) || !expProp.TryGetInt64(out var expUnix))
            {
                return null;
            }

            var nowUnix = _timeProvider.GetUtcNow().ToUnixTimeSeconds();
            if (expUnix <= nowUnix)
            {
                return null;
            }

            var sub = GetString(root, "sub");
            if (string.IsNullOrWhiteSpace(sub))
            {
                return null;
            }

            var email = GetString(root, "email") ?? string.Empty;
            var name = GetString(root, "name") ?? string.Empty;
            var role = GetString(root, "role") ?? string.Empty;

            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, sub),
                new("sub", sub),
                new(ClaimTypes.Email, email),
                new(ClaimTypes.Name, name)
            };

            if (!string.IsNullOrWhiteSpace(role))
            {
                claims.Add(new Claim(ClaimTypes.Role, role));
                claims.Add(new Claim("role", role));
            }

            var identity = new ClaimsIdentity(claims, authenticationType: "Bearer");
            return new ClaimsPrincipal(identity);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private byte[] ComputeHmac(string signingInput)
    {
        using var hmac = new HMACSHA256(_keyBytes);
        return hmac.ComputeHash(Encoding.UTF8.GetBytes(signingInput));
    }

    private static string? GetString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    private static byte[]? Base64UrlDecode(string input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return null;
        }

        var padded = input.Replace('-', '+').Replace('_', '/');
        switch (padded.Length % 4)
        {
            case 2: padded += "=="; break;
            case 3: padded += "="; break;
            case 0: break;
            default: return null;
        }

        try
        {
            return Convert.FromBase64String(padded);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
