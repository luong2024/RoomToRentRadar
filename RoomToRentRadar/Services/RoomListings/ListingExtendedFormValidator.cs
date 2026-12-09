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

    [GeneratedRegex(@"^([1-9]\d{0,2}(\.\d{3})+|\d+)$", RegexOptions.CultureInvariant)]
    private static partial Regex WholeVndRegex();

    [GeneratedRegex(@"^-?([1-9]\d{0,2}(\.\d{3})+|[1-9]\d{0,2}(,\d{3}){2,}|\d+)$", RegexOptions.CultureInvariant)]
    private static partial Regex SignedWholeVndRegex();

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
    /// Parses a whole VND amount safely, accepting plain integers (e.g. "3500") and Vietnamese dot-grouped
    /// integers (e.g. "3.500", "2.500.000"), while rejecting decimal fractions (e.g. "0,5", "3.500,25", "3500.25").
    /// When <paramref name="allowSignedOrMultiComma"/> is true, preserves negative whole integers (e.g. "-1000")
    /// for range-error reporting and multi-comma thousands grouping (e.g. "1,500,000").
    /// </summary>
    public static bool TryParseWholeVndAmount(string? raw, out decimal amount, bool allowSignedOrMultiComma = false)
    {
        amount = 0m;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var cleaned = raw.Trim().Replace(" ", string.Empty, StringComparison.Ordinal);
        var regex = allowSignedOrMultiComma ? SignedWholeVndRegex() : WholeVndRegex();
        if (!regex.IsMatch(cleaned))
        {
            return false;
        }

        var digitsOnly = cleaned
            .Replace(".", string.Empty, StringComparison.Ordinal)
            .Replace(",", string.Empty, StringComparison.Ordinal);
        if (!decimal.TryParse(digitsOnly, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            return false;
        }

        if ((!allowSignedOrMultiComma && parsed < 0m) || decimal.Truncate(parsed) != parsed)
        {
            return false;
        }

        amount = parsed;
        return true;
    }

    /// <summary>
    /// Parses a whole VND fee amount within [0, MaxFeeAmountVnd].
    /// </summary>
    public static bool TryParseFeeAmount(string? raw, out decimal amount)
    {
        if (!TryParseWholeVndAmount(raw, out var parsed) || parsed > MaxFeeAmountVnd)
        {
            amount = 0m;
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
            return $"{fee.DisplayName} amount must be a whole VND amount up to {MaxFeeAmountVnd:N0} VND.";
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
            return $"Amount must be a whole VND amount up to {MaxFeeAmountVnd:N0} VND.";
        }

        parsedAmount = amount;
        return null;
    }
}
