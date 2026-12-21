using CommunityToolkit.Maui;
using CommunityToolkit.Maui.Extensions;
using Microsoft.Maui.Controls.Shapes;
using RoomToRentRadar.Models.RoomDetails;
using RoomToRentRadar.ViewModels.RoomDetails;
using System.ComponentModel;
using System.Globalization;
#if ANDROID || IOS || MACCATALYST
using Microsoft.Maui.Controls.Maps;
using Microsoft.Maui.Maps;
#endif

namespace RoomToRentRadar.Views.RoomDetails;

public partial class RoomDetailPage : ContentPage
{
#if ANDROID || IOS || MACCATALYST
    private readonly Microsoft.Maui.Controls.Maps.Map _destinationMap = new();
    private Pin? _destinationPin;
    private int _searchVersion;
#endif
    public RoomDetailPage(RoomDetailViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
        viewModel.ReportDialogHandler = OpenReportDialogAsync;
#if ANDROID || IOS || MACCATALYST
        DestinationMapHost.Content = _destinationMap;
        _destinationMap.MapClicked += OnDestinationMapClicked;
        _destinationMap.Loaded += (_, _) => ShowRoomOnMap();
#if ANDROID
        _destinationMap.HandlerChanged += OnDestinationMapHandlerChanged;
#endif
#else
        DestinationMapHost.IsVisible = false;
        DestinationSearch.IsVisible = false;
        OpenDirectionsButton.IsVisible = false;
        MapStatus.Text = RoomToRentRadar.Core.Localization.LocalizationResourceManager.Instance["RoomMap_0"];
#endif
    }

    protected override bool OnBackButtonPressed()
    {
        if (BindingContext is RoomDetailViewModel vm)
        {
            if (vm.IsEditHouseRulesVisible)
            {
                vm.CloseEditHouseRulesCommand.Execute(null);
                return true;
            }

            if (vm.IsHouseRulesHistoryVisible)
            {
                vm.CloseHouseRulesHistoryCommand.Execute(null);
                return true;
            }
        }

        return base.OnBackButtonPressed();
    }

    private async Task<ReportListingDialogResult?> OpenReportDialogAsync(string roomId, string roomTitle)
    {
        var availableWidth = Width > 0 ? Width : 640;
        var availableHeight = Height > 0 ? Height : 680;
        var popupWidth = Math.Clamp(availableWidth * 0.90, 280, 580);
        var popupMaxHeight = Math.Clamp(availableHeight * 0.86, 300, 620);
        var columnCount = popupWidth >= 460 ? 2 : 1;

        var popup = new ReportListingPopup(roomTitle, popupWidth, popupMaxHeight, columnCount);
        var options = new PopupOptions
        {
            Shape = new RoundRectangle { CornerRadius = new CornerRadius(20) },
            PageOverlayColor = Color.FromArgb("#80000000")
        };
        _ = this.ShowPopupAsync(popup, options);
        return await popup.WaitForResultAsync();
    }

    protected override void OnDisappearing()
    {
#if ANDROID || IOS || MACCATALYST
        _searchVersion++;
        if (BindingContext is RoomDetailViewModel vm) vm.PropertyChanged -= OnViewModelPropertyChanged;
#endif
        (BindingContext as RoomDetailViewModel)?.SetPageActive(false);
        (BindingContext as RoomDetailViewModel)?.PauseTravelInfo();
        base.OnDisappearing();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is RoomDetailViewModel viewModel)
        {
#if ANDROID || IOS || MACCATALYST
            viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            viewModel.PropertyChanged += OnViewModelPropertyChanged;
            ShowRoomOnMap();
#endif
            viewModel.SetPageActive(true);
            viewModel.ResumeTravelInfo();
            viewModel.RefreshComparison();
            _ = viewModel.RefreshActiveDepositStatusAsync();
            _ = viewModel.RefreshForSessionChangeIfNeededAsync();
            if (viewModel.Room is not null) _ = viewModel.LoadTravelInfoAsync();
        }
    }

    private async void OnDestinationSearch(object? sender, EventArgs e)
    {
#if ANDROID || IOS || MACCATALYST
        var search = DestinationSearch.Text?.Trim();
        if (string.IsNullOrEmpty(search)) return;
        var version = ++_searchVersion;
        MapStatus.Text = RoomToRentRadar.Core.Localization.LocalizationResourceManager.Instance["RoomMap_1"];
        try
        {
            var locations = await Geocoding.Default.GetLocationsAsync(search);
            if (version != _searchVersion) return;
            var location = locations?.FirstOrDefault();
            if (location is null)
            {
                MapStatus.Text = RoomToRentRadar.Core.Localization.LocalizationResourceManager.Instance["RoomMap_2"];
                return;
            }
            _destinationMap.MoveToRegion(MapSpan.FromCenterAndRadius(location, Distance.FromKilometers(1)));
            MapStatus.Text = RoomToRentRadar.Core.Localization.LocalizationResourceManager.Instance["RoomMap_3"];
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Destination search failed: {ex.Message}");
            if (version == _searchVersion) MapStatus.Text = RoomToRentRadar.Core.Localization.LocalizationResourceManager.Instance["RoomMap_4"];
        }
#else
        await Task.CompletedTask;
#endif
    }

    private async void OnOpenDirectionsClicked(object? sender, EventArgs e)
    {
#if ANDROID || IOS || MACCATALYST
        if (BindingContext is not RoomDetailViewModel { Room: { } room } ||
            room.Latitude is not double lat || room.Longitude is not double lon ||
            !double.IsFinite(lat) || !double.IsFinite(lon) || lat is < -90 or > 90 || lon is < -180 or > 180 ||
            _destinationPin?.Location is not { } destination)
            return;

        var origin = $"{lat.ToString("R", CultureInfo.InvariantCulture)},{lon.ToString("R", CultureInfo.InvariantCulture)}";
        var target = $"{destination.Latitude.ToString("R", CultureInfo.InvariantCulture)},{destination.Longitude.ToString("R", CultureInfo.InvariantCulture)}";
        var uri = new Uri($"https://www.google.com/maps/dir/?api=1&origin={origin}&destination={target}&travelmode=driving");
        try
        {
            if (!await Launcher.Default.OpenAsync(uri))
                await DisplayAlert("Google Maps", "Unable to open directions.", "OK");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Unable to open directions: {ex.Message}");
            await DisplayAlert("Google Maps", "Unable to open directions.", "OK");
        }
#else
        await Task.CompletedTask;
#endif
    }

#if ANDROID
    private void OnDestinationMapHandlerChanged(object? sender, EventArgs e)
    {
        if (_destinationMap.Handler?.PlatformView is Android.Gms.Maps.MapView mapView)
            mapView.GetMapAsync(new DisableMapToolbarCallback());
    }

    private sealed class DisableMapToolbarCallback : Java.Lang.Object, Android.Gms.Maps.IOnMapReadyCallback
    {
        public void OnMapReady(Android.Gms.Maps.GoogleMap map) => map.UiSettings.MapToolbarEnabled = false;
    }
#endif

#if ANDROID || IOS || MACCATALYST
    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RoomDetailViewModel.Room))
        {
            _searchVersion++;
            _destinationPin = null;
            OpenDirectionsButton.IsEnabled = false;
            ShowRoomOnMap();
        }
    }

    private void ShowRoomOnMap()
    {
        if (BindingContext is not RoomDetailViewModel { Room: { } room } ||
            room.Latitude is not double lat || room.Longitude is not double lon ||
            !double.IsFinite(lat) || !double.IsFinite(lon) || lat is < -90 or > 90 || lon is < -180 or > 180)
        {
            _destinationMap.Pins.Clear();
            _destinationPin = null;
            OpenDirectionsButton.IsEnabled = false;
            MapStatus.Text = RoomToRentRadar.Core.Localization.LocalizationResourceManager.Instance["RoomMap_5"];
            return;
        }

        var location = new Location(lat, lon);
        _destinationMap.Pins.Clear();
        _destinationMap.Pins.Add(new Pin { Label = RoomToRentRadar.Core.Localization.LocalizationResourceManager.Instance["RoomMap_6"], Location = location });
        if (_destinationPin is not null) _destinationMap.Pins.Add(_destinationPin);
        _destinationMap.MoveToRegion(MapSpan.FromCenterAndRadius(location, Distance.FromKilometers(2)));
        MapStatus.Text = RoomToRentRadar.Core.Localization.LocalizationResourceManager.Instance["RoomMap_3"];
    }

    private async void OnDestinationMapClicked(object? sender, MapClickedEventArgs e)
    {
        if (BindingContext is not RoomDetailViewModel vm || vm.Room is null) return;
        _searchVersion++;
        if (_destinationPin is not null) _destinationMap.Pins.Remove(_destinationPin);
        _destinationPin = new Pin { Label = RoomToRentRadar.Core.Localization.LocalizationResourceManager.Instance["RoomMap_7"], Location = e.Location };
        _destinationMap.Pins.Add(_destinationPin);
        OpenDirectionsButton.IsEnabled = true;
        MapStatus.Text = RoomToRentRadar.Core.Localization.LocalizationResourceManager.Instance["RoomMap_8"];
        await vm.SelectDestinationAsync(e.Location.Latitude, e.Location.Longitude);
    }
#endif
}
