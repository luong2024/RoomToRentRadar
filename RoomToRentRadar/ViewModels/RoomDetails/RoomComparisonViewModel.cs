using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Models.RoomDetails;
using RoomToRentRadar.Services.RoomDetails;
using RoomToRentRadar.Services.RoomListings;

namespace RoomToRentRadar.ViewModels.RoomDetails;

public sealed partial class RoomComparisonViewModel(
    RoomComparisonSelection selection,
    ITravelTimeService travelTimeService,
    IRoomSecurityInfoProvider securityInfoProvider,
    ILogger<RoomComparisonViewModel>? logger = null) : ObservableObject
{
    private CancellationTokenSource? _comparisonLoad;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRooms))]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    [NotifyPropertyChangedFor(nameof(CanRefresh))]
    public partial IReadOnlyList<RoomComparisonColumn> Columns { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRefresh))]
    public partial bool IsLoading { get; private set; }

    public bool HasRooms => Columns.Count > 0;
    public bool IsEmpty => !HasRooms;
    public bool CanRefresh => HasRooms && !IsLoading;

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
            await Task.WhenAll(columns.Select(column => Task.WhenAll(
                LoadRouteAsync(column, load.Token),
                LoadSecurityInfoAsync(column, load.Token))));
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
                IsLoading = false;
            }
        }
    }

    public Task SynchronizeSessionAsync() => Columns.Select(column => column.Room).SequenceEqual(selection.GetRooms())
        ? Task.CompletedTask
        : RefreshAsync();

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
        Columns = Columns.Where(column => remaining.Contains(column.Room)).ToArray();
        if (IsEmpty)
        {
            CancelLoad();
        }
    }

    private async Task LoadRouteAsync(RoomComparisonColumn column, CancellationToken token)
    {
        var room = column.Room;
        var route = await travelTimeService.GetAsync(room.Id, room.Latitude, room.Longitude,
            RoomListingsService.IctuCampusLatitude, RoomListingsService.IctuCampusLongitude, token);

        if (!CanApplyResult(room, token))
        {
            return;
        }

        var strings = LocalizationResourceManager.Instance;
        column.TravelText = route is { IsFallback: false, DurationMinutes: int minutes }
            ? string.Format(strings.CurrentCulture, strings["Comparison_RouteMetrics"], route.DistanceKm, minutes)
            : strings["Comparison_NoRoute"];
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
        !token.IsCancellationRequested && selection.GetRooms().Contains(room);
}

public sealed partial class RoomComparisonColumn(RoomComparisonItem room) : ObservableObject
{
    public RoomComparisonItem Room { get; } = room;

    [ObservableProperty]
    public partial string TravelText { get; set; } = LocalizationResourceManager.Instance["Comparison_LoadingRoute"];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SecurityText))]
    public partial RoomSecurityInfo SecurityInfo { get; set; } = RoomSecurityInfo.Unspecified;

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
