using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadarUnitTests.Domain;

/// <summary>
/// US07 / T07.1 / BR-SRCH-08, BR-ALR-01, BR-ALR-04, BR-ALR-06: SavedSearch aggregate invariants,
/// state transitions, optimistic version increments, and daily push quota checks.
/// </summary>
[TestFixture]
public class SavedSearchTests
{
    private static readonly DateTime FixedNow = new(2026, 11, 20, 8, 0, 0, DateTimeKind.Utc);

    private static SavedSearchCriteria DefaultCriteria() =>
        new("ICTU", null, 2_500_000, null, null, new[] { RoomType.BoardingRoom }, 2.0, "distance", null);

    [Test]
    public void Create_ValidInputs_InitializesVersionAndTrimsName()
    {
        var savedSearch = SavedSearch.Create(
            "ss-1",
            "user-1",
            "  Near ICTU < 2.5M  ",
            DefaultCriteria(),
            AlertState.Active,
            FixedNow);

        Assert.Multiple(() =>
        {
            Assert.That(savedSearch.Name, Is.EqualTo("Near ICTU < 2.5M"));
            Assert.That(savedSearch.AlertState, Is.EqualTo(AlertState.Active));
            Assert.That(savedSearch.Version, Is.EqualTo(1));
            Assert.That(savedSearch.ConcurrencyToken, Is.EqualTo("1"));
        });
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("123456789012345678901234567890123456789012345678901")] // 51 chars
    public void Create_InvalidName_ThrowsDomainValidationException(string name)
    {
        Assert.Throws<DomainValidationException>(() =>
            SavedSearch.Create("ss-1", "user-1", name, DefaultCriteria(), AlertState.Active, FixedNow));
    }

    [Test]
    public void Create_InvalidAlertState_ThrowsDomainValidationException()
    {
        Assert.Throws<DomainValidationException>(() =>
            SavedSearch.Create("ss-1", "user-1", "Valid", DefaultCriteria(), (AlertState)99, FixedNow));
    }

    [Test]
    public void Update_ValidInputs_UpdatesCriteriaAndIncrementsVersion()
    {
        var savedSearch = SavedSearch.Create("ss-1", "user-1", "Old", DefaultCriteria(), AlertState.Off, FixedNow);
        var updatedCriteria = new SavedSearchCriteria("ICTU", 1_000_000, 3_000_000, null, null, null, null, "price_asc", null);
        var later = FixedNow.AddMinutes(10);

        savedSearch.Update("New Name", updatedCriteria, later);

        Assert.Multiple(() =>
        {
            Assert.That(savedSearch.Name, Is.EqualTo("New Name"));
            Assert.That(savedSearch.Criteria, Is.EqualTo(updatedCriteria));
            Assert.That(savedSearch.UpdatedAtUtc, Is.EqualTo(later));
            Assert.That(savedSearch.Version, Is.EqualTo(2));
            Assert.That(savedSearch.ConcurrencyToken, Is.EqualTo("2"));
        });
    }

    [Test]
    public void SetAlertState_ValidTransitions_UpdatesStateAndIncrementsVersion()
    {
        var savedSearch = SavedSearch.Create("ss-1", "user-1", "Near ICTU", DefaultCriteria(), AlertState.Active, FixedNow);

        savedSearch.SetAlertState(AlertState.Paused, FixedNow.AddMinutes(1));
        Assert.That(savedSearch.AlertState, Is.EqualTo(AlertState.Paused));
        Assert.That(savedSearch.Version, Is.EqualTo(2));

        savedSearch.SetAlertState(AlertState.Off, FixedNow.AddMinutes(2));
        Assert.That(savedSearch.AlertState, Is.EqualTo(AlertState.Off));
        Assert.That(savedSearch.Version, Is.EqualTo(3));
    }

    [Test]
    public void SetAlertState_UndefinedEnum_ThrowsDomainValidationException()
    {
        var savedSearch = SavedSearch.Create("ss-1", "user-1", "Near ICTU", DefaultCriteria(), AlertState.Active, FixedNow);

        Assert.Throws<DomainValidationException>(() =>
            savedSearch.SetAlertState((AlertState)123, FixedNow.AddMinutes(1)));
    }

    [TestCase(AlertState.Active, 0, true, true)]
    [TestCase(AlertState.Active, 2, true, true)]
    [TestCase(AlertState.Active, 3, true, false)] // BR-ALR-04 daily cap
    [TestCase(AlertState.Active, 0, false, false)] // BR-ALR-06 no device token
    [TestCase(AlertState.Paused, 0, true, false)]
    [TestCase(AlertState.Off, 0, true, false)]
    public void CanSendPushAlert_EnforcesStateTokenAndDailyCap(
        AlertState state,
        int pushesToday,
        bool hasDeviceToken,
        bool expected)
    {
        var savedSearch = SavedSearch.Create("ss-1", "user-1", "Near ICTU", DefaultCriteria(), state, FixedNow);

        Assert.That(savedSearch.CanSendPushAlert(pushesToday, hasDeviceToken), Is.EqualTo(expected));
    }

    [Test]
    public void GetAlertLocalDate_UsesAsiaHoChiMinhTimezone()
    {
        // 17:30 UTC is 00:30 the next day in UTC+7 (Asia/Ho_Chi_Minh).
        var utc = new DateTime(2026, 11, 30, 17, 30, 0, DateTimeKind.Utc);

        Assert.That(SavedSearch.GetAlertLocalDate(utc), Is.EqualTo("2026-12-01"));
    }
}
