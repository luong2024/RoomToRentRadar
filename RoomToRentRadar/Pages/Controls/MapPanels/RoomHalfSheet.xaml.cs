namespace RoomToRentRadar.Pages.Controls.MapPanels;

public partial class RoomHalfSheet : ContentView
{
    // On a short screen the sheet scrolls rather than covering the whole map.
    private const double MaximumShare = 0.75;

    private double _availableHeight;

    public RoomHalfSheet()
    {
        InitializeComponent();
        Body.SizeChanged += (_, _) => FitHeight();
        Header.SizeChanged += (_, _) => FitHeight();
    }

    /// <summary>The height of the map the sheet lies on.</summary>
    public double AvailableHeight
    {
        get => _availableHeight;
        set
        {
            _availableHeight = value;
            FitHeight();
        }
    }

    // A scroll view alone would take all the height it is offered.
    private void FitHeight()
    {
        if (Body.Height > 0 && Header.Height > 0 && _availableHeight > 0)
        {
            var room = Math.Max(0, _availableHeight * MaximumShare - Header.Height);
            Scroller.HeightRequest = Math.Min(Body.Height, room);
        }
    }
}
