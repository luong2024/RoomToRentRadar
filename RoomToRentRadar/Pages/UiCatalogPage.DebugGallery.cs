#if DEBUG
namespace RoomToRentRadar.Pages;

public partial class UiCatalogPage
{
    private void AddDebugGallerySection()
    {
        if (CatalogContent is null)
        {
            return;
        }

        var section = new VerticalStackLayout { Spacing = 10, Margin = new Thickness(0, 0, 0, 24) };
        section.Add(new Label
        {
            Text = "9. PHOTO GALLERY & 360° VIEWER (US03 / T03.2)",
            Style = FindStyle("TextH3")
        });
        section.Add(CreateScenarioButton("Launch 10-photo gallery + 360°", "debug-gallery-mixed", mode: null));
        section.Add(CreateScenarioButton("Empty gallery placeholder", "debug-gallery-empty", mode: null));
        section.Add(CreateScenarioButton("Broken panorama fallback + toast", "debug-gallery-broken", mode: "panorama"));
        section.Add(CreateScenarioButton("Offline state", "debug-gallery-offline", mode: null));
        section.Add(CreateScenarioButton("Error state", "debug-gallery-error", mode: null));

        CatalogContent.Children.Add(section);
    }

    private Button CreateScenarioButton(string text, string roomId, string? mode)
    {
        var button = new Button
        {
            Text = text,
            Style = FindStyle("OutlineButton"),
            HorizontalOptions = LayoutOptions.Start
        };
        button.Clicked += async (_, _) => await LaunchGalleryAsync(roomId, mode);
        return button;
    }

    private static async Task LaunchGalleryAsync(string roomId, string? mode)
    {
        try
        {
            var route = $"room/gallery?roomId={Uri.EscapeDataString(roomId)}";
            if (!string.IsNullOrWhiteSpace(mode))
            {
                route += $"&mode={Uri.EscapeDataString(mode)}";
            }

            if (Shell.Current is not null)
            {
                await Shell.Current.GoToAsync(route);
            }
        }
        catch (Exception ex)
        {
            if (Shell.Current is not null)
            {
                await Shell.Current.DisplayAlertAsync("Debug gallery", ex.Message, "OK");
            }
        }
    }

    private static Style? FindStyle(string key) =>
        Application.Current?.Resources.TryGetValue(key, out var value) == true ? value as Style : null;
}
#endif
