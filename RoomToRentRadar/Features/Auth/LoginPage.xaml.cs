namespace RoomToRentRadar.Features.Auth
{
    public partial class LoginPage : ContentPage
    {
        private readonly AuthPageModel _viewModel;

        public LoginPage(AuthPageModel viewModel)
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
