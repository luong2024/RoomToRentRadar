using System.Globalization;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Listings.Core;

namespace RoomToRentRadarUnitTests.Listings;

[TestFixture]
public sealed class HouseRuleVersionItemModelTests
{
    [Test]
    public void Constructor_NullDto_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => _ = new HouseRuleVersionItemModel(null!));
    }

    [Test]
    public void Constructor_ValidDto_PopulatesVersionBadgeAndSummary()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;

        try
        {
            var en = CultureInfo.GetCultureInfo("en-US");
            CultureInfo.CurrentCulture = en;
            CultureInfo.CurrentUICulture = en;

            var dto = new HouseRulesDto(
                QuietHoursStart: "22:00",
                QuietHoursEnd: "06:00",
                CurfewTime: "23:00",
                GuestPolicy: GuestPolicy.DaytimeOnly,
                GuestPolicyNote: null,
                CookingPolicy: CookingPolicy.SharedKitchenOnly,
                ParkingAvailable: true,
                ParkingRules: null,
                PetsAllowed: false,
                SmokingAllowed: false,
                OtherRules: null,
                VersionNumber: 2,
                UpdatedAtUtc: new DateTime(2026, 12, 1, 8, 30, 0, DateTimeKind.Utc));

            var item = new HouseRuleVersionItemModel(dto);

            Assert.That(item.VersionNumber, Is.EqualTo(2));
            Assert.That(item.VersionBadgeText, Is.EqualTo("v2"));
            Assert.That(item.UpdatedAtText, Is.Not.Empty);
            Assert.That(item.SummaryText, Does.Contain("22:00–06:00"));
            Assert.That(item.SummaryText, Does.Contain("23:00"));
            Assert.That(item.SummaryText, Does.Contain(AppResources.GetString("HouseRule_Guests")));
            Assert.That(item.SummaryText, Does.Contain(AppResources.GetString("HouseRule_Pets")));
            Assert.That(item.SummaryText, Does.Contain(AppResources.GetString("HouseRule_Smoking")));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    [Test]
    public void RefreshLocalizedText_CultureSwitchToVietnamese_UpdatesSummary()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;

        try
        {
            var en = CultureInfo.GetCultureInfo("en-US");
            CultureInfo.CurrentCulture = en;
            CultureInfo.CurrentUICulture = en;
            LocalizedStrings.Instance.SetCulture(en);

            var dto = new HouseRulesDto(
                QuietHoursStart: null,
                QuietHoursEnd: null,
                CurfewTime: null,
                GuestPolicy: GuestPolicy.Allowed,
                GuestPolicyNote: null,
                CookingPolicy: CookingPolicy.Allowed,
                ParkingAvailable: true,
                ParkingRules: null,
                PetsAllowed: false,
                SmokingAllowed: false,
                OtherRules: null,
                VersionNumber: 1,
                UpdatedAtUtc: new DateTime(2026, 12, 1, 8, 30, 0, DateTimeKind.Utc));

            var item = new HouseRuleVersionItemModel(dto);
            var englishSummary = item.SummaryText;

            var vi = CultureInfo.GetCultureInfo("vi-VN");
            CultureInfo.CurrentCulture = vi;
            CultureInfo.CurrentUICulture = vi;
            LocalizedStrings.Instance.SetCulture(vi);

            item.RefreshLocalizedText();

            Assert.That(item.SummaryText, Is.Not.EqualTo(englishSummary));
            Assert.That(item.SummaryText, Does.Contain(AppResources.GetString("HouseRule_Guests")));
            Assert.That(item.SummaryText, Does.Contain(AppResources.GetString("HouseRule_Pets")));
            Assert.That(item.SummaryText, Does.Contain(AppResources.GetString("HouseRule_Smoking")));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
            LocalizedStrings.Instance.SetCulture(previousCulture);
        }
    }
}
