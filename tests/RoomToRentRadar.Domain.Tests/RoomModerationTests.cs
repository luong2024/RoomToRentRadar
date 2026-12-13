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
    public void RoomListing_TryCreateFromRoom_And_SyncFromRoom_MirrorRoomModerationStateAndPreserveRoomTypeAndAmenities()
    {
        var room = new Room
        {
            Id = "listing-1",
            CampusId = "campus-ictu",
            Title = "Phòng gần cổng chính",
            Description = "Mô tả",
            Price = 1_800_000m,
            Area = 20,
            Address = "Z115",
            Latitude = 21.5852,
            Longitude = 105.8074,
            RoomType = "MiniApartment",
            Amenities = ["Wifi", "AirConditioner", "Balcony"],
            Status = DetailRoomStatus.Pending,
            IsVerified = false,
            ModerationStatus = ModerationStatus.Pending
        };

        var pendingProjection = RoomListing.TryCreateFromRoom(room);
        Assert.That(pendingProjection, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(pendingProjection!.VerificationStatus, Is.EqualTo(VerificationStatus.Pending));
            Assert.That(pendingProjection.Status, Is.EqualTo(ListingRoomStatus.Hidden));
            Assert.That(pendingProjection.IsDisplayable, Is.False);
            Assert.That(pendingProjection.RoomType, Is.EqualTo("MiniApartment"));
            Assert.That(pendingProjection.Amenities, Is.EqualTo(new[] { "Wifi", "AirConditioner", "Balcony" }));
        });

        room.Approve(ModeratorId, FixedNow);
        pendingProjection.SyncFromRoom(room);

        Assert.Multiple(() =>
        {
            Assert.That(pendingProjection.VerificationStatus, Is.EqualTo(VerificationStatus.Verified));
            Assert.That(pendingProjection.Status, Is.EqualTo(ListingRoomStatus.Available));
            Assert.That(pendingProjection.IsDisplayable, Is.True);
            Assert.That(pendingProjection.ModeratedBy, Is.EqualTo(ModeratorId));
            Assert.That(pendingProjection.ModeratedAt, Is.EqualTo(FixedNow));
            Assert.That(pendingProjection.RoomType, Is.EqualTo("MiniApartment"));
            Assert.That(pendingProjection.Amenities, Is.EqualTo(new[] { "Wifi", "AirConditioner", "Balcony" }));
        });

        var rejectedRoom = new Room
        {
            Id = "listing-2",
            CampusId = "campus-ictu",
            Title = "Phòng trọ khu B",
            Description = "Mô tả",
            Price = 1_500_000m,
            Area = 18,
            Address = "Tân Thịnh",
            Latitude = 21.5840,
            Longitude = 105.8060,
            RoomType = "BoardingRoom",
            Amenities = ["Wifi"],
            Status = DetailRoomStatus.Pending,
            IsVerified = false
        };
        rejectedRoom.Reject(ModeratorId, "Địa chỉ không tồn tại trên thực tế", FixedNow);

        var rejectedProjection = RoomListing.TryCreateFromRoom(rejectedRoom);
        Assert.That(rejectedProjection, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(rejectedProjection!.VerificationStatus, Is.EqualTo(VerificationStatus.Rejected));
            Assert.That(rejectedProjection.Status, Is.EqualTo(ListingRoomStatus.Hidden));
            Assert.That(rejectedProjection.IsDisplayable, Is.False);
            Assert.That(rejectedProjection.RejectionReason, Is.EqualTo("Địa chỉ không tồn tại trên thực tế"));
        });
    }

    [Test]
    public void Room_MarkAsUnpublished_ExcludesFromPendingModerationAndPreventsApproveOrReject()
    {
        var room = new Room
        {
            Id = "room-unpub",
            CampusId = "campus-ictu",
            Status = DetailRoomStatus.Available,
            IsVerified = true,
            ModerationStatus = ModerationStatus.Approved
        };

        room.MarkAsUnpublished(FixedNow);

        Assert.Multiple(() =>
        {
            Assert.That(room.ModerationStatus, Is.EqualTo(ModerationStatus.Unpublished));
            Assert.That(room.Status, Is.EqualTo(DetailRoomStatus.Pending));
            Assert.That(room.IsVerified, Is.False);
            Assert.That(room.IsDisplayable, Is.False);
            Assert.That(room.IsPendingModeration, Is.False);
            Assert.Throws<InvalidRoomModerationTransitionException>(() => room.Approve(ModeratorId, FixedNow.AddMinutes(1)));
            Assert.Throws<InvalidRoomModerationTransitionException>(() => room.Reject(ModeratorId, "Lý do không hợp lệ", FixedNow.AddMinutes(1)));
        });
    }

    [Test]
    public void RoomListing_GetPublishEligibilityErrors_ReportsMissingCoordinatesCampusPriceAreaTitleAndAddress()
    {
        var incomplete = new Room
        {
            Id = "room-incomplete",
            CampusId = "",
            Title = " ",
            Address = "",
            Price = 0,
            Area = 0,
            Latitude = null,
            Longitude = null
        };

        var errors = RoomListing.GetPublishEligibilityErrors(incomplete);

        Assert.Multiple(() =>
        {
            Assert.That(errors.ContainsKey("campusId"), Is.True);
            Assert.That(errors.ContainsKey("title"), Is.True);
            Assert.That(errors.ContainsKey("address"), Is.True);
            Assert.That(errors.ContainsKey("price"), Is.True);
            Assert.That(errors.ContainsKey("area"), Is.True);
            Assert.That(errors.ContainsKey("coordinates"), Is.True);
            Assert.That(RoomListing.TryCreateFromRoom(incomplete), Is.Null);
        });
    }

    [Test]
    public void Room_RemoveByAdmin_SetsRemovedAuditFieldsDisablesDisplayAndExcludesFromPendingQueue()
    {
        var room = new Room
        {
            Id = "room-live-1",
            CampusId = "campus-ictu",
            Title = "Phòng trọ đang hiển thị",
            Status = DetailRoomStatus.Available,
            IsVerified = true,
            IsPublished = true,
            ModerationStatus = ModerationStatus.Approved
        };

        room.RemoveByAdmin(ModeratorId, "   Tin đăng giả mạo địa chỉ và hình ảnh   ", FixedNow);

        Assert.Multiple(() =>
        {
            Assert.That(room.ModerationStatus, Is.EqualTo(ModerationStatus.Removed));
            Assert.That(room.IsRemoved, Is.True);
            Assert.That(room.IsVerified, Is.False);
            Assert.That(room.IsPublished, Is.False);
            Assert.That(room.RequiresAdminApproval, Is.True);
            Assert.That(room.Status, Is.EqualTo(DetailRoomStatus.Pending));
            Assert.That(room.IsDisplayable, Is.False);
            Assert.That(room.IsEligibleForFavourites, Is.False);
            Assert.That(room.IsPendingModeration, Is.False);
            Assert.That(room.RemovalReason, Is.EqualTo("Tin đăng giả mạo địa chỉ và hình ảnh"));
            Assert.That(room.RemovedByAdminId, Is.EqualTo(ModeratorId));
            Assert.That(room.RemovedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(room.ModeratedBy, Is.EqualTo(ModeratorId));
            Assert.That(room.ModeratedAt, Is.EqualTo(FixedNow));
            Assert.That(room.LastUpdatedDate, Is.EqualTo(FixedNow.UtcDateTime));
        });
    }

    [TestCase(5, true)]
    [TestCase(500, true)]
    [TestCase(4, false)]
    [TestCase(501, false)]
    public void Room_RemoveByAdmin_ReasonBoundaryLengths_EnforcesMin5AndMax500Characters(int length, bool shouldSucceed)
    {
        var room = new Room
        {
            Id = "room-remove-boundary",
            Status = DetailRoomStatus.Available,
            IsVerified = true,
            ModerationStatus = ModerationStatus.Approved
        };
        var reason = new string('x', length);

        if (shouldSucceed)
        {
            room.RemoveByAdmin(ModeratorId, reason, FixedNow);
            Assert.That(room.ModerationStatus, Is.EqualTo(ModerationStatus.Removed));
            Assert.That(room.RemovalReason, Has.Length.EqualTo(length));
        }
        else
        {
            Assert.Throws<RoomModerationDomainException>(() => room.RemoveByAdmin(ModeratorId, reason, FixedNow));
            Assert.That(room.ModerationStatus, Is.EqualTo(ModerationStatus.Approved));
        }
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("     ")]
    public void Room_RemoveByAdmin_NullEmptyOrWhitespaceReasonOrEmptyAdminId_ThrowsRoomModerationDomainException(string? invalidReason)
    {
        var room = new Room { Id = "room-1", Status = DetailRoomStatus.Available, IsVerified = true };

        Assert.Multiple(() =>
        {
            Assert.Throws<RoomModerationDomainException>(() => room.RemoveByAdmin(ModeratorId, invalidReason, FixedNow));
            Assert.Throws<RoomModerationDomainException>(() => room.RemoveByAdmin(Guid.Empty, "Vi phạm nghiêm trọng", FixedNow));
        });
    }

    [Test]
    public void Room_RemoveByAdmin_WhenAlreadyRemoved_ThrowsInvalidRoomModerationTransitionException()
    {
        var room = new Room
        {
            Id = "room-already-removed",
            Status = DetailRoomStatus.Available,
            IsVerified = true,
            ModerationStatus = ModerationStatus.Approved
        };
        room.RemoveByAdmin(ModeratorId, "Vi phạm chính sách", FixedNow);

        Assert.Throws<InvalidRoomModerationTransitionException>(() =>
            room.RemoveByAdmin(ModeratorId, "Gỡ trùng lần hai", FixedNow.AddMinutes(1)));
    }

    [Test]
    public void Room_Removed_BlocksApproveRejectPublishUnpublishResubmitAndLandlordEdit()
    {
        var room = new Room
        {
            Id = "room-removed-guards",
            CampusId = "campus-ictu",
            Status = DetailRoomStatus.Available,
            IsVerified = true,
            IsPublished = true,
            ModerationStatus = ModerationStatus.Approved
        };
        room.RemoveByAdmin(ModeratorId, "Tin đăng lừa đảo", FixedNow);

        Assert.Multiple(() =>
        {
            Assert.Throws<InvalidRoomModerationTransitionException>(() => room.EnsureEditableByLandlord());
            Assert.Throws<InvalidRoomModerationTransitionException>(() => room.Approve(ModeratorId, FixedNow.AddMinutes(1)));
            Assert.Throws<InvalidRoomModerationTransitionException>(() => room.Reject(ModeratorId, "Từ chối lại", FixedNow.AddMinutes(1)));
            Assert.Throws<InvalidRoomModerationTransitionException>(() => room.PublishDirectly(FixedNow.AddMinutes(1)));
            Assert.Throws<InvalidRoomModerationTransitionException>(() => room.MarkAsUnpublished(FixedNow.AddMinutes(1)));
            Assert.Throws<InvalidRoomModerationTransitionException>(() => room.ResetModerationForResubmission(FixedNow.AddMinutes(1)));
        });
    }

    [Test]
    public void RoomListing_TryCreateFromRoom_And_SyncFromRoom_WhenRoomRemoved_MarksProjectionHiddenAndNotDisplayable()
    {
        var room = new Room
        {
            Id = "listing-removed-1",
            CampusId = "campus-ictu",
            Title = "Phòng trọ bị gỡ",
            Description = "Mô tả",
            Price = 1_500_000m,
            Area = 18,
            Address = "Đường Z115",
            Latitude = 21.585,
            Longitude = 105.807,
            Status = DetailRoomStatus.Available,
            IsVerified = true,
            IsPublished = true,
            ModerationStatus = ModerationStatus.Approved
        };

        var projection = RoomListing.TryCreateFromRoom(room)!;
        Assert.That(projection.IsDisplayable, Is.True);

        room.RemoveByAdmin(ModeratorId, "Lừa đảo tiền cọc", FixedNow);
        projection.SyncFromRoom(room);

        var createdFromRemoved = RoomListing.TryCreateFromRoom(room)!;

        Assert.Multiple(() =>
        {
            Assert.That(projection.IsDisplayable, Is.False);
            Assert.That(projection.Status, Is.EqualTo(ListingRoomStatus.Hidden));
            Assert.That(projection.VerificationStatus, Is.EqualTo(VerificationStatus.Rejected));
            Assert.That(projection.IsPublished, Is.False);

            Assert.That(createdFromRemoved.IsDisplayable, Is.False);
            Assert.That(createdFromRemoved.Status, Is.EqualTo(ListingRoomStatus.Hidden));
            Assert.That(createdFromRemoved.VerificationStatus, Is.EqualTo(VerificationStatus.Rejected));
        });
    }
}
