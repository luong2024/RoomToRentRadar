namespace RoomToRentRadar.Services.Compare.Core;

/// <summary>
/// Thread-safe on-device compare tray coordinator (US10 AC1, BR-CPR-01).
/// Works identically for guests and signed-in users.
/// </summary>
public sealed class CompareTrayService : ICompareTrayService
{
    private readonly ICompareTrayStore _store;
    private readonly Func<DateTime> _utcNow;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<CompareTrayItem> _items = [];
    private bool _isLoaded;

    public CompareTrayService(ICompareTrayStore store, Func<DateTime>? utcNow = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    public IReadOnlyList<CompareTrayItem> Items
    {
        get
        {
            lock (_items)
            {
                return _items.ToList();
            }
        }
    }

    public int Count
    {
        get
        {
            lock (_items)
            {
                return _items.Count;
            }
        }
    }

    public bool IsFull => Count >= ICompareTrayService.MaxItems;

    public event EventHandler? Changed;

    public bool Contains(string roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return false;
        }

        var trimmed = roomId.Trim();
        lock (_items)
        {
            return _items.Any(item => string.Equals(item.RoomId, trimmed, StringComparison.Ordinal));
        }
    }

    public async Task EnsureLoadedAsync(CancellationToken ct = default)
    {
        if (_isLoaded)
        {
            return;
        }

        var changed = false;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!_isLoaded)
            {
                await LoadCoreAsync(ct).ConfigureAwait(false);
                changed = true;
            }
        }
        finally
        {
            _gate.Release();
        }

        if (changed)
        {
            RaiseChanged();
        }
    }

    public async Task<CompareAddResult> ToggleAsync(string roomId, string title, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        var trimmedId = roomId.Trim();
        var normalizedTitle = NormalizeTitle(title, trimmedId);

        CompareAddResult result;
        var shouldRaise = false;

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!_isLoaded)
            {
                await LoadCoreAsync(ct).ConfigureAwait(false);
            }

            List<CompareTrayItem> snapshot;
            lock (_items)
            {
                var existingIndex = _items.FindIndex(item => string.Equals(item.RoomId, trimmedId, StringComparison.Ordinal));
                if (existingIndex >= 0)
                {
                    _items.RemoveAt(existingIndex);
                    snapshot = _items.ToList();
                    result = new CompareAddResult(CompareAddOutcome.Removed, snapshot);
                    shouldRaise = true;
                }
                else if (_items.Count >= ICompareTrayService.MaxItems)
                {
                    snapshot = _items.ToList();
                    return new CompareAddResult(CompareAddOutcome.TrayFull, snapshot);
                }
                else
                {
                    _items.Add(new CompareTrayItem(trimmedId, normalizedTitle, _utcNow()));
                    snapshot = _items.ToList();
                    result = new CompareAddResult(CompareAddOutcome.Added, snapshot);
                    shouldRaise = true;
                }
            }

            await _store.SaveAsync(snapshot, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        if (shouldRaise)
        {
            RaiseChanged();
        }

        return result;
    }

    public async Task<CompareAddResult> ReplaceAsync(
        string existingRoomId,
        string newRoomId,
        string newTitle,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(existingRoomId);
        ArgumentException.ThrowIfNullOrWhiteSpace(newRoomId);

        var oldId = existingRoomId.Trim();
        var replacementId = newRoomId.Trim();
        var normalizedTitle = NormalizeTitle(newTitle, replacementId);

        List<CompareTrayItem> snapshot;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!_isLoaded)
            {
                await LoadCoreAsync(ct).ConfigureAwait(false);
            }

            lock (_items)
            {
                var targetIndex = _items.FindIndex(item => string.Equals(item.RoomId, oldId, StringComparison.Ordinal));
                if (targetIndex < 0)
                {
                    throw new InvalidOperationException($"Room '{oldId}' is not in the compare tray.");
                }

                // Prevent duplicates if replacementId was already in another slot.
                var existingReplacementIndex = _items.FindIndex(
                    item => string.Equals(item.RoomId, replacementId, StringComparison.Ordinal));

                if (existingReplacementIndex >= 0 && existingReplacementIndex != targetIndex)
                {
                    _items.RemoveAt(targetIndex);
                }
                else
                {
                    _items[targetIndex] = new CompareTrayItem(replacementId, normalizedTitle, _utcNow());
                }

                snapshot = _items.ToList();
            }

            await _store.SaveAsync(snapshot, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        RaiseChanged();
        return new CompareAddResult(CompareAddOutcome.Replaced, snapshot);
    }

    public async Task RemoveAsync(string roomId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return;
        }

        var trimmedId = roomId.Trim();
        var removed = false;

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!_isLoaded)
            {
                await LoadCoreAsync(ct).ConfigureAwait(false);
            }

            List<CompareTrayItem> snapshot;
            lock (_items)
            {
                var index = _items.FindIndex(item => string.Equals(item.RoomId, trimmedId, StringComparison.Ordinal));
                if (index < 0)
                {
                    return;
                }

                _items.RemoveAt(index);
                snapshot = _items.ToList();
                removed = true;
            }

            await _store.SaveAsync(snapshot, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        if (removed)
        {
            RaiseChanged();
        }
    }

    public async Task ClearAsync(CancellationToken ct = default)
    {
        var hadItems = false;

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!_isLoaded)
            {
                await LoadCoreAsync(ct).ConfigureAwait(false);
            }

            lock (_items)
            {
                if (_items.Count == 0)
                {
                    return;
                }

                _items.Clear();
                hadItems = true;
            }

            await _store.SaveAsync(Array.Empty<CompareTrayItem>(), ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        if (hadItems)
        {
            RaiseChanged();
        }
    }

    private async Task LoadCoreAsync(CancellationToken ct)
    {
        var persisted = await _store.LoadAsync(ct).ConfigureAwait(false);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var sanitized = persisted
            .Where(item => !string.IsNullOrWhiteSpace(item.RoomId))
            .OrderBy(item => item.AddedAtUtc)
            .ThenBy(item => item.RoomId, StringComparer.Ordinal)
            .Select(item => new CompareTrayItem(
                item.RoomId.Trim(),
                NormalizeTitle(item.Title, item.RoomId.Trim()),
                item.AddedAtUtc))
            .Where(item => seen.Add(item.RoomId))
            .Take(ICompareTrayService.MaxItems)
            .ToList();

        lock (_items)
        {
            _items.Clear();
            _items.AddRange(sanitized);
        }

        _isLoaded = true;
    }

    private static string NormalizeTitle(string? title, string fallbackRoomId) =>
        string.IsNullOrWhiteSpace(title) ? fallbackRoomId : title.Trim();

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);
}
