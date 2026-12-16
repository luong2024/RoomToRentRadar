namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Application.Ports.Outbound;

public sealed class RoomProjectionReconciliationService : BackgroundService
{
    private static readonly TimeSpan ReconciliationInterval = TimeSpan.FromMinutes(1);
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<RoomProjectionReconciliationService> _logger;

    public RoomProjectionReconciliationService(
        IServiceScopeFactory scopeFactory,
        ILogger<RoomProjectionReconciliationService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var continueLoop = await RunReconciliationCycleAsync(stoppingToken);
            if (!continueLoop)
            {
                break;
            }

            try
            {
                await Task.Delay(ReconciliationInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    internal async Task<bool> RunReconciliationCycleAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var repository = scope.ServiceProvider.GetRequiredService<CosmosRoomListingRepository>();
            var cacheInvalidator = scope.ServiceProvider.GetService<IRoomListingCacheInvalidator>();
            await repository.ReconcilePendingAsync(cacheInvalidator, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Room projection reconciliation pass failed; pending intents will be retried.");
        }

        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var repository = scope.ServiceProvider.GetRequiredService<CosmosRoomListingRepository>();
            var cacheInvalidator = scope.ServiceProvider.GetRequiredService<IRoomListingCacheInvalidator>();
            await repository.ReconcilePendingVisibilityAsync(cacheInvalidator, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Room visibility reconciliation pass failed; pending rooms will be retried.");
        }

        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var repository = scope.ServiceProvider.GetRequiredService<CosmosRoomListingRepository>();
            var cacheInvalidator = scope.ServiceProvider.GetRequiredService<IRoomListingCacheInvalidator>();
            await repository.ReconcilePendingPublicationsAsync(cacheInvalidator, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Room publication reconciliation pass failed; pending rooms will be retried.");
        }

        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var reportRepository = scope.ServiceProvider.GetService<IListingReportRepository>();
            if (reportRepository is not null)
            {
                var repository = scope.ServiceProvider.GetRequiredService<CosmosRoomListingRepository>();
                await repository.ReconcileRemovedRoomReportsAsync(reportRepository, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Removed room report reconciliation pass failed; lingering reports will be retried.");
        }

        return true;
    }
}
