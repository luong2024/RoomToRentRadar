using RoomToRentRadar.PageModels;
namespace RoomToRentRadar.Pages;

public partial class RegisterPage : ContentPage
{
    public RegisterPage(AuthViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
