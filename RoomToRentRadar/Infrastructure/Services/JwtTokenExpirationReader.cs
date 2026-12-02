using System.Text;
using System.Text.Json;

namespace RoomToRentRadar.Infrastructure.Services;

/// <summary>
/// Stateless helper for inspecting JWT payload expiration claims without coupling to session state.
/// </summary>
internal static class JwtTokenExpirationReader
{
    public static bool IsExpired(string jwt, int clockSkewSeconds = 60)
    {
        if (string.IsNullOrWhiteSpace(jwt))
        {
            return true;
        }

        var parts = jwt.Split('.');
        if (parts.Length != 3)
        {
            return true;
        }

        try
        {
            var payloadJson = DecodeBase64Url(parts[1]);
            using var doc = JsonDocument.Parse(payloadJson);
            if (doc.RootElement.TryGetProperty("exp", out var expProp) &&
                expProp.TryGetInt64(out var expSeconds))
            {
                var expiration = DateTimeOffset.FromUnixTimeSeconds(expSeconds);
                return DateTimeOffset.UtcNow.AddSeconds(clockSkewSeconds) >= expiration;
            }

            return true;
        }
        catch
        {
            return true;
        }
    }

    private static string DecodeBase64Url(string base64Url)
    {
        var padded = base64Url.Replace('-', '+').Replace('_', '/');
        switch (padded.Length % 4)
        {
            case 2: padded += "=="; break;
            case 3: padded += "="; break;
        }

        var bytes = Convert.FromBase64String(padded);
        return Encoding.UTF8.GetString(bytes);
    }
}
