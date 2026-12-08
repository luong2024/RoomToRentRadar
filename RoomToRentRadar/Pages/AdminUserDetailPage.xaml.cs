using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages;

public partial class AdminUserDetailPage : ContentPage, IQueryAttributable
{
    private readonly AdminUserDetailPageModel _viewModel;
    private string? _pendingUserId;
    private bool _loaded;

    public AdminUserDetailPage(AdminUserDetailPageModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("userId", out var raw) && raw is string userId)
        {
            _pendingUserId = Uri.UnescapeDataString(userId);
            _loaded = false;
        }
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        if (_loaded)
        {
            return;
        }

        _loaded = true;
        try
        {
            await _viewModel.InitializeAsync(_pendingUserId);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[AdminUserDetailPage] InitializeAsync failed: {ex.Message}");
        }
    }
}
