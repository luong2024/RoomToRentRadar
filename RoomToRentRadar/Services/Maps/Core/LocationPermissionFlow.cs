using RoomToRentRadar.Client.Adapters.Abstractions;

namespace RoomToRentRadar.Services.Maps.Core;

public readonly record struct LocationPermissionResult(
    bool IsGranted,
    bool ShouldOpenSettings,
    bool Cancelled = false);

public static class LocationPermissionFlow
{
    public const string LocationExplainedKey = "map.locationExplained";
    public const string LocationAskedKey = "map.locationAsked";

    public static void MarkExplained(IPreferencesStore preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        preferences.SetString(LocationExplainedKey, "1");
    }

    public static void MarkAsked(IPreferencesStore preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        preferences.SetString(LocationAskedKey, "1");
    }

    public static bool NeedsSettings(bool askedBefore, bool rationaleBefore, bool rationaleAfter) =>
        askedBefore && !rationaleBefore && !rationaleAfter;

    public static async Task<LocationPermissionResult> RequestAsync(
        ILocationService location,
        IPreferencesStore preferences,
        bool requirePrecise = false,
        Func<bool>? shouldContinue = null)
    {
        ArgumentNullException.ThrowIfNull(location);
        ArgumentNullException.ThrowIfNull(preferences);

        var askedBefore = preferences.GetString(LocationAskedKey) is not null;
        var rationaleBefore = location.ShouldShowRationale();
        MarkAsked(preferences);

        var requested = await location.RequestAsync();
        var granted = requirePrecise
            ? await location.IsPreciseGrantedAsync()
            : requested;

        if (shouldContinue is not null && !shouldContinue())
        {
            return new LocationPermissionResult(false, false, Cancelled: true);
        }

        if (granted)
        {
            return new LocationPermissionResult(true, false);
        }

        var shouldOpenSettings = NeedsSettings(askedBefore, rationaleBefore, location.ShouldShowRationale());
        return new LocationPermissionResult(false, shouldOpenSettings);
    }
}
