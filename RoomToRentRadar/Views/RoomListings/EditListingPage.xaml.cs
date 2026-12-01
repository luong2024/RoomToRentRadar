using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Models.MapSearch;
using RoomToRentRadar.Models.RoomListings;
using RoomToRentRadar.ViewModels.RoomListings;

namespace RoomToRentRadar.Views.RoomListings;

public partial class EditListingPage : ContentPage
{
    private readonly EditListingViewModel _viewModel;

    public EditListingPage(EditListingViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
        _viewModel.LocationPickerHandler = OpenLocationPickerAsync;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _ = _viewModel.InitializeIfNeededAsync();
    }

    private Task<ListingLocationPickerResult> OpenLocationPickerAsync(GeoCoordinate? initialLocation)
    {
        var services = Handler?.MauiContext?.Services ?? IPlatformApplication.Current?.Services;
        return services?.GetService<ListingLocationPickerPage>() is { } picker
            ? picker.PickAsync(this, initialLocation)
            : Task.FromResult(new ListingLocationPickerResult(ListingLocationPickerOutcome.Failed));
    }
}
