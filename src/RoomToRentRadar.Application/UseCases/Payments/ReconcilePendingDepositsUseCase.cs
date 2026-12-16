using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Application.UseCases.Payments;

/// <summary>
/// Periodically reconciles stale Initiating, Pending, and Unknown deposit transactions
/// so timeouts, lost webhooks, or crashes between provider calls and database updates are recovered.
/// </summary>
public sealed class ReconcilePendingDepositsUseCase : IReconcilePendingDepositsUseCase
{
    private readonly IDepositTransactionRepository _repository;
    private readonly ReconcileDepositTransactionUseCase _singleReconciler;
    private readonly TimeProvider _timeProvider;

    public ReconcilePendingDepositsUseCase(
        IDepositTransactionRepository repository,
        ReconcileDepositTransactionUseCase singleReconciler,
        TimeProvider timeProvider)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _singleReconciler = singleReconciler ?? throw new ArgumentNullException(nameof(singleReconciler));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<ReconcilePendingDepositsResult> ExecuteAsync(
        int maxBatchSize,
        TimeSpan minAgeBeforeReconcile,
        CancellationToken cancellationToken = default)
    {
        var boundedBatchSize = Math.Clamp(maxBatchSize, 1, 200);
        var effectiveAge = minAgeBeforeReconcile < TimeSpan.Zero ? TimeSpan.Zero : minAgeBeforeReconcile;
        var staleBeforeUtc = _timeProvider.GetUtcNow().Subtract(effectiveAge);

        var candidates = await _repository.ListPendingForReconciliationAsync(staleBeforeUtc, boundedBatchSize, cancellationToken);
        var updatedCount = 0;
        var deferredCount = 0;

        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var priorStatus = candidate.Status;
            try
            {
                var updated = await _singleReconciler.ReconcileInternalAsync(candidate, cancellationToken);
                if (updated.Status != priorStatus)
                {
                    updatedCount++;
                }
            }
            catch (DepositGatewayUnavailableException)
            {
                deferredCount++;
            }
            catch (DepositConflictException)
            {
                deferredCount++;
            }
        }

        return new ReconcilePendingDepositsResult(
            InspectedCount: candidates.Count,
            UpdatedCount: updatedCount,
            DeferredCount: deferredCount);
    }
}
