using System.Globalization;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.Admin;

/// <summary>
/// Parses the strong <c>If-Match</c> header of the admin moderation mutations (ADR-012 5):
/// a missing header is <c>428 IF_MATCH_REQUIRED</c>; a weak <c>W/</c> prefix, a non-positive value or
/// anything that is not a version number is <c>412 ETAG_MISMATCH</c>. There is no weak fallback.
/// </summary>
internal static class StrongIfMatchParser
{
    public static long ParseRequiredVersion(string? ifMatch)
    {
        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            throw new IfMatchRequiredException();
        }

        var value = ifMatch.Trim();
        if (value.StartsWith("W/", StringComparison.OrdinalIgnoreCase))
        {
            throw new EtagMismatchException("Weak If-Match values are not accepted for moderation mutations.");
        }

        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
        {
            value = value[1..^1];
        }

        // NumberStyles.None rejects signs, whitespace and separators, so only digits parse.
        if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version < 1)
        {
            throw new EtagMismatchException();
        }

        return version;
    }
}
