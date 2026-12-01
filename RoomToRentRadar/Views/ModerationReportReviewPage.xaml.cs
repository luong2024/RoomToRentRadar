using RoomToRentRadar.ViewModels;

namespace RoomToRentRadar.Views;

public partial class ModerationReportReviewPage : ContentPage
{
    private readonly ModerationReportReviewViewModel _model;

    public ModerationReportReviewPage(ModerationReportReviewViewModel model)
    {
        InitializeComponent();
        BindingContext = _model = model;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (_model.LoadCommand.CanExecute(null))
        {
            _model.LoadCommand.Execute(null);
        }
    }
}