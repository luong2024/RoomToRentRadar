using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadar.Pages.Controls;

public partial class MapAttributionPill : ContentView
{
    public MapAttributionPill() => InitializeComponent();

    /// <summary>Shows the credit where the calculator placed it.</summary>
    public void Show(AttributionPresentation presentation)
    {
        IsVisible = presentation.IsVisible;
        Credit.Text = presentation.Text;
        SemanticProperties.SetDescription(this, presentation.Text);
        Margin = new Thickness(Margin.Left, 0, Margin.Right, presentation.BottomMargin);
    }

    private async void OnTapped(object? sender, TappedEventArgs e)
    {
        try
        {
            await Launcher.Default.OpenAsync(MapTileSettings.AttributionUrl);
        }
        catch (Exception)
        {
            // A device without a browser keeps the credit on screen, which is what the policy asks for.
        }
    }
}
