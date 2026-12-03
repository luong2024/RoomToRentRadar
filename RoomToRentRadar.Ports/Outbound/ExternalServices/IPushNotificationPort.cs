using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Outbound.ExternalServices;

public sealed record PushMessage(
    string Title,
    string Body,
    NotificationType Type,
    NotificationTargetType? TargetType,
    string? TargetId);

public sealed record PushSendResult(
    int SuccessCount,
    IReadOnlyList<string> InvalidTokens,
    bool HasTransientFailure);

/// <summary>Backoff delays between retry attempts on transient FCM outages (UC-09 E1, up to 10 min).</summary>
public sealed record PushRetryOptions(IReadOnlyList<TimeSpan> Delays)
{
    public static PushRetryOptions DefaultProduction { get; } = new(
    [
        TimeSpan.FromSeconds(15),
        TimeSpan.FromSeconds(45),
        TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(5)
    ]);

    public static PushRetryOptions Immediate { get; } = new([TimeSpan.Zero, TimeSpan.Zero]);
}

/// <summary>Outbound push notification delivery port (ADR-010, BR-ALR-06, UC-09).</summary>
public interface IPushNotificationPort
{
    Task<PushSendResult> SendAsync(
        IReadOnlyList<string> pushTokens,
        PushMessage message,
        CancellationToken ct = default);
}
