using RoomToRentRadar.PageModels;
namespace RoomToRentRadar.Pages;

public partial class LoginPage : ContentPage
{
    public LoginPage(AuthViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
