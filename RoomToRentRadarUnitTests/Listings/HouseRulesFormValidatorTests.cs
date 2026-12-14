using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Services.Listings.Core;

namespace RoomToRentRadarUnitTests.Listings;

[TestFixture]
public sealed class HouseRulesFormValidatorTests
{
    [Test]
    public void Validate_NullState_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => HouseRulesFormValidator.Validate(null!));
    }

    [Test]
    public void Validate_DefaultValidState_ReturnsValid()
    {
        var state = new HouseRulesFormState();

        var result = HouseRulesFormValidator.Validate(state);

        Assert.That(result.IsValid, Is.True);
        Assert.That(result.Errors, Is.Empty);
    }

    [Test]
    public void Validate_MaxBoundaryLengths_ReturnsValid()
    {
        var state = new HouseRulesFormState
        {
            HasQuietHours = true,
            QuietHoursStart = new TimeSpan(22, 0, 0),
            QuietHoursEnd = new TimeSpan(6, 0, 0),
            HasCurfew = true,
            CurfewTime = new TimeSpan(23, 30, 0),
            GuestPolicy = GuestPolicy.DaytimeOnly,
            GuestPolicyNote = $"  {new string('a', HouseRuleVersion.GuestPolicyNoteMaxLength)}  ",
            CookingPolicy = CookingPolicy.SharedKitchenOnly,
            ParkingAvailable = true,
            ParkingRules = $"  {new string('b', HouseRuleVersion.ParkingRulesMaxLength)}  ",
            OtherRules = $"  {new string('c', HouseRuleVersion.OtherRulesMaxLength)}  "
        };

        var result = HouseRulesFormValidator.Validate(state);

        Assert.That(result.IsValid, Is.True);
    }

    [Test]
    public void Validate_GuestPolicyNoteExceedsMaxLength_ReturnsErrorKey()
    {
        var state = new HouseRulesFormState
        {
            GuestPolicyNote = new string('x', HouseRuleVersion.GuestPolicyNoteMaxLength + 1)
        };

        var result = HouseRulesFormValidator.Validate(state);

        Assert.That(result.IsValid, Is.False);
        Assert.That(result.GetError(HouseRulesFormFields.GuestPolicyNote), Is.EqualTo("HouseRulesEditor_Err_GuestNoteTooLong"));
    }

    [Test]
    public void Validate_ParkingRulesExceedsMaxLength_ReturnsErrorKey()
    {
        var state = new HouseRulesFormState
        {
            ParkingRules = new string('x', HouseRuleVersion.ParkingRulesMaxLength + 1)
        };

        var result = HouseRulesFormValidator.Validate(state);

        Assert.That(result.IsValid, Is.False);
        Assert.That(result.GetError(HouseRulesFormFields.ParkingRules), Is.EqualTo("HouseRulesEditor_Err_ParkingRulesTooLong"));
    }

    [Test]
    public void Validate_OtherRulesExceedsMaxLength_ReturnsErrorKey()
    {
        var state = new HouseRulesFormState
        {
            OtherRules = new string('x', HouseRuleVersion.OtherRulesMaxLength + 1)
        };

        var result = HouseRulesFormValidator.Validate(state);

        Assert.That(result.IsValid, Is.False);
        Assert.That(result.GetError(HouseRulesFormFields.OtherRules), Is.EqualTo("HouseRulesEditor_Err_OtherRulesTooLong"));
    }

    [Test]
    public void Validate_UnrecognizedGuestPolicy_ReturnsErrorKey()
    {
        var state = new HouseRulesFormState
        {
            GuestPolicy = (GuestPolicy)999
        };

        var result = HouseRulesFormValidator.Validate(state);

        Assert.That(result.IsValid, Is.False);
        Assert.That(result.GetError(HouseRulesFormFields.GuestPolicy), Is.EqualTo("HouseRulesEditor_Err_GuestPolicyInvalid"));
    }

    [Test]
    public void Validate_UnrecognizedCookingPolicy_ReturnsErrorKey()
    {
        var state = new HouseRulesFormState
        {
            CookingPolicy = (CookingPolicy)999
        };

        var result = HouseRulesFormValidator.Validate(state);

        Assert.That(result.IsValid, Is.False);
        Assert.That(result.GetError(HouseRulesFormFields.CookingPolicy), Is.EqualTo("HouseRulesEditor_Err_CookingPolicyInvalid"));
    }

    [Test]
    public void Validate_InvalidQuietHoursOrCurfew_ReturnsErrorKey()
    {
        var state = new HouseRulesFormState
        {
            HasQuietHours = true,
            QuietHoursStart = TimeSpan.FromHours(-1),
            QuietHoursEnd = TimeSpan.FromHours(24),
            HasCurfew = true,
            CurfewTime = TimeSpan.FromDays(1)
        };

        var result = HouseRulesFormValidator.Validate(state);

        Assert.That(result.IsValid, Is.False);
        Assert.That(result.GetError(HouseRulesFormFields.QuietHoursStart), Is.EqualTo("HouseRulesEditor_Err_TimeInvalid"));
        Assert.That(result.GetError(HouseRulesFormFields.QuietHoursEnd), Is.EqualTo("HouseRulesEditor_Err_TimeInvalid"));
        Assert.That(result.GetError(HouseRulesFormFields.CurfewTime), Is.EqualTo("HouseRulesEditor_Err_TimeInvalid"));
    }
}
