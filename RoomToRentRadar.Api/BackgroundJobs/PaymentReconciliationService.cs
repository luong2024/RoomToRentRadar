using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Inbound.UseCases.Payments;

namespace RoomToRentRadar.Api.BackgroundJobs;

public sealed class PaymentReconciliationService : BackgroundService
{
    private static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(1);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<PaymentReconciliationService> _logger;
    private readonly TimeProvider _timeProvider;
    private PaymentReconciliationCursor? _nextCursor;

    public PaymentReconciliationService(
        IServiceScopeFactory scopeFactory,
        ILogger<PaymentReconciliationService> logger,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(logger);

        _scopeFactory = scopeFactory;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RunSweepSafelyAsync(stoppingToken).ConfigureAwait(false);

        if (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        using var timer = new PeriodicTimer(SweepInterval, _timeProvider);
        while (await WaitForNextTickAsync(timer, stoppingToken).ConfigureAwait(false))
        {
            await RunSweepSafelyAsync(stoppingToken).ConfigureAwait(false);
            if (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    private static async Task<bool> WaitForNextTickAsync(PeriodicTimer timer, CancellationToken stoppingToken)
    {
        try
        {
            return await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private async Task RunSweepSafelyAsync(CancellationToken stoppingToken)
    {
        var correlationId = Guid.NewGuid().ToString("N");
        try
        {
            await SweepAsync(correlationId, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        catch (Exception exception)
        {
            // A failed sweep must not kill the background loop; the next tick retries.
            // Log the type only: exception messages can carry provider URLs or order data.
            _logger.LogError(
                "Payment reconciliation sweep failed: {ExceptionType} (correlation {CorrelationId}).",
                exception.GetType().Name,
                correlationId);
        }
    }

    private async Task SweepAsync(string correlationId, CancellationToken stoppingToken)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var useCase = scope.ServiceProvider.GetRequiredService<IReconcilePendingPaymentsUseCase>();
        var result = await useCase
            .ExecuteAsync(new ReconcilePendingPaymentsCommand(_nextCursor, correlationId), stoppingToken)
            .ConfigureAwait(false);
        _nextCursor = result.HasMore ? result.LastProcessedCursor : null;

        _logger.LogInformation(
            "Payment reconciliation sweep finished: processed {OrderCount} active orders (correlation {CorrelationId}, hasMore {HasMore}).",
            result.ProcessedCount,
            correlationId,
            result.HasMore);
        if (result.HasMore)
        {
            _logger.LogWarning(
                "Payment reconciliation sweep reached the {MaxOrdersPerSweep}-order cap (correlation {CorrelationId}); remaining active orders are deferred to the next sweep.",
                ReconcilePendingPaymentsCommand.MaxOrdersPerSweep,
                correlationId);
        }
    }
}
