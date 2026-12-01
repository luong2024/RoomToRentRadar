using RoomToRentRadar.Ports.Inbound;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Shared.Moderation;

namespace RoomToRentRadar.UseCases.Moderation;

public sealed class LandlordModerationAlertsService(
    IModerationActionRepository actionRepository) : ILandlordModerationAlertsUseCase
{
    public async Task<IReadOnlyList<LandlordModerationAlertDto>> GetOwnerAlertsAsync(
        Guid ownerId,
        CancellationToken cancellationToken)
        => (await actionRepository.GetOwnerAlertsAsync(ownerId, cancellationToken))
            .Select(row => new LandlordModerationAlertDto(
                row.ListingId,
                row.Title,
                row.Action,
                row.Note,
                row.ResolvedAt))
            .ToList();
}
