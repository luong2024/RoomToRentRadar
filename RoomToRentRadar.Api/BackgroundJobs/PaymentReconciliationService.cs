using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Inbound.UseCases.Payments;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Api.BackgroundJobs;

public sealed class PaymentReconciliationService : BackgroundService
{
    private static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(1);
    private const int MaxOrdersPerSweep = 100;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<PaymentReconciliationService> _logger;
    private readonly TimeProvider _timeProvider;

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
        try
        {
            await SweepAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        catch (Exception exception)
        {
            // A failed sweep must not kill the background loop; the next tick retries.
            // Log the type only: exception messages can carry provider URLs or order data.
            _logger.LogError("Payment reconciliation sweep failed: {ExceptionType}", exception.GetType().Name);
        }
    }

    private async Task SweepAsync(CancellationToken stoppingToken)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var orderRepository = scope.ServiceProvider.GetRequiredService<IPaymentOrderRepository>();
        var useCase = scope.ServiceProvider.GetRequiredService<IReconcilePendingPaymentsUseCase>();
        var activeOrders = await orderRepository
            .ListActiveAsync(MaxOrdersPerSweep + 1, stoppingToken)
            .ConfigureAwait(false);
        await useCase.ExecuteAsync(new ReconcilePendingPaymentsCommand(), stoppingToken).ConfigureAwait(false);

        _logger.LogInformation(
            "Payment reconciliation sweep finished: processed {OrderCount} active orders.",
            Math.Min(activeOrders.Count, MaxOrdersPerSweep));
        if (activeOrders.Count > MaxOrdersPerSweep)
        {
            _logger.LogWarning(
                "Payment reconciliation sweep reached the {MaxOrdersPerSweep}-order cap; remaining active orders are deferred to the next sweep.",
                MaxOrdersPerSweep);
        }
    }
}
