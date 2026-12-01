using RoomToRentRadar.Models.RoomListings;
using RoomToRentRadar.Services.RoomListings;

namespace RoomToRentRadarUnitTests.Features.RoomListings;

[TestFixture]
public sealed class FavouritesCacheTests
{
    [Test]
    public void ReplaceAndApply_KeepsCardsAndCountInSync()
    {
        var cache = new FavouritesCache();
        var favourite = CreateRoom();
        var exploreCard = CreateRoom();

        cache.Replace([favourite]);
        cache.ApplyCachedState(exploreCard);
        Assert.That(exploreCard.IsFavorite, Is.True);
        Assert.That(cache.Count, Is.EqualTo(1));

        cache.Apply(exploreCard, false);
        cache.ApplyCachedState(exploreCard);
        Assert.That(exploreCard.IsFavorite, Is.False);
        Assert.That(favourite.IsFavorite, Is.False);
        Assert.That(cache.Count, Is.Zero);
        Assert.That(cache.MutationVersion, Is.EqualTo(1));
    }

    [Test]
    public void Clear_WhenAccountChanges_DropsCachedRoomsAndBusyState()
    {
        var cache = new FavouritesCache();
        var room = CreateRoom();
        cache.Replace([room]);
        cache.SetBusy(room, true);

        cache.Clear();
        var newAccountCard = CreateRoom();
        cache.ApplyCachedState(newAccountCard);

        Assert.That(cache.Count, Is.Zero);
        Assert.That(cache.IsMutationInFlight("room-1"), Is.False);
        Assert.That(newAccountCard.IsFavorite, Is.False);
        Assert.That(newAccountCard.IsFavoriteBusy, Is.False);
    }

    private static RoomListItemModel CreateRoom() => new()
    {
        Id = "room-1",
        Title = "Room 1",
        Address = "Campus road"
    };
}
