using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.PageModels;

public partial class SafetyZonesViewModel(
    ISafetyZonesApiService safetyZonesApi,
    ILogger<SafetyZonesViewModel> logger) : ObservableObject
{
    private bool _hasLoaded;

    [ObservableProperty] private bool _isEnabled;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _hasLoadError;
    [ObservableProperty] private string _message = string.Empty;
    [ObservableProperty] private string _disclaimer = string.Empty;
    [ObservableProperty] private IReadOnlyList<SafetyZoneFeatureDto> _zones = [];
    [ObservableProperty] private IReadOnlyList<SafetyZoneTierInfo> _legend = SafetyZoneTiers.Legend;

    partial void OnIsEnabledChanged(bool value)
    {
        if (value && !_hasLoaded)
            LoadZonesCommand.Execute(null);
        else if (value)
            Message = Zones.Count == 0 ? "Chưa có dữ liệu đánh giá khu vực." : "Chạm vào vùng màu để xem ghi chú.";
    }

    [RelayCommand]
    private async Task LoadZonesAsync()
    {
        if (!IsEnabled || IsLoading) return;

        IsLoading = true;
        HasLoadError = false;
        Message = string.Empty;
        try
        {
            var response = await safetyZonesApi.GetZonesAsync();
            Zones = response.Features.Where(HasValidBoundary).ToArray();
            Legend = response.Legend;
            Disclaimer = response.Disclaimer;
            _hasLoaded = true;
            Message = Zones.Count == 0 ? "Chưa có dữ liệu đánh giá khu vực." : "Chạm vào vùng màu để xem ghi chú.";
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not load safety zones.");
            HasLoadError = true;
            Message = "Không tải được dữ liệu an toàn khu vực.";
        }
        finally
        {
            IsLoading = false;
        }
    }

    public void SelectZone(double latitude, double longitude)
    {
        if (!IsEnabled || IsLoading || HasLoadError) return;

        var zone = Zones.FirstOrDefault(feature =>
            GeoPolygonHelper.IsPointInPolygon(latitude, longitude, feature.Geometry.Coordinates[0]));
        Message = zone is null
            ? "Vị trí này chưa có đánh giá khu vực."
            : $"{zone.Properties.Name} · {zone.Properties.Label}\n{zone.Properties.Note}";
    }

    private static bool HasValidBoundary(SafetyZoneFeatureDto feature) =>
        SafetyZoneTiers.Normalize(feature.Properties.Tier) is not null
        && feature.Geometry is { Type: "Polygon", Coordinates.Count: 1 }
        && feature.Geometry.Coordinates[0] is { Count: >= 4 } ring
        && ring.All(point => point is { Length: >= 2 }
            && point[0] is >= -180 and <= 180 && point[1] is >= -90 and <= 90);
}
