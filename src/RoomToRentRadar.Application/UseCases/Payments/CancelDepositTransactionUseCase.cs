using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.Payments;

public sealed class CancelDepositTransactionUseCase(
    IDepositTransactionRepository repository,
    ReconcileDepositTransactionUseCase reconciler,
    TimeProvider timeProvider,
    DepositCancellationReconciliationPolicy? cancellationPolicy = null) : ICancelDepositTransactionUseCase
{
    private const int MaxConcurrencyAttempts = 4;
    private readonly TimeSpan _cancellationWindow = (cancellationPolicy ?? DepositCancellationReconciliationPolicy.Default).Window;

    public async Task<DepositTransactionDto> ExecuteAsync(
        Guid transactionId, Guid studentId, CancellationToken cancellationToken = default)
    {
        if (transactionId == Guid.Empty)
        {
            throw new DepositValidationException("invalid_transaction_id", "Transaction identifier is required.", "transactionId");
        }

        if (studentId == Guid.Empty)
        {
            throw new DepositAccessDeniedException("Authenticated student identifier is required.");
        }

        for (var attempt = 0; attempt < MaxConcurrencyAttempts; attempt++)
        {
            var current = await repository.GetByIdAsync(transactionId, cancellationToken)
                ?? throw new DepositNotFoundException($"Deposit transaction '{transactionId}' was not found.");
            if (current.StudentId != studentId)
            {
                throw new DepositAccessDeniedException("You are not authorized to cancel this deposit transaction.");
            }

            if (current.IsCancelledByStudent)
            {
                return current.ToDto();
            }

            if (current.Status != DepositTransactionStatus.Pending)
            {
                throw new DepositConflictException("deposit_not_pending", "Only pending deposits can be cancelled.");
            }

            var (transaction, canCancel) = await reconciler.ReconcileForCancellationAsync(current, cancellationToken);
            if (transaction.IsCancelledByStudent)
            {
                return transaction.ToDto();
            }

            if (!canCancel)
            {
                throw new DepositConflictException("deposit_cancellation_unavailable",
                    $"The payment provider did not confirm that the deposit awaits user confirmation. Current status: {transaction.Status}.");
            }

            var now = timeProvider.GetUtcNow();
            var followUpStart = transaction.ExpiresAtUtc > now ? transaction.ExpiresAtUtc : now;
            transaction.CancelPending(now, followUpStart.Add(_cancellationWindow));
            transaction.RecordReconciliationAttempt(now);
            if (await repository.TryUpdateTransactionAsync(transaction, cancellationToken))
            {
                return transaction.ToDto();
            }
        }

        throw new DepositConflictException("deposit_cancellation_concurrency_conflict",
            "Concurrent updates prevented saving the cancellation. Please retry.", retryAfterSeconds: 2);
    }
}
