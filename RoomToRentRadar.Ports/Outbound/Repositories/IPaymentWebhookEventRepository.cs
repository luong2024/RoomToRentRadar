using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

/// <summary>Append-only, zero-PII storage of normalized provider webhook evidence (US15, BR-PAY-09..11).</summary>
public interface IPaymentWebhookEventRepository
{
    /// <summary>
    /// Appends the event. Returns <c>false</c> when an accepted event with the same
    /// <c>(Provider, ProviderEventKey)</c> already exists instead of throwing; rejected-auth rows always append.
    /// </summary>
    Task<bool> TryAppendAsync(PaymentWebhookEvent webhookEvent, CancellationToken ct = default);

    Task<PaymentWebhookEvent?> GetByProviderEventKeyAsync(
        PaymentProvider provider,
        string providerEventKey,
        CancellationToken ct = default);

    Task<IReadOnlyList<PaymentWebhookEvent>> ListByOrderIdAsync(string paymentOrderId, CancellationToken ct = default);
}
