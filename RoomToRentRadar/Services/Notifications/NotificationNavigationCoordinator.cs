using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;

namespace RoomToRentRadar.Services.Notifications;

public sealed class NotificationNavigationCoordinator : INotificationNavigationCoordinator
{
    private static readonly object EarlyLaunchLock = new();
    private static string? _earlyLaunchRoomId;

    private readonly INavigationService _navigationService;
    private readonly Func<bool> _isShellReadyPredicate;
    private readonly Func<Func<Task>, Task> _mainThreadDispatcher;
    private readonly object _stateLock = new();
    private readonly SemaphoreSlim _navigationGate = new(1, 1);

    private string? _pendingRoomId;
    private bool _isWindowReady;

    public NotificationNavigationCoordinator(
        INavigationService navigationService,
        Func<bool>? isShellReadyPredicate = null,
        Func<Func<Task>, Task>? mainThreadDispatcher = null)
    {
        _navigationService = navigationService ?? throw new ArgumentNullException(nameof(navigationService));
        _isShellReadyPredicate = isShellReadyPredicate ?? DefaultIsShellReady;
        _mainThreadDispatcher = mainThreadDispatcher ?? DefaultDispatchOnMainThreadAsync;

        var earlyRoomId = ConsumeEarlyLaunchRoomId();
        if (!string.IsNullOrWhiteSpace(earlyRoomId))
        {
            _pendingRoomId = earlyRoomId;
        }
    }

    public string? PendingRoomId
    {
        get
        {
            AdoptEarlyLaunchRoomIdIfAny();
            lock (_stateLock)
            {
                return _pendingRoomId;
            }
        }
    }

    public bool IsNavigationReady
    {
        get
        {
            bool windowReady;
            lock (_stateLock)
            {
                windowReady = _isWindowReady;
            }

            return windowReady && SafeEvaluateShellReady();
        }
    }

    internal static void CaptureEarlyLaunchRoomId(string? roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return;
        }

        lock (EarlyLaunchLock)
        {
            _earlyLaunchRoomId = roomId.Trim();
        }
    }

    internal static void ClearEarlyLaunchRoomIdForTesting()
    {
        lock (EarlyLaunchLock)
        {
            _earlyLaunchRoomId = null;
        }
    }

    public void EnqueueRoomNavigation(string? roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return;
        }

        var trimmed = roomId.Trim();
        lock (_stateLock)
        {
            _pendingRoomId = trimmed;
        }
    }

    public void MarkNavigationReady()
    {
        lock (_stateLock)
        {
            _isWindowReady = true;
        }
    }

    public void MarkNavigationNotReady()
    {
        lock (_stateLock)
        {
            _isWindowReady = false;
        }
    }

    public async Task<bool> TryProcessPendingNavigationAsync(CancellationToken cancellationToken = default)
    {
        AdoptEarlyLaunchRoomIdIfAny();
        if (string.IsNullOrWhiteSpace(PendingRoomId))
        {
            return false;
        }

        await _navigationGate.WaitAsync(cancellationToken);
        try
        {
            var navigatedAny = false;

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                AdoptEarlyLaunchRoomIdIfAny();

                string? targetRoomId;
                bool windowReady;
                lock (_stateLock)
                {
                    targetRoomId = _pendingRoomId;
                    windowReady = _isWindowReady;
                }

                if (string.IsNullOrWhiteSpace(targetRoomId) || !windowReady)
                {
                    return navigatedAny;
                }

                var navigatedThisAttempt = false;
                try
                {
                    await _mainThreadDispatcher(async () =>
                    {
                        if (!IsWindowReadySnapshot() || !SafeEvaluateShellReady())
                        {
                            return;
                        }

                        var parameters = new Dictionary<string, object>
                        {
                            ["id"] = targetRoomId,
                            ["roomId"] = targetRoomId
                        };

                        await _navigationService.GoToAsync(AppRoutes.RoomDetail, parameters);
                        navigatedThisAttempt = true;
                    });
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    // Preserve _pendingRoomId so the next readiness event or retry can complete navigation.
                    return navigatedAny;
                }

                if (!navigatedThisAttempt)
                {
                    return navigatedAny;
                }

                navigatedAny = true;

                lock (_stateLock)
                {
                    if (string.Equals(_pendingRoomId, targetRoomId, StringComparison.Ordinal))
                    {
                        _pendingRoomId = null;
                        return true;
                    }
                }
            }
        }
        finally
        {
            _navigationGate.Release();
        }
    }

    private bool IsWindowReadySnapshot()
    {
        lock (_stateLock)
        {
            return _isWindowReady;
        }
    }

    private bool SafeEvaluateShellReady()
    {
        try
        {
            return _isShellReadyPredicate();
        }
        catch
        {
            return false;
        }
    }

    private void AdoptEarlyLaunchRoomIdIfAny()
    {
        var earlyRoomId = ConsumeEarlyLaunchRoomId();
        if (string.IsNullOrWhiteSpace(earlyRoomId))
        {
            return;
        }

        lock (_stateLock)
        {
            _pendingRoomId = earlyRoomId;
        }
    }

    private static string? ConsumeEarlyLaunchRoomId()
    {
        lock (EarlyLaunchLock)
        {
            var value = _earlyLaunchRoomId;
            _earlyLaunchRoomId = null;
            return value;
        }
    }

    private static bool DefaultIsShellReady() => Shell.Current is { CurrentItem: not null };

    private static Task DefaultDispatchOnMainThreadAsync(Func<Task> action) =>
        MainThread.IsMainThread ? action() : MainThread.InvokeOnMainThreadAsync(action);
}
