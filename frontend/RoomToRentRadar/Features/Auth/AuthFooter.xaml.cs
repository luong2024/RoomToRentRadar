namespace RoomToRentRadar.Features.Auth;

public partial class AuthFooter : ContentView
{
    public AuthFooter()
    {
        InitializeComponent();
        BindingContext = AuthCopy.Current;
    }
}
