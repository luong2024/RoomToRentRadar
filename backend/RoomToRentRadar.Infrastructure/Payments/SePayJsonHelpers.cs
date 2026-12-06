using System.Globalization;
using System.Text.Json;

namespace RoomToRentRadar.Infrastructure.Payments;

internal static class SePayJsonHelpers
{
    public static string? ReadOptionalString(JsonElement obj, string propertyName)
    {
        if (!obj.TryGetProperty(propertyName, out var prop) || prop.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var value = prop.GetString()?.Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    public static bool TryParseVndAmount(JsonElement element, out long amount)
    {
        amount = 0;
        decimal parsed;

        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                var raw = element.GetString();
                if (string.IsNullOrWhiteSpace(raw)
                    || !decimal.TryParse(
                        raw,
                        NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite | NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture,
                        out parsed))
                {
                    return false;
                }

                break;

            case JsonValueKind.Number:
                if (!element.TryGetDecimal(out parsed))
                {
                    return false;
                }

                break;

            default:
                return false;
        }

        if (parsed <= 0m || parsed > long.MaxValue || decimal.Truncate(parsed) != parsed)
        {
            return false;
        }

        amount = (long)parsed;
        return true;
    }
}
