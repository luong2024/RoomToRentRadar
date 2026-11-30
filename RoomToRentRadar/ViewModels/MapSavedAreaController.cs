using System.Collections.ObjectModel;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Services.Storage;
using RoomToRentRadar.Shared.SavedSearches;

namespace RoomToRentRadar.ViewModels;

internal sealed class MapSavedAreaController
{
    private readonly ISavedSearchesApiClient _savedSearchesApiClient;
    private readonly SavedAreaCatalog _catalog;

    public MapSavedAreaController(
        ISavedSearchesApiClient savedSearchesApiClient,
        ISavedAreaSearchStore savedAreaStore)
    {
        _savedSearchesApiClient = savedSearchesApiClient;
        _catalog = new SavedAreaCatalog(savedAreaStore);
    }

    public ReadOnlyObservableCollection<SavedAreaSearch> Items => _catalog.Items;

    public bool TryLoad(out string error) => _catalog.TryLoad(out error);

    public MapSavedAreaResult Save(string name, IReadOnlyList<GeoPoint> vertices, string sortWire)
    {
        if (name.Length == 0 || name.Length > SavedAreaSearch.MaximumNameLength)
        {
            return MapSavedAreaResult.Failure(
                $"Tên khu vực cần từ 1 đến {SavedAreaSearch.MaximumNameLength} ký tự.");
        }

        if (Items.Any(area => string.Equals(area.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)))
        {
            return MapSavedAreaResult.Failure("Tên khu vực đã tồn tại. Hãy chọn tên khác.");
        }

        if (Items.Count >= SavedAreaSearch.MaximumCount)
        {
            return MapSavedAreaResult.Failure(
                $"Có thể lưu tối đa {SavedAreaSearch.MaximumCount} khu vực.");
        }

        var saved = new SavedAreaSearch(
            Guid.NewGuid().ToString("N"),
            name,
            vertices,
            DateTime.UtcNow)
        {
            Sort = sortWire
        };

        if (!saved.IsValid)
        {
            return MapSavedAreaResult.Failure("Khu vực vẽ không hợp lệ. Hãy xóa và vẽ lại.");
        }

        if (!_catalog.TryAdd(saved))
        {
            return MapSavedAreaResult.Failure(
                "Không thể lưu khu vực. Dữ liệu hiện có được giữ nguyên; hãy thử lại.");
        }

        return MapSavedAreaResult.Success($"Đã lưu khu vực “{name}”.", saved);
    }

    public async Task<MapSavedAreaResult> DeleteAsync(SavedAreaSearch saved)
    {
        if (saved.RemoteId is { } remoteId)
        {
            try
            {
                await _savedSearchesApiClient.DeleteSavedSearchAsync(remoteId);
            }
            catch (Exception ex)
            {
                return MapSavedAreaResult.Failure(
                    "Không thể xóa thông báo trên máy chủ. Khu vực vẫn được giữ lại; hãy thử lại.",
                    ex);
            }
        }

        if (!_catalog.TryLoad(out var error))
        {
            return MapSavedAreaResult.Failure(error);
        }

        if (!_catalog.TryRemove(saved))
        {
            return MapSavedAreaResult.Failure(
                "Không thể xóa khu vực. Dữ liệu hiện có được giữ nguyên; hãy thử lại.");
        }

        return MapSavedAreaResult.Success($"Đã xóa khu vực “{saved.Name}”.");
    }

    public async Task<MapSavedAreaResult> ToggleAlertAsync(SavedAreaSearch area)
    {
        try
        {
            var nextState = area.AlertState == SavedSearchAlertState.Active
                ? SavedSearchAlertState.Paused
                : SavedSearchAlertState.Active;

            SavedSearchDto? updated = area.RemoteId is { } remoteId
                ? await _savedSearchesApiClient.SetSavedSearchAlertAsync(remoteId, nextState)
                : null;

            // The server row may have been removed (or never created); recreate it
            // with the state the user asked for so the local copy stays authoritative.
            var createdOnServer = updated is null;
            updated ??= await _savedSearchesApiClient.CreateSavedSearchAsync(
                SavedAreaCatalog.BuildCreateRequest(area, nextState));

            var updatedArea = area with
            {
                RemoteId = updated.Id,
                AlertState = updated.AlertState
            };

            if (!_catalog.TryReplace(updatedArea))
            {
                if (createdOnServer)
                {
                    await TryDeleteRemoteAsync(updated.Id);
                    return MapSavedAreaResult.Failure(
                        "Không thể lưu thông báo trên thiết bị. Thông báo chưa được bật; hãy thử lại.");
                }

                _catalog.ApplyServerState(updatedArea);
                return MapSavedAreaResult.Success(
                    "Đã đổi thông báo trên máy chủ nhưng chưa lưu được trên thiết bị.",
                    updatedArea);
            }

            var message = updatedArea.AlertState switch
            {
                SavedSearchAlertState.Active => $"Đã bật thông báo cho “{updatedArea.Name}”.",
                SavedSearchAlertState.Paused => $"Đã tạm dừng thông báo cho “{updatedArea.Name}”.",
                _ => $"Đã tắt thông báo cho “{updatedArea.Name}”."
            };
            return MapSavedAreaResult.Success(message, updatedArea);
        }
        catch (Exception ex)
        {
            return MapSavedAreaResult.Failure(
                "Không thể đổi trạng thái thông báo. Vui lòng thử lại.",
                ex);
        }
    }

    private async Task TryDeleteRemoteAsync(Guid remoteId)
    {
        try
        {
            await _savedSearchesApiClient.DeleteSavedSearchAsync(remoteId);
        }
        catch (Exception)
        {
            // Best effort: a server row that survives only keeps the local copy
            // usable; the next enable attempt will update it instead of creating
            // a duplicate.
        }
    }
}

internal readonly record struct MapSavedAreaResult(
    bool Succeeded,
    string Message,
    SavedAreaSearch? Area = null,
    Exception? Error = null)
{
    public static MapSavedAreaResult Success(string message, SavedAreaSearch? area = null)
        => new(true, message, area);

    public static MapSavedAreaResult Failure(string message, Exception? error = null)
        => new(false, message, null, error);
}
