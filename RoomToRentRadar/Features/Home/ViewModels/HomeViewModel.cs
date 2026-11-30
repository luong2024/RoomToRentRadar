using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;

namespace RoomToRentRadar.Features.Home.ViewModels;

public partial class HomeViewModel : ObservableObject
{
    private readonly INavigationService _navigationService;

    public HomeViewModel(INavigationService navigationService)
    {
        ArgumentNullException.ThrowIfNull(navigationService);
        _navigationService = navigationService;
    }

    [ObservableProperty]
    public partial string Title { get; set; } = "RoomToRentRadar";

    [ObservableProperty]
    public partial string Subtitle { get; set; } = "Tìm phòng trọ lý tưởng quanh ĐH CNTT&TT (ICTU)";

    [ObservableProperty]
    public partial string QuickSearchText { get; set; } = string.Empty;

    [RelayCommand]
    public async Task ExploreRoomsAsync()
    {
        await QuickFilterAsync(QuickSearchText);
    }

    [RelayCommand]
    public async Task SearchFromHomeAsync()
    {
        await QuickFilterAsync(QuickSearchText);
    }

    [RelayCommand]
    public async Task QuickFilterAsync(string? keyword)
    {
        var trimmed = keyword?.Trim() ?? string.Empty;
        var route = string.IsNullOrEmpty(trimmed)
            ? $"//{AppRoutes.RoomListings}"
            : $"//{AppRoutes.RoomListings}?search={Uri.EscapeDataString(trimmed)}";

        await _navigationService.GoToAsync(route);
    }
}
