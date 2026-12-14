using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadarUnitTests.Domain;

[TestFixture]
public class RoomReviewTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

    [Test]
    public void Create_ValidInputs_NormalizesAndSetsDefaults()
    {
        var review = RoomReview.Create(
            id: "  rev-1  ",
            roomId: "  room-1 ",
            studentId: " student-1 ",
            rating: 5,
            comment: "  Clean and quiet room!  ",
            utcNow: FixedNow);

        Assert.Multiple(() =>
        {
            Assert.That(review.Id, Is.EqualTo("rev-1"));
            Assert.That(review.RoomId, Is.EqualTo("room-1"));
            Assert.That(review.StudentId, Is.EqualTo("student-1"));
            Assert.That(review.Rating, Is.EqualTo(5));
            Assert.That(review.Comment, Is.EqualTo("Clean and quiet room!"));
            Assert.That(review.Version, Is.EqualTo(1));
            Assert.That(review.ConcurrencyToken, Is.EqualTo("1"));
            Assert.That(review.CreatedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(review.UpdatedAtUtc, Is.EqualTo(FixedNow));
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void Create_BlankComment_StoresNull(string? comment)
    {
        var review = RoomReview.Create("rev-1", "room-1", "student-1", 4, comment, FixedNow);
        Assert.That(review.Comment, Is.Null);
    }

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(6)]
    public void Create_InvalidRating_ThrowsDomainValidationException(int invalidRating)
    {
        Assert.Throws<DomainValidationException>(() =>
            RoomReview.Create("rev-1", "room-1", "student-1", invalidRating, "ok", FixedNow));
    }

    [Test]
    public void Create_CommentExactly500Chars_Succeeds()
    {
        var maxComment = new string('a', RoomReview.MaxCommentLength);
        var review = RoomReview.Create("rev-1", "room-1", "student-1", 4, maxComment, FixedNow);
        Assert.That(review.Comment, Is.EqualTo(maxComment));
    }

    [TestCase(2.49, 1, RatingTier.Low)]
    [TestCase(2.50, 1, RatingTier.Medium)]
    [TestCase(3.99, 1, RatingTier.Medium)]
    [TestCase(4.00, 1, RatingTier.High)]
    [TestCase(double.NaN, 1, RatingTier.Unrated)]
    [TestCase(double.PositiveInfinity, 1, RatingTier.Unrated)]
    [TestCase(double.NegativeInfinity, 1, RatingTier.Unrated)]
    public void RoomRatingSummary_ClassifyTier_HandlesBoundariesAndNonFinite(
        double average,
        int totalReviews,
        RatingTier expectedTier)
    {
        Assert.That(RoomRatingSummary.ClassifyTier(average, totalReviews), Is.EqualTo(expectedTier));
    }

    [Test]
    public void Create_CommentExceeds500Chars_ThrowsDomainValidationException()
    {
        var tooLong = new string('a', RoomReview.MaxCommentLength + 1);
        Assert.Throws<DomainValidationException>(() =>
            RoomReview.Create("rev-1", "room-1", "student-1", 4, tooLong, FixedNow));
    }

    [TestCase("")]
    [TestCase("   ")]
    public void Create_MissingRequiredIds_ThrowsDomainValidationException(string emptyValue)
    {
        Assert.Multiple(() =>
        {
            Assert.Throws<DomainValidationException>(() =>
                RoomReview.Create(emptyValue, "room-1", "student-1", 5, null, FixedNow));
            Assert.Throws<DomainValidationException>(() =>
                RoomReview.Create("rev-1", emptyValue, "student-1", 5, null, FixedNow));
            Assert.Throws<DomainValidationException>(() =>
                RoomReview.Create("rev-1", "room-1", emptyValue, 5, null, FixedNow));
        });
    }

    [Test]
    public void Update_ValidInputs_UpdatesRatingCommentAndTimestamp()
    {
        var review = RoomReview.Create("rev-1", "room-1", "student-1", 3, "Okay", FixedNow);
        var later = FixedNow.AddHours(2);

        review.Update(5, "  Much better now  ", later);

        Assert.Multiple(() =>
        {
            Assert.That(review.Rating, Is.EqualTo(5));
            Assert.That(review.Comment, Is.EqualTo("Much better now"));
            Assert.That(review.UpdatedAtUtc, Is.EqualTo(later));
        });
    }

    [Test]
    public void RoomRatingSummary_FromCounts_ComputesAverageBreakdownAndTier()
    {
        var empty = RoomRatingSummary.Empty;
        var low = RoomRatingSummary.FromCounts(0, 0, 1, 1, 2); // (3+2+2)/4 = 1.75 -> Low
        var medium = RoomRatingSummary.FromCounts(0, 1, 1, 0, 0); // (4+3)/2 = 3.5 -> Medium
        var high = RoomRatingSummary.FromCounts(1, 1, 0, 0, 0); // (5+4)/2 = 4.5 -> High

        Assert.Multiple(() =>
        {
            Assert.That(empty.AverageRating, Is.Null);
            Assert.That(empty.TotalReviews, Is.Zero);
            Assert.That(empty.Tier, Is.EqualTo(RatingTier.Unrated));

            Assert.That(low.AverageRating, Is.EqualTo(1.75));
            Assert.That(low.TotalReviews, Is.EqualTo(4));
            Assert.That(low.Tier, Is.EqualTo(RatingTier.Low));

            Assert.That(medium.AverageRating, Is.EqualTo(3.5));
            Assert.That(medium.Tier, Is.EqualTo(RatingTier.Medium));

            Assert.That(high.AverageRating, Is.EqualTo(4.5));
            Assert.That(high.Breakdown.FiveStars, Is.EqualTo(1));
            Assert.That(high.Breakdown.FourStars, Is.EqualTo(1));
            Assert.That(high.Tier, Is.EqualTo(RatingTier.High));
        });
    }

    [TestCase(0)]
    [TestCase(-1)]
    public void Rehydrate_VersionLessThanOne_ThrowsDomainValidationException(int invalidVersion)
    {
        Assert.Throws<DomainValidationException>(() =>
            RoomReview.Rehydrate("rev-1", "room-1", "student-1", 4, "Ok", FixedNow, FixedNow, invalidVersion));
    }

    [Test]
    public void Rehydrate_UnspecifiedOrLocalTimestamps_NormalizesToUtc()
    {
        var unspecifiedCreated = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Unspecified);
        var localUpdated = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Local);

        var review = RoomReview.Rehydrate(
            "rev-1",
            "room-1",
            "student-1",
            5,
            "Good",
            unspecifiedCreated,
            localUpdated,
            version: 2);

        Assert.Multiple(() =>
        {
            Assert.That(review.CreatedAtUtc.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(review.CreatedAtUtc, Is.EqualTo(unspecifiedCreated));
            Assert.That(review.UpdatedAtUtc.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(review.UpdatedAtUtc, Is.EqualTo(localUpdated.ToUniversalTime()));
            Assert.That(review.Version, Is.EqualTo(2));
            Assert.That(review.ConcurrencyToken, Is.EqualTo("2"));
        });
    }

    [TestCase(0)]
    [TestCase(6)]
    public void Update_InvalidRating_ThrowsDomainValidationException(int invalidRating)
    {
        var review = RoomReview.Create("rev-1", "room-1", "student-1", 4, "Ok", FixedNow);

        Assert.Throws<DomainValidationException>(() =>
            review.Update(invalidRating, "Still ok", FixedNow.AddMinutes(5)));
    }

    [Test]
    public void Update_CommentExceeds500Chars_ThrowsDomainValidationException()
    {
        var review = RoomReview.Create("rev-1", "room-1", "student-1", 4, "Ok", FixedNow);
        var tooLong = new string('b', RoomReview.MaxCommentLength + 1);

        Assert.Throws<DomainValidationException>(() =>
            review.Update(4, tooLong, FixedNow.AddMinutes(5)));
    }

    [Test]
    public void Update_BlankComment_ClearsCommentToNull()
    {
        var review = RoomReview.Create("rev-1", "room-1", "student-1", 4, "Initial comment", FixedNow);

        review.Update(5, "   ", FixedNow.AddMinutes(5));

        Assert.Multiple(() =>
        {
            Assert.That(review.Rating, Is.EqualTo(5));
            Assert.That(review.Comment, Is.Null);
        });
    }

    [Test]
    public void Update_TimestampBeforeCreatedAt_ClampsUpdatedAtToCreatedAt()
    {
        var review = RoomReview.Create("rev-1", "room-1", "student-1", 4, "Initial", FixedNow);

        review.Update(5, "Edited", FixedNow.AddMinutes(-15));

        Assert.That(review.UpdatedAtUtc, Is.EqualTo(FixedNow));
    }

    [TestCase(-1, 0, 0, 0, 0)]
    [TestCase(0, -1, 0, 0, 0)]
    [TestCase(0, 0, -1, 0, 0)]
    [TestCase(0, 0, 0, -1, 0)]
    [TestCase(0, 0, 0, 0, -1)]
    public void StarBreakdown_NegativeCount_ThrowsDomainValidationException(
        int five, int four, int three, int two, int one)
    {
        Assert.Throws<DomainValidationException>(() =>
            new StarBreakdown(five, four, three, two, one));
    }

    [TestCase(4.5, 0, RatingTier.Unrated)]
    [TestCase(4.5, -1, RatingTier.Unrated)]
    [TestCase(null, 2, RatingTier.Unrated)]
    [TestCase(2.499, 3, RatingTier.Low)]
    [TestCase(2.5, 2, RatingTier.Medium)]
    [TestCase(3.999, 5, RatingTier.Medium)]
    [TestCase(4.0, 1, RatingTier.High)]
    public void RoomRatingSummary_ClassifyTier_HandlesZeroCountNullAndExactBoundaries(
        double? average,
        int totalReviews,
        RatingTier expectedTier)
    {
        Assert.That(RoomRatingSummary.ClassifyTier(average, totalReviews), Is.EqualTo(expectedTier));
    }

    [TestCase(0, 1, 2, 0, 0, 3.33, RatingTier.Medium)]
    [TestCase(2, 0, 0, 1, 0, 4.0, RatingTier.High)]
    [TestCase(0, 0, 1, 1, 0, 2.5, RatingTier.Medium)]
    [TestCase(0, 0, 1, 2, 0, 2.33, RatingTier.Low)]
    public void RoomRatingSummary_FromCounts_RoundsAverageAndAssignsTier(
        int five, int four, int three, int two, int one,
        double expectedAverage,
        RatingTier expectedTier)
    {
        var summary = RoomRatingSummary.FromCounts(five, four, three, two, one);

        Assert.Multiple(() =>
        {
            Assert.That(summary.AverageRating, Is.EqualTo(expectedAverage));
            Assert.That(summary.Tier, Is.EqualTo(expectedTier));
            Assert.That(summary.TotalReviews, Is.EqualTo(five + four + three + two + one));
        });
    }
}
