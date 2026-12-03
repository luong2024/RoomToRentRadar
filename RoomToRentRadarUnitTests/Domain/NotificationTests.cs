using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadarUnitTests.Domain;

[TestFixture]
public class NotificationTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    [Test]
    public void Create_ValidInputs_InitializesUnreadNotification()
    {
        var entity = Notification.Create(
            "noti-1",
            "user-1",
            NotificationType.NewListingMatch,
            "New room",
            "Phòng mới 2.5M",
            NotificationTargetType.Room,
            "room-1",
            FixedNow);

        Assert.Multiple(() =>
        {
            Assert.That(entity.Id, Is.EqualTo("noti-1"));
            Assert.That(entity.UserId, Is.EqualTo("user-1"));
            Assert.That(entity.Type, Is.EqualTo(NotificationType.NewListingMatch));
            Assert.That(entity.TargetType, Is.EqualTo(NotificationTargetType.Room));
            Assert.That(entity.TargetId, Is.EqualTo("room-1"));
            Assert.That(entity.IsRead, Is.False);
            Assert.That(entity.CreatedAtUtc, Is.EqualTo(FixedNow));
        });

        entity.MarkAsRead();
        Assert.That(entity.IsRead, Is.True);
    }

    [Test]
    public void Create_InvalidInputs_ThrowsDomainValidationException()
    {
        Assert.Multiple(() =>
        {
            Assert.Throws<DomainValidationException>(() =>
                Notification.Create("", "user-1", NotificationType.NewListingMatch, "Title", "Body", null, null, FixedNow));
            Assert.Throws<DomainValidationException>(() =>
                Notification.Create("n1", "", NotificationType.NewListingMatch, "Title", "Body", null, null, FixedNow));
            Assert.Throws<DomainValidationException>(() =>
                Notification.Create("n1", "user-1", (NotificationType)99, "Title", "Body", null, null, FixedNow));
            Assert.Throws<DomainValidationException>(() =>
                Notification.Create("n1", "user-1", NotificationType.NewListingMatch, "", "Body", null, null, FixedNow));
            Assert.Throws<DomainValidationException>(() =>
                Notification.Create("n1", "user-1", NotificationType.NewListingMatch, "Title", "", null, null, FixedNow));
            Assert.Throws<DomainValidationException>(() =>
                Notification.Create("n1", "user-1", NotificationType.NewListingMatch, "Title", "Body", NotificationTargetType.Room, " ", FixedNow));
            Assert.Throws<DomainValidationException>(() =>
                Notification.Create("n1", "user-1", NotificationType.NewListingMatch, "Title", "Body", null, "room-1", FixedNow));
        });
    }
}
