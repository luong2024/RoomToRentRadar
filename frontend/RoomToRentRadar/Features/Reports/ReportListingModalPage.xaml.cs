namespace RoomToRentRadar.Features.Reports
{
    public partial class ReportListingModalPage : ContentPage
    {
        private readonly ReportListingPageModel _model;

        public ReportListingModalPage(ReportListingPageModel model)
        {
            InitializeComponent();
            BindingContext = _model = model;
        }

        protected override void OnAppearing()
        {
            base.OnAppearing();
            _model.RefreshCommand.Execute(null); // the user may have signed in since the last time
        }
    }
}
