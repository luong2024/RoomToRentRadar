namespace RoomToRentRadar.Features.Auth;

public partial class AuthHelpBubble : ContentView
{
    public AuthHelpBubble()
    {
        InitializeComponent();
        BindingContext = AuthCopy.Current;
    }

    private void OnToggleClicked(object? sender, EventArgs e) => HelpMenu.IsVisible = !HelpMenu.IsVisible;

    private async void OnInfoClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: string topic })
        {
            HelpMenu.IsVisible = false;
            await Navigation.PushModalAsync(new AuthInformationPage(topic));
        }
    }
}
