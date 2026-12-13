using System.Text.RegularExpressions;

namespace RoomToRentRadar.Services.Profile;

internal static class ProfileInputHelpers
{
    private const int MaxAvatarBytes = 1024 * 1024;
    internal const int MaxKycImageBytes = 5 * 1024 * 1024;

    internal static async Task<byte[]?> ReadKycImageAsync(Stream stream)
    {
        using var memory = new MemoryStream();
        var buffer = new byte[81920];
        while (memory.Length < MaxKycImageBytes)
        {
            var count = (int)Math.Min(buffer.Length, MaxKycImageBytes - memory.Length);
            var read = await stream.ReadAsync(buffer.AsMemory(0, count));
            if (read == 0) return memory.ToArray();
            memory.Write(buffer, 0, read);
        }

        return await stream.ReadAsync(buffer.AsMemory(0, 1)) == 0 ? memory.ToArray() : null;
    }

    internal static bool IsValidVietnamesePhoneNumber(string? phoneNumber)
    {
        if (string.IsNullOrWhiteSpace(phoneNumber))
        {
            return true;
        }

        var normalized = phoneNumber.Trim()
            .Replace(" ", string.Empty)
            .Replace("-", string.Empty)
            .Replace("+84", "0", StringComparison.Ordinal);

        return Regex.IsMatch(normalized, "^(03|05|07|08|09)\\d{8}$");
    }

    internal static async Task<(byte[]? Bytes, bool TooLarge)> ReadAvatarAsync(Stream stream)
    {
        using var memory = new MemoryStream();
        var buffer = new byte[81920];

        while (memory.Length < MaxAvatarBytes)
        {
            var bytesToRead = (int)Math.Min(buffer.Length, MaxAvatarBytes - memory.Length);
            var read = await stream.ReadAsync(buffer.AsMemory(0, bytesToRead));
            if (read == 0)
            {
                return (memory.ToArray(), false);
            }

            memory.Write(buffer, 0, read);
        }

        return (await stream.ReadAsync(buffer.AsMemory(0, 1)) == 0
            ? (memory.ToArray(), false)
            : (null, true));
    }
}
