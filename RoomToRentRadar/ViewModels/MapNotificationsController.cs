using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Services.ErrorHandling;

namespace RoomToRentRadar.ViewModels;

internal sealed partial class MapNotificationsController : ObservableObject
{
    private readonly INotificationsApiClient _apiClient;
    private readonly IErrorHandler _errorHandler;
    private readonly Action<string> _setStatus;

    public MapNotificationsController(
        INotificationsApiClient apiClient,
        IErrorHandler errorHandler,
        Action<string> setStatus)
    {
        _apiClient = apiClient;
        _errorHandler = errorHandler;
        _setStatus = setStatus;
    }

    public ObservableCollection<MapNotificationItem> Items { get; } = [];

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    public bool HasNotifications => Items.Count > 0;

    public string Title => HasNotifications ? $"Thông báo · {Items.Count}" : "Thông báo";

    public async Task RefreshAsync()
    {
        if (IsBusy)
            return;

        IsBusy = true;
        try
        {
            var notifications = await _apiClient.GetNotificationsAsync();
            Items.Clear();
            foreach (var notification in notifications)
                Items.Add(new MapNotificationItem(notification));
        }
        catch (Exception ex)
        {
            _setStatus("Không thể tải thông báo. Vui lòng thử lại.");
            _errorHandler.HandleError(ex);
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(HasNotifications));
            OnPropertyChanged(nameof(Title));
        }
    }
}
