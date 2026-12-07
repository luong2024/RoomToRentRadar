namespace RoomToRentRadar.Pages.Controls.RoomDetail;

public partial class HouseRulesContactSheetControl : ContentView
{
    private const double MaximumSheetShare = 0.90;
    private const double VerticalChromePadding = 26 + 28 + 16;

    public HouseRulesContactSheetControl()
    {
        InitializeComponent();
        Root.SizeChanged += (_, _) => FitHeight();
        Header.SizeChanged += (_, _) => FitHeight();
        Body.SizeChanged += (_, _) => FitHeight();
        Actions.SizeChanged += (_, _) => FitHeight();
    }

    // Keep header and all 3 action buttons visible while letting the middle rules block scroll on large font scales.
    private void FitHeight()
    {
        if (Root.Height <= 0 || Body.Height <= 0 || Header.Height <= 0 || Actions.Height <= 0)
        {
            return;
        }

        double available = Math.Max(0, Root.Height * MaximumSheetShare - Header.Height - Actions.Height - VerticalChromePadding);
        Scroller.HeightRequest = Math.Min(Body.Height, available);
    }
}
