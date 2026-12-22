using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

public interface IPaymentWebhookEventRepository
{
    Task<bool> TryAppendAsync(PaymentWebhookEvent webhookEvent, CancellationToken ct = default);

    Task<PaymentWebhookEvent?> GetByProviderEventKeyAsync(
        PaymentProvider provider,
        string providerEventKey,
        CancellationToken ct = default);

    Task<IReadOnlyList<PaymentWebhookEvent>> ListByOrderIdAsync(string paymentOrderId, CancellationToken ct = default);
}
