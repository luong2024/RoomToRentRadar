#if DEBUG
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Services.Listings;
using RoomToRentRadar.Services.Listings.Core;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadar.Pages;

/// <summary>
/// DEBUG-only entry of the listing editor (T08.1 plan §1.6): opens SCR-LL-02 with an in-memory gateway
/// and generated sample photos so the whole wizard can be tested before T08.7 lands. Compiled out of Release.
/// </summary>
public partial class UiCatalogPage
{
    private void AddDebugListingEditorSection()
    {
        if (CatalogContent is null)
        {
            return;
        }

        var section = new VerticalStackLayout { Spacing = 10, Margin = new Thickness(0, 0, 0, 24) };
        section.Add(new Label
        {
            Text = "10. LISTING EDITOR (US08 / T08.1)",
            Style = FindStyle("TextH3")
        });
        section.Add(CreateListingScenarioButton(
            "Open listing editor · 3 photos + 360° · create → PendingReview",
            includePanorama: true,
            failUpload: false));
        section.Add(CreateListingScenarioButton(
            "Open listing editor · one upload fails (Retry)",
            includePanorama: false,
            failUpload: true));

        CatalogContent.Children.Add(section);
    }

    private Button CreateListingScenarioButton(string text, bool includePanorama, bool failUpload)
    {
        var button = new Button
        {
            Text = text,
            Style = FindStyle("OutlineButton"),
            HorizontalOptions = LayoutOptions.Start
        };
        button.Clicked += async (_, _) => await LaunchListingEditorAsync(includePanorama, failUpload);
        return button;
    }

    private static async Task LaunchListingEditorAsync(bool includePanorama, bool failUpload)
    {
        try
        {
            var services = IPlatformApplication.Current?.Services;
            if (services is null || Shell.Current is null)
            {
                return;
            }

            var model = new ListingEditorPageModel(
                new DebugListingGatewaySandbox(failUpload),
                services.GetRequiredService<ISessionStore>(),
                services.GetRequiredService<IListingDraftStore>(),
                new DebugListingPhotoPickerService(includePanorama),
                services.GetRequiredService<ICampusSelectionService>(),
                services.GetRequiredService<INavigationService>(),
                services.GetRequiredService<IAddressCatalogGateway>());

            await Shell.Current.Navigation.PushAsync(new ListingEditorPage(model));
        }
        catch (Exception exception)
        {
            if (Shell.Current is not null)
            {
                await Shell.Current.DisplayAlertAsync("Debug listing editor", exception.Message, "OK");
            }
        }
    }
}
#endif
