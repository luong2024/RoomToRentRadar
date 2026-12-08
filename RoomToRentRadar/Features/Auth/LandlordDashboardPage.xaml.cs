namespace RoomToRentRadar.Features.Auth
{
    public partial class LandlordDashboardPage : ContentPage
    {
        private readonly RoleDashboardPageModel _viewModel;

        public LandlordDashboardPage(RoleDashboardPageModel viewModel)
        {
            InitializeComponent();
            _viewModel = viewModel;
            BindingContext = viewModel;
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            await _viewModel.AppearingAsync();
        }
    }
}
