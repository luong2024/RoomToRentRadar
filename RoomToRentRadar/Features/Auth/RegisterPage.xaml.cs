namespace RoomToRentRadar.Features.Auth
{
    public partial class RegisterPage : ContentPage
    {
        private readonly AuthPageModel _viewModel;

        public RegisterPage(AuthPageModel viewModel)
        {
            InitializeComponent();
            _viewModel = viewModel;
            BindingContext = viewModel;
        }
    }
}
