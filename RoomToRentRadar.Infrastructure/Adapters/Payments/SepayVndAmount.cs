using System.Globalization;

namespace RoomToRentRadar.Infrastructure.Adapters.Payments;

internal static class SepayVndAmount
{
    public static string Normalize(string raw)
    {
        var trimmed = raw.Trim();
        var decimalPointIndex = trimmed.IndexOf('.');
        if (decimalPointIndex <= 0 || decimalPointIndex == trimmed.Length - 1)
        {
            return trimmed;
        }

        var integerPart = trimmed.AsSpan(0, decimalPointIndex);
        var fractionalPart = trimmed.AsSpan(decimalPointIndex + 1);
        return AllDigits(integerPart) && AllZeros(fractionalPart)
            ? integerPart.ToString()
            : trimmed;
    }

    public static bool TryParse(string? raw, out long amount)
    {
        amount = 0;
        if (raw is null)
        {
            return false;
        }

        var normalized = Normalize(raw);
        return normalized.Length > 0 &&
            long.TryParse(normalized, NumberStyles.None, CultureInfo.InvariantCulture, out amount);
    }

    private static bool AllDigits(ReadOnlySpan<char> value)
    {
        foreach (var character in value)
        {
            if (character is < '0' or > '9')
            {
                return false;
            }
        }

        return true;
    }

    private static bool AllZeros(ReadOnlySpan<char> value)
    {
        foreach (var character in value)
        {
            if (character != '0')
            {
                return false;
            }
        }

        return true;
    }
}
