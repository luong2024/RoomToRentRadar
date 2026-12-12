namespace RoomToRentRadar.Features.Auth
{
    /// <summary>US01 / T01.2: sign-in screen. Code-behind only sets the BindingContext (MVVM).</summary>
    public partial class LoginPage : ContentPage
    {
        public LoginPage(AuthPageModel viewModel)
        {
            InitializeComponent();
            BindingContext = viewModel;
        }

        private void OnFieldLeft(object? sender, FocusEventArgs e)
        {
            if (sender is Entry { AutomationId: { } id } && BindingContext is AuthPageModel model)
                model.ValidateField(id, registration: false);
        }

        private async void OnRecoveryClicked(object? sender, EventArgs e) =>
            await Navigation.PushModalAsync(new AuthInformationPage("recovery"));

        protected override void OnDisappearing()
        {
            LoginPasswordToggle.Mask();
            base.OnDisappearing();
        }
    }
}
