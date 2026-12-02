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
        var actionText = isSuccess ? "OK" : "Close";
        return MainThread.IsMainThread
            ? page.DisplayAlertAsync(title, message, actionText)
            : MainThread.InvokeOnMainThreadAsync(() => page.DisplayAlertAsync(title, message, actionText));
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
