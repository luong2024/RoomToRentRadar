using Microsoft.Maui.ApplicationModel;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Pages.Controls.Gallery.Models;
using RoomToRentRadar.Services.Media.Core;

namespace RoomToRentRadar.Pages;

public partial class RoomGalleryPage : ContentPage
{
    private readonly RoomGalleryPageModel _viewModel;
    private AppTheme _previousUserAppTheme = AppTheme.Unspecified;
    private bool _themeOverridden;
    private bool _initialized;
    private bool _disposed;

    public RoomGalleryPage(RoomGalleryPageModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = viewModel;

        _viewModel.MotionReading += OnMotionReading;
        Panorama.LoadFailed += OnPanoramaLoadFailed;
        PhotoView.SwipedLeft += OnSwipeLeft;
        PhotoView.SwipedRight += OnSwipeRight;
        Unloaded += OnUnloaded;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        // SCR-ROOM-02/03 are full-screen dark media views; keep shared light/dark feedback controls readable.
        if (!_themeOverridden)
        {
            _previousUserAppTheme = Application.Current?.UserAppTheme ?? AppTheme.Unspecified;
            if (Application.Current is not null)
            {
                Application.Current.UserAppTheme = AppTheme.Dark;
            }

            _themeOverridden = true;
        }

        Panorama.Refresh();

        // Re-appearing after backgrounding must keep the photos and the selected index.
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        await _viewModel.InitializeCommand.ExecuteAsync(null);
    }

    protected override void OnDisappearing()
    {
        _viewModel.StopMotion();
        Panorama.DisposeViewer();
        RestoreTheme();
        base.OnDisappearing();
    }

    private void RestoreTheme()
    {
        if (!_themeOverridden)
        {
            return;
        }

        if (Application.Current is not null)
        {
            Application.Current.UserAppTheme = _previousUserAppTheme;
        }

        _themeOverridden = false;
    }

    private void OnUnloaded(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _viewModel.MotionReading -= OnMotionReading;
        Panorama.LoadFailed -= OnPanoramaLoadFailed;
        PhotoView.SwipedLeft -= OnSwipeLeft;
        PhotoView.SwipedRight -= OnSwipeRight;
        _viewModel.Dispose();
        RestoreTheme();
    }

    private void OnMotionReading(MotionAngles angles)
    {
        MainThread.BeginInvokeOnMainThread(() => Panorama.UpdateMotion(angles.YawDegrees, angles.PitchDegrees));
    }

    private async void OnPanoramaLoadFailed(object? sender, EventArgs e)
    {
        await _viewModel.HandlePanoramaLoadFailedCommand.ExecuteAsync(null);
    }

    private async void OnThumbnailTapped(object? sender, TappedEventArgs e)
    {
        if (sender is BindableObject { BindingContext: GalleryPhotoItem item })
        {
            await _viewModel.SelectPhotoAsync(item);
        }
    }

    private async void OnSwipeLeft(object? sender, EventArgs e)
    {
        if (_viewModel.CanSwipe)
        {
            await _viewModel.NextCommand.ExecuteAsync(null);
        }
    }

    private async void OnSwipeRight(object? sender, EventArgs e)
    {
        if (_viewModel.CanSwipe)
        {
            await _viewModel.PreviousCommand.ExecuteAsync(null);
        }
    }
}
