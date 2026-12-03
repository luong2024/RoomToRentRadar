using System.Collections.Concurrent;
using RoomToRentRadar.Infrastructure.Adapters.Push;
using RoomToRentRadar.Ports.Inbound.UseCases.Alerts;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Api.BackgroundJobs;

/// <summary>
/// Event-driven + 5-minute sweep saved-search alert matcher (UC-09, BR-ALR-02..06, ADR-010).
/// </summary>
public sealed class AlertMatcherService : BackgroundService
{
    private const int DefaultSweepIntervalMinutes = 5;
    private const int MaxConcurrentRooms = 8;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IDomainEventChannel _eventChannel;
    private readonly PushSettings _pushSettings;
    private readonly ILogger<AlertMatcherService> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _concurrencyGate = new(MaxConcurrentRooms, MaxConcurrentRooms);
    private readonly ConcurrentDictionary<string, byte> _inFlightRooms = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Task, byte> _activeTasks = new();

    public AlertMatcherService(
        IServiceScopeFactory scopeFactory,
        IDomainEventChannel eventChannel,
        PushSettings pushSettings,
        ILogger<AlertMatcherService> logger,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(eventChannel);
        ArgumentNullException.ThrowIfNull(pushSettings);
        ArgumentNullException.ThrowIfNull(logger);

        _scopeFactory = scopeFactory;
        _eventChannel = eventChannel;
        _pushSettings = pushSettings;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_pushSettings.MatcherEnabled)
        {
            _logger.LogInformation("Alert matcher is disabled by configuration (Push:MatcherEnabled=false).");
            return;
        }

        await Task.WhenAll(
            ConsumePublishedEventsAsync(stoppingToken),
            SweepPeriodicallyAsync(stoppingToken)).ConfigureAwait(false);

        if (!_activeTasks.IsEmpty)
        {
            await Task.WhenAll(_activeTasks.Keys).ConfigureAwait(false);
        }
    }

    private async Task ConsumePublishedEventsAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var domainEvent in _eventChannel.ReadAllListingPublishedAsync(stoppingToken).ConfigureAwait(false))
            {
                DispatchRoomMatch(domainEvent.RoomId, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    private void DispatchRoomMatch(string roomId, CancellationToken stoppingToken)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return;
        }

        var normalizedRoomId = roomId.Trim();
        if (!_inFlightRooms.TryAdd(normalizedRoomId, 0))
        {
            return;
        }

        var task = ProcessRoomMatchAsync(normalizedRoomId, stoppingToken);
        _activeTasks.TryAdd(task, 0);
        _ = task.ContinueWith(
            static (completed, state) => ((ConcurrentDictionary<Task, byte>)state!).TryRemove(completed, out _),
            _activeTasks,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private async Task ProcessRoomMatchAsync(string roomId, CancellationToken stoppingToken)
    {
        var gateAcquired = false;
        try
        {
            await _concurrencyGate.WaitAsync(stoppingToken).ConfigureAwait(false);
            gateAcquired = true;

            await using var scope = _scopeFactory.CreateAsyncScope();
            var matchUseCase = scope.ServiceProvider.GetRequiredService<IMatchListingAlertsUseCase>();
            var matched = await matchUseCase.ExecuteAsync(roomId, stoppingToken).ConfigureAwait(false);
            if (matched > 0)
            {
                _logger.LogInformation(
                    "Matched {Count} saved search(es) for published listing {RoomId}.",
                    matched,
                    roomId);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "Alert matching failed for ListingPublished event {RoomId}.",
                roomId);
        }
        finally
        {
            if (gateAcquired)
            {
                _concurrencyGate.Release();
            }

            _inFlightRooms.TryRemove(roomId, out _);
        }
    }

    private async Task SweepPeriodicallyAsync(CancellationToken stoppingToken)
    {
        var intervalMinutes = _pushSettings.MatcherSweepIntervalMinutes > 0
            ? _pushSettings.MatcherSweepIntervalMinutes
            : DefaultSweepIntervalMinutes;

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(intervalMinutes), _timeProvider);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                var sweepUseCase = scope.ServiceProvider.GetRequiredService<ISweepPublishedListingAlertsUseCase>();
                var matched = await sweepUseCase.ExecuteAsync(stoppingToken).ConfigureAwait(false);
                if (matched > 0)
                {
                    _logger.LogInformation("Alert sweep matched {Count} saved search(es).", matched);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                // A failed tick must not kill the background loop; the next tick retries.
                _logger.LogError(exception, "Alert matcher periodic sweep failed.");
            }
        }
    }

    public override void Dispose()
    {
        base.Dispose();
        _concurrencyGate.Dispose();
    }
}
