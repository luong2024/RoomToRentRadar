using CommunityToolkit.Maui.Alerts;
using CommunityToolkit.Maui.Core;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Favourites.Core;
using Font = Microsoft.Maui.Font;

namespace RoomToRentRadar.DeviceAdapters;

/// <summary>
/// MAUI implementation of <see cref="IFavouriteFeedbackService"/> rendering a 5-second Undo snackbar
/// (US06 AC4, BR-FAV-03) and localized error snackbars (UC-10 E1/E2).
/// </summary>
public sealed class MauiFavouriteFeedbackService : IFavouriteFeedbackService, IDisposable
{
    private readonly Lock _gate = new();
    private CancellationTokenSource? _activeSnackbarCts;

    public async Task ShowUndoRemovedAsync(string roomTitle, Func<Task> onUndoAsync, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(onUndoAsync);

        var message = AppResources.GetString("Fav_RemovedSnackbar");
        var actionText = AppResources.GetString("Fav_UndoAction");
        var snackbarCts = ReplaceActiveSnackbarCts(ct);

        await MainThread.InvokeOnMainThreadAsync(async () =>
        {
            if (Shell.Current is null || snackbarCts.IsCancellationRequested)
            {
                return;
            }

            var options = BuildUndoSnackbarOptions();
            var snackbar = Snackbar.Make(
                message,
                action: () => _ = onUndoAsync(),
                actionButtonText: actionText,
                duration: FavouriteCoordinator.UndoWindow,
                visualOptions: options);

            try
            {
                await snackbar.Show(snackbarCts.Token);
            }
            catch (OperationCanceledException)
            {
            }
        });
    }

    public Task DismissUndoAsync(CancellationToken ct = default)
    {
        CancellationTokenSource? cts;
        lock (_gate)
        {
            cts = _activeSnackbarCts;
            _activeSnackbarCts = null;
        }

        CancelAndDispose(cts);
        return Task.CompletedTask;
    }

    public async Task ShowErrorAsync(string errorResourceKey, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorResourceKey);

        var message = AppResources.GetString(errorResourceKey);
        var snackbarCts = ReplaceActiveSnackbarCts(ct);

        await MainThread.InvokeOnMainThreadAsync(async () =>
        {
            if (Shell.Current is null || snackbarCts.IsCancellationRequested)
            {
                return;
            }

            var options = BuildErrorSnackbarOptions();
            var snackbar = Snackbar.Make(
                message,
                duration: TimeSpan.FromSeconds(4),
                visualOptions: options);

            try
            {
                await snackbar.Show(snackbarCts.Token);
            }
            catch (OperationCanceledException)
            {
            }
        });
    }

    public async Task ShowInfoAsync(string messageResourceKey, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageResourceKey);

        var message = AppResources.GetString(messageResourceKey);
        var snackbarCts = ReplaceActiveSnackbarCts(ct);

        await MainThread.InvokeOnMainThreadAsync(async () =>
        {
            if (Shell.Current is null || snackbarCts.IsCancellationRequested)
            {
                return;
            }

            var options = BuildUndoSnackbarOptions();
            var snackbar = Snackbar.Make(
                message,
                duration: TimeSpan.FromSeconds(3),
                visualOptions: options);

            try
            {
                await snackbar.Show(snackbarCts.Token);
            }
            catch (OperationCanceledException)
            {
            }
        });
    }

    public void Dispose()
    {
        CancellationTokenSource? cts;
        lock (_gate)
        {
            cts = _activeSnackbarCts;
            _activeSnackbarCts = null;
        }

        CancelAndDispose(cts);
    }

    private CancellationTokenSource ReplaceActiveSnackbarCts(CancellationToken externalToken)
    {
        var next = CancellationTokenSource.CreateLinkedTokenSource(externalToken);
        CancellationTokenSource? previous;
        lock (_gate)
        {
            previous = _activeSnackbarCts;
            _activeSnackbarCts = next;
        }

        CancelAndDispose(previous);
        return next;
    }

    private static void CancelAndDispose(CancellationTokenSource? cts)
    {
        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        finally
        {
            cts.Dispose();
        }
    }

    private static SnackbarOptions BuildUndoSnackbarOptions()
    {
        var isDark = Application.Current?.RequestedTheme == AppTheme.Dark;
        return new SnackbarOptions
        {
            BackgroundColor = ResolveColor(
                isDark ? "SurfaceElevatedDark" : "ActionPrimaryLight",
                isDark ? "#22334B" : "#163A5F"),
            TextColor = ResolveColor(
                isDark ? "TextPrimaryDark" : "TextInverseLight",
                isDark ? "#F4F7FA" : "#FFFFFF"),
            ActionButtonTextColor = ResolveColor(
                isDark ? "ActionAccentDark" : "ActionAccentLight",
                isDark ? "#5CE1D6" : "#4CB5AE"),
            CornerRadius = new CornerRadius(12),
            Font = Font.SystemFontOfSize(14),
            ActionButtonFont = Font.SystemFontOfSize(14, FontWeight.Semibold)
        };
    }

    private static SnackbarOptions BuildErrorSnackbarOptions()
    {
        var isDark = Application.Current?.RequestedTheme == AppTheme.Dark;
        return new SnackbarOptions
        {
            BackgroundColor = ResolveColor(
                isDark ? "StatusDangerDark" : "StatusDangerLight",
                isDark ? "#EF4444" : "#DC2626"),
            TextColor = ResolveColor(
                isDark ? "TextInverseDark" : "TextInverseLight",
                isDark ? "#0B131E" : "#FFFFFF"),
            CornerRadius = new CornerRadius(12),
            Font = Font.SystemFontOfSize(14)
        };
    }

    private static Color ResolveColor(string key, string fallbackHex)
    {
        var resources = Application.Current?.Resources;
        if (resources is not null && resources.TryGetValue(key, out var value) && value is Color color)
        {
            return color;
        }

        return Color.FromArgb(fallbackHex);
    }
}
