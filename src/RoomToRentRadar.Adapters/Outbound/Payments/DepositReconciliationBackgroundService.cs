using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Application.Ports.Inbound;

namespace RoomToRentRadar.Adapters.Outbound.Payments;

/// <summary>
/// Background hosted service that periodically reconciles stale Pending, Initiating, and Unknown
/// sandbox deposit transactions when DepositPayment:Enabled and EnableBackgroundReconciliation are active.
/// </summary>
public sealed class DepositReconciliationBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly DepositPaymentOptions _options;
    private readonly ILogger<DepositReconciliationBackgroundService> _logger;

    public DepositReconciliationBackgroundService(
        IServiceScopeFactory scopeFactory,
        IOptions<DepositPaymentOptions> options,
        ILogger<DepositReconciliationBackgroundService> logger)
    {
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled || !_options.EnableBackgroundReconciliation)
        {
            return;
        }

        var interval = TimeSpan.FromSeconds(Math.Clamp(_options.ReconciliationIntervalSeconds, 5, 3600));
        var minAge = TimeSpan.FromSeconds(Math.Max(0, _options.ReconciliationMinAgeSeconds));
        var batchSize = Math.Clamp(_options.ReconciliationBatchSize, 1, 200);

        using var timer = new PeriodicTimer(interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                var reconciler = scope.ServiceProvider.GetRequiredService<IReconcilePendingDepositsUseCase>();
                var result = await reconciler.ExecuteAsync(batchSize, minAge, stoppingToken);
                if (result.InspectedCount > 0)
                {
                    foreach (var failure in result.Failures)
                    {
                        _logger.LogWarning(
                            "Deposit reconciliation deferred transaction {TransactionId} ({TransactionCode}) due to {ErrorCode} until {NextReconcileAtUtc}: {ErrorMessage}",
                            failure.TransactionId,
                            failure.TransactionCode,
                            failure.ErrorCode,
                            failure.NextReconcileAtUtc,
                            failure.ErrorMessage);
                    }

                    _logger.LogInformation(
                        "Deposit reconciliation cycle inspected {InspectedCount}, updated {UpdatedCount}, deferred {DeferredCount} transactions.",
                        result.InspectedCount,
                        result.UpdatedCount,
                        result.DeferredCount);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Deposit reconciliation cycle encountered an unexpected error and will retry on the next tick.");
            }
        }
    }
}
