using RoomToRentRadar.Services.Api;

namespace RoomToRentRadar.Features.Map;

public partial class MapPublishPage : ContentPage
{
    private readonly MapPublishPageModel _viewModel;

    public MapPublishPage(MapPublishPageModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    public bool CanPublish => _viewModel.CanPublish;

    public void Prepare(double latitude, double longitude) => _viewModel.Prepare(latitude, longitude);

    public void PrepareEdit(ManagedMapRoom room) => _viewModel.PrepareEdit(room);

    private void OnLocationNavigating(object? sender, WebNavigatingEventArgs e)
    {
        if (!Uri.TryCreate(e.Url, UriKind.Absolute, out var uri) ||
            uri.Scheme != "rtr" || uri.Host != "listing-location") return;
        e.Cancel = true;
        if (PublishLocationMap.TryRead(uri, out var latitude, out var longitude, out var address))
            _viewModel.SetPosition(latitude, longitude, address);
    }

    protected override bool OnBackButtonPressed() => _viewModel.Busy || base.OnBackButtonPressed();

    private async void OnCloseClicked(object? sender, EventArgs e)
    {
        if (!_viewModel.Busy)
            await Navigation.PopModalAsync();
    }
}
