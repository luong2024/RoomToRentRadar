using RoomToRentRadar.Client.Adapters.Abstractions;

namespace RoomToRentRadar.Client.Adapters.Caching;

/// <summary>
/// Persistent queue for offline favourite mutations backed by <see cref="ICacheStore"/> (erd.md §5).
/// Tracks generation-scoped in-memory states and per-room write sequences so new online or offline
/// actions supersede older queued rows—even if an older replay request is currently in flight.
/// </summary>
public sealed class SqlitePendingOperationQueue : IPendingOperationQueue, IDisposable
{
    private readonly ICacheStore _cacheStore;
    private readonly Lock _snapshotGate = new();
    private readonly Dictionary<string, PendingOperationKind> _snapshot = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _snapshotIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _activeOnlineCounts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _roomSequences = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (PendingOperationKind Kind, long Seq)> _latestOnlineActions = new(StringComparer.Ordinal);
    private long _snapshotGeneration;
    private long _mutationEpoch;

    public SqlitePendingOperationQueue(ICacheStore cacheStore)
    {
        _cacheStore = cacheStore ?? throw new ArgumentNullException(nameof(cacheStore));
        _snapshotGeneration = _cacheStore.Generation;
        _cacheStore.Cleared += OnCacheCleared;
    }

    public long CurrentGeneration => _cacheStore.Generation;

    public event EventHandler? QueueChanged;

    public IDisposable BeginOnlineOperation(string roomId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        var normalizedRoomId = roomId.Trim();

        lock (_snapshotGate)
        {
            SyncGenerationUnsafe();
            _activeOnlineCounts[normalizedRoomId] = _activeOnlineCounts.GetValueOrDefault(normalizedRoomId) + 1;
        }

        return new OnlineOperationLease(this, normalizedRoomId);
    }

    public bool ShouldSkipReplay(PendingOperation operation, long expectedGeneration)
    {
        ArgumentNullException.ThrowIfNull(operation);
        var normalizedRoomId = operation.RoomId.Trim();

        lock (_snapshotGate)
        {
            SyncGenerationUnsafe();
            if (_snapshotGeneration != expectedGeneration)
            {
                return true;
            }

            if (_activeOnlineCounts.GetValueOrDefault(normalizedRoomId) > 0)
            {
                return true;
            }

            return !_snapshotIds.TryGetValue(normalizedRoomId, out var liveId)
                || !string.Equals(liveId, operation.Id, StringComparison.Ordinal);
        }
    }

    public Task<bool> EnqueueAddFavouriteAsync(string roomId, CancellationToken ct = default)
        => EnqueueAsync(PendingOperationKind.AddFavourite, roomId, ct);

    public Task<bool> EnqueueRemoveFavouriteAsync(string roomId, CancellationToken ct = default)
        => EnqueueAsync(PendingOperationKind.RemoveFavourite, roomId, ct);

    public async Task AcknowledgeOnlineOperationAsync(
        PendingOperationKind completedKind,
        string roomId,
        long expectedGeneration,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        var normalizedRoomId = roomId.Trim();

        bool shouldDeleteFromStore;
        lock (_snapshotGate)
        {
            SyncGenerationUnsafe();
            if (_snapshotGeneration != expectedGeneration)
            {
                return;
            }

            var nextSeq = _roomSequences.GetValueOrDefault(normalizedRoomId) + 1;
            _roomSequences[normalizedRoomId] = nextSeq;
            _latestOnlineActions[normalizedRoomId] = (completedKind, nextSeq);
            _snapshot.Remove(normalizedRoomId);
            _snapshotIds.Remove(normalizedRoomId);
            _mutationEpoch++;
            shouldDeleteFromStore = true;
        }

        if (shouldDeleteFromStore)
        {
            await _cacheStore.RemovePendingOperationForRoomAsync(normalizedRoomId, expectedGeneration, ct);
            QueueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public long GetRoomSequence(string roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return 0;
        }

        lock (_snapshotGate)
        {
            SyncGenerationUnsafe();
            return _roomSequences.GetValueOrDefault(roomId.Trim());
        }
    }

    public async Task<InFlightReplayResolution> ResolveAfterInFlightReplayAsync(
        string operationId,
        PendingOperationKind sentKind,
        string roomId,
        long sequenceBefore,
        long expectedGeneration,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        var normalizedRoomId = roomId.Trim();

        PendingOperationKind? compensatingKind = null;
        var superseded = false;
        var stillActive = false;
        long currentSeq;

        lock (_snapshotGate)
        {
            SyncGenerationUnsafe();
            if (_snapshotGeneration != expectedGeneration)
            {
                return new InFlightReplayResolution(WasSuperseded: true, CompensatingKind: null, LatestRoomSequence: 0);
            }

            currentSeq = _roomSequences.GetValueOrDefault(normalizedRoomId);
            if (currentSeq == sequenceBefore)
            {
                stillActive = true;
                _snapshot.Remove(normalizedRoomId);
                _snapshotIds.Remove(normalizedRoomId);
            }
            else
            {
                superseded = true;
                if (!_snapshot.ContainsKey(normalizedRoomId)
                    && _latestOnlineActions.TryGetValue(normalizedRoomId, out var latestOnline)
                    && latestOnline.Seq == currentSeq
                    && latestOnline.Kind != sentKind)
                {
                    compensatingKind = latestOnline.Kind;
                }
            }

            _mutationEpoch++;
        }

        if (stillActive)
        {
            await _cacheStore.RemovePendingOperationAsync(operationId, expectedGeneration, ct);
            await GetPendingAsync(ct);
            QueueChanged?.Invoke(this, EventArgs.Empty);
            return new InFlightReplayResolution(WasSuperseded: false, CompensatingKind: null, LatestRoomSequence: currentSeq);
        }

        await _cacheStore.RemovePendingOperationAsync(operationId, expectedGeneration, ct);
        return new InFlightReplayResolution(superseded, compensatingKind, currentSeq);
    }

    public async Task<IReadOnlyList<PendingOperation>> GetPendingAsync(CancellationToken ct = default)
    {
        while (true)
        {
            long epochBefore;
            long genBefore;
            lock (_snapshotGate)
            {
                SyncGenerationUnsafe();
                epochBefore = _mutationEpoch;
                genBefore = _snapshotGeneration;
            }

            var items = await _cacheStore.GetPendingOperationsAsync(ct);

            lock (_snapshotGate)
            {
                SyncGenerationUnsafe();
                if ((_snapshotGeneration != genBefore || _mutationEpoch != epochBefore) && !ct.IsCancellationRequested)
                {
                    continue;
                }

                _snapshot.Clear();
                _snapshotIds.Clear();
                foreach (var item in items)
                {
                    _snapshot[item.RoomId] = item.Kind;
                    _snapshotIds[item.RoomId] = item.Id;
                }

                return items;
            }
        }
    }

    public async Task RemoveAsync(string operationId, long expectedGeneration, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operationId);
        lock (_snapshotGate)
        {
            _mutationEpoch++;
        }

        await _cacheStore.RemovePendingOperationAsync(operationId, expectedGeneration, ct);
        await GetPendingAsync(ct);
        QueueChanged?.Invoke(this, EventArgs.Empty);
    }

    public Task MarkAttemptAsync(string operationId, long expectedGeneration, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operationId);
        return _cacheStore.IncrementPendingOperationAttemptAsync(operationId, expectedGeneration, ct);
    }

    public IReadOnlyDictionary<string, PendingOperationKind> GetPendingStatesSnapshot()
    {
        lock (_snapshotGate)
        {
            SyncGenerationUnsafe();
            return new Dictionary<string, PendingOperationKind>(_snapshot, StringComparer.Ordinal);
        }
    }

    public void Dispose() => _cacheStore.Cleared -= OnCacheCleared;

    private async Task<bool> EnqueueAsync(PendingOperationKind kind, string roomId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        var normalizedRoomId = roomId.Trim();
        var generation = _cacheStore.Generation;

        // Bump sequence before awaiting SQLite so any concurrent in-flight replay detects the newer user intent immediately.
        lock (_snapshotGate)
        {
            SyncGenerationUnsafe();
            if (_snapshotGeneration == generation)
            {
                _roomSequences[normalizedRoomId] = _roomSequences.GetValueOrDefault(normalizedRoomId) + 1;
                _snapshotIds.Remove(normalizedRoomId);
                _mutationEpoch++;
            }
        }

        var ok = await _cacheStore.EnqueuePendingOperationAsync(
            kind,
            normalizedRoomId,
            generation,
            ct);

        if (!ok)
        {
            return false;
        }

        lock (_snapshotGate)
        {
            SyncGenerationUnsafe();
            if (_snapshotGeneration == generation)
            {
                _snapshot[normalizedRoomId] = kind;
                _mutationEpoch++;
            }
        }

        QueueChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private void EndOnlineOperation(string normalizedRoomId)
    {
        lock (_snapshotGate)
        {
            if (_activeOnlineCounts.TryGetValue(normalizedRoomId, out var count))
            {
                if (count <= 1)
                {
                    _activeOnlineCounts.Remove(normalizedRoomId);
                }
                else
                {
                    _activeOnlineCounts[normalizedRoomId] = count - 1;
                }
            }
        }
    }

    private void OnCacheCleared(object? sender, EventArgs e)
    {
        lock (_snapshotGate)
        {
            _snapshot.Clear();
            _snapshotIds.Clear();
            _activeOnlineCounts.Clear();
            _roomSequences.Clear();
            _latestOnlineActions.Clear();
            _snapshotGeneration = _cacheStore.Generation;
            _mutationEpoch++;
        }

        QueueChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SyncGenerationUnsafe()
    {
        var current = _cacheStore.Generation;
        if (_snapshotGeneration != current)
        {
            _snapshot.Clear();
            _snapshotIds.Clear();
            _activeOnlineCounts.Clear();
            _roomSequences.Clear();
            _latestOnlineActions.Clear();
            _snapshotGeneration = current;
            _mutationEpoch++;
        }
    }

    private sealed class OnlineOperationLease(SqlitePendingOperationQueue owner, string normalizedRoomId) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                owner.EndOnlineOperation(normalizedRoomId);
            }
        }
    }
}
