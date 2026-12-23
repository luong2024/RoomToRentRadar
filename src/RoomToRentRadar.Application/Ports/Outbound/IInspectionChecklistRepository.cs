using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.Ports.Outbound;

public interface IInspectionChecklistRepository
{
    Task<InspectionChecklist?> GetAsync(
        Guid tenantId,
        string roomId,
        CancellationToken cancellationToken = default);

    Task<InspectionChecklist> SaveAsync(
        InspectionChecklist checklist,
        CancellationToken cancellationToken = default);
}
