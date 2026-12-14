using RoomToRentRadar.ViewModels.Viewings;

namespace RoomToRentRadar.Views.Viewings;

public partial class ViewingAppointmentsPage : ContentPage
{
    private readonly ViewingAppointmentsViewModel _viewModel;

    public ViewingAppointmentsPage(ViewingAppointmentsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        try
        {
            await _viewModel.LoadCommand.ExecuteAsync(null);
        }
        catch (Exception ex)
        {
            _viewModel.ErrorMessage = ex.Message;
        }
    }
}
