using System.Globalization;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Moderation.Core;

namespace RoomToRentRadarUnitTests.PageModels;

/// <summary>
/// T08.5 / US08 — ui-ux-spec §6 "relative ≤ 7 days, else absolute" for the moderation hub item models
/// (SCR-ADM-01, UC-40..42, US15). The 7-day boundary is checked on the exact elapsed gap, so a 7.1-day gap
/// must never render "7 days ago"/"Waiting 7 days".
/// </summary>
[TestFixture]
public class ModerationItemModelTests
{
    private static readonly DateTime FixedNowUtc = new(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    [SetUp]
    public void SetUp()
    {
        LocalizedStrings.Instance.SetCulture(English);
    }

    [TearDown]
    public void TearDown()
    {
        LocalizedStrings.Instance.SetCulture(English);
    }

    [Test]
    public void PendingLandlordItemModel_RegisteredJustOverSevenDaysAgo_UsesAbsoluteShortDate()
    {
        // BR-AUTH-03 / ui-ux-spec §6: 7 days 2 hours is outside the relative window.
        var createdAtUtc = FixedNowUtc.AddDays(-7).AddHours(-2);
        var sut = new PendingLandlordItemModel(CreateLandlord(createdAtUtc), FixedNowUtc);

        var expectedText = string.Format(
            English,
            AppResources.GetString("AdminMod_Registered_Date"),
            createdAtUtc.ToLocalTime().ToString("d MMM yyyy", English));

        Assert.Multiple(() =>
        {
            Assert.That(sut.RegisteredText, Is.EqualTo(expectedText));
            Assert.That(sut.RegisteredText, Does.Not.Contain("days"));
        });
    }

    [Test]
    public void PendingLandlordItemModel_RegisteredWithinSevenDays_KeepsRelativeText()
    {
        var createdAtUtc = FixedNowUtc.AddDays(-3);
        var sut = new PendingLandlordItemModel(CreateLandlord(createdAtUtc), FixedNowUtc);

        Assert.That(
            sut.RegisteredText,
            Is.EqualTo(string.Format(English, AppResources.GetString("AdminMod_Registered_Days"), 3)));
    }

    [Test]
    public void ModerationReportGroupItemModel_CreatedJustOverSevenDaysAgo_UsesAbsoluteShortDate()
    {
        var createdAtUtc = FixedNowUtc.AddDays(-7).AddHours(-2);
        var sut = new ModerationReportGroupItemModel(CreateReport(createdAtUtc), FixedNowUtc);

        var expectedDate = createdAtUtc.ToLocalTime().ToString("d MMM yyyy", English);

        Assert.Multiple(() =>
        {
            Assert.That(sut.RelativeTimeText, Is.EqualTo(expectedDate));
            Assert.That(sut.RelativeTimeText, Does.Not.Contain("days"));
        });
    }

    [Test]
    public void ModerationReportGroupItemModel_CreatedWithinSevenDays_KeepsRelativeText()
    {
        var createdAtUtc = FixedNowUtc.AddDays(-3);
        var sut = new ModerationReportGroupItemModel(CreateReport(createdAtUtc), FixedNowUtc);

        Assert.That(
            sut.RelativeTimeText,
            Is.EqualTo(string.Format(English, AppResources.GetString("AdminReport_Time_DaysAgo"), 3)));
    }

    [Test]
    public void ModerationListingItemModel_WaitingJustOverSevenDays_UsesAbsoluteShortDate()
    {
        var createdAtUtc = FixedNowUtc.AddDays(-7).AddHours(-2);
        var sut = new ModerationListingItemModel(
            CreateListing(createdAtUtc),
            isReReviewQueue: false,
            utcNow: FixedNowUtc);

        var expectedText = string.Format(
            English,
            AppResources.GetString("AdminMod_Waiting_Since"),
            createdAtUtc.ToLocalTime().ToString("d MMM yyyy", English));

        Assert.Multiple(() =>
        {
            Assert.That(sut.WaitingText, Is.EqualTo(expectedText));
            Assert.That(sut.WaitingText, Does.Not.Contain("days"));
        });
    }

    [Test]
    public void ModerationListingItemModel_WaitingSixDays_KeepsRelativeDaysText()
    {
        var createdAtUtc = FixedNowUtc.AddDays(-6);
        var sut = new ModerationListingItemModel(
            CreateListing(createdAtUtc),
            isReReviewQueue: false,
            utcNow: FixedNowUtc);

        Assert.That(
            sut.WaitingText,
            Is.EqualTo(string.Format(English, AppResources.GetString("AdminMod_Waiting_Days"), 6)));
    }

    private static PendingLandlordDto CreateLandlord(DateTime createdAtUtc) =>
        new("landlord-1", "Trần Văn Nam", "nam@example.com", "0912 345 678", createdAtUtc);

    private static ReportDto CreateReport(DateTime createdAtUtc) =>
        new(
            "report-1",
            "room-1",
            "Cheap room near ICTU",
            ListingStatus.Available,
            "user-1",
            "Lê Minh",
            ReportReason.Scam,
            "Landlord asked for a deposit before a viewing.",
            ReportStatus.Open,
            true,
            createdAtUtc,
            null,
            null);

    private static ModerationRoomSummaryDto CreateListing(DateTime createdAtUtc) =>
        new(
            "room-1",
            "Corner room, Z115 alley",
            ListingStatus.PendingReview,
            false,
            "https://cdn.example/room-1.jpg",
            "landlord-1",
            "Nguyễn Thị Hoa",
            2,
            createdAtUtc,
            createdAtUtc);
}
