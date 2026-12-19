using System.Globalization;

namespace RoomToRentRadar.Client.Adapters.Http;

/// <summary>
/// Converts between strong <c>ETag: "&lt;version&gt;"</c> response headers and <c>If-Match</c>
/// request headers for payment order concurrency control (ADR-012, ADR-016, BR-PAY-07/14).
/// </summary>
internal static class PaymentGatewayEtagHelper
{
    public static long? TryReadVersion(HttpResponseMessage response)
    {
        ArgumentNullException.ThrowIfNull(response);

        if (response.Headers.ETag is not { IsWeak: false, Tag: var tag })
        {
            return null;
        }

        var unquoted = tag.Trim().Trim('"');
        return long.TryParse(unquoted, NumberStyles.None, CultureInfo.InvariantCulture, out var version)
            && version >= 1
            ? version
            : null;
    }

    public static string FormatIfMatch(long expectedVersion)
    {
        if (expectedVersion < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(expectedVersion),
                expectedVersion,
                "Expected version must be a positive concurrency version.");
        }

        return $"\"{expectedVersion.ToString(CultureInfo.InvariantCulture)}\"";
    }
}
