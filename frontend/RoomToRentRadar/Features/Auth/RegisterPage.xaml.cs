namespace RoomToRentRadar.Features.Auth
{
    /// <summary>US01 / T01.2: registration screen. Code-behind only sets the BindingContext (MVVM).</summary>
    public partial class RegisterPage : ContentPage
    {
        public RegisterPage(AuthPageModel viewModel)
        {
            InitializeComponent();
            BindingContext = viewModel;
        }

        private void OnFieldLeft(object? sender, FocusEventArgs e)
        {
            if (sender is Entry { AutomationId: { } id } && BindingContext is AuthPageModel model)
                model.ValidateField(id, registration: true);
        }

        protected override void OnDisappearing()
        {
            RegisterPasswordToggle.Mask();
            ConfirmPasswordToggle.Mask();
            base.OnDisappearing();
        }
    }
}
