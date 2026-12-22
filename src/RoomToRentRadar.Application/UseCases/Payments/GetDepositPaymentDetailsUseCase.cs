using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Application.UseCases.Payments;

public sealed record DepositPaymentDetailsSettings(
    bool Enabled, string? SandboxBankName, string? SandboxBankAccountNumber, string? SandboxBankAccountHolder);

public sealed class GetDepositPaymentDetailsUseCase(
    IGetDepositTransactionUseCase getTransaction,
    DepositPaymentDetailsSettings settings,
    TimeProvider clock) : IGetDepositPaymentDetailsUseCase
{
    public async Task<DepositPaymentDetailsDto> ExecuteAsync(
        Guid transactionId, Guid studentId, CancellationToken cancellationToken = default)
    {
        var transaction = await getTransaction.ExecuteAsync(
            new GetDepositTransactionQuery(transactionId, studentId, UserRole.Student), cancellationToken);

        if (!settings.Enabled || transaction.Status != nameof(DepositTransactionStatus.Pending) ||
            transaction.ExpiresAtUtc <= clock.GetUtcNow())
        {
            throw new DepositConflictException("deposit_payment_details_unavailable",
                "Payment details are only available for an unexpired pending sandbox deposit while payments are enabled.");
        }

        var bankDetails = !string.IsNullOrWhiteSpace(settings.SandboxBankName) &&
                          !string.IsNullOrWhiteSpace(settings.SandboxBankAccountNumber) &&
                          !string.IsNullOrWhiteSpace(settings.SandboxBankAccountHolder)
            ? new SandboxBankDetailsDto(settings.SandboxBankName.Trim(), settings.SandboxBankAccountNumber.Trim(),
                settings.SandboxBankAccountHolder.Trim())
            : null;

        if (string.IsNullOrWhiteSpace(transaction.PaymentUrl) &&
            string.IsNullOrWhiteSpace(transaction.PaymentQrPayload) && bankDetails is null)
        {
            throw new DepositConflictException("deposit_payment_method_unavailable",
                "No sandbox payment method is currently available for this deposit.");
        }

        return new DepositPaymentDetailsDto(transaction, bankDetails);
    }
}
