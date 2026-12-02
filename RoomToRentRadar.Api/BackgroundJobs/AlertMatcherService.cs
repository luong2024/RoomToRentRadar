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

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IDomainEventChannel _eventChannel;
    private readonly PushSettings _pushSettings;
    private readonly ILogger<AlertMatcherService> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly TimeProvider _timeProvider;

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
    }

    private async Task ConsumePublishedEventsAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var domainEvent in _eventChannel.ReadAllListingPublishedAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    await using var scope = _scopeFactory.CreateAsyncScope();
                    var matchUseCase = scope.ServiceProvider.GetRequiredService<IMatchListingAlertsUseCase>();
                    var matched = await matchUseCase.ExecuteAsync(domainEvent.RoomId, stoppingToken).ConfigureAwait(false);
                    if (matched > 0)
                    {
                        _logger.LogInformation(
                            "Matched {Count} saved search(es) for published listing {RoomId}.",
                            matched,
                            domainEvent.RoomId);
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception exception)
                {
                    _logger.LogError(
                        exception,
                        "Alert matching failed for ListingPublished event {RoomId}.",
                        domainEvent.RoomId);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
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
}
