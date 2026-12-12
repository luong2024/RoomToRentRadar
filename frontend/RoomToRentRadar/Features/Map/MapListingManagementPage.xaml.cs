using RoomToRentRadar.Services.Api;

namespace RoomToRentRadar.Features.Map;

public partial class MapListingManagementPage : ContentPage
{
    private readonly MapListingManagementPageModel _viewModel;
    private readonly MapPublishPage _editor;
    private bool _reloadOnAppearance;

    public MapListingManagementPage(MapListingManagementPageModel viewModel, MapPublishPage editor)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
        _editor = editor;
    }

    public bool CanOpen => _viewModel.CanOpen;

    public void Prepare()
    {
        _viewModel.Reset();
        _reloadOnAppearance = true;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_reloadOnAppearance)
        {
            _reloadOnAppearance = false;
            await _viewModel.LoadAsync();
        }
    }

    protected override bool OnBackButtonPressed() => _viewModel.Busy || base.OnBackButtonPressed();

    private async void OnRoomSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.FirstOrDefault() is not ManagedMapRoom room) return;
        if (sender is CollectionView list) list.SelectedItem = null;
        await _viewModel.OpenAsync(room);
    }

    private async void OnEditClicked(object? sender, EventArgs e)
    {
        if (_viewModel.SelectedRoom is not { } room || !_viewModel.ShowOwnerActions) return;
        if (Navigation.ModalStack.Contains(_editor)) return;
        try
        {
            _editor.PrepareEdit(room);
            _reloadOnAppearance = true;
            await Navigation.PushModalAsync(_editor);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Could not open listing #{room.Id}: {ex.Message}");
            await DisplayAlertAsync("Chỉnh sửa tin", "Chưa mở được biểu mẫu. Hãy thử lại.", "Đóng");
        }
    }

    private async void OnCloseClicked(object? sender, EventArgs e)
    {
        if (!_viewModel.Busy)
            await Navigation.PopModalAsync();
    }
}
