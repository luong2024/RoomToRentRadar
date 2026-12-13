using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;
using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb;

public sealed class RentalContractCleanupService(
    IServiceScopeFactory scopeFactory, ILogger<RentalContractCleanupService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var repository = scope.ServiceProvider.GetRequiredService<CosmosRentalConfirmationRepository>();
                var storage = scope.ServiceProvider.GetRequiredService<IRentalContractStorage>();
                var deferred = await repository.ReconcileAsync(storage, stoppingToken);
                if (deferred > 0)
                    logger.LogWarning("Deferred cleanup for {ContractCount} rental contracts.", deferred);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception)
            {
                logger.LogWarning("Rental contract cleanup could not finish and will be retried.");
            }
        }
    }
}
