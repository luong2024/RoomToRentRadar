using System.Collections.Generic;
using System.ComponentModel;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Controls;
using RoomToRentRadar.Models;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Services;

namespace RoomToRentRadar.Pages;

public partial class RoomDetailPage : ContentPage, IQueryAttributable
{
    private readonly RoomDetailViewModel _viewModel;
    private readonly RadarApiEndpoint _apiEndpoint;
    private readonly ILogger<RoomDetailPage> _logger;
    private readonly ReportListingViewModel _reportViewModel;
    private readonly IAuthSessionService _session;
    private bool _isOpeningGallery;
    private int _panoramaLoadVersion;

    public RoomDetailPage(RoomDetailViewModel viewModel, RadarApiEndpoint apiEndpoint,
        ILogger<RoomDetailPage> logger, ReportListingViewModel reportViewModel, IAuthSessionService session)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _apiEndpoint = apiEndpoint;
        _logger = logger;
        _reportViewModel = reportViewModel;
        _session = session;
        BindingContext = _viewModel;
        ReportSheet.BindingContext = _reportViewModel;
        _viewModel.PropertyChanged += OnDetailChanged;
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        ClosePanorama();
        _reportViewModel.Close();
        _ = _viewModel.ApplyNavigationParametersAsync(query);
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _ = _viewModel.LoadRoomDetailAsync(_viewModel.RoomId);
    }

    private async void OnReportListingClicked(object? sender, EventArgs e)
    {
        try
        {
            if (!_session.IsAuthenticated) { await Shell.Current.GoToAsync("login"); return; }
            if (_session.UserRole != "Student") { await DisplayAlertAsync("Quyền truy cập", "Chức năng dành cho sinh viên.", "Đóng"); return; }
            if (!_viewModel.IsBusy && !_viewModel.HasError)
                _reportViewModel.Open(_viewModel.RoomId, _viewModel.Title);
        }
        catch (Exception ex) { _logger.LogWarning(ex, "Could not open report."); }
    }

    protected override bool OnBackButtonPressed()
    {
        if (!_reportViewModel.IsOpen) return base.OnBackButtonPressed();

        _reportViewModel.Close();
        return true;
    }

    private async void OnOpenGalleryClicked(object? sender, EventArgs e)
    {
        var roomId = _viewModel.RoomId;
        if (_isOpeningGallery || _viewModel.IsBusy || _viewModel.HasError || string.IsNullOrWhiteSpace(roomId))
            return;

        _isOpeningGallery = true;
        PhotoActionError.IsVisible = false;
        try
        {
            await Shell.Current.GoToAsync("photo-gallery", new ShellNavigationQueryParameters
            {
                ["listingId"] = roomId
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not open the gallery for listing {RoomId}.", roomId);
            ShowPhotoActionError("Không thể mở thư viện ảnh. Vui lòng thử lại.");
        }
        finally
        {
            _isOpeningGallery = false;
        }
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

        var loadVersion = ++_panoramaLoadVersion;
        PhotoActionError.IsVisible = false;
        DetailHeroImage.IsVisible = false;
        DetailPanorama.IsVisible = true;
        DetailPanoramaButton.Text = "Thoát 360°";

        try
        {
            var photoUrl = PhotoGalleryItemModel.ResolveUrl(url, _apiEndpoint.BaseAddress.AbsoluteUri);
            var source = await Viewer360Page.CreatePanoramaSourceAsync(photoUrl);
            if (loadVersion == _panoramaLoadVersion)
                DetailPanorama.Source = source;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not open the inline panorama.");
            if (loadVersion == _panoramaLoadVersion)
            {
                ClosePanorama();
                ShowPhotoActionError("Không thể mở ảnh 360°. Vui lòng thử lại.");
            }
        }
    }

    private void OnDetailPhotoTapped(object? sender, TappedEventArgs e) => ClosePanorama();

    private void OnDetailChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(RoomDetailViewModel.RoomId) or nameof(RoomDetailViewModel.PanoramaUrl))
            ClosePanorama();

        if (e.PropertyName == nameof(RoomDetailViewModel.RoomId))
            _reportViewModel.Close();
    }

    private void ClosePanorama()
    {
        _panoramaLoadVersion++;
        DetailPanorama.IsVisible = false;
        DetailPanorama.Source = null;
        DetailHeroImage.IsVisible = true;
        DetailPanoramaButton.Text = "Xem 360°";
        PhotoActionError.IsVisible = false;
    }

    private void ShowPhotoActionError(string message)
    {
        PhotoActionError.Text = message;
        PhotoActionError.IsVisible = true;
    }
}
