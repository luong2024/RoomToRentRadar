using RoomToRentRadar.ViewModels.RoomListings;

namespace RoomToRentRadar.Views.RoomListings;

public partial class EditListingPage : ContentPage
{
    private readonly EditListingViewModel _viewModel;
    private bool _isInitialized;
    private bool _isPageActive;

    public EditListingPage(EditListingViewModel viewModel)
    {
        _viewModel = viewModel;
        InitializeComponent();
        BindingContext = _viewModel;
        _isInitialized = true;
        _viewModel.LocationPickerHandler = initialLocation => ListingPageUiHelper.OpenLocationPickerAsync(this, initialLocation);
        _viewModel.ResultPopupHandler = (title, message, isSuccess) => ListingPageUiHelper.ShowResultPopupAsync(this, title, message, isSuccess);
        _viewModel.IsPageActiveHandler = IsStillActiveInNavigation;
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
        _isPageActive = true;
        _ = _viewModel.InitializeIfNeededAsync();
    }

    protected override void OnDisappearing()
    {
        _isPageActive = false;
        base.OnDisappearing();
    }

    protected override bool OnBackButtonPressed() => HandleBackButtonPressed();

    internal bool HandleBackButtonPressed(bool isForcedSessionRedirect = false) =>
        ShouldBlockBackNavigation(_viewModel, isForcedSessionRedirect) || base.OnBackButtonPressed();

    internal static bool ShouldBlockBackNavigation(
        EditListingViewModel? viewModel,
        bool isForcedSessionRedirect = false) =>
        viewModel?.ShouldBlockNavigation(isForcedSessionRedirect) == true;

    private bool IsStillActiveInNavigation() =>
        _isPageActive && (Shell.Current is not { CurrentPage: { } current } || ReferenceEquals(current, this));
}
