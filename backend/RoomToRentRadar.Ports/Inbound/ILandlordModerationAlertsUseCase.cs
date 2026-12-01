using RoomToRentRadar.Shared.Moderation;

namespace RoomToRentRadar.Ports.Inbound;

public interface ILandlordModerationAlertsUseCase
{
    Task<IReadOnlyList<LandlordModerationAlertDto>> GetOwnerAlertsAsync(
        Guid ownerId,
        CancellationToken cancellationToken);
}
