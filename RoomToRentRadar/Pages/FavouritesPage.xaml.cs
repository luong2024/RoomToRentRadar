using System.Collections.Generic;
using System.Linq;
using Microsoft.Maui.Controls;
using RoomToRentRadar.Models;
using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages;

public partial class FavouritesPage : ContentPage
{
    private readonly FavouritesViewModel _viewModel;
    private CancellationTokenSource? _recommendationLoad;

    public FavouritesViewModel ViewModel => _viewModel;
    public SavedRecommendationsViewModel Recommendations { get; }

    public FavouritesPage(FavouritesViewModel viewModel, SavedRecommendationsViewModel recommendations)
    {
        _viewModel = viewModel;
        Recommendations = recommendations;
        BindingContext = _viewModel;
        InitializeComponent();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        var load = new CancellationTokenSource();
        _recommendationLoad = load;
        try
        {
            await Task.WhenAll(_viewModel.LoadFavouritesAsync(), Recommendations.LoadAsync(load.Token));
        }
        catch (Exception exception)
        {
            System.Diagnostics.Debug.WriteLine(exception);
        }
        finally
        {
            if (_recommendationLoad == load)
                _recommendationLoad = null;
            load.Dispose();
        }
    }

    protected override void OnDisappearing()
    {
        _recommendationLoad?.Cancel();
        base.OnDisappearing();
    }

    private async void OnFavouriteSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.FirstOrDefault() is not RoomListingItemModel selected)
            return;

        if (sender is CollectionView cv)
        {
            cv.SelectedItem = null;
        }

        if (Shell.Current is not null)
        {
            await Shell.Current.GoToAsync("roomdetail", new Dictionary<string, object>
            {
                ["id"] = selected.Id
            });
        }
    }
}
