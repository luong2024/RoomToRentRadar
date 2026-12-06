using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Profile;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public class InMemoryProfileDetailsStoreTests
{
    private static readonly Guid UserId = Guid.Parse("0c7a1f42-3b5e-4a8d-9c61-7d2f90a1b2c3");

    [Test]
    public void GetAvatarPath_WithoutSavedValue_ReturnsEmpty()
    {
        var store = new InMemoryProfileDetailsStore();

        Assert.That(store.GetAvatarPath(UserId), Is.Empty);
    }

    [Test]
    public void SaveAvatarPath_RoundTripsPerUser()
    {
        var store = new InMemoryProfileDetailsStore();
        var otherUserId = Guid.NewGuid();

        store.SaveAvatarPath(UserId, "/data/avatar.jpg");

        Assert.Multiple(() =>
        {
            Assert.That(store.GetAvatarPath(UserId), Is.EqualTo("/data/avatar.jpg"));
            Assert.That(store.GetAvatarPath(otherUserId), Is.Empty);
        });
    }

    [Test]
    public void GetSettings_SeedsDefaultsAndSavesPerUser()
    {
        var store = new InMemoryProfileDetailsStore();
        var otherUserId = Guid.NewGuid();

        var defaults = store.GetSettings(UserId);
        store.SaveSettings(UserId, new UserSettings
        {
            NotificationsEnabled = false,
            NewListingsEnabled = false,
            ShowPhoneEnabled = true,
            AllowMessagesEnabled = false
        });

        var saved = store.GetSettings(UserId);
        var other = store.GetSettings(otherUserId);
        Assert.Multiple(() =>
        {
            Assert.That(defaults.NotificationsEnabled, Is.True);
            Assert.That(defaults.NewListingsEnabled, Is.True);
            Assert.That(defaults.ShowPhoneEnabled, Is.False);
            Assert.That(defaults.AllowMessagesEnabled, Is.True);
            Assert.That(saved.NotificationsEnabled, Is.False);
            Assert.That(saved.ShowPhoneEnabled, Is.True);
            Assert.That(other.NotificationsEnabled, Is.True);
            Assert.That(other.ShowPhoneEnabled, Is.False);
        });
    }
}
