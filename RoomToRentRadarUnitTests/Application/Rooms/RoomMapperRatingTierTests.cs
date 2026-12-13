using NSubstitute;
using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Application.Rooms;

/// <summary>T16.3: RoomMapper.ToCardDto maps rating summary and tier boundaries (US16 AC3).</summary>
[TestFixture]
public class RoomMapperRatingTierTests
{
    private static readonly Campus Ictu = new(
        "ICTU", "ICT University", "ICTU", 21.5851, 105.8066, isDefault: true, sortOrder: 1);

    [TestCase(null, 0, RatingTier.Unrated)]
    [TestCase(5.0, 0, RatingTier.Unrated)]
    [TestCase(1.0, 1, RatingTier.Low)]
    [TestCase(2.49, 4, RatingTier.Low)]
    [TestCase(2.50, 2, RatingTier.Medium)]
    [TestCase(3.99, 5, RatingTier.Medium)]
    [TestCase(4.00, 1, RatingTier.High)]
    [TestCase(4.85, 12, RatingTier.High)]
    public void ToCardDto_ClassifiesRatingTierAtBoundaries(
        double? averageRating,
        int reviewCount,
        RatingTier expectedTier)
    {
        var storage = Substitute.For<IPhotoStoragePort>();
        var candidate = new RoomSearchCandidate(
            Id: "room-1",
            Title: "Room near ICTU",
            MonthlyRentVnd: 2_000_000,
            AreaM2: 20,
            RoomType: RoomType.BoardingRoom,
            Status: ListingStatus.Available,
            IsVerified: true,
            CoverThumbPath: null,
            Latitude: 21.586,
            Longitude: 105.807,
            PublishedAtUtc: new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc),
            Furnishing: Furnishing.Basic,
            AverageRating: averageRating,
            ReviewCount: reviewCount);

        var dto = RoomMapper.ToCardDto(candidate, Ictu, storage);

        Assert.Multiple(() =>
        {
            Assert.That(dto.AverageRating, Is.EqualTo(averageRating));
            Assert.That(dto.ReviewCount, Is.EqualTo(reviewCount));
            Assert.That(dto.RatingTier, Is.EqualTo(expectedTier));
        });
    }
}
