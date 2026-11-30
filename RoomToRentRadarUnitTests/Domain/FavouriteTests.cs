using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadarUnitTests.Domain;

[TestFixture]
public class FavouriteTests
{
    [Test]
    public void MaxFavouritesPerUser_MatchesBusinessRule_Is200()
    {
        Assert.That(Favourite.MaxFavouritesPerUser, Is.EqualTo(200));
    }

    [Test]
    public void Constructor_ValidArguments_TrimsIdentifiersAndNormalizesUtc()
    {
        var unspecified = new DateTime(2026, 11, 30, 1, 30, 0, DateTimeKind.Unspecified);

        var favourite = new Favourite("  user-1  ", "  room-1  ", unspecified);

        Assert.Multiple(() =>
        {
            Assert.That(favourite.UserId, Is.EqualTo("user-1"));
            Assert.That(favourite.RoomId, Is.EqualTo("room-1"));
            Assert.That(favourite.CreatedAtUtc.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(favourite.CreatedAtUtc, Is.EqualTo(new DateTime(2026, 11, 30, 1, 30, 0, DateTimeKind.Utc)));
        });
    }

    [Test]
    public void Constructor_LocalDateTime_ConvertsToUtc()
    {
        var local = new DateTime(2026, 11, 30, 8, 30, 0, DateTimeKind.Local);

        var favourite = new Favourite("user-1", "room-1", local);

        Assert.Multiple(() =>
        {
            Assert.That(favourite.CreatedAtUtc.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(favourite.CreatedAtUtc, Is.EqualTo(local.ToUniversalTime()));
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void Constructor_MissingUserId_ThrowsDomainValidationException(string? invalidUserId)
    {
        Assert.Throws<DomainValidationException>(
            () => new Favourite(invalidUserId!, "room-1", DateTime.UtcNow));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void Constructor_MissingRoomId_ThrowsDomainValidationException(string? invalidRoomId)
    {
        Assert.Throws<DomainValidationException>(
            () => new Favourite("user-1", invalidRoomId!, DateTime.UtcNow));
    }
}
