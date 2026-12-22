using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Converters;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Pages.Controls.Cards.Models;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Favourites.Core;
using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadar.PageModels;

public enum MapPanel
{
    None,
    Preview,
    Details,
    FullDetails,
    List
}

public partial class MapPageModel
{
    private const double AboveSheetShare = 0.25;

    private IReadOnlyList<RoomCardDto> _results = [];
    private string _resultSort = "distance";
    private RoomCardDto? _selected;
    private IReadOnlySet<string>? _listOnly;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNoPanel), nameof(ShowTopRow), nameof(ShowMapBackButton), nameof(ShowMapLegend))]
    [NotifyPropertyChangedFor(nameof(ShowPreview), nameof(ShowDetails), nameof(ShowFullDetails), nameof(ShowList))]
    public partial MapPanel Panel { get; set; }

    [ObservableProperty]
    public partial RoomCardDisplayModel? SelectedRoom { get; set; }

    [ObservableProperty]
    public partial RoomDetailPageModel? Detail { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowListEmpty))]
    public partial IReadOnlyList<RoomCardDisplayModel> ListRooms { get; set; } = [];

    [ObservableProperty]
    public partial string ListTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ListSortText { get; set; } = string.Empty;

    public bool IsNoPanel => !IsDirecting && Panel == MapPanel.None;

    public bool ShowPreview => !IsDirecting && Panel == MapPanel.Preview;

    public bool ShowDetails => !IsDirecting && Panel == MapPanel.Details;

    public bool ShowFullDetails => !IsDirecting && Panel == MapPanel.FullDetails;

    public bool ShowList => !IsDirecting && Panel == MapPanel.List;

    public bool ShowTopRow => ShowControls && Panel is MapPanel.None or MapPanel.Preview;

    public bool ShowMapBackButton => ShowDetails;

    public bool ShowListButton => ShowControls;

    public bool ShowListEmpty => ListRooms.Count == 0 && !IsSearching && !HasError;

    public bool ShowListTruncated => IsTruncated && _listOnly is null;

    private bool CannotSearchThisView =>
        _listOnly is null && _resultCount is null && !CanSearchThisArea && Mode == MapMode.Browse;

    public string ListEmptyText => AppResources.GetString(
        CannotSearchThisView ? "Map_ZoomToSearch" : "Map_NoResults");

    public bool HandleBack()
    {
        if (Detail is { IsHouseRulesSheetOpen: true })
        {
            Detail.CloseHouseRulesSheetCommand.Execute(null);
            return true;
        }

        if (IsDirecting)
        {
            return Directions.HandleBack();
        }

        if (IsEditing)
        {
            _ = CancelEditingAsync();
            return true;
        }

        switch (Panel)
        {
            case MapPanel.FullDetails:
                Panel = MapPanel.Details;
                return true;
            case MapPanel.Details:
                Panel = MapPanel.Preview;
                return true;
            case MapPanel.Preview:
                CloseRoom();
                return true;
            case MapPanel.List:
                CloseList();
                return true;
            default:
                return false;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task TapPinAsync(PinCluster cluster)
    {
        if (IsGuest || !_initialized || IsDirecting || IsShapingArea)
        {
            return Task.CompletedTask;
        }

        if (cluster.Count == 1)
        {
            if (Select(cluster.Pins[0].RoomId))
            {
                Panel = MapPanel.Preview;
            }
        }
        else if (cluster.CanSplit)
        {
            CloseRoom();
            MoveCamera(cluster.Center, cluster.ZoomWidthMeters);
        }
        else
        {
            CloseRoom();
            OpenList(cluster.Pins.Select(p => p.RoomId).ToHashSet(StringComparer.Ordinal));
        }

        return Task.CompletedTask;
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task OpenDetailsAsync()
    {
        if (_selected is not { } room)
        {
            return Task.CompletedTask;
        }

        Panel = MapPanel.Details;
        if (Detail is { HasError: false } current && current.RoomId == room.Id)
        {
            return Task.CompletedTask;
        }

        DisposeDetail();
        var detail = _detailFactory();
        detail.RoomId = room.Id;
        detail.CampusId = _campusId;
        detail.CampusName = CampusName;
        detail.ShowOnMap = ShowRoomBehindSheetAsync;
        Detail = detail;
        return detail.InitializeAsync();
    }

    private Task ShowRoomBehindSheetAsync(GeoPoint position)
    {
        Panel = MapPanel.Preview;
        MoveCamera(position, IMapFocusStore.RoomViewWidthMeters);
        return Task.CompletedTask;
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task DragSheetUpAsync()
    {
        switch (Panel)
        {
            case MapPanel.Preview:
                return OpenDetailsAsync();
            case MapPanel.Details:
                Panel = MapPanel.FullDetails;
                break;
        }

        return Task.CompletedTask;
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ContactRoomAsync()
    {
        if (Detail is { IsContentVisible: true } detail && detail.TryOpenHouseRulesSheet())
        {
            return Task.CompletedTask;
        }

        return DragSheetUpAsync();
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task DragSheetDownAsync()
    {
        if (Panel is MapPanel.Preview or MapPanel.Details or MapPanel.FullDetails)
        {
            HandleBack();
        }

        return Task.CompletedTask;
    }

    [RelayCommand]
    private void CloseRoom()
    {
        _selected = null;
        SelectedRoom = null;
        Panel = MapPanel.None;
        Scene = Scene with { SelectedRoomId = null };
        DisposeDetail();
    }

    [RelayCommand]
    private void ShowRoomList()
    {
        if (!IsGuest && _initialized && !IsDirecting && !IsShapingArea)
        {
            OpenList(null);
        }
    }

    [RelayCommand]
    private void CloseList()
    {
        _listOnly = null;
        OnPropertyChanged(nameof(ShowListTruncated));
        Panel = _selected is null ? MapPanel.None : MapPanel.Preview;
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task OpenFromListAsync(string roomId)
    {
        if (!Select(roomId))
        {
            return Task.CompletedTask;
        }

        _listOnly = null;
        OnPropertyChanged(nameof(ShowListTruncated));
        ShowAboveSheet(_selected!);
        return OpenDetailsAsync();
    }

    public Task FlushPendingRemovalsAsync() =>
        _favouriteCoordinator?.FlushPendingRemovalsAsync() ?? Task.CompletedTask;

    [RelayCommand]
    private async Task ToggleSaveRoomAsync()
    {
        if (SelectedRoom is not { } card || _favouriteCoordinator is null)
        {
            return;
        }

        var outcome = await _favouriteCoordinator.ToggleFavouriteAsync(card.Id, card.Title, card.IsBookmarked);
        if (outcome == FavouriteToggleOutcome.RequiresSignIn)
        {
            await _navigation.RequireSignInAsync("//" + Services.Navigation.Core.AppRoutes.Map);
        }
    }

    [RelayCommand]
    private Task ShareRoomAsync()
    {
        if (_selected is not { } room || SelectedRoom is not { } card)
        {
            return Task.CompletedTask;
        }

        var place = Detail?.Room?.Id == room.Id ? Detail.AddressFormatted : card.DistanceText;
        var price = CultureFormatting.FormatCurrency(room.MonthlyRentVnd, AppCulture.Current);
        return _share.ShareAsync(room.Title, $"{room.Title} - {price} ({place})");
    }

    private bool Select(string roomId)
    {
        var room = _results.FirstOrDefault(r => r.Id == roomId);
        if (room is null)
        {
            return false;
        }

        if (_selected?.Id != room.Id)
        {
            DisposeDetail();
        }

        _selected = room;
        SelectedRoom = ToCard(room);
        Scene = Scene with { SelectedRoomId = room.Id };
        return true;
    }

    private void OpenList(IReadOnlySet<string>? only)
    {
        _listOnly = only;
        Panel = MapPanel.List;
        RefreshList();
    }

    private void ShowAboveSheet(RoomCardDto room)
    {
        if (_screen is not { } screen)
        {
            MoveCamera(new(room.Latitude, room.Longitude), CampusViewWidthMeters);
            return;
        }

        var height = screen.NorthEast.Latitude - screen.SouthWest.Latitude;
        MoveCamera(
            new(room.Latitude - height * AboveSheetShare, room.Longitude), MapGeometry.WidthMeters(screen));
    }

    private void ShowRooms(IReadOnlyList<RoomCardDto> rooms)
    {
        _results = rooms;
        if (_selected is { } selected)
        {
            if (rooms.FirstOrDefault(r => r.Id == selected.Id) is { } found)
            {
                _selected = found;
            }
            else
            {
                DropSelection();
            }
        }

        RefreshRooms();
    }

    private void DropSelection()
    {
        var listing = Panel == MapPanel.List;
        CloseRoom();
        if (listing)
        {
            Panel = MapPanel.List;
        }
    }

    private void HideRooms()
    {
        _results = [];
        Scene = Scene with { Pins = [] };
        RefreshList();
    }

    private void RefreshRooms()
    {
        Scene = Scene with
        {
            Pins = _results
                .Select(room => new MapPin(
                    room.Id,
                    new(room.Latitude, room.Longitude),
                    CultureFormatting.FormatCompactMoney(room.MonthlyRentVnd, AppCulture.Current),
                    room.RatingTier))
                .ToArray(),
            SelectedRoomId = _selected?.Id
        };

        if (_selected is { } selected)
        {
            SelectedRoom = ToCard(selected);
        }

        RefreshList();
    }

    private void RefreshList()
    {
        ListRooms = _results
            .Where(room => _listOnly?.Contains(room.Id) != false)
            .Select(ToCard)
            .ToArray();
        ListTitle = CannotSearchThisView
            ? AppResources.GetString("Map_ZoomToSearch")
            : Counted(_listOnly is null ? "Map_ListRooms" : "Map_ListHere", ListRooms.Count);
        ListSortText = AppResources.GetString(_resultSort switch
        {
            "price_asc" => "Map_SortedPriceAsc",
            "price_desc" => "Map_SortedPriceDesc",
            _ => "Map_SortedDistance"
        });
        OnPropertyChanged(nameof(ShowListEmpty));
        OnPropertyChanged(nameof(ListEmptyText));
        OnPropertyChanged(nameof(ShowListTruncated));
    }

    private RoomCardDisplayModel ToCard(RoomCardDto room)
    {
        _favouriteCoordinator?.TrackRoomState(room.Id, room.IsFavourite);
        var isBookmarked = _favouriteCoordinator?.IsFavourite(room.Id) ?? room.IsFavourite;

        return new()
        {
            Id = room.Id,
            Title = room.Title,
            PricePerMonth = room.MonthlyRentVnd,
            AreaSquareMeters = room.AreaM2,
            DistanceMeters = room.DistanceKm * 1000,
            ThumbnailUrl = room.CoverThumbUrl ?? string.Empty,
            IsVerified = room.IsVerified,
            IsBookmarked = isBookmarked,
            RoomType = room.RoomType,
            CampusName = CampusName,
            Language = AppCulture.Current.Name
        };
    }

    private void OnCoordinatorFavouriteChanged(object? sender, FavouriteChangedEventArgs e)
    {
        if (_results.Any(r => string.Equals(r.Id, e.RoomId, StringComparison.Ordinal)))
        {
            _results = _results
                .Select(r => string.Equals(r.Id, e.RoomId, StringComparison.Ordinal)
                    ? r with { IsFavourite = e.IsFavourite }
                    : r)
                .ToArray();
        }

        if (_selected is { } selectedDto && string.Equals(selectedDto.Id, e.RoomId, StringComparison.Ordinal))
        {
            _selected = selectedDto with { IsFavourite = e.IsFavourite };
        }

        if (SelectedRoom is { } selected && string.Equals(selected.Id, e.RoomId, StringComparison.Ordinal))
        {
            SelectedRoom = selected with { IsBookmarked = e.IsFavourite };
        }

        if (ListRooms.Any(c => string.Equals(c.Id, e.RoomId, StringComparison.Ordinal)))
        {
            ListRooms = ListRooms
                .Select(c => string.Equals(c.Id, e.RoomId, StringComparison.Ordinal)
                    ? c with { IsBookmarked = e.IsFavourite }
                    : c)
                .ToArray();
        }
    }

    private void DisposeDetail()
    {
        Detail?.Dispose();
        Detail = null;
    }
}
