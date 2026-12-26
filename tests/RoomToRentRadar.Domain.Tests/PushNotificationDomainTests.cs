using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Tests;

[TestFixture]
public class PushNotificationDomainTests
{
    private static readonly DateTimeOffset FixedNowUtc = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public void PushDeviceRegistration_Create_ShouldProduceDeterministicIdAndTrimValues()
    {
        var userId = Guid.NewGuid();
        var device1 = PushDeviceRegistration.Create(userId, "  fcm-token-abc  ", PushPlatform.Android, "  Pixel 8  ", FixedNowUtc);
        var device2 = PushDeviceRegistration.Create(userId, "fcm-token-abc", PushPlatform.Android, "Pixel 8", FixedNowUtc);

        Assert.Multiple(() =>
        {
            Assert.That(device1.Id, Is.EqualTo(device2.Id));
            Assert.That(device1.Token, Is.EqualTo("fcm-token-abc"));
            Assert.That(device1.DeviceName, Is.EqualTo("Pixel 8"));
            Assert.That(device1.IsActive, Is.True);
        });
    }

    [Test]
    public void PushDeviceRegistration_Create_WhenTokenEmptyOrTooLong_ShouldThrow()
    {
        var userId = Guid.NewGuid();
        Assert.Throws<InvalidPushDeviceException>(() =>
            PushDeviceRegistration.Create(userId, "   ", PushPlatform.Android, nowUtc: FixedNowUtc));

        Assert.Throws<InvalidPushDeviceException>(() =>
            PushDeviceRegistration.Create(userId, new string('a', PushDeviceRegistration.MaxTokenLength + 1), PushPlatform.Android, nowUtc: FixedNowUtc));
    }

    [Test]
    public void PushDeviceRegistration_DeactivateAndRefresh_ShouldToggleActiveState()
    {
        var device = PushDeviceRegistration.Create(Guid.NewGuid(), "token-1", PushPlatform.Android, "Phone", FixedNowUtc);

        device.Deactivate(FixedNowUtc.AddMinutes(5));
        Assert.That(device.IsActive, Is.False);

        device.Refresh(PushPlatform.iOS, "iPhone 15", FixedNowUtc.AddMinutes(10));
        Assert.Multiple(() =>
        {
            Assert.That(device.IsActive, Is.True);
            Assert.That(device.Platform, Is.EqualTo(PushPlatform.iOS));
            Assert.That(device.DeviceName, Is.EqualTo("iPhone 15"));
        });
    }

    [Test]
    public void UserNotificationSettings_CreateDefaultAndToggle_ShouldUpdateState()
    {
        var userId = Guid.NewGuid();
        var settings = UserNotificationSettings.CreateDefault(userId, FixedNowUtc);
        Assert.That(settings.PushEnabled, Is.True);

        settings.SetPushEnabled(false, FixedNowUtc.AddMinutes(2));
        Assert.Multiple(() =>
        {
            Assert.That(settings.PushEnabled, Is.False);
            Assert.That(settings.UpdatedAtUtc, Is.EqualTo(FixedNowUtc.AddMinutes(2)));
        });
    }

    [Test]
    public void UserNotificationSettings_WhenUserIdEmpty_ShouldThrow()
    {
        Assert.Throws<InvalidNotificationSettingsException>(() =>
            UserNotificationSettings.CreateDefault(Guid.Empty, FixedNowUtc));
    }
}
