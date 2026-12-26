using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Tests;

public class ViewingAppointmentTests
{
    private static readonly DateTimeOffset BaseUtcNow = new(2026, 12, 10, 8, 0, 0, TimeSpan.Zero);

    [Test]
    public void Create_WithFutureTime_SetsPendingStatusAndSixtyMinuteSlot()
    {
        var tenantId = Guid.NewGuid();
        var landlordId = Guid.NewGuid();
        var scheduledStart = BaseUtcNow.AddHours(2);

        var appointment = ViewingAppointment.Create(
            roomId: "room-101",
            roomTitle: "Cozy Studio Near ICTU",
            tenantId: tenantId,
            landlordId: landlordId,
            scheduledStartUtc: scheduledStart,
            note: "  I will arrive 5 mins early.  ",
            utcNow: BaseUtcNow);

        Assert.Multiple(() =>
        {
            Assert.That(appointment.Id, Is.Not.Empty);
            Assert.That(appointment.RoomId, Is.EqualTo("room-101"));
            Assert.That(appointment.RoomTitle, Is.EqualTo("Cozy Studio Near ICTU"));
            Assert.That(appointment.TenantId, Is.EqualTo(tenantId));
            Assert.That(appointment.LandlordId, Is.EqualTo(landlordId));
            Assert.That(appointment.Status, Is.EqualTo(ViewingAppointmentStatus.Pending));
            Assert.That(appointment.ScheduledStartUtc, Is.EqualTo(scheduledStart));
            Assert.That(appointment.ScheduledEndUtc, Is.EqualTo(scheduledStart.AddMinutes(ViewingAppointment.SlotDurationMinutes)));
            Assert.That(appointment.Note, Is.EqualTo("I will arrive 5 mins early."));
        });
    }

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(-60)]
    public void Create_WithPastOrCurrentTime_ThrowsViewingPastTimeException(int secondsOffset)
    {
        Assert.Throws<ViewingPastTimeException>(() =>
            ViewingAppointment.Create(
                roomId: "room-101",
                roomTitle: "Studio",
                tenantId: Guid.NewGuid(),
                landlordId: Guid.NewGuid(),
                scheduledStartUtc: BaseUtcNow.AddSeconds(secondsOffset),
                note: null,
                utcNow: BaseUtcNow));
    }

    [Test]
    public void Create_WhenTenantEqualsLandlord_ThrowsViewingValidationException()
    {
        var sameUserId = Guid.NewGuid();

        Assert.Throws<ViewingValidationException>(() =>
            ViewingAppointment.Create(
                roomId: "room-101",
                roomTitle: "Studio",
                tenantId: sameUserId,
                landlordId: sameUserId,
                scheduledStartUtc: BaseUtcNow.AddHours(2),
                note: null,
                utcNow: BaseUtcNow));
    }

    [Test]
    public void Confirm_ByOwningLandlord_TransitionsPendingToConfirmed()
    {
        var landlordId = Guid.NewGuid();
        var appointment = ViewingAppointment.Create(
            "room-101",
            "Studio",
            Guid.NewGuid(),
            landlordId,
            BaseUtcNow.AddHours(3),
            null,
            BaseUtcNow);

        appointment.Confirm(landlordId, BaseUtcNow.AddMinutes(10));

        Assert.That(appointment.Status, Is.EqualTo(ViewingAppointmentStatus.Confirmed));
    }

    [Test]
    public void Confirm_ByDifferentLandlord_ThrowsViewingAccessForbiddenException()
    {
        var appointment = ViewingAppointment.Create(
            "room-101",
            "Studio",
            Guid.NewGuid(),
            Guid.NewGuid(),
            BaseUtcNow.AddHours(3),
            null,
            BaseUtcNow);

        Assert.Throws<ViewingAccessForbiddenException>(() =>
            appointment.Confirm(Guid.NewGuid(), BaseUtcNow.AddMinutes(10)));
    }

    [Test]
    public void Decline_ByOwningLandlord_TransitionsPendingToDeclinedWithReason()
    {
        var landlordId = Guid.NewGuid();
        var appointment = ViewingAppointment.Create(
            "room-101",
            "Studio",
            Guid.NewGuid(),
            landlordId,
            BaseUtcNow.AddHours(3),
            null,
            BaseUtcNow);

        appointment.Decline(landlordId, "Room is being cleaned at that time.", BaseUtcNow.AddMinutes(10));

        Assert.Multiple(() =>
        {
            Assert.That(appointment.Status, Is.EqualTo(ViewingAppointmentStatus.Declined));
            Assert.That(appointment.DeclineReason, Is.EqualTo("Room is being cleaned at that time."));
        });
    }

    [TestCase(ViewingAppointmentStatus.Pending)]
    [TestCase(ViewingAppointmentStatus.Confirmed)]
    public void Cancel_ByTenantBeforeScheduledTime_TransitionsToCancelled(ViewingAppointmentStatus initialStatus)
    {
        var tenantId = Guid.NewGuid();
        var landlordId = Guid.NewGuid();
        var scheduledStart = BaseUtcNow.AddHours(3);

        var appointment = ViewingAppointment.Create(
            "room-101",
            "Studio",
            tenantId,
            landlordId,
            scheduledStart,
            null,
            BaseUtcNow);

        if (initialStatus == ViewingAppointmentStatus.Confirmed)
        {
            appointment.Confirm(landlordId, BaseUtcNow.AddMinutes(5));
        }

        appointment.Cancel(tenantId, scheduledStart.AddMinutes(-1));

        Assert.That(appointment.Status, Is.EqualTo(ViewingAppointmentStatus.Cancelled));
    }

    [TestCase(0)]
    [TestCase(1)]
    public void Cancel_AtOrAfterScheduledTime_ThrowsViewingCancellationExpiredException(int minutesAfterStart)
    {
        var tenantId = Guid.NewGuid();
        var scheduledStart = BaseUtcNow.AddHours(3);
        var appointment = ViewingAppointment.Create(
            "room-101",
            "Studio",
            tenantId,
            Guid.NewGuid(),
            scheduledStart,
            null,
            BaseUtcNow);

        Assert.Throws<ViewingCancellationExpiredException>(() =>
            appointment.Cancel(tenantId, scheduledStart.AddMinutes(minutesAfterStart)));
    }

    [Test]
    public void Cancel_WhenAlreadyDeclined_ThrowsInvalidViewingStatusTransitionException()
    {
        var tenantId = Guid.NewGuid();
        var landlordId = Guid.NewGuid();
        var appointment = ViewingAppointment.Create(
            "room-101",
            "Studio",
            tenantId,
            landlordId,
            BaseUtcNow.AddHours(3),
            null,
            BaseUtcNow);
        appointment.Decline(landlordId, null, BaseUtcNow.AddMinutes(5));

        Assert.Throws<InvalidViewingStatusTransitionException>(() =>
            appointment.Cancel(tenantId, BaseUtcNow.AddMinutes(10)));
    }

    [Test]
    public void OverlapsConfirmedSlot_DetectsExactAndPartialOverlap_AndAllowsAdjacentSlots()
    {
        var landlordId = Guid.NewGuid();
        var slot14 = ViewingAppointment.Create("room-101", "Studio", Guid.NewGuid(), landlordId, BaseUtcNow.AddHours(6), null, BaseUtcNow);
        slot14.Confirm(landlordId, BaseUtcNow.AddMinutes(1));

        var exactSame = ViewingAppointment.Create("room-101", "Studio", Guid.NewGuid(), landlordId, BaseUtcNow.AddHours(6), null, BaseUtcNow);
        var partialOverlap = ViewingAppointment.Create("room-101", "Studio", Guid.NewGuid(), landlordId, BaseUtcNow.AddHours(6).AddMinutes(30), null, BaseUtcNow);
        var adjacentAfter = ViewingAppointment.Create("room-101", "Studio", Guid.NewGuid(), landlordId, BaseUtcNow.AddHours(7), null, BaseUtcNow);
        var differentRoom = ViewingAppointment.Create("room-999", "Other", Guid.NewGuid(), landlordId, BaseUtcNow.AddHours(6), null, BaseUtcNow);

        Assert.Multiple(() =>
        {
            Assert.That(exactSame.OverlapsConfirmedSlot(slot14), Is.True);
            Assert.That(partialOverlap.OverlapsConfirmedSlot(slot14), Is.True);
            Assert.That(adjacentAfter.OverlapsConfirmedSlot(slot14), Is.False);
            Assert.That(differentRoom.OverlapsConfirmedSlot(slot14), Is.False);
        });
    }

    [Test]
    public void Create_BeyondMaxLeadDays_ThrowsViewingValidationException()
    {
        Assert.Throws<ViewingValidationException>(() =>
            ViewingAppointment.Create(
                roomId: "room-101",
                roomTitle: "Studio",
                tenantId: Guid.NewGuid(),
                landlordId: Guid.NewGuid(),
                scheduledStartUtc: BaseUtcNow.AddDays(ViewingAppointment.MaxLeadDays + 1),
                note: null,
                utcNow: BaseUtcNow));
    }

    [Test]
    public void CancelByLandlord_WithValidReason_SetsCancelledMetadataAndRole()
    {
        var landlordId = Guid.NewGuid();
        var appointment = ViewingAppointment.Create(
            "room-101", "Studio", Guid.NewGuid(), landlordId, BaseUtcNow.AddHours(4), null, BaseUtcNow);
        appointment.Confirm(landlordId, BaseUtcNow.AddMinutes(5));

        var cancelTime = BaseUtcNow.AddMinutes(15);
        appointment.CancelByLandlord(landlordId, "  Emergency maintenance  ", cancelTime);

        Assert.Multiple(() =>
        {
            Assert.That(appointment.Status, Is.EqualTo(ViewingAppointmentStatus.Cancelled));
            Assert.That(appointment.CancelledByRole, Is.EqualTo(ViewingAppointment.RoleLandlord));
            Assert.That(appointment.CancellationReason, Is.EqualTo("Emergency maintenance"));
            Assert.That(appointment.CancelledAtUtc, Is.EqualTo(cancelTime));
            Assert.That(appointment.ConfirmedAtUtc, Is.EqualTo(BaseUtcNow.AddMinutes(5)));
        });
    }

    [Test]
    public void CancelByLandlord_WithTooShortReason_ThrowsViewingValidationException()
    {
        var landlordId = Guid.NewGuid();
        var appointment = ViewingAppointment.Create(
            "room-101", "Studio", Guid.NewGuid(), landlordId, BaseUtcNow.AddHours(4), null, BaseUtcNow);
        appointment.Confirm(landlordId, BaseUtcNow.AddMinutes(1));

        Assert.Throws<ViewingValidationException>(() =>
            appointment.CancelByLandlord(landlordId, "busy", BaseUtcNow.AddMinutes(5)));
    }

    [Test]
    public void CancelByLandlord_WhenPending_ThrowsInvalidViewingStatusTransitionException()
    {
        var landlordId = Guid.NewGuid();
        var appointment = ViewingAppointment.Create(
            "room-101", "Studio", Guid.NewGuid(), landlordId, BaseUtcNow.AddHours(4), null, BaseUtcNow);

        Assert.Throws<InvalidViewingStatusTransitionException>(() =>
            appointment.CancelByLandlord(landlordId, "Valid reason text", BaseUtcNow.AddMinutes(5)));
    }

    [Test]
    public void MatchesRequestPayload_ChecksStartUtcAndNormalizedNote()
    {
        var startUtc = BaseUtcNow.AddHours(4);
        var appointment = ViewingAppointment.Create(
            "room-101", "Studio", Guid.NewGuid(), Guid.NewGuid(), startUtc, "  Check light  ", BaseUtcNow);

        Assert.Multiple(() =>
        {
            Assert.That(appointment.MatchesRequestPayload(startUtc, "Check light"), Is.True);
            Assert.That(appointment.MatchesRequestPayload(startUtc.AddHours(1), "Check light"), Is.False);
            Assert.That(appointment.MatchesRequestPayload(startUtc, "Different note"), Is.False);
        });
    }
}
