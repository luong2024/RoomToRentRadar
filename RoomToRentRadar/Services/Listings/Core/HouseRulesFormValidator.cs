using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Services.Listings.Core;

/// <summary>Field keys for client-side house-rules validation, aligned with request properties.</summary>
public static class HouseRulesFormFields
{
    public const string QuietHoursStart = "quietHoursStart";
    public const string QuietHoursEnd = "quietHoursEnd";
    public const string CurfewTime = "curfewTime";
    public const string GuestPolicy = "guestPolicy";
    public const string GuestPolicyNote = "guestPolicyNote";
    public const string CookingPolicy = "cookingPolicy";
    public const string ParkingRules = "parkingRules";
    public const string OtherRules = "otherRules";
}

/// <summary>Field → resource key validation errors for <see cref="HouseRulesFormValidator"/>.</summary>
public sealed class HouseRulesValidationResult
{
    public static HouseRulesValidationResult Valid { get; } = new(new Dictionary<string, string>());

    public HouseRulesValidationResult(IReadOnlyDictionary<string, string> errors)
    {
        Errors = errors;
    }

    public IReadOnlyDictionary<string, string> Errors { get; }

    public bool IsValid => Errors.Count == 0;

    public string? GetError(string field) => Errors.TryGetValue(field, out var errorKey) ? errorKey : null;
}

/// <summary>
/// Client-side rules for SCR-LL-03, mirrored 1:1 from <see cref="HouseRuleVersion"/> (BR-HR-01).
/// Returns resource keys so the PageModel only localizes.
/// </summary>
public static class HouseRulesFormValidator
{
    public static HouseRulesValidationResult Validate(HouseRulesFormState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        var errors = new Dictionary<string, string>(StringComparer.Ordinal);

        if (!Enum.IsDefined(state.GuestPolicy))
        {
            errors[HouseRulesFormFields.GuestPolicy] = "HouseRulesEditor_Err_GuestPolicyInvalid";
        }

        if (!Enum.IsDefined(state.CookingPolicy))
        {
            errors[HouseRulesFormFields.CookingPolicy] = "HouseRulesEditor_Err_CookingPolicyInvalid";
        }

        if (state.HasQuietHours)
        {
            if (!IsValidTimeOfDay(state.QuietHoursStart))
            {
                errors[HouseRulesFormFields.QuietHoursStart] = "HouseRulesEditor_Err_TimeInvalid";
            }

            if (!IsValidTimeOfDay(state.QuietHoursEnd))
            {
                errors[HouseRulesFormFields.QuietHoursEnd] = "HouseRulesEditor_Err_TimeInvalid";
            }
        }

        if (state.HasCurfew && !IsValidTimeOfDay(state.CurfewTime))
        {
            errors[HouseRulesFormFields.CurfewTime] = "HouseRulesEditor_Err_TimeInvalid";
        }

        if (TrimmedLength(state.GuestPolicyNote) > HouseRuleVersion.GuestPolicyNoteMaxLength)
        {
            errors[HouseRulesFormFields.GuestPolicyNote] = "HouseRulesEditor_Err_GuestNoteTooLong";
        }

        if (TrimmedLength(state.ParkingRules) > HouseRuleVersion.ParkingRulesMaxLength)
        {
            errors[HouseRulesFormFields.ParkingRules] = "HouseRulesEditor_Err_ParkingRulesTooLong";
        }

        if (TrimmedLength(state.OtherRules) > HouseRuleVersion.OtherRulesMaxLength)
        {
            errors[HouseRulesFormFields.OtherRules] = "HouseRulesEditor_Err_OtherRulesTooLong";
        }

        return errors.Count == 0 ? HouseRulesValidationResult.Valid : new HouseRulesValidationResult(errors);
    }

    private static bool IsValidTimeOfDay(TimeSpan value) =>
        value >= TimeSpan.Zero && value < TimeSpan.FromDays(1);

    private static int TrimmedLength(string? value) =>
        string.IsNullOrWhiteSpace(value) ? 0 : value.Trim().Length;
}
