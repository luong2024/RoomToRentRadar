using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Localization;

namespace RoomToRentRadar.ViewModels.Home;

public partial class HomeViewModel : ObservableObject
{
    private readonly INavigationService _navigationService;
    private readonly IAuthSessionState? _sessionService;

    public HomeViewModel(
        INavigationService navigationService,
        IAuthSessionState? sessionService = null)
    {
        ArgumentNullException.ThrowIfNull(navigationService);

        _navigationService = navigationService;
        _sessionService = sessionService;
        UpdateLocalizedStrings();
        LocalizationResourceManager.Instance.PropertyChanged += (_, _) => UpdateLocalizedStrings();

        if (_sessionService != null)
        {
            _sessionService.CurrentUserChanged += (_, _) => UpdateAuthState();
            UpdateAuthState();
        }
    }

    private void UpdateLocalizedStrings()
    {
        Title = LocalizationResourceManager.Instance["App_Name"];
        Subtitle = LocalizationResourceManager.Instance["Home_Subtitle"];
    }

    [ObservableProperty]
    public partial string Title { get; set; } = "RoomToRentRadar";

    [ObservableProperty]
    public partial string Subtitle { get; set; } = "Find your ideal room around ICTU campus";

    [ObservableProperty]
    public partial string QuickSearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsAuthenticated { get; set; }

    [ObservableProperty]
    public partial bool IsNotAuthenticated { get; set; } = true;

    private void UpdateAuthState()
    {
        void Apply()
        {
            IsAuthenticated = _sessionService?.IsAuthenticated == true;
            IsNotAuthenticated = !IsAuthenticated;
        }

        try
        {
            if (MainThread.IsMainThread)
            {
                Apply();
            }
            else
            {
                MainThread.BeginInvokeOnMainThread(Apply);
            }
        }
        catch
        {
            Apply();
        }
    }

    [RelayCommand]
    public void OpenMenu()
    {
        _navigationService.OpenFlyout();
    }

    [RelayCommand]
    public Task OpenNotificationsAsync() => NavigateToRouteAsync(AppRoutes.RentalInbox);

    [RelayCommand]
    public async Task OpenProfile()
    {
        await NavigateToRouteAsync($"//{AppRoutes.Profile}");
    }

    [RelayCommand]
    public async Task NavigateToAuthAsync()
    {
        await NavigateToRouteAsync("//auth/login");
    }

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

        await NavigateToRouteAsync(route);
    }

    private Task NavigateToRouteAsync(string route) =>
        _navigationService.GoToAsync(route);
}
