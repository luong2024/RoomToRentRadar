using RoomToRentRadar.Application.UseCases;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.Tests;

public class RoomListingMapperTests
{
    [Test]
    public void Mapping_CanonicalAndLegacyKeepValuesAndDisplayDistance()
    {
        var room = new Room
        {
            Id = "room", CampusId = "campus", Title = "Title", Price = 2000000, Area = 25,
            RoomType = "shared", Address = "Address", ThumbnailUrl = "photo", Amenities = ["wifi"],
            IsVerified = true, Latitude = 0, Longitude = 1, CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        };
        var listing = new RoomListingMapper().ToListing(room, 0, 0);
        var legacy = RoomListingMapper.ToSummary(listing);
        Assert.Multiple(() =>
        {
            Assert.That(listing.Currency, Is.EqualTo("VND"));
            Assert.That(listing.CampusId, Is.EqualTo("campus"));
            Assert.That(legacy.Id, Is.EqualTo(room.Id));
            Assert.That(legacy.Title, Is.EqualTo(room.Title));
            Assert.That(legacy.Price, Is.EqualTo(room.Price));
            Assert.That(legacy.Area, Is.EqualTo(room.Area));
            Assert.That(legacy.RoomType, Is.EqualTo(room.RoomType));
            Assert.That(legacy.IsVerified, Is.True);
            Assert.That(legacy.DistanceInKm, Is.EqualTo(111.19));
            Assert.That(legacy.Address, Is.EqualTo(room.Address));
            Assert.That(legacy.ThumbnailUrl, Is.EqualTo(room.ThumbnailUrl));
            Assert.That(legacy.Amenities, Is.EqualTo(room.Amenities));
            Assert.That(legacy.CreatedAt, Is.EqualTo(new DateTimeOffset(room.CreatedAt)));
        });
    }

    [Test]
    public void Mapping_MissingLegacyValuesRetainNullsAndUseCurrentTimestamp()
    {
        var before = DateTimeOffset.UtcNow;
        var listing = new RoomListingMapper().ToListing(new Room { CreatedAt = default, Amenities = null! }, null, null);
        var legacy = RoomListingMapper.ToSummary(listing);
        Assert.That(listing.CreatedAt, Is.InRange(before, DateTimeOffset.UtcNow));
        Assert.That(legacy.Amenities, Is.Null);
        Assert.That(legacy.DistanceInKm, Is.Null);
        Assert.That(legacy.ThumbnailUrl, Is.Null);
    }
}
