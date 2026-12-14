namespace RoomToRentRadar.Pages.Controls.MapPanels;

public partial class DirectionsPanel : Grid
{
    public DirectionsPanel()
    {
        InitializeComponent();
        Sheet.SizeChanged += (_, _) => SheetHeightChanged?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? SheetHeightChanged;

    /// <summary>The part of the screen the bottom sheet covers.</summary>
    public double SheetHeight => Sheet.IsVisible ? Math.Max(0, Sheet.Height) : 0;
}
