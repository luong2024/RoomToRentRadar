using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.UseCases.InspectionChecklists;

internal static class InspectionChecklistMapper
{
    public static InspectionChecklistDto ToDto(this InspectionChecklist checklist)
    {
        ArgumentNullException.ThrowIfNull(checklist);

        return new InspectionChecklistDto(
            RoomId: checklist.RoomId,
            Items: checklist.Items
                .Select(item => new InspectionChecklistItemDto(
                    Code: item.Code,
                    Label: item.Label,
                    IsCompleted: item.IsCompleted,
                    Note: item.Note))
                .ToList(),
            CreatedAtUtc: checklist.CreatedAtUtc,
            UpdatedAtUtc: checklist.UpdatedAtUtc);
    }
}
