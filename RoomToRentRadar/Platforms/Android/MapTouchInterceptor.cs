namespace RoomToRentRadar;

/// <summary>
/// ADR-014: a ScrollView takes over a touch as soon as it moves up or down. Asking the parents not to
/// intercept leaves a map or pin drag with the map. Android forgets the request when the finger lifts.
/// </summary>
internal static class MapTouchInterceptor
{
    public static void KeepTouch(global::Android.Views.View? map) => map?.Parent?.RequestDisallowInterceptTouchEvent(true);
}
