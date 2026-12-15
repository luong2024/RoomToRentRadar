using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadarUnitTests.Domain;

/// <summary>
/// T12.1 / US12 — <see cref="ListingReport"/> aggregate invariant tests (BR-RPT-01..05).
/// </summary>
[TestFixture]
public class ListingReportTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 8, 2, 0, 0, DateTimeKind.Utc);

    [Test]
    public void Create_ValidScamWithoutNote_InitializesOpenVersionOne()
    {
        var report = ListingReport.Create("rpt-1", "room-1", "user-1", ReportReason.Scam, null, FixedNow);

        Assert.Multiple(() =>
        {
            Assert.That(report.Id, Is.EqualTo("rpt-1"));
            Assert.That(report.RoomId, Is.EqualTo("room-1"));
            Assert.That(report.ReporterUserId, Is.EqualTo("user-1"));
            Assert.That(report.Reason, Is.EqualTo(ReportReason.Scam));
            Assert.That(report.Note, Is.Null);
            Assert.That(report.Status, Is.EqualTo(ReportStatus.Open));
            Assert.That(report.ResolvedByUserId, Is.Null);
            Assert.That(report.ResolutionNote, Is.Null);
            Assert.That(report.ResolvedAtUtc, Is.Null);
            Assert.That(report.CreatedAtUtc, Is.EqualTo(FixedNow));
            Assert.That(report.Version, Is.EqualTo(1));
            Assert.That(report.ConcurrencyToken, Is.EqualTo("1"));
        });
    }

    [Test]
    public void Create_OtherWithWhitespaceNote_ThrowsDomainValidationException()
    {
        Assert.Throws<DomainValidationException>(() =>
            ListingReport.Create("rpt-1", "room-1", "user-1", ReportReason.Other, "   ", FixedNow));
    }

    [Test]
    public void Create_NoteExceeding500Chars_ThrowsDomainValidationException()
    {
        var overLimit = new string('a', ListingReport.MaxNoteLength + 1);

        Assert.Throws<DomainValidationException>(() =>
            ListingReport.Create("rpt-1", "room-1", "user-1", ReportReason.Duplicate, overLimit, FixedNow));
    }

    [Test]
    public void Create_UndefinedReason_ThrowsDomainValidationException()
    {
        Assert.Throws<DomainValidationException>(() =>
            ListingReport.Create("rpt-1", "room-1", "user-1", (ReportReason)999, "Some note", FixedNow));
    }

    [Test]
    public void Resolve_OpenReportToActionTaken_SetsStatusActionAndMetadata()
    {
        var report = ListingReport.Create("rpt-1", "room-1", "user-1", ReportReason.Scam, "Fake photos", FixedNow);
        var resolvedAt = FixedNow.AddHours(2);

        report.Resolve(
            "admin-1",
            ReportResolution.ActionTaken,
            ReportEnforcementAction.SuspendListing,
            "  Confirmed fake listing.  ",
            resolvedAt);

        Assert.Multiple(() =>
        {
            Assert.That(report.Status, Is.EqualTo(ReportStatus.ActionTaken));
            Assert.That(report.EnforcementAction, Is.EqualTo(ReportEnforcementAction.SuspendListing));
            Assert.That(report.ResolvedByUserId, Is.EqualTo("admin-1"));
            Assert.That(report.ResolutionNote, Is.EqualTo("Confirmed fake listing."));
            Assert.That(report.ResolvedAtUtc, Is.EqualTo(resolvedAt));
        });
    }

    [Test]
    public void Resolve_AlreadyResolvedReport_ThrowsInvalidStateTransitionException()
    {
        var report = ListingReport.Create("rpt-1", "room-1", "user-1", ReportReason.Duplicate, null, FixedNow);
        report.Resolve("admin-1", ReportResolution.Dismissed, null, "Not a duplicate.", FixedNow.AddMinutes(30));

        Assert.Throws<InvalidStateTransitionException>(() =>
            report.Resolve("admin-2", ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, "Second try.", FixedNow.AddHours(1)));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void Resolve_DismissedWithOptionalNullOrBlankNote_SucceedsAndStoresNullNote(string? note)
    {
        var report = ListingReport.Create("rpt-1", "room-1", "user-1", ReportReason.AlreadyRented, null, FixedNow);
        var resolvedAt = FixedNow.AddMinutes(10);

        report.Resolve("admin-1", ReportResolution.Dismissed, null, note, resolvedAt);

        Assert.Multiple(() =>
        {
            Assert.That(report.Status, Is.EqualTo(ReportStatus.Dismissed));
            Assert.That(report.EnforcementAction, Is.Null);
            Assert.That(report.ResolutionNote, Is.Null);
            Assert.That(report.ResolvedAtUtc, Is.EqualTo(resolvedAt));
        });
    }

    [Test]
    public void Resolve_ActionTakenWithBlankNote_ThrowsDomainValidationException()
    {
        var report = ListingReport.Create("rpt-1", "room-1", "user-1", ReportReason.AlreadyRented, null, FixedNow);

        Assert.Throws<DomainValidationException>(() =>
            report.Resolve("admin-1", ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, "   ", FixedNow.AddMinutes(10)));
    }

    [Test]
    public void Resolve_DismissedWithEnforcementAction_ThrowsDomainValidationException()
    {
        var report = ListingReport.Create("rpt-1", "room-1", "user-1", ReportReason.Scam, null, FixedNow);

        Assert.Throws<DomainValidationException>(() =>
            report.Resolve("admin-1", ReportResolution.Dismissed, ReportEnforcementAction.SuspendListing, "Note", FixedNow.AddMinutes(10)));
    }

    [Test]
    public void Resolve_ActionTakenWithoutEnforcementAction_ThrowsDomainValidationException()
    {
        var report = ListingReport.Create("rpt-1", "room-1", "user-1", ReportReason.Scam, null, FixedNow);

        Assert.Throws<DomainValidationException>(() =>
            report.Resolve("admin-1", ReportResolution.ActionTaken, null, "Confirmed violation.", FixedNow.AddMinutes(10)));
    }

    [Test]
    public void Resolve_CrossTargetEnforcementAction_ThrowsDomainValidationException()
    {
        var listingReport = ListingReport.CreateForListing("rpt-1", "room-1", "user-1", ReportReason.Scam, null, FixedNow);
        var userReport = ListingReport.CreateForUser("rpt-2", "target-1", "user-1", ReportReason.Harassment, null, FixedNow);

        Assert.Multiple(() =>
        {
            Assert.Throws<DomainValidationException>(() =>
                listingReport.Resolve("admin-1", ReportResolution.ActionTaken, ReportEnforcementAction.LockUser, "Lock landlord", FixedNow.AddMinutes(10)));
            Assert.Throws<DomainValidationException>(() =>
                userReport.Resolve("admin-1", ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "Suspend room", FixedNow.AddMinutes(10)));
        });
    }

    [Test]
    public void Resolve_NoteOver500Chars_ThrowsDomainValidationException()
    {
        var report = ListingReport.Create("rpt-1", "room-1", "user-1", ReportReason.AlreadyRented, null, FixedNow);
        var tooLong = new string('x', ListingReport.MaxResolutionNoteLength + 1);

        Assert.Throws<DomainValidationException>(() =>
            report.Resolve("admin-1", ReportResolution.Dismissed, null, tooLong, FixedNow.AddMinutes(10)));
    }

    [Test]
    public void AdvanceVersion_IncrementsVersionAndConcurrencyToken()
    {
        var report = ListingReport.Create("rpt-1", "room-1", "user-1", ReportReason.Scam, null, FixedNow);

        report.AdvanceVersion();

        Assert.Multiple(() =>
        {
            Assert.That(report.Version, Is.EqualTo(2));
            Assert.That(report.ConcurrencyToken, Is.EqualTo("2"));
        });
    }

    [Test]
    public void GetVietnamCalendarDayWindowUtc_CrossesUtcMidnightAt1700Utc()
    {
        // 2026-12-08 16:59:59 UTC == 2026-12-08 23:59:59 UTC+7 -> day window [Dec 7 17:00Z, Dec 8 17:00Z)
        var beforeMidnightVn = new DateTime(2026, 12, 8, 16, 59, 59, DateTimeKind.Utc);
        var (start1, end1) = ListingReport.GetVietnamCalendarDayWindowUtc(beforeMidnightVn);

        // 2026-12-08 17:00:00 UTC == 2026-12-09 00:00:00 UTC+7 -> day window [Dec 8 17:00Z, Dec 9 17:00Z)
        var atMidnightVn = new DateTime(2026, 12, 8, 17, 0, 0, DateTimeKind.Utc);
        var (start2, end2) = ListingReport.GetVietnamCalendarDayWindowUtc(atMidnightVn);

        Assert.Multiple(() =>
        {
            Assert.That(start1, Is.EqualTo(new DateTime(2026, 12, 7, 17, 0, 0, DateTimeKind.Utc)));
            Assert.That(end1, Is.EqualTo(new DateTime(2026, 12, 8, 17, 0, 0, DateTimeKind.Utc)));
            Assert.That(start2, Is.EqualTo(new DateTime(2026, 12, 8, 17, 0, 0, DateTimeKind.Utc)));
            Assert.That(end2, Is.EqualTo(new DateTime(2026, 12, 9, 17, 0, 0, DateTimeKind.Utc)));
        });
    }

    [Test]
    public void CreateForUser_ValidHarassment_InitializesOpenUserReport()
    {
        var report = ListingReport.CreateForUser("rpt-u1", "target-1", "reporter-1", ReportReason.Harassment, "Abusive chat", FixedNow);

        Assert.Multiple(() =>
        {
            Assert.That(report.TargetType, Is.EqualTo(ReportTargetType.User));
            Assert.That(report.RoomId, Is.Null);
            Assert.That(report.TargetUserId, Is.EqualTo("target-1"));
            Assert.That(report.TargetId, Is.EqualTo("target-1"));
            Assert.That(report.ReporterUserId, Is.EqualTo("reporter-1"));
            Assert.That(report.Reason, Is.EqualTo(ReportReason.Harassment));
            Assert.That(report.Note, Is.EqualTo("Abusive chat"));
            Assert.That(report.Status, Is.EqualTo(ReportStatus.Open));
            Assert.That(report.Version, Is.EqualTo(1));
        });
    }

    [Test]
    public void CreateForUser_SelfReport_ThrowsDomainValidationException()
    {
        Assert.Throws<DomainValidationException>(() =>
            ListingReport.CreateForUser("rpt-u1", "user-1", "  user-1 ", ReportReason.Spam, null, FixedNow));
    }

    [TestCase(ReportReason.Harassment)]
    [TestCase(ReportReason.Spam)]
    [TestCase(ReportReason.FakeProfile)]
    public void CreateForListing_UserOnlyReason_ThrowsDomainValidationException(ReportReason reason)
    {
        Assert.Throws<DomainValidationException>(() =>
            ListingReport.CreateForListing("rpt-1", "room-1", "user-1", reason, "Note", FixedNow));
    }

    [TestCase(ReportReason.IncorrectInformation)]
    [TestCase(ReportReason.AlreadyRented)]
    [TestCase(ReportReason.Duplicate)]
    public void CreateForUser_ListingOnlyReason_ThrowsDomainValidationException(ReportReason reason)
    {
        Assert.Throws<DomainValidationException>(() =>
            ListingReport.CreateForUser("rpt-u1", "target-1", "user-1", reason, "Note", FixedNow));
    }

    [Test]
    public void CreateForUser_WithConversationId_TrimsAndStoresConversationId()
    {
        var report = ListingReport.CreateForUser("rpt-u2", "target-1", "reporter-1", ReportReason.Harassment, "Abuse", FixedNow, "  conv-77  ");

        Assert.That(report.ConversationId, Is.EqualTo("conv-77"));
    }

    [Test]
    public void Reconstitute_InvalidTargetCombination_ThrowsDomainValidationException()
    {
        Assert.Multiple(() =>
        {
            Assert.Throws<DomainValidationException>(() =>
                ListingReport.Reconstitute("rpt-1", "room-1", "user-1", ReportReason.Scam, null, ReportStatus.Open,
                    null, null, FixedNow, null, 1, ReportTargetType.Listing, "target-1"));
            Assert.Throws<DomainValidationException>(() =>
                ListingReport.Reconstitute("rpt-2", null, "user-1", ReportReason.Scam, null, ReportStatus.Open,
                    null, null, FixedNow, null, 1, ReportTargetType.Listing, null));
            Assert.Throws<DomainValidationException>(() =>
                ListingReport.Reconstitute("rpt-3", "room-1", "user-1", ReportReason.Scam, null, ReportStatus.Open,
                    null, null, FixedNow, null, 1, ReportTargetType.User, "target-1"));
            Assert.Throws<DomainValidationException>(() =>
                ListingReport.Reconstitute("rpt-4", null, "user-1", ReportReason.Scam, null, ReportStatus.Open,
                    null, null, FixedNow, null, 1, ReportTargetType.User, null));
            Assert.Throws<DomainValidationException>(() =>
                ListingReport.Reconstitute("rpt-5", "room-1", "user-1", ReportReason.Scam, null, ReportStatus.Open,
                    null, null, FixedNow, null, 1, ReportTargetType.Listing, null, null, "conv-1"));
            Assert.Throws<DomainValidationException>(() =>
                ListingReport.Reconstitute("rpt-6", "room-1", "user-1", ReportReason.Scam, null, ReportStatus.Dismissed,
                    "admin-1", null, FixedNow, FixedNow, 2, ReportTargetType.Listing, null, ReportEnforcementAction.SuspendListing));
            Assert.Throws<DomainValidationException>(() =>
                ListingReport.Reconstitute("rpt-7", "room-1", "user-1", ReportReason.Scam, null, ReportStatus.ActionTaken,
                    "admin-1", "Locked", FixedNow, FixedNow, 2, ReportTargetType.Listing, null, ReportEnforcementAction.LockUser));
        });
    }

    // ----------------------------------------------------------------- T18.4 / US18 Domain Edge Cases

    [Test]
    public void CreateForUser_OtherWithValidAndBoundaryLengthNotes_EnforcesBrRpt01()
    {
        // US18 AC1 / BR-RPT-01: Other requires a non-blank note and caps at 500 trimmed chars.
        var trimmed = ListingReport.CreateForUser("rpt-u-trim", "target-1", "reporter-1", ReportReason.Other, "  Rude conduct  ", FixedNow);
        var exact500 = ListingReport.CreateForUser("rpt-u-500", "target-1", "reporter-1", ReportReason.Other, new string('x', ListingReport.MaxNoteLength), FixedNow);

        Assert.Multiple(() =>
        {
            Assert.That(trimmed.Note, Is.EqualTo("Rude conduct"));
            Assert.That(exact500.Note, Has.Length.EqualTo(ListingReport.MaxNoteLength));

            var blankEx = Assert.Throws<DomainValidationException>(() =>
                ListingReport.CreateForUser("rpt-u-blank", "target-1", "reporter-1", ReportReason.Other, "   ", FixedNow));
            Assert.That(blankEx!.ErrorCode, Is.EqualTo("VALIDATION_FAILED"));

            var overEx = Assert.Throws<DomainValidationException>(() =>
                ListingReport.CreateForUser("rpt-u-501", "target-1", "reporter-1", ReportReason.Harassment, new string('x', ListingReport.MaxNoteLength + 1), FixedNow));
            Assert.That(overEx!.ErrorCode, Is.EqualTo("VALIDATION_FAILED"));
        });
    }

    [Test]
    public void CreateForUser_BlankIdsOrUndefinedReason_ThrowsDomainValidationException()
    {
        Assert.Multiple(() =>
        {
            Assert.Throws<DomainValidationException>(() =>
                ListingReport.CreateForUser("  ", "target-1", "reporter-1", ReportReason.Scam, null, FixedNow));
            Assert.Throws<DomainValidationException>(() =>
                ListingReport.CreateForUser("rpt-u1", "  ", "reporter-1", ReportReason.Scam, null, FixedNow));
            Assert.Throws<DomainValidationException>(() =>
                ListingReport.CreateForUser("rpt-u1", "target-1", "", ReportReason.Scam, null, FixedNow));
            Assert.Throws<DomainValidationException>(() =>
                ListingReport.CreateForUser("rpt-u1", "target-1", "reporter-1", (ReportReason)999, null, FixedNow));
        });
    }

    [Test]
    public void Reconstitute_SelfUserReportOrInvalidEnumsOrVersionOrOverlongNote_ThrowsDomainValidationException()
    {
        Assert.Multiple(() =>
        {
            // BR-RPT-06: reconstituted User report still enforces anti-self-report invariant.
            Assert.Throws<DomainValidationException>(() =>
                ListingReport.Reconstitute("rpt-self", null, "user-1", ReportReason.Harassment, null, ReportStatus.Open,
                    null, null, FixedNow, null, 1, ReportTargetType.User, " user-1 "));
            Assert.Throws<DomainValidationException>(() =>
                ListingReport.Reconstitute("rpt-ver", null, "user-1", ReportReason.Harassment, null, ReportStatus.Open,
                    null, null, FixedNow, null, 0, ReportTargetType.User, "target-1"));
            Assert.Throws<DomainValidationException>(() =>
                ListingReport.Reconstitute("rpt-type", null, "user-1", ReportReason.Harassment, null, ReportStatus.Open,
                    null, null, FixedNow, null, 1, (ReportTargetType)99, "target-1"));
            Assert.Throws<DomainValidationException>(() =>
                ListingReport.Reconstitute("rpt-stat", null, "user-1", ReportReason.Harassment, null, (ReportStatus)99,
                    null, null, FixedNow, null, 1, ReportTargetType.User, "target-1"));
            Assert.Throws<DomainValidationException>(() =>
                ListingReport.Reconstitute("rpt-note", null, "user-1", ReportReason.Harassment, new string('a', ListingReport.MaxNoteLength + 1), ReportStatus.Open,
                    null, null, FixedNow, null, 1, ReportTargetType.User, "target-1"));
        });
    }

    [TestCase(ReportTargetType.Listing, ReportReason.Scam, true)]
    [TestCase(ReportTargetType.Listing, ReportReason.IncorrectInformation, true)]
    [TestCase(ReportTargetType.Listing, ReportReason.AlreadyRented, true)]
    [TestCase(ReportTargetType.Listing, ReportReason.Duplicate, true)]
    [TestCase(ReportTargetType.Listing, ReportReason.InappropriateContent, true)]
    [TestCase(ReportTargetType.Listing, ReportReason.Other, true)]
    [TestCase(ReportTargetType.Listing, ReportReason.Harassment, false)]
    [TestCase(ReportTargetType.Listing, ReportReason.Spam, false)]
    [TestCase(ReportTargetType.Listing, ReportReason.FakeProfile, false)]
    [TestCase(ReportTargetType.User, ReportReason.Scam, true)]
    [TestCase(ReportTargetType.User, ReportReason.Harassment, true)]
    [TestCase(ReportTargetType.User, ReportReason.Spam, true)]
    [TestCase(ReportTargetType.User, ReportReason.FakeProfile, true)]
    [TestCase(ReportTargetType.User, ReportReason.InappropriateContent, true)]
    [TestCase(ReportTargetType.User, ReportReason.Other, true)]
    [TestCase(ReportTargetType.User, ReportReason.IncorrectInformation, false)]
    [TestCase(ReportTargetType.User, ReportReason.AlreadyRented, false)]
    [TestCase(ReportTargetType.User, ReportReason.Duplicate, false)]
    [TestCase((ReportTargetType)999, ReportReason.Scam, false)]
    public void IsReasonAllowedForTarget_FullWhitelistMatrix_ReturnsExpected(
        ReportTargetType targetType,
        ReportReason reason,
        bool expected)
    {
        Assert.That(ListingReport.IsReasonAllowedForTarget(targetType, reason), Is.EqualTo(expected));
    }
}
