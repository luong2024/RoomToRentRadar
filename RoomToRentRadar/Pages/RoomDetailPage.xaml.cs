using System.Collections.Generic;
using System.ComponentModel;
using Microsoft.Maui.Controls;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Models;

namespace RoomToRentRadar.Pages;

public partial class RoomDetailPage : ContentPage, IQueryAttributable
{
    private readonly RoomDetailViewModel _viewModel;

    public RoomDetailPage(RoomDetailViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
        _viewModel.PropertyChanged += OnDetailChanged;
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        ClosePanorama();
        _ = _viewModel.ApplyNavigationParametersAsync(query);
    }

    private async void OnOpenGalleryClicked(object? sender, EventArgs e)
    {
        if (_viewModel.IsBusy || _viewModel.HasError || string.IsNullOrWhiteSpace(_viewModel.RoomId))
            return;

        await Shell.Current.GoToAsync("photo-gallery", new ShellNavigationQueryParameters
        {
            ["listingId"] = _viewModel.RoomId
        });
    }

    private async void OnOpenPanoramaClicked(object? sender, EventArgs e)
    {
        if (DetailPanorama.IsVisible)
        {
            ClosePanorama();
            return;
        }

        if (_viewModel.IsBusy || _viewModel.HasError || _viewModel.PanoramaUrl is not { Length: > 0 } url)
            return;

        var apiBaseUrl = DeviceInfo.Platform == DevicePlatform.Android
            ? "http://10.0.2.2:5000"
            : "http://localhost:5000";

        DetailHeroImage.IsVisible = false;
        DetailPanorama.IsVisible = true;
        DetailPanoramaButton.Text = "Thoát 360°";

        var source = await Viewer360Page.CreatePanoramaSourceAsync(PhotoGalleryItemModel.ResolveUrl(url, apiBaseUrl));
        if (DetailPanorama.IsVisible && _viewModel.PanoramaUrl == url)
            DetailPanorama.Source = source;
    }

    private void OnDetailPhotoTapped(object? sender, TappedEventArgs e) => ClosePanorama();

    private void OnDetailChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(RoomDetailViewModel.RoomId) or nameof(RoomDetailViewModel.PanoramaUrl))
            ClosePanorama();
    }

    private void ClosePanorama()
    {
        DetailPanorama.IsVisible = false;
        DetailPanorama.Source = null;
        DetailHeroImage.IsVisible = true;
        DetailPanoramaButton.Text = "Xem 360°";
    }
}
