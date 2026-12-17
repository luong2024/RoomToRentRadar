using System.Security.Cryptography;
using System.Text;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Application.Payments;

/// <summary>
/// BR-PAY-04/05 checkout launcher helpers: 256-bit base64url raw launch tokens are returned once, only their
/// SHA-256 hex hash is persisted, the launcher TTL is min(5 min, order expiry), and the launch URL is built
/// from the configured public base URL.
/// </summary>
internal static class PaymentLaunchTokenService
{
    public const int RawTokenByteLength = 32;
    public const int RawTokenLength = 43;
    public const int HashHexLength = 64;
    public const int LauncherTtlMinutes = 5;
    public const string DefaultPublicBaseUrl = "http://localhost:5000";
    public const string ServerLandingPageLaunchType = "ServerLandingPage";
    private const string CheckoutPathPrefix = "/api/payments/checkout/";

    public static string GenerateRawToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(RawTokenByteLength);
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    public static bool IsValidTokenFormat(string? token)
    {
        if (token is null || token.Length != RawTokenLength)
        {
            return false;
        }

        foreach (var character in token)
        {
            var isAlphaNumeric = character is >= 'A' and <= 'Z'
                or >= 'a' and <= 'z'
                or >= '0' and <= '9';
            if (!isAlphaNumeric && character is not ('-' or '_'))
            {
                return false;
            }
        }

        return true;
    }

    public static string HashToken(string rawToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawToken);
        return ComputeSha256Hex(rawToken);
    }

    public static string ComputeRequestFingerprint(PaymentPurposeType purposeType, string roomId)
    {
        if (!Enum.IsDefined(purposeType))
        {
            throw new DomainValidationException("Unsupported payment purpose type.", ProblemCodes.ValidationFailed);
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        return ComputeSha256Hex($"{purposeType}:{roomId.Trim()}");
    }

    public static DateTime ComputeLaunchTokenExpiry(DateTime utcNow, DateTime orderExpiresAtUtc)
    {
        var fiveMinuteExpiry = utcNow.AddMinutes(LauncherTtlMinutes);
        return fiveMinuteExpiry <= orderExpiresAtUtc ? fiveMinuteExpiry : orderExpiresAtUtc;
    }

    public static string BuildLaunchUrl(string? publicBaseUrl, string rawLaunchToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawLaunchToken);

        var normalizedBaseUrl = string.IsNullOrWhiteSpace(publicBaseUrl)
            ? DefaultPublicBaseUrl
            : publicBaseUrl.Trim().TrimEnd('/');

        if (!Uri.TryCreate(normalizedBaseUrl, UriKind.Absolute, out var baseUri) ||
            (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
        {
            throw new DomainValidationException(
                "PublicBaseUrl must be an absolute http(s) URL.",
                ProblemCodes.ValidationFailed);
        }

        return $"{normalizedBaseUrl}{CheckoutPathPrefix}{rawLaunchToken}";
    }

    public static PaymentCheckoutActionDto CreateCheckoutAction(
        string? publicBaseUrl,
        string rawLaunchToken,
        DateTime expiresAtUtc) =>
        new(
            ServerLandingPageLaunchType,
            BuildLaunchUrl(publicBaseUrl, rawLaunchToken),
            expiresAtUtc);

    private static string ComputeSha256Hex(string value)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
