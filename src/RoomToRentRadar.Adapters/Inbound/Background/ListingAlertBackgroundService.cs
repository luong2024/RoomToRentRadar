using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Adapters.Outbound.Notifications;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Adapters.Inbound.Background;

/// <summary>
/// Periodic background worker that evaluates newly published/verified listings against active saved searches
/// and dispatches push notifications within the US07 AC2 SLA (<= 15 minutes).
/// Depends only on abstractions via DI scopes (DIP).
/// </summary>
public sealed class ListingAlertBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly PushNotificationsOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ListingAlertBackgroundService> _logger;

    public ListingAlertBackgroundService(
        IServiceScopeFactory scopeFactory,
        IOptions<PushNotificationsOptions> options,
        ILogger<ListingAlertBackgroundService> logger,
        TimeProvider? timeProvider = null)
    {
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.BackgroundWorkerEnabled)
        {
            _logger.LogInformation("ListingAlertBackgroundService is disabled by configuration.");
            return;
        }

        var pollMinutes = Math.Clamp(_options.PollIntervalMinutes, 1, 15);
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(pollMinutes), _timeProvider);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunSingleCycleAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "ListingAlertBackgroundService encountered an unexpected error during alert dispatch cycle.");
            }

            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken))
                {
                    break;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    public async Task<int> RunSingleCycleAsync(CancellationToken cancellationToken)
    {
        var lookbackMinutes = Math.Clamp(_options.LookbackMinutes, 1, 1440);
        var sinceUtc = _timeProvider.GetUtcNow().AddMinutes(-lookbackMinutes);

        await using var scope = _scopeFactory.CreateAsyncScope();
        var roomsReader = scope.ServiceProvider.GetRequiredService<IRecentDisplayableRoomsReader>();
        var dispatchUseCase = scope.ServiceProvider.GetRequiredService<IDispatchListingAlertsUseCase>();

        var recentRooms = await roomsReader.GetDisplayableUpdatedSinceAsync(sinceUtc, cancellationToken);
        var totalDispatched = 0;

        foreach (var room in recentRooms)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var result = await dispatchUseCase.ExecuteAsync(room, cancellationToken);
                totalDispatched += result.SentCount + result.SimulatedCount;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to dispatch alerts for room {RoomId}.", room.Id);
            }
        }

        // Independently recover any Pending, stale Dispatching, retryable transient Failed, or Simulated records
        // even when their room is outside the recent-rooms lookback window (P1).
        try
        {
            totalDispatched += await dispatchUseCase.RecoverPendingAlertsAsync(cancellationToken: cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed during independent pending-alert recovery batch.");
        }

        return totalDispatched;
    }
}
