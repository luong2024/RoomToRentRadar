using RoomToRentRadar.Models.InspectionChecklists;

namespace RoomToRentRadar.Services.InspectionChecklists;

public interface IInspectionChecklistService
{
    Task<InspectionChecklistDto> GetAsync(
        string roomId, (Guid UserId, long Epoch) owner, CancellationToken cancellationToken = default);

    Task<InspectionChecklistDto> SaveAsync(
        string roomId, IReadOnlyList<SaveInspectionChecklistItem> items,
        (Guid UserId, long Epoch) owner, CancellationToken cancellationToken = default);
}
