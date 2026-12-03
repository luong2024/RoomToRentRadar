using RoomToRentRadar.Ports.Contracts.Requests.Notifications;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Notifications;

/// <summary>Registers or refreshes a push token for the authenticated user (<c>registerDevice</c>, BR-ALR-06).</summary>
public interface IRegisterDeviceUseCase
{
    Task ExecuteAsync(string userId, string installationId, RegisterDeviceRequest request, CancellationToken ct = default);
}
