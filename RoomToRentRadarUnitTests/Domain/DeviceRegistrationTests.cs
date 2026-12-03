using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadarUnitTests.Domain;

[TestFixture]
public class DeviceRegistrationTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    [Test]
    public void Create_ValidInputs_InitializesUtcTimestampsAndTrimmedFields()
    {
        var id = Guid.NewGuid();
        var reg = DeviceRegistration.Create(id, " user-1 ", " fcm-token-123 ", DevicePlatform.Android, FixedNow);

        Assert.Multiple(() =>
        {
            Assert.That(reg.InstallationId, Is.EqualTo(id));
            Assert.That(reg.UserId, Is.EqualTo("user-1"));
            Assert.That(reg.PushToken, Is.EqualTo("fcm-token-123"));
            Assert.That(reg.Platform, Is.EqualTo(DevicePlatform.Android));
            Assert.That(reg.CreatedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(reg.LastSeenAtUtc, Is.EqualTo(FixedNow));
        });
    }

    [Test]
    public void Create_InvalidInputs_ThrowsDomainValidationException()
    {
        Assert.Multiple(() =>
        {
            Assert.Throws<DomainValidationException>(() =>
                DeviceRegistration.Create(Guid.Empty, "user-1", "token", DevicePlatform.Android, FixedNow));
            Assert.Throws<DomainValidationException>(() =>
                DeviceRegistration.Create(Guid.NewGuid(), " ", "token", DevicePlatform.Android, FixedNow));
            Assert.Throws<DomainValidationException>(() =>
                DeviceRegistration.Create(Guid.NewGuid(), "user-1", " ", DevicePlatform.Android, FixedNow));
            Assert.Throws<DomainValidationException>(() =>
                DeviceRegistration.Create(Guid.NewGuid(), "user-1", new string('a', 4097), DevicePlatform.Android, FixedNow));
            Assert.Throws<DomainValidationException>(() =>
                DeviceRegistration.Create(Guid.NewGuid(), "user-1", "token", (DevicePlatform)99, FixedNow));
        });
    }

    [Test]
    public void Refresh_UpdatesOwnerTokenPlatformAndLastSeen()
    {
        var id = Guid.NewGuid();
        var reg = DeviceRegistration.Create(id, "user-1", "old-token", DevicePlatform.Android, FixedNow);
        var later = FixedNow.AddHours(3);

        reg.Refresh("user-2", "new-token", DevicePlatform.iOS, later);

        Assert.Multiple(() =>
        {
            Assert.That(reg.UserId, Is.EqualTo("user-2"));
            Assert.That(reg.PushToken, Is.EqualTo("new-token"));
            Assert.That(reg.Platform, Is.EqualTo(DevicePlatform.iOS));
            Assert.That(reg.CreatedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(reg.LastSeenAtUtc, Is.EqualTo(later));
        });
    }
}
