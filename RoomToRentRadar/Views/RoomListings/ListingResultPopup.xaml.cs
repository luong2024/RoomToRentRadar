using CommunityToolkit.Maui.Views;
using Fonts;

namespace RoomToRentRadar.Views.RoomListings;

public partial class ListingResultPopup : Popup
{
    public ListingResultPopup(string title, string message, bool isSuccess)
    {
        InitializeComponent();
        ApplyVisualState(title, message, isSuccess);
    }

    private void ApplyVisualState(string title, string message, bool isSuccess)
    {
        TitleLabel.Text = title;
        MessageLabel.Text = message;

        CanBeDismissedByTappingOutsideOfPopup = !isSuccess;

        if (isSuccess)
        {
            AccentStrip.Color = Color.FromArgb("#16A34A");
            IconBadge.SetAppThemeColor(BackgroundColorProperty, Color.FromArgb("#DCFCE7"), Color.FromArgb("#14532D"));
            IconGlyph.Text = FluentUI.checkmark_circle_20_regular;
            IconGlyph.SetAppThemeColor(Label.TextColorProperty, Color.FromArgb("#16A34A"), Color.FromArgb("#86EFAC"));

            StatusPill.SetAppThemeColor(BackgroundColorProperty, Color.FromArgb("#EFF6FF"), Color.FromArgb("#1E3A8A"));
            StatusPillLabel.Text = "PENDING APPROVAL";
            StatusPillLabel.SetAppThemeColor(Label.TextColorProperty, Color.FromArgb("#2563EB"), Color.FromArgb("#93C5FD"));

            ConfirmButton.BackgroundColor = Color.FromArgb("#2563EB");
            ConfirmButton.Text = "OK";
        }
        else
        {
            AccentStrip.Color = Color.FromArgb("#DC2626");
            IconBadge.SetAppThemeColor(BackgroundColorProperty, Color.FromArgb("#FEE2E2"), Color.FromArgb("#450A0A"));
            IconGlyph.Text = FluentUI.warning_20_regular;
            IconGlyph.SetAppThemeColor(Label.TextColorProperty, Color.FromArgb("#DC2626"), Color.FromArgb("#FCA5A5"));

            StatusPill.SetAppThemeColor(BackgroundColorProperty, Color.FromArgb("#FEF2F2"), Color.FromArgb("#450A0A"));
            StatusPillLabel.Text = "ACTION REQUIRED";
            StatusPillLabel.SetAppThemeColor(Label.TextColorProperty, Color.FromArgb("#DC2626"), Color.FromArgb("#FCA5A5"));

            ConfirmButton.BackgroundColor = Color.FromArgb("#DC2626");
            ConfirmButton.Text = "Review & Fix";
        }
    }

    private async void OnActionClicked(object? sender, EventArgs e)
    {
        ConfirmButton.IsEnabled = false;
        try
        {
            using var closing = new CancellationTokenSource(ListingPageUiHelper.NavigationTimeout);
            await CloseAsync(closing.Token);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            ConfirmButton.IsEnabled = true;
        }
    }
}
