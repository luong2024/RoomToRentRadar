using RoomToRentRadar.Client.Adapters.Abstractions;

namespace RoomToRentRadar.Client.Adapters.Caching;

/// <summary>
/// Persistent queue for offline favourite mutations backed by <see cref="ICacheStore"/> (erd.md §5).
/// Tracks a generation-scoped in-memory state overlay so pages can apply pending add/remove state
/// synchronously without blocking UI bindings.
/// </summary>
public sealed class SqlitePendingOperationQueue : IPendingOperationQueue, IDisposable
{
    private readonly ICacheStore _cacheStore;
    private readonly Lock _snapshotGate = new();
    private readonly Dictionary<string, PendingOperationKind> _snapshot = new(StringComparer.Ordinal);
    private long _snapshotGeneration;

    public SqlitePendingOperationQueue(ICacheStore cacheStore)
    {
        _cacheStore = cacheStore ?? throw new ArgumentNullException(nameof(cacheStore));
        _snapshotGeneration = _cacheStore.Generation;
        _cacheStore.Cleared += OnCacheCleared;
    }

    public long CurrentGeneration => _cacheStore.Generation;

    public event EventHandler? QueueChanged;

    public async Task<bool> EnqueueAddFavouriteAsync(string roomId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        var normalizedRoomId = roomId.Trim();
        var generation = _cacheStore.Generation;

        var ok = await _cacheStore.EnqueuePendingOperationAsync(
            PendingOperationKind.AddFavourite,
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
                _snapshot[normalizedRoomId] = PendingOperationKind.AddFavourite;
            }
        }

        QueueChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public async Task<bool> EnqueueRemoveFavouriteAsync(string roomId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        var normalizedRoomId = roomId.Trim();
        var generation = _cacheStore.Generation;

        var ok = await _cacheStore.EnqueuePendingOperationAsync(
            PendingOperationKind.RemoveFavourite,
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
                if (_snapshot.TryGetValue(normalizedRoomId, out var existing)
                    && existing == PendingOperationKind.AddFavourite)
                {
                    _snapshot.Remove(normalizedRoomId);
                }
                else
                {
                    _snapshot[normalizedRoomId] = PendingOperationKind.RemoveFavourite;
                }
            }
        }

        QueueChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public async Task<IReadOnlyList<PendingOperation>> GetPendingAsync(CancellationToken ct = default)
    {
        var generation = _cacheStore.Generation;
        var items = await _cacheStore.GetPendingOperationsAsync(ct);

        lock (_snapshotGate)
        {
            SyncGenerationUnsafe();
            if (_snapshotGeneration == generation)
            {
                _snapshot.Clear();
                foreach (var item in items)
                {
                    _snapshot[item.RoomId] = item.Kind;
                }
            }
        }

        return items;
    }

    public async Task RemoveAsync(string operationId, long expectedGeneration, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operationId);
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

    private void OnCacheCleared(object? sender, EventArgs e)
    {
        lock (_snapshotGate)
        {
            _snapshot.Clear();
            _snapshotGeneration = _cacheStore.Generation;
        }

        QueueChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SyncGenerationUnsafe()
    {
        var current = _cacheStore.Generation;
        if (_snapshotGeneration != current)
        {
            _snapshot.Clear();
            _snapshotGeneration = current;
        }
    }
}
