using System.Security.Cryptography;

namespace RoomToRentRadar.Api.Services.Auth;

/// <summary>
/// Băm và xác minh mật khẩu bằng PBKDF2-SHA256 kèm salt ngẫu nhiên 16 byte và so sánh constant-time.
/// </summary>
public static class PasswordHasher
{
    private const int Iterations = 100_000;
    private const int SaltSize = 16;
    private const int KeySize = 32;

    private static readonly Lazy<(string Hash, string Salt)> DummyCredential =
        new(() => HashPassword("RoomToRentRadar-timing-dummy"));

    /// <summary>
    /// Chạy PBKDF2 đủ số vòng dù email không tồn tại, để thời gian phản hồi không tiết lộ email nào đã đăng ký.
    /// Luôn trả về false.
    /// </summary>
    public static bool VerifyAgainstDummy(string password)
    {
        var (hash, salt) = DummyCredential.Value;
        VerifyPassword(string.IsNullOrEmpty(password) ? " " : password, hash, salt);
        return false;
    }

    public static (string Hash, string Salt) HashPassword(string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);

        var saltBytes = RandomNumberGenerator.GetBytes(SaltSize);
        var hashBytes = Rfc2898DeriveBytes.Pbkdf2(
            password,
            saltBytes,
            Iterations,
            HashAlgorithmName.SHA256,
            KeySize);

        return (Convert.ToBase64String(hashBytes), Convert.ToBase64String(saltBytes));
    }

    public static bool VerifyPassword(string password, string storedHash, string storedSalt)
    {
        if (string.IsNullOrEmpty(password)
            || string.IsNullOrWhiteSpace(storedHash)
            || string.IsNullOrWhiteSpace(storedSalt))
        {
            return false;
        }

        try
        {
            var saltBytes = Convert.FromBase64String(storedSalt);
            var expectedHash = Convert.FromBase64String(storedHash);
            var actualHash = Rfc2898DeriveBytes.Pbkdf2(
                password,
                saltBytes,
                Iterations,
                HashAlgorithmName.SHA256,
                expectedHash.Length);

            return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
