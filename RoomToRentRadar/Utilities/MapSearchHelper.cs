using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using RoomToRentRadar.Models.Contracts;
using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Utilities;

/// <summary>
/// Helper dùng LINQ cho chuyển đổi Pin, vòng Polygon và khu vực đã lưu (US05 / T05.1 + T05.3).
/// Pure C# để dùng chung trực tiếp với RoomToRentRadarUnitTests.
/// </summary>
public static class MapSearchHelper
{
    public static IReadOnlyList<SavedSearchAreaModel> CreateDefaultSavedAreas() =>
    [
        new SavedSearchAreaModel
        {
            Id = "area-preset-z115",
            Name = "Cổng chính ICTU & Đường Z115",
            PolygonGeoJson = GeoPolygonHelper.BuildClosedGeoJsonRing(
            [
                (21.5825, 105.8060),
                (21.5875, 105.8060),
                (21.5875, 105.8095),
                (21.5825, 105.8095)
            ]),
            MatchedRoomCount = 3,
            IsActive = false
        },
        new SavedSearchAreaModel
        {
            Id = "area-preset-ictu-all",
            Name = "Toàn khu vực quanh ĐH CNTT&TT",
            PolygonGeoJson = GeoPolygonHelper.BuildClosedGeoJsonRing(
            [
                (21.5800, 105.8000),
                (21.5900, 105.8000),
                (21.5900, 105.8120),
                (21.5800, 105.8120)
            ]),
            MatchedRoomCount = 8,
            IsActive = false
        }
    ];

    public static IReadOnlyList<double[]> ClonePolygonRing(IReadOnlyList<double[]> ring) =>
        ring.Select(point => (double[])point.Clone()).ToList();

    public static IReadOnlyList<MapPinItemModel> ToMapPins(IEnumerable<SpatialSearchPinDto> items) =>
        items.Select(MapPinItemModel.FromDto).ToList();

    public static MapPinItemModel? FindPinById(IEnumerable<MapPinItemModel> pins, string? roomId) =>
        string.IsNullOrWhiteSpace(roomId)
            ? null
            : pins.FirstOrDefault(pin => string.Equals(pin.Id, roomId, StringComparison.OrdinalIgnoreCase));

    public static MapPinItemModel? GetAdjacentPin(
        IReadOnlyList<MapPinItemModel> pins,
        MapPinItemModel? current,
        int step)
    {
        if (pins.Count == 0)
            return null;

        if (current is null)
            return pins[0];

        var currentIndex = pins
            .Select((pin, index) => (pin, index))
            .FirstOrDefault(pair => ReferenceEquals(pair.pin, current));

        if (currentIndex.pin is null)
            return pins[0];

        var nextIndex = ((currentIndex.index + step) % pins.Count + pins.Count) % pins.Count;
        return pins[nextIndex];
    }

    public static string FormatPinPosition(IReadOnlyList<MapPinItemModel> pins, MapPinItemModel? selected)
    {
        if (selected is null || pins.Count == 0)
            return string.Empty;

        var matched = pins
            .Select((pin, index) => (pin, index))
            .FirstOrDefault(pair => ReferenceEquals(pair.pin, selected));

        return matched.pin is not null ? $"Ghim {matched.index + 1}/{pins.Count}" : string.Empty;
    }

    public static SavedSearchAreaModel CreateSavedArea(
        string? rawName,
        int existingCount,
        IReadOnlyList<double[]> polygon,
        int matchedRoomCount)
    {
        var areaName = string.IsNullOrWhiteSpace(rawName)
            ? $"Khu vực đã lưu #{existingCount + 1}"
            : rawName.Trim();

        return new SavedSearchAreaModel
        {
            Id = $"area-{Guid.NewGuid():N}",
            Name = areaName,
            PolygonGeoJson = ClonePolygonRing(polygon),
            MatchedRoomCount = matchedRoomCount,
            SavedAt = DateTimeOffset.UtcNow,
            IsActive = true
        };
    }

    public static void SetActiveSavedArea(IEnumerable<SavedSearchAreaModel> areas, SavedSearchAreaModel? active)
    {
        foreach (var area in areas)
        {
            area.IsActive = ReferenceEquals(area, active);
        }
    }

    public static void SetSelectedPin(IEnumerable<MapPinItemModel> pins, MapPinItemModel? selected)
    {
        foreach (var pin in pins)
        {
            pin.IsSelected = ReferenceEquals(pin, selected);
        }
    }

    public static void ReplaceCollection<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var item in items)
        {
            target.Add(item);
        }
    }
}
