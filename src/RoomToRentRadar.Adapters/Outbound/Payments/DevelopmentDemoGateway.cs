using Microsoft.Extensions.Options;
using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Adapters.Outbound.Payments;

public sealed class DevelopmentDemoGateway(IOptions<DepositPaymentOptions> settings, TimeProvider clock) : IDepositPaymentGateway
{
    public bool IsEnabled => settings.Value.Enabled;
    public string ProviderName => "Demo";
    public string Environment => "Sandbox";
    public decimal MinAmountVnd => settings.Value.MinAmountVnd;
    public decimal MaxAmountVnd => settings.Value.MaxAmountVnd;
    public TimeSpan TransactionTtl => TimeSpan.FromMinutes(settings.Value.TransactionTtlMinutes);

    public Task<GatewayCreatePaymentResult> CreatePaymentAsync(GatewayCreatePaymentRequest request, CancellationToken cancellationToken = default)
    {
        var marker = $"https://demo.invalid/deposits/{request.TransactionId:D}";
        var orderId = $"{request.TransactionCode}.{request.ExpiresAtUtc.ToUnixTimeSeconds()}";
        return Task.FromResult(new GatewayCreatePaymentResult(GatewayCreateOutcome.Created, orderId, marker,
            "demo_pending", "Demo only", PaymentQrPayload: marker));
    }

    public Task<GatewayQueryTransactionResult> QueryTransactionAsync(GatewayQueryTransactionRequest request, CancellationToken cancellationToken = default)
    {
        var parts = request.ProviderOrderId.Split('.');
        var state = parts.Length == 2 && parts[0] == request.TransactionCode && long.TryParse(parts[1], out var expires)
            ? clock.GetUtcNow().ToUnixTimeSeconds() < expires ? GatewayTransactionState.Pending : GatewayTransactionState.Expired
            : GatewayTransactionState.UncertainOrTimeout;
        return Task.FromResult(new GatewayQueryTransactionResult(state, null, null, null, null, null, "Demo only",
            IsAwaitingUserConfirmation: state == GatewayTransactionState.Pending));
    }

    public GatewayWebhookVerificationResult VerifyAndParseWebhook(GatewayWebhookPayload payload) =>
        GatewayWebhookVerificationResult.InvalidPayload("demo_webhook_disabled", "Demo deposits do not accept webhooks.");
}
