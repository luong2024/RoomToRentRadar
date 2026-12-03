using System.Net;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Client.Adapters.Abstractions;

namespace RoomToRentRadar.Client.Adapters.Caching;

/// <summary>
/// Sequential single-runner replayer for queued offline favourite operations (ADR-004, T19-T20, T24, T26).
/// Subscribes only to connectivity changes and holds zero references to UI/PageModels.
/// </summary>
public sealed class PendingOperationReplayer : IPendingOperationReplayer, IDisposable
{
    private readonly IPendingOperationQueue _queue;
    private readonly IFavouriteGateway _favouriteGateway;
    private readonly IConnectivity _connectivity;
    private readonly ILogger<PendingOperationReplayer>? _logger;
    private readonly ICacheStore? _cacheStore;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private volatile bool _disposed;

    public PendingOperationReplayer(
        IPendingOperationQueue queue,
        IFavouriteGateway favouriteGateway,
        IConnectivity connectivity,
        ILogger<PendingOperationReplayer>? logger = null,
        ICacheStore? cacheStore = null)
    {
        _queue = queue ?? throw new ArgumentNullException(nameof(queue));
        _favouriteGateway = favouriteGateway ?? throw new ArgumentNullException(nameof(favouriteGateway));
        _connectivity = connectivity ?? throw new ArgumentNullException(nameof(connectivity));
        _logger = logger;
        _cacheStore = cacheStore;

        _connectivity.ConnectivityChanged += OnConnectivityChanged;
    }

    public event EventHandler<PendingOperationDroppedEventArgs>? OperationDropped;

    public event EventHandler? OperationSynced;

    public async Task ReplayPendingAsync(CancellationToken ct = default)
    {
        if (_disposed || !_connectivity.IsOnline)
        {
            return;
        }

        await _gate.WaitAsync(ct);
        try
        {
            if (_disposed || !_connectivity.IsOnline)
            {
                return;
            }

            var handledIdsThisPass = new HashSet<string>(StringComparer.Ordinal);
            var handledRoomsThisPass = new HashSet<string>(StringComparer.Ordinal);
            var stopForNetwork = false;

            while (!stopForNetwork && !_disposed && _connectivity.IsOnline && !ct.IsCancellationRequested)
            {
                var generation = _queue.CurrentGeneration;
                var pending = await _queue.GetPendingAsync(ct);

                PendingOperation? nextOp = null;
                foreach (var candidate in pending)
                {
                    if (handledIdsThisPass.Contains(candidate.Id)
                        || handledRoomsThisPass.Contains(candidate.RoomId))
                    {
                        continue;
                    }

                    if (_queue.ShouldSkipReplay(candidate, generation))
                    {
                        handledIdsThisPass.Add(candidate.Id);
                        continue;
                    }

                    nextOp = candidate;
                    break;
                }

                if (nextOp is null
                    || _disposed
                    || !_connectivity.IsOnline
                    || ct.IsCancellationRequested
                    || _queue.CurrentGeneration != generation)
                {
                    break;
                }

                var shouldContinue = await ReplaySingleAsync(
                    nextOp,
                    generation,
                    handledIdsThisPass,
                    handledRoomsThisPass,
                    ct);
                if (!shouldContinue)
                {
                    stopForNetwork = true;
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<bool> ReplaySingleAsync(
        PendingOperation op,
        long generation,
        HashSet<string> handledIdsThisPass,
        HashSet<string> handledRoomsThisPass,
        CancellationToken ct)
    {
        var sequenceBefore = _queue.GetRoomSequence(op.RoomId);

        if (_queue.ShouldSkipReplay(op, generation))
        {
            handledIdsThisPass.Add(op.Id);
            return true;
        }

        try
        {
            await SendOperationAsync(op.Kind, op.RoomId, generation, ct);

            if (_queue.CurrentGeneration != generation)
            {
                return false;
            }

            var resolution = await _queue.ResolveAfterInFlightReplayAsync(
                op.Id,
                op.Kind,
                op.RoomId,
                sequenceBefore,
                generation,
                CancellationToken.None);

            if (resolution.WasSuperseded && resolution.CompensatingKind is { } compensatingKind)
            {
                return await SendCompensatingAsync(
                    op,
                    compensatingKind,
                    resolution.LatestRoomSequence,
                    generation,
                    handledRoomsThisPass,
                    ct);
            }
            else if (!resolution.WasSuperseded)
            {
                OperationSynced?.Invoke(this, EventArgs.Empty);
            }

            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (ApiException ex) when (ex.IsNetworkError)
        {
            _logger?.LogInformation(ex, "Offline replay paused on network error while processing {Kind} for room {RoomId}.", op.Kind, op.RoomId);
            return false;
        }
        catch (HttpRequestException ex)
        {
            _logger?.LogInformation(ex, "Offline replay paused on HTTP transport failure while processing {Kind} for room {RoomId}.", op.Kind, op.RoomId);
            return false;
        }
        catch (ApiException ex) when (TryMapTerminalDrop(ex, out var errorResourceKey))
        {
            _logger?.LogWarning(ex, "Dropping queued {Kind} for room {RoomId} after {StatusCode}.", op.Kind, op.RoomId, (int)ex.StatusCode);
            if (_queue.GetRoomSequence(op.RoomId) == sequenceBefore)
            {
                await _queue.RemoveAsync(op.Id, generation, CancellationToken.None);
                OperationDropped?.Invoke(this, new PendingOperationDroppedEventArgs(op, ex.StatusCode, errorResourceKey));
            }

            return true;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Offline replay failed while processing {Kind} for room {RoomId}; keeping row for retry.", op.Kind, op.RoomId);
            handledIdsThisPass.Add(op.Id);
            await _queue.MarkAttemptAsync(op.Id, generation, CancellationToken.None);
            return true;
        }
    }

    private async Task SendOperationAsync(PendingOperationKind kind, string roomId, long generation, CancellationToken ct)
    {
        if (kind == PendingOperationKind.AddFavourite)
        {
            await _favouriteGateway.AddFavouriteAsync(roomId, ct);
            return;
        }

        await _favouriteGateway.RemoveFavouriteAsync(roomId, ct);
        if (_cacheStore is not null && _queue.CurrentGeneration == generation)
        {
            try
            {
                await _cacheStore.RemoveFavouriteAsync(roomId.Trim(), generation, CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Failed to prune room {RoomId} from offline favourites cache after replay.", roomId);
            }
        }
    }

    private async Task<bool> SendCompensatingAsync(
        PendingOperation originalOp,
        PendingOperationKind compensatingKind,
        long expectedSequence,
        long generation,
        HashSet<string> handledRoomsThisPass,
        CancellationToken ct)
    {
        var roomId = originalOp.RoomId;
        if (_queue.CurrentGeneration != generation)
        {
            return false;
        }

        try
        {
            await SendOperationAsync(compensatingKind, roomId, generation, ct);
            OperationSynced?.Invoke(this, EventArgs.Empty);
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (ApiException ex) when (ex.IsNetworkError)
        {
            _logger?.LogInformation(ex, "Compensating replay hit network error for room {RoomId}; re-queueing final intent {Kind}.", roomId, compensatingKind);
            await RequeueCompensatingIfLatestAsync(compensatingKind, roomId, expectedSequence);
            return false;
        }
        catch (HttpRequestException ex)
        {
            _logger?.LogInformation(ex, "Compensating replay paused on HTTP transport failure for room {RoomId}; re-queueing final intent {Kind}.", roomId, compensatingKind);
            await RequeueCompensatingIfLatestAsync(compensatingKind, roomId, expectedSequence);
            return false;
        }
        catch (ApiException ex) when (TryMapTerminalDrop(ex, out var errorResourceKey))
        {
            _logger?.LogWarning(ex, "Dropping compensating {Kind} for room {RoomId} after {StatusCode}.", compensatingKind, roomId, (int)ex.StatusCode);
            if (_queue.GetRoomSequence(roomId) == expectedSequence)
            {
                var droppedOp = new PendingOperation(
                    originalOp.Id,
                    compensatingKind,
                    roomId,
                    originalOp.IdempotencyKey,
                    originalOp.CreatedAtUtc,
                    originalOp.Attempts);
                OperationDropped?.Invoke(this, new PendingOperationDroppedEventArgs(droppedOp, ex.StatusCode, errorResourceKey));
            }

            return true;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Compensating replay failed for room {RoomId} ({Kind}); re-queueing final intent.", roomId, compensatingKind);
            await RequeueCompensatingIfLatestAsync(compensatingKind, roomId, expectedSequence);
            handledRoomsThisPass.Add(roomId);
            return true;
        }
    }

    private async Task RequeueCompensatingIfLatestAsync(
        PendingOperationKind kind,
        string roomId,
        long expectedSequence)
    {
        if (_queue.GetRoomSequence(roomId) != expectedSequence)
        {
            return;
        }

        if (kind == PendingOperationKind.AddFavourite)
        {
            await _queue.EnqueueAddFavouriteAsync(roomId, CancellationToken.None);
        }
        else
        {
            await _queue.EnqueueRemoveFavouriteAsync(roomId, CancellationToken.None);
        }
    }

    private static bool TryMapTerminalDrop(ApiException ex, out string? errorResourceKey)
    {
        switch (ex.StatusCode)
        {
            case HttpStatusCode.Conflict:
                errorResourceKey = "Fav_Error_LimitReached";
                return true;
            case HttpStatusCode.NotFound:
            case HttpStatusCode.Forbidden:
                errorResourceKey = null;
                return true;
            default:
                errorResourceKey = null;
                return false;
        }
    }

    private void OnConnectivityChanged(object? sender, EventArgs e)
    {
        if (!_disposed && _connectivity.IsOnline)
        {
            _ = ReplayBackgroundSafeAsync();
        }
    }

    private async Task ReplayBackgroundSafeAsync()
    {
        try
        {
            await ReplayPendingAsync();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Background offline queue replay failed.");
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _connectivity.ConnectivityChanged -= OnConnectivityChanged;
    }
}
