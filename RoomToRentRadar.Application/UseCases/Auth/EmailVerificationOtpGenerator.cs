using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.UseCases.Auth;

/// <summary>
/// Crypto-random 6-digit OTP generator and constant-time SHA-256 verifier (BR-AUTH-09, T13.10).
/// </summary>
internal static class EmailVerificationOtpGenerator
{
    public static string GenerateCode()
    {
        var value = RandomNumberGenerator.GetInt32(0, 1_000_000);
        return value.ToString("D6", CultureInfo.InvariantCulture);
    }

    public static string HashCode(string plainCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(plainCode);
        var bytes = Encoding.UTF8.GetBytes(plainCode.Trim());
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash);
    }

    public static bool VerifyHash(string plainCode, string expectedHashHex)
    {
        if (string.IsNullOrWhiteSpace(plainCode) || string.IsNullOrWhiteSpace(expectedHashHex))
        {
            return false;
        }

        var actualHashHex = HashCode(plainCode);
        var actualBytes = Encoding.UTF8.GetBytes(actualHashHex);
        var expectedBytes = Encoding.UTF8.GetBytes(expectedHashHex.Trim().ToUpperInvariant());
        return actualBytes.Length == expectedBytes.Length
            && CryptographicOperations.FixedTimeEquals(actualBytes, expectedBytes);
    }

    public static bool IsValidSixDigitCode(string? rawCode)
    {
        if (string.IsNullOrWhiteSpace(rawCode))
        {
            return false;
        }

        var trimmed = rawCode.Trim();
        if (trimmed.Length != PendingEmailRegistration.CodeLength)
        {
            return false;
        }

        foreach (var ch in trimmed)
        {
            if (ch < '0' || ch > '9')
            {
                return false;
            }
        }

        return true;
    }
}
