using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Ports.Inbound;
using RoomToRentRadar.Ports.Models.Payments;

namespace RoomToRentRadar.Infrastructure.BackgroundJobs;

/// <summary>
/// Expires unpaid deposit holds on a fixed interval so a crashed checkout never
/// keeps a room reserved indefinitely.
/// </summary>
public sealed class PaymentExpiryWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<PaymentsOptions> options,
    ILogger<PaymentExpiryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.WorkerEnabled)
        {
            logger.LogInformation("Payment expiry worker is disabled.");
            return;
        }

        await SweepAsync(stoppingToken);

        var interval = TimeSpan.FromMinutes(Math.Max(1, options.Value.ExpirySweepIntervalMinutes));
        using var timer = new PeriodicTimer(interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await SweepAsync(stoppingToken);
        }
    }

    private async Task SweepAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var expiryUseCase = scope.ServiceProvider.GetRequiredService<IPaymentExpiryUseCase>();
            var expired = await expiryUseCase.ExpireDueAsync(DateTime.UtcNow, cancellationToken);
            if (expired > 0)
            {
                logger.LogInformation("Payment expiry sweep expired {Count} booking(s).", expired);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Payment expiry sweep failed.");
        }
    }
}
