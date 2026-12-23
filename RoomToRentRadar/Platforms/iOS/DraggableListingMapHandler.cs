#if IOS || MACCATALYST
using MapKit;
using Microsoft.Maui.Maps.Handlers;
using Microsoft.Maui.Maps.Platform;

namespace RoomToRentRadar.Views.RoomListings;

/// <summary>
/// Apple MapKit handler enabling native pin drag-and-drop for <see cref="DraggableListingMap"/>.
/// </summary>
internal sealed class DraggableListingMapHandler : MapHandler
{
    protected override void ConnectHandler(MauiMKMapView platformView)
    {
        base.ConnectHandler(platformView);
        platformView.ChangedDragState += OnChangedDragState;
        platformView.GetViewForAnnotation = GetDraggableAnnotationView;
    }

    protected override void DisconnectHandler(MauiMKMapView platformView)
    {
        platformView.ChangedDragState -= OnChangedDragState;
        platformView.GetViewForAnnotation = null;
        base.DisconnectHandler(platformView);
    }

    private MKAnnotationView GetDraggableAnnotationView(MKMapView mapView, IMKAnnotation annotation)
    {
        var view = mapView.DequeueReusableAnnotation("DraggableListingPin")
                   ?? new MKMarkerAnnotationView(annotation, "DraggableListingPin");
        view.Annotation = annotation;
        view.Draggable = true;
        view.CanShowCallout = true;
        return view;
    }

    private void OnChangedDragState(object? sender, MKMapViewDragStateEventArgs e)
    {
        if (e.NewState == MKAnnotationViewDragState.Ending &&
            e.AnnotationView?.Annotation is { } annotation &&
            VirtualView is DraggableListingMap map)
        {
            var coordinate = annotation.Coordinate;
            map.RaisePinDragEnded(coordinate.Latitude, coordinate.Longitude);
        }
    }
}
#endif
