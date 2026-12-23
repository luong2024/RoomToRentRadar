using Microsoft.Maui.Controls.Maps;
using RoomToRentRadar.Models.MapSearch;
using RoomToRentRadar.Models.RoomListings;
using Map = Microsoft.Maui.Controls.Maps.Map;

namespace RoomToRentRadar.Views.RoomListings;

/// <summary>
/// Listing location pin supporting native drag-and-drop placement on supported platforms.
/// </summary>
public sealed class DraggableListingPin : Pin
{
    public bool IsDraggable { get; set; } = true;
}

/// <summary>
/// Map control extension that forwards native marker drag-end events to the ViewModel layer.
/// </summary>
public sealed class DraggableListingMap : Map
{
    public event EventHandler<GeoCoordinate>? PinDragEnded;

    internal void RaisePinDragEnded(double latitude, double longitude)
    {
        var coordinate = new GeoCoordinate(latitude, longitude);
        if (ListingLocation.IsValid(coordinate))
        {
            PinDragEnded?.Invoke(this, coordinate);
        }
    }
}
