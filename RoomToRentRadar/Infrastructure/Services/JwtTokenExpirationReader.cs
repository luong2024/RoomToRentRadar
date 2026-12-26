using System.Text;
using System.Text.Json;

namespace RoomToRentRadar.Infrastructure.Services;

/// <summary>
/// Stateless helper for inspecting JWT payload claims without coupling to session state.
/// </summary>
internal static class JwtTokenExpirationReader
{
    public static bool IsExpired(string jwt, int clockSkewSeconds = 60)
    {
        if (string.IsNullOrWhiteSpace(jwt))
        {
            return true;
        }

        return ReadClaim(jwt, claims =>
            !claims.TryGetProperty("exp", out var expiration) ||
            !expiration.TryGetInt64(out var seconds) ||
            DateTimeOffset.UtcNow.AddSeconds(clockSkewSeconds) >= DateTimeOffset.FromUnixTimeSeconds(seconds),
            fallback: true);
    }

    // Used only to display client features. The API validates the signed token.
    public static bool IsVerified(string jwt) => ReadClaim(jwt, claims =>
        claims.TryGetProperty("IsVerified", out var value) &&
        (value.ValueKind == JsonValueKind.True ||
         value.ValueKind == JsonValueKind.String && value.GetString() == "true"),
        fallback: false);

    private static bool ReadClaim(string jwt, Func<JsonElement, bool> read, bool fallback)
    {
        var parts = jwt.Split('.');
        if (parts.Length != 3)
        {
            return fallback;
        }

        try
        {
            using var document = JsonDocument.Parse(DecodeBase64Url(parts[1]));
            return read(document.RootElement);
        }
        catch (Exception exception) when (exception is FormatException or JsonException or InvalidOperationException or ArgumentOutOfRangeException)
        {
            return fallback;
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
