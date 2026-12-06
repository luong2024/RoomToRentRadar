using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;

namespace RoomToRentRadar.Services.Payments;

public sealed class SePayCheckoutStore : ISePayCheckoutStore
{
    public static readonly TimeSpan DefaultTtl = TimeSpan.FromMinutes(30);
    public const int DefaultMaxEntries = 64;

    private readonly Lock _sync = new();
    private readonly Dictionary<Guid, StoredSession> _sessions = new();
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _ttl;
    private readonly int _maxEntries;

    [ActivatorUtilitiesConstructor]
    public SePayCheckoutStore()
        : this(TimeProvider.System, DefaultTtl, DefaultMaxEntries)
    {
    }

    public SePayCheckoutStore(TimeProvider timeProvider, TimeSpan? ttl = null, int maxEntries = DefaultMaxEntries)
    {
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _ttl = ttl ?? DefaultTtl;
        if (_ttl <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(ttl), "Session TTL must be positive.");
        }

        if (maxEntries <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxEntries), "Maximum session count must be positive.");
        }

        _maxEntries = maxEntries;
    }

    public void Set(Guid bookingId, SePayCheckoutSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var now = _timeProvider.GetUtcNow();

        lock (_sync)
        {
            PruneExpiredLocked(now);

            if (!_sessions.ContainsKey(bookingId) && _sessions.Count >= _maxEntries)
            {
                EvictOldestLocked();
            }

            _sessions[bookingId] = new StoredSession(session, now, now + _ttl);
        }
    }

    public bool TryGet(Guid bookingId, [MaybeNullWhen(false)] out SePayCheckoutSession session)
    {
        var now = _timeProvider.GetUtcNow();

        lock (_sync)
        {
            if (!_sessions.TryGetValue(bookingId, out var entry))
            {
                session = null;
                return false;
            }

            if (entry.ExpiresAtUtc <= now)
            {
                _sessions.Remove(bookingId);
                session = null;
                return false;
            }

            session = entry.Session;
            return true;
        }
    }

    public void Remove(Guid bookingId)
    {
        lock (_sync)
        {
            _sessions.Remove(bookingId);
        }
    }

    private void PruneExpiredLocked(DateTimeOffset now)
    {
        List<Guid>? expired = null;
        foreach (var (key, entry) in _sessions)
        {
            if (entry.ExpiresAtUtc <= now)
            {
                expired ??= [];
                expired.Add(key);
            }
        }

        if (expired is null)
        {
            return;
        }

        foreach (var key in expired)
        {
            _sessions.Remove(key);
        }
    }

    private void EvictOldestLocked()
    {
        Guid? oldestKey = null;
        DateTimeOffset oldestTime = DateTimeOffset.MaxValue;

        foreach (var (key, entry) in _sessions)
        {
            if (entry.CreatedAtUtc < oldestTime)
            {
                oldestTime = entry.CreatedAtUtc;
                oldestKey = key;
            }
        }

        if (oldestKey is { } keyToRemove)
        {
            _sessions.Remove(keyToRemove);
        }
    }

    private readonly record struct StoredSession(
        SePayCheckoutSession Session,
        DateTimeOffset CreatedAtUtc,
        DateTimeOffset ExpiresAtUtc);
}
