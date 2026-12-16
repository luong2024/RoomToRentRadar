using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.Payments;

/// <summary>
/// Periodically reconciles stale Initiating, Pending, and Unknown deposit transactions
/// so timeouts, lost webhooks, or crashes between provider calls and database updates are recovered.
/// Isolates per-transaction failures with exponential backoff so a single failing record never aborts the batch.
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
        var errors = new List<DepositReconciliationError>();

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
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (DepositGatewayUnavailableException ex) when (string.Equals(ex.Code, "deposit_payment_disabled", StringComparison.Ordinal))
            {
                deferredCount++;
                errors.Add(new DepositReconciliationError(
                    candidate.Id,
                    candidate.TransactionCode,
                    ex.Code,
                    ex.Message,
                    null));
                break;
            }
            catch (DepositGatewayUnavailableException ex)
            {
                // ReconcileInternalAsync already persisted backoff via RecordUncertainAttemptAsync.
                deferredCount++;
                var latest = await TryGetNextReconcileAtSafeAsync(candidate.Id, cancellationToken);
                errors.Add(new DepositReconciliationError(
                    candidate.Id,
                    candidate.TransactionCode,
                    ex.Code,
                    ex.Message,
                    latest));
            }
            catch (DepositConflictException ex)
            {
                var nextAt = await TryRecordDeferredSafeAsync(candidate, cancellationToken);
                deferredCount++;
                errors.Add(new DepositReconciliationError(
                    candidate.Id,
                    candidate.TransactionCode,
                    ex.Code,
                    ex.Message,
                    nextAt));
            }
            catch (DepositPaymentDomainException ex)
            {
                var nextAt = await TryRecordDeferredSafeAsync(candidate, cancellationToken);
                deferredCount++;
                errors.Add(new DepositReconciliationError(
                    candidate.Id,
                    candidate.TransactionCode,
                    ex.Code,
                    ex.Message,
                    nextAt));
            }
            catch (Exception ex)
            {
                var nextAt = await TryRecordDeferredSafeAsync(candidate, cancellationToken);
                deferredCount++;
                errors.Add(new DepositReconciliationError(
                    candidate.Id,
                    candidate.TransactionCode,
                    "reconciliation_unexpected_error",
                    ex.Message,
                    nextAt));
            }
        }

        return new ReconcilePendingDepositsResult(
            InspectedCount: candidates.Count,
            UpdatedCount: updatedCount,
            DeferredCount: deferredCount,
            Errors: errors);
    }

    private async Task<DateTimeOffset?> TryRecordDeferredSafeAsync(
        DepositTransaction candidate,
        CancellationToken cancellationToken)
    {
        try
        {
            return await _singleReconciler.RecordDeferredFailureAttemptAsync(candidate, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private async Task<DateTimeOffset?> TryGetNextReconcileAtSafeAsync(
        Guid transactionId,
        CancellationToken cancellationToken)
    {
        try
        {
            var latest = await _repository.GetByIdAsync(transactionId, cancellationToken);
            return latest?.NextReconcileAtUtc;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }
}
