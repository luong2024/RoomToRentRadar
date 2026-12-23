using Android.Gms.Maps;
using Android.Gms.Maps.Model;
using Microsoft.Maui.Maps.Handlers;

namespace RoomToRentRadar.Views.RoomListings;

/// <summary>
/// Android pin handler enabling native Google Maps marker dragging for <see cref="DraggableListingPin"/>.
/// </summary>
internal sealed class DraggableListingPinHandler : MapPinHandler
{
    protected override MarkerOptions CreatePlatformElement()
    {
        var marker = base.CreatePlatformElement();
        if (VirtualView is DraggableListingPin pin)
        {
            marker.Draggable(pin.IsDraggable);
        }

        return marker;
    }
}

/// <summary>
/// Android map handler subscribing to GoogleMap.MarkerDragEnd and forwarding coordinates to <see cref="DraggableListingMap"/>.
/// </summary>
internal sealed class DraggableListingMapHandler : MapHandler
{
    private GoogleMap? _googleMap;
    private MapReadyCallback? _callback;

    protected override void ConnectHandler(MapView platformView)
    {
        base.ConnectHandler(platformView);
        _callback = new MapReadyCallback(OnGoogleMapReady);
        platformView.GetMapAsync(_callback);
    }

    protected override void DisconnectHandler(MapView platformView)
    {
        if (_googleMap is not null)
        {
            _googleMap.MarkerDragEnd -= OnMarkerDragEnd;
            _googleMap = null;
        }

        _callback = null;
        base.DisconnectHandler(platformView);
    }

    private void OnGoogleMapReady(GoogleMap googleMap)
    {
        if (_googleMap is not null)
        {
            _googleMap.MarkerDragEnd -= OnMarkerDragEnd;
        }

        _googleMap = googleMap;
        _googleMap.MarkerDragEnd += OnMarkerDragEnd;
    }

    private void OnMarkerDragEnd(object? sender, GoogleMap.MarkerDragEndEventArgs e)
    {
        if (VirtualView is DraggableListingMap map && e.Marker?.Position is { } position)
        {
            map.RaisePinDragEnded(position.Latitude, position.Longitude);
        }
    }

    private sealed class MapReadyCallback(Action<GoogleMap> onReady) : Java.Lang.Object, IOnMapReadyCallback
    {
        public void OnMapReady(GoogleMap googleMap) => onReady(googleMap);
    }
}
