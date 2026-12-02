using CommunityToolkit.Maui.Extensions;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Models.MapSearch;
using RoomToRentRadar.Models.RoomListings;

namespace RoomToRentRadar.Views.RoomListings;

/// <summary>
/// Shared UI interaction helpers for listing create/edit pages.
/// </summary>
internal static class ListingPageUiHelper
{
    public static Task ShowResultPopupAsync(ContentPage page, string title, string message, bool isSuccess)
    {
        return MainThread.IsMainThread
            ? ShowPopupCoreAsync(page, title, message, isSuccess)
            : MainThread.InvokeOnMainThreadAsync(() => ShowPopupCoreAsync(page, title, message, isSuccess));
    }

    private static async Task ShowPopupCoreAsync(ContentPage page, string title, string message, bool isSuccess)
    {
        try
        {
            var popup = new ListingResultPopup(title, message, isSuccess);
            await page.ShowPopupAsync(popup);
            await popup.WaitForDismissAsync();
        }
        catch
        {
            await page.DisplayAlertAsync(title, message, isSuccess ? "Back to Listings" : "Close");
        }
    }

    public static Task<ListingLocationPickerResult> OpenLocationPickerAsync(
        ContentPage page,
        GeoCoordinate? initialLocation)
    {
        var services = page.Handler?.MauiContext?.Services ?? IPlatformApplication.Current?.Services;
        return services?.GetService<ListingLocationPickerPage>() is { } picker
            ? picker.PickAsync(page, initialLocation)
            : Task.FromResult(new ListingLocationPickerResult(ListingLocationPickerOutcome.Failed));
    }
}
