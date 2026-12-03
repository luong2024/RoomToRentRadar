using System.Diagnostics;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Infrastructure.Adapters.Mocks;

/// <summary>
/// Development-only mock push notification adapter (ADR-010, GUARDRAILS §1.5.4: disabled by default).
/// </summary>
public sealed class MockPushNotificationAdapter : IPushNotificationPort
{
    public Task<PushSendResult> SendAsync(
        IReadOnlyList<string> pushTokens,
        PushMessage message,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pushTokens);
        ArgumentNullException.ThrowIfNull(message);
        ct.ThrowIfCancellationRequested();

        Trace.TraceInformation(
            "[MOCK PUSH] Type={0} Tokens={1} Title='{2}' Target={3}:{4}",
            message.Type,
            pushTokens.Count,
            message.Title,
            message.TargetType?.ToString() ?? "-",
            message.TargetId ?? "-");

        return Task.FromResult(new PushSendResult(
            SuccessCount: pushTokens.Count,
            InvalidTokens: Array.Empty<string>(),
            HasTransientFailure: false));
    }
}
