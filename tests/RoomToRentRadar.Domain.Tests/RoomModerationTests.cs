using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;
using DetailRoomStatus = RoomToRentRadar.Domain.Entities.RoomStatus;
using ListingRoomStatus = RoomToRentRadar.Domain.Enums.RoomStatus;

namespace RoomToRentRadar.Domain.Tests;

[TestFixture]
public class RoomModerationTests
{
    private static readonly Guid ModeratorId = Guid.Parse("a1b2c3d4-e5f6-4a7b-8c9d-0e1f2a3b4c5d");
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

    [Test]
    public void Room_Approve_FromPending_SetsApprovedAvailableVerifiedAndAuditFieldsAndClearsStaleReason()
    {
        var room = new Room
        {
            Id = "room-pending-1",
            CampusId = "campus-ictu",
            Title = "Phòng trọ mới đăng",
            Status = DetailRoomStatus.Pending,
            IsVerified = false,
            ModerationStatus = ModerationStatus.Pending,
            RejectionReason = "Stale reason"
        };

        room.Approve(ModeratorId, FixedNow);

        Assert.Multiple(() =>
        {
            Assert.That(room.ModerationStatus, Is.EqualTo(ModerationStatus.Approved));
            Assert.That(room.Status, Is.EqualTo(DetailRoomStatus.Available));
            Assert.That(room.IsVerified, Is.True);
            Assert.That(room.IsDisplayable, Is.True);
            Assert.That(room.IsPendingModeration, Is.False);
            Assert.That(room.RejectionReason, Is.Null);
            Assert.That(room.ModeratedBy, Is.EqualTo(ModeratorId));
            Assert.That(room.ModeratedAt, Is.EqualTo(FixedNow));
            Assert.That(room.LastUpdatedDate, Is.EqualTo(FixedNow.UtcDateTime));
        });
    }

    [Test]
    public void Room_Approve_FromLegacyUnverifiedAvailable_TransitionsToApproved()
    {
        var legacyRoom = new Room
        {
            Id = "room-legacy-unverified",
            Status = DetailRoomStatus.Available,
            IsVerified = false
        };

        Assert.That(legacyRoom.IsPendingModeration, Is.True);

        legacyRoom.Approve(ModeratorId, FixedNow);

        Assert.Multiple(() =>
        {
            Assert.That(legacyRoom.ModerationStatus, Is.EqualTo(ModerationStatus.Approved));
            Assert.That(legacyRoom.IsVerified, Is.True);
            Assert.That(legacyRoom.IsDisplayable, Is.True);
        });
    }

    [Test]
    public void Room_Approve_WhenEmptyModeratorId_ThrowsRoomModerationDomainException()
    {
        var room = new Room { Id = "room-1", Status = DetailRoomStatus.Pending, IsVerified = false };

        Assert.Throws<RoomModerationDomainException>(() => room.Approve(Guid.Empty, FixedNow));
    }

    [TestCase(DetailRoomStatus.Available, true, ModerationStatus.Approved)]
    [TestCase(DetailRoomStatus.Pending, false, ModerationStatus.Rejected)]
    [TestCase(DetailRoomStatus.Rented, false, ModerationStatus.Pending)]
    [TestCase(DetailRoomStatus.UnderMaintenance, false, ModerationStatus.Pending)]
    public void Room_Approve_WhenNotInModeratablePendingState_ThrowsInvalidRoomModerationTransitionException(
        DetailRoomStatus status,
        bool isVerified,
        ModerationStatus moderationStatus)
    {
        var room = new Room
        {
            Id = "room-invalid-approve",
            Status = status,
            IsVerified = isVerified,
            ModerationStatus = moderationStatus
        };

        Assert.Throws<InvalidRoomModerationTransitionException>(() => room.Approve(ModeratorId, FixedNow));
    }

    [Test]
    public void Room_Reject_FromPendingWithValidReason_TrimsReasonAndSetsRejectedAuditFields()
    {
        var room = new Room
        {
            Id = "room-pending-reject",
            CampusId = "campus-ictu",
            Status = DetailRoomStatus.Available,
            IsVerified = false
        };

        room.Reject(ModeratorId, "   Ảnh phòng không rõ nét và thiếu địa chỉ cụ thể   ", FixedNow);

        Assert.Multiple(() =>
        {
            Assert.That(room.ModerationStatus, Is.EqualTo(ModerationStatus.Rejected));
            Assert.That(room.Status, Is.EqualTo(DetailRoomStatus.Pending));
            Assert.That(room.IsVerified, Is.False);
            Assert.That(room.IsDisplayable, Is.False);
            Assert.That(room.IsPendingModeration, Is.False);
            Assert.That(room.RejectionReason, Is.EqualTo("Ảnh phòng không rõ nét và thiếu địa chỉ cụ thể"));
            Assert.That(room.ModeratedBy, Is.EqualTo(ModeratorId));
            Assert.That(room.ModeratedAt, Is.EqualTo(FixedNow));
            Assert.That(room.LastUpdatedDate, Is.EqualTo(FixedNow.UtcDateTime));
        });
    }

    [TestCase(5, true)]
    [TestCase(500, true)]
    [TestCase(4, false)]
    [TestCase(501, false)]
    public void Room_Reject_ReasonBoundaryLengths_EnforcesMin5AndMax500Characters(int length, bool shouldSucceed)
    {
        var room = new Room
        {
            Id = "room-boundary",
            Status = DetailRoomStatus.Pending,
            IsVerified = false
        };
        var reason = new string('a', length);

        if (shouldSucceed)
        {
            room.Reject(ModeratorId, reason, FixedNow);
            Assert.That(room.ModerationStatus, Is.EqualTo(ModerationStatus.Rejected));
            Assert.That(room.RejectionReason, Has.Length.EqualTo(length));
        }
        else
        {
            Assert.Throws<RoomModerationDomainException>(() => room.Reject(ModeratorId, reason, FixedNow));
            Assert.That(room.ModerationStatus, Is.EqualTo(ModerationStatus.Pending));
        }
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("     ")]
    public void Room_Reject_WhenReasonNullEmptyOrWhitespace_ThrowsRoomModerationDomainException(string? invalidReason)
    {
        var room = new Room { Id = "room-1", Status = DetailRoomStatus.Pending, IsVerified = false };

        Assert.Throws<RoomModerationDomainException>(() => room.Reject(ModeratorId, invalidReason, FixedNow));
    }

    [Test]
    public void Room_Reject_WhenEmptyModeratorId_ThrowsRoomModerationDomainException()
    {
        var room = new Room { Id = "room-1", Status = DetailRoomStatus.Pending, IsVerified = false };

        Assert.Throws<RoomModerationDomainException>(() => room.Reject(Guid.Empty, "Lý do hợp lệ", FixedNow));
    }

    [TestCase(DetailRoomStatus.Available, true, ModerationStatus.Approved)]
    [TestCase(DetailRoomStatus.Pending, false, ModerationStatus.Rejected)]
    [TestCase(DetailRoomStatus.Rented, false, ModerationStatus.Pending)]
    public void Room_Reject_WhenAlreadyApprovedOrRejectedOrRented_ThrowsInvalidRoomModerationTransitionException(
        DetailRoomStatus status,
        bool isVerified,
        ModerationStatus moderationStatus)
    {
        var room = new Room
        {
            Id = "room-invalid-reject",
            Status = status,
            IsVerified = isVerified,
            ModerationStatus = moderationStatus
        };

        Assert.Throws<InvalidRoomModerationTransitionException>(() =>
            room.Reject(ModeratorId, "Thông tin phòng không chính xác", FixedNow));
    }

    [Test]
    public void Room_ResetModerationForResubmission_ClearsRejectionAndRestoresPendingState()
    {
        var room = new Room
        {
            Id = "room-resubmit",
            Status = DetailRoomStatus.Pending,
            IsVerified = false
        };
        room.Reject(ModeratorId, "Thiếu ảnh nhà vệ sinh", FixedNow);

        var resubmittedAt = FixedNow.AddHours(2);
        room.ResetModerationForResubmission(resubmittedAt);

        Assert.Multiple(() =>
        {
            Assert.That(room.ModerationStatus, Is.EqualTo(ModerationStatus.Pending));
            Assert.That(room.Status, Is.EqualTo(DetailRoomStatus.Pending));
            Assert.That(room.IsVerified, Is.False);
            Assert.That(room.IsPendingModeration, Is.True);
            Assert.That(room.RejectionReason, Is.Null);
            Assert.That(room.ModeratedBy, Is.Null);
            Assert.That(room.ModeratedAt, Is.Null);
            Assert.That(room.LastUpdatedDate, Is.EqualTo(resubmittedAt.UtcDateTime));
        });
    }

    [Test]
    public void Room_ModerationStatus_DerivesFromLegacyFieldsWhenNotExplicitlySet()
    {
        var legacyVerified = new Room { Id = "r1", IsVerified = true, Status = DetailRoomStatus.Available };
        var legacyRejected = new Room { Id = "r2", IsVerified = false, RejectionReason = "Sai giá thuê" };
        var legacyPending = new Room { Id = "r3", IsVerified = false, Status = DetailRoomStatus.Pending };

        Assert.Multiple(() =>
        {
            Assert.That(legacyVerified.ModerationStatus, Is.EqualTo(ModerationStatus.Approved));
            Assert.That(legacyRejected.ModerationStatus, Is.EqualTo(ModerationStatus.Rejected));
            Assert.That(legacyPending.ModerationStatus, Is.EqualTo(ModerationStatus.Pending));
        });
    }

    [Test]
    public void RoomListing_ApproveAndReject_EnforceStateTransitionsAndReasonBounds()
    {
        var toApprove = new RoomListing(
            "listing-1",
            "Phòng gần cổng chính",
            "Mô tả",
            new Money(1_800_000m, "VND"),
            20,
            "Z115",
            new GeoLocation(21.5852, 105.8074),
            ListingRoomStatus.Reserved,
            VerificationStatus.Pending,
            "campus-ictu");

        toApprove.Approve(ModeratorId, FixedNow);

        Assert.Multiple(() =>
        {
            Assert.That(toApprove.VerificationStatus, Is.EqualTo(VerificationStatus.Verified));
            Assert.That(toApprove.Status, Is.EqualTo(ListingRoomStatus.Available));
            Assert.That(toApprove.IsDisplayable, Is.True);
            Assert.That(toApprove.ModeratedBy, Is.EqualTo(ModeratorId));
            Assert.That(toApprove.ModeratedAt, Is.EqualTo(FixedNow));
            Assert.Throws<InvalidRoomModerationTransitionException>(() => toApprove.Approve(ModeratorId, FixedNow));
        });

        var toReject = new RoomListing(
            "listing-2",
            "Phòng trọ khu B",
            "Mô tả",
            new Money(1_500_000m, "VND"),
            18,
            "Tân Thịnh",
            new GeoLocation(21.5840, 105.8060),
            ListingRoomStatus.Available,
            VerificationStatus.Unverified,
            "campus-ictu");

        Assert.Throws<RoomModerationDomainException>(() => toReject.Reject(ModeratorId, "ngắn", FixedNow));
        toReject.Reject(ModeratorId, "Địa chỉ không tồn tại trên thực tế", FixedNow);

        Assert.Multiple(() =>
        {
            Assert.That(toReject.VerificationStatus, Is.EqualTo(VerificationStatus.Rejected));
            Assert.That(toReject.Status, Is.EqualTo(ListingRoomStatus.Hidden));
            Assert.That(toReject.IsDisplayable, Is.False);
            Assert.That(toReject.RejectionReason, Is.EqualTo("Địa chỉ không tồn tại trên thực tế"));
            Assert.Throws<InvalidRoomModerationTransitionException>(() =>
                toReject.Reject(ModeratorId, "Từ chối lần hai không hợp lệ", FixedNow));
        });
    }
}
