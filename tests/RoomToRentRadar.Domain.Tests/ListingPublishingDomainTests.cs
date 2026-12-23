using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;
using DetailRoomStatus = RoomToRentRadar.Domain.Entities.RoomStatus;
using ListingRoomStatus = RoomToRentRadar.Domain.Enums.RoomStatus;

namespace RoomToRentRadar.Domain.Tests;

[TestFixture]
public sealed class ListingPublishingDomainTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid ModeratorId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [TestCase(DetailRoomStatus.Available, true, false, ModerationStatus.Pending, true)]
    [TestCase(DetailRoomStatus.Available, true, true, ModerationStatus.Approved, true)]
    [TestCase(DetailRoomStatus.Available, false, true, ModerationStatus.Approved, true)]
    [TestCase(DetailRoomStatus.Available, false, false, ModerationStatus.Pending, false)]
    [TestCase(DetailRoomStatus.Available, true, true, ModerationStatus.Rejected, false)]
    [TestCase(DetailRoomStatus.Available, true, false, ModerationStatus.Rejected, false)]
    [TestCase(DetailRoomStatus.Available, false, true, ModerationStatus.Rejected, false)]
    [TestCase(DetailRoomStatus.Available, true, true, ModerationStatus.Unpublished, false)]
    [TestCase(DetailRoomStatus.Available, true, false, ModerationStatus.Unpublished, false)]
    [TestCase(DetailRoomStatus.Available, false, true, ModerationStatus.Unpublished, false)]
    [TestCase(DetailRoomStatus.Pending, true, false, ModerationStatus.Pending, false)]
    [TestCase(DetailRoomStatus.Rented, true, true, ModerationStatus.Approved, false)]
    [TestCase(DetailRoomStatus.UnderMaintenance, true, true, ModerationStatus.Approved, false)]
    public void Room_IsDisplayable_PrioritizesRejectedAndUnpublishedOverPublishedAndVerified(
        DetailRoomStatus status,
        bool isPublished,
        bool isVerified,
        ModerationStatus moderationStatus,
        bool expectedDisplayable)
    {
        var room = new Room
        {
            Id = "room-vis",
            Status = status,
            IsPublished = isPublished,
            IsVerified = isVerified,
            ModerationStatus = moderationStatus
        };

        Assert.That(room.IsDisplayable, Is.EqualTo(expectedDisplayable));
    }

    [TestCase(ListingRoomStatus.Available, VerificationStatus.Verified, false, true)]
    [TestCase(ListingRoomStatus.Available, VerificationStatus.Verified, true, true)]
    [TestCase(ListingRoomStatus.Available, VerificationStatus.Pending, true, true)]
    [TestCase(ListingRoomStatus.Available, VerificationStatus.Unverified, true, true)]
    [TestCase(ListingRoomStatus.Available, VerificationStatus.Unverified, false, false)]
    [TestCase(ListingRoomStatus.Available, VerificationStatus.Pending, false, false)]
    [TestCase(ListingRoomStatus.Available, VerificationStatus.Rejected, true, false)]
    [TestCase(ListingRoomStatus.Available, VerificationStatus.Rejected, false, false)]
    [TestCase(ListingRoomStatus.Hidden, VerificationStatus.Verified, true, false)]
    [TestCase(ListingRoomStatus.Occupied, VerificationStatus.Pending, true, false)]
    public void RoomListing_IsDisplayable_MatchesUnifiedVisibilitySemantics(
        ListingRoomStatus status,
        VerificationStatus verificationStatus,
        bool isPublished,
        bool expectedDisplayable)
    {
        var listing = new RoomListing(
            "room-1",
            "Title",
            "Desc",
            new Money(2_000_000m),
            20,
            "10 Z115 Street",
            new GeoLocation(21.5852, 105.8074),
            status,
            verificationStatus,
            "campus-ictu",
            isPublished: isPublished);

        Assert.That(listing.IsDisplayable, Is.EqualTo(expectedDisplayable));
    }

    [Test]
    public void Room_PublishDirectly_FromUnpublished_MakesDisplayableWithoutSettingIsVerified()
    {
        var room = new Room
        {
            Id = "room-direct-1",
            CampusId = "campus-ictu",
            Title = "Direct studio",
            Address = "Z115 Street",
            Price = 2_000_000m,
            Area = 22,
            Latitude = 21.586,
            Longitude = 105.808,
            Status = DetailRoomStatus.Pending,
            IsVerified = false,
            IsPublished = false,
            ModerationStatus = ModerationStatus.Unpublished
        };

        room.PublishDirectly(FixedNow);

        var projection = RoomListing.TryCreateFromRoom(room);

        Assert.Multiple(() =>
        {
            Assert.That(room.IsPublished, Is.True);
            Assert.That(room.IsVerified, Is.False);
            Assert.That(room.Status, Is.EqualTo(DetailRoomStatus.Available));
            Assert.That(room.ModerationStatus, Is.EqualTo(ModerationStatus.Pending));
            Assert.That(room.IsDisplayable, Is.True);
            Assert.That(room.IsEligibleForFavourites, Is.True);
            Assert.That(room.IsPendingModeration, Is.True, "Admin can still verify or reject a published unverified listing.");

            Assert.That(projection, Is.Not.Null);
            Assert.That(projection!.IsPublished, Is.True);
            Assert.That(projection.Status, Is.EqualTo(ListingRoomStatus.Available));
            Assert.That(projection.VerificationStatus, Is.EqualTo(VerificationStatus.Pending));
            Assert.That(projection.IsDisplayable, Is.True);
        });
    }

    [Test]
    public void Room_PublishDirectly_And_MarkAsUnpublished_WhenAdminRejected_ThrowInvalidTransition()
    {
        var room = new Room
        {
            Id = "room-rejected-1",
            Status = DetailRoomStatus.Pending,
            IsVerified = false,
            ModerationStatus = ModerationStatus.Pending
        };
        room.Reject(ModeratorId, "Fraudulent listing address", FixedNow);

        Assert.Multiple(() =>
        {
            Assert.That(room.IsPublished, Is.False);
            Assert.That(room.RequiresAdminApproval, Is.True);
            Assert.That(room.IsDisplayable, Is.False);
            Assert.That(room.IsEligibleForFavourites, Is.False);
            Assert.Throws<InvalidRoomModerationTransitionException>(() => room.PublishDirectly(FixedNow.AddMinutes(1)));
            Assert.Throws<InvalidRoomModerationTransitionException>(() => room.MarkAsUnpublished(FixedNow.AddMinutes(1)));
        });

        // Resubmitting after admin rejection enters Pending queue but still blocks direct publish until admin approves.
        room.ResetModerationForResubmission(FixedNow.AddMinutes(2));
        Assert.Multiple(() =>
        {
            Assert.That(room.ModerationStatus, Is.EqualTo(ModerationStatus.Pending));
            Assert.That(room.RequiresAdminApproval, Is.True);
            Assert.That(room.IsPublished, Is.False);
            Assert.That(room.IsDisplayable, Is.False);
            Assert.Throws<InvalidRoomModerationTransitionException>(() => room.PublishDirectly(FixedNow.AddMinutes(3)));
        });

        // Administrator approval clears RequiresAdminApproval and restores visibility.
        room.Approve(ModeratorId, FixedNow.AddMinutes(4));
        Assert.Multiple(() =>
        {
            Assert.That(room.RequiresAdminApproval, Is.False);
            Assert.That(room.IsVerified, Is.True);
            Assert.That(room.IsPublished, Is.True);
            Assert.That(room.IsDisplayable, Is.True);
        });
    }

    [Test]
    public void Room_InvalidateVerificationForContentChange_PreservesPublishedVisibility()
    {
        var room = new Room
        {
            Id = "room-verified-edit",
            Status = DetailRoomStatus.Pending,
            IsVerified = false,
            ModerationStatus = ModerationStatus.Pending
        };
        room.Approve(ModeratorId, FixedNow);

        room.InvalidateVerificationForContentChange(FixedNow.AddHours(1));

        Assert.Multiple(() =>
        {
            Assert.That(room.IsPublished, Is.True);
            Assert.That(room.Status, Is.EqualTo(DetailRoomStatus.Available));
            Assert.That(room.IsVerified, Is.False);
            Assert.That(room.ModerationStatus, Is.EqualTo(ModerationStatus.Pending));
            Assert.That(room.IsDisplayable, Is.True);
            Assert.That(room.ModeratedBy, Is.Null);
            Assert.That(room.ModeratedAt, Is.Null);
        });
    }

    [Test]
    public void Room_TryApplyGalleryProjection_RejectsStaleGalleryStateVersion()
    {
        var room = new Room { Id = "room-cover-race" };

        var appliedV2 = room.TryApplyGalleryProjection("photo-2", "https://cdn/2.jpg", ["https://cdn/1.jpg", "https://cdn/2.jpg"], galleryStateVersion: 2);
        var appliedStaleV1 = room.TryApplyGalleryProjection("photo-1", "https://cdn/1.jpg", ["https://cdn/1.jpg"], galleryStateVersion: 1);

        Assert.Multiple(() =>
        {
            Assert.That(appliedV2, Is.True);
            Assert.That(appliedStaleV1, Is.False);
            Assert.That(room.CoverImageId, Is.EqualTo("photo-2"));
            Assert.That(room.ThumbnailUrl, Is.EqualTo("https://cdn/2.jpg"));
            Assert.That(room.ImageUrls, Has.Count.EqualTo(2));
            Assert.That(room.GalleryStateVersion, Is.EqualTo(2));
        });
    }

    [Test]
    public void RoomPhoto_LegacyIdIsDeterministicAndRejects360CoverAssignment()
    {
        var id1 = RoomPhoto.CreateDeterministicLegacyId("https://blob.example/a/1.jpg");
        var id2 = RoomPhoto.CreateDeterministicLegacyId("  https://blob.example/a/1.jpg  ");
        var idOther = RoomPhoto.CreateDeterministicLegacyId("https://blob.example/a/2.jpg");

        var legacy = RoomPhoto.CreateLegacy(
            "room-1",
            "https://blob.example/a/1.jpg",
            isAzureManaged: true,
            isCover: true,
            displayOrder: 0,
            Guid.NewGuid(),
            FixedNow);

        var pano = RoomPhoto.Create(
            "pano-1",
            "room-1",
            "https://r2.example/rooms/room-1/pano-1.jpg",
            "https://r2.example/rooms/room-1/pano-1_thumb.jpg",
            "rooms/room-1/pano-1.jpg",
            "rooms/room-1/pano-1_thumb.jpg",
            "image/jpeg",
            1024,
            4096,
            2048,
            is360: true,
            isCover: false,
            displayOrder: 1,
            caption: null,
            Guid.NewGuid(),
            FixedNow);

        Assert.Multiple(() =>
        {
            Assert.That(id1, Is.EqualTo(id2));
            Assert.That(id1, Does.StartWith("legacy-"));
            Assert.That(id1, Is.Not.EqualTo(idOther));
            Assert.That(legacy.Id, Is.EqualTo(id1));
            Assert.That(legacy.IsLegacyAzurePhoto, Is.True);
            Assert.That(legacy.IsLegacyPhoto, Is.True);
            Assert.That(pano.CanBeCover, Is.False);
            Assert.Throws<InvalidRoomPhotoException>(() => pano.SetAsCover(true));
        });
    }
}
