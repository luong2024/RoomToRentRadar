using System.Collections.Concurrent;
using System.Globalization;
using System.Windows.Input;
using Mapsui;
using Mapsui.Extensions;
using Mapsui.Layers;
using Mapsui.Projections;
using Mapsui.Rendering;
using Mapsui.Rendering.Skia;
using Mapsui.Rendering.Skia.SkiaStyles;
using Mapsui.Styles;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Services.Maps.Core;
using SkiaSharp;

namespace RoomToRentRadar.Pages.Controls;

// The price pins of SCR-MAP-01 (design card "MapPin"). Pins that would overlap share a count bubble.
public sealed partial class RoomMap
{
    public static readonly BindableProperty PinCommandProperty = BindableProperty.Create(
        nameof(PinCommand), typeof(ICommand), typeof(RoomMap));

    private const string ClusterKey = "cluster";

    // Zoom changes smaller than this do not move any pin into or out of a group.
    private const double RegroupZoomShare = 0.02;

    private MemoryLayer _pinLayer = null!;
    private double _groupedMetersPerDip;

    static RoomMap() => MapRenderer.RegisterStyleRenderer(typeof(RoomPinStyle), new RoomPinRenderer());

    /// <summary>Executed with the <see cref="PinCluster"/> that was tapped.</summary>
    public ICommand? PinCommand
    {
        get => (ICommand?)GetValue(PinCommandProperty);
        set => SetValue(PinCommandProperty, value);
    }

    private bool TryTapPin(MapEventArgs e)
    {
        if (e.GetMapInfo([_pinLayer]).Feature?[ClusterKey] is not PinCluster cluster)
        {
            return false;
        }

        PinCommand?.Execute(cluster);
        return true;
    }

    private void DrawPins()
    {
        var scene = Scene ?? MapScene.Empty;
        if (_gestures.Target == DragTarget.DroppedPin && (!scene.CanDragDroppedPin || scene.DroppedPin is null))
        {
            DropHeld();
        }

        // The house pin follows the finger until the page answers with the new scene.
        if (_held is { Target: DragTarget.DroppedPin } held && scene.DroppedPin is { } moving)
        {
            scene = scene with { DroppedPin = moving with { Position = held.Position } };
        }

        _groupedMetersPerDip = MetersPerDip();
        // Directions show their destination only, whatever the search underneath holds. An area being
        // reshaped shows no pins, so none gets between the finger and a point.
        if (scene.Route is { } route)
        {
            _pinLayer.Features =
                [PinFeature(new PinCluster([new MapPin(string.Empty, route.Destination, route.DestinationLabel)], true))];
        }
        else
        {
            var features = PinClusterer
                .Group(scene.IsEditingArea ? [] : scene.Pins, _groupedMetersPerDip, scene.SelectedRoomId)
                .Select(PinFeature)
                .ToList();
            if (scene.DroppedPin is { } dropped)
            {
                features.Add(DroppedPinFeature(dropped));
            }

            _pinLayer.Features = features;
        }

        _pinLayer.DataHasChanged();
    }

    // The house pin of SCR-LL-02 (design card ListingLocation): a teal label pin with a navy edge.
    private static IFeature DroppedPinFeature(MapMarker dropped)
    {
        var feature = new PointFeature(ToWorld(dropped.Position));
        feature.Styles.Add(new RoomPinStyle { Label = dropped.Label, Kind = PinKind.Dropped });
        return feature;
    }

    private void RegroupPinsAfterZoom()
    {
        var current = MetersPerDip();
        if (_released || Scene is not { Pins.Count: > 1 } || current <= 0 ||
            Math.Abs(current - _groupedMetersPerDip) <= RegroupZoomShare * _groupedMetersPerDip)
        {
            return;
        }

        DrawPins();
        _control.Map.RefreshGraphics();
    }

    // Zero until the map has a size, so nothing is grouped on a guessed zoom.
    private double MetersPerDip()
    {
        var viewport = _control.Map.Navigator.Viewport;
        if (viewport.Width <= 0 || viewport.Resolution <= 0)
        {
            return 0;
        }

        var (_, latitude) = SphericalMercator.ToLonLat(viewport.CenterX, viewport.CenterY);
        return viewport.Resolution * Math.Cos(latitude * Math.PI / 180.0);
    }

    private static IFeature PinFeature(PinCluster cluster)
    {
        var feature = new PointFeature(ToWorld(cluster.Position));
        feature[ClusterKey] = cluster;
        feature.Styles.Add(new RoomPinStyle
        {
            Label = cluster.Count == 1
                ? cluster.Pins[0].Label
                : cluster.Count.ToString(CultureInfo.CurrentCulture),
            Kind = cluster.IsSelected ? PinKind.Selected : cluster.Count == 1 ? PinKind.Room : PinKind.Group,
            RatingTier = cluster.Count == 1 ? cluster.Pins[0].RatingTier : RatingTier.Unrated
        });
        return feature;
    }

    private enum PinKind
    {
        Room,
        Selected,
        Group,
        Dropped
    }

    private sealed class RoomPinStyle : BaseStyle
    {
        public required string Label { get; init; }

        public required PinKind Kind { get; init; }

        public RatingTier RatingTier { get; init; } = RatingTier.Unrated;
    }

    private sealed class RoomPinRenderer : ISkiaStyleRenderer
    {
        private const float Tail = 6;
        private const float GroupRadius = 18;

        // Labels are prices and counts, so a long session sees many; each shape holds native memory.
        private const int ShapeCapacity = 256;

        private readonly BoundedResourceCache<(string Label, PinKind Kind), SKPath> _bodies = new(ShapeCapacity);
        private readonly ConcurrentDictionary<RatingTier, PinLook> _roomLooks = new();
        private readonly Lazy<SKTypeface> _typeface = new(() => SKTypeface.FromFamilyName(null, SKFontStyle.Bold));
        private readonly Lazy<PinLook> _selected;
        private readonly Lazy<PinLook> _group;
        private readonly Lazy<PinLook> _dropped;
        private readonly SKPaint _shadow = new() { IsAntialias = true, Color = new SKColor(15, 23, 42, 40) };

        public RoomPinRenderer()
        {
            // Created on first draw, when the app's colour tokens are loaded.
            _selected = new(() => new PinLook(
                Font(15), 34, 12, Paint("Navy700", "#163A5F"), Line("Teal400", "#5CE1D6", 2), Paint("White", "#FFFFFF")));
            _group = new(() => new PinLook(
                Font(14), GroupRadius * 2, 0, Paint("Navy700", "#163A5F"), Line("White", "#FFFFFF", 3), Paint("White", "#FFFFFF")));
            _dropped = new(() => new PinLook(
                Font(13), 32, 11, Paint("ActionAccentLight", "#C24A28"), Line("ActionPrimaryLight", "#134E4A", 2), Paint("TextInverseLight", "#FFFFFF")));
        }

        private PinLook GetRoomLook(RatingTier tier) => _roomLooks.GetOrAdd(tier, t =>
        {
            var s = PinSentimentStyleMapper.GetStyle(t);
            var outlineWidth = t == RatingTier.Unrated ? 1f : 1.5f;
            return new PinLook(
                Font(13),
                30,
                10,
                Paint(s.FillToken, s.FillFallbackHex),
                Line(s.OutlineToken, s.OutlineFallbackHex, outlineWidth),
                Paint(s.TextToken, s.TextFallbackHex));
        });

        public bool Draw(SKCanvas canvas, Viewport viewport, ILayer layer, IFeature feature, IStyle style,
            RenderService renderService, long iteration)
        {
            if (feature is not PointFeature point || style is not RoomPinStyle pin)
            {
                return false;
            }

            var look = pin.Kind switch
            {
                PinKind.Selected => _selected.Value,
                PinKind.Dropped => _dropped.Value,
                PinKind.Group => _group.Value,
                _ => GetRoomLook(pin.RatingTier)
            };
            var (x, y) = viewport.WorldToScreenXY(point.Point.X, point.Point.Y);
            // A price pin points at the room with its tail; a bubble sits on the spot itself.
            var textMiddle = pin.Kind == PinKind.Group ? 0 : -Tail - look.Height / 2;

            canvas.Save();
            canvas.Translate((float)x, (float)y);
            _bodies.Use((pin.Label, pin.Kind), key => Body(key.Label, key.Kind, look), body =>
            {
                canvas.Save();
                canvas.Translate(0, 1.5f);
                canvas.DrawPath(body, _shadow);
                canvas.Restore();
                canvas.DrawPath(body, look.Fill);
                canvas.DrawPath(body, look.Outline);
            });
            var metrics = look.Font.Metrics;
            canvas.DrawText(pin.Label, 0, textMiddle - (metrics.Ascent + metrics.Descent) / 2,
                SKTextAlign.Center, look.Font, look.Text);
            canvas.Restore();
            return true;
        }

        private static SKPath Body(string label, PinKind kind, PinLook look)
        {
            var path = new SKPath();
            if (kind == PinKind.Group)
            {
                path.AddCircle(0, 0, GroupRadius);
                return path;
            }

            var width = Math.Max(look.Font.MeasureText(label) + look.Padding * 2, look.Height);
            using var pill = new SKPath();
            pill.AddRoundRect(
                new SKRect(-width / 2, -Tail - look.Height, width / 2, -Tail), look.Height / 2, look.Height / 2);
            using var tail = new SKPath();
            tail.MoveTo(-Tail, -Tail - 1);
            tail.LineTo(0, 0);
            tail.LineTo(Tail, -Tail - 1);
            tail.Close();
            pill.Op(tail, SKPathOp.Union, path);
            return path;
        }

        private SKFont Font(float size) => new(_typeface.Value, size);

        private static SKPaint Paint(string token, string fallback) =>
            new() { IsAntialias = true, Color = SkiaColor(token, fallback) };

        private static SKPaint Line(string token, string fallback, float width) => new()
        {
            IsAntialias = true,
            Color = SkiaColor(token, fallback),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = width
        };

        private static SKColor SkiaColor(string token, string fallback)
        {
            var color = Token(token, fallback);
            return new SKColor((byte)color.R, (byte)color.G, (byte)color.B);
        }

        private sealed record PinLook(
            SKFont Font, float Height, float Padding, SKPaint Fill, SKPaint Outline, SKPaint Text);
    }
}
