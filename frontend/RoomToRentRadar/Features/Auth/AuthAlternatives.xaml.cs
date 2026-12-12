namespace RoomToRentRadar.Features.Auth;

public partial class AuthAlternatives : ContentView
{
    public AuthAlternatives()
    {
        InitializeComponent();
        BindingContext = AuthCopy.Current;
    }

    private void OnFacebookClicked(object? sender, EventArgs e) => ShowNotice(AuthCopy.Current.FacebookUnavailable);

    public static readonly BindableProperty GoogleCommandProperty =
        BindableProperty.Create(nameof(GoogleCommand), typeof(System.Windows.Input.ICommand), typeof(AuthAlternatives));

    public static readonly BindableProperty GoogleFeedbackProperty =
        BindableProperty.Create(nameof(GoogleFeedback), typeof(string), typeof(AuthAlternatives));

    public System.Windows.Input.ICommand? GoogleCommand
    {
        get => (System.Windows.Input.ICommand?)GetValue(GoogleCommandProperty);
        set => SetValue(GoogleCommandProperty, value);
    }

    public string? GoogleFeedback
    {
        get => (string?)GetValue(GoogleFeedbackProperty);
        set => SetValue(GoogleFeedbackProperty, value);
    }

    private void OnPhoneClicked(object? sender, EventArgs e) => ShowNotice(AuthCopy.Current.PhoneUnavailable);

    private void ShowNotice(string message)
    {
        ProviderNotice.Text = message;
        ProviderNotice.IsVisible = true;
        SemanticScreenReader.Default.Announce(message);
    }
}
