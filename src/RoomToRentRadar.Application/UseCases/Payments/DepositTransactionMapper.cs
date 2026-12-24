using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.UseCases.Payments;

internal static class DepositTransactionMapper
{
    public static DepositTransactionDto ToDto(this DepositTransaction transaction)
    {
        ArgumentNullException.ThrowIfNull(transaction);

        return new DepositTransactionDto(
            TransactionId: transaction.Id,
            TransactionCode: transaction.TransactionCode,
            StudentId: transaction.StudentId,
            LandlordId: transaction.LandlordId,
            RoomId: transaction.RoomId,
            RoomTitle: transaction.RoomTitleSnapshot,
            AmountVnd: transaction.DepositAmount.Amount,
            Currency: transaction.DepositAmount.Currency,
            Provider: transaction.Provider,
            Environment: transaction.Environment,
            ProviderOrderId: transaction.ProviderOrderId,
            ProviderTransactionId: transaction.ProviderTransactionId,
            PaymentUrl: transaction.Provider == "Demo" ? null : transaction.ProviderPayUrl,
            Status: transaction.Status.ToString(),
            FailureCode: transaction.FailureCode,
            FailureReason: transaction.FailureReason,
            ManualReviewReason: transaction.ManualReviewReason,
            CreatedAtUtc: transaction.CreatedAtUtc,
            UpdatedAtUtc: transaction.UpdatedAtUtc,
            ExpiresAtUtc: transaction.ExpiresAtUtc,
            PaidAtUtc: transaction.PaidAtUtc,
            LastReconciledAtUtc: transaction.LastReconciledAtUtc,
            ReconciliationAttempts: transaction.ReconciliationAttempts,
            PaymentQrPayload: transaction.PaymentQrPayload);
    }
}
