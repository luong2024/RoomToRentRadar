using System.ComponentModel;
using RoomToRentRadar.ViewModels;

namespace RoomToRentRadar.Views;

public partial class MyBookingsPage : ContentPage
{
    private readonly MyBookingsViewModel _model;

    public MyBookingsPage(MyBookingsViewModel model)
    {
        InitializeComponent();
        BindingContext = _model = model;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _model.PropertyChanged -= OnViewModelPropertyChanged;
        _model.PropertyChanged += OnViewModelPropertyChanged;
        _model.AttachAuthSession();
        _model.LoadCommand.Execute(null);
        _ = AnimateElementAsync(HeaderPanel, offsetY: -10, duration: 280);
    }

    protected override void OnDisappearing()
    {
        _model.PropertyChanged -= OnViewModelPropertyChanged;
        _model.DetachAuthSession();
        base.OnDisappearing();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MyBookingsViewModel.State)
            && _model.State == MyBookingsState.Content)
        {
            _ = AnimateElementAsync(SummarySection, offsetY: 14, duration: 300);
            _ = AnimateElementAsync(ListContainer, offsetY: 20, duration: 340);
        }
        else if (e.PropertyName == nameof(MyBookingsViewModel.SelectedFilter)
            && _model.State == MyBookingsState.Content)
        {
            _ = AnimateElementAsync(ListContainer, offsetY: 14, duration: 280);
        }
    }

    private static async Task AnimateElementAsync(VisualElement element, double offsetY, uint duration)
    {
        try
        {
            element.CancelAnimations();
            element.Opacity = 0;
            element.TranslationY = offsetY;
            await Task.WhenAll(
                element.FadeToAsync(1, duration, Easing.CubicOut),
                element.TranslateToAsync(0, 0, duration, Easing.CubicOut));
        }
        catch (Exception)
        {
            element.Opacity = 1;
            element.TranslationY = 0;
        }
    }
}
