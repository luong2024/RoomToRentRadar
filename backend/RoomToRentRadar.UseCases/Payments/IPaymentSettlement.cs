using RoomToRentRadar.Ports.Models.Payments;

namespace RoomToRentRadar.UseCases.Payments;

public interface IPaymentSettlement
{
    Task<PaymentSettlementOutcome> TryConfirmPaidAsync(
        PaymentCallbackState state,
        string? rawProviderTransactionId,
        DateTime now,
        CancellationToken cancellationToken);

    Task<PaymentSettlementOutcome> TryVerifyAndConfirmFromGatewayAsync(
        PaymentCallbackState state,
        bool bypassCooldown,
        CancellationToken cancellationToken);
}
