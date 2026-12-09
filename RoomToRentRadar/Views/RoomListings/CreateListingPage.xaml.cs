using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Services.RoomListings;
using RoomToRentRadar.ViewModels.RoomListings;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Models.MapSearch;
using RoomToRentRadar.Models.RoomListings;

namespace RoomToRentRadar.Views.RoomListings;

public partial class CreateListingPage : ContentPage
{
    private readonly CreateListingViewModel _viewModel;
    private bool _isInitialized;

    public CreateListingPage() : this(ResolveViewModel())
    {
    }

    public CreateListingPage(CreateListingViewModel viewModel)
    {
        _viewModel = viewModel;
        InitializeComponent();
        BindingContext = _viewModel;
        _isInitialized = true;
        _viewModel.LocationPickerHandler = initialLocation => ListingPageUiHelper.OpenLocationPickerAsync(this, initialLocation);
        _viewModel.ResultPopupHandler = (title, message, isSuccess) => ListingPageUiHelper.ShowResultPopupAsync(this, title, message, isSuccess);
        _viewModel.IsPageActiveHandler = () => Window?.Page is Shell shell && shell.CurrentPage == this;
        _viewModel.ScrollToValidationErrorHandler = () => MainThread.BeginInvokeOnMainThread(() => _ = MainScrollView.ScrollToAsync(0, 0, animated: true));
        Unloaded += (_, _) => _viewModel.Extended.Dispose();
    }

    private void OnOpenAvailableFromPickerTapped(object? sender, TappedEventArgs e)
    {
        AvailableFromDatePicker.Focus();
    }

    private void OnAvailableFromDateSelected(object? sender, DateChangedEventArgs e)
    {
        if (!_isInitialized)
        {
            return;
        }

        if (e.NewDate is { } selectedDate)
        {
            _viewModel.Extended.SelectAvailableFromDate(selectedDate);
        }
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _viewModel.RefreshLocationForSession();
        _ = _viewModel.Extended.LoadProvincesAsync();
    }

    protected override bool OnBackButtonPressed() => HandleBackButtonPressed();

    internal bool HandleBackButtonPressed(bool isForcedSessionRedirect = false) =>
        ShouldBlockBackNavigation(_viewModel, isForcedSessionRedirect) || base.OnBackButtonPressed();

    internal static bool ShouldBlockBackNavigation(
        CreateListingViewModel? viewModel,
        bool isForcedSessionRedirect = false) =>
        viewModel?.ShouldBlockNavigation(isForcedSessionRedirect) == true;
    private static CreateListingViewModel ResolveViewModel()
    {
        if (IPlatformApplication.Current?.Services != null)
        {
            var vm = IPlatformApplication.Current.Services.GetService<CreateListingViewModel>();
            if (vm != null)
            {
                return vm;
            }

            var createService = IPlatformApplication.Current.Services.GetService<ICreateListingService>()
                                ?? new CreateListingService(IPlatformApplication.Current.Services.GetService<IApiClient>() ?? new ApiClient(new HttpClient()));
            var mediaService = IPlatformApplication.Current.Services.GetService<IMediaPickerService>()
                               ?? new MediaPickerService();
            var authSession = IPlatformApplication.Current.Services.GetService<IAuthenticationSessionService>();
            return new CreateListingViewModel(createService, mediaService, authSession);
        }

        return new CreateListingViewModel(
            new CreateListingService(new ApiClient(new HttpClient())),
            new MediaPickerService());
    }
}
