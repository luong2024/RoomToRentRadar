namespace RoomToRentRadar.Pages.Controls.ListingEditor;

public partial class MapTouchGuard
{
    // RequestDisallowInterceptTouchEvent is forwarded from the surface up its native parent chain, so the
    // android.widget.ScrollView behind the Location step keeps the map's pan, pinch and drag gestures.
    partial void SetParentScrollLock(bool locked)
    {
        if (_surface?.Handler?.PlatformView is Android.Views.View platformView)
        {
            // ViewGroup forwards the request to its own parent, up to the ScrollView.
            platformView.Parent?.RequestDisallowInterceptTouchEvent(locked);
        }
    }
}
