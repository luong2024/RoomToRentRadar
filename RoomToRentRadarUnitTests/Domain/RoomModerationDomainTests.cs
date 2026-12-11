using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadarUnitTests.Domain;

/// <summary>
/// US08 / UC-41 / BR-LST-04..08 / ADR-011: moderation transitions of the <see cref="Room"/> aggregate —
/// atomic approve with safety subset, reason boundaries, re-review flag and acknowledge changes.
/// </summary>
[TestFixture]
public class RoomModerationDomainTests
{
    private static readonly DateTime FixedNow = new(2026, 11, 12, 8, 0, 0, DateTimeKind.Utc);

    private static readonly SafetyFeature[] DeclaredFeatures =
    {
        SafetyFeature.Cctv,
        SafetyFeature.FireSafety,
        SafetyFeature.SecureEntrance
    };

    private static Room CreatePending(IEnumerable<SafetyFeature>? safetyFeatures = null) =>
        CreateReconstituted(
            ListingStatus.PendingReview,
            safetyFeatures: (safetyFeatures ?? DeclaredFeatures)
                .Select(f => new RoomSafetyFeatureEntry(f, IsConfirmed: false)));

    private static Room CreateReconstituted(
        ListingStatus status,
        bool needsReReview = false,
        IEnumerable<RoomSafetyFeatureEntry>? safetyFeatures = null,
        bool isSafetyVerified = false,
        DateTime? verifiedAtUtc = null,
        DateTime? publishedAtUtc = null) => Room.Reconstitute(
            id: "room-1",
            landlordId: "landlord-1",
            title: "Phòng trọ Sinh viên Z115",
            roomType: RoomType.BoardingRoom,
            monthlyRentVnd: 1_500_000L,
            depositVnd: 1_500_000L,
            areaM2: 18.0,
            addressLine: "Z115",
            ward: "Tân Thịnh",
            district: "TP. Thái Nguyên",
            latitude: 21.5875,
            longitude: 105.8080,
            status: status,
            createdAtUtc: FixedNow,
            lastUpdatedAtUtc: FixedNow,
            version: 1,
            needsReReview: needsReReview,
            isSafetyVerified: isSafetyVerified,
            verifiedAtUtc: verifiedAtUtc,
            publishedAtUtc: publishedAtUtc,
            safetyFeatures: safetyFeatures);

    private static RoomDetails DetailsWithAddress(Room room, string addressLine) => new(
        room.Title,
        room.Description,
        room.RoomType,
        room.MonthlyRentVnd,
        room.DepositVnd,
        room.AreaM2,
        room.MaxOccupants,
        room.Furnishing,
        room.AvailableFrom,
        addressLine,
        room.Ward,
        room.District,
        room.Latitude,
        room.Longitude,
        room.ElectricityPriceVndPerKwh,
        room.WaterPriceVnd,
        room.WaterPriceUnit,
        room.InternetFeeVnd,
        room.ParkingFeeVnd,
        room.OtherFeesNote,
        room.Amenities,
        room.SafetyFeatures.Select(entry => entry.Feature).ToArray());

    private static Room CreateAvailableWithReReviewFlag() =>
        CreateReconstituted(ListingStatus.Available, needsReReview: true);

    // ----------------------------------------------------------------- atomic Approve

    [Test]
    public void ApproveAtomic_SetsTimestampsSafetySubsetAndSingleVersionBump()
    {
        var room = CreatePending();

        room.Approve(new[] { SafetyFeature.Cctv, SafetyFeature.FireSafety }, "admin-1", FixedNow);

        Assert.Multiple(() =>
        {
            Assert.That(room.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(room.VerifiedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(room.PublishedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(room.VerifiedByUserId, Is.EqualTo("admin-1"));
            Assert.That(room.IsSafetyVerified, Is.True);
            Assert.That(room.Version, Is.EqualTo(2), "atomic approve must bump Version exactly once");
            Assert.That(room.NeedsReReview, Is.False);
            Assert.That(room.StatusReason, Is.Null);

            var confirmed = room.SafetyFeatures.Where(f => f.IsConfirmed).Select(f => f.Feature);
            Assert.That(confirmed, Is.EquivalentTo(new[] { SafetyFeature.Cctv, SafetyFeature.FireSafety }));
            var unconfirmed = room.SafetyFeatures.Where(f => !f.IsConfirmed).Select(f => f.Feature);
            Assert.That(unconfirmed, Is.EquivalentTo(new[] { SafetyFeature.SecureEntrance }));
        });
    }

    [Test]
    public void ApproveAtomic_WithUndeclaredFeature_ThrowsAndKeepsState()
    {
        var room = CreatePending(new[] { SafetyFeature.Cctv });

        var ex = Assert.Throws<DomainValidationException>(
            () => room.Approve(new[] { SafetyFeature.FireSafety }, "admin-1", FixedNow));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.ErrorCode, Is.EqualTo("UNDECLARED_SAFETY_FEATURE"));
            Assert.That(room.Status, Is.EqualTo(ListingStatus.PendingReview));
            Assert.That(room.Version, Is.EqualTo(1));
            Assert.That(room.IsSafetyVerified, Is.False);
        });
    }

    [Test]
    public void ApproveAtomic_WithDuplicateFeature_Throws()
    {
        var room = CreatePending();

        var ex = Assert.Throws<DomainValidationException>(
            () => room.Approve(new[] { SafetyFeature.Cctv, SafetyFeature.Cctv }, "admin-1", FixedNow));

        Assert.That(ex!.ErrorCode, Is.EqualTo("DUPLICATE_SAFETY_FEATURE"));
    }

    [Test]
    public void ApproveAtomic_WithUndefinedFeature_Throws()
    {
        var room = CreatePending();

        var ex = Assert.Throws<DomainValidationException>(
            () => room.Approve(new[] { (SafetyFeature)999 }, "admin-1", FixedNow));

        Assert.That(ex!.ErrorCode, Is.EqualTo("INVALID_SAFETY_FEATURE"));
    }

    [Test]
    public void ApproveAtomic_FromNonPending_ThrowsInvalidStateTransition()
    {
        var room = CreatePending();
        room.Approve(FixedNow);

        Assert.Throws<InvalidStateTransitionException>(
            () => room.Approve(new[] { SafetyFeature.Cctv }, "admin-1", FixedNow));
    }

    // ----------------------------------------------------------------- ConfirmSafetyFeatures

    [Test]
    public void ConfirmSafetyFeatures_ConfirmsOnlySubsetAndReconfirmRevokes()
    {
        var room = CreatePending();

        room.ConfirmSafetyFeatures(new[] { SafetyFeature.Cctv, SafetyFeature.FireSafety }, "admin-1", FixedNow);
        room.ConfirmSafetyFeatures(new[] { SafetyFeature.Cctv }, "admin-2", FixedNow.AddDays(1));

        Assert.Multiple(() =>
        {
            Assert.That(room.IsSafetyVerified, Is.True);
            Assert.That(room.SafetyScore, Is.EqualTo(1));
            Assert.That(room.Version, Is.EqualTo(3));
            var confirmed = room.SafetyFeatures.Where(f => f.IsConfirmed).Select(f => f.Feature);
            Assert.That(confirmed, Is.EquivalentTo(new[] { SafetyFeature.Cctv }));
            var unconfirmed = room.SafetyFeatures.Where(f => !f.IsConfirmed).Select(f => f.Feature);
            Assert.That(unconfirmed, Is.EquivalentTo(new[] { SafetyFeature.FireSafety, SafetyFeature.SecureEntrance }));
        });
    }

    [Test]
    public void ConfirmSafetyFeatures_DoesNotOverwriteFirstVerifiedAt()
    {
        var room = CreatePending();

        room.ConfirmSafetyFeatures(new[] { SafetyFeature.Cctv }, "admin-1", FixedNow);
        room.ConfirmSafetyFeatures(new[] { SafetyFeature.Cctv, SafetyFeature.FireSafety }, "admin-2", FixedNow.AddDays(5));

        Assert.Multiple(() =>
        {
            Assert.That(room.VerifiedAtUtc, Is.EqualTo(FixedNow), "first verification time is immutable");
            Assert.That(room.VerifiedByUserId, Is.EqualTo("admin-2"));
        });
    }

    [Test]
    public void ConfirmSafetyFeatures_WithDuplicateFeature_Throws()
    {
        var room = CreatePending();

        var ex = Assert.Throws<DomainValidationException>(
            () => room.ConfirmSafetyFeatures(new[] { SafetyFeature.Cctv, SafetyFeature.Cctv }, "admin-1", FixedNow));

        Assert.That(ex!.ErrorCode, Is.EqualTo("DUPLICATE_SAFETY_FEATURE"));
    }

    [Test]
    public void ConfirmSafetyFeatures_WithUndefinedFeature_Throws()
    {
        var room = CreatePending();

        var ex = Assert.Throws<DomainValidationException>(
            () => room.ConfirmSafetyFeatures(new[] { (SafetyFeature)999 }, "admin-1", FixedNow));

        Assert.That(ex!.ErrorCode, Is.EqualTo("INVALID_SAFETY_FEATURE"));
    }

    [Test]
    public void ConfirmSafetyFeatures_WithUndeclaredFeature_Throws()
    {
        var room = CreatePending(new[] { SafetyFeature.Cctv });

        var ex = Assert.Throws<DomainValidationException>(
            () => room.ConfirmSafetyFeatures(new[] { SafetyFeature.FireSafety }, "admin-1", FixedNow));

        Assert.That(ex!.ErrorCode, Is.EqualTo("UNDECLARED_SAFETY_FEATURE"));
    }

    [Test]
    public void ConfirmSafetyFeatures_WithBlankAdmin_Throws()
    {
        var room = CreatePending();

        Assert.Throws<DomainValidationException>(
            () => room.ConfirmSafetyFeatures(new[] { SafetyFeature.Cctv }, "  ", FixedNow));
    }

    // ----------------------------------------------------------------- reason boundaries

    [Test]
    public void Reject_TrimsReasonAndAcceptsFiveToFiveHundredCharacters()
    {
        var minRoom = CreatePending();
        minRoom.Reject("  abcde  ", FixedNow);

        var maxRoom = CreatePending();
        maxRoom.Reject(new string('a', Room.StatusReasonMaxLength), FixedNow);

        Assert.Multiple(() =>
        {
            Assert.That(minRoom.StatusReason, Is.EqualTo("abcde"));
            Assert.That(minRoom.Status, Is.EqualTo(ListingStatus.Rejected));
            Assert.That(maxRoom.StatusReason, Has.Length.EqualTo(Room.StatusReasonMaxLength));
            Assert.That(maxRoom.Status, Is.EqualTo(ListingStatus.Rejected));
            Assert.That(minRoom.LastUpdatedAtUtc, Is.EqualTo(FixedNow));
        });
    }

    [TestCase(4)]
    [TestCase(501)]
    public void Reject_ReasonOutsideLengthBounds_ThrowsAndKeepsState(int length)
    {
        var room = CreatePending();

        Assert.Throws<DomainValidationException>(() => room.Reject(new string('a', length), FixedNow));
        Assert.Multiple(() =>
        {
            Assert.That(room.Status, Is.EqualTo(ListingStatus.PendingReview));
            Assert.That(room.StatusReason, Is.Null);
            Assert.That(room.Version, Is.EqualTo(1));
        });
    }

    [TestCase(4)]
    [TestCase(501)]
    public void Suspend_ReasonOutsideLengthBounds_ThrowsAndKeepsState(int length)
    {
        var room = CreatePending();
        room.Approve(FixedNow);

        Assert.Throws<DomainValidationException>(() => room.Suspend(new string('a', length), FixedNow));
        Assert.That(room.Status, Is.EqualTo(ListingStatus.Available));
    }

    [Test]
    public void Suspend_TrimsReason()
    {
        var room = CreatePending();
        room.Approve(FixedNow);

        room.Suspend("   vi phạm chính sách   ", FixedNow);

        Assert.Multiple(() =>
        {
            Assert.That(room.Status, Is.EqualTo(ListingStatus.Suspended));
            Assert.That(room.StatusReason, Is.EqualTo("vi phạm chính sách"));
            Assert.That(room.LastUpdatedAtUtc, Is.EqualTo(FixedNow));
        });
    }

    // ----------------------------------------------------------------- Suspend / Resubmit

    [TestCase(ListingStatus.Available)]
    [TestCase(ListingStatus.Rented)]
    [TestCase(ListingStatus.Unpublished)]
    public void Suspend_FromValidState_ClearsNeedsReReview(ListingStatus from)
    {
        var room = CreateReconstituted(from, needsReReview: true);

        room.Suspend("Vi phạm chính sách", FixedNow);

        Assert.Multiple(() =>
        {
            Assert.That(room.Status, Is.EqualTo(ListingStatus.Suspended));
            Assert.That(room.NeedsReReview, Is.False);
            Assert.That(room.StatusReason, Is.EqualTo("Vi phạm chính sách"));
        });
    }

    [TestCase(ListingStatus.PendingReview)]
    [TestCase(ListingStatus.Rejected)]
    public void Suspend_FromInvalidState_ThrowsInvalidStateTransition(ListingStatus from)
    {
        var room = CreateReconstituted(from);

        Assert.Throws<InvalidStateTransitionException>(() => room.Suspend("Vi phạm chính sách", FixedNow));
    }

    [Test]
    public void Resubmit_OnSuspended_ThrowsInvalidStateTransition()
    {
        var room = CreateReconstituted(ListingStatus.Suspended, needsReReview: true);

        Assert.Throws<InvalidStateTransitionException>(() => room.Resubmit(FixedNow));

        Assert.Multiple(() =>
        {
            Assert.That(room.Status, Is.EqualTo(ListingStatus.Suspended));
            Assert.That(room.NeedsReReview, Is.True, "the retired transition must not mutate state");
        });
    }

    // ----------------------------------------------------------------- NeedsReReview preservation

    [Test]
    public void MarkRented_MarkAvailable_Unpublish_PreserveNeedsReReview_ButRepublishClearsIt()
    {
        var room = CreateAvailableWithReReviewFlag();

        room.MarkRented();
        Assert.That(room.NeedsReReview, Is.True, "MarkRented must preserve the flag");

        room.MarkAvailable();
        Assert.That(room.NeedsReReview, Is.True, "MarkAvailable must preserve the flag");

        room.Unpublish();
        Assert.That(room.NeedsReReview, Is.True, "Unpublish must preserve the flag");

        room.Republish();
        Assert.Multiple(() =>
        {
            Assert.That(room.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(room.NeedsReReview, Is.False,
                "Republish must clear the retired re-review flag (UC-41 retired).");
        });
    }

    [Test]
    public void UpdateDetails_OnUnpublishedWithLegacyFlag_ClearsFlagAndRepublishKeepsAvailable()
    {
        var room = CreateReconstituted(ListingStatus.Unpublished, needsReReview: true);

        room.UpdateDetails(DetailsWithAddress(room, "Z999"));

        Assert.Multiple(() =>
        {
            Assert.That(room.Status, Is.EqualTo(ListingStatus.Unpublished));
            Assert.That(room.NeedsReReview, Is.False, "edits must clear the legacy re-review flag (D3)");
        });

        room.Republish();

        Assert.Multiple(() =>
        {
            Assert.That(room.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(room.NeedsReReview, Is.False);
        });
    }

    // ----------------------------------------------------------------- AcknowledgeChanges

    [TestCase(ListingStatus.Available)]
    [TestCase(ListingStatus.Rented)]
    public void AcknowledgeChanges_FromLiveStateWithFlag_ClearsFlagAndKeepsVerification(ListingStatus status)
    {
        var room = CreateReconstituted(
            status,
            needsReReview: true,
            safetyFeatures: new[] { new RoomSafetyFeatureEntry(SafetyFeature.Cctv, IsConfirmed: true) },
            isSafetyVerified: true,
            verifiedAtUtc: FixedNow,
            publishedAtUtc: FixedNow);
        var versionBefore = room.Version;

        room.AcknowledgeChanges(FixedNow.AddDays(1));

        Assert.Multiple(() =>
        {
            Assert.That(room.Status, Is.EqualTo(status));
            Assert.That(room.NeedsReReview, Is.False);
            Assert.That(room.Version, Is.EqualTo(versionBefore + 1));
            Assert.That(room.VerifiedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(room.PublishedAtUtc, Is.EqualTo(FixedNow));
            var confirmed = room.SafetyFeatures.Where(f => f.IsConfirmed).Select(f => f.Feature);
            Assert.That(confirmed, Is.EquivalentTo(new[] { SafetyFeature.Cctv }));
        });
    }

    [Test]
    public void AcknowledgeChanges_OnUnpublishedWithFlag_ThrowsInvalidStateTransition()
    {
        var room = CreateReconstituted(ListingStatus.Unpublished, needsReReview: true);

        Assert.Throws<InvalidStateTransitionException>(() => room.AcknowledgeChanges(FixedNow));
        Assert.Multiple(() =>
        {
            Assert.That(room.Status, Is.EqualTo(ListingStatus.Unpublished));
            Assert.That(room.NeedsReReview, Is.True);
        });
    }

    [Test]
    public void AcknowledgeChanges_WithoutFlag_ThrowsInvalidStateTransition()
    {
        var room = CreateReconstituted(ListingStatus.Available);

        Assert.Throws<InvalidStateTransitionException>(() => room.AcknowledgeChanges(FixedNow));
    }

    // ----------------------------------------------------------------- legacy Approve timestamps

    [Test]
    public void ApproveLegacy_KeepsFirstVerifiedAndPublishedTimestamps()
    {
        var room = CreateReconstituted(
            ListingStatus.PendingReview,
            verifiedAtUtc: FixedNow,
            publishedAtUtc: FixedNow);

        room.Approve(FixedNow.AddDays(3));

        Assert.Multiple(() =>
        {
            Assert.That(room.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(room.VerifiedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(room.PublishedAtUtc, Is.EqualTo(FixedNow));
        });
    }
}
