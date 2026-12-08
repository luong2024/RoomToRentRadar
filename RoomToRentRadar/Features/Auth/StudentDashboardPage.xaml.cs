namespace RoomToRentRadar.Features.Auth
{
    public partial class StudentDashboardPage : ContentPage
    {
        private readonly RoleDashboardPageModel _viewModel;

        public StudentDashboardPage(RoleDashboardPageModel viewModel)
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
