using RoomToRentRadar.Services;

namespace RoomToRentRadar.Pages;

public partial class RoomListPage : ContentPage
{
    private readonly RoomListViewModel _viewModel;
    private readonly IListingNotificationsApiService _notifications;
    private readonly IAuthSessionService _session;

    public RoomListViewModel ViewModel => _viewModel;

    public RoomListPage(RoomListViewModel viewModel, IListingNotificationsApiService notifications, IAuthSessionService session)
    {
        _viewModel = viewModel;
        _notifications = notifications;
        _session = session;
        BindingContext = viewModel;
        InitializeComponent();
    }

    private async void OnNotificationsClicked(object? sender, EventArgs e)
    {
        NotificationsButton.IsEnabled = false;
        try
        {
            if (!_session.IsAuthenticated) { await Shell.Current.GoToAsync("login"); return; }
            if (_session.UserRole != "Student" || _session.UserId is not { } userId) return;
            var entries = await _notifications.GetAsync(userId);
            var recent = entries.OrderByDescending(entry => entry.SentAt).Take(3).ToArray();
            var message = recent.Length == 0
                ? "Chưa có thông báo phòng mới từ tìm kiếm đã lưu."
                : string.Join("\n\n", recent.Select(entry => $"{entry.Title}\n{entry.Body}"));
            await DisplayAlertAsync("Thông báo phòng mới", message, "Đóng");
        }
        catch (Exception exception)
        {
            System.Diagnostics.Debug.WriteLine(exception);
            await DisplayAlertAsync("Thông báo phòng mới", "Không tải được thông báo. Vui lòng thử lại.", "Đóng");
        }
        finally
        {
            NotificationsButton.IsEnabled = true;
        }
    }

    private async void OnSupermarketClicked(object? sender, EventArgs e)
    {
        try
        {
            await DisplayAlertAsync("Gần siêu thị", "Hiện chưa có dữ liệu khoảng cách từ phòng đến siêu thị để lọc.", "Đóng");
        }
        catch (Exception exception)
        {
            System.Diagnostics.Debug.WriteLine(exception);
        }
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_viewModel.Listings.Count == 0 && !_viewModel.IsLoading)
        {
            await _viewModel.LoadInitialListingsAsync();
        }
        else if (_viewModel.Listings.Count > 0)
        {
            await _viewModel.SyncFavouriteStatesAsync();
        }
    }
}
