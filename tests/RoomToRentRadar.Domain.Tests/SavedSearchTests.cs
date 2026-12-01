using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Domain.Tests;

[TestFixture]
public class SavedSearchTests
{
    private static readonly DateTimeOffset FixedNowUtc = new(2026, 11, 25, 10, 0, 0, TimeSpan.Zero); // 17:00 ICT
    private readonly SavedSearchAlertEvaluator _evaluator = new();

    [Test]
    public void CriteriaCreate_WhenNoFiltersProvided_ShouldThrowInvalidSavedSearchException()
    {
        Assert.Throws<InvalidSavedSearchException>(() => SavedSearchCriteria.Create());
    }

    [Test]
    public void CriteriaCreate_WhenMinPriceExceedsMaxPrice_ShouldThrowInvalidSavedSearchException()
    {
        Assert.Throws<InvalidSavedSearchException>(() =>
            SavedSearchCriteria.Create(minPrice: 3_000_000m, maxPrice: 2_000_000m));
    }

    [Test]
    public void CriteriaCreate_WhenRadiusProvidedWithoutCenter_ShouldThrowInvalidSavedSearchException()
    {
        Assert.Throws<InvalidSavedSearchException>(() =>
            SavedSearchCriteria.Create(radiusInKm: 2.0));
    }

    [Test]
    public void CriteriaCreate_WhenValidFilterAndAmenities_ShouldNormalizeAndDeduplicate()
    {
        var criteria = SavedSearchCriteria.Create(
            minPrice: 1_000_000m,
            maxPrice: 2_500_000m,
            roomType: "  BoardingRoom  ",
            keyword: "  ICTU  ",
            amenities: ["Wifi", "wifi", "  AC ", ""]);

        Assert.Multiple(() =>
        {
            Assert.That(criteria.RoomType, Is.EqualTo("BoardingRoom"));
            Assert.That(criteria.Keyword, Is.EqualTo("ICTU"));
            Assert.That(criteria.Amenities, Is.EqualTo(new[] { "Wifi", "AC" }));
            Assert.That(criteria.Amenities, Is.Not.InstanceOf<List<string>>());
            Assert.Throws<NotSupportedException>(() => ((ICollection<string>)criteria.Amenities).Add("Tampered"));
        });
    }

    [Test]
    public void Evaluator_MatchesAmenitiesByPartialCaseInsensitiveMatch_ParityWithUS04()
    {
        var criteria = SavedSearchCriteria.Create(amenities: ["wifi", "water"]);
        var search = SavedSearch.Create(Guid.NewGuid(), "Amenity Parity", criteria, alertEnabled: true, nowUtc: FixedNowUtc);
        var room = CreateMatchingRoom();
        room.Amenities = ["High-speed Wifi", "Hot Water Heater"];

        var result = _evaluator.Evaluate(search, room, FixedNowUtc);
        Assert.That(result.IsEligible, Is.True);
    }

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(4)]
    public void AlertRuleCreate_WhenDailyLimitOutOfRange_ShouldThrowInvalidSavedSearchException(int invalidLimit)
    {
        Assert.Throws<InvalidSavedSearchException>(() => AlertRule.Create(isEnabled: true, dailyLimit: invalidLimit));
    }

    [Test]
    public void AlertRule_AC4_EnforcesMaxThreeAlertsPerDayAndResetsAtVietnamMidnight()
    {
        // 2026-11-25 16:55 UTC == 2026-11-25 23:55 ICT
        var beforeVietnamMidnight = new DateTimeOffset(2026, 11, 25, 16, 55, 0, TimeSpan.Zero);
        // 2026-11-25 17:05 UTC == 2026-11-26 00:05 ICT (still Nov 25 in UTC, but Nov 26 in Vietnam!)
        var afterVietnamMidnight = new DateTimeOffset(2026, 11, 25, 17, 5, 0, TimeSpan.Zero);

        var rule = AlertRule.Create(isEnabled: true, dailyLimit: 3);

        rule = rule.RecordAlertSent(beforeVietnamMidnight);
        rule = rule.RecordAlertSent(beforeVietnamMidnight.AddMinutes(1));
        rule = rule.RecordAlertSent(beforeVietnamMidnight.AddMinutes(2));

        Assert.Multiple(() =>
        {
            Assert.That(rule.GetAlertsSentToday(beforeVietnamMidnight), Is.EqualTo(3));
            Assert.That(rule.GetRemainingAlertsToday(beforeVietnamMidnight), Is.EqualTo(0));
            Assert.That(rule.CanSendAlert(beforeVietnamMidnight), Is.False);
        });

        Assert.Throws<AlertDailyLimitExceededException>(() => rule.RecordAlertSent(beforeVietnamMidnight.AddMinutes(3)));

        // After Vietnam midnight (still same UTC date), daily quota resets!
        Assert.Multiple(() =>
        {
            Assert.That(rule.GetAlertsSentToday(afterVietnamMidnight), Is.EqualTo(0));
            Assert.That(rule.GetRemainingAlertsToday(afterVietnamMidnight), Is.EqualTo(3));
            Assert.That(rule.CanSendAlert(afterVietnamMidnight), Is.True);
        });
    }

    [Test]
    public void SavedSearch_AC3_PauseResumeAndDisableTransitions_ShouldWorkCorrectly()
    {
        var search = SavedSearch.Create(
            Guid.NewGuid(),
            "Near ICTU",
            SavedSearchCriteria.Create(maxPrice: 2_000_000m),
            alertEnabled: true,
            nowUtc: FixedNowUtc);

        Assert.That(search.AlertRule.Status, Is.EqualTo(SavedSearchAlertStatus.Active));

        search.PauseAlerts(FixedNowUtc.AddMinutes(5));
        Assert.Multiple(() =>
        {
            Assert.That(search.AlertRule.Status, Is.EqualTo(SavedSearchAlertStatus.Paused));
            Assert.That(search.AlertRule.PausedAtUtc, Is.EqualTo(FixedNowUtc.AddMinutes(5)));
            Assert.That(search.AlertRule.CanSendAlert(FixedNowUtc.AddMinutes(6)), Is.False);
        });

        search.ResumeAlerts(FixedNowUtc.AddMinutes(10));
        Assert.Multiple(() =>
        {
            Assert.That(search.AlertRule.Status, Is.EqualTo(SavedSearchAlertStatus.Active));
            Assert.That(search.AlertRule.PausedAtUtc, Is.Null);
            Assert.That(search.AlertRule.CanSendAlert(FixedNowUtc.AddMinutes(11)), Is.True);
        });

        search.DisableAlerts(FixedNowUtc.AddMinutes(15));
        Assert.That(search.AlertRule.Status, Is.EqualTo(SavedSearchAlertStatus.Disabled));

        Assert.Throws<InvalidSavedSearchException>(() => search.PauseAlerts(FixedNowUtc.AddMinutes(20)));
    }

    [Test]
    public void Evaluator_WhenRoomMatchesAllCriteria_ShouldReturnEligible()
    {
        var criteria = SavedSearchCriteria.Create(
            minPrice: 1_000_000m,
            maxPrice: 2_000_000m,
            minArea: 18,
            maxArea: 30,
            roomType: "BoardingRoom",
            keyword: "ICTU",
            centerLocation: new GeoLocation(21.5852, 105.8074),
            radiusInKm: 1.5,
            amenities: ["Wifi", "AC"]);

        var search = SavedSearch.Create(Guid.NewGuid(), "Budget ICTU", criteria, alertEnabled: true, nowUtc: FixedNowUtc);
        var room = CreateMatchingRoom();

        var result = _evaluator.Evaluate(search, room, FixedNowUtc);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsEligible, Is.True);
            Assert.That(result.Outcome, Is.EqualTo(AlertEvaluationOutcome.Eligible));
        });
    }

    [Test]
    public void Evaluator_WhenRoomIsNotVerifiedOrNotAvailable_ShouldRejectAsNotDisplayable()
    {
        var search = SavedSearch.Create(
            Guid.NewGuid(),
            "Any affordable",
            SavedSearchCriteria.Create(maxPrice: 3_000_000m),
            alertEnabled: true,
            nowUtc: FixedNowUtc);

        var unverifiedRoom = CreateMatchingRoom();
        unverifiedRoom.IsVerified = false;

        var result = _evaluator.Evaluate(search, unverifiedRoom, FixedNowUtc);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsEligible, Is.False);
            Assert.That(result.Outcome, Is.EqualTo(AlertEvaluationOutcome.ListingNotDisplayable));
        });
    }

    [Test]
    public void Evaluator_WhenPolygonCriteriaUsed_ShouldMatchInsideAndRejectOutside()
    {
        var polygon = new GeoPolygon(
        [
            new GeoLocation(21.5800, 105.8000),
            new GeoLocation(21.5800, 105.8150),
            new GeoLocation(21.5920, 105.8150),
            new GeoLocation(21.5920, 105.8000)
        ]);

        var search = SavedSearch.Create(
            Guid.NewGuid(),
            "ICTU Drawn Area",
            SavedSearchCriteria.Create(areaPolygon: polygon),
            alertEnabled: true,
            nowUtc: FixedNowUtc);

        var insideRoom = CreateMatchingRoom(); // 21.5865, 105.8080
        var outsideRoom = CreateMatchingRoom();
        outsideRoom.Latitude = 21.6200;
        outsideRoom.Longitude = 105.8500;

        Assert.Multiple(() =>
        {
            Assert.That(_evaluator.Evaluate(search, insideRoom, FixedNowUtc).IsEligible, Is.True);
            Assert.That(_evaluator.Evaluate(search, outsideRoom, FixedNowUtc).Outcome, Is.EqualTo(AlertEvaluationOutcome.CriteriaNotMatched));
        });
    }

    [Test]
    public void Evaluator_WhenLandlordOwnsRoom_ShouldRejectAsSelfOwned()
    {
        var landlordId = Guid.NewGuid();
        var search = SavedSearch.Create(
            landlordId,
            "My Area",
            SavedSearchCriteria.Create(maxPrice: 3_000_000m),
            alertEnabled: true,
            nowUtc: FixedNowUtc);

        var room = CreateMatchingRoom();
        room.LandlordId = landlordId;

        var result = _evaluator.Evaluate(search, room, FixedNowUtc);
        Assert.That(result.Outcome, Is.EqualTo(AlertEvaluationOutcome.SelfOwnedListing));
    }

    private static Room CreateMatchingRoom() => new()
    {
        Id = "room-ictu-001",
        Title = "Private room near ICTU Gate",
        Description = "Quiet student room with balcony",
        Price = 1_800_000m,
        Area = 22.0,
        RoomType = "BoardingRoom",
        Address = "Alley 89 Z115, Thai Nguyen",
        IsVerified = true,
        Status = Domain.Entities.RoomStatus.Available,
        Amenities = ["Wifi", "AC", "Parking"],
        Latitude = 21.5865,
        Longitude = 105.8080,
        LandlordId = Guid.NewGuid(),
        CreatedAt = FixedNowUtc.UtcDateTime
    };
}
