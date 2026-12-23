namespace RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;

public sealed record SaveInspectionChecklistRequest(
    IReadOnlyList<SaveInspectionChecklistItemRequest>? Items);

public sealed record SaveInspectionChecklistItemRequest(
    string Code,
    bool IsCompleted,
    string? Note = null);
