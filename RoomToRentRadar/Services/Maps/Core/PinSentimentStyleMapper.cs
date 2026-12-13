using System.Globalization;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Services.Maps.Core;

/// <summary>
/// Semantic color token and WCAG 2.2 AA fallback hex specification for a map pin tier (US16 AC3).
/// </summary>
public sealed record PinSentimentStyle(
    RatingTier Tier,
    string FillToken,
    string FillFallbackHex,
    string OutlineToken,
    string OutlineFallbackHex,
    string TextToken,
    string TextFallbackHex);

/// <summary>
/// Maps <see cref="RatingTier"/> values to WCAG 2.2 AA compliant color tokens (US16 AC3).
/// </summary>
public static class PinSentimentStyleMapper
{
    private static readonly PinSentimentStyle HighStyle = new(
        RatingTier.High,
        "MapPinHighFill", "#15803D",
        "MapPinHighOutline", "#14532D",
        "MapPinHighText", "#FFFFFF");

    private static readonly PinSentimentStyle MediumStyle = new(
        RatingTier.Medium,
        "MapPinMediumFill", "#B45309",
        "MapPinMediumOutline", "#78350F",
        "MapPinMediumText", "#FFFFFF");

    private static readonly PinSentimentStyle LowStyle = new(
        RatingTier.Low,
        "MapPinLowFill", "#DC2626",
        "MapPinLowOutline", "#991B1B",
        "MapPinLowText", "#FFFFFF");

    private static readonly PinSentimentStyle UnratedStyle = new(
        RatingTier.Unrated,
        "MapPinUnratedFill", "#FFFFFF",
        "MapPinUnratedOutline", "#CBD5E1",
        "MapPinUnratedText", "#1E293B");

    private static readonly IReadOnlyDictionary<RatingTier, PinSentimentStyle> Styles =
        new Dictionary<RatingTier, PinSentimentStyle>
        {
            [RatingTier.High] = HighStyle,
            [RatingTier.Medium] = MediumStyle,
            [RatingTier.Low] = LowStyle,
            [RatingTier.Unrated] = UnratedStyle
        };

    public static PinSentimentStyle GetStyle(RatingTier tier) =>
        Styles.TryGetValue(tier, out var style) ? style : UnratedStyle;

    /// <summary>
    /// Computes WCAG 2.2 contrast ratio between two <c>#RRGGBB</c> colors (1.0 to 21.0).
    /// </summary>
    public static double CalculateContrastRatio(string hexA, string hexB)
    {
        var l1 = RelativeLuminance(hexA);
        var l2 = RelativeLuminance(hexB);
        var lighter = Math.Max(l1, l2);
        var darker = Math.Min(l1, l2);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double RelativeLuminance(string hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            throw new ArgumentException("Hex color is required.", nameof(hex));
        }

        var span = hex.AsSpan().Trim();
        if (span.StartsWith("#", StringComparison.Ordinal))
        {
            span = span[1..];
        }

        if (span.Length != 6)
        {
            throw new FormatException($"Expected 6-digit hex color, got '{hex}'.");
        }

        var r = Linearize(byte.Parse(span[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0);
        var g = Linearize(byte.Parse(span.Slice(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0);
        var b = Linearize(byte.Parse(span.Slice(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0);
        return (0.2126 * r) + (0.7152 * g) + (0.0722 * b);
    }

    private static double Linearize(double channel) =>
        channel <= 0.03928 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);
}
