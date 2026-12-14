using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.ValueObjects;

/// <summary>
/// Star count distribution for a room's reviews (US16 AC2).
/// </summary>
public sealed class StarBreakdown
{
    public int FiveStars { get; }
    public int FourStars { get; }
    public int ThreeStars { get; }
    public int TwoStars { get; }
    public int OneStar { get; }

    public int TotalCount => FiveStars + FourStars + ThreeStars + TwoStars + OneStar;

    public StarBreakdown(int fiveStars, int fourStars, int threeStars, int twoStars, int oneStar)
    {
        ValidateNonNegative(fiveStars, nameof(fiveStars));
        ValidateNonNegative(fourStars, nameof(fourStars));
        ValidateNonNegative(threeStars, nameof(threeStars));
        ValidateNonNegative(twoStars, nameof(twoStars));
        ValidateNonNegative(oneStar, nameof(oneStar));

        FiveStars = fiveStars;
        FourStars = fourStars;
        ThreeStars = threeStars;
        TwoStars = twoStars;
        OneStar = oneStar;
    }

    private static void ValidateNonNegative(int count, string paramName)
    {
        if (count < 0)
        {
            throw new DomainValidationException(
                $"Star count '{paramName}' cannot be negative.",
                "VALIDATION_FAILED");
        }
    }
}

/// <summary>
/// Aggregated rating summary and sentiment tier for a room (US16 AC2, AC3).
/// </summary>
public sealed class RoomRatingSummary
{
    public const double LowTierUpperExclusive = 2.5;
    public const double HighTierLowerInclusive = 4.0;

    public double? AverageRating { get; }
    public int TotalReviews { get; }
    public StarBreakdown Breakdown { get; }
    public RatingTier Tier { get; }

    public static RoomRatingSummary Empty { get; } = FromCounts(0, 0, 0, 0, 0);

    private RoomRatingSummary(double? averageRating, int totalReviews, StarBreakdown breakdown, RatingTier tier)
    {
        AverageRating = averageRating;
        TotalReviews = totalReviews;
        Breakdown = breakdown;
        Tier = tier;
    }

    public static RoomRatingSummary FromCounts(
        int fiveStars,
        int fourStars,
        int threeStars,
        int twoStars,
        int oneStar)
    {
        var breakdown = new StarBreakdown(fiveStars, fourStars, threeStars, twoStars, oneStar);
        var total = breakdown.TotalCount;

        if (total == 0)
        {
            return new RoomRatingSummary(null, 0, breakdown, RatingTier.Unrated);
        }

        var weightedSum = (fiveStars * 5.0)
            + (fourStars * 4.0)
            + (threeStars * 3.0)
            + (twoStars * 2.0)
            + (oneStar * 1.0);

        var average = Math.Round(weightedSum / total, 2, MidpointRounding.AwayFromZero);
        var tier = ClassifyTier(average, total);

        return new RoomRatingSummary(average, total, breakdown, tier);
    }

    public static RatingTier ClassifyTier(double? averageRating, int totalReviews)
    {
        if (totalReviews <= 0 || averageRating is null || !double.IsFinite(averageRating.Value))
        {
            return RatingTier.Unrated;
        }

        if (averageRating.Value < LowTierUpperExclusive)
        {
            return RatingTier.Low;
        }

        if (averageRating.Value < HighTierLowerInclusive)
        {
            return RatingTier.Medium;
        }

        return RatingTier.High;
    }
}
