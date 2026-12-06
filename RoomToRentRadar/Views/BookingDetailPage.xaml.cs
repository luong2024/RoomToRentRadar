using System.ComponentModel;
using RoomToRentRadar.ViewModels;

namespace RoomToRentRadar.Views;

public partial class BookingDetailPage : ContentPage
{
    private readonly BookingDetailViewModel _model;

    public BookingDetailPage(BookingDetailViewModel model)
    {
        InitializeComponent();
        BindingContext = _model = model;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _model.PropertyChanged -= OnViewModelPropertyChanged;
        _model.PropertyChanged += OnViewModelPropertyChanged;
        if ((_model.State == BookingDetailState.Initial || _model.IsPendingPayment)
            && _model.LoadCommand.CanExecute(null))
        {
            _model.LoadCommand.Execute(null);
        }
        else if (_model.State == BookingDetailState.Content)
        {
            _ = AnimateContentEntranceAsync();
        }
    }

    protected override void OnDisappearing()
    {
        _model.PropertyChanged -= OnViewModelPropertyChanged;
        base.OnDisappearing();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(BookingDetailViewModel.State) when _model.State == BookingDetailState.Content:
                _ = AnimateContentEntranceAsync();
                if (_model.IsDeposited)
                    _ = AnimateBadgeSpringAsync(DepositedBadge);
                else if (_model.IsRefunded)
                    _ = AnimateBadgeSpringAsync(RefundBadge);
                break;

            case nameof(BookingDetailViewModel.IsDeposited) when _model.IsDeposited:
                _ = AnimateBadgeSpringAsync(DepositedBadge);
                break;

            case nameof(BookingDetailViewModel.IsRefunded) when _model.IsRefunded:
                _ = AnimateBadgeSpringAsync(RefundBadge);
                break;

            case nameof(BookingDetailViewModel.IsCancelSuccessVisible) when _model.IsCancelSuccessVisible:
                _ = AnimateBannerSlideInAsync(CancelSuccessBanner);
                break;
        }
    }

    private async Task AnimateContentEntranceAsync()
    {
        try
        {
            ContentContainer.CancelAnimations();
            ContentContainer.Opacity = 0;
            ContentContainer.TranslationY = 22;
            await Task.WhenAll(
                ContentContainer.FadeToAsync(1, 320, Easing.CubicOut),
                ContentContainer.TranslateToAsync(0, 0, 320, Easing.CubicOut));
        }
        catch (Exception)
        {
            ContentContainer.Opacity = 1;
            ContentContainer.TranslationY = 0;
        }
    }

    private static async Task AnimateBadgeSpringAsync(VisualElement badge)
    {
        try
        {
            badge.CancelAnimations();
            badge.Scale = 0.7;
            await badge.ScaleToAsync(1.08, 220, Easing.CubicOut);
            await badge.ScaleToAsync(1.0, 140, Easing.CubicOut);
        }
        catch (Exception)
        {
            badge.Scale = 1.0;
        }
    }

    private static async Task AnimateBannerSlideInAsync(VisualElement banner)
    {
        try
        {
            banner.CancelAnimations();
            banner.Opacity = 0;
            banner.TranslationY = -14;
            await Task.WhenAll(
                banner.FadeToAsync(1, 280, Easing.CubicOut),
                banner.TranslateToAsync(0, 0, 280, Easing.CubicOut));
        }
        catch (Exception)
        {
            banner.Opacity = 1;
            banner.TranslationY = 0;
        }
    }
}
