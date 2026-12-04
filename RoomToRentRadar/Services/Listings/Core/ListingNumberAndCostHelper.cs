using System.Globalization;
using RoomToRentRadar.Converters;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Services;

namespace RoomToRentRadar.Services.Listings.Core;

/// <summary>
/// Culture-aware parsing and formatting of the editor inputs (BR-I18N-03, ui-ux-spec §6) and the
/// estimated monthly total (BR-LST-03). Money is always an integer VND value.
/// </summary>
public static class ListingNumberAndCostHelper
{
    private static readonly string[] CurrencyTokens = ["VND", "VN\u0110", "VN\u0111", "\u20AB", "\u0110", "\u0111"];

    /// <summary>
    /// Parses whole VND from localized text: group separators follow <paramref name="culture"/>
    /// (<c>2.500.000</c> in vi-VN, <c>2,500,000</c> in en-US) and decimal fractions are rejected.
    /// </summary>
    public static bool TryParseVnd(string? text, CultureInfo culture, out long value)
    {
        ArgumentNullException.ThrowIfNull(culture);

        value = 0;
        var cleaned = CleanNumberText(text);
        if (cleaned.Length == 0)
        {
            return false;
        }

        // AllowThousands validates the grouping, so "2.500.000" never silently becomes 2.5 or 2500000.0 in en-US.
        return long.TryParse(cleaned, NumberStyles.AllowThousands, culture, out value) && value >= 0;
    }

    /// <summary>Parses an area in m² with the culture decimal separator; NaN and Infinity are rejected.</summary>
    public static bool TryParseArea(string? text, CultureInfo culture, out double value)
    {
        ArgumentNullException.ThrowIfNull(culture);

        value = 0;
        var cleaned = CleanNumberText(text);
        cleaned = StripAreaSuffix(cleaned);
        if (cleaned.Length == 0)
        {
            return false;
        }

        if (!double.TryParse(cleaned, NumberStyles.Float, culture, out value))
        {
            return false;
        }

        return double.IsFinite(value);
    }

    public static string FormatMoney(long amountVnd, CultureInfo culture) =>
        CultureFormatting.FormatCurrency(amountVnd, culture);

    public static long EstimateMonthlyTotal(
        long monthlyRentVnd,
        long? electricityPriceVndPerKwh,
        long? waterPriceVnd,
        WaterPriceUnit waterPriceUnit,
        long? internetFeeVnd,
        long? parkingFeeVnd) =>
        MonthlyCostCalculator.EstimateMonthlyTotalVnd(
            monthlyRentVnd,
            electricityPriceVndPerKwh,
            waterPriceVnd,
            waterPriceUnit,
            internetFeeVnd,
            parkingFeeVnd);

    /// <summary>Live estimate for the amenities step; null while the rent is still unknown.</summary>
    public static long? EstimateMonthlyTotal(ListingEditorFormState form)
    {
        ArgumentNullException.ThrowIfNull(form);

        if (form.MonthlyRentVnd is not long rent)
        {
            return null;
        }

        return EstimateMonthlyTotal(
            rent,
            form.ElectricityPriceVndPerKwh,
            form.WaterPriceVnd,
            form.WaterPriceUnit,
            form.InternetFeeVnd,
            form.ParkingFeeVnd);
    }

    private static string CleanNumberText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var cleaned = text.Trim();
        foreach (var token in CurrencyTokens)
        {
            cleaned = cleaned.Replace(token, string.Empty, StringComparison.OrdinalIgnoreCase);
        }

        var characters = cleaned.Where(character => !char.IsWhiteSpace(character)).ToArray();
        return new string(characters);
    }

    private static string StripAreaSuffix(string text)
    {
        if (text.EndsWith("m\u00B2", StringComparison.OrdinalIgnoreCase))
        {
            return text[..^2];
        }

        if (text.EndsWith("m2", StringComparison.OrdinalIgnoreCase))
        {
            return text[..^2];
        }

        return text.EndsWith('m') || text.EndsWith('M') ? text[..^1] : text;
    }
}
