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

    Task<DepositAttemptRecord?> RefreshTransactionAsync(Guid userId, DepositTransactionDto transaction);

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

internal sealed class DepositAttemptStorageException(string message, Exception? innerException = null)
    : IOException(message, innerException);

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
            throw new ArgumentException("A deposit attempt requires a user, room, and idempotency key.", nameof(record));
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
                throw new DepositAttemptStorageException("The session changed before the deposit attempt could be saved.");
            }

            var owner = (normalized.UserId, _sessionState.SessionEpoch);
            var stored = await LoadUserAttemptsUnsafeAsync(normalized.UserId);
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsCurrentAuthenticatedUser(owner.UserId) || owner.SessionEpoch != _sessionState.SessionEpoch)
            {
                throw new DepositAttemptStorageException("The session changed before the deposit attempt could be saved.");
            }

            var map = new Dictionary<string, DepositAttemptRecord>(stored, StringComparer.Ordinal)
            {
                [normalized.RoomId] = normalized
            };
            await PersistUserAttemptsUnsafeAsync(owner, map);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<DepositAttemptRecord?> RefreshTransactionAsync(Guid userId, DepositTransactionDto transaction)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        await _gate.WaitAsync();
        try
        {
            if (!IsCurrentAuthenticatedUser(userId))
            {
                return null;
            }

            var owner = (userId, _sessionState.SessionEpoch);
            var stored = await LoadUserAttemptsUnsafeAsync(userId);
            if (!stored.TryGetValue(transaction.RoomId, out var attempt) ||
                attempt.TransactionId != transaction.TransactionId)
            {
                return null;
            }

            var map = new Dictionary<string, DepositAttemptRecord>(stored, StringComparer.Ordinal);
            if (transaction.ParsedStatus.IsTerminal() && !attempt.AwaitingAmountReconfirmation)
            {
                map.Remove(attempt.RoomId);
                await PersistUserAttemptsUnsafeAsync(owner, map);
                return null;
            }

            // Read and update under one gate so a refresh cannot overwrite a confirmation from Checkout.
            var refreshed = attempt.WithTransaction(transaction, _timeProvider.GetUtcNow());
            map[attempt.RoomId] = refreshed;
            await PersistUserAttemptsUnsafeAsync(owner, map);
            return refreshed;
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

            var owner = (userId, _sessionState.SessionEpoch);
            var stored = await LoadUserAttemptsUnsafeAsync(userId);
            if (stored.ContainsKey(normalizedRoomId))
            {
                var map = new Dictionary<string, DepositAttemptRecord>(stored, StringComparer.Ordinal);
                map.Remove(normalizedRoomId);
                await PersistUserAttemptsUnsafeAsync(owner, map);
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

            var owner = (userId, _sessionState.SessionEpoch);
            var stored = await LoadUserAttemptsUnsafeAsync(userId);
            var keysToRemove = stored
                .Where(pair => pair.Value.TransactionId == transactionId)
                .Select(pair => pair.Key)
                .ToArray();

            if (keysToRemove.Length == 0)
            {
                return;
            }

            var map = new Dictionary<string, DepositAttemptRecord>(stored, StringComparer.Ordinal);
            foreach (var key in keysToRemove)
            {
                map.Remove(key);
            }

            await PersistUserAttemptsUnsafeAsync(owner, map);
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
        catch (Exception ex)
        {
            throw new DepositAttemptStorageException("Could not read deposit attempts from secure storage.", ex);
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

    private async Task PersistUserAttemptsUnsafeAsync(
        (Guid UserId, long Epoch) owner,
        Dictionary<string, DepositAttemptRecord> map)
    {
        if (!IsCurrentAuthenticatedUser(owner.UserId) || _sessionState.SessionEpoch != owner.Epoch)
        {
            throw new DepositAttemptStorageException("The session changed before the deposit attempt could be saved.");
        }

        var key = BuildStorageKey(owner.UserId);
        try
        {
            if (map.Count == 0)
            {
                _secureStorage.Remove(key);
            }
            else
            {
                var json = JsonSerializer.Serialize(map.Values.ToList(), SerializerOptions);
                await _secureStorage.SetAsync(key, json);
            }
        }
        catch (Exception ex)
        {
            throw new DepositAttemptStorageException("Could not save deposit attempts to secure storage.", ex);
        }

        if (IsCurrentAuthenticatedUser(owner.UserId) && _sessionState.SessionEpoch == owner.Epoch)
        {
            _cachedOwner = owner;
            _cachedRecords = map;
        }
    }

    internal static string BuildStorageKey(Guid userId) => $"{StorageKeyPrefix}{userId:N}";
}
