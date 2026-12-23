namespace RoomToRentRadar.Models.InspectionChecklists;

public sealed record InspectionChecklistItemDto(string Code, string Label, bool IsCompleted, string? Note);

public sealed record InspectionChecklistDto(
    string RoomId,
    IReadOnlyList<InspectionChecklistItemDto> Items,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

public sealed record SaveInspectionChecklistItem(string Code, bool IsCompleted, string? Note)
{
    public const int MaxNoteLength = 500;
}

public sealed record SaveInspectionChecklistRequest(IReadOnlyList<SaveInspectionChecklistItem> Items);
