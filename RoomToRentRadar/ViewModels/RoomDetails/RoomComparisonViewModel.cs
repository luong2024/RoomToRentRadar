using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Models.RoomDetails;
using RoomToRentRadar.Services.RoomDetails;

namespace RoomToRentRadar.ViewModels.RoomDetails;

public sealed partial class RoomComparisonViewModel(
    RoomComparisonSelection selection,
    ITravelTimeService travelTimeService,
    IRoomSecurityInfoProvider securityInfoProvider,
    IRoomDetailService roomDetailService,
    ILogger<RoomComparisonViewModel>? logger = null) : ObservableObject
{
    private CancellationTokenSource? _comparisonLoad;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRooms))]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    [NotifyPropertyChangedFor(nameof(CanRefresh))]
    [NotifyPropertyChangedFor(nameof(CanShare))]
    public partial IReadOnlyList<RoomComparisonColumn> Columns { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRefresh))]
    [NotifyPropertyChangedFor(nameof(CanShare))]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanShare))]
    public partial bool IsSharing { get; private set; }

    public bool HasRooms => Columns.Count > 0;
    public bool IsEmpty => !HasRooms;
    public bool CanRefresh => HasRooms && !IsLoading;
    public bool CanShare => CanRefresh && !IsSharing;

    internal async Task ShareImageAsync(
        Func<RoomComparisonImage, CancellationToken, Task> shareAsync, CancellationToken cancellationToken)
    {
        if (!CanShare || cancellationToken.IsCancellationRequested || !SelectionMatchesColumns())
        {
            return;
        }

        IsSharing = true;
        try
        {
            await shareAsync(RoomComparisonImage.From(Columns), cancellationToken);
        }
        finally
        {
            IsSharing = false;
        }
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        CancelLoad();
        var columns = selection.GetRooms().Select(room => new RoomComparisonColumn(room)).ToArray();
        Columns = columns;
        if (columns.Length == 0)
        {
            return;
        }

        using var load = new CancellationTokenSource();
        _comparisonLoad = load;
        IsLoading = true;
        try
        {
            await Task.WhenAll(columns.Select(column => LoadColumnAsync(column, load.Token)));
        }
        catch (OperationCanceledException) when (load.IsCancellationRequested)
        {
            // The page left the stack or a newer selection replaced this load.
        }
        finally
        {
            if (ReferenceEquals(_comparisonLoad, load))
            {
                _comparisonLoad = null;
                UpdateAdvantages();
                IsLoading = false;
            }
        }
    }

    public Task SynchronizeSessionAsync() => SelectionMatchesColumns()
        ? Task.CompletedTask
        : RefreshAsync();

    private bool SelectionMatchesColumns() => Columns.Select(column => column.Room)
        .SequenceEqual(selection.GetRooms(), ReferenceEqualityComparer.Instance);

    public void CancelLoad()
    {
        var load = _comparisonLoad;
        _comparisonLoad = null;
        load?.Cancel();
        IsLoading = false;
    }

    [RelayCommand]
    private void RemoveRoom(string id)
    {
        selection.Remove(id);
        var remaining = selection.GetRooms();
        Columns = Columns.Where(column => remaining.Contains(column.Room, ReferenceEqualityComparer.Instance)).ToArray();
        if (IsEmpty)
        {
            CancelLoad();
        }
        else if (!IsLoading)
        {
            UpdateAdvantages();
        }
    }

    private void UpdateAdvantages()
    {
        var available = Columns.Where(column => !column.IsStale && column.Room.Status == ListingStatus.Available).ToArray();
        var advantages = Columns.ToDictionary(column => column, _ => ComparisonAdvantage.None);

        MarkBest<decimal>(column => column.Room.Rent is > 0 ? column.Room.Rent : null, ComparisonAdvantage.Rent);
        MarkBest<decimal>(column => column.Room.Deposit is >= 0 ? column.Room.Deposit : null, ComparisonAdvantage.Deposit);
        MarkBest<double>(column => column.Room.AreaSquareMeters is double area && area > 0 && double.IsFinite(area) ? area : null,
            ComparisonAdvantage.Area, largest: true);
        MarkBest<int>(column => column.DrivingMinutes, ComparisonAdvantage.DrivingTime);

        foreach (var column in Columns)
        {
            column.Advantages = advantages[column];
        }

        void MarkBest<T>(Func<RoomComparisonColumn, T?> getValue, ComparisonAdvantage advantage, bool largest = false)
            where T : struct, IComparable<T>
        {
            var ranked = available.Select(column => (Column: column, Value: getValue(column)))
                .Where(candidate => candidate.Value.HasValue)
                .OrderBy(candidate => candidate.Value)
                .ToArray();
            if (ranked.Length < 2 || Nullable.Equals(ranked[0].Value, ranked[^1].Value))
            {
                return;
            }

            var best = largest ? ranked[^1].Value : ranked[0].Value;
            foreach (var candidate in ranked.Where(candidate => Nullable.Equals(candidate.Value, best)))
            {
                advantages[candidate.Column] |= advantage;
            }
        }
    }

    private async Task LoadColumnAsync(RoomComparisonColumn column, CancellationToken token)
    {
        var room = column.Room;
        RoomDetailModel? latest = null;
        var isStale = false;
        try
        {
            latest = await roomDetailService.GetRoomDetailAsync(room.Id, token);
            if (latest is not null && !string.Equals(latest.Id, room.Id, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Room detail response does not match the requested room.");
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
        {
            // The listing is no longer returned by the detail endpoint.
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Could not refresh room {RoomId}.", room.Id);
            isStale = true;
        }

        if (!CanApplyResult(room, token))
        {
            return;
        }

        if (!isStale)
        {
            if (selection.Update(room, latest) is not { } updated)
            {
                return;
            }

            column.Room = updated;
        }

        column.IsStale = isStale;
        if (!isStale && latest is null)
        {
            column.SetRoute(null);
            return;
        }

        await Task.WhenAll(LoadRouteAsync(column, token), LoadSecurityInfoAsync(column, token));
    }

    private async Task LoadRouteAsync(RoomComparisonColumn column, CancellationToken token)
    {
        var room = column.Room;
        TravelInfo? route = null;
        try
        {
            if (room.Status == ListingStatus.Available)
            {
                route = await travelTimeService.GetAsync(room.Id, room.Latitude, room.Longitude,
                    CampusLocation.IctuLatitude, CampusLocation.IctuLongitude, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Could not load the route for room {RoomId}.", room.Id);
        }

        if (CanApplyResult(room, token))
        {
            column.SetRoute(route);
        }
    }

    private async Task LoadSecurityInfoAsync(RoomComparisonColumn column, CancellationToken token)
    {
        var room = column.Room;
        RoomSecurityInfo info;
        try
        {
            info = await securityInfoProvider.GetAsync(room.Id, room.Amenities, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Could not load security information for room {RoomId}.", room.Id);
            info = RoomSecurityInfo.Unspecified;
        }

        if (CanApplyResult(room, token))
        {
            column.SecurityInfo = info;
        }
    }

    private bool CanApplyResult(RoomComparisonItem room, CancellationToken token) =>
        !token.IsCancellationRequested && selection.GetRooms().Contains(room, ReferenceEqualityComparer.Instance);
}

[Flags]
internal enum ComparisonAdvantage
{
    None = 0,
    Rent = 1,
    Deposit = 2,
    Area = 4,
    DrivingTime = 8
}

public sealed partial class RoomComparisonColumn(RoomComparisonItem room) : ObservableObject
{
    private TravelInfo? _route;
    private bool _routeLoaded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLowestRent), nameof(HasLowestDeposit), nameof(HasLargestArea), nameof(HasFastestDrive))]
    internal partial ComparisonAdvantage Advantages { get; set; }

    public bool HasLowestRent => Advantages.HasFlag(ComparisonAdvantage.Rent);
    public bool HasLowestDeposit => Advantages.HasFlag(ComparisonAdvantage.Deposit);
    public bool HasLargestArea => Advantages.HasFlag(ComparisonAdvantage.Area);
    public bool HasFastestDrive => Advantages.HasFlag(ComparisonAdvantage.DrivingTime);
    internal int? DrivingMinutes => _route is { IsFallback: false, DurationMinutes: >= 0 } ? _route.DurationMinutes : null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(RentText), nameof(DepositText), nameof(AreaText),
        nameof(AmenitiesText), nameof(StatusText), nameof(RemoveDescription))]
    public partial RoomComparisonItem Room { get; set; } = room;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial bool IsStale { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SecurityText))]
    public partial RoomSecurityInfo SecurityInfo { get; set; } = RoomSecurityInfo.Unspecified;

    private static LocalizationResourceManager Strings => LocalizationResourceManager.Instance;

    public string Title => Room.Title;
    public string RentText => Room.Rent is decimal rent ? Format("Comparison_RentValue", rent) : Strings["Comparison_Unknown"];
    public string DepositText => Room.Deposit is decimal deposit
        ? string.Format(Strings.CurrentCulture, "{0:N0} ₫", deposit)
        : Strings["Comparison_Unknown"];
    public string AreaText => Room.AreaSquareMeters is double area
        ? string.Format(Strings.CurrentCulture, "{0:0.#} m²", area)
        : Strings["Comparison_Unknown"];
    public string AmenitiesText => Room.Amenities.Count > 0
        ? string.Join(Environment.NewLine, Room.Amenities)
        : Strings["Comparison_Unknown"];
    public string RemoveDescription => Format("Comparison_RemoveRoom", Room.Title);

    public string StatusText
    {
        get
        {
            if (IsStale)
            {
                return Strings["Comparison_StaleDetails"];
            }

            return Strings[Room.Status switch
            {
                ListingStatus.Available => "Card_Available",
                ListingStatus.Rented => "G4_RoomStatus_11",
                _ => "G4_RoomStatus_12"
            }];
        }
    }

    public string TravelText => _route is { IsFallback: false, DurationMinutes: int minutes }
        ? Format("Comparison_RouteMetrics", _route.DistanceKm, minutes)
        : Strings[_routeLoaded ? "Comparison_NoRoute" : "Comparison_LoadingRoute"];

    internal void SetRoute(TravelInfo? route)
    {
        _route = route;
        _routeLoaded = true;
        OnPropertyChanged(nameof(TravelText));
    }

    private static string Format(string key, params object[] args) => string.Format(Strings.CurrentCulture, Strings[key], args);

    public string SecurityText
    {
        get
        {
            var strings = LocalizationResourceManager.Instance;
            var lines = SecurityInfo.Features.Select(feature => strings[$"Comparison_SecurityFeature_{feature}"]);
            if (SecurityInfo.Rating is { Scale: > 0, ReviewCount: > 0 } rating &&
                rating.Value >= 0 && rating.Value <= rating.Scale)
            {
                lines = lines.Prepend(string.Format(strings.CurrentCulture, strings["Comparison_SecurityRating"],
                    rating.Value, rating.Scale, rating.ReviewCount, strings[$"Comparison_SecuritySource_{rating.Source}"]));
            }

            var text = string.Join(Environment.NewLine, lines);
            return text.Length == 0 ? strings["Comparison_Unknown"] : text;
        }
    }
}
