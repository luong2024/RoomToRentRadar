using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Application.UseCases.RentalConfirmations;

namespace RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb;

public sealed class RentalAssignmentReconciliationService(
    IServiceScopeFactory scopeFactory, ILogger<RentalAssignmentReconciliationService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        string? cursor = null;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var reconciler = scope.ServiceProvider.GetRequiredService<RentalAssignmentReconciler>();
                // Bound the work per tick so large backlogs do not monopolize Cosmos throughput.
                for (var page = 0; page < 10; page++)
                {
                    cursor = await reconciler.ReconcilePageAsync(cursor, stoppingToken);
                    if (cursor is null)
                        break;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception error)
            {
                logger.LogWarning(error, "Rental review assignments could not be reconciled and will be retried.");
            }
        }
    }
}
