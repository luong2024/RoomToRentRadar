using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Models.RoomDetails;
using RoomToRentRadar.Services.RoomDetails;

namespace RoomToRentRadar.ViewModels.RoomDetails;

internal partial class RoomTravelViewModel : ObservableObject
{
    private readonly Func<RoomDetailModel?> _getRoom;
    private readonly IErrorHandler _errorHandler;
    private readonly ITravelTimeService? _travelTimeService;
    private CancellationTokenSource? _travelCts;
    private bool _travelPageActive = true;

    internal RoomTravelViewModel(Func<RoomDetailModel?> getRoom, IErrorHandler errorHandler, ITravelTimeService? travelTimeService)
    {
        _getRoom = getRoom;
        _errorHandler = errorHandler;
        _travelTimeService = travelTimeService;
    }

    internal bool IsPageActive => _travelPageActive;

    [ObservableProperty] public partial string DestinationLatitude { get; set; } = string.Empty;
    [ObservableProperty] public partial string DestinationLongitude { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsTravelInfoLoading { get; set; }
    [ObservableProperty] public partial string TravelInfoMessage { get; set; } = LocalizationResourceManager.Instance["G4_RoomStatus_0"];
    [ObservableProperty] public partial string DistanceText { get; set; } = string.Empty;
    [ObservableProperty] public partial string TravelTimeText { get; set; } = string.Empty;

    partial void OnDestinationLatitudeChanged(string value) => CancelTravelInfo();
    partial void OnDestinationLongitudeChanged(string value) => CancelTravelInfo();

    public string DestinationCoordinates =>
        string.IsNullOrEmpty(DestinationLatitude) || string.IsNullOrEmpty(DestinationLongitude)
            ? LocalizationResourceManager.Instance["G4_RoomStatus_16"]
            : string.Format(LocalizationResourceManager.Instance["RoomTravel_DestinationFormat"], DestinationLatitude, DestinationLongitude);

    public async Task SelectDestinationAsync(double latitude, double longitude)
    {
        DestinationLatitude = latitude.ToString("F6", CultureInfo.InvariantCulture);
        DestinationLongitude = longitude.ToString("F6", CultureInfo.InvariantCulture);
        OnPropertyChanged(nameof(DestinationCoordinates));
        await LoadTravelInfoAsync();
    }
    public void CancelTravelInfo()
    {
        var previous = Interlocked.Exchange(ref _travelCts, null);
        previous?.Cancel();
        IsTravelInfoLoading = false;
        DistanceText = string.Empty;
        TravelTimeText = string.Empty;
        TravelInfoMessage = LocalizationResourceManager.Instance["G4_RoomStatus_1"];
    }

    public void PauseTravelInfo()
    {
        _travelPageActive = false;
        CancelTravelInfo();
    }

    public void ResumeTravelInfo() => _travelPageActive = true;

    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task LoadTravelInfoAsync()
    {
        CancelTravelInfo();
        var room = _getRoom();
        if (room is null || _travelTimeService is null ||
            !double.TryParse(DestinationLatitude, NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) ||
            !double.TryParse(DestinationLongitude, NumberStyles.Float, CultureInfo.InvariantCulture, out var lon))
        {
            TravelInfoMessage = LocalizationResourceManager.Instance["G4_RoomStatus_1"];
            return;
        }

        var current = new CancellationTokenSource();
        _travelCts = current;
        IsTravelInfoLoading = true;
        TravelInfoMessage = LocalizationResourceManager.Instance["G4_RoomStatus_2"];
        try
        {
            var info = await _travelTimeService.GetAsync(room.Id, room.Latitude, room.Longitude, lat, lon, current.Token);
            if (current.IsCancellationRequested || !ReferenceEquals(_travelCts, current) || !ReferenceEquals(_getRoom(), room)) return;
            if (info is null)
            {
                TravelInfoMessage = LocalizationResourceManager.Instance["G4_RoomStatus_3"];
                return;
            }
            DistanceText = $"{info.DistanceKm:0.0} km";
            TravelTimeText = info.IsFallback ? LocalizationResourceManager.Instance["G4_RoomStatus_4"] : string.Format(LocalizationResourceManager.Instance["RoomTravel_DrivingMinutesFormat"], info.DurationMinutes);
            TravelInfoMessage = info.IsFallback ? LocalizationResourceManager.Instance["G4_RoomStatus_5"] : LocalizationResourceManager.Instance["G4_RoomStatus_6"];
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (ReferenceEquals(_travelCts, current))
            {
                TravelInfoMessage = LocalizationResourceManager.Instance["G4_RoomStatus_7"];
                _errorHandler.HandleError(ex);
            }
        }
        finally
        {
            if (ReferenceEquals(_travelCts, current))
            {
                _travelCts = null;
                IsTravelInfoLoading = false;
            }
            current.Dispose();
        }
    }

}
