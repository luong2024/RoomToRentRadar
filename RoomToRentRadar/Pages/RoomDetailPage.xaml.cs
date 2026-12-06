using System.ComponentModel;
using Microsoft.Maui.Controls;
using RoomToRentRadar.Models;
using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages;

public partial class RoomDetailPage : ContentPage
{
    public RoomDetailPage()
        : this(new RoomDetailPageModel())
    {
    }

    public RoomDetailPage(RoomDetailItem room)
        : this(new RoomDetailPageModel(room))
    {
    }

    public RoomDetailPage(RoomDetailPageModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        UpdateStatusBanner(viewModel.StatusBannerText);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RoomDetailPageModel.StatusBannerText) && sender is RoomDetailPageModel vm)
        {
            UpdateStatusBanner(vm.StatusBannerText);
        }
    }

    private void UpdateStatusBanner(string? text)
    {
        StatusBannerBorder.IsVisible = !string.IsNullOrWhiteSpace(text);
    }
}
