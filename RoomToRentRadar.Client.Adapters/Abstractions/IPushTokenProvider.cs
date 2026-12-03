using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Client.Adapters.Abstractions;

/// <summary>
/// Provides the device's stable installation ID and current FCM push token (<c>docs/erd.md</c> §5, ADR-010).
/// MAUI implementation arrives in <c>T07.3</c>.
/// </summary>
public interface IPushTokenProvider
{
    Guid GetOrCreateInstallationId();

    DevicePlatform Platform { get; }

    Task<string?> GetTokenAsync(CancellationToken ct = default);

    event EventHandler<string>? TokenRefreshed;
}
