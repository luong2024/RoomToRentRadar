namespace RoomToRentRadar.Ports.Inbound.UseCases.Notifications;

/// <summary>Unregisters a device push token owned by the authenticated user (<c>unregisterDevice</c>, BR-ALR-06).</summary>
public interface IUnregisterDeviceUseCase
{
    Task ExecuteAsync(string userId, string installationId, CancellationToken ct = default);
}
