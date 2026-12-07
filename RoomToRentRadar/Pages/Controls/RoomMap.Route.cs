using System.Windows.Input;
using Mapsui;
using Mapsui.Layers;
using Mapsui.Styles;
using NetTopologySuite.Geometries;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Services.Maps.Core;
using MapBrush = Mapsui.Styles.Brush;
using MapColor = Mapsui.Styles.Color;
using MapImage = Mapsui.Styles.Image;

namespace RoomToRentRadar.Pages.Controls;

// The route of SCR-MAP-02: the line, the part already travelled, the heading arrow, and the notice
// that the user moved the map themselves.
public sealed partial class RoomMap
{
    public static readonly BindableProperty UserMoveCommandProperty = BindableProperty.Create(
        nameof(UserMoveCommand), typeof(ICommand), typeof(RoomMap));

    private readonly MemoryLayer _routeLayer = new("route") { Style = null };
    // True while this control moves the camera, so that its own moves are not taken for the user's.
    private bool _movingCamera;
    private Viewport? _lastViewport;

    /// <summary>Executed when the user drags or zooms the map.</summary>
    public ICommand? UserMoveCommand
    {
        get => (ICommand?)GetValue(UserMoveCommandProperty);
        set => SetValue(UserMoveCommandProperty, value);
    }

    // Mapsui raises one event for gestures, camera moves and size changes alike.
    private void NoticeUserMove()
    {
        var current = _control.Map.Navigator.Viewport;
        var previous = _lastViewport;
        _lastViewport = current;

        // Only a route is followed, so only then does anyone need to know. A changed size is a layout
        // change, not a gesture.
        if (_movingCamera || Scene?.Route is not { IsNavigating: true, FollowUser: true } ||
            previous is not { } last || last.Width != current.Width || last.Height != current.Height ||
            (last.CenterX == current.CenterX && last.CenterY == current.CenterY &&
             last.Resolution == current.Resolution))
        {
            return;
        }

        Dispatcher.Dispatch(() => UserMoveCommand?.Execute(null));
    }

    private void DrawRoute()
    {
        var route = (Scene ?? MapScene.Empty).Route;
        _routeLayer.Features = route is null ? [] : RouteFeatures(route).ToArray();
        _routeLayer.DataHasChanged();

        // The directions panel shows its own, longer credit above its sheet (ADR-007).
        _tiles.Attribution.Enabled = route is null;
    }

    private static IEnumerable<IFeature> RouteFeatures(MapRouteScene route)
    {
        if (route.Path.Count < 2)
        {
            yield break;
        }

        var ocean = Token("Ocean600", "#256D85");
        if (route.IsFallback)
        {
            // A straight line, dashed so that it is not taken for a road.
            yield return Line(route.Path, new Pen(ocean, 3) { PenStyle = PenStyle.Dash });
            yield break;
        }

        var travelled = new List<GeoPoint>();
        IReadOnlyList<GeoPoint> ahead = route.Path;
        if (route.IsNavigating && route.TraversedSplitPoint is { } split)
        {
            var segment = Math.Clamp(route.TraversedSegmentIndex, 0, route.Path.Count - 2);
            travelled = [.. route.Path.Take(segment + 1), split];
            ahead = [split, .. route.Path.Skip(segment + 1)];
        }

        if (travelled.Count >= 2)
        {
            yield return Line(travelled, new Pen(Token("Slate400", "#94A3B8"), 6));
        }

        yield return Line(ahead, new Pen(MapColor.White, 10));
        yield return Line(ahead, new Pen(ocean, 6));
    }

    private static IFeature Line(IReadOnlyList<GeoPoint> points, Pen pen)
    {
        var coordinates = points.Select(p =>
        {
            var world = ToWorld(p);
            return new Coordinate(world.X, world.Y);
        }).ToArray();
        pen.PenStrokeCap = PenStrokeCap.Round;
        pen.StrokeJoin = StrokeJoin.Round;
        return Shape(new GeometryFactory().CreateLineString(coordinates), Stroke(pen));
    }

    // The user while guidance runs: an arrow pointing the way they are going.
    private static IFeature HeadingArrow(GeoPoint position, double? headingDegrees) => Shape(
        new GeometryFactory().CreatePoint(new Coordinate(ToWorld(position).X, ToWorld(position).Y)),
        new ImageStyle
        {
            Image = new MapImage { Source = "svg-content://" + HeadingArrowSvg },
            SymbolRotation = headingDegrees ?? 0
        });

    // The navigation marker of the approved design: an ocean arrow on a soft round halo.
    private const string HeadingArrowSvg =
        "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"44\" height=\"44\" viewBox=\"0 0 44 44\">" +
        "<circle cx=\"22\" cy=\"22\" r=\"21\" fill=\"#256D85\" fill-opacity=\"0.18\"/>" +
        "<path d=\"M22 9 L32 33 L22 27.5 L12 33 Z\" fill=\"#256D85\" stroke=\"#FFFFFF\" stroke-width=\"2.5\" " +
        "stroke-linejoin=\"round\"/></svg>";
}
