using System.Text.Json;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Models.Deposits;

namespace RoomToRentRadar.Services.Deposits;

/// <summary>
/// Persists non-sensitive deposit attempt references scoped strictly per user ID to enable
/// idempotent create retries, browser return reconciliation, and crash/restart recovery without cross-account leakage.
/// </summary>
public interface IDepositAttemptStore
{
    Task<DepositAttemptRecord?> GetActiveAttemptForRoomAsync(
        Guid userId,
        string roomId,
        CancellationToken cancellationToken = default);

    Task<DepositAttemptRecord?> GetAttemptByTransactionIdAsync(
        Guid userId,
        Guid transactionId,
        CancellationToken cancellationToken = default);

    Task<DepositAttemptRecord?> GetMostRecentActiveAttemptAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task SaveAttemptAsync(
        DepositAttemptRecord record,
        CancellationToken cancellationToken = default);

    Task RemoveAttemptForRoomAsync(
        Guid userId,
        string roomId,
        CancellationToken cancellationToken = default);

    Task RemoveAttemptByTransactionIdAsync(
        Guid userId,
        Guid transactionId,
        CancellationToken cancellationToken = default);

    void ClearInMemoryCache();
}

public sealed class SecureDepositAttemptStore : IDepositAttemptStore, IDisposable
{
    private const string StorageKeyPrefix = "deposit_attempts_v1_";
    private static readonly TimeSpan RetentionWindow = TimeSpan.FromHours(24);

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly ISecureStorageService _secureStorage;
    private readonly IAuthSessionState _sessionState;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private (Guid UserId, long SessionEpoch)? _cachedOwner;
    private Dictionary<string, DepositAttemptRecord>? _cachedRecords;
    private bool _disposed;

    public SecureDepositAttemptStore(
        ISecureStorageService secureStorage,
        IAuthSessionState sessionState,
        TimeProvider? timeProvider = null)
    {
        _secureStorage = secureStorage ?? throw new ArgumentNullException(nameof(secureStorage));
        _sessionState = sessionState ?? throw new ArgumentNullException(nameof(sessionState));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _sessionState.CurrentUserChanged += OnCurrentUserChanged;
    }

    public async Task<DepositAttemptRecord?> GetActiveAttemptForRoomAsync(
        Guid userId,
        string roomId,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty || string.IsNullOrWhiteSpace(roomId))
        {
            return null;
        }

        var normalizedRoomId = roomId.Trim();
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!IsCurrentAuthenticatedUser(userId))
            {
                return null;
            }

            var map = await LoadUserAttemptsUnsafeAsync(userId);
            return map.TryGetValue(normalizedRoomId, out var record) && record.IsActive
                ? record
                : null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<DepositAttemptRecord?> GetAttemptByTransactionIdAsync(
        Guid userId,
        Guid transactionId,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty || transactionId == Guid.Empty)
        {
            return null;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!IsCurrentAuthenticatedUser(userId))
            {
                return null;
            }

            var map = await LoadUserAttemptsUnsafeAsync(userId);
            return map.Values.FirstOrDefault(r => r.TransactionId == transactionId);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<DepositAttemptRecord?> GetMostRecentActiveAttemptAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            return null;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!IsCurrentAuthenticatedUser(userId))
            {
                return null;
            }

            var map = await LoadUserAttemptsUnsafeAsync(userId);
            return map.Values
                .Where(r => r.IsActive)
                .OrderByDescending(r => r.UpdatedAtUtc)
                .FirstOrDefault();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAttemptAsync(
        DepositAttemptRecord record,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (record.UserId == Guid.Empty ||
            string.IsNullOrWhiteSpace(record.RoomId) ||
            string.IsNullOrWhiteSpace(record.IdempotencyKey))
        {
            return;
        }

        var normalized = record with
        {
            RoomId = record.RoomId.Trim(),
            IdempotencyKey = record.IdempotencyKey.Trim()
        };

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!IsCurrentAuthenticatedUser(normalized.UserId))
            {
                return;
            }

            var map = await LoadUserAttemptsUnsafeAsync(normalized.UserId);
            map[normalized.RoomId] = normalized;
            await PersistUserAttemptsUnsafeAsync(normalized.UserId, map);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RemoveAttemptForRoomAsync(
        Guid userId,
        string roomId,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty || string.IsNullOrWhiteSpace(roomId))
        {
            return;
        }

        var normalizedRoomId = roomId.Trim();
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!IsCurrentAuthenticatedUser(userId))
            {
                return;
            }

            var map = await LoadUserAttemptsUnsafeAsync(userId);
            if (map.Remove(normalizedRoomId))
            {
                await PersistUserAttemptsUnsafeAsync(userId, map);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RemoveAttemptByTransactionIdAsync(
        Guid userId,
        Guid transactionId,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty || transactionId == Guid.Empty)
        {
            return;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!IsCurrentAuthenticatedUser(userId))
            {
                return;
            }

            var map = await LoadUserAttemptsUnsafeAsync(userId);
            var keysToRemove = map
                .Where(pair => pair.Value.TransactionId == transactionId)
                .Select(pair => pair.Key)
                .ToArray();

            if (keysToRemove.Length == 0)
            {
                return;
            }

            foreach (var key in keysToRemove)
            {
                map.Remove(key);
            }

            await PersistUserAttemptsUnsafeAsync(userId, map);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void ClearInMemoryCache()
    {
        _cachedOwner = null;
        _cachedRecords = null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _sessionState.CurrentUserChanged -= OnCurrentUserChanged;
        ClearInMemoryCache();
        _gate.Dispose();
    }

    private void OnCurrentUserChanged(object? sender, AuthUser? user)
    {
        ClearInMemoryCache();
    }

    private bool IsCurrentAuthenticatedUser(Guid userId) =>
        _sessionState.IsAuthenticated &&
        _sessionState.CurrentUser is { } current &&
        current.Id == userId;

    private async Task<Dictionary<string, DepositAttemptRecord>> LoadUserAttemptsUnsafeAsync(Guid userId)
    {
        var currentOwner = (userId, _sessionState.SessionEpoch);
        if (_cachedOwner == currentOwner && _cachedRecords is not null)
        {
            return _cachedRecords;
        }

        var map = new Dictionary<string, DepositAttemptRecord>(StringComparer.Ordinal);
        var key = BuildStorageKey(userId);
        string? json;
        try
        {
            json = await _secureStorage.GetAsync(key);
        }
        catch
        {
            json = null;
        }

        if (!string.IsNullOrWhiteSpace(json))
        {
            try
            {
                var persisted = JsonSerializer.Deserialize<List<DepositAttemptRecord>>(json, SerializerOptions);
                var cutoff = _timeProvider.GetUtcNow().Subtract(RetentionWindow);
                if (persisted is not null)
                {
                    foreach (var item in persisted)
                    {
                        if (item is null ||
                            item.UserId != userId ||
                            string.IsNullOrWhiteSpace(item.RoomId) ||
                            string.IsNullOrWhiteSpace(item.IdempotencyKey) ||
                            item.UpdatedAtUtc < cutoff)
                        {
                            continue;
                        }

                        map[item.RoomId.Trim()] = item;
                    }
                }
            }
            catch (JsonException)
            {
                // Ignore corrupted local attempt storage; Backend remains source of truth.
            }
        }

        _cachedOwner = currentOwner;
        _cachedRecords = map;
        return map;
    }

    private async Task PersistUserAttemptsUnsafeAsync(Guid userId, Dictionary<string, DepositAttemptRecord> map)
    {
        var key = BuildStorageKey(userId);
        try
        {
            if (map.Count == 0)
            {
                _secureStorage.Remove(key);
                return;
            }

            var json = JsonSerializer.Serialize(map.Values.ToList(), SerializerOptions);
            await _secureStorage.SetAsync(key, json);
        }
        catch
        {
            // Keep in-memory state intact if platform secure storage temporarily fails.
        }
    }

    internal static string BuildStorageKey(Guid userId) => $"{StorageKeyPrefix}{userId:N}";
}
