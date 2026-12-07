using System.Net;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Services.Navigation.Core;
using IAppConnectivity = RoomToRentRadar.Client.Adapters.Abstractions.IConnectivity;

namespace RoomToRentRadar.Services.Favourites.Core;

/// <summary>
/// Manages optimistic favourite state, cross-screen notifications, 5-second undo removals
/// (BR-FAV-03), consecutive-removal flushing, and guest post-login resume (UC-10 A2).
/// </summary>
public sealed class FavouriteCoordinator : IFavouriteCoordinator, IDisposable
{
    public static readonly TimeSpan UndoWindow = TimeSpan.FromSeconds(5);

    private readonly IFavouriteGateway _gateway;
    private readonly IAppSession _appSession;
    private readonly IDelayProvider _delayProvider;
    private readonly IFavouriteFeedbackService? _feedbackService;
    private readonly IPendingOperationQueue? _pendingQueue;
    private readonly IAppConnectivity? _connectivity;
    private readonly IPendingOperationReplayer? _replayer;
    private readonly ICachedFavouritesReader? _cachedFavouritesReader;
    private readonly ICampusSelectionService? _campusSelection;

    private readonly Lock _gate = new();
    private readonly HashSet<string> _favouriteIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _removedInSession = new(StringComparer.Ordinal);
    private readonly HashSet<string> _pendingAdds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _pendingDeletes = new(StringComparer.Ordinal);
    private PendingRemoval? _pendingRemoval;
    private string? _pendingSignInRoomId;

    public FavouriteCoordinator(
        IFavouriteGateway gateway,
        IAppSession appSession,
        IDelayProvider? delayProvider = null,
        IFavouriteFeedbackService? feedbackService = null,
        IPendingOperationQueue? pendingQueue = null,
        IAppConnectivity? connectivity = null,
        IPendingOperationReplayer? replayer = null,
        ICachedFavouritesReader? cachedFavouritesReader = null,
        ICampusSelectionService? campusSelection = null)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
        _appSession = appSession ?? throw new ArgumentNullException(nameof(appSession));
        _delayProvider = delayProvider ?? new SystemDelayProvider();
        _feedbackService = feedbackService;
        _pendingQueue = pendingQueue;
        _connectivity = connectivity;
        _replayer = replayer;
        _cachedFavouritesReader = cachedFavouritesReader;
        _campusSelection = campusSelection;

        _appSession.RoleChanged += OnRoleChanged;
        if (_replayer is not null)
        {
            _replayer.OperationDropped += OnReplayerOperationDropped;
        }
    }

    public event EventHandler<FavouriteChangedEventArgs>? FavouriteChanged;

    public bool IsFavourite(string roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return false;
        }

        var pending = _appSession.CurrentRole is not null ? _pendingQueue?.GetPendingStatesSnapshot() : null;
        lock (_gate)
        {
            if (pending is not null
                && !IsPendingRemovalUnsafe(roomId)
                && !_pendingAdds.Contains(roomId)
                && pending.TryGetValue(roomId, out var pendingKind))
            {
                return pendingKind == PendingOperationKind.AddFavourite;
            }

            return _favouriteIds.Contains(roomId);
        }
    }

    public bool IsPendingRemoval(string roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return false;
        }

        lock (_gate)
        {
            return IsPendingRemovalUnsafe(roomId);
        }
    }

    public void TrackRoomState(string roomId, bool isFavourite)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return;
        }

        var pending = _pendingQueue?.GetPendingStatesSnapshot();
        lock (_gate)
        {
            // Never overwrite a room that is currently in its 5-second undo window, deleting, adding, or queued offline.
            if (IsPendingRemovalUnsafe(roomId) || _pendingAdds.Contains(roomId))
            {
                return;
            }

            if (pending is not null && pending.TryGetValue(roomId, out var pendingKind))
            {
                if (pendingKind == PendingOperationKind.AddFavourite)
                {
                    _favouriteIds.Add(roomId);
                }
                else
                {
                    _favouriteIds.Remove(roomId);
                }

                return;
            }

            if (isFavourite)
            {
                _favouriteIds.Add(roomId);
            }
            else
            {
                _favouriteIds.Remove(roomId);
            }
        }
    }

    public void MergeCachedFavouriteSet(IEnumerable<string> cachedRoomIds)
    {
        ArgumentNullException.ThrowIfNull(cachedRoomIds);

        var pending = _pendingQueue?.GetPendingStatesSnapshot();
        lock (_gate)
        {
            // Cached items hydrate unvisited rooms without erasing or reversing states known in the live session (P4).
            foreach (var id in cachedRoomIds)
            {
                if (string.IsNullOrWhiteSpace(id)
                    || _removedInSession.Contains(id)
                    || IsPendingRemovalUnsafe(id)
                    || (pending is not null
                        && pending.TryGetValue(id, out var pendingKind)
                        && pendingKind == PendingOperationKind.RemoveFavourite))
                {
                    continue;
                }

                _favouriteIds.Add(id);
            }

            if (pending is not null)
            {
                foreach (var entry in pending)
                {
                    if (entry.Value == PendingOperationKind.AddFavourite
                        && !IsPendingRemovalUnsafe(entry.Key))
                    {
                        _removedInSession.Remove(entry.Key);
                        _favouriteIds.Add(entry.Key);
                    }
                    else if (entry.Value == PendingOperationKind.RemoveFavourite)
                    {
                        _favouriteIds.Remove(entry.Key);
                    }
                }
            }
        }
    }

    public bool IsRemovedInSession(string roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return false;
        }

        lock (_gate)
        {
            return _removedInSession.Contains(roomId);
        }
    }

    public void ReplaceFavouriteSet(IEnumerable<string> favouriteRoomIds)
    {
        ArgumentNullException.ThrowIfNull(favouriteRoomIds);

        var pending = _pendingQueue?.GetPendingStatesSnapshot();
        lock (_gate)
        {
            _favouriteIds.Clear();
            _removedInSession.Clear();
            foreach (var id in favouriteRoomIds)
            {
                if (!string.IsNullOrWhiteSpace(id))
                {
                    _favouriteIds.Add(id);
                }
            }

            if (pending is not null)
            {
                foreach (var entry in pending)
                {
                    if (entry.Value == PendingOperationKind.AddFavourite)
                    {
                        _favouriteIds.Add(entry.Key);
                    }
                    else
                    {
                        _favouriteIds.Remove(entry.Key);
                    }
                }
            }

            if (_pendingRemoval is not null)
            {
                _favouriteIds.Remove(_pendingRemoval.RoomId);
            }

            foreach (var id in _pendingDeletes)
            {
                _favouriteIds.Remove(id);
            }
        }
    }

    public async Task<FavouriteToggleOutcome> ToggleFavouriteAsync(
        string roomId,
        string roomTitle,
        bool? currentKnownState = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);

        if (_appSession.CurrentRole is null)
        {
            lock (_gate)
            {
                _pendingSignInRoomId = roomId;
            }

            return FavouriteToggleOutcome.RequiresSignIn;
        }

        bool isCurrentlyFavourite;
        bool isPendingSameRoom;
        lock (_gate)
        {
            isPendingSameRoom = _pendingRemoval is not null
                && string.Equals(_pendingRemoval.RoomId, roomId, StringComparison.Ordinal);

            if (currentKnownState.HasValue && !isPendingSameRoom)
            {
                if (currentKnownState.Value)
                {
                    _favouriteIds.Add(roomId);
                }
                else
                {
                    _favouriteIds.Remove(roomId);
                }
            }

            isCurrentlyFavourite = _favouriteIds.Contains(roomId);
        }

        if (isCurrentlyFavourite)
        {
            return await RemoveWithUndoAsync(roomId, roomTitle, ct);
        }

        if (isPendingSameRoom && await UndoPendingRemovalAsync(roomId))
        {
            return FavouriteToggleOutcome.Undone;
        }

        return await AddFavouriteInternalAsync(roomId, ct);
    }

    public async Task<FavouriteToggleOutcome> RemoveWithUndoAsync(
        string roomId,
        string roomTitle,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);

        if (_appSession.CurrentRole is null)
        {
            return FavouriteToggleOutcome.RequiresSignIn;
        }

        PendingRemoval? previousPending;
        PendingRemoval currentPending;

        lock (_gate)
        {
            previousPending = _pendingRemoval;
            _pendingRemoval = null;
            if (previousPending is not null)
            {
                _pendingDeletes.Add(previousPending.RoomId);
            }

            _pendingDeletes.Remove(roomId);
            _favouriteIds.Remove(roomId);
            currentPending = new PendingRemoval(roomId);
            _pendingRemoval = currentPending;
        }

        // Flush any previous pending removal so the visible Undo snackbar always matches the latest item.
        if (previousPending is not null)
        {
            await CancelAndCommitAsync(previousPending, ct);
        }

        RaiseFavouriteChanged(roomId, isFavourite: false);

        _ = RunUndoWindowAsync(currentPending);
        if (_feedbackService is not null)
        {
            _ = _feedbackService.ShowUndoRemovedAsync(
                roomTitle,
                () => UndoPendingRemovalAsync(roomId),
                ct);
        }

        return FavouriteToggleOutcome.PendingRemoval;
    }

    public Task<bool> UndoPendingRemovalAsync(string roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return Task.FromResult(false);
        }

        PendingRemoval? cancelled = null;
        lock (_gate)
        {
            if (_pendingRemoval is not null
                && string.Equals(_pendingRemoval.RoomId, roomId, StringComparison.Ordinal))
            {
                cancelled = _pendingRemoval;
                _pendingRemoval = null;
                _favouriteIds.Add(roomId);
            }
        }

        if (cancelled is null)
        {
            return Task.FromResult(false);
        }

        cancelled.Cancel();
        RaiseFavouriteChanged(roomId, isFavourite: true);
        return Task.FromResult(true);
    }

    public async Task FlushPendingRemovalsAsync(CancellationToken ct = default)
    {
        PendingRemoval? pending;
        lock (_gate)
        {
            pending = _pendingRemoval;
            _pendingRemoval = null;
            if (pending is not null)
            {
                _pendingDeletes.Add(pending.RoomId);
            }
        }

        if (pending is not null)
        {
            if (_feedbackService is not null)
            {
                await _feedbackService.DismissUndoAsync(ct);
            }

            await CancelAndCommitAsync(pending, ct);
        }
    }

    public void ClearPendingSignInRoom()
    {
        if (_appSession.CurrentRole is not null)
        {
            return;
        }

        lock (_gate)
        {
            _pendingSignInRoomId = null;
        }
    }

    public void Dispose()
    {
        _appSession.RoleChanged -= OnRoleChanged;
        if (_replayer is not null)
        {
            _replayer.OperationDropped -= OnReplayerOperationDropped;
        }

        PendingRemoval? pending;
        lock (_gate)
        {
            pending = _pendingRemoval;
            _pendingRemoval = null;
            if (pending is not null)
            {
                _pendingDeletes.Add(pending.RoomId);
            }
        }

        pending?.Dispose();
    }

    private async Task<FavouriteToggleOutcome> AddFavouriteInternalAsync(string roomId, CancellationToken ct)
    {
        lock (_gate)
        {
            _pendingAdds.Add(roomId);
            _removedInSession.Remove(roomId);
            _favouriteIds.Add(roomId);
        }

        RaiseFavouriteChanged(roomId, isFavourite: true);

        var generation = _pendingQueue?.CurrentGeneration ?? 0;
        using var onlineOperation = _pendingQueue?.BeginOnlineOperation(roomId);
        try
        {
            if (_pendingQueue is not null && _connectivity is { IsOnline: false })
            {
                return await EnqueueOfflineAddAsync(roomId, ct);
            }

            await _gateway.AddFavouriteAsync(roomId, ct);
            if (_pendingQueue is not null)
            {
                await _pendingQueue.AcknowledgeOnlineOperationAsync(
                    PendingOperationKind.AddFavourite,
                    roomId,
                    generation,
                    CancellationToken.None);
            }

            return FavouriteToggleOutcome.Added;
        }
        catch (ApiException ex) when (ex.IsNetworkError && _pendingQueue is not null)
        {
            return await EnqueueOfflineAddAsync(roomId, ct);
        }
        catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.Conflict)
        {
            RollbackAdd(roomId);
            await NotifyErrorAsync("Fav_Error_LimitReached", ct);
            return FavouriteToggleOutcome.LimitExceeded;
        }
        catch (OperationCanceledException)
        {
            RollbackAdd(roomId);
            return FavouriteToggleOutcome.Failed;
        }
        catch (Exception)
        {
            RollbackAdd(roomId);
            await NotifyErrorAsync("Fav_Error_SyncFailed", ct);
            return FavouriteToggleOutcome.Failed;
        }
        finally
        {
            lock (_gate)
            {
                _pendingAdds.Remove(roomId);
            }
        }
    }

    private void RollbackAdd(string roomId)
    {
        lock (_gate)
        {
            _favouriteIds.Remove(roomId);
        }

        RaiseFavouriteChanged(roomId, isFavourite: false);
    }

    private async Task RunUndoWindowAsync(PendingRemoval pending)
    {
        try
        {
            await _delayProvider.DelayAsync(UndoWindow, pending.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        bool shouldCommit;
        lock (_gate)
        {
            shouldCommit = ReferenceEquals(_pendingRemoval, pending);
            if (shouldCommit)
            {
                _pendingRemoval = null;
                _pendingDeletes.Add(pending.RoomId);
            }
        }

        if (shouldCommit)
        {
            await CommitRemovalAsync(pending.RoomId, CancellationToken.None);
            pending.Dispose();
        }
    }

    private async Task CancelAndCommitAsync(PendingRemoval pending, CancellationToken ct)
    {
        pending.Cancel();
        pending.Dispose();
        await CommitRemovalAsync(pending.RoomId, ct);
    }

    private async Task CommitRemovalAsync(string roomId, CancellationToken ct)
    {
        var generation = _pendingQueue?.CurrentGeneration ?? 0;
        using var onlineOperation = _pendingQueue?.BeginOnlineOperation(roomId);
        try
        {
            if (_pendingQueue is not null && _connectivity is { IsOnline: false })
            {
                lock (_gate)
                {
                    _removedInSession.Add(roomId);
                }

                await EnqueueOfflineRemoveAsync(roomId);
                return;
            }

            await _gateway.RemoveFavouriteAsync(roomId, ct);
            lock (_gate)
            {
                _removedInSession.Add(roomId);
            }

            if (_pendingQueue is not null)
            {
                await _pendingQueue.AcknowledgeOnlineOperationAsync(
                    PendingOperationKind.RemoveFavourite,
                    roomId,
                    generation,
                    CancellationToken.None);
            }
        }
        catch (ApiException ex) when (ex.IsNetworkError && _pendingQueue is not null)
        {
            lock (_gate)
            {
                _removedInSession.Add(roomId);
            }

            await EnqueueOfflineRemoveAsync(roomId);
        }
        catch (OperationCanceledException)
        {
            RestoreRemoved(roomId);
        }
        catch (Exception)
        {
            RestoreRemoved(roomId);
            await NotifyErrorAsync("Fav_Error_SyncFailed", CancellationToken.None);
        }
        finally
        {
            lock (_gate)
            {
                _pendingDeletes.Remove(roomId);
            }
        }
    }

    private async Task<FavouriteToggleOutcome> EnqueueOfflineAddAsync(string roomId, CancellationToken ct)
    {
        if (_pendingQueue is not null && await _pendingQueue.EnqueueAddFavouriteAsync(roomId, ct))
        {
            await NotifyInfoAsync("Fav_Queued_Offline", ct);
            return FavouriteToggleOutcome.QueuedOffline;
        }

        RollbackAdd(roomId);
        await NotifyErrorAsync("Fav_Error_SyncFailed", ct);
        return FavouriteToggleOutcome.Failed;
    }

    private async Task EnqueueOfflineRemoveAsync(string roomId)
    {
        if (_pendingQueue is not null && await _pendingQueue.EnqueueRemoveFavouriteAsync(roomId, CancellationToken.None))
        {
            await NotifyInfoAsync("Fav_Queued_Offline_Removed", CancellationToken.None);
            return;
        }

        RestoreRemoved(roomId);
        await NotifyErrorAsync("Fav_Error_SyncFailed", CancellationToken.None);
    }

    private bool IsPendingRemovalUnsafe(string roomId) =>
        (_pendingRemoval is not null && string.Equals(_pendingRemoval.RoomId, roomId, StringComparison.Ordinal))
        || _pendingDeletes.Contains(roomId);

    private void RestoreRemoved(string roomId)
    {
        lock (_gate)
        {
            _removedInSession.Remove(roomId);
            _favouriteIds.Add(roomId);
        }

        RaiseFavouriteChanged(roomId, isFavourite: true);
    }

    private Task NotifyErrorAsync(string errorResourceKey, CancellationToken ct) =>
        _feedbackService?.ShowErrorAsync(errorResourceKey, ct) ?? Task.CompletedTask;

    private Task NotifyInfoAsync(string messageResourceKey, CancellationToken ct) =>
        _feedbackService?.ShowInfoAsync(messageResourceKey, ct) ?? Task.CompletedTask;

    private void RaiseFavouriteChanged(string roomId, bool isFavourite) =>
        FavouriteChanged?.Invoke(this, new FavouriteChangedEventArgs(roomId, isFavourite));

    private void OnReplayerOperationDropped(object? sender, PendingOperationDroppedEventArgs e)
    {
        if (e.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.NotFound)
        {
            var revertedState = e.Operation.Kind != PendingOperationKind.AddFavourite;
            lock (_gate)
            {
                if (revertedState)
                {
                    _favouriteIds.Add(e.Operation.RoomId);
                }
                else
                {
                    _favouriteIds.Remove(e.Operation.RoomId);
                }
            }

            RaiseFavouriteChanged(e.Operation.RoomId, revertedState);
        }

        if (!string.IsNullOrWhiteSpace(e.ErrorResourceKey))
        {
            _ = NotifyErrorAsync(e.ErrorResourceKey, CancellationToken.None);
        }
    }

    private void OnRoleChanged(object? sender, EventArgs e)
    {
        if (_appSession.CurrentRole is null)
        {
            PendingRemoval? pending;
            lock (_gate)
            {
                _favouriteIds.Clear();
                _removedInSession.Clear();
                pending = _pendingRemoval;
                _pendingRemoval = null;
            }

            pending?.Cancel();
            pending?.Dispose();
            return;
        }

        string? pendingSignInRoomId;
        lock (_gate)
        {
            pendingSignInRoomId = _pendingSignInRoomId;
            _pendingSignInRoomId = null;
        }

        if (!string.IsNullOrWhiteSpace(pendingSignInRoomId))
        {
            _ = ResumeSignedInWorkAsync(pendingSignInRoomId);
        }
        else if (_pendingQueue is not null || _replayer is not null || _cachedFavouritesReader is not null)
        {
            _ = ResumeSignedInWorkAsync(null);
        }
    }

    private async Task ResumeSignedInWorkAsync(string? pendingSignInRoomId)
    {
        // Read the offline queue first so the cached hearts are overlaid with what the user changed offline
        // (US06 AC1, UC-10 A3). Last queued change per room wins; true = pending add, false = pending remove.
        var pendingState = new Dictionary<string, bool>(StringComparer.Ordinal);
        if (_pendingQueue is not null)
        {
            foreach (var op in await _pendingQueue.GetPendingAsync())
            {
                pendingState[op.RoomId] = op.Kind == PendingOperationKind.AddFavourite;
            }
        }

        var changed = new List<(string RoomId, bool IsFavourite)>();

        if (_cachedFavouritesReader is not null)
        {
            var campusId = _campusSelection?.SelectedCampusId ?? string.Empty;
            var cached = await _cachedFavouritesReader.PeekFavouritesAsync(campusId);
            if (cached is not null)
            {
                lock (_gate)
                {
                    if (_favouriteIds.Count == 0)
                    {
                        foreach (var dto in cached.Value)
                        {
                            var id = dto.Room.Id;
                            if (!string.IsNullOrWhiteSpace(id)
                                && !IsPendingRemovalUnsafe(id)
                                && !(pendingState.TryGetValue(id, out var queuedAdd) && !queuedAdd)
                                && _favouriteIds.Add(id))
                            {
                                changed.Add((id, true));
                            }
                        }
                    }
                }
            }
        }

        if (pendingState.Count > 0)
        {
            lock (_gate)
            {
                foreach (var (roomId, isAdd) in pendingState)
                {
                    if (isAdd)
                    {
                        if (_favouriteIds.Add(roomId))
                        {
                            changed.Add((roomId, true));
                        }
                    }
                    else if (_favouriteIds.Remove(roomId))
                    {
                        changed.Add((roomId, false));
                    }
                }
            }
        }

        foreach (var (roomId, isFavourite) in changed)
        {
            RaiseFavouriteChanged(roomId, isFavourite);
        }

        if (!string.IsNullOrWhiteSpace(pendingSignInRoomId))
        {
            await AddFavouriteInternalAsync(pendingSignInRoomId, CancellationToken.None);
        }

        if (_replayer is not null)
        {
            await _replayer.ReplayPendingAsync();
        }
    }

    private sealed class PendingRemoval : IDisposable
    {
        private readonly CancellationTokenSource _cts = new();

        public PendingRemoval(string roomId)
        {
            RoomId = roomId;
        }

        public string RoomId { get; }

        public CancellationToken Token => _cts.Token;

        public void Cancel()
        {
            try
            {
                _cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public void Dispose() => _cts.Dispose();
    }
}
