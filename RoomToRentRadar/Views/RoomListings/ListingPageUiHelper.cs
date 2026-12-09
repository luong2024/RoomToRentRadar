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
        if (page.Window is not { Page: Shell shell } window || shell.CurrentPage != page)
        {
            return;
        }

        using var presentation = new CancellationTokenSource(NavigationTimeout);
        ListingResultPopup? popup = null;
        var popupClosed = false;
        var windowDestroying = false;
        window.Destroying += OnWindowDestroying;
        try
        {
            popup = new ListingResultPopup(title, message, isSuccess);
            popup.Opened += OnOpened;
            popup.Closed += OnClosed;
            await shell.ShowPopupAsync(popup, token: presentation.Token);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            if (!popupClosed && !windowDestroying && page.Window == window && shell.CurrentPage == page)
            {
                try
                {
                    await page.DisplayAlertAsync(title, message, isSuccess ? "OK" : "Close");
                }
                catch (Exception alertError)
                {
                    System.Diagnostics.Debug.WriteLine(alertError);
                }
            }
        }
        finally
        {
            if (popup is not null)
            {
                popup.Opened -= OnOpened;
                popup.Closed -= OnClosed;
            }
            window.Destroying -= OnWindowDestroying;
        }

        void OnOpened(object? sender, EventArgs e) => presentation.CancelAfter(Timeout.InfiniteTimeSpan);

        void OnClosed(object? sender, EventArgs e)
        {
            popupClosed = true;
            // Toolkit 12.3 can raise Closed without completing ShowPopupAsync after external navigation.
            presentation.CancelAfter(NavigationTimeout);
        }

        void OnWindowDestroying(object? sender, EventArgs e)
        {
            windowDestroying = true;
            presentation.Cancel();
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
