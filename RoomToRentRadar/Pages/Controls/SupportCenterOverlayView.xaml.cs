using System;
using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Services;

namespace RoomToRentRadar.Pages.Controls;

public partial class SupportCenterOverlayView : ContentView
{
    private readonly SupportCenterViewModel _viewModel;

    public SupportCenterOverlayView()
    {
        InitializeComponent();

        var services = Application.Current?.Handler?.MauiContext?.Services;
        _viewModel = services?.GetService<SupportCenterViewModel>()
            ?? new SupportCenterViewModel(new MockSupportCenterService());

        OverlayRootGrid.BindingContext = _viewModel;
        Loaded += OnOverlayLoaded;
        Unloaded += OnOverlayUnloaded;
        UpdateOverlayBounds();
    }

    private void OnOverlayLoaded(object? sender, EventArgs e)
    {
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        UpdateOverlayBounds();
    }

    private void OnOverlayUnloaded(object? sender, EventArgs e)
    {
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(SupportCenterViewModel.IsDrawerOpen) or nameof(SupportCenterViewModel.HasToast)))
        {
            return;
        }

        if (Dispatcher.IsDispatchRequired)
        {
            Dispatcher.Dispatch(UpdateOverlayBounds);
            return;
        }

        UpdateOverlayBounds();
    }

    private void UpdateOverlayBounds()
    {
        if (_viewModel.IsDrawerOpen)
        {
            HorizontalOptions = LayoutOptions.Fill;
            VerticalOptions = LayoutOptions.Fill;
            return;
        }

        if (_viewModel.HasToast)
        {
            HorizontalOptions = LayoutOptions.Fill;
            VerticalOptions = LayoutOptions.End;
            return;
        }

        HorizontalOptions = LayoutOptions.End;
        VerticalOptions = LayoutOptions.End;
    }
}
