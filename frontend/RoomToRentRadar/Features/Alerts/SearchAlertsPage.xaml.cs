namespace RoomToRentRadar.Features.Alerts
{
    public partial class SearchAlertsPage : ContentPage
    {
        private readonly SearchAlertsPageModel _model;

        public SearchAlertsPage(SearchAlertsPageModel model)
        {
            InitializeComponent();
            BindingContext = _model = model;
        }

        protected override void OnAppearing()
        {
            base.OnAppearing();
            // LoadCommand reports its own errors on the page.
            _model.LoadCommand.Execute(null);
        }
    }
}
