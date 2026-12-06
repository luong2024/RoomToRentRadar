using System.ComponentModel;
using RoomToRentRadar.ViewModels;

namespace RoomToRentRadar.Views;

public partial class CheckoutPage : ContentPage
{
    private readonly CheckoutViewModel _model;

    public CheckoutPage(CheckoutViewModel model)
    {
        InitializeComponent();
        BindingContext = _model = model;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _model.PropertyChanged -= OnViewModelPropertyChanged;
        _model.PropertyChanged += OnViewModelPropertyChanged;
        // ApplyQueryAttributes usually starts the load; this is a fallback for the
        // cases where the page appears before the query is applied.
        if (_model.State == CheckoutState.Initial && _model.LoadCommand.CanExecute(null))
        {
            _model.LoadCommand.Execute(null);
        }
        else if (_model.State == CheckoutState.Ready)
        {
            _ = AnimateReadyEntranceAsync();
        }
    }

    protected override void OnDisappearing()
    {
        _model.PropertyChanged -= OnViewModelPropertyChanged;
        base.OnDisappearing();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CheckoutViewModel.State) && _model.State == CheckoutState.Ready)
        {
            _ = AnimateReadyEntranceAsync();
        }
    }

    private async Task AnimateReadyEntranceAsync()
    {
        try
        {
            ReadyContainer.CancelAnimations();
            ReadyContainer.Opacity = 0;
            ReadyContainer.TranslationY = 20;
            await Task.WhenAll(
                ReadyContainer.FadeToAsync(1, 300, Easing.CubicOut),
                ReadyContainer.TranslateToAsync(0, 0, 300, Easing.CubicOut));
        }
        catch (Exception)
        {
            ReadyContainer.Opacity = 1;
            ReadyContainer.TranslationY = 0;
        }
    }
}
