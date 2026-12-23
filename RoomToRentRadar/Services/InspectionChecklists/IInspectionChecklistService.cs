using RoomToRentRadar.Models.InspectionChecklists;

namespace RoomToRentRadar.Services.InspectionChecklists;

public interface IInspectionChecklistService
{
    Task<InspectionChecklistDto> GetAsync(string roomId, CancellationToken cancellationToken = default);

    Task<InspectionChecklistDto> SaveAsync(
        string roomId, IReadOnlyList<SaveInspectionChecklistItem> items,
        CancellationToken cancellationToken = default);
}
