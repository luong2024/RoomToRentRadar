namespace RoomToRentRadar.Application.DTOs;

public sealed record InspectionChecklistItemDto(
    string Code,
    string Label,
    bool IsCompleted,
    string? Note);

public sealed record InspectionChecklistDto(
    string RoomId,
    IReadOnlyList<InspectionChecklistItemDto> Items,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

public sealed record GetInspectionChecklistQuery(
    Guid TenantId,
    string RoomId);

public sealed record SaveInspectionChecklistCommand(
    Guid TenantId,
    string RoomId,
    IReadOnlyList<SaveInspectionChecklistItemCommand>? Items);

public sealed record SaveInspectionChecklistItemCommand(
    string Code,
    bool IsCompleted,
    string? Note);
