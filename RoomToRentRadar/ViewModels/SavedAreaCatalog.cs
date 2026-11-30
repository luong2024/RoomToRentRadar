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
internal sealed class SavedAreaCatalog
{
    private readonly ISavedAreaSearchStore _store;
    private readonly ObservableCollection<SavedAreaSearch> _items = [];
    private readonly ReadOnlyObservableCollection<SavedAreaSearch> _readOnlyItems;
    private bool _loaded;

    public SavedAreaCatalog(ISavedAreaSearchStore store)
    {
        _store = store;
        _readOnlyItems = new ReadOnlyObservableCollection<SavedAreaSearch>(_items);
    }

    public ReadOnlyObservableCollection<SavedAreaSearch> Items => _readOnlyItems;

    public bool TryLoad(out string error)
    {
        if (_loaded)
        {
            error = string.Empty;
            return true;
        }

        try
        {
            ReplaceItems(_store.GetAll());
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

    public bool TryAdd(SavedAreaSearch area)
        => TryReplaceAll(_items.Append(area));

    public bool TryRemove(SavedAreaSearch area)
        => TryReplaceAll(_items.Where(item => item.Id != area.Id));

    public bool TryReplace(SavedAreaSearch area)
        => TryReplaceAll(_items.Select(item => item.Id == area.Id ? area : item));

    /// <summary>
    /// Mirrors a server-accepted change in the UI when local persistence failed.
    /// The caller must surface the unsaved-device state to the user.
    /// </summary>
    public void ApplyServerState(SavedAreaSearch area)
        => ReplaceItems(_items.Select(item => item.Id == area.Id ? area : item));

    public static CreateSavedSearchRequest BuildCreateRequest(
        SavedAreaSearch area,
        SavedSearchAlertState alertState)
        => new()
        {
            Name = area.Name,
            AlertState = alertState,
            Area = ToAreaPolygon(area)
        };

    private bool TryReplaceAll(IEnumerable<SavedAreaSearch> areas)
    {
        var snapshot = areas.ToArray();
        try
        {
            _store.ReplaceAll(snapshot);
        }
        catch (Exception ex) when (IsStorageFailure(ex))
        {
            return false;
        }

        ReplaceItems(snapshot);
        return true;
    }

    private void ReplaceItems(IEnumerable<SavedAreaSearch> areas)
    {
        var snapshot = areas.ToArray();
        _items.Clear();
        foreach (var area in snapshot)
        {
            _items.Add(area);
        }
    }

    private static bool IsStorageFailure(Exception ex)
        => ex is IOException or UnauthorizedAccessException or InvalidDataException;

    private static AreaPolygon ToAreaPolygon(SavedAreaSearch area)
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
