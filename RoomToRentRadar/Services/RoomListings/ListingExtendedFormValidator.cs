using System.Globalization;
using System.Text.RegularExpressions;
using RoomToRentRadar.Models.RoomListings;

namespace RoomToRentRadar.Services.RoomListings;

/// <summary>
/// Pure validation and culture-safe parsing rules for extended listing fields (T08.6/T08.8).
/// Validates extended fields whenever supplied without prematurely enforcing T08.10 required-on-create rules.
/// </summary>
public static partial class ListingExtendedFormValidator
{
    public const decimal MaxFeeAmountVnd = 100_000_000m;
    public const int MaxOtherFeesCount = 15;
    public const int MaxOtherFeeNameLength = 100;
    public const int MaxContactNameLength = 120;
    public const int MaxStreetAddressLength = 300;
    public const int MaxVisitorConditionsLength = 500;

    [GeneratedRegex(@"^(03|05|07|08|09)\d{8}$", RegexOptions.CultureInvariant)]
    private static partial Regex VietnamMobileRegex();

    public static bool TryParseNonNegativeInt(string? raw, out int value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim();
        return int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value >= 0;
    }

    public static bool TryParsePositiveInt(string? raw, out int value)
    {
        value = 0;
        return TryParseNonNegativeInt(raw, out value) && value > 0;
    }

    /// <summary>
    /// Parses a VND fee amount safely across Vietnamese grouping (e.g. "2.500.000") and decimal inputs
    /// without misinterpreting thousands separators as decimal points or using floating-point math.
    /// </summary>
    public static bool TryParseFeeAmount(string? raw, out decimal amount)
    {
        amount = 0m;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var cleaned = raw.Trim().Replace(" ", string.Empty, StringComparison.Ordinal);
        if (cleaned.StartsWith('-'))
        {
            return false;
        }

        // Reject values that contain invalid characters before normalizing separators.
        foreach (var ch in cleaned)
        {
            if (!char.IsDigit(ch) && ch != '.' && ch != ',')
            {
                return false;
            }
        }

        var dotCount = cleaned.Count(c => c == '.');
        var commaCount = cleaned.Count(c => c == ',');

        string normalized;
        if (dotCount > 0 && commaCount > 0)
        {
            // Determine whether '.' or ',' is the decimal separator based on the rightmost occurrence.
            var lastDot = cleaned.LastIndexOf('.');
            var lastComma = cleaned.LastIndexOf(',');
            normalized = lastComma > lastDot
                ? cleaned.Replace(".", string.Empty, StringComparison.Ordinal).Replace(",", ".", StringComparison.Ordinal)
                : cleaned.Replace(",", string.Empty, StringComparison.Ordinal);
        }
        else if (dotCount > 1)
        {
            // Multiple dots are thousands separators (e.g. 2.500.000).
            normalized = cleaned.Replace(".", string.Empty, StringComparison.Ordinal);
        }
        else if (commaCount > 1)
        {
            // Multiple commas are thousands separators (e.g. 2,500,000).
            normalized = cleaned.Replace(",", string.Empty, StringComparison.Ordinal);
        }
        else if (dotCount == 1)
        {
            var digitsAfter = cleaned.Length - cleaned.IndexOf('.') - 1;
            // Treat ".000" (3 digits) as thousands separator in VND (e.g. "3.500" -> 3500).
            normalized = digitsAfter == 3
                ? cleaned.Replace(".", string.Empty, StringComparison.Ordinal)
                : cleaned;
        }
        else if (commaCount == 1)
        {
            var digitsAfter = cleaned.Length - cleaned.IndexOf(',') - 1;
            normalized = digitsAfter == 3
                ? cleaned.Replace(",", string.Empty, StringComparison.Ordinal)
                : cleaned.Replace(",", ".", StringComparison.Ordinal);
        }
        else
        {
            normalized = cleaned;
        }

        if (!decimal.TryParse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed))
        {
            return false;
        }

        if (parsed < 0m || parsed > MaxFeeAmountVnd || decimal.Round(parsed, 2) != parsed)
        {
            return false;
        }

        amount = parsed;
        return true;
    }

    public static string? NormalizeVietnamPhone(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return null;
        }

        return input.Trim()
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace("+84", "0", StringComparison.Ordinal);
    }

    public static bool IsValidVietnamPhone(string? input)
    {
        var normalized = NormalizeVietnamPhone(input);
        return normalized is not null && VietnamMobileRegex().IsMatch(normalized);
    }

    public static string? ValidateUtilityFee(UtilityFeeDraftItem fee, out decimal? parsedAmount)
    {
        parsedAmount = null;
        if (!fee.IsSpecified)
        {
            return null;
        }

        if (ListingFeeBillingOptions.IsFreeOrIncluded(fee.BillingTypeCode))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(fee.AmountText))
        {
            return $"Enter an amount for {fee.DisplayName} or choose Free / Included in rent.";
        }

        if (!TryParseFeeAmount(fee.AmountText, out var amount))
        {
            return $"{fee.DisplayName} amount must be a valid non-negative number up to {MaxFeeAmountVnd:N0} VND.";
        }

        parsedAmount = amount;
        return null;
    }

    public static string? ValidateAdditionalFee(AdditionalFeeDraftItem fee, out decimal? parsedAmount)
    {
        parsedAmount = null;
        if (string.IsNullOrWhiteSpace(fee.Name))
        {
            return "Additional fee name is required.";
        }

        if (fee.Name.Trim().Length > MaxOtherFeeNameLength)
        {
            return $"Additional fee name must not exceed {MaxOtherFeeNameLength} characters.";
        }

        if (ListingFeeBillingOptions.IsFreeOrIncluded(fee.BillingTypeCode))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(fee.AmountText))
        {
            return "Enter an amount or choose Free / Included in rent.";
        }

        if (!TryParseFeeAmount(fee.AmountText, out var amount))
        {
            return $"Amount must be a valid non-negative number up to {MaxFeeAmountVnd:N0} VND.";
        }

        parsedAmount = amount;
        return null;
    }
}
