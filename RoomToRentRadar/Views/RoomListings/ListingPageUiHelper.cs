using CommunityToolkit.Maui.Extensions;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Models.MapSearch;
using RoomToRentRadar.Models.RoomListings;

namespace RoomToRentRadar.Views.RoomListings;

/// <summary>
/// Shared UI interaction helpers for listing create/edit pages.
/// </summary>
internal static class ListingPageUiHelper
{
    internal static readonly TimeSpan NavigationTimeout = TimeSpan.FromSeconds(10);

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

    public static async Task<ListingLocationPickerResult> OpenLocationPickerAsync(
        ContentPage page,
        GeoCoordinate? initialLocation)
    {
        if (page.Window is not { Page: Shell shell } window || shell.CurrentPage != page)
        {
            return new(ListingLocationPickerOutcome.Failed);
        }

        var request = new ListingLocationPickerPage.PickerRequest(page, initialLocation);
        var query = new ShellNavigationQueryParameters { [nameof(ListingLocationPickerPage.PickerRequest)] = request };
        using var opening = new CancellationTokenSource(NavigationTimeout);
        window.Destroying += OnWindowDestroying;

        try
        {
            await shell.GoToAsync(AppRoutes.ListingLocationPicker, animate: false, query).WaitAsync(opening.Token);
            if (request.Completion.Task.IsCompleted)
            {
                return await request.Completion.Task;
            }

            if (shell.CurrentPage is not ListingLocationPickerPage picker || !picker.IsFor(request))
            {
                return new(ListingLocationPickerOutcome.Failed);
            }

            await request.Opened.Task.WaitAsync(opening.Token);
            return await request.Completion.Task;
        }
        catch (OperationCanceledException) when (opening.IsCancellationRequested)
        {
            return request.Completion.Task.IsCompleted
                ? await request.Completion.Task
                : new(ListingLocationPickerOutcome.Failed);
        }
        finally
        {
            window.Destroying -= OnWindowDestroying;
            request.Completion.TrySetResult(new(ListingLocationPickerOutcome.Failed));
        }

        void OnWindowDestroying(object? sender, EventArgs e)
        {
            request.Completion.TrySetResult(new(ListingLocationPickerOutcome.Cancelled));
            opening.Cancel();
        }
    }
}
