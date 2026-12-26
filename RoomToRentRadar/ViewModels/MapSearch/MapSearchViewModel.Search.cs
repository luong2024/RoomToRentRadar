using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Models.MapSearch;
using RoomToRentRadar.Models.Notifications;
using RoomToRentRadar.Services.MapSearch;
using RoomToRentRadar.Services.Notifications;

namespace RoomToRentRadar.ViewModels.MapSearch;

public partial class MapSearchViewModel
{
    private readonly IMapRoomSearchService _roomSearch;
    private readonly SavedMapAreaStore _savedAreas;
    private readonly ISavedSearchAlertsClient? _savedSearchAlertsClient;
    private CancellationTokenSource? _searchCancellation;
    private Guid? _activeAccountId;
    private long _activeSessionEpoch;

    public MapSearchViewModel(
        IMapRoomSearchService roomSearch,
        SavedMapAreaStore savedAreas,
        ISavedSearchAlertsClient? savedSearchAlertsClient = null)
    {
        _roomSearch = roomSearch;
        _savedAreas = savedAreas;
        _savedSearchAlertsClient = savedSearchAlertsClient;
        PolygonCoordinates = new(_polygonCoordinates);
    }

    [ObservableProperty]
    private IReadOnlyList<MapSearchRoom> _rooms = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedRoom))]
    private MapSearchRoom? _selectedRoom;

    [ObservableProperty]
    private bool _isSearching;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearchMessage))]
    private string? _searchMessage;

    [ObservableProperty]
    private bool _canRetrySearch;

    public bool HasSelectedRoom => SelectedRoom is not null;
    public bool HasSearchMessage => SearchMessage is not null;

    internal bool SynchronizeSession(Guid? accountId, long sessionEpoch)
    {
        bool endedSignedInSession = _activeAccountId.HasValue &&
            (_activeAccountId != accountId || _activeSessionEpoch != sessionEpoch);

        _activeAccountId = accountId;
        _activeSessionEpoch = sessionEpoch;
        if (endedSignedInSession)
            ClearPolygon();

        return endedSignedInSession;
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task ConfirmAreaAsync()
    {
        if (IsInteractingMode || IsSearching)
            return;

        if (!HasDrawnPolygon || PolygonCoordinates.Count < 3)
        {
            StatusMessage = "Please draw a valid area before confirming.";
            return;
        }

        if (!HasValidBoundary())
        {
            StartEditing();
            SetInvalidBoundaryStatus();
            return;
        }

        var boundary = PolygonCoordinates.ToArray();
        IsAreaConfirmed = true;
        using var cancellation = new CancellationTokenSource();
        _searchCancellation = cancellation;
        IsSearching = true;
        CanRetrySearch = false;
        SelectedRoom = null;
        SearchMessage = "Searching for rooms…";

        try
        {
            var rooms = await _roomSearch.SearchAsync(boundary, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            Rooms = rooms;
            SearchMessage = rooms.Count == 0
                ? "No rooms found in this area."
                : rooms.Count == 1 ? "1 room found" : $"{rooms.Count} rooms found";
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException
            or JsonException or InvalidDataException)
        {
            if (!cancellation.IsCancellationRequested)
            {
                SearchMessage = "Couldn’t load rooms. Try again.";
                CanRetrySearch = true;
            }
        }
        finally
        {
            if (ReferenceEquals(_searchCancellation, cancellation))
            {
                _searchCancellation = null;
                IsSearching = false;
            }
        }
    }

    public void CancelSearch()
    {
        if (_searchCancellation is not { } cancellation)
            return;

        _searchCancellation = null;
        cancellation.Cancel();
        IsSearching = false;
        SearchMessage = "Search paused. Confirm the area to search again.";
        CanRetrySearch = true;
    }

    private void ResetSearchResults()
    {
        CancelSearch();
        Rooms = [];
        SelectedRoom = null;
        SearchMessage = null;
        CanRetrySearch = false;
    }

    public async Task<IReadOnlyList<SavedMapArea>> GetSavedAreasAsync(Guid accountId)
    {
        if (_savedSearchAlertsClient is null)
        {
            return await _savedAreas.LoadAsync(accountId);
        }

        try
        {
            var remoteSearches = await _savedSearchAlertsClient.GetMySavedSearchesAsync();
            var remoteAreas = remoteSearches
                .Where(s => s.Criteria?.PolygonCoordinates is { Count: >= 3 })
                .Select(s => new SavedMapArea(
                    s.Id,
                    s.Name,
                    StripClosingDuplicate(s.Criteria.PolygonCoordinates!)))
                .Where(a => a.Boundary.Length >= 3)
                .ToList();

            await _savedAreas.ReplaceAllAsync(accountId, remoteAreas);
            return remoteAreas;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            return await _savedAreas.LoadAsync(accountId);
        }
    }

    public async Task<bool> SaveCurrentAreaAsync(Guid accountId, string name)
    {
        if (!IsAreaConfirmed || IsInteractingMode || string.IsNullOrWhiteSpace(name))
            return false;

        var trimmedName = name.Trim();
        var boundary = PolygonCoordinates.ToArray();

        if (_savedSearchAlertsClient is not null)
        {
            var request = new CreateSavedSearchRequestModel(
                Name: trimmedName,
                Criteria: new SavedSearchCriteriaModel(
                    PolygonCoordinates: boundary
                        .Select(p => new SavedSearchGeoPointModel(p.Latitude, p.Longitude))
                        .ToList()),
                AlertEnabled: true,
                DailyLimit: 3);

            var created = await _savedSearchAlertsClient.CreateSavedSearchAsync(request);
            await _savedAreas.SaveAsync(accountId, created.Id, created.Name, boundary);
            return true;
        }

        await _savedAreas.SaveAsync(accountId, trimmedName, boundary);
        return true;
    }

    public async Task RenameSavedAreaAsync(Guid accountId, Guid id, string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return;

        var trimmedName = name.Trim();
        if (_savedSearchAlertsClient is not null)
        {
            var localAreas = await _savedAreas.LoadAsync(accountId);
            var existing = localAreas.FirstOrDefault(a => a.Id == id);
            if (existing is { Boundary.Length: >= 3 })
            {
                var request = new UpdateSavedSearchRequestModel(
                    Name: trimmedName,
                    Criteria: new SavedSearchCriteriaModel(
                        PolygonCoordinates: existing.Boundary
                            .Select(p => new SavedSearchGeoPointModel(p.Latitude, p.Longitude))
                            .ToList()));

                await _savedSearchAlertsClient.UpdateSavedSearchAsync(id, request);
            }
        }

        await _savedAreas.RenameAsync(accountId, id, trimmedName);
    }

    public async Task DeleteSavedAreaAsync(Guid accountId, Guid id)
    {
        if (_savedSearchAlertsClient is not null)
        {
            await _savedSearchAlertsClient.DeleteSavedSearchAsync(id);
        }

        await _savedAreas.DeleteAsync(accountId, id);
    }

    private static GeoCoordinate[] StripClosingDuplicate(IReadOnlyList<SavedSearchGeoPointModel> points)
    {
        var coords = points.Select(p => new GeoCoordinate(p.Latitude, p.Longitude)).ToList();
        if (coords.Count > 3)
        {
            var first = coords[0];
            var last = coords[^1];
            if (Math.Abs(first.Latitude - last.Latitude) < 1e-9 &&
                Math.Abs(first.Longitude - last.Longitude) < 1e-9)
            {
                coords.RemoveAt(coords.Count - 1);
            }
        }

        return coords.ToArray();
    }

    public Task OpenSavedAreaAsync(SavedMapArea area)
    {
        if (area.Boundary is not { Length: >= 3 } || area.Boundary.Any(point => point is null) ||
            !MapBoundaryGeometry.IsValidBoundary(area.Boundary))
            throw new InvalidDataException("The saved area has an invalid boundary.");

        ClearPolygon();
        foreach (var point in area.Boundary)
        {
            _polygonCoordinates.Add(point);
        }
        VertexCount = PolygonCoordinates.Count;
        HasDrawnPolygon = true;
        return ConfirmAreaAsync();
    }
}
