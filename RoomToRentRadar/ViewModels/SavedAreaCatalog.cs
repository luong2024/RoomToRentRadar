using System.Collections.ObjectModel;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Storage;
using RoomToRentRadar.Shared.Listings;
using RoomToRentRadar.Shared.SavedSearches;

namespace RoomToRentRadar.ViewModels;

/// <summary>
/// Owns the saved-area collection and the local store contract, keeping
/// persistence and wire mapping out of the map view model.
/// </summary>
internal sealed class SavedAreaCatalog(ISavedAreaSearchStore store)
{
    private bool _loaded;

    public ObservableCollection<SavedAreaSearch> Items { get; } = [];

    public bool HasItems => Items.Count > 0;

    public bool TryLoad(out string error)
    {
        if (_loaded)
        {
            error = string.Empty;
            return true;
        }

        try
        {
            var areas = store.GetAll();
            Items.Clear();
            foreach (var area in areas)
            {
                Items.Add(area);
            }

            _loaded = true;
            error = string.Empty;
            return true;
        }
        catch (Exception ex) when (IsStorageFailure(ex))
        {
            error = "Không thể đọc khu vực đã lưu. Dữ liệu hiện có được giữ nguyên; hãy thử lại.";
            return false;
        }
    }

    public bool TryReplaceAll(IEnumerable<SavedAreaSearch> areas)
    {
        try
        {
            store.ReplaceAll(areas.ToArray());
            return true;
        }
        catch (Exception ex) when (IsStorageFailure(ex))
        {
            return false;
        }
    }

    public void Replace(SavedAreaSearch area)
    {
        for (var index = 0; index < Items.Count; index++)
        {
            if (Items[index].Id != area.Id)
            {
                continue;
            }

            Items[index] = area;
            return;
        }
    }

    public static CreateSavedSearchRequest BuildCreateRequest(
        SavedAreaSearch area,
        SavedSearchAlertState alertState)
        => new()
        {
            Name = area.Name,
            AlertState = alertState,
            Area = ToAreaPolygon(area)
        };

    private static bool IsStorageFailure(Exception ex)
        => ex is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException;

    public static AreaPolygon ToAreaPolygon(SavedAreaSearch area)
    {
        var vertices = area.Vertices;
        var ring = vertices
            .Select(vertex => new[] { vertex.Lng, vertex.Lat })
            .Append(new[] { vertices[0].Lng, vertices[0].Lat })
            .ToArray();
        return new AreaPolygon
        {
            Type = "Polygon",
            Coordinates = [ring]
        };
    }
}
