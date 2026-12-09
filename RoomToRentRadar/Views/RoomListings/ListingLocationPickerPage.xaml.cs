using System.ComponentModel;
using Microsoft.Maui.Controls.Maps;
using Microsoft.Maui.Maps;
using RoomToRentRadar.Models.MapSearch;
using RoomToRentRadar.Models.RoomListings;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.ViewModels.MapSearch;
using RoomToRentRadar.ViewModels.RoomListings;
using Map = Microsoft.Maui.Controls.Maps.Map;

namespace RoomToRentRadar.Views.RoomListings;

public partial class ListingLocationPickerPage : ContentPage, IQueryAttributable
{
    internal sealed record PickerRequest(Page Owner, GeoCoordinate? InitialLocation)
    {
        internal TaskCompletionSource Opened { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<ListingLocationPickerResult> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private readonly ListingLocationPickerViewModel _viewModel;
    private PickerRequest? _request;
    private DraggableListingMap? _map;
    private DraggableListingPin? _selectionPin;
    private MapSpan? _cameraRegion;
    private bool _mapLoaded;
    private bool _suppressPinRender;

    public ListingLocationPickerPage(ListingLocationPickerViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
        Loaded += OnPageLoaded;
        Unloaded += (_, _) => DetachMap();
    }

    void IQueryAttributable.ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (_request is null && query.TryGetValue(nameof(PickerRequest), out var value) && value is PickerRequest request)
        {
            _request = request;
            _viewModel.Initialize(request.InitialLocation);
            _viewModel.ClosePickerAsync = CloseAsync;
        }
    }

    internal bool IsFor(PickerRequest request) => ReferenceEquals(_request, request);

    private void OnPageLoaded(object? sender, EventArgs e)
    {
        if (_request is not { Completion.Task.IsCompleted: false } request)
        {
            _viewModel.SetMapState(ListingMapState.Unavailable);
            return;
        }

        try
        {
            if (_map is null)
            {
                AttachMap();
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            DetachMap();
            _viewModel.SetMapState(ListingMapState.Unavailable);
        }

        request.Opened.TrySetResult();
    }

    protected override void OnNavigatedFrom(NavigatedFromEventArgs args)
    {
        base.OnNavigatedFrom(args);
        if (_request is { } request && !_viewModel.IsClosing)
        {
            request.Completion.TrySetResult(new(ListingLocationPickerOutcome.Cancelled));
            request.Opened.TrySetResult();
            _viewModel.EndSession();
        }

        DetachMap();
    }

    protected override bool OnBackButtonPressed() => _viewModel.IsClosing || base.OnBackButtonPressed();

    private async Task<bool> CloseAsync(ListingLocationPickerResult result)
    {
        if (_request is not { } request || Window?.Page is not Shell shell || shell.CurrentPage != this)
        {
            return false;
        }

        try
        {
            await shell.GoToAsync("..", animate: false).WaitAsync(ListingPageUiHelper.NavigationTimeout);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
        }

        if (shell.CurrentPage == this)
        {
            return false;
        }

        request.Completion.TrySetResult(shell.CurrentPage == request.Owner
            ? result
            : new(ListingLocationPickerOutcome.Cancelled));
        return true;
    }

    private void AttachMap()
    {
#if ANDROID
        if (!HasAndroidMapsKey())
        {
            _viewModel.SetMapState(ListingMapState.MissingKey);
            return;
        }
#endif
#if ANDROID || IOS || MACCATALYST
        var center = _viewModel.DraftLocation ??
            new GeoCoordinate(MapSearchViewModel.DefaultLatitude, MapSearchViewModel.DefaultLongitude);
        _cameraRegion = MapSpan.FromCenterAndRadius(new Location(center.Latitude, center.Longitude),
            Distance.FromKilometers(MapSearchViewModel.DefaultDistanceKm));

        _map = new DraggableListingMap { IsShowingUser = false };
        _map.MapClicked += OnMapClicked;
        _map.PinDragEnded += OnPinDragEnded;
        _map.Loaded += OnMapLoaded;
        _viewModel.PropertyChanged += OnPickerPropertyChanged;
        Connectivity.Current.ConnectivityChanged += OnConnectivityChanged;
        UpdateMapState();
        RenderSelection();
        MapHost.Content = _map;
#else
        _viewModel.SetMapState(ListingMapState.Unavailable);
#endif
    }

    private void DetachMap()
    {
        if (_map is not { } map)
        {
            return;
        }

        _map = null;
        _mapLoaded = false;
        _selectionPin = null;
        _cameraRegion = null;
        Connectivity.Current.ConnectivityChanged -= OnConnectivityChanged;
        _viewModel.PropertyChanged -= OnPickerPropertyChanged;
        map.MapClicked -= OnMapClicked;
        map.PinDragEnded -= OnPinDragEnded;
        map.Loaded -= OnMapLoaded;
        MapHost.Content = null;
    }

    private void OnMapLoaded(object? sender, EventArgs e)
    {
        if (_map is not { } map || !ReferenceEquals(sender, map))
        {
            return;
        }

        if (_cameraRegion is not null)
        {
            map.MoveToRegion(_cameraRegion);
        }

        _mapLoaded = true;
        UpdateMapState();
    }

    private void OnConnectivityChanged(object? sender, ConnectivityChangedEventArgs e) =>
        Dispatcher.Dispatch(UpdateMapState);

    private void UpdateMapState()
    {
        if (_map is not null && _request is { Completion.Task.IsCompleted: false })
        {
            _viewModel.SetMapState(Connectivity.Current.NetworkAccess is not NetworkAccess.Internet
                ? ListingMapState.Offline
                : _mapLoaded ? ListingMapState.Ready : ListingMapState.Loading);
        }
    }

    private void OnMapClicked(object? sender, MapClickedEventArgs e)
    {
        if (_map is not null && ReferenceEquals(sender, _map) && _request is { Completion.Task.IsCompleted: false })
        {
            _viewModel.Select(new GeoCoordinate(e.Location.Latitude, e.Location.Longitude));
        }
    }

    private void OnPinDragEnded(object? sender, GeoCoordinate coordinate)
    {
        if (_map is not null && ReferenceEquals(sender, _map) && _request is { Completion.Task.IsCompleted: false })
        {
            _suppressPinRender = true;
            try
            {
                _viewModel.SelectDragged(coordinate);
            }
            finally
            {
                _suppressPinRender = false;
            }
        }
    }

    private void OnPickerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ListingLocationPickerViewModel.DraftLocation) && !_suppressPinRender)
        {
            RenderSelection();
        }
    }

    private void RenderSelection()
    {
        if (_map is not { } map)
        {
            return;
        }

        if (_selectionPin is not null)
        {
            map.Pins.Remove(_selectionPin);
            _selectionPin = null;
        }

        if (_viewModel.DraftLocation is { } location)
        {
            _selectionPin = new DraggableListingPin
            {
                IsDraggable = true,
                Label = AppResources.GetString("ListingLocation_PinLabel"),
                Location = new Location(location.Latitude, location.Longitude)
            };
            map.Pins.Add(_selectionPin);
        }
    }

#if ANDROID
    private static bool HasAndroidMapsKey()
    {
        var context = Microsoft.Maui.ApplicationModel.Platform.AppContext;
        var manager = context.PackageManager;
        var packageName = context.PackageName;
        if (manager is null || packageName is null)
        {
            return false;
        }

        const Android.Content.PM.PackageInfoFlags metadata = Android.Content.PM.PackageInfoFlags.MetaData;
        var info = OperatingSystem.IsAndroidVersionAtLeast(33)
            ? manager.GetApplicationInfo(packageName, Android.Content.PM.PackageManager.ApplicationInfoFlags.Of((long)metadata))
            : manager.GetApplicationInfo(packageName, metadata);
        var key = info?.MetaData?.GetString("com.google.android.geo.API_KEY");
        return !string.IsNullOrWhiteSpace(key) && key is not ("NO_KEY" or "YOUR-ACTUAL-GOOGLE-MAPS-API-KEY-HERE");
    }
#endif
}
